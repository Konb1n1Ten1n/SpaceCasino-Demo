using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>ランドマークの種別。</summary>
    public enum HomePlanetLandmarkKind
    {
        クレーター,
        メサ,
        地溝,
        結晶の露頭,
    }

    /// <summary>抽選されたランドマーク1件。</summary>
    public struct HomePlanetLandmark
    {
        public HomePlanetLandmarkKind Kind;
        public float3 Direction;
        public float3 SecondDirection;
        public float AngularRadius;
    }

    /// <summary>シードからランドマークを抽選し、ハイトマップへ彫り込む。</summary>
    public static class HomePlanetLandmarks
    {
        private const int MaxPlacementAttempts = 64;
        private const float PlacementSpacingMultiplier = 1.2f;
        private const float DegreesToRadians = math.PI / 180f;

        [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
        private struct StampJob : IJob
        {
            public int Resolution;
            public bool Spherified;
            public float CraterDepth;
            public float CraterRimHeight;
            public float MesaHeight;
            public float MesaEdgeSharpness;
            public float RiftDepth;

            [ReadOnly] public NativeArray<HomePlanetLandmark> Landmarks;
            [ReadOnly] public NativeArray<float> AngularThresholds;
            public NativeArray<float> Heights;

            public void Execute()
            {
                int verticesPerFace = Resolution * Resolution;
                for (int index = 0; index < Heights.Length; index++)
                {
                    int face = index / verticesPerFace;
                    int remainder = index - face * verticesPerFace;
                    int y = remainder / Resolution;
                    int x = remainder - y * Resolution;
                    float2 uv = CubeSphereGrid.GridToUv(x, y, Resolution);
                    float3 cellDirection = CubeSphereGrid.UvToDirection(
                        face, uv.x, uv.y, Spherified);
                    float height = Heights[index];

                    for (int landmarkIndex = 0;
                         landmarkIndex < Landmarks.Length;
                         landmarkIndex++)
                    {
                        HomePlanetLandmark landmark = Landmarks[landmarkIndex];
                        switch (landmark.Kind)
                        {
                            case HomePlanetLandmarkKind.クレーター:
                                StampCrater(
                                    ref height, cellDirection, landmark,
                                    AngularThresholds[landmarkIndex]);
                                break;
                            case HomePlanetLandmarkKind.メサ:
                                StampMesa(
                                    ref height, cellDirection, landmark,
                                    AngularThresholds[landmarkIndex]);
                                break;
                            case HomePlanetLandmarkKind.地溝:
                                StampRift(
                                    ref height, cellDirection, landmark,
                                    AngularThresholds[landmarkIndex]);
                                break;
                        }
                    }

                    Heights[index] = math.max(0f, height);
                }
            }

            private void StampCrater(
                ref float height, float3 cellDirection, HomePlanetLandmark landmark,
                float cosineRadius)
            {
                if (landmark.AngularRadius <= 1e-6f) return;
                float cosine = math.clamp(
                    math.dot(cellDirection, landmark.Direction), -1f, 1f);
                if (cosine < cosineRadius) return;

                float angle = math.acos(cosine);
                float t = math.saturate(angle / landmark.AngularRadius);
                float bowl = -CraterDepth * (1f - t * t);
                float rimOffset = (t - 0.85f) / 0.12f;
                float rim = CraterRimHeight * math.exp(-(rimOffset * rimOffset));
                height += bowl + rim;
            }

            private void StampMesa(
                ref float height, float3 cellDirection, HomePlanetLandmark landmark,
                float cosineRadius)
            {
                if (landmark.AngularRadius <= 1e-6f) return;
                float cosine = math.clamp(
                    math.dot(cellDirection, landmark.Direction), -1f, 1f);
                if (cosine < cosineRadius) return;

                float angle = math.acos(cosine);
                float t = math.saturate(angle / landmark.AngularRadius);
                float edge = 1f - math.pow(t, MesaEdgeSharpness);
                height += MesaHeight * edge;
            }

            private void StampRift(
                ref float height, float3 cellDirection, HomePlanetLandmark landmark,
                float sineRadius)
            {
                float3 axisCross = math.cross(
                    landmark.Direction, landmark.SecondDirection);
                float axisLengthSquared = math.lengthsq(axisCross);
                if (axisLengthSquared <= 1e-10f || landmark.AngularRadius <= 1e-6f)
                {
                    return;
                }

                float3 axis = axisCross * math.rsqrt(axisLengthSquared);
                float planeDot = math.clamp(math.dot(cellDirection, axis), -1f, 1f);
                if (math.abs(planeDot) > sineRadius) return;

                float distanceToPlane = math.abs(math.asin(planeDot));
                float3 projected = cellDirection - axis * planeDot;
                float projectedLengthSquared = math.lengthsq(projected);
                if (projectedLengthSquared <= 1e-10f) return;
                projected *= math.rsqrt(projectedLengthSquared);

                float segmentLength = AngularDistance(
                    landmark.Direction, landmark.SecondDirection);
                float along = math.atan2(
                    math.dot(axis, math.cross(landmark.Direction, projected)),
                    math.dot(landmark.Direction, projected));
                if (along < 0f) along += 2f * math.PI;
                if (along > segmentLength) return;

                float w = math.saturate(distanceToPlane / landmark.AngularRadius);
                height -= RiftDepth * (1f - w * w);
            }
        }

        /// <summary>ランドマークを決定論的に抽選する。</summary>
        public static List<HomePlanetLandmark> Pick(
            uint seed, HomePlanetTerrainProfileSO profile)
        {
            var landmarks = new List<HomePlanetLandmark>();
            if (profile == null) return landmarks;

            uint randomSeed = seed == 0 ? 0x9E3779B9u : seed ^ 0x27D4EB2Fu;
            if (randomSeed == 0) randomSeed = 1u;
            var rng = new Unity.Mathematics.Random(randomSeed);

            int craterCount = NextInclusive(
                ref rng, profile.CraterCountMin, profile.CraterCountMax);
            for (int i = 0; i < craterCount; i++)
            {
                float radius = NextRange(
                    ref rng, profile.CraterRadiusMinDeg, profile.CraterRadiusMaxDeg)
                    * DegreesToRadians;
                TryAddPointLandmark(
                    ref rng, landmarks, HomePlanetLandmarkKind.クレーター, radius);
            }

            int mesaCount = NextInclusive(
                ref rng, profile.MesaCountMin, profile.MesaCountMax);
            for (int i = 0; i < mesaCount; i++)
            {
                float radius = NextRange(
                    ref rng, profile.MesaRadiusMinDeg, profile.MesaRadiusMaxDeg)
                    * DegreesToRadians;
                TryAddPointLandmark(
                    ref rng, landmarks, HomePlanetLandmarkKind.メサ, radius);
            }

            int riftCount = NextInclusive(
                ref rng, profile.RiftCountMin, profile.RiftCountMax);
            float riftWidth = profile.RiftWidthDeg * DegreesToRadians;
            float riftLength = math.min(
                profile.RiftLengthDeg * DegreesToRadians, math.PI - 1e-4f);
            for (int i = 0; i < riftCount; i++)
            {
                TryAddRift(ref rng, landmarks, riftWidth, riftLength);
            }

            int crystalSiteCount = NextInclusive(
                ref rng, profile.CrystalSiteCountMin, profile.CrystalSiteCountMax);
            float crystalAngularRadius = profile.BaseRadius > 1e-5f
                ? profile.CrystalSiteRadius / profile.BaseRadius
                : 0f;
            for (int i = 0; i < crystalSiteCount; i++)
            {
                TryAddPointLandmark(
                    ref rng, landmarks, HomePlanetLandmarkKind.結晶の露頭,
                    crystalAngularRadius);
            }

            return landmarks;
        }

        /// <summary>抽選済みランドマークを侵食前のハイトマップへ適用する。</summary>
        public static void Stamp(
            NativeArray<float> heights, int res, bool spherified,
            List<HomePlanetLandmark> landmarks, HomePlanetTerrainProfileSO profile)
        {
            if (!heights.IsCreated || res < 2 || landmarks == null || profile == null)
            {
                return;
            }

            NativeArray<HomePlanetLandmark> nativeLandmarks = default;
            NativeArray<float> angularThresholds = default;
            try
            {
                nativeLandmarks = new NativeArray<HomePlanetLandmark>(
                    landmarks.Count, Allocator.TempJob);
                angularThresholds = new NativeArray<float>(
                    landmarks.Count, Allocator.TempJob);
                for (int i = 0; i < landmarks.Count; i++)
                {
                    nativeLandmarks[i] = landmarks[i];
                    angularThresholds[i] = landmarks[i].Kind == HomePlanetLandmarkKind.地溝
                        ? math.sin(landmarks[i].AngularRadius)
                        : math.cos(landmarks[i].AngularRadius);
                }

                new StampJob
                {
                    Resolution = res,
                    Spherified = spherified,
                    CraterDepth = profile.CraterDepth,
                    CraterRimHeight = profile.CraterRimHeight,
                    MesaHeight = profile.MesaHeight,
                    MesaEdgeSharpness = profile.MesaEdgeSharpness,
                    RiftDepth = profile.RiftDepth,
                    Landmarks = nativeLandmarks,
                    AngularThresholds = angularThresholds,
                    Heights = heights,
                }.Schedule().Complete();
            }
            finally
            {
                if (angularThresholds.IsCreated) angularThresholds.Dispose();
                if (nativeLandmarks.IsCreated) nativeLandmarks.Dispose();
            }
        }

        private static void TryAddPointLandmark(
            ref Unity.Mathematics.Random rng,
            List<HomePlanetLandmark> landmarks,
            HomePlanetLandmarkKind kind,
            float angularRadius)
        {
            for (int attempt = 0; attempt < MaxPlacementAttempts; attempt++)
            {
                var candidate = new HomePlanetLandmark
                {
                    Kind = kind,
                    Direction = rng.NextFloat3Direction(),
                    SecondDirection = default,
                    AngularRadius = angularRadius,
                };
                if (!OverlapsAny(candidate, landmarks))
                {
                    landmarks.Add(candidate);
                    return;
                }
            }
        }

        private static void TryAddRift(
            ref Unity.Mathematics.Random rng,
            List<HomePlanetLandmark> landmarks,
            float angularRadius,
            float length)
        {
            for (int attempt = 0; attempt < MaxPlacementAttempts; attempt++)
            {
                float3 start = rng.NextFloat3Direction();
                float3 reference = math.abs(start.y) < 0.9f
                    ? new float3(0f, 1f, 0f)
                    : new float3(1f, 0f, 0f);
                float3 tangentA = math.normalize(math.cross(reference, start));
                float3 tangentB = math.cross(start, tangentA);
                float azimuth = rng.NextFloat(0f, 2f * math.PI);
                float3 tangent = tangentA * math.cos(azimuth) + tangentB * math.sin(azimuth);
                float3 end = math.normalize(start * math.cos(length) + tangent * math.sin(length));
                var candidate = new HomePlanetLandmark
                {
                    Kind = HomePlanetLandmarkKind.地溝,
                    Direction = start,
                    SecondDirection = end,
                    AngularRadius = angularRadius,
                };
                if (!OverlapsAny(candidate, landmarks))
                {
                    landmarks.Add(candidate);
                    return;
                }
            }
        }

        private static bool OverlapsAny(
            HomePlanetLandmark candidate, List<HomePlanetLandmark> landmarks)
        {
            GetPlacementCap(candidate, out float3 candidateCenter, out float candidateRadius);
            for (int i = 0; i < landmarks.Count; i++)
            {
                GetPlacementCap(landmarks[i], out float3 center, out float radius);
                float requiredDistance =
                    (candidateRadius + radius) * PlacementSpacingMultiplier;
                if (AngularDistance(candidateCenter, center) < requiredDistance)
                {
                    return true;
                }
            }

            return false;
        }

        private static void GetPlacementCap(
            HomePlanetLandmark landmark, out float3 center, out float radius)
        {
            if (landmark.Kind == HomePlanetLandmarkKind.地溝 &&
                math.lengthsq(landmark.SecondDirection) > 1e-10f)
            {
                center = math.normalizesafe(
                    landmark.Direction + landmark.SecondDirection,
                    landmark.Direction);
                radius = landmark.AngularRadius +
                         AngularDistance(landmark.Direction, landmark.SecondDirection) * 0.5f;
                return;
            }

            center = landmark.Direction;
            radius = landmark.AngularRadius;
        }

        private static float AngularDistance(float3 a, float3 b)
        {
            return math.acos(math.clamp(math.dot(a, b), -1f, 1f));
        }

        private static int NextInclusive(
            ref Unity.Mathematics.Random rng, int first, int second)
        {
            int min = math.min(first, second);
            int max = math.max(first, second);
            return min == max ? min : rng.NextInt(min, max + 1);
        }

        private static float NextRange(
            ref Unity.Mathematics.Random rng, float first, float second)
        {
            float min = math.min(first, second);
            float max = math.max(first, second);
            return min == max ? min : rng.NextFloat(min, max);
        }
    }
}
