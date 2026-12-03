using System.Collections.Generic;
using System.Diagnostics;
using Unity.Mathematics;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>直近の植生散布で得た検証用の計測値。</summary>
    public struct HomePlanetVegetationScatterStats
    {
        public int CandidateVertexCount;
        public int SubmergedRejectedCount;
        public int SlopeRejectedCount;
        public int PatchRejectedCount;
        public int InstanceCount;
        public double Milliseconds;
    }

    /// <summary>
    /// ホーム惑星に雑草を散布する。位置はシードから決定論的に決まる。
    /// 描画は既存の EnvScatterRenderer（BRG＋距離LOD）に任せ、ここでは配置だけを作る。
    /// </summary>
    public static class HomePlanetVegetationScatter
    {
        /// <summary>直近の散布結果。起動時間と除外理由の検証に使う。</summary>
        public static HomePlanetVegetationScatterStats LastStats { get; private set; }

        /// <summary>散布位置を計算して EnvScatterFieldSO のグループを組み立てる。</summary>
        public static List<EnvScatterFieldSO.Group> Build(
            uint seed,
            Mesh terrainMesh,
            bool[] submerged,
            HomePlanetTerrainProfileSO profile,
            Mesh[] grassMeshes,
            Material[][] grassMaterials,
            Vector3 planetCenter)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            List<EnvScatterFieldSO.Group> groups = new List<EnvScatterFieldSO.Group>();
            LastStats = default;

            if (terrainMesh == null || profile == null || grassMeshes == null || grassMeshes.Length == 0)
            {
                stopwatch.Stop();
                LastStats = new HomePlanetVegetationScatterStats { Milliseconds = stopwatch.Elapsed.TotalMilliseconds };
                return groups;
            }

            Vector3[] vertices = terrainMesh.vertices;
            Vector3[] normals = terrainMesh.normals;
            if (vertices.Length == 0 || normals.Length != vertices.Length)
            {
                stopwatch.Stop();
                LastStats = new HomePlanetVegetationScatterStats { Milliseconds = stopwatch.Elapsed.TotalMilliseconds };
                return groups;
            }

            List<int> validMeshIndices = new List<int>(grassMeshes.Length);
            for (int i = 0; i < grassMeshes.Length; i++)
            {
                if (grassMeshes[i] != null)
                {
                    validMeshIndices.Add(i);
                    groups.Add(new EnvScatterFieldSO.Group
                    {
                        SourceName = grassMeshes[i].name,
                        Mesh = grassMeshes[i],
                        Materials = grassMaterials != null && i < grassMaterials.Length
                            && grassMaterials[i] != null
                                ? grassMaterials[i]
                                : new Material[0],
                        CastShadows = false,
                        Instances = new List<EnvScatterFieldSO.Instance>(),
                    });
                }
            }

            if (groups.Count == 0 || profile.VegetationInstanceCount <= 0)
            {
                stopwatch.Stop();
                LastStats = new HomePlanetVegetationScatterStats { Milliseconds = stopwatch.Elapsed.TotalMilliseconds };
                return groups;
            }

            uint randomSeed = seed == 0 ? 0x9E3779B9u : seed ^ 0x5BF03635u;
            if (randomSeed == 0) randomSeed = 0x9E3779B9u;
            Unity.Mathematics.Random rng = new Unity.Mathematics.Random(randomSeed);
            HomePlanetNoise.BuildSeedOffsets(seed ^ 0xA511E9B3u, out float3 patchOffset, out _);

            List<int> candidates = new List<int>(vertices.Length);
            int submergedRejected = 0;
            int slopeRejected = 0;
            int patchRejected = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                if (submerged != null && i < submerged.Length && submerged[i])
                {
                    submergedRejected++;
                    continue;
                }

                Vector3 radial = vertices[i] - planetCenter;
                if (radial.sqrMagnitude <= Mathf.Epsilon
                    || Vector3.Angle(normals[i], radial.normalized)
                    > profile.VegetationMaxSlopeDegrees)
                {
                    slopeRejected++;
                    continue;
                }

                float3 direction = math.normalize((float3)radial);
                float patch = noise.snoise(
                    direction * profile.VegetationPatchFrequency + patchOffset) * 0.5f + 0.5f;
                if (patch < profile.VegetationPatchThreshold)
                {
                    patchRejected++;
                    continue;
                }

                candidates.Add(i);
            }

            int targetCount = math.min(profile.VegetationInstanceCount, candidates.Count * 3);
            List<int> selected = new List<int>(targetCount);
            if (targetCount <= candidates.Count)
            {
                int remainingToSelect = targetCount;
                for (int i = 0; i < candidates.Count && remainingToSelect > 0; i++)
                {
                    int remainingCandidates = candidates.Count - i;
                    if (rng.NextFloat() * remainingCandidates < remainingToSelect)
                    {
                        selected.Add(candidates[i]);
                        remainingToSelect--;
                    }
                }
            }
            else
            {
                for (int pass = 0; pass < 3 && selected.Count < targetCount; pass++)
                {
                    for (int i = 0; i < candidates.Count && selected.Count < targetCount; i++)
                    {
                        selected.Add(candidates[i]);
                    }
                }
            }

            for (int i = 0; i < selected.Count; i++)
            {
                Vector3 sourcePosition = vertices[selected[i]];
                Vector3 radial = sourcePosition - planetCenter;
                float radius = radial.magnitude;
                Vector3 up = radial / radius;
                Vector3 tangent = Vector3.Cross(
                    up, Mathf.Abs(up.y) < 0.99f ? Vector3.up : Vector3.right).normalized;
                Vector3 bitangent = Vector3.Cross(up, tangent);
                float jitterAngle = rng.NextFloat(0f, math.PI * 2f);
                float jitterDistance = rng.NextFloat(0f, profile.VegetationJitterRadius);
                Vector3 offset = (tangent * Mathf.Cos(jitterAngle) + bitangent * Mathf.Sin(jitterAngle))
                    * jitterDistance;
                Vector3 position = planetCenter + (radial + offset).normalized * radius;
                Vector3 placedUp = (position - planetCenter).normalized;
                float yaw = rng.NextFloat(0f, 360f);
                Quaternion rotation = Quaternion.AngleAxis(yaw, placedUp)
                    * Quaternion.FromToRotation(Vector3.up, placedUp);
                float scale = rng.NextFloat(
                    profile.VegetationMinScale, profile.VegetationMaxScale);

                groups[i % groups.Count].Instances.Add(new EnvScatterFieldSO.Instance
                {
                    Position = position,
                    Rotation = rotation,
                    Scale = scale,
                });
            }

            stopwatch.Stop();
            LastStats = new HomePlanetVegetationScatterStats
            {
                CandidateVertexCount = candidates.Count,
                SubmergedRejectedCount = submergedRejected,
                SlopeRejectedCount = slopeRejected,
                PatchRejectedCount = patchRejected,
                InstanceCount = selected.Count,
                Milliseconds = stopwatch.Elapsed.TotalMilliseconds,
            };
            return groups;
        }
    }
}
