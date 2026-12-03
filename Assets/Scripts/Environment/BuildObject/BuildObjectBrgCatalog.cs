using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SpaceCasino.PlanetEnvironment
{
    /// <summary>
    /// 建築オブジェクトのプレハブ資産を解析し、BRG で描くための「描画パーツ」に分解してキャッシュする。
    ///
    /// プレハブをインスタンス化せずに資産のまま読むので、実行時コストは初回の1回だけ。
    /// 惑星は回転しないので、ここで求めたルート基準のローカル行列は焼き込んでよい。
    /// </summary>
    public static class BuildObjectBrgCatalog
    {
        /// <summary>LOD 段の作り方。</summary>
        public enum LodMode
        {
            /// <summary>LODGroup があり、段ごとに別メッシュを持つ。</summary>
            Explicit = 0,

            /// <summary>LODGroup は無いが、メッシュ自身が Mesh LOD を持つ。</summary>
            MeshLod = 1,

            /// <summary>段が無い。打ち切り距離とフェードのみ。</summary>
            Single = 2
        }

        /// <summary>1回のドローコマンドに対応する描画単位。</summary>
        public struct Part
        {
            /// <summary>この描画単位が属する LOD 段。MeshLod / Single では常に 0。</summary>
            public int LevelIndex;

            public Mesh Mesh;
            public int SubMeshIndex;
            public Material Material;

            /// <summary>プレハブルート基準のローカル行列。</summary>
            public Matrix4x4 LocalMatrix;

            public ShadowCastingMode ShadowCastingMode;
            public bool ReceiveShadows;

            /// <summary>このメッシュが持つ Mesh LOD の段数。1 なら Mesh LOD 無し。</summary>
            public int MeshLodCount;
        }

        public sealed class Entry
        {
            public int DataIndex;
            public GameObject Prefab;

            /// <summary>BRG で描けるか。false のときは従来どおり GameObject 描画に任せる。</summary>
            public bool Supported;

            /// <summary>Supported が false のときの理由（ログ用）。</summary>
            public string UnsupportedReason;

            /// <summary>全 LOD 段を平坦化した描画単位。LevelIndex の昇順に並ぶ。</summary>
            public Part[] Parts;

            public int LevelCount;

            /// <summary>
            /// 段 i の境界距離を求めるための係数（= LODGroup.size / しきい値 i）。
            /// 実行時の境界距離 = この値 × lodBias × スケール ÷ (2 × tan(FOV/2))。
            /// LODGroup が無い場合は長さ1で 0（＝打ち切らない）。
            /// </summary>
            public float[] LevelSizeOverThreshold;

            /// <summary>ルート基準の外接球半径（視錐台カリング用）。</summary>
            public float BoundingRadius;

            /// <summary>ルート原点基準の高さ（LOD0 パーツの最上点 − 最下点）。地平線由来の消滅距離に使う。</summary>
            public float BoundingHeight;

            /// <summary>LOD 段の作り方。</summary>
            public LodMode Mode;
        }

        private static readonly Dictionary<int, Entry> s_Cache = new Dictionary<int, Entry>();
        private static readonly List<MeshRenderer> s_RendererBuffer = new List<MeshRenderer>();
        private const string VegetationVatKeyword = "_VEGETATION_VAT";
        private static readonly int s_VegetationVatEnabledId =
            Shader.PropertyToID("_VegetationVatEnabled");
        private static readonly int s_VegetationVatMaxDisplacementId =
            Shader.PropertyToID("_VegetationVatMaxDisplacement");

        /// <summary>DataIndex に対応するカタログを返す。初回のみ解析する。</summary>
        public static Entry Get(int dataIndex, GameObject prefab)
        {
            if (s_Cache.TryGetValue(dataIndex, out Entry cached))
            {
                return cached;
            }

            Entry entry = Build(dataIndex, prefab);
            s_Cache[dataIndex] = entry;
            return entry;
        }

        /// <summary>キャッシュを破棄する（エディタでプレハブを編集した後などに使う）。</summary>
        public static void ClearCache()
        {
            s_Cache.Clear();
        }

        private static Entry Build(int dataIndex, GameObject prefab)
        {
            Entry entry = new Entry
            {
                DataIndex = dataIndex,
                Prefab = prefab,
                Supported = false,
                UnsupportedReason = string.Empty,
                Parts = Array.Empty<Part>(),
                LevelCount = 0,
                LevelSizeOverThreshold = Array.Empty<float>(),
                BoundingRadius = 1f,
                BoundingHeight = 1f
            };

            if (prefab == null)
            {
                entry.UnsupportedReason = "プレハブが null";
                return entry;
            }

            // お絵描きキャンバスはインスタンスごとの RenderTexture を持つのでバッチできない
            if (prefab.GetComponentInChildren<PaintableCanvas>(true) != null)
            {
                entry.UnsupportedReason = "PaintableCanvas を持つ";
                return entry;
            }

            // スキンメッシュは BRG の対象外
            if (prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) != null)
            {
                entry.UnsupportedReason = "SkinnedMeshRenderer を持つ";
                return entry;
            }

            Matrix4x4 rootInverse = prefab.transform.worldToLocalMatrix;
            List<Part> parts = new List<Part>();
            List<float> levelFactors = new List<float>();

            LODGroup lodGroup = prefab.GetComponentInChildren<LODGroup>(true);
            if (lodGroup != null)
            {
                LOD[] lods = lodGroup.GetLODs();
                float size = Mathf.Max(0.0001f, lodGroup.size);
                for (int i = 0; i < lods.Length; i++)
                {
                    float threshold = Mathf.Max(0.0001f, lods[i].screenRelativeTransitionHeight);
                    levelFactors.Add(size / threshold);
                    AppendRenderers(lods[i].renderers, i, rootInverse, parts);
                }

                entry.LevelCount = lods.Length;
            }
            else
            {
                s_RendererBuffer.Clear();
                prefab.GetComponentsInChildren(true, s_RendererBuffer);
                AppendRenderers(s_RendererBuffer, 0, rootInverse, parts);

                levelFactors.Add(0f);
                entry.LevelCount = 1;
            }

            if (parts.Count == 0)
            {
                entry.UnsupportedReason = "MeshRenderer が1つも無い";
                return entry;
            }

            entry.Parts = parts.ToArray();
            entry.LevelSizeOverThreshold = levelFactors.ToArray();
            entry.BoundingRadius = CalculateBoundingRadius(entry.Parts);
            entry.BoundingHeight = CalculateBoundingHeight(entry.Parts);

            // モードを決める。
            // LODGroup があれば段ごとに別メッシュ（Explicit）。
            // 無い場合、メッシュ自身が Mesh LOD を持っていればそれを段として使う（MeshLod）。
            // ⚠️ Unity の Mesh LOD 生成には約256〜350三角形の下限があり、
            //    草・小物には段が作られない（lodCount == 1）。その場合は Single。
            if (lodGroup != null)
            {
                entry.Mode = LodMode.Explicit;
            }
            else
            {
                int maxMeshLod = 1;
                for (int i = 0; i < entry.Parts.Length; i++)
                {
                    maxMeshLod = Mathf.Max(maxMeshLod, entry.Parts[i].MeshLodCount);
                }

                if (maxMeshLod > 1)
                {
                    entry.Mode = LodMode.MeshLod;
                    entry.LevelCount = Mathf.Min(maxMeshLod, BuildObjectBrgCullJob.MaxLodLevels);
                }
                else
                {
                    entry.Mode = LodMode.Single;
                    entry.LevelCount = 1;
                }
            }

            entry.Supported = true;
            return entry;
        }

        private static void AppendRenderers(
            IReadOnlyList<Renderer> renderers, int levelIndex, Matrix4x4 rootInverse, List<Part> parts)
        {
            if (renderers == null)
            {
                return;
            }

            for (int i = 0; i < renderers.Count; i++)
            {
                // ⚠️ Renderer 型でまとめて拾ってはいけない。
                // 全プレハブが設置エフェクト用の VFXRenderer を持っており、
                // それを描画パーツに含めると BRG 側で不正なメッシュ参照になる。
                MeshRenderer meshRenderer = renderers[i] as MeshRenderer;
                AppendRenderer(meshRenderer, levelIndex, rootInverse, parts);
            }
        }

        private static void AppendRenderers(
            IReadOnlyList<MeshRenderer> renderers, int levelIndex, Matrix4x4 rootInverse, List<Part> parts)
        {
            if (renderers == null)
            {
                return;
            }

            for (int i = 0; i < renderers.Count; i++)
            {
                AppendRenderer(renderers[i], levelIndex, rootInverse, parts);
            }
        }

        private static void AppendRenderer(
            MeshRenderer meshRenderer, int levelIndex, Matrix4x4 rootInverse, List<Part> parts)
        {
            if (meshRenderer == null)
            {
                return;
            }

            if (!meshRenderer.TryGetComponent<MeshFilter>(out MeshFilter meshFilter))
            {
                return;
            }

            Mesh mesh = meshFilter.sharedMesh;
            if (mesh == null)
            {
                return;
            }

            Material[] materials = meshRenderer.sharedMaterials;
            if (materials == null)
            {
                return;
            }

            int subMeshCount = Mathf.Min(mesh.subMeshCount, materials.Length);
            Matrix4x4 localMatrix = rootInverse * meshRenderer.transform.localToWorldMatrix;

            for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
            {
                if (materials[subMesh] == null)
                {
                    continue;
                }

                parts.Add(new Part
                {
                    LevelIndex = levelIndex,
                    Mesh = mesh,
                    SubMeshIndex = subMesh,
                    Material = materials[subMesh],
                    LocalMatrix = localMatrix,
                    ShadowCastingMode = meshRenderer.shadowCastingMode,
                    ReceiveShadows = meshRenderer.receiveShadows,
                    MeshLodCount = Mathf.Max(1, mesh.lodCount)
                });
            }
        }

        /// <summary>最上段（LOD0）のパーツから、ルート原点を中心とする外接球半径を求める。</summary>
        private static float CalculateBoundingRadius(Part[] parts)
        {
            float maxSqr = 0f;
            float maxVatMargin = 0f;
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].LevelIndex != 0 || parts[i].Mesh == null)
                {
                    continue;
                }

                Bounds local = parts[i].Mesh.bounds;
                Matrix4x4 matrix = parts[i].LocalMatrix;
                Vector3 center = local.center;
                Vector3 extents = local.extents;

                // AABB の8頂点をルート空間へ移してから原点からの最大距離を取る
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 point = center + new Vector3(
                        ((corner & 1) != 0) ? extents.x : -extents.x,
                        ((corner & 2) != 0) ? extents.y : -extents.y,
                        ((corner & 4) != 0) ? extents.z : -extents.z);
                    maxSqr = Mathf.Max(maxSqr, matrix.MultiplyPoint3x4(point).sqrMagnitude);
                }

                maxVatMargin = Mathf.Max(maxVatMargin, CalculateVatMargin(parts[i]));
            }

            float baseRadius = maxSqr > 0f ? Mathf.Sqrt(maxSqr) : 1f;
            return baseRadius + maxVatMargin;
        }

        /// <summary>焼き込みアニメーションで増える外接球半径をルート空間へ換算する。</summary>
        private static float CalculateVatMargin(Part part)
        {
            Material material = part.Material;
            if (material == null
                || !material.IsKeywordEnabled(VegetationVatKeyword)
                || !material.HasProperty(s_VegetationVatEnabledId)
                || !material.HasProperty(s_VegetationVatMaxDisplacementId)
                || material.GetFloat(s_VegetationVatEnabledId) < 0.5f)
            {
                return 0f;
            }

            float displacement = Mathf.Max(0f, material.GetFloat(s_VegetationVatMaxDisplacementId));
            Matrix4x4 matrix = part.LocalMatrix;
            float maxAxisScale = Mathf.Max(
                new Vector3(matrix.m00, matrix.m10, matrix.m20).magnitude,
                new Vector3(matrix.m01, matrix.m11, matrix.m21).magnitude,
                new Vector3(matrix.m02, matrix.m12, matrix.m22).magnitude);
            return displacement * maxAxisScale;
        }

        /// <summary>
        /// 最上段（LOD0）のパーツから、ルート原点基準の高さ（Y の最大 − 最小）を求める。
        /// 地平線由来の消滅距離は「対象の高さ」で決まるので、外接球半径ではなくこの値を使う。
        /// </summary>
        private static float CalculateBoundingHeight(Part[] parts)
        {
            float minY = float.MaxValue;
            float maxY = float.MinValue;
            bool hasAny = false;

            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].LevelIndex != 0 || parts[i].Mesh == null)
                {
                    continue;
                }

                Bounds local = parts[i].Mesh.bounds;
                Matrix4x4 matrix = parts[i].LocalMatrix;
                Vector3 center = local.center;
                Vector3 extents = local.extents;

                // AABB の8頂点をルート空間へ移してから Y の範囲を取る
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 point = center + new Vector3(
                        ((corner & 1) != 0) ? extents.x : -extents.x,
                        ((corner & 2) != 0) ? extents.y : -extents.y,
                        ((corner & 4) != 0) ? extents.z : -extents.z);
                    float y = matrix.MultiplyPoint3x4(point).y;
                    minY = Mathf.Min(minY, y);
                    maxY = Mathf.Max(maxY, y);
                    hasAny = true;
                }
            }

            return hasAny ? Mathf.Max(0.1f, maxY - minY) : 0.1f;
        }
    }
}
