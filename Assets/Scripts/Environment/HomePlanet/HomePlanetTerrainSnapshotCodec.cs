using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>生成基盤の差を吸収する通信専用の地表・湖スナップショット。ローカルセーブには使わない。</summary>
    public static class HomePlanetTerrainSnapshotCodec
    {
        const int Magic = 0x31535754;

        public static byte[] Encode(HomePlanetTerrainDeformation model, HomePlanetWaterResult water)
        {
            using var body = new MemoryStream();
            using (var writer = new BinaryWriter(body, System.Text.Encoding.UTF8, true))
            {
                writer.Write(Magic);
                float[] generated = model.CopyGeneratedRadii();
                writer.Write(generated.Length);
                foreach (float radius in generated) writer.Write(radius);
                byte[] edits = model.Encode();
                writer.Write(edits.Length); writer.Write(edits);
                writer.Write(water != null);
                if (water != null)
                {
                    writer.Write(water.Lakes.Count);
                    foreach (var lake in water.Lakes)
                    {
                        writer.Write(lake.CellCount); writer.Write(lake.BottomHeight);
                        writer.Write(lake.SpillHeight); writer.Write(lake.WaterLevel);
                    }
                    writer.Write(water.LakeIndexPerCell.Length);
                    foreach (int index in water.LakeIndexPerCell) writer.Write(index);
                }
            }
            using var sha = SHA256.Create();
            byte[] digest = sha.ComputeHash(body.ToArray());
            body.Write(digest, 0, digest.Length);
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Fastest, true))
            { body.Position = 0; body.CopyTo(gzip); }
            return output.ToArray();
        }

        public static HomePlanetWaterResult Decode(byte[] bytes, HomePlanetTerrainDeformation model, int revision, int erosionResolution)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > 16 * 1024 * 1024)
                throw new InvalidDataException("同期地表のサイズが不正です。");
            int cellCount = checked(6 * erosionResolution * erosionResolution);
            int limit = checked(128 + model.VertexCount * 12 + cellCount * 24);
            using var input = new MemoryStream(bytes, false);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var body = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (body.Length + read > limit) throw new InvalidDataException("同期地表の展開サイズが上限を超えています。");
                body.Write(buffer, 0, read);
            }
            byte[] raw = body.ToArray();
            int length = raw.Length - 32;
            if (length < 12) throw new InvalidDataException("同期地表が途中で終了しています。");
            using var sha = SHA256.Create();
            byte[] digest = sha.ComputeHash(raw, 0, length);
            for (int i = 0; i < digest.Length; i++)
                if (digest[i] != raw[length + i]) throw new InvalidDataException("同期地表が破損しています。");
            using var stream = new MemoryStream(raw, 0, length, false);
            using var reader = new BinaryReader(stream);
            if (reader.ReadInt32() != Magic || reader.ReadInt32() != model.VertexCount)
                throw new InvalidDataException("同期地表の形式または頂点数が不正です。");
            var generated = new float[model.VertexCount];
            for (int i = 0; i < generated.Length; i++) generated[i] = reader.ReadSingle();
            int editLength = reader.ReadInt32();
            if (editLength < 84 || editLength > 84 + model.VertexCount * 8)
                throw new InvalidDataException("同期整地データのサイズが不正です。");
            byte[] edits = reader.ReadBytes(editLength);
            HomePlanetWaterResult water = null;
            if (reader.ReadBoolean())
            {
                int count = reader.ReadInt32();
                if (count < 0 || count > cellCount) throw new InvalidDataException("同期する湖の個数が不正です。");
                var lakes = new List<HomePlanetLake>(count);
                for (int i = 0; i < count; i++)
                {
                    var lake = new HomePlanetLake { CellCount = reader.ReadInt32(), BottomHeight = reader.ReadSingle(),
                        SpillHeight = reader.ReadSingle(), WaterLevel = reader.ReadSingle() };
                    if (lake.CellCount < 0 || lake.CellCount > cellCount || !UnitHeight(lake.BottomHeight) ||
                        !UnitHeight(lake.SpillHeight) || !UnitHeight(lake.WaterLevel) || lake.BottomHeight > lake.SpillHeight)
                        throw new InvalidDataException("同期する湖の水位が不正です。");
                    lakes.Add(lake);
                }
                if (reader.ReadInt32() != cellCount) throw new InvalidDataException("同期する湖のセル数が不正です。");
                var indices = new int[cellCount];
                for (int i = 0; i < indices.Length; i++)
                {
                    indices[i] = reader.ReadInt32();
                    if (indices[i] < -1 || indices[i] >= count) throw new InvalidDataException("同期する湖の参照が不正です。");
                }
                water = new HomePlanetWaterResult { Lakes = lakes, LakeIndexPerCell = indices };
            }
            if (stream.Position != length) throw new InvalidDataException("同期地表の末尾に余分なデータがあります。");
            // 全ての検証が済むまで、モデルの生成地表・編集結果を書き換えない。
            model.DecodeSurface(edits, revision, generated);
            return water;
        }

        static bool UnitHeight(float value) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= -0.001f && value <= 1.001f;
    }
}
