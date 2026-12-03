using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Unity.Mathematics;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>見積りは作成元と世代に結び付け、他の地形へ流用しない。</summary>
    public sealed class TerrainFlattenQuote
    {
        internal HomePlanetTerrainDeformation Owner;
        internal float[] Radii;
        internal int[] Changed;
        public int Revision { get; internal set; }
        public Vector3 LocalDirection { get; internal set; }
        public float BrushRadius { get; internal set; }
        public float Height { get; internal set; }
        public double Volume { get; internal set; }
        public int Cost { get; internal set; }
        public string Error { get; internal set; }
        public bool IsValid => string.IsNullOrEmpty(Error);
        public bool HasChanges => Changed != null && Changed.Length > 0;
    }

    /// <summary>生成処理から独立した整地計算。Unityオブジェクトや残高を変更しない。</summary>
    public sealed class HomePlanetTerrainDeformation
    {
        const uint Magic = 0x314C4654;
        const int FormatVersion = 2;
        const int DigestLength = 32;
        public const float MinBrushRadius = 2f;
        public const float MaxBrushRadius = 10f;
        public const float MaxHeight = 6f;
        public const float HeightStep = 0.1f;
        public const float ChangeEpsilon = 0.00001f;
        readonly uint _seed;
        readonly bool _spherified;
        readonly float _elevationScale;
        readonly float[] _original;
        readonly int[] _canonical;
        readonly double[] _areas;
        readonly byte[] _fingerprint;
        readonly byte[] _legacyFingerprint;
        float[] _radii;
        public Vector3[] Directions { get; }
        public int Resolution { get; }
        public float BaseRadius { get; }
        public int Revision { get; private set; }
        public int VertexCount => _radii.Length;

        public HomePlanetTerrainDeformation(uint seed, HomePlanetTerrainProfileSO profile, Mesh mesh)
        {
            _seed = seed;
            _spherified = profile.UseSpherifiedCube;
            _elevationScale = profile.ElevationScale;
            BaseRadius = profile.BaseRadius;
            Resolution = profile.MeshResolution;
            var vertices = mesh.vertices;
            if (vertices.Length != 6 * Resolution * Resolution)
                throw new InvalidDataException("整地対象の頂点構成が生成設定と一致しません。");
            _original = new float[vertices.Length];
            Directions = new Vector3[vertices.Length];
            _canonical = new int[vertices.Length];
            _areas = new double[vertices.Length];
            var shared = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < vertices.Length; i++)
            {
                _original[i] = vertices[i].magnitude;
                Directions[i] = vertices[i].normalized;
                var key = Vector3Int.RoundToInt(Directions[i] * 100000f);
                if (!shared.TryGetValue(key, out int first)) shared.Add(key, first = i);
                _canonical[i] = first;
            }
            _radii = (float[])_original.Clone();
            int[] triangles = mesh.triangles;
            for (int t = 0; t < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                Vector3 x = Directions[a], y = Directions[b], z = Directions[c];
                double solidAngle = 2d * Math.Atan2(Math.Abs(Determinant(x, y, z)),
                    1d + Vector3.Dot(x, y) + Vector3.Dot(y, z) + Vector3.Dot(z, x));
                double area = solidAngle * BaseRadius * BaseRadius / 3d;
                _areas[a] += area; _areas[b] += area; _areas[c] += area;
            }
            using var buffer = new MemoryStream();
            using (var writer = new BinaryWriter(buffer, System.Text.Encoding.UTF8, true))
            {
                writer.Write(seed); writer.Write(Resolution); writer.Write(BaseRadius);
                writer.Write(_elevationScale); writer.Write(_spherified);
                foreach (Vector3 vertex in vertices) { writer.Write(vertex.x); writer.Write(vertex.y); writer.Write(vertex.z); }
                foreach (int triangle in triangles) writer.Write(triangle);
            }
            using var sha = SHA256.Create();
            _legacyFingerprint = sha.ComputeHash(buffer.ToArray());
            buffer.SetLength(0);
            using (var writer = new BinaryWriter(buffer, System.Text.Encoding.UTF8, true))
            {
                // 生成結果の浮動小数点値は実行基盤によって微差が出る。条件と生成方式の版で識別する。
                // 生成アルゴリズムを変更する場合はこの識別子も更新する。
                writer.Write("HomePlanetGenerator/1"); writer.Write(seed);
                foreach (int value in new[] { Resolution, profile.ErosionResolution, profile.BuildSnapResolution,
                    profile.BaseOctaves, profile.RidgeOctaves, profile.ErosionRounds, profile.DropletsPerRoundPerFace,
                    profile.DropletLifetime, profile.ErosionBrushRadius, profile.SeamBlendRings, profile.LakeMinCellCount,
                    profile.WaterSurfaceResolution, profile.CraterCountMin, profile.CraterCountMax,
                    profile.MesaCountMin, profile.MesaCountMax, profile.RiftCountMin, profile.RiftCountMax }) writer.Write(value);
                foreach (float value in new[] { BaseRadius, _elevationScale, profile.BaseFrequency, profile.BaseLacunarity,
                    profile.BaseGain, profile.RidgeWeight, profile.RidgeFrequency, profile.WarpAmount, profile.WarpFrequency,
                    profile.HeightPower, profile.Inertia, profile.SedimentCapacityFactor, profile.MinSedimentCapacity,
                    profile.ErodeSpeed, profile.DepositSpeed, profile.EvaporateSpeed, profile.Gravity, profile.InitialWaterVolume,
                    profile.InitialSpeed, profile.DepressionWeight, profile.DepressionFrequency, profile.RiverFlowThreshold,
                    profile.RiverCarveDepth, profile.LakeFillRatio, profile.LakeBedDeepen, profile.WaterSurfaceOffset,
                    profile.ShorelineBias, profile.CraterRadiusMinDeg, profile.CraterRadiusMaxDeg, profile.CraterDepth,
                    profile.CraterRimHeight, profile.MesaRadiusMinDeg, profile.MesaRadiusMaxDeg, profile.MesaHeight,
                    profile.MesaEdgeSharpness, profile.RiftWidthDeg, profile.RiftLengthDeg, profile.RiftDepth }) writer.Write(value);
                writer.Write(_spherified); writer.Write(profile.EnableErosion); writer.Write(profile.EnableWaterSystem);
                writer.Write(profile.EnableLandmarks);
                foreach (int triangle in triangles) writer.Write(triangle);
            }
            _fingerprint = sha.ComputeHash(buffer.ToArray());
        }

        public TerrainFlattenQuote QuoteFlatten(Vector3 direction, float brushRadius, float height)
        {
            var quote = new TerrainFlattenQuote { Owner = this, Revision = Revision,
                LocalDirection = direction.normalized, BrushRadius = brushRadius, Height = height };
            if (!Finite(direction.x) || !Finite(direction.y) || !Finite(direction.z) || direction.sqrMagnitude < 0.5f ||
                !Finite(brushRadius) || brushRadius < MinBrushRadius || brushRadius > MaxBrushRadius ||
                !Finite(height) || height < 0f || height > MaxHeight)
            {
                quote.Error = "高さまたはブラシ範囲が不正です。";
                return quote;
            }
            quote.Height = Mathf.Round(height / HeightStep) * HeightStep;
            quote.Radii = (float[])_radii.Clone();
            var changed = new List<int>();
            double volume = 0d;
            for (int i = 0; i < _radii.Length; i++)
            {
                int source = _canonical[i];
                Vector3 d = Directions[source];
                float distance = Mathf.Atan2(Vector3.Cross(d, quote.LocalDirection).magnitude,
                    Vector3.Dot(d, quote.LocalDirection)) * BaseRadius;
                if (distance >= brushRadius) continue;
                float blend = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(brushRadius * 0.8f, brushRadius, distance));
                float target = Mathf.Lerp(_radii[source], BaseRadius + quote.Height, blend);
                if (Math.Abs(target - _radii[i]) <= ChangeEpsilon) continue;
                quote.Radii[i] = target;
                changed.Add(i);
                volume += _areas[i] * Math.Abs((double)target - _radii[i]);
            }
            quote.Changed = changed.ToArray();
            quote.Volume = volume;
            if (double.IsNaN(volume) || double.IsInfinity(volume) || volume > int.MaxValue)
                quote.Error = "整地料金を計算できません。";
            else quote.Cost = (int)Math.Ceiling(volume);
            return quote;
        }

        public bool IsCurrent(TerrainFlattenQuote quote) => quote != null && quote.Owner == this &&
            quote.IsValid && quote.Revision == Revision;

        internal void Commit(TerrainFlattenQuote quote)
        {
            if (!IsCurrent(quote)) throw new InvalidOperationException("地形が変わったため見積りを更新してください。");
            _radii = quote.Radii;
            Revision = checked(Revision + 1);
        }

        internal float[] CopyRadii() => (float[])_radii.Clone();
        internal void Restore(float[] radii, int revision) { _radii = radii; Revision = revision; }
        public Vector3 Vertex(int index, TerrainFlattenQuote quote = null) => Directions[index] *
            (quote != null && quote.Owner == this && quote.Radii != null ? quote.Radii[index] : _radii[index]);

        /// <summary>同じ面の実描画三角形との交点。双線形補間で地中へずらさない。</summary>
        public float SampleRadius(Vector3 direction, float[] radii = null)
        {
            direction.Normalize();
            radii ??= _radii;
            CubeSphereGrid.DirectionToFaceUv((float3)direction, _spherified, out int face, out float u, out float v);
            float2 grid = CubeSphereGrid.UvToGrid(u, v, Resolution);
            int x = Mathf.Clamp((int)grid.x, 0, Resolution - 2), y = Mathf.Clamp((int)grid.y, 0, Resolution - 2);
            // 球面化の逆変換の誤差がセル境界を越えたときは隣接セルも調べる。
            for (int pass = 0; pass < 2; pass++)
            for (int dy = -pass; dy <= pass; dy++)
            for (int dx = -pass; dx <= pass; dx++)
            {
                int xx = x + dx, yy = y + dy;
                if (xx < 0 || yy < 0 || xx >= Resolution - 1 || yy >= Resolution - 1) continue;
                int a = face * Resolution * Resolution + yy * Resolution + xx;
                if (TriangleRadius(direction, a, a + 1, a + Resolution, radii, out float radius) ||
                    TriangleRadius(direction, a + 1, a + Resolution + 1, a + Resolution, radii, out radius)) return radius;
            }
            throw new InvalidDataException("地形三角形との交点を取得できません。");
        }

        bool TriangleRadius(Vector3 d, int a, int b, int c, float[] radii, out float radius)
        {
            Vector3 x = Directions[a], y = Directions[b], z = Directions[c];
            double det = Determinant(x, y, z);
            double wa = Determinant(d, y, z) / det;
            double wb = Determinant(x, d, z) / det;
            double wc = Determinant(x, y, d) / det;
            radius = 0f;
            if (wa < -0.0001d || wb < -0.0001d || wc < -0.0001d) return false;
            radius = (float)(1d / (wa / radii[a] + wb / radii[b] + wc / radii[c]));
            return Finite(radius) && radius > 0f;
        }

        public byte[] Encode()
        {
            int count = 0;
            for (int i = 0; i < _radii.Length; i++) if (_radii[i] != _original[i]) count++;
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
            {
                writer.Write(Magic); writer.Write(FormatVersion); writer.Write(_seed);
                writer.Write(_fingerprint); writer.Write(Revision); writer.Write(count);
                for (int i = 0; i < _radii.Length; i++)
                    if (_radii[i] != _original[i]) { writer.Write(i); writer.Write(_radii[i]); }
            }
            using var sha = SHA256.Create();
            byte[] digest = sha.ComputeHash(stream.ToArray());
            stream.Write(digest, 0, digest.Length);
            return stream.ToArray();
        }

        internal float[] CopyGeneratedRadii() => (float[])_original.Clone();

        public void Decode(byte[] data, int? expectedRevision = null) => DecodeSurface(data, expectedRevision, _original);

        internal void DecodeSurface(byte[] data, int? expectedRevision, float[] generated)
        {
            if (data == null || data.Length == 0)
            {
                if (expectedRevision.HasValue) throw new InvalidDataException("同期用の地形データが空です。");
                _radii = (float[])_original.Clone(); Revision = 0; return;
            }
            int bodyLength = data.Length - DigestLength;
            if (bodyLength < 52 || bodyLength > 52 + VertexCount * 8)
                throw new InvalidDataException("整地データのサイズが不正です。");
            using var sha = SHA256.Create();
            byte[] digest = sha.ComputeHash(data, 0, bodyLength);
            for (int i = 0; i < DigestLength; i++)
                if (digest[i] != data[bodyLength + i]) throw new InvalidDataException("整地データが破損しています。");
            using var stream = new MemoryStream(data, 0, bodyLength, false);
            using var reader = new BinaryReader(stream);
            uint magic = reader.ReadUInt32(); int format = reader.ReadInt32(); uint seed = reader.ReadUInt32();
            if (magic != Magic || (format != 1 && format != FormatVersion) || seed != _seed)
                throw new InvalidDataException("整地データの形式またはシードが一致しません。");
            byte[] fingerprint = format == 1 ? _legacyFingerprint : _fingerprint;
            for (int i = 0; i < DigestLength; i++)
                if (reader.ReadByte() != fingerprint[i]) throw new InvalidDataException("整地データの生成条件が一致しません。");
            int revision = reader.ReadInt32(), count = reader.ReadInt32();
            if (expectedRevision.HasValue && revision != expectedRevision.Value)
                throw new InvalidDataException("地形と配置物の更新番号が一致しません。");
            if (revision < 0 || count < 0 || count > VertexCount || bodyLength != 52 + count * 8)
                throw new InvalidDataException("整地データの頂点数が不正です。");
            if (generated == null || generated.Length != VertexCount) throw new InvalidDataException("生成地表の頂点数が不正です。");
            foreach (float radius in generated)
                if (!Finite(radius) || radius < BaseRadius - 0.001f || radius > BaseRadius + _elevationScale + 0.001f)
                    throw new InvalidDataException("生成地表の半径が不正です。");
            float[] next = (float[])generated.Clone();
            int previous = -1;
            for (int i = 0; i < count; i++)
            {
                int index = reader.ReadInt32(); float radius = reader.ReadSingle();
                if (index <= previous || index >= VertexCount || !Finite(radius) ||
                    radius < BaseRadius - 0.001f || radius > BaseRadius + MaxHeight + 0.001f)
                    throw new InvalidDataException("整地データの頂点が不正です。");
                next[index] = radius; previous = index;
            }
            for (int i = 0; i < VertexCount; i++)
                // 生成時からある面境界の差は保持する。編集された共有位置だけを検証する。
                if ((next[i] != generated[i] || next[_canonical[i]] != generated[_canonical[i]]) &&
                    Math.Abs(next[i] - next[_canonical[i]]) > 0.001f)
                    throw new InvalidDataException("整地データの面境界が一致しません。");
            Array.Copy(generated, _original, VertexCount);
            _radii = next; Revision = revision;
        }

        static double Determinant(Vector3 a, Vector3 b, Vector3 c) =>
            (double)a.x * ((double)b.y * c.z - (double)b.z * c.y) -
            (double)a.y * ((double)b.x * c.z - (double)b.z * c.x) +
            (double)a.z * ((double)b.x * c.y - (double)b.y * c.x);

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
