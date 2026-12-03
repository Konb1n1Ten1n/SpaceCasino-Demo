using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TextImport;
using UnityEngine;

namespace SpaceCasino.Story
{
    /// <summary>吹き出しを出す引き金。</summary>
    public enum StoryTriggerId
    {
        /// <summary>タイトル画面が出た。</summary>
        TitleShown = 0,

        /// <summary>タイトルからの降下が着地した。</summary>
        PlanetLanded = 1,

        /// <summary>NPC を捕獲した。</summary>
        NpcCaptured = 2,

        /// <summary>緑化段階が上がった。</summary>
        GrowthStageUp = 3,

        /// <summary>カジノ惑星へ着いた／ホーム惑星へ戻った。</summary>
        PlanetArrival = 4,
    }

    /// <summary>
    /// 物語の吹き出しを実際に出す係。HomeScene のキャンバス配下に1つ置く。
    ///
    /// <see cref="SpaceCasino.UI.TutorialQuestCtrl"/> と同じく static の受け口
    /// （<see cref="Notify"/>）を持つ。CaptureState のような UI を知らない層から
    /// 呼べるようにするためで、あちらから UIcanvasCtrl を探しに行かせない。
    /// </summary>
    public sealed partial class StoryDirector : MonoBehaviour
    {
        static StoryDirector s_Instance;

        UIcanvasCtrl _ui;
        StoryBubblePanel _bubble;
        StoryConfigSO _config;
        StoryTextTableSO _table;

        StoryProgress _progress;
        StorySelector _selector;
        System.Random _rng;

        bool _initialized;

        /// <summary>セーブの読込が終わって進行を載せ終えたか。</summary>
        bool _progressReady;

        /// <summary>ゲーム内で1本出す処理が走っているか。</summary>
        bool _isRunning;

        /// <summary>表示中に来た捕獲の保留。最大1件で、2件目以降は捨てる。</summary>
        bool _hasPendingCapture;

        /// <summary>直前に出し終えた時刻（unscaled）。クールダウンの起点。</summary>
        float _lastShownUnscaledTime = float.NegativeInfinity;

        /// <summary>初期化前に届いた TitleShown。初期化のときに消化する。</summary>
        bool _pendingTitleShown;
        bool _startupBubbleRunning;
        bool _startupBubbleDismissed;

        /// <summary>タイトルの待ち。新しい TitleShown が来たら必ず先に Cancel すること（T-27）。</summary>
        CancellationTokenSource _titleCts;

        /// <summary>
        /// 引き金を知らせる。受理されたら true。
        /// ⚠️ 呼び出し側で「1回だけ通知する」旗を持つときは、この戻り値で旗を立てること。
        ///    呼んだ時点で立てると、初期化前の1回で握り潰されて二度と出せなくなる。
        /// </summary>
        public static bool Notify(StoryTriggerId id)
        {
            if (s_Instance == null) return false;
            return s_Instance.HandleTrigger(id);
        }

        void OnEnable()
        {
            s_Instance = this;
        }

        void OnDisable()
        {
            // ⚠️ 自分が現役のときだけ落とすこと。シーン再読み込みで新しい実体が
            //    先に OnEnable を通っている場合、無条件に null を入れると新しい方を消してしまう。
            if (s_Instance == this) s_Instance = null;
        }

        void OnDestroy()
        {
            CancelTitleWait();
        }

        /// <summary>
        /// UIcanvasCtrl の初期化から1回だけ呼ぶ。
        /// ⚠️ パネルと設定は必ずここで受け取ること。StoryDirector 側に [SerializeField] で
        ///    持たせて二重参照にしない（配線の権威は UIcanvasCtrl 側の1箇所）。
        /// </summary>
        public void Initialize(
            UIcanvasCtrl ui, StoryBubblePanel bubble, StoryConfigSO config, StoryTextTableSO table)
        {
            _ui = ui;
            _bubble = bubble;
            _config = config;
            _table = table;

            if (_bubble != null) _bubble.SetConfig(_config);

            _progress = new StoryProgress(_table, _config);
            _selector = new StorySelector();

            // ⚠️ シードは固定しない。同じセーブでも並びが変わってよく、
            //    意味を守っているのは順序制約のほうである
            _rng = new System.Random();

            _initialized = true;

            LoadProgressAsync(this.GetCancellationTokenOnDestroy()).Forget();

            if (_pendingTitleShown)
            {
                _pendingTitleShown = false;
                BeginTitleSequence();
            }
        }

        async UniTaskVoid LoadProgressAsync(CancellationToken token)
        {
            try
            {
                SaveManager save = SaveManager.Instance;
                if (save == null) return;

                // セーブが載る前に読むと、既存セーブでも段階1・消化ゼロに見える
                await UniTask.WaitUntil(() => save.IsLoadCompleted, cancellationToken: token);

                _progress.LoadFromSave();
                _progressReady = true;
                WatchEndingAsync(token).Forget();
            }
            catch (OperationCanceledException)
            {
                // シーン破棄・アプリ終了
            }
        }

        // ------------------------------------------------------------------ //
        // 引き金
        // ------------------------------------------------------------------ //
        bool HandleTrigger(StoryTriggerId id)
        {
            if (id == StoryTriggerId.TitleShown)
            {
                if (!_initialized)
                {
                    // まだ配線が済んでいない。初期化のときに出す
                    _pendingTitleShown = true;
                    return true;
                }

                BeginTitleSequence();
                return true;
            }

            return HandleInGameTrigger(id);
        }

        bool HandleInGameTrigger(StoryTriggerId id)
        {
            if (!_initialized || !_progressReady) return false;
            if (_bubble == null || _table == null || _config == null) return false;

            SaveManager save = SaveManager.Instance;

            // ⚠️ 記録できないセッション（ゲスト・読めないセーブ・ロード未完了）では1本も出さない。
            //    出すと消化が記録されず、同じ行が何度でも出続ける（T-8）
            if (save == null || !save.CanTrackStoryProgress) return false;
            if (_endingBroadcastRunning ||
                (!SpaceCasino.Network.MultiplayerSession.IsActive && HasPendingEndingBroadcast(save)))
                return false;

            // タイトル周回中は出さない（タイトルは §5-3 の別経路）
            if (UIcanvasCtrl.IsTitleScreenActive) return false;

            if (_isRunning || _bubble.IsShowing)
            {
                // ⚠️ 表示中の吹き出しを打ち切って差し替えてはいけない。文を途中で切ると読めない
                if (id == StoryTriggerId.NpcCaptured && !_hasPendingCapture)
                {
                    _hasPendingCapture = true;
                    return true;
                }

                return false;
            }

            // ⚠️ 緑化テロップの最中は、捕獲以外を捨てる。
            //    捕獲は<b>ここで保留に積まない</b>——保留を消化するのは RunOneAsync の
            //    ループ末尾だけなので、走っていない状態で積むと消化する主体がいないまま残る。
            //    直後に来る GrowthStageUp がクールダウンで弾かれれば、次に別のトリガが
            //    来るまで無期限に居座り、その間の捕獲も「保留済み」として黙って捨てられる。
            //    捕獲は受理して RunOneAsync を起こし、テロップが引くのを中で待たせる。
            bool telopShowing = _ui != null && _ui.IsGrowthTelopShowing;

            // 捕獲だけはクールダウンを無視する。加害と語りが1対1で結びつく唯一の場面である
            if (id != StoryTriggerId.NpcCaptured && (telopShowing || IsInCooldown)) return false;

            RunOneAsync(id == StoryTriggerId.PlanetLanded, this.GetCancellationTokenOnDestroy()).Forget();
            return true;
        }

        bool IsInCooldown =>
            Time.unscaledTime - _lastShownUnscaledTime < _config.InGameCooldownSeconds;

        async UniTaskVoid RunOneAsync(bool startup, CancellationToken token)
        {
            _isRunning = true;
            _startupBubbleRunning = startup;
            _startupBubbleDismissed = false;

            try
            {
                // 保留は最大1件なので、このループは通常2周までしか回らない
                while (true)
                {
                    // ⚠️ 緑化テロップと重ねない。トリガの受理側では捨てずにここで待つ
                    //    （捨てると、最も効かせたい捕獲だけが無言で落ちる）
                    await WaitWhileGrowthTelopAsync(token);

                    if (_startupBubbleRunning && _startupBubbleDismissed)
                    {
                        // 開始時の待ちだけを捨て、別の捕獲通知は通常経路へ引き継ぐ。
                        if (!_hasPendingCapture) return;
                        _hasPendingCapture = false;
                        _startupBubbleRunning = false;
                    }

                    // ⚠️ タイトルへ戻ったらその場で降りること。HandleInGameTrigger の
                    //    同じ判定は「新しく始めない」だけで、既に走っているループは止まらない。
                    //    止めないと、保留していた捕獲の1本がタイトル画面の上に
                    //    ゲーム内レイアウトのまま出る。
                    // ⚠️ <b>判定は上の待ちより後に置くこと。</b> テロップ待ちは最長20秒あり、
                    //    そのあいだプレイヤーは普通に操作できてタイトルへ戻れる。
                    //    待つ前だけで見ていると、待ちが明けた瞬間に素通りして出てしまう。
                    if (UIcanvasCtrl.IsTitleScreenActive)
                    {
                        _hasPendingCapture = false;
                        return;
                    }

                    // 掴んでいるスロットが変わっていたら読み直す（撮影ツール等の再ロード経路）
                    _progress.EnsureLoadedForCurrentSlot();

                    // ⚠️ 選ぶ前に必ず回す。ここを省いて「出し終えた直後」だけにすると、
                    //    束を先に出し切ったプレイヤーの段階が永久に上がらない（T-15）
                    NoteStageIfAdvanced();

                    SaveManager save = SaveManager.Instance;
                    object storySave = save?.StorySaveIdentity;
                    StoryRelaxation relaxation = StoryRelaxation.None;
                    string key = HasStage3LineToResume(save) ? _stage3LineToResume : _selector.SelectNext(
                        _table, _progress, _progress.CurrentBundle, _progress.LastShownKey, _rng,
                        out relaxation);

                    if (relaxation != StoryRelaxation.None)
                    {
                        // 現在の制約表では一度も起きないはず。起きた＝制約表に矛盾がある
                        Debug.LogWarning(
                            $"[StoryDirector] 束 {_progress.CurrentBundle} の抽選で制約を緩和しました（{relaxation}）。" +
                            "順序制約に矛盾があります。StoryTextTable の「検証」を回してください");
                    }

                    if (string.IsNullOrEmpty(key))
                    {
                        // ⚠️ 保留も一緒に降ろすこと。降ろさないと、束を出し切っていて何も出せない
                        //    状態で保留だけが true のまま残り、以後「表示中に来た捕獲」が
                        //    すべて「保留済み」として黙って捨てられる。
                        //    ここで出せない以上、その保留も出せない。
                        _hasPendingCapture = false;
                        return;
                    }

                    bool finishBeforeMarking = _progress.CurrentStage == 3;
                    if (finishBeforeMarking)
                    {
                        _stage3LineToResume = key;
                        _stage3LineSave = storySave;
                        if (!HasStoryViewFocus || (_ui != null && !_ui.IsStoryHudVisible))
                        {
                            _hasPendingCapture = false;
                            return;
                        }
                    }

                    if (!finishBeforeMarking) _progress.MarkShown(key);

                    LocalizationLanguage language = _ui != null ? _ui.CurrentLanguage : LocalizationLanguage.JP;
                    _table.TryGet(key, out StoryTextEntry entry);
                    string speakerKey = entry != null ? entry.SpeakerKey : string.Empty;

                    string body = _table.GetText(key, language);
                    string speaker = string.IsNullOrEmpty(speakerKey)
                        ? string.Empty
                        : _table.GetText(speakerKey, language);

                    if (!string.IsNullOrEmpty(body))
                    {
                        _bubble.SetSourceKeys(speakerKey, key);

                        // ⚠️ ShowAsync の直前に必ず対で呼ぶ。省くと前回のレイアウトが残る（T-26）
                        _bubble.SetLayout(StoryBubbleLayout.InGame);

                        bool shown = await _bubble.ShowAsync(
                            speaker, body, _config.ResolveDisplaySeconds(body), token);
                        if (finishBeforeMarking)
                        {
                            if (!shown || !HasStoryViewFocus || UIcanvasCtrl.IsTitleScreenActive ||
                                !ReferenceEquals(storySave, SaveManager.Instance?.StorySaveIdentity))
                            {
                                _hasPendingCapture = false;
                                return;
                            }

                            _progress.MarkShown(key);
                            _stage3LineToResume = null;
                            _stage3LineSave = null;
                        }
                    }
                    else if (finishBeforeMarking)
                    {
                        _stage3LineToResume = null;
                        _stage3LineSave = null;
                    }

                    _lastShownUnscaledTime = Time.unscaledTime;

                    // 表示中にタイトルへ戻られた場合はここで降りる（保留も一緒に降ろす）
                    if (UIcanvasCtrl.IsTitleScreenActive)
                    {
                        _hasPendingCapture = false;
                        return;
                    }

                    // 出し終えた直後にもう一度
                    if (ReferenceEquals(storySave, SaveManager.Instance?.StorySaveIdentity))
                        NoteStageIfAdvanced();

                    if (!_hasPendingCapture) return;

                    // ⚠️ 出す前にクリアする。後回しにすると、表示中に来た捕獲が積み直されて際限なく続く
                    _hasPendingCapture = false;
                    _startupBubbleRunning = false;
                }
            }
            catch (OperationCanceledException)
            {
                // シーン破棄・アプリ終了
            }
            finally
            {
                _isRunning = false;
                _startupBubbleRunning = false;
            }
        }

        void NoteStageIfAdvanced()
        {
            if (!_progress.TryAdvanceStage(out int newStage)) return;

            // これをしないと、遊んで段階が上がったあとタイトルへ戻っても次の起動まで反映されない
            SaveManager.Instance?.NoteStoryStageReached(newStage);
        }

        // ------------------------------------------------------------------ //
        // タイトル画面
        // ------------------------------------------------------------------ //
        void BeginTitleSequence()
        {
            if (_bubble == null || _table == null || _config == null) return;

            // ⚠️ 破棄への追従（GetCancellationTokenOnDestroy）だけでは足りない。UIcanvasCtrl は
            //    HomeScene に常駐しており、タイトルを離れただけでは破棄されない。
            //    古い待ちを実際に止めるのはこの Cancel である（T-27）
            CancelTitleWait();

            _titleCts = CancellationTokenSource.CreateLinkedTokenSource(
                this.GetCancellationTokenOnDestroy());

            ShowTitleAsync(_titleCts.Token).Forget();
        }

        /// <summary>
        /// タイトルの待ちを外から取り消す。タイトルを離れる経路から呼ぶ。
        /// ⚠️ これが無いと、まだ出ていない吹き出しが降下演出のあとに湧く。
        ///    表示中のものを畳むのは StoryBubblePanel.HideImmediate の担当で、役割が違う。
        /// </summary>
        public void CancelTitleSequence()
        {
            _pendingTitleShown = false;
            CancelTitleWait();
        }

        /// <summary>タイトル／着地直後の吹き出しと表示待ちを操作開始時に取り消す。</summary>
        public bool HasStartupBubblePending => _pendingTitleShown || _titleCts != null ||
            (_startupBubbleRunning && !_startupBubbleDismissed);

        public void DismissStartupBubble()
        {
            CancelTitleSequence();
            if (_startupBubbleRunning) _startupBubbleDismissed = true;
            if ((UIcanvasCtrl.IsTitleScreenActive || _startupBubbleRunning) && _bubble != null)
                _bubble.HideImmediate();
        }

        void CancelTitleWait()
        {
            if (_titleCts == null) return;

            _titleCts.Cancel();
            _titleCts.Dispose();
            _titleCts = null;
        }

        async UniTaskVoid ShowTitleAsync(CancellationToken token)
        {
            try
            {
                // ⚠️ まずタイトル UI が実際に出そろうのを待つ。TitleShowDelaySeconds は
                //    「タイトルが出そろってから」の待ちであって、通知からの待ちではない。
                //    通知は IsTitleScreenActive を立てた時点で来るので、そこから
                //    上昇演出（約3.6秒）とフェードイン（0.5秒）がまだ残っている。
                if (!await WaitForTitleUiVisibleAsync(token)) return;

                if (_config.TitleShowDelaySeconds > 0f)
                {
                    await UniTask.Delay(
                        TimeSpan.FromSeconds(_config.TitleShowDelaySeconds),
                        DelayType.UnscaledDeltaTime,
                        cancellationToken: token);
                }

                SaveManager save = SaveManager.Instance;
                if (save == null) return;

                // ⚠️ 種まきの完了を待つ。待たずに出すと、走査前の 0 が段階1として扱われ、
                //    終盤まで進んだプレイヤーにも序盤の行が出る（T-23）
                if (!await WaitForTitleStageReadyAsync(save, token)) return;

                // ⚠️ 待ちが最大5秒まで延びたので、待ち明けに出してよい状態か取り直すこと（T-25）
                if (!UIcanvasCtrl.IsTitleScreenActive) return;
                if (_ui != null && !_ui.IsTitleMenuFrontmost) return;
                if (_bubble.IsShowing) return;

                // ⚠️ StoryBundle.Stage1 = 1 なので、0 のままキャストすると
                //    どの行も入っていない束を引く。必ず 1 以上に持ち上げること
                var bundle = (StoryBundle)Mathf.Clamp(save.StoryTitleStage, 1, 4);

                StoryTextEntry entry = PickTitleEntry(bundle);
                if (entry == null) return;

                LocalizationLanguage language = _ui != null ? _ui.CurrentLanguage : LocalizationLanguage.JP;
                string body = _table.GetText(entry.Key, language);
                if (string.IsNullOrEmpty(body)) return;

                string speaker = string.IsNullOrEmpty(entry.SpeakerKey)
                    ? string.Empty
                    : _table.GetText(entry.SpeakerKey, language);

                // ⚠️ タイトルでは消化を記録しない。どのスロットで遊ぶかがまだ決まっていない（T-9）
                _bubble.SetSourceKeys(entry.SpeakerKey, entry.Key);
                _bubble.SetLayout(StoryBubbleLayout.Title);

                await _bubble.ShowAsync(
                    speaker, body, _config.ResolveDisplaySeconds(body), token);
            }
            catch (OperationCanceledException)
            {
                // タイトルを離れた・新しい TitleShown が来た・シーン破棄
            }
        }

        /// <summary>
        /// 緑化テロップが引くのを上限つきで待つ。
        /// ⚠️ 上限を超えたら<b>待たずに進む</b>。重なりは見た目の問題で済むが、
        ///    ここで諦めると捕獲の1本が無言で消える。軽い方を選ぶ。
        /// </summary>
        async UniTask WaitWhileGrowthTelopAsync(CancellationToken token)
        {
            if (_ui == null || !_ui.IsGrowthTelopShowing) return;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            // ⚠️ CancelAfterSlim が返すタイマーも必ず破棄すること。破棄しないと、待ちが早く終わって
            //    CTS が using で落ちたあともタイマーだけ生き残り、上限秒数が来た時点で破棄済みの
            //    CTS へ Cancel して ObjectDisposedException を吐く（UniTask の PlayerLoopRunner が
            //    そのまま LogException する）。using の解放は宣言の逆順なので、この書き方で
            //    タイマー → CTS の順に落ちる。
            using IDisposable timeoutTimer = timeoutCts.CancelAfterSlim(
                TimeSpan.FromSeconds(Mathf.Max(0f, _config.GrowthTelopWaitTimeoutSeconds)));

            try
            {
                await UniTask.WaitUntil(
                    () => _ui == null || !_ui.IsGrowthTelopShowing,
                    cancellationToken: timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                // 外側のキャンセル（シーン破棄・アプリ終了）は投げ返す。上限超過なら進む
                token.ThrowIfCancellationRequested();
            }
        }

        /// <summary>
        /// タイトル UI が出そろうのを上限つきで待つ。
        /// 途中でタイトルを離れたら false（出さない）。
        /// </summary>
        async UniTask<bool> WaitForTitleUiVisibleAsync(CancellationToken token)
        {
            if (_ui == null) return true;
            if (_ui.IsTitleUiVisible) return true;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            // ⚠️ タイマーも破棄すること（WaitWhileGrowthTelopAsync の注意書きと同じ理由）。
            using IDisposable timeoutTimer = timeoutCts.CancelAfterSlim(
                TimeSpan.FromSeconds(Mathf.Max(0f, _config.TitleUiVisibleWaitTimeoutSeconds)));

            try
            {
                // タイトルを離れた場合も待ちを抜ける（下の判定で false になる）
                await UniTask.WaitUntil(
                    () => _ui == null || _ui.IsTitleUiVisible || !UIcanvasCtrl.IsTitleScreenActive,
                    cancellationToken: timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                // 外側のキャンセルなら呼び出し側へ投げ返す。上限超過なら「出さない」を選ぶ
                token.ThrowIfCancellationRequested();
                return false;
            }

            return _ui != null && _ui.IsTitleUiVisible;
        }

        /// <summary>種まきの完了を上限つきで待つ。上限を超えたら出さない。</summary>
        async UniTask<bool> WaitForTitleStageReadyAsync(SaveManager save, CancellationToken token)
        {
            if (save.IsStoryTitleStageReady) return true;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            // ⚠️ タイマーも破棄すること（WaitWhileGrowthTelopAsync の注意書きと同じ理由）。
            using IDisposable timeoutTimer = timeoutCts.CancelAfterSlim(
                TimeSpan.FromSeconds(Mathf.Max(0f, _config.TitleSlotScanWaitTimeoutSeconds)));

            try
            {
                await UniTask.WaitUntil(
                    () => save.IsStoryTitleStageReady, cancellationToken: timeoutCts.Token);
                return true;
            }
            catch (OperationCanceledException)
            {
                // 外側のキャンセルなら呼び出し側へ投げ返す。上限超過なら「出さない」を選ぶ
                token.ThrowIfCancellationRequested();
                return false;
            }
        }

        /// <summary>
        /// タイトルで出す1本を選ぶ。
        ///
        /// 対象は次の2つを<b>両方</b>満たす行だけ。
        /// 1. Track が News か Life（NPC トラックは §4-0 により範囲外）
        /// 2. 順序制約のメタを1つも持たない（「続いて」「以上」「ただいま」が単独で出るのを防ぐ）
        /// </summary>
        StoryTextEntry PickTitleEntry(StoryBundle bundle)
        {
            IReadOnlyList<StoryTextEntry> all = _table.GetBundle(bundle);
            var candidates = new List<StoryTextEntry>();

            for (int i = 0; i < all.Count; i++)
            {
                StoryTextEntry entry = all[i];
                if (entry == null || !entry.IsDrawable) continue;
                if (entry.HasAnyOrderMeta) continue;

                candidates.Add(entry);
            }

            if (candidates.Count == 0) return null;

            return candidates[_rng.Next(candidates.Count)];
        }
    }
}
