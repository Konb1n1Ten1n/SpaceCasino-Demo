using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Threading;
using SpaceCasino.PlanetEnvironment;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Sequence = DG.Tweening.Sequence;

public partial class UIcanvasCtrl : MonoBehaviour
{
    /// <summary>
    /// タイトルボタンの状態配列とマテリアルを初期化する。
    /// 通常起動・カジノ帰還のどちらの経路でも SetInit から必ず1回呼ばれること。
    /// 未初期化のままタイトルUIを表示すると EnterStartButton / GameStartButtonAsync が
    /// NullReferenceException で中断する。
    /// </summary>
    void InitializeStartButtonStates()
    {
        if (m_NotDisplayStartMenu) return;
        if (StartScene == null || StartScene.Buttons == null) return;

        int buttonCount = StartScene.Buttons.Length;
        m_IsButtonHovered = new bool[buttonCount];
        m_IsButtonPressed = new bool[buttonCount];
        m_ButtonScaleTweens = new Tween[buttonCount];
        m_ButtonAlphaTweens = new Tween[buttonCount];

        // レトロ行は見た目を RetroMenuRow が管理し、グロー用マテリアル（Custom/HomeButtonBackGround）を持たない。
        // Image.material は未設定でも既定UIマテリアルを返すため、複製すると _BaseColor が無いマテリアルに
        // アクセスしてエラーになる。ここで打ち切る。
        if (m_UseRetroTitleRows) return;

        for (int i = 0; i < buttonCount; i++)
        {
            Material mat = Instantiate(StartScene.Buttons[i].Img.material);
            StartScene.Buttons[i].Img.material = mat;

            Color baseColor = mat.GetColor("_BaseColor");
            baseColor.a = 0f;
            mat.SetColor("_BaseColor", baseColor);
        }
    }

    async UniTask InstanceStartButton()
    {
        if (m_NotDisplayStartMenu) return;

        for (int i = 0; i < MultilingualTextList.Count; i++)
        {
            // 手動登録したテキストが削除されるとリストに null 穴が残るため、null 要素はスキップする
            if (MultilingualTextList[i] == null) continue;
            MultilingualTextList[i].SetText(m_CurrentLanguage, m_FontSettings);
        }

        // カジノから戻った場合はフェードイン演出をスキップ
        if (StartSceneManager.Instance != null && StartSceneManager.Instance.ReturnedFromCasino) return;

        // FadeOutBootBlackScreenAsync（ブートログ→アイリスワイプ）が終わるまで待つ。
        // 黒画面の裏でロゴを点けてしまうと「ブート後に点灯する」演出が成立しないため、
        // 両者を Forget で並走させたまま、ここで待ち合わせる。
        try
        {
            await UniTask.WaitWhile(
                () => IsBootBlackScreenActive,
                cancellationToken: this.GetCancellationTokenOnDestroy());
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[InstanceStartButton] ブート待機中断: {e.Message}");
            return;
        }

        // ネオンロゴを点灯させてから、メニュー行をフェードインする
        await PlayTitleLogoIgnitionAsync();

        Tween startsceneTw = DOTween.To(
            () => StartScene.StartSceneParentCanvasGroup.alpha,
            x => StartScene.StartSceneParentCanvasGroup.alpha = x,
            1.0f, 0.5f
        );
        await startsceneTw.ToUniTask();
    }

    /// <summary>
    /// タイトルUI専用のオーバーレイカメラ（Title UI Camera）と TitleCanvas を無効化する。
    /// タイトル終了後もオーバーレイカメラがカメラスタックに残っていると、
    /// 何も表示していなくても毎フレーム約8〜9msのURP描画コストが発生し続けるため、
    /// タイトルUIが不要になった時点で必ず呼び出す。
    /// インゲームからタイトルへ戻る導線（InGame_ReturnToTitle）はシーンを再ロードしないため、
    /// 復帰時は対となる EnableTitleUiRendering() で再有効化すること。
    /// </summary>
    void DisableTitleUiRendering()
    {
        // TitleLogo の CanvasGroup は TitleCanvas（Screen Space - Camera）のルートに付いている
        if (StartScene == null || StartScene.TitleLogo == null) return;

        Camera titleUiCamera = null;
        if (StartScene.TitleLogo.TryGetComponent<Canvas>(out Canvas titleCanvas))
            titleUiCamera = titleCanvas.worldCamera;

        // 先にCanvasを無効化してから、参照カメラを無効化する
        StartScene.TitleLogo.gameObject.SetActive(false);

        if (titleUiCamera != null)
            titleUiCamera.gameObject.SetActive(false);
    }

    /// <summary>
    /// DisableTitleUiRendering() の対。TitleCanvas ルートと Title UI Camera を再有効化する。
    /// インゲームからタイトルへ戻る際（シーン再ロードを伴わない導線）に呼び出す。
    /// TitleCanvas は Screen Space - Camera のため、Canvas をアクティブにするだけでは足りず、
    /// 参照カメラ（worldCamera）も再有効化しないと描画されない点に注意。
    /// </summary>
    void EnableTitleUiRendering()
    {
        // TitleLogo の CanvasGroup は TitleCanvas（Screen Space - Camera）のルートに付いている
        if (StartScene == null || StartScene.TitleLogo == null) return;

        // 先に参照カメラを解決してから、Canvas → カメラの順で再有効化する
        Camera titleUiCamera = null;
        if (StartScene.TitleLogo.TryGetComponent<Canvas>(out Canvas titleCanvas))
            titleUiCamera = titleCanvas.worldCamera;

        StartScene.TitleLogo.gameObject.SetActive(true);

        if (titleUiCamera != null)
            titleUiCamera.gameObject.SetActive(true);
    }

    async UniTaskVoid FadeOutBootBlackScreenAsync()
    {
        if (m_BootBlackScreenCanvasGroup == null) return;
        if (!m_BootBlackScreenCanvasGroup.gameObject.activeSelf) return;

        // 黒画面が出ている間に POST ログを流し切ってからワイプへ進む。
        // ログは SetInit の冒頭から初期化と並走して走っているので、ここでは完走を待つだけでよい。
        // （アイリスワイプは自分の Image のシェーダー演出でありログを覆い隠さないため、順序が逆だとログが残ったまま画面が開く）
        try
        {
            await m_BootPostTask;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[FadeOutBootBlackScreenAsync] ブートログ中断: {e.Message}");
            if (m_BootPostGroup != null)
            {
                m_BootPostGroup.alpha = 0f;
                m_BootPostGroup.gameObject.SetActive(false);
            }
        }

        if (m_RuntimeBootBlackScreenMat != null)
        {
            // 起動後に解像度が変わっている可能性を考慮し、念のため再設定する
            m_RuntimeBootBlackScreenMat.SetFloat("_AspectRatio", (float)Screen.width / Screen.height);

            try
            {
                await DOTween.To(
                    () => m_RuntimeBootBlackScreenMat.GetFloat("_Progress"),
                    x => m_RuntimeBootBlackScreenMat.SetFloat("_Progress", x),
                    1f, m_BootBlackScreenFadeDuration
                ).ToUniTask(cancellationToken: this.GetCancellationTokenOnDestroy());
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[FadeOutBootBlackScreenAsync] アイリスワイプ中断: {e.Message}");
                m_RuntimeBootBlackScreenMat.SetFloat("_Progress", 1f);
            }
        }
        else
        {
            // マテリアル未設定時は既存のアルファフェードにフォールバックする
            try
            {
                await DOTween.To(
                    () => m_BootBlackScreenCanvasGroup.alpha,
                    x => m_BootBlackScreenCanvasGroup.alpha = x,
                    0f, m_BootBlackScreenFadeDuration
                ).ToUniTask(cancellationToken: this.GetCancellationTokenOnDestroy());
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[FadeOutBootBlackScreenAsync] フェードアウト中断: {e.Message}");
                m_BootBlackScreenCanvasGroup.alpha = 0f;
            }
        }

        m_BootBlackScreenCanvasGroup.gameObject.SetActive(false);

        if (m_RuntimeBootBlackScreenMat != null)
        {
            Destroy(m_RuntimeBootBlackScreenMat);
            m_RuntimeBootBlackScreenMat = null;
        }
    }

    /// <summary>起動時ブラックスクリーン表示中（セーブ読込前）はUI SEを鳴らさない</summary>
    bool IsBootBlackScreenActive =>
        m_BootBlackScreenCanvasGroup != null && m_BootBlackScreenCanvasGroup.gameObject.activeSelf;

    public void SE_EnterExit(BaseEventData eventData)
    {
        if (IsBootBlackScreenActive) return;
        AudioManager.Instance.PlaySE(SeType.ButtonEnterExit);
    }

    public void SE_Click(BaseEventData eventData)
    {
        AudioManager.Instance.PlaySE(SeType.ButtonClick);
    }

    public void SE_StartGameClick(BaseEventData eventData)
    {
        AudioManager.Instance.PlaySE(SeType.ButtonGameStartClick);
    }

    /// <summary>
    /// カーソルが当たったときの処理
    /// </summary>
    public void EnterStartButton(BaseEventData eventData)
    {
        if (IsBootBlackScreenActive) return;
        if (StartScene.IsAnimation) return;
        int index = GetButtonIndex(eventData);
        if (index < 0) return;

        AudioManager.Instance.PlaySE(SeType.ButtonEnterExit);
        m_IsButtonHovered[index] = true;

        // レトロ行の反転表現は RetroMenuRow が担当するため、拡大とグローは行わない
        if (m_UseRetroTitleRows) return;

        RectTransform rect = StartScene.Buttons[index].Img.rectTransform;
        Material mat = StartScene.Buttons[index].Img.material;

        m_ButtonScaleTweens[index]?.Kill();
        m_ButtonScaleTweens[index] = rect.DOScale(Vector3.one * m_StartButtonHoverScale, m_StartButtonAnimationDuration)
            .SetEase(Ease.OutQuad);

        m_ButtonAlphaTweens[index]?.Kill();
        m_ButtonAlphaTweens[index] = DOTween.To(
            () => mat.GetColor("_BaseColor").a,
            x =>
            {
                Color baseColor = mat.GetColor("_BaseColor");
                baseColor.a = x;
                mat.SetColor("_BaseColor", baseColor);
            },
            1f,
            m_StartButtonAnimationDuration
        ).SetEase(Ease.OutQuad);
    }

    /// <summary>
    /// カーソルが外れたときの処理
    /// </summary>
    public void ExitStartButton(BaseEventData eventData)
    {
        if (StartScene.IsAnimation) return;
        int index = GetButtonIndex(eventData);
        if (index < 0) return;

        m_IsButtonHovered[index] = false;
        m_IsButtonPressed[index] = false;

        // レトロ行の反転表現は RetroMenuRow が担当するため、拡大とグローは行わない
        if (m_UseRetroTitleRows) return;

        RectTransform rect = StartScene.Buttons[index].Img.rectTransform;
        Material mat = StartScene.Buttons[index].Img.material;

        m_ButtonScaleTweens[index]?.Kill();
        m_ButtonScaleTweens[index] = rect.DOScale(Vector3.one, m_StartButtonAnimationDuration)
            .SetEase(Ease.OutQuad);

        m_ButtonAlphaTweens[index]?.Kill();
        m_ButtonAlphaTweens[index] = DOTween.To(
            () => mat.GetColor("_BaseColor").a,
            x =>
            {
                Color baseColor = mat.GetColor("_BaseColor");
                baseColor.a = x;
                mat.SetColor("_BaseColor", baseColor);
            },
            0f,
            m_StartButtonAnimationDuration
        ).SetEase(Ease.OutQuad);
    }

    /// <summary>
    /// 左クリックを押したときの処理
    /// </summary>
    public void DownStartButton(BaseEventData eventData)
    {
        if (StartScene.IsAnimation) return;
        int index = GetButtonIndex(eventData);
        if (index < 0 || !m_IsButtonHovered[index]) return;

        m_IsButtonPressed[index] = true;

        // レトロ行の反転表現は RetroMenuRow が担当するため、拡大とグローは行わない
        if (m_UseRetroTitleRows) return;

        RectTransform rect = StartScene.Buttons[index].Img.rectTransform;

        m_ButtonScaleTweens[index]?.Kill();
        m_ButtonScaleTweens[index] = rect.DOScale(Vector3.one * m_StartButtonClickScale, m_StartButtonAnimationDuration)
            .SetEase(Ease.OutQuad);
    }

    /// <summary>
    /// 左クリックを離したときの処理
    /// </summary>
    public void UpStartButton(BaseEventData eventData)
    {
        if (StartScene.IsAnimation) return;
        int index = GetButtonIndex(eventData);
        if (index < 0 || !m_IsButtonPressed[index]) return;

        m_IsButtonPressed[index] = false;

        // レトロ行の反転表現は RetroMenuRow が担当するため、拡大とグローは行わない
        if (m_UseRetroTitleRows) return;

        RectTransform rect = StartScene.Buttons[index].Img.rectTransform;

        m_ButtonScaleTweens[index]?.Kill();

        if (m_IsButtonHovered[index])
        {
            m_ButtonScaleTweens[index] = rect.DOScale(Vector3.one * m_StartButtonHoverScale, m_StartButtonAnimationDuration)
                .SetEase(Ease.OutQuad);

            Material mat = StartScene.Buttons[index].Img.material;
            m_ButtonAlphaTweens[index]?.Kill();
            m_ButtonAlphaTweens[index] = DOTween.To(
                () => mat.GetColor("_BaseColor").a,
                x =>
                {
                    Color baseColor = mat.GetColor("_BaseColor");
                    baseColor.a = x;
                    mat.SetColor("_BaseColor", baseColor);
                },
                0f,
                StartScene.HideDelay
            ).SetEase(Ease.OutQuad);
        }
        else
        {
            m_ButtonScaleTweens[index] = rect.DOScale(Vector3.one, m_StartButtonAnimationDuration)
                .SetEase(Ease.OutQuad);

            Material mat = StartScene.Buttons[index].Img.material;
            m_ButtonAlphaTweens[index]?.Kill();
            m_ButtonAlphaTweens[index] = DOTween.To(
                () => mat.GetColor("_BaseColor").a,
                x =>
                {
                    Color baseColor = mat.GetColor("_BaseColor");
                    baseColor.a = x;
                    mat.SetColor("_BaseColor", baseColor);
                },
                0f,
                m_StartButtonAnimationDuration
            ).SetEase(Ease.OutQuad);
        }
    }

    int GetButtonIndex(BaseEventData eventData)
    {
        PointerEventData pointerEventData = eventData as PointerEventData;
        if (pointerEventData == null) return -1;

        GameObject targetObj = pointerEventData.pointerEnter;
        if (targetObj == null) return -1;

        for (int i = 0; i < StartScene.Buttons.Length; i++)
        {
            if (StartScene.Buttons[i].Img.gameObject == targetObj ||
                StartScene.Buttons[i].EvtTrigger.gameObject == targetObj ||
                targetObj.transform.IsChildOf(StartScene.Buttons[i].Img.transform))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// 「惑星へ降り立つ」を押した場合。
    ///
    /// ⚠️ ここは「押したときの入口」であって降下そのものではない。まずセーブスロットを
    ///    選ばせ、選ばれた番号が起動時に読んだものと違えばシーンごと作り直す
    ///    （<c>UIcanvasCtrl.SaveSlot.cs</c> 参照）。
    ///    スロット選択を挟まずその場で降りたい経路は <see cref="BeginLandingImmediately"/> を呼ぶこと。
    /// </summary>
    public void GameStartButton()
    {
        SoloStartWithSlotSelectAsync().Forget();
    }

    /// <summary>
    /// スロット選択を挟まずに降下演出を始める。
    ///
    /// 呼ぶのは3経路だけ:
    /// ・スロット選択で「いま読んでいるスロット」が選ばれたとき
    /// ・スロットを選び直してシーンを作り直した直後（もう選び終わっている）
    /// ・マルチプレイのホスト開始と、自動走行ゲート（AutoPlaythrough）
    /// </summary>
    public void BeginLandingImmediately()
    {
        GameStartButtonAsync().Forget();
    }

    private async UniTaskVoid GameStartButtonAsync()
    {
        Debug.Log("降り立ち初め");
        if (StartScene.IsAnimation) return;
        StartScene.IsAnimation = true;

        // スタート押下でゲーム本編へ入るため、この時点で通知抑制を解除する
        IsTitleScreenActive = false;

        // タイトルの吹き出しは最長10秒残るので、ここで畳まないと降下演出の上に黒帯が居座る
        HideStoryBubbleForTitleExit();

        // ⚠️ ここでビュープロファイルを再計算しない。
        //    押下の瞬間はまだタイトル周回軌道の上に居り、回り込み第1段が終わるまで
        //    最低2.5秒はタイトルと同じ絵が映っている。ここで落とすと、その場で
        //    小物が半分消えて MeshLod の段も数段落ちる。
        //    降下の開始（OnLandingDescentPhaseStarted）まで Title のまま維持する。
        //    上昇側（Settings.cs の「タイトルへ戻る」）が先に Title を立てるのと対称。

        // 「惑星に降り立つ」ボタン押下直後にカーソルを非表示にする。
        // 単なる visible=false は入力ポーリング（ApplyActiveInputDevicePresentation）が
        // lockState!=Locked のとき true に戻すため、lockState=Locked も同時に設定する。
        // 着地カメラ演出（周回→SwitchToCamera）はそのまま進み、カメラ操作は演出完了時に有効化される。
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        // レトロ行はグロー用マテリアルを持たないため、ボタン単体のフェードは行わない
        // （StartSceneParentCanvasGroup のフェードで行ごと消える）
        Tween buttonFadeTw = null;
        if (!m_UseRetroTitleRows)
        {
            Material mat = StartScene.Buttons[0].Img.material;
            m_ButtonAlphaTweens[0]?.Kill();
            buttonFadeTw = DOTween.To(
            () => mat.GetColor("_BaseColor").a,
            x =>
            {
                Color baseColor = mat.GetColor("_BaseColor");
                baseColor.a = x;
                mat.SetColor("_BaseColor", baseColor);
            },
            0f,
            1.0f
            ).SetEase(Ease.OutQuad);
            m_ButtonAlphaTweens[0] = buttonFadeTw;
        }

        Tween logohideTw = DOTween.To(
            () => StartScene.TitleLogo.alpha,
            x => StartScene.TitleLogo.alpha = x,
            0f, StartScene.TitleHideDelay);
        Tween hideTw = DOTween.To(
            () => StartScene.StartSceneParentCanvasGroup.alpha,
            x => StartScene.StartSceneParentCanvasGroup.alpha = x,
            0f, StartScene.TitleHideDelay);

        try
        {
            if (buttonFadeTw != null)
            {
                await UniTask.WhenAll(
                    logohideTw.ToUniTask(),
                    hideTw.ToUniTask(),
                    buttonFadeTw.ToUniTask() // ✅ m_ButtonAlphaTweens[0] ではなくローカル変数を使用
                );
            }
            else
            {
                await UniTask.WhenAll(
                    logohideTw.ToUniTask(),
                    hideTw.ToUniTask()
                );
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[GameStartButton] フェードアニメーション中断: {e.Message}");
            StartScene.IsAnimation = false;
            return;
        }

        StartScene.StartSceneParentCanvasGroup.gameObject.SetActive(false);
        // タイトルUI用オーバーレイカメラの描画を停止する（毎フレーム約8.7msの削減）
        DisableTitleUiRendering();
        StartSceneManager.Instance.LandingOnMyPlanet = true;
        AudioManager.Instance?.PlayBgm(m_SceneBgmType);

        // ここからがプレイ時間の計測区間。タイトルで周回していた時間は数えない
        SaveManager.Instance?.SetPlaySessionActive(true);

        m_HomeSceneParentCanvasGroup.alpha = 0.0f;
        m_HomeSceneParentCanvasGroup.gameObject.SetActive(true);

        // SetInit()でLoadAsync後にInitBuildInventoryを呼ぶよう変更したため、ここでは不要E
        // ただしリフレッシュは行う
        RefreshInventory();

        m_ItemSliderCtrl?.PrepareSlider();

        // ⚠️ HUD のフェードインは着地の完了を待ってから始めること。
        //    降下前に重い初期化を待つようになったため、ここで待たずにフェードすると
        //    まだ惑星を周回しているあいだに HUD が出てしまう。
        //    RefreshInventory / PrepareSlider は周回中に済ませたいので、この位置のままにする。
        await WaitForTitleLandingTouchdownAsync(TITLE_LANDING_TOUCHDOWN_TIMEOUT_SECONDS);

        try
        {
            DOTween.Kill(m_HomeSceneParentCanvasGroup); // 既存Tweenを事前にクリア
            await DOTween.To(
                () => m_HomeSceneParentCanvasGroup.alpha,
                x => m_HomeSceneParentCanvasGroup.alpha = x,
                1.0f, 1.0f
            ).ToUniTask();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[GameStartButton] フェードイン中断: {e.Message}");
            m_HomeSceneParentCanvasGroup.alpha = 1.0f; // フォールバック
            StartScene.IsAnimation = false;
            RefreshMockBHudPresentation();
            return;
        }

        InGame_InitializeSettingDropdowns().Forget();
        SetInGameSettingActionEnabled(true);
        StartScene.IsAnimation = false;
        RefreshMockBHudPresentation();
        if (!onOverviewMode)
            EnableHomeGameplayCameraControl();

        // アップデートがあるときだけ、着地後に1度だけ知らせる（配信の取得待ちも中で行う）
        ShowUpdateNoticeToastAsync().Forget();

        // 物語の吹き出し（着地）。
        // ⚠️ 着地演出の完了後に置くこと。ここより前だと周回中に黒帯が出る。
        SpaceCasino.Story.StoryDirector.Notify(SpaceCasino.Story.StoryTriggerId.PlanetLanded);

        Debug.Log("降り立つ完了");
    }

    public void ShowDialogue_Event(int index)
    {
        if (IsMultiplayerConnectionTransitionBusy) return;

        // 「友達と降り立つ」もソロと同じく、遊ぶセーブを先に選ばせる。
        // ⚠️ ここで挟むこと。ロビーを立ててから選び直すと、既に公開した惑星シードと
        //    選んだセーブの惑星が食い違う。
        if ((StartDialogueIndex)index == StartDialogueIndex.Friend)
        {
            FriendStartWithSlotSelect();
            return;
        }

        ShowDialogue((StartDialogueIndex)index).Forget();
    }

    public void HideDialogue_Event(int index)
    {
        HideDialogue((StartDialogueIndex)index).Forget();
    }

    // 各タイトルダイアログの「本来の表示位置」。閉じアニメーションで移動させた分を戻すために使う。
    // 旧実装は閉じた後の位置を (-825, y) に決め打ちしていたが、
    // レイアウト変更で座標が変わると破綻するため、初回表示時の位置を記録して復帰させる方式にした。
    readonly Dictionary<RectTransform, Vector2> m_StartDialogueHomePositions = new Dictionary<RectTransform, Vector2>();

    /// <summary>ダイアログの本来の表示位置を記録する（初回のみ）。</summary>
    void CaptureStartDialogueHomePosition(RectTransform dialogue)
    {
        if (dialogue == null || m_StartDialogueHomePositions.ContainsKey(dialogue))
            return;

        m_StartDialogueHomePositions[dialogue] = dialogue.anchoredPosition;
    }

    /// <summary>ダイアログを本来の表示位置へ戻す。未記録の場合は何もしない。</summary>
    void RestoreStartDialogueHomePosition(RectTransform dialogue)
    {
        if (dialogue == null)
            return;

        if (m_StartDialogueHomePositions.TryGetValue(dialogue, out Vector2 home))
            dialogue.anchoredPosition = home;
    }

    public async UniTaskVoid ShowDialogue(StartDialogueIndex index, bool onCheck = true)
    {
        if (StartScene.IsAnimation) return;
        StartScene.IsAnimation = true;
        if (onCheck) await UniTask.WaitUntil(() => StartScene.TargetHideDialogue != null);
        if (onCheck) await UniTask.WaitUntil(() => StartScene.TargetHideDialogue == null || StartScene.TargetHideDialogue.alpha <= 0f);

        StartScene.TargetHideDialogue = null;

        var canvasGroup = new CanvasGroup();
        switch (index)
        {
            case StartDialogueIndex.Start: // 一番最初のダイアログ
                canvasGroup = StartScene.StartDialogue;
                for (int i = 0; i < StartScene.Buttons.Length; i++)
                {
                    m_IsButtonHovered[i] = false;
                    m_IsButtonPressed[i] = false;

                    RectTransform rect = StartScene.Buttons[i].Img.rectTransform;

                    m_ButtonScaleTweens[i]?.Kill();
                    rect.localScale = Vector3.one;

                    // 共通配色の行はUIマテリアルを使うため、旧グローのプロパティを触らない。
                    if (m_UseRetroTitleRows) continue;

                    Material mat = StartScene.Buttons[i].Img.material;
                    Color baseColor = mat.GetColor("_BaseColor");
                    Color color = new Color(baseColor.r, baseColor.g, baseColor.b, 0);
                    mat.SetColor("_BaseColor", color);
                }
                break;
            case StartDialogueIndex.Setting: // 設定のダイアログ
                canvasGroup = StartScene.SettingDialogue;
                InitializeSettingDropdowns();
                StartScene.SettingTabTargetIndex = -1;
                // タブ選択（＝バー位置の算出）は SetActive(true) より後に行う（下の SetActive 直後を参照）。
                // 非アクティブのままではレイアウトが確定できず、タブの旧座標からバー位置を計算してしまう。
                m_SuppressSettingRegionHighlightUntilNavigation = true;
                break;
            case StartDialogueIndex.Language: // 言語ダイアログ
                canvasGroup = StartScene.LanguageDialogue;
                break;
            case StartDialogueIndex.Friend: // 友達と遊ぶダイアログ
                canvasGroup = StartScene.FriendDialogue;
                break;
        }

        // ニュースパネルはタイトル中ずっと出ているため、メインメニュー以外を開くあいだは押せなくする
        SetTitleNewsMenuActive(index == StartDialogueIndex.Start);

        // 閉じアニメーションで移動させる前に、本来の表示位置を記録しておく（初回のみ記録される）
        CaptureStartDialogueHomePosition(canvasGroup.transform as RectTransform);

        canvasGroup.alpha = 0f;
        canvasGroup.gameObject.SetActive(true);

        // 表示後にタブ選択を行う（バー位置をレイアウト確定後の座標から算出するため）
        if (index == StartDialogueIndex.Setting)
            SettingTabNoAnimation(0);

        InvalidateNavigationTargetCache();
        if (index == StartDialogueIndex.Language)
            InitializeLanguageDialogueNavigationSelection();
        else
            ClearNavigationSelectionForFreshOpen(EventSystem.current);   // 設定・スタート・友達は無選択で開く

        Tween fadeTw = canvasGroup.DOFade(1, StartScene.ShowDelay);

        // 設定ダイアログを開くときは、ダイアログのフェードインと並行してタイトルロゴをフェードアウトさせる
        if (index == StartDialogueIndex.Setting && StartScene.TitleLogo != null)
        {
            Tween titleLogoHideTw = DOTween.To(
                () => StartScene.TitleLogo.alpha,
                x => StartScene.TitleLogo.alpha = x,
                0f, StartScene.ShowDelay);

            try
            {
                await UniTask.WhenAll(fadeTw.ToUniTask(), titleLogoHideTw.ToUniTask());
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[ShowDialogue] 設定オープン時のタイトルロゴフェード中断: {e.Message}");
                StartScene.TitleLogo.alpha = 0f;
            }
        }
        else
        {
            await fadeTw.ToUniTask();
        }

        InvalidateNavigationTargetCache();
        if (index == StartDialogueIndex.Language)
            InitializeLanguageDialogueNavigationSelection();
        else
            ClearNavigationSelectionForFreshOpen(EventSystem.current);   // 設定・スタート・友達は無選択で開く
    }

    public async UniTaskVoid HideDialogue(StartDialogueIndex index)
    {
        if (StartScene.IsAnimation) return;
        if (index == StartDialogueIndex.Friend && m_IsFriendHostStarting) return;

        if (index == StartDialogueIndex.Friend)
        {
            // 戻る操作で「このスロットで待機中」という状態も参加予約も破棄する。
            // 残すと次の招待でスロット選択が省略され、意図しないセーブへ書き戻される。
            ClearPreparedFriendSaveSlot();
            SpaceCasino.Network.SteamLobbyService.Instance?.CancelPendingJoin();
        }

        var canvasGroup = new CanvasGroup();
        switch (index)
        {
            case StartDialogueIndex.Start: // 一番最初のダイアログ
                canvasGroup = StartScene.StartDialogue;
                break;
            case StartDialogueIndex.Setting: // 設定のダイアログ
                canvasGroup = StartScene.SettingDialogue;
                break;
            case StartDialogueIndex.Language: // 言語ダイアログ
                canvasGroup = StartScene.LanguageDialogue;
                break;
            case StartDialogueIndex.Friend: // 友達と遊ぶダイアログ
                canvasGroup = StartScene.FriendDialogue;
                break;
        }

        StartScene.TargetHideDialogue = canvasGroup;

        if (index == StartDialogueIndex.Setting)
            RemoveStartSettingListeners();

        Tween moveTw = canvasGroup.transform.DOLocalMoveX(canvasGroup.transform.localPosition.x - StartScene.HideMoveX, StartScene.HideDelay);
        Tween fadeTw = canvasGroup.DOFade(0, StartScene.HideDelay);

        Sequence seq = DOTween.Sequence();
        _ = seq.Join(moveTw)
            .Join(fadeTw);

        // 設定ダイアログを閉じるときは、ダイアログのフェードアウトと並行してタイトルロゴをフェードインさせる（クロスフェード）
        if (index == StartDialogueIndex.Setting && StartScene.TitleLogo != null)
        {
            Tween titleLogoShowTw = DOTween.To(
                () => StartScene.TitleLogo.alpha,
                x => StartScene.TitleLogo.alpha = x,
                1f, StartScene.HideDelay);
            _ = seq.Join(titleLogoShowTw);

            try
            {
                await seq.ToUniTask();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[HideDialogue] 設定クローズ時のタイトルロゴフェード中断: {e.Message}");
                StartScene.TitleLogo.alpha = 1f;
            }
        }
        else
        {
            await seq.ToUniTask();
        }

        canvasGroup.gameObject.SetActive(false);

        // ⚠️ 言語ダイアログもここを通る。言語だけは ShowStartDialogueDirect を呼ばない導線なので、
        //    復帰をあちらに任せるとニュースが押せないまま残る。
        if (index != StartDialogueIndex.Start)
            SetTitleNewsMenuActive(true);

        InvalidateNavigationTargetCache();

        // 閉じアニメーションでずらした分を本来の表示位置へ戻す。
        // 旧実装は (-825, y) 決め打ちで、レイアウト変更後は左端へ飛んでいた。
        RestoreStartDialogueHomePosition(canvasGroup.transform as RectTransform);

        StartScene.IsAnimation = false;

        // パターンB: 設定/友達と遊ぶダイアログを閉じた後、最初のスタートダイアログを再表示する
        if (index == StartDialogueIndex.Setting || index == StartDialogueIndex.Friend)
        {
            ShowStartDialogueDirect().Forget();
        }
    }

    /// <summary>
    /// HideDialogue(1)の直後に呼ぶ専用メソッド。
    /// TargetHideDialogue の待機機構を使わず、直接 StartDialogue をフェードインする。
    /// </summary>
    async UniTaskVoid ShowStartDialogueDirect()
    {
        StartScene.IsAnimation = true;
        StartScene.TargetHideDialogue = null;

        // ボタンの表示状態（拡大・テキスト背景・実行中Tween）を初期化する
        ResetStartButtonVisualStates();

        CanvasGroup canvasGroup = StartScene.StartDialogue;
        canvasGroup.alpha = 0f;
        canvasGroup.gameObject.SetActive(true);
        SetTitleNewsMenuActive(true);   // メインメニューへ戻ったのでニュースを押せる状態に戻す
        InvalidateNavigationTargetCache();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);   // 設定から戻った直後も無選択で始める

        await canvasGroup.DOFade(1f, StartScene.ShowDelay).ToUniTask();

        StartScene.IsAnimation = false;
        InvalidateNavigationTargetCache();
    }

    /// <summary>
    /// タイトルボタン（StartScene.Buttons）の表示状態を初期化する。
    /// スケール・マテリアル(_BaseColor)のα・ホバー/押下フラグを既定へ戻し、
    /// 実行中のスケールTween・アルファTweenの両方をKillする。
    /// 前回ホバー時の拡大・テキスト背景が復帰時に残るのを防ぐため、
    /// タイトルUIを再表示する導線（ShowStartDialogueDirect / InGame_ReturnToTitle）から呼び出す。
    /// InitializeStartButtonStates 未実行の状態でも安全に呼べるようガードする。
    /// </summary>
    void ResetStartButtonVisualStates()
    {
        if (StartScene == null || StartScene.Buttons == null) return;
        if (m_IsButtonHovered == null || m_IsButtonPressed == null) return;
        if (m_ButtonScaleTweens == null || m_ButtonAlphaTweens == null) return;

        for (int i = 0; i < StartScene.Buttons.Length; i++)
        {
            m_IsButtonHovered[i] = false;
            m_IsButtonPressed[i] = false;

            RectTransform rect = StartScene.Buttons[i].Img.rectTransform;

            // スケールTween・アルファTweenの両方をKillしてから既定値へ戻す
            m_ButtonScaleTweens[i]?.Kill();
            m_ButtonAlphaTweens[i]?.Kill();

            rect.localScale = Vector3.one;

            // レトロ行はグロー用マテリアルを持たないため、_BaseColor の復元は行わない
            if (m_UseRetroTitleRows) continue;

            Material mat = StartScene.Buttons[i].Img.material;
            Color baseColor = mat.GetColor("_BaseColor");
            mat.SetColor("_BaseColor", new Color(baseColor.r, baseColor.g, baseColor.b, 0f));
        }
    }

    public void OnClickMovementDialogueButton_Event(bool onCasino)
    {
        // 別シーンの帰還ボタンは従来の目的地を使う。故郷のパネルはHomeSceneだけにある。
        if (m_OnCasinoScene || !m_UseSingleScenePlanetTravel)
        {
            OnClickMovementDialogueButton(onCasino).Forget();
            return;
        }
        OpenPlanetDestinationSelector();
    }

    /// <summary>目的地が確定している自動走行も、通常と同じ移動条件・演出を通す。</summary>
    public UniTaskVoid TravelToPlanetAsync(SpaceCasino.RabbitHomeworld.GamePlanetId destination)
    {
        return OnClickMovementDialogueButton(destination);
    }

    async UniTask<AudioSource> PlaySceneTransitionGlitchOutAsync()
    {
        if (m_PlanetMoveLoadScreenMat == null) return null;

        CleanupSceneTransitionGlitchResources();

        await UniTask.WaitForEndOfFrame(this);

        Texture2D capturedTex = ScreenCapture.CaptureScreenshotAsTexture();
        m_ScreenTexture = capturedTex;

        m_RuntimePlanetMoveLoadScreenMat = Instantiate(m_PlanetMoveLoadScreenMat);
        m_RuntimePlanetMoveLoadScreenMat.SetTexture("_MainTex", capturedTex);
        m_RuntimePlanetMoveLoadScreenMat.SetFloat("_Intencity", 0f);

        m_RuntimeSceneTransitionGlitchImage = CreateRuntimeSceneTransitionGlitchImage();
        if (m_RuntimeSceneTransitionGlitchImage == null)
        {
            CleanupSceneTransitionGlitchResources();
            return null;
        }

        m_RuntimeSceneTransitionGlitchImage.material = m_RuntimePlanetMoveLoadScreenMat;
        m_RuntimeSceneTransitionGlitchImage.gameObject.SetActive(true);

        // シーン遷移SEは演出上必ず再生する必要があるため、同時再生数制限を無視する
        AudioSource glitchSeSource = AudioManager.Instance?.PlaySE(SeType.SceneTransitionGlitch, ignoreLimit: true);

        try
        {
            await DOTween.To(
                () => m_RuntimePlanetMoveLoadScreenMat.GetFloat("_Intencity"),
                x => m_RuntimePlanetMoveLoadScreenMat.SetFloat("_Intencity", x),
                1f, m_SceneTransitionGlitchOutDuration
            ).SetEase(Ease.InOutSine).ToUniTask();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[PlaySceneTransitionGlitchOutAsync] グリッチアウト中断: {e.Message}");
            if (m_RuntimePlanetMoveLoadScreenMat != null)
                m_RuntimePlanetMoveLoadScreenMat.SetFloat("_Intencity", 1f);
        }

        return glitchSeSource;
    }

    async UniTask PlaySceneTransitionGlitchInAsync(AudioSource glitchSeSource)
    {
        if (m_RuntimeSceneTransitionGlitchImage == null || m_RuntimePlanetMoveLoadScreenMat == null)
        {
            AudioManager.Instance?.FadeOutAndStopSE(glitchSeSource, 0f);
            CleanupSceneTransitionGlitchResources();
            return;
        }

        // 見た目のグリッチインと同じ尺でSEをフェードアウトし、同時に鳴り止むようにする
        AudioManager.Instance?.FadeOutAndStopSE(glitchSeSource, m_SceneTransitionGlitchInDuration);

        try
        {
            await DOTween.To(
                () => m_RuntimePlanetMoveLoadScreenMat.GetFloat("_Intencity"),
                x => m_RuntimePlanetMoveLoadScreenMat.SetFloat("_Intencity", x),
                0f, m_SceneTransitionGlitchInDuration
            ).SetEase(Ease.InOutSine).ToUniTask();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[PlaySceneTransitionGlitchInAsync] グリッチイン中断: {e.Message}");
        }

        m_RuntimeSceneTransitionGlitchImage.gameObject.SetActive(false);
        CleanupSceneTransitionGlitchResources();
    }

    Image CreateRuntimeSceneTransitionGlitchImage()
    {
        m_RuntimeSceneTransitionGlitchCanvasObject = new GameObject(
            "SceneTransitionGlitchCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster)
        );
        DontDestroyOnLoad(m_RuntimeSceneTransitionGlitchCanvasObject);

        if (m_RuntimeSceneTransitionGlitchCanvasObject.TryGetComponent<Canvas>(out var canvas))
        {
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
        }

        if (m_RuntimeSceneTransitionGlitchCanvasObject.TryGetComponent<CanvasScaler>(out var canvasScaler))
        {
            canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            canvasScaler.referenceResolution = new Vector2(1920f, 1080f);
            canvasScaler.matchWidthOrHeight = 0.5f;
        }

        GameObject imageObject = new GameObject(
            "PlanetMoveLoadScreen",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );
        imageObject.transform.SetParent(m_RuntimeSceneTransitionGlitchCanvasObject.transform, false);

        if (imageObject.TryGetComponent<RectTransform>(out var rectTransform))
        {
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
            rectTransform.localScale = Vector3.one;
            rectTransform.localRotation = Quaternion.identity;
            rectTransform.anchoredPosition3D = Vector3.zero;
        }

        if (!imageObject.TryGetComponent<Image>(out var image)) return null;

        image.color = Color.white;
        image.raycastTarget = false;

        if (m_PlanetMoveLoadScreenImg != null)
            m_PlanetMoveLoadScreenImg.gameObject.SetActive(false);

        return image;
    }

    void CleanupSceneTransitionGlitchResources()
    {
        if (m_RuntimeSceneTransitionGlitchCanvasObject != null)
        {
            Destroy(m_RuntimeSceneTransitionGlitchCanvasObject);
            m_RuntimeSceneTransitionGlitchCanvasObject = null;
            m_RuntimeSceneTransitionGlitchImage = null;
        }

        if (m_RuntimePlanetMoveLoadScreenMat != null)
        {
            Destroy(m_RuntimePlanetMoveLoadScreenMat);
            m_RuntimePlanetMoveLoadScreenMat = null;
        }

        if (m_ScreenTexture != null)
        {
            Destroy(m_ScreenTexture);
            m_ScreenTexture = null;
        }
    }

    // カジノ惑星に移動するボタンが押されたときの処理
    public UniTaskVoid OnClickMovementDialogueButton(bool onCasino) =>
        OnClickMovementDialogueButton(onCasino ? SpaceCasino.RabbitHomeworld.GamePlanetId.Casino : SpaceCasino.RabbitHomeworld.GamePlanetId.Home);

    public async UniTaskVoid OnClickMovementDialogueButton(SpaceCasino.RabbitHomeworld.GamePlanetId destination)
    {
        bool onCasino = destination == SpaceCasino.RabbitHomeworld.GamePlanetId.Casino;
        if (!CanTravelToPlanet(destination)) return;
        // マルチプレイセッション中は1シーン運用の惑星間移動のみ許可する。
        // 旧シーン遷移（CasinoSceneロード）はネットワークシーンから離脱してしまうため禁止のまま。
        if (SpaceCasino.Network.MultiplayerSession.IsActive &&
            !(m_UseSingleScenePlanetTravel && m_CasinoPlanetCtrl != null))
            return;
        if (m_IsMovingToPlanet) return;

        // ⚠️ ゲストの退出処理が走っている間は出発させない。あちらは応答待ちの建築要求が
        //    片付くまで最大3秒待ってから EndSession と ReturnToTitleFromSession（シーン再ロード）
        //    へ進む。その待ち時間にここを通されると、惑星間移動の非同期シーン操作と
        //    再ロードが同時に走る。
        if (m_IsLeavingSessionAsGuest) return;

        // ⚠️ 家の屋内からは出発させない。屋内はワールド上の別の場所にある専用の惑星で、
        //    ここを通ると屋内フラグ（IsInsideHouse）が立ったままカメラだけが屋外へ飛ぶ。
        //    フラグはカメラのズーム範囲の式を切り替えるので、以後どの惑星でも屋内用の
        //    距離（惑星半径＋5〜13m）に固定され、戻す手段（屋内の出口）へも到達できなくなる。
        if (IsInsideHouse)
        {
            Debug.LogWarning("[OnClickMovementDialogueButton] 家の屋内からは惑星間移動できません。");
            return;
        }

        m_IsMovingToPlanet = true;

        // 建築オブジェクトの右クリックメニューを開いたまま出発すると、遷移中は Update が
        // IsCinematicInputBlocked で早期 return して閉じる処理が一度も走らず、到着先の画面に
        // 残ったままになる（ボタンのクリックは Update を通らないので押せてしまう）。
        // ⚠️ m_IsMovingToPlanet を立てた後に呼ぶこと。カメラ操作の復元は遷移側に任せるため。
        if (IsContextMenuVisible)
            HideContextMenu();

        // 移動中はメニュー開閉を含むプレイヤー操作を全面的に止める
        BeginCinematicInputBlock();

        // 1シーン運用時はシーンロードせず、カメラ飛行でカジノ惑星と往復する
        if (m_UseSingleScenePlanetTravel && m_CasinoPlanetCtrl != null)
        {
            try
            {
                await TravelBetweenPlanetsAsync(destination);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[OnClickMovementDialogueButton] 惑星間カメラ移動中断: {e.Message}");
            }
            finally
            {
                EndCinematicInputBlock();
                m_IsMovingToPlanet = false;
                RefreshMockBHudPresentation();
            }
            return;
        }

        try
        {
            // ⚠️ 進行の確定は「何も壊す前」に済ませること。保存に失敗して中断したとき、
            //    グリッチ幕（DontDestroyOnLoad・最前面）を張ったあとだと画面が戻らず、
            //    失敗を知らせるトーストもその幕の下に隠れて見えない
            if (!await TrySaveBeforeTransitionAsync()) return;

            string currentSceneName = string.Empty;
            string nextSceneName = string.Empty;

            if (onCasino)
            {
                currentSceneName = HOME_SCENE_NAME;
                nextSceneName = CASINO_SCENE_NAME;
                m_Home_CameraMoveCtrl?.SaveDepartureCameraState();
                // CameraManagerはシーン跨ぎで持続するため、HomeScene用の動的LODBiasをCasinoSceneへ持ち込まない
                CameraManager.Instance?.ResetLodBias();
            }
            else
            {
                currentSceneName = CASINO_SCENE_NAME;
                nextSceneName = HOME_SCENE_NAME;
                StartSceneManager.Instance.ReturnedFromCasino = true;
            }

            KillSceneScopedUiTweens();

            // レトロテレビ風グリッチ演出: グリッチアウト（現在画面をキャプチャして歪ませる）
            AudioSource glitchSeSource = await PlaySceneTransitionGlitchOutAsync();

            if (onCasino && AudioManager.Instance != null)
            {
                await AudioManager.Instance.FadeOutHomeBgmForCasinoTransitionAsync();
            }

            await UniTask.WaitForEndOfFrame(this);

            var op = SceneManager.LoadSceneAsync(nextSceneName, LoadSceneMode.Additive);
            op.allowSceneActivation = false;

            await UniTask.WaitUntil(() => op.progress >= 0.9f);

            DisableEventSystemsInScene(currentSceneName);

            op.allowSceneActivation = true;

            await UniTask.WaitUntil(() => SceneManager.GetSceneByName(nextSceneName).isLoaded);
            await SceneManager.UnloadSceneAsync(currentSceneName).ToUniTask();
            m_KeyBindingCtrl?.InvalidateTargetCache();

            // レトロテレビ風グリッチ演出: グリッチイン（新シーンを表示する）。SEも同時に鳴り止む。
            await PlaySceneTransitionGlitchInAsync(glitchSeSource);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[OnClickMovementDialogueButton] シーン遷移中断: {e.Message}");
            CleanupSceneTransitionGlitchResources();
        }
        finally
        {
            EndCinematicInputBlock();
            m_IsMovingToPlanet = false;
            RefreshMockBHudPresentation();
        }
    }

    /// <summary>
    /// カメラ飛行によるカジノ惑星との往復（1シーン運用）。
    /// ボタン引数の onCasino は使わず、滞在状態フラグ（m_IsAtCasinoPlanet）で行き先を決定する。
    /// </summary>
    async UniTask TravelBetweenPlanetsAsync(SpaceCasino.RabbitHomeworld.GamePlanetId destinationId)
    {
        bool toCasino = destinationId == SpaceCasino.RabbitHomeworld.GamePlanetId.Casino;
        var definition = ResolvePlanetDestination(destinationId);
        var departedId = m_CurrentPlanetId;

        // カジノゲームのプレイ中は移動させない（プレイ状態のまま惑星を停止させないため）
        if (m_IsCasinoPlaying)
        {
            Debug.LogWarning("[TravelBetweenPlanetsAsync] カジノゲームのプレイ中は惑星間移動できません。");
            return;
        }

        PlanetCtrl homePlanet = SaveManager.Instance != null ? SaveManager.Instance.GetPlanetCtrl() : null;
        PlanetCtrl destinationPlanet = definition?.Root;
        PlanetCtrl departedPlanet = ResolvePlanetDestination(departedId)?.Root;

        if (destinationPlanet == null || m_Home_CameraMoveCtrl == null)
        {
            Debug.LogWarning("[TravelBetweenPlanetsAsync] 移動先の惑星またはカメラ制御が見つかりません。");
            return;
        }

        // 出発前にセーブを確定させる（設定保存との競合待機も旧遷移と同様に行う）。
        // ⚠️ カーソルを隠すより前に済ませること。保存に失敗して中断したとき、
        //    隠したカーソルを「押す前の状態」へ正確に戻す手段が無い
        if (!await TrySaveBeforeTransitionAsync()) return;

        // カーソルを隠す（セーブ待機中の表示を防ぐ）。
        // 入力ポーリングの表示復帰を無効化するため lockState=Locked も設定する。
        // フライト中は Update() が IsMovingToPlanet で早期 return するためカメラは動かない。
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        // 移動先の惑星を飛行前に再表示・処理再開する（接近中も描画されるようにするため）。
        // マルチプレイ中は両惑星とも常時アクティブだが、再表示は冪等なのでそのまま呼んでよい
        if (m_SuspendDepartedPlanet)
        {
            ResumePlanetDestination(destinationId);
        }

        // BGMはワープ開始と同時に切り替える（AudioManager側でフェードされる）
        AudioManager.Instance?.PlayBgm(definition.Bgm);

        // カジノ惑星へ向かうときだけ着地地点（Portal）を指定する。本星への帰還は従来どおり
        Transform arrivalAnchor = definition.ArrivalPoint;

        if (m_UseWarpTravel && m_WarpOverlayShader != null)
        {
            // ワープ演出（加速→テレポート→減速着地）で移動する。
            // 画面が完全に覆われた瞬間（フラッシュ最大）にHUDの表示切替を行い、切替が見えないようにする。
            // カジノ惑星の経路グラフ（数秒級の同期構築）も、止まっても見えないこの瞬間に作る。
            await PlayWarpTravelAsync(destinationPlanet, arrivalAnchor,
                () =>
                {
                    ApplyPlanetDestinationHud(destinationId);
                    if (toCasino) RequestCasinoPlanetPathGraph();
                }, definition.ArrivalLookAt);
        }
        else
        {
            // フォールバック: 従来のカメラ飛行移動（画面を覆う演出が無いため従来どおり演出後に切替）
            await m_Home_CameraMoveCtrl.TravelToPlanetAsync(
                destinationPlanet, m_PlanetTravelHoverHeight, m_PlanetTravelDuration, m_PlanetTravelEase,
                arrivalAnchor, definition.ArrivalLookAt);

            ApplyPlanetDestinationHud(destinationId);
            if (toCasino) RequestCasinoPlanetPathGraph();
        }

        CompletePlanetDestinationArrival(destinationId, departedId, departedPlanet);
    }

    /// <summary>
    /// カジノ惑星の経路グラフの構築を要求する。構築済みなら何もしない。
    /// カジノ惑星の SphericalPathfinder は「要求されるまで作らない」設定にしてあり
    /// （起動直後に止める惑星のグラフを起動中に作るのは丸ごと無駄なため）、
    /// 装飾モブのスポナーはグラフの完成を待ってから湧く。
    /// ⚠️ 構築は数秒級の同期処理。画面が覆われている瞬間（ワープのフラッシュ最大・起動の黒画面）で呼ぶこと。
    /// </summary>
    void RequestCasinoPlanetPathGraph()
    {
        if (m_CasinoPlanetCtrl == null) return;

        // ⚠️ 例外を外へ出さないこと。ワープの onFullyCovered から呼ばれるので、ここで投げると
        //    到着処理（CompletePlanetArrival）が飛び、見た目はカジノ惑星なのに滞在フラグが本星のままになる。
        try
        {
            m_CasinoPlanetCtrl.Pathfinder?.RequestGraphBuild();
        }
        catch (Exception e)
        {
            Debug.LogError($"[RequestCasinoPlanetPathGraph] カジノ惑星の経路グラフ構築に失敗: {e}");
        }
    }

    // カジノ惑星のモブスポナー参照キャッシュ（カジノ惑星が非アクティブでも取得できるよう includeInactive で解決）
    CasinoPlanetMobSpawner m_CasinoPlanetMobSpawnerCache;

    CasinoPlanetMobSpawner ResolveCasinoMobSpawner()
    {
        // スポナーはシーン直下（カジノ惑星の子ではない）に配置されるため、惑星配下だけを探すと取得できず、
        // Suspend/Resume が黙って no-op になっていた。非アクティブ化後でも解決できるよう、
        // シーン全体から（Inactive 含めて）解決する。
        if (m_CasinoPlanetMobSpawnerCache == null)
            m_CasinoPlanetMobSpawnerCache = FindAnyObjectByType<CasinoPlanetMobSpawner>(FindObjectsInactive.Include);
        return m_CasinoPlanetMobSpawnerCache;
    }

    /// <summary>
    /// 出発元の惑星を停止する。生成済みNPC/モブを破棄したうえで、惑星を遠景モードにする
    /// （m_KeepDepartedPlanetVisible が false なら従来どおり丸ごと非アクティブ化する）。
    /// </summary>
    /// <param name="planet">停止対象の惑星</param>
    /// <param name="isCasino">対象がカジノ惑星なら true（本星なら false）</param>
    void SuspendPlanet(PlanetCtrl planet, bool isCasino)
    {
        if (planet == null) return;

        // NPC/モブはシーン直下に生成されるため、惑星を止める前に個別に破棄・停止する
        if (isCasino)
            ResolveCasinoMobSpawner()?.SuspendSpawning();
        else
            NpcSpawnManager.Instance?.SuspendSpawning();

        ApplyDepartedPlanetSuspension(planet, isCasino);
    }

    /// <summary>
    /// 出発元の惑星の「止め方」を適用する。遠景モードで空に残すか、丸ごと非アクティブ化するか。
    /// 惑星間移動と起動時の軽量化で同じ止め方になるよう、どちらもここを通す。
    /// </summary>
    /// <param name="planet">停止対象の惑星</param>
    /// <param name="isCasino">対象がカジノ惑星なら true（本星なら false）</param>
    void ApplyDepartedPlanetSuspension(PlanetCtrl planet, bool isCasino)
    {
        if (planet == null) return;

        if (!m_KeepDepartedPlanetVisible)
        {
            // ⚠️ 順序が重要。非アクティブ化を先に済ませてから遠景モードを解除する。
            //    逆にすると、解除で数千個の OnEnable が同期発火し（散布物3.4万個の BRG 構築や
            //    建築オブジェクトの BRG 生成まで走る）、その直後の SetActive(false) が全部捨てる。
            //    非アクティブな GameObject への enabled = true は OnEnable を呼ばないので、
            //    この順序なら復元表だけが正しく畳まれ、「非アクティブかつ遠景モード」という
            //    2ビットに分かれた状態も残らない。
            planet.gameObject.SetActive(false);
            PlanetDistantView.ExitIfDistant(planet.gameObject);
            return;
        }

        // 散布物を動かし続けるのはカジノ惑星だけ。ホーム惑星はカジノ惑星の縁からしか見えず、
        // 建築オブジェクトも草も判別できないため止める（2026-08-12 の方針）。
        PlanetDistantView.Attach(planet.gameObject)?.EnterDistantMode(keepScatter: isCasino);
    }

    /// <summary>
    /// 到着先の惑星を再表示・処理再開する。遠景モードを解除して惑星ルートを再アクティブ化し、
    /// NPC/モブの再スポーンを開始する。どちらの止め方から復帰しても同じ状態になる。
    /// </summary>
    /// <param name="planet">再開対象の惑星</param>
    /// <param name="isCasino">対象がカジノ惑星なら true（本星なら false）</param>
    void ResumePlanet(PlanetCtrl planet, bool isCasino)
    {
        if (planet == null) return;

        // スポナーへ Resume する前に必ずルートを有効化する（NpcSpawnManager が惑星ルート配下の場合に備える）
        planet.gameObject.SetActive(true);

        // 遠景モードで止めていた場合はここで挙動を戻す。止めていなければ何もしない
        PlanetDistantView.ExitIfDistant(planet.gameObject);

        if (isCasino)
            ResolveCasinoMobSpawner()?.ResumeSpawning();
        else
            NpcSpawnManager.Instance?.ResumeSpawning();
    }

    /// <summary>
    /// 惑星が完全に稼働しているか（非アクティブでも遠景モードでもないか）。
    /// ⚠️ 遠景モードの惑星はルートがアクティブなので activeSelf だけでは見分けられない。
    /// </summary>
    static bool IsPlanetFullyActive(PlanetCtrl planet)
    {
        if (planet == null) return false;

        return planet.gameObject.activeSelf
            && !PlanetDistantView.IsInDistantMode(planet.gameObject);
    }

    /// <summary>
    /// 惑星間移動で「画面が覆われた瞬間」に行うHUDの表示切替。
    /// 到着先がカジノ惑星ならホームHUDを退避し、ホーム惑星なら退避したHUDを復元する。
    /// </summary>
    void ApplyPlanetTravelHudSwitch(bool toCasino)
    {
        if (toCasino)
            HideHomeUiForCasinoPlanet();
        else
            RestoreHomeUiForCasinoPlanet();
    }

    /// <summary>
    /// 惑星への到着後に行う状態の確定。
    /// 滞在フラグ・カジノボタン文言・出発元惑星の停止・セッション同期をまとめて通す。
    /// 惑星間移動（TravelBetweenPlanetsAsync）とタイトル復帰（ReturnToHomePlanetForTitleAsync）の
    /// 両方から必ずここを通すことで、片方だけ状態が取り残されるのを防ぐ。
    /// </summary>
    void CompletePlanetArrival(bool toCasino, PlanetCtrl departedPlanet)
    {
        CompletePlanetDestinationArrival(toCasino ? SpaceCasino.RabbitHomeworld.GamePlanetId.Casino :
            SpaceCasino.RabbitHomeworld.GamePlanetId.Home, m_CurrentPlanetId, departedPlanet);
    }

    void CompletePlanetDestinationArrival(SpaceCasino.RabbitHomeworld.GamePlanetId destination,
        SpaceCasino.RabbitHomeworld.GamePlanetId departedId, PlanetCtrl departedPlanet)
    {
        bool toCasino = destination == SpaceCasino.RabbitHomeworld.GamePlanetId.Casino;
        m_CurrentPlanetId = destination;
        if (destination == SpaceCasino.RabbitHomeworld.GamePlanetId.Home ||
            destination == SpaceCasino.RabbitHomeworld.GamePlanetId.Casino)
            SpaceCasino.UI.TutorialFlow.Arrived(toCasino);

        // 到着状態が確定したのでカジノボタンのラベル（カジノへ行く / 惑星に戻る）を更新する
        UpdateCasinoButtonLabel(m_CurrentLanguage);

        // チュートリアルの「カジノへ行く」判定。到着が確定したここで通知する
        // （出発時点で通知すると、移動を中断されても達成になってしまう）
        if (toCasino)
            SpaceCasino.UI.TutorialQuestCtrl.Notify(SpaceCasino.UI.TutorialQuestId.EnterCasino);

        // 到着後に出発元の惑星を止め、NPC/モブの処理を停止して軽量化する（既定では遠景モードで空に残す）。
        // マルチプレイ中は他プレイヤーが出発元惑星に残っている可能性があるためスキップする
        // （止まった惑星の上に相手アバターが浮遊するのを防ぐ。軽量化はセッション終了時に復元）
        if (m_SuspendDepartedPlanet && !SpaceCasino.Network.MultiplayerSession.IsActive)
        {
            SuspendPlanetDestination(departedId);
        }

        // 滞在場所をセッションメンバーへ同期する（追従ボタン・メンバーリスト表示・
        // 別の場所にいるアバターの非表示に使う）。
        // ⚠️ m_IsAtCasinoPlanet はこの関数の手前で更新済みなので、ここは現在値から解決してよい。
        SpaceCasino.Network.NetworkPlayerAvatar.PushLocalLocation();

        // 物語の吹き出し（カジノ入退場）。往路・復路の両方がここを通る。
        if (destination == SpaceCasino.RabbitHomeworld.GamePlanetId.Home ||
            destination == SpaceCasino.RabbitHomeworld.GamePlanetId.Casino)
            SpaceCasino.Story.StoryDirector.Notify(SpaceCasino.Story.StoryTriggerId.PlanetArrival);
    }

    /// <summary>
    /// タイトル復帰の前段：カジノ惑星滞在中にホーム惑星へ戻す。
    ///
    /// ⚠️ カジノ惑星滞在中はホーム惑星が止められている（遠景モード、または非アクティブ）。
    ///    ここを通さずにタイトルへ戻ると、周回カメラが「挙動の止まった惑星」を回ることになる。
    /// BGM はタイトル側で切り替え済みのため、ここでは触らない。
    /// </summary>
    async UniTask ReturnToHomePlanetForTitleAsync()
    {
        var departedId = m_CurrentPlanetId;
        var departedPlanet = ResolvePlanetDestination(departedId)?.Root;
        PlanetCtrl homePlanet = SaveManager.Instance != null ? SaveManager.Instance.GetPlanetCtrl() : null;

        if (homePlanet == null || m_Home_CameraMoveCtrl == null)
        {
            Debug.LogWarning("[ReturnToHomePlanetForTitle] ホーム惑星またはカメラ制御が見つかりません。状態だけ戻します。");
            ApplyPlanetDestinationHud(SpaceCasino.RabbitHomeworld.GamePlanetId.Home);
            CompletePlanetArrival(false, null);
            return;
        }

        // 帰還先の惑星を先に再表示・処理再開する（惑星間移動と同じ手順）
        if (m_SuspendDepartedPlanet)
        {
            ResumePlanet(homePlanet, false);
        }

        if (m_UseWarpTravel && m_WarpOverlayShader != null)
        {
            await PlayWarpTravelAsync(homePlanet, null, () => ApplyPlanetDestinationHud(SpaceCasino.RabbitHomeworld.GamePlanetId.Home));
        }
        else
        {
            await m_Home_CameraMoveCtrl.TravelToPlanetAsync(
                homePlanet, m_PlanetTravelHoverHeight, m_PlanetTravelDuration, m_PlanetTravelEase, null);

            ApplyPlanetDestinationHud(SpaceCasino.RabbitHomeworld.GamePlanetId.Home);
        }

        CompletePlanetDestinationArrival(SpaceCasino.RabbitHomeworld.GamePlanetId.Home, departedId, departedPlanet);
    }

    /// <summary>
    /// 起動時、本星に滞在した状態で始まる場合にカジノ惑星を停止する。
    /// スキャン（IsReady）完了を待ってから止めることで、再表示時の状態を安定させる。
    /// 止め方は惑星間移動と同じ（遠景モード or 非アクティブ化）。
    /// </summary>
    async UniTaskVoid SuspendCasinoPlanetOnBootAsync()
    {
        InitializeRabbitHomeworldUiAsync().Forget();
        InitializeSnagonHomeworldSuspensionAsync().Forget();
        if (m_CasinoPlanetCtrl == null) return;

        // 起動直後の初期スポーンを抑止する（IsReady 待機の前に停止フラグを立てる）
        ResolveCasinoMobSpawner()?.SuspendSpawning();

        try
        {
            await UniTask.WaitUntil(() => m_CasinoPlanetCtrl.IsReady,
                cancellationToken: this.GetCancellationTokenOnDestroy());
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // ⚠️ 待機のあいだに滞在先が変わっていないか見直すこと。
        //    旧実装（SetActive(false)）なら、居るはずの惑星を止めれば目の前から消えて即座に分かった。
        //    遠景モードは見た目が残るぶん、間違えると「惑星は見えているのに素通りして落ちる・
        //    何にも触れない」という静かな壊れ方になる。
        if (m_IsAtCasinoPlanet || SpaceCasino.Network.MultiplayerSession.IsActive) return;

        if (m_CasinoPlanetCtrl != null)
            ApplyDepartedPlanetSuspension(m_CasinoPlanetCtrl, isCasino: true);
    }

    /// <summary>
    /// ワープ演出（オーバーレイ＋カメラ加速テレポート）で惑星間を移動する。
    /// オーバーレイとカメラは同一の秒数タイムラインで並走し、
    /// フラッシュが画面を覆いきった直後の保持区間中にカメラ側がテレポートする。
    /// </summary>
    async UniTask PlayWarpTravelAsync(PlanetCtrl destinationPlanet, Transform arrivalAnchor = null,
        Action onFullyCovered = null, Transform arrivalLookAt = null)
    {
        CreateRuntimeWarpOverlay();

        // ドローンのスラスター演出を点火する（finally で必ず消灯する）
        PlayerDroneSignals.SetThruster(true);

        // ワープSE（未登録の場合は null が返り無音で進行する）
        AudioSource warpSeSource = AudioManager.Instance?.PlaySE(SeType.PlanetWarp, ignoreLimit: true);

        try
        {
            UniTask overlayTask = AnimateWarpOverlayAsync(onFullyCovered);
            UniTask cameraTask = m_Home_CameraMoveCtrl.WarpToPlanetAsync(
                destinationPlanet, m_PlanetTravelHoverHeight,
                m_WarpAccelDuration, m_WarpFlashInDuration, m_WarpHoldDuration, m_WarpDecelDuration,
                arrivalAnchor, arrivalLookAt);

            await UniTask.WhenAll(overlayTask, cameraTask);
        }
        finally
        {
            PlayerDroneSignals.SetThruster(false);
            AudioManager.Instance?.FadeOutAndStopSE(warpSeSource, m_WarpDecelDuration);
            CleanupWarpOverlayResources();
        }
    }

    /// <summary>
    /// ワープオーバーレイのタイムライン制御。
    /// 加速（ストリーク立ち上げ）→ フラッシュイン → 保持 → フラッシュアウト＋ストリーク減衰。
    /// </summary>
    async UniTask AnimateWarpOverlayAsync(Action onFullyCovered = null)
    {
        if (m_RuntimeWarpOverlayMat == null)
        {
            // オーバーレイが生成できない場合でもHUD切替は行う（見え方は従来同等になる）
            onFullyCovered?.Invoke();
            return;
        }

        // 加速フェーズ: 星流しストリークを立ち上げる
        await DOTween.To(
            () => m_RuntimeWarpOverlayMat.GetFloat("_Intensity"),
            x => m_RuntimeWarpOverlayMat.SetFloat("_Intensity", x),
            1f, m_WarpAccelDuration
        ).SetEase(Ease.InQuad).SetLink(m_RuntimeWarpOverlayCanvasObject).ToUniTask();

        // フラッシュイン: 画面を完全に覆う（この裏でカメラ側がテレポートする）
        await DOTween.To(
            () => m_RuntimeWarpOverlayMat.GetFloat("_Flash"),
            x => m_RuntimeWarpOverlayMat.SetFloat("_Flash", x),
            1f, m_WarpFlashInDuration
        ).SetEase(Ease.InQuad).SetLink(m_RuntimeWarpOverlayCanvasObject).ToUniTask();

        // 画面が完全に覆われた瞬間。HUDの表示切替をここで行い、切替が見えないようにする。
        onFullyCovered?.Invoke();

        // フラッシュ保持
        await UniTask.Delay((int)(m_WarpHoldDuration * 1000f), cancellationToken: this.GetCancellationTokenOnDestroy());

        // フラッシュアウト＋ストリーク減衰（減速着地と並走）
        Tween flashOutTw = DOTween.To(
            () => m_RuntimeWarpOverlayMat.GetFloat("_Flash"),
            x => m_RuntimeWarpOverlayMat.SetFloat("_Flash", x),
            0f, m_WarpDecelDuration * 0.6f
        ).SetEase(Ease.OutQuad).SetLink(m_RuntimeWarpOverlayCanvasObject);

        Tween streakOutTw = DOTween.To(
            () => m_RuntimeWarpOverlayMat.GetFloat("_Intensity"),
            x => m_RuntimeWarpOverlayMat.SetFloat("_Intensity", x),
            0f, m_WarpDecelDuration
        ).SetEase(Ease.OutQuad).SetLink(m_RuntimeWarpOverlayCanvasObject);

        await UniTask.WhenAll(flashOutTw.ToUniTask(), streakOutTw.ToUniTask());
    }

    /// <summary>
    /// ワープオーバーレイ用のフルスクリーンCanvasとImageをランタイム生成する。
    /// グリッチ遷移（CreateRuntimeSceneTransitionGlitchImage）と同じパターンだが、
    /// 画面キャプチャは行わず、ライブ描画の上へ半透明シェーダーを重ねる。
    /// </summary>
    void CreateRuntimeWarpOverlay()
    {
        CleanupWarpOverlayResources();

        if (m_WarpOverlayShader == null) return;

        m_RuntimeWarpOverlayMat = new Material(m_WarpOverlayShader);
        m_RuntimeWarpOverlayMat.SetFloat("_Intensity", 0f);
        m_RuntimeWarpOverlayMat.SetFloat("_Flash", 0f);

        m_RuntimeWarpOverlayCanvasObject = new GameObject(
            "PlanetWarpOverlayCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster)
        );
        DontDestroyOnLoad(m_RuntimeWarpOverlayCanvasObject);

        if (m_RuntimeWarpOverlayCanvasObject.TryGetComponent<Canvas>(out var canvas))
        {
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
        }

        if (m_RuntimeWarpOverlayCanvasObject.TryGetComponent<CanvasScaler>(out var canvasScaler))
        {
            canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            canvasScaler.referenceResolution = new Vector2(1920f, 1080f);
            canvasScaler.matchWidthOrHeight = 0.5f;
        }

        GameObject imageObject = new GameObject(
            "PlanetWarpOverlayImage",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );
        imageObject.transform.SetParent(m_RuntimeWarpOverlayCanvasObject.transform, false);

        if (imageObject.TryGetComponent<RectTransform>(out var rectTransform))
        {
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
            rectTransform.localScale = Vector3.one;
            rectTransform.localRotation = Quaternion.identity;
            rectTransform.anchoredPosition3D = Vector3.zero;
        }

        if (imageObject.TryGetComponent<Image>(out var image))
        {
            image.color = Color.white;
            image.raycastTarget = false;
            image.material = m_RuntimeWarpOverlayMat;
            m_RuntimeWarpOverlayImage = image;
        }
    }

    /// <summary>
    /// ワープオーバーレイのランタイム資源を破棄する。
    /// Canvas破棄によりSetLinkされたTweenも自動的にKillされる。
    /// </summary>
    void CleanupWarpOverlayResources()
    {
        if (m_RuntimeWarpOverlayCanvasObject != null)
        {
            Destroy(m_RuntimeWarpOverlayCanvasObject);
            m_RuntimeWarpOverlayCanvasObject = null;
        }

        m_RuntimeWarpOverlayImage = null;

        if (m_RuntimeWarpOverlayMat != null)
        {
            Destroy(m_RuntimeWarpOverlayMat);
            m_RuntimeWarpOverlayMat = null;
        }
    }

    void DisableEventSystemsInScene(string sceneName)
    {
        Scene scene = SceneManager.GetSceneByName(sceneName);
        if (!scene.IsValid() || !scene.isLoaded)
            return;

        GameObject[] rootObjects = scene.GetRootGameObjects();
        foreach (GameObject rootObject in rootObjects)
        {
            if (rootObject == null) continue;

            EventSystem[] eventSystems = rootObject.GetComponentsInChildren<EventSystem>(true);
            foreach (EventSystem eventSystem in eventSystems)
            {
                if (eventSystem == null || !eventSystem.enabled) continue;

                eventSystem.SetSelectedGameObject(null);
                eventSystem.enabled = false;
            }
        }
    }

    public void SetSaveCameraPos()
    {
        m_SavedCameraPosition = StartSceneManager.Instance.InitialPlanetPlayerPos;
        m_SavedCameraRotation = StartSceneManager.Instance.InitialPlanetPlayerRot;
    }

    /// <summary>着地演出の完了を待つ上限秒数。超えたら HUD を出して先へ進む。</summary>
    const float TITLE_LANDING_TOUCHDOWN_TIMEOUT_SECONDS = 25f;

    /// <summary>タイトルからの着地が完了したか（HUD のフェードイン待ちに使う）。</summary>
    bool m_HasTitleLandingTouchdown;

    /// <summary>
    /// 着地演出の第2段（降下）が始まったときに Home_CameraMoveCtrl から呼ばれる。
    /// ここで概観モードを降ろす。第1段のあいだは概観モードのままにしておくことで、
    /// ドローンの手を「スラスター点火＝登場の合図」だけで出せる。
    /// </summary>
    public void OnLandingDescentPhaseStarted()
    {
        onOverviewMode = false;
    }

    /// <summary>
    /// タイトルからの着地完了を待つ。演出が走らない経路のために上限秒数で打ち切る。
    /// </summary>
    async UniTask WaitForTitleLandingTouchdownAsync(float timeoutSeconds)
    {
        if (m_HasTitleLandingTouchdown) return;

        float deadline = Time.realtimeSinceStartup + Mathf.Max(0f, timeoutSeconds);
        await UniTask.WaitUntil(
            () => m_HasTitleLandingTouchdown || Time.realtimeSinceStartup >= deadline,
            cancellationToken: this.GetCancellationTokenOnDestroy());

        if (!m_HasTitleLandingTouchdown)
        {
            Debug.LogWarning("[GameStartButton] 着地演出の完了を待てなかったため、HUD を表示します。");
        }
    }

    /// <summary>
    /// タイトルからホーム惑星へ降り立つ演出の入口。周回ループの終わりから呼ばれる。
    /// 概観モードのトグル（SwitchToCamera）とは別経路にしてある。
    /// </summary>
    public void DescendFromTitle()
    {
        DescendFromTitleAsync().Forget();
    }

    async UniTaskVoid DescendFromTitleAsync()
    {
        if (m_isMovingToggleCamera) return;
        if (!IsAtHomePlanet || m_IsMovingToPlanet) return;
        if (m_Home_CameraMoveCtrl == null) return;

        m_isMovingToggleCamera = true;

        // 降下中はメニュー開閉を含むプレイヤー操作を全面的に止める
        BeginCinematicInputBlock();

        try
        {
            // ⚠️ ここで onOverviewMode を降ろしてはならない。
            //    降ろすと PlayerDroneFirstPersonView の表示ゲートが開き、
            //    回り込みの最初からドローンの手が出てしまう。
            //    第2段（降下）の開始時に OnLandingDescentPhaseStarted() から降ろす。
            //    その間ドラッグへ入られないことは m_isMovingToggleCamera が担保する。

            await m_Home_CameraMoveCtrl.DescendFromTitleAsync(this.GetCancellationTokenOnDestroy());

            m_HasTitleLandingTouchdown = true;

            // ⚠️ ここで InitializePlanetCameraState を呼ぶ必要はない。
            //    降下演出が m_CurrentRotation / m_Pitch / m_Distance を直接作っており、
            //    最終フレームがそのままゲーム中のカメラ状態になっているため。
            //    呼ぶと LookRotation による再導出でロールが落ち、視点がわずかに飛ぶ。
            CameraManager.Instance?.UpdateDynamicLodBias(m_Home_CameraMoveCtrl.CurrentDistance);
        }
        finally
        {
            EndCinematicInputBlock();
            m_isMovingToggleCamera = false;
        }

        EnableHomeGameplayCameraControl();
    }

    /// <summary>
    /// タイトルの周回軌道へ戻る上昇演出の入口。<see cref="DescendFromTitleAsync"/> の対。
    /// カメラ制御の再有効化は行わない（呼び出し側が RestartOrbit でタイトル状態へ移すため）。
    /// </summary>
    async UniTask AscendToTitleAsync()
    {
        if (m_Home_CameraMoveCtrl == null) return;

        m_isMovingToggleCamera = true;
        BeginCinematicInputBlock();
        try
        {
            await m_Home_CameraMoveCtrl.AscendToTitleAsync(this.GetCancellationTokenOnDestroy());
        }
        finally
        {
            EndCinematicInputBlock();
            m_isMovingToggleCamera = false;
        }
    }

    public void SwitchToCamera_Event()
    {
        SwitchToCamera().Forget();
    }

    // カメラの切り替え
    public async UniTaskVoid SwitchToCamera()
    {
        if (m_isMovingToggleCamera) return;
        // カジノ惑星滞在中・惑星間移動中は概観カメラ切替を行わない（保存座標が本星基準のため）
        if (!IsAtHomePlanet || m_IsMovingToPlanet) return;
        m_isMovingToggleCamera = true;
        if (onOverviewMode)
        {
            m_Home_CameraMoveCtrl?.StopOverviewOrbitDrag();
            Vector3[] path = CalculateCameraPath(m_Home_CameraMoveCtrl.transform.position, m_SavedCameraPosition);
            Tween posTw = m_Home_CameraMoveCtrl.transform.DOPath(path, 1.0f, PathType.CatmullRom).SetEase(m_CameraMoveEase);
            Tween rotTw = m_Home_CameraMoveCtrl.transform.DORotate(m_SavedCameraRotation, 1.0f).SetEase(m_CameraMoveEase);

            await UniTask.WhenAll(
                posTw.ToUniTask(),
                rotTw.ToUniTask()
            );

            onOverviewMode = false;

            // 惑星カメラの状態を現在のカメラ位置・回転から初期化
            m_Home_CameraMoveCtrl.InitializePlanetCameraState();
            // 概観モード用のLOD無効化を解除し、現在のズーム距離に応じた値へ戻す
            CameraManager.Instance?.UpdateDynamicLodBias(m_Home_CameraMoveCtrl.CurrentDistance);

            m_isMovingToggleCamera = false;
            EnableHomeGameplayCameraControl();
            return;
        }
        else
        {
            m_Home_CameraMoveCtrl?.StopOverviewOrbitDrag();
            m_SavedCameraPosition = m_Home_CameraMoveCtrl.transform.position;
            m_SavedCameraRotation = m_Home_CameraMoveCtrl.transform.eulerAngles;
            Vector3[] path = CalculateCameraPath(m_Home_CameraMoveCtrl.transform.position, OverviewCamPos.position);
            Tween posTw = m_Home_CameraMoveCtrl.transform.DOPath(path, 1.0f, PathType.CatmullRom).SetEase(m_CameraMoveEase);
            Tween rotTw = m_Home_CameraMoveCtrl.transform.DORotate(OverviewCamPos.eulerAngles, 1.0f).SetEase(m_CameraMoveEase);
            onOverviewMode = true;
            // 概観カメラは惑星から大きく離れるためLODを実質無効化し、オブジェクトの消失を防ぐ
            // （BRG が描く建築オブジェクトは lodBias ではなく概観プロファイルの距離設定で決まる）
            CameraManager.Instance?.ApplyOverviewLodBiasOverride();

            await UniTask.WhenAll(
                posTw.ToUniTask(),
                rotTw.ToUniTask()
            );

            m_isMovingToggleCamera = false;
            return;
        }
    }

    Vector3[] CalculateCameraPath(Vector3 start, Vector3 end)
    {
        Vector3 planetCenter = m_PlanetTransform.position;

        float planetRadius = 5f;        if (m_PlanetTransform.TryGetComponent<SphereCollider>(out SphereCollider sphereCollider))
        {
            planetRadius = sphereCollider.radius * Mathf.Max(m_PlanetTransform.lossyScale.x, m_PlanetTransform.lossyScale.y, m_PlanetTransform.lossyScale.z);
        }
        
        float safeDistance = planetRadius + 10f;
        
        float startDist = Vector3.Distance(start, planetCenter);
        float endDist = Vector3.Distance(end, planetCenter);
        float maxDist = Mathf.Max(startDist, endDist);
        
        Vector3 dirStart = (start - planetCenter).normalized;
        Vector3 dirEnd = (end - planetCenter).normalized;
        Vector3 arcAxis = Vector3.Cross(dirStart, dirEnd);
        
        if (arcAxis.magnitude < 0.01f)
        {
            return new Vector3[] { start, end };
        }
        
        arcAxis.Normalize();
        
        int waypointCount = 7;
        Vector3[] waypoints = new Vector3[waypointCount];
        waypoints[0] = start;
        waypoints[waypointCount - 1] = end;
        
        float angle = Vector3.Angle(dirStart, dirEnd);
        
        for (int i = 1; i < waypointCount - 1; i++)
        {
            float t = (float)i / (waypointCount - 1);
            float currentAngle = angle * t;
            
            Vector3 rotatedDir = Quaternion.AngleAxis(currentAngle, arcAxis) * dirStart;
            
            float distanceAtT = Mathf.Lerp(startDist, endDist, t);
            distanceAtT = Mathf.Max(distanceAtT, safeDistance);
            
            waypoints[i] = planetCenter + rotatedDir * distanceAtT;
        }
        
        return waypoints;
    }
}
