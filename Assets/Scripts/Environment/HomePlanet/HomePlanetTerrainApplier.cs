using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using Unity.Mathematics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>
    /// セーブデータのシードからホーム惑星の地形を生成し、GameObject へ適用する。
    /// 生成はブート黒画面の裏で同期的に行うため、主スレッドを数秒占有する。
    /// これは意図した設計である（まだ何も表示していない間に済ませる）。
    ///
    /// ⚠️ マルチプレイのゲストは「タイトル画面で参加する」ため、参加した時点では
    ///    すでに自分のシードで地形が焼き上がっている。ホストの惑星へ合わせるには
    ///    <see cref="RegenerateWithHostSeedAsync"/> で作り直す必要がある
    ///    （<see cref="ApplyAsync"/> 内のホストシード待ちは、参加が先に確定していた場合の保険）。
    /// </summary>
    [RequireComponent(typeof(MeshFilter))]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed partial class HomePlanetTerrainApplier : MonoBehaviour
    {
        [Header("生成設定")]
        [SerializeField] private HomePlanetTerrainProfileSO _profile;

        [Tooltip("false のとき地形生成を行わず、Inspector で設定済みのメッシュをそのまま使う")]
        [SerializeField] private bool _enableProceduralTerrain = true;

        [Header("参照")]
        [Tooltip("半径の権威。生成後に BaseRadius へ更新する。削除してはならない")]
        [SerializeField] private SphereCollider _planetCollider;

        [Tooltip("地形の当たり判定。未設定なら実行時に AddComponent する")]
        [SerializeField] private MeshCollider _terrainCollider;

        [Header("湖")]
        [Tooltip("湖の水面を描画する子オブジェクト。未設定なら実行時に生成する")]
        [SerializeField] private MeshRenderer _lakeSurfaceRenderer;

        [SerializeField] private Material _lakeWaterMaterial;

        [Header("地形マテリアル")]
        [SerializeField] private Material _terrainMaterialSource;

        [Header("植生（雑草）")]
        [Tooltip("距離LODなどを Inspector で設定した子オブジェクトの描画コンポーネント")]
        [SerializeField] private EnvScatterRenderer _vegetationRenderer;

        [SerializeField] private Mesh[] _grassMeshes;

        [Tooltip("草メッシュの全サブメッシュで共有するマテリアル配列")]
        [SerializeField] private Material[] _grassMaterials;

        [Header("ランドマーク / 結晶の露頭")]
        [SerializeField] private Mesh[] _crystalMeshes;

        [Tooltip("結晶メッシュの第1サブメッシュに使う共通マテリアル")]
        [SerializeField] private Material _crystalBaseMaterial;

        [Tooltip("結晶メッシュと同じ順序で割り当てる第2サブメッシュ用マテリアル")]
        [SerializeField] private Material[] _crystalAccentMaterials;

        private Mesh _generatedTerrainMesh;
        private Mesh _generatedLakeSurfaceMesh;
        private Material _generatedLakeWaterMaterial;
        private Material _generatedTerrainMaterial;
        private EnvScatterFieldSO _runtimeVegetationField;

        /// <summary>草として配置する建築オブジェクトの DataIndex（BOD_GrassPatch_S）。</summary>
        private const int GrassBuildObjectDataIndex = 37;

        /// <summary>草むら小の根元を地表へ沈める距離。</summary>
        private const float GrassGroundInset = 0.12f;

        /// <summary>pfb_BOD_GrassPatch_S 1個が受け持つ散布インスタンス数（草5本の束のため）。</summary>
        private const int GrassInstancesPerPatch = 5;

        /// <summary>1フレームあたりの生成数。起動が止まらないように分割する。</summary>
        private const int GrassSpawnBatchSize = 256;

        /// <summary>このコンポーネントが生成した草オブジェクト。片付けるときに破棄する。</summary>
        private readonly List<GameObject> _grassObjects = new List<GameObject>();

        /// <summary>
        /// クリスタルとして配置する建築オブジェクトの DataIndex。
        /// 並びは <see cref="_crystalMeshes"/> と対応させること
        /// （BOD_Crystal_S / _M / _L / BOD_CrystalCluster_M / _L）。
        /// </summary>
        private static readonly int[] CrystalBuildObjectDataIndices = { 13, 39, 40, 41, 42 };

        /// <summary>1フレームあたりのクリスタル生成数。</summary>
        private const int CrystalSpawnBatchSize = 64;

        /// <summary>
        /// ApplyLandmarks が素の GameObject として作ったクリスタル。
        /// 新規セーブの初回はこれを建築オブジェクトへ差し替えるため破棄する。
        /// </summary>
        private readonly List<GameObject> _rawCrystalObjects = new List<GameObject>();

        /// <summary>建築オブジェクトとして配置したクリスタル。片付けるときに破棄する。</summary>
        private readonly List<GameObject> _crystalObjects = new List<GameObject>();

        /// <summary>
        /// 直近の ApplyLandmarks が決めたクリスタルの配置。
        /// 草と同じく、実オブジェクトの生成は新規セーブの初回に1回だけ行うため、
        /// 地形適用時に決まった位置をここへ保持しておく。
        /// </summary>
        private readonly List<CrystalPlacement> _crystalPlacements = new List<CrystalPlacement>();

        /// <summary>
        /// クリスタル1本ぶんの配置。
        /// ⚠️ スケールは持たせない。<see cref="PlacedObjectSaveData"/> に拡大率の項が無く、
        ///    建築オブジェクトは位置と回転しかセーブされないため、生成時に 0.8〜2.2 倍を掛けると
        ///    再ロード後だけ全部 1.0 倍に戻って大きさが変わってしまう。
        ///    大きさの違いは S / M / L / Cluster_M / Cluster_L のメッシュ5種で表現する。
        /// </summary>
        private readonly struct CrystalPlacement
        {
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;
            public readonly int MeshIndex;

            public CrystalPlacement(Vector3 position, Quaternion rotation, int meshIndex)
            {
                Position = position;
                Rotation = rotation;
                MeshIndex = meshIndex;
            }
        }

        /// <summary>地表位置を修復した配置物の一時バッファ（BRG 行列の取り直し用）。</summary>
        private readonly List<GameObject> _repairedObjectBuffer = new List<GameObject>();

        /// <summary>
        /// 直近の ApplyVegetation が計算した散布位置。
        /// 草の実オブジェクト生成は新規セーブの初回に SpawnDefaultGrassAsync から
        /// 1回だけ行うため、地形適用時に計算した結果をここへ保持しておく。
        /// </summary>
        private List<EnvScatterFieldSO.Group> _lastVegetationGroups;

        /// <summary>
        /// 進行中の草生成をキャンセルするためのトークン発行元。
        /// 呼び出し元の SaveManager は DontDestroyOnLoad のため、渡されたトークンだけでは
        /// この惑星が破棄されても生成が止まらない。自分の破棄トークンと束ねて打ち切る。
        /// </summary>
        private CancellationTokenSource _grassSpawnCts;

        /// <summary>進行中のクリスタル生成をキャンセルするためのトークン発行元（草と同じ理由）。</summary>
        private CancellationTokenSource _crystalSpawnCts;

        private GameObject _landmarksRoot;
        private HomePlanetTerrainResult _terrainResult;
        private uint _terrainSeed;
        private float _appliedLakeFillRatio = float.NaN;
        private int _appliedVegetationInstanceCount = -1;
        private float _appliedGreenness = float.NaN;
        private bool _growthRefreshPending;

        // マルチプレイのゲストが受け取ったホストの緑化状態。届く前は _hasHostGrowth が false。
        private HomePlanetGrowthState _hostGrowthState;
        private bool _hasHostGrowth;

        // いま適用している緑化状態。ホストはこれをそのままゲストへ配る。
        private HomePlanetGrowthState _appliedGrowthState;
        private bool _hasAppliedGrowthState;

        /// <summary>
        /// ゲストとしてホストのシードの地形を適用し終えたか。
        /// これが false の間にホストの緑化状態を適用しても、直後に捨てる地形への無駄な処理になる。
        /// </summary>
        private bool _isHostTerrainApplied;

        /// <summary>ホスト地形の再現が進行中か。二重実行を防ぐ。</summary>
        private bool _isRegeneratingForHost;

        /// <summary>初回の地形適用（<see cref="IsApplied"/>）を待つ上限秒数。</summary>
        private const float TERRAIN_APPLY_WAIT_TIMEOUT_SECONDS = 30f;

        private PlanetCtrl _subscribedPlanetCtrl;
        private Action<PlacedObjectMarker> _placedObjectAddedHandler;
        private Action<string> _placedObjectRemovedHandler;
        private Tween _greennessTween;
        private Tween _waterFadeTween;
        private Tween _waterRiseTween;
        private Sequence _growthPulseSequence;
        private double _lastGreenPointCalculationMilliseconds;

        // 波紋演出の起点。最後に設置された建築物のワールド座標を覚えておく。
        private Vector3 _lastPlacedObjectPosition;
        private bool _hasLastPlacedObjectPosition;

        // 建築モードを抜けるまで保留している段階アップ。StageIndex が -1 のときは保留なし。
        private HomePlanetGrowthState _pendingLevelUpState;
        private int _pendingLevelUpPreviousStage = -1;
        private bool _hasPendingLevelUp;

        // 建築モードの出入りを購読している UIcanvasCtrl。二重購読を防ぐために保持する。
        private UIcanvasCtrl _subscribedUiCanvasCtrl;
        private Action<bool> _buildModeChangedHandler;

        // カットシーン担当。シーン内に実装が無ければ null のままで、その場合は即時適用する。
        private IHomePlanetGrowthCutscene _cutscene;

        private static readonly FieldInfo VegetationFieldInfo = typeof(EnvScatterRenderer).GetField(
            "m_Field", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>地形の適用が完了したかどうか。PlanetCtrl がこれを待つ。</summary>
        public bool IsApplied { get; private set; }

        /// <summary>建築スナップ用の低解像度メッシュ。PlanetCtrl が参照する。</summary>
        public Mesh BuildSnapMesh { get; private set; }

        /// <summary>現在適用されている成長段階。まだ適用していないときは -1。</summary>
        public int CurrentGrowthStage { get; private set; } = -1;

        /// <summary>
        /// 現在適用されている成長状態の緑化ポイント。まだ適用していないときは -1。
        /// マルチプレイのホストがゲストへ配る値として PlanetNetworkSync が読む。
        /// </summary>
        public int CurrentGreenPoints { get; private set; } = -1;

        /// <summary>成長段階が変わったときに発火する（新しい段階, 前の段階）。UI から購読できる。</summary>
        public event Action<int, int> OnGrowthStageChanged;

        /// <summary>
        /// 緑化の見た目の遷移が終わっているか。撮影・計測で「絵が確定した」判定に使う。
        ///
        /// ⚠️ <see cref="CurrentGrowthStage"/> は遷移の「開始時」に確定する。段階番号だけを見て
        ///    撮ると遷移の途中が写る。ストア用撮影が段階4を茶色同然で出力していたのがこれ。
        ///
        /// ⚠️ 見るべき対象は経路によって違う。片方だけでは足りない。
        ///    ・段階アップ（isLevelUp）… カットシーンが波紋で緑みをスイープする。
        ///      このとき <see cref="ApplyGreenness"/> は緑みを即時反映して
        ///      <c>_greennessTween</c> を作らないので、トゥイーンだけ見ると即 true になる。
        ///      波紋は約4.6秒かけて進むため、必ず <see cref="IHomePlanetGrowthCutscene.IsPlaying"/> も見る。
        ///    ・それ以外 … GrowthTransitionSeconds の DOTween で緑みが変化する。
        /// </summary>
        public bool IsGrowthVisualSettled =>
            !IsCutscenePlaying()
            && !IsTweenRunning(_greennessTween)
            && !IsTweenRunning(_waterFadeTween)
            // ⚠️ 水位上昇は _FadeIn より長く走る（上昇中はフェードを短縮している）ので、
            //    フェードだけ見て「絵が確定した」と判定すると水が上がりきる前に撮影される。
            && !IsTweenRunning(_waterRiseTween)
            && !IsTweenRunning(_growthPulseSequence);

        /// <summary>
        /// 緑化カットシーンが再生中か。
        /// 毎フレーム呼ばれるので <see cref="ResolveCutscene"/> のシーン走査は行わず、
        /// 解決済みの参照だけを見る（段階を適用した時点で必ず解決されている）。
        /// </summary>
        private bool IsCutscenePlaying()
        {
            return _cutscene != null && _cutscene.IsPlaying;
        }

        /// <summary>トゥイーンが生存していて再生中か。Kill 済み・完了済みは false。</summary>
        private static bool IsTweenRunning(Tween tween)
        {
            return tween != null && tween.IsActive() && tween.IsPlaying();
        }

        private void Start()
        {
            InitializeGrowthDebug();
            ApplyGrowthAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// シードの確定を待ってから地形を生成し、適用する。
        /// PlanetCtrl.Start から await される。二重呼び出しは無視する。
        /// </summary>
        public async UniTask ApplyAsync(CancellationToken cancellationToken)
        {
            if (IsApplied) return;

            if (!_enableProceduralTerrain || _profile == null)
            {
                Debug.LogWarning(_enableProceduralTerrain
                    ? "[HomePlanetTerrainApplier] 地形生成プロファイルが未設定のため、既存メッシュを使用します。"
                    : "[HomePlanetTerrainApplier] 手続き地形が無効なため、既存メッシュを使用します。");
                IsApplied = true;
                return;
            }

            await UniTask.WaitUntil(
                () => SaveManager.Instance != null,
                cancellationToken: cancellationToken);
            await UniTask.WaitUntil(
                () => SaveManager.Instance.IsPlanetSeedReady,
                cancellationToken: cancellationToken);

            // ⚠️ ここでホストのシードを待ってはならない。
            //    ゲストはロビーのメタデータでシードを受け取り、Mirror へ接続する前に
            //    RegenerateWithHostSeedAsync で作り直す。ここで接続を待つと、
            //    まだ存在しない接続を10秒待ってから自分のシードで作り、そのあと
            //    もう一度ホストのシードで作り直すことになる（起動が10秒延びるだけ）。
            uint seed = SaveManager.Instance.PlanetSeed;

            GenerateAndApply(seed, ResolveInitialLakeSurfaceFillRatio());
            IsApplied = true;
        }

        /// <summary>
        /// 起動時の湖水面メッシュを作る充填率。到達済みの緑化段階の水位で最初から作り、
        /// 直後の成長適用（ApplyGrowthAsync）が同じ水位なら作り直し（実測 0.5 秒）を省けるようにする。
        /// 既存セーブは配置物の復元が地形適用より先に済んでいるので、緑化ポイントもここで数えられる。
        /// 新規セーブは配置物がまだ無く 0 pt（＝段階 0）になるが、その場合も成長適用側が従来どおり作り直すだけで
        /// 結果は変わらない。段階の判定は成長適用と同じ HomePlanetGrowth.Evaluate を使う。
        /// </summary>
        private float ResolveInitialLakeSurfaceFillRatio()
        {
            if (_profile == null) return 0f;
            if (!_profile.EnableGrowth || SaveManager.Instance == null) return _profile.LakeFillRatio;

            int selfBuiltPoints = TryGetComponent<PlanetCtrl>(out var planetCtrl) && planetCtrl.IsReady
                ? SaveManager.Instance.CalculateSelfBuiltGreenPointsImmediate()
                : 0;
            int maxReached = SaveManager.Instance.MaxReachedGrowthStage;
            return HomePlanetGrowth.Evaluate(selfBuiltPoints, _profile, maxReached).LakeFillRatio;
        }

        /// <summary>
        /// 指定したシードで地形を生成し、GameObject へ適用する。
        /// 主スレッドを数秒占有する同期処理。成功したら true を返す。
        /// 初回適用（<see cref="ApplyAsync"/>）とゲストの作り直し
        /// （<see cref="RegenerateWithHostSeedAsync"/>）の両方がここを通る。
        /// </summary>
        private bool GenerateAndApply(uint seed, float lakeSurfaceFillRatio)
        {
            HomePlanetTerrainResult result = GenerateTerrain(seed, lakeSurfaceFillRatio);
            if (result == null) return false;

            return ApplyGeneratedResult(result, seed);
        }

        /// <summary>
        /// 地形データだけを作る（GameObject には触らない）。失敗したら null を返す。
        /// ⚠️ 作り直しでは「先に生成 → 成功したら古い地形を捨てる」順にすること。
        ///    捨ててから生成すると、生成に失敗したときメッシュもコライダーも無い惑星が残る。
        /// </summary>
        private HomePlanetTerrainResult GenerateTerrain(uint seed, float lakeSurfaceFillRatio)
        {
            try
            {
                HomePlanetTerrainResult result = HomePlanetTerrainGenerator.Generate(seed, _profile, lakeSurfaceFillRatio);
                if (result == null)
                {
                    Debug.LogError("[HomePlanetTerrainApplier] ホーム惑星の地形生成に失敗しました。");
                }

                return result;
            }
            catch (Exception exception)
            {
                Debug.LogError($"[HomePlanetTerrainApplier] ホーム惑星の地形生成で例外が発生しました: {exception}");
                return null;
            }
        }

        /// <summary>
        /// 地形データをフレームを跨いで作る（GameObject には触らない）。失敗したら null を返す。
        /// 進捗はゲスト参加のローディング表示へ流す。
        /// </summary>
        private async UniTask<HomePlanetTerrainResult> GenerateTerrainAsync(
            uint seed, CancellationToken cancellationToken)
        {
            try
            {
                return await HomePlanetTerrainGenerator.GenerateAsync(
                    seed, _profile,
                    (stage, ratio) =>
                    {
                        SpaceCasino.Network.MultiplayerSession.ReportGuestJoinProgress(
                            SpaceCasino.Network.GuestJoinPhase.GenerateTerrain, ratio);
                    },
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                Debug.LogError($"[HomePlanetTerrainApplier] 地形生成で例外が発生しました: {exception}");
                return null;
            }
        }

        /// <summary>生成済みの地形データを GameObject へ適用する。成功したら true を返す。</summary>
        private bool ApplyGeneratedResult(HomePlanetTerrainResult result, uint seed)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();

            if (!TryGetComponent<MeshFilter>(out var meshFilter))
            {
                Debug.LogError("[HomePlanetTerrainApplier] MeshFilter が取得できません。");
                DestroyGeneratedResult(result);
                return false;
            }

            _generatedTerrainMesh = result.Mesh;
            BuildSnapMesh = result.BuildSnapMesh;
            _generatedLakeSurfaceMesh = result.LakeSurfaceMesh;
            _terrainResult = result;
            _terrainSeed = seed;
            // 湖水面は生成結果の充填率で出来ている（起動時は到達済み段階の水位、ゲストの作り直しはプロファイル値）。
            // プロファイル値を書くと、成長適用が「水位が違う」と判断して同じ水面を作り直す。
            _appliedLakeFillRatio = result.LakeSurfaceFillRatio;
            InitializeTerrainEditing(result, seed);
            _appliedVegetationInstanceCount = _profile.VegetationInstanceCount;
            _appliedGreenness = 0f;
            meshFilter.sharedMesh = _generatedTerrainMesh;

            ApplyTerrainMaterial(seed);
            ApplyVegetation(seed, result, _profile);

            if (_planetCollider == null && TryGetComponent<SphereCollider>(out var sphereCollider))
            {
                _planetCollider = sphereCollider;
            }
            if (_planetCollider != null)
            {
                _planetCollider.radius = _profile.BaseRadius;
            }

            if (_terrainCollider == null && !TryGetComponent<MeshCollider>(out _terrainCollider))
            {
                _terrainCollider = gameObject.AddComponent<MeshCollider>();
            }
            _terrainCollider.convex = false;
            _terrainCollider.isTrigger = false;
            Physics.BakeMesh(_generatedTerrainMesh.GetInstanceID(), false);
            _terrainCollider.sharedMesh = _generatedTerrainMesh;
            Physics.SyncTransforms();

            ApplyLakeSurface(_generatedLakeSurfaceMesh);
            ApplyLandmarks(seed, result);
            RepairPlacedObjectPositions();
            GroundExistingGrassBuildObjects();

            stopwatch.Stop();
            Debug.Log($"[HomePlanetTerrainApplier] ホーム惑星の地形適用完了: " +
                      $"SEED=0x{seed:X8}, ノイズ={result.Stats.NoiseMilliseconds:F1}ms, " +
                      $"ランドマーク={result.Stats.LandmarkMilliseconds:F1}ms, " +
                      $"侵食={result.Stats.ErosionMilliseconds:F1}ms, " +
                      $"水系={result.Stats.WaterMilliseconds:F1}ms, " +
                      $"メッシュ化={result.Stats.MeshMilliseconds:F1}ms, " +
                      $"植生={HomePlanetVegetationScatter.LastStats.Milliseconds:F1}ms, " +
                      $"地形生成合計={result.Stats.TotalMilliseconds:F1}ms, " +
                      $"適用込み合計={stopwatch.Elapsed.TotalMilliseconds:F1}ms");
            return true;
        }

        /// <summary>
        /// マルチプレイのゲスト用。ホストのシードで地形を作り直す。
        /// ゲストはタイトル画面で参加するため、参加した時点では自分のシードの地形が
        /// すでに出来上がっている。それを丸ごと捨ててホストの惑星を再現する。
        ///
        /// ⚠️ ここで受け取ったシードを SaveManager へ書き戻してはならない。
        ///    書き戻すと自分の惑星へ戻ったとき地形が変わり、建築物が全部ずれる。
        ///
        /// ⚠️ 呼ぶ前に自分の配置物を消しておくこと（参加時に
        ///    <see cref="PlanetCtrl.ClearLocalPlacedObjects"/> が担当している）。
        ///    残したまま呼ぶと、旧地表に置かれた草・建築物が新しい地形の山に埋まる。
        ///    <see cref="RepairPlacedObjectPositions"/> は半径が大きく外れた物しか直さないため、
        ///    この取り残しは修復されない。
        /// </summary>
        /// <returns>ホストの地形を再現できたら true</returns>
        public async UniTask<bool> RegenerateWithHostSeedAsync(
            uint hostSeed, CancellationToken cancellationToken)
        {
            if (hostSeed == 0u) return false;

            if (!_enableProceduralTerrain || _profile == null)
            {
                Debug.LogWarning(
                    "[HomePlanetTerrainApplier] 手続き地形が無効なため、ホストの地形を再現できません。");
                return false;
            }

            // ⚠️ 二重に走らせてはならない（招待の二重受諾など）。
            //    後発が先発の入れたメッシュ・マテリアル・コライダーを破棄して、
            //    地面の無い惑星が残る。
            if (_isRegeneratingForHost)
            {
                Debug.LogWarning("[HomePlanetTerrainApplier] ホスト地形の再現が既に進行中です。");
                return false;
            }

            _isRegeneratingForHost = true;
            try
            {
                return await RegenerateWithHostSeedCoreAsync(hostSeed, cancellationToken);
            }
            finally
            {
                _isRegeneratingForHost = false;
            }
        }

        private async UniTask<bool> RegenerateWithHostSeedCoreAsync(
            uint hostSeed, CancellationToken cancellationToken)
        {

            // 初回適用の途中に割り込むと、生成物を二重に持ってしまう。完了を待つ。
            // ⚠️ 期限を切ること。ApplyAsync が例外で落ちた場合にここで永久に止まると、
            //    呼び出し側（PlanetNetworkSync）が成否を返せず、着地も配置物も止まる。
            float deadline = Time.realtimeSinceStartup + TERRAIN_APPLY_WAIT_TIMEOUT_SECONDS;
            await UniTask.WaitUntil(
                () => IsApplied || Time.realtimeSinceStartup >= deadline,
                cancellationToken: cancellationToken);

            if (!IsApplied)
            {
                Debug.LogError(
                    "[HomePlanetTerrainApplier] 初回の地形適用が終わらないため、ホストの地形を再現できません。");
                return false;
            }

            // 待っている間にセッションが終わっていたら、自分の惑星を作り変えてはならない。
            if (!SpaceCasino.Network.MultiplayerSession.IsGuest)
            {
                Debug.LogWarning(
                    "[HomePlanetTerrainApplier] ゲストでなくなったため、ホストの地形の再現を中止します。");
                return false;
            }

            if (_isHostTerrainApplied && _terrainResult != null && _terrainSeed == hostSeed)
            {
                Debug.Log("[HomePlanetTerrainApplier] ゲスト: ホストと同じシードのため作り直しは不要です。");

                // 地形はそのままでよいが、素のクリスタルだけは片付ける
                // （ホストのクリスタルが建築オブジェクトとして届き、同じ位置に二重になる）。
                DestroyLocalLandmarkCrystals();
                _isHostTerrainApplied = true;
                ApplyGuestGrowthAfterRegenerate();
                return true;
            }

            // ⚠️ 順序厳守：先に生成し、成功してから古い地形を捨てる。
            //    捨ててから生成すると、生成に失敗したときメッシュもコライダーも無い惑星が残り、
            //    プレイヤーが地面をすり抜ける（元の地形へ戻す手段も無い）。
            //
            // ⚠️ 生成は非同期版を使うこと。同期版は主スレッドを数秒占有するため、
            //    ローディング演出が固まり、接続中ならパケットも処理できなくなる。
            HomePlanetTerrainResult result = await GenerateTerrainAsync(hostSeed, cancellationToken);
            if (result == null)
            {
                Debug.LogError(
                    $"[HomePlanetTerrainApplier] ゲスト: ホストのシード 0x{hostSeed:X8} の地形を生成できませんでした" +
                    "（自分の地形はそのまま残しました）。");
                return false;
            }

            // ⚠️ 生成には数秒かかる。その間にホストが落ちてソロへ戻っていることがある。
            //    確認せずに差し替えると、自分の惑星が他人の地形に化ける。
            if (!SpaceCasino.Network.MultiplayerSession.IsGuest || _profile == null)
            {
                Debug.LogWarning(
                    "[HomePlanetTerrainApplier] 生成中にセッションが終わったため、地形の差し替えを取りやめました。");
                DestroyGeneratedResult(result);
                return false;
            }

            SpaceCasino.Network.MultiplayerSession.ReportGuestJoinProgress(
                SpaceCasino.Network.GuestJoinPhase.ApplyTerrain, 0f);

            PreserveLocalTerrainForReturn();
            DisposeGeneratedTerrain();

            bool applied;
            _applyingHostTerrain = true;
            try { applied = ApplyGeneratedResult(result, hostSeed); }
            finally { _applyingHostTerrain = false; }
            if (!applied)
            {
                Debug.LogError(
                    $"[HomePlanetTerrainApplier] ゲスト: ホストのシード 0x{hostSeed:X8} の地形を適用できませんでした。");
                return false;
            }

            // 建築スナップ点と経路探索グラフは旧メッシュのままなので作り直す。
            if (TryGetComponent<PlanetCtrl>(out var planetCtrl))
            {
                planetCtrl.RebuildAfterTerrainRegenerated();
            }

            _isHostTerrainApplied = true;

            // 作り直しで緑化の適用状態も消えている。入れ直す。
            ApplyGuestGrowthAfterRegenerate();

            Debug.Log($"[HomePlanetTerrainApplier] ゲスト: ホストのシード 0x{hostSeed:X8} で地形を作り直しました。");
            return true;
        }

        /// <summary>
        /// 作り直した直後の緑化状態を決める。
        /// ⚠️ ここで必ず段階を確定させること。<see cref="DisposeGeneratedTerrain"/> が
        ///    <see cref="CurrentGrowthStage"/> を -1 に戻しており、-1 のままだと
        ///    Home_CameraMoveCtrl の着地準備判定（IsWorldReadyForLanding）が通らず降下が始まらない。
        /// </summary>
        private void ApplyGuestGrowthAfterRegenerate()
        {
            if (_hasHostGrowth)
            {
                ApplyHostGrowthIfKnown();
                return;
            }

            // ホストの緑化状態がまだ届いていない。段階0で暫定的に確定させておき、
            // 届いた時点で SyncVar 経由の ApplyHostGrowth が正しい段階へ上書きする。
            // ⚠️ 接続前に地形を作る経路では毎回ここを通る（SyncVar は接続後にしか来ない）。
            //    段階0の値はプロファイル既定値と同じなので、湖メッシュの再生成も植生の再散布も
            //    差分判定で飛ばされる（＝ここは軽い）。
            if (_profile == null || _terrainResult == null) return;

            Debug.Log(
                "[HomePlanetTerrainApplier] ゲスト: ホストの緑化状態が未着のため、段階0で暫定表示します。");
            ApplyGrowthStateImmediate(
                HomePlanetGrowth.Evaluate(0, _profile, 0), CurrentGrowthStage, isLevelUp: false);
        }

        /// <summary>
        /// 生成済みの地形一式を捨てて、作り直せる状態へ戻す。
        /// ⚠️ MeshFilter / MeshCollider が握っている参照を先に外してから破棄すること。
        ///    握らせたまま Destroy すると、次の生成までの1フレームだけ破棄済みメッシュを参照する。
        /// </summary>
        private void DisposeGeneratedTerrain()
        {
            ClearDebugVegetation();
            TerrainDeformation = null;
            _greennessTween?.Kill();
            _greennessTween = null;
            _waterFadeTween?.Kill();
            _waterFadeTween = null;
            _waterRiseTween?.Kill();
            _waterRiseTween = null;
            _growthPulseSequence?.Kill();
            _growthPulseSequence = null;

            if (TryGetComponent<MeshFilter>(out var meshFilter)) meshFilter.sharedMesh = null;
            if (_terrainCollider != null) _terrainCollider.sharedMesh = null;
            if (_lakeSurfaceRenderer != null &&
                _lakeSurfaceRenderer.TryGetComponent<MeshFilter>(out var lakeMeshFilter))
            {
                lakeMeshFilter.sharedMesh = null;
            }

            if (_terrainResult != _localTerrainForReturn)
            {
                if (_generatedTerrainMesh != null) Destroy(_generatedTerrainMesh);
                if (BuildSnapMesh != null) Destroy(BuildSnapMesh);
                if (_generatedLakeSurfaceMesh != null) Destroy(_generatedLakeSurfaceMesh);
            }
            if (_generatedTerrainMaterial != null) Destroy(_generatedTerrainMaterial);
            if (_runtimeVegetationField != null) Destroy(_runtimeVegetationField);

            _generatedTerrainMesh = null;
            BuildSnapMesh = null;
            _generatedLakeSurfaceMesh = null;
            _generatedTerrainMaterial = null;
            _runtimeVegetationField = null;

            DestroyLocalLandmarkCrystals();
            _lastVegetationGroups = null;
            _terrainResult = null;
            _terrainSeed = 0u;
            _isHostTerrainApplied = false;
            _appliedLakeFillRatio = float.NaN;
            _appliedVegetationInstanceCount = -1;
            _appliedGreenness = float.NaN;

            // ⚠️ 段階と緑化ポイントは対で戻すこと。片方だけ残すと
            //    「未適用なのにポイントだけある」矛盾した状態になり、ホストになった場合に古い値を配る。
            CurrentGrowthStage = -1;
            CurrentGreenPoints = -1;
            _hasAppliedGrowthState = false;
            _appliedGrowthState = default;
        }

        /// <summary>
        /// 自分の惑星として生やした素のクリスタルを片付ける。
        /// ⚠️ 建築オブジェクト化されたクリスタル（新規セーブ経路）はここでは触らない。
        ///    そちらは配置物なので PlanetCtrl 側の管理下にある。
        /// </summary>
        private void DestroyLocalLandmarkCrystals()
        {
            if (_landmarksRoot != null) Destroy(_landmarksRoot);
            _landmarksRoot = null;
            _rawCrystalObjects.Clear();
            _crystalPlacements.Clear();
        }

        /// <summary>
        /// いま適用している緑化状態を返す。まだ一度も適用していなければ false。
        /// マルチプレイのホストが、ゲストへ配る値としてこれを読む。
        /// ⚠️ 到達段階（セーブ）ではなく「いま画面に出している状態」を返すこと。
        ///    建築モード中は段階アップの反映を保留するため、両者は一致しない。
        /// </summary>
        public bool TryGetAppliedGrowthState(out HomePlanetGrowthState state)
        {
            state = _appliedGrowthState;
            return _hasAppliedGrowthState;
        }

        /// <summary>
        /// マルチプレイのゲスト用。ホストが適用している緑化状態を受け取って反映する。
        /// 地形より先に届いた場合は控えておき、地形の適用後に反映する。
        /// </summary>
        public void ApplyHostGrowth(HomePlanetGrowthState state)
        {
            if (state.StageIndex < 0) return;

            _hostGrowthState = state;
            _hasHostGrowth = true;

            ApplyHostGrowthIfKnown();
        }

        /// <summary>
        /// 控えてあるホストの緑化状態を反映する。まだ届いていない／ゲストでない／
        /// 地形がまだ無いときは何もしない。
        /// </summary>
        private void ApplyHostGrowthIfKnown()
        {
            if (!_hasHostGrowth || !SpaceCasino.Network.MultiplayerSession.IsGuest) return;
            if (_terrainResult == null || _profile == null) return;

            // ⚠️ ホストの地形へ差し替わる前に適用してはならない。
            //    その時点の地形は直後に捨てるものなので、湖メッシュの再生成と植生散布
            //    （どちらも数百 ms 級）が丸ごと無駄になり、砂嵐の演出も余分に走る。
            if (!_isHostTerrainApplied) return;

            // ⚠️ ここで再評価してはならない。ホストが建築モード中で段階アップを保留していると、
            //    緑化ポイントから導いた段階はホストの表示より先に進んでしまう。
            //    ホストが「いま出している状態」をそのまま適用する。
            HomePlanetGrowthState state = _hostGrowthState;

            // 同じ状態を二度適用しない（同じ値の再通知で演出が走り直さないようにする）。
            if (state.StageIndex == CurrentGrowthStage &&
                _appliedGrowthState.IsDebugOverride == state.IsDebugOverride &&
                Mathf.Approximately(_appliedGrowthState.VegetationMultiplier, state.VegetationMultiplier) &&
                Mathf.Approximately(_appliedGreenness, state.Greenness) &&
                Mathf.Approximately(_appliedLakeFillRatio, state.LakeFillRatio))
            {
                // 見た目は同じでもポイントは動いていることがあるので、控えている状態は合わせておく。
                CurrentGreenPoints = state.GreenPoints;
                _appliedGrowthState = state;
                _hasAppliedGrowthState = true;
                RefreshDebugVegetation(state);
                return;
            }

            // ⚠️ 段階アップ扱いにしてはならない。カットシーンは到達報酬
            //    （建築アイテム・スターチップ）を配るため、ホストの成長で
            //    ゲストが報酬を受け取ってしまう。
            ApplyGrowthStateImmediate(state, CurrentGrowthStage, isLevelUp: false);
            Debug.Log($"[HomePlanetTerrainApplier] ゲスト: ホストの緑化状態を適用: " +
                      $"段階 {state.StageIndex}（緑化ポイント {state.GreenPoints}）" +
                      $"充填率 {state.LakeFillRatio:F2} / 緑み {state.Greenness:F2}");
        }

        /// <summary>
        /// 緑化ポイントが変わったときに成長段階を再評価する。
        /// 連続で呼ばれても、デバウンス時間内は1回にまとめる。
        /// </summary>
        public void RequestGrowthRefresh()
        {
            if (_growthRefreshPending || _profile == null || !isActiveAndEnabled)
            {
                return;
            }

            _growthRefreshPending = true;
            RefreshGrowthAfterDebounceAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid ApplyGrowthAsync(CancellationToken cancellationToken)
        {
            try
            {
                await UniTask.WaitUntil(
                    () => SaveManager.Instance != null,
                    cancellationToken: cancellationToken);

                if (!TryGetComponent<PlanetCtrl>(out var planetCtrl))
                {
                    Debug.LogError("[HomePlanetTerrainApplier] PlanetCtrl が取得できないため、成長を適用できません。");
                    return;
                }

                // ⚠️ IsReady だけを待ってはならない。
                // PlanetCtrl.IsReady は Start()（ApplyAsync を await する経路）以外に、
                // SaveManager.LoadAsync から呼ばれる RestorePlacedObjects /
                // ScanExistingPlacedObjects の末尾でも立つ。そちらは ApplyAsync の完了を
                // 待たないため、IsReady が先に立つと _terrainResult がまだ null で、
                // 成長が一度も適用されないまま黙って終わってしまう。
                // 地形の適用完了を保証する IsApplied も併せて待つこと。
                await UniTask.WaitUntil(
                    () => IsApplied && planetCtrl.IsReady,
                    cancellationToken: cancellationToken);

                if (_terrainResult == null || _profile == null)
                {
                    Debug.LogWarning(
                        "[HomePlanetTerrainApplier] 地形結果またはプロファイルが無いため、成長を適用できません。" +
                        $"（_terrainResult={(_terrainResult == null ? "null" : "あり")} / " +
                        $"_profile={(_profile == null ? "null" : _profile.name)}）");
                    return;
                }

                int revision = _growthEvaluationRevision;
                HomePlanetGrowthState state = await EvaluateGrowthStateAsync(cancellationToken);
                if (revision == _growthEvaluationRevision)
                    ApplyGrowthState(state, CurrentGrowthStage);
                SubscribeToBuildEvents(planetCtrl);
            }
            catch (OperationCanceledException)
            {
                // GameObject の破棄によるキャンセルは正常終了として扱う。
            }
        }

        private async UniTaskVoid RefreshGrowthAfterDebounceAsync(CancellationToken cancellationToken)
        {
            try
            {
                await UniTask.Delay(
                    TimeSpan.FromSeconds(_profile.GrowthRefreshDebounceSeconds),
                    cancellationToken: cancellationToken);

                if (_terrainResult == null || _profile == null || SaveManager.Instance == null)
                {
                    return;
                }

                int revision = _growthEvaluationRevision;
                HomePlanetGrowthState state = await EvaluateGrowthStateAsync(cancellationToken);
                if (revision != _growthEvaluationRevision) return;
                if (TryApplyDebugGrowthState(state)) return;
                if (state.StageIndex == CurrentGrowthStage)
                {
                    return;
                }

                int previousStage = CurrentGrowthStage;
                ApplyGrowthState(state, previousStage);
            }
            catch (OperationCanceledException)
            {
                // GameObject の破棄によるキャンセルは正常終了として扱う。
            }
            finally
            {
                _growthRefreshPending = false;
            }
        }

        private async UniTask<HomePlanetGrowthState> EvaluateGrowthStateAsync(
            CancellationToken cancellationToken)
        {
            // マルチプレイのゲストはホストの惑星に滞在しているため、ホストの緑化状態が正。
            // 自分のセーブ（最高到達段階）から評価すると、湖の水位と地表の緑みがホストとずれる。
            if (SpaceCasino.Network.MultiplayerSession.IsGuest && _hasHostGrowth)
            {
                _lastGreenPointCalculationMilliseconds = 0d;
                return _hostGrowthState;
            }

            Stopwatch stopwatch = Stopwatch.StartNew();
            // ⚠️ CalculateTotalGreenPoints ではなくこちらを使うこと。
            // 総量にはシーン初期配置分が含まれており、それで段階判定すると
            // 開始直後にいきなり高い段階へ到達してしまう。
            int points = await SaveManager.Instance.CalculateSelfBuiltGreenPoints(cancellationToken);
            stopwatch.Stop();
            _lastGreenPointCalculationMilliseconds = stopwatch.Elapsed.TotalMilliseconds;

            // 緑化は不可逆。建築物を撤去してポイントが減っても、到達済みの段階までは維持する。
            int maxReached = SaveManager.Instance.MaxReachedGrowthStage;
            return HomePlanetGrowth.Evaluate(points, _profile, maxReached);
        }

        private void SubscribeToBuildEvents(PlanetCtrl planetCtrl)
        {
            if (!_profile.GrowthRefreshOnBuild || _subscribedPlanetCtrl != null)
            {
                return;
            }

            _placedObjectAddedHandler = HandlePlacedObjectAdded;
            _placedObjectRemovedHandler = HandlePlacedObjectRemoved;
            _subscribedPlanetCtrl = planetCtrl;
            _subscribedPlanetCtrl.OnPlacedObjectAdded += _placedObjectAddedHandler;
            _subscribedPlanetCtrl.OnPlacedObjectRemoved += _placedObjectRemovedHandler;
        }

        private void HandlePlacedObjectAdded(PlacedObjectMarker marker)
        {
            RefreshDebugGrassVisibility();
            // 波紋はこの建築物を起点に広がる。撤去では起点を更新しない。
            if (marker != null)
            {
                _lastPlacedObjectPosition = marker.transform.position;
                _hasLastPlacedObjectPosition = true;
            }

            RequestGrowthRefresh();
        }

        private void HandlePlacedObjectRemoved(string uniqueId)
        {
            RequestGrowthRefresh();
        }

        /// <summary>
        /// シーン内のカットシーン担当を解決する。見つからなければ null（＝即時適用）。
        /// 第2段階で担当を配置するまでは常に null が返る。
        /// </summary>
        private IHomePlanetGrowthCutscene ResolveCutscene()
        {
            if (_cutscene != null) return _cutscene;

            MonoBehaviour[] behaviours = FindObjectsByType<MonoBehaviour>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] is IHomePlanetGrowthCutscene found)
                {
                    _cutscene = found;
                    return _cutscene;
                }
            }

            return null;
        }

        /// <summary>建築モード中かどうか。UI が取得できないときは false とみなす。</summary>
        private bool IsBuildModeActive()
        {
            UIcanvasCtrl ui = CameraManager.Instance?.UICanvasCtrl;
            return ui != null && ui.onBuildMode;
        }

        /// <summary>建築モードの出入りを購読する。二重購読はしない。</summary>
        private void SubscribeToBuildModeChanges()
        {
            if (_subscribedUiCanvasCtrl != null) return;

            UIcanvasCtrl ui = CameraManager.Instance?.UICanvasCtrl;
            if (ui == null) return;

            _buildModeChangedHandler = HandleBuildModeChanged;
            _subscribedUiCanvasCtrl = ui;
            _subscribedUiCanvasCtrl.OnBuildModeChanged += _buildModeChangedHandler;
        }

        private void UnsubscribeFromBuildModeChanges()
        {
            if (ReferenceEquals(_subscribedUiCanvasCtrl, null)) return;

            if (_buildModeChangedHandler != null)
            {
                _subscribedUiCanvasCtrl.OnBuildModeChanged -= _buildModeChangedHandler;
            }

            _subscribedUiCanvasCtrl = null;
            _buildModeChangedHandler = null;
        }

        /// <summary>建築モードを抜けたら、保留していた段階アップの演出を再生する。</summary>
        private void HandleBuildModeChanged(bool isBuildMode)
        {
            if (isBuildMode || !_hasPendingLevelUp) return;

            // ⚠️ ゲストはカットシーンへ入れない。カットシーンは到達報酬（StarChip・建築アイテム）を
            //    配るため、ホストの惑星に居るゲストが受け取ってしまう。
            //    保留はホストとして建てている間しか積まれないので現状は到達しないが、
            //    報酬経路のガードは入口ごとに置く。
            if (SpaceCasino.Network.MultiplayerSession.IsGuest)
            {
                _hasPendingLevelUp = false;
                _pendingLevelUpPreviousStage = -1;
                UnsubscribeFromBuildModeChanges();
                return;
            }

            HomePlanetGrowthState state = _pendingLevelUpState;
            int previousStage = _pendingLevelUpPreviousStage;
            _hasPendingLevelUp = false;
            _pendingLevelUpPreviousStage = -1;
            UnsubscribeFromBuildModeChanges();

            PlayGrowthCutsceneAsync(state, previousStage, this.GetCancellationTokenOnDestroy()).Forget();
        }

        private void UnsubscribeFromBuildEvents()
        {
            if (ReferenceEquals(_subscribedPlanetCtrl, null))
            {
                return;
            }

            if (_placedObjectAddedHandler != null)
            {
                _subscribedPlanetCtrl.OnPlacedObjectAdded -= _placedObjectAddedHandler;
            }
            if (_placedObjectRemovedHandler != null)
            {
                _subscribedPlanetCtrl.OnPlacedObjectRemoved -= _placedObjectRemovedHandler;
            }

            _subscribedPlanetCtrl = null;
            _placedObjectAddedHandler = null;
            _placedObjectRemovedHandler = null;
        }

        /// <summary>
        /// 成長状態を反映する。段階が上がったときで、かつカットシーン担当が居て
        /// 建築モードでもないときは、見た目の適用をカットシーンへ委ねる。
        /// </summary>
        private void ApplyGrowthState(HomePlanetGrowthState state, int previousStage)
        {
            if (TryApplyDebugGrowthState(state)) return;
            bool isLevelUp = previousStage >= 0 && state.StageIndex > previousStage;

            // ⚠️ マルチプレイのゲストはホストの惑星に居るだけなので、段階アップの演出も報酬も
            //    自分のものではない。カットシーンは到達報酬（建築アイテム・スターチップ）を
            //    配るため、ここを通すとホストの成長でゲストがチップを受け取ってしまう。
            //    到達段階の記録もしない（SaveManager 側でも弾いているが、ここで止めるのが正）。
            if (SpaceCasino.Network.MultiplayerSession.IsGuest)
            {
                ApplyGrowthStateImmediate(state, previousStage, isLevelUp: false);
                return;
            }

            // 到達段階をセーブへ記録する（撤去で下がらないようにするための権威データ）。
            SaveManager.Instance?.ReportGrowthStageReached(state.StageIndex);

            if (isLevelUp && ResolveCutscene() != null)
            {
                if (IsBuildModeActive())
                {
                    // 建築中は割り込まない。抜けたときにまとめて再生する。
                    // 連続で段階を跨いだ場合、保留は最新の状態で上書きし、
                    // 元の段階（previousStage）は最初の保留時のものを保つ。
                    if (!_hasPendingLevelUp)
                    {
                        _pendingLevelUpPreviousStage = previousStage;
                    }
                    _pendingLevelUpState = state;
                    _hasPendingLevelUp = true;
                    SubscribeToBuildModeChanges();
                    Debug.Log($"[HomePlanetTerrainApplier] 建築モード中のため段階 {state.StageIndex} の演出を保留します。");
                    return;
                }

                PlayGrowthCutsceneAsync(state, previousStage, this.GetCancellationTokenOnDestroy()).Forget();
                return;
            }

            // ⚠️ ここから先はカットシーンを通らない経路。段階報酬はカットシーンの中でしか
            //    配られないため、ここで取りこぼしを回収しないと永久に受け取れなくなる。
            //    踏むのは次の2つで、どちらも「ホーム惑星をロードした瞬間」に回収される。
            //      ・ロード直後に段階が飛んでいる（previousStage が -1 なので段階アップ扱いにならない）。
            //        体験版で上限に止められたセーブを製品版へ引き継いだときに必ず通る。
            //      ・前回のカットシーンをスキップして、その段階の報酬が配られないまま終わった。
            //        スキップした側のセッション中は段階が動かないので回収されず、次のロードで配られる。
            //    受領済みは Grant 側が弾くので、通常のプレイでは何も起きない。
            //    カットシーン担当がシーンに居ない場合は ?. で素通りする（報酬を配る手段がそもそも無い）。
            ResolveCutscene()?.GrantPendingRewards(state.StageIndex);

            ApplyGrowthStateImmediate(state, previousStage, isLevelUp);
        }

        /// <summary>
        /// カットシーンを再生し、その途中で見た目を適用させる。
        /// </summary>
        private async UniTaskVoid PlayGrowthCutsceneAsync(
            HomePlanetGrowthState state, int previousStage, CancellationToken cancellationToken)
        {
            IHomePlanetGrowthCutscene cutscene = ResolveCutscene();
            if (cutscene == null)
            {
                ApplyGrowthStateImmediate(state, previousStage, true);
                return;
            }

            var context = new HomePlanetGrowthCutsceneContext(
                previousStage, state.StageIndex, _lastPlacedObjectPosition, _hasLastPlacedObjectPosition);

            bool applied = false;
            void ApplyVisuals()
            {
                if (applied) return;
                applied = true;
                ApplyGrowthStateImmediate(state, previousStage, true);
            }

            try
            {
                await cutscene.PlayAsync(context, ApplyVisuals, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // GameObject の破棄によるキャンセルは正常終了として扱う。
            }
            finally
            {
                // 実装が applyVisuals を呼び忘れても、世界の変化だけは必ず届ける。
                ApplyVisuals();
            }
        }

        /// <summary>
        /// 湖・草・緑み・発光を実際に反映する。カットシーンの有無に関わらず最後はここを通る。
        /// </summary>
        private void ApplyGrowthStateImmediate(
            HomePlanetGrowthState state, int previousStage, bool isLevelUp)
        {
            double lakeMilliseconds = 0d;
            double vegetationMilliseconds = 0d;

            ApplyGreenness(state.Greenness);

            if (!Mathf.Approximately(_appliedLakeFillRatio, state.LakeFillRatio))
            {
                // 段階アップの水位上昇演出用に、差し替え前の水面半径を控える（放射スケールの開始値に使う）。
                float previousSurfaceRadius = MeasureLakeSurfaceRadius(_generatedLakeSurfaceMesh);
                Stopwatch stopwatch = Stopwatch.StartNew();
                Mesh newLakeSurfaceMesh = HomePlanetTerrainGenerator.RebuildLakeSurfaceMesh(
                    _terrainResult, _profile, state.LakeFillRatio);
                ReplaceLakeSurfaceMesh(newLakeSurfaceMesh);
                stopwatch.Stop();
                lakeMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
                _appliedLakeFillRatio = state.LakeFillRatio;
                if (TerrainRevision > 0) WriteEditedMeshData(_terrainResult);
                float newSurfaceRadius = MeasureLakeSurfaceRadius(newLakeSurfaceMesh);
                AnimateLakeSurface(isLevelUp, previousSurfaceRadius, newSurfaceRadius);
            }

            int targetVegetationInstanceCount = Mathf.RoundToInt(
                _profile.VegetationInstanceCount * state.VegetationMultiplier);
            if (_appliedVegetationInstanceCount != targetVegetationInstanceCount)
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                HomePlanetTerrainProfileSO runtimeProfile = Instantiate(_profile);
                runtimeProfile.hideFlags = HideFlags.DontSave;
                runtimeProfile.SetRuntimeVegetationInstanceCount(targetVegetationInstanceCount);
                try
                {
                    ApplyVegetation(_terrainSeed, _terrainResult, runtimeProfile);
                }
                finally
                {
                    Destroy(runtimeProfile);
                }
                stopwatch.Stop();
                vegetationMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
                _appliedVegetationInstanceCount = targetVegetationInstanceCount;
            }

            PlayGrowthPulse(isLevelUp);

            CurrentGrowthStage = state.StageIndex;
            CurrentGreenPoints = state.GreenPoints;
            _appliedGrowthState = state;
            _hasAppliedGrowthState = true;
            RefreshDebugVegetation(state);

            // マルチプレイのホスト: 緑化状態をゲストへ配り直す（湖の水位・緑み・草の量を揃える）。
            if (SpaceCasino.Network.MultiplayerSession.IsHost)
            {
                SpaceCasino.Network.PlanetNetworkSync.FindInScene()?.ServerRefreshGrowth();
            }

            OnGrowthStageChanged?.Invoke(state.StageIndex, previousStage);
            Debug.Log($"[HomePlanetTerrainApplier] 惑星が成長: 段階 {previousStage} → {state.StageIndex}" +
                      $"（緑化ポイント {state.GreenPoints}）充填率 {state.LakeFillRatio:F2} / " +
                      $"草 {targetVegetationInstanceCount}本 / 緑み {state.Greenness:F2}");
            Debug.Log($"[HomePlanetTerrainApplier] 成長更新時間: " +
                      $"緑化ポイント集計={_lastGreenPointCalculationMilliseconds:F1}ms / " +
                      $"湖水面={lakeMilliseconds:F1}ms / 雑草={vegetationMilliseconds:F1}ms");
        }

        private static readonly int RiseTShaderId = Shader.PropertyToID("_RiseT");
        private static readonly int RiseFromShaderId = Shader.PropertyToID("_RiseFrom");

        /// <summary>段階アップの水位上昇で、最低でもこの高さ（m）は下から上がって見せる。</summary>
        private const float MinVisibleWaterRiseMeters = 1.5f;

        /// <summary>水位上昇を伴うときの _FadeIn の長さ（秒）。上昇（GrowthWaterFadeSeconds）より短くする。</summary>
        private const float WaterRiseFadeSeconds = 0.4f;

        private void AnimateLakeSurface(bool isLevelUp, float fromSurfaceRadius, float toSurfaceRadius)
        {
            Material lakeMaterial = ResolveLakeWaterMaterial();
            if (lakeMaterial == null)
            {
                return;
            }

            _waterFadeTween?.Kill();
            _waterFadeTween = null;
            _waterRiseTween?.Kill();
            _waterRiseTween = null;

            // 段階アップのときだけ「前回水位→新水位」を放射スケールで上げる。
            // 前回メッシュが無い（初回出現）ときは開始半径が取れないので上昇は行わず、_FadeIn に任せる。
            bool canRise = isLevelUp
                && _profile.GrowthWaterFadeSeconds > 0f
                && isActiveAndEnabled
                && fromSurfaceRadius > 0.01f
                && toSurfaceRadius > 0.01f
                && fromSurfaceRadius < toSurfaceRadius;

            if (canRise)
            {
                // 惑星中心基準の放射スケール比。新水面の頂点を前回水位の高さまで縮めてから等倍へ戻す。
                // ⚠️ 段階間の実比は 0.995 前後で、0.99 に丸めても上昇量は 0.5m ほどしかなく、
                //    同時に走る _FadeIn の下に隠れて「水が上がる」ようには見えなかった（2026-09-05 実測）。
                //    MinVisibleWaterRiseMeters ぶんは下から上がるよう開始半径を押し下げてから、
                //    0.95〜0.99 に収める（下げ過ぎると湖が一瞬空になり不自然）。下限 0.95 が先に
                //    効く小さな水面半径（30m 未満）では押し下げ量は 1.5m に届かないが、安全側に倒す。
                float minVisibleRiseScale = 1f - MinVisibleWaterRiseMeters / toSurfaceRadius;
                float riseFrom = Mathf.Clamp(
                    Mathf.Min(fromSurfaceRadius / toSurfaceRadius, minVisibleRiseScale), 0.95f, 0.99f);
                lakeMaterial.SetFloat(RiseFromShaderId, riseFrom);
                lakeMaterial.SetFloat(RiseTShaderId, 0f);
                _waterRiseTween = lakeMaterial
                    .DOFloat(1f, RiseTShaderId, _profile.GrowthWaterFadeSeconds)
                    .SetEase(Ease.OutCubic)
                    .SetLink(gameObject);
            }
            else
            {
                lakeMaterial.SetFloat(RiseFromShaderId, 1f);
                lakeMaterial.SetFloat(RiseTShaderId, 1f);
            }

            if (isLevelUp && _profile.GrowthWaterFadeSeconds > 0f && isActiveAndEnabled)
            {
                // 上昇中はフェードを短くする。上昇と同じ長さで透明から出すと、上がっている最中の
                // 水面がほぼ見えず、上昇演出そのものが伝わらない。フェードは新しい岸線の
                // ポップを隠すぶんだけあればよい。初回出現（上昇なし）はこれまで通り全長で出す。
                float fadeSeconds = canRise
                    ? Mathf.Min(WaterRiseFadeSeconds, _profile.GrowthWaterFadeSeconds)
                    : _profile.GrowthWaterFadeSeconds;
                lakeMaterial.SetFloat("_FadeIn", 0f);
                _waterFadeTween = lakeMaterial
                    .DOFloat(1f, "_FadeIn", fadeSeconds)
                    .SetLink(gameObject);
            }
            else
            {
                lakeMaterial.SetFloat("_FadeIn", 1f);
            }
        }

        /// <summary>
        /// 湖水面メッシュの、惑星中心からの平均頂点半径を返す。頂点は原点（惑星中心）基準。
        /// ⚠️ bounds.center.magnitude は使えない。湖は惑星全周に散らばるため、
        ///    合成バウンディングの中心は惑星中心付近（≈0）になり水面半径にならない。
        ///    頂点の原点からの距離を平均する（頂点数が多いので一定間隔で間引く）。
        /// </summary>
        private static float MeasureLakeSurfaceRadius(Mesh mesh)
        {
            if (mesh == null) return 0f;
            Vector3[] verts = mesh.vertices;
            if (verts == null || verts.Length == 0) return 0f;
            int stride = Mathf.Max(1, verts.Length / 512);
            double sum = 0d;
            int count = 0;
            for (int i = 0; i < verts.Length; i += stride)
            {
                sum += verts[i].magnitude;
                count++;
            }
            return count > 0 ? (float)(sum / count) : 0f;
        }

        private void PlayGrowthPulse(bool isLevelUp)
        {
            if (_generatedTerrainMaterial == null)
            {
                return;
            }

            _growthPulseSequence?.Kill();
            _growthPulseSequence = null;
            _generatedTerrainMaterial.SetFloat("_GrowthPulse", 0f);

            if (!isLevelUp || _profile.GrowthPulseStrength <= 0f ||
                _profile.GrowthPulseSeconds <= 0f || !isActiveAndEnabled)
            {
                return;
            }

            float halfDuration = _profile.GrowthPulseSeconds * 0.5f;
            _growthPulseSequence = DOTween.Sequence()
                .Append(_generatedTerrainMaterial.DOFloat(
                    _profile.GrowthPulseStrength, "_GrowthPulse", halfDuration))
                .Append(_generatedTerrainMaterial.DOFloat(0f, "_GrowthPulse", halfDuration))
                .SetLink(gameObject);
        }

        private void ReplaceLakeSurfaceMesh(Mesh newLakeSurfaceMesh)
        {
            if (_lakeSurfaceRenderer != null
                && _lakeSurfaceRenderer.TryGetComponent<MeshFilter>(out var lakeMeshFilter))
            {
                lakeMeshFilter.sharedMesh = null;
            }

            if (_generatedLakeSurfaceMesh != null)
            {
                Destroy(_generatedLakeSurfaceMesh);
            }

            _generatedLakeSurfaceMesh = newLakeSurfaceMesh;
            _terrainResult.LakeSurfaceMesh = newLakeSurfaceMesh;
            ApplyLakeSurface(newLakeSurfaceMesh);
        }

        private static readonly int PrevGreennessShaderId = Shader.PropertyToID("_HomeGrowthPrevGreenness");

        private void ApplyGreenness(float greenness)
        {
            if (_generatedTerrainMaterial == null)
            {
                return;
            }

            // 波面がまだ届いていない側に残す色。カットシーン中はシェーダーがこれを読む。
            float previousGreenness = float.IsNaN(_appliedGreenness) ? 0f : _appliedGreenness;
            Shader.SetGlobalFloat(PrevGreennessShaderId, previousGreenness);

            _generatedTerrainMaterial.SetColor("_GrassColor", _profile.GrowthGrassColor);
            _greennessTween?.Kill();

            // カットシーンが再生中なら、緑みの補間は波紋が担当する。
            // ここでトゥイーンすると二重のフェードになるため即時反映する。
            bool cutscenePlaying = ResolveCutscene()?.IsPlaying ?? false;

            if (!cutscenePlaying && _profile.GrowthTransitionSeconds > 0f && isActiveAndEnabled)
            {
                _greennessTween = _generatedTerrainMaterial
                    .DOFloat(greenness, "_Greenness", _profile.GrowthTransitionSeconds)
                    .SetLink(gameObject);
            }
            else
            {
                _generatedTerrainMaterial.SetFloat("_Greenness", greenness);
                _greennessTween = null;
            }

            _appliedGreenness = greenness;
        }

        private void ApplyLandmarks(uint seed, HomePlanetTerrainResult result)
        {
            if (!_profile.EnableLandmarks || result.Landmarks == null)
            {
                return;
            }

            int craterCount = 0;
            int mesaCount = 0;
            int riftCount = 0;
            int crystalSiteCount = 0;
            for (int i = 0; i < result.Landmarks.Count; i++)
            {
                switch (result.Landmarks[i].Kind)
                {
                    case HomePlanetLandmarkKind.クレーター:
                        craterCount++;
                        break;
                    case HomePlanetLandmarkKind.メサ:
                        mesaCount++;
                        break;
                    case HomePlanetLandmarkKind.地溝:
                        riftCount++;
                        break;
                    case HomePlanetLandmarkKind.結晶の露頭:
                        crystalSiteCount++;
                        break;
                }
            }

            // 地形適用のたびにシードから作り直すので、前回ぶんの控えは先に捨てる。
            // 結晶の露頭が 0 件だった場合に前回の控えが残っていると、
            // 存在しないクリスタルを建築オブジェクトとして生成してしまう。
            _crystalPlacements.Clear();
            _rawCrystalObjects.Clear();

            // ⚠️ マルチプレイのゲストはクリスタルを自分で生やさない。
            //    ホストのクリスタルは建築オブジェクトとしてスナップショットで届くため、
            //    ここでも生やすと同じシードから同じ位置に二重に出る。
            bool isGuest = SpaceCasino.Network.MultiplayerSession.IsGuest && !_restoringLocalTerrain;

            int crystalCount = 0;
            if (crystalSiteCount > 0 && !isGuest && CanCreateCrystals())
            {
                _landmarksRoot = new GameObject("Landmarks");
                _landmarksRoot.layer = gameObject.layer;
                _landmarksRoot.transform.SetParent(transform, false);

                int siteIndex = 0;
                for (int i = 0; i < result.Landmarks.Count; i++)
                {
                    HomePlanetLandmark landmark = result.Landmarks[i];
                    if (landmark.Kind != HomePlanetLandmarkKind.結晶の露頭) continue;

                    crystalCount += CreateCrystalSite(seed, siteIndex, landmark, result);
                    siteIndex++;
                }
            }

            Debug.Log($"[HomePlanetTerrainApplier] ランドマーク: " +
                      $"クレーター{craterCount}個 / メサ{mesaCount}個 / " +
                      $"地溝{riftCount}本 / 結晶露頭{crystalSiteCount}箇所（結晶{crystalCount}本）" +
                      (isGuest ? "。※ゲストのため結晶はホストの同期物に任せます。" : "。"));
        }

        private bool CanCreateCrystals()
        {
            if (_terrainCollider == null || _crystalMeshes == null || _crystalMeshes.Length == 0)
            {
                Debug.LogWarning("[HomePlanetTerrainApplier] 結晶メッシュまたは地形コライダーが未設定です。");
                return false;
            }

            if (_crystalAccentMaterials == null ||
                _crystalAccentMaterials.Length != _crystalMeshes.Length)
            {
                Debug.LogWarning("[HomePlanetTerrainApplier] 結晶メッシュと発光マテリアルの数が一致しません。");
                return false;
            }

            return true;
        }

        private int CreateCrystalSite(
            uint seed, int siteIndex, HomePlanetLandmark landmark,
            HomePlanetTerrainResult result)
        {
            uint siteSeed = (seed ^ ((uint)siteIndex * 2654435761u)) | 1u;
            var rng = new Unity.Mathematics.Random(siteSeed);
            int minCount = math.min(_profile.CrystalsPerSiteMin, _profile.CrystalsPerSiteMax);
            int maxCount = math.max(_profile.CrystalsPerSiteMin, _profile.CrystalsPerSiteMax);
            int requestedCount = minCount == maxCount
                ? minCount
                : rng.NextInt(minCount, maxCount + 1);

            float3 centerDirection = math.normalize(landmark.Direction);
            float3 reference = math.abs(centerDirection.y) < 0.9f
                ? new float3(0f, 1f, 0f)
                : new float3(1f, 0f, 0f);
            float3 tangentA = math.normalize(math.cross(reference, centerDirection));
            float3 tangentB = math.cross(centerDirection, tangentA);
            int createdCount = 0;

            for (int crystalIndex = 0; crystalIndex < requestedCount; crystalIndex++)
            {
                float distance = math.sqrt(rng.NextFloat()) * _profile.CrystalSiteRadius;
                float azimuth = rng.NextFloat(0f, 2f * math.PI);
                float angularOffset = distance / math.max(_profile.BaseRadius, 1e-5f);
                float3 tangent = tangentA * math.cos(azimuth) + tangentB * math.sin(azimuth);
                float3 localDirection = math.normalize(
                    centerDirection * math.cos(angularOffset) +
                    tangent * math.sin(angularOffset));
                int meshIndex = rng.NextInt(0, _crystalMeshes.Length);
                float scale = rng.NextFloat(
                    math.min(_profile.CrystalMinScale, _profile.CrystalMaxScale),
                    math.max(_profile.CrystalMinScale, _profile.CrystalMaxScale));
                float yaw = rng.NextFloat(0f, 360f);

                Vector3 worldDirection = transform.TransformDirection(
                    new Vector3(localDirection.x, localDirection.y, localDirection.z)).normalized;
                Vector3 rayOrigin = transform.position + worldDirection *
                    (_profile.BaseRadius + _profile.ElevationScale + 5f);
                var ray = new Ray(rayOrigin, -worldDirection);
                if (!_terrainCollider.Raycast(
                        ray, out RaycastHit hit, _profile.ElevationScale + 10f))
                {
                    continue;
                }

                float slope = Vector3.Angle(hit.normal, worldDirection);
                if (slope > _profile.CrystalMaxSlopeDegrees ||
                    IsSubmerged(localDirection, result))
                {
                    continue;
                }

                GameObject crystal = new GameObject(
                    $"結晶_{siteIndex:D2}_{crystalIndex:D2}");
                crystal.layer = gameObject.layer;
                crystal.transform.SetParent(_landmarksRoot.transform, true);
                crystal.transform.SetPositionAndRotation(
                    hit.point,
                    Quaternion.FromToRotation(Vector3.up, hit.normal) *
                    Quaternion.AngleAxis(yaw, Vector3.up));
                crystal.transform.localScale = Vector3.one * scale;

                MeshFilter filter = crystal.AddComponent<MeshFilter>();
                filter.sharedMesh = _crystalMeshes[meshIndex];
                MeshRenderer renderer = crystal.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = new[]
                {
                    _crystalBaseMaterial,
                    _crystalAccentMaterials[meshIndex],
                };
                createdCount++;

                // 新規セーブの初回に建築オブジェクトへ差し替えるため、配置を控えておく。
                // 既存セーブではこの素の GameObject がそのまま見た目になる
                // （セーブ対象ではないので、建築オブジェクト化すると増殖する）。
                _crystalPlacements.Add(new CrystalPlacement(
                    crystal.transform.position, crystal.transform.rotation, meshIndex));
                _rawCrystalObjects.Add(crystal);
            }

            return createdCount;
        }

        private bool IsSubmerged(float3 localDirection, HomePlanetTerrainResult result)
        {
            return SampleVertexFlag(localDirection, result?.SubmergedVertices);
        }

        /// <summary>
        /// 充填率 1.00（湖が最大まで育った状態）で水没するかを判定する。
        /// 草の散布と木の位置修復はこちらを使う。
        /// </summary>
        private bool IsSubmergedAtMaxWaterLevel(float3 localDirection, HomePlanetTerrainResult result)
        {
            return SampleVertexFlag(localDirection, result?.MaxSubmergedVertices);
        }

        /// <summary>
        /// 惑星ローカルの方向から、対応する地形メッシュ頂点のフラグを読む。
        /// 配列が無い／解像度が不正なときは false を返す。
        /// </summary>
        private bool SampleVertexFlag(float3 localDirection, bool[] flags)
        {
            if (flags == null || flags.Length == 0)
            {
                return false;
            }

            int meshResolution = Mathf.RoundToInt(Mathf.Sqrt(
                flags.Length / (float)CubeSphereGrid.FaceCount));
            if (meshResolution < 2) return false;

            CubeSphereGrid.DirectionToFaceUv(
                localDirection, _profile.UseSpherifiedCube,
                out int face, out float u, out float v);
            float2 grid = CubeSphereGrid.UvToGrid(u, v, meshResolution);
            int x = math.clamp((int)math.round(grid.x), 0, meshResolution - 1);
            int y = math.clamp((int)math.round(grid.y), 0, meshResolution - 1);
            int index = face * meshResolution * meshResolution + y * meshResolution + x;
            return index >= 0 && index < flags.Length && flags[index];
        }

        private void ApplyTerrainMaterial(uint seed)
        {
            if (_terrainMaterialSource == null)
            {
                Debug.LogWarning("[HomePlanetTerrainApplier] 地形マテリアルが未設定です。");
                return;
            }

            if (!TryGetComponent<MeshRenderer>(out var meshRenderer))
            {
                Debug.LogError("[HomePlanetTerrainApplier] MeshRenderer が取得できません。");
                return;
            }

            if (_generatedTerrainMaterial != null)
            {
                Destroy(_generatedTerrainMaterial);
            }

            HomePlanetColorPalette palette = HomePlanetPalette.Build(seed);
            // 土の明るさを地面に合わせ、パレット本体は変えずに RGB だけ暗くする。
            Color soilBaseColor = palette.Mid * 0.27f;
            Color soilMidColor = Color.Lerp(palette.Low, palette.Mid, 0.5f) * 0.27f;
            Color soilShadowColor = palette.Low * 0.27f;
            soilBaseColor.a = 1f;
            soilMidColor.a = 1f;
            soilShadowColor.a = 1f;
            Shader.SetGlobalColor("_HomeSoilPaletteBaseColor", soilBaseColor);
            Shader.SetGlobalColor("_HomeSoilPaletteMidColor", soilMidColor);
            Shader.SetGlobalColor("_HomeSoilPaletteShadowColor", soilShadowColor);
            Shader.SetGlobalFloat("_HomeSoilPaletteValid", 1f);
            _generatedTerrainMaterial = new Material(_terrainMaterialSource)
            {
                name = $"ホーム惑星_地形_{palette.FamilyName}_ランタイム"
            };
            _generatedTerrainMaterial.SetColor("_LowColor", palette.Low);
            _generatedTerrainMaterial.SetColor("_MidColor", palette.Mid);
            _generatedTerrainMaterial.SetColor("_HighColor", palette.High);
            _generatedTerrainMaterial.SetColor("_CliffColor", palette.Cliff);
            _generatedTerrainMaterial.SetFloat("_BaseRadius", _profile.BaseRadius);
            _generatedTerrainMaterial.SetFloat("_ElevationScale", _profile.ElevationScale);
            _generatedTerrainMaterial.SetFloat("_Greenness", 0f);
            _generatedTerrainMaterial.SetColor("_GrassColor", _profile.GrowthGrassColor);
            _generatedTerrainMaterial.SetFloat("_GrowthPulse", 0f);
            meshRenderer.sharedMaterial = _generatedTerrainMaterial;

            Debug.Log($"[HomePlanetTerrainApplier] 地形パレット系統: {palette.FamilyName}");
        }

        private void ApplyVegetation(
            uint seed, HomePlanetTerrainResult result, HomePlanetTerrainProfileSO vegetationProfile)
        {
            // 草は BOD_GrassPatch_S の実オブジェクトとして配置するため、散布描画は常に止める。
            // ⚠️ 散布描画と実オブジェクトの両方が出ると草が二重に見える。
            if (_vegetationRenderer != null)
            {
                if (VegetationFieldInfo != null)
                {
                    VegetationFieldInfo.SetValue(_vegetationRenderer, null);
                }

                _vegetationRenderer.enabled = false;
            }

            if (_runtimeVegetationField != null)
            {
                Destroy(_runtimeVegetationField);
                _runtimeVegetationField = null;
            }

            if (!vegetationProfile.EnableVegetation)
            {
                return;
            }

            if (_grassMeshes == null || _grassMeshes.Length == 0)
            {
                Debug.LogWarning("[HomePlanetTerrainApplier] 草メッシュが未設定です。");
                return;
            }

            Material[][] materials = new Material[_grassMeshes.Length][];
            for (int i = 0; i < materials.Length; i++)
            {
                materials[i] = _grassMaterials;
            }

            // ⚠️ SubmergedVertices（生成時点の水位）ではなく MaxSubmergedVertices を渡すこと。
            //    湖は緑化段階で充填率 0.30 → 1.00 まで育つため、生成時点の水位で散布すると
            //    あとから草が水没する。最大水位で判定しておけば、湖が満水になっても水没しない。
            List<EnvScatterFieldSO.Group> groups = HomePlanetVegetationScatter.Build(
                seed,
                result.Mesh,
                result.MaxSubmergedVertices,
                vegetationProfile,
                _grassMeshes,
                materials,
                transform.position);

            HomePlanetVegetationScatterStats stats = HomePlanetVegetationScatter.LastStats;
            Debug.Log($"[HomePlanetTerrainApplier] 雑草散布: {stats.InstanceCount}本、" +
                      $"候補頂点={stats.CandidateVertexCount}、水中除外={stats.SubmergedRejectedCount}、" +
                      $"急斜面除外={stats.SlopeRejectedCount}、群落マスク除外={stats.PatchRejectedCount}、" +
                      $"処理時間={stats.Milliseconds:F1}ms");

            // ⚠️ ここでは草の実オブジェクトを生成しない。
            //    草は _placedObjects に入る＝セーブ対象になるため、地形適用のたびに生成すると
            //    既存セーブでは RestorePlacedObjects が復元した草へ上乗せされて増殖し、
            //    「草が増える→緑化ポイント増→段階上昇→さらに草が増える」の
            //    正のフィードバックループも起きる。
            //    生成は新規セーブの初回だけ SpawnDefaultGrassAsync から1回行う。
            _lastVegetationGroups = groups;
        }

        /// <summary>
        /// デフォルトの草を建築オブジェクトとして配置する。
        /// ⚠️ 新規セーブの初回だけ呼ぶこと。既存セーブでは RestorePlacedObjects が
        ///    セーブ済みの草を復元するので、ここで生成すると起動のたびに増殖する。
        /// </summary>
        public async UniTask SpawnDefaultGrassAsync(CancellationToken cancellationToken)
        {
            // 呼び出し元の SaveManager は DontDestroyOnLoad なので、渡されたトークンだけでは
            // この惑星が破棄されても生成が止まらない。自分の破棄トークンと束ねる。
            _grassSpawnCts?.Cancel();
            _grassSpawnCts?.Dispose();
            _grassSpawnCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken, this.GetCancellationTokenOnDestroy());
            CancellationToken token = _grassSpawnCts.Token;

            try
            {
                // 散布位置の計算には地形が要る。ApplyAsync の完了を待つ。
                await UniTask.WaitUntil(() => IsApplied, cancellationToken: token);

                PlanetCtrl planetCtrl = ResolvePlanetCtrlForGrass();
                if (planetCtrl == null) return;

                await SpawnGrassBuildObjectsAsync(_lastVegetationGroups, planetCtrl, token);
            }
            catch (OperationCanceledException)
            {
                // GameObject の破棄によるキャンセルは正常終了として扱う。
                // ここで例外を投げ返すと、呼び出し元の SaveManager.LoadAsync が
                // 以降の初期化（Config書き込み・NPC復元・初回セーブ）を丸ごと中断してしまう。
            }
        }

        /// <summary>
        /// 既設クリスタルを建築オブジェクトとして配置し直す。
        /// ⚠️ 新規セーブの初回だけ呼ぶこと。建築オブジェクトはセーブ対象になるため、
        ///    既存セーブで呼ぶと RestorePlacedObjects が復元したクリスタルへ上乗せされて増殖する。
        ///    既存セーブでは ApplyLandmarks が作る素の GameObject がそのまま見た目になる。
        /// </summary>
        public async UniTask SpawnDefaultCrystalsAsync(CancellationToken cancellationToken)
        {
            // 草と同じ理由で、渡されたトークンだけでは惑星の破棄で止まらない。
            _crystalSpawnCts?.Cancel();
            _crystalSpawnCts?.Dispose();
            _crystalSpawnCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken, this.GetCancellationTokenOnDestroy());
            CancellationToken token = _crystalSpawnCts.Token;

            try
            {
                // クリスタルの配置は ApplyLandmarks が決めるので、地形適用の完了を待つ。
                await UniTask.WaitUntil(() => IsApplied, cancellationToken: token);

                PlanetCtrl planetCtrl = ResolvePlanetCtrlForGrass();
                if (planetCtrl == null) return;

                await SpawnCrystalBuildObjectsAsync(planetCtrl, token);
            }
            catch (OperationCanceledException)
            {
                // GameObject の破棄によるキャンセルは正常終了として扱う。
                // ここで投げ返すと SaveManager.LoadAsync の以降の初期化が丸ごと止まる。
            }
        }

        /// <summary>
        /// 控えておいた配置から建築オブジェクトのクリスタルを生成し、素の GameObject と入れ替える。
        /// </summary>
        private async UniTask SpawnCrystalBuildObjectsAsync(
            PlanetCtrl planetCtrl,
            CancellationToken cancellationToken)
        {
            DespawnCrystalBuildObjects(planetCtrl);

            if (planetCtrl == null || _crystalPlacements.Count == 0) return;

            // RegisterPlacedObjectsBulk は DataIndex を1つしか取らないので、種別ごとに仕分ける。
            Dictionary<int, List<GameObject>> spawnedByDataIndex = new Dictionary<int, List<GameObject>>();
            Transform parent = planetCtrl.transform;
            int skippedCount = 0;

            for (int i = 0; i < _crystalPlacements.Count; i++)
            {
                CrystalPlacement placement = _crystalPlacements[i];
                if (placement.MeshIndex < 0 ||
                    placement.MeshIndex >= CrystalBuildObjectDataIndices.Length)
                {
                    skippedCount++;
                    continue;
                }

                int dataIndex = CrystalBuildObjectDataIndices[placement.MeshIndex];
                BuildObjectData data = SaveManager.Instance != null
                    ? SaveManager.Instance.GetBuildDataByDataIndex(dataIndex)
                    : null;
                if (data == null || data.BuildObjPrefab == null)
                {
                    skippedCount++;
                    continue;
                }

                // スケールはプレハブ既定のまま（＝等倍）にする。セーブに拡大率が無いため。
                GameObject obj = Instantiate(data.BuildObjPrefab, parent);
                obj.transform.SetPositionAndRotation(placement.Position, placement.Rotation);

                if (!spawnedByDataIndex.TryGetValue(dataIndex, out List<GameObject> list))
                {
                    list = new List<GameObject>();
                    spawnedByDataIndex[dataIndex] = list;
                }

                list.Add(obj);
                _crystalObjects.Add(obj);

                // 置き換えられた素のクリスタルだけをその場で消す。
                // 建築データが引けず素のまま残った分は消してはいけない（見た目が欠ける）。
                if (i < _rawCrystalObjects.Count && _rawCrystalObjects[i] != null)
                {
                    Destroy(_rawCrystalObjects[i]);
                    _rawCrystalObjects[i] = null;
                }

                if ((i + 1) % CrystalSpawnBatchSize == 0)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                }
            }

            foreach (KeyValuePair<int, List<GameObject>> pair in spawnedByDataIndex)
            {
                planetCtrl.RegisterPlacedObjectsBulk(pair.Value, pair.Key);
            }

            Debug.Log(
                $"[HomePlanetTerrainApplier] 既設クリスタルを建築オブジェクトとして " +
                $"{_crystalObjects.Count} 個配置しました" +
                (skippedCount > 0
                    ? $"（{skippedCount} 個は建築データが引けなかったので素のまま残しました）"
                    : "。"));
        }

        /// <summary>配置済みのクリスタル建築オブジェクトを片付ける。</summary>
        private void DespawnCrystalBuildObjects(PlanetCtrl planetCtrl)
        {
            for (int i = 0; i < _crystalObjects.Count; i++)
            {
                GameObject obj = _crystalObjects[i];
                if (obj == null) continue;
                planetCtrl?.UnregisterPlacedObject(obj);
                Destroy(obj);
            }

            _crystalObjects.Clear();
        }

        /// <summary>草の配置先となる PlanetCtrl を解決する。取得できなければ null。</summary>
        private PlanetCtrl ResolvePlanetCtrlForGrass()
        {
            if (!TryGetComponent<PlanetCtrl>(out PlanetCtrl planetCtrl))
            {
                Debug.LogWarning("[HomePlanetTerrainApplier] PlanetCtrl が取得できないため、草を配置できません。");
                return null;
            }

            return planetCtrl;
        }

        /// <summary>
        /// 散布位置から BOD_GrassPatch_S を配置する。
        /// ⚠️ 描画専用の散布とは違い PlacedObjectMarker 付きの実オブジェクトになるので、
        ///    セーブ対象になり右クリックで選択・回収できる。
        /// </summary>
        private async UniTask SpawnGrassBuildObjectsAsync(
            List<EnvScatterFieldSO.Group> groups,
            PlanetCtrl planetCtrl,
            CancellationToken cancellationToken)
        {
            DespawnGrassBuildObjects(planetCtrl);

            if (groups == null || planetCtrl == null) return;

            BuildObjectData grassData = SaveManager.Instance != null
                ? SaveManager.Instance.GetBuildDataByDataIndex(GrassBuildObjectDataIndex)
                : null;
            if (grassData == null || grassData.BuildObjPrefab == null)
            {
                Debug.LogWarning($"[HomePlanetTerrainApplier] DataIndex {GrassBuildObjectDataIndex} の草プレハブが取得できません。");
                return;
            }

            // 散布インスタンスを平坦化し、GrassInstancesPerPatch 個おきに1個だけ採用する
            List<EnvScatterFieldSO.Instance> picked = new List<EnvScatterFieldSO.Instance>();
            int counter = 0;
            for (int g = 0; g < groups.Count; g++)
            {
                List<EnvScatterFieldSO.Instance> instances = groups[g].Instances;
                if (instances == null) continue;
                for (int i = 0; i < instances.Count; i++)
                {
                    if (counter++ % GrassInstancesPerPatch != 0) continue;
                    picked.Add(instances[i]);
                }
            }

            List<GameObject> spawned = new List<GameObject>(picked.Count);
            Transform parent = planetCtrl.transform;
            for (int i = 0; i < picked.Count; i += GrassSpawnBatchSize)
            {
                int count = Mathf.Min(GrassSpawnBatchSize, picked.Count - i);
                for (int k = 0; k < count; k++)
                {
                    EnvScatterFieldSO.Instance src = picked[i + k];
                    GameObject obj = Instantiate(grassData.BuildObjPrefab, parent);
                    obj.transform.position = src.Position;
                    obj.transform.rotation = src.Rotation;
                    obj.transform.localScale = grassData.BuildObjPrefab.transform.localScale * src.Scale;
                    TryGroundGrassBuildObject(obj.transform);
                    spawned.Add(obj);
                }

                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }

            planetCtrl.RegisterPlacedObjectsBulk(spawned, GrassBuildObjectDataIndex);
            _grassObjects.Clear();
            _grassObjects.AddRange(spawned);

            Debug.Log($"[HomePlanetTerrainApplier] デフォルト草を建築オブジェクトとして {spawned.Count} 個配置しました" +
                      $"（散布インスタンス {counter} 本ぶん）。");
        }

        /// <summary>配置済みの草オブジェクトを片付ける。</summary>
        private void DespawnGrassBuildObjects(PlanetCtrl planetCtrl)
        {
            for (int i = 0; i < _grassObjects.Count; i++)
            {
                GameObject obj = _grassObjects[i];
                if (obj == null) continue;
                planetCtrl?.UnregisterPlacedObject(obj);
                Destroy(obj);
            }

            _grassObjects.Clear();
        }

        /// <summary>
        /// 草むら小の根元と姿勢を実地形へ合わせる。レイが外れたときは元の姿勢を維持する。
        /// 現在の上方向に沈み込み距離を戻してから方位を求めるため、再投影で沈み込みが累積しない。
        /// </summary>
        public bool TryGroundGrassBuildObject(Transform grassTransform)
        {
            if (grassTransform == null || _profile == null || _generatedTerrainMesh == null ||
                _terrainCollider == null || _terrainCollider.sharedMesh != _generatedTerrainMesh)
                return false;

            Vector3 center = transform.position;
            Vector3 direction = grassTransform.position + grassTransform.up * GrassGroundInset - center;
            if (direction.sqrMagnitude <= 0.0001f) return false;
            direction.Normalize();

            float outerRadius = Mathf.Max(
                _profile.BaseRadius + _profile.ElevationScale + 5f,
                Vector3.Distance(grassTransform.position, center) + 5f);
            Ray ray = new Ray(center + direction * outerRadius, -direction);
            if (!_terrainCollider.Raycast(ray, out RaycastHit hit, outerRadius + 5f)) return false;

            grassTransform.position = hit.point - hit.normal * GrassGroundInset;
            grassTransform.rotation = Quaternion.FromToRotation(grassTransform.up, hit.normal) * grassTransform.rotation;
            return true;
        }

        /// <summary>地形の生成・再生成後、復元済みの草だけを再接地して BRG 行列を更新する。</summary>
        private void GroundExistingGrassBuildObjects()
        {
            if (!TryGetComponent<PlanetCtrl>(out var planetCtrl)) return;

            _repairedObjectBuffer.Clear();
            PlacedObjectMarker[] markers = GetComponentsInChildren<PlacedObjectMarker>(true);
            foreach (PlacedObjectMarker marker in markers)
            {
                if (marker.DataIndex != GrassBuildObjectDataIndex) continue;
                if (TryGroundGrassBuildObject(marker.transform))
                    _repairedObjectBuffer.Add(marker.gameObject);
            }

            if (_repairedObjectBuffer.Count > 0)
            {
                Physics.SyncTransforms();
                planetCtrl.NotifyPlacedObjectsMoved(_repairedObjectBuffer, false);
            }
            _repairedObjectBuffer.Clear();
        }

        /// <summary>
        /// 惑星の半径が変わったことで地中に埋まった／空中に浮いた配置物を、地表へ投影して修復する。
        /// mdl_HomePlanet 直下の配置物は旧半径30mの惑星に合わせて Editor 上で置かれているため、
        /// 半径50mの手続き地形では全件が約20m地中に埋まる。
        ///
        /// セーブから復元済みの正しい配置物まで動かさないよう、
        /// 「明らかに範囲外のものだけ」を対象とする修復パスとして実装する。
        /// </summary>
        private void RepairPlacedObjectPositions()
        {
            if (_profile == null || _restoringLocalTerrain) return;
            // 整地済みセーブは配置物の最終位置も保存済み。積み重ねを地面へ落とさない。
            if (!_applyingHostTerrain && SaveManager.Instance?.HomePlanetTerrainEdits?.Length > 0) return;

            Physics.SyncTransforms();

            Vector3 center = transform.position;
            float minValid = _profile.BaseRadius - 0.5f;
            float maxValid = _profile.BaseRadius + _profile.ElevationScale + 0.5f;
            PlacedObjectMarker[] markers = GetComponentsInChildren<PlacedObjectMarker>(true);
            int repairedCount = 0;
            int raycastMissCount = 0;
            int lakeAvoidedCount = 0;

            // 動かした配置物は BRG の行列が古いままになるため、あとでまとめて取り直す。
            _repairedObjectBuffer.Clear();

            foreach (PlacedObjectMarker marker in markers)
            {
                Transform markerTransform = marker.transform;
                float radius = Vector3.Distance(markerTransform.position, center);
                if (radius >= minValid && radius <= maxValid) continue;

                Vector3 direction = markerTransform.position - center;
                if (direction.sqrMagnitude <= Mathf.Epsilon) continue;

                direction.Normalize();

                // ⚠️ 湖の中に降ろさない。湖は緑化段階で満水（充填率1.00）まで育つため、
                //    最大水位で水没する方位なら、最寄りの陸地の方位へずらしてから地表へ落とす。
                //    見つからなければ元の方位のまま（本数は必ず維持する。削除はしない）。
                Vector3 dryDirection = FindDryDirection(direction);
                if (dryDirection != direction)
                {
                    lakeAvoidedCount++;
                    direction = dryDirection;
                }

                Vector3 origin = center + direction * (_profile.BaseRadius + _profile.ElevationScale + 5f);
                float distance = _profile.ElevationScale + 10f;
                int layerMask = 1 << gameObject.layer;

                if (Physics.Raycast(
                        origin,
                        -direction,
                        out RaycastHit hit,
                        distance,
                        layerMask,
                        QueryTriggerInteraction.Ignore))
                {
                    markerTransform.position = hit.point;
                    markerTransform.rotation =
                        Quaternion.FromToRotation(markerTransform.up, hit.normal) * markerTransform.rotation;
                }
                else
                {
                    markerTransform.position = center + direction * _profile.BaseRadius;
                    raycastMissCount++;
                }

                _repairedObjectBuffer.Add(marker.gameObject);
                repairedCount++;
            }

            // ⚠️ BRG のワールド行列は登録時のスナップショットで、Transform の移動を追わない。
            //    ここで取り直さないと、当たり判定は地表なのに描画だけ地中に残る。
            //    まだ BRG へ登録されていない配置物（新規セーブの初回など）は 0 件が返るだけで問題ない。
            int brgRefreshedCount = 0;
            if (_repairedObjectBuffer.Count > 0 && TryGetComponent<PlanetCtrl>(out var planetCtrl))
            {
                brgRefreshedCount = planetCtrl.NotifyPlacedObjectsMoved(_repairedObjectBuffer);
            }

            _repairedObjectBuffer.Clear();

            Debug.Log($"[HomePlanetTerrainApplier] 配置物の地表位置修復: " +
                      $"修復した件数 {repairedCount} / {markers.Length}、レイが外れた件数 {raycastMissCount}、" +
                      $"BRG行列を取り直した件数 {brgRefreshedCount}、湖を避けた件数 {lakeAvoidedCount}");
        }

        /// <summary>木を湖から避けるときの、1リングあたりの角度（度）。</summary>
        private const float LakeAvoidAngleStepDegrees = 2f;

        /// <summary>木を湖から避けるときの最大リング数（2° × 20 = 最大 40°）。</summary>
        private const int LakeAvoidMaxRings = 20;

        /// <summary>木を湖から避けるとき、1リングで試す方位の数。</summary>
        private const int LakeAvoidSamplesPerRing = 12;

        /// <summary>
        /// 指定したワールド方向が最大水位で水没するなら、最寄りの陸地方向を探して返す。
        /// 見つからなければ元の方向をそのまま返す。
        ///
        /// 元の方位を中心に同心円状（リング状）へ広げながら探すので、
        /// 「できるだけ元の位置の近くで、湖の外」へ落ち着く。
        /// 探索順は決定論的なので、同じシードなら毎回同じ位置になる。
        /// </summary>
        /// <summary>
        /// <see cref="FindDryDirection"/> の公開版。
        /// 建築オブジェクトを湖の上に置きたくない外部ツール（ストア用アセットの撮影など）から使う。
        /// 木の配置と同じ判定を通るので、生成物どうしで挙動が食い違わない。
        /// </summary>
        public Vector3 FindDryWorldDirection(Vector3 worldDirection) => FindDryDirection(worldDirection);

        /// <summary>
        /// 指定したワールド方位が、湖が最大まで育った状態（充填率1.00）で水没するかを返す。
        /// NPC の経路探索が「将来水没する場所を歩けることにしない」判定に使う。
        ///
        /// ⚠️ 判定は最大水位で行う。現在の水位で判定すると、緑化段階が上がって水位が上がったときに
        /// 既に水中へ入っているNPCが出る。草・木の配置も同じ最大水位で判定しているので基準が揃う。
        /// 地形がまだ適用されていない間は false（水没していない）を返す。
        /// </summary>
        public bool IsWorldDirectionSubmergedAtMaxWaterLevel(Vector3 worldDirection)
        {
            if (_terrainResult == null || _terrainResult.MaxSubmergedVertices == null)
            {
                return false;
            }

            if (worldDirection.sqrMagnitude <= 1e-8f)
            {
                return false;
            }

            return IsSubmergedAtMaxWaterLevel(ToLocalDirection(worldDirection), _terrainResult);
        }

        private Vector3 FindDryDirection(Vector3 worldDirection)
        {
            if (_terrainResult == null || _terrainResult.MaxSubmergedVertices == null)
            {
                return worldDirection;
            }

            float3 localDirection = ToLocalDirection(worldDirection);
            if (!IsSubmergedAtMaxWaterLevel(localDirection, _terrainResult))
            {
                return worldDirection;
            }

            // 元の方位に垂直な2軸を作る（リング上の方位を作るための基底）
            Vector3 axisA = Vector3.Cross(worldDirection, Vector3.up);
            if (axisA.sqrMagnitude < 1e-6f) axisA = Vector3.Cross(worldDirection, Vector3.right);
            axisA.Normalize();
            Vector3 axisB = Vector3.Cross(worldDirection, axisA).normalized;

            for (int ring = 1; ring <= LakeAvoidMaxRings; ring++)
            {
                float angle = LakeAvoidAngleStepDegrees * ring;
                for (int sample = 0; sample < LakeAvoidSamplesPerRing; sample++)
                {
                    float phi = sample * (360f / LakeAvoidSamplesPerRing) * Mathf.Deg2Rad;
                    Vector3 tangent = (axisA * Mathf.Cos(phi) + axisB * Mathf.Sin(phi)).normalized;

                    // worldDirection と tangent は直交するので外積は退化しないが、
                    // 数値誤差で極小になった場合は念のためこの方位を飛ばす。
                    Vector3 rotationAxis = Vector3.Cross(worldDirection, tangent);
                    if (rotationAxis.sqrMagnitude < 1e-6f) continue;

                    Vector3 candidate = Quaternion.AngleAxis(angle, rotationAxis) * worldDirection;
                    candidate.Normalize();

                    if (!IsSubmergedAtMaxWaterLevel(ToLocalDirection(candidate), _terrainResult))
                    {
                        return candidate;
                    }
                }
            }

            return worldDirection;
        }

        /// <summary>ワールド方向を惑星ローカルの方向へ変換する。</summary>
        private float3 ToLocalDirection(Vector3 worldDirection)
        {
            Vector3 local = transform.InverseTransformDirection(worldDirection).normalized;
            return new float3(local.x, local.y, local.z);
        }

        private void ApplyLakeSurface(Mesh lakeSurfaceMesh)
        {
            if (lakeSurfaceMesh == null)
            {
                if (_lakeSurfaceRenderer != null)
                {
                    _lakeSurfaceRenderer.gameObject.SetActive(false);
                }
                return;
            }

            MeshFilter lakeMeshFilter = null;
            if (_lakeSurfaceRenderer != null)
            {
                _lakeSurfaceRenderer.TryGetComponent(out lakeMeshFilter);
            }

            if (_lakeSurfaceRenderer == null || lakeMeshFilter == null)
            {
                GameObject lakeSurface = new GameObject("LakeSurface");
                lakeSurface.transform.SetParent(transform, false);
                lakeMeshFilter = lakeSurface.AddComponent<MeshFilter>();
                _lakeSurfaceRenderer = lakeSurface.AddComponent<MeshRenderer>();
            }

            lakeMeshFilter.sharedMesh = lakeSurfaceMesh;
            _lakeSurfaceRenderer.sharedMaterial = ResolveLakeWaterMaterial();
            _lakeSurfaceRenderer.gameObject.SetActive(true);
        }

        private Material ResolveLakeWaterMaterial()
        {
            if (_generatedLakeWaterMaterial != null) return _generatedLakeWaterMaterial;

            if (_lakeWaterMaterial != null)
            {
                _generatedLakeWaterMaterial = new Material(_lakeWaterMaterial);
            }
            else
            {
                Shader shader = Shader.Find("SpaceCasino/HomePlanetLakeWater");
                if (shader == null)
                {
                    Debug.LogError("[HomePlanetTerrainApplier] 湖水面シェーダーが見つかりません。");
                    return null;
                }

                _generatedLakeWaterMaterial = new Material(shader);
            }

            _generatedLakeWaterMaterial.name = "ホーム惑星_湖水面_ランタイム";
            _generatedLakeWaterMaterial.SetFloat("_FadeIn", 1f);
            return _generatedLakeWaterMaterial;
        }

        private static void DestroyGeneratedResult(HomePlanetTerrainResult result)
        {
            if (result.Mesh != null) Destroy(result.Mesh);
            if (result.BuildSnapMesh != null) Destroy(result.BuildSnapMesh);
            if (result.LakeSurfaceMesh != null) Destroy(result.LakeSurfaceMesh);
        }

        private void OnDisable()
        {
            _greennessTween?.Kill();
            _greennessTween = null;
            _waterFadeTween?.Kill();
            _waterFadeTween = null;
            _waterRiseTween?.Kill();
            _waterRiseTween = null;
            _growthPulseSequence?.Kill();
            _growthPulseSequence = null;
            if (_generatedTerrainMaterial != null && !float.IsNaN(_appliedGreenness))
            {
                _generatedTerrainMaterial.SetFloat("_Greenness", _appliedGreenness);
                _generatedTerrainMaterial.SetFloat("_GrowthPulse", 0f);
            }
            if (_generatedLakeWaterMaterial != null)
            {
                _generatedLakeWaterMaterial.SetFloat("_FadeIn", 1f);
                // ⚠️ _FadeIn と同様に水位上昇も安全値へ戻す。戻さないと、上昇演出中に
                //    惑星が非表示化（PlanetDistantView の enabled=false 等）されてトゥイーンが
                //    中途で Kill されたとき、沈んだ _RiseT のまま固着し次の段階アップまで直らない。
                _generatedLakeWaterMaterial.SetFloat(RiseTShaderId, 1f);
                _generatedLakeWaterMaterial.SetFloat(RiseFromShaderId, 1f);
            }
        }

        private void OnDestroy()
        {
            DisposeGrowthDebug();
            if (_localTerrainForReturn != null && _localTerrainForReturn != _terrainResult)
                DestroyGeneratedResult(_localTerrainForReturn);
            _localTerrainForReturn = null;
            UnsubscribeFromBuildEvents();
            UnsubscribeFromBuildModeChanges();
            // 進行中の草生成を打ち切ってからトークン発行元を捨てる
            _grassSpawnCts?.Cancel();
            _grassSpawnCts?.Dispose();
            _grassSpawnCts = null;
            _crystalSpawnCts?.Cancel();
            _crystalSpawnCts?.Dispose();
            _crystalSpawnCts = null;
            _greennessTween?.Kill();
            _waterFadeTween?.Kill();
            _waterRiseTween?.Kill();
            _growthPulseSequence?.Kill();
            if (_vegetationRenderer != null) _vegetationRenderer.enabled = false;
            if (_generatedTerrainMesh != null) Destroy(_generatedTerrainMesh);
            if (BuildSnapMesh != null) Destroy(BuildSnapMesh);
            if (_generatedLakeSurfaceMesh != null) Destroy(_generatedLakeSurfaceMesh);
            if (_generatedLakeWaterMaterial != null) Destroy(_generatedLakeWaterMaterial);
            if (_generatedTerrainMaterial != null) Destroy(_generatedTerrainMaterial);
            if (_runtimeVegetationField != null) Destroy(_runtimeVegetationField);
            if (_landmarksRoot != null) Destroy(_landmarksRoot);
        }
    }
}
