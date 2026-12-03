using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using TextImport;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>卓上モデルを保ち、旧3D操作パネルの表示と入力を共通Canvasへ受け渡す。</summary>
    [DisallowMultipleComponent]
    public sealed class OasCasinoCanvasView : MonoBehaviour
    {
        sealed class Page
        {
            public Transform Source;
            public RendererGroupAlpha Alpha;
            public CanvasGroup CanvasAlpha;
            public bool ExpiresWithSource;
            public RectTransform Root;
            public CasinoPanelMotion Motion;
            public bool Visible;
            public bool TextOnly;
            public bool AmountInput;
            public bool HandInformation;
            public string Name;
            public OasRouletteBetCanvasView RouletteBet;
            public readonly List<Portrait> Portraits = new List<Portrait>();
        }
        sealed class Portrait
        {
            public RectTransform Rect;
            public int Index;
        }
        sealed class Binding
        {
            public GameObject Source;
            public TMP_Text[] Texts;
            public TMP_Text Label;
            public Button Button;
            public RectTransform Rect;
            public Page Page;
            public string Last;
            public bool PokerStatus;
            public string PreviewValue;
            public string Fallback;
        }
        readonly List<Page> m_Pages = new List<Page>();
        readonly List<Binding> m_Bindings = new List<Binding>();
        readonly Dictionary<GameObject, RectTransform> m_Rects = new Dictionary<GameObject, RectTransform>();
        readonly Dictionary<RectTransform, float> m_InformationPositions = new Dictionary<RectTransform, float>();
        readonly Dictionary<Renderer, bool> m_Renderers = new Dictionary<Renderer, bool>();
        readonly Dictionary<Graphic, bool> m_Graphics = new Dictionary<Graphic, bool>();
        UIcanvasCtrl m_Owner;
        ModelUICameraCtrl m_Model;
        UIcanvasCtrl.PlayCardUI m_PokerUi;
        TMP_FontAsset m_Font;
        CanvasGroup m_Group;
        RectTransform m_ContentRoot;
        RectTransform m_PokerDock, m_PokerHandRoot;
        CasinoPanelMotion m_PokerDockMotion, m_StatusMotion;
        TMP_Text m_SessionStatus;
        bool m_BaccaratResultCommands;
        RectTransform m_RuleBody;
        Button m_RuleToggle;
        TMP_Text m_RuleToggleLabel;
        int m_RuleToggleActivatedFrame = -1;
        readonly Dictionary<PhysicsRaycaster, bool> m_OldRaycasters = new Dictionary<PhysicsRaycaster, bool>();
        string m_PreviewPage;
        LocalizationLanguage? m_PreviewLanguage;
        readonly Dictionary<GameObject, string> m_PreviewValues = new Dictionary<GameObject, string>();
        readonly HashSet<Transform> m_Registered = new HashSet<Transform>();

        public void Bind(UIcanvasCtrl owner, ModelUICameraCtrl model, TMP_FontAsset font, bool preview = false,
            LocalizationLanguage previewLanguage = LocalizationLanguage.JP)
        {
            m_Owner = owner; m_Model = model; m_Font = font;
            m_PokerUi = owner?.PlayCard;
            if (preview && m_PokerUi?.PokerPhaseBannerGroup == null && owner != null)
                m_PokerUi = owner.GetComponentsInChildren<CasinoGameUiBundle>(true)
                    .Select(bundle => bundle.PlayCard).FirstOrDefault(ui => ui?.PokerPhaseBannerGroup != null) ?? m_PokerUi;
            m_PreviewLanguage = preview ? previewLanguage : null;
            if (!TryGetComponent(out m_Group)) m_Group = gameObject.AddComponent<CanvasGroup>();
            m_ContentRoot = OasGameUiStyle.Rect(transform, "中央の操作領域");
            OasGameUiStyle.Place(m_ContentRoot, new Vector2(.5f, .5f), Vector2.zero, new Vector2(1920, 1080));
            m_PokerDock = OasGameUiStyle.Rect(m_ContentRoot, "ポーカー・中央下の小型パネル");
            CasinoUiLayout.PlacePokerDock(m_PokerDock);
            var pokerBack = m_PokerDock.gameObject.AddComponent<Image>();
            pokerBack.color = OasHudTheme.Panel; pokerBack.raycastTarget = false;
            OasPixelFrameGraphic.Attach(pokerBack);
            m_PokerHandRoot = OasGameUiStyle.Rect(m_PokerDock, "手札領域");
            OasGameUiStyle.Stretch(m_PokerHandRoot);
            m_PokerDockMotion = CasinoPanelMotion.Attach(m_PokerDock);
            m_PokerDockMotion.SetVisible(false, true);
            RectTransform status = OasGameUiStyle.Rect(m_ContentRoot, "卓の状態");
            OasGameUiStyle.Place(status, new Vector2(.5f, 0), new Vector2(0, 180), new Vector2(900, 54));
            Image statusBack = status.gameObject.AddComponent<Image>();
            statusBack.color = OasHudTheme.Panel; statusBack.raycastTarget = false;
            OasPixelFrameGraphic.Attach(statusBack);
            m_SessionStatus = OasGameUiStyle.Text(status, "残高と操作", "", 24, m_Font);
            OasGameUiStyle.Stretch(m_SessionStatus.rectTransform);
            m_SessionStatus.margin = new Vector4(18, 12, 18, 12);
            m_StatusMotion = CasinoPanelMotion.Attach(status);
            var p = model.PlayCard;
            if (p != null)
            {
                Add(p.PlayingCard_FirstMenuGroup?.FirstMenuGroup, "カードゲーム");
                Add(p.RuleGroup, "ルール", true);
                Add(p.SharedUI?.InputNumGroup, "賭け額", grid: true);
                Add(p.SharedUI?.EndNextParent, "再戦・離席");
                Add(p.PokerGroup?.BettingRoundGroup, "ポーカー");
                Add(p.BaccaratGroup?.BettingAreaParentGroup, "バカラ");
                Add(p.BlackjackGroup?.ActionButtonGroup, "ブラックジャック");
                Add(p.BlackjackGroup?.InsuranceGroup, "保険");
                Add(p.BlackjackGroup?.DealerHandValueGroup, "ディーラー", textOnly: true, offset: 0);
                Add(p.BlackjackGroup?.PlayerHandValueGroup, "あなたの手札", textOnly: true, offset: 1);
                Add(p.BlackjackGroup?.SecondHandValueGroup, "もう一方の手札", textOnly: true, offset: 2);
                Add(p.ShowDown?.ShowDownGroup, "結果", textOnly: true, offset: 3);
            }
            if (model.Slot != null)
            {
                Add(model.Slot.BetButtonGroup, "スロット");
                Add(model.Slot.StopReelKeyUIParent, "リール停止", bottom: true);
            }
            if (model.Roulette != null)
            {
                Add(model.Roulette.Bet, "ルーレット・賭ける");
                Add(model.Roulette.Ready, "ルーレット・準備");
                Add(model.Roulette.StartRoulette, "ルーレット・回す");
            }
            Add(model.Fixed?.PotGroup, "ポット", textOnly: true, offset: -1);
            if (m_PokerUi?.PokerPhaseBannerGroup != null)
            {
                Add(m_PokerUi.PokerPhaseBannerGroup, "ポーカー進行", textOnly: true, offset: -2);
                m_Bindings[m_Bindings.Count - 1].PokerStatus = true;
                AddPokerTooltip(m_PokerUi.PokerPhaseTMP, -74);
                AddPokerTooltip(m_PokerUi.PokerNextPhaseTMP, -108);
            }
            Add(owner?.Chinchiro?.EndNextParent, "チンチロ・再戦");
            if (!preview)
            {
                foreach (Page page in m_Pages) HideOldPresentation(page.Source);
                // 前面の旧結果カメラも止め、見えない3DボタンがCanvasの操作を奪わないようにする。
                foreach (PhysicsRaycaster raycaster in model.GetComponentsInChildren<PhysicsRaycaster>(true))
                {
                    if (!m_OldRaycasters.ContainsKey(raycaster)) m_OldRaycasters[raycaster] = raycaster.enabled;
                    raycaster.enabled = false;
                }
            }
            else
            {
                m_PreviewPage = m_Pages.Count > 0 ? m_Pages[0].Name : "";
                var bets = model.Slot?.BetButtons;
                if (bets != null)
                    for (int i = 0; i < bets.Length && i < ModelUICameraCtrl.SlotUI.BetPercentages.Length; i++)
                        if (bets[i]?.Et != null)
                            m_PreviewValues[bets[i].Et.gameObject] = Mathf.FloorToInt(12000 * ModelUICameraCtrl.SlotUI.BetPercentages[i]).ToString("N0");
                AddPortraitPreview(model);
                BindRoulettePresentation(FindFirstObjectByType<RouletteCtrl>(FindObjectsInactive.Include));
            }
            Refresh();
        }

        public string[] PreviewPages => m_Pages.Select(p => p.Name).ToArray();
        internal RectTransform PokerHandRoot => m_PokerHandRoot;
        public GameObject RuleToggleTarget => m_RuleToggle != null && m_RuleToggle.gameObject.activeInHierarchy
            ? m_RuleToggle.gameObject : null;
        public void SetPreviewPage(string name) { m_PreviewPage = name; Refresh(); }
        public bool TryGetRect(GameObject source, out RectTransform rect) => m_Rects.TryGetValue(source, out rect);

        public void BindRoulettePresentation(RouletteCtrl table)
        {
            if (table == null || table.GameUiBetBoard == null || !m_Registered.Add(table.GameUiBetBoard.transform)) return;
            RectTransform root = OasGameUiStyle.Rect(m_ContentRoot, "ルーレット・賭け盤・" + table.GetInstanceID());
            OasGameUiStyle.Stretch(root);
            var page = new Page { Source = table.GameUiBetBoard.transform, Alpha = table.GameUiBetBoard,
                Root = root, Motion = CasinoPanelMotion.Attach(root), Name = "ルーレット・賭け盤", ExpiresWithSource = true };
            m_Pages.Add(page);
            page.RouletteBet = root.gameObject.AddComponent<OasRouletteBetCanvasView>();
            bool preview = m_PreviewLanguage.HasValue;
            page.RouletteBet.Bind(table, m_Font, m_PreviewLanguage ?? m_Owner.CurrentLanguage, preview,
                preview ? null : HideOldPresentation,
                (source, rect) => { if (rect != null) m_Rects[source] = rect; else m_Rects.Remove(source); });
            Refresh();
        }

        void AddPokerTooltip(TMP_Text source, float y)
        {
            if (source == null) return;
            RectTransform hit = OasGameUiStyle.Rect(m_Pages[m_Pages.Count - 1].Root, source.name + "・説明");
            OasGameUiStyle.Place(hit, new Vector2(.5f, 0), new Vector2(0, 382 + y), new Vector2(600, 34));
            m_InformationPositions[hit] = 382 + y;
            hit.gameObject.AddComponent<Image>().color = Color.clear;
            hit.gameObject.AddComponent<OasCasinoHoverRelay>().Source = source.gameObject;
            m_Rects[source.gameObject] = hit;
        }

        public void BindCardHandPresentation(RendererGroupAlpha dealer, RendererGroupAlpha player, RendererGroupAlpha second)
        {
            RendererGroupAlpha[] groups = { dealer, player, second };
            string[] names = { "ディーラー", "あなたの手札", "もう一方の手札" };
            for (int i = 0; i < groups.Length; i++)
            {
                if (groups[i] == null || m_Registered.Contains(groups[i].transform)) continue;
                Add(groups[i], names[i], textOnly: true, offset: i,
                    rootName: names[i] + "・卓" + groups[i].GetInstanceID());
                HideOldPresentation(groups[i].transform);
            }
            Refresh();
        }

        /// <summary>カメラ映像と会話文字を表示専用で受け取り、旧ホログラムの面だけを隠す。</summary>
        public void BindPokerPlayerPresentation(GameObject display, RenderTexture portrait, int index)
        {
            if (display == null || !m_Registered.Add(display.transform)) return;
            bool speechOnly = display.TryGetComponent<SpeechBubble>(out _);
            Page page = PortraitPage(display.transform, speechOnly ? display.transform : m_Model.PlayerUIDisplayGroupParent,
                "ポーカー相手・" + display.GetInstanceID(), true);
            if (speechOnly) AddPokerSpeech(page, index);
            else AddPortrait(page, portrait, index);
            HideOldPresentation(display.transform);
            Refresh();
        }

        void AddPokerSpeech(Page page, int index)
        {
            RectTransform bubble = OasGameUiStyle.Rect(page.Root, "RemotePokerSpeech");
            bool left = index < 3;
            OasGameUiStyle.Place(bubble, new Vector2(left ? 0 : 1, 1),
                new Vector2(left ? 40 : -40, -140 - index % 3 * 226), new Vector2(224, 72));
            var background = bubble.gameObject.AddComponent<Image>();
            background.color = OasHudTheme.Panel;
            background.raycastTarget = false;
            OasPixelFrameGraphic.Attach(background);
            TMP_Text caption = OasGameUiStyle.Text(bubble, "Action", "", 21, m_Font);
            OasGameUiStyle.Place(caption.rectTransform, new Vector2(.5f, .5f), Vector2.zero, new Vector2(200, 56));
            caption.enableAutoSizing = true;
            caption.fontSizeMin = 16;
            caption.fontSizeMax = 21;
            caption.richText = false;
            caption.raycastTarget = false;
            BindText(page.Source.gameObject, caption, page);
        }

        Page PortraitPage(Transform source, Transform alphaSource, string rootName, bool expires)
        {
            RectTransform root = OasGameUiStyle.Rect(m_ContentRoot, rootName);
            OasGameUiStyle.Stretch(root);
            RendererGroupAlpha alpha = null;
            if (alphaSource != null) alphaSource.TryGetComponent(out alpha);
            var page = new Page { Source = source, Alpha = alpha, Root = root,
                Motion = CasinoPanelMotion.Attach(root), Name = "ポーカー相手", ExpiresWithSource = expires };
            m_Pages.Add(page);
            return page;
        }

        void AddPortrait(Page page, Texture portrait, int index)
        {
            RectTransform card = OasGameUiStyle.Rect(page.Root, "相手" + index);
            // 最初の3席を左へまとめ、人数が多いときだけ右列を使う。
            bool left = index < 3;
            OasGameUiStyle.Place(card, new Vector2(left ? 0 : 1, 1),
                new Vector2(left ? 40 : -40, -140 - index % 3 * 226), new Vector2(224, 216));
            page.Portraits.Add(new Portrait { Rect = card, Index = index });
            Image portraitBackground = card.gameObject.AddComponent<Image>();
            portraitBackground.color = OasHudTheme.Panel;
            OasPixelFrameGraphic.Attach(portraitBackground);
            RectTransform imageSlot = OasGameUiStyle.Rect(card, "映像枠");
            OasGameUiStyle.Place(imageSlot, new Vector2(.5f, 1), new Vector2(0, -8), new Vector2(200, 140));
            RectTransform image = OasGameUiStyle.Rect(imageSlot, "カメラ映像");
            OasGameUiStyle.Stretch(image);
            image.gameObject.AddComponent<RawImage>().texture = portrait;
            if (portrait != null)
            {
                var fit = image.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = (float)portrait.width / portrait.height;
            }
            TMP_Text caption = OasGameUiStyle.Text(card, "会話", "", 21, m_Font);
            OasGameUiStyle.Place(caption.rectTransform, new Vector2(.5f, 0), new Vector2(0, 8), new Vector2(200, 56));
            caption.enableAutoSizing = true; caption.fontSizeMin = 16; caption.fontSizeMax = 21;
            var binding = BindText(page.Source.gameObject, caption, page);
            binding.Fallback = OasGameUiText.CasinoOpponentCaption(m_PreviewLanguage ?? m_Owner.CurrentLanguage) + " " + (index + 1);
            if (m_PreviewLanguage.HasValue)
                binding.PreviewValue = binding.Fallback;
        }

        void AddPortraitPreview(ModelUICameraCtrl model)
        {
            if (model.PlayerUIDisplayGroupParent == null) return;
            Page page = PortraitPage(model.PlayerUIDisplayGroupParent, model.PlayerUIDisplayGroupParent,
                "ポーカー相手", false);
            for (int i = 0; i < 3; i++) AddPortrait(page, model.NPCCameraRenderTextureTemplate, i);
        }

        void Add(Component source, string name, bool rule = false, bool grid = false, bool textOnly = false,
            int offset = 0, bool bottom = false, string rootName = null)
        {
            if (source == null || !m_Registered.Add(source.transform)) return;
            RectTransform root = OasGameUiStyle.Rect(m_ContentRoot, rootName ?? name);
            OasGameUiStyle.Stretch(root);
            var page = new Page { Source = source.transform, Alpha = source is RendererGroupAlpha a ? a : null,
                CanvasAlpha = source is CanvasGroup cg ? cg : null,
                Root = root, Motion = CasinoPanelMotion.Attach(root), Name = name, TextOnly = textOnly, AmountInput = grid,
                HandInformation = textOnly && offset >= 0 && offset < 3 };
            m_Pages.Add(page);
            if (textOnly)
            {
                RectTransform surface = OasGameUiStyle.Rect(root, "情報背景");
                Vector2 anchor = offset < 0 ? new Vector2(.5f, 0) : new Vector2(.5f, .5f);
                Vector2 position = offset < 0 ? new Vector2(0, 244) :
                    offset == 3 ? new Vector2(0, 76) : new Vector2(0, offset == 0 ? 224 : -90 - (offset - 1) * 94);
                Vector2 dimensions = new Vector2(offset == 3 ? 740 : offset < 0 ? 900 : 550, offset == 3 ? 346 : offset == -2 ? 112 : 68);
                if (page.HandInformation)
                {
                    anchor = new Vector2(.5f, 0);
                    position = new Vector2(CasinoUiLayout.BlackjackCommandsX, 684 - offset * 90);
                    dimensions = new Vector2(520, 78);
                }
                OasGameUiStyle.Place(surface, anchor, position, dimensions);
                Image background = surface.gameObject.AddComponent<Image>();
                background.color = OasHudTheme.Panel;
                background.raycastTarget = false;
                OasPixelFrameGraphic.Attach(background);
                TMP_Text text = OasGameUiStyle.Text(root, "値", "", offset == 3 ? 38f : 27f, m_Font);
                OasGameUiStyle.Place(text.rectTransform, anchor, position, dimensions);
                if (offset < 0)
                {
                    m_InformationPositions[surface] = position.y;
                    m_InformationPositions[text.rectTransform] = position.y;
                }
                text.alignment = TextAlignmentOptions.Center;
                text.margin = new Vector4(18, 12, 18, 12);
                BindText(source.gameObject, text, page);
                return;
            }
            if (rule)
            {
                RectTransform panel = OasGameUiStyle.Rect(root, "ルール本文");
                OasGameUiStyle.Place(panel, new Vector2(.5f, .5f), new Vector2(0, 76), new Vector2(820, 600));
                m_RuleBody = panel;
                panel.gameObject.SetActive(false);
                CasinoPanelMotion.Attach(panel);
                Image ruleBackground = panel.gameObject.AddComponent<Image>();
                ruleBackground.color = OasHudTheme.Panel;
                OasPixelFrameGraphic.Attach(ruleBackground);
                var scroll = panel.gameObject.AddComponent<ScrollRect>();
                scroll.horizontal = false;
                TMP_Text title = OasGameUiStyle.Text(panel, "ゲーム名", "", 32, m_Font);
                OasGameUiStyle.Place(title.rectTransform, new Vector2(0, 1), new Vector2(24, -20), new Vector2(772, 60));
                if (m_Model.PlayCard?.RuleTitleTMpro != null) BindText(m_Model.PlayCard.RuleTitleTMpro.gameObject, title, page);
                RectTransform viewport = OasGameUiStyle.Rect(panel, "本文領域");
                OasGameUiStyle.Place(viewport, new Vector2(0, 1), new Vector2(24, -90), new Vector2(772, 486));
                scroll.viewport = viewport;
                viewport.gameObject.AddComponent<RectMask2D>();
                TMP_Text text = OasGameUiStyle.Text(viewport, "本文", "", 24, m_Font);
                text.alignment = TextAlignmentOptions.TopLeft;
                text.textWrappingMode = TextWrappingModes.Normal;
                OasGameUiStyle.Place(text.rectTransform, new Vector2(0, 1), Vector2.zero, new Vector2(772, 700));
                scroll.content = text.rectTransform;
                if (m_Model.PlayCard?.RuleMainTextTMpro != null) BindText(m_Model.PlayCard.RuleMainTextTMpro.gameObject, text, page);
                RectTransform countBack = OasGameUiStyle.Rect(root, "NPC人数背景");
                OasGameUiStyle.Place(countBack, new Vector2(.5f, 0), new Vector2(0, 244), new Vector2(304, 48));
                Image countBackground = countBack.gameObject.AddComponent<Image>();
                countBackground.color = OasHudTheme.Panel;
                OasPixelFrameGraphic.Attach(countBackground);
                TMP_Text npcCountText = OasGameUiStyle.Text(root, "NPC人数", "", 26, m_Font);
                OasGameUiStyle.Place(npcCountText.rectTransform, new Vector2(.5f, 0), new Vector2(0, 244), new Vector2(304, 48));
                npcCountText.alignment = TextAlignmentOptions.Center;
                if (m_Model.PlayCard?.NPCCountFieldText != null)
                {
                    BindText(m_Model.PlayCard.NPCCountFieldText.gameObject, npcCountText, page);
                    m_Rects[m_Model.PlayCard.NPCCountFieldText.gameObject] = countBack;
                }
                RectTransform toggle = OasGameUiStyle.Rect(root, "ルールを開閉");
                OasGameUiStyle.Place(toggle, new Vector2(.5f, 0), new Vector2(354, 64), new Vector2(224, 68));
                toggle.gameObject.AddComponent<Image>();
                m_RuleToggle = toggle.gameObject.AddComponent<Button>();
                m_RuleToggleLabel = OasGameUiStyle.Text(toggle, "名前", "", 24, m_Font);
                OasGameUiStyle.Stretch(m_RuleToggleLabel.rectTransform);
                m_RuleToggleLabel.alignment = TextAlignmentOptions.Center;
                m_RuleToggleLabel.enableAutoSizing = true;
                m_RuleToggleLabel.fontSizeMin = 18;
                m_RuleToggleLabel.fontSizeMax = 24;
                OasGameUiStyle.ApplyButton(m_RuleToggle);
                m_RuleToggle.onClick.AddListener(() =>
                {
                    // 独自ナビと標準Submitが同じ入力を届けても、開閉は一度だけ行う。
                    if (m_RuleToggleActivatedFrame == Time.frameCount) return;
                    m_RuleToggleActivatedFrame = Time.frameCount;
                    CasinoPanelMotion motion = CasinoPanelMotion.Attach(m_RuleBody);
                    motion.SetVisible(!motion.TargetVisible);
                });
            }
            if (grid)
            {
                RectTransform panel = OasGameUiStyle.Rect(root, "入力");
                OasGameUiStyle.Place(panel, new Vector2(.5f, 0), new Vector2(0, 48), new Vector2(416, 540));
                Image inputBackground = panel.gameObject.AddComponent<Image>();
                inputBackground.color = OasHudTheme.Panel;
                OasPixelFrameGraphic.Attach(inputBackground);
                TMP_Text value = OasGameUiStyle.Text(panel, "賭け額", "", 34, m_Font);
                OasGameUiStyle.Place(value.rectTransform, new Vector2(.5f, 1), new Vector2(0, -22), new Vector2(370, 64));
                value.alignment = TextAlignmentOptions.Center;
                TMP_Text sourceValue = m_Model.PlayCard?.SharedUI?.NumFieldPanel?.TMP;
                if (sourceValue != null) BindText(sourceValue.gameObject, value, page);
                root = panel;
            }
            EventTrigger[] triggers = source.GetComponentsInChildren<EventTrigger>(true);
            int i = 0;
            int count = triggers.Count(trigger => !m_Rects.ContainsKey(trigger.gameObject));
            foreach (EventTrigger trigger in triggers)
            {
                if (m_Rects.ContainsKey(trigger.gameObject)) continue;
                RectTransform rect = OasGameUiStyle.Rect(root, "操作" + i);
                if (grid)
                    OasGameUiStyle.Place(rect, new Vector2(0, 1), new Vector2(24 + i % 3 * 126, -110 - i / 3 * 77), new Vector2(116, 66));
                else if (rule)
                    OasGameUiStyle.Place(rect, new Vector2(.5f, 0), new Vector2((i - 1.5f) * 236, 64), new Vector2(224, 68));
                else if (name == "再戦・離席" || name == "チンチロ・再戦")
                    OasGameUiStyle.Place(rect, new Vector2(.5f, .5f), new Vector2((i - (count - 1) * .5f) * 320, -172), new Vector2(292, 64));
                else
                    OasGameUiStyle.Place(rect, new Vector2(.5f, 0),
                        new Vector2((i % 5 - (Mathf.Min(count, 5) - 1) * .5f) * 236, 64 + i / 5 * 78), new Vector2(224, 68));
                Image surface = rect.gameObject.AddComponent<Image>();
                Button button = rect.gameObject.AddComponent<Button>();
                TMP_Text label = OasGameUiStyle.Text(rect, "名前", "", grid ? 27 : 26, m_Font);
                OasGameUiStyle.Stretch(label.rectTransform);
                label.margin = new Vector4(18, 6, 18, 6);
                label.enableAutoSizing = true; label.fontSizeMin = 18; label.fontSizeMax = grid ? 27 : 26;
                label.alignment = TextAlignmentOptions.Center;
                bool bare = !grid && name != "再戦・離席" && name != "スロット";
                OasGameUiStyle.ApplyButton(button, bare);
                var relay = rect.gameObject.AddComponent<OasCasinoCommandRelay>();
                relay.Source = trigger.gameObject;
                button.onClick.AddListener(relay.Click);
                var binding = BindText(trigger.gameObject, label, page);
                binding.Button = button; binding.Rect = rect;
                m_Rects.Add(trigger.gameObject, rect);
                i++;
            }
        }

        Binding BindText(GameObject source, TMP_Text target, Page page)
        {
            var binding = new Binding { Source = source, Label = target, Page = page,
                Texts = source.GetComponentsInChildren<TMP_Text>(true) };
            m_Bindings.Add(binding);
            return binding;
        }

        internal void HideOldPresentation(Transform root)
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                // 卓の結果VFXはそのまま使い、旧UIの文字と面だけを隠す。
                if (renderer.TryGetComponent<SpaceCasino.Casino.Result.ModelSpaceResultVfxSurface>(out _)) continue;
                if (!m_Renderers.ContainsKey(renderer)) m_Renderers.Add(renderer, renderer.forceRenderingOff);
                renderer.forceRenderingOff = true;
            }
            foreach (Graphic graphic in root.GetComponentsInChildren<Graphic>(true))
            {
                if (!m_Graphics.ContainsKey(graphic)) m_Graphics.Add(graphic, graphic.enabled);
                graphic.enabled = false;
            }
        }

        void Refresh()
        {
            if (m_Group == null) return;
            OasGameUiStyle.MatchScreenRoot((RectTransform)transform);
            float fit = Mathf.Min(((RectTransform)transform).rect.width / 1920f, ((RectTransform)transform).rect.height / 1080f);
            m_ContentRoot.localScale = Vector3.one * fit;
            bool preview = m_PreviewPage != null;
            if (!preview) m_Owner?.RefreshCasinoRoundResult();
            bool visible = preview || m_Owner != null && m_Owner.IsCasinoPlaying &&
                !SpaceCasino.Casino.OrbitRouletteTable.IsPresentingFor(m_Owner);
            // 子領域の退出フェードが終わるまで、表示だけを残す。入力は直ちに止める。
            m_Group.alpha = 1;
            m_Group.blocksRaycasts = visible && !preview;
            m_Group.interactable = visible && !preview;
            if (m_SessionStatus != null)
            {
                LocalizationLanguage language = m_PreviewLanguage ?? m_Owner.CurrentLanguage;
                var poker = m_PokerUi;
                bool pokerActive = poker?.PokerPhaseBannerGroup != null && poker.PokerPhaseBannerGroup.gameObject.activeInHierarchy &&
                    poker.PokerPhaseBannerGroup.alpha > .01f;
                string balance = preview ? "12,000" : pokerActive ? poker.ChipsHeldTMP?.text : m_Owner.GameUiChipBalance;
                if (string.IsNullOrWhiteSpace(balance)) balance = "—";
                string caption = OasGameUiText.CasinoBalanceCaption(language);
                m_SessionStatus.text = caption + "  " + balance + " SC";
            }
            for (int i = m_Pages.Count - 1; i >= 0; i--)
            {
                Page expired = m_Pages[i];
                if (!expired.ExpiresWithSource || expired.Source != null) continue;
                m_Bindings.RemoveAll(b => b.Page == expired);
                Destroy(expired.Root.gameObject);
                m_Pages.RemoveAt(i);
                m_Registered.RemoveWhere(t => t == null);
                foreach (Renderer renderer in m_Renderers.Keys.Where(r => r == null).ToArray()) m_Renderers.Remove(renderer);
                foreach (Graphic graphic in m_Graphics.Keys.Where(g => g == null).ToArray()) m_Graphics.Remove(graphic);
            }
            bool amountInputVisible = !preview && m_Pages.Any(page => page.AmountInput &&
                page.Source != null && page.Source.gameObject.activeInHierarchy &&
                (page.Alpha == null || page.Alpha.TotalAlpha > .01f) &&
                (page.CanvasAlpha == null || page.CanvasAlpha.alpha > .01f));
            bool chinchiroDiceUi = preview ? false : m_Owner.IsChinchiroDiceUiVisible;
            foreach (Page page in m_Pages)
            {
                // 狭い画面では相手表示を2列にし、画面下中央の手札を覆わない。
                foreach (Portrait portrait in page.Portraits)
                {
                    portrait.Rect.localScale = Vector3.one;
                }
                if (page.RouletteBet != null) page.RouletteBet.SetLanguage(m_PreviewLanguage ?? m_Owner.CurrentLanguage);
                bool show = visible && (preview ? page.Name == m_PreviewPage :
                    page.Source != null && page.Source.gameObject.activeInHierarchy &&
                    (page.Alpha == null || page.Alpha.TotalAlpha > .01f) &&
                    (page.CanvasAlpha == null || page.CanvasAlpha.alpha > .01f));
                // 実プレイの精算は共通の結果パネルへ任せ、再戦や離席の途中にも旧表示を出さない。
                if (!preview && (page.Name == "結果" || m_Owner.HasCasinoRoundResult && page.TextOnly)) show = false;
                if (amountInputVisible && page.HandInformation) show = false;
                if (amountInputVisible && page.Name == "ポーカー") show = false;
                if (!preview && page.Name == "ポット" && m_Pages.Any(p => p.Name == "ポーカー進行" &&
                    p.Source != null && p.Source.gameObject.activeInHierarchy && p.CanvasAlpha != null && p.CanvasAlpha.alpha > .01f)) show = false;
                if (!preview && page.Name == "スロット" && !m_Owner.CanCasinoSlotBet) show = false;
                bool hidePot = chinchiroDiceUi ? page.Source == m_Model.Fixed?.PotGroup?.transform : false;
                page.Visible = hidePot ? false : show;
                page.Motion.SetVisible(page.Visible, preview || hidePot);
            }
            foreach (Binding binding in m_Bindings)
            {
                if (!binding.Page.Visible || binding.Source == null) continue;
                bool active = preview || binding.Source.activeInHierarchy;
                if (binding.Button != null)
                {
                    if (binding.Button.gameObject.activeSelf != active) binding.Button.gameObject.SetActive(active);
                    bool available = preview || SourceAvailable(binding.Source);
                    binding.Button.interactable = available;
                    if (binding.Button.TryGetComponent(out OasSelectableView view))
                        view.SetExternalFocus(EventSystem.current != null && EventSystem.current.currentSelectedGameObject == binding.Source);
                }
                string value = string.Join("\n", binding.Texts.Where(t => t != null && (preview || t.gameObject.activeInHierarchy))
                    .Select(t => t.text).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct());
                if (preview && m_PreviewValues.TryGetValue(binding.Source, out string sample)) value = sample;
                if (preview && binding.PreviewValue != null) value = binding.PreviewValue;
                if (binding.PokerStatus && m_PokerUi != null)
                {
                    var poker = m_PokerUi;
                    LocalizationLanguage lang = m_PreviewLanguage ?? m_Owner.CurrentLanguage;
                    string phase = preview ? "PREFLOP" : poker.PokerPhaseTMP?.text;
                    string next = preview ? "FLOP" : poker.PokerNextPhaseTMP?.text;
                    string bet = preview ? "20" : poker.PotChipTMP?.text;
                    string players = preview ? "4" : poker.PlayerCountTMP?.text;
                    value = OasGameUiText.CasinoDisplayCopy(phase, lang) + "  ·  " +
                        OasGameUiText.CasinoDisplayCopy("POT", lang) + " " + bet + " SC  ·  " +
                        OasGameUiText.CasinoPlayersCaption(lang) + " " + players + "\n" +
                        OasGameUiText.CasinoNextCaption(lang) + " " + OasGameUiText.CasinoDisplayCopy(next, lang);
                }
                if (string.IsNullOrWhiteSpace(value) && binding.Fallback != null) value = binding.Fallback;
                if (string.IsNullOrWhiteSpace(value) && binding.Page.Name == "ルール")
                    // 元プレハブの Down は増加、Up は減少へ配線されている。
                    value = binding.Source.name == "Down" ? "NPC ＋" : binding.Source.name == "Up" ? "NPC −" : value;
                if (binding.Source == m_Model.PlayCard?.NPCCountFieldText?.gameObject) value = "NPC: " + value;
                if (preview && string.IsNullOrWhiteSpace(value)) value = binding.Button != null ? "—" : binding.Page.Name + "\n20";
                value = OasGameUiText.CasinoDisplayCopy(value, m_PreviewLanguage ?? m_Owner.CurrentLanguage);
                if (binding.Button != null && binding.Page.Name == "スロット")
                    value = OasGameUiText.CasinoBetCaption(m_PreviewLanguage ?? m_Owner.CurrentLanguage) + "\n" + value + " SC";
                if (binding.Button != null && binding.Page.Name == "リール停止")
                    value = OasGameUiText.CasinoStopCaption(m_PreviewLanguage ?? m_Owner.CurrentLanguage) + " " + value;
                if (binding.Button != null && (binding.Page.Name == "再戦・離席" || binding.Page.Name == "チンチロ・再戦"))
                    value = Casino.Result.CasinoRoundResult.Copy(m_PreviewLanguage ?? m_Owner.CurrentLanguage,
                        binding.Source == m_Model.PlayCard?.SharedUI?.NextGamePanel || binding.Source == m_Owner.Chinchiro?.ReplayTrigger?.gameObject ? "もう一度プレイ" : "離席",
                        binding.Source == m_Model.PlayCard?.SharedUI?.NextGamePanel || binding.Source == m_Owner.Chinchiro?.ReplayTrigger?.gameObject ? "Play again" : "Leave table",
                        binding.Source == m_Model.PlayCard?.SharedUI?.NextGamePanel || binding.Source == m_Owner.Chinchiro?.ReplayTrigger?.gameObject ? "再玩一次" : "离桌",
                        binding.Source == m_Model.PlayCard?.SharedUI?.NextGamePanel || binding.Source == m_Owner.Chinchiro?.ReplayTrigger?.gameObject ? "Играть ещё" : "Покинуть стол",
                        binding.Source == m_Model.PlayCard?.SharedUI?.NextGamePanel || binding.Source == m_Owner.Chinchiro?.ReplayTrigger?.gameObject ? "다시 플레이" : "자리 떠나기");
                if (value != binding.Last) { binding.Label.text = value; binding.Last = value; }
                if (binding.Page.Name == "ルール" && binding.Label.name == "本文")
                    binding.Label.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                        Mathf.Max(500, binding.Label.preferredHeight + 36));
            }
            int extraRows = 0;
            bool pokerDock = m_PokerHandRoot.Cast<Transform>().Any(child => child.gameObject.activeSelf);
            m_PokerDockMotion.SetVisible(visible && pokerDock, preview);
            bool blackjack = !preview && (m_Owner.GameUiResultKind == Casino.Result.CasinoGameKind.Blackjack ||
                m_Pages.Any(p => p.Visible && (p.HandInformation || p.Name == "ブラックジャック" || p.Name == "保険")));
            foreach (Page page in m_Pages.Where(p => p.Visible && !p.TextOnly && p.Name != "賭け額" && p.Name != "ルール"))
            {
                Binding[] commands = m_Bindings.Where(b => b.Page == page && b.Button != null && b.Button.gameObject.activeSelf).ToArray();
                bool chinchiroResult = page.Name == "チンチロ・再戦";
                bool result = page.Name == "再戦・離席" || chinchiroResult;
                bool slotResult = !preview && page.Name == "スロット" && m_Owner.HasCasinoRoundResult;
                if (page.Name == "再戦・離席")
                {
                    // 結果が先に消えても、操作ボタンは元の位置で閉じる。
                    m_BaccaratResultCommands = m_Owner.GameUiResultKind switch
                    {
                        Casino.Result.CasinoGameKind.Baccarat => true,
                        null => m_BaccaratResultCommands,
                        _ => false
                    };
                }
                if (result) commands = commands.OrderBy(b => b.Source == m_Model.PlayCard?.SharedUI?.NextGamePanel ||
                    b.Source == m_Owner.Chinchiro?.ReplayTrigger?.gameObject ? 0 : 1).ToArray();
                if (!result && !slotResult) extraRows = Mathf.Max(extraRows, Mathf.Max(0, (commands.Length - 1) / 5));
                for (int j = 0; j < commands.Length; j++)
                {
                    if ((preview, m_BaccaratResultCommands, page.Name) is (false, true, "再戦・離席"))
                    {
                        OasGameUiStyle.Place(commands[j].Rect, new Vector2(.5f, 1f),
                            new Vector2(CasinoUiLayout.BaccaratResultX + (j - (commands.Length - 1) * .5f) * CasinoUiLayout.BaccaratResultButtonSpacing,
                                CasinoUiLayout.TopResultButtonY), CasinoUiLayout.BaccaratResultButtonSize);
                        continue;
                    }
                    if (chinchiroResult)
                    {
                        OasGameUiStyle.Place(commands[j].Rect, new Vector2(.5f, 1f),
                            new Vector2((j - (commands.Length - 1) * .5f) * 320, CasinoUiLayout.TopResultButtonY), new Vector2(292, 64));
                        continue;
                    }
                    if (pokerDock && (page.Name == "ポーカー" || result))
                    {
                        int columns = result ? 2 : 3;
                        int cells = Mathf.Min(commands.Length - j / columns * columns, columns);
                        OasGameUiStyle.Place(commands[j].Rect, new Vector2(.5f, 0),
                            new Vector2(CasinoUiLayout.PokerCommandsX + (j % columns - (cells - 1) * .5f) * (result ? 300 : 198),
                                CasinoUiLayout.PokerBottom + 40 + j / columns * 66), new Vector2(result ? 282 : 186, 56));
                        continue;
                    }
                    if (blackjack && (page.Name == "ブラックジャック" || page.Name == "保険" || result))
                    {
                        int cells = Mathf.Min(commands.Length - j / 2 * 2, 2);
                        OasGameUiStyle.Place(commands[j].Rect, new Vector2(.5f, 0),
                            new Vector2(CasinoUiLayout.BlackjackCommandsX + (j % 2 - (cells - 1) * .5f) * 266,
                                (result ? 350 : 64) + j / 2 * 78), new Vector2(250, 64));
                        continue;
                    }
                    int rowCount = Mathf.Min(commands.Length - j / 5 * 5, 5);
                    OasGameUiStyle.Place(commands[j].Rect, result ? new Vector2(.5f, .5f) : new Vector2(.5f, 0),
                        commands[j].Rect.anchoredPosition, new Vector2(result ? 292 : 224, result ? 64 : 68));
                    commands[j].Rect.anchoredPosition = new Vector2((j % 5 - (rowCount - 1) * .5f) * (result ? 320 : 236),
                        result ? -172 : (slotResult ? 366 : 64) + j / 5 * 78);
                }
            }
            // 数字パッドが消えるまでは、残高とポットをパッドの上に置く。
            bool amountInputOccupiesScreen = amountInputVisible || m_Pages.Any(page => page.AmountInput &&
                (preview ? page.Name == m_PreviewPage : page.Root.gameObject.activeInHierarchy));
            float informationOffset = amountInputOccupiesScreen ? 432 : extraRows * 78;
            if (m_SessionStatus != null)
            {
                RectTransform status = (RectTransform)m_SessionStatus.transform.parent;
                Vector2 position = pokerDock ? new Vector2(CasinoUiLayout.PokerCommandsX, amountInputOccupiesScreen ? 610 : 166) :
                    blackjack ? new Vector2(CasinoUiLayout.BlackjackCommandsX, amountInputOccupiesScreen ? 800 : 320) : new Vector2(0, 180 + informationOffset);
                // 役一覧を開いている間は、右側の本文に残高欄がかからない幅にする。
                float standardWidth = !preview && m_Owner.IsChinchiroRoleListVisible ? 720 : 900;
                status.sizeDelta = new Vector2(pokerDock ? 600 : blackjack ? 520 : standardWidth, 54);
                m_StatusMotion.SetRestPosition(position);
                bool showStatus = visible ? preview || !(m_Owner.HasCasinoRoundResult || chinchiroDiceUi) : false;
                m_StatusMotion.SetVisible(showStatus, preview || chinchiroDiceUi);
            }
            foreach (var pair in m_InformationPositions)
                if (pair.Key != null)
                {
                    pair.Key.anchoredPosition = pokerDock ? new Vector2(CasinoUiLayout.PokerCommandsX,
                        (amountInputOccupiesScreen ? 680 : 224) + pair.Value - 244) :
                        new Vector2(blackjack ? CasinoUiLayout.BlackjackCommandsX : 0, pair.Value + informationOffset);
                    if (pair.Key.name == "情報背景" || pair.Key.name == "値")
                        pair.Key.sizeDelta = new Vector2(pokerDock ? 600 : blackjack ? 520 : 900, pair.Key.sizeDelta.y);
                }
            foreach (Page amount in m_Pages.Where(p => p.AmountInput))
                if (amount.Root.Find("入力") is RectTransform input)
                    input.anchoredPosition = new Vector2(pokerDock ? CasinoUiLayout.PokerCommandsX : blackjack ? CasinoUiLayout.BlackjackCommandsX : 0, 48);
            if (m_RuleToggleLabel != null)
                m_RuleToggleLabel.text = Casino.Result.CasinoRoundResult.Copy(m_PreviewLanguage ?? m_Owner.CurrentLanguage,
                    m_RuleBody.gameObject.activeSelf ? "ルールを閉じる" : "ルール",
                    m_RuleBody.gameObject.activeSelf ? "Close rules" : "Rules",
                    m_RuleBody.gameObject.activeSelf ? "关闭规则" : "规则",
                    m_RuleBody.gameObject.activeSelf ? "Закрыть правила" : "Правила",
                    m_RuleBody.gameObject.activeSelf ? "규칙 닫기" : "규칙");
        }

        bool SourceAvailable(GameObject source)
        {
            var baccarat = m_Model != null ? m_Model.PlayCard?.BaccaratGroup : null;
            if (baccarat != null && source == baccarat.BetConfirmObj &&
                !HasBetOverlay(baccarat.PlayerOverlay) && !HasBetOverlay(baccarat.BankerOverlay) &&
                !HasBetOverlay(baccarat.TieOverlay) && !HasBetOverlay(baccarat.PlayerPairOverlay) &&
                !HasBetOverlay(baccarat.BankerPairOverlay)) return false;
            if (source.TryGetComponent(out EventTrigger trigger) && !trigger.enabled) return false;
            if (source.TryGetComponent(out Selectable selectable) && !selectable.IsInteractable()) return false;
            foreach (CanvasGroup group in source.GetComponentsInParent<CanvasGroup>())
                if (!group.interactable || group.alpha <= .01f) return false;
            return true;
        }

        // 既存の賭け額表示の有効状態を読み、計算や賭けデータには触れない。
        static bool HasBetOverlay(ModelUICameraCtrl.PanelSet overlay)
            => overlay?.MeshR != null && overlay.MeshR.gameObject.activeInHierarchy;

        void OnEnable() { Canvas.willRenderCanvases += Refresh; }
        void OnDisable() { Canvas.willRenderCanvases -= Refresh; }
        void OnDestroy()
        {
            foreach (var pair in m_Renderers) if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value;
            foreach (var pair in m_Graphics) if (pair.Key != null) pair.Key.enabled = pair.Value;
            foreach (var pair in m_OldRaycasters) if (pair.Key != null) pair.Key.enabled = pair.Value;
        }
    }

    /// <summary>進行ラベルに登録済みの説明を、共通Canvasから開閉する。</summary>
    public sealed class OasCasinoHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public GameObject Source;
        bool m_Hovered;
        public void OnPointerEnter(PointerEventData data)
        {
            if (Source == null || !Source.activeInHierarchy) return;
            m_Hovered = true;
            ExecuteEvents.Execute(Source, data, ExecuteEvents.pointerEnterHandler);
        }
        public void OnPointerExit(PointerEventData data)
        {
            if (!m_Hovered) return;
            m_Hovered = false;
            if (Source != null) ExecuteEvents.Execute(Source, data, ExecuteEvents.pointerExitHandler);
        }
        void OnDisable()
        {
            if (m_Hovered && EventSystem.current != null)
                OnPointerExit(new PointerEventData(EventSystem.current));
        }
    }

    /// <summary>通常のポインター操作を元の操作イベントへ渡す。ゲームの計算処理は変えない。</summary>
    public sealed class OasCasinoCommandRelay : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        ISelectHandler, ISubmitHandler
    {
        public GameObject Source;
        bool m_GestureSuppressed;
        GameObject m_PressedSource;
        bool CanRelay => Source != null && Source.activeInHierarchy &&
            TryGetComponent(out Button button) && button.IsInteractable();
        PointerEventData Data() => new PointerEventData(EventSystem.current)
            { pointerCurrentRaycast = new RaycastResult { gameObject = Source } };
        public void OnPointerDown(PointerEventData data)
        {
            ReleasePressedSource();
            m_GestureSuppressed = CameraManager.Instance?.UICanvasCtrl?.ConsumeCasinoResultCommand() == true;
            if (CanRelay && !m_GestureSuppressed)
            {
                m_PressedSource = Source;
                ExecuteEvents.Execute(Source, Data(), ExecuteEvents.pointerDownHandler);
            }
        }
        public void OnPointerUp(PointerEventData data) => ReleasePressedSource();
        void OnDisable() => ReleasePressedSource();
        void ReleasePressedSource()
        {
            var pressed = m_PressedSource;
            m_PressedSource = null;
            if (pressed == null) return;
            var data = new PointerEventData(EventSystem.current)
                { pointerCurrentRaycast = new RaycastResult { gameObject = pressed } };
            if (pressed.activeInHierarchy)
                ExecuteEvents.Execute(pressed, data, ExecuteEvents.pointerUpHandler);
            else
                CameraManager.Instance?.ModelUICameraCtrl?.ButtonClickUpAnimation(data);
        }
        public void Click()
        {
            bool suppressed = m_GestureSuppressed;
            m_GestureSuppressed = false;
            if (CanRelay && !suppressed && CameraManager.Instance?.UICanvasCtrl?.ConsumeCasinoResultCommand() != true)
                ExecuteEvents.Execute(Source, Data(), ExecuteEvents.pointerClickHandler);
        }
        public void OnSelect(BaseEventData data) => SelectSourceAsync().Forget();
        async UniTaskVoid SelectSourceAsync()
        {
            try
            {
                // EventSystemの選択処理が終わってから、既存のゲームパッド操作対象へ渡す。
                await UniTask.Yield(PlayerLoopTiming.Update, this.GetCancellationTokenOnDestroy());
                EventSystem system = EventSystem.current;
                if (Source != null && Source.activeInHierarchy && system != null &&
                    system.currentSelectedGameObject == gameObject)
                    system.SetSelectedGameObject(Source);
            }
            catch (OperationCanceledException) { }
        }
        public void OnSubmit(BaseEventData data) { Click(); }
    }
}
