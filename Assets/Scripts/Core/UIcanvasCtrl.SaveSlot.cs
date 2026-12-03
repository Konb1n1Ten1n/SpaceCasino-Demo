using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TextImport;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// タイトルのセーブスロット選択まわり。
///
/// 流れ:
/// 「惑星へ降り立つ」/「友達と降り立つ」→ スロット選択 →
///   ・起動時に読んだスロットと同じ  → そのまま降下（作り直し無し）
///   ・違うスロット／初回起動の見せかけセッション → HomeScene を再ロードして選んだスロットで起動し直す
///
/// ⚠️ 再ロードを選んだのは、起動時点で地形・配置物・NPC・所持品まで作り終えているため。
///    その場で差し替えると掴み直しの必要な箇所が多すぎる（緑化段階・BRG の行列・
///    経路探索グラフ・ショップ在庫）。再ロードはマルチプレイ参加が既に使っている経路で、
///    最初から作り直すぶん食い違いが残らない。
/// </summary>
public partial class UIcanvasCtrl : MonoBehaviour
{
    /// <summary>スロット選択を開いている最中か。二重に開かせない。</summary>
    bool m_IsSaveSlotSelectOpen;

    /// <summary>タイトル復帰後に友達ダイアログを開くまでの待ち時間の上限（秒）。</summary>
    const float FRIEND_DIALOGUE_REOPEN_TIMEOUT_SECONDS = 10f;

    /// <summary>スタートダイアログの退場アニメーション完了を待つ上限（秒）。</summary>
    const float START_DIALOGUE_HIDE_WAIT_TIMEOUT_SECONDS = 3f;

    void SetPreparedFriendSaveSlot(int slot)
    {
        if (StartSceneManager.Instance != null)
            StartSceneManager.Instance.SetPreparedFriendSaveSlot(slot);
    }

    void ClearPreparedFriendSaveSlot()
    {
        StartSceneManager.Instance?.ClearPreparedFriendSaveSlot();
    }

    int ClaimPreparedFriendSaveSlot(ulong lobbyId)
    {
        return StartSceneManager.Instance != null &&
               StartSceneManager.Instance.TryClaimPreparedFriendSaveSlot(lobbyId, out int slot)
            ? slot
            : 0;
    }

    // ---------------------------------------------------------------
    // 予約の消費（シーン再ロードを跨ぐ）
    // ---------------------------------------------------------------

    /// <summary>再ロード前に予約されたスロット番号を取り出す。予約が無ければ 0。</summary>
    int ConsumePendingSaveSlot()
    {
        StartSceneManager manager = StartSceneManager.Instance;
        if (manager == null) return 0;

        int slot = manager.PendingSaveSlot;
        manager.PendingSaveSlot = 0;
        return slot;
    }

    /// <summary>
    /// 再ロード後にやることの予約を消費する。
    /// ⚠️ スロット番号とは別に消費すること。スロット番号は SetInit の序盤（セーブ読込の前）で、
    ///    こちらは末尾（タイトルUIの準備が済んだあと）で要る。
    /// </summary>
    void ConsumePendingSlotSelectionFollowUp(out bool autoLanding, out bool openFriendDialogue)
    {
        autoLanding = false;
        openFriendDialogue = false;

        StartSceneManager manager = StartSceneManager.Instance;
        if (manager == null) return;

        autoLanding = manager.PendingAutoLanding;
        openFriendDialogue = manager.PendingOpenFriendDialogue;

        manager.PendingAutoLanding = false;
        manager.PendingOpenFriendDialogue = false;
    }

    /// <summary>
    /// スロットを選んだあとの再ロードで戻ってきたときの続き。SetInit の末尾から呼ぶ。
    /// </summary>
    /// <returns>タイトルUIの通常のフェードインを行うなら true</returns>
    bool HandlePendingSlotSelectionAfterBoot()
    {
        ConsumePendingSlotSelectionFollowUp(out bool autoLanding, out bool openFriendDialogue);

        if (autoLanding)
        {
            AutoLandAfterSlotSelectAsync().Forget();
            return false;
        }

        if (openFriendDialogue)
        {
            OpenFriendDialogueAfterBootAsync().Forget();
            return true;
        }

        return true;
    }

    /// <summary>
    /// スロットを選んだうえで作り直した起動。タイトルを見せずにそのまま降下する。
    /// </summary>
    async UniTaskVoid AutoLandAfterSlotSelectAsync()
    {
        try
        {
            CancellationToken token = this.GetCancellationTokenOnDestroy();

            // ブートの黒画面が明けるまで待つ。先に降下を始めると、黒画面の裏で
            // 着地が終わってしまい降下演出が一度も見えない。
            await UniTask.WaitWhile(() => IsBootBlackScreenActive, cancellationToken: token);

            // ⚠️ タイトルUIは出さずに畳んでおくこと。GameStartButtonAsync は
            //    「表示中のタイトルをフェードアウトする」前提なので、αを 0 にしておかないと
            //    選び直したあとに一瞬タイトルメニューが出る。
            if (StartScene?.StartSceneParentCanvasGroup != null)
                StartScene.StartSceneParentCanvasGroup.alpha = 0f;
            if (StartScene?.TitleLogo != null)
                StartScene.TitleLogo.alpha = 0f;

            BeginLandingImmediately();
        }
        catch (OperationCanceledException)
        {
            // シーン破棄。何もしない
        }
        catch (Exception e)
        {
            Debug.LogError($"[UIcanvasCtrl] スロット選択後の自動降下に失敗しました: {e.Message}");
        }
    }

    /// <summary>
    /// マルチプレイでスロットを選び直したあと、タイトルが出そろってから友達ダイアログを開く。
    /// </summary>
    async UniTaskVoid OpenFriendDialogueAfterBootAsync()
    {
        try
        {
            CancellationToken token = this.GetCancellationTokenOnDestroy();

            await UniTask.WaitWhile(() => IsBootBlackScreenActive, cancellationToken: token);
            await UniTask.WaitWhile(() => StartScene.IsAnimation, cancellationToken: token);

            await SwitchFromStartToFriendDialogueAsync(token);
        }
        catch (OperationCanceledException)
        {
            // シーン破棄。何もしない
        }
        catch (Exception e)
        {
            Debug.LogError($"[UIcanvasCtrl] 友達ダイアログの再表示に失敗しました: {e.Message}");
        }
    }

    /// <summary>
    /// スタートダイアログを畳んでから友達ダイアログを開く。
    /// 通常のボタン操作と同じ順序を踏むので、両方が同時に出た状態にはならない。
    /// </summary>
    async UniTask SwitchFromStartToFriendDialogueAsync(CancellationToken token)
    {
        HideDialogue(StartDialogueIndex.Start).Forget();

        try
        {
            await UniTask.WaitUntil(
                    () => StartScene.TargetHideDialogue != null &&
                          StartScene.TargetHideDialogue.alpha <= 0f,
                    cancellationToken: token)
                .Timeout(TimeSpan.FromSeconds(FRIEND_DIALOGUE_REOPEN_TIMEOUT_SECONDS));
        }
        catch (TimeoutException)
        {
            // 畳み切れなくても友達ダイアログは開く。開かないほうが行き止まりになる
            Debug.LogWarning("[UIcanvasCtrl] スタートダイアログの閉じ待ちがタイムアウトしました");
        }

        ShowDialogue(StartDialogueIndex.Friend, onCheck: false).Forget();

        // ⚠️ ShowDialogue は IsAnimation を true にしたまま戻る（既存仕様）。通常は後から終わる
        //    HideDialogue の末尾が false に戻すが、どちらが後になるかはフレーム次第で、
        //    Show が後勝ちすると true のまま残る。そうなると HideDialogue が冒頭で即 return し、
        //    友達ダイアログを閉じられない＝タイトルが行き止まりになる。ここで必ず戻す。
        try
        {
            await UniTask.WaitUntil(
                    () => StartScene.FriendDialogue == null || StartScene.FriendDialogue.alpha >= 1f,
                    cancellationToken: token)
                .Timeout(TimeSpan.FromSeconds(FRIEND_DIALOGUE_REOPEN_TIMEOUT_SECONDS));
        }
        catch (TimeoutException)
        {
            Debug.LogWarning("[UIcanvasCtrl] 友達ダイアログのフェードイン待ちがタイムアウトしました");
        }

        StartScene.IsAnimation = false;
    }

    // ---------------------------------------------------------------
    // スロット選択を挟む入口
    // ---------------------------------------------------------------

    /// <summary>
    /// タイトルの「惑星へ降り立つ」の本体。スロットを選ばせてから降下する。
    /// ⚠️ シーンのボタンは <see cref="GameStartButton"/> に繋がっており、そこからここへ来る。
    ///    スロット選択を挟まず直接降りたい経路（マルチのホスト開始・自動走行ゲート）は
    ///    <see cref="BeginLandingImmediately"/> を呼ぶこと。
    /// </summary>
    async UniTaskVoid SoloStartWithSlotSelectAsync()
    {
        if (IsMultiplayerConnectionTransitionBusy) return;

        int slot = await SelectSaveSlotAsync();
        if (slot <= 0) return;

        if (NeedsReloadForSlot(slot))
        {
            ReloadSceneForSlot(slot, autoLanding: true, openFriendDialogue: false);
            return;
        }

        BeginLandingImmediately();
    }

    /// <summary>
    /// タイトルの「友達と降り立つ」。スロットを選ばせてから友達ダイアログを開く。
    /// </summary>
    void FriendStartWithSlotSelect()
    {
        if (IsMultiplayerConnectionTransitionBusy) return;
        FriendStartWithSlotSelectAsync().Forget();
    }

    async UniTaskVoid FriendStartWithSlotSelectAsync()
    {
        int slot = await SelectSaveSlotAsync();

        if (slot <= 0)
        {
            ClearPreparedFriendSaveSlot();
            // ボタン側が既にスタートダイアログを畳んでいるので、戻すのはこちらの責任。
            // 戻さないと、どのダイアログも出ていない行き止まりのタイトルが残る。
            await RestoreStartDialogueAfterCancelAsync();
            return;
        }

        SetPreparedFriendSaveSlot(slot);

        if (NeedsReloadForSlot(slot))
        {
            ReloadSceneForSlot(slot, autoLanding: false, openFriendDialogue: true);
            return;
        }

        await SwitchFromStartToFriendDialogueAsync(this.GetCancellationTokenOnDestroy());
    }

    /// <summary>
    /// 「友達と降り立つ」のスロット選択を取り消したあと、スタートダイアログを出し直す。
    ///
    /// ⚠️ 先に <see cref="HideDialogue"/> の完了を待つこと。ボタンは
    ///    <c>HideDialogue_Event(Start)</c> と <c>ShowDialogue_Event(Friend)</c> を続けて呼ぶので、
    ///    すぐ押して戻ると退場アニメーションがまだ走っている。待たずに出し直すと、
    ///    退場処理の末尾の <c>SetActive(false)</c> が後から効いてダイアログが消え、
    ///    どのダイアログも出ていない行き止まりのタイトルが残る。
    /// </summary>
    async UniTask RestoreStartDialogueAfterCancelAsync()
    {
        if (StartScene?.StartDialogue == null) return;

        try
        {
            await UniTask.WaitUntil(
                    () => StartScene.StartDialogue == null ||
                          !StartScene.StartDialogue.gameObject.activeSelf,
                    cancellationToken: this.GetCancellationTokenOnDestroy())
                .Timeout(TimeSpan.FromSeconds(START_DIALOGUE_HIDE_WAIT_TIMEOUT_SECONDS));
        }
        catch (TimeoutException)
        {
            // 畳まれなかった（ボタンが閉じる側を呼んでいない配線）。出し直しても害は無い
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (this == null) return;
        ShowStartDialogueDirect().Forget();
    }

    /// <summary>
    /// スロット選択画面を開いて結果を待つ。
    /// </summary>
    /// <returns>選ばれたスロット番号。選ばずに閉じたときは 0</returns>
    async UniTask<int> SelectSaveSlotAsync()
    {
        if (m_IsSaveSlotSelectOpen) return 0;
        if (StartScene != null && StartScene.IsAnimation) return 0;

        m_IsSaveSlotSelectOpen = true;

        // 選択中はカーソルを出す（タイトルでは元から出ているが、経路によっては隠れている）
        CursorLockMode previousLockState = Cursor.lockState;
        bool previousVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        try
        {
            return await SaveSlotSelectCtrl.ShowAsync(
                m_SaveSlotTexts,
                GetLocalizedCasinoText,
                () => m_FontSettings != null ? m_FontSettings.GetFont(m_CurrentLanguage) : null,
                ResolveTitleCanvas,
                this.GetCancellationTokenOnDestroy());
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception e)
        {
            Debug.LogError($"[UIcanvasCtrl] スロット選択画面でエラーが発生しました: {e.Message}");
            return 0;
        }
        finally
        {
            Cursor.lockState = previousLockState;
            Cursor.visible = previousVisible;
            m_IsSaveSlotSelectOpen = false;
        }
    }

    /// <summary>
    /// タイトルUIのキャンバス（TitleCanvas）。スロット選択画面が前後関係とレイヤーを合わせるために使う。
    ///
    /// ⚠️ <see cref="DisableTitleUiRendering"/> と同じ解決の仕方をすること。あちらは
    ///    <c>StartScene.TitleLogo</c> に付いた Canvas から参照カメラを引いており、
    ///    ここで別の経路を使うと、片方だけ配線変更に追随しなくなる。
    /// </summary>
    Canvas ResolveTitleCanvas()
    {
        if (StartScene == null || StartScene.TitleLogo == null) return null;
        return StartScene.TitleLogo.TryGetComponent(out Canvas titleCanvas) ? titleCanvas : null;
    }

    /// <summary>
    /// そのスロットで遊ぶためにシーンを作り直す必要があるか。
    ///
    /// ⚠️ 番号の一致だけで判断してはいけない。番号が同じでも作り直しが要る場合が2つある。
    ///    ・タイトル背景用のセッション（セーブが1つも無い初回起動）— あの惑星は固定シードの
    ///      見せかけで、セーブとしては存在しない。
    ///    ・いま掴んでいるスロットをこの画面で削除した場合 — そのまま降りると
    ///      書き込みが止まったまま遊ぶことになり、「遊べるのに一切保存されない」状態になる。
    /// </summary>
    bool NeedsReloadForSlot(int slot)
    {
        SaveManager saveManager = SaveManager.Instance;
        if (saveManager == null) return false;

        if (saveManager.IsTitleShowcaseSession) return true;
        if (saveManager.IsCurrentSlotDeleted) return true;
        return slot != saveManager.GetCurrentSlot();
    }

    /// <summary>
    /// 選んだスロットを予約して HomeScene を作り直す。
    ///
    /// ⚠️ 再ロードの前に保存しないこと。ここはタイトル画面で、起動時に読んだ内容から
    ///    何も変わっていない。保存すると、選ばれなかったスロットのセーブ日時だけが
    ///    更新されて一覧の並び順が狂う。
    /// </summary>
    void ReloadSceneForSlot(int slot, bool autoLanding, bool openFriendDialogue)
    {
        StartSceneManager manager = StartSceneManager.Instance;
        if (manager != null)
        {
            manager.PendingSaveSlot = slot;
            manager.PendingAutoLanding = autoLanding;
            manager.PendingOpenFriendDialogue = openFriendDialogue;
            manager.LandingOnMyPlanet = false;
            manager.ReturnedFromCasino = false;
        }

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        KillSceneScopedUiTweens();
        SceneManager.LoadScene(HOME_SCENE_NAME);
    }

    /// <summary>現在ロード済みのスロット番号。未ロード・見せかけタイトルなら 0。</summary>
    int GetLoadedSaveSlot()
    {
        SaveManager saveManager = SaveManager.Instance;
        if (saveManager == null || !saveManager.IsLoadCompleted || saveManager.IsTitleShowcaseSession)
            return 0;
        return saveManager.GetCurrentSlot();
    }

    // ---------------------------------------------------------------
    // サムネイル撮影のための橋渡し
    // ---------------------------------------------------------------

    /// <summary>
    /// サムネイル撮影中に HUD を隠すための手続きを登録する。SetInit から呼ぶ。
    ///
    /// ⚠️ 「=」で入れ替えること。「+=」にすると、シーンを再ロードするたびに
    ///    破棄済みの UIcanvasCtrl を掴んだ手続きが積み上がる。
    /// </summary>
    void RegisterThumbnailHudHook()
    {
        SaveThumbnailCapture.SetHudVisible = SetHudVisibleForThumbnail;
    }

    void SetHudVisibleForThumbnail(bool visible)
    {
        if (this == null || m_HomeSceneParentCanvasGroup == null) return;

        // ⚠️ SetActive では切り替えないこと。HUD の中には有効化のたびに
        //    作り直しが走るものがあり、撮影のたびに再構築されることになる。
        m_HomeSceneParentCanvasGroup.alpha = visible ? 1f : 0f;
    }

    /// <summary>
    /// 節目のサムネイルを撮る（タイトルへ戻る直前）。失敗しても遷移は止めない。
    /// </summary>
    async UniTask CaptureSlotThumbnailAsync()
    {
        SaveThumbnailCapture capture = SaveThumbnailCapture.Instance;
        if (capture == null) return;

        try
        {
            await capture.CaptureCurrentSlotAsync();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[UIcanvasCtrl] サムネイルの撮影に失敗しました: {e.Message}");
        }
    }
}
