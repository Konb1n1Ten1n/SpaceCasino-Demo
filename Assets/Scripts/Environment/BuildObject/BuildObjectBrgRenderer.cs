using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SpaceCasino.PlanetEnvironment
{
    /// <summary>
    /// 惑星上に配置された建築オブジェクトを BatchRendererGroup で描画する。
    /// PlanetCtrl と同じ GameObject に付ける。
    ///
    /// GameObject 自体は残したまま MeshRenderer と LODGroup だけを無効化し、描画だけを引き取る。
    /// コライダー・PlacedObjectMarker・BuildObjectCtrl・DecalProjector・VFXRenderer は
    /// そのまま生かすので、配置判定・NPC 経路・セーブ・設置エフェクトは一切変わらない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BuildObjectBrgRenderer : MonoBehaviour
    {
        /// <summary>BRG のインスタンスバッファ先頭に置くゼロ領域のバイト数（BRG の慣例）。</summary>
        private const int HeaderBytes = 64;

        /// <summary>float3x4 のバイト数。</summary>
        private const int PackedMatrixBytes = 48;

        /// <summary>プレハブごとの初期容量。</summary>
        private const int InitialCapacity = 8;

        /// <summary>影カスケードの最大枚数。BRG の Light ビューは実測で4スプリット。</summary>
        private const int MaxSplitCount = 6;

        [Tooltip("建築オブジェクトのマスターDB。Assets/SOdata/BuildObjectDataBase.asset を割り当てる。")]
        [SerializeField] private BuildObjectInventory m_DataBase;

        [Tooltip("描画に使うレイヤー。建築オブジェクトのルートレイヤー（BuildObject=16）に合わせる。")]
        [SerializeField] private int m_RenderLayer = 16;

        [Tooltip("影を受けるか。既存 MeshRenderer の既定に合わせて true。")]
        [SerializeField] private bool m_ReceiveShadows = true;

        [Tooltip("LOD 境界距離の倍率。1 で既存 LODGroup と同じ挙動。")]
        [SerializeField, Min(0.01f)] private float m_LodDistanceScale = 1f;

        [Tooltip("false にすると BRG を使わず従来の GameObject 描画に戻す（不具合切り分け用）。")]
        [SerializeField] private bool m_UseBrg = true;

        [Header("LOD")]
        [Tooltip("段境界の手前でクロスフェードする幅（m）。0 にするとパツンと切り替わる。")]
        [SerializeField, Min(0f)] private float m_LodTransitionWidth = 2.5f;

        [Tooltip("Mesh LOD 段を落とし始める距離（m）。LODGroup を持たないプレハブに使う。")]
        [SerializeField, Min(0f)] private float m_MeshLodStartDistance = 12f;

        [Tooltip("Mesh LOD を1段落とすごとの距離（m）。")]
        [SerializeField, Min(0.1f)] private float m_MeshLodStepDistance = 9f;

        [Tooltip("LODGroup も Mesh LOD も無いプレハブの打ち切り距離（m）。0 で打ち切らない。")]
        [SerializeField, Min(0f)] private float m_DefaultCullDistance = 0f;

        [Header("間引き・遠景")]
        [Tooltip("地平線由来の間引きを有効にする。false で従来どおり LOD 打ち切りだけになる。")]
        [SerializeField] private bool m_EnableHorizonThinning = true;

        [Tooltip("地平線距離に掛ける余裕。大きいほど遠くまで描く。")]
        [SerializeField, Min(1f)] private float m_HorizonMargin = 1.15f;

        [Tooltip("消滅距離の下限（m）。近くの物が消えないようにする安全値。")]
        [SerializeField, Min(1f)] private float m_MinDeathDistance = 12f;

        [Tooltip("消滅距離の上限（m）。")]
        [SerializeField, Min(1f)] private float m_MaxDeathDistance = 400f;

        [Tooltip("間引き4帯の比率。消滅距離に対する割合。")]
        [SerializeField, Range(0.05f, 1f)] private float m_ThinBand0 = 0.45f;
        [SerializeField, Range(0.05f, 1f)] private float m_ThinBand1 = 0.70f;
        [SerializeField, Range(0.05f, 1f)] private float m_ThinBand2 = 0.85f;
        [SerializeField, Min(1)] private int m_ThinSparseStride = 8;

        [Tooltip("添字ベースの帯間引きを掛ける高さの上限（m）。これ以上の高さの設置物は帯を使わず、" +
                 "地平線に隠れる距離だけで消える。置いた木や建物が手前で半減しないようにするための設定。")]
        [SerializeField, Min(0f)] private float m_ThinSmallHeight = 1.5f;

        [Tooltip("消える手前でディザフェードする幅（m）。")]
        [SerializeField, Min(0f)] private float m_ThinFadeWidth = 2.5f;

        [Tooltip("カメラの地表高がこの値を超えたら遠景モードへ入る（m）。")]
        [SerializeField, Min(0f)] private float m_FarModeDistance = 30f;

        [Tooltip("遠景モードのヒステリシス幅（m）。境界での往復を防ぐ。")]
        [SerializeField, Min(0f)] private float m_FarModeHysteresis = 5f;

        // 遠景の間引き間隔は概観／タイトルのプロファイルが持つ（旧 m_FarStride は廃止）。

        [Tooltip("遠景モードで間引き対象にする高さの上限（m）。これより高い物は全数描く。")]
        [SerializeField, Min(0f)] private float m_FarSmallHeight = 1.0f;

        [Header("遠景プロファイル")]
        [Tooltip("概観モード（惑星全体を眺める）で使う LOD 設定。")]
        [SerializeField] private FarViewSettings m_OverviewSettings = FarViewSettings.CreateOverviewDefault();

        [Tooltip("タイトル画面の周回で使う LOD 設定。")]
        [SerializeField] private FarViewSettings m_TitleSettings = FarViewSettings.CreateTitleDefault();

        /// <summary>LOD の距離感を切り替えるビュープロファイル。</summary>
        public enum ViewProfile
        {
            /// <summary>通常のゲームプレイ。ヘッダ「LOD」の設定をそのまま使う。</summary>
            Normal = 0,

            /// <summary>概観モード。惑星全体を眺める。</summary>
            Overview = 1,

            /// <summary>タイトル画面の周回。第一印象なので最も精細に描く。</summary>
            Title = 2
        }

        /// <summary>遠景ビューで使う LOD 設定の1組。</summary>
        [Serializable]
        public struct FarViewSettings
        {
            [Tooltip("MeshLod の段を落とし始める距離（m）。")]
            [Min(0f)] public float MeshLodStartDistance;

            [Tooltip("MeshLod を1段落とすごとの距離（m）。")]
            [Min(0.1f)] public float MeshLodStepDistance;

            [Tooltip("LODGroup 由来の境界距離に掛ける倍率。大きいほど精細な段を遠くまで使う。")]
            [Min(0.01f)] public float ExplicitDistanceScale;

            [Tooltip("高さが FarSmallHeight 未満の小物を間引く間隔。1 なら間引かない。")]
            [Min(1)] public int ThinStride;

            // ⚠️ ExplicitDistanceScale は現在のプレハブのしきい値では飽和している。
            //    LODGroup 保有18種はいずれも size/しきい値 × ルートscale ≧ 318 で、
            //    倍率1でも境界は約283m。タイトル(最遠136m)・概観(最遠145m)では
            //    どの倍率でも全て LOD0 になる。しきい値を詰めたときのために残してある。
            public static FarViewSettings CreateOverviewDefault() => new FarViewSettings
            {
                MeshLodStartDistance = 40f,
                MeshLodStepDistance = 25f,
                ExplicitDistanceScale = 4f,
                ThinStride = 2
            };

            public static FarViewSettings CreateTitleDefault() => new FarViewSettings
            {
                MeshLodStartDistance = 70f,
                MeshLodStepDistance = 40f,
                ExplicitDistanceScale = 8f,
                ThinStride = 1
            };

        }

        /// <summary>BRG が読む float3x4（列優先。c0/c1/c2 が回転＋スケール、c3 が平行移動）。</summary>
        private struct PackedMatrix
        {
            public float c0x, c0y, c0z;
            public float c1x, c1y, c1z;
            public float c2x, c2y, c2z;
            public float c3x, c3y, c3z;

            public static PackedMatrix From(Matrix4x4 m)
            {
                PackedMatrix p;
                p.c0x = m.m00; p.c0y = m.m10; p.c0z = m.m20;
                p.c1x = m.m01; p.c1y = m.m11; p.c1z = m.m21;
                p.c2x = m.m02; p.c2y = m.m12; p.c2z = m.m22;
                p.c3x = m.m03; p.c3y = m.m13; p.c3z = m.m23;
                return p;
            }
        }

        /// <summary>1プレハブぶんの管理単位。</summary>
        private sealed class Entry
        {
            public BuildObjectBrgCatalog.Entry Catalog;

            /// <summary>序数順のオブジェクト。</summary>
            public readonly List<GameObject> Objects = new List<GameObject>();

            /// <summary>序数順のルート行列（惑星は回らないので追加時に焼くだけ）。</summary>
            public readonly List<Matrix4x4> RootMatrices = new List<Matrix4x4>();

            /// <summary>序数順のワールド位置（視錐台カリング用）。</summary>
            public readonly List<Vector3> Positions = new List<Vector3>();

            /// <summary>序数順の固定光源セクタ。配置物の移動時だけ更新する。</summary>
            public readonly List<byte> ShadowSectors = new List<byte>();

            /// <summary>序数順の最大スケール（境界距離と外接半径の補正用）。</summary>
            public readonly List<float> Scales = new List<float>();

            public int Capacity;

            /// <summary>パーツごとのスロット先頭。長さは Catalog.Parts.Length。</summary>
            public int[] SlotBase = Array.Empty<int>();

            /// <summary>パーツごとに登録した BRG のメッシュ／マテリアル ID。</summary>
            public BatchMeshID[] MeshIDs = Array.Empty<BatchMeshID>();
            public BatchMaterialID[] MaterialIDs = Array.Empty<BatchMaterialID>();
            public bool[] NeedsShadowProxy = Array.Empty<bool>();

            /// <summary>現在の BatchRendererGroup に対して登録済みか。</summary>
            public bool ResourcesRegistered;

            /// <summary>平坦化した個体配列上の先頭（ジョブ入力用）。</summary>
            public int ObjectStart;

            /// <summary>このエントリのグループ番号のレンジ。</summary>
            public int GroupStart;
            public int GroupCount;
        }

        // ---- BRG ----
        private BatchRendererGroup m_Brg;
        private Material m_ShadowProxyMaterial;
        private BatchMaterialID m_ShadowProxyMaterialID;
        private GraphicsBuffer m_InstanceBuffer;
        private BatchID m_BatchID;
        private bool m_HasBatch;

        // ---- 管理データ ----
        private readonly List<Entry> m_Entries = new List<Entry>();
        private readonly Dictionary<int, int> m_DataIndexToEntry = new Dictionary<int, int>();
        private readonly Dictionary<GameObject, (int EntryIndex, int Ordinal)> m_ObjectSlots =
            new Dictionary<GameObject, (int, int)>();
        private readonly Dictionary<int, BuildObjectData> m_DataByIndex = new Dictionary<int, BuildObjectData>();

        private readonly List<MeshRenderer> m_RendererBuffer = new List<MeshRenderer>();
        private readonly List<LODGroup> m_LodGroupBuffer = new List<LODGroup>();

        /// <summary>フィルタ設定の種類（毎フレーム使い回す。GC を出さないため）。</summary>
        private readonly List<(ShadowCastingMode Shadow, bool Receive, int Sector)> m_FilterKeys =
            new List<(ShadowCastingMode, bool, int)>();
        private int[] m_SectorVisibleCounts = Array.Empty<int>();
        private int[] m_SectorVisibleEnds = Array.Empty<int>();

        /// <summary>スロット総数。</summary>
        private int m_SlotCount;

        /// <summary>バッファのCPUミラー（ヘッダ＋ObjectToWorld全件＋WorldToObject全件）。</summary>
        private NativeArray<int> m_Raw;

        // ---- グループ（= パーツ × 段）----

        /// <summary>グループ → エントリ番号 / パーツ番号 / 段 / Mesh LOD 段 / スロット先頭 / 可視添字先頭。</summary>
        private int[] m_GroupEntryIndex = Array.Empty<int>();
        private int[] m_GroupPartIndex = Array.Empty<int>();
        private ushort[] m_GroupActiveMeshLod = Array.Empty<ushort>();
        private int m_GroupCount;

        /// <summary>スプリット1枚ぶんの可視添字配列の長さ。</summary>
        private int m_VisibleStride;

        // ---- ジョブ入出力（永続確保）----
        private NativeArray<float3> m_JobPositions;
        private NativeArray<float> m_JobScales;
        private NativeArray<int> m_JobObjectEntry;
        private NativeArray<BuildObjectBrgEntryParam> m_JobEntries;
        private NativeArray<float> m_JobLevelFactors;
        private NativeArray<BuildObjectBrgVisibility> m_JobVisibility;
        private NativeArray<int> m_JobGroupEntry;
        private NativeArray<int> m_JobGroupLevel;
        private NativeArray<int> m_JobGroupSlotBase;
        private NativeArray<int> m_JobGroupVisibleBase;
        private NativeArray<int> m_JobVisibleInstances;
        private NativeArray<int> m_JobGroupSplitCounts;

        /// <summary>ジョブ入力の作り直しが必要か（個体の増減・位置変化で立てる）。</summary>
        private bool m_JobInputDirty;

        /// <summary>直近に確保したスプリット数。</summary>
        private int m_AllocatedSplitCount;

        private bool m_LayoutDirty;
        private bool m_UploadDirty;
        private Bounds m_GlobalBounds = new Bounds(Vector3.zero, Vector3.one * 2000f);

        // ---- 間引き・遠景モード ----

        /// <summary>
        /// 同じ GameObject に付いている惑星本体。半径と中心の取得元。
        /// ⚠️ 半径はここでキャッシュしないこと。PlanetCtrl.PlanetRadius は SphereCollider が
        ///    未解決の間 0 を返すので、OnEnable の時点で焼くと恒久的に 0 のままになる。
        /// </summary>
        private PlanetCtrl m_PlanetCtrl;

        /// <summary>遠景モードか。ヒステリシス付きで Camera ビューのときだけ更新する。</summary>
        private bool m_IsFarMode;

        /// <summary>演出側から指定された現在のビュープロファイル。</summary>
        private ViewProfile m_ViewProfile = ViewProfile.Normal;

        /// <summary>
        /// 有効なインスタンス。ApplyViewProfile から使う。
        /// カジノシーンには存在しないので null になり得る。
        /// </summary>
        private static BuildObjectBrgRenderer s_Instance;

        /// <summary>
        /// 直近に要求されたプロファイル。
        /// ⚠️ ApplyViewProfile はインスタンスが居ない瞬間にも呼ばれる
        ///    （UIcanvasCtrl.Awake は惑星の OnEnable より先／カジノ滞在中は惑星が無効化されている）。
        ///    ここに控えておかないと、タイトルのプロファイルが永久に届かない。
        /// </summary>
        private static ViewProfile s_PendingProfile = ViewProfile.Normal;

        // このプロジェクトはドメインリロード無効なので、static は Play をまたいで残る。
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            s_Instance = null;
            s_PendingProfile = ViewProfile.Normal;
        }

        /// <summary>いま適用されているビュープロファイル。</summary>
        public ViewProfile CurrentViewProfile => m_ViewProfile;

        /// <summary>
        /// LOD の距離感を切り替える。タイトル・概観の演出側から明示的に呼ぶ。
        /// ⚠️ 呼び忘れても最下段のまま遠景に出ないよう、カメラ高さ由来の判定を保険として残してある
        ///    （Normal のままでも m_FarModeDistance を超えていれば概観扱いになる）。
        /// </summary>
        /// ⚠️ private のままにすること。直接呼ぶと s_PendingProfile と食い違い、
        ///    次の OnEnable で巻き戻る。外からは ApplyViewProfile を使う。
        private void SetViewProfile(ViewProfile profile)
        {
            m_ViewProfile = profile;
        }

        /// <summary>
        /// シーン上の BuildObjectBrgRenderer にビュープロファイルを伝える。
        /// 惑星が居ないシーン（カジノ）では何もしない。
        /// </summary>
        public static void ApplyViewProfile(ViewProfile profile)
        {
            // インスタンスがまだ／もう居なくても必ず控える。OnEnable で拾い直す。
            s_PendingProfile = profile;

            if (s_Instance == null) return;

            s_Instance.SetViewProfile(profile);
        }

        /// <summary>
        /// プロファイルに対応する遠景設定。
        /// Normal は遠景では使われない（呼び出し側が概観へ読み替える）ので概観設定を返す。
        /// </summary>
        private FarViewSettings ResolveFarViewSettings(ViewProfile profile)
        {
            return profile == ViewProfile.Title ? m_TitleSettings : m_OverviewSettings;
        }

        /// <summary>直近に Camera ビューで求めたカメラの地表高（m）。検証用。</summary>
        private float m_LastCameraHeight;

        // ---- 検証用カウンタ ----
        public int ManagedObjectCount => m_ObjectSlots.Count;

        // 比較用輪郭光の読み取り専用列挙。描画済みの視錐台リストは使わない。
        public void CollectRimGeometry(List<SpaceCasino.Rendering.ScreenEffectsGeometry> result)
        {
            foreach (var entry in m_Entries)
                for (int i = 0; i < entry.Objects.Count; i++)
                {
                    GameObject owner = entry.Objects[i];
                    if (owner == null || !owner.activeInHierarchy) continue;
                    foreach (var part in entry.Catalog.Parts)
                    {
                        if (part.LevelIndex != 0) continue;
                        result.Add(new SpaceCasino.Rendering.ScreenEffectsGeometry(part.Mesh, part.SubMeshIndex,
                            part.Material, entry.RootMatrices[i] * part.LocalMatrix, owner.GetInstanceID()));
                    }
                }
        }
        public int LastSubmittedInstanceCount { get; private set; }
        public int LastDrawCommandCount { get; private set; }
        public int SlotCount => m_SlotCount;

        /// <summary>遠景モードに入っているか（Play Mode 検証用）。</summary>
        public bool IsFarMode => m_IsFarMode;

        /// <summary>
        /// 地平線由来の間引きの有効/無効。
        /// ストア用アセットの撮影中だけ false にして、俯瞰で設置物が抜けた絵になるのを防ぐ。
        /// 撮影が終わったら必ず元の値へ戻すこと（負荷が跳ね上がるため常用は不可）。
        /// </summary>
        public bool EnableHorizonThinning
        {
            get => m_EnableHorizonThinning;
            set => m_EnableHorizonThinning = value;
        }

        /// <summary>直近に Camera ビューで求めたカメラの地表高（m）（Play Mode 検証用）。</summary>
        public float LastCameraHeight => m_LastCameraHeight;

        /// <summary>1ビューぶんのカリング結果（検証用）。</summary>
        public struct ViewStats
        {
            public BatchCullingViewType ViewType;
            public Vector3 CameraPosition;
            public int SplitCount;
            public int SubmittedInstanceCount;
            public int DrawCommandCount;
        }

        private readonly List<ViewStats> m_ViewStats = new List<ViewStats>();
        private int m_ViewStatsFrame = -1;

        /// <summary>
        /// このフレームに処理した全ビューの結果。
        /// ⚠️ HomeScene には UI カメラやカジノ惑星のカメラもあり、そこからは建築物が見えない。
        /// 「Main Camera から何本描いたか」を知りたいときは CameraPosition で絞り込むこと。
        /// </summary>
        public IReadOnlyList<ViewStats> LastFrameViewStats => m_ViewStats;

#if SPACECASINO_DEBUG
        // ---- デバッグ表示用 ----
        // ⚠️ ここは DebugToolsPanel からしか使わない。SPACECASINO_DEBUG が未定義の
        //    リリースビルドには一切含まれない。

        /// <summary>MeshLod モードで段を落とし始める距離（m）。</summary>
        public float MeshLodStartDistance
        {
            get => m_MeshLodStartDistance;
            set => m_MeshLodStartDistance = Mathf.Max(0f, value);
        }

        /// <summary>MeshLod モードで1段落とすごとの距離（m）。</summary>
        public float MeshLodStepDistance
        {
            get => m_MeshLodStepDistance;
            set => m_MeshLodStepDistance = Mathf.Max(0.1f, value);
        }

        /// <summary>
        /// LODGroup を持たないプレハブ（MeshLod / Single）の打ち切り距離（m）。0 で打ち切らない。
        /// この値はエントリのジョブ入力に焼かれるので、変更したら作り直しを要求する。
        /// </summary>
        public float DefaultCullDistance
        {
            get => m_DefaultCullDistance;
            set
            {
                float clamped = Mathf.Max(0f, value);
                if (Mathf.Approximately(clamped, m_DefaultCullDistance)) return;

                m_DefaultCullDistance = clamped;
                m_JobInputDirty = true;
            }
        }

        /// <summary>1個体の LOD 判定を、BuildObjectBrgCullJob と同じ式で解いた結果。</summary>
        public struct LodProbe
        {
            public string ObjectName;
            public BuildObjectBrgCatalog.LodMode Mode;
            public int LevelCount;

            /// <summary>カメラから個体までの距離（m）。ジョブが段の判定に使うのと同じ値。</summary>
            public float Distance;

            public float Scale;

            /// <summary>いま描かれている段。-1 なら描かれていない。</summary>
            public int Level;

            /// <summary>段 i の境界距離（m）。Single モードでは空。</summary>
            public float[] Boundaries;

            /// <summary>MeshLod / Single の打ち切り距離（m）。0 なら打ち切らない。</summary>
            public float CullDistance;

            /// <summary>地平線由来の消滅距離（m）。帯間引き適用後。0 なら間引き無効。</summary>
            public float DeathDistance;

            /// <summary>地平線由来の間引きで消えているか。</summary>
            public bool CulledByThinning;

            /// <summary>遠景ビューとして描かれているか（＝打ち切りも地平線間引きも行わない）。</summary>
            public bool IsFarView;

            public float CameraHeight;

            /// <summary>演出側から指定されているビュープロファイル。</summary>
            public ViewProfile Profile;

            /// <summary>視錐台の外に出ているか。</summary>
            public bool CulledByFrustum;

            /// <summary>遠景モードの一律間引きで消えているか。</summary>
            public bool CulledByFarStride;
        }

        /// <summary>視錐台平面の使い回しバッファ（デバッグ表示専用）。</summary>
        private readonly Plane[] m_ProbeFrustumPlanes = new Plane[6];

        /// <summary>
        /// 指定した設置物の LOD 状態を、実行時と同じ式で解いて返す。
        /// ⚠️ 実際のカリングはビューごとにジョブで走っており、ここはその再計算である。
        ///    式を変えるときは BuildObjectBrgCullJob 側と必ず揃えること。
        /// </summary>
        public bool TryProbeLod(GameObject obj, Camera camera, out LodProbe probe)
        {
            probe = default;
            if (obj == null || camera == null) return false;
            if (!m_ObjectSlots.TryGetValue(obj, out (int EntryIndex, int Ordinal) slot)) return false;
            if (slot.EntryIndex < 0 || slot.EntryIndex >= m_Entries.Count) return false;

            Entry entry = m_Entries[slot.EntryIndex];
            if (slot.Ordinal < 0 || slot.Ordinal >= entry.Positions.Count) return false;

            BuildObjectBrgCatalog.Entry catalog = entry.Catalog;
            Vector3 cameraPosition = camera.transform.position;
            float distance = Vector3.Distance(entry.Positions[slot.Ordinal], cameraPosition);
            float scale = entry.Scales[slot.Ordinal];
            int levelCount = Mathf.Clamp(catalog.LevelCount, 1, BuildObjectBrgCullJob.MaxLodLevels);

            probe.ObjectName = obj.name;
            probe.Mode = catalog.Mode;
            probe.LevelCount = levelCount;
            probe.Distance = distance;
            probe.Scale = scale;
            probe.Boundaries = Array.Empty<float>();

            // EmitDrawCommands と同じ手順で決める（表示と実挙動を食い違わせないため）。
            // 遠景かどうかはビュー単位。ここはメインカメラ相当の m_IsFarMode を使う。
            bool isFarView = m_IsFarMode;
            ViewProfile effectiveProfile =
                m_ViewProfile != ViewProfile.Normal ? m_ViewProfile : ViewProfile.Overview;
            FarViewSettings farSettings = ResolveFarViewSettings(effectiveProfile);
            probe.Profile = m_ViewProfile;
            probe.IsFarView = isFarView;

            // 惑星情報は EmitDrawCommands と同じく毎回読み直す（キャッシュすると 0 のまま固定される）。
            Vector3 planetCenter = m_PlanetCtrl != null ? m_PlanetCtrl.transform.position : transform.position;
            float planetRadius = m_PlanetCtrl != null ? Mathf.Max(0f, m_PlanetCtrl.PlanetRadius) : 0f;
            bool thinningEnabled = m_EnableHorizonThinning && planetRadius > 0f;
            float cameraHeight = Mathf.Max(0f, Vector3.Distance(cameraPosition, planetCenter) - planetRadius);
            probe.CameraHeight = cameraHeight;
            probe.Level = -1;

            // ⚠️ 以降はジョブ（BuildObjectBrgCullJob.Execute）と同じ順序で判定すること。
            //    順序を入れ替えると、実際には描かれているものを「消えている」と表示してしまう。

            // ① 視錐台。ジョブと同じ「平面までの符号付き距離 + 外接球半径」で判定する。
            //    TestPlanesAABB は positive-vertex 法なので実効半径が最大 √3 倍に膨らみ、ジョブより広くなる。
            GeometryUtility.CalculateFrustumPlanes(camera, m_ProbeFrustumPlanes);
            Vector3 position = entry.Positions[slot.Ordinal];
            float radius = catalog.BoundingRadius * scale;
            for (int i = 0; i < m_ProbeFrustumPlanes.Length; i++)
            {
                if (m_ProbeFrustumPlanes[i].GetDistanceToPoint(position) + radius >= 0f) continue;

                probe.CulledByFrustum = true;
                return true;
            }

            float objectHeight = catalog.BoundingHeight * scale;

            // ② 遠景ビュー。ジョブはここで打ち切りも地平線間引きも通さず、小物だけ一律間引く。
            if (isFarView)
            {
                if (farSettings.ThinStride > 1 && objectHeight < m_FarSmallHeight
                    && (ResolveFlatIndex(slot.EntryIndex, slot.Ordinal) % farSettings.ThinStride) != 0)
                {
                    probe.CulledByFarStride = true;
                    return true;
                }
            }
            // ③ 地平線由来の間引き。遠景ビューでは通らないので、通常時だけ計算する。
            else if (thinningEnabled)
            {
                probe.DeathDistance = CalculateDeathDistance(
                    planetRadius, cameraHeight, objectHeight, ResolveFlatIndex(slot.EntryIndex, slot.Ordinal));
                probe.CulledByThinning = distance >= probe.DeathDistance;
                if (probe.CulledByThinning) return true;
            }

            float meshLodStart = isFarView ? farSettings.MeshLodStartDistance : m_MeshLodStartDistance;
            float meshLodStep = Mathf.Max(
                0.1f, isFarView ? farSettings.MeshLodStepDistance : m_MeshLodStepDistance);

            switch (catalog.Mode)
            {
                case BuildObjectBrgCatalog.LodMode.Explicit:
                {
                    float[] factors = catalog.LevelSizeOverThreshold;
                    probe.Boundaries = CalculateExplicitBoundaries(
                        catalog, scale, camera, levelCount, isFarView, farSettings);

                    // 遠景ビューは打ち切らないので、境界を全部超えたら最下段のまま据え置く。
                    if (isFarView) probe.Level = levelCount - 1;

                    for (int i = 0; i < probe.Boundaries.Length; i++)
                    {
                        // ⚠️ ジョブが見ているのは係数の符号であって境界距離ではない。
                        //    scale や lodBias が 0 だと境界だけが 0 になり、判定が逆になる。
                        if (factors != null && i < factors.Length && factors[i] <= 0f)
                        {
                            probe.Level = i;
                            break;
                        }

                        if (distance < probe.Boundaries[i])
                        {
                            probe.Level = i;
                            break;
                        }
                    }
                    break;
                }

                case BuildObjectBrgCatalog.LodMode.MeshLod:
                {
                    // 遠景ビューは打ち切らない
                    probe.CullDistance = isFarView ? 0f : m_DefaultCullDistance;

                    // 最終段より先の境界は段のクランプで永遠に発火しないので出さない。
                    var boundaries = new float[Mathf.Max(0, levelCount - 1)];
                    for (int i = 0; i < boundaries.Length; i++)
                        boundaries[i] = meshLodStart + ((i + 1) * meshLodStep);
                    probe.Boundaries = boundaries;

                    probe.Level = probe.CullDistance > 0f && distance >= probe.CullDistance
                        ? -1
                        : Mathf.Clamp(Mathf.FloorToInt((distance - meshLodStart) / meshLodStep), 0, levelCount - 1);
                    break;
                }

                default:
                    probe.CullDistance = isFarView ? 0f : m_DefaultCullDistance;
                    probe.Level = probe.CullDistance > 0f && distance >= probe.CullDistance ? -1 : 0;
                    break;
            }

            return true;
        }

        /// <summary>BuildObjectBrgCullJob.ResolveExplicit と同じ境界距離。</summary>
        private float[] CalculateExplicitBoundaries(
            BuildObjectBrgCatalog.Entry catalog, float scale, Camera camera, int levelCount,
            bool isFarView, FarViewSettings farSettings)
        {
            float[] factors = catalog.LevelSizeOverThreshold;
            if (factors == null || factors.Length == 0) return Array.Empty<float>();

            float lodDistanceScale;
            if (camera.orthographic)
            {
                lodDistanceScale = float.MaxValue;
            }
            else
            {
                float halfAngleTan = Mathf.Tan(Mathf.Deg2Rad * camera.fieldOfView * 0.5f);

                // 遠景ビューでは lodBias を使わない（EmitDrawCommands と同じ理由）
                float distanceScale = isFarView
                    ? farSettings.ExplicitDistanceScale
                    : QualitySettings.lodBias * m_LodDistanceScale;
                lodDistanceScale = distanceScale / Mathf.Max(0.0001f, 2f * halfAngleTan);
            }

            int count = Mathf.Min(factors.Length, levelCount);
            var boundaries = new float[count];
            for (int i = 0; i < count; i++)
                boundaries[i] = factors[i] <= 0f ? 0f : factors[i] * scale * lodDistanceScale;

            return boundaries;
        }

        /// <summary>
        /// BuildObjectBrgCullJob.IsThinnedOut と同じ消滅距離（帯適用後）。
        /// クランプは RebuildJobInput がジョブへ渡すときと同じものを掛ける。
        /// </summary>
        private float CalculateDeathDistance(float planetRadius, float cameraHeight, float objectHeight, int flatIndex)
        {
            float camH = Mathf.Max(0f, cameraHeight);
            float objH = Mathf.Max(0.01f, objectHeight);
            float horizonEye = Mathf.Sqrt(Mathf.Max(0f,
                ((planetRadius + camH) * (planetRadius + camH)) - (planetRadius * planetRadius)));
            float horizonObj = Mathf.Sqrt(Mathf.Max(0f,
                ((planetRadius + objH) * (planetRadius + objH)) - (planetRadius * planetRadius)));
            float death = Mathf.Clamp((horizonEye + horizonObj) * Mathf.Max(1f, m_HorizonMargin),
                                      m_MinDeathDistance, Mathf.Max(m_MinDeathDistance, m_MaxDeathDistance));

            // 帯間引きは高さ ThinSmallHeight 未満の小物にだけ掛かる。
            int sparseStride = Mathf.Max(1, m_ThinSparseStride);
            float band = 1f;
            if (objH < m_ThinSmallHeight)
            {
                if ((flatIndex & 1) != 0) band = m_ThinBand0;
                else if ((flatIndex & 3) != 0) band = m_ThinBand1;
                else if (sparseStride > 1 && (flatIndex % sparseStride) != 0) band = m_ThinBand2;
            }

            return death * band;
        }

        /// <summary>
        /// ジョブが帯間引きの添字に使う「平坦化した個体配列上の位置」。
        /// ⚠️ entry.ObjectStart は RebuildJobInput でしか更新されず、設置物を増減した直後は古い。
        ///    ここで数え直さないと、1個増減しただけで偶奇が反転して消滅距離の表示が飛ぶ。
        /// </summary>
        private int ResolveFlatIndex(int entryIndex, int ordinal)
        {
            int start = 0;
            for (int i = 0; i < entryIndex && i < m_Entries.Count; i++)
                start += m_Entries[i].Objects.Count;

            return start + ordinal;
        }
#endif

        private void Awake()
        {
            BuildDataIndexMap();
        }

        private void OnEnable()
        {
            // 惑星本体は同じ GameObject に付いている。参照だけ保持し、半径は毎回読み直す。
            if (!TryGetComponent<PlanetCtrl>(out m_PlanetCtrl))
            {
                m_PlanetCtrl = null;
            }

            m_IsFarMode = false;
            s_Instance = this;

            // 無効化されている間に要求されたプロファイルを拾い直す（カジノ帰還・起動直後）。
            m_ViewProfile = s_PendingProfile;

            // ⚠️ ここで BRG を作らないと OnPerformCulling が一度も呼ばれない。
            // OnPerformCulling は BatchRendererGroup 自身のコールバックなので、
            // その中から生成しようとすると鶏と卵になり、何も描画されなくなる。
            EnsureBrg();
        }

        private void OnDisable()
        {
            if (s_Instance == this) s_Instance = null;

            Teardown();
        }

        private void OnDestroy()
        {
            Teardown();
        }

        private void BuildDataIndexMap()
        {
            m_DataByIndex.Clear();
            if (m_DataBase == null || m_DataBase.BuildObjList == null)
            {
                return;
            }

            foreach (BuildObjectData data in m_DataBase.BuildObjList)
            {
                if (data == null)
                {
                    continue;
                }

                m_DataByIndex[data.DataIndex] = data;
            }
        }

        // ─────────────────────────────────────────────
        // 公開 API
        // ─────────────────────────────────────────────

        /// <summary>配置済みオブジェクトを BRG の管理下へ入れ、GameObject 側の描画を止める。</summary>
        public void Add(GameObject obj, int dataIndex)
        {
            if (!m_UseBrg || obj == null)
            {
                return;
            }

            if (m_ObjectSlots.ContainsKey(obj))
            {
                return;
            }

            if (m_DataByIndex.Count == 0)
            {
                BuildDataIndexMap();
            }

            if (!m_DataByIndex.TryGetValue(dataIndex, out BuildObjectData data) || data.BuildObjPrefab == null)
            {
                return;
            }

            BuildObjectBrgCatalog.Entry catalog =
                BuildObjectBrgCatalog.Get(dataIndex, data.BuildObjPrefab);
            if (!catalog.Supported)
            {
                // BRG で描けないものは従来どおり GameObject 描画に任せる
                return;
            }

            Entry entry = GetOrCreateEntry(dataIndex, catalog);

            int ordinal = entry.Objects.Count;
            Transform objTransform = obj.transform;
            Vector3 lossyScale = objTransform.lossyScale;

            entry.Objects.Add(obj);
            entry.RootMatrices.Add(objTransform.localToWorldMatrix);
            entry.Positions.Add(objTransform.position);
            entry.ShadowSectors.Add((byte)HomePlanet.HomePlanetUniformLight.GetShadowSector(
                objTransform.position, m_PlanetCtrl != null ? m_PlanetCtrl.transform : transform));
            entry.Scales.Add(Mathf.Max(
                Mathf.Abs(lossyScale.x), Mathf.Max(Mathf.Abs(lossyScale.y), Mathf.Abs(lossyScale.z))));
            m_ObjectSlots[obj] = (m_DataIndexToEntry[dataIndex], ordinal);

            DisableGameObjectRendering(obj);

            if (ordinal >= entry.Capacity)
            {
                entry.Capacity = Mathf.Max(InitialCapacity, entry.Capacity * 2);
                m_LayoutDirty = true;
            }

            m_UploadDirty = true;
            m_JobInputDirty = true;
        }

        /// <summary>この GameObject を BRG が描画中か（＝ MeshRenderer が無効化されているか）。</summary>
        public bool IsManaged(GameObject obj)
        {
            return obj != null && m_ObjectSlots.ContainsKey(obj);
        }

        /// <summary>
        /// 登録済み配置物のワールド行列を、現在の Transform の値で取り直す。
        ///
        /// ⚠️ BRG の行列は Add した瞬間のスナップショットであり、Transform の移動を追わない。
        ///    さらに Add は MeshRenderer を無効化するため、行列が古いままだと
        ///    「古い位置にしか描かれず、GameObject 側も描かない」という状態になる。
        ///    配置物を動かしたら必ずこれを呼ぶこと。
        ///
        /// 付け直し（Remove → Add）ではなくスロットを直接書き換える。
        /// 付け直すと序数が振り直され、MeshRenderer の無効化もやり直しになるため。
        /// </summary>
        /// <returns>実際に更新したら true。BRG 管理下でなければ false。</returns>
        public bool RefreshTransform(GameObject obj)
        {
            if (obj == null) return false;
            if (!m_ObjectSlots.TryGetValue(obj, out (int EntryIndex, int Ordinal) slot)) return false;
            if (slot.EntryIndex < 0 || slot.EntryIndex >= m_Entries.Count) return false;

            Entry entry = m_Entries[slot.EntryIndex];
            if (slot.Ordinal < 0 || slot.Ordinal >= entry.Objects.Count) return false;

            Transform objTransform = obj.transform;
            Vector3 lossyScale = objTransform.lossyScale;

            entry.RootMatrices[slot.Ordinal] = objTransform.localToWorldMatrix;
            entry.Positions[slot.Ordinal] = objTransform.position;
            entry.ShadowSectors[slot.Ordinal] = (byte)HomePlanet.HomePlanetUniformLight.GetShadowSector(
                objTransform.position, m_PlanetCtrl != null ? m_PlanetCtrl.transform : transform);
            entry.Scales[slot.Ordinal] = Mathf.Max(
                Mathf.Abs(lossyScale.x), Mathf.Max(Mathf.Abs(lossyScale.y), Mathf.Abs(lossyScale.z)));

            // 行列バッファの再アップロードと、カリング用ジョブ入力の作り直しを両方要求する。
            // 位置が変わるので m_JobInputDirty を立て忘れると視錐台カリングが古い位置で判定する。
            m_UploadDirty = true;
            m_JobInputDirty = true;
            return true;
        }

        /// <summary>管理下から外し、GameObject 側の描画を元に戻す。</summary>
        public void Remove(GameObject obj)
        {
            if (obj == null || !m_ObjectSlots.TryGetValue(obj, out (int EntryIndex, int Ordinal) slot))
            {
                return;
            }

            Entry entry = m_Entries[slot.EntryIndex];
            int last = entry.Objects.Count - 1;

            // 末尾を空いた序数へ移す
            if (slot.Ordinal != last)
            {
                GameObject moved = entry.Objects[last];
                entry.Objects[slot.Ordinal] = moved;
                entry.RootMatrices[slot.Ordinal] = entry.RootMatrices[last];
                entry.Positions[slot.Ordinal] = entry.Positions[last];
                entry.ShadowSectors[slot.Ordinal] = entry.ShadowSectors[last];
                entry.Scales[slot.Ordinal] = entry.Scales[last];
                if (moved != null)
                {
                    m_ObjectSlots[moved] = (slot.EntryIndex, slot.Ordinal);
                }
            }

            entry.Objects.RemoveAt(last);
            entry.RootMatrices.RemoveAt(last);
            entry.Positions.RemoveAt(last);
            entry.ShadowSectors.RemoveAt(last);
            entry.Scales.RemoveAt(last);
            m_ObjectSlots.Remove(obj);

            RestoreGameObjectRendering(obj);
            m_UploadDirty = true;
            m_JobInputDirty = true;
        }

        /// <summary>全て管理下から外す。</summary>
        public void Clear()
        {
            foreach (KeyValuePair<GameObject, (int, int)> pair in m_ObjectSlots)
            {
                RestoreGameObjectRendering(pair.Key);
            }

            m_ObjectSlots.Clear();
            foreach (Entry entry in m_Entries)
            {
                entry.Objects.Clear();
                entry.RootMatrices.Clear();
                entry.Positions.Clear();
                entry.Scales.Clear();
            }

            m_UploadDirty = true;
            m_JobInputDirty = true;
        }

        // ─────────────────────────────────────────────
        // GameObject 側の描画制御
        // ─────────────────────────────────────────────

        /// <summary>
        /// MeshRenderer と LODGroup だけを無効化する。
        /// ⚠️ VFXRenderer（設置エフェクト）と DecalProjector は絶対に触らないこと。
        /// </summary>
        private void DisableGameObjectRendering(GameObject obj)
        {
            m_RendererBuffer.Clear();
            obj.GetComponentsInChildren(true, m_RendererBuffer);
            for (int i = 0; i < m_RendererBuffer.Count; i++)
            {
                m_RendererBuffer[i].enabled = false;
            }

            m_LodGroupBuffer.Clear();
            obj.GetComponentsInChildren(true, m_LodGroupBuffer);
            for (int i = 0; i < m_LodGroupBuffer.Count; i++)
            {
                m_LodGroupBuffer[i].enabled = false;
            }
        }

        /// <summary>
        /// GameObject 側の描画を元に戻す。
        /// ⚠️ Renderer は LODGroup 管理下のものも含めて一律 enabled = true に戻すこと。
        ///    LODGroup は「描画時に」LOD段を選んでカリングする。renderer.enabled はその判断を上書きしないので、
        ///    LOD0 の Renderer だけを有効にすると、LODGroup が LOD1/LOD2 を選んでいる距離では
        ///    有効な Renderer が全部 LOD カリングされて何も描画されなくなる（実測で確認済み）。
        ///    全段を enabled = true にしても、実際に描かれるのは LODGroup が選んだ1段だけなので重複描画にはならない。
        /// </summary>
        private void RestoreGameObjectRendering(GameObject obj)
        {
            if (obj == null)
            {
                return;
            }

            m_RendererBuffer.Clear();
            obj.GetComponentsInChildren(true, m_RendererBuffer);
            for (int i = 0; i < m_RendererBuffer.Count; i++)
            {
                m_RendererBuffer[i].enabled = true;
            }

            m_LodGroupBuffer.Clear();
            obj.GetComponentsInChildren(true, m_LodGroupBuffer);
            for (int i = 0; i < m_LodGroupBuffer.Count; i++)
            {
                m_LodGroupBuffer[i].enabled = true;
            }
        }

        private Entry GetOrCreateEntry(int dataIndex, BuildObjectBrgCatalog.Entry catalog)
        {
            if (m_DataIndexToEntry.TryGetValue(dataIndex, out int existing))
            {
                return m_Entries[existing];
            }

            Entry entry = new Entry
            {
                Catalog = catalog,
                Capacity = InitialCapacity,
                SlotBase = new int[catalog.Parts.Length],
                MeshIDs = new BatchMeshID[catalog.Parts.Length],
                MaterialIDs = new BatchMaterialID[catalog.Parts.Length],
                NeedsShadowProxy = new bool[catalog.Parts.Length]
            };

            m_DataIndexToEntry[dataIndex] = m_Entries.Count;
            m_Entries.Add(entry);
            RegisterEntryResources(entry);
            m_LayoutDirty = true;
            return entry;
        }

        // ─────────────────────────────────────────────
        // レイアウト構築とアップロード
        // ─────────────────────────────────────────────

        private void EnsureBrg()
        {
            if (m_Brg != null)
            {
                return;
            }

            m_Brg = new BatchRendererGroup(OnPerformCulling, IntPtr.Zero);
            m_Brg.SetGlobalBounds(m_GlobalBounds);
            Shader shadowShader = Shader.Find("Universal Render Pipeline/Lit");
            if (shadowShader != null)
            {
                m_ShadowProxyMaterial = new Material(shadowShader)
                {
                    name = "BuildObjectShadowProxy",
                    hideFlags = HideFlags.HideAndDontSave,
                    enableInstancing = true
                };
                m_ShadowProxyMaterialID = m_Brg.RegisterMaterial(m_ShadowProxyMaterial);
            }
            else
            {
                Debug.LogError("建築物の影用 URP Lit シェーダーが見つかりません。");
            }

            // BRG を作り直したので、既存エントリのメッシュ／マテリアル ID は無効。張り直す。
            for (int e = 0; e < m_Entries.Count; e++)
            {
                m_Entries[e].ResourcesRegistered = false;
                RegisterEntryResources(m_Entries[e]);
            }

            m_LayoutDirty = true;
        }

        /// <summary>エントリのメッシュ／マテリアルを BRG へ登録する（1エントリにつき1回だけ）。</summary>
        private void RegisterEntryResources(Entry entry)
        {
            if (m_Brg == null || entry.ResourcesRegistered)
            {
                return;
            }

            BuildObjectBrgCatalog.Part[] parts = entry.Catalog.Parts;
            if (entry.MeshIDs.Length != parts.Length)
            {
                entry.MeshIDs = new BatchMeshID[parts.Length];
                entry.MaterialIDs = new BatchMaterialID[parts.Length];
                entry.NeedsShadowProxy = new bool[parts.Length];
            }

            for (int p = 0; p < parts.Length; p++)
            {
                entry.MeshIDs[p] = m_Brg.RegisterMesh(parts[p].Mesh);
                entry.MaterialIDs[p] = m_Brg.RegisterMaterial(parts[p].Material);
                // 発光・透明材の見た目を変えず、不透明材だけ影ビューで形状を補う。
                entry.NeedsShadowProxy[p] = m_ShadowProxyMaterial != null
                    && parts[p].Material.renderQueue <= 2500
                    && parts[p].Material.FindPass("ShadowCaster") < 0;
            }

            entry.ResourcesRegistered = true;
        }

        private static NativeArray<T> ToNative<T>(List<T> list) where T : struct
        {
            NativeArray<T> array = new NativeArray<T>(
                list.Count, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < list.Count; i++)
            {
                array[i] = list[i];
            }

            return array;
        }

        private static void DisposeIfCreated<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated)
            {
                array.Dispose();
            }
        }

        private void DisposeJobArrays()
        {
            DisposeIfCreated(ref m_JobPositions);
            DisposeIfCreated(ref m_JobScales);
            DisposeIfCreated(ref m_JobObjectEntry);
            DisposeIfCreated(ref m_JobEntries);
            DisposeIfCreated(ref m_JobLevelFactors);
            DisposeIfCreated(ref m_JobVisibility);
            DisposeIfCreated(ref m_JobGroupEntry);
            DisposeIfCreated(ref m_JobGroupLevel);
            DisposeIfCreated(ref m_JobGroupSlotBase);
            DisposeIfCreated(ref m_JobGroupVisibleBase);
            DisposeIfCreated(ref m_JobVisibleInstances);
            DisposeIfCreated(ref m_JobGroupSplitCounts);
        }

        private void Teardown()
        {
            if (m_Brg != null)
            {
                if (m_HasBatch)
                {
                    m_Brg.RemoveBatch(m_BatchID);
                    m_HasBatch = false;
                }

                m_Brg.Dispose();
                m_Brg = null;
            }
            if (m_ShadowProxyMaterial != null)
            {
                if (Application.isPlaying) Destroy(m_ShadowProxyMaterial);
                else DestroyImmediate(m_ShadowProxyMaterial);
                m_ShadowProxyMaterial = null;
            }

            if (m_InstanceBuffer != null)
            {
                m_InstanceBuffer.Dispose();
                m_InstanceBuffer = null;
            }

            if (m_Raw.IsCreated)
            {
                m_Raw.Dispose();
            }

            DisposeJobArrays();

            foreach (Entry entry in m_Entries)
            {
                entry.MeshIDs = Array.Empty<BatchMeshID>();
                entry.MaterialIDs = Array.Empty<BatchMaterialID>();
                entry.NeedsShadowProxy = Array.Empty<bool>();
                entry.ResourcesRegistered = false;
            }

            m_SlotCount = 0;
            m_LayoutDirty = true;
        }

        /// <summary>スロット配置を組み直し、バッファとバッチを作り直す。容量が変わったときだけ呼ぶ。</summary>
        private void RebuildLayout()
        {
            m_LayoutDirty = false;
            EnsureBrg();

            int cursor = 0;
            for (int e = 0; e < m_Entries.Count; e++)
            {
                Entry entry = m_Entries[e];
                if (entry.Capacity <= 0)
                {
                    entry.Capacity = InitialCapacity;
                }

                BuildObjectBrgCatalog.Part[] parts = entry.Catalog.Parts;
                if (entry.SlotBase.Length != parts.Length)
                {
                    entry.SlotBase = new int[parts.Length];
                }

                // メッシュ／マテリアルの登録は GetOrCreateEntry / EnsureBrg で済んでいる。
                // ここで再登録すると BRG の参照カウントが増え続けるので絶対に行わないこと。
                RegisterEntryResources(entry);

                for (int p = 0; p < parts.Length; p++)
                {
                    entry.SlotBase[p] = cursor;
                    cursor += entry.Capacity;
                }
            }

            m_SlotCount = cursor;

            // ── グループ（= パーツ × 段）を組む ──
            // Explicit は「パーツ自身が段を持つ」ので パーツ1個 = グループ1個。
            // MeshLod は「同じパーツを段の数だけ」使うので パーツ1個 = グループ LevelCount 個。
            // Single は パーツ1個 = グループ1個。
            List<int> groupEntry = new List<int>();
            List<int> groupPart = new List<int>();
            List<int> groupLevel = new List<int>();
            List<int> groupSlotBase = new List<int>();
            List<int> groupVisibleBase = new List<int>();
            List<ushort> groupMeshLod = new List<ushort>();
            int visibleCursor = 0;

            for (int e = 0; e < m_Entries.Count; e++)
            {
                Entry entry = m_Entries[e];
                BuildObjectBrgCatalog.Entry catalog = entry.Catalog;
                BuildObjectBrgCatalog.Part[] parts = catalog.Parts;
                entry.GroupStart = groupEntry.Count;

                int levelCount = Mathf.Clamp(catalog.LevelCount, 1, BuildObjectBrgCullJob.MaxLodLevels);
                for (int p = 0; p < parts.Length; p++)
                {
                    if (catalog.Mode == BuildObjectBrgCatalog.LodMode.MeshLod)
                    {
                        for (int lv = 0; lv < levelCount; lv++)
                        {
                            groupEntry.Add(e);
                            groupPart.Add(p);
                            groupLevel.Add(lv);
                            groupSlotBase.Add(entry.SlotBase[p]);
                            groupVisibleBase.Add(visibleCursor);
                            groupMeshLod.Add((ushort)Mathf.Min(lv, Mathf.Max(1, parts[p].MeshLodCount) - 1));
                            visibleCursor += entry.Capacity;
                        }
                    }
                    else
                    {
                        groupEntry.Add(e);
                        groupPart.Add(p);
                        groupLevel.Add(parts[p].LevelIndex);
                        groupSlotBase.Add(entry.SlotBase[p]);
                        groupVisibleBase.Add(visibleCursor);
                        groupMeshLod.Add(0);
                        visibleCursor += entry.Capacity;
                    }
                }

                entry.GroupCount = groupEntry.Count - entry.GroupStart;
            }

            m_GroupCount = groupEntry.Count;
            m_VisibleStride = visibleCursor;
            m_GroupEntryIndex = groupEntry.ToArray();
            m_GroupPartIndex = groupPart.ToArray();
            m_GroupActiveMeshLod = groupMeshLod.ToArray();
            int sectorSlots = m_GroupCount * MaxSplitCount
                * HomePlanet.HomePlanetUniformLight.ShadowSectorCount;
            m_SectorVisibleCounts = new int[sectorSlots];
            m_SectorVisibleEnds = new int[sectorSlots];

            DisposeJobArrays();
            if (m_GroupCount > 0)
            {
                m_JobGroupEntry = ToNative(groupEntry);
                m_JobGroupLevel = ToNative(groupLevel);
                m_JobGroupSlotBase = ToNative(groupSlotBase);
                m_JobGroupVisibleBase = ToNative(groupVisibleBase);
                m_JobGroupSplitCounts = new NativeArray<int>(
                    m_GroupCount * MaxSplitCount, Allocator.Persistent, NativeArrayOptions.ClearMemory);
                m_JobVisibleInstances = new NativeArray<int>(
                    m_VisibleStride * MaxSplitCount, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            }

            m_JobInputDirty = true;

            if (m_HasBatch)
            {
                m_Brg.RemoveBatch(m_BatchID);
                m_HasBatch = false;
            }

            if (m_InstanceBuffer != null)
            {
                m_InstanceBuffer.Dispose();
                m_InstanceBuffer = null;
            }

            if (m_Raw.IsCreated)
            {
                m_Raw.Dispose();
            }

            if (m_SlotCount == 0)
            {
                return;
            }

            int headerInts = HeaderBytes / 4;
            int matrixInts = PackedMatrixBytes / 4;
            int totalInts = headerInts + (matrixInts * 2 * m_SlotCount);

            m_Raw = new NativeArray<int>(totalInts, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            m_InstanceBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Raw, totalInts, 4);

            NativeArray<MetadataValue> metadata = new NativeArray<MetadataValue>(2, Allocator.Temp);

            // 0x80000000 を立てるとインスタンスごとの値として扱われる
            metadata[0] = new MetadataValue
            {
                NameID = Shader.PropertyToID("unity_ObjectToWorld"),
                Value = 0x80000000 | (uint)HeaderBytes
            };
            metadata[1] = new MetadataValue
            {
                NameID = Shader.PropertyToID("unity_WorldToObject"),
                Value = 0x80000000 | (uint)(HeaderBytes + (PackedMatrixBytes * m_SlotCount))
            };

            m_BatchID = m_Brg.AddBatch(metadata, m_InstanceBuffer.bufferHandle);
            metadata.Dispose();
            m_HasBatch = true;
            m_UploadDirty = true;
        }

        /// <summary>全スロットの行列を焼き直して GPU へ送る。</summary>
        private unsafe void UploadInstanceBuffer()
        {
            m_UploadDirty = false;
            if (m_SlotCount == 0 || !m_Raw.IsCreated || m_InstanceBuffer == null)
            {
                return;
            }

            int headerInts = HeaderBytes / 4;
            PackedMatrix* matrices = (PackedMatrix*)((int*)m_Raw.GetUnsafePtr() + headerInts);

            Bounds bounds = new Bounds();
            bool hasBounds = false;

            for (int e = 0; e < m_Entries.Count; e++)
            {
                Entry entry = m_Entries[e];
                BuildObjectBrgCatalog.Part[] parts = entry.Catalog.Parts;
                int count = entry.Objects.Count;

                for (int p = 0; p < parts.Length; p++)
                {
                    int baseSlot = entry.SlotBase[p];
                    Matrix4x4 localMatrix = parts[p].LocalMatrix;

                    for (int k = 0; k < count; k++)
                    {
                        Matrix4x4 world = entry.RootMatrices[k] * localMatrix;
                        matrices[baseSlot + k] = PackedMatrix.From(world);
                        matrices[m_SlotCount + baseSlot + k] = PackedMatrix.From(world.inverse);
                    }
                }

                float radius = entry.Catalog.BoundingRadius;
                for (int k = 0; k < count; k++)
                {
                    Bounds objectBounds = new Bounds(
                        entry.Positions[k], Vector3.one * (radius * entry.Scales[k] * 2f));
                    if (hasBounds)
                    {
                        bounds.Encapsulate(objectBounds);
                    }
                    else
                    {
                        bounds = objectBounds;
                        hasBounds = true;
                    }
                }
            }

            m_InstanceBuffer.SetData(m_Raw);

            if (hasBounds)
            {
                m_GlobalBounds = bounds;
                m_Brg?.SetGlobalBounds(m_GlobalBounds);
            }
        }

        /// <summary>個体の位置・スケール・エントリ対応をジョブ用の平坦配列へ作り直す。</summary>
        private void RebuildJobInput()
        {
            m_JobInputDirty = false;

            int total = 0;
            for (int e = 0; e < m_Entries.Count; e++)
            {
                total += m_Entries[e].Objects.Count;
            }

            DisposeIfCreated(ref m_JobPositions);
            DisposeIfCreated(ref m_JobScales);
            DisposeIfCreated(ref m_JobObjectEntry);
            DisposeIfCreated(ref m_JobVisibility);
            DisposeIfCreated(ref m_JobEntries);
            DisposeIfCreated(ref m_JobLevelFactors);

            if (total == 0 || m_Entries.Count == 0)
            {
                return;
            }

            m_JobPositions = new NativeArray<float3>(total, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            m_JobScales = new NativeArray<float>(total, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            m_JobObjectEntry = new NativeArray<int>(total, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            m_JobVisibility = new NativeArray<BuildObjectBrgVisibility>(
                total, Allocator.Persistent, NativeArrayOptions.ClearMemory);

            List<float> factors = new List<float>();
            NativeArray<BuildObjectBrgEntryParam> entryParams = new NativeArray<BuildObjectBrgEntryParam>(
                m_Entries.Count, Allocator.Persistent, NativeArrayOptions.ClearMemory);

            int cursor = 0;
            for (int e = 0; e < m_Entries.Count; e++)
            {
                Entry entry = m_Entries[e];
                BuildObjectBrgCatalog.Entry catalog = entry.Catalog;
                entry.ObjectStart = cursor;

                int factorStart = factors.Count;
                float[] src = catalog.LevelSizeOverThreshold;
                if (src != null)
                {
                    for (int i = 0; i < src.Length; i++)
                    {
                        factors.Add(src[i]);
                    }
                }

                entryParams[e] = new BuildObjectBrgEntryParam
                {
                    ObjectStart = cursor,
                    ObjectCount = entry.Objects.Count,
                    LevelCount = Mathf.Clamp(catalog.LevelCount, 1, BuildObjectBrgCullJob.MaxLodLevels),
                    LodMode = (int)catalog.Mode,
                    FactorStart = factorStart,
                    FactorCount = factors.Count - factorStart,
                    BoundingRadius = catalog.BoundingRadius,
                    BoundingHeight = catalog.BoundingHeight,
                    CullDistance = catalog.Mode == BuildObjectBrgCatalog.LodMode.Explicit
                        ? 0f
                        : m_DefaultCullDistance
                };

                for (int k = 0; k < entry.Objects.Count; k++)
                {
                    m_JobPositions[cursor] = entry.Positions[k];
                    m_JobScales[cursor] = entry.Scales[k];
                    m_JobObjectEntry[cursor] = e;
                    cursor++;
                }
            }

            m_JobEntries = entryParams;
            m_JobLevelFactors = factors.Count > 0
                ? ToNative(factors)
                : new NativeArray<float>(1, Allocator.Persistent, NativeArrayOptions.ClearMemory);
        }

        /// <summary>
        /// このビューがゲームカメラ（Camera.main）のものかを、カリングに渡された
        /// カメラ位置との一致で判定する。BatchCullingContext は Camera 参照を持たないため位置で見る。
        /// </summary>
        private static bool IsMainCameraView(Vector3 viewCameraPosition)
        {
            Camera main = Camera.main;
            if (main == null) return false;
            return (main.transform.position - viewCameraPosition).sqrMagnitude < 0.0001f;
        }

        /// <summary>ヒステリシス付きで遠景モードを切り替える。呼び出しはゲームカメラのビュー限定。</summary>
        private void UpdateFarMode(float cameraHeight)
        {
            if (m_IsFarMode)
            {
                if (cameraHeight < m_FarModeDistance - m_FarModeHysteresis)
                {
                    m_IsFarMode = false;
                }

                return;
            }

            if (cameraHeight > m_FarModeDistance)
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
            // ⚠️ ここでリセットしないこと。リセットはフレームが変わったときに
            // RecordViewStats がまとめて行う。ビューごとに 0 に戻すと、
            // 建築物が見えない UI カメラが最後に処理された時点で 0 になってしまう。
            bool isCameraView = cullingContext.viewType == BatchCullingViewType.Camera;

            if (m_LayoutDirty)
            {
                RebuildLayout();
            }

            if (m_UploadDirty)
            {
                UploadInstanceBuffer();
            }

            if (!m_UseBrg || !m_HasBatch || m_SlotCount == 0)
            {
                return default;
            }

            // ピッキングや選択アウトラインは扱わない（ID を用意していないため）
            if (cullingContext.viewType != BatchCullingViewType.Camera
                && cullingContext.viewType != BatchCullingViewType.Light)
            {
                return default;
            }

            EmitDrawCommands(cullingContext, cullingOutput, isCameraView);
            return default;
        }

        private unsafe void EmitDrawCommands(
            BatchCullingContext cullingContext, BatchCullingOutput cullingOutput, bool recordStats)
        {
            if (m_GroupCount == 0 || !m_JobVisibleInstances.IsCreated)
            {
                return;
            }

            if (m_JobInputDirty)
            {
                RebuildJobInput();
            }

            if (!m_JobPositions.IsCreated || m_JobPositions.Length == 0)
            {
                return;
            }

            LODParameters lodParameters = cullingContext.lodParameters;

            // ── 惑星情報（地平線由来の間引き用）──
            // ⚠️ PlanetRadius は毎回読み直す。SphereCollider が未解決の間は 0 を返すので、
            //    OnEnable で一度キャッシュすると 0 のまま固定され、間引きが恒久的に無効になる。
            Vector3 planetCenter = m_PlanetCtrl != null ? m_PlanetCtrl.transform.position : transform.position;
            float planetRadius = m_PlanetCtrl != null ? Mathf.Max(0f, m_PlanetCtrl.PlanetRadius) : 0f;
            bool thinningEnabled = m_EnableHorizonThinning && planetRadius > 0f;

            float cameraHeight = Mathf.Max(
                0f, Vector3.Distance(lodParameters.cameraPosition, planetCenter) - planetRadius);

            // ── 遠景モードはビュー単位で決める ──
            // ⚠️ ここを共有フィールド1つで持ってはいけない。
            //    OnPerformCulling は「そのフレームに描画される全カメラ」で呼ばれ、実測では
            //    HomeScene に12台のカメラがある（UI Camera (0,-115.5,0)、カジノ惑星の __G / __CS4 など）。
            //    共有状態にすると最後に処理されたカメラが勝ち、UI カメラの高さ 65.5m によって
            //    地表を歩いていても常に遠景モードになってしまう（2026-08-03 に実測で確認）。
            //    ヒステリシスの状態はゲームカメラ（Camera.main）のビューでだけ更新し、
            //    それ以外のビューはそのビュー自身の高さでしきい値判定する。
            bool viewFarMode;
            if (!thinningEnabled)
            {
                viewFarMode = false;
                if (recordStats && IsMainCameraView(lodParameters.cameraPosition))
                {
                    m_IsFarMode = false;
                    m_LastCameraHeight = cameraHeight;
                }
            }
            else if (recordStats && IsMainCameraView(lodParameters.cameraPosition))
            {
                // ゲームカメラのビュー。ヒステリシス付きで状態を進める。
                m_LastCameraHeight = cameraHeight;
                UpdateFarMode(cameraHeight);
                viewFarMode = m_IsFarMode;
            }
            else
            {
                // それ以外のビュー（UI カメラ・別惑星のカメラ・影ビュー）はこのビュー単体で判定する。
                viewFarMode = cameraHeight > m_FarModeDistance;
            }

            // ⚠️ 遠景かどうかは必ずビュー単位（viewFarMode）で決めること。
            //    ここをプロファイル由来の共有状態にすると、UIカメラ・影スプリット・別惑星のカメラまで
            //    一律に遠景扱いになり、上のコメントが警告している「最後に処理したカメラが勝つ」のと
            //    同じ壊れ方をする（影カリングからも打ち切りと地平線間引きが消える）。
            //    プロファイルは「遠景のときにどの設定を使うか」だけを決める。
            bool isFarView = viewFarMode;

            // 明示指定が Normal のままでも遠景に出ることがある（SetViewProfile の呼び忘れ・演出の途中）。
            // そのときは概観の設定で描く。
            ViewProfile effectiveProfile =
                m_ViewProfile != ViewProfile.Normal ? m_ViewProfile : ViewProfile.Overview;
            FarViewSettings farSettings = ResolveFarViewSettings(effectiveProfile);

            // Unity の LODGroup と同じ式で画面占有率を距離に換算する。
            //   relativeHeight = size / (distance × 2 × tan(fov/2))
            // ⚠️ 遠景ビューでは QualitySettings.lodBias を使わない。
            //    概観モードでは CameraManager.ApplyOverviewLodBiasOverride() が lodBias を 1000 にするため、
            //    プロファイルの倍率と掛け合わせると桁が壊れる。遠景の距離感はプロファイルだけで決める。
            //    （タイトル復帰経路はこの override を通らず lodBias は 1〜4 のままだが、扱いは揃えておく）
            float lodDistanceScale;
            if (lodParameters.isOrthographic)
            {
                lodDistanceScale = float.MaxValue;
            }
            else
            {
                float halfAngleTan = Mathf.Tan(Mathf.Deg2Rad * lodParameters.fieldOfView * 0.5f);
                float distanceScale = isFarView
                    ? farSettings.ExplicitDistanceScale
                    : QualitySettings.lodBias * m_LodDistanceScale;
                lodDistanceScale = distanceScale / Mathf.Max(0.0001f, 2f * halfAngleTan);
            }

            // 視錐台平面をジョブで扱える形に写す
            int planeCount = cullingContext.cullingPlanes.Length;
            NativeArray<float4> planes = new NativeArray<float4>(
                planeCount, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < planeCount; i++)
            {
                Plane plane = cullingContext.cullingPlanes[i];
                planes[i] = new float4(plane.normal.x, plane.normal.y, plane.normal.z, plane.distance);
            }

            int splitCount = Mathf.Clamp(
                Mathf.Max(1, cullingContext.cullingSplits.Length), 1, MaxSplitCount);
            NativeArray<BuildObjectBrgRange> splitPlanes = new NativeArray<BuildObjectBrgRange>(
                splitCount, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            if (cullingContext.cullingSplits.Length == 0)
            {
                splitPlanes[0] = new BuildObjectBrgRange { Start = 0, Count = planeCount };
            }
            else
            {
                for (int i = 0; i < splitCount; i++)
                {
                    CullingSplit split = cullingContext.cullingSplits[i];
                    splitPlanes[i] = new BuildObjectBrgRange
                    {
                        Start = split.cullingPlaneOffset,
                        Count = split.cullingPlaneCount
                    };
                }
            }

            BuildObjectBrgCullJob cullJob = new BuildObjectBrgCullJob
            {
                Positions = m_JobPositions,
                Scales = m_JobScales,
                ObjectEntry = m_JobObjectEntry,
                Entries = m_JobEntries,
                LevelFactors = m_JobLevelFactors,
                Planes = planes,
                SplitPlanes = splitPlanes,
                Result = m_JobVisibility,
                CameraPosition = lodParameters.cameraPosition,
                LodDistanceScale = lodDistanceScale,
                MeshLodStartDistance = isFarView ? farSettings.MeshLodStartDistance : m_MeshLodStartDistance,
                MeshLodStepDistance = Mathf.Max(
                    0.1f, isFarView ? farSettings.MeshLodStepDistance : m_MeshLodStepDistance),
                LodTransitionWidth = m_LodTransitionWidth,

                // 間引き・遠景。thinningEnabled が false のときは PlanetRadius = 0 を渡して従来挙動に戻す。
                PlanetRadius = thinningEnabled ? planetRadius : 0f,
                CameraHeight = cameraHeight,
                HorizonMargin = Mathf.Max(1f, m_HorizonMargin),
                MinDeathDistance = m_MinDeathDistance,
                MaxDeathDistance = Mathf.Max(m_MinDeathDistance, m_MaxDeathDistance),
                ThinBand0 = m_ThinBand0,
                ThinBand1 = m_ThinBand1,
                ThinBand2 = m_ThinBand2,
                ThinSparseStride = Mathf.Max(1, m_ThinSparseStride),
                ThinSmallHeight = m_ThinSmallHeight,
                ThinFadeWidth = m_ThinFadeWidth,
                IsFarView = isFarView,
                FarStride = Mathf.Max(1, farSettings.ThinStride),
                FarSmallHeight = m_FarSmallHeight
            };

            BuildObjectBrgEmitJob emitJob = new BuildObjectBrgEmitJob
            {
                Visibility = m_JobVisibility,
                Entries = m_JobEntries,
                GroupEntry = m_JobGroupEntry,
                GroupLevel = m_JobGroupLevel,
                GroupSlotBase = m_JobGroupSlotBase,
                GroupVisibleBase = m_JobGroupVisibleBase,
                VisibleInstances = m_JobVisibleInstances,
                GroupSplitCounts = m_JobGroupSplitCounts,
                VisibleStride = m_VisibleStride,
                SplitCount = splitCount
            };

            // ドローコマンドをこの場で組み立てるので、ここで完了させる。
            JobHandle cullHandle = cullJob.Schedule(m_JobPositions.Length, 64);
            emitJob.Schedule(m_GroupCount * splitCount, 8, cullHandle).Complete();
            planes.Dispose();
            splitPlanes.Dispose();

            int maxCommands = m_GroupCount * splitCount
                * HomePlanet.HomePlanetUniformLight.ShadowSectorCount;
            BatchDrawCommand* commands = (BatchDrawCommand*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<BatchDrawCommand>() * maxCommands,
                UnsafeUtility.AlignOf<BatchDrawCommand>(),
                Allocator.TempJob);
            BatchDrawRange* drawRanges = (BatchDrawRange*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<BatchDrawRange>() * maxCommands,
                UnsafeUtility.AlignOf<BatchDrawRange>(),
                Allocator.TempJob);

            int visibleTotal = m_VisibleStride * splitCount;
            int* visibleInstances = (int*)UnsafeUtility.Malloc(
                sizeof(int) * visibleTotal, UnsafeUtility.AlignOf<int>(), Allocator.TempJob);
            // 可視添字を惑星に固定した光源セクタへ分割する。光のマスクは
            // draw range 単位なので、同じプレハブの別地点を一つの range に混ぜない。
            m_FilterKeys.Clear();
            int sectorCount = HomePlanet.HomePlanetUniformLight.ShadowSectorCount;
            for (int g = 0; g < m_GroupCount; g++)
            {
                Entry entry = m_Entries[m_GroupEntryIndex[g]];
                BuildObjectBrgCatalog.Part part = entry.Catalog.Parts[m_GroupPartIndex[g]];
                int slotBase = m_JobGroupSlotBase[g];
                for (int s = 0; s < splitCount; s++)
                {
                    int count = m_JobGroupSplitCounts[(g * splitCount) + s];
                    int sourceBase = (s * m_VisibleStride) + m_JobGroupVisibleBase[g];
                    int sectorBase = ((g * MaxSplitCount) + s) * sectorCount;
                    for (int sector = 0; sector < sectorCount; sector++)
                        m_SectorVisibleCounts[sectorBase + sector] = 0;

                    for (int k = 0; k < count; k++)
                    {
                        int slot = m_JobVisibleInstances[sourceBase + k] & 0x00FFFFFF;
                        int ordinal = slot - slotBase;
                        int sector = entry.ShadowSectors[ordinal];
                        m_SectorVisibleCounts[sectorBase + sector]++;
                    }

                    int write = sourceBase;
                    for (int sector = 0; sector < sectorCount; sector++)
                    {
                        int index = sectorBase + sector;
                        m_SectorVisibleEnds[index] = write;
                        write += m_SectorVisibleCounts[index];
                        if (m_SectorVisibleCounts[index] == 0) continue;
                        var key = (part.ShadowCastingMode, part.ReceiveShadows, sector);
                        if (!m_FilterKeys.Contains(key)) m_FilterKeys.Add(key);
                    }

                    for (int k = 0; k < count; k++)
                    {
                        int encoded = m_JobVisibleInstances[sourceBase + k];
                        int ordinal = (encoded & 0x00FFFFFF) - slotBase;
                        int sector = entry.ShadowSectors[ordinal];
                        visibleInstances[m_SectorVisibleEnds[sectorBase + sector]++] = encoded;
                    }
                }
            }

            if (m_FilterKeys.Count == 0)
            {
                UnsafeUtility.Free(commands, Allocator.TempJob);
                UnsafeUtility.Free(drawRanges, Allocator.TempJob);
                UnsafeUtility.Free(visibleInstances, Allocator.TempJob);
                return;
            }

            int commandCount = 0;
            int rangeCount = 0;
            int submitted = 0;

            for (int f = 0; f < m_FilterKeys.Count; f++)
            {
                (ShadowCastingMode shadow, bool receive, int sector) = m_FilterKeys[f];
                int rangeBegin = commandCount;

                for (int g = 0; g < m_GroupCount; g++)
                {
                    Entry entry = m_Entries[m_GroupEntryIndex[g]];
                    BuildObjectBrgCatalog.Part part = entry.Catalog.Parts[m_GroupPartIndex[g]];
                    if (part.ShadowCastingMode != shadow || part.ReceiveShadows != receive)
                    {
                        continue;
                    }

                    for (int s = 0; s < splitCount; s++)
                    {
                        int sectorIndex = ((g * MaxSplitCount) + s) * sectorCount + sector;
                        int count = m_SectorVisibleCounts[sectorIndex];
                        if (count <= 0)
                        {
                            continue;
                        }

                        commands[commandCount] = new BatchDrawCommand
                        {
                            // 可視添字の上位8bitにフェード係数を詰めてあるのでフラグを立てる
                            flags = BatchDrawCommandFlags.LODCrossFade,
                            batchID = m_BatchID,
                            materialID = !recordStats && entry.NeedsShadowProxy[m_GroupPartIndex[g]]
                                ? m_ShadowProxyMaterialID : entry.MaterialIDs[m_GroupPartIndex[g]],
                            meshID = entry.MeshIDs[m_GroupPartIndex[g]],
                            submeshIndex = (ushort)part.SubMeshIndex,
                            activeMeshLod = m_GroupActiveMeshLod[g],
                            splitVisibilityMask = (ushort)(1 << s),
                            lightmapIndex = 0,
                            sortingPosition = 0,
                            visibleOffset = (uint)(m_SectorVisibleEnds[sectorIndex] - count),
                            visibleCount = (uint)count
                        };
                        commandCount++;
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
                        filterSettings = MakeFilterSettings(shadow, receive, sector)
                    };
                    rangeCount++;
                }
            }

            BatchCullingOutputDrawCommands output = cullingOutput.drawCommands[0];
            output.drawCommands = commands;
            output.drawRanges = drawRanges;
            output.visibleInstances = visibleInstances;
            output.drawCommandCount = commandCount;
            output.drawRangeCount = rangeCount;
            output.visibleInstanceCount = visibleTotal;
            output.instanceSortingPositions = null;
            output.instanceSortingPositionFloatCount = 0;
            output.indirectDrawCommandCount = 0;
            output.proceduralDrawCommandCount = 0;
            output.proceduralIndirectDrawCommandCount = 0;
            output.drawCommandPickingEntityIds = null;
            cullingOutput.drawCommands[0] = output;

            RecordViewStats(cullingContext, submitted, commandCount, splitCount, recordStats);
        }

        /// <summary>ビュー単位で結果を記録する。代表値は Camera ビューの最大値にする。</summary>
        private void RecordViewStats(
            BatchCullingContext cullingContext, int submitted, int commandCount, int splitCount, bool isCameraView)
        {
            if (m_ViewStatsFrame != Time.frameCount)
            {
                m_ViewStatsFrame = Time.frameCount;
                m_ViewStats.Clear();
                LastSubmittedInstanceCount = 0;
                LastDrawCommandCount = 0;
            }

            m_ViewStats.Add(new ViewStats
            {
                ViewType = cullingContext.viewType,
                CameraPosition = cullingContext.lodParameters.cameraPosition,
                SplitCount = splitCount,
                SubmittedInstanceCount = submitted,
                DrawCommandCount = commandCount
            });

            // ⚠️ 最後のビューで上書きしないこと。
            // UI カメラからは建築物が1個も見えないので、上書きすると常に0になる。
            if (isCameraView && submitted > LastSubmittedInstanceCount)
            {
                LastSubmittedInstanceCount = submitted;
                LastDrawCommandCount = commandCount;
            }
        }

        private BatchFilterSettings MakeFilterSettings(
            ShadowCastingMode shadowCastingMode, bool receiveShadows, int sector)
        {
            // ⚠️ 既存 MeshRenderer の設定に合わせること（見た目を変えないため）。
            // 惑星上の建築物は Planet レイヤーの主光源と補助光を受ける。
            return new BatchFilterSettings
            {
                renderingLayerMask = HomePlanet.HomePlanetUniformLight.PlanetRenderingLayerMask
                    | HomePlanet.HomePlanetUniformLight.GetSectorRenderingLayerMask(sector),
                rendererPriority = 0,
                batchLayer = (byte)Mathf.Clamp(m_RenderLayer, 0, 31),
                motionMode = MotionVectorGenerationMode.Camera,
                shadowCastingMode = shadowCastingMode,
                receiveShadows = receiveShadows && m_ReceiveShadows,
                staticShadowCaster = false,
                allDepthSorted = false
            };
        }
    }
}
