using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Threading;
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
    RectTransform m_ChinchiroRerollNotice;
    TextMeshProUGUI m_ChinchiroRerollNoticeText;
    int m_ChinchiroRerollNoticeRequest;
    Image m_ChinchiroDiceRevealBackground;
    Image m_ChinchiroRollTurnBackground;
    bool m_ChinchiroDiceRevealActive;
    bool m_ChinchiroRulesWereOpen;

    bool HandleChinchiroGamepadShortcuts()
    {
        if (!IsGamepadActive || Chinchiro?.Root == null || !Chinchiro.Root.activeInHierarchy)
            return false;

        bool consumed = false;
        if (IsChinchiroNpcTurnControlVisible())
        {
            if (WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.West))
            {
                m_ChinchiroNpcSkipAction?.Invoke();
                consumed = true;
            }

            if (WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.RightTrigger) ||
                WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.LeftTrigger))
            {
                m_ChinchiroNpcFastForwardAction?.Invoke();
                consumed = true;
            }
        }

        if (WasExactGamepadButtonPressedThisFrame(ControllerButtonRole.North) && EnsureChinchiroRoleListUi())
        {
            m_ChinchiroRoleListPinnedByGamepad = !m_ChinchiroRoleListPinnedByGamepad;
            SetChinchiroRoleListVisible(m_ChinchiroRoleListPinnedByGamepad);
            consumed = true;
        }

        if (consumed)
            m_UiNavigationSubmittedThisFrame = true;

        return consumed;
    }

    bool IsChinchiroNpcTurnControlVisible()
    {
        return Chinchiro?.NpcTurnControlRoot != null &&
               Chinchiro.NpcTurnControlRoot.activeInHierarchy &&
               (!Chinchiro.NpcTurnControlRoot.TryGetComponent(out SpaceCasino.UI.CasinoPanelMotion motion) || motion.TargetVisible);
    }

    void UpdateChinchiroInputPromptTexts()
    {
        if (Chinchiro == null)
            return;

        // 役一覧パネルは中身が変わったときだけ組み直す（毎フレーム文字列を作らない）。
        // 解像度・アスペクト比が変わるとパネル高さの頭打ちも変わるので、それも見る。
        // 言語切替そのものは ApplyLanguage から拾うが、ここでも見ておくと
        // 本文を組めない状態（参照が未解決）で言語が変わったときに取りこぼさない
        bool canvasHeightChanged = HasChinchiroCanvasHeightChanged();
        if (m_ChinchiroRuleTextDirty ||
            m_ChinchiroRuleTextLanguage != m_CurrentLanguage ||
            canvasHeightChanged)
        {
            RefreshChinchiroRuleText();
        }
        if (canvasHeightChanged && m_ChinchiroDiceRevealBackground != null &&
            Chinchiro?.DiceRevealText != null && Chinchiro.DiceRevealText.gameObject.activeInHierarchy)
            PositionChinchiroDiceReveal(Chinchiro.DiceRevealText.rectTransform);

        bool gamepad = IsGamepadActive;
        var t = m_CasinoTextTable;
        string skipLabel = GetLocalizedCasinoText(t?.ChinchiroSkipLabel, "スキップ");
        string fastForwardLabel = GetLocalizedCasinoText(t?.ChinchiroFastForwardLabel, "早送り");
        string roleListLabel = GetLocalizedCasinoText(t?.ChinchiroRoleListLabel, "役一覧");
        string cancelLabel = GetLocalizedCasinoText(t?.ChinchiroCancelLabel, "キャンセル");
        string nextLabel = GetLocalizedCasinoText(t?.ChinchiroNextLabel, "次へ");
        string endLabel = GetLocalizedCasinoText(t?.ChinchiroEndLabel, "終了");
        string decisionLabel = GetLocalizedCasinoText(t?.ChinchiroDecisionLabel, "決定");

        SetButtonLabel(Chinchiro.NpcSkipButton, gamepad ? $"(X) {skipLabel}" : skipLabel);
        if (m_ChinchiroFastForwardActive)
            fastForwardLabel = $"▶▶ {fastForwardLabel}";
        SetButtonLabel(Chinchiro.NpcFastForwardButton, gamepad ? $"(RT or LT) {fastForwardLabel}" : fastForwardLabel);
        SetObjectLabel(Chinchiro.RoleListHoverTrigger != null ? Chinchiro.RoleListHoverTrigger.gameObject : null,
            gamepad ? $"(Y) {roleListLabel}" : roleListLabel);
        SetObjectLabel(Fixed?.CancelSet?.Trigger != null ? Fixed.CancelSet.Trigger.gameObject : null,
            gamepad ? $"(B) {cancelLabel}" : cancelLabel);

        if (Chinchiro.RollConfirmPanel != null &&
            Chinchiro.RollConfirmPanel.activeInHierarchy &&
            Chinchiro.RollConfirmText != null)
        {
            Chinchiro.RollConfirmText.text = BuildChinchiroRollConfirmText(m_ChinchiroRollConfirmAttempt);
        }

        if (IsRendererGroupVisible(Chinchiro.EndNextParent))
        {
            // ゲームパッド時も (A)/(B) の接頭辞は表示しない（操作自体は従来どおり）
            SetObjectLabel(Chinchiro.ReplayTrigger != null ? Chinchiro.ReplayTrigger.gameObject : null,
                nextLabel);
            SetObjectLabel(Chinchiro.ExitTrigger != null ? Chinchiro.ExitTrigger.gameObject : null,
                endLabel);
        }

        ModelUICameraCtrl.PlayCardUI.SharedGameUI shared = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.SharedUI;
        if (Chinchiro.Root != null && Chinchiro.Root.activeInHierarchy && shared != null && IsRendererGroupVisible(shared.InputNumGroup))
            SetObjectLabel(shared.DecisionButton, gamepad ? $"(A) {decisionLabel}" : decisionLabel);
    }

    /// <summary>
    /// 役一覧パネルに出す「今回のあなたのベット上限」を設定する。
    /// 上限は先に賭ける子が親の余力を使うと下がるため、ChinchiroCtrl から都度呼ばれる。
    /// </summary>
    public void SetChinchiroBetLimit(ChinchiroBetLimitDisplay display, int amount)
    {
        if (m_ChinchiroBetLimitDisplay == display && m_ChinchiroBetLimitAmount == amount)
            return;

        m_ChinchiroBetLimitDisplay = display;
        m_ChinchiroBetLimitAmount = amount;
        m_ChinchiroRuleTextDirty = true;
    }

    /// <summary>
    /// 役一覧パネルの本文（役の一覧＋ルール＋今回のベット上限）を組み立てる。
    /// 倍率とロール回数はチンチロ本体の定数・役判定から取るので、仕様を変えても表示がズレない。
    /// </summary>
    void RefreshChinchiroRuleText()
    {
        // ⚠️ 言語の記録は本文を組めなくても必ず行う。ここで記録せずに抜けると
        //    「言語が変わったまま」と判定され続け、毎フレーム組み直しに入ってしまう。
        //    組めなかったことは m_ChinchiroRuleTextDirty を立てたままにして表す
        m_ChinchiroRuleTextLanguage = m_CurrentLanguage;
        if (Chinchiro?.RoleListText == null)
            return;

        m_ChinchiroRuleTextDirty = false;

        var t = m_CasinoTextTable;
        int rolls = ChinchiroCtrl.MaximumRollAttempts;
        int maxMultiplier = ChinchiroCtrl.MaximumMultiplier;

        var builder = new System.Text.StringBuilder();
        builder.Append(GetLocalizedCasinoText(t?.ChinchiroRoleListLabel, "役一覧"));
        builder.Append("\n<size=72%>");

        builder.Append(FormatChinchiroRuleLine(
            GetLocalizedCasinoText(t?.ChinchiroRuleRolePinzoroFormat, "{0} [1,1,1] {1}倍／親は即勝ち"),
            GetLocalizedCasinoText(t?.ChinchiroRoleNamePinzoro, "ピンゾロ"),
            GetChinchiroRoleMultiplier(1, 1, 1)));
        builder.Append('\n').Append(FormatChinchiroRuleLine(
            GetLocalizedCasinoText(t?.ChinchiroRuleRoleArashiFormat, "{0} [2,2,2]〜[6,6,6] {1}倍／親は即勝ち"),
            GetLocalizedCasinoText(t?.ChinchiroRoleNameArashi, "嵐"),
            GetChinchiroRoleMultiplier(2, 2, 2)));
        builder.Append('\n').Append(FormatChinchiroRuleLine(
            GetLocalizedCasinoText(t?.ChinchiroRuleRoleShigoroFormat, "{0} [4,5,6] {1}倍／親は即勝ち"),
            GetLocalizedCasinoText(t?.ChinchiroRoleNameShigoro, "シゴロ"),
            GetChinchiroRoleMultiplier(4, 5, 6)));
        builder.Append('\n').Append(FormatChinchiroRuleLine(
            GetLocalizedCasinoText(t?.ChinchiroRuleRoleDemeFormat, "出目 同じ目2つ＋残り1つ {0}倍／残り1つが大きいほど強い"),
            GetChinchiroRoleMultiplier(6, 6, 5)));
        builder.Append('\n').Append(FormatChinchiroRuleLine(
            GetLocalizedCasinoText(t?.ChinchiroRuleRoleHifumiFormat, "{0} [1,2,3] 出した側の負け。{1}倍を支払う"),
            GetLocalizedCasinoText(t?.ChinchiroRoleNameHifumi, "ヒフミ"),
            GetChinchiroRoleMultiplier(1, 2, 3)));
        builder.Append('\n').Append(FormatChinchiroRuleLine(
            GetLocalizedCasinoText(t?.ChinchiroRuleRoleNoneFormat, "{0} {1}回振っても役が出ない"),
            GetLocalizedCasinoText(t?.ChinchiroRoleNameNone, "目なし"),
            rolls));
        builder.Append('\n').Append(GetLocalizedCasinoText(
            t?.ChinchiroRulePayoutText, "倍率は勝てば受取・負ければ支払い。動く額は 賭け金×倍率"));
        builder.Append('\n').Append(GetLocalizedCasinoText(
            t?.ChinchiroRuleDrawText, "出目どうしで数が同じなら引き分け。賭け金は返却"));
        builder.Append('\n').Append(GetLocalizedCasinoText(
            t?.ChinchiroRuleNoHandDrawText, "親子とも目なしは引き分けでも賭け金は没収"));

        builder.Append("\n\n<b>").Append(GetLocalizedCasinoText(t?.ChinchiroRuleFlowHeading, "進行")).Append("</b>\n");
        builder.Append(FormatChinchiroRuleLine(
            GetLocalizedCasinoText(
                t?.ChinchiroRuleFlowTextFormat,
                "親を1人抽選 → 親以外の{0}人が賭ける → 親が振る → 子が順に振る → 精算"),
            ChinchiroCtrl.ChildCount));
        builder.Append('\n').Append(FormatChinchiroRuleLine(
            GetLocalizedCasinoText(
                t?.ChinchiroRuleRollTextFormat,
                "役が出れば即確定。目なしのときだけ最大{0}回まで振る。親が即勝ち・即負けなら子は振らない"),
            rolls));

        builder.Append("\n\n<b>").Append(GetLocalizedCasinoText(t?.ChinchiroRuleBetHeading, "ベット")).Append("</b>\n");
        builder.Append(GetLocalizedCasinoText(
            t?.ChinchiroRuleBetDealerText,
            "親は賭けない。勝った子へ 賭け金×倍率 を払い、負かした子からは同じだけ受け取る"));
        builder.Append('\n').Append(FormatChinchiroRuleLine(
            GetLocalizedCasinoText(
                t?.ChinchiroRuleBetCapTextFormat,
                "上限＝「自分の所持÷{0}」と「親が払える残り÷{0}」の小さい方。負けると最大{0}倍を払うため"),
            maxMultiplier));
        builder.Append('\n').Append(GetLocalizedCasinoText(
            t?.ChinchiroRuleBetShareText, "実プレイヤーが2人以上なら 親の余力を残りの子で分け合う"));

        string limitLine = BuildChinchiroBetLimitLine(t);
        if (!string.IsNullOrEmpty(limitLine))
            builder.Append("\n\n").Append(limitLine);

        builder.Append("</size>");
        Chinchiro.RoleListText.text = builder.ToString();
        FitChinchiroRoleListPanel();
    }

    /// <summary>本文を組み立てるときに狙う文字サイズ。実際はこれを上限に自動縮小が効く</summary>
    const float ChinchiroRuleTextTargetFontSize = 26f;

    /// <summary>役一覧パネルの上端と画面上端のあいだに残す余白</summary>
    const float ChinchiroRoleListTopMargin = 24f;

    /// <summary>
    /// 役一覧パネルの高さを本文の分量に合わせる。
    /// 同じ内容でも言語で行数が変わるため（日本語より英語・ロシア語がかなり長い）、
    /// 固定サイズだと片方が余り、片方は自動縮小で潰れる。
    /// 上端が画面外へ出ないよう、キャンバスの高さで頭打ちにする。
    /// ⚠️ 横に広い画面ではキャンバスの実効高さが小さくなる（幅基準のCanvasScaler）ので、
    ///    高さは実測値から毎回決めること。固定値にすると 21:9 で見切れる。
    /// </summary>
    void FitChinchiroRoleListPanel()
    {
        RectTransform panel = Chinchiro?.RoleListPanel;
        TextMeshProUGUI text = Chinchiro?.RoleListText;
        if (panel == null || text == null)
            return;

        RectTransform textRect = text.rectTransform;
        // 本文はパネルにストレッチで貼ってあるので、負の sizeDelta がそのまま余白になる
        float paddingX = Mathf.Max(0f, -textRect.sizeDelta.x);
        float paddingY = Mathf.Max(0f, -textRect.sizeDelta.y);
        float contentWidth = panel.rect.width - paddingX;
        if (contentWidth <= 1f)
            return;

        if (float.IsNaN(m_ChinchiroRoleListHiddenPeek))
            m_ChinchiroRoleListHiddenPeek = Chinchiro.RoleListHiddenAnchoredPosition.y + panel.rect.height;

        // 狙いの文字サイズで必要な高さを測る（自動縮小を一時的に切らないと現在値に引きずられる）。
        // 戻すときは先に自動縮小を戻すこと。逆順だと TMP の setter が
        // シリアライズ済みの基準サイズ（m_fontSizeBase）を測定用の値で上書きする
        bool autoSizing = text.enableAutoSizing;
        float fontSize = text.fontSize;
        text.enableAutoSizing = false;
        text.fontSize = ChinchiroRuleTextTargetFontSize;
        float requiredHeight = text.GetPreferredValues(text.text, contentWidth, 0f).y + paddingY;
        text.enableAutoSizing = autoSizing;
        text.fontSize = fontSize;

        float maxHeight = GetChinchiroRoleListMaxHeight(panel);
        m_ChinchiroRoleListFittedCanvasHeight = GetChinchiroCanvasHeight(panel);
        float height = Mathf.Max(Mathf.Ceil(requiredHeight), ChinchiroRoleListMinHeight);
        float scale = Mathf.Min(1f, maxHeight / height);
        if (Mathf.Approximately(height, panel.rect.height) && Mathf.Approximately(scale, panel.localScale.x))
            return;

        panel.sizeDelta = new Vector2(panel.sizeDelta.x, height);
        panel.localScale = Vector3.one * scale;
        var hidden = new Vector2(
            Chinchiro.RoleListHiddenAnchoredPosition.x,
            m_ChinchiroRoleListHiddenPeek - height * scale);
        m_ChinchiroRoleListHiddenOverride = hidden;
        // 隠れているあいだにサイズを変えたときは、そのままだと中途半端な位置に残る。
        // スライド中なら走行中のTweenが次のフレームで上書きしてしまうので先に止める
        if (m_ChinchiroDiceRevealActive)
            panel.anchoredPosition = hidden;
        else if (!m_ChinchiroRoleListShown)
            SetChinchiroRoleListVisible(false, true);
    }

    /// <summary>役一覧パネルに許される高さ。表示位置から画面上端までに収める</summary>
    float GetChinchiroRoleListMaxHeight(RectTransform panel)
    {
        float shownY = Chinchiro.RoleListShownAnchoredPosition.y;
        return Mathf.Max(1f, GetChinchiroCanvasHeight(panel) - shownY - ChinchiroRoleListTopMargin);
    }

    /// <summary>
    /// パネルが載っているキャンバスの高さ（参照解像度換算）。
    /// ⚠️ 非アクティブでも取れるように includeInactive を渡すこと。既定の探索だと
    /// 卓を降りた直後（Rootが非アクティブ）に null になり、ピクセル値の Screen.height に落ちる。
    /// 幅基準のCanvasScalerでは両者が一致しないため、横長画面で頭打ちが効かなくなる。
    /// </summary>
    float GetChinchiroCanvasHeight(RectTransform panel)
    {
        Canvas canvas = panel.GetComponentInParent<Canvas>(true);
        RectTransform canvasRect = canvas != null ? canvas.rootCanvas.transform as RectTransform : null;
        return canvasRect != null ? canvasRect.rect.height : Screen.height;
    }

    /// <summary>役一覧パネルの最小の高さ</summary>
    const float ChinchiroRoleListMinHeight = 300f;

    /// <summary>
    /// パネルを合わせたときからキャンバスの高さが変わったか。
    /// ウィンドウ・フルスクリーン・解像度の切り替えで頭打ちが変わるため、組み直しの引き金にする。
    /// </summary>
    bool HasChinchiroCanvasHeightChanged()
    {
        RectTransform panel = Chinchiro?.RoleListPanel;
        if (panel == null || float.IsNaN(m_ChinchiroRoleListFittedCanvasHeight))
            return false;

        return !Mathf.Approximately(m_ChinchiroRoleListFittedCanvasHeight, GetChinchiroCanvasHeight(panel));
    }

    /// <summary>
    /// 翻訳文の書式にプレースホルダーを差し込む。
    /// 翻訳側で {2} など存在しない番号や裸の { が混ざると string.Format が例外を投げ、
    /// Update() から呼ばれるこの経路が同フレームの入力処理ごと巻き添えにする。
    /// 書式が壊れているときは差し込みを諦めて原文を出す。
    /// </summary>
    static string FormatChinchiroRuleLine(string format, params object[] args)
    {
        if (string.IsNullOrEmpty(format))
            return string.Empty;
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException e)
        {
            // 無言で握ると壊れた翻訳が製品まで通ってしまうので、必ず残す
            Debug.LogWarning($"[Chinchiro] ルール文の書式が壊れています: \"{format}\" ({e.Message})");
            return format;
        }
    }

    string BuildChinchiroBetLimitLine(CasinoTextTableSO t)
    {
        return m_ChinchiroBetLimitDisplay switch
        {
            ChinchiroBetLimitDisplay.Amount => FormatChinchiroRuleLine(
                GetLocalizedCasinoText(t?.ChinchiroRuleBetLimitFormat, "今回のあなたの上限: {0}"),
                m_ChinchiroBetLimitAmount.ToString("N0")),
            ChinchiroBetLimitDisplay.Dealer => GetLocalizedCasinoText(
                t?.ChinchiroRuleBetLimitDealerText, "あなたは親（賭けませんが 子への支払いがあります）"),
            ChinchiroBetLimitDisplay.NotAllowedDealerShort => GetLocalizedCasinoText(
                t?.ChinchiroRuleBetLimitNoneText, "ベット不可（親の支払い余力が不足）"),
            ChinchiroBetLimitDisplay.NotAllowedNoChips => GetLocalizedCasinoText(
                t?.ChinchiroRuleBetLimitNoChipsText, "ベット不可（あなたのチップが足りません）"),
            _ => string.Empty,
        };
    }

    /// <summary>役の倍率を実際の役判定から取る（表示とゲーム内の倍率が食い違わないようにするため）</summary>
    static int GetChinchiroRoleMultiplier(int a, int b, int c)
    {
        return ChinchiroHandEvaluator.Evaluate(new[] { a, b, c }).Multiplier;
    }

    /// <summary>
    /// 自分が親のラウンドで、ベット入力が無いことを通知する
    /// </summary>
    public void ShowChinchiroDealerNotice()
    {
        var t = m_CasinoTextTable;
        string message = GetLocalizedCasinoText(
            t?.ChinchiroDealerNoticeLabel,
            "あなたが親です。子のベットを待っています");
        ShowNotificationAsync(message).Forget();
    }

    /// <summary>
    /// ベット上限が0でこのラウンドはベットできない（観戦になる）ことを通知する。
    /// 原因は「自分のチップ不足」と「親の支払い余力不足」の2つあり、取り違えると
    /// 同時に出る役一覧パネルの上限表示と正反対のことを言うことになる。
    /// </summary>
    /// <param name="ownChipsShort">true なら自分のチップ不足、false なら親の余力不足</param>
    public void ShowChinchiroNoBetNotice(bool ownChipsShort)
    {
        var t = m_CasinoTextTable;
        string message = ownChipsShort
            ? GetLocalizedCasinoText(
                t?.ChinchiroNoBetNoticeLabel,
                "チップが不足しているため、このラウンドはベットできません")
            : GetLocalizedCasinoText(
                t?.ChinchiroNoBetDealerShortNoticeLabel,
                "親の支払い余力が不足しているため、このラウンドはベットできません");
        ShowNotificationAsync(message).Forget();
    }

    /// <summary>
    /// 体験版でロックされているゲームを選択したことを通知する
    /// </summary>
    public void ShowDemoLockedGameNotice()
    {
        var t = m_CasinoTextTable;
        string message = GetLocalizedCasinoText(
            t?.DemoLockedGameNoticeLabel,
            "このゲームは製品版で解放されます");
        ShowNotificationAsync(message).Forget();
    }

    /// <summary>
    /// 体験版のチップ所持上限に達したことを通知する
    /// </summary>
    public void ShowDemoChipCapNotice()
    {
        var t = m_CasinoTextTable;
        string message = GetLocalizedCasinoText(
            t?.DemoChipCapNoticeLabel,
            "体験版のチップ所持上限に達しました");
        ShowNotificationAsync(message).Forget();
    }

    string BuildChinchiroRollConfirmText(int attempt)
    {
        var t = m_CasinoTextTable;
        string prompt = attempt > 1
            ? FormatChinchiroRuleLine(
                GetLocalizedCasinoText(t?.ChinchiroRerollPromptFormat, "振り直し {0}/{1}"),
                attempt, ChinchiroCtrl.MaximumRollAttempts)
            : GetLocalizedCasinoText(t?.ChinchiroRollPromptLabel, "サイコロを振る");
        string action = IsGamepadActive
            ? $"(A) {GetLocalizedCasinoText(t?.ChinchiroDecisionLabel, "決定")}"
            : GetLocalizedCasinoText(t?.ChinchiroClickToRollLabel, "クリックしてロールを開始");
        return $"{prompt}\n<size=75%>{action}</size>";
    }

    static void SetButtonLabel(Button button, string text)
    {
        SetObjectLabel(button != null ? button.gameObject : null, text);
    }

    static void SetObjectLabel(GameObject target, string text)
    {
        if (target == null || string.IsNullOrEmpty(text))
            return;

        TMP_Text tmp = target.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null)
        {
            tmp.text = text;
            return;
        }

        Text legacyText = target.GetComponentInChildren<Text>(true);
        if (legacyText != null)
            legacyText.text = text;
    }

    /// <summary>
    /// キャンセルUIのキー表記（CancelUI/Image/Text (TMP)）を
    /// 現在の入力デバイスとキーバインドに合わせて更新する。
    /// </summary>
    public void UpdateCancelPromptKeyLabel()
    {
        TMP_Text keyText = Fixed?.CancelSet?.KeyText;
        if (keyText == null)
            return;

        string label = GetCancelBindingDisplayLabel();
        if (!string.IsNullOrEmpty(label))
            keyText.text = label;
    }

    /// <summary>
    /// m_CancelAction の実バインドから、現在のデバイスに対応する表示名を取得する。
    /// リバインド（effectivePath）に追従する。
    /// </summary>
    string GetCancelBindingDisplayLabel()
    {
        if (m_CancelAction == null)
            return string.Empty;

        bool gamepad = IsGamepadActive;
        for (int i = 0; i < m_CancelAction.bindings.Count; i++)
        {
            InputBinding binding = m_CancelAction.bindings[i];
            string path = string.IsNullOrEmpty(binding.effectivePath) ? binding.path : binding.effectivePath;
            if (string.IsNullOrEmpty(path))
                continue;

            bool isGamepadBinding = path.StartsWith("<Gamepad>") || path.StartsWith("<Joystick>");
            bool isKbmBinding = path.StartsWith("<Keyboard>") || path.StartsWith("<Mouse>");
            if (gamepad ? !isGamepadBinding : !isKbmBinding)
                continue;

            string display = InputControlPath.ToHumanReadableString(
                path, InputControlPath.HumanReadableStringOptions.OmitDevice);
            if (string.IsNullOrWhiteSpace(display))
                continue;

            return ToShortBindingLabel(display);
        }

        return string.Empty;
    }

    /// <summary>
    /// インタラクトプロンプトのキー表記（キーキャップの Text）を
    /// 現在の入力デバイスとキーバインドに合わせて更新する。CancelUI と同じ流用。
    /// </summary>
    public void UpdateInteractionPromptKeyLabel()
    {
        if (m_InteractionPromptKeyText == null)
            return;

        // ルート非表示中は文字列生成を省略する（毎フレームのデバイス切替時に無駄打ちしない）
        if (m_InteractionPromptRoot != null && !m_InteractionPromptRoot.activeSelf)
            return;

        string label = GetInteractBindingDisplayLabel(out bool isIcon);
        if (string.IsNullOrEmpty(label))
            return;

        m_InteractionPromptKeyText.text = label;
        ApplyInteractionPromptKeyCapStyle(isIcon);
    }

    /// <summary>
    /// キー表記がアイコンか文字かで、キーキャップの下地を切り替える。
    ///
    /// ⚠️ 下地は「外側の黒板」と「内側の白板」の2枚あり、Kenney のアイコンはキーの枠まで
    ///    含んだ絵なので両方隠す必要がある。片方だけ隠すと枠が二重になる。
    /// ⚠️ 文字色は触らない。アイコンの色は &lt;sprite&gt; タグの color 属性で決まり、
    ///    TMP のスプライトは文字色を参照しないため、ここで色を変えても何も起きない。
    /// </summary>
    void ApplyInteractionPromptKeyCapStyle(bool isIcon)
    {
        if (m_InteractionPromptKeyCapBackgrounds == null) return;
        for (int i = 0; i < m_InteractionPromptKeyCapBackgrounds.Length; i++)
        {
            Image background = m_InteractionPromptKeyCapBackgrounds[i];
            if (background != null) background.enabled = !isIcon;
        }
    }

    /// <summary>
    /// m_InteractAction の実バインドから、現在のデバイスに対応する表示を取得する。
    /// GetCancelBindingDisplayLabel と同じロジック（リバインド/effectivePath 追従）。
    /// Kenney のアイコンが引ければそれを優先し、引けなければ従来の文字表記へ退避する。
    /// </summary>
    /// <param name="isIcon">戻り値がアイコン（&lt;font&gt; タグ付き）なら true</param>
    string GetInteractBindingDisplayLabel(out bool isIcon)
    {
        isIcon = false;
        if (m_InteractAction == null)
            return string.Empty;

        bool gamepad = IsGamepadActive;
        for (int i = 0; i < m_InteractAction.bindings.Count; i++)
        {
            InputBinding binding = m_InteractAction.bindings[i];
            string path = string.IsNullOrEmpty(binding.effectivePath) ? binding.path : binding.effectivePath;
            if (string.IsNullOrEmpty(path))
                continue;

            bool isGamepadBinding = path.StartsWith("<Gamepad>") || path.StartsWith("<Joystick>");
            bool isKbmBinding = path.StartsWith("<Keyboard>") || path.StartsWith("<Mouse>");
            if (gamepad ? !isGamepadBinding : !isKbmBinding)
                continue;

            if (m_InputPromptIconSet != null)
            {
                // キーキャップ枠の中に単体で置くので inline: false
                string glyph = m_InputPromptIconSet.GetGlyphTag(path, gamepad, false);
                if (!string.IsNullOrEmpty(glyph))
                {
                    isIcon = true;
                    return glyph;
                }
            }

            string display = InputControlPath.ToHumanReadableString(
                path, InputControlPath.HumanReadableStringOptions.OmitDevice);
            if (string.IsNullOrWhiteSpace(display))
                continue;

            return ToShortBindingLabel(display);
        }

        return string.Empty;
    }

    /// <summary>
    /// 既定操作（リバインド可能）に対応する Kenney アイコンのタグを返す。
    /// 現在の入力デバイスと実バインドに追従する。引けなければ空文字。
    ///
    /// ⚠️ 移動（MoveUp/Down/Left/Right）は 1 本の複合バインドなので、まず複合パーツ名
    ///    （up/down/left/right）で絞る。ゲームパッドも Home_CameraMoveCtrl が
    ///    "&lt;Gamepad&gt;/leftStick/up" などをパーツとして組むので、パッドでも4方向それぞれの
    ///    スティックアイコンに解決される（1つにまとまるわけではない）。
    ///    2周目の単独バインド走査は、複合を持たないアクション（Interact など）のための経路。
    /// </summary>
    public string GetInputGlyphTagFor(BuiltInKeyBindingAction actionType, bool inline = true)
    {
        if (m_InputPromptIconSet == null) return string.Empty;

        InputAction action = ResolveBuiltInKeyBindingAction(actionType);
        if (action == null) return string.Empty;

        bool gamepad = IsGamepadActive;
        string compositePart = ResolveCompositePartName(actionType);

        // 1周目は複合パーツ、2周目は単独バインド
        for (int pass = 0; pass < 2; pass++)
        {
            bool wantCompositePart = pass == 0 && compositePart != null;
            if (pass == 0 && compositePart == null) continue;

            for (int i = 0; i < action.bindings.Count; i++)
            {
                InputBinding binding = action.bindings[i];
                if (binding.isComposite) continue;

                if (wantCompositePart)
                {
                    if (!binding.isPartOfComposite) continue;
                    if (!string.Equals(binding.name, compositePart, System.StringComparison.OrdinalIgnoreCase)) continue;
                }

                // ⚠️ 2周目で複合パーツを除外しないこと。ItemSliderUse の F キーは
                //    OptionalModifier 複合の「Binding」パーツとして定義されており、
                //    単独バインドだけを見るとキーボード側が1件も見つからず空になる。
                // ⚠️ ただし Modifier パーツは飛ばすこと。OptionalModifier は
                //    「Shift + F」の Shift 側も同じ複合のパーツなので、拾うと
                //    本来の F ではなく Shift のアイコンが出る。
                if (binding.isPartOfComposite &&
                    string.Equals(binding.name, "Modifier", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                string path = string.IsNullOrEmpty(binding.effectivePath) ? binding.path : binding.effectivePath;
                if (string.IsNullOrEmpty(path)) continue;

                bool isGamepadBinding = path.StartsWith("<Gamepad>") || path.StartsWith("<Joystick>");
                bool isKbmBinding = path.StartsWith("<Keyboard>") || path.StartsWith("<Mouse>");
                if (gamepad ? !isGamepadBinding : !isKbmBinding) continue;

                string glyph = m_InputPromptIconSet.GetGlyphTag(path, gamepad, inline);
                if (!string.IsNullOrEmpty(glyph)) return glyph;
            }
        }

        return string.Empty;
    }

    /// <summary>移動の4方向だけは複合バインドのパーツ名を持つ。</summary>
    static string ResolveCompositePartName(BuiltInKeyBindingAction actionType)
    {
        switch (actionType)
        {
            case BuiltInKeyBindingAction.MoveUp: return "up";
            case BuiltInKeyBindingAction.MoveDown: return "down";
            case BuiltInKeyBindingAction.MoveLeft: return "left";
            case BuiltInKeyBindingAction.MoveRight: return "right";
            default: return null;
        }
    }

    /// <summary>
    /// キーキャップ表示用の短縮名へ変換する（既存の「(B) キャンセル」等の表記と揃える）。
    /// </summary>
    static string ToShortBindingLabel(string display)
    {
        switch (display)
        {
            case "Escape": return "ESC";
            case "Button South": return "A";
            case "Button East": return "B";
            case "Button West": return "X";
            case "Button North": return "Y";
            case "Left Button": return "LMB";
            case "Right Button": return "RMB";
            default: return display;
        }
    }

    public async UniTask ShowNotificationAsync(
        string message,
        float displayDuration = -1f,
        CancellationToken cancellationToken = default)
    {
        TextMeshProUGUI notificationText = Fixed?.NotificationText;
        if (notificationText == null)
        {
            Debug.LogError("[UI] FixedUI の Notification Text が未設定です。", this);
            return;
        }

        RectTransform rectTransform = notificationText.rectTransform;
        if (!m_NotificationPositionCached)
        {
            m_NotificationDefaultAnchoredPosition = rectTransform.anchoredPosition;
            m_NotificationPositionCached = true;
        }

        m_NotificationSequence?.Kill();
        int requestId = ++m_NotificationRequestId;
        float holdDuration = displayDuration >= 0f ? displayDuration : Fixed.NotificationDisplayDuration;
        float availableWidth = rectTransform.rect.width - notificationText.margin.x - notificationText.margin.z;
        notificationText.text = NpcDialogueLineBreaker.BalanceTwoLines(
            message,
            availableWidth,
            value => notificationText.GetPreferredValues(value, Mathf.Infinity, Mathf.Infinity).x);
        notificationText.gameObject.SetActive(true);
        rectTransform.anchoredPosition = m_NotificationDefaultAnchoredPosition;
        notificationText.alpha = 1f;

        m_NotificationSequence = DOTween.Sequence()
            .SetLink(notificationText.gameObject)
            .AppendInterval(holdDuration)
            .Join(rectTransform.DOAnchorPos(
                m_NotificationDefaultAnchoredPosition + Fixed.NotificationRiseOffset,
                Fixed.NotificationRiseDuration).SetEase(Fixed.NotificationRiseEase))
            .Join(notificationText.DOFade(0f, Fixed.NotificationFadeDuration)
                .SetEase(Fixed.NotificationFadeEase));

        try
        {
            await m_NotificationSequence.ToUniTask(
                tweenCancelBehaviour: TweenCancelBehaviour.Kill,
                cancellationToken: cancellationToken);
        }
        finally
        {
            if (requestId == m_NotificationRequestId)
            {
                m_NotificationSequence = null;
                rectTransform.anchoredPosition = m_NotificationDefaultAnchoredPosition;
                notificationText.gameObject.SetActive(false);
            }
        }
    }

    public async UniTaskVoid ShowPokerPhaseBanner(
        string phaseText,
        string descText,
        string nextPhaseText,
        string nextdescText,
        CancellationToken ct = default)
    {
        m_PhaseBannerCts?.Cancel();
        m_PhaseBannerCts?.Dispose();
        m_PhaseBannerCts = new CancellationTokenSource();
        var linkedCts = ct == default
            ? m_PhaseBannerCts
            : CancellationTokenSource.CreateLinkedTokenSource(m_PhaseBannerCts.Token, ct);

        var ui = PlayCard;
        if (ui.PokerPhaseBannerGroup == null) return;

        if (ui.PokerPhaseTMP != null) ui.PokerPhaseTMP.text = phaseText;
        if (ui.PokerNextPhaseTMP != null) ui.PokerNextPhaseTMP.text = nextPhaseText;

        // PokerPhaseTMP にホバーハンドラを登録（descText をツールチップ表示）
        RegisterPokerTextTooltip(ui.PokerPhaseTMP?.gameObject, descText);
        // PokerNextPhaseTMP にホバーハンドラを登録（nextdescText をツールチップ表示）
        RegisterPokerTextTooltip(ui.PokerNextPhaseTMP?.gameObject, nextdescText);

        try
        {
            ui.PokerPhaseBannerGroup.gameObject.SetActive(true);
            await DOTween.To(() => ui.PokerPhaseBannerGroup.alpha, x => ui.PokerPhaseBannerGroup.alpha = x,
                1f, ui.PhaseBannerFadeDuration).ToUniTask(cancellationToken: linkedCts.Token);

            // フェードインのみ。常時表示のため自動フェードアウトは行わない。
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (linkedCts != m_PhaseBannerCts) linkedCts.Dispose();
        }
    }

    public void HidePokerPhaseBanner()
    {
        m_PhaseBannerCts?.Cancel();
        var ui = PlayCard;
        if (ui.PokerPhaseBannerGroup != null)
        {
            ui.PokerPhaseBannerGroup.alpha = 0f;
            ui.PokerPhaseBannerGroup.gameObject.SetActive(false);
        }
        if (ui.ChipsHeldTMP != null) ui.ChipsHeldTMP.text = string.Empty;
        if (ui.PotChipTMP != null) ui.PotChipTMP.text = string.Empty;
    }

    /// <summary>
    /// ポーカー専用：所持チップをChipsHeldTMPにDOTweenカウントアップで表示する
    /// </summary>
    public async UniTask SetPokerChipsTMP(int targetValue)
    {
        var tmp = PlayCard.ChipsHeldTMP;
        if (tmp == null) return;
        float dura = 0.2f;
        if (int.TryParse(tmp.text, out int current))
        {
            var sb = new System.Text.StringBuilder();
            await DOTween.To(
                () => current,
                x => { current = x; sb.Clear(); sb.Append(current); tmp.SetText(sb); },
                targetValue,
                dura
            ).AsyncWaitForCompletion().AsUniTask();
        }
        else
        {
            tmp.text = targetValue.ToString();
        }
    }

    /// <summary>
    /// ポーカー専用：ポット枚数をPotChipTMPにDOTweenカウントアップで表示する
    /// </summary>
    public async UniTask SetPokerPotTMP(int targetValue)
    {
        var tmp = PlayCard.PotChipTMP;
        if (tmp == null) return;
        float dura = 0.2f;
        if (int.TryParse(tmp.text, out int current))
        {
            var sb = new System.Text.StringBuilder();
            await DOTween.To(
                () => current,
                x => { current = x; sb.Clear(); sb.Append(current); tmp.SetText(sb); },
                targetValue,
                dura
            ).AsyncWaitForCompletion().AsUniTask();
        }
        else
        {
            tmp.text = targetValue.ToString();
        }
    }

    void RegisterPokerTextTooltip(GameObject go, string tooltipText)
    {
        if (go == null) return;
        var et = go.GetComponent<EventTrigger>();
        if (et == null) et = go.AddComponent<EventTrigger>();

        et.triggers.RemoveAll(e => e.eventID == EventTriggerType.PointerEnter || e.eventID == EventTriggerType.PointerExit);

        var enterEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        enterEntry.callback.AddListener((_) => ShowButtonTooltip(tooltipText, go));
        et.triggers.Add(enterEntry);

        var exitEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
        exitEntry.callback.AddListener((_) => HideButtonTooltip());
        et.triggers.Add(exitEntry);
    }

    public void ShowChinchiroResult(
        int localNetDelta,
        ChinchiroHand dealerHand,
        ChinchiroHand localHand,
        bool localRolled,
        bool localIsDealer, UnityEngine.Object source = null, int wagered = -1, long balanceAfter = 0)
    {
        if (!EnsureChinchiroUi())
            return;

        HideChinchiroRollTurn();
        EndChinchiroDiceReveal();
        HideChinchiroNpcTurnControls();
        SetCasinoPanelVisible(Chinchiro.RollConfirmPanel, false);
        SetCasinoPanelVisible(Chinchiro.Root, true);
        Chinchiro.ResultPanel.SetActive(false);

        // 言語を変えたときに作り直せるよう、組み立ての材料を残しておく
        m_HasChinchiroResult = true;
        m_ChinchiroResultNetDelta = localNetDelta;
        m_ChinchiroResultDealerHand = dealerHand;
        m_ChinchiroResultLocalHand = localHand;
        m_ChinchiroResultLocalRolled = localRolled;
        m_ChinchiroResultLocalIsDealer = localIsDealer;
        RefreshChinchiroResultText();

        bool isNoHandDraw = IsChinchiroNoHandDraw();

        // 目なし引き分けは収支がマイナスでも「引き分け」として演出する
        var outcome = isNoHandDraw
            ? SpaceCasino.Casino.Result.CasinoResultOutcome.Draw
            : localNetDelta switch
            {
                > 0 => SpaceCasino.Casino.Result.CasinoResultOutcome.Win,
                < 0 => SpaceCasino.Casino.Result.CasinoResultOutcome.Lose,
                _ => SpaceCasino.Casino.Result.CasinoResultOutcome.Draw,
            };
        if (source != null)
            PresentCasinoRoundResult(source, new SpaceCasino.Casino.Result.CasinoRoundResult(
                SpaceCasino.Casino.Result.CasinoGameKind.Chinchiro, outcome, localNetDelta,
                balanceAfter, wagered < 0 ? -1 : System.Math.Max(wagered, -localNetDelta),
                wagered < 0 ? -1 : System.Math.Max(0, wagered + localNetDelta),
                SpaceCasino.Casino.Result.CasinoResultReason.ChinchiroHands,
                primaryValue: wagered,
                dealerHand: dealerHand, localHand: localHand, localRolled: localRolled,
                localIsDealer: localIsDealer, betForfeited: isNoHandDraw && localNetDelta < 0));
    }

    /// <summary>
    /// コードから組み立てているチンチロの表示を、今の言語で作り直す。
    /// 言語設定の適用（<see cref="ApplyLanguage"/>）から呼ぶ。ラウンドの途中で言語を変えても
    /// 表示中の出目一覧・リザルト・ダイス開示・手番が前の言語のまま残らないようにするため。
    /// </summary>
    void RefreshChinchiroLocalizedTexts()
    {
        if (Chinchiro == null)
            return;

        m_ChinchiroRuleTextDirty = true;
        RefreshChinchiroHandList();
        RefreshChinchiroResultText();
        RefreshChinchiroDiceRevealText();
        RefreshChinchiroRollTurnText();
    }

    /// <summary>親子とも目なしで、ベットが没収される引き分けか</summary>
    bool IsChinchiroNoHandDraw()
    {
        return !m_ChinchiroResultLocalIsDealer && m_ChinchiroResultLocalRolled &&
               m_ChinchiroResultDealerHand.Role == ChinchiroRole.NoHand &&
               m_ChinchiroResultLocalHand.Role == ChinchiroRole.NoHand;
    }

    /// <summary>
    /// リザルトの本文を組み立てる。言語を変えたときにも呼ばれるので、
    /// 表示中の内容は <see cref="m_ChinchiroResultNetDelta"/> 等の材料から毎回作り直す。
    /// </summary>
    void RefreshChinchiroResultText()
    {
        if (!m_HasChinchiroResult || Chinchiro?.ResultText == null)
            return;

        int netDelta = m_ChinchiroResultNetDelta;
        string result = netDelta switch
        {
            > 0 => $"WIN\n+{netDelta:N0}",
            < 0 => $"LOSE\n{netDelta:N0}",
            _ => "DRAW",
        };
        if (IsChinchiroNoHandDraw())
        {
            string forfeited = GetLocalizedCasinoText(
                m_CasinoTextTable?.ChinchiroResultBetForfeitedLabel, "ベット没収");
            result = $"DRAW\n{forfeited}\n-{Mathf.Abs(netDelta):N0}";
        }

        string localRole = m_ChinchiroResultLocalRolled
            ? FormatChinchiroHand(m_ChinchiroResultLocalHand)
            : GetLocalizedCasinoText(m_CasinoTextTable?.ChinchiroResultNoRoll, "ロールなし");
        string localLabel = m_ChinchiroResultLocalIsDealer
            ? BuildChinchiroDealerLabel(ChinchiroYouLabel)
            : ChinchiroYouLabel;
        Chinchiro.ResultText.text =
            $"{result}\n<size=55%>{ChinchiroDealerLabel}: {FormatChinchiroHand(m_ChinchiroResultDealerHand)}\n{localLabel}: {localRole}</size>";
    }

    /// <summary>
    /// リザルトVFX演出を投げっぱなしで起動する。Director やサーフェスが未設定なら何もしない。
    /// </summary>
    void PlayCasinoResultVfx(
        SpaceCasino.Casino.Result.CasinoResultContext context,
        SpaceCasino.Casino.Result.ICasinoResultVfxSurface surface)
    {
        if (surface == null) return;

        var director = SpaceCasino.Casino.Result.CasinoResultVfxDirector.Instance;
        if (director == null) return;

        director.PlayAsync(context, surface, this.GetCancellationTokenOnDestroy()).Forget();
    }

    public void ShowChinchiroRoleList()
    {
        // 本文の組み立ては RoleListText の参照が決まってからでないと空振りする。
        // ここで立て直しておくと、卓に着いた最初のラウンドで必ず本文が入る
        m_ChinchiroRuleTextDirty = true;
        if (!EnsureChinchiroRoleListUi())
            return;

        SetCasinoPanelVisible(Chinchiro.Root, true);
        m_ChinchiroRoleListPinnedByGamepad = false;
        SetChinchiroRoleListVisible(false, true);
        UpdateChinchiroInputPromptTexts();
    }

    /// <param name="participants">
    /// 参加者スロット順の素性（自分／他プレイヤー＋名前／NPC＋番号）。
    /// マルチではスロット0が自分とは限らないので、必ず ChinchiroCtrl 側の判定結果を渡すこと。
    /// null や長さ不足のときはシングル用の並び（スロット0が自分）にフォールバックする。
    /// 表示名ではなく素性で受けるのは、ラウンド途中の言語切替に追従させるため。
    /// </param>
    public void ShowChinchiroHandList(
        int dealerParticipantIndex,
        IReadOnlyList<ChinchiroParticipantInfo> participants = null)
    {
        if (!EnsureChinchiroUi())
            return;

        for (int i = 0; i < m_ChinchiroParticipantInfos.Length; i++)
        {
            m_ChinchiroParticipantInfos[i] = participants != null && i < participants.Count
                ? participants[i]
                : GetDefaultChinchiroParticipantInfo(i);
        }

        var notRolled = new ChinchiroHandStatus { Kind = ChinchiroHandStatusKind.NotRolled };
        m_ChinchiroDealerHandStatus = notRolled;
        m_ChinchiroDealerParticipantIndex = dealerParticipantIndex;
        m_ChinchiroActiveHandParticipantIndex = -1;
        for (int i = 0; i < m_ChinchiroChildHandStatuses.Length; i++)
            m_ChinchiroChildHandStatuses[i] = notRolled;

        SetCasinoPanelVisible(Chinchiro.Root, true);
        UpdateChinchiroHandListLayout(IsChinchiroRoleListVisible);
        SetCasinoPanelVisible(Chinchiro.HandListPanel, true);
        Chinchiro.HandListText.gameObject.SetActive(true);
        RefreshChinchiroHandList();
    }

    public void UpdateChinchiroHandList(int participantIndex, ChinchiroHand hand, int attempt)
    {
        if (!EnsureChinchiroUi())
            return;

        var status = hand.Role == ChinchiroRole.NoHand
            ? new ChinchiroHandStatus { Kind = ChinchiroHandStatusKind.NoHand, Hand = hand, Attempt = attempt }
            : new ChinchiroHandStatus { Kind = ChinchiroHandStatusKind.Hand, Hand = hand, Attempt = attempt };
        SetChinchiroHandListStatus(participantIndex, status);
    }

    public void SetChinchiroHandListActiveParticipant(int participantIndex)
    {
        if (!EnsureChinchiroUi())
            return;

        m_ChinchiroActiveHandParticipantIndex = participantIndex;
        RefreshChinchiroHandList();
    }

    /// <summary>ベットしなかった参加者の状態を出目一覧に反映する</summary>
    public void SetChinchiroHandListNoBet(int participantIndex)
    {
        SetChinchiroHandListStatus(
            participantIndex, new ChinchiroHandStatus { Kind = ChinchiroHandStatusKind.NoBet });
    }

    /// <summary>親の即時決着で振らなかった参加者の状態を出目一覧に反映する</summary>
    public void SetChinchiroHandListDealerImmediate(int participantIndex)
    {
        SetChinchiroHandListStatus(
            participantIndex, new ChinchiroHandStatus { Kind = ChinchiroHandStatusKind.DealerImmediate });
    }

    void SetChinchiroHandListStatus(int participantIndex, ChinchiroHandStatus status)
    {
        if (!EnsureChinchiroUi())
            return;

        if (participantIndex is >= 0 and < 4 && m_ChinchiroDealerParticipantIndex is >= 0 and < 4)
        {
            m_ChinchiroChildHandStatuses[participantIndex] = status;
            if (participantIndex == m_ChinchiroDealerParticipantIndex)
                m_ChinchiroDealerHandStatus = status;
            RefreshChinchiroHandList();
            return;
        }
        if (participantIndex == 4)
            m_ChinchiroDealerHandStatus = status;
        else if (participantIndex is >= 0 and < 4)
            m_ChinchiroChildHandStatuses[participantIndex] = status;

        RefreshChinchiroHandList();
    }

    /// <summary>出目一覧に出す状態の文言。言語切替に追従させるため呼ばれるたびに作る</summary>
    string FormatChinchiroHandStatus(ChinchiroHandStatus status)
    {
        var t = m_CasinoTextTable;
        return status.Kind switch
        {
            ChinchiroHandStatusKind.Hand => FormatChinchiroHand(status.Hand),
            ChinchiroHandStatusKind.NoHand => FormatChinchiroRuleLine(
                GetLocalizedCasinoText(t?.ChinchiroStatusNoHandFormat, "目なし ({0}/{1})"),
                status.Attempt, ChinchiroCtrl.MaximumRollAttempts),
            ChinchiroHandStatusKind.NoBet => GetLocalizedCasinoText(t?.ChinchiroStatusNoBet, "ベットなし"),
            ChinchiroHandStatusKind.DealerImmediate => GetLocalizedCasinoText(
                t?.ChinchiroStatusDealerImmediate, "親の即時決着で振らず"),
            _ => GetLocalizedCasinoText(t?.ChinchiroStatusNotRolled, "未ロール"),
        };
    }

    void RefreshChinchiroHandList()
    {
        if (Chinchiro?.HandListText == null)
            return;

        string heading = GetLocalizedCasinoText(m_CasinoTextTable?.ChinchiroHandListHeading, "出目一覧");
        var builder = new System.Text.StringBuilder(heading);

        // 親の行を先頭に出し、そのあと子を席順に並べる
        bool hasDealerRow = m_ChinchiroDealerParticipantIndex is >= 0 and < 4;
        if (hasDealerRow)
        {
            builder.Append('\n').Append(FormatChinchiroHandListLine(
                m_ChinchiroDealerParticipantIndex,
                BuildChinchiroDealerLabel(GetChinchiroParticipantLabel(m_ChinchiroDealerParticipantIndex)),
                m_ChinchiroDealerHandStatus));
        }
        else
        {
            builder.Append('\n').Append(FormatChinchiroHandListLine(
                4, ChinchiroDealerLabel, m_ChinchiroDealerHandStatus));
        }

        for (int participantIndex = 0; participantIndex < m_ChinchiroChildHandStatuses.Length; participantIndex++)
        {
            if (hasDealerRow && participantIndex == m_ChinchiroDealerParticipantIndex)
                continue;

            builder.Append('\n').Append(FormatChinchiroHandListLine(
                participantIndex,
                GetChinchiroParticipantLabel(participantIndex),
                m_ChinchiroChildHandStatuses[participantIndex]));
        }
        Chinchiro.HandListText.text = builder.ToString();
    }

    /// <summary>参加者名に親であることの表記を付ける</summary>
    string BuildChinchiroDealerLabel(string participantLabel)
    {
        return FormatChinchiroRuleLine(
            GetLocalizedCasinoText(m_CasinoTextTable?.ChinchiroHandListDealerSuffixFormat, "{0} (親)"),
            participantLabel);
    }

    string FormatChinchiroHandListLine(int participantIndex, string label, ChinchiroHandStatus status)
    {
        Color color = participantIndex == m_ChinchiroActiveHandParticipantIndex
            ? Chinchiro.HandListActiveColor
            : Chinchiro.HandListDefaultColor;
        return $"<color=#{ColorUtility.ToHtmlStringRGBA(color)}>{label}: {FormatChinchiroHandStatus(status)}</color>";
    }

    /// <summary>参加者の表示名。素性から毎回作るので言語切替にそのまま追従する</summary>
    string GetChinchiroParticipantLabel(int participantIndex)
    {
        ChinchiroParticipantInfo info =
            participantIndex >= 0 && participantIndex < m_ChinchiroParticipantInfos.Length
                ? m_ChinchiroParticipantInfos[participantIndex]
                : GetDefaultChinchiroParticipantInfo(participantIndex);

        // 素性が未設定のまま描画される経路（卓に着く前など）では既定の並びに落とす
        if (info.Kind == ChinchiroParticipantKind.Unknown)
            info = GetDefaultChinchiroParticipantInfo(participantIndex);

        return info.Kind switch
        {
            ChinchiroParticipantKind.LocalPlayer => ChinchiroYouLabel,
            ChinchiroParticipantKind.RemotePlayer => string.IsNullOrEmpty(info.RemoteName)
                ? ChinchiroRemotePlayerLabel
                : info.RemoteName,
            _ => GetChinchiroNpcLabel(Mathf.Max(1, info.NpcNumber)),
        };
    }

    /// <summary>素性が渡されていないときの並び。シングルはスロット0が必ず自分になる</summary>
    static ChinchiroParticipantInfo GetDefaultChinchiroParticipantInfo(int participantIndex)
    {
        return participantIndex == 0
            ? new ChinchiroParticipantInfo { Kind = ChinchiroParticipantKind.LocalPlayer }
            : new ChinchiroParticipantInfo
            {
                Kind = ChinchiroParticipantKind.Npc,
                NpcNumber = Mathf.Max(1, participantIndex),
            };
    }

    // ── チンチロの参加者ラベル。ChinchiroCtrl 側からも同じ文言を使うため公開する ──

    /// <summary>自分を指すラベル</summary>
    public string ChinchiroYouLabel =>
        GetLocalizedCasinoText(m_CasinoTextTable?.ChinchiroLabelYou, "あなた");

    /// <summary>親（胴元）を指すラベル</summary>
    public string ChinchiroDealerLabel =>
        GetLocalizedCasinoText(m_CasinoTextTable?.ChinchiroLabelDealer, "親");

    /// <summary>名前が取れない他プレイヤーのラベル</summary>
    public string ChinchiroRemotePlayerLabel =>
        GetLocalizedCasinoText(m_CasinoTextTable?.ChinchiroLabelRemotePlayer, "リモートプレイヤー");

    /// <summary>NPC参加者のラベル</summary>
    public string GetChinchiroNpcLabel(int number)
    {
        return FormatChinchiroRuleLine(
            GetLocalizedCasinoText(m_CasinoTextTable?.ChinchiroLabelNpcFormat, "NPC {0}"), number);
    }

    /// <param name="participantName">
    /// 振り直す参加者の表示名。マルチでは他プレイヤーが「NPC」と出てしまうため、
    /// 呼び出し側で実際の主体（自分／プレイヤー名／NPC n）を解決して渡すこと。
    /// </param>
    public async UniTask ShowChinchiroRerollNoticeAsync(
        string participantName,
        int nextAttempt,
        CancellationToken cancellationToken)
    {
        var t = m_CasinoTextTable;
        // 名前が渡されなかったときは特定のNPCを名指ししない（番号を勝手に決めない）
        string name = string.IsNullOrEmpty(participantName)
            ? FormatChinchiroRuleLine(
                GetLocalizedCasinoText(t?.ChinchiroLabelNpcFormat, "NPC {0}"), string.Empty).Trim()
            : participantName;
        string headline = FormatChinchiroRuleLine(
            GetLocalizedCasinoText(t?.ChinchiroRerollNoticeFormat, "{0}は目なし"), name);
        string reroll = FormatChinchiroRuleLine(
            GetLocalizedCasinoText(t?.ChinchiroRerollPromptFormat, "振り直し {0}/{1}"),
            nextAttempt, ChinchiroCtrl.MaximumRollAttempts);
        if (Chinchiro?.Root == null || Chinchiro.RollTurnText == null) return;
        if (m_ChinchiroRerollNotice == null)
        {
            var root = new GameObject("RerollNotice", typeof(RectTransform), typeof(Image));
            root.transform.SetParent(Chinchiro.Root.transform, false);
            m_ChinchiroRerollNotice = (RectTransform)root.transform;
            SpaceCasino.UI.OasGameUiStyle.Place(m_ChinchiroRerollNotice,
                new Vector2(0, 1), new Vector2(36, -28), new Vector2(380, 104));
            root.TryGetComponent<Image>(out var background);
            background.color = global::OasHudTheme.Panel;
            background.raycastTarget = false;
            m_ChinchiroRerollNoticeText = Instantiate(Chinchiro.RollTurnText, root.transform);
            m_ChinchiroRerollNoticeText.name = "RerollText";
            var rect = m_ChinchiroRerollNoticeText.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(16, 12);
            rect.offsetMax = new Vector2(-16, -12);
            m_ChinchiroRerollNoticeText.fontSize = 26;
            m_ChinchiroRerollNoticeText.margin = Vector4.zero;
            m_ChinchiroRerollNoticeText.enableAutoSizing = false;
            m_ChinchiroRerollNoticeText.alignment = TextAlignmentOptions.TopLeft;
            m_ChinchiroRerollNoticeText.textWrappingMode = TextWrappingModes.Normal;
            m_ChinchiroRerollNoticeText.raycastTarget = false;
        }
        // 停止ダイスと役表示を覆わない、画面上端の小さな専用案内を使う。
        m_ChinchiroRerollNoticeText.text = $"{headline}\n{reroll}";
        ApplyLocalizedFont(m_ChinchiroRerollNoticeText);
        float height = m_ChinchiroRerollNoticeText.GetPreferredValues(
            m_ChinchiroRerollNoticeText.text, 348, Mathf.Infinity).y + 24;
        m_ChinchiroRerollNotice.sizeDelta = new Vector2(380, Mathf.Max(104, height));
        m_ChinchiroRerollNoticeText.gameObject.SetActive(true);
        SetCasinoPanelVisible(m_ChinchiroRerollNotice.gameObject, true);
        int request = ++m_ChinchiroRerollNoticeRequest;
        try
        {
            // 共通通知の0.2秒はフェード開始待ちなので、読める保持時間を別に確保する。
            await UniTask.Delay(TimeSpan.FromSeconds(Mathf.Max(1.2f, Fixed.NotificationDisplayDuration)),
                cancellationToken: cancellationToken);
        }
        finally
        {
            if (request == m_ChinchiroRerollNoticeRequest && m_ChinchiroRerollNotice != null)
                SetCasinoPanelVisible(m_ChinchiroRerollNotice.gameObject, false);
        }
    }

    public void HideChinchiroUi()
    {
        m_ChinchiroRerollNoticeRequest++;
        if (m_ChinchiroRerollNotice != null) SetCasinoPanelVisible(m_ChinchiroRerollNotice.gameObject, false);
        if (Chinchiro == null)
            return;

        SetCasinoPanelVisible(Chinchiro.RollConfirmPanel, false);
        Chinchiro.ResultPanel?.SetActive(false);
        HideChinchiroRollTurn();
        m_ChinchiroDiceRevealActive = false;
        m_ChinchiroRulesWereOpen = false;
        SetChinchiroDiceRevealVisible(false);
        HideChinchiroNpcTurnControls();
        SetCasinoPanelVisible(Chinchiro.HandListPanel, false);
        // 卓を降りたら前の卓の内容を持ち越さない
        m_HasChinchiroResult = false;
        Array.Clear(m_ChinchiroParticipantInfos, 0, m_ChinchiroParticipantInfos.Length);
        Array.Clear(m_ChinchiroChildHandStatuses, 0, m_ChinchiroChildHandStatuses.Length);
        Array.Clear(m_ChinchiroDiceRevealValues, 0, m_ChinchiroDiceRevealValues.Length);
        m_ChinchiroDealerHandStatus = default;
        m_ChinchiroDealerParticipantIndex = -1;
        m_ChinchiroActiveHandParticipantIndex = -1;
        m_ChinchiroDiceRevealShowRole = false;
        m_ChinchiroRollTurnParticipantIndex = -1;
        SetChinchiroBetLimit(ChinchiroBetLimitDisplay.Hidden, 0);
        m_ChinchiroRoleListPinnedByGamepad = false;
        SetChinchiroRoleListVisible(false, true, restoreHandList: false);
        SetCasinoPanelVisible(Chinchiro.Root, false);
    }

    /// <param name="participantIndex">
    /// 手番の参加者スロット。表示名ではなく席で受けるのは、言語切替に追従させるため。
    /// 親の席なら「親」と出す。
    /// </param>
    public void ShowChinchiroRollTurn(int participantIndex, int attempt)
    {
        if (!EnsureChinchiroUi())
            return;

        m_ChinchiroRollTurnParticipantIndex = participantIndex;
        m_ChinchiroRollTurnAttempt = attempt;
        SetCasinoPanelVisible(Chinchiro.Root, true);
        RefreshChinchiroRollTurnText();
        SetChinchiroRollTurnVisible(true);
    }

    /// <summary>手番の表示を組み立てる。言語切替のときにも呼べるよう席と回数から毎回作る</summary>
    void RefreshChinchiroRollTurnText()
    {
        if (Chinchiro?.RollTurnText == null || m_ChinchiroRollTurnParticipantIndex < 0)
            return;

        var t = m_CasinoTextTable;
        string turnName = m_ChinchiroRollTurnParticipantIndex == m_ChinchiroDealerParticipantIndex
            ? ChinchiroDealerLabel
            : GetChinchiroParticipantLabel(m_ChinchiroRollTurnParticipantIndex);
        string turn = FormatChinchiroRuleLine(
            GetLocalizedCasinoText(t?.ChinchiroRollTurnNameFormat, "{0}の番"), turnName);
        string count = FormatChinchiroRuleLine(
            GetLocalizedCasinoText(t?.ChinchiroRollCountFormat, "ロール {0}/{1}"),
            m_ChinchiroRollTurnAttempt, ChinchiroCtrl.MaximumRollAttempts);
        Chinchiro.RollTurnText.text = $"{turn}\n{count}";
    }

    public void HideChinchiroRollTurn()
    {
        SetChinchiroRollTurnVisible(false);
    }

    void SetChinchiroRollTurnVisible(bool visible)
    {
        if (Chinchiro?.RollTurnText == null)
        {
            if (m_ChinchiroRollTurnBackground != null)
                m_ChinchiroRollTurnBackground.gameObject.SetActive(false);
            return;
        }

        var textRect = Chinchiro.RollTurnText.rectTransform;
        if (visible)
        {
            SpaceCasino.UI.OasGameUiStyle.Place(textRect, new Vector2(0, 1), new Vector2(36, -28), new Vector2(380, 104));
            Chinchiro.RollTurnText.margin = new Vector4(18, 12, 18, 12);
            Chinchiro.RollTurnText.fontSize = Chinchiro.RollTurnText.fontSizeMax = 27;
            Chinchiro.RollTurnText.fontSizeMin = 22;
            Chinchiro.RollTurnText.enableAutoSizing = true;
            Chinchiro.RollTurnText.alignment = TextAlignmentOptions.TopLeft;
            if (m_ChinchiroRollTurnBackground == null)
            {
                var background = new GameObject("ChinchiroRollTurnBackground", typeof(RectTransform), typeof(Image));
                background.layer = textRect.gameObject.layer;
                background.TryGetComponent(out m_ChinchiroRollTurnBackground);
                m_ChinchiroRollTurnBackground.color = global::OasHudTheme.Panel;
                m_ChinchiroRollTurnBackground.raycastTarget = false;
            }

            // 子に置くと文字を覆うため、同じ親の下で文字の直前に描画する。
            var backgroundRect = m_ChinchiroRollTurnBackground.rectTransform;
            backgroundRect.SetParent(textRect.parent, false);
            backgroundRect.anchorMin = textRect.anchorMin;
            backgroundRect.anchorMax = textRect.anchorMax;
            backgroundRect.pivot = textRect.pivot;
            backgroundRect.anchoredPosition3D = textRect.anchoredPosition3D;
            backgroundRect.sizeDelta = textRect.sizeDelta;
            backgroundRect.localScale = textRect.localScale;
            backgroundRect.localRotation = textRect.localRotation;
            backgroundRect.SetAsLastSibling();
            backgroundRect.SetSiblingIndex(textRect.GetSiblingIndex());
        }

        if (m_ChinchiroRollTurnBackground != null)
        {
            var backgroundMotion = SpaceCasino.UI.CasinoPanelMotion.Attach(m_ChinchiroRollTurnBackground.rectTransform);
            if (visible) backgroundMotion.SetRestPosition(textRect.anchoredPosition);
            backgroundMotion.SetVisible(visible);
        }
        var textMotion = SpaceCasino.UI.CasinoPanelMotion.Attach(textRect);
        if (visible) textMotion.SetRestPosition(textRect.anchoredPosition);
        textMotion.SetVisible(visible);
    }

    bool m_ChinchiroFastForwardActive;
    Color m_ChinchiroFastForwardButtonBaseColor = Color.white;
    bool m_HasChinchiroFastForwardButtonBaseColor;

    /// <summary>
    /// チンチロの早送り状態の UI 表示（インジケータ・ボタン色・ラベル）を切り替える
    /// </summary>
    public void SetChinchiroFastForwardActive(bool active)
    {
        m_ChinchiroFastForwardActive = active;
        if (Chinchiro == null)
            return;

        Chinchiro.FastForwardIndicator?.SetActive(active);

        if (Chinchiro.NpcFastForwardButton != null &&
            Chinchiro.NpcFastForwardButton.TryGetComponent<Image>(out var buttonImage))
        {
            if (!m_HasChinchiroFastForwardButtonBaseColor)
            {
                m_ChinchiroFastForwardButtonBaseColor = buttonImage.color;
                m_HasChinchiroFastForwardButtonBaseColor = true;
            }
            buttonImage.color = active
                ? Chinchiro.FastForwardActiveColor
                : m_ChinchiroFastForwardButtonBaseColor;
        }

        UpdateChinchiroInputPromptTexts();
    }

    public void ShowChinchiroNpcTurnControls(
        UnityAction skipAction,
        UnityAction fastForwardAction)
    {
        if (Chinchiro?.NpcTurnControlRoot == null ||
            Chinchiro.NpcSkipButton == null ||
            Chinchiro.NpcFastForwardButton == null)
            return;

        ClearChinchiroNpcTurnControlActions();
        m_ChinchiroNpcSkipAction = skipAction;
        m_ChinchiroNpcFastForwardAction = fastForwardAction;
        Chinchiro.NpcSkipButton.onClick.AddListener(m_ChinchiroNpcSkipAction);
        Chinchiro.NpcFastForwardButton.onClick.AddListener(m_ChinchiroNpcFastForwardAction);
        Chinchiro.NpcSkipButton.interactable = true;
        Chinchiro.NpcFastForwardButton.interactable = true;
        SetCasinoPanelVisible(Chinchiro.NpcTurnControlRoot, true);
        ClearChinchiroNpcTurnControlSelection();
        UpdateChinchiroInputPromptTexts();
    }

    public void HideChinchiroNpcTurnControls()
    {
        if (Chinchiro == null)
            return;

        ClearChinchiroNpcTurnControlActions();
        SetCasinoPanelVisible(Chinchiro.NpcTurnControlRoot, false);
    }

    void ClearChinchiroNpcTurnControlActions()
    {
        if (Chinchiro?.NpcSkipButton != null && m_ChinchiroNpcSkipAction != null)
            Chinchiro.NpcSkipButton.onClick.RemoveListener(m_ChinchiroNpcSkipAction);
        if (Chinchiro?.NpcFastForwardButton != null && m_ChinchiroNpcFastForwardAction != null)
            Chinchiro.NpcFastForwardButton.onClick.RemoveListener(m_ChinchiroNpcFastForwardAction);
        m_ChinchiroNpcSkipAction = null;
        m_ChinchiroNpcFastForwardAction = null;
    }

    void ClearChinchiroNpcTurnControlSelection()
    {
        EventSystem eventSystem = EventSystem.current;
        GameObject selected = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
        if (selected == null)
            return;

        GameObject skip = Chinchiro.NpcSkipButton != null ? Chinchiro.NpcSkipButton.gameObject : null;
        GameObject fastForward = Chinchiro.NpcFastForwardButton != null ? Chinchiro.NpcFastForwardButton.gameObject : null;
        if (selected != skip && selected != fastForward)
            return;

        ClearNavigationHover();
        eventSystem.SetSelectedGameObject(null);
    }

    public async UniTask PlayChinchiroSkipTransitionAsync(CancellationToken cancellationToken)
    {
        if (!EnsureChinchiroUi())
            return;

        CanvasGroup transitionGroup = EnsureChinchiroSkipTransitionOverlay();
        if (transitionGroup == null)
            return;

        transitionGroup.DOKill();
        transitionGroup.alpha = 0f;
        transitionGroup.blocksRaycasts = true;
        transitionGroup.gameObject.SetActive(true);
        try
        {
            await transitionGroup.DOFade(1f, Chinchiro.SkipTransitionFadeDuration)
                .SetUpdate(true)
                .AsyncWaitForCompletion()
                .AsUniTask()
                .AttachExternalCancellation(cancellationToken);
            await transitionGroup.DOFade(0f, Chinchiro.SkipTransitionFadeDuration)
                .SetUpdate(true)
                .AsyncWaitForCompletion()
                .AsUniTask()
                .AttachExternalCancellation(cancellationToken);
        }
        finally
        {
            transitionGroup.alpha = 0f;
            transitionGroup.blocksRaycasts = false;
            transitionGroup.gameObject.SetActive(false);
        }
    }

    CanvasGroup EnsureChinchiroSkipTransitionOverlay()
    {
        if (m_ChinchiroSkipTransitionGroup != null)
            return m_ChinchiroSkipTransitionGroup;
        if (Chinchiro?.Root == null)
            return null;

        var overlay = new GameObject(
            "ChinchiroSkipTransition",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(CanvasGroup));
        overlay.layer = Chinchiro.Root.layer;
        overlay.transform.SetParent(Chinchiro.Root.transform, false);
        overlay.transform.SetAsLastSibling();
        var rect = (RectTransform)overlay.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        if (overlay.TryGetComponent(out Image image))
        {
            image.color = Chinchiro.SkipTransitionColor;
            image.raycastTarget = true;
        }
        if (!overlay.TryGetComponent(out m_ChinchiroSkipTransitionGroup))
            return null;

        m_ChinchiroSkipTransitionGroup.alpha = 0f;
        m_ChinchiroSkipTransitionGroup.blocksRaycasts = false;
        return m_ChinchiroSkipTransitionGroup;
    }

    public void BeginChinchiroDiceReveal()
    {
        if (!EnsureChinchiroUi())
            return;

        Array.Clear(m_ChinchiroDiceRevealValues, 0, m_ChinchiroDiceRevealValues.Length);
        m_ChinchiroDiceRevealShowRole = false;
        RefreshChinchiroDiceRevealText();
        m_ChinchiroRulesWereOpen = m_ChinchiroRoleListShown;
        SetChinchiroRoleListVisible(false, true);
        m_ChinchiroDiceRevealActive = true;
    }

    public void HideChinchiroDiceRevealDuringCameraMove() => SetChinchiroDiceRevealVisible(false);

    public void RevealChinchiroDiceValue(int diceIndex, int value, ChinchiroHand hand)
    {
        if (Chinchiro?.DiceRevealText == null || diceIndex is < 0 or >= 3)
            return;

        m_ChinchiroDiceRevealValues[diceIndex] = value;
        m_ChinchiroDiceRevealHand = hand;
        m_ChinchiroDiceRevealShowRole = hand.IsResolved && diceIndex == m_ChinchiroDiceRevealValues.Length - 1;
        RefreshChinchiroDiceRevealText();
        SetChinchiroDiceRevealVisible(true);
    }

    /// <summary>
    /// ダイス開示の表示を組み立てる。目の表記も役名も言語で変わるので、
    /// 言語切替のときにも呼べるよう開示済みの値から毎回作り直す。
    /// </summary>
    void RefreshChinchiroDiceRevealText()
    {
        if (Chinchiro?.DiceRevealText == null)
            return;

        string roleText = m_ChinchiroDiceRevealShowRole
            ? $"<size={Chinchiro.DiceRevealRoleSizePercent}%>{FormatChinchiroHand(m_ChinchiroDiceRevealHand)}</size>\n"
            : string.Empty;
        Chinchiro.DiceRevealText.text = roleText + BuildChinchiroDiceRevealText();
    }

    public void EndChinchiroDiceReveal()
    {
        SetChinchiroDiceRevealVisible(false);
        if (!m_ChinchiroDiceRevealActive)
            return;

        m_ChinchiroDiceRevealActive = false;
        if (m_ChinchiroRoleListPinnedByGamepad || IsPointerOverChinchiroRoleList())
            SetChinchiroRoleListVisible(true, true);
        m_ChinchiroRulesWereOpen = false;
    }

    bool IsPointerOverChinchiroRoleList()
    {
        if (Mouse.current == null || Chinchiro?.RoleListHoverTrigger == null ||
            !Chinchiro.RoleListHoverTrigger.gameObject.activeInHierarchy ||
            Chinchiro.RoleListHoverTrigger.transform is not RectTransform tab ||
            !tab.TryGetComponent(out Graphic graphic) || graphic.canvas == null)
            return false;

        var canvas = graphic.canvas.rootCanvas;
        var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        Vector2 pointer = Mouse.current.position.ReadValue();
        if (RectTransformUtility.RectangleContainsScreenPoint(tab, pointer, camera))
            return true;
        if (!m_ChinchiroRulesWereOpen || Chinchiro.RoleListPanel == null)
            return false;

        // 非表示の本文を、開いていた位置に戻したときの範囲で判定する。
        var panel = Chinchiro.RoleListPanel;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(panel, pointer, camera, out Vector2 local))
            return false;
        Vector2 delta = Chinchiro.RoleListShownAnchoredPosition - panel.anchoredPosition;
        Rect shownRect = panel.rect;
        shownRect.position += new Vector2(delta.x / panel.localScale.x, delta.y / panel.localScale.y);
        return shownRect.Contains(local);
    }

    void SetChinchiroDiceRevealVisible(bool visible)
    {
        if (Chinchiro?.DiceRevealText == null)
            return;

        var textRect = Chinchiro.DiceRevealText.rectTransform;
        if (visible)
        {
            if (m_ChinchiroDiceRevealBackground == null)
            {
                var background = new GameObject("ChinchiroDiceRevealBackground", typeof(RectTransform), typeof(Image));
                background.transform.SetParent(textRect.parent, false);
                background.TryGetComponent(out m_ChinchiroDiceRevealBackground);
                m_ChinchiroDiceRevealBackground.color = new Color(.027f, .063f, .102f, .95f);
                m_ChinchiroDiceRevealBackground.raycastTarget = false;
            }

            PositionChinchiroDiceReveal(textRect);

            // 文字より背面に差し込む。
            var backgroundRect = m_ChinchiroDiceRevealBackground.rectTransform;
            backgroundRect.SetAsLastSibling();
            backgroundRect.SetSiblingIndex(textRect.GetSiblingIndex());
        }

        if (m_ChinchiroDiceRevealBackground != null)
            SpaceCasino.UI.CasinoPanelMotion.Attach(m_ChinchiroDiceRevealBackground.rectTransform).SetVisible(visible, true);
        SpaceCasino.UI.CasinoPanelMotion.Attach(textRect).SetVisible(visible, true);
    }

    void PositionChinchiroDiceReveal(RectTransform textRect)
    {
        // 上に収まらない場合は、手番の下に置いて中央のダイスを避ける。
        float availableAboveDice = GetChinchiroCanvasHeight(textRect) * .34f - textRect.rect.height - 12f;
        bool aboveDice = availableAboveDice >= 24f;
        var position = aboveDice
            ? new Vector2(0f, -Mathf.Min(availableAboveDice, 145f))
            : new Vector2(36f, -148f);
        textRect.anchorMin = textRect.anchorMax = textRect.pivot = new Vector2(aboveDice ? .5f : 0f, 1f);
        var backgroundRect = m_ChinchiroDiceRevealBackground.rectTransform;
        backgroundRect.anchorMin = textRect.anchorMin;
        backgroundRect.anchorMax = textRect.anchorMax;
        backgroundRect.pivot = textRect.pivot;
        backgroundRect.sizeDelta = textRect.sizeDelta;
        backgroundRect.localScale = textRect.localScale;
        backgroundRect.localRotation = textRect.localRotation;
        SpaceCasino.UI.CasinoPanelMotion.Attach(textRect).SetRestPosition(position);
        SpaceCasino.UI.CasinoPanelMotion.Attach(backgroundRect).SetRestPosition(position);
    }

    /// <summary>開示済みのダイスの目を区切りで並べる。未開示は「-」</summary>
    string BuildChinchiroDiceRevealText()
    {
        string separator = GetLocalizedCasinoText(m_CasinoTextTable?.ChinchiroDiceSeparator, "・");
        return string.Join(separator, Array.ConvertAll(m_ChinchiroDiceRevealValues, FormatChinchiroDiceValue));
    }

    /// <summary>
    /// サイコロの目の表記。漢数字を使う言語とアラビア数字の言語があるため多言語テーブルから引く。
    /// 表記は「半角スペース区切りで6個」の1キーにまとめてある。
    /// </summary>
    string FormatChinchiroDiceValue(int value)
    {
        if (value is < 1 or > 6)
            return "-";

        string[] faces = GetChinchiroDiceFaces();
        return faces != null ? faces[value - 1] : value.ToString();
    }

    /// <summary>
    /// サイコロの目の表。区切りで割ってちょうど6個でなければ壊れているとみなし、
    /// 算用数字で出す（黙って一部だけ化けるより分かりやすい）。表は言語ごとにキャッシュする。
    /// </summary>
    string[] GetChinchiroDiceFaces()
    {
        if (m_ChinchiroDiceFacesLanguage == m_CurrentLanguage)
            return m_ChinchiroDiceFaces;

        m_ChinchiroDiceFacesLanguage = m_CurrentLanguage;
        string raw = GetLocalizedCasinoText(m_CasinoTextTable?.ChinchiroDiceFaceList, "一 二 三 四 五 六");
        string[] faces = raw.Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
        if (faces.Length != 6)
        {
            Debug.LogWarning($"[Chinchiro] サイコロの目の表記が6個ではありません: \"{raw}\"（算用数字で表示します）");
            faces = null;
        }
        m_ChinchiroDiceFaces = faces;
        return faces;
    }

    public async UniTask WaitForChinchiroRollConfirmationAsync(
        int attempt,
        CancellationToken cancellationToken)
    {
        if (!EnsureChinchiroUi())
            return;

        var completion = new UniTaskCompletionSource();
        UnityAction onRollClick = () => completion.TrySetResult();

        m_ChinchiroRollConfirmAttempt = Mathf.Max(1, attempt);
        Chinchiro.RollConfirmButton.onClick.AddListener(onRollClick);
        Chinchiro.ResultPanel.SetActive(false);
        Chinchiro.RollConfirmText.text = BuildChinchiroRollConfirmText(m_ChinchiroRollConfirmAttempt);
        // 案内文は共通Canvasの操作ボタン内に収め、卓上のダイスを隠さない。
        var promptRect = Chinchiro.RollConfirmText.rectTransform;
        promptRect.localScale = Vector3.one;
        SpaceCasino.UI.OasGameUiStyle.Stretch(promptRect);
        Chinchiro.RollConfirmText.margin = new Vector4(16f, 8f, 16f, 8f);
        Chinchiro.RollConfirmText.enableAutoSizing = true;
        Chinchiro.RollConfirmText.fontSize = Chinchiro.RollConfirmText.fontSizeMax = 26f;
        Chinchiro.RollConfirmText.fontSizeMin = 20f;
        Chinchiro.RollConfirmText.textWrappingMode = TextWrappingModes.Normal;
        SetCasinoPanelVisible(Chinchiro.Root, true);
        SetCasinoPanelVisible(Chinchiro.RollConfirmPanel, true);
        Canvas.ForceUpdateCanvases();
        FocusChinchiroDefaultTarget();
        Debug.Log("[Chinchiro] RollConfirm UI表示", this);
        try
        {
            await completion.Task.AttachExternalCancellation(cancellationToken);
        }
        finally
        {
            Chinchiro.RollConfirmButton.onClick.RemoveListener(onRollClick);
            SetCasinoPanelVisible(Chinchiro.RollConfirmPanel, false);
        }
    }

    public async UniTask<bool> WaitForChinchiroEndDecisionAsync(bool canReplay, CancellationToken cancellationToken)
    {
        if (!EnsureChinchiroEndUi())
            return false;

        var completion = new UniTaskCompletionSource<bool>();
        var replayEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
        var exitEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
        replayEntry.callback.AddListener(_ => { if (canReplay && !ConsumeCasinoResultCommand()) completion.TrySetResult(true); });
        exitEntry.callback.AddListener(_ => { if (!ConsumeCasinoResultCommand()) completion.TrySetResult(false); });

        Chinchiro.ReplayTrigger.triggers ??= new List<EventTrigger.Entry>();
        Chinchiro.ExitTrigger.triggers ??= new List<EventTrigger.Entry>();
        var replayClickEntries = Chinchiro.ReplayTrigger.triggers.FindAll(entry => entry.eventID == EventTriggerType.PointerClick);
        var exitClickEntries = Chinchiro.ExitTrigger.triggers.FindAll(entry => entry.eventID == EventTriggerType.PointerClick);
        Chinchiro.ReplayTrigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerClick);
        Chinchiro.ExitTrigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerClick);
        Chinchiro.ReplayTrigger.triggers.Add(replayEntry);
        Chinchiro.ExitTrigger.triggers.Add(exitEntry);
        try
        {
            SetCasinoPanelVisible(Chinchiro.RollConfirmPanel, false);
            SetCasinoPanelVisible(Chinchiro.Root, true);
            Chinchiro.ResultPanel.SetActive(false);
            SetChinchiroEndMenuLayout(canReplay);
            Chinchiro.EndNextParent.Alpha = 0f;
            Chinchiro.EndNextParent.gameObject.SetActive(true);
            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            FocusChinchiroDefaultTarget();
            await DOTween.To(
                    () => Chinchiro.EndNextParent.Alpha,
                    value => Chinchiro.EndNextParent.Alpha = value,
                    1f,
                    ModelUICameraCtrl.PlayCardUI.SharedGameUI.EndNextDisplayDuration)
                .ToUniTask(cancellationToken: cancellationToken);
            FocusChinchiroDefaultTarget();
            return await completion.Task.AttachExternalCancellation(cancellationToken);
        }
        finally
        {
            Chinchiro.ReplayTrigger.triggers.Remove(replayEntry);
            Chinchiro.ExitTrigger.triggers.Remove(exitEntry);
            Chinchiro.ReplayTrigger.triggers.AddRange(replayClickEntries);
            Chinchiro.ExitTrigger.triggers.AddRange(exitClickEntries);
            await HideChinchiroEndMenuAsync();
            HideChinchiroUi();
        }
    }

    bool EnsureChinchiroUi()
    {
        bool isConfigured = Chinchiro != null &&
                            Chinchiro.Root != null &&
                            Chinchiro.ResultPanel != null &&
                            Chinchiro.ResultText != null &&
                            Chinchiro.RollConfirmPanel != null &&
                            Chinchiro.RollConfirmButton != null &&
                            Chinchiro.RollConfirmText != null &&
                            Chinchiro.RollTurnText != null &&
                            Chinchiro.DiceRevealText != null &&
                            Chinchiro.HandListPanel != null &&
                            Chinchiro.HandListText != null;
        if (!isConfigured)
            Debug.LogError("[Chinchiro] UIcanvasCtrl > Chinchiro のUI参照が未設定です。", this);

        return isConfigured;
    }

    bool EnsureChinchiroRoleListUi()
    {
        // シーンの UIcanvasCtrl が Chinchiro セクションを自前で持っている場合（CasinoScene）、
        // 後から足した RoleListText だけ未配線になる。参照が空のときだけパネル配下から拾う。
        // 取り違えを避けるため、パネル配下のTMPがちょうど1つのときに限る
        if (Chinchiro?.RoleListText == null && Chinchiro?.RoleListPanel != null)
        {
            TextMeshProUGUI[] panelTexts = Chinchiro.RoleListPanel.GetComponentsInChildren<TextMeshProUGUI>(true);
            if (panelTexts.Length == 1)
                Chinchiro.RoleListText = panelTexts[0];
        }

        bool isConfigured = Chinchiro != null &&
                            Chinchiro.Root != null &&
                            Chinchiro.RoleListHoverTrigger != null &&
                            Chinchiro.RoleListPanelHoverTrigger != null &&
                            Chinchiro.RoleListPanel != null &&
                            Chinchiro.RoleListCanvasGroup != null;
        if (!isConfigured)
        {
            Debug.LogError("[Chinchiro] UIcanvasCtrl > Chinchiro の役一覧UI参照が未設定です。", this);
            return false;
        }

        if (!m_ChinchiroRoleListEventsRegistered)
        {
            Chinchiro.RoleListHoverTrigger.triggers ??= new List<EventTrigger.Entry>();
            Chinchiro.RoleListPanelHoverTrigger.triggers ??= new List<EventTrigger.Entry>();
            AddChinchiroRoleListHoverEvents(Chinchiro.RoleListHoverTrigger);
            AddChinchiroRoleListHoverEvents(Chinchiro.RoleListPanelHoverTrigger);
            m_ChinchiroRoleListEventsRegistered = true;
        }

        if (!m_ChinchiroRoleListInitialized)
        {
            m_ChinchiroRoleListInitialized = true;
            SetChinchiroRoleListVisible(false, true);
        }

        return true;
    }

    void AddChinchiroRoleListHoverEvents(EventTrigger trigger)
    {
        var enterEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        enterEntry.callback.AddListener(_ => SetChinchiroRoleListVisible(true));
        var exitEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
        exitEntry.callback.AddListener(_ => QueueChinchiroRoleListHide());
        trigger.triggers.Add(enterEntry);
        trigger.triggers.Add(exitEntry);
    }

    void QueueChinchiroRoleListHide()
    {
        if (m_ChinchiroRoleListPinnedByGamepad || m_ChinchiroDiceRevealActive)
            return;

        m_ChinchiroRoleListHideDelay?.Kill();
        m_ChinchiroRoleListHideDelay = DOVirtual.DelayedCall(
            Chinchiro.RoleListHideDelay,
            () => SetChinchiroRoleListVisible(false));
    }

    static void SetCasinoPanelVisible(GameObject panel, bool visible)
    {
        if (panel == null) return;
        if (panel.transform is RectTransform rect)
            SpaceCasino.UI.CasinoPanelMotion.Attach(rect).SetVisible(visible);
        else panel.SetActive(visible);
    }

    internal bool IsChinchiroRoleListVisible =>
        Chinchiro?.RoleListCanvasGroup != null && Chinchiro.RoleListCanvasGroup.gameObject.activeInHierarchy &&
        (m_ChinchiroRoleListShown || Chinchiro.RoleListCanvasGroup.alpha > 0f);

    internal bool IsChinchiroDiceUiVisible => m_ChinchiroDiceRevealActive ||
        (Chinchiro?.RollConfirmPanel != null ? Chinchiro.RollConfirmPanel.activeInHierarchy : false);

    void UpdateChinchiroHandListLayout(bool rulesVisible)
    {
        var panel = Chinchiro?.HandListPanel;
        if (panel == null)
            return;

        if (panel.transform is RectTransform rect)
            SpaceCasino.UI.OasGameUiStyle.PlaceChinchiroHandList(rect, rulesVisible);
    }

    void SetChinchiroRoleListVisible(bool visible, bool immediate = false, bool restoreHandList = true)
    {
        if (Chinchiro?.RoleListPanel == null || Chinchiro.RoleListCanvasGroup == null)
            return;

        if (m_ChinchiroDiceRevealActive)
            return;

        if (visible || immediate)
            m_ChinchiroRoleListHideDelay?.Kill();
        m_ChinchiroRoleListSequence?.Kill();
        m_ChinchiroRoleListShown = visible;
        Chinchiro.RoleListPanel.gameObject.SetActive(true);
        Chinchiro.RoleListCanvasGroup.blocksRaycasts = visible;
        if (restoreHandList && (visible || immediate))
            UpdateChinchiroHandListLayout(visible);
        // 本文に合わせて高さを変えていると隠し位置もずれるので、計算済みならそちらを使う
        Vector2 targetPosition = visible
            ? Chinchiro.RoleListShownAnchoredPosition
            : (m_ChinchiroRoleListHiddenOverride ?? Chinchiro.RoleListHiddenAnchoredPosition);
        float targetAlpha = visible ? 1f : 0f;
        if (immediate)
        {
            Chinchiro.RoleListPanel.anchoredPosition = targetPosition;
            Chinchiro.RoleListCanvasGroup.alpha = targetAlpha;
            return;
        }

        m_ChinchiroRoleListSequence = DOTween.Sequence()
            .SetLink(Chinchiro.RoleListPanel.gameObject)
            .Join(Chinchiro.RoleListPanel.DOAnchorPos(targetPosition, Chinchiro.RoleListSlideDuration)
                .SetEase(Chinchiro.RoleListSlideEase))
            .Join(Chinchiro.RoleListCanvasGroup.DOFade(targetAlpha, Chinchiro.RoleListSlideDuration)
                .SetEase(Chinchiro.RoleListFadeEase));
        if (restoreHandList && !visible)
            m_ChinchiroRoleListSequence.OnComplete(() => UpdateChinchiroHandListLayout(false));
    }

    string FormatChinchiroHand(ChinchiroHand hand)
    {
        var t = m_CasinoTextTable;
        return hand.Role switch
        {
            ChinchiroRole.Pinzoro => GetLocalizedCasinoText(t?.ChinchiroRoleNamePinzoro, "ピンゾロ"),
            ChinchiroRole.Arashi => GetLocalizedCasinoText(t?.ChinchiroRoleNameArashi, "嵐"),
            ChinchiroRole.Shigoro => GetLocalizedCasinoText(t?.ChinchiroRoleNameShigoro, "シゴロ"),
            ChinchiroRole.Deme => FormatChinchiroRuleLine(GetLocalizedCasinoText(t?.ChinchiroRoleNameDemeFormat, "出目 {0}"), hand.Deme),
            ChinchiroRole.Hifumi => GetLocalizedCasinoText(t?.ChinchiroRoleNameHifumi, "ヒフミ"),
            _ => GetLocalizedCasinoText(t?.ChinchiroRoleNameNone, "目なし"),
        };
    }

    bool EnsureChinchiroEndUi()
    {
        bool isConfigured = Chinchiro != null &&
                            Chinchiro.EndNextParent != null &&
                            Chinchiro.ReplayTrigger != null &&
                            Chinchiro.ExitTrigger != null;
        if (!isConfigured)
            Debug.LogError("[Chinchiro] UIcanvasCtrl > Chinchiro の終了UI参照が未設定です。", this);

        return isConfigured;
    }

    void SetChinchiroEndMenuLayout(bool canReplay)
    {
        Transform replay = Chinchiro.ReplayTrigger.transform;
        Transform exit = Chinchiro.ExitTrigger.transform;
        replay.gameObject.SetActive(canReplay);
        replay.localPosition = new Vector3(3.5f, replay.localPosition.y, replay.localPosition.z);
        exit.localPosition = new Vector3(canReplay ? -3.5f : 0f, exit.localPosition.y, exit.localPosition.z);
        UpdateChinchiroInputPromptTexts();
    }

    async UniTask HideChinchiroEndMenuAsync()
    {
        if (Chinchiro?.EndNextParent == null || !Chinchiro.EndNextParent.gameObject.activeSelf)
            return;

        await DOTween.To(
                () => Chinchiro.EndNextParent.Alpha,
                value => Chinchiro.EndNextParent.Alpha = value,
                0f,
                ModelUICameraCtrl.PlayCardUI.SharedGameUI.EndNextDisplayDuration)
            .ToUniTask();
        Chinchiro.EndNextParent.gameObject.SetActive(false);
        Chinchiro.ReplayTrigger.gameObject.SetActive(true);
    }
}
