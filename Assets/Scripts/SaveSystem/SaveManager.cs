using Cysharp.Threading.Tasks;
using SpaceCasino.NPC;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

[DisallowMultipleComponent]
public partial class SaveManager : GameManager<SaveManager>
{
    [SerializeField]
    private CharaSO _characterData;

    [SerializeField]
    private MiningSiteSO _miningSite;

    [SerializeField]
    private BuildObjectInventory _buildInventory;

    [SerializeField]
    private BuildObjectInventory _buildObjectDataBase;

    [SerializeField]
    private ClosedBetaConfigSO _closedBetaConfig;

    [SerializeField]
    private GreenPointConfigSO _greenPointConfig;

    [SerializeField, ReadOnly]
    private PlanetCtrl _planetCtrl;

    private GameConfig _config;
    private SaveData _currentSaveData;
    // セーブのたびに FindAnyObjectByType するとシーン全体の走査で約3msかかるためキャッシュする。
    // シーン遷移で破棄されたら Unity の null 比較で拾えるので、そのときだけ探し直す
    private ShopManager _shopManager;
    private bool _isDirty = false;
    private float _autoSaveTimer = 0f;
    private bool _hasWarnedMissingGreenPointConfig = false;
    private Dictionary<int, BuildObjectData> _buildDataLookup;
    private Dictionary<int, BuildObjectData> _buildDataBaseLookup;

    // カタログ（建築オブジェクトのマスタDB）から引けなくなったセーブ上の参照。
    // 復元はできないが、次のセーブで書き戻して「データとしては」残す。
    // カタログを一時的に外しただけ・順番を入れ替えただけのときに、プレイヤーの資産が
    // ロード1回で永久に消えるのを防ぐための控えである。
    //
    // ⚠️ 控えを作るのはロード時の1回だけ。セーブのたびに作り直すと、
    //    書き戻した分をもう一度控えて二重に増える。
    private readonly List<PlacedObjectSaveData> _unresolvedPlacedObjects = new List<PlacedObjectSaveData>();

    /// <summary>屋内（家の中）の配置物のうち、カタログから引けなかったもの。屋外と同じ理由で控える。</summary>
    private readonly List<PlacedObjectSaveData> _unresolvedIndoorPlacedObjects = new List<PlacedObjectSaveData>();

    // 復元できなかったインベントリ枠（枠の位置, 元の DataIndex）。
    // その枠が空のままなら書き戻し、別のアイテムが入ったら控えを捨てる（枠を明け渡す）。
    private readonly List<(int Slot, int DataIndex)> _unresolvedInventorySlots = new List<(int, int)>();

    // 直近のSaveConfigAsync呼び出し（Forgetされたものを含む）を追跡する。
    // シーン遷移やConfig再読込みの直前にWaitForPendingConfigSaveAsyncで待機し、
    // 保存中のConfigを読み直して設定が巻き戻るレースコンディションを防ぐ。
    private UniTask _pendingConfigSaveTask = UniTask.CompletedTask;

    // config.dat への書き込みを直列化するチェーン。
    // Apply・言語選択・音量即時保存・InitializeAsync・LoadAsync など複数の経路が
    // 同一ファイルへ File.WriteAllBytes を同時実行すると、Windowsでは片方が共有違反で失敗し
    // 適用したはずの設定が無言で失われる（＝「適用したのに保存されない」間欠不具合）。
    // 全書き込みをこのチェーンに連結して直列実行することで衝突を根絶する。
    private UniTask _configWriteChain = UniTask.CompletedTask;

    // スロットセーブ（slotN.dat）への非同期書き込みを直列化するチェーン。
    // 建築物の設置・移動・回収・破棄の即時セーブ、180秒オートセーブ、シーン遷移前のセーブが
    // 同じスロットへ同時に書くと、片方が共有違反で無言に失敗するか、置換フォールバックで
    // 2つのセーブが混ざったファイルが本体として残る。
    // config.dat の _configWriteChain と同じ形で連結して防ぐ。
    //
    // ⚠️ 同じファイルへ書く経路のうち、チェーンに載っていないものが3つある。
    //    ・OnApplicationQuit の同期セーブ（_isQuitting でチェーン側を降ろして回避）
    //    ・SaveGuestChipsImmediate（ゲスト滞在中のみ。SaveAsync はゲストでは走らないので排他）
    //    ・SaveGuestChipsAsync（同期版を呼ぶため書き込みがフレームをまたがない）
    //
    // ⚠️ チェーンの受け渡しに UniTask をそのまま持ち回してはいけない。
    //    Preserve() した UniTask を「次のリンク」と「呼び出し元」の2箇所から await すると、
    //    実測で中間のリンクの await が永久に返らないことがある（3連続セーブで再現）。
    //    シーン遷移前の await SaveImmediateAsync() がそこで固まると画面が進まなくなるため、
    //    完了通知は多重 await が保証されている UniTaskCompletionSource で行う。
    private UniTaskCompletionSource _slotWriteTail;

    // まだスナップショットを取っていない予約。連打された即時セーブはこれに相乗りする。
    // 実行が始まった時点で null に戻すので、「保存したはずの変更が入っていない」は起きない
    private UniTaskCompletionSource<bool> _pendingSlotSaveResult;

    // MarkDirty のたびに進む世代番号。セーブのスナップショット後に付いた変更を
    // 「保存済み」と誤判定しないために使う
    private int _dirtyVersion;

    // 終了処理に入ったか。以降のスロット保存は OnApplicationQuit の同期セーブに任せる
    private bool _isQuitting;

    // 「降り立って」から数えた、まだセーブへ書き戻していないプレイ時間（秒）。
    private float _playTimeAccumulator;

    // 前回 MarkDirty してから積み上がったプレイ時間（秒）。
    // これが PLAY_TIME_DIRTY_INTERVAL を超えたときだけダーティにするので、
    // 何も操作していないプレイでも 5 分に 1 回はプレイ時間が保存される。
    private float _playTimeSinceDirty;

    /// <summary>プレイ時間だけを理由にダーティにする間隔（秒）。オートセーブ間隔より長くすること。</summary>
    private const float PLAY_TIME_DIRTY_INTERVAL = 300f;

    void OnEnable()
    {
        BuildDataBaseLookup();
        BuildDataIndexLookup();
    }

    public void BuildDataIndexLookup()
    {
        _buildDataLookup = new Dictionary<int, BuildObjectData>();

        if (_buildInventory == null || _buildInventory.BuildObjList == null)
            return;

        foreach (BuildObjectData data in _buildInventory.BuildObjList)
        {
            if (data != null && !_buildDataLookup.ContainsKey(data.DataIndex))
            {
                _buildDataLookup.Add(data.DataIndex, data);
            }
        }
    }

    public void BuildDataBaseLookup()
    {
        _buildDataBaseLookup = new Dictionary<int, BuildObjectData>();

        if (_buildObjectDataBase == null || _buildObjectDataBase.BuildObjList == null)
            return;

        foreach (BuildObjectData data in _buildObjectDataBase.BuildObjList)
        {
            if (data != null && !_buildDataBaseLookup.ContainsKey(data.DataIndex))
            {
                _buildDataBaseLookup.Add(data.DataIndex, data);
            }
        }
    }

    /// <summary>
    /// プレイヤーの建築インベントリ。復元の呼び出し側がフォールバック検索に使う。
    /// </summary>
    public BuildObjectInventory BuildInventory => _buildInventory;

    /// <summary>
    /// DataIndexからビルドオブジェクトデータを取得する（マスタDBから）
    /// </summary>
    public BuildObjectData GetBuildDataByDataIndex(int dataIndex)
    {
        if (_buildDataBaseLookup != null && _buildDataBaseLookup.TryGetValue(dataIndex, out var data))
            return data;
        return null;
    }

    private void Update()
    {
        AccumulatePlayTime();

        // ⚠️ ロード中はタイマを回さないこと。_autoSaveTimer は LoadAsync の先頭では
        //    リセットされず（0 に戻すのはロード終盤の _isDirty = false と同じ並び）、
        //    ダーティのほうはロードの序盤で立つ。そのため 180 秒近くまで溜まった状態で
        //    ロードに入ると、復元途中の状態を非同期セーブが書き出してしまう
        //    （OnApplicationQuit の同期セーブと同じ破壊が起きる。詳細はあちらのコメント）。
        //    新規セーブの初回保存は LoadCoreAsync 内の await SaveAsync() 直接呼び出しで、
        //    ここを経由しないため影響を受けない。
        if (_isDirty && IsLoadCompleted)
        {
            _autoSaveTimer += Time.deltaTime;

            if (_autoSaveTimer >= SaveSystemConfig.AUTO_SAVE_INTERVAL)
            {
                SaveAsync().Forget();
                _autoSaveTimer = 0f;
            }
        }
    }

#if SPACECASINO_DEBUG
    internal bool IsEndingPreviewPlaying { get; private set; }
    int _lastEndingPreviewFrame = -1;

    internal void SetEndingPreviewPlaying(bool playing)
    {
        IsEndingPreviewPlaying = playing;
        _lastEndingPreviewFrame = Time.frameCount;
    }
#endif

    /// <summary>
    /// プレイ時間を積む。実際に <see cref="SaveData.PlayTimeSeconds"/> へ足すのは
    /// <see cref="WriteRuntimeStateToCurrentSaveData"/>（＝セーブの瞬間）。
    ///
    /// ⚠️ 毎フレーム MarkDirty してはいけない。ダーティが立ちっぱなしになると
    ///    180 秒ごとのオートセーブが「何も変わっていないプレイ」でも常に走る。
    ///    代わりに 5 分ぶん溜まったときだけ1回ダーティにする。
    /// </summary>
    void AccumulatePlayTime()
    {
        if (!IsPlaySessionActive || !IsLoadCompleted) return;
        if (IsTitleShowcaseSession) return;
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return;
#if SPACECASINO_DEBUG
        if (IsEndingPreviewPlaying || _lastEndingPreviewFrame == Time.frameCount) return;
#endif

        // ⚠️ 非スケール時間で数えること。カットシーンや一時停止で timeScale を触る経路があり、
        //    Time.deltaTime だと実際に遊んだ時間より短く出る。
        float delta = Time.unscaledDeltaTime;
        _playTimeAccumulator += delta;
        _playTimeSinceDirty += delta;

        if (_playTimeSinceDirty >= PLAY_TIME_DIRTY_INTERVAL)
        {
            _playTimeSinceDirty = 0f;
            MarkDirty();
        }
    }

    /// <summary>
    /// プレイ時間を数える区間かどうか。「惑星へ降り立つ」で true、タイトルへ戻ると false。
    /// タイトル画面で周回しているだけの時間をプレイ時間に含めないための旗。
    /// </summary>
    public bool IsPlaySessionActive { get; private set; }

    /// <summary>プレイ時間の計測区間を切り替える。降下演出の開始とタイトル復帰から呼ぶ。</summary>
    public void SetPlaySessionActive(bool active)
    {
        if (IsPlaySessionActive == active) return;
        IsPlaySessionActive = active;

        // 区間を抜けるときは、溜まっている端数を切り捨てずに次のセーブへ渡す
        // （_playTimeAccumulator は WriteRuntimeStateToCurrentSaveData が読むまで持ち越す）。
        if (!active) _playTimeSinceDirty = 0f;
    }

    public void MarkDirty()
    {
        // マルチプレイ: ゲスト滞在中は惑星にホストの配置物が展開されているため、ダーティ化させない
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return;
        _isDirty = true;
        _dirtyVersion++;
    }

    /// <summary>
    /// 初回起動（config.dat が存在せず新規作成された起動）かどうか。
    /// InitializeAsync 完了後に有効。初回言語デフォルト決定に使用する。
    /// </summary>
    public bool IsFirstConfigBoot { get; private set; }

    /// <summary>
    /// LoadAsync によるセーブロード（NPCレジストリ復元を含む）が完了したかどうか。
    /// NpcSpawnManager はこのフラグを待ってからスポーン評価を行う
    /// （PlanetCtrl.IsReady はレジストリロードより先に立つため、これを待たないと
    /// 空レジストリでの評価により保存済みの体数・色が復元されない）。
    ///
    /// ⚠️ 表示や演出の待ち合わせだけの旗ではない。<see cref="OnApplicationQuit"/> の同期セーブと
    ///    <see cref="Update"/> のオートセーブは、このフラグで「書いてよいか」を判定している。
    ///    true を立てる位置を前倒しすると、その保護が無言で消える。動かすときは両方を確認すること。
    /// </summary>
    public bool IsLoadCompleted { get; private set; }

    /// <summary>
    /// 現在のスロットへの書き込みを禁止しているか。
    /// セーブが読めなかったとき（破損・一時的なロック・変換不能）と、
    /// このビルドより新しいバージョンで作られていたときに立つ。
    ///
    /// ⚠️ <see cref="IsLoadCompleted"/> では代用できない。読めないセーブを掴んでもロードは
    ///    最後まで進む（中断すると地形生成の待ち合わせが返らず起動できなくなるため）ので、
    ///    <see cref="IsLoadCompleted"/> は true になる。書き込みを止めているのはこの旗だけである。
    /// </summary>
    public bool IsSlotWriteBlocked { get; private set; }

    /// <summary>
    /// タイトル背景を見せるためだけのセッションか（セーブが1つも無い初回起動）。
    ///
    /// この状態では固定シードの惑星を組み立てるだけで、**セーブスロットには一切書かない**。
    /// スロットを選んだ時点でシーンを再ロードし、そのスロットで通常のロードをやり直す。
    ///
    /// ⚠️ 「ディスクに一切書かない」ではない。<c>config.dat</c>（設定・起動バージョン・
    ///    初回起動時の既定言語）は従来どおり書く。あれはセーブデータではなく、
    ///    止めると初回起動の言語決定と起動バージョンの記録が失われる。
    ///
    /// ⚠️ 立っているあいだ全ての書き込み経路を止めること（<see cref="IsSlotWriteSuppressed"/>）。
    ///    止め忘れると、まだ何も選んでいないプレイヤーのスロット1へ
    ///    「見せるためだけに作った惑星」がオートセーブや終了時セーブで書き出される。
    /// </summary>
    public bool IsTitleShowcaseSession { get; private set; }

    /// <summary>
    /// タイトル背景用の固定シード。見栄えのする地形になる値を1つ選んで固定してある。
    /// ⚠️ ここを変えるとタイトルの初回起動時の絵が変わるだけで、セーブには影響しない。
    /// </summary>
    public const uint SHOWCASE_PLANET_SEED = 0x5AC1A07Bu;

    /// <summary>
    /// いま掴んでいるスロットがスロット選択画面で削除されたか。次のロードで降りる。
    ///
    /// ⚠️ これが無いと、タイトルで「起動時に読んだスロット」を消したプレイヤーが
    ///    そのまま終了したとき、OnApplicationQuit の同期セーブがメモリ上の内容を書き戻し、
    ///    消したはずのセーブが半端に復活する。
    /// ⚠️ 立っているあいだにそのスロットで遊び始めてはいけない。書き込みが全部止まっているので、
    ///    プレイヤーからは「遊べるのに一切保存されない」ように見える
    ///    （UIcanvasCtrl.NeedsReloadForSlot がここを見て必ず作り直す）。
    /// </summary>
    public bool IsCurrentSlotDeleted { get; private set; }

    /// <summary>
    /// 現在のスロットへの書き込みを止めるべきか。全ての書き込み経路はこれを見ること。
    ///
    /// ⚠️ <see cref="IsSlotWriteBlocked"/> だけを見てはいけない。あれは「読めなかった／新しすぎた」
    ///    専用で、タイトル用の見せかけセッションと、選択画面で今のスロットを消した場合を拾えない。
    /// </summary>
    private bool IsSlotWriteSuppressed =>
        IsSlotWriteBlocked || IsTitleShowcaseSession || IsCurrentSlotDeleted;

    /// <summary>
    /// 現在のスロットへサムネイル画像を書いてよいか。
    ///
    /// ⚠️ ゲスト滞在中は false。映っているのはホストの惑星なので、
    ///    自分のスロットの絵として保存すると一覧に他人の惑星が並ぶ。
    /// </summary>
    public bool CanWriteSlotThumbnail =>
        IsLoadCompleted && !IsSlotWriteSuppressed && !SpaceCasino.Network.MultiplayerSession.IsGuest;

    /// <summary>
    /// 今回のロードが「新規セーブの開始」だったかどうか。
    /// 既存セーブをロードしたときは常に false で、ロードし直すたびに評価し直される。
    ///
    /// ⚠️ <see cref="IsSlotWriteBlocked"/> が立っているとき（セーブが読めなかった・
    ///    このビルドより新しかった）は false にすること。そこで true にすると、
    ///    復号失敗やクラウド同期・ウイルス対策ソフトによる一時的なロックで
    ///    「既存セーブが今回だけ読めなかった」プレイヤーが新規開始として扱われる。
    /// </summary>
    public bool IsNewSaveSession { get; private set; }

    /// <summary>
    /// ホーム惑星の地形生成シード。IsPlanetSeedReady が true になってから読むこと。
    /// </summary>
    public uint PlanetSeed { get; private set; }

    public byte[] HomePlanetTerrainEdits => _currentSaveData?.HomePlanetTerrainEdits;
    public int TerrainChipBalance => _characterData != null ? _characterData.StarChip : 0;

    /// <summary>地形と残高を同一フレームで確定する。ゲストの世界を書き戻さない。</summary>
    public bool TryCommitTerrainEdit(byte[] data, int cost)
    {
        if (!CanWriteSlotThumbnail || _currentSaveData == null || _characterData == null ||
            cost < 0 || _characterData.StarChip < cost) return false;
        _currentSaveData.HomePlanetTerrainEdits = data;
        _characterData.StarChip -= cost;
        _currentSaveData.StarChip = _characterData.StarChip;
        MarkDirty();
        return true;
    }

    public void BlockInvalidTerrainSave(string reason)
    {
        IsSlotWriteBlocked = true;
        Debug.LogError($"[SaveManager] 整地データを復元できないためセーブを保護しました: {reason}");
    }

    /// <summary>
    /// 惑星シードが確定したかどうか。
    /// PlanetCtrl / HomePlanetTerrainApplier はこのフラグを待ってから地形を生成する。
    /// IsLoadCompleted より早く立つ（地形の生成が配置オブジェクトの復元より前に必要なため）。
    /// </summary>
    public bool IsPlanetSeedReady { get; private set; }

    public async UniTask InitializeAsync()
    {
        // 直前のSaveConfigAsync（Apply時のForgetを含む）が書き込み中の場合、
        // 完了前にディスクを読み直すと設定変更（音量等）が巻き戻るため先に待機する
        await _pendingConfigSaveTask;

        // セーブ変換の定義が繋がっているかを最初に検査する。
        // 壊れていても起動は続けるが、古いセーブを持つプレイヤーの環境だけで
        // 「セーブが消える」形で露見するのを避けるため、ここで必ず声を上げる。
        if (!SaveMigrator.Validate(out string migrationError))
            Debug.LogError($"[SaveManager] セーブ変換の定義が不正です: {migrationError}");

        // ⚠️ 順序厳守：取り込み → 体験版取り込み → 旧フォルダの退避。
        //    MigrateOldVersionFolders は旧フォルダを .archives へ動かし、3世代を超えた分を削除する。
        //    先に走らせると取り込み元が消える。
        //
        // バージョン別フォルダ運用だった頃（v0.7.2 以前）のセーブを固定フォルダへ集約する。
        // 体験版も旧キー demo_v{N} から固定キー demo へ移す必要があるため、ビルド種別を問わず走らせる。
        SaveFileManager.ImportLegacySavesIfNeeded();

        // 体験版は他バージョンのフォルダに触らせない（自分のフォルダの取り込みだけで済ませる）
        if (!DemoBuild.IsDemo)
        {
            // 体験版セーブがあれば製品版の初回起動時に取り込む
            SaveFileManager.TryImportDemoSaves();
            // 旧バージョンのセーブフォルダを .archives/ に自動移行・世代管理
            SaveFileManager.MigrateOldVersionFolders();
        }

        _config = await SaveFileManager.LoadConfigAsync();
        IsFirstConfigBoot = string.IsNullOrEmpty(_config.LastLaunchedVersion);

        // ⚠️ かつてここに「同バージョンの初回起動で全スロットを削除する」CBTリセットがあった。
        //    セーブをバージョン間で引き継ぐようにしたため撤去してある。
        //    互換不能な変更を入れてしまい、どうしても旧セーブを捨てる必要が出たときは、
        //    ここに処理を書き足すのではなく SaveSystemConfig.MINIMUM_COMPATIBLE_SAVE_VERSION を上げること
        //    （スロット単位・バージョン単位で判定でき、新しいセーブを巻き添えにしない）。

        // 起動バージョンを記録して保存（他経路のconfig書き込みと直列化する）
        _config.LastLaunchedVersion = Application.version;
        _config.LastLaunchedSaveVersion = SaveSystemConfig.SAVE_VERSION;
        await EnqueueConfigWriteAsync();

        // 設定をマネージャーに反映
        ApplySettingsFromConfig();

        if (SaveSystemConfig.CurrentLogLevel >= SaveSystemConfig.LogLevel.Info)
        {
            Debug.Log($"[SaveManager] Initialized with slot {_config.CurrentSlot}");
        }
    }

    /// <summary>
    /// GameConfigの設定をAudioManager・CameraManagerに反映する
    /// </summary>
    public void ApplySettingsFromConfig()
    {
        if (_config?.Settings == null) return;

        SettingsData s = _config.Settings;

        if (AudioManager.Instance != null)
            AudioManager.Instance.LoadVolumeFromSaveData(s);

        if (CameraManager.Instance != null)
        {
            CameraManager.Instance.MouseSensitivity = s.MouseSensitivity;
            CameraManager.Instance.GamepadLookSensitivity = s.GamepadLookSensitivity;
            if (CameraManager.Instance.FOVFitter != null)
                CameraManager.Instance.FOVFitter.fieldOfViewDegree = s.FieldOfView;
            CameraManager.Instance.NotifyChanged();
        }

        QualitySettings.vSyncCount = s.VSync ? 1 : 0;

        Application.targetFrameRate = s.TargetFrameRate > 0 ? s.TargetFrameRate : 300;

        // 画面モード・解像度を復元する（Unityレジストリの既定値で勝手に戻るのを防ぐ）
        ApplySavedScreenSettings(s);

        // 描画品質（レンダースケール・影・エフェクト）をURPアセットへ反映する
        GraphicsQualityApplier.ApplyAll(s);

        // バックグラウンドFPS低減はUIcanvasCtrlのOnApplicationFocusで動的制御するため
        // ここではフラグの読み込みのみ（GameConfigから取得可能な状態にする）

        if (CameraManager.Instance?.UICanvasCtrl != null)
            CameraManager.Instance.UICanvasCtrl.ApplySavedKeyBindingOverrides(s.KeyBindingOverridesJson);
    }

    /// <summary>
    /// 保存済みの画面モード・解像度を復元する。
    /// 画面設定はUnityのレジストリ既定値に戻ることがあるため、config.datの値を正とする。
    /// モード対応表は UIcanvasCtrl.GetFullScreenModeFromDropdown と一致させること。
    /// </summary>
    private static void ApplySavedScreenSettings(SettingsData s)
    {
        // 未保存（旧バージョンのconfig.dat）の場合は現状維持
        if (s.ScreenMode < 0 || s.ScreenWidth <= 0 || s.ScreenHeight <= 0) return;

        FullScreenMode mode = s.ScreenMode switch
        {
            0 => FullScreenMode.ExclusiveFullScreen,
            2 => FullScreenMode.Windowed,
            _ => FullScreenMode.FullScreenWindow,
        };

        // 既に同じ状態なら再適用しない（起動時のモード切替チラつき防止）
        if (Screen.fullScreenMode == mode && Screen.width == s.ScreenWidth && Screen.height == s.ScreenHeight)
            return;

        Screen.SetResolution(s.ScreenWidth, s.ScreenHeight, mode);
    }

    /// <summary>
    /// 現在の設定をGameConfigに収集してから保存する。
    /// 戻り値のタスクは _pendingConfigSaveTask にも保持され、
    /// 呼び出し側がForgetした場合でもWaitForPendingConfigSaveAsyncで待機可能。
    /// </summary>
    public UniTask SaveConfigAsync()
    {
        CollectRuntimeSettingsIntoConfig();
        return EnqueueConfigWriteAsync();
    }

    /// <summary>
    /// 音量設定のみを即時にconfigへ収集して直列保存する（Apply非依存の即時保存用）。
    /// マウス感度・FOV等のライブ値は収集しない（それらはApplyまでキャンセルでリバートされる仕様のため、
    /// 音量変更のたびに巻き込んで永続化するとリバート整合性が崩れる）。
    /// </summary>
    public UniTask SaveVolumeConfigAsync()
    {
        if (_config == null) _config = new GameConfig();
        if (_config.Settings == null) _config.Settings = new SettingsData();

        if (AudioManager.Instance != null)
            AudioManager.Instance.WriteToSettingsData(_config.Settings);

        return EnqueueConfigWriteAsync();
    }

    /// <summary>
    /// config.dat をディスクから読み終えているか。
    /// これが false のあいだは _config が未確定なので、設定値を読んでも書いてもいけない。
    /// </summary>
    public bool IsConfigLoaded => _config != null;

    /// <summary>
    /// 既読ニュースIDの保存文字列（改行区切り）。未読込・未保存なら空文字。
    /// </summary>
    public string GetReadNewsIds() => _config?.ReadNewsIds ?? string.Empty;

    /// <summary>
    /// 既読ニュースIDだけを config.dat へ直列保存する。
    ///
    /// ⚠️ SaveConfigAsync() を使わないこと。あちらは AudioManager・CameraManager の
    ///    ライブ値まで収集するため、タイトル画面（＝設定画面を経ていない状態）から呼ぶと
    ///    その瞬間のFOVなどを永続化してしまう。SaveVolumeConfigAsync と同じ考え方。
    ///
    /// ⚠️ _config が null のときは絶対に書かないこと。ここで new GameConfig() を作って
    ///    書き出すと、まだ読み終えていないディスク上の設定（音量・言語・解像度）を
    ///    既定値で丸ごと上書きしてしまう。
    /// </summary>
    public UniTask SaveReadNewsIdsAsync(string ids)
    {
        if (_config == null)
        {
            Debug.LogWarning("[SaveManager] config.dat の読込前なので既読ニュースを保存しません。");
            return UniTask.CompletedTask;
        }

        _config.ReadNewsIds = ids ?? string.Empty;

        return EnqueueConfigWriteAsync();
    }

    /// <summary>
    /// AudioManager・CameraManager のランタイム値を _config.Settings へ同期的に収集する。
    /// 収集は即時（await前）に行うことで、呼び出し時点のライブ値を確実に捕捉する。
    /// </summary>
    private void CollectRuntimeSettingsIntoConfig()
    {
        if (_config == null) _config = new GameConfig();
        if (_config.Settings == null) _config.Settings = new SettingsData();

        SettingsData s = _config.Settings;

        if (AudioManager.Instance != null)
            AudioManager.Instance.WriteToSettingsData(s);

        if (CameraManager.Instance != null)
        {
            s.MouseSensitivity = CameraManager.Instance.MouseSensitivity;
            s.GamepadLookSensitivity = CameraManager.Instance.GamepadLookSensitivity;
            // カジノゲームプレイ中はプレイ用の一時FOVが適用されているため、
            // ユーザー設定値を上書きしないよう収集をスキップする
            bool isCasinoPlaying = CameraManager.Instance.UICanvasCtrl != null &&
                                   CameraManager.Instance.UICanvasCtrl.IsCasinoPlaying;
            if (CameraManager.Instance.FOVFitter != null && !isCasinoPlaying)
                s.FieldOfView = Mathf.RoundToInt(CameraManager.Instance.FOVFitter.fieldOfViewDegree);
        }

        // VSync・TargetFrameRate はランタイム値を捕捉しない。
        // BackgroundFpsReduction の非フォーカス時スロットル（targetFrameRate=1）や
        // 設定画面キャンセル前の一時状態がオートセーブで永続化されるのを防ぐため、
        // ApplySettings / InGame_ApplySettings が SettingsData へ直接書き込む
        // （s.BackgroundFpsReduction と同方式）。
    }

    /// <summary>
    /// _config を直前の書き込みに連結してディスクへ直列書き込みする。
    /// 呼び出し前に _config を最新化しておくこと（この関数は現在の _config を書き出すだけ）。
    /// </summary>
    private UniTask EnqueueConfigWriteAsync()
    {
        _configWriteChain = WriteConfigChainedAsync(_configWriteChain).Preserve();
        _pendingConfigSaveTask = _configWriteChain;
        return _configWriteChain;
    }

    /// <summary>
    /// 直前のconfig書き込みの完了を待ってから、現在の _config を書き込む。
    /// 例外は内部で握って後続チェーン・待機側を止めないようにし、失敗時は数回リトライする。
    /// </summary>
    private async UniTask WriteConfigChainedAsync(UniTask previous)
    {
        // 直前の書き込み完了を待つ（直前が失敗しても後続は続行する）
        try { await previous; }
        catch { /* 直前の失敗はここでは無視。失敗自体はログ済み */ }

        if (_config == null) return;

        const int maxAttempts = 3;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await SaveFileManager.SaveConfigAsync(_config);
                return;
            }
            catch (Exception e)
            {
                if (attempt >= maxAttempts)
                {
                    Debug.LogError($"[SaveManager] config.dat の保存に失敗しました（{attempt}回試行）: {e.Message}");
                    return;
                }
                await UniTask.Delay(TimeSpan.FromMilliseconds(50 * attempt), ignoreTimeScale: true);
            }
        }
    }

    /// <summary>
    /// 直近のSaveConfigAsync呼び出しが完了するまで待機する。
    /// シーン遷移やConfig再読込みの直前に呼ぶこと。
    /// </summary>
    public UniTask WaitForPendingConfigSaveAsync() => _pendingConfigSaveTask;

    /// <summary>
    /// GameConfigの設定データを直接取得する（UIからの参照用）
    /// </summary>
    public SettingsData GetSettings() => _config?.Settings;

    /// <summary>
    /// スロットを読み込む。実体は <see cref="LoadCoreAsync"/>。
    ///
    /// ⚠️ この薄いラッパを外してはならない。本体は途中で例外を投げうるが、
    ///    呼び出し元の <c>SetInit().Forget()</c> 側が出すのは例外そのもの（スタック）だけで、
    ///    どのスロットで何が止まるのかはここでしか足せない。<see cref="IsLoadCompleted"/> は
    ///    OnApplicationQuit の同期セーブと <see cref="Update"/> のオートセーブの
    ///    可否も握っているため、「ロードが落ちた」ことに気づけないと、
    ///    セーブが止まっていることにも気づけない。
    ///
    /// ⚠️ 失敗しても <see cref="IsLoadCompleted"/> は false のままにすること。
    ///    復元し切れていない状態で保存を許すと、NPCランタイムデータとショップが
    ///    空で書き戻される（OnApplicationQuit のコメント参照）。
    ///
    /// ⚠️ OperationCanceledException はここで握らないこと。破棄トークンが飛ぶのは
    ///    アプリ終了と Play Mode 停止で、失敗ではない。握ると正常な終了のたびに
    ///    赤いエラーが出て、UniTask が既定で握り潰していたぶんのノイズを増やす。
    /// </summary>
    public async UniTask LoadAsync(int slotNumber)
    {
        try
        {
            await LoadCoreAsync(slotNumber, titleShowcase: false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 例外そのもの（スタック込み）は Forget 側の未観測例外ハンドラが出すので、
            // ここでは「どのスロットで何が止まるのか」だけを足す。
            Debug.LogError(
                $"[SaveManager] スロット {slotNumber} のロードに失敗しました。" +
                $"復元が完了していないため、次に成功するまで終了時セーブとオートセーブは抑止されます: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// タイトル背景用に、固定シードの惑星だけを組み立てる。セーブが1つも無い初回起動で使う。
    ///
    /// ⚠️ セーブスロットには一切書かない。<see cref="IsTitleShowcaseSession"/> が立っているあいだ
    ///    スロットへの書き込み経路が全て止まる（config.dat は対象外。あちらの説明を参照）。
    ///    プレイヤーがスロットを選んだらシーンを再ロードし、
    ///    そのスロットで <see cref="LoadAsync"/> をやり直すこと。
    /// </summary>
    public async UniTask LoadTitleShowcaseAsync()
    {
        try
        {
            await LoadCoreAsync(_config?.CurrentSlot ?? 1, titleShowcase: true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.LogError($"[SaveManager] タイトル背景用の惑星を組み立てられませんでした: {ex.Message}");
            throw;
        }
    }

    async UniTask LoadCoreAsync(int slotNumber, bool titleShowcase)
    {
#if SPACECASINO_DEBUG
        // 一時的な表示指定は、次のスロットの読み込みへ持ち越さない。
        SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetTerrainApplier.ResetGrowthDebugOverrides(false);
#endif
        // 再ロード（スロット切替等）に備え、ロード完了フラグを一旦下ろす
        IsLoadCompleted = false;
        IsPlanetSeedReady = false;
        IsNewSaveSession = false;

        // ⚠️ 削除フラグはここで必ず降ろすこと。降ろさないと、スロットを消してから
        //    別スロットを読み直したあとも書き込みが止まったままになる。
        IsCurrentSlotDeleted = false;
        IsTitleShowcaseSession = titleShowcase;

        // ⚠️ 飛行中のスロット保存を先に枯らすこと。読み出しは一時ファイルの File.Replace と
        //    並走すると共有違反や「本体が一瞬存在しない」に当たり、SaveFileManager が
        //    破損扱いで new SaveData() を返す（＝セーブが消えたように見える）。
        //    残った書き込みが旧スロットの内容を新スロットへ書く食い違いもここで防ぐ。
        UniTaskCompletionSource pendingWrite = _slotWriteTail;
        if (pendingWrite != null)
        {
            try { await pendingWrite.Task; }
            catch { /* 失敗は書き込み側でログ済み。ロードは続行する */ }
        }

        _playTimeAccumulator = 0f;
        _playTimeSinceDirty = 0f;

        // タイトル背景用のときはディスクを読まない。読むと「新規セーブを始めた」判定が
        // 実在するスロットに引きずられ、以降の分岐が全部ずれる。
        SaveLoadResult loaded = titleShowcase
            ? new SaveLoadResult { Data = new SaveData(), Status = SaveLoadStatus.NewSave }
            : await SaveFileManager.LoadAsync(slotNumber);

        IsSlotWriteBlocked = loaded.ShouldBlockWrites;

        if (IsSlotWriteBlocked)
        {
            // 読めないセーブを掴んだ（このビルドより新しい／復号できない／変換が繋がっていない）。
            //
            // ⚠️ ここで例外を投げてロードを中断してはいけない。中断すると IsPlanetSeedReady が
            //    立たないまま残り、地形生成の待ち合わせ（HomePlanetTerrainApplier）と
            //    PlanetCtrl.IsReady の待ち合わせがどちらもタイムアウト無しで永久に返らない。
            //    起動時の黒画面を下ろすのはその先なので、画面が真っ暗のまま操作不能になる。
            //
            // 代わりに「まっさらな状態で遊べるが、一切保存しない」ところまで進める。
            // ディスク上のセーブには指1本触れないので、原因が一時的なロックなら次の起動で
            // そのまま読める。保存が必要な場面（シーン遷移など）は SaveAsync が false を返して止まる。
            string reason = loaded.Status == SaveLoadStatus.TooNew
                ? "このビルドより新しいバージョンで作られています"
                : "読み込めませんでした（ファイルの破損か、他のプログラムによる一時的なロックの可能性があります）";

            Debug.LogError(
                $"[SaveManager] スロット {slotNumber} のセーブは{reason}。" +
                "上書きを防ぐため、このスロットへの保存を停止したまま起動します");

            _currentSaveData = new SaveData();
        }
        else
        {
            _currentSaveData = loaded.Data;
        }

        // ⚠️ 「ファイルが無い」だけでなく「古すぎて意図して捨てた」も新規セーブとして扱うこと。
        //    ファイルの有無で判定すると、捨てたセーブを空のまま既存セーブとして進めてしまい、
        //    初期チップ・初期インベントリ・シーン初期配置のスキャンが全部飛ぶ。
        // 読めなかった場合も同じ扱いにする（中身が無いので既存セーブとしては進められない）。
        // ただしこちらは書き込みが止まっているため、この初期状態がディスクへ出ることはない。
        bool isNewSave = loaded.IsNewSave || IsSlotWriteBlocked;

        // 「本当に新規セーブを始めた起動か」を外部（NpcSpawnManager の初期NPC保証）へ公開する。
        // ⚠️ ここは isNewSave ではなく loaded.IsNewSave を見ること。理由は IsNewSaveSession の説明を参照。
        IsNewSaveSession = loaded.IsNewSave && !IsSlotWriteBlocked;

        // 変換の結果はまだディスクに無い。保存はロードの終盤で行う（ここで MarkDirty しても
        // 途中の _isDirty = false に消されるため、旗ではなく末尾の保存で確定させる）。
        bool wasMigrated = loaded.WasMigrated;

        // カタログから引けなくなった配置物・所持品を控える（復元はしないが、セーブには残す）
        CaptureUnresolvedReferences(_currentSaveData);

        // ホーム惑星の地形シードを確定する。
        // 0 は「未確定」を意味するため、初回だけ抽選して保存する。
        // ここで使う UnityEngine.Random はシードの「選択」であり地形生成そのものではないため、
        // 決定性の要件には抵触しない（一度決めたシードは保存され、以後は変わらない）。
        if (titleShowcase)
        {
            // タイトル背景は毎回同じ絵にする（抽選すると起動のたびに違う惑星になる）。
            // ⚠️ MarkDirty しないこと。このシードはセーブに残してはいけない。
            //    新規ゲームを始めたときは通常経路でその場に応じたシードが抽選される。
            _currentSaveData.PlanetSeed = SHOWCASE_PLANET_SEED;
        }
        else if (_currentSaveData.PlanetSeed == 0u)
        {
            uint newSeed;
            do
            {
                newSeed = (uint)UnityEngine.Random.Range(int.MinValue, int.MaxValue);
            }
            while (newSeed == 0u);

            _currentSaveData.PlanetSeed = newSeed;
            MarkDirty();
            Debug.Log($"[SaveManager] ホーム惑星シードを新規発行: 0x{newSeed:X8}");
        }

        PlanetSeed = _currentSaveData.PlanetSeed;
        IsPlanetSeedReady = true;

        if (_characterData != null)
        {
            _characterData.Name = _currentSaveData.CharacterName;
            _characterData.StarChip = _currentSaveData.StarChip;

            // 新規セーブ時のみ CBT 初期チップを適用
            if (isNewSave && _closedBetaConfig != null)
            {
                _characterData.StarChip = _closedBetaConfig.InitialStarChip;
                _currentSaveData.StarChip = _closedBetaConfig.InitialStarChip;
                Debug.Log($"[SaveManager] Applied ClosedBetaConfig initial chips: {_closedBetaConfig.InitialStarChip}");
            }
        }

        if (_miningSite != null && _currentSaveData.Mining != null)
        {
            // 自動採掘は購入制を廃止して常時有効になったため、ここで復元するものは無い
            // （MiningSiteSO.AutomaticMining は常に true を返す）。
            _miningSite.SpeedLevel = isNewSave ? MiningSiteSO.DEFAULT_SPEED_LEVEL : _currentSaveData.Mining.SpeedLevel;
        }

        // 自動採掘の購入制廃止に伴い、既に購入していたセーブへ購入額を一度だけ返金する。
        //
        // ⚠️ isNewSave ではなく loaded.IsNewSave を見ること。isNewSave には IsSlotWriteBlocked が
        //    混ざっており、「読めなかっただけの既存セーブ」が新規扱いで紛れ込む。
        // ⚠️ IsSlotWriteBlocked のときは返金しないこと。返金済みフラグをディスクへ書けないため、
        //    読めない状態が続くかぎり起動のたびにチップが増え続ける（TutorialEnabled と同じ罠）。
        // ⚠️ titleShowcase でも触らない。あれは遊んだ記録ではない見せ物用のセッションである。
        // ⚠️ ゲスト滞在中も触らない（MarkDirty / SaveAsync と同じ作法）。ゲストでは SaveAsync が
        //    何も書かずに true を返すため、チップだけ画面上で増えて次のロードで消える。
        bool autoMiningRefunded = false;
        if (!titleShowcase && !IsSlotWriteBlocked && !SpaceCasino.Network.MultiplayerSession.IsGuest
            && _currentSaveData.Mining != null
            && !_currentSaveData.Mining.AutoMiningRefunded)
        {
            bool needsRefund = !loaded.IsNewSave && _currentSaveData.Mining.Automatic;

            if (needsRefund && _characterData == null)
            {
                // 返金先が無い。印を付けずに次回の起動へ持ち越す（付けると返金の機会が失われる）
                Debug.LogWarning("[SaveManager] CharaSO が未設定のため自動採掘の返金を延期しました");
            }
            else
            {
                if (needsRefund)
                {
                    // ⚠️ 体験版はチップに所持上限がありセッターでクランプされる。
                    //    加算後の実値を読み直してセーブへ写すこと
                    _characterData.StarChip += MiningSiteSO.LEGACY_AUTOMATIC_MINING_PRICE;
                    _currentSaveData.StarChip = _characterData.StarChip;
                    autoMiningRefunded = true;
                    Debug.Log($"[SaveManager] 自動採掘の購入制廃止に伴い {MiningSiteSO.LEGACY_AUTOMATIC_MINING_PRICE} チップを返金しました");
                }

                _currentSaveData.Mining.AutoMiningRefunded = true;
            }
        }

        // 操作方法チュートリアルは新規セーブにだけ出す。
        // ⚠️ ここが唯一の true にする場所。既存セーブは Key(15) を持たないので false のまま読まれ、
        //    CBT で既に遊んでいるプレイヤーに今さら出ることはない（SaveData.TutorialEnabled 参照）。
        // ⚠️ isNewSave ではなく loaded.IsNewSave を見ること。isNewSave には IsSlotWriteBlocked が
        //    混ざっており、これは「セーブが一時的に読めなかっただけ」（復号失敗・クラウド同期や
        //    ウイルス対策ソフトによるロック）でも立つ。チップやインベントリの初期化は
        //    書き込みが止まっているので実害が無いが、チュートリアルは画面に出てしまう。
        //    しかも書けないので DisableTutorial も残らず、読めない状態が続く限り毎起動出続ける。
        if (loaded.IsNewSave && !IsSlotWriteBlocked)
        {
            _currentSaveData.TutorialEnabled = true;
            _currentSaveData.TutorialCompletedMask = 0;
            _currentSaveData.TutorialProgress = new SpaceCasino.UI.TutorialProgressData();
        }

        RestoreTutorialProgress(titleShowcase);

        if (_buildInventory != null)
        {
            if (isNewSave || _currentSaveData.InventoryDataIndices == null || _currentSaveData.InventoryDataIndices.Count == 0)
            {
                _buildInventory.BuildObjList.Clear();
                for (int i = 0; i < BuildObjectInventory.DEFAULT_INVENTORY_SIZE; i++)
                {
                    _buildInventory.BuildObjList.Add(null);
                }

                // 新規セーブ時のみ CBT 初期インベントリを適用
                if (isNewSave && _closedBetaConfig != null && _closedBetaConfig.InitialInventoryItems != null)
                {
                    for (int i = 0; i < _closedBetaConfig.InitialInventoryItems.Count && i < BuildObjectInventory.DEFAULT_INVENTORY_SIZE; i++)
                    {
                        _buildInventory.BuildObjList[i] = _closedBetaConfig.InitialInventoryItems[i];
                    }
                    Debug.Log($"[SaveManager] Applied ClosedBetaConfig inventory ({_closedBetaConfig.InitialInventoryItems.Count} items)");
                }
            }
            else
            {
                RestoreInventory(_currentSaveData);
            }
        }

        // マルチプレイのゲスト滞在中はホストのスナップショットが唯一の正（ホスト権威）。
        // ローカルセーブ由来の復元でホストの配置物を上書きしないよう抑止する。
        bool suppressLocalPlanetRestore = SpaceCasino.Network.MultiplayerSession.IsGuest;

        if (_planetCtrl != null && _currentSaveData.PlacedObjects != null && !suppressLocalPlanetRestore)
        {
            if (!isNewSave)
            {
                // 既存セーブ：セーブデータに沿って配置オブジェクトを復元する
                _planetCtrl.RestorePlacedObjects(_currentSaveData.PlacedObjects, _buildInventory);
            }
            else
            {
                // ⚠️ 順序厳守：スキャンより前に地形の適用完了を待つこと。
                //    地形適用の中で RepairPlacedObjectPositions がシーン初期配置の配置物を
                //    旧半径30m時代の座標から地表へ動かす。先にスキャンしてしまうと、
                //    BRG のワールド行列・配置判定ボックス・経路探索の障害物が全部
                //    「地中20mの座標」で作られ、木が惑星の内側に描画されて見えなくなる。
                //
                //    デッドロックはしない。HomePlanetTerrainApplier.ApplyAsync が待っている
                //    IsPlanetSeedReady はこの行より前（PlanetSeed 確定時）に立っているため。
                //    マルチプレイのゲストは suppressLocalPlanetRestore でこの分岐に入らない。
                await _planetCtrl.WaitUntilTerrainAppliedAsync(this.GetCancellationTokenOnDestroy());

                // 新規セーブ：エディターで設置したオブジェクトをスキャンして登録する
                // AddComponent直後はStart()が未実行の可能性があるため明示的に呼び出す
                _planetCtrl.ScanExistingPlacedObjects();

                // シーンに最初から置かれている分を「素の惑星」として記録する。
                // 以後の段階判定はこの値を引いた「自分で建てた分」で行うため、
                // 初期配置を増減させてもしきい値を調整せずに済む。
                //
                // ⚠️ 順序厳守：ScanExistingPlacedObjects の直後、await を挟まずに記録すること。
                //    成長の初回適用（HomePlanetTerrainApplier.ApplyGrowthAsync）は
                //    IsApplied && PlanetCtrl.IsReady を UniTask.WaitUntil で待っており、
                //    IsReady は直前の ScanExistingPlacedObjects が立てる。WaitUntil は次の
                //    PlayerLoop まで再開しないため、ここで同期的に記録しておけば必ず間に合う。
                //    await のあとへ移すと基準値0のまま成長が評価され、シーン初期配置の木80本
                //    （2,880pt）を「自分で建てた分」と誤認して開始直後に緑化段階が最大になる。
                //
                // ⚠️ 草（BOD_GrassPatch_S）は GreenPointOverride = 0 で緑化ポイントの対象外に
                //    してあるため、草の生成より前に記録して問題ない。
                //    草を対象に戻すなら、この順序と下の生成順も併せて見直すこと。
                _currentSaveData.GreenPointBaseline = CalculateGreenPointsImmediate();
                MarkDirty();
                Debug.Log($"[SaveManager] 緑化ポイントの基準値を記録: {_currentSaveData.GreenPointBaseline}");

                // デフォルトの草を建築オブジェクトとして配置する。
                // ⚠️ ここは新規セーブ経路なので 1 回しか走らない。既存セーブでは
                //    上の RestorePlacedObjects がセーブ済みの草を復元する。
                await _planetCtrl.SpawnDefaultVegetationAsync(this.GetCancellationTokenOnDestroy());
            }
        }

        // 家の屋内に置かれていた建築物を復元する。
        // ⚠️ ホーム惑星と同じくゲスト滞在中は復元しない。ゲストのセーブは書き出されないので、
        //    ここで復元してもホストのセーブへ混ざることはないが、退出時に自分のセーブへ
        //    書き戻す経路と足並みを揃えておく。
        // ⚠️ 新規セーブでも呼ぶこと。IndoorPlacedObjects が空でも、屋内側の
        //    「復元済み」フラグはここで立てる必要がある（立てないと最初のセーブで
        //    まだ復元していない状態＝0件が書き出され、屋内の家具が消える）。
        if (_houseInterior != null && !suppressLocalPlanetRestore)
        {
            _houseInterior.RestorePlacedObjectsFromSave(_currentSaveData.IndoorPlacedObjects, _buildInventory);
        }

        // ⚠️ タイトル背景用のときは「直前に遊んだスロット」を動かさないこと。
        //    動かすと、まだ何も選んでいないのに次回起動の復元先が変わる。
        if (!titleShowcase)
        {
            _config.LastPlayedSlot = slotNumber;
            _config.CurrentSlot = slotNumber;
            await EnqueueConfigWriteAsync();
        }

        // NPC個体データをレジストリへロード
        // ハンドラ登録（初回のみ有効）と同時にデータを復元する
        if (NpcDataRegistry.Instance != null)
            NpcDataRegistry.Instance.SetSaveHandler(new NpcSaveAdapter(this));

        _isDirty = false;
        // ⚠️ 世代も進めること。進めないと、ロード前に積まれた保存が完了したときに
        //    「世代が変わっていない＝自分が保存した」と誤判定してダーティを落とす
        _dirtyVersion++;
        _autoSaveTimer = 0f;

        if (SaveSystemConfig.CurrentLogLevel >= SaveSystemConfig.LogLevel.Info)
        {
            Debug.Log($"[SaveManager] Loaded slot {slotNumber} (New save: {isNewSave})");
        }

        ShopManager shopManager = ShopManager.Instance;
        shopManager?.LoadFromSaveData(_currentSaveData.Shop);

        // 新規セーブの場合、エディター設置オブジェクトを含む初期状態を即時保存しておく。
        // ⚠️ タイトル背景用のときは保存しない。ここで書くと、まだスロットを選んでいない
        //    プレイヤーのスロットに「見せるためだけの惑星」が実体として出来てしまい、
        //    選択画面では空きスロットのはずの枠が埋まる。
        if (isNewSave && !titleShowcase)
        {
            await SaveAsync();
        }
        else if (wasMigrated || autoMiningRefunded)
        {
            // 変換したデータ・自動採掘の返金をここで確定させる。
            // ⚠️ 返金は必ずこの経路で保存すること。ロード中の MarkDirty は少し上の
            //    _isDirty = false に消されるため、旗を立てるだけでは同じ返金が毎起動くり返される。
            // ⚠️ 保存しないと次回起動でまた同じ変換が走る。値を潰す片道の変換を1本でも足した瞬間に
            //    データが壊れるので、「変換したら必ず保存する」を崩さないこと。
            //    直前の SaveFileManager.SaveAsync が変換前のファイルをバックアップ世代へ回すため、
            //    変換に問題があった場合の戻し先も残る。
            MarkDirty();
            await SaveAsync();
        }

        // NPCレジストリを含む全ロード処理の完了を通知する（NpcSpawnManager がこれを待機している）
        IsLoadCompleted = true;
        OnRabbitHomeworldLoaded?.Invoke();

        // ---- 物語の進行度（タイトル用）の種まきと背景走査 ----
        //
        // ⚠️ ここに置くこと。起動は2経路（LoadAsync / LoadTitleShowcaseAsync）あり、
        //    LoadAsync の側だけに置くと、セーブが1つも無いプレイヤーで
        //    IsStoryTitleStageReady が永久に false になり、タイトルの吹き出しが
        //    5秒待って諦める（＝1本も出ない）。両方が通るのはここだけである。
        //
        // ⚠️ titleShowcase では進行度の種をまかない。あれは「セーブが無いときに
        //    タイトル背景の惑星を組み立てるだけ」のセッションで、遊んだ記録ではない。
        //    ここで種をまくと、セーブ0件なのに進行度が 1 になる。
        //    ready だけは両方で立てる（0 のまま出せるようにするため）。
        IsStoryTitleStageReady = true;
        if (!titleShowcase) NoteStoryStageReached(StoryStageIndex);

        // ⚠️ await しない。起動処理を1ミリ秒も待たせないこと。
        //    種まきが済んでいるので、走査が終わる前でも StoryTitleStage は使える
        RefreshStoryTitleStageAsync().Forget();
    }

    // ---------------------------------------------------------------
    // 操作方法チュートリアル
    // ---------------------------------------------------------------

    /// <summary>
    /// このセーブでチュートリアルを表示するか。既存セーブでは常に false。
    /// </summary>
    public bool IsTutorialEnabled => _currentSaveData != null && _currentSaveData.TutorialEnabled;

    /// <summary>
    /// 達成済み目標のビットマスク。
    /// </summary>
    public int TutorialCompletedMask => _currentSaveData != null ? _currentSaveData.TutorialCompletedMask : 0;

    /// <summary>
    /// 達成状況を記録する。オートセーブに載せるだけで、即時書き込みはしない
    /// （チュートリアルの進捗が消えても実害が無く、書き込みを増やす方が害が大きいため）。
    /// </summary>
    public void SetTutorialCompletedMask(int mask)
    {
        if (_currentSaveData == null) return;
        // ⚠️ ゲスト滞在中は自分のセーブを書かない（ReportGrowthStageReached と同じ作法）。
        //    MarkDirty はゲストで空振りするが、SaveGuestChipsAsync が _currentSaveData を
        //    丸ごとローカルへ書くため、ここで弾かないとホストの惑星での操作が自分のセーブに載る。
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return;
        if (_currentSaveData.TutorialCompletedMask == mask) return;

        _currentSaveData.TutorialCompletedMask = mask;
        MarkDirty();
    }

    /// <summary>
    /// チュートリアルを終了させ、以後このセーブでは表示しない。
    /// </summary>
    public void DisableTutorial()
    {
        if (_currentSaveData == null) return;
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return;
        if (!_currentSaveData.TutorialEnabled) return;

        _currentSaveData.TutorialEnabled = false;
        MarkDirty();
    }

    /// <summary>
    /// 現在の状態をスロットへ保存する。書き込みは <see cref="_slotWriteTail"/> のチェーンで直列化される。
    /// ⚠️ この関数は例外を投げない。保存の成否は戻り値で受け取ること。
    ///    （チェーンを faulted にすると後続のセーブが全部巻き添えで止まるため例外にはしない。）
    /// 進行が失われては困る場面（シーン遷移・ロビー参加・タイトル復帰）では、
    /// false のときに必ず先へ進むのをやめること。
    /// </summary>
    /// <returns>保存できたら true。ゲスト滞在中・終了処理中で保存を省いた場合も true（失敗ではない）。</returns>
    public UniTask<bool> SaveAsync()
    {
        // マルチプレイ: ゲスト滞在中はホストの惑星が展開されているため、絶対に保存しない
        // ⚠️ チェーンへ積む前に弾くこと。積んでから弾くと、後続のセーブが無意味に待たされる
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return UniTask.FromResult(true);

        // このビルドより新しいセーブを掴んでいる／選択画面でこのスロットを消した。
        // 上書きすると進行が失われるので保存しない。
        // ⚠️ ここは true を返してはいけない。呼び出し元（シーン遷移前・ロビー参加前）に
        //    「保存できなかった」と伝えて先へ進ませないための false である。
        if (IsSlotWriteBlocked || IsCurrentSlotDeleted) return UniTask.FromResult(false);

        // タイトル背景用のセッションには保存すべき進行が存在しない。
        // ⚠️ こちらは true を返すこと。false にすると、タイトルからの遷移で
        //    TrySaveBeforeTransitionAsync に引っかかって画面が進まなくなる。
        if (IsTitleShowcaseSession) return UniTask.FromResult(true);

        // まだスナップショットを取っていない予約があれば、それに相乗りさせる。
        // スナップショットは実行時に取るので、いま積んだ変更もその1回の書き込みに含まれる。
        // 建築操作の連打で書き込みが積み上がり、シーン遷移前の await が伸びるのを防ぐ。
        if (_pendingSlotSaveResult != null) return _pendingSlotSaveResult.Task;

        UniTaskCompletionSource previous = _slotWriteTail;
        var current = new UniTaskCompletionSource();
        _slotWriteTail = current;

        var result = new UniTaskCompletionSource<bool>();
        _pendingSlotSaveResult = result;
        WriteSlotChainedAsync(previous, current, result).Forget();
        return result.Task;
    }

    /// <summary>
    /// 直前のスロット保存の完了を待ってから、現在の状態をスナップショットして書き込む。
    /// 例外は内部で握って後続チェーン・待機側を止めない（config.dat の
    /// WriteConfigChainedAsync と同じ方針。ただしリトライはしない ― 下のコメント参照）。
    /// </summary>
    private async UniTaskVoid WriteSlotChainedAsync(
        UniTaskCompletionSource previous, UniTaskCompletionSource current, UniTaskCompletionSource<bool> result)
    {
        bool succeeded = false;
        try
        {
            succeeded = await WriteSlotAsync(previous, result);
        }
        finally
        {
            // ⚠️ どう抜けても必ず後続を進めること。ここを飛ばすとチェーンが永久に詰まり、
            //    以後 await SaveImmediateAsync() が返らなくなる（シーン遷移が止まる）。
            // ⚠️ 呼び出し元への通知を先に済ませること。current.TrySetResult() は
            //    次のリンクと LoadAsync の待機を同期的に走らせるので、そちらで何か起きても
            //    呼び出し元だけは必ず起こされる状態にしておく。
            result.TrySetResult(succeeded);
            if (ReferenceEquals(_pendingSlotSaveResult, result)) _pendingSlotSaveResult = null;
            current.TrySetResult();
            if (ReferenceEquals(_slotWriteTail, current)) _slotWriteTail = null;
        }
    }

    private async UniTask<bool> WriteSlotAsync(UniTaskCompletionSource previous, UniTaskCompletionSource<bool> result)
    {
        // 直前の書き込み完了を待つ（直前が失敗しても後続は続行する）
        if (previous != null)
        {
            try { await previous.Task; }
            catch { /* 直前の失敗はここでは無視。失敗自体はログ済み */ }
        }

        // ⚠️ ここで相乗り受付を閉じること。この先はもう自分のスナップショットなので、
        //    以後の要求に相乗りされると「保存したはずの変更が入っていない」ことになる
        if (ReferenceEquals(_pendingSlotSaveResult, result)) _pendingSlotSaveResult = null;

        // ⚠️ 待機で任意のフレーム数が飛ぶので、積んだ時点の判定をここでやり直すこと。
        //    とくにゲスト化は致命的で、SteamLobbyService は BeginGuest の直後に
        //    ClearLocalPlacedObjects() を同期実行する。ここで弾かないと、
        //    空になった自分の惑星をスナップショットして「配置物0件」で上書きする。
        // 保存を省いただけで失敗ではないので true を返す
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return true;

        // 終了処理中は OnApplicationQuit の同期セーブが権威。ここで書くと、
        // 同期セーブが書いた最新の本体を古い内容で置換しうる
        if (_isQuitting) return true;

        // 待機中にタイトル背景用のセッションへ切り替わった場合は保存を省く（失敗ではない）
        if (IsTitleShowcaseSession) return true;

        // 待機中にスロットを読み直して「読めないセーブ」を掴んだ／このスロットが消された場合も弾く。
        // ⚠️ 保存を省いたのではなく保存できなかったので false を返す（SaveAsync 入口と同じ扱い）
        if (IsSlotWriteBlocked || IsCurrentSlotDeleted) return false;

        try
        {
            // ⚠️ スナップショットは待機の「後」で取ること。先に取ると、前のセーブが
            //    シリアライズしている最中に _currentSaveData を書き換えることになり、
            //    MessagePack が走査中のコレクションが差し替わる。
            //    待機後に取れば、待たされたぶん新しい状態が保存されるので実害も無い。
            // ⚠️ スロット番号も必ずスナップショットと同じ時点で読むこと。片方だけ
            //    積んだ時点の値にすると、スロット切替と重なったとき
            //    「別スロットの中身を今のスロットへ書く」という最悪の食い違いになる。
            WriteRuntimeStateToCurrentSaveData();

            // スナップショット時点のダーティ世代。書き込み中に MarkDirty された変更まで
            // 「保存済み」にしてしまわないよう、変わっていないときだけフラグを落とす
            int snapshotDirtyVersion = _dirtyVersion;
            int slot = _config?.CurrentSlot ?? 1;

            // 初回取引の残高・支援・未精算額を同じ瞬間で固定する。
            // SaveAsync のバックアップ待機中にゲームが進んでも、この組を混在させない。
            // 初回整地が保存待機中に行われても、編集前の配置物へ新しい地形と残高を混ぜない。
            SaveData snapshot = MessagePack.MessagePackSerializer.Deserialize<SaveData>(
                MessagePack.MessagePackSerializer.Serialize(_currentSaveData));
            await SaveFileManager.SaveAsync(snapshot, slot);

            if (_dirtyVersion == snapshotDirtyVersion)
            {
                _isDirty = false;
                _autoSaveTimer = 0f;
            }

            if (SaveSystemConfig.CurrentLogLevel >= SaveSystemConfig.LogLevel.Info)
            {
                Debug.Log($"[SaveManager] Saved slot {slot}");
            }
            return true;
        }
        catch (Exception e)
        {
            // ⚠️ _isDirty は落とさない。落とすと終了時の同期セーブにも拾われず、
            //    この保存が完全に失われる。
            // ⚠️ リトライはしない。SaveFileManager.SaveAsync は毎回バックアップを作り直すので、
            //    再試行のたびに正常な世代が3世代の枠から押し出される（復旧手段を潰す）。
            //    そもそも直列化した今、以前の主因だった「同時書き込みの共有違反」は起きない。
            Debug.LogError($"[SaveManager] スロットの保存に失敗しました: {e}");
            return false;
        }
    }

    List<PlacedObjectSaveData> _placedObjectsBeforeVisit;

    public void CaptureLocalPlacedObjectsForVisit(PlanetCtrl planet)
    {
        // 初回セーブ前の初期配置や、保存待ちの整地に追従した位置も帰還時に戻す。
        if (SpaceCasino.Network.MultiplayerSession.IsGuest && planet == _planetCtrl && _placedObjectsBeforeVisit == null)
            _placedObjectsBeforeVisit = planet.GetPlacedObjectsData();
    }

    /// <summary>訪問前の配置物を復元する。未退避の場合は自セーブを使い、インベントリは消費しない。</summary>
    public void RestoreLocalPlacedObjectsFromSave()
    {
        if (_currentSaveData == null) return;

        // ⚠️ 屋外と屋内は別々の try で囲むこと。ひとまとめにすると、屋外の復元が
        //    例外で落ちただけで屋内の復元が丸ごと飛ぶ。屋内は復元されるまで
        //    「ホストの内容を出している」印が下りないため、そのまま遊び続けると
        //    以後どれだけ屋内に家具を置いてもセーブへ書かれない（黙って消える）。
        try
        {
            if (_planetCtrl != null)
            {
                bool terrainRestored = _planetCtrl.TryGetComponent<SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetTerrainApplier>(out var terrain)
                    && terrain.RestoreLocalTerrainFromVisit();
                _planetCtrl.RestorePlacedObjects(_placedObjectsBeforeVisit ?? _currentSaveData.PlacedObjects, _buildInventory);
                _placedObjectsBeforeVisit = null;
                if (terrainRestored) _planetCtrl.RebuildAfterTerrainRegenerated();
            }
        }
        catch (Exception exception)
        {
            Debug.LogError($"[SaveManager] 屋外の配置物を自セーブから復元できませんでした: {exception}");
        }

        // ⚠️ 家の屋内も必ず戻すこと。ゲストは参加した時点で屋内にもホストの家具が
        //    配られる（家へ一歩も入らなくても、屋内側の同期がスナップショットを受け取る）。
        //    ここで戻さないと、切断でゲスト判定が外れた瞬間にセーブ抑止が解け、
        //    切断ダイアログを開いているあいだのオートセーブが、ホストの家具を
        //    自分の IndoorPlacedObjects として恒久的に書き込む。
        // ⚠️ IndoorPlacedObjects が null（キーを持たない古いセーブ）でも呼ぶこと。
        //    RestorePlacedObjects は「全部消して0件にする」正しい動作をし、
        //    併せて屋内側の「ホストの内容を出している」印が下りる。
        try
        {
            if (_houseInterior != null)
                _houseInterior.RestorePlacedObjectsFromSave(_currentSaveData.IndoorPlacedObjects, _buildInventory);
        }
        catch (Exception exception)
        {
            Debug.LogError($"[SaveManager] 家の屋内を自セーブから復元できませんでした: {exception}");
        }
    }

    // ---- マルチプレイ ゲスト用インベントリ枠 ----
    public const int GUEST_HOST_FRAME_SIZE = 40;
    public const int GUEST_CARRY_HOME_SLOTS = 3;

    public BuildObjectInventory LoadGuestHostFrame(ulong hostSteamId)
    {
        var frame = ScriptableObject.CreateInstance<BuildObjectInventory>();
        frame.BuildObjList = new List<BuildObjectData>();

        List<int> saved = null;
        GuestSessionData gs = _currentSaveData?.GuestSession;
        if (gs != null && gs.HostInventories != null)
        {
            foreach (GuestHostInventoryEntry entry in gs.HostInventories)
            {
                if (entry != null && entry.HostSteamId == hostSteamId)
                {
                    saved = entry.DataIndices;
                    break;
                }
            }
        }

        for (int i = 0; i < GUEST_HOST_FRAME_SIZE; i++)
        {
            int dataIndex = (saved != null && i < saved.Count) ? saved[i] : -1;
            frame.BuildObjList.Add(dataIndex >= 0 ? GetBuildDataByDataIndex(dataIndex) : null);
        }
        frame.InvalidateLookup();
        return frame;
    }

    public void SaveGuestHostFrame(ulong hostSteamId, BuildObjectInventory frame)
    {
        if (!SpaceCasino.Network.MultiplayerSession.IsGuest) return;
        if (_currentSaveData == null || frame == null) return;

        _currentSaveData.GuestSession ??= new GuestSessionData();
        _currentSaveData.GuestSession.HostInventories ??= new List<GuestHostInventoryEntry>();

        var indices = new List<int>(frame.BuildObjList.Count);
        foreach (BuildObjectData item in frame.BuildObjList)
            indices.Add(item != null ? item.DataIndex : -1);

        List<GuestHostInventoryEntry> list = _currentSaveData.GuestSession.HostInventories;
        GuestHostInventoryEntry target = list.Find(e => e != null && e.HostSteamId == hostSteamId);
        if (target == null)
        {
            target = new GuestHostInventoryEntry { HostSteamId = hostSteamId };
            list.Add(target);
        }
        target.DataIndices = indices;
    }

    public int GetGuestCarryHomeRemaining()
    {
        GuestSessionData gs = EnsureGuestSessionData();
        RefreshCarryHomeResetIfNeeded(gs);
        return Mathf.Clamp(GUEST_CARRY_HOME_SLOTS - gs.CarryHomeUsedSlots, 0, GUEST_CARRY_HOME_SLOTS);
    }

    public bool TryAddGuestCarryHome(BuildObjectData data)
    {
        if (data == null) return false;
        GuestSessionData gs = EnsureGuestSessionData();
        RefreshCarryHomeResetIfNeeded(gs);
        if (GetGuestCarryHomeCapacity() <= 0) return false;

        gs.CarryHomePendingDataIndices.Add(data.DataIndex);
        gs.CarryHomeUsedSlots++;
        return true;
    }

    /// <summary>自分の通常インベントリの空きも予約した、持ち帰り可能な個数。</summary>
    public int GetGuestCarryHomeCapacity()
    {
        GuestSessionData gs = EnsureGuestSessionData();
        RefreshCarryHomeResetIfNeeded(gs);
        int pending = gs.CarryHomePendingDataIndices?.Count ?? 0;
        int free = _buildInventory != null ? Math.Max(0, _buildInventory.FreeSlotCount - pending) : 0;
        return Math.Min(GetGuestCarryHomeRemaining(), free);
    }

    GuestSessionData EnsureGuestSessionData()
    {
        _currentSaveData ??= new SaveData();
        _currentSaveData.GuestSession ??= new GuestSessionData();
        return _currentSaveData.GuestSession;
    }

    void RefreshCarryHomeResetIfNeeded(GuestSessionData gs)
    {
        ShopManager shop = ShopManager.Instance;
        if (shop == null) return;

        long nowUnix = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (gs.CarryHomeLastResetTimestamp <= 0)
        {
            gs.CarryHomeLastResetTimestamp = nowUnix;
            return;
        }

        System.DateTime lastReset =
            System.DateTimeOffset.FromUnixTimeSeconds(gs.CarryHomeLastResetTimestamp).LocalDateTime;
        if (System.DateTime.Now >= shop.GetNextRefreshTimeAfterPublic(lastReset))
        {
            gs.CarryHomeUsedSlots = 0;
            gs.CarryHomeLastResetTimestamp = nowUnix;
        }
    }

    /// <summary>
    /// ゲスト持ち帰り書き戻し: チップ＋「持ち帰り枠の保留アイテムを自分の通常インベントリへマージ」した結果を保存する。
    /// ホスト惑星の配置物・NPC・ショップ在庫・ホスト惑星専用枠は書かない。
    /// </summary>
    void WriteGuestCarryOverToCurrentSaveData()
    {
        _currentSaveData.StarChip = _characterData.StarChip;
        _currentSaveData.SaveTimestamp = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        GuestSessionData gs = _currentSaveData.GuestSession;
        if (gs != null && gs.CarryHomePendingDataIndices != null && _buildInventory != null)
        {
            for (int i = gs.CarryHomePendingDataIndices.Count - 1; i >= 0; i--)
            {
                int dataIndex = gs.CarryHomePendingDataIndices[i];
                BuildObjectData data = GetBuildDataByDataIndex(dataIndex);
                if (data != null && _buildInventory.TryAdd(data))
                    gs.CarryHomePendingDataIndices.RemoveAt(i);
            }
        }

        if (_buildInventory != null && _buildInventory.BuildObjList != null)
        {
            _currentSaveData.InventorySize = _buildInventory.BuildObjList.Count;
            _currentSaveData.InventoryDataIndices = BuildInventoryDataIndices();
        }
    }

    public UniTask SaveGuestChipsAsync()
    {
        // 切断時には同じスロットへ同期保存する。非同期の古いスナップショットが
        // 後からそれを置換しないよう、ゲスト書き戻しはメインスレッド内で完了させる。
        // 通常のフルセーブはゲスト参加前に待機済みで、参加中は受け付けない。
        SaveGuestChipsImmediate();
        return UniTask.CompletedTask;
    }

    /// <summary>
    /// SaveGuestChipsAsync の同期版。OnApplicationQuit 等、await できない箇所専用。
    /// </summary>
    public void SaveGuestChipsImmediate()
    {
        if (!SpaceCasino.Network.MultiplayerSession.IsGuest) return;
        if (_currentSaveData == null || _characterData == null) return;
        if (IsSlotWriteSuppressed) return;

        WriteGuestCarryOverToCurrentSaveData();
        SaveFileManager.Save(_currentSaveData, _config?.CurrentSlot ?? 1);
    }

    /// <summary>
    /// <see cref="SaveAsync"/> の別名。戻り値の意味も同じで、失敗しても例外は投げない。
    /// </summary>
    public UniTask<bool> SaveImmediateAsync()
    {
        return SaveAsync();
    }

    public bool SlotExists(int slotNumber)
    {
        return SaveFileManager.SlotExists(slotNumber);
    }

    /// <summary>
    /// そのスロットに「遊べる可能性のあるデータ」が残っているか。
    /// 本体が消えてバックアップ世代だけ残っている状態も true になる。
    /// </summary>
    public bool SlotHasData(int slotNumber)
    {
        return SaveFileManager.SlotExists(slotNumber) || SaveFileManager.HasAnyBackup(slotNumber);
    }

    public void DeleteSlot(int slotNumber)
    {
        SaveFileManager.DeleteSlot(slotNumber);

        // ⚠️ ここでしか ++ しない。物語の進行度の背景走査が「自分の一覧が古くないか」を
        //    見分ける唯一の手がかりで、書き忘れると世代チェックが常に真になり、
        //    消したスロットの段階がタイトルに復活する
        SlotStateGeneration++;

        // ⚠️ いま掴んでいるスロットを消したら、次のロードまで書き込みを全部止めること。
        //    止めないと、終了時セーブ（OnApplicationQuit の同期セーブ）がメモリ上の状態を
        //    書き戻して、消したはずのセーブがファイルとして復活する。
        if (slotNumber == GetCurrentSlot())
        {
            IsCurrentSlotDeleted = true;
            Debug.LogWarning(
                $"[SaveManager] 現在読み込み中のスロット {slotNumber} が削除されました。" +
                "次のロードまでこのスロットへの保存を停止します");
        }
    }

    public int GetCurrentSlot()
    {
        return _config?.CurrentSlot ?? 1;
    }

    /// <summary>前回遊んだスロット番号（config.dat に記録されている値）。</summary>
    public int GetLastPlayedSlot()
    {
        return _config?.LastPlayedSlot ?? 1;
    }

    /// <summary>
    /// 起動時にどのスロットを読むかを決める。<see cref="InitializeAsync"/> の後に呼ぶこと。
    ///
    /// 戻り値 0 は「遊べるセーブが1つも無い」＝タイトル背景用のセッションで起動する合図。
    ///
    /// ⚠️ 本体を読んで最新のものを選ぶことはしない。5スロット分の復号・展開が起動時間に
    ///    そのまま乗るためで、代わりに config.dat の LastPlayedSlot を正とする。
    ///    その値が使えないとき（プレイヤーが選択画面で消した等）だけ、残っている中で
    ///    番号の小さいものへ落とす。
    /// </summary>
    public int ResolveBootSlot()
    {
        int lastPlayed = GetLastPlayedSlot();
        if (lastPlayed >= 1 && lastPlayed <= SaveSystemConfig.MAX_SAVE_SLOTS && SlotHasData(lastPlayed))
            return lastPlayed;

        for (int slot = 1; slot <= SaveSystemConfig.MAX_SAVE_SLOTS; slot++)
        {
            if (SlotHasData(slot)) return slot;
        }

        return 0;
    }

    /// <summary>
    /// 全スロットの概要を読み出す。スロット選択画面が開くたびに呼ぶ。
    ///
    /// ⚠️ 結果をキャッシュして使い回すのは呼び出し側の責任。セーブや削除のあとは必ず取り直すこと。
    /// </summary>
    public async UniTask<List<SaveSlotInfo>> LoadAllSlotInfosAsync()
    {
        var result = new List<SaveSlotInfo>(SaveSystemConfig.MAX_SAVE_SLOTS);

        // ⚠️ 飛行中のスロット保存を先に枯らすこと。書き込みの File.Replace と読み出しが
        //    並走すると「本体が一瞬存在しない」に当たり、生きているセーブが
        //    空きスロットとして一覧に出る。
        UniTaskCompletionSource pendingWrite = _slotWriteTail;
        if (pendingWrite != null)
        {
            try { await pendingWrite.Task; }
            catch { /* 失敗は書き込み側でログ済み。一覧の作成は続行する */ }
        }

        for (int slot = 1; slot <= SaveSystemConfig.MAX_SAVE_SLOTS; slot++)
        {
            result.Add(await SaveFileManager.LoadSlotInfoAsync(slot));
        }

        return result;
    }

    /// <summary>
    /// ロードしたセーブのうち、カタログから引けなくなった参照を控える。
    /// インベントリ側は <see cref="RestoreInventory"/> が復元しながら控えるため、ここでは空にするだけ。
    /// </summary>
    void CaptureUnresolvedReferences(SaveData saveData)
    {
        _unresolvedPlacedObjects.Clear();
        _unresolvedIndoorPlacedObjects.Clear();
        _unresolvedInventorySlots.Clear();

        if (saveData == null) return;

        // ⚠️ 屋外と屋内の両方を通すこと。屋内（家の中）の配置物も同じ
        //    PlanetCtrl.RestorePlacedObjects で復元され、同じ条件で読み飛ばされる。
        //    片方だけ控えると、引けなくなった屋内の家具が次の保存で静かに消える。
        CaptureUnresolvedPlacedObjects(saveData.PlacedObjects, _unresolvedPlacedObjects, "屋外");
        CaptureUnresolvedPlacedObjects(saveData.IndoorPlacedObjects, _unresolvedIndoorPlacedObjects, "屋内");
    }

    /// <summary>
    /// カタログから引けなくなった配置物を控える。
    /// ⚠️ 判定は PlanetCtrl.RestorePlacedObjects の読み飛ばし条件と揃えること。
    ///    ずれると「復元もされず控えもされない」＝静かに消えるデータが生まれる。
    /// </summary>
    void CaptureUnresolvedPlacedObjects(
        List<PlacedObjectSaveData> source, List<PlacedObjectSaveData> destination, string label)
    {
        if (source == null) return;

        foreach (PlacedObjectSaveData placed in source)
        {
            if (placed == null) continue;

            BuildObjectData buildData = GetBuildDataByDataIndex(placed.DataIndex);
            if (buildData == null || buildData.BuildObjPrefab == null)
                destination.Add(placed);
        }

        if (destination.Count > 0)
        {
            Debug.LogWarning(
                $"[SaveManager] カタログから引けない{label}の配置物が {destination.Count} 件あります。" +
                "惑星には出しませんが、セーブデータには残します");
        }
    }

    /// <summary>
    /// インベントリの中身を DataIndex の列に変換する。
    /// 復元できなかった枠は、まだ空のままなら元の DataIndex を書き戻して残す。
    /// </summary>
    List<int> BuildInventoryDataIndices()
    {
        var indices = new List<int>(_buildInventory.BuildObjList.Count);
        foreach (BuildObjectData item in _buildInventory.BuildObjList)
            indices.Add(item != null ? item.DataIndex : -1);

        for (int i = _unresolvedInventorySlots.Count - 1; i >= 0; i--)
        {
            (int slot, int dataIndex) = _unresolvedInventorySlots[i];

            // 枠が消えた／別のアイテムが入った場合は控えを捨てる。
            // 残しておくと、その枠が再び空いたときに消えたはずのアイテムが復活する。
            if (slot < 0 || slot >= indices.Count || indices[slot] != -1)
            {
                _unresolvedInventorySlots.RemoveAt(i);
                continue;
            }

            indices[slot] = dataIndex;
        }

        return indices;
    }

    private void RestoreInventory(SaveData saveData)
    {
        _buildInventory.BuildObjList.Clear();
        _unresolvedInventorySlots.Clear();

        // InventorySize と InventoryDataIndices.Count は常に一緒に書き出しているので普通は一致する。
        // 食い違ったセーブを掴んだときは「長い方」に合わせること。
        // ⚠️ 短い方に合わせると、範囲外では落ちなくなる代わりに溢れた所持品が黙って消え、
        //    次の保存でその欠落が確定する。落とさないことより、消さないことを優先する。
        int inventorySize = Mathf.Max(saveData.InventorySize, saveData.InventoryDataIndices.Count);

        if (saveData.InventorySize != saveData.InventoryDataIndices.Count)
        {
            Debug.LogError(
                $"[SaveManager] セーブのインベントリ情報が食い違っています " +
                $"(InventorySize={saveData.InventorySize} / 要素数={saveData.InventoryDataIndices.Count})。" +
                $"所持品を失わないよう {inventorySize} 枠で復元します");
        }

        for (int i = 0; i < inventorySize; i++)
        {
            _buildInventory.BuildObjList.Add(null);
        }

        for (int i = 0; i < saveData.InventoryDataIndices.Count; i++)
        {
            int dataIndex = saveData.InventoryDataIndices[i];

            if (dataIndex == -1)
            {
                _buildInventory.BuildObjList[i] = null;
            }
            else if (_buildDataBaseLookup.TryGetValue(dataIndex, out BuildObjectData buildData))
            {
                _buildInventory.BuildObjList[i] = buildData;
            }
            else
            {
                // カタログから消えたアイテム。枠は空で見せるが、セーブには DataIndex を残す
                _buildInventory.BuildObjList[i] = null;
                _unresolvedInventorySlots.Add((i, dataIndex));
            }
        }

        if (_unresolvedInventorySlots.Count > 0)
        {
            Debug.LogWarning(
                $"[SaveManager] カタログから引けない所持品が {_unresolvedInventorySlots.Count} 件あります。" +
                "枠は空で表示しますが、セーブデータには残します");
        }
    }

    public void SetPlanetCtrl(PlanetCtrl planetCtrl)
    {
        _planetCtrl = planetCtrl;
    }

    public PlanetCtrl GetPlanetCtrl() => _planetCtrl;

    /// <summary>
    /// これまでに到達したホーム惑星の緑化段階の最大値。
    /// セーブがまだロードされていないときは 0 を返す。
    /// </summary>
    public int MaxReachedGrowthStage => _currentSaveData?.MaxReachedGrowthStage ?? 0;

    /// <summary>故郷の世界情報。ゲストの受信データはこのイベントから保存しない。</summary>
    public event Action OnRabbitHomeworldStateChanged;
    public event Action OnRabbitHomeworldLoaded;

    public int GetRabbitHomeworldQuestState(int questId, bool snagon = false) =>
        (int)SpaceCasino.RabbitHomeworld.RabbitHomeworldRules.GetState(
            snagon ? _currentSaveData?.SnagonHomeworldQuestStates : _currentSaveData?.RabbitHomeworldQuestStates, questId);

    public long GetRabbitHomeworldRespawnUnix(int slotId, bool snagon = false) => slotId switch
    {
        0 or 1 when snagon => _currentSaveData?.SnagonHomeworldTravelerRespawnUnix is { Length: 2 } times ? times[slotId] : 0L,
        0 => _currentSaveData?.RabbitHomeworldTraveler0RespawnUnix ?? 0L,
        1 => _currentSaveData?.RabbitHomeworldTraveler1RespawnUnix ?? 0L,
        _ => long.MaxValue,
    };

    public bool CanWriteRabbitHomeworld => _currentSaveData != null && IsLoadCompleted &&
        !IsSlotWriteSuppressed && !SpaceCasino.Network.MultiplayerSession.IsGuest;

    public bool TryAdvanceRabbitHomeworldQuest(int questId, int nextState, bool snagon = false)
    {
        if (!CanWriteRabbitHomeworld || questId < 0 || questId >= 3) return false;
        var current = (SpaceCasino.RabbitHomeworld.RabbitQuestState)GetRabbitHomeworldQuestState(questId, snagon);
        if (!SpaceCasino.RabbitHomeworld.RabbitHomeworldRules.CanAdvance(current,
                (SpaceCasino.RabbitHomeworld.RabbitQuestState)nextState)) return false;
        var states = snagon ? (_currentSaveData.SnagonHomeworldQuestStates ??= new List<int>()) :
            (_currentSaveData.RabbitHomeworldQuestStates ??= new List<int>());
        while (states.Count < 3) states.Add(0);
        states[questId] = nextState;
        MarkDirty();
        OnRabbitHomeworldStateChanged?.Invoke();
        return true;
    }

    public bool TrySetRabbitHomeworldRespawnUnix(int slotId, long unixSeconds, bool snagon = false)
    {
        if (!CanWriteRabbitHomeworld || slotId < 0 || slotId >= 2 || unixSeconds < 0) return false;
        if (snagon)
        {
            if (_currentSaveData.SnagonHomeworldTravelerRespawnUnix is not { Length: 2 })
                _currentSaveData.SnagonHomeworldTravelerRespawnUnix = new long[2];
            _currentSaveData.SnagonHomeworldTravelerRespawnUnix[slotId] = unixSeconds;
        }
        else if (slotId == 0) _currentSaveData.RabbitHomeworldTraveler0RespawnUnix = unixSeconds;
        else _currentSaveData.RabbitHomeworldTraveler1RespawnUnix = unixSeconds;
        MarkDirty();
        OnRabbitHomeworldStateChanged?.Invoke();
        return true;
    }

    /// <summary>シーン初期配置分の緑化ポイント（段階判定から除外される基準値）。</summary>
    public int GreenPointBaseline => _currentSaveData?.GreenPointBaseline ?? 0;

    /// <summary>
    /// 漂流スターチップの状態をセーブに記録してよいセッションか。
    ///
    /// ⚠️ <see cref="IsLoadCompleted"/> だけでは足りない。読めなかったセーブ・タイトル用の
    ///    見せかけセッション・削除済みスロットでは書き込みが全部止まっているので、
    ///    そこで塊を出すと「拾ったのに次の起動で戻っている」ことになる。
    ///    マルチプレイのゲスト滞在中はホストの惑星に居るので同じく対象外。
    /// </summary>
    public bool CanTrackStarChipDrift =>
        _currentSaveData != null
        && IsLoadCompleted
        && !IsSlotWriteSuppressed
        && !SpaceCasino.Network.MultiplayerSession.IsGuest;

    /// <summary>いま空を漂っているスターチップの塊の額。0 なら漂流中の塊は無い。</summary>
    public int DriftingStarChipAmount => _currentSaveData?.DriftingStarChipAmount ?? 0;

    /// <summary>次に塊を出す時刻（UTC の Unix 秒）。0 なら未定。</summary>
    public long StarChipDriftNextSpawnUnix => _currentSaveData?.StarChipDriftNextSpawnUnix ?? 0L;

    /// <summary>
    /// 漂流スターチップの状態を書き込む。書き込みが止まっているセッションでは何もしない。
    /// </summary>
    /// <param name="amount">漂流中の塊の額。拾った直後は 0 を渡す。</param>
    /// <param name="nextSpawnUnixSec">次に出す時刻（UTC の Unix 秒）。</param>
    public void SetStarChipDriftState(int amount, long nextSpawnUnixSec)
    {
        if (!CanTrackStarChipDrift) return;

        _currentSaveData.DriftingStarChipAmount = Mathf.Max(0, amount);
        _currentSaveData.StarChipDriftNextSpawnUnix = nextSpawnUnixSec;
        MarkDirty();
    }

    // ---------------------------------------------------------------
    // 物語の進行（気づきの段階と消化済みの行）
    // ---------------------------------------------------------------

    /// <summary>
    /// 物語の進行を記録してよいセッションか。
    ///
    /// ⚠️ <see cref="IsLoadCompleted"/> だけでは足りない。読めなかったセーブ・タイトル用の
    ///    見せかけセッション・削除済みスロット・マルチプレイのゲスト滞在中は書き込みが
    ///    全部止まっているので、そこで吹き出しを出すと消化が記録されず、
    ///    同じ行が何度でも出続ける。
    /// </summary>
    public bool CanTrackStoryProgress =>
        _currentSaveData != null
        && IsLoadCompleted
        && !IsSlotWriteSuppressed
        && !SpaceCasino.Network.MultiplayerSession.IsGuest;

    /// <summary>
    /// いま到達している気づきの段階（1〜4）。
    /// ⚠️ Clamp を外さないこと。「?? 1」は <c>_currentSaveData</c> が null のときしか効かず、
    ///    実体はあって中身が範囲外、という状態を救えない。
    ///    （2026-08-19 実測では v6 セーブは 1 で返るので現状は素通りする。理由は SaveData 側の注記）
    /// </summary>
    public int StoryStageIndex => Mathf.Clamp(_currentSaveData?.StoryStageIndex ?? 1, 1, 4);

    /// <summary>すでに出した行のキー（改行区切り・出した順）。</summary>
    public string StoryShownKeys => _currentSaveData?.StoryShownKeys ?? string.Empty;

    internal object StorySaveIdentity => _currentSaveData;
    internal double StoryPlayTime => (_currentSaveData?.PlayTimeSeconds ?? 0L) + (double)_playTimeAccumulator;
    internal double? LastStoryCapturePlayTime => _currentSaveData?.LastStoryCapturePlayTime;
    internal double? StoryStage3CompletedPlayTime => _currentSaveData?.StoryStage3CompletedPlayTime;
    internal int? EndingBroadcastLinesShown => _currentSaveData?.EndingBroadcastLinesShown;

    internal void RecordStoryCaptureTime()
    {
        if (!CanTrackStoryProgress) return;
        _currentSaveData.LastStoryCapturePlayTime = StoryPlayTime;
        MarkDirty();
    }

    internal void RecordStoryStage3Completion()
    {
        if (!CanTrackStoryProgress || _currentSaveData.StoryStage3CompletedPlayTime.HasValue) return;
        _currentSaveData.StoryStage3CompletedPlayTime = StoryPlayTime;
        MarkDirty();
    }

    internal void SetEndingBroadcastProgress(int linesShown, bool enterAfterEnding)
    {
        if (!CanTrackStoryProgress) return;
        _currentSaveData.EndingBroadcastLinesShown = linesShown;
        if (enterAfterEnding)
        {
            _currentSaveData.StoryStageIndex = 4;
            NoteStoryStageReached(4);
        }

        MarkDirty();
    }

    /// <summary>
    /// 物語の進行を書き込む。書き込みが止まっているセッションでは何もしない。
    /// ⚠️ SaveAsync は叩かない。1行出すたびにディスクへ書かず、
    ///    <see cref="MarkDirty"/> 経由で 180 秒のオートセーブに乗せる。
    /// </summary>
    public void SetStoryProgress(int stageIndex, string shownKeys)
    {
        if (!CanTrackStoryProgress) return;

        _currentSaveData.StoryStageIndex = Mathf.Clamp(stageIndex, 1, 4);
        _currentSaveData.StoryShownKeys = shownKeys ?? string.Empty;
        MarkDirty();
    }

    // ---------------------------------------------------------------
    // NPC会話の既読進捗
    // ---------------------------------------------------------------

    /// <summary>
    /// NPC会話の既読状態を現在のセーブへ記録できるか。
    /// ゲスト、ロード未完了、書き込み停止中はセッション内のメモリ管理へ切り替える。
    /// </summary>
    public bool CanTrackNpcDialogueProgress =>
        _currentSaveData != null
        && IsLoadCompleted
        && !IsSlotWriteSuppressed
        && !SpaceCasino.Network.MultiplayerSession.IsGuest;

    /// <summary>表示済みNPC会話の開始ID（改行区切り・表示順）。</summary>
    public string NpcDialogueShownStartIds =>
        _currentSaveData?.NpcDialogueShownStartIds ?? string.Empty;

    /// <summary>
    /// NPC会話の既読状態を書き込む。即時保存はせず、通常のオートセーブへ相乗りする。
    /// </summary>
    public void SetNpcDialogueProgress(string shownStartIds)
    {
        if (!CanTrackNpcDialogueProgress) return;

        string normalized = shownStartIds ?? string.Empty;
        if (_currentSaveData.NpcDialogueShownStartIds == normalized) return;

        _currentSaveData.NpcDialogueShownStartIds = normalized;
        MarkDirty();
    }

    /// <summary>
    /// タイトル画面の進行度。<b>存在するスロットの StoryStageIndex の最大値。</b>
    /// スロットが1つも無ければ 0（タイトルは 0 を段階1として扱う）。
    ///
    /// ⚠️ 権威ではない。進行の判定は必ず <see cref="StoryStageIndex"/>（現在のスロット）で行う。
    /// </summary>
    public int StoryTitleStage { get; private set; }

    /// <summary>タイトルはこれが true になるまで吹き出しを出さない。</summary>
    public bool IsStoryTitleStageReady { get; private set; }

    /// <summary>
    /// スロットの構成が変わった回数。
    /// 背景走査が「古いスナップショットで上書きしていないか」を見分けるためだけに使う。
    /// ⚠️ ++ するのは <see cref="DeleteSlot"/> の中だけ。書き忘れると値が初期値のまま動かず、
    ///    世代チェックが常に真＝何もしないのと同じになる。
    /// </summary>
    public int SlotStateGeneration { get; private set; }

    /// <summary>起動時の背景走査を始めたか。1セッションに1回だけに縛る。</summary>
    bool _storyTitleScanStarted;

    /// <summary>
    /// 段階に到達したことを知らせる。<b>上げるだけ。</b>
    /// 現在のスロットの段階が上がったときと、起動時の種まきから呼ぶ。
    /// </summary>
    public void NoteStoryStageReached(int stage)
    {
        int clamped = Mathf.Clamp(stage, 0, 4);
        if (clamped > StoryTitleStage) StoryTitleStage = clamped;
    }

    /// <summary>
    /// 走査済みのスロット一覧から進行度を取り直す。
    /// <b>allowLower が true のときだけ「下げられる」。</b>
    ///
    /// ⚠️ 自分でファイルを読まないこと。スロット選択画面と削除フローは既に
    ///    <see cref="LoadAllSlotInfosAsync"/> を呼んでいるので、その一覧を渡せば追加の I/O はゼロ。
    /// ⚠️ 下げてよいのは削除の直後だけ。他の経路を単純代入にすると、走査中に上がった段階が巻き戻る。
    /// </summary>
    public void NoteSlotInfos(IReadOnlyList<SaveSlotInfo> infos, bool allowLower)
    {
        int max = 0;

        if (infos != null)
        {
            for (int i = 0; i < infos.Count; i++)
            {
                SaveSlotInfo info = infos[i];
                if (info == null) continue;
                if (info.StoryStageIndex > max) max = info.StoryStageIndex;
            }
        }

        StoryTitleStage = allowLower ? Mathf.Clamp(max, 0, 4) : Mathf.Max(StoryTitleStage, max);
        IsStoryTitleStageReady = true;
    }

    /// <summary>
    /// 全スロットを走査して進行度を取り直す。1セッションに1回だけ、背景で呼ぶ。
    ///
    /// ⚠️ 起動のクリティカルパスに乗せないこと。<c>await</c> せず <c>Forget()</c> で投げること。
    ///    <see cref="ResolveBootSlot"/> の但し書き（5スロット分の復号を起動時間に乗せない）に
    ///    抵触しないのは、これが「読むスロットが決まってロードも終わったあと」に走り、
    ///    誰も完了を待たないからである。
    /// ⚠️ 走査中にスロットが消えていたら結果を丸ごと捨てる。捨てないと、削除で正しく下がった値を
    ///    削除より前に読み始めた古い一覧が Max マージで復活させる（allowLower では区別できない）。
    /// </summary>
    public async UniTask RefreshStoryTitleStageAsync()
    {
        // ⚠️ このガードは必須。差し込み先の LoadCoreAsync は起動時だけでなく
        //    スロット切替・撮影ツールの再ロードでも通るので、無いと切り替えのたびに
        //    5スロット分の復号が積み増しになる
        if (_storyTitleScanStarted) return;
        _storyTitleScanStarted = true;

        int generation = SlotStateGeneration;

        List<SaveSlotInfo> infos = await LoadAllSlotInfosAsync();

        if (generation != SlotStateGeneration)
        {
            // 走査のあいだにスロットが消えた。この一覧は既に古い
            return;
        }

        NoteSlotInfos(infos, allowLower: false);
    }

    /// <summary>
    /// 緑化段階に到達したことを記録する。過去の最大値より小さい値は無視する。
    /// マルチプレイのゲスト滞在中はホストの惑星に居るため記録しない。
    /// </summary>
    /// <returns>記録によって最大値が更新されたら true</returns>
    public bool ReportGrowthStageReached(int stageIndex)
    {
        if (_currentSaveData == null) return false;
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return false;
        if (stageIndex <= _currentSaveData.MaxReachedGrowthStage) return false;

        _currentSaveData.MaxReachedGrowthStage = stageIndex;
        MarkDirty();
        OnRabbitHomeworldStateChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// 指定した緑化段階の到達報酬を受け取り済みかどうか。
    /// </summary>
    public bool HasClaimedGrowthReward(int stageIndex)
    {
        if (_currentSaveData?.ClaimedGrowthRewardStages == null) return false;
        return _currentSaveData.ClaimedGrowthRewardStages.Contains(stageIndex);
    }

    /// <summary>
    /// 指定した緑化段階の到達報酬を受け取り済みとして記録する。
    /// マルチプレイのゲスト滞在中は記録しない。
    /// </summary>
    public void MarkGrowthRewardClaimed(int stageIndex)
    {
        if (_currentSaveData == null) return;
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return;

        _currentSaveData.ClaimedGrowthRewardStages ??= new List<int>();
        if (_currentSaveData.ClaimedGrowthRewardStages.Contains(stageIndex)) return;

        _currentSaveData.ClaimedGrowthRewardStages.Add(stageIndex);
        MarkDirty();
    }

    /// <summary>
    /// 指定した配布イベントを受け取り済みかどうか。
    /// </summary>
    public bool IsGiftClaimed(int giftId)
    {
        if (_currentSaveData?.ClaimedGiftIds == null) return false;
        return _currentSaveData.ClaimedGiftIds.Contains(giftId);
    }

    /// <summary>
    /// 指定した配布イベントを受け取り済みとして記録する。
    /// マルチプレイのゲスト滞在中は記録しない（ゲストのセーブは書き出されないため）。
    /// </summary>
    public void MarkGiftClaimed(int giftId)
    {
        if (_currentSaveData == null) return;
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return;

        _currentSaveData.ClaimedGiftIds ??= new List<int>();
        if (_currentSaveData.ClaimedGiftIds.Contains(giftId)) return;

        _currentSaveData.ClaimedGiftIds.Add(giftId);
        MarkDirty();
    }

    /// <summary>
    /// 家のミニゲームのハイスコア。未記録・セーブ未ロードなら 0。
    /// </summary>
    public int GetMiniGameBestScore(int gameId)
    {
        List<int> pairs = _currentSaveData?.MiniGameBestScores;
        if (pairs == null) return 0;

        // ⚠️ 末尾が半端（奇数個）でも読み飛ばせるよう、対で取れる範囲までしか見ない
        for (int i = 0; i + 1 < pairs.Count; i += 2)
        {
            if (pairs[i] == gameId) return pairs[i + 1];
        }
        return 0;
    }

    /// <summary>
    /// ハイスコアを更新する。更新した（＝新記録だった）ときだけ true。
    /// マルチプレイのゲスト滞在中は記録しない（ゲストのセーブは書き出されないため）。
    /// </summary>
    public bool TryUpdateMiniGameBestScore(int gameId, int score)
    {
        if (_currentSaveData == null) return false;
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return false;

        _currentSaveData.MiniGameBestScores ??= new List<int>();
        List<int> pairs = _currentSaveData.MiniGameBestScores;

        for (int i = 0; i + 1 < pairs.Count; i += 2)
        {
            if (pairs[i] != gameId) continue;
            if (pairs[i + 1] >= score) return false;

            pairs[i + 1] = score;
            MarkDirty();
            return true;
        }

        // ⚠️ 末尾が半端なまま追記すると以後の対がすべてずれる。先に切り落とす
        if (pairs.Count % 2 != 0) pairs.RemoveAt(pairs.Count - 1);

        pairs.Add(gameId);
        pairs.Add(score);
        MarkDirty();
        return true;
    }

    /// <summary>ミニゲームのトロフィーを受け取り済みか。セーブ未ロードなら false。</summary>
    public bool IsMiniGameTrophyClaimed(int trophyId)
    {
        if (_currentSaveData?.ClaimedMiniGameTrophyIds == null) return false;
        return _currentSaveData.ClaimedMiniGameTrophyIds.Contains(trophyId);
    }

    /// <summary>
    /// ミニゲームのトロフィーを受け取り済みとして記録する。
    /// マルチプレイのゲスト滞在中は記録しない（<see cref="MarkGiftClaimed"/> と同じ理由）。
    /// </summary>
    public void MarkMiniGameTrophyClaimed(int trophyId)
    {
        if (_currentSaveData == null) return;
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return;

        _currentSaveData.ClaimedMiniGameTrophyIds ??= new List<int>();
        if (_currentSaveData.ClaimedMiniGameTrophyIds.Contains(trophyId)) return;

        _currentSaveData.ClaimedMiniGameTrophyIds.Add(trophyId);
        MarkDirty();
    }

    /// <summary>
    /// 家の屋内に置かれている建築物のセーブデータを返す（復元用）。
    /// まだ何も置かれていない・セーブ未ロードのときは null。
    /// </summary>
    public List<PlacedObjectSaveData> GetIndoorPlacedObjects() => _currentSaveData?.IndoorPlacedObjects;

    /// <summary>
    /// 家の屋内に置かれている建築物を集める役を登録する。
    /// <see cref="HouseInteriorCtrl"/> が自分の Start で呼ぶ。
    ///
    /// ⚠️ 屋内の惑星は <c>_isStaticPlanet = true</c> なので <see cref="SetPlanetCtrl"/> は通らない。
    ///    ここを経由しないと、屋内に置いた家具がセーブに一度も書かれない。
    /// </summary>
    public void SetHouseInterior(HouseInteriorCtrl interior)
    {
        _houseInterior = interior;
    }

    private HouseInteriorCtrl _houseInterior;

    /// <summary>
    /// 現在配置されている建築物の緑化ポイント合計を、待機せずその場で求める。
    /// 呼び出し側が PlanetCtrl の準備完了を保証していることが前提。
    /// </summary>
    private int CalculateGreenPointsImmediate()
    {
        if (_planetCtrl == null) return 0;

        GreenPointConfigSO config = _greenPointConfig;
        if (config == null)
        {
            if (!_hasWarnedMissingGreenPointConfig)
            {
                _hasWarnedMissingGreenPointConfig = true;
                Debug.LogWarning("[SaveManager] GreenPointConfig が未設定のため、既定値で緑化ポイントを算出します。");
            }
            config = GreenPointConfigSO.Fallback;
        }

        int total = 0;
        var markers = _planetCtrl.GetComponentsInChildren<PlacedObjectMarker>(false);
        foreach (var marker in markers)
        {
            BuildObjectData data = GetBuildDataByDataIndex(marker.DataIndex);
            if (data != null)
                total += config.CalculateGreenPoint(data);
        }
        return total;
    }

    /// <summary>
    /// 設置済み建築オブジェクトの緑化ポイント合計を求める（シーン初期配置分を含む総量）。
    /// 「素の惑星がいま何ptぶんか」を知りたいとき用。基準値の記録やデバッグ表示に使う。
    ///
    /// ⚠️ 惑星の緑化段階も NPC の出現条件も、こちらではなく
    ///    CalculateSelfBuiltGreenPoints（自分で建てた分）を使うこと。
    ///    総量で判定すると、シーン初期配置分だけで開始直後に高い段階へ到達してしまう。
    /// </summary>
    public async UniTask<int> CalculateTotalGreenPoints(CancellationToken token)
    {
        // _planetCtrl がセットされるまで待機
        await UniTask.WaitUntil(() => _planetCtrl != null, cancellationToken: token);
        // 建築オブジェクトの生成・復元が完了するまで待機
        await UniTask.WaitUntil(() => _planetCtrl.IsReady, cancellationToken: token);

        GreenPointConfigSO config = _greenPointConfig;
        if (config == null)
        {
            if (!_hasWarnedMissingGreenPointConfig)
            {
                _hasWarnedMissingGreenPointConfig = true;
                Debug.LogWarning("[SaveManager] GreenPointConfig が未設定のため、既定値で緑化ポイントを算出します。");
            }
            config = GreenPointConfigSO.Fallback;
        }

        int total = 0;
        var markers = _planetCtrl.GetComponentsInChildren<PlacedObjectMarker>(false);
        foreach (var marker in markers)
        {
            BuildObjectData data = GetBuildDataByDataIndex(marker.DataIndex);
            if (data != null)
                total += config.CalculateGreenPoint(data);
        }

        return total;
    }

    /// <summary>
    /// プレイヤーが自分で建てた分の緑化ポイントを求める。
    /// 総量からシーン初期配置分の基準値を引いた値。
    /// 惑星の緑化段階と NPC の出現条件は、どちらもこの値を入力に使う。
    /// 初期配置を撤去した場合に負にならないよう 0 でクランプする。
    /// </summary>
    public async UniTask<int> CalculateSelfBuiltGreenPoints(CancellationToken token)
    {
        int total = await CalculateTotalGreenPoints(token);
        int baseline = _currentSaveData?.GreenPointBaseline ?? 0;
        return Mathf.Max(0, total - baseline);
    }

    /// <summary>
    /// <see cref="CalculateSelfBuiltGreenPoints"/> の同期版。惑星の準備を待たず、いま登録されている配置物だけで数える。
    /// 起動時の地形生成が湖水面の初期水位を決めるために使う。
    /// ⚠️ PlanetCtrl.IsReady が立つ前に呼ぶと配置物が無いぶん少なく出る。呼ぶ側が IsReady を見ること。
    /// </summary>
    public int CalculateSelfBuiltGreenPointsImmediate()
    {
        int baseline = _currentSaveData?.GreenPointBaseline ?? 0;
        return Mathf.Max(0, CalculateGreenPointsImmediate() - baseline);
    }

    protected override void OnApplicationQuit()
    {
        // ⚠️ 最初に立てること。終了時の同期セーブ（本体ファイルへの直接上書き）と、
        //    チェーンに残っている非同期セーブ（一時ファイル→File.Replace）が同じ本体を
        //    取り合うと、古い内容の Replace が後着して終了時セーブを無言で消す。
        //    このフラグで、まだ書き始めていないチェーン分を降ろす。
        _isQuitting = true;

        // マルチプレイのゲスト: 専用枠を保存してから、持ち帰り枠とチップを書き戻す
        if (SpaceCasino.Network.MultiplayerSession.IsGuest)
        {
            try
            {
                CameraManager.Instance?.UICanvasCtrl?.FinalizeGuestSessionInventoryPublic();
                SaveGuestChipsImmediate();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SaveManager] 終了時のゲストセッション書き戻しに失敗: {ex.Message}");
            }
            base.OnApplicationQuit();
            return;
        }

        // ⚠️ IsLoadCompleted を必ず見ること。LoadCoreAsync は序盤で複数の経路からダーティを立てるのに、
        //    それを降ろす _isDirty = false はロードの終盤にある。立てる側は 惑星シードの新規発行／
        //    _characterData の Name・StarChip 代入（CharaSO のセッター）／採掘設定の代入
        //    （MiningSiteSO のセッター）／新規セーブの緑化基準値の記録。さらに _isDirty = false の
        //    「後」にも、ShopManager.LoadFromSaveData の在庫再抽選が MarkDirty を呼ぶ経路がある。
        //    そのあいだに終了されると、下の WriteRuntimeStateToCurrentSaveData が復元前の状態を
        //    スナップショットし、本体ファイルを同期上書きしてしまう。
        //
        //    ロード中の await は6箇所ある。復元がまだ済んでいない＝危険なのは次の3つ。
        //    セーブデータの読み出しから配置物の復元までは await が1つも無く、OnApplicationQuit は
        //    メインスレッドで走るためその区間には割り込めない。
        //      ・config.dat の書き込み待ち（EnqueueConfigWriteAsync）。チップ・インベントリ・配置物は
        //        復元済みだが、NPCレジストリとショップが未復元。プロセス最初のロードではどちらも
        //        空なので、捕獲済みNPC（＝採掘の収入源）とショップ在庫が消える。再ロードでは両者とも
        //        DontDestroyOnLoad で前回の内容が残るため、空ではなく「前に読んだスロットの内容」が書かれる。
        //      ・新規セーブ経路の 地形適用待ち。配置物がまだ未スキャン。
        //      ・新規セーブ経路の 既定植生の生成待ち。スキャンは済んでいるが草とクリスタルが未生成。
        //        ここで書くとスロットファイルが出来てしまい、次回起動の isNewSave が false になるため
        //        既定植生が二度と生成されない（草の無い惑星が残る）。
        //    残る3つ（飛行中セーブの待ち・セーブデータの読み出し・新規セーブの初回保存）は、その時点の
        //    _currentSaveData が前回ロード済みの完全な内容なので書いても壊れない。
        //    ⚠️ ただしシーン再ロード直後だけは前2つも危険側に回る。PlanetCtrl.Start が新しい空の惑星を
        //       SetPlanetCtrl で登録するため、GetPlacedObjectsData() が0件を返して前スロットの配置物を
        //       消す。「危険なのは3つだけ」を根拠にこのガードを緩めないこと。
        //
        // ⚠️ 窓が開くのは「起動時」と「シーンを再ロードする経路」だけ。ホーム↔カジノの往復は
        //    m_UseSingleScenePlanetTravel = 1 でシーンを再ロードせず、タイトル復帰も再ロードしない。
        //    再ロードは ReturnToTitleFromSession()（切断・ゲスト退出）と JoinFromInGameAsync()（招待受諾）
        //    の2経路で、TrySaveBeforeTransitionAsync を通らないのは前者だけ。
        // ⚠️ 下の else 側の条件と対になっている。片方だけ足すと見送りが記録されなくなる。
        // ⚠️ IsSlotWriteBlocked を必ず見ること。読めないセーブを掴んでもロードは最後まで進むので
        //    IsLoadCompleted は true になる。ここを外すと、終了のたびに空の状態が
        //    読めなかっただけのファイルへ上書きされる。
        // ⚠️ IsSlotWriteSuppressed で見ること。IsSlotWriteBlocked だけだと、
        //    タイトル背景用のセッション（見せるためだけの惑星）と、
        //    選択画面で今のスロットを消したあとの終了が素通りする。
        bool endingClockHasUnsavedTime = _playTimeAccumulator >= 1f &&
            LastStoryCapturePlayTime.HasValue && StoryStageIndex < 4;
        if ((_isDirty || endingClockHasUnsavedTime) &&
            _currentSaveData != null && IsLoadCompleted && !IsSlotWriteSuppressed)
        {
            try
            {
                WriteRuntimeStateToCurrentSaveData();
                int slot = _config?.CurrentSlot ?? 1;
                SaveFileManager.Save(_currentSaveData, slot);
                _isDirty = false;
                _autoSaveTimer = 0f;

                if (SaveSystemConfig.CurrentLogLevel >= SaveSystemConfig.LogLevel.Info)
                    Debug.Log("[SaveManager] Auto-saved on application quit.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SaveManager] Failed to auto-save on application quit: {ex.Message}");
            }
        }
        else if (_isDirty && _currentSaveData != null)
        {
            // ロード未完了中の終了。見送りは仕様（上のコメント参照）。
            //
            // ⚠️ 「立っていたダーティは次回起動で再導出される」とは限らない。惑星シードは
            //    再導出ではなく再抽選で、値が変われば保存済みの建築物が地中や空中へずれる
            //    （SaveData の PlanetSeed のコメント参照）。新規セーブではまだ何も建っていないので
            //    実害が無いだけである。既存セーブでシードが 0 のまま来る経路を作らないこと。
            // ⚠️ このログは Player.log にしか残らない。FeedbackLogBuffer は Error / Exception /
            //    Assert しか拾わないので、F8 のフィードバックには載らない（ノイズにもならない）。
            //    どこまで進んでいたかを切り分けられるよう、スロットとシード確定状況を添える。
            string skipReason =
                IsTitleShowcaseSession ? "タイトル背景用のセッションで保存対象が無いため"
                : IsCurrentSlotDeleted ? "このスロットが選択画面で削除されたため"
                : IsSlotWriteBlocked ? "セーブが読めず書き込みを止めているため"
                : "ロードが完了していないため";

            Debug.LogWarning(
                $"[SaveManager] スロット {_config?.CurrentSlot ?? 1} の{skipReason}、" +
                $"終了時セーブを見送りました。(seedReady={IsPlanetSeedReady})");
        }

        base.OnApplicationQuit();
    }

    void WriteRuntimeStateToCurrentSaveData()
    {
        _currentSaveData ??= new SaveData();
        _currentSaveData.SaveTimestamp = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // 積み上がったプレイ時間を秒単位で書き戻す。
        // ⚠️ 端数（1秒未満）は捨てずに持ち越すこと。捨てると、保存が頻繁なプレイほど
        //    切り捨てが積み重なってプレイ時間が実際より短くなる。
        if (_playTimeAccumulator >= 1f)
        {
            int whole = (int)_playTimeAccumulator;
            _currentSaveData.PlayTimeSeconds += whole;
            _playTimeAccumulator -= whole;
        }

        if (_characterData != null)
        {
            _currentSaveData.CharacterName = _characterData.Name;
            _currentSaveData.StarChip = _characterData.StarChip;
        }

        if (_miningSite != null)
        {
            _currentSaveData.Mining ??= new MiningSettingsData();
            // ⚠️ Mining.Automatic は書き戻さないこと。あれは旧「購入済み」の記録で、
            //    今の自動採掘（常時有効）を写すと全セーブが true になり返金判定が壊れる
            _currentSaveData.Mining.SpeedLevel = _miningSite.SpeedLevel;
        }

        if (_buildInventory != null && _buildInventory.BuildObjList != null)
        {
            _currentSaveData.InventorySize = _buildInventory.BuildObjList.Count;
            _currentSaveData.InventoryDataIndices = BuildInventoryDataIndices();
        }

        if (_planetCtrl != null)
        {
            List<PlacedObjectSaveData> placed = _planetCtrl.GetPlacedObjectsData();

            // 復元できなかった配置物を書き戻す。惑星には実体が無いので live 側とは重複しない
            if (_unresolvedPlacedObjects.Count > 0)
                placed.AddRange(_unresolvedPlacedObjects);

            _currentSaveData.PlacedObjects = placed;
        }

        // 家の屋内に置かれた建築物。屋外とは別のリストに書く（SaveData の注意書きを読むこと）。
        // ⚠️ 屋内の惑星が見つからないときは書き換えないこと。上書きすると、
        //    家をまだ設置していないセーブや復元前のタイミングで屋内の家具が消える。
        if (_houseInterior != null)
        {
            List<PlacedObjectSaveData> indoor = _houseInterior.CollectPlacedObjectsData();
            if (indoor != null)
            {
                // 復元できなかった配置物を書き戻す。屋内にも実体が無いので live 側とは重複しない
                if (_unresolvedIndoorPlacedObjects.Count > 0)
                    indoor.AddRange(_unresolvedIndoorPlacedObjects);

                _currentSaveData.IndoorPlacedObjects = indoor;
            }
        }

        // セーブ直前に、生存中NPCの体数・色を NpcRuntimeData へスナップショットする
        NpcSpawnManager.Instance?.WriteLiveInstancesToRuntimeData();

        if (NpcDataRegistry.Instance != null)
        {
            var registry = NpcDataRegistry.Instance.GetAllData();
            _currentSaveData.NpcRuntimeDataList = new List<NpcRuntimeData>(registry.Values);
        }

        if (_shopManager == null)
            _shopManager = FindAnyObjectByType<ShopManager>();

        if (_shopManager != null)
            _currentSaveData.Shop = _shopManager.CollectSaveData();
    }

    // ---------------------------------------------------------------
    // INpcSaveHandler アダプタ（SaveManager の内部クラス）
    // ---------------------------------------------------------------

    /// <summary>
    /// NpcDataRegistry と SaveManager のセーブシステムを繋ぐアダプタ。
    /// SaveManager.LoadAsync 内で NpcDataRegistry.SetSaveHandler に渡される。
    /// </summary>
    private class NpcSaveAdapter : INpcSaveHandler
    {
        private readonly SaveManager _saveManager;

        public NpcSaveAdapter(SaveManager saveManager)
        {
            _saveManager = saveManager;
        }

        public void SaveNpcDataAll(IReadOnlyDictionary<string, NpcRuntimeData> data)
        {
            // 実際の書き込みは SaveManager.SaveAsync が担う（NpcDataRegistry.OnDataChanged → Save() で呼ばれる）
            // ここでは _currentSaveData を直接更新して次回 SaveAsync に備える
            if (_saveManager._currentSaveData == null) return;
            _saveManager._currentSaveData.NpcRuntimeDataList = new List<NpcRuntimeData>(data.Values);
            _saveManager.MarkDirty();
        }

        public Dictionary<string, NpcRuntimeData> LoadNpcDataAll()
        {
            var result = new Dictionary<string, NpcRuntimeData>();
            var list = _saveManager._currentSaveData?.NpcRuntimeDataList;
            if (list == null) return result;

            foreach (var entry in list)
            {
                if (entry != null && !string.IsNullOrEmpty(entry.NpcId))
                    result[entry.NpcId] = entry;
            }
            return result;
        }
    }
}
