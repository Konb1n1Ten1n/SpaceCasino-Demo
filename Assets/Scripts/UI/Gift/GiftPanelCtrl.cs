using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>
    /// 配布イベントの一覧。HUD の配布アイコンから開く。
    /// 何が配られているかを確認し、選んで受け取るとインベントリへ入る。
    ///
    /// 画面はコードで組み立てる（<see cref="SaveSlotSelectCtrl"/> と同じ方針）。
    ///
    /// ⚠️ 受け取り判定は <see cref="GiftService.TryClaim"/> に任せること。
    ///    ここで空きを見てから別経路で追加すると、あいだにショップ購入が挟まったときに
    ///    インベントリ上限を超える。
    /// </summary>
    [DisallowMultipleComponent]
    public class GiftPanelCtrl : MonoBehaviour
    {
        /// <summary>スロット選択(500)より手前、家の暗転(700)より奥。</summary>
        const int CANVAS_SORTING_ORDER = 550;

        const float ROW_HEIGHT = 116f;
        const float ROW_SPACING = 10f;
        const float PANEL_WIDTH = 900f;
        const float PANEL_HEIGHT = 620f;

        /// <summary>画面の文言。呼び出し側（UIcanvasCtrl）が現在の言語で解決して渡す。</summary>
        public sealed class Texts
        {
            public string Title = "配布物";
            public string Empty = "受け取れる配布物はありません";
            public string Claim = "受け取る";
            public string Close = "閉じる";
            public string CountFormat = "×{0}";
            public string InventoryFull = "インベントリに空きがありません";
            public string Claimed = "受け取りました";
        }

        Texts _texts;
        GiftCatalogSO _catalog;
        BuildObjectInventory _inventory;
        TMP_FontAsset _font;
        Func<TextImport.TextDataSO, string, string> _resolveText;
        Action _onClaimed;
        Canvas _referenceCanvas;
        int _uiLayer;

        /// <summary>開いた直後の1フレームは選択を割り当てない（同フレームの決定入力対策）。</summary>
        bool _focusArmed;

        RectTransform _rowContainer;
        TMP_Text _statusText;
        Button _closeButton;

        UniTaskCompletionSource _closed;
        bool _isClosed;

        /// <summary>
        /// 一覧を開き、閉じられるまで待つ。
        /// </summary>
        /// <param name="onClaimed">1件受け取るたびに呼ばれる（HUDの件数表示の更新用）</param>
        public static async UniTask ShowAsync(
            GiftCatalogSO catalog,
            BuildObjectInventory inventory,
            Texts texts,
            TMP_FontAsset font,
            Func<TextImport.TextDataSO, string, string> resolveText,
            Action onClaimed,
            Canvas referenceCanvas,
            CancellationToken token)
        {
            var go = new GameObject(nameof(GiftPanelCtrl));
            var panel = go.AddComponent<GiftPanelCtrl>();
            panel._referenceCanvas = referenceCanvas;
            panel._catalog = catalog;
            panel._inventory = inventory;
            panel._texts = texts ?? new Texts();
            panel._font = font;
            panel._resolveText = resolveText;
            panel._onClaimed = onClaimed;

            try
            {
                await panel.RunAsync(token);
            }
            finally
            {
                if (go != null) Destroy(go);
            }
        }

        async UniTask RunAsync(CancellationToken token)
        {
            _closed = new UniTaskCompletionSource();

            BuildUi();
            RebuildRows();

            try
            {
                // ⚠️ フォーカスは 1 フレーム置いてから当てること。この画面は決定入力で
                //    開かれることがあり、UniTask の再開は EventSystem.Update より前に走る。
                //    同じフレームで「受け取る」を選ぶと、開くのに使った入力がそのまま
                //    Submit として配られ、押していないのに 1 件受け取ってしまう。
                await UniTask.NextFrame(cancellationToken: token);
                _focusArmed = true;
                ApplyInitialSelection();

                using (token.Register(Close))
                {
                    await _closed.Task;
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        void BuildUi()
        {
            int fallbackLayer = LayerMask.NameToLayer("UI");
            if (fallbackLayer < 0) fallbackLayer = 0;

            _uiLayer = RetroUiFactory.CreateScreenCanvas(
                gameObject, CANVAS_SORTING_ORDER, _referenceCanvas, fallbackLayer);

            Image dim = RetroUiFactory.CreateImage(transform, "Dim", RetroUiFactory.ScreenDim, blockRaycast: true);
            RetroUiFactory.Stretch(dim.rectTransform);

            Image panel = RetroUiFactory.CreateImage(transform, "Panel", RetroUiFactory.PanelBg, blockRaycast: true);
            RectTransform panelRect = panel.rectTransform;
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.anchoredPosition = Vector2.zero;
            panelRect.sizeDelta = new Vector2(PANEL_WIDTH, PANEL_HEIGHT);
            RetroUiFactory.AddFrame(panelRect);

            TMP_Text title = RetroUiFactory.CreateText(
                panel.transform, "Title", _texts.Title, 34f, TextAlignmentOptions.Center, _font);
            RectTransform titleRect = title.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.offsetMin = new Vector2(30f, 0f);
            titleRect.offsetMax = new Vector2(-30f, -22f);
            titleRect.sizeDelta = new Vector2(titleRect.sizeDelta.x, 52f);

            var listGo = new GameObject("Rows", typeof(RectTransform));
            listGo.transform.SetParent(panel.transform, false);
            _rowContainer = (RectTransform)listGo.transform;
            _rowContainer.anchorMin = new Vector2(0f, 0f);
            _rowContainer.anchorMax = new Vector2(1f, 1f);
            _rowContainer.offsetMin = new Vector2(30f, 100f);
            _rowContainer.offsetMax = new Vector2(-30f, -86f);

            var layout = listGo.AddComponent<VerticalLayoutGroup>();
            layout.spacing = ROW_SPACING;
            layout.childControlHeight = false;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            layout.childAlignment = TextAnchor.UpperCenter;

            _statusText = RetroUiFactory.CreateText(
                panel.transform, "Status", string.Empty, 24f, TextAlignmentOptions.Center, _font);
            RectTransform statusRect = _statusText.rectTransform;
            statusRect.anchorMin = new Vector2(0f, 0f);
            statusRect.anchorMax = new Vector2(1f, 0f);
            statusRect.pivot = new Vector2(0.5f, 0f);
            statusRect.offsetMin = new Vector2(30f, 78f);
            statusRect.offsetMax = new Vector2(-30f, 0f);
            statusRect.sizeDelta = new Vector2(statusRect.sizeDelta.x, 32f);

            _closeButton = RetroUiFactory.CreateButton(
                panel.transform, "Close", _texts.Close, 26f, _font, Close);
            RectTransform closeRect = (RectTransform)_closeButton.transform;
            closeRect.anchorMin = new Vector2(0.5f, 0f);
            closeRect.anchorMax = new Vector2(0.5f, 0f);
            closeRect.pivot = new Vector2(0.5f, 0f);
            closeRect.anchoredPosition = new Vector2(0f, 20f);
            closeRect.sizeDelta = new Vector2(260f, 52f);

            RetroUiFactory.ApplyLayerRecursively(transform, _uiLayer);
        }

#if UNITY_EDITOR
        public static GiftPanelCtrl CreateEditorPreview(Canvas reference, TMP_FontAsset font)
        {
            var go = new GameObject("OasGiftPreview");
            go.hideFlags = HideFlags.HideAndDontSave;
            var panel = go.AddComponent<GiftPanelCtrl>();
            panel._referenceCanvas = reference;
            panel._font = font;
            panel._texts = new Texts();
            panel.BuildUi();
            panel._statusText.text = "受け取れる配布物はありません";
            if (go.TryGetComponent(out GraphicRaycaster raycaster)) raycaster.enabled = false;
            foreach (Button button in go.GetComponentsInChildren<Button>(true)) button.onClick.RemoveAllListeners();
            return panel;
        }
#endif

        /// <summary>未受け取りの配布を並べ直す。</summary>
        void RebuildRows()
        {
            if (_rowContainer == null) return;

            // ⚠️ Destroy はフレーム末尾まで効かない。親から外してから消さないと、
            //    消えるはずの行が VerticalLayoutGroup の計算に1フレーム残って高さがずれる。
            for (int i = _rowContainer.childCount - 1; i >= 0; i--)
            {
                Transform child = _rowContainer.GetChild(i);
                child.SetParent(null, false);
                Destroy(child.gameObject);
            }

            List<GiftCatalogSO.GiftEntry> entries = GiftService.CollectUnclaimed(_catalog);

            if (entries.Count == 0)
            {
                SetStatus(_texts.Empty);
                _initialSelection = _closeButton != null ? _closeButton.gameObject : null;
                ApplyInitialSelection();
                return;
            }

            Button firstClaim = null;
            for (int i = 0; i < entries.Count; i++)
            {
                Button claim = CreateRow(entries[i]);
                if (firstClaim == null) firstClaim = claim;
            }

            // ⚠️ 行を作り直したあとにレイヤーを揃えること。揃え忘れると、あとから足した行だけ
            //    UI カメラのカリングマスクから外れて描画されない。
            RetroUiFactory.ApplyLayerRecursively(transform, _uiLayer);

            _initialSelection = firstClaim != null ? firstClaim.gameObject
                : (_closeButton != null ? _closeButton.gameObject : null);
            ApplyInitialSelection();
        }

        /// <summary>作り直した一覧の先頭へフォーカスを戻す。開いた直後の1フレームは当てない。</summary>
        GameObject _initialSelection;

        void ApplyInitialSelection()
        {
            if (!_focusArmed) return;
            if (EventSystem.current == null || _initialSelection == null) return;
            EventSystem.current.SetSelectedGameObject(_initialSelection);
        }

        Button CreateRow(GiftCatalogSO.GiftEntry entry)
        {
            Image row = RetroUiFactory.CreateImage(_rowContainer, $"Gift_{entry.GiftId}", RetroUiFactory.PanelBg);
            RectTransform rowRect = row.rectTransform;
            rowRect.sizeDelta = new Vector2(0f, ROW_HEIGHT);
            RetroUiFactory.AddFrame(rowRect);

            var element = row.gameObject.AddComponent<LayoutElement>();
            element.minHeight = ROW_HEIGHT;
            element.preferredHeight = ROW_HEIGHT;

            // アイコン
            if (entry.Item != null && entry.Item.BuildObjIcon != null)
            {
                Image icon = RetroUiFactory.CreateImage(row.transform, "Icon", Color.white);
                icon.sprite = entry.Item.BuildObjIcon;
                icon.preserveAspect = true;
                RectTransform iconRect = icon.rectTransform;
                iconRect.anchorMin = new Vector2(0f, 0.5f);
                iconRect.anchorMax = new Vector2(0f, 0.5f);
                iconRect.pivot = new Vector2(0f, 0.5f);
                iconRect.anchoredPosition = new Vector2(14f, 0f);
                iconRect.sizeDelta = new Vector2(88f, 88f);
            }

            string title = ResolveEntryTitle(entry);
            if (entry.Count > 1) title += "  " + FormatCount(entry.Count);

            TMP_Text titleText = RetroUiFactory.CreateText(
                row.transform, "Name", title, 26f, TextAlignmentOptions.TopLeft, _font);
            RectTransform titleRect = titleText.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0f, 1f);
            titleRect.offsetMin = new Vector2(116f, 0f);
            titleRect.offsetMax = new Vector2(-210f, -12f);
            titleRect.sizeDelta = new Vector2(titleRect.sizeDelta.x, 34f);

            TMP_Text descText = RetroUiFactory.CreateText(
                row.transform, "Description", ResolveEntryDescription(entry), 20f,
                TextAlignmentOptions.TopLeft, _font);
            RectTransform descRect = descText.rectTransform;
            descRect.anchorMin = new Vector2(0f, 1f);
            descRect.anchorMax = new Vector2(1f, 1f);
            descRect.pivot = new Vector2(0f, 1f);
            descRect.offsetMin = new Vector2(116f, 0f);
            descRect.offsetMax = new Vector2(-210f, -50f);
            descRect.sizeDelta = new Vector2(descRect.sizeDelta.x, 56f);
            float availableWidth = PANEL_WIDTH - 60f - 116f - 210f - descText.margin.x - descText.margin.z;
            descText.text = NpcDialogueLineBreaker.BalanceTwoLines(
                descText.text,
                availableWidth,
                value => descText.GetPreferredValues(value, Mathf.Infinity, Mathf.Infinity).x);

            int giftId = entry.GiftId;
            Button claim = RetroUiFactory.CreateButton(
                row.transform, "Claim", _texts.Claim, 22f, _font, () => OnClaimClicked(giftId));
            RectTransform claimRect = (RectTransform)claim.transform;
            claimRect.anchorMin = new Vector2(1f, 0.5f);
            claimRect.anchorMax = new Vector2(1f, 0.5f);
            claimRect.pivot = new Vector2(1f, 0.5f);
            claimRect.anchoredPosition = new Vector2(-14f, 0f);
            claimRect.sizeDelta = new Vector2(176f, 56f);

            return claim;
        }

        /// <summary>
        /// 受け取りボタン。
        ///
        /// ⚠️ 押された行の実体ではなく GiftId でカタログを引き直すこと。
        ///    一覧は受け取りのたびに作り直すため、行の参照はすぐ破棄済みになる。
        /// </summary>
        void OnClaimClicked(int giftId)
        {
            GiftCatalogSO.GiftEntry entry = _catalog != null ? _catalog.FindById(giftId) : null;
            if (entry == null)
            {
                RebuildRows();
                return;
            }

            GiftService.ClaimResult result = GiftService.TryClaim(entry, _inventory);
            switch (result)
            {
                case GiftService.ClaimResult.Success:
                    SetStatus(_texts.Claimed);
                    AudioManager.Instance?.PlaySE(SeType.ButtonClick);
                    _onClaimed?.Invoke();
                    RebuildRows();
                    break;

                case GiftService.ClaimResult.InventoryFull:
                    SetStatus(_texts.InventoryFull);
                    AudioManager.Instance?.PlaySE(SeType.GetFailure);
                    break;

                case GiftService.ClaimResult.AlreadyClaimed:
                    RebuildRows();
                    break;

                default:
                    AudioManager.Instance?.PlaySE(SeType.GetFailure);
                    Debug.LogWarning($"[GiftPanelCtrl] 配布を受け取れませんでした。GiftId={giftId} result={result}");
                    break;
            }
        }

        string ResolveEntryTitle(GiftCatalogSO.GiftEntry entry)
        {
            string fallback = entry.Item != null ? entry.Item.name : string.Empty;

            if (entry.TitleText != null && _resolveText != null)
                return _resolveText(entry.TitleText, fallback);

            if (entry.Item != null && entry.Item.BuildObjNameText != null && _resolveText != null)
                return _resolveText(entry.Item.BuildObjNameText, fallback);

            return fallback;
        }

        string ResolveEntryDescription(GiftCatalogSO.GiftEntry entry)
        {
            if (entry.DescriptionText != null && _resolveText != null)
                return _resolveText(entry.DescriptionText, string.Empty);

            if (entry.Item != null && entry.Item.BuildObjDescriptionText != null && _resolveText != null)
                return _resolveText(entry.Item.BuildObjDescriptionText, string.Empty);

            return string.Empty;
        }

        /// <summary>
        /// 個数の表示。
        /// ⚠️ 書式は翻訳された文字列なので {0} を落とされている場合がある。
        ///    そのまま string.Format に渡すと FormatException で一覧が組み立たない。
        /// </summary>
        string FormatCount(int count)
        {
            try
            {
                return string.Format(_texts.CountFormat, count);
            }
            catch (FormatException)
            {
                Debug.LogWarning($"[GiftPanelCtrl] 個数の書式に {{0}} がありません: \"{_texts.CountFormat}\"");
                return "x" + count;
            }
        }

        void SetStatus(string message)
        {
            if (_statusText != null) _statusText.text = message;
        }

        void Close()
        {
            if (_isClosed) return;
            _isClosed = true;
            _closed.TrySetResult();
        }
    }
}
