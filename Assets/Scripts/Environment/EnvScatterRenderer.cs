using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace SpaceCasino.PlanetEnvironment
{
    /// <summary>ジョブへ渡す散布インスタンス1個ぶんの姿勢。</summary>
    internal struct EnvScatterSourceInstance
    {
        public Vector3 Position;
        public Quaternion Rotation;
        public float Scale;
    }

    /// <summary>ソース配列上の連続レンジ。視錐台カリングと間引きの単位。</summary>
    internal struct EnvScatterBatchRange
    {
        public int Start;
        public int Count;
    }

    /// <summary>
    /// BRG が読むインスタンス行列。float3x4（48バイト）で持つ。
    /// 列優先で c0/c1/c2 が回転＋スケール、c3 が平行移動。
    /// </summary>
    internal struct EnvScatterPackedMatrix
    {
        public float c0x, c0y, c0z;
        public float c1x, c1y, c1z;
        public float c2x, c2y, c2z;
        public float c3x, c3y, c3z;

        public static EnvScatterPackedMatrix From(Matrix4x4 m)
        {
            EnvScatterPackedMatrix p;
            p.c0x = m.m00; p.c0y = m.m10; p.c0z = m.m20;
            p.c1x = m.m01; p.c1y = m.m11; p.c1z = m.m21;
            p.c2x = m.m02; p.c2y = m.m12; p.c2z = m.m22;
            p.c3x = m.m03; p.c3y = m.m13; p.c3z = m.m23;
            return p;
        }
    }

    /// <summary>
    /// バッチ単位に「視錐台に入っているか」と「距離帯で間引いた可視インスタンス」を求めるジョブ。
    ///
    /// 各バッチの出力先は自分のソースレンジの先頭からなので、バッチ間で書き込みが衝突しない。
    /// </summary>
    [BurstCompile]
    internal struct EnvScatterCullJob : IJobParallelFor
    {
        /// <summary>1バッチが持てる Mesh LOD 段数の上限。</summary>
        public const int MaxLodLevels = 8;

        /// <summary>完全表示のフェード値。0 にすると全クリップされるので使わないこと。</summary>
        public const int FullyVisibleFade = 127;

        // ⚠️ 属性は必ず完全修飾すること。
        // このプロジェクトは Assets/Scripts/Utility/ReadOnlyAttribute.cs で
        // **グローバル名前空間に** PropertyAttribute 派生の ReadOnlyAttribute を宣言している。
        // 素の [ReadOnly] と書くとグローバル側が優先され、NativeArray が ReadWrite 扱いになり、
        // IJobParallelFor の添字制限に引っかかって Editor で IndexOutOfRangeException になる。
        // コンパイルは通るので気付きにくい。
        [Unity.Collections.ReadOnly] public NativeArray<EnvScatterSourceInstance> Source;
        [Unity.Collections.ReadOnly] public NativeArray<EnvScatterBatchRange> Ranges;
        [Unity.Collections.ReadOnly] public NativeArray<Vector3> BoundsCenter;
        [Unity.Collections.ReadOnly] public NativeArray<Vector3> BoundsExtents;

        /// <summary>バッチが属するグループのメッシュ LOD 段数。1なら Mesh LOD 無し。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<int> BatchLodCount;

        /// <summary>バッチごとの対象高さ（m、スケール適用後）。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<float> BatchHeight;

        /// <summary>視錐台平面。xyz = 法線、w = 距離。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<Vector4> Planes;

        /// <summary>スプリットごとの平面レンジ。Camera ビューなら1本、影なら分割数ぶん。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<EnvScatterBatchRange> SplitPlanes;

        // バッチごとの書き込み先は互いに重ならないので ParallelFor の制限を外す。
        // 出力領域はソースレンジの2倍（LOD 境界で同じ個体を2回出すため）。
        [NativeDisableParallelForRestriction] public NativeArray<int> VisibleInstances;
        [NativeDisableParallelForRestriction] public NativeArray<int> LodCounts;
        [NativeDisableParallelForRestriction] public NativeArray<int> LodOffsets;

        [Unity.Collections.WriteOnly] public NativeArray<int> SplitMasks;

        public Vector3 CameraPosition;

        // 草・クリスタルの間引き境界（m）
        public float FullDistance;
        public float HalfDistance;
        public float QuarterDistance;
        public float SparseDistance;
        public int SparseStride;
        public float ThinningFadeWidth;

        // 樹木の Mesh LOD
        public float TreeLodStartDistance;
        public float TreeLodStepDistance;
        public float TreeLodTransitionWidth;

        /// <summary>遠景モードのときだけ 1 より大きい。草・クリスタルを一律で間引く。</summary>
        public int ForcedStride;

        public bool IsFarMode;

        // 地平線由来の間引き境界スケール
        /// <summary>惑星半径（m）。0 以下なら地平線スケールを使わない（従来どおりの定数境界）。</summary>
        public float PlanetRadius;

        /// <summary>カメラの地表からの高さ（m）。</summary>
        public float CameraHeight;

        /// <summary>地平線距離に掛ける余裕。大きいほど遠くまで描く。</summary>
        public float HorizonMargin;

        /// <summary>間引き境界の定数がちょうど合う基準の地平線距離（m）。</summary>
        public float ReferenceDeathDistance;

        /// <summary>間引き境界の倍率の下限。</summary>
        public float ThinScaleMin;

        /// <summary>間引き境界の倍率の上限。</summary>
        public float ThinScaleMax;

        public void Execute(int index)
        {
            int lodBase = index * MaxLodLevels;
            for (int l = 0; l < MaxLodLevels; l++)
            {
                LodCounts[lodBase + l] = 0;
                LodOffsets[lodBase + l] = 0;
            }

            SplitMasks[index] = 0;

            EnvScatterBatchRange range = Ranges[index];
            if (range.Count <= 0)
            {
                return;
            }

            // スプリットごとに AABB を視錐台判定してビットを立てる。
            // Camera ビューはスプリット1本なのでマスクは 1 になる。
            Vector3 center = BoundsCenter[index];
            Vector3 extents = BoundsExtents[index];
            int mask = 0;
            for (int s = 0; s < SplitPlanes.Length; s++)
            {
                EnvScatterBatchRange planeRange = SplitPlanes[s];
                bool inside = true;
                for (int p = 0; p < planeRange.Count; p++)
                {
                    Vector4 plane = Planes[planeRange.Start + p];
                    float distance =
                        (plane.x * center.x)
                        + (plane.y * center.y)
                        + (plane.z * center.z)
                        + plane.w;
                    float radius =
                        (Mathf.Abs(plane.x) * extents.x)
                        + (Mathf.Abs(plane.y) * extents.y)
                        + (Mathf.Abs(plane.z) * extents.z);
                    if (distance + radius < 0f)
                    {
                        inside = false;
                        break;
                    }
                }

                if (inside)
                {
                    mask |= 1 << s;
                }
            }

            if (mask == 0)
            {
                return;
            }

            SplitMasks[index] = mask;

            int lodCount = Mathf.Clamp(BatchLodCount[index], 1, MaxLodLevels);

            // このバッチの対象高さから間引き境界の倍率を1回だけ求める。
            float thinScale = CalculateThinScale(BatchHeight[index]);
            int end = range.Start + range.Count;

            // パス1: LOD 段ごとの個数を数える
            for (int i = range.Start; i < end; i++)
            {
                Resolve(i, lodCount, thinScale, out int lodA, out int fadeA, out int lodB, out int fadeB);
                if (lodA >= 0)
                {
                    LodCounts[lodBase + lodA]++;
                }

                if (lodB >= 0)
                {
                    LodCounts[lodBase + lodB]++;
                }
            }

            // パス2: バッチの出力領域（ソースレンジの2倍）に段ごとの先頭を割り付ける
            int cursor = range.Start * 2;
            for (int l = 0; l < MaxLodLevels; l++)
            {
                LodOffsets[lodBase + l] = cursor;
                cursor += LodCounts[lodBase + l];
            }

            // パス3: 段ごとに詰める。
            // 段ごとに走査し直すのは、書き込みカーソルを8本持たずに済ませるため。
            // 草・クリスタルは lodCount == 1 なので1周で終わる。
            for (int l = 0; l < lodCount; l++)
            {
                int write = LodOffsets[lodBase + l];
                for (int i = range.Start; i < end; i++)
                {
                    Resolve(i, lodCount, thinScale, out int lodA, out int fadeA, out int lodB, out int fadeB);
                    if (lodA == l)
                    {
                        VisibleInstances[write] = Pack(i, fadeA);
                        write++;
                    }
                    else if (lodB == l)
                    {
                        VisibleInstances[write] = Pack(i, fadeB);
                        write++;
                    }
                }
            }
        }

        /// <summary>
        /// 可視インスタンス添字を作る。
        /// 下位24bitが添字、上位8bitが符号付きのフェード係数。
        /// 負の値は算術シフトで復元されるので、そのまま左シフトしてよい。
        /// </summary>
        private static int Pack(int instanceIndex, int fade)
        {
            return (fade << 24) | (instanceIndex & 0x00FFFFFF);
        }

        /// <summary>
        /// 1個体について「どの LOD 段に、どのフェード値で出すか」を決める。
        /// 出さない場合は lod に -1 を返す。lodB は LOD 境界のクロスフェードでのみ使う。
        /// </summary>
        private void Resolve(
            int i, int lodCount, float thinScale,
            out int lodA, out int fadeA, out int lodB, out int fadeB)
        {
            lodA = -1;
            fadeA = FullyVisibleFade;
            lodB = -1;
            fadeB = FullyVisibleFade;

            EnvScatterSourceInstance instance = Source[i];
            float dx = instance.Position.x - CameraPosition.x;
            float dy = instance.Position.y - CameraPosition.y;
            float dz = instance.Position.z - CameraPosition.z;
            float distance = Mathf.Sqrt((dx * dx) + (dy * dy) + (dz * dz));

            if (lodCount > 1)
            {
                ResolveTree(distance, lodCount, thinScale, out lodA, out fadeA, out lodB, out fadeB);
                return;
            }

            ResolveThinned(i, distance, thinScale, out lodA, out fadeA);
        }

        /// <summary>惑星の曲率から「この高さの物が地平線に隠れる距離」を求め、間引き境界の倍率にする。</summary>
        private float CalculateThinScale(float objectHeight)
        {
            if (PlanetRadius <= 0f || ReferenceDeathDistance <= 0f)
            {
                return 1f;
            }

            float camH = Mathf.Max(0f, CameraHeight);
            float objH = Mathf.Max(0.01f, objectHeight);
            float horizonEye = Mathf.Sqrt(Mathf.Max(0f,
                ((PlanetRadius + camH) * (PlanetRadius + camH)) - (PlanetRadius * PlanetRadius)));
            float horizonObj = Mathf.Sqrt(Mathf.Max(0f,
                ((PlanetRadius + objH) * (PlanetRadius + objH)) - (PlanetRadius * PlanetRadius)));
            float death = (horizonEye + horizonObj) * HorizonMargin;
            return Mathf.Clamp(death / ReferenceDeathDistance, ThinScaleMin, ThinScaleMax);
        }

        /// <summary>
        /// Mesh LOD を持つ樹木。間引かず、距離で段を選び、境界でクロスフェードする。
        /// </summary>
        private void ResolveTree(
            float distance, int lodCount, float thinScale,
            out int lodA, out int fadeA, out int lodB, out int fadeB)
        {
            lodA = -1;
            fadeA = FullyVisibleFade;
            lodB = -1;
            fadeB = FullyVisibleFade;

            if (IsFarMode)
            {
                // 遠景は全個体を最下段で描く（間引きもスケール補正もしない）
                lodA = lodCount - 1;
                return;
            }

            if (distance >= SparseDistance * thinScale)
            {
                return;
            }

            float step = Mathf.Max(0.01f, TreeLodStepDistance);
            int level = Mathf.Clamp(
                Mathf.FloorToInt((distance - TreeLodStartDistance) / step), 0, lodCount - 1);
            lodA = level;

            if (level >= lodCount - 1 || TreeLodTransitionWidth <= 0f)
            {
                return;
            }

            // 次の境界までの距離が遷移幅を切ったらクロスフェードに入る
            float nextBoundary = TreeLodStartDistance + ((level + 1) * step);
            float toBoundary = nextBoundary - distance;
            if (toBoundary >= TreeLodTransitionWidth)
            {
                return;
            }

            float t = Mathf.Clamp01(1f - (toBoundary / TreeLodTransitionWidth));
            int magnitude = Mathf.Clamp(
                Mathf.RoundToInt((1f - t) * FullyVisibleFade), 1, FullyVisibleFade);

            // magnitude が上限のままなら次段は1画素も残らないので出さない
            if (magnitude >= FullyVisibleFade)
            {
                return;
            }

            fadeA = magnitude;
            lodB = level + 1;
            fadeB = -magnitude;
        }

        /// <summary>
        /// Mesh LOD を持たない草・クリスタル。間引きは維持し、消える手前で薄くする。
        /// </summary>
        private void ResolveThinned(
            int i, float distance, float thinScale, out int lodA, out int fadeA)
        {
            lodA = -1;
            fadeA = FullyVisibleFade;

            if (IsFarMode)
            {
                if (ForcedStride > 1 && (i % ForcedStride) != 0)
                {
                    return;
                }

                lodA = 0;
                return;
            }

            // この個体が「消える距離」。従来の帯ごとの stride 判定と等価。
            // i が奇数        → FullDistance で消える（stride 2 に落ちた時点で外れる）
            // i%2==0, i%4!=0  → HalfDistance で消える
            // i%4==0, i%S!=0  → QuarterDistance で消える
            // i%S==0          → SparseDistance で消える
            // 各境界には対象の見かけの大きさ由来の倍率 thinScale を掛ける。
            // 小さい物ほど早く、大きい物ほど遅く消える。
            float deathDistance;
            if ((i & 1) != 0)
            {
                deathDistance = FullDistance * thinScale;
            }
            else if ((i & 3) != 0)
            {
                deathDistance = HalfDistance * thinScale;
            }
            else if (SparseStride > 1 && (i % SparseStride) != 0)
            {
                deathDistance = QuarterDistance * thinScale;
            }
            else
            {
                deathDistance = SparseDistance * thinScale;
            }

            if (distance >= deathDistance)
            {
                return;
            }

            lodA = 0;

            if (ThinningFadeWidth <= 0f)
            {
                return;
            }

            float fadeStart = deathDistance - ThinningFadeWidth;
            if (distance <= fadeStart)
            {
                return;
            }

            float t = Mathf.Clamp01((distance - fadeStart) / ThinningFadeWidth);
            fadeA = Mathf.Clamp(
                Mathf.RoundToInt((1f - t) * FullyVisibleFade), 1, FullyVisibleFade);
        }
    }

    /// <summary>
    /// EnvScatterFieldSO の内容を BatchRendererGroup で描画する。
    /// GameObject を作らずに数万個の環境装飾を出すためのコンポーネント。
    ///
    /// 行列は GraphicsBuffer に常駐させ、毎フレームは Burst ジョブで
    /// 「どのインスタンスを描くか」だけを決めてドローコマンドを組み立てる。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class EnvScatterRenderer : MonoBehaviour
    {
        /// <summary>BRG のインスタンスバッファ先頭に置くゼロ領域のバイト数（BRG の慣例）。</summary>
        private const int HeaderBytes = 64;

        /// <summary>float3x4 のバイト数。</summary>
        private const int PackedMatrixBytes = 48;

        [SerializeField] private EnvScatterFieldSO m_Field;

        [Tooltip("描画に使うレイヤー。カメラのカリングマスクに含まれている必要がある。")]
        [SerializeField] private int m_RenderLayer;

        [Tooltip("影を受けるか。")]
        [SerializeField] private bool m_ReceiveShadows = true;

        [Header("惑星")]
        [Tooltip("惑星の実半径（m）。カメラから地表までの距離を出すのに使う。"
            + "SO の BoundsRadius は描画用の余裕を含むので別に持つ。")]
        [SerializeField, Min(1f)] private float m_PlanetRadius = 100f;

        [Header("近景の距離LOD")]
        [Tooltip("この距離までは全数描画する（m）。")]
        [SerializeField, Min(0f)] private float m_FullDistance = 20f;

        [Tooltip("この距離までは 1/2 に間引く（m）。")]
        [SerializeField, Min(0f)] private float m_HalfDistance = 32f;

        [Tooltip("この距離までは 1/4 に間引く（m）。")]
        [SerializeField, Min(0f)] private float m_QuarterDistance = 45f;

        [Tooltip("この距離までは SparseStride 個に1個へ間引く（m）。これを超えたら描画しない。")]
        [SerializeField, Min(0f)] private float m_SparseDistance = 90f;

        [Tooltip("疎帯の間引き間隔。2の累乗にすること。"
            + "近づくほど個体が増えるだけになるのでチラつかない。")]
        [SerializeField, Min(1)] private int m_SparseStride = 8;

        [Tooltip("セクタの最短距離がこれを超えたら影を落とさない（m）。0以下なら打ち切らない。")]
        [SerializeField, Min(0f)] private float m_ShadowDistance = 80f;

        [Header("遠景モード")]
        [Tooltip("カメラから惑星地表までの距離がこれを超えたら遠景モードに入る（m）。"
            + "セクタを畳んでグループ単位の1バッチで発行する。")]
        [SerializeField, Min(0f)] private float m_FarModeDistance = 60f;

        [Tooltip("遠景モードを抜けるときのヒステリシス（m）。境界での往復を防ぐ。")]
        [SerializeField, Min(0f)] private float m_FarModeHysteresis = 5f;

        [Tooltip("遠景モードの間引き間隔。2の累乗にすること。")]
        [SerializeField, Min(1)] private int m_FarStride = 8;

        [Tooltip("遠景モードで間引いたぶんスケールを大きくして被覆面積を保つ割合。"
            + "1で完全補正（√Stride 倍）、0で補正しない。")]
        [SerializeField, Range(0f, 1f)] private float m_FarAreaCompensation = 1f;

        [Header("フェード（草・クリスタル）")]
        [Tooltip("間引きで消える個体が、消える距離の手前から薄くなり始める幅（m）。"
            + "0にするとパツンと消える。")]
        [SerializeField, Min(0f)] private float m_ThinningFadeWidth = 3f;

        [Header("見かけの大きさ（地平線）による間引きスケール")]
        [Tooltip("間引き境界を対象の高さと惑星の曲率でスケールさせる。false で従来どおりの固定距離になる。")]
        [SerializeField] private bool m_EnableHorizonThinScale = true;

        [Tooltip("地平線距離に掛ける余裕。大きいほど遠くまで描く。")]
        [SerializeField, Min(1f)] private float m_HorizonMargin = 1.15f;

        [Tooltip("間引き境界の定数がちょうど合う基準の地平線距離（m）。ここを基準に倍率を出す。")]
        [SerializeField, Min(1f)] private float m_ReferenceDeathDistance = 40f;

        [Tooltip("間引き境界の倍率の下限・上限。")]
        [SerializeField, Min(0.05f)] private float m_ThinScaleMin = 0.5f;
        [SerializeField, Min(0.05f)] private float m_ThinScaleMax = 2.5f;

        [Header("Mesh LOD（樹木）")]
        [Tooltip("この距離から LOD を1段ずつ落とし始める（m）。")]
        [SerializeField, Min(0f)] private float m_TreeLodStartDistance = 12f;

        [Tooltip("LOD を1段落とすごとの距離（m）。")]
        [SerializeField, Min(0.1f)] private float m_TreeLodStepDistance = 9f;

        [Tooltip("LOD 境界の手前でクロスフェードする幅（m）。0にするとパツンと切り替わる。")]
        [SerializeField, Min(0f)] private float m_TreeLodTransitionWidth = 2.5f;

        /// <summary>
        /// セクタ分割数（経度16 × 極からの弧長4 = 64）。
        ///
        /// ⚠️ 緯度で3分割してもほとんど意味が無い。緑化は緯度26.5度以上の極冠に
        /// 集中しているので、24セクタのうち実際に使われたのは9個だけだった。
        /// **極からの弧長で切る**と冠部が同心の帯に分かれて実際にカリングが効く。
        /// </summary>
        private const int LongitudeSectors = 16;
        private const int ArcSectors = 4;

        /// <summary>弧長帯の境界（極からの距離・m）。最後の帯はそれ以遠すべて。</summary>
        private static readonly float[] ArcBands = { 40f, 70f, 95f };

        // ---- BRG ----

        private BatchRendererGroup m_Brg;
        private GraphicsBuffer m_InstanceBuffer;

        /// <summary>通常行列を指すバッチ。</summary>
        private BatchID m_NormalBatchID;

        /// <summary>遠景用（スケール補正済み）行列を指すバッチ。</summary>
        private BatchID m_FarBatchID;

        private bool m_HasBatches;

        /// <summary>グループごとに登録したメッシュ ID。</summary>
        private BatchMeshID[] m_GroupMeshID = Array.Empty<BatchMeshID>();

        /// <summary>グループ×サブメッシュごとに登録したマテリアル ID。</summary>
        private BatchMaterialID[][] m_GroupMaterialID = Array.Empty<BatchMaterialID[]>();

        private int[] m_GroupSubMeshCount = Array.Empty<int>();
        private bool[] m_GroupCastShadows = Array.Empty<bool>();

        /// <summary>グループのメッシュが持つ Mesh LOD 段数。1なら Mesh LOD 無し。</summary>
        private int[] m_GroupLodCount = Array.Empty<int>();

        private readonly List<Mesh> m_RegisteredMeshes = new List<Mesh>();
        private readonly List<Material> m_RegisteredMaterials = new List<Material>();

        // ---- インスタンスデータ ----

        /// <summary>
        /// 全インスタンスの姿勢。グループ順、グループ内はセクタ順に並べる。
        /// こうするとセクタバッチもグループ全体も連続レンジになるので、
        /// 近景（セクタ単位）と遠景（グループ単位）で同じ添字空間を使い回せる。
        /// </summary>
        private NativeArray<EnvScatterSourceInstance> m_Source;

        private NativeArray<EnvScatterBatchRange> m_SectorRanges;
        private NativeArray<Vector3> m_SectorBoundsCenter;
        private NativeArray<Vector3> m_SectorBoundsExtents;
        private NativeArray<int> m_SectorSplitMask;
        private NativeArray<int> m_SectorBatchLodCount;

        /// <summary>セクタバッチごとの対象高さ（m、最大スケール適用後）。間引き境界の倍率に使う。</summary>
        private NativeArray<float> m_SectorBatchHeight;

        /// <summary>セクタバッチ × LOD段 の可視数と出力先。長さは バッチ数 × MaxLodLevels。</summary>
        private NativeArray<int> m_SectorLodCounts;
        private NativeArray<int> m_SectorLodOffsets;

        private NativeArray<EnvScatterBatchRange> m_GroupRanges;
        private NativeArray<Vector3> m_GroupBoundsCenter;
        private NativeArray<Vector3> m_GroupBoundsExtents;
        private NativeArray<int> m_GroupSplitMask;
        private NativeArray<int> m_GroupBatchLodCount;

        /// <summary>グループバッチごとの対象高さ（m、最大スケール適用後）。間引き境界の倍率に使う。</summary>
        private NativeArray<float> m_GroupBatchHeight;

        private NativeArray<int> m_GroupLodCounts;
        private NativeArray<int> m_GroupLodOffsets;

        /// <summary>ジョブが詰めた可視インスタンス添字。Source と同じ添字空間を使う。</summary>
        private NativeArray<int> m_VisibleInstances;

        /// <summary>セクタバッチが属するグループ番号。</summary>
        private int[] m_SectorGroupIndex = Array.Empty<int>();
        private int[] m_SectorShadowLightIndex = Array.Empty<int>();

        /// <summary>グループバッチ（遠景モード用）が属するグループ番号。</summary>
        private int[] m_GroupBatchGroupIndex = Array.Empty<int>();

        /// <summary>惑星全体を覆う AABB。SetGlobalBounds と遠景モードの判定に使う。</summary>
        private Bounds m_PlanetBounds;

        private bool m_IsBuilt;
        private bool m_IsFarMode;

        /// <summary>直近の Camera ビューで求めたカメラ地表高（m、検証用）。</summary>
        private float m_LastSurfaceDistance;

        /// <summary>バッファに焼いた遠景スケール倍率。品質変更で変わったら焼き直す。</summary>
        private float m_UploadedFarScale = -1f;

        public EnvScatterFieldSO Field => m_Field;


        /// <summary>描画対象のインスタンス総数を返す（検証用）。</summary>
        public int BuiltInstanceCount => m_Source.IsCreated ? m_Source.Length : 0;

        /// <summary>直近のカリングで実際に発行したインスタンス数（検証用）。</summary>
        public int LastSubmittedInstanceCount { get; private set; }

        /// <summary>直近のカリングで発行したドローコマンド数（検証用）。</summary>
        public int LastDrawCommandCount { get; private set; }

        /// <summary>直近のカリングが遠景モードだったか（検証用）。</summary>
        public bool IsFarMode => m_IsFarMode;

        /// <summary>直近の Camera ビューで求めたカメラ地表高（m、検証用）。</summary>
        public float LastSurfaceDistance => m_LastSurfaceDistance;

        private void OnEnable()
        {
            Build();
        }

        private void OnDisable()
        {
            Teardown();
        }

        private void OnDestroy()
        {
            // アセンブリリロードやシーン破棄で OnDisable が来ないケースの保険
            Teardown();
        }

        private void OnValidate()
        {
            // インスペクタで SO を差し替えたら次に作り直す
            m_IsBuilt = false;
        }

        /// <summary>エディタツールが SO を焼き直したあとに呼ぶ。</summary>
        public void Rebuild()
        {
            Teardown();
            Build();
        }

        // ─────────────────────────────────────────────
        // 構築と破棄
        // ─────────────────────────────────────────────

        private void Teardown()
        {
            if (m_Brg != null)
            {
                if (m_HasBatches)
                {
                    m_Brg.RemoveBatch(m_NormalBatchID);
                    m_Brg.RemoveBatch(m_FarBatchID);
                    m_HasBatches = false;
                }

                // メッシュ／マテリアルの登録解除は Dispose がまとめて行う
                m_Brg.Dispose();
                m_Brg = null;
            }

            m_RegisteredMeshes.Clear();
            m_RegisteredMaterials.Clear();

            if (m_InstanceBuffer != null)
            {
                m_InstanceBuffer.Dispose();
                m_InstanceBuffer = null;
            }

            DisposeIfCreated(ref m_Source);
            DisposeIfCreated(ref m_SectorRanges);
            DisposeIfCreated(ref m_SectorBoundsCenter);
            DisposeIfCreated(ref m_SectorBoundsExtents);
            DisposeIfCreated(ref m_SectorSplitMask);
            DisposeIfCreated(ref m_SectorBatchLodCount);
            DisposeIfCreated(ref m_SectorBatchHeight);
            DisposeIfCreated(ref m_SectorLodCounts);
            DisposeIfCreated(ref m_SectorLodOffsets);
            DisposeIfCreated(ref m_GroupRanges);
            DisposeIfCreated(ref m_GroupBoundsCenter);
            DisposeIfCreated(ref m_GroupBoundsExtents);
            DisposeIfCreated(ref m_GroupSplitMask);
            DisposeIfCreated(ref m_GroupBatchLodCount);
            DisposeIfCreated(ref m_GroupBatchHeight);
            DisposeIfCreated(ref m_GroupLodCounts);
            DisposeIfCreated(ref m_GroupLodOffsets);
            DisposeIfCreated(ref m_VisibleInstances);

            m_GroupMeshID = Array.Empty<BatchMeshID>();
            m_GroupMaterialID = Array.Empty<BatchMaterialID[]>();
            m_GroupSubMeshCount = Array.Empty<int>();
            m_GroupCastShadows = Array.Empty<bool>();
            m_GroupLodCount = Array.Empty<int>();
            m_SectorGroupIndex = Array.Empty<int>();
            m_SectorShadowLightIndex = Array.Empty<int>();
            m_GroupBatchGroupIndex = Array.Empty<int>();

            m_UploadedFarScale = -1f;
            m_IsBuilt = false;
        }

        private static void DisposeIfCreated<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated)
            {
                array.Dispose();
            }
        }

        private void Build()
        {
            // 描画デバイスのない検証起動ではGPU資源を作らない。通常描画の構築経路は維持する。
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                return;
            }

            m_IsBuilt = true;

            if (m_Field == null)
            {
                return;
            }

            m_PlanetBounds = new Bounds(
                m_Field.Center, Vector3.one * (m_Field.BoundsRadius * 2f));

            if (!BuildInstanceData())
            {
                return;
            }

            m_Brg = new BatchRendererGroup(OnPerformCulling, IntPtr.Zero);
            m_Brg.SetGlobalBounds(m_PlanetBounds);

            RegisterMeshesAndMaterials();
            UploadInstanceBuffer(CalculateFarScale());
            AddBatches();
        }

        /// <summary>SO の内容をセクタ順に並べ替え、バッチのレンジと AABB を作る。</summary>
        private bool BuildInstanceData()
        {
            int sectorCount = LongitudeSectors * ArcSectors
                * HomePlanet.HomePlanetUniformLight.ShadowSectorCount;
            IReadOnlyList<EnvScatterFieldSO.Group> groups = m_Field.Groups;

            List<EnvScatterSourceInstance> source = new List<EnvScatterSourceInstance>();
            List<EnvScatterBatchRange> sectorRanges = new List<EnvScatterBatchRange>();
            List<Vector3> sectorCenters = new List<Vector3>();
            List<Vector3> sectorExtents = new List<Vector3>();
            List<int> sectorGroupIndex = new List<int>();
            List<int> sectorShadowLightIndex = new List<int>();
            List<int> sectorLodCount = new List<int>();
            List<float> sectorHeight = new List<float>();
            List<EnvScatterBatchRange> groupRanges = new List<EnvScatterBatchRange>();
            List<Vector3> groupCenters = new List<Vector3>();
            List<Vector3> groupExtents = new List<Vector3>();
            List<int> groupBatchGroupIndex = new List<int>();
            List<int> groupBatchLodCount = new List<int>();
            List<float> groupHeightList = new List<float>();

            List<EnvScatterFieldSO.Instance>[] buckets =
                new List<EnvScatterFieldSO.Instance>[sectorCount];
            Bounds[] bounds = new Bounds[sectorCount];
            float[] maxScale = new float[sectorCount];

            for (int groupIndex = 0; groupIndex < groups.Count; groupIndex++)
            {
                EnvScatterFieldSO.Group group = groups[groupIndex];
                if (group == null
                    || group.Instances == null
                    || group.Instances.Count == 0)
                {
                    continue;
                }

                Array.Clear(buckets, 0, sectorCount);
                Array.Clear(bounds, 0, sectorCount);
                Array.Clear(maxScale, 0, sectorCount);

                // グループ全体の最大スケール。遠景モードのグループバッチの高さに使う。
                float groupMaxScale = 0f;

                // インスタンスを惑星上のセクタへ振り分ける。
                for (int i = 0; i < group.Instances.Count; i++)
                {
                    EnvScatterFieldSO.Instance instance = group.Instances[i];
                    int sector = GetSectorIndex(instance.Position);
                    if (buckets[sector] == null)
                    {
                        buckets[sector] = new List<EnvScatterFieldSO.Instance>();
                        bounds[sector] = new Bounds(instance.Position, Vector3.zero);
                    }
                    else
                    {
                        bounds[sector].Encapsulate(instance.Position);
                    }

                    maxScale[sector] =
                        Mathf.Max(maxScale[sector], Mathf.Abs(instance.Scale));
                    groupMaxScale = Mathf.Max(groupMaxScale, Mathf.Abs(instance.Scale));
                    buckets[sector].Add(instance);
                }

                float meshExtent = group.Mesh != null
                    ? group.Mesh.bounds.extents.magnitude
                    : 1f;

                // メッシュのローカル高さ。インスタンスの最大スケールを掛けてワールド高さにする。
                float groupHeight = group.Mesh != null
                    ? Mathf.Max(0.01f, group.Mesh.bounds.size.y)
                    : 1f;
                int groupStart = source.Count;

                for (int sector = 0; sector < sectorCount; sector++)
                {
                    List<EnvScatterFieldSO.Instance> bucket = buckets[sector];
                    if (bucket == null || bucket.Count == 0)
                    {
                        continue;
                    }

                    // ⚠️ パディングはローカルのメッシュ寸法では足りない。
                    // インスタンスは Scale 倍され、さらに惑星の法線へ回るので、
                    // 側面では高さ4mの木がワールド XZ へ倒れ込む。
                    // **メッシュ対角半径 × セクタ内の最大 Scale** で等方に広げる。
                    Bounds sectorAabb = bounds[sector];
                    sectorAabb.Expand(
                        Vector3.one * (meshExtent * maxScale[sector] * 2f));

                    int start = source.Count;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        EnvScatterFieldSO.Instance instance = bucket[i];
                        source.Add(new EnvScatterSourceInstance
                        {
                            Position = instance.Position,
                            Rotation = instance.Rotation,
                            Scale = instance.Scale
                        });
                    }

                    sectorRanges.Add(new EnvScatterBatchRange
                    {
                        Start = start,
                        Count = bucket.Count
                    });
                    sectorCenters.Add(sectorAabb.center);
                    sectorExtents.Add(sectorAabb.extents);
                    sectorGroupIndex.Add(groupIndex);
                    sectorShadowLightIndex.Add(
                        sector % HomePlanet.HomePlanetUniformLight.ShadowSectorCount);
                    sectorLodCount.Add(
                        group.Mesh != null ? Mathf.Max(1, group.Mesh.lodCount) : 1);
                    sectorHeight.Add(groupHeight * maxScale[sector]);
                }

                int groupInstanceCount = source.Count - groupStart;
                if (groupInstanceCount > 0)
                {
                    groupRanges.Add(new EnvScatterBatchRange
                    {
                        Start = groupStart,
                        Count = groupInstanceCount
                    });

                    // 遠景モードはスケールを拡大するので、焼き込み時の AABB では足りない。
                    // 惑星ごと視錐台に入るか外れるかの状況なので全体で1つにする。
                    groupCenters.Add(m_PlanetBounds.center);
                    groupExtents.Add(m_PlanetBounds.extents);
                    groupBatchGroupIndex.Add(groupIndex);
                    groupBatchLodCount.Add(
                        group.Mesh != null ? Mathf.Max(1, group.Mesh.lodCount) : 1);
                    groupHeightList.Add(groupHeight * groupMaxScale);
                }
            }

            if (source.Count == 0)
            {
                return false;
            }

            m_Source = ToNative(source);
            m_SectorRanges = ToNative(sectorRanges);
            m_SectorBoundsCenter = ToNative(sectorCenters);
            m_SectorBoundsExtents = ToNative(sectorExtents);
            m_SectorSplitMask = new NativeArray<int>(sectorRanges.Count, Allocator.Persistent);
            m_SectorBatchLodCount = ToNative(sectorLodCount);
            m_SectorBatchHeight = ToNative(sectorHeight);
            m_SectorLodCounts = new NativeArray<int>(
                sectorRanges.Count * EnvScatterCullJob.MaxLodLevels, Allocator.Persistent);
            m_SectorLodOffsets = new NativeArray<int>(
                sectorRanges.Count * EnvScatterCullJob.MaxLodLevels, Allocator.Persistent);

            m_GroupRanges = ToNative(groupRanges);
            m_GroupBoundsCenter = ToNative(groupCenters);
            m_GroupBoundsExtents = ToNative(groupExtents);
            m_GroupSplitMask = new NativeArray<int>(groupRanges.Count, Allocator.Persistent);
            m_GroupBatchLodCount = ToNative(groupBatchLodCount);
            m_GroupBatchHeight = ToNative(groupHeightList);
            m_GroupLodCounts = new NativeArray<int>(
                groupRanges.Count * EnvScatterCullJob.MaxLodLevels, Allocator.Persistent);
            m_GroupLodOffsets = new NativeArray<int>(
                groupRanges.Count * EnvScatterCullJob.MaxLodLevels, Allocator.Persistent);

            // ⚠️ LOD 境界では同じ個体を2段ぶん出すので、可視添字は2倍の領域が要る。
            m_VisibleInstances = new NativeArray<int>(
                source.Count * 2, Allocator.Persistent, NativeArrayOptions.ClearMemory);

            m_SectorGroupIndex = sectorGroupIndex.ToArray();
            m_SectorShadowLightIndex = sectorShadowLightIndex.ToArray();
            m_GroupBatchGroupIndex = groupBatchGroupIndex.ToArray();
            return true;
        }

        private static NativeArray<T> ToNative<T>(List<T> list) where T : struct
        {
            NativeArray<T> array = new NativeArray<T>(
                list.Count, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            array.CopyFrom(list.ToArray());
            return array;
        }

        private void RegisterMeshesAndMaterials()
        {
            IReadOnlyList<EnvScatterFieldSO.Group> groups = m_Field.Groups;
            m_GroupMeshID = new BatchMeshID[groups.Count];
            m_GroupMaterialID = new BatchMaterialID[groups.Count][];
            m_GroupSubMeshCount = new int[groups.Count];
            m_GroupCastShadows = new bool[groups.Count];
            m_GroupLodCount = new int[groups.Count];

            for (int groupIndex = 0; groupIndex < groups.Count; groupIndex++)
            {
                EnvScatterFieldSO.Group group = groups[groupIndex];
                m_GroupMaterialID[groupIndex] = Array.Empty<BatchMaterialID>();
                m_GroupLodCount[groupIndex] = 1;
                if (group == null || group.Mesh == null || group.Materials == null)
                {
                    continue;
                }

                m_GroupMeshID[groupIndex] = m_Brg.RegisterMesh(group.Mesh);
                m_RegisteredMeshes.Add(group.Mesh);
                m_GroupCastShadows[groupIndex] = group.CastShadows;
                m_GroupLodCount[groupIndex] = Mathf.Max(1, group.Mesh.lodCount);

                int subMeshCount = Mathf.Min(
                    group.Mesh.subMeshCount, group.Materials.Length);
                m_GroupSubMeshCount[groupIndex] = subMeshCount;
                BatchMaterialID[] materialIds = new BatchMaterialID[subMeshCount];
                for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
                {
                    Material material = group.Materials[subMesh];
                    if (material == null)
                    {
                        continue;
                    }

                    materialIds[subMesh] = m_Brg.RegisterMaterial(material);
                    m_RegisteredMaterials.Add(material);
                }

                m_GroupMaterialID[groupIndex] = materialIds;
            }
        }

        /// <summary>いまのエフェクト品質での遠景スケール倍率。</summary>
        private float CalculateFarScale()
        {
            int stride = Mathf.Max(1, m_FarStride * GetQualityStrideMultiplier());
            return Mathf.Lerp(1f, Mathf.Sqrt(stride), m_FarAreaCompensation);
        }

        /// <summary>
        /// 行列を GraphicsBuffer へ焼く。
        /// 通常用と遠景用（スケール補正済み）の2セットを1本のバッファに並べる。
        /// </summary>
        private unsafe void UploadInstanceBuffer(float farScale)
        {
            int count = m_Source.Length;
            int headerInts = HeaderBytes / 4;
            int matrixInts = PackedMatrixBytes / 4;
            int totalInts = headerInts + (matrixInts * 4 * count);

            if (m_InstanceBuffer == null)
            {
                m_InstanceBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Raw, totalInts, 4);
            }

            NativeArray<int> raw = new NativeArray<int>(
                totalInts, Allocator.Temp, NativeArrayOptions.ClearMemory);

            EnvScatterPackedMatrix* matrices =
                (EnvScatterPackedMatrix*)((int*)raw.GetUnsafePtr() + headerInts);

            for (int i = 0; i < count; i++)
            {
                EnvScatterSourceInstance instance = m_Source[i];

                Matrix4x4 normal = Matrix4x4.TRS(
                    instance.Position, instance.Rotation, Vector3.one * instance.Scale);
                matrices[i] = EnvScatterPackedMatrix.From(normal);
                matrices[count + i] = EnvScatterPackedMatrix.From(normal.inverse);

                Matrix4x4 far = Matrix4x4.TRS(
                    instance.Position,
                    instance.Rotation,
                    Vector3.one * (instance.Scale * farScale));
                matrices[(count * 2) + i] = EnvScatterPackedMatrix.From(far);
                matrices[(count * 3) + i] = EnvScatterPackedMatrix.From(far.inverse);
            }

            m_InstanceBuffer.SetData(raw);
            raw.Dispose();
            m_UploadedFarScale = farScale;
        }

        private void AddBatches()
        {
            int count = m_Source.Length;
            uint objectToWorldNormal = HeaderBytes;
            uint worldToObjectNormal = (uint)(HeaderBytes + (PackedMatrixBytes * count));
            uint objectToWorldFar = (uint)(HeaderBytes + (PackedMatrixBytes * count * 2));
            uint worldToObjectFar = (uint)(HeaderBytes + (PackedMatrixBytes * count * 3));

            int objectToWorldId = Shader.PropertyToID("unity_ObjectToWorld");
            int worldToObjectId = Shader.PropertyToID("unity_WorldToObject");

            NativeArray<MetadataValue> metadata = new NativeArray<MetadataValue>(
                2, Allocator.Temp);

            // 0x80000000 を立てるとインスタンスごとの値として扱われる
            metadata[0] = new MetadataValue
            {
                NameID = objectToWorldId,
                Value = 0x80000000 | objectToWorldNormal
            };
            metadata[1] = new MetadataValue
            {
                NameID = worldToObjectId,
                Value = 0x80000000 | worldToObjectNormal
            };
            m_NormalBatchID = m_Brg.AddBatch(metadata, m_InstanceBuffer.bufferHandle);

            metadata[0] = new MetadataValue
            {
                NameID = objectToWorldId,
                Value = 0x80000000 | objectToWorldFar
            };
            metadata[1] = new MetadataValue
            {
                NameID = worldToObjectId,
                Value = 0x80000000 | worldToObjectFar
            };
            m_FarBatchID = m_Brg.AddBatch(metadata, m_InstanceBuffer.bufferHandle);

            metadata.Dispose();
            m_HasBatches = true;
        }

        // ─────────────────────────────────────────────
        // セクタ分割と品質
        // ─────────────────────────────────────────────

        /// <summary>惑星中心から見た方向でセクタ番号を決める。</summary>
        private int GetSectorIndex(Vector3 worldPosition)
        {
            Vector3 direction =
                (worldPosition - m_Field.Center).normalized;
            float latitude =
                Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg;
            float longitude =
                Mathf.Atan2(direction.z, direction.x) * Mathf.Rad2Deg;

            int longitudeIndex = Mathf.Clamp(
                Mathf.FloorToInt((longitude + 180f) / (360f / LongitudeSectors)),
                0,
                LongitudeSectors - 1);

            // 極からの弧長で帯に分ける。
            float arc = (90f - latitude) * Mathf.Deg2Rad * 100f;
            int arcIndex = ArcBands.Length;
            for (int i = 0; i < ArcBands.Length; i++)
            {
                if (arc < ArcBands[i])
                {
                    arcIndex = i;
                    break;
                }
            }

            arcIndex = Mathf.Clamp(arcIndex, 0, ArcSectors - 1);
            int geographicSector = arcIndex * LongitudeSectors + longitudeIndex;
            int shadowSector = HomePlanet.HomePlanetUniformLight.GetShadowSector(
                worldPosition, transform.parent != null ? transform.parent : transform);
            return geographicSector * HomePlanet.HomePlanetUniformLight.ShadowSectorCount
                + shadowSector;
        }

        /// <summary>エフェクト品質に応じた距離の倍率。</summary>
        private static float GetQualityDistanceScale()
        {
            switch (GraphicsQualityApplier.CurrentEffectQuality)
            {
                case 1: // 低
                    return 0.7f;
                case 2: // オフ
                    return 0.5f;
                default: // 高
                    return 1f;
            }
        }

        /// <summary>エフェクト品質に応じた間引き間隔の倍率。</summary>
        private static int GetQualityStrideMultiplier()
        {
            switch (GraphicsQualityApplier.CurrentEffectQuality)
            {
                case 1: // 低
                    return 2;
                case 2: // オフ
                    return 4;
                default: // 高
                    return 1;
            }
        }

        /// <summary>ヒステリシス付きで遠景モードを切り替える。</summary>
        private void UpdateFarMode(float surfaceDistance)
        {
            if (m_IsFarMode)
            {
                if (surfaceDistance < m_FarModeDistance - m_FarModeHysteresis)
                {
                    m_IsFarMode = false;
                }

                return;
            }

            if (surfaceDistance > m_FarModeDistance)
            {
                m_IsFarMode = true;
            }
        }

        // ─────────────────────────────────────────────
        // カリングとドローコマンド発行
        // ─────────────────────────────────────────────

        private unsafe JobHandle OnPerformCulling(
            BatchRendererGroup rendererGroup,
            BatchCullingContext cullingContext,
            BatchCullingOutput cullingOutput,
            IntPtr userContext)
        {
            // ⚠️ 検証カウンタは Camera ビューのぶんだけ記録する。
            // OnPerformCulling は Light（影）ビューでも呼ばれ、遠景モードでは影を
            // 落とさないのでコマンド0本になる。無条件に上書きすると常に0に見えてしまう。
            bool isCameraView =
                cullingContext.viewType == BatchCullingViewType.Camera;
            if (isCameraView)
            {
                LastSubmittedInstanceCount = 0;
                LastDrawCommandCount = 0;
            }

            if (!m_IsBuilt || m_Brg == null || !m_HasBatches || !m_Source.IsCreated)
            {
                return default;
            }

            // ピッキングや選択アウトラインは扱わない（ID を用意していないため）。
            if (cullingContext.viewType != BatchCullingViewType.Camera
                && cullingContext.viewType != BatchCullingViewType.Light)
            {
                return default;
            }

            Vector3 cameraPosition = cullingContext.lodParameters.cameraPosition;
            float surfaceDistance =
                Vector3.Distance(cameraPosition, m_Field.Center) - m_PlanetRadius;

            // ⚠️ 遠景モードの状態はゲームカメラ（Camera.main）のビューでだけ進めること。
            //    OnPerformCulling は「そのフレームに描画される全カメラ」で呼ばれる。
            //    HomeScene には実測で12台のカメラがあり、UI Camera (0,-115.5,0) が最後に処理されると
            //    その距離で遠景モードが上書きされ、地表にいても常に遠景モードになる（2026-08-03 実測）。
            //    Camera.main が取れない場合だけ従来どおり全ビューで更新する。
            Camera mainCamera = Camera.main;
            bool isMainCameraView =
                mainCamera == null
                || (mainCamera.transform.position - cameraPosition).sqrMagnitude < 0.0001f;

            if (isMainCameraView)
            {
                UpdateFarMode(surfaceDistance);

                // 検証用に Camera ビューのぶんだけ保持する（影ビューの値で上書きしない）。
                if (isCameraView)
                {
                    m_LastSurfaceDistance = surfaceDistance;
                }
            }

            // 品質が変わって遠景スケールが変わったらバッファを焼き直す（滅多に起きない）
            float farScale = CalculateFarScale();
            if (!Mathf.Approximately(farScale, m_UploadedFarScale))
            {
                UploadInstanceBuffer(farScale);
            }

            NativeArray<EnvScatterBatchRange> ranges =
                m_IsFarMode ? m_GroupRanges : m_SectorRanges;
            NativeArray<Vector3> centers =
                m_IsFarMode ? m_GroupBoundsCenter : m_SectorBoundsCenter;
            NativeArray<Vector3> extents =
                m_IsFarMode ? m_GroupBoundsExtents : m_SectorBoundsExtents;
            NativeArray<int> splitMasks =
                m_IsFarMode ? m_GroupSplitMask : m_SectorSplitMask;
            NativeArray<int> lodCounts =
                m_IsFarMode ? m_GroupLodCounts : m_SectorLodCounts;
            NativeArray<int> lodOffsets =
                m_IsFarMode ? m_GroupLodOffsets : m_SectorLodOffsets;
            NativeArray<int> batchLodCount =
                m_IsFarMode ? m_GroupBatchLodCount : m_SectorBatchLodCount;
            NativeArray<float> batchHeight =
                m_IsFarMode ? m_GroupBatchHeight : m_SectorBatchHeight;
            int[] batchGroupIndex =
                m_IsFarMode ? m_GroupBatchGroupIndex : m_SectorGroupIndex;

            if (!ranges.IsCreated || ranges.Length == 0)
            {
                return default;
            }

            // 視錐台平面をジョブで扱える形に写す
            int planeCount = cullingContext.cullingPlanes.Length;
            NativeArray<Vector4> planes = new NativeArray<Vector4>(
                planeCount, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < planeCount; i++)
            {
                Plane plane = cullingContext.cullingPlanes[i];
                planes[i] = new Vector4(
                    plane.normal.x, plane.normal.y, plane.normal.z, plane.distance);
            }

            int splitCount = Mathf.Max(1, cullingContext.cullingSplits.Length);
            NativeArray<EnvScatterBatchRange> splitPlanes =
                new NativeArray<EnvScatterBatchRange>(
                    splitCount, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            if (cullingContext.cullingSplits.Length == 0)
            {
                splitPlanes[0] = new EnvScatterBatchRange { Start = 0, Count = planeCount };
            }
            else
            {
                for (int i = 0; i < cullingContext.cullingSplits.Length; i++)
                {
                    CullingSplit split = cullingContext.cullingSplits[i];
                    splitPlanes[i] = new EnvScatterBatchRange
                    {
                        Start = split.cullingPlaneOffset,
                        Count = split.cullingPlaneCount
                    };
                }
            }

            float distanceScale = GetQualityDistanceScale();
            int strideMultiplier = GetQualityStrideMultiplier();

            // 帯の境界が入れ替わらないように単調増加させる
            float full = Mathf.Max(0f, m_FullDistance * distanceScale);
            float half = Mathf.Max(full, m_HalfDistance * distanceScale);
            float quarter = Mathf.Max(half, m_QuarterDistance * distanceScale);
            float sparse = Mathf.Max(quarter, m_SparseDistance * distanceScale);

            EnvScatterCullJob job = new EnvScatterCullJob
            {
                Source = m_Source,
                Ranges = ranges,
                BoundsCenter = centers,
                BoundsExtents = extents,
                BatchLodCount = batchLodCount,
                BatchHeight = batchHeight,
                Planes = planes,
                SplitPlanes = splitPlanes,
                VisibleInstances = m_VisibleInstances,
                LodCounts = lodCounts,
                LodOffsets = lodOffsets,
                SplitMasks = splitMasks,
                CameraPosition = cameraPosition,
                FullDistance = full,
                HalfDistance = half,
                QuarterDistance = quarter,
                SparseDistance = sparse,
                SparseStride = Mathf.Max(1, m_SparseStride * strideMultiplier),
                ThinningFadeWidth = m_ThinningFadeWidth * distanceScale,
                TreeLodStartDistance = m_TreeLodStartDistance * distanceScale,
                TreeLodStepDistance = Mathf.Max(0.1f, m_TreeLodStepDistance * distanceScale),
                TreeLodTransitionWidth = m_TreeLodTransitionWidth * distanceScale,
                ForcedStride = m_IsFarMode
                    ? Mathf.Max(1, m_FarStride * strideMultiplier)
                    : 0,
                IsFarMode = m_IsFarMode,

                // 0 を渡すと CalculateThinScale が常に 1 を返し、従来の固定距離に戻る。
                PlanetRadius = m_EnableHorizonThinScale ? m_PlanetRadius : 0f,
                CameraHeight = Mathf.Max(0f, surfaceDistance),
                HorizonMargin = m_HorizonMargin,
                ReferenceDeathDistance = m_ReferenceDeathDistance,
                ThinScaleMin = m_ThinScaleMin,
                ThinScaleMax = m_ThinScaleMax
            };

            // ドローコマンドをこの場で組み立てるので、ここで完了させる。
            job.Schedule(ranges.Length, 4).Complete();
            planes.Dispose();
            splitPlanes.Dispose();

            EmitDrawCommands(
                cullingOutput, ranges, lodCounts, lodOffsets, splitMasks, batchGroupIndex,
                cameraPosition, isCameraView);
            return default;
        }

        private unsafe void EmitDrawCommands(
            BatchCullingOutput cullingOutput,
            NativeArray<EnvScatterBatchRange> ranges,
            NativeArray<int> lodCounts,
            NativeArray<int> lodOffsets,
            NativeArray<int> splitMasks,
            int[] batchGroupIndex,
            Vector3 cameraPosition,
            bool recordStats)
        {
            // 最大コマンド数 = バッチ数 × LOD段数の上限 × サブメッシュ数の最大値
            int maxSubMesh = 1;
            for (int i = 0; i < m_GroupSubMeshCount.Length; i++)
            {
                maxSubMesh = Mathf.Max(maxSubMesh, m_GroupSubMeshCount[i]);
            }

            int maxCommands =
                ranges.Length * EnvScatterCullJob.MaxLodLevels * maxSubMesh;
            if (maxCommands <= 0)
            {
                return;
            }

            BatchDrawCommand* commands = (BatchDrawCommand*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<BatchDrawCommand>() * maxCommands,
                UnsafeUtility.AlignOf<BatchDrawCommand>(),
                Allocator.TempJob);
            int sectorCount = m_IsFarMode ? 1 : HomePlanet.HomePlanetUniformLight.ShadowSectorCount;
            BatchDrawRange* drawRanges = (BatchDrawRange*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<BatchDrawRange>() * 2 * sectorCount,
                UnsafeUtility.AlignOf<BatchDrawRange>(),
                Allocator.TempJob);
            int* visibleInstances = (int*)UnsafeUtility.Malloc(
                sizeof(int) * m_VisibleInstances.Length,
                UnsafeUtility.AlignOf<int>(),
                Allocator.TempJob);

            UnsafeUtility.MemCpy(
                visibleInstances,
                m_VisibleInstances.GetUnsafeReadOnlyPtr(),
                sizeof(int) * m_VisibleInstances.Length);

            float effectiveShadowDistance = Mathf.Min(m_ShadowDistance, 80f);
            float shadowSqr = effectiveShadowDistance * effectiveShadowDistance;
            int submitted = 0;

            int commandCount = 0;
            int rangeCount = 0;

            for (int pass = 0; pass < 2; pass++)
            {
                bool wantShadow = pass == 0;
                for (int sector = 0; sector < sectorCount; sector++)
                {
                    int rangeBegin = commandCount;
                    for (int b = 0; b < ranges.Length; b++)
                    {
                        if (splitMasks[b] == 0
                            || (!m_IsFarMode && m_SectorShadowLightIndex[b] != sector))
                            continue;

                        int groupIndex = batchGroupIndex[b];
                        if (groupIndex < 0 || groupIndex >= m_GroupSubMeshCount.Length)
                            continue;

                        bool castShadows = m_GroupCastShadows[groupIndex] && !m_IsFarMode;
                        if (castShadows && effectiveShadowDistance > 0f)
                        {
                            Vector3 center = m_SectorBoundsCenter[b];
                            Vector3 extents = m_SectorBoundsExtents[b];
                            castShadows = new Bounds(center, extents * 2f)
                                .SqrDistance(cameraPosition) <= shadowSqr;
                        }

                        if (castShadows != wantShadow) continue;

                        // 遠景モードでは草・クリスタルだけスケール補正済みの行列を使う。
                        bool useFarMatrices = m_IsFarMode && m_GroupLodCount[groupIndex] <= 1;
                        BatchID batchID = useFarMatrices ? m_FarBatchID : m_NormalBatchID;

                        int subMeshCount = m_GroupSubMeshCount[groupIndex];
                        BatchMaterialID[] materialIds = m_GroupMaterialID[groupIndex];
                        int lodBase = b * EnvScatterCullJob.MaxLodLevels;

                        for (int lod = 0; lod < EnvScatterCullJob.MaxLodLevels; lod++)
                        {
                            int count = lodCounts[lodBase + lod];
                            if (count <= 0) continue;

                            for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
                            {
                                if (subMesh >= materialIds.Length) continue;

                                commands[commandCount] = new BatchDrawCommand
                                {
                                    flags = BatchDrawCommandFlags.LODCrossFade,
                                    batchID = batchID,
                                    materialID = materialIds[subMesh],
                                    meshID = m_GroupMeshID[groupIndex],
                                    submeshIndex = (ushort)subMesh,
                                    activeMeshLod = (ushort)lod,
                                    splitVisibilityMask = (ushort)splitMasks[b],
                                    lightmapIndex = 0,
                                    sortingPosition = 0,
                                    visibleOffset = (uint)lodOffsets[lodBase + lod],
                                    visibleCount = (uint)count
                                };
                                commandCount++;
                            }
                            submitted += count;
                        }
                    }

                    if (commandCount > rangeBegin)
                    {
                        drawRanges[rangeCount] = new BatchDrawRange
                        {
                            drawCommandsType = BatchDrawCommandType.Direct,
                            drawCommandsBegin = (uint)rangeBegin,
                            drawCommandsCount = (uint)(commandCount - rangeBegin),
                            filterSettings = MakeFilterSettings(
                                wantShadow ? ShadowCastingMode.On : ShadowCastingMode.Off,
                                m_IsFarMode ? -1 : sector)
                        };
                        rangeCount++;
                    }
                }
            }

            BatchCullingOutputDrawCommands output = cullingOutput.drawCommands[0];
            output.drawCommands = commands;
            output.drawRanges = drawRanges;
            output.visibleInstances = visibleInstances;
            output.drawCommandCount = commandCount;
            output.drawRangeCount = rangeCount;
            output.visibleInstanceCount = m_VisibleInstances.Length;
            output.instanceSortingPositions = null;
            output.instanceSortingPositionFloatCount = 0;
            output.indirectDrawCommandCount = 0;
            output.proceduralDrawCommandCount = 0;
            output.proceduralIndirectDrawCommandCount = 0;
            output.drawCommandPickingEntityIds = null;
            cullingOutput.drawCommands[0] = output;

            if (recordStats)
            {
                LastSubmittedInstanceCount = submitted;
                LastDrawCommandCount = commandCount;
            }
        }

        private BatchFilterSettings MakeFilterSettings(
            ShadowCastingMode shadowCastingMode, int sector)
        {
            // ⚠️ 現行の RenderParams の既定値に合わせること（見た目を変えないため）。
            // 惑星上の散布物も通常の Renderer と同じ Planet レイヤーで描く。
            // motionVectorMode = Camera。ここを 0xffffffff や ForceNoMotion にすると、
            // ライトのレンダリングレイヤー絞り込みやモーションベクタの扱いが現行と変わる。
            return new BatchFilterSettings
            {
                renderingLayerMask = HomePlanet.HomePlanetUniformLight.PlanetRenderingLayerMask
                    | (sector >= 0
                        ? HomePlanet.HomePlanetUniformLight.GetSectorRenderingLayerMask(sector)
                        : 0u),
                rendererPriority = 0,
                batchLayer = (byte)Mathf.Clamp(m_RenderLayer, 0, 31),
                motionMode = MotionVectorGenerationMode.Camera,
                shadowCastingMode = shadowCastingMode,
                receiveShadows = m_ReceiveShadows,
                staticShadowCaster = false,
                allDepthSorted = false
            };
        }
    }
}
