using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using ActionId = UIcanvasCtrl.BuiltInKeyBindingAction;

namespace SpaceCasino.UI
{
    /// <summary>行動記録から次の目標を一つ表示する、操作を止めないOAS案内。</summary>
    public class TutorialQuestCtrl : MonoBehaviour
    {
        // 既存シーンの参照は保持し、フォント・入力スプライトを引き継ぐ。
        [SerializeField] TutorialQuestSetSO m_QuestSet;
        [SerializeField] CanvasGroup m_PanelGroup;
        [SerializeField] TMP_Text m_HeaderText;
        [SerializeField] Button m_HeaderButton;
        [SerializeField] GameObject m_ListRoot;
        [SerializeField] TMP_Text m_RowTemplate;
        [SerializeField] TMP_Text m_HintTemplate;
        [SerializeField] float m_FadeDuration = 0.35f;
        [SerializeField] Color m_PendingColor = new Color(.949f, .949f, .933f, 1f);
        [SerializeField] Color m_CompletedColor = new Color(.48f, .78f, .62f, 1f);

        UIcanvasCtrl _ui;
        GameObject _canvas;
        RectTransform _panel;
        TMP_Text _body;
        TMP_Text _hint;
        TMP_Text _heading;
        TutorialFocusView _focus;
        Image _background;
        RectTransform _operationPanel;
        InputAction _cancel;
        bool _refreshBindings;
        bool _details;
        bool _initialized;
        bool _session;
        bool _menu;
        NpcSpawnManager _spawner;
        SlotCtrl[] _slots;
        SlotCtrl _recommendedSlot;
        float _nextSlotSearch;
        readonly Dictionary<string, string> _balancedBodyCache = new Dictionary<string, string>();

        public static bool Notify(TutorialQuestId id) => TutorialFlow.Record(id);

        public void Initialize(UIcanvasCtrl ui)
        {
            if (_initialized) return;
            _initialized = true;
            _ui = ui;
            if (m_PanelGroup != null) m_PanelGroup.alpha = 0;
            CreatePanel();
            TutorialFlow.Changed += RefreshLocalizedTexts;
            InputSystem.onActionChange += OnInputBindingsChanged;
            RefreshInputHints();
            ObserveAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

#if UNITY_EDITOR
        /// <summary>実行時の描画だけを使い、進行イベントや保存には接続しない。</summary>
        public static TutorialQuestCtrl CreateEditorPreview(Transform parent, UIcanvasCtrl ui,
            TextImport.LocalizationLanguage language, TMP_FontAsset font)
        {
            var host = new GameObject("目標プレビュー", typeof(RectTransform));
            host.transform.SetParent(parent, false);
            var view = host.AddComponent<TutorialQuestCtrl>();
            view._ui = ui;
            view.CreatePanel(parent);
            view._heading.text = OasGameUiText.NextObjective(language);
            view._body.text = TutorialText.Objective(TutorialQuestId.BuyBuildObject, language);
            view._hint.text = TutorialText.Detail(language);
            view._hint.gameObject.SetActive(false);
            view._operationPanel.gameObject.SetActive(false);
            OasGameUiStyle.Apply(view._canvas.transform, font);
            view._canvas.SetActive(true);
            return view;
        }
#endif

        void CreatePanel(Transform parent = null)
        {
            m_PendingColor = OasHudTheme.Body;
            m_CompletedColor = OasHudTheme.Positive;
            _canvas = new GameObject("OAS_FirstCircuit", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            if (parent != null) _canvas.transform.SetParent(parent, false);
            _canvas.TryGetComponent<Canvas>(out var canvas);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 80;
            _canvas.TryGetComponent<CanvasScaler>(out var scaler);
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            var panel = new GameObject("CurrentObjective", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_canvas.transform, false);
            _panel = (RectTransform)panel.transform;
            _panel.anchorMin = _panel.anchorMax = new Vector2(.5f, 1);
            _panel.pivot = new Vector2(.5f, 1);
            _panel.anchoredPosition = new Vector2(0, -80);
            _panel.sizeDelta = new Vector2(720, 250);
            panel.TryGetComponent<Image>(out var background);
            _background = background;
            background.color = OasHudTheme.Panel;
            background.raycastTarget = false;
            OasPixelFrameGraphic.Attach(background);
            _heading = CreateText("OAS", 20, 18, 30, m_RowTemplate);
            _body = CreateText("Objective", 25, 54, 150, m_RowTemplate);
            _operationPanel = OasGameUiStyle.Rect(_panel, "OperationStrip");
            var operationBackground = _operationPanel.gameObject.AddComponent<Image>();
            operationBackground.color = OasHudTheme.Card;
            operationBackground.raycastTarget = false;
            _hint = CreateText("Controls", 22, 211, 40, m_HintTemplate != null ? m_HintTemplate : m_RowTemplate);
            var marker = new GameObject("Destination", typeof(RectTransform), typeof(TutorialFocusView));
            marker.transform.SetParent(_canvas.transform, false);
            marker.TryGetComponent(out _focus);
            _focus.Initialize(_ui, _hint, m_PendingColor);
            OasGameUiStyle.Apply(_canvas.transform, _ui != null ? _ui.GameUiFont : null);
            _canvas.SetActive(false);
        }

        TMP_Text CreateText(string label, float size, float y, float height, TMP_Text template)
        {
            TMP_Text text;
            if (template != null) text = Instantiate(template, _panel);
            else
            {
                var go = new GameObject(label, typeof(RectTransform), typeof(TextMeshProUGUI));
                go.transform.SetParent(_panel, false);
                go.TryGetComponent<TextMeshProUGUI>(out var tmp);
                text = tmp;
            }
            text.name = label;
            text.gameObject.SetActive(true);
            if (text.TryGetComponent<LayoutElement>(out var element)) element.ignoreLayout = true;
            var rect = text.rectTransform;
            rect.anchorMin = new Vector2(0, 1);
            rect.anchorMax = new Vector2(1, 1);
            rect.pivot = new Vector2(.5f, 1);
            rect.anchoredPosition = new Vector2(0, -y);
            rect.sizeDelta = new Vector2(-36, height);
            text.fontSize = size;
            text.enableAutoSizing = false;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.overflowMode = TextOverflowModes.Overflow;
            text.color = m_PendingColor;
            text.raycastTarget = false;
            return text;
        }

        async UniTaskVoid ObserveAsync(CancellationToken token)
        {
            try
            {
                while (true)
                {
                    if (_refreshBindings)
                    {
                        _refreshBindings = false;
                        RefreshInputHints();
                    }
                    if (SpaceCasino.Network.MultiplayerSession.IsActive && TutorialCasino.Active)
                        TutorialCasino.RequestCancel();
                    RefreshLocalizedTexts();
                    await UniTask.Delay(TimeSpan.FromSeconds(.2), ignoreTimeScale: true, cancellationToken: token);
                }
            }
            catch (OperationCanceledException) { }
        }

        public void RefreshLocalizedTexts()
        {
            if (_canvas == null || _ui == null) return;
            bool visible = (TutorialFlow.Guiding || (_details && TutorialFlow.Tracking)) && !_session &&
                !_ui.TutorialOverlayBlocked && !_ui.IsSystemMenuVisible
                && !TutorialFlow.AllDone && !SpaceCasino.Casino.OrbitRouletteTable.IsPresentingFor(_ui);
            _canvas.SetActive(visible);
            if (!visible) return;
            _panel.gameObject.SetActive(true);
            var id = TutorialFlow.Current;
            var lang = _ui.CurrentLanguage;
            bool confirming = _ui.TutorialPurchaseConfirmationVisible;
            bool placing = id == TutorialQuestId.Build || (id == TutorialQuestId.BuildAfterReturn
                && TutorialFlow.Progress?.PurchasedAfterReturn == true);
            _heading.text = OasGameUiText.NextObjective(lang);
            string rawBody = confirming ? TutorialText.ConfirmPurchase(lang)
                : TutorialCasino.Active ? TutorialText.Game(TutorialCasino.Game, lang)
                : TutorialText.Objective(placing ? TutorialQuestId.Build : id, lang);
            bool compact = !confirming && (_menu || _ui.IsGameMenuVisible);
            bool right = !compact && !confirming
                && (_ui.IsGameplayMenuUiActive || _ui.IsTutorialRadialVisible);
            _background.color = OasHudTheme.Panel;
            string detail = _details && !compact && !confirming ? TutorialText.Detail(lang) : string.Empty;
            if (!confirming && Time.unscaledTime - TutorialFlow.LastPlacementTime < 8 && TutorialFlow.LastPlacementObject != null)
                _heading.text = TutorialFlow.LastPlacementObject.BuildObjNameText?.GetText(lang) + "  "
                    + TutorialText.GreenPoints(lang) + $" {TutorialFlow.LastPlacementPoints:+0;-0;0}";
            bool travelPanelOpen = (id == TutorialQuestId.EnterCasino || id == TutorialQuestId.ReturnHome)
                && _ui.IsGameplayMenuUiActive;
            ActionId action = _ui.IsCasinoPlaying || _ui.IsGameMenuVisible || travelPanelOpen ? ActionId.Cancel : id switch
            {
                TutorialQuestId.Move => ActionId.MoveUp,
                _ when placing => ActionId.ItemSliderUse,
                TutorialQuestId.WelcomeStaff => ActionId.Interact,
                TutorialQuestId.WinCasino when _ui.IsAtCasinoPlanet => _ui.TutorialInteractionAvailable ? ActionId.Interact : ActionId.MoveUp,
                TutorialQuestId.EnterCasino or TutorialQuestId.ReturnHome => _ui.IsGamepadActive
                    ? ActionId.DisableCamera : ActionId.GameplayMenu,
                _ => ActionId.Cancel
            };
            string operation = _ui.IsCasinoPlaying ? TutorialText.LeaveTable(lang)
                : _ui.IsGameMenuVisible || travelPanelOpen ? TutorialText.Back(lang)
                : action == ActionId.DisableCamera ? TutorialText.OpenTravelRadial(lang)
                : action == ActionId.ItemSliderUse ? TutorialText.PlaceItem(lang)
                : action == ActionId.Interact ? (_ui.IsAtCasinoPlanet ? TutorialText.PlayTable(lang) : TutorialText.Talk(lang))
                : action == ActionId.MoveUp ? TutorialText.Move(lang) : TutorialText.OpenMenu(lang);
            string glyph = _ui.GetInputGlyphTagFor(action);
            _hint.text = _ui.GetTutorialServiceHint(id)
                ?? (string.IsNullOrEmpty(glyph) ? operation : glyph + " " + operation);
            _ui.ApplyLocalizedFont(_heading);
            _ui.ApplyLocalizedFont(_body);
            _ui.ApplyLocalizedFont(_hint);
            _body.fontSize = compact ? 22 : 25;
            _heading.color = OasHudTheme.Action;
            _hint.color = OasHudTheme.Muted;
            _heading.gameObject.SetActive(!compact);
            _panel.anchorMin = _panel.anchorMax = new Vector2(right ? 1 : .5f, 1);
            _panel.pivot = _panel.anchorMin;
            var canvasRect = (RectTransform)_canvas.transform;
            float topInset = _ui.GetTutorialTopInset(canvasRect);
            _panel.anchoredPosition = right ? new Vector2(-24, -168) : new Vector2(0, -topInset);
            float canvasWidth = canvasRect.rect.width;
            float width = Mathf.Min(compact ? 1760 : right ? 520 : 720, Mathf.Max(320, canvasWidth - 48));
            float availableBodyWidth = width - (compact ? 300 : 48);
            string balanceSource = string.IsNullOrEmpty(detail) ? rawBody : rawBody + "\u001f" + detail;
            string cacheKey = $"{_body.font?.GetInstanceID() ?? 0}:{_body.fontSize}:{availableBodyWidth}:{balanceSource}";
            if (!_balancedBodyCache.TryGetValue(cacheKey, out string balancedBodyText))
            {
                balancedBodyText = NpcDialogueLineBreaker.BalanceWrappedLines(
                    rawBody,
                    availableBodyWidth,
                    value => _body.GetPreferredValues(value, Mathf.Infinity, Mathf.Infinity).x);
                if (!string.IsNullOrEmpty(detail))
                {
                    balancedBodyText += "\n\n" + NpcDialogueLineBreaker.BalanceWrappedLines(
                        detail,
                        availableBodyWidth,
                        value => _body.GetPreferredValues(value, Mathf.Infinity, Mathf.Infinity).x);
                }
                _balancedBodyCache.Add(cacheKey, balancedBodyText);
            }
            _body.text = balancedBodyText;
            float bodyHeight = _body.GetPreferredValues(_body.text, availableBodyWidth, 1200).y;
            _body.rectTransform.sizeDelta = new Vector2(compact ? -300 : -48, bodyHeight);
            _body.rectTransform.anchoredPosition = new Vector2(compact ? -126 : 0, compact ? -16 : -54);
            _hint.rectTransform.anchorMin = _hint.rectTransform.anchorMax = compact ? new Vector2(1, .5f) : new Vector2(.5f, 1);
            _hint.rectTransform.pivot = compact ? new Vector2(.5f, .5f) : new Vector2(.5f, 1);
            _hint.alignment = compact ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.TopLeft;
            _hint.fontSize = 22;
            // 上下の余白を含めて実際の改行高さを確保する。
            float hintWidth = compact ? 228 : width - 72;
            // ラジアルと明示改行を含む右側の操作案内は、文字の下端にも余白を確保する。
            float hintBottomPadding = right && (_ui.IsTutorialRadialVisible || _hint.text.Contains('\n')) ? _hint.fontSize : 0;
            float hintHeight = Mathf.Max(32, _hint.GetPreferredValues(_hint.text, hintWidth, Mathf.Infinity).y + 8 + hintBottomPadding);
            _hint.rectTransform.sizeDelta = new Vector2(hintWidth, hintHeight);
            _panel.sizeDelta = new Vector2(width, compact ? Mathf.Max(bodyHeight, hintHeight + 24) + 32 : bodyHeight + hintHeight + 110);
            _hint.rectTransform.anchoredPosition = compact ? new Vector2(-138, 0) : new Vector2(0, -bodyHeight - 76);
            _operationPanel.anchorMin = _operationPanel.anchorMax = _hint.rectTransform.anchorMin;
            _operationPanel.pivot = _hint.rectTransform.pivot;
            _operationPanel.sizeDelta = new Vector2(hintWidth + 24, hintHeight + 24);
            _operationPanel.anchoredPosition = _hint.rectTransform.anchoredPosition + (compact ? Vector2.zero : new Vector2(0, 12));
            // 小さい画面では確認ダイアログを避け、案内を下側へ移す。
            if (confirming && _ui.TryGetTutorialConfirmationRect(canvasRect, out Rect confirmation)
                && canvasRect.rect.yMax - topInset - _panel.sizeDelta.y < confirmation.yMax + 16)
            {
                if (canvasRect.rect.yMin + 16 + _panel.sizeDelta.y > confirmation.yMin - 16)
                {
                    // 上下とも空きがないときは、購入窓自身の文言を優先する。
                    _panel.gameObject.SetActive(false);
                }
                else
                {
                    _panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(.5f, 0);
                    _panel.anchoredPosition = new Vector2(0, 16);
                }
            }
            RefreshWaypoint(id);
        }

        void RefreshWaypoint(TutorialQuestId id)
        {
            if (!TutorialFlow.Guiding) { _focus.Hide(); return; }
            var uiTarget = _ui.GetTutorialUiTarget(id);
            if (uiTarget != null)
            {
                _focus.ShowUi(uiTarget, _ui.GetTutorialTargetCaption(uiTarget));
                return;
            }
            if (_ui.IsCasinoPlaying || _ui.IsGameMenuVisible || _ui.IsGameplayMenuUiActive)
            { _focus.Hide(); return; }
            if (id == TutorialQuestId.WinCasino && _ui.IsAtCasinoPlanet && Camera.main != null)
            {
                // 歩行や視点変更で案内先が別の台へ飛ばないよう、選んだ台を保持する。
                if ((_recommendedSlot == null || !_recommendedSlot.gameObject.activeInHierarchy)
                    && Time.unscaledTime >= _nextSlotSearch)
                {
                    _nextSlotSearch = Time.unscaledTime + 2;
                    _slots = FindObjectsByType<SlotCtrl>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                    float distance = float.MaxValue;
                    foreach (var slot in _slots)
                    {
                        float d = (slot.transform.position - _ui.TutorialPlayerPosition).sqrMagnitude;
                        if (d < distance) { _recommendedSlot = slot; distance = d; }
                    }
                }
                // 他の卓を選んだときは、その卓の既存インタラクト表示を優先する。
                if (_recommendedSlot != null && !_ui.TutorialInteractionAvailable)
                    _focus.ShowWorld(_recommendedSlot.transform, TutorialText.RecommendedSlot(_ui.CurrentLanguage));
                else _focus.Hide();
                return;
            }
            if (id != TutorialQuestId.WelcomeStaff) { _focus.Hide(); return; }
            if (_spawner == null) _spawner = FindFirstObjectByType<NpcSpawnManager>();
            var target = _spawner?.GetSpawnedNpc("npcid_rabbit") ?? _spawner?.GetSpawnedNpc("npcid_snagon");
            if (target != null && Camera.main != null)
                _focus.ShowWorld(target.transform, TutorialText.Visitor(_ui.CurrentLanguage));
            else _focus.Hide();
        }

        void OnInputBindingsChanged(object target, InputActionChange change)
        {
            if (change != InputActionChange.BoundControlsChanged || _ui == null) return;
            var source = _ui.TutorialCancelSource;
            if (source == null) return;
            // 複製自身の通知には反応しない。Input Systemの通知中には破棄しない。
            if (ReferenceEquals(target, source)
                || (source.actionMap != null && ReferenceEquals(target, source.actionMap))
                || (source.actionMap?.asset != null && ReferenceEquals(target, source.actionMap.asset)))
                _refreshBindings = true;
        }

        public void RefreshInputHints()
        {
            _cancel?.Dispose();
            _cancel = _ui?.CreateTutorialCancelAction();
            if (_cancel != null)
            {
                _cancel.performed += _ => { if (TutorialCasino.Active) TutorialCasino.RequestCancel(); };
                _cancel.Enable();
            }
            RefreshLocalizedTexts();
        }
        public void SetSuppressedBySession(bool suppressed) { _session = suppressed; RefreshLocalizedTexts(); }
        public void SetSuppressedByMenu(bool suppressed) { _menu = suppressed; RefreshLocalizedTexts(); }
        public void ToggleDetails() { _details = !_details; RefreshLocalizedTexts(); }
        public void CloseDetails() { _details = false; RefreshLocalizedTexts(); }

        void OnDestroy()
        {
            TutorialFlow.Changed -= RefreshLocalizedTexts;
            InputSystem.onActionChange -= OnInputBindingsChanged;
            _cancel?.Dispose();
            if (_canvas != null)
            {
                if (Application.isPlaying) Destroy(_canvas);
                else DestroyImmediate(_canvas);
            }
        }
    }
}
