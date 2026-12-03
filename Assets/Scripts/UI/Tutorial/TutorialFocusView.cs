using DG.Tweening;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>操作を遮らず、次の対象を枠・方向・名前で示す。</summary>
    public sealed class TutorialFocusView : MonoBehaviour
    {
        RectTransform _root, _frame, _arrow, _labelBox;
        CanvasGroup _pulse;
        TMP_Text _label;
        UIcanvasCtrl _ui;
        RectTransform _uiTarget;
        Transform _worldTarget;
        string _caption;
        Tween _tween;
        readonly Vector3[] _corners = new Vector3[4];
        readonly Dictionary<RectTransform, Canvas> _canvases = new();
        RectMask2D[] _rectMasks = System.Array.Empty<RectMask2D>();
        Mask[] _masks = System.Array.Empty<Mask>();
        CanvasGroup[] _groups = System.Array.Empty<CanvasGroup>();
        int _renderedFrame = -1;

        public void Initialize(UIcanvasCtrl ui, TMP_Text template, Color color)
        {
            _ui = ui;
            _root = (RectTransform)transform;
            _root.anchorMin = Vector2.zero;
            _root.anchorMax = Vector2.one;
            _root.offsetMin = _root.offsetMax = Vector2.zero;
            var pulse = new GameObject("Focus", typeof(RectTransform), typeof(CanvasGroup));
            pulse.transform.SetParent(transform, false);
            pulse.TryGetComponent(out _pulse);
            _pulse.blocksRaycasts = false;
            _pulse.interactable = false;
            _frame = MakeRect("TargetFrame", pulse.transform);
            for (int i = 0; i < 4; i++)
            {
                var edge = MakeBar("Edge", _frame, color);
                bool horizontal = i < 2;
                edge.anchorMin = horizontal ? new Vector2(0, i) : new Vector2(i - 2, 0);
                edge.anchorMax = horizontal ? new Vector2(1, i) : new Vector2(i - 2, 1);
                edge.sizeDelta = horizontal ? new Vector2(0, 3) : new Vector2(3, 0);
            }
            _arrow = MakeRect("DirectionArrow", pulse.transform);
            var shaft = MakeBar("Shaft", _arrow, color);
            shaft.sizeDelta = new Vector2(34, 5);
            for (int i = 0; i < 2; i++)
            {
                var wing = MakeBar("Arrowhead", _arrow, color);
                wing.sizeDelta = new Vector2(20, 5);
                wing.pivot = new Vector2(1, .5f);
                wing.anchoredPosition = new Vector2(20, 0);
                wing.localRotation = Quaternion.Euler(0, 0, i == 0 ? 45 : -45);
            }
            _labelBox = MakeBar("DestinationLabel", transform, new Color(.025f, .045f, .06f, .98f));
            _label = Instantiate(template, _labelBox);
            _label.name = "NextAction";
            _label.gameObject.SetActive(true);
            _label.rectTransform.anchorMin = Vector2.zero;
            _label.rectTransform.anchorMax = Vector2.one;
            _label.rectTransform.offsetMin = new Vector2(16, 10);
            _label.rectTransform.offsetMax = new Vector2(-16, -10);
            _label.fontSize = 24;
            _label.enableAutoSizing = false;
            _label.textWrappingMode = TextWrappingModes.Normal;
            _label.alignment = TextAlignmentOptions.Center;
            _label.color = color;
            _label.raycastTarget = false;
            StartPulse();
            Hide();
        }

        static RectTransform MakeRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        static RectTransform MakeBar(string name, Transform parent, Color color)
        {
            var rect = MakeRect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return rect;
        }

        public void ShowUi(RectTransform target, string caption)
        {
            if (_uiTarget != target)
            {
                _rectMasks = target.GetComponentsInParent<RectMask2D>();
                _masks = target.GetComponentsInParent<Mask>();
                _groups = target.GetComponentsInParent<CanvasGroup>();
                _canvases.Clear();
            }
            _uiTarget = target;
            _worldTarget = null;
            _caption = caption;
            _ui.ApplyLocalizedFont(_label);
            gameObject.SetActive(true);
        }

        public void ShowWorld(Transform target, string caption)
        {
            _worldTarget = target;
            _uiTarget = null;
            _caption = caption;
            _ui.ApplyLocalizedFont(_label);
            gameObject.SetActive(true);
        }

        public void Hide() => gameObject.SetActive(false);

        void OnEnable() { Canvas.willRenderCanvases += Render; StartPulse(); }
        void OnDisable() { Canvas.willRenderCanvases -= Render; _tween?.Kill(); }
        void StartPulse()
        {
            if (_pulse == null || !Application.isPlaying) return;
            _tween?.Kill();
            _pulse.alpha = 1;
            _tween = _pulse.DOFade(.5f, .9f).SetLoops(-1, LoopType.Yoyo)
                .SetEase(Ease.InOutSine).SetUpdate(true).SetLink(gameObject);
        }

        void Render()
        {
            if (_label == null || _renderedFrame == Time.frameCount) return;
            _renderedFrame = Time.frameCount;
            // 案内の一時中断と画面遷移は、観測間隔を待たずに反映する。
            if (!TutorialFlow.Guiding || _ui.TutorialOverlayBlocked || _ui.IsCasinoPlaying
                || (_worldTarget != null && (_ui.IsGameMenuVisible || _ui.IsGameplayMenuUiActive)))
            { Hide(); return; }
            if (_uiTarget != null && _uiTarget.gameObject.activeInHierarchy) RenderUi();
            else if (_worldTarget != null && _worldTarget.gameObject.activeInHierarchy && Camera.main != null) RenderWorld();
            else Hide();
        }

        Rect LocalRect(RectTransform target)
        {
            if (!_canvases.TryGetValue(target, out var canvas))
            {
                canvas = target.GetComponentInParent<Canvas>();
                _canvases[target] = canvas;
            }
            var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera ?? Camera.main;
            target.GetWorldCorners(_corners);
            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            foreach (var corner in _corners)
            {
                var point = RectTransformUtility.WorldToScreenPoint(camera, corner);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, point, null, out var local);
                min = Vector2.Min(min, local);
                max = Vector2.Max(max, local);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        void RenderUi()
        {
            // 確認窓を開いた直後、背後で操作不能になったボタンを指し続けない。
            foreach (var group in _groups)
            {
                if (group == null || !group.isActiveAndEnabled) continue;
                if (group.alpha < .05f || !group.interactable) { Hide(); return; }
                if (group.ignoreParentGroups) break;
            }
            Rect target = LocalRect(_uiTarget), visible = _root.rect;
            foreach (var mask in _rectMasks)
                if (mask != null && mask.isActiveAndEnabled) visible = Intersect(visible, LocalRect((RectTransform)mask.transform));
            foreach (var mask in _masks)
                if (mask != null && mask.isActiveAndEnabled) visible = Intersect(visible, LocalRect((RectTransform)mask.transform));
            Rect clipped = Intersect(target, visible);
            bool inView = clipped.width > 8 && clipped.height > 8;
            _frame.gameObject.SetActive(inView);
            _frame.localRotation = Quaternion.identity;
            _frame.anchoredPosition = clipped.center;
            _frame.sizeDelta = clipped.size + Vector2.one * 12;
            if (inView)
            {
                // ショップの購入ボタンの左にある合計金額を、矢印で覆わない。
                bool fromLeft = clipped.xMax > _root.rect.xMax - 60;
                _arrow.anchoredPosition = new Vector2(fromLeft ? clipped.xMin - 40 : clipped.xMax + 40, clipped.center.y);
                _arrow.localRotation = Quaternion.Euler(0, 0, fromLeft ? 0 : 180);
                SetLabel(_caption, clipped.center, clipped.yMax, clipped.yMin);
            }
            else
            {
                // スクロール外の行を、画面上の別の商品に重ねて指さない。
                bool above = target.center.y > visible.center.y;
                Vector2 edge = new Vector2(visible.center.x, above ? visible.yMax - 26 : visible.yMin + 26);
                _arrow.anchoredPosition = edge;
                _arrow.localRotation = Quaternion.Euler(0, 0, above ? 90 : -90);
                SetLabel(TutorialText.ScrollToTarget(_ui.CurrentLanguage) + "\n" + _caption, edge, edge.y + 22, edge.y - 22);
            }
        }

        void RenderWorld()
        {
            Vector3 position = _worldTarget.position + _worldTarget.up * 2;
            bool aroundPlanet = _ui.TryGetTutorialSurfaceDirection(position, out var surfaceDirection);
            if (aroundPlanet) position = surfaceDirection;
            Vector3 screen = Camera.main.WorldToScreenPoint(position);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, screen, null, out var local);
            Vector2 direction = screen.z > 0 ? local : -local;
            if (direction.sqrMagnitude < 1) direction = Vector2.right;
            var safe = _root.rect;
            safe.xMin += 70; safe.xMax -= 70; safe.yMin += 150; safe.yMax -= 120;
            bool inView = !aroundPlanet && screen.z > 0 && safe.Contains(local);
            if (!inView)
            {
                // 画面端で方向を保つ。x/yの個別Clampでは斜め方向が変わってしまう。
                float scale = Mathf.Min((direction.x > 0 ? safe.xMax : -safe.xMin) / Mathf.Max(.001f, Mathf.Abs(direction.x)),
                    (direction.y > 0 ? safe.yMax : -safe.yMin) / Mathf.Max(.001f, Mathf.Abs(direction.y)));
                local = direction * scale;
            }
            _frame.gameObject.SetActive(inView);
            _frame.anchoredPosition = local;
            _frame.sizeDelta = new Vector2(42, 42);
            _frame.localRotation = Quaternion.Euler(0, 0, 45);
            _arrow.anchoredPosition = inView ? local + Vector2.up * 54 : local;
            _arrow.localRotation = Quaternion.Euler(0, 0, inView ? -90 : Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
            float distance = Vector3.Distance(_ui.TutorialPlayerPosition, _worldTarget.position);
            string heading = _ui.GetTutorialTravelDirection(_worldTarget.position);
            string caption = _caption + $"  ·  {Mathf.CeilToInt(distance)} m";
            if (!string.IsNullOrEmpty(heading)) caption += "\n" + heading;
            SetLabel(caption, local, local.y + 78, local.y - 36);
            // 方向矢印は対象を追い、読む部分は説明欄・ミニマップと重ならない中央に置く。
            float halfHeight = _labelBox.sizeDelta.y * .5f;
            _labelBox.anchoredPosition = new Vector2(0, Mathf.Clamp(_root.rect.yMin + 320,
                _root.rect.yMin + halfHeight + 24, _root.rect.yMax - halfHeight - 24));
        }

        void SetLabel(string caption, Vector2 center, float top, float bottom)
        {
            float width = Mathf.Min(390, _root.rect.width - 48);
            if (_label.text != caption || !Mathf.Approximately(_labelBox.sizeDelta.x, width))
            {
                _label.text = caption;
                _labelBox.sizeDelta = new Vector2(width, _label.GetPreferredValues(caption, width - 32, 600).y + 24);
            }
            float height = _labelBox.sizeDelta.y;
            float y = top + 12 + height * .5f;
            if (y + height * .5f > _root.rect.yMax - 24) y = bottom - 12 - height * .5f;
            _labelBox.anchoredPosition = new Vector2(
                Mathf.Clamp(center.x, _root.rect.xMin + width * .5f + 24, _root.rect.xMax - width * .5f - 24),
                Mathf.Clamp(y, _root.rect.yMin + height * .5f + 24, _root.rect.yMax - height * .5f - 24));
        }

        static Rect Intersect(Rect a, Rect b) => Rect.MinMaxRect(Mathf.Max(a.xMin, b.xMin),
            Mathf.Max(a.yMin, b.yMin), Mathf.Min(a.xMax, b.xMax), Mathf.Min(a.yMax, b.yMax));
    }
}
