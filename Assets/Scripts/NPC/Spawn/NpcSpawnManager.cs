using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.NPC;
using UnityEngine;
// SaveManager は Assets/Scripts/SaveManager.cs（グローバル名前空間）を参照する

/// <summary>
/// NPC出現条件を評価し、対象NPCをInstantiateで管理するコンポーネント
/// </summary>
public class NpcSpawnManager : MonoBehaviour
{
    [Header("NPCデータリスト")]
    [SerializeField] private List<NpcDataSO> _npcDataList = new List<NpcDataSO>();

    [Header("惑星設定")]
    [SerializeField] private Transform _planetTransform;
    [SerializeField] private LayerMask _planetLayerMask;
    [SerializeField] private LayerMask _buildObjectLayerMask;

    // PlanetCtrl.PlanetRadius から Start() で自動取得する
    private float _planetRadius;
    private PlanetCtrl _planetCtrl;

    [Header("スポーン設定")]
    [SerializeField] private float _npcCollisionCheckRadius = 1.5f;
    [SerializeField] private int _maxSpawnRetryCount = 30;
    [Tooltip("カメラからこの距離以内ではスポーンしない")]
    [SerializeField] private float _minDistanceFromCamera = 15f;
    [Tooltip("捕獲後、再スポーン可能になるまでの秒数")]
    [SerializeField] private float _respawnCooldownSeconds = 3600f; // 1時間
    [Tooltip("1回のスポーンで出現する最小体数")]
    [SerializeField, Min(1)] private int _minSpawnCount = 1;
    [Tooltip("1回のスポーンで出現する最大体数")]
    [SerializeField, Min(1)] private int _maxSpawnCount = 3;
    [Tooltip("捕獲開始時に残りの同種NPCが退去（フェードアウト）する秒数")]
    [SerializeField] private float _fleeFadeDuration = 0.8f;

    [Header("詰み防止：新規セーブ時の初期出現保証")]
    [Tooltip("新規セーブを開始したときだけ、出現条件を無視して各1体ずつ出現させるNPCのID。" +
             "捕獲できるNPCが1体も居らず、チップも緑化ポイントも増やせない詰みを防ぐための最低保証。" +
             "既存セーブには一切影響しない。")]
    [SerializeField]
    private List<string> _guaranteedInitialNpcIds = new List<string> { "npcid_rabbit", "npcid_snagon" };

    [Header("色バリエーション設定")]
    [Tooltip("スポーン時にNPCの色へランダムバリエーションをつけるか")]
    [SerializeField] private bool _enableColorVariation = true;
    [Tooltip("色相シフトの最大量（±0〜0.5）")]
    [SerializeField, Range(0f, 0.5f)] private float _hueVariation = 0.22f;
    [Tooltip("彩度スケールのランダム幅（±）")]
    [SerializeField, Range(0f, 0.5f)] private float _saturationVariation = 0.15f;
    [Tooltip("明度スケールのランダム幅（±）")]
    [SerializeField, Range(0f, 0.5f)] private float _valueVariation = 0.08f;

    // NpcId → 生成済みインスタンス（1回のスポーンで複数体出現し得るためリストで保持）
    private Dictionary<string, List<GameObject>> _spawnedNpcs = new Dictionary<string, List<GameObject>>();
    private Dictionary<string, CancellationTokenSource> _respawnWaitCts = new Dictionary<string, CancellationTokenSource>();

    /// <summary>プレイ中の新規スポーン時に発火するイベント（NpcDataSO, スポーン体数）。初回評価と建築による再配置では発火しない</summary>
    public event System.Action<NpcDataSO, int> OnNpcSpawnedDuringPlay;

    /// <summary>マルチプレイ同期用: NPC個体のスポーン直後に発火する。</summary>
    public event System.Action<NpcDataSO, GameObject, NpcColorVariation> OnNpcInstanceSpawned;

    // 初回評価（シーンロード時の復元スポーン）が完了したかどうか。完了前はスポーン通知を抑制する
    private bool _initialEvaluationCompleted = false;

    // 初期出現保証のIDを解決できるか検査済みかどうか（警告は起動後1回だけ出す）
    private bool _guaranteedIdsValidated = false;

    // エディター表示用キャッシュ（OnGUI で安全にアクセス可能）
    private Dictionary<string, bool> _conditionMetCache = new Dictionary<string, bool>();
    private bool _cacheValid = false;

    // 進行フラグ（将来拡張用）
    private Dictionary<string, bool> _boolFlags = new Dictionary<string, bool>();
    private Dictionary<string, int> _intFlags = new Dictionary<string, int>();

    private static NpcSpawnManager _instance;

    /// <summary>
    /// シングルトンインスタンス。
    /// Enter Play Mode Options（Domain Reload無効）環境で static が失われても
    /// 自己修復できるよう、null の場合はシーンから再取得する（GameManager&lt;T&gt; と同じ方式）。
    /// </summary>
    public static NpcSpawnManager Instance
    {
        get
        {
            if (_instance == null)
                _instance = FindAnyObjectByType<NpcSpawnManager>();
            return _instance;
        }
    }

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
    }

    private void Start()
    {
        InitializeAndEvaluateAsync(this.GetCancellationTokenOnDestroy()).Forget();
    }

    /// <summary>
    /// 惑星の準備完了を待ってから半径を読み、スポーン評価を開始する。
    /// 手続き地形の惑星では PlanetCtrl.Start が非同期に地形を適用し、その中で
    /// SphereCollider の半径が 30 → 50 へ変わる。Start() で同期的に読むと古い 30 を掴み、
    /// スポーン用のレイの始点が地表（50〜56m）の内側になって一体もスポーンしなくなる。
    /// </summary>
    private async UniTaskVoid InitializeAndEvaluateAsync(CancellationToken cancellationToken)
    {
        if (_planetTransform != null && _planetTransform.TryGetComponent<PlanetCtrl>(out var planetCtrl))
        {
            _planetCtrl = planetCtrl;

            // 地形の適用とメッシュキャッシュ構築の完了を待つ
            if (planetCtrl.TryGetComponent<SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetTerrainApplier>(
                    out var terrainApplier))
            {
                await UniTask.WaitUntil(
                    () => planetCtrl.IsReady && terrainApplier.IsApplied,
                    cancellationToken: cancellationToken);
            }
            else
            {
                await UniTask.WaitUntil(() => planetCtrl.IsReady, cancellationToken: cancellationToken);
            }

            _planetRadius = planetCtrl.PlanetRadius;
        }
        else
        {
            Debug.LogWarning("[NpcSpawnManager] PlanetCtrl が _planetTransform に見つかりません。惑星半径は 0 になります。");
        }

        EvaluateAllNpcs(this.GetCancellationTokenOnDestroy()).Forget();
    }

    // EvaluateAllNpcs の多重実行防止（出現数が多い場合、フレーム分散中に再入すると二重スポーンし得るため）
    private bool _isEvaluating = false;
    private bool _reevaluateRequested = false;

    // 惑星間移動で本星を離れている間はスポーン評価を停止する
    private bool _isSuspended = false;

    /// <summary>
    /// 全NPCの出現条件を評価して、出現・消滅を制御する
    /// 建築配置・撤去時にも呼び出す
    /// </summary>
    public async UniTaskVoid EvaluateAllNpcs(CancellationToken token = default)
    {
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return;
        // 惑星停止中（他惑星へ移動中）はスポーン評価を行わない
        if (_isSuspended) return;

        if (_isEvaluating)
        {
            // 実行中に再度呼ばれた場合は、完了後にもう一度評価し直す
            _reevaluateRequested = true;
            return;
        }

        _isEvaluating = true;
        try
        {
            do
            {
                _reevaluateRequested = false;
                await EvaluateAllNpcsOnceAsync(token);
            } while (_reevaluateRequested);
        }
        finally
        {
            _isEvaluating = false;
            // 初回評価が完了して以降のスポーンのみ通知対象にする
            _initialEvaluationCompleted = true;
        }
    }

    private async UniTask EvaluateAllNpcsOnceAsync(CancellationToken token)
    {
        var saveManager = Object.FindAnyObjectByType<SaveManager>();
        if (saveManager == null) return;

        // セーブロード完了（NPCレジストリ復元済み）まで待機する。
        // PlanetCtrl.IsReady はレジストリロードより先に立つため、これを待たないと
        // 空レジストリでの評価が走り、保存済みの体数・色が復元されない（起動時レース）。
        await UniTask.WaitUntil(() => saveManager.IsLoadCompleted, cancellationToken: token);

        // ⚠️ 総量ではなく「自分で建てた分」で判定する。
        // 総量にはシーン初期配置分（基準値）が含まれており、それで判定すると
        // 開始直後に全 NPC が出現してしまい、惑星の緑化に応じて訪問者が増える設計が崩れる。
        int currentPoints = await saveManager.CalculateSelfBuiltGreenPoints(token);

        // 詰み防止の初期出現保証は「新規セーブを開始した起動」でしか働かせない。
        // 既存セーブでは常に false になるため、これまでの出現条件はそのまま維持される。
        bool isNewSaveSession = saveManager.IsNewSaveSession;

        ValidateGuaranteedInitialNpcIds();

        // キャッシュを更新
        _conditionMetCache.Clear();

        foreach (NpcDataSO npcData in _npcDataList)
        {
            if (npcData == null || npcData.Condition == null) continue;

            NpcRuntimeData runtimeData = NpcDataRegistry.Instance != null
                ? NpcDataRegistry.Instance.GetOrCreate(npcData.NpcId)
                : null;
            bool conditionMet = npcData.Condition.IsMet(currentPoints, _boolFlags, _intFlags);
            bool hasSavedLiveInstances = runtimeData != null
                && runtimeData.LiveInstanceColors != null
                && runtimeData.LiveInstanceColors.Count > 0;
            bool hasAppeared = runtimeData != null && runtimeData.HasAppeared;

            // 保証枠で出すのは「新規セーブ・未出現・条件未達」の場合だけ。
            // 一度出れば HasAppeared が立ち、以後は緑化ポイントが条件に届かなくても出続ける
            // （＝この保証は恒久的に効く。詰み防止の目的そのもの）。
            bool guaranteeInitialSpawn = (isNewSaveSession || saveManager.TutorialProgress?.InitialNpcsGuaranteed == true)
                && !conditionMet
                && !hasAppeared
                && !hasSavedLiveInstances
                && IsGuaranteedInitialNpc(npcData.NpcId);

            bool shouldExist = conditionMet
                || hasAppeared
                || hasSavedLiveInstances
                || guaranteeInitialSpawn;
            bool isSpawned = HasLiveInstance(npcData.NpcId);

            // キャッシュに保存
            _conditionMetCache[npcData.NpcId] = conditionMet;

            if (shouldExist && !isSpawned)
            {
                // 再スポーンクールダウン判定
                if (CanRespawn(npcData.NpcId))
                {
                    CancelRespawnWait(npcData.NpcId);
                    // 保証枠での出現は「詰みを防ぐ最低限」なので1体に固定する。
                    // ⚠️ この固定が効くのは保証枠で出す初回スポーンだけで、そこで HasAppeared が
                    //    立つため、捕獲＋クールダウン明けの復活は通常どおり 1〜3 体に戻る。
                    //    ここを isNewSaveSession から切り離して「保証枠かつ条件未達なら常に1体」に
                    //    すると、過去に捕獲済みで建築物を撤去して閾値を割った“既存セーブ”の
                    //    復活体数まで 1 体に変わる（既存セーブを動かさない、という前提が崩れる）。
                    //    両立には「保証枠で出した個体か」をセーブへ持たせる必要があるため、
                    //    ここでは既存セーブを一切動かさない側を選んでいる。
                    int spawnedCount = SpawnNpcGroup(npcData, guaranteeInitialSpawn);

                    // 初回評価（シーンロード時の復元）以外の新規スポーンを画面内へ通知する
                    if (spawnedCount > 0 && _initialEvaluationCompleted)
                        OnNpcSpawnedDuringPlay?.Invoke(npcData, spawnedCount);

                    // スポーン位置探索（Physics判定＋出現済みNPCとの重複チェック）は1体あたり最大30回の
                    // リトライを伴うため、出現対象が多数（〜50体規模）になった際に同一フレームへ集中すると
                    // フレームスパイクの原因になる。1体ごとにフレームを跨がせて負荷を分散する。
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
                else
                {
                    ScheduleRespawnWhenCooldownEnds(npcData);
                }
            }
            else if (shouldExist && isSpawned)
            {
                CancelRespawnWait(npcData.NpcId);
            }
            else if (!shouldExist)
            {
                CancelRespawnWait(npcData.NpcId);
            }
        }

        _cacheValid = true;
    }

    /// <summary>
    /// 指定のBoolフラグを設定して再評価する（将来拡張用）
    /// </summary>
    public void SetBoolFlag(string key, bool value)
    {
        _boolFlags[key] = value;
        EvaluateAllNpcs(this.GetCancellationTokenOnDestroy()).Forget();
    }

    /// <summary>
    /// 指定のIntフラグを設定して再評価する（将来拡張用）
    /// </summary>
    public void SetIntFlag(string key, int value)
    {
        _intFlags[key] = value;
        EvaluateAllNpcs(this.GetCancellationTokenOnDestroy()).Forget();
    }

    /// <summary>
    /// 惑星間移動で本星を離れる際に呼ぶ。生成済みNPCを全て破棄し、以降のスポーン評価を停止する。
    /// NPCは惑星ルートの子ではなくシーン直下に生成されるため、惑星ルートの SetActive(false) では止められない。
    /// </summary>
    public void SuspendSpawning()
    {
        if (_isSuspended) return;
        _isSuspended = true;

        CancelAllRespawnWaits();

        // 生成済みの全NPCを破棄する（DespawnNpc は捕獲演出中の個体を除外して Destroy する）
        var ids = new List<string>(_spawnedNpcs.Keys);
        foreach (string id in ids)
            DespawnNpc(id);
        _spawnedNpcs.Clear();

        Debug.Log("[NpcSpawnManager] スポーンを停止し、生成済みNPCを破棄しました");
    }

    /// <summary>
    /// 惑星間移動で本星へ帰還した際に呼ぶ。スポーン評価を再開して条件を満たすNPCを再配置する。
    /// 再配置は復元スポーン扱いとし、スポーン通知（SE・画面内通知）は発火させない。
    /// </summary>
    public void ResumeSpawning()
    {
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return;
        if (!_isSuspended) return;
        _isSuspended = false;

        // 復帰時の再スポーンを「初回評価（復元）」と同じ扱いにして OnNpcSpawnedDuringPlay を抑制する。
        // EvaluateAllNpcs の finally で再び true に戻る。
        _initialEvaluationCompleted = false;
        EvaluateAllNpcs(this.GetCancellationTokenOnDestroy()).Forget();
    }

    /// <summary>
    /// 現在ワールド上に生存している各NPCの色バリエーションを NpcRuntimeData へ書き出す。
    /// セーブ直前に SaveManager から呼ばれ、次回起動時の「体数＋色」復元スナップショットになる。
    /// 惑星停止中（他惑星へ移動中）は本星の生存情報が失われているため書き出さない
    /// （移動前に保存済みの値をそのまま維持し、帰還・再起動時に復元する）。
    /// </summary>
    public void WriteLiveInstancesToRuntimeData()
    {
        if (_isSuspended) return;
        if (NpcDataRegistry.Instance == null) return;

        foreach (NpcDataSO npcData in _npcDataList)
        {
            if (npcData == null || string.IsNullOrEmpty(npcData.NpcId)) continue;

            NpcRuntimeData runtimeData = NpcDataRegistry.Instance.GetOrCreate(npcData.NpcId);
            runtimeData.LiveInstanceColors ??= new List<NpcColorVariation>();
            runtimeData.LiveInstanceColors.Clear();

            List<GameObject> instances = GetInstanceList(npcData.NpcId);
            for (int i = 0; i < instances.Count; i++)
            {
                GameObject instance = instances[i];
                if (instance == null) continue;

                NpcColorVariation color = instance.TryGetComponent<NpcColorVariationTag>(out var colorTag)
                    ? colorTag.Value
                    : NpcColorVariation.Identity;
                runtimeData.LiveInstanceColors.Add(color);
            }
        }
    }

    /// <summary>
    /// 指定NPCの生成済みインスタンスリストを取得する（破棄済みの要素は除去して返す）
    /// </summary>
    private List<GameObject> GetInstanceList(string npcId)
    {
        if (!_spawnedNpcs.TryGetValue(npcId, out var list))
        {
            list = new List<GameObject>();
            _spawnedNpcs[npcId] = list;
        }
        list.RemoveAll(item => item == null);
        return list;
    }

    /// <summary>
    /// 指定NPCの生存インスタンスが1体以上存在するか
    /// </summary>
    private bool HasLiveInstance(string npcId)
    {
        return GetInstanceList(npcId).Count > 0;
    }

    /// <summary>
    /// 指定NPCを取得する（会話開始時などに使用。複数体存在する場合は先頭の個体を返す）
    /// </summary>
    public GameObject GetSpawnedNpc(string npcId)
    {
        var list = GetInstanceList(npcId);
        return list.Count > 0 ? list[0] : null;
    }

    /// <summary>マルチプレイ同期用: 生存中の全NPC個体を列挙する。</summary>
    public void CollectLiveInstances(List<(NpcDataSO data, GameObject instance, NpcColorVariation color)> results)
    {
        foreach (NpcDataSO npcData in _npcDataList)
        {
            if (npcData == null || string.IsNullOrEmpty(npcData.NpcId)) continue;

            foreach (GameObject instance in GetInstanceList(npcData.NpcId))
            {
                if (instance == null) continue;
                NpcColorVariation color = instance.TryGetComponent<NpcColorVariationTag>(out var tag)
                    ? tag.Value
                    : NpcColorVariation.Identity;
                results.Add((npcData, instance, color));
            }
        }
    }

    /// <summary>
    /// 現在スポーン済みのNPCデータを取得する
    /// </summary>
    public NpcDataSO GetNpcData(string npcId)
    {
        return _npcDataList.Find(d => d != null && d.NpcId == npcId);
    }

    // ===============================================
    // ★ エディターデバッグ用公開API
    // ===============================================

    /// <summary>
    /// 登録されている全NPCデータリストを取得
    /// </summary>
    public List<NpcDataSO> GetAllNpcDataList()
    {
        return _npcDataList;
    }

    public bool RegisterNpcData(NpcDataSO npcData)
    {
        if (npcData == null || string.IsNullOrWhiteSpace(npcData.NpcId)) return false;

        _npcDataList ??= new List<NpcDataSO>();
        int index = _npcDataList.FindIndex(data => data != null && data.NpcId == npcData.NpcId);
        if (index < 0)
        {
            _npcDataList.Add(npcData);
            return true;
        }

        if (_npcDataList[index] == npcData) return false;

        _npcDataList[index] = npcData;
        return true;
    }

    /// <summary>
    /// 指定NPCが現在スポーン済み（1体以上生存）かどうかを取得
    /// </summary>
    public bool IsNpcSpawned(string npcId)
    {
        return HasLiveInstance(npcId);
    }

    /// <summary>
    /// 指定NPCのリスポーンクールダウン残り秒数を取得（マイナス = クールダウンなし）
    /// </summary>
    public float GetRespawnCooldownRemaining(string npcId)
    {
        var registry = NpcDataRegistry.Instance;
        if (registry == null) return -1f;

        var runtimeData = registry.GetOrCreate(npcId);
        if (runtimeData.CaptureTimestampUtc < 0) return -1f; // 未捕獲

        long nowUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long elapsedSeconds = nowUtc - runtimeData.CaptureTimestampUtc;
        float remaining = _respawnCooldownSeconds - elapsedSeconds;

        return remaining > 0f ? remaining : 0f;
    }

    /// <summary>
    /// 指定NPCの出現条件が満たされているかを取得（キャッシュベース、OnGUI セーフ）
    /// </summary>
    public bool IsConditionMet(string npcId)
    {
        if (!_cacheValid)
        {
            // キャッシュが無効な場合は false を返す（エディターで初回表示時など）
            return false;
        }

        if (_conditionMetCache.TryGetValue(npcId, out bool result))
        {
            return result;
        }

        return false;
    }

    /// <summary>
    /// デバッグ用: 条件キャッシュを非同期で更新する（エディターから手動呼び出し用）
    /// </summary>
    public async UniTask RefreshConditionCacheAsync()
    {
        var saveManager = Object.FindAnyObjectByType<SaveManager>();
        if (saveManager == null)
        {
            _cacheValid = false;
            return;
        }

        // 判定基準は上と揃える（自分で建てた分）。
        int currentPoints = await saveManager.CalculateSelfBuiltGreenPoints(default);
        _conditionMetCache.Clear();

        foreach (NpcDataSO npcData in _npcDataList)
        {
            if (npcData == null || npcData.Condition == null) continue;
            bool conditionMet = npcData.Condition.IsMet(currentPoints, _boolFlags, _intFlags);
            _conditionMetCache[npcData.NpcId] = conditionMet;
        }

        _cacheValid = true;
    }

    /// <summary>
    /// デバッグ用: 指定NPCを強制的にスポーンさせる（条件無視）
    /// </summary>
    public void DebugForceSpawn(string npcId)
    {
        NpcDataSO npcData = GetNpcData(npcId);
        if (npcData == null)
        {
            Debug.LogWarning($"[NpcSpawnManager] NPC data not found: {npcId}");
            return;
        }

        if (IsNpcSpawned(npcId))
        {
            Debug.LogWarning($"[NpcSpawnManager] NPC already spawned: {npcId}");
            return;
        }

        int spawnedCount = SpawnNpcGroup(npcData);
        if (spawnedCount > 0 && _initialEvaluationCompleted)
            OnNpcSpawnedDuringPlay?.Invoke(npcData, spawnedCount);
        Debug.Log($"[NpcSpawnManager] Debug force spawn: {npcId} x{spawnedCount}");
    }

    /// <summary>
    /// デバッグ用: 指定NPCを強制的にデスポーンさせる
    /// </summary>
    public void DebugForceDespawn(string npcId)
    {
        if (!IsNpcSpawned(npcId))
        {
            Debug.LogWarning($"[NpcSpawnManager] NPC not spawned: {npcId}");
            return;
        }

        DespawnNpc(npcId);
        Debug.Log($"[NpcSpawnManager] Debug force despawn: {npcId}");
    }

    /// <summary>
    /// デバッグ用: 指定NPCの捕獲タイムスタンプをリセット（即座にリスポーン可能に）
    /// </summary>
    public void DebugResetCaptureTimestamp(string npcId)
    {
        var registry = NpcDataRegistry.Instance;
        if (registry == null)
        {
            Debug.LogWarning("[NpcSpawnManager] NpcDataRegistry not found.");
            return;
        }

        var runtimeData = registry.GetOrCreate(npcId);
        runtimeData.CaptureTimestampUtc = -1; // 未捕獲状態にリセット
        Debug.Log($"[NpcSpawnManager] Debug reset capture timestamp: {npcId}");
    }

#if UNITY_EDITOR || SPACECASINO_DEBUG
    /// <summary>
    /// デバッグツール用: 全NPCのリスポーンクールダウンを即時終了させる。
    /// CaptureTimestampUtc をクールダウン秒数分だけ過去へ巻き戻し、スポーン評価を再実行する。
    /// </summary>
    public void DebugSkipRespawnCooldowns()
    {
        var registry = NpcDataRegistry.Instance;
        if (registry == null) return;

        long rewoundUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)_respawnCooldownSeconds - 1;

        // registry が保持する全 NpcRuntimeData の CaptureTimestampUtc（>= 0 のもの）を rewoundUtc へ巻き戻す。
        // NpcDataRegistry に全件列挙APIがないため、_npcDataList の NpcId から GetOrCreate で辿る。
        foreach (NpcDataSO npcData in _npcDataList)
        {
            if (npcData == null || string.IsNullOrEmpty(npcData.NpcId)) continue;
            var runtimeData = registry.GetOrCreate(npcData.NpcId);
            if (runtimeData != null && runtimeData.CaptureTimestampUtc >= 0)
                runtimeData.CaptureTimestampUtc = rewoundUtc;
        }

        // 既存のスポーン条件評価を再実行してリスポーンさせる（評価ロジックは複製しない）
        EvaluateAllNpcs(this.GetCancellationTokenOnDestroy()).Forget();

        Debug.Log("[DebugTools] NPCリスポーンクールダウンをスキップしました");
    }
#endif

    public void RespawnNpcsOverlappingBuildObject(GameObject buildObject)
    {
        if (buildObject == null) return;

        // 建築物と重なった「個体」だけを再配置する（同種の他個体は動かさない）
        var respawnTargets = new List<(NpcDataSO npcData, GameObject instance)>();
        foreach (var kvp in _spawnedNpcs)
        {
            NpcDataSO npcData = GetNpcData(kvp.Key);
            if (npcData == null) continue;

            foreach (GameObject instance in kvp.Value)
            {
                if (instance == null) continue;
                if (IsNpcOverlappingBuildObject(instance, buildObject))
                    respawnTargets.Add((npcData, instance));
            }
        }

        for (int i = 0; i < respawnTargets.Count; i++)
        {
            RespawnInstanceImmediately(respawnTargets[i].npcData, respawnTargets[i].instance);
        }
    }

    /// <summary>
    /// 指定NPCが再スポーン可能かどうかを判定する（オフライン時間を考慮）
    /// </summary>
    private bool CanRespawn(string npcId)
    {
        var registry = NpcDataRegistry.Instance;
        if (registry == null) return true;

        var runtimeData = registry.GetOrCreate(npcId);
        if (runtimeData.CaptureTimestampUtc < 0) return true; // 未捕獲

        long nowUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long elapsedSeconds = nowUtc - runtimeData.CaptureTimestampUtc;

        return elapsedSeconds >= (long)_respawnCooldownSeconds;
    }

    private void ScheduleRespawnWhenCooldownEnds(NpcDataSO npcData)
    {
        if (npcData == null || string.IsNullOrEmpty(npcData.NpcId)) return;
        if (_respawnWaitCts.ContainsKey(npcData.NpcId)) return;

        float remainingSeconds = GetRespawnCooldownRemaining(npcData.NpcId);
        if (remainingSeconds <= 0f)
        {
            EvaluateAllNpcs(this.GetCancellationTokenOnDestroy()).Forget();
            return;
        }

        var waitCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        _respawnWaitCts[npcData.NpcId] = waitCts;
        WaitRespawnCooldownThenEvaluate(npcData.NpcId, remainingSeconds, waitCts).Forget();
    }

    private async UniTaskVoid WaitRespawnCooldownThenEvaluate(string npcId, float remainingSeconds, CancellationTokenSource waitCts)
    {
        try
        {
            await UniTask.Delay(
                System.TimeSpan.FromSeconds(Mathf.Max(0.1f, remainingSeconds)),
                cancellationToken: waitCts.Token);
        }
        catch (System.OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (_respawnWaitCts.TryGetValue(npcId, out var currentCts) && currentCts == waitCts)
            {
                _respawnWaitCts.Remove(npcId);
            }

            waitCts.Dispose();
        }

        EvaluateAllNpcs(this.GetCancellationTokenOnDestroy()).Forget();
    }

    private void CancelRespawnWait(string npcId)
    {
        if (string.IsNullOrEmpty(npcId)) return;
        if (!_respawnWaitCts.TryGetValue(npcId, out var waitCts)) return;

        _respawnWaitCts.Remove(npcId);
        waitCts.Cancel();
    }

    private void CancelAllRespawnWaits()
    {
        var waitList = new List<CancellationTokenSource>(_respawnWaitCts.Values);
        _respawnWaitCts.Clear();

        foreach (var waitCts in waitList)
        {
            waitCts.Cancel();
        }
    }

    /// <summary>
    /// 保証枠のIDが _npcDataList のどのNPCとも一致しない場合に警告する（起動後1回だけ）。
    /// IDは文字列で持っているため、NpcDataSO 側の改名やタイプミスがあると
    /// 「新規セーブでNPCが出ない」＝この機能で直したかった症状そのものに戻り、
    /// しかも無言なので現地で切り分けられなくなる。
    /// </summary>
    private void ValidateGuaranteedInitialNpcIds()
    {
        if (_guaranteedIdsValidated) return;
        _guaranteedIdsValidated = true;

        if (_guaranteedInitialNpcIds == null) return;

        for (int i = 0; i < _guaranteedInitialNpcIds.Count; i++)
        {
            string npcId = _guaranteedInitialNpcIds[i];
            if (string.IsNullOrEmpty(npcId)) continue;
            if (_npcDataList.Exists(data => data != null && data.NpcId == npcId)) continue;

            Debug.LogWarning(
                $"[NpcSpawnManager] 初期出現保証のID '{npcId}' に一致するNPCデータがありません。" +
                "詰み防止の保証がこのIDでは効きません");
        }
    }

    /// <summary>
    /// 指定NPCが「新規セーブ時に必ず1体出現させる」保証枠かどうか
    /// </summary>
    private bool IsGuaranteedInitialNpc(string npcId)
    {
        if (_guaranteedInitialNpcIds == null || string.IsNullOrEmpty(npcId)) return false;

        for (int i = 0; i < _guaranteedInitialNpcIds.Count; i++)
        {
            if (_guaranteedInitialNpcIds[i] == npcId) return true;
        }

        return false;
    }

    /// <summary>
    /// 指定NPCをスポーンする。
    /// 保存済みの生存個体リストがあれば「体数＋色」を復元し、無ければ設定範囲（既定 1〜3体）の
    /// ランダム数で新規スポーンする。
    /// </summary>
    /// <param name="forceSingleInstance">
    /// true のときはランダム体数を使わず1体だけ出す（詰み防止の保証枠で使う）。
    /// ⚠️ 保存済みの生存個体リストがある場合は復元が優先され、この指定は効かない
    ///    （保存された体数をそのまま再現するのが復元の役目なので、これは意図した動作）。
    /// </param>
    /// <returns>実際にスポーンできた体数</returns>
    private int SpawnNpcGroup(NpcDataSO npcData, bool forceSingleInstance = false)
    {
        // 復元スポーン: 保存された生存個体リストがあれば、その体数・色で再現する
        NpcRuntimeData runtimeData = NpcDataRegistry.Instance != null
            ? NpcDataRegistry.Instance.GetOrCreate(npcData.NpcId)
            : null;
        List<NpcColorVariation> savedColors = runtimeData?.LiveInstanceColors;

        if (savedColors != null && savedColors.Count > 0)
        {
            int restoredCount = 0;
            for (int i = 0; i < savedColors.Count; i++)
            {
                if (SpawnNpcInstance(npcData, savedColors[i]))
                    restoredCount++;
            }
            return restoredCount;
        }

        // 新規スポーン: ランダム体数で出現させ、各個体にランダム色を割り当てる
        int requestCount = forceSingleInstance
            ? 1
            : Random.Range(_minSpawnCount, Mathf.Max(_minSpawnCount, _maxSpawnCount) + 1);
        int spawnedCount = 0;
        for (int i = 0; i < requestCount; i++)
        {
            if (SpawnNpcInstance(npcData))
                spawnedCount++;
        }
        return spawnedCount;
    }

    /// <summary>
    /// NPCを1体スポーンする
    /// </summary>
    /// <param name="presetColor">復元時に再適用する色。null の場合はランダム生成する。</param>
    /// <returns>スポーンに成功したか</returns>
    bool _activityReadyRetryPending;

    async UniTaskVoid RetryInitialActivitySpawnAsync(SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetActivityArea area)
    {
        _activityReadyRetryPending = true;
        try
        {
            await UniTask.WaitUntil(() => area == null || area.IsReady, cancellationToken: this.GetCancellationTokenOnDestroy());
            if (area != null) EvaluateAllNpcs(this.GetCancellationTokenOnDestroy()).Forget();
        }
        finally { _activityReadyRetryPending = false; }
    }

    private bool SpawnNpcInstance(NpcDataSO npcData, NpcColorVariation presetColor = null)
    {
        if (npcData.NpcPrefab == null)
        {
            Debug.LogWarning($"[NpcSpawnManager] NpcPrefab is null for {npcData.NpcId}");
            return false;
        }

        var activityArea = SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetActivityArea.ForPlanet(_planetCtrl);
        bool constrainInitial = activityArea != null && IsGuaranteedInitialNpc(npcData.NpcId)
            && (NpcDataRegistry.Instance?.GetOrCreate(npcData.NpcId).CaptureCount ?? 0) == 0;
        if (constrainInitial && !activityArea.IsReady)
        {
            // 初期保証枠だけを待ち直す。他のNPCの復元は止めない。
            if (!_activityReadyRetryPending) RetryInitialActivitySpawnAsync(activityArea).Forget();
            return false;
        }
        if (constrainInitial)
            foreach (var existing in GetInstanceList(npcData.NpcId))
                if (existing != null && existing.TryGetComponent<SphericalMovement>(out var movement)
                    && movement.HasInitialActivityConstraint) { constrainInitial = false; break; }
        Vector3 spawnPosition = FindSpawnPosition(constrainInitial ? activityArea.Bounds : null);
        if (spawnPosition == Vector3.zero)
        {
            Debug.LogWarning($"[NpcSpawnManager] Could not find valid spawn position for {npcData.NpcId}");
            return false;
        }

        GameObject instance = Instantiate(npcData.NpcPrefab, spawnPosition, GetSurfaceRotation(spawnPosition));
        // ホーム惑星は実太陽から切り離してカメラ追従の仮想太陽で照らしている。
        // NPC は惑星の子にならないので、ここでレンダリングレイヤーを合わせないと NPC だけ真っ暗になる。
        SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetUniformLight.ApplyRenderingLayer(instance);
        GetInstanceList(npcData.NpcId).Add(instance);
        NpcDataRegistry.Instance?.RegisterAppearance(npcData.NpcId);

        // NPCBrain を取得・初期化（プレハブにアタッチ済みであること）
        if (_planetCtrl == null)
        {
            Debug.LogWarning($"[NpcSpawnManager] PlanetCtrl が未設定のため NPCBrain を初期化できません: {npcData.NpcId}");
        }
        else if (instance.TryGetComponent<NPCBrain>(out var brain))
        {
            brain.Initialize(npcData, _planetCtrl);
            if (constrainInitial) brain.Movement.SetInitialActivityArea(activityArea, npcData.NpcId);
        }
        else
        {
            Debug.LogWarning($"[NpcSpawnManager] NPCBrain が見つかりません: {npcData.NpcId}");
        }

        // 色バリエーションを決定して適用（復元時は保存値、新規時はランダム生成）
        NpcColorVariation colorVariation = presetColor ?? GenerateColorVariation();
        ApplyColorVariation(instance, colorVariation);

        // セーブ時に生存個体の色を収集できるよう、個体へ色を保持させる
        NpcColorVariationTag colorTag = instance.AddComponent<NpcColorVariationTag>();
        colorTag.Value = colorVariation;

        OnNpcInstanceSpawned?.Invoke(npcData, instance, colorVariation);

        if (SaveManager.Instance?.TutorialProgress?.InitialNpcsGuaranteed == true)
        {
            WriteLiveInstancesToRuntimeData();
            SaveManager.Instance.MarkDirty();
        }

        Debug.Log($"[NpcSpawnManager] Spawned NPC: {npcData.NpcId} at {spawnPosition}");
        return true;
    }

    /// <summary>
    /// 色バリエーションを生成する。無効時は見た目に影響しない恒等値を返す
    /// （体数カウントのため、無効時でも個体は必ず色データを持つ）。
    /// </summary>
    private NpcColorVariation GenerateColorVariation()
    {
        if (!_enableColorVariation)
            return NpcColorVariation.Identity;

        float hueShift = Random.Range(-_hueVariation, _hueVariation);
        float saturationScale = 1f + Random.Range(-_saturationVariation, _saturationVariation);
        float valueScale = 1f + Random.Range(-_valueVariation, _valueVariation);
        return new NpcColorVariation(hueShift, saturationScale, valueScale);
    }

    /// <summary>
    /// 指定した色バリエーションを個体へ適用する。
    /// RendererGroupAlpha のカラー管理経由で MaterialPropertyBlock に反映するため、
    /// マテリアルの複製は発生せず、捕獲時のフェード演出とも共存できる。
    /// </summary>
    private void ApplyColorVariation(GameObject instance, NpcColorVariation colorVariation)
    {
        RendererGroupAlpha rendererGroup = instance.GetComponentInChildren<RendererGroupAlpha>();
        if (rendererGroup == null) return;

        rendererGroup.ApplyColorVariation(
            colorVariation.HueShift, colorVariation.SaturationScale, colorVariation.ValueScale);
    }

    /// <summary>
    /// NPCBrain から捕獲開始時に呼ばれる。
    /// 捕獲された個体以外の同種NPCを退去（フェードアウト→破棄）させ、
    /// 同一IDの多重捕獲による採掘個体値の再抽選を防ぐ。
    /// </summary>
    public void NotifyNpcCaptureStarted(string npcId, GameObject capturedInstance)
    {
        if (string.IsNullOrEmpty(npcId)) return;
        if (!_spawnedNpcs.TryGetValue(npcId, out var list)) return;

        for (int i = list.Count - 1; i >= 0; i--)
        {
            GameObject other = list[i];
            if (other == null)
            {
                list.RemoveAt(i);
                continue;
            }
            if (other == capturedInstance) continue;

            list.RemoveAt(i);
            FleeAndDestroy(other);
        }
    }

    /// <summary>
    /// 指定NPCインスタンスをフェードアウトさせてから破棄する
    /// </summary>
    private void FleeAndDestroy(GameObject npcObject)
    {
        RendererGroupAlpha rendererGroup = npcObject.GetComponentInChildren<RendererGroupAlpha>();
        if (rendererGroup == null)
        {
            Destroy(npcObject);
            return;
        }

        DOTween.To(() => rendererGroup.Alpha, alpha => rendererGroup.Alpha = alpha, 0f, Mathf.Max(0.05f, _fleeFadeDuration))
            .SetLink(npcObject)
            .OnComplete(() =>
            {
                if (npcObject != null) Destroy(npcObject);
            });
    }

    /// <summary>
    /// 指定NPCの全インスタンスを破棄する
    /// </summary>
    private void DespawnNpc(string npcId)
    {
        if (_spawnedNpcs.TryGetValue(npcId, out var list))
        {
            for (int i = 0; i < list.Count; i++)
            {
                GameObject obj = list[i];
                if (obj == null) continue;

                // 捕獲演出中は強制 Destroy しない（演出完了後に自己 Destroy される）
                if (obj.TryGetComponent<NPCBrain>(out var brain) && brain.IsBeingCaptured)
                    continue;

                Destroy(obj);
            }
            Debug.Log($"[NpcSpawnManager] Despawned NPC: {npcId}");
        }
        _spawnedNpcs.Remove(npcId);
    }

    /// <summary>
    /// 指定インスタンスのみを破棄し、同種NPCを1体だけ再配置する（スポーン通知は発火しない）。
    /// 再配置後も色バリエーションは維持する。
    /// </summary>
    private void RespawnInstanceImmediately(NpcDataSO npcData, GameObject instance)
    {
        if (npcData == null) return;

        // 建築物と重なった個体を再配置する際も色バリエーションは維持する
        NpcColorVariation preservedColor = null;
        if (instance != null && instance.TryGetComponent<NpcColorVariationTag>(out var colorTag))
            preservedColor = colorTag.Value;

        CancelRespawnWait(npcData.NpcId);
        DespawnInstance(npcData.NpcId, instance);
        SpawnNpcInstance(npcData, preservedColor);
    }

    /// <summary>
    /// 指定インスタンスを管理リストから外して破棄する
    /// </summary>
    private void DespawnInstance(string npcId, GameObject instance)
    {
        if (_spawnedNpcs.TryGetValue(npcId, out var list))
            list.Remove(instance);

        if (instance == null) return;

        // 捕獲演出中は強制 Destroy しない（演出完了後に自己 Destroy される）
        if (instance.TryGetComponent<NPCBrain>(out var brain) && brain.IsBeingCaptured)
            return;

        Destroy(instance);
    }

    private static bool IsNpcOverlappingBuildObject(GameObject npcObject, GameObject buildObject)
    {
        Collider[] npcColliders = npcObject.GetComponentsInChildren<Collider>(true);
        Collider[] buildColliders = buildObject.GetComponentsInChildren<Collider>(true);
        for (int npcIndex = 0; npcIndex < npcColliders.Length; npcIndex++)
        {
            Collider npcCollider = npcColliders[npcIndex];
            if (npcCollider == null || !npcCollider.enabled) continue;

            for (int buildIndex = 0; buildIndex < buildColliders.Length; buildIndex++)
            {
                Collider buildCollider = buildColliders[buildIndex];
                if (buildCollider == null || !buildCollider.enabled) continue;
                if (!npcCollider.bounds.Intersects(buildCollider.bounds)) continue;
                if (Physics.ComputePenetration(
                        npcCollider,
                        npcCollider.transform.position,
                        npcCollider.transform.rotation,
                        buildCollider,
                        buildCollider.transform.position,
                        buildCollider.transform.rotation,
                        out _,
                        out _))
                {
                    return true;
                }
            }
        }

        return Vector3.Distance(npcObject.transform.position, buildObject.transform.position) <= 0.25f;
    }

    /// <summary>
    /// 建築オブジェクトと重ならず、カメラの視界外である惑星表面上のランダム位置を探す
    /// </summary>
    private Vector3 FindSpawnPosition(SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetActivityBounds? activityBounds = null)
    {
        if (_planetTransform == null) return Vector3.zero;

        Vector3 planetCenter = _planetTransform.position;
        Camera mainCamera = Camera.main;

        // カメラがない場合は視界外判定をスキップ
        Plane[] frustumPlanes = null;
        if (mainCamera != null)
        {
            frustumPlanes = GeometryUtility.CalculateFrustumPlanes(mainCamera);
        }

        SphericalPathfinder pathfinder = _planetCtrl != null ? _planetCtrl.Pathfinder : null;
        bool useGraphSpawnPoint = pathfinder != null;

        for (int i = 0; i < (activityBounds.HasValue ? Mathf.Max(128, _maxSpawnRetryCount) : _maxSpawnRetryCount); i++)
        {
            Vector3 candidate;
            if (useGraphSpawnPoint && pathfinder.TryGetSpawnPoint(out candidate, activityBounds))
            {
                // 最大連結成分かつ許可された舗装面のノードを優先する
            }
            else
            {
                // グラフが未初期化、または候補がない場合は従来のレイキャストへフォールバックする
                useGraphSpawnPoint = false;
                Vector3 randomDir = Random.onUnitSphere;
                Vector3 rayOrigin = planetCenter + randomDir * (_planetRadius + 5f);
                Vector3 rayDir = (planetCenter - rayOrigin).normalized;

                if (!Physics.Raycast(
                        rayOrigin,
                        rayDir,
                        out RaycastHit hit,
                        _planetRadius + 10f,
                        _planetLayerMask))
                {
                    continue;
                }

                candidate = hit.point;
            }

            // カメラの視界外判定（視錐台の外 かつ カメラから一定距離以上）
            if (activityBounds.HasValue && !activityBounds.Value.Contains(candidate)) continue;
            if (frustumPlanes != null && mainCamera != null && (!activityBounds.HasValue || i < _maxSpawnRetryCount))
            {
                bool inFrustum = GeometryUtility.TestPlanesAABB(frustumPlanes, new Bounds(candidate, Vector3.one * _npcCollisionCheckRadius));
                if (inFrustum) continue;

                float distanceFromCamera = Vector3.Distance(mainCamera.transform.position, candidate);
                if (distanceFromCamera < _minDistanceFromCamera) continue;
            }

            // 建築オブジェクトとの重複チェック
            if (OverlapsBlockingBuildObject(candidate, _npcCollisionCheckRadius)) continue;

            // 既存のNPCとの重複チェック
            bool overlapNpc = false;
            foreach (var kvp in _spawnedNpcs)
            {
                List<GameObject> instances = kvp.Value;
                for (int n = 0; n < instances.Count; n++)
                {
                    if (instances[n] == null) continue;
                    if (Vector3.Distance(instances[n].transform.position, candidate) < _npcCollisionCheckRadius * 2f)
                    {
                        overlapNpc = true;
                        break;
                    }
                }
                if (overlapNpc) break;
            }
            if (overlapNpc) continue;

            // A*ノードグラフ上で通行可能かチェック
            if (pathfinder != null)
            {
                SphericalPathfinder.PathNode nearestNode = pathfinder.GetNearestNode(candidate);
                if (nearestNode != null && !nearestNode.Walkable)
                {
                    // 通行不可ノード上にはスポーンしない
                    continue;
                }
            }

            return candidate;
        }

        return Vector3.zero;
    }

    private bool OverlapsBlockingBuildObject(Vector3 position, float radius)
    {
        Collider[] overlaps = Physics.OverlapSphere(position, radius, _buildObjectLayerMask, QueryTriggerInteraction.Collide);
        for (int i = 0; i < overlaps.Length; i++)
        {
            Collider overlap = overlaps[i];
            if (overlap == null) continue;

            BuildObjectCtrl buildObjectCtrl = overlap.GetComponentInParent<BuildObjectCtrl>();
            if (buildObjectCtrl == null || !buildObjectCtrl.AllowsNpcPassThrough)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 惑星表面に垂直な回転を返す
    /// </summary>
    private Quaternion GetSurfaceRotation(Vector3 surfacePosition)
    {
        if (_planetTransform == null) return Quaternion.identity;
        Vector3 up = (surfacePosition - _planetTransform.position).normalized;
        return Quaternion.FromToRotation(Vector3.up, up);
    }

    private void OnDestroy()
    {
        CancelAllRespawnWaits();
        if (_instance == this)
        {
            _instance = null;
        }
    }
}
