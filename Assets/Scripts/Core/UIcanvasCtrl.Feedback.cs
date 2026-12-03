using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.Feedback;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public partial class UIcanvasCtrl : MonoBehaviour
{
    [Serializable]
    public class FeedbackUI
    {
        [Tooltip("フィードバック入力ダイアログのルート CanvasGroup（初期状態は非アクティブ）")]
        public CanvasGroup RootGroup;

        [Tooltip("入力欄などをまとめた本体グループ。同意ダイアログ表示中は操作不可にする")]
        public CanvasGroup FormGroup;

        [Tooltip("カテゴリ選択ドロップダウン（バグ報告／要望／感想／その他）")]
        public TMP_Dropdown CategoryDropdown;

        [Tooltip("本文入力欄（複数行）")]
        public TMP_InputField BodyInput;

        [Tooltip("文字数カウンタ表示（例: 123 / 1000）")]
        public TMP_Text CharCountText;

        [Tooltip("スクリーンショットを添付するかどうかのトグル（既定オン）")]
        public Toggle AttachScreenshotToggle;

        [Tooltip("添付されるスクリーンショットのプレビュー表示")]
        public RawImage ScreenshotPreview;

        [Tooltip("同時に送られる環境情報のプレビュー表示")]
        public TMP_Text MetaSummaryText;

        [Tooltip("送信ボタン")]
        public Button SendButton;

        [Tooltip("閉じるボタン")]
        public Button CancelButton;

        [Tooltip("送信状態の表示（送信中／完了／失敗）")]
        public TMP_Text StatusText;

        [Header("初回同意ダイアログ")]
        [Tooltip("初回のみ表示する同意ダイアログのルート CanvasGroup（初期状態は非アクティブ）")]
        public CanvasGroup ConsentGroup;

        [Tooltip("同意ダイアログの本文 TMP（送信される内容の説明）")]
        public TMP_Text ConsentBodyText;

        [Tooltip("同意する（送信を続ける）ボタン")]
        public Button ConsentAgreeButton;

        [Tooltip("同意しない（閉じる）ボタン")]
        public Button ConsentDeclineButton;

        [Header("スクリーンショット撮影時に一時的に隠す Canvas")]
        [Tooltip("キャプチャの1フレームだけ enabled=false にする Canvas 群（UI が写り込まないようにする）")]
        public Canvas[] HideCanvasesOnCapture;

        [Header("多言語テキスト（未設定なら日本語の既定文言を使う）")]
        public TextImport.TextDataSO CategoryBugText;
        public TextImport.TextDataSO CategoryRequestText;
        public TextImport.TextDataSO CategoryImpressionText;
        public TextImport.TextDataSO CategoryOtherText;
        public TextImport.TextDataSO StatusSendingText;
        public TextImport.TextDataSO StatusSuccessText;
        public TextImport.TextDataSO StatusFailedText;
        public TextImport.TextDataSO StatusEmptyBodyText;
        public TextImport.TextDataSO StatusCooldownText;
        public TextImport.TextDataSO StatusSessionLimitText;
        public TextImport.TextDataSO StatusNotConfiguredText;
    }

    [Header("フィードバック")]
    [Tooltip("ゲーム内フィードバックUIの参照セット。未設定のシーンでは機能ごと無効になる")]
    [SerializeField] FeedbackUI m_Feedback = new FeedbackUI();

    /// <summary>同意状態を保存する PlayerPrefs キー。開示内容を変えたら CONSENT_VERSION を上げて再同意させる。</summary>
    const string FEEDBACK_CONSENT_KEY = "SpaceCasino.Feedback.ConsentVersion";

    const int FEEDBACK_CONSENT_VERSION = 1;

    bool m_IsFeedbackVisible;

    bool m_IsFeedbackSending;

    // クールダウンと送信回数は「セッション内」の制限。
    // このプロジェクトはドメインリロード無効設定のため、static ではなくインスタンスフィールドで持つ
    // （static にすると Play モードをまたいで値が残る）。
    float m_LastFeedbackSentTime = -99999f;

    int m_FeedbackSentCountThisSession;

    Texture2D m_FeedbackScreenshot;

    CancellationTokenSource m_FeedbackSendCts;

    /// <summary>フィードバックUIが表示中かどうか（カメラ入力ゲート・ESC 処理から参照）。</summary>
    public bool IsFeedbackVisible => m_IsFeedbackVisible;

    /// <summary>このシーンにフィードバックUIが配線されているかどうか。</summary>
#if PORTFOLIO_DEMO
    bool HasFeedbackUi => false;
#else
    bool HasFeedbackUi => m_Feedback != null && m_Feedback.RootGroup != null;
#endif

    // ------------------------------------------------------------------
    // 起動時の初期化
    // ------------------------------------------------------------------

    /// <summary>フィードバックUIのイベント配線と初期表示状態を整える。Start から一度だけ呼ぶ。</summary>
    void InitializeFeedbackUi()
    {
        if (!HasFeedbackUi) return;

        SetCanvasGroupVisible(m_Feedback.RootGroup, false);
        SetCanvasGroupVisible(m_Feedback.ConsentGroup, false);

        if (m_Feedback.BodyInput != null)
        {
            FeedbackConfigSO config = FeedbackConfigSO.Load();
            m_Feedback.BodyInput.characterLimit = config != null ? config.MaxBodyLength : 1000;
            m_Feedback.BodyInput.lineType = TMP_InputField.LineType.MultiLineNewline;
            m_Feedback.BodyInput.onValueChanged.RemoveListener(OnFeedbackBodyChanged);
            m_Feedback.BodyInput.onValueChanged.AddListener(OnFeedbackBodyChanged);
        }

        if (m_Feedback.SendButton != null)
        {
            m_Feedback.SendButton.onClick.RemoveListener(OnFeedbackSendButton);
            m_Feedback.SendButton.onClick.AddListener(OnFeedbackSendButton);
        }

        if (m_Feedback.CancelButton != null)
        {
            m_Feedback.CancelButton.onClick.RemoveListener(OnFeedbackCancelButton);
            m_Feedback.CancelButton.onClick.AddListener(OnFeedbackCancelButton);
        }

        if (m_Feedback.ConsentAgreeButton != null)
        {
            m_Feedback.ConsentAgreeButton.onClick.RemoveListener(OnFeedbackConsentAgreeButton);
            m_Feedback.ConsentAgreeButton.onClick.AddListener(OnFeedbackConsentAgreeButton);
        }

        if (m_Feedback.ConsentDeclineButton != null)
        {
            m_Feedback.ConsentDeclineButton.onClick.RemoveListener(OnFeedbackConsentDeclineButton);
            m_Feedback.ConsentDeclineButton.onClick.AddListener(OnFeedbackConsentDeclineButton);
        }

        if (m_Feedback.AttachScreenshotToggle != null)
        {
            m_Feedback.AttachScreenshotToggle.onValueChanged.RemoveListener(OnFeedbackAttachToggleChanged);
            m_Feedback.AttachScreenshotToggle.onValueChanged.AddListener(OnFeedbackAttachToggleChanged);
        }

        UpdateFeedbackLocalizedTexts(m_CurrentLanguage);
    }

    // ------------------------------------------------------------------
    // 開く / 閉じる
    // ------------------------------------------------------------------

    /// <summary>メニュー項目「ご意見を送る」。Inspector の Button.onClick から配線する。</summary>
    public void OnGameMenuFeedbackButton()
    {
        if (!HasFeedbackUi) return;
        if (!m_IsGameMenuVisible || m_ActiveGameMenuKind != GameMenuKind.System ||
            IsMultiplayerConnectionTransitionBusy) return;

        // メニューは畳んでからフィードバックUIを開く（カメラ制御の復元はフィードバック側に任せる）
        HideGameMenu(true, false);
        OpenFeedbackDialogAsync().Forget();
    }

    /// <summary>ホットキー（既定 F8）から呼ばれる開閉トグル。</summary>
    void ToggleFeedbackDialogFromHotkey()
    {
        if (!HasFeedbackUi) return;
        if (IsMultiplayerConnectionTransitionBusy) return;

        if (m_IsFeedbackVisible)
        {
            CloseFeedbackDialog();
            return;
        }

        // 送信中・建築配置中・カジノプレイ中・惑星移動中・緑化演出中・タイトル演出中は開かない
        if (m_IsFeedbackSending || onBuildMode || IsCasinoPlaying || m_IsMovingToPlanet ||
            IsGrowthCutscenePlaying || StartScene.IsAnimation)
            return;

        // 全画面メニューや設定が開いていれば、まずそれらを畳んでから開く
        if (m_IsGameMenuVisible)
            HideGameMenu(true, false);

        // タイトルのニュース詳細も畳む。開いたままにすると2枚のモーダルが重なり、
        // 表示の前後・ゲームパッドの選択先・キャンセルの行き先が食い違う
        TryCloseTitleNewsDetail();

        OpenFeedbackDialogAsync().Forget();
    }

    /// <summary>
    /// フィードバックUIを開く。
    /// UI を写さないため、開く前に対象 Canvas を1フレームだけ隠してスクリーンショットを撮る。
    /// </summary>
    async UniTaskVoid OpenFeedbackDialogAsync()
    {
        if (!HasFeedbackUi || m_IsFeedbackVisible) return;

        m_IsFeedbackVisible = true;

        FeedbackConfigSO config = FeedbackConfigSO.Load();
        int maxWidth = config != null ? config.ScreenshotMaxWidth : 1280;

        // 直前の画面（UI 抜き）をキャプチャしてプレビューに使う
        DisposeFeedbackScreenshot();
        Texture2D captured = await CaptureFeedbackScreenshotAsync(maxWidth);

        // await 中に閉じられていた場合は開かない。
        // このとき CloseFeedbackDialog の解放処理はキャプチャ完了より前に走っているため、
        // ここで撮れたテクスチャは自分で破棄しないと取り残される。
        if (!m_IsFeedbackVisible)
        {
            if (captured != null) Destroy(captured);
            return;
        }

        m_FeedbackScreenshot = captured;

        if (m_Feedback.BodyInput != null)
            m_Feedback.BodyInput.text = string.Empty;
        if (m_Feedback.CategoryDropdown != null)
            m_Feedback.CategoryDropdown.value = 0;
        if (m_Feedback.AttachScreenshotToggle != null)
            m_Feedback.AttachScreenshotToggle.isOn = m_FeedbackScreenshot != null;

        SetFeedbackStatus(string.Empty);
        UpdateFeedbackLocalizedTexts(m_CurrentLanguage);
        UpdateFeedbackScreenshotPreview();
        UpdateFeedbackMetaSummary();
        OnFeedbackBodyChanged(m_Feedback.BodyInput != null ? m_Feedback.BodyInput.text : string.Empty);

        SetCanvasGroupVisible(m_Feedback.RootGroup, true);

        // 初回のみ同意を取る。同意するまでフォームは操作させない
        bool needsConsent = PlayerPrefs.GetInt(FEEDBACK_CONSENT_KEY, 0) < FEEDBACK_CONSENT_VERSION;
        SetFeedbackConsentVisible(needsConsent);

        SE_InGameDialogueEnter();
        InvalidateNavigationTargetCache();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
    }

    /// <summary>フィードバックUIを閉じる。送信中はキャンセルしてから閉じる。</summary>
    public void CloseFeedbackDialog()
    {
        if (!HasFeedbackUi || !m_IsFeedbackVisible) return;

        m_IsFeedbackVisible = false;

        CancelFeedbackSend();
        SetCanvasGroupVisible(m_Feedback.ConsentGroup, false);
        SetCanvasGroupVisible(m_Feedback.RootGroup, false);
        DisposeFeedbackScreenshot();

        InvalidateNavigationTargetCache();
        RestoreGameplayCameraControlAfterModalUiClosed();
    }

    /// <summary>
    /// ESC 押下時、フィードバックUIが開いていればそれだけを閉じる。
    /// 閉じた場合は true を返し、呼び出し側は以降の ESC 処理を行わない。
    /// </summary>
    public bool TryCloseFeedbackDialog()
    {
        if (!m_IsFeedbackVisible) return false;

        // 送信中は誤操作で消えないようにする（キャンセルは閉じるボタンから行う）
        if (m_IsFeedbackSending) return true;

        CloseFeedbackDialog();
        return true;
    }

    void SetFeedbackConsentVisible(bool visible)
    {
        SetCanvasGroupVisible(m_Feedback.ConsentGroup, visible);

        if (m_Feedback.FormGroup != null)
        {
            m_Feedback.FormGroup.interactable = !visible;
            m_Feedback.FormGroup.blocksRaycasts = !visible;
        }
    }

    /// <summary>CanvasGroup の表示・操作可否をまとめて切り替える。</summary>
    static void SetCanvasGroupVisible(CanvasGroup group, bool visible)
    {
        if (group == null) return;

        group.alpha = visible ? 1f : 0f;
        group.interactable = visible;
        group.blocksRaycasts = visible;
        group.gameObject.SetActive(visible);
    }

    // ------------------------------------------------------------------
    // ボタンハンドラ
    // ------------------------------------------------------------------

    public void OnFeedbackCancelButton()
    {
        AudioManager.Instance.PlaySE(SeType.Cancel);
        CloseFeedbackDialog();
    }

    public void OnFeedbackConsentAgreeButton()
    {
        PlayerPrefs.SetInt(FEEDBACK_CONSENT_KEY, FEEDBACK_CONSENT_VERSION);
        PlayerPrefs.Save();

        AudioManager.Instance.PlaySE(SeType.ButtonClick);
        SetFeedbackConsentVisible(false);
        InvalidateNavigationTargetCache();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
    }

    public void OnFeedbackConsentDeclineButton()
    {
        AudioManager.Instance.PlaySE(SeType.Cancel);
        CloseFeedbackDialog();
    }

    void OnFeedbackAttachToggleChanged(bool isOn)
    {
        UpdateFeedbackScreenshotPreview();
    }

    void OnFeedbackBodyChanged(string value)
    {
        FeedbackConfigSO config = FeedbackConfigSO.Load();
        int limit = config != null ? config.MaxBodyLength : 1000;
        int length = value != null ? value.Length : 0;

        if (m_Feedback.CharCountText != null)
            m_Feedback.CharCountText.text = $"{length} / {limit}";

        if (m_Feedback.SendButton != null)
            m_Feedback.SendButton.interactable = !m_IsFeedbackSending && length > 0;
    }

    public void OnFeedbackSendButton()
    {
        if (m_IsFeedbackSending) return;
        SendFeedbackAsync().Forget();
    }

    // ------------------------------------------------------------------
    // 送信
    // ------------------------------------------------------------------

    async UniTaskVoid SendFeedbackAsync()
    {
        if (!HasFeedbackUi || m_IsFeedbackSending) return;

        FeedbackConfigSO config = FeedbackConfigSO.Load();
        if (config == null || !config.IsConfigured)
        {
            SetFeedbackStatus(GetFeedbackText(m_Feedback.StatusNotConfiguredText, "送信先が設定されていません。"));
            return;
        }

        string body = m_Feedback.BodyInput != null ? m_Feedback.BodyInput.text : string.Empty;
        if (string.IsNullOrWhiteSpace(body))
        {
            SetFeedbackStatus(GetFeedbackText(m_Feedback.StatusEmptyBodyText, "内容を入力してください。"));
            return;
        }

        if (m_FeedbackSentCountThisSession >= config.MaxSendsPerSession)
        {
            SetFeedbackStatus(GetFeedbackText(m_Feedback.StatusSessionLimitText, "このセッションで送信できる上限に達しました。"));
            return;
        }

        float elapsed = Time.realtimeSinceStartup - m_LastFeedbackSentTime;
        if (elapsed < config.CooldownSeconds)
        {
            int remain = Mathf.CeilToInt(config.CooldownSeconds - elapsed);
            string template = GetFeedbackText(m_Feedback.StatusCooldownText, "あと {0} 秒お待ちください。");
            SetFeedbackStatus(FormatFeedbackText(template, remain));
            return;
        }

        m_IsFeedbackSending = true;
        if (m_Feedback.SendButton != null)
            m_Feedback.SendButton.interactable = false;
        SetFeedbackStatus(GetFeedbackText(m_Feedback.StatusSendingText, "送信中..."));

        var report = new FeedbackReport
        {
            Category = GetSelectedFeedbackCategory(),
            Body = body.Trim(),
        };
        FeedbackContext.FillEnvironment(report);
        report.Language = m_CurrentLanguage.ToString();
        report.Scene = BuildFeedbackSceneLabel();
        report.Playtime = FeedbackContext.FormatSessionPlaytime();
        report.Chips = m_PlayerData != null ? m_PlayerData.StarChip.ToString() : "-";
        report.Network = BuildFeedbackNetworkLabel();
        report.Logs = FeedbackLogBuffer.GetMaskedLog(config.MaxLogEntries);

        byte[] jpeg = null;
        bool attach = m_Feedback.AttachScreenshotToggle == null || m_Feedback.AttachScreenshotToggle.isOn;
        if (attach && m_FeedbackScreenshot != null)
            jpeg = FeedbackScreenshot.EncodeJpeg(m_FeedbackScreenshot, config.ScreenshotJpegQuality);

        CancelFeedbackSend();
        m_FeedbackSendCts = new CancellationTokenSource();

        FeedbackSendResult result;
        try
        {
            result = await FeedbackSender.SendAsync(config, report, jpeg, m_FeedbackSendCts.Token);
        }
        catch (OperationCanceledException)
        {
            m_IsFeedbackSending = false;
            return;
        }

        m_IsFeedbackSending = false;

        if (result.Success)
        {
            m_LastFeedbackSentTime = Time.realtimeSinceStartup;
            m_FeedbackSentCountThisSession++;

            AudioManager.Instance.PlaySE(SeType.ButtonClick);
            CloseFeedbackDialog();
            ShowNotificationAsync(GetFeedbackText(m_Feedback.StatusSuccessText, "フィードバックを送信しました。ありがとうございます。")).Forget();
            return;
        }

        AudioManager.Instance.PlaySE(SeType.GetFailure);

        string failedTemplate = GetFeedbackText(m_Feedback.StatusFailedText, "送信に失敗しました（{0}）。");
        SetFeedbackStatus(FormatFeedbackText(failedTemplate, result.ErrorCode));

        if (m_Feedback.SendButton != null && m_Feedback.BodyInput != null)
            m_Feedback.SendButton.interactable = m_Feedback.BodyInput.text.Length > 0;
    }

    void CancelFeedbackSend()
    {
        if (m_FeedbackSendCts == null) return;

        m_FeedbackSendCts.Cancel();
        m_FeedbackSendCts.Dispose();
        m_FeedbackSendCts = null;
        m_IsFeedbackSending = false;
    }

    // ------------------------------------------------------------------
    // 表示更新
    // ------------------------------------------------------------------

    void SetFeedbackStatus(string message)
    {
        if (m_Feedback.StatusText == null) return;

        m_Feedback.StatusText.text = message ?? string.Empty;
        m_Feedback.StatusText.gameObject.SetActive(!string.IsNullOrEmpty(message));
    }

    void UpdateFeedbackScreenshotPreview()
    {
        if (m_Feedback.ScreenshotPreview == null) return;

        bool attach = m_Feedback.AttachScreenshotToggle == null || m_Feedback.AttachScreenshotToggle.isOn;
        bool hasShot = m_FeedbackScreenshot != null;

        m_Feedback.ScreenshotPreview.texture = m_FeedbackScreenshot;
        m_Feedback.ScreenshotPreview.gameObject.SetActive(attach && hasShot);

        if (m_Feedback.AttachScreenshotToggle != null)
            m_Feedback.AttachScreenshotToggle.interactable = hasShot;
    }

    /// <summary>同時に送られる環境情報をそのまま画面に出す（何が送られるかを毎回明示する）。</summary>
    void UpdateFeedbackMetaSummary()
    {
        if (m_Feedback.MetaSummaryText == null) return;

        FeedbackConfigSO config = FeedbackConfigSO.Load();
        int logCount = config != null ? Mathf.Min(FeedbackLogBuffer.Count, config.MaxLogEntries) : 0;

        // ⚠️ 足跡の件数も MaxLogEntries が 0 のときは 0 と出すこと。
        //    GetMaskedLog は maxEntries が 0 以下なら足跡も含めて何も返さないので、
        //    ここだけ実数を出すと「送ると書いてあるのに送らない」表示になる。
        int breadcrumbCount = config != null && config.MaxLogEntries > 0
            ? FeedbackLogBuffer.BreadcrumbCount
            : 0;

        var report = new FeedbackReport();
        FeedbackContext.FillEnvironment(report);

        m_Feedback.MetaSummaryText.text =
            $"ver {report.Version} ({report.Build}) / {report.Resolution}\n" +
            $"{report.Os}\n" +
            $"{report.Gpu}\n" +
            $"{BuildFeedbackSceneLabel()} / {FeedbackContext.FormatSessionPlaytime()} / {BuildFeedbackNetworkLabel()}\n" +
            // 通信の足跡もログ欄に同梱されるので、件数をここに必ず出すこと。
            // 出さないと「エラーログ 0 件」と表示したまま足跡を送ることになり、
            // この表示の趣旨（何を送るか毎回明示する）が崩れる。
            $"エラーログ {logCount} 件 / 通信の足跡 {breadcrumbCount} 件";
    }

    /// <summary>カテゴリ名・状態文言を現在の言語で更新する。ApplyLanguage から呼ばれる。</summary>
    void UpdateFeedbackLocalizedTexts(TextImport.LocalizationLanguage lang)
    {
        if (!HasFeedbackUi || m_Feedback.CategoryDropdown == null) return;

        int previous = m_Feedback.CategoryDropdown.value;

        m_Feedback.CategoryDropdown.ClearOptions();
        m_Feedback.CategoryDropdown.AddOptions(new System.Collections.Generic.List<string>
        {
            GetFeedbackText(m_Feedback.CategoryBugText, "バグ報告", lang),
            GetFeedbackText(m_Feedback.CategoryRequestText, "要望", lang),
            GetFeedbackText(m_Feedback.CategoryImpressionText, "感想", lang),
            GetFeedbackText(m_Feedback.CategoryOtherText, "その他", lang),
        });

        m_Feedback.CategoryDropdown.SetValueWithoutNotify(Mathf.Clamp(previous, 0, 3));
        m_Feedback.CategoryDropdown.RefreshShownValue();

        var font = m_FontSettings?.GetFont(lang);
        if (font != null)
        {
            if (m_Feedback.CategoryDropdown.captionText != null)
                m_Feedback.CategoryDropdown.captionText.font = font;
            if (m_Feedback.CategoryDropdown.itemText != null)
                m_Feedback.CategoryDropdown.itemText.font = font;
            if (m_Feedback.BodyInput != null && m_Feedback.BodyInput.textComponent != null)
                m_Feedback.BodyInput.textComponent.font = font;
        }
    }

    // ------------------------------------------------------------------
    // ヘルパー
    // ------------------------------------------------------------------

    FeedbackCategory GetSelectedFeedbackCategory()
    {
        int index = m_Feedback.CategoryDropdown != null ? m_Feedback.CategoryDropdown.value : 0;
        switch (index)
        {
            case 1: return FeedbackCategory.Request;
            case 2: return FeedbackCategory.Impression;
            case 3: return FeedbackCategory.Other;
            default: return FeedbackCategory.Bug;
        }
    }

    string BuildFeedbackSceneLabel()
    {
        string sceneName = SceneManager.GetActiveScene().name;

        if (IsCasinoPlaying) return $"{sceneName}/CasinoTable";
        if (m_IsAtCasinoPlanet) return $"{sceneName}/CasinoPlanet";
        return sceneName;
    }

    string BuildFeedbackNetworkLabel()
    {
        if (!SpaceCasino.Network.MultiplayerSession.IsActive) return "solo";
        return SpaceCasino.Network.MultiplayerSession.IsGuest ? "guest" : "host";
    }

    string GetFeedbackText(TextImport.TextDataSO data, string fallback)
        => GetFeedbackText(data, fallback, m_CurrentLanguage);

    static string GetFeedbackText(TextImport.TextDataSO data, string fallback, TextImport.LocalizationLanguage lang)
    {
        if (data == null) return fallback;

        string text = data.GetText(lang);
        return string.IsNullOrEmpty(text) ? fallback : text;
    }

    /// <summary>"{0}" を含む文言に値を埋める。書式指定子が無い翻訳でも例外にしない。</summary>
    static string FormatFeedbackText(string template, object argument)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;
        if (template.IndexOf("{0}", StringComparison.Ordinal) < 0) return template;

        try
        {
            return string.Format(template, argument);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    /// <summary>
    /// 指定 Canvas を1フレームだけ無効化してスクリーンショットを撮る。
    /// Canvas.enabled の切り替えはレイアウトを再構築しないため、UI 状態を壊さずに写り込みだけ消せる。
    /// </summary>
    async UniTask<Texture2D> CaptureFeedbackScreenshotAsync(int maxWidth)
    {
        Canvas[] canvases = m_Feedback.HideCanvasesOnCapture;
        bool[] previous = null;

        if (canvases != null && canvases.Length > 0)
        {
            previous = new bool[canvases.Length];
            for (int i = 0; i < canvases.Length; i++)
            {
                if (canvases[i] == null) continue;
                previous[i] = canvases[i].enabled;
                canvases[i].enabled = false;
            }
        }

        try
        {
            return await FeedbackScreenshot.CaptureAsync(maxWidth);
        }
        finally
        {
            if (canvases != null && previous != null)
            {
                for (int i = 0; i < canvases.Length; i++)
                {
                    if (canvases[i] == null) continue;
                    canvases[i].enabled = previous[i];
                }
            }
        }
    }

    void DisposeFeedbackScreenshot()
    {
        if (m_Feedback != null && m_Feedback.ScreenshotPreview != null)
            m_Feedback.ScreenshotPreview.texture = null;

        if (m_FeedbackScreenshot == null) return;

        Destroy(m_FeedbackScreenshot);
        m_FeedbackScreenshot = null;
    }

    /// <summary>フィードバックUI表示中のゲームパッドナビゲーション対象を収集する。</summary>
    void AddFeedbackNavigationTargets(System.Collections.Generic.List<GameObject> targets)
    {
        if (!HasFeedbackUi) return;

        bool consentVisible = m_Feedback.ConsentGroup != null && m_Feedback.ConsentGroup.gameObject.activeSelf;
        if (consentVisible)
        {
            AddButtonTarget(targets, m_Feedback.ConsentAgreeButton, false);
            AddButtonTarget(targets, m_Feedback.ConsentDeclineButton, false);
            return;
        }

        if (m_Feedback.CategoryDropdown != null && m_Feedback.CategoryDropdown.gameObject.activeInHierarchy)
            targets.Add(m_Feedback.CategoryDropdown.gameObject);
        if (m_Feedback.BodyInput != null && m_Feedback.BodyInput.gameObject.activeInHierarchy)
            targets.Add(m_Feedback.BodyInput.gameObject);
        if (m_Feedback.AttachScreenshotToggle != null && m_Feedback.AttachScreenshotToggle.gameObject.activeInHierarchy)
            targets.Add(m_Feedback.AttachScreenshotToggle.gameObject);

        AddButtonTarget(targets, m_Feedback.SendButton, false);
        AddButtonTarget(targets, m_Feedback.CancelButton, false);
    }
}
