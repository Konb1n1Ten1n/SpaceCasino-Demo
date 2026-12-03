using System;
using DG.Tweening;
using SpaceCasino.Casino.Result;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>決着・収支・理由を中央へ表示する。スキップした入力は次の操作へ渡さない。</summary>
    public sealed class CasinoRoundResultView : MonoBehaviour
    {
        RectTransform m_Layout, m_Panel, m_Background;
        CasinoPanelMotion m_PanelMotion;
        CanvasGroup m_TitleGroup, m_ValueGroup, m_DetailGroup;
        TMP_Text m_Title, m_Value, m_Detail, m_Account, m_Hint;
        Button m_Replay, m_Leave;
        TMP_Text m_ReplayLabel, m_LeaveLabel;
        Sequence m_Reveal;
        InputAction m_Skip;
        CasinoRoundResult m_Result;
        LocalizationLanguage m_Language;
        bool m_Visible, m_WaitForRelease;
        int m_BlockThroughFrame = -1;
        Action m_NextAction, m_LeaveAction;
        TMP_FontAsset m_Font;
        UguiResultVfxSurface m_VfxSurface;
        public bool IsVisible => m_Visible;
        public bool IsRevealing => m_Reveal != null && m_Reveal.IsActive() && !m_Reveal.IsComplete();
        public CasinoRoundResult Result => m_Result;
        public Button ReplayButton => m_Replay;
        public Button LeaveButton => m_Leave;
        public ICasinoResultVfxSurface VfxSurface => m_VfxSurface;

        public void Build(TMP_FontAsset font)
        {
            m_Font = font;
            OasGameUiStyle.Stretch((RectTransform)transform);
            m_Layout = OasGameUiStyle.Rect(transform, "結果の配置領域");
            OasGameUiStyle.Place(m_Layout, new Vector2(.5f, .5f), Vector2.zero, new Vector2(1920, 1080));
            m_Panel = OasGameUiStyle.Rect(m_Layout, "決着");
            OasGameUiStyle.Place(m_Panel, new Vector2(.5f, .5f), new Vector2(0, 76), new Vector2(740, 346));
            m_Background = OasGameUiStyle.Rect(m_Panel, "結果の背景");
            OasGameUiStyle.Stretch(m_Background);
            Image background = m_Background.gameObject.AddComponent<Image>();
            background.color = OasHudTheme.Panel; background.raycastTarget = false;
            OasPixelFrameGraphic.Attach(background);
            m_PanelMotion = CasinoPanelMotion.Attach(m_Panel);
            RectTransform vfx = OasGameUiStyle.Rect(m_Panel, "結果VFX");
            OasGameUiStyle.Stretch(vfx);
            vfx.gameObject.AddComponent<RawImage>().raycastTarget = false;
            m_VfxSurface = vfx.gameObject.AddComponent<UguiResultVfxSurface>();
            m_Title = Label("勝敗", 64, 102, 82, font, out m_TitleGroup);
            m_Value = Label("チップ増減", 48, 26, 64, font, out m_ValueGroup);
            m_Detail = Label("決着理由", 25, -47, 66, font, out m_DetailGroup);
            m_Account = Label("精算内訳", 21, -117, 58, font, out _);
            m_Account.color = OasHudTheme.Muted;
            m_Hint = Label("操作案内", 19, -198, 30, font, out _);
            m_Hint.color = OasHudTheme.Muted;
            m_Replay = Command("もう一度", -160, font, out m_ReplayLabel);
            m_Leave = Command("離席", 160, font, out m_LeaveLabel);
            m_Replay.onClick.AddListener(() => { if (!ConsumeCommand()) m_NextAction?.Invoke(); });
            m_Leave.onClick.AddListener(() => { if (!ConsumeCommand()) m_LeaveAction?.Invoke(); });
            m_Skip = new InputAction("カジノ結果の演出スキップ", InputActionType.Button);
            m_Skip.AddBinding("<Mouse>/leftButton");
            m_Skip.AddBinding("<Keyboard>/enter");
            m_Skip.AddBinding("<Keyboard>/numpadEnter");
            m_Skip.AddBinding("<Gamepad>/buttonSouth");
            m_Skip.AddBinding("*/{Submit}");
            m_Skip.performed += OnSkip;
            Hide(true);
        }

        TMP_Text Label(string name, float size, float y, float height, TMP_FontAsset font, out CanvasGroup group)
        {
            TMP_Text text = OasGameUiStyle.Text(m_Panel, name, "", size, font);
            OasGameUiStyle.Place(text.rectTransform, new Vector2(.5f, .5f), new Vector2(0, y), new Vector2(688, height));
            text.alignment = TextAlignmentOptions.Center;
            text.enableAutoSizing = true; text.fontSizeMax = size; text.fontSizeMin = size * .8f;
            text.raycastTarget = false;
            group = text.gameObject.AddComponent<CanvasGroup>();
            return text;
        }

        Button Command(string name, float x, TMP_FontAsset font, out TMP_Text label)
        {
            RectTransform rect = OasGameUiStyle.Rect(m_Panel, name);
            OasGameUiStyle.Place(rect, new Vector2(.5f, 0), new Vector2(x, -72), new Vector2(292, 64));
            rect.gameObject.AddComponent<Image>();
            Button button = rect.gameObject.AddComponent<Button>();
            label = OasGameUiStyle.Text(rect, "名前", "", 26, font);
            OasGameUiStyle.Stretch(label.rectTransform); label.alignment = TextAlignmentOptions.Center;
            label.enableAutoSizing = true; label.fontSizeMin = 20; label.fontSizeMax = 26;
            OasGameUiStyle.ApplyButton(button);
            return button;
        }

        public void Show(CasinoRoundResult result, LocalizationLanguage language, string detail)
        {
            Hide(true); m_Result = result; m_Visible = true; m_Language = language;
            ApplyLayout();
            m_PanelMotion.SetVisible(true);
            SetCopy(language, detail);
            m_TitleGroup.alpha = m_ValueGroup.alpha = m_DetailGroup.alpha = 0;
            m_Reveal = DOTween.Sequence().SetUpdate(true).SetLink(gameObject);
            m_Reveal.AppendInterval(.15f);
            m_Reveal.Append(m_TitleGroup.DOFade(1, .2f));
            m_Reveal.Join(m_Title.rectTransform.DOScale(1, .2f).From(result.Outcome == CasinoResultOutcome.Win ? 1.08f : 1.02f));
            m_Reveal.Append(m_ValueGroup.DOFade(1, .25f));
            m_Reveal.Append(m_DetailGroup.DOFade(1, .2f));
            m_Reveal.OnComplete(() => { m_Skip?.Disable(); CasinoResultVfxDirector.Instance?.Skip(); });
            m_Skip.Enable();
            m_BlockThroughFrame = Time.frameCount;
            transform.SetAsLastSibling();
        }

        void ApplyLayout()
        {
            bool poker = m_Result.Game == CasinoGameKind.Poker;
            bool blackjack = m_Result.Game == CasinoGameKind.Blackjack;
            bool baccarat = m_Result.Game == CasinoGameKind.Baccarat;
            bool topResult = baccarat || m_Result.Game == CasinoGameKind.Chinchiro;
            Vector2 position = poker ? new Vector2(CasinoUiLayout.PokerCommandsX, CasinoUiLayout.PokerBottom) :
                topResult ? new Vector2(baccarat ? CasinoUiLayout.BaccaratResultX : 0, CasinoUiLayout.TopResultY) :
                new Vector2(blackjack ? CasinoUiLayout.BlackjackCommandsX : 0, 76);
            OasGameUiStyle.Place(m_Panel, new Vector2(.5f, poker ? 0 : topResult ? 1 : .5f), position,
                poker ? new Vector2(620, 304) : new Vector2(baccarat ? CasinoUiLayout.BaccaratResultWidth : blackjack ? 520 : 740,
                    topResult ? CasinoUiLayout.TopResultHeight : 346));
            // ポーカーの共通操作ボタンが背面にあるため、背景は結果の文字領域に収める。
            if (poker)
                OasGameUiStyle.Place(m_Background, new Vector2(.5f, 1), Vector2.zero, new Vector2(620, 208));
            else
                OasGameUiStyle.Stretch(m_Background);
            m_PanelMotion.SetRestPosition(position);
            float width = poker ? 588 : baccarat ? CasinoUiLayout.BaccaratResultWidth - 40 : blackjack ? 480 : 688;
            PlaceLabel(m_Title, width, poker ? 117 : 102, poker ? 54 : 82, poker ? 46 : blackjack ? 52 : 64);
            PlaceLabel(m_Value, width, poker ? 65 : 26, poker ? 50 : 64, poker ? 38 : 48);
            PlaceLabel(m_Detail, width, poker ? 14 : -47, poker ? 48 : 66, poker ? 24 : 25);
            PlaceLabel(m_Account, width, poker ? -31 : -117, poker ? 38 : 58, poker ? 20 : 21);
            PlaceLabel(m_Hint, width, poker ? 180 : -198, 30, 19);
            OasGameUiStyle.Place((RectTransform)m_Replay.transform, new Vector2(.5f, 0),
                new Vector2(poker ? -150 : blackjack ? -133 : -160, poker ? 40 : -72),
                new Vector2(poker ? 282 : blackjack ? 250 : 292, poker ? 56 : 64));
            OasGameUiStyle.Place((RectTransform)m_Leave.transform, new Vector2(.5f, 0),
                new Vector2(poker ? 150 : blackjack ? 133 : 160, poker ? 40 : -72),
                new Vector2(poker ? 282 : blackjack ? 250 : 292, poker ? 56 : 64));
        }

        static void PlaceLabel(TMP_Text text, float width, float y, float height, float size)
        {
            OasGameUiStyle.Place(text.rectTransform, new Vector2(.5f, .5f), new Vector2(0, y), new Vector2(width, height));
            text.fontSize = text.fontSizeMax = size; text.fontSizeMin = size * .8f;
        }

        public void SetCopy(LocalizationLanguage language, string detail)
        {
            m_Language = language;
            m_Title.text = m_Result.Headline(language);
            m_Title.color = m_Result.Outcome == CasinoResultOutcome.Win ? OasHudTheme.Positive : OasHudTheme.Body;
            m_Value.text = m_Result.SignedDelta;
            m_Value.color = m_Result.NetDelta > 0 ? OasHudTheme.Positive : m_Result.NetDelta < 0 ? OasHudTheme.Negative : OasHudTheme.Body;
            m_Detail.text = detail;
            string bet = CasinoRoundResult.Copy(language, "賭け", "Bet", "赌注", "Ставка", "베팅");
            string returned = CasinoRoundResult.Copy(language, "戻り", "Returned", "返还", "Возврат", "환급");
            string balance = OasGameUiText.CasinoBalanceCaption(language);
            string paid = CasinoRoundResult.Copy(language, "控除", "Paid", "扣除", "Списано", "차감");
            string breakdown = m_Result.Game == CasinoGameKind.Chinchiro ?
                $"{bet} {m_Result.PrimaryValue:N0} · {paid} {m_Result.Wagered:N0} · {returned} {m_Result.Returned:N0}" :
                $"{bet} {m_Result.Wagered:N0} · {returned} {m_Result.Returned:N0}";
            m_Account.text = (m_Result.Wagered >= 0 && m_Result.Returned >= 0 ? breakdown + "\n" : "") + $"{balance} {m_Result.BalanceAfter:N0} SC";
            m_ReplayLabel.text = CasinoRoundResult.Copy(language, "もう一度プレイ", "Play again", "再玩一次", "Играть ещё", "다시 플레이");
            m_LeaveLabel.text = CasinoRoundResult.Copy(language, "離席", "Leave table", "离桌", "Покинуть стол", "자리 떠나기");
        }

        public void SetActions(Action replay, Action leave, bool canReplay = true)
        {
            m_NextAction = replay; m_LeaveAction = leave;
            m_Replay.gameObject.SetActive(replay != null); m_Replay.interactable = canReplay;
            m_Leave.gameObject.SetActive(leave != null);
            // スロットは次のベットを結果直下に置き、離席をその下へ寄せる。
            bool poker = m_Result.Game == CasinoGameKind.Poker;
            ((RectTransform)m_Leave.transform).anchoredPosition = new Vector2(replay != null ?
                (poker ? 150 : m_Result.Game == CasinoGameKind.Blackjack ? 133 : 160) : 0,
                poker ? 40 : m_Result.Game == CasinoGameKind.Slot && m_Result.BalanceAfter > 0 ? -148 : -72);
        }

        public void SetPresentationMode(bool visible, bool instant)
        {
            m_PanelMotion.SetVisible(visible, instant);
            if (instant) m_Reveal?.Complete();
        }

        public void Refresh(Vector2 screenSize)
        {
            if (!m_Visible) return;
            OasGameUiStyle.MatchScreenRoot((RectTransform)transform);
            Rect layout = ((RectTransform)transform).rect;
            float scale = Mathf.Min(layout.width / 1920f, layout.height / 1080f);
            m_Layout.localScale = Vector3.one * scale;
            if (m_WaitForRelease && !IsDecisionHeld()) { m_WaitForRelease = false; m_BlockThroughFrame = Time.frameCount; }
            m_Hint.text = IsRevealing ? CasinoRoundResult.Copy(m_Language, "決定で演出を短縮", "Confirm to skip the reveal", "确认跳过演出", "Подтвердить — пропустить", "확인으로 연출 건너뛰기") : "";
        }

        public void SetFont(TMP_FontAsset font)
        {
            if (font == null || font == m_Font) return;
            m_Font = font;
            foreach (TMP_Text text in GetComponentsInChildren<TMP_Text>(true))
            { text.font = font; text.fontSharedMaterial = font.material; }
        }

        public bool ConsumeCommand()
        {
            if (!m_Visible) return false;
            if (IsRevealing) { SkipReveal(); return true; }
            return m_WaitForRelease || Time.frameCount <= m_BlockThroughFrame;
        }

        void OnSkip(InputAction.CallbackContext _) => SkipReveal();
        public void SkipReveal()
        {
            if (!IsRevealing) return;
            m_WaitForRelease = true; m_BlockThroughFrame = Time.frameCount;
            m_Reveal.Complete(); m_Skip.Disable();
        }

        static bool IsDecisionHeld() => Mouse.current?.leftButton.isPressed == true ||
            Keyboard.current?.enterKey.isPressed == true || Keyboard.current?.numpadEnterKey.isPressed == true ||
            Gamepad.current?.buttonSouth.isPressed == true;

        public void Hide(bool instant = false)
        {
            m_Reveal?.Kill(); m_Reveal = null; m_Skip?.Disable(); m_Visible = false;
            m_VfxSurface?.SetVisible(false);
            m_WaitForRelease = false; m_NextAction = m_LeaveAction = null;
            m_PanelMotion?.SetVisible(false, instant);
            if (m_Title != null) m_Title.rectTransform.localScale = Vector3.one;
        }
        void OnDisable() => Hide(true);
        void OnDestroy() { Hide(true); m_Skip?.Dispose(); }
    }
}
