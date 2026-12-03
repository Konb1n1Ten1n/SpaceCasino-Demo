using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class CompactNpcDialogueLayout : MonoBehaviour, UnityEngine.EventSystems.IPointerClickHandler
{
    public const float FrameHeight = 320f;
    public const float BodyFontSize = 36f;
    public const float MinimumBodyFontSize = 24f;
    public const float ChoiceHeight = 52f;
    public const float ChoiceSpacing = 8f;
    public RectTransform Frame;
    public TMP_Text Speaker;
    public TMP_Text Body;
    public TMP_Text Footer;
    public RectTransform ChoiceRoot;
    public Button[] Choices;
    public Button Next;
    public ScrollRect BodyScroll;
    public float LeftInset = 102.7f;
    public float RightInset = 102.7f;
    public float SpeakerInset = 62.13f;
    public UnityEngine.Events.UnityEvent BodyClicked = new();
    bool m_Applying;

    public static CompactNpcDialogueLayout Configure(RectTransform frame, TMP_Text speaker, TMP_Text body,
        RectTransform choiceRoot, Button[] choices, Button next = null, TMP_Text footer = null)
    {
        if (frame == null || body == null) return null;
        if (!frame.TryGetComponent<CompactNpcDialogueLayout>(out var layout))
            layout = frame.gameObject.AddComponent<CompactNpcDialogueLayout>();
        layout.Frame = frame;
        layout.Speaker = speaker;
        layout.Body = body;
        layout.Footer = footer;
        layout.ChoiceRoot = choiceRoot;
        layout.Choices = choices;
        layout.Next = next;
        if (frame.TryGetComponent<Graphic>(out var frameGraphic)) frameGraphic.raycastTarget = true;
        if (speaker != null && speaker.transform.parent != frame) speaker.rectTransform.SetParent(frame, false);
        if (choiceRoot != null && choiceRoot.parent != frame) choiceRoot.SetParent(frame, false);
        if (footer != null && footer.transform.parent != frame) footer.rectTransform.SetParent(frame, false);
        if (next != null && next.transform.parent != frame) next.transform.SetParent(frame, false);
        layout.EnsureScroll();
        layout.Refresh();
        return layout;
    }

    void OnEnable() => Refresh();
    void OnRectTransformDimensionsChange() => Refresh(false);

    void EnsureScroll()
    {
        if (BodyScroll != null || Frame == null || Body == null) return;
        var viewport = new GameObject("DialogueBodyViewport", typeof(RectTransform), typeof(Image), typeof(Mask), typeof(ScrollRect));
        var rect = (RectTransform)viewport.transform;
        rect.SetParent(Frame, false);
        viewport.TryGetComponent<Image>(out var image);
        image.color = Color.white;
        viewport.TryGetComponent<Mask>(out var mask);
        mask.showMaskGraphic = false;
        viewport.TryGetComponent<ScrollRect>(out var scroll);
        Body.rectTransform.SetParent(rect, false);
        Body.raycastTarget = false;
        scroll.viewport = rect;
        scroll.content = Body.rectTransform;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 42f;
        scroll.inertia = false;
        BodyScroll = scroll;
    }

    public static float ChoicesHeight(int count) => count <= 0 ? 0 : count * ChoiceHeight + (count - 1) * ChoiceSpacing;

    public void Refresh(bool resetScroll = true)
    {
        if (m_Applying || Frame == null || Body == null || BodyScroll == null) return;
        m_Applying = true;
        try
        {
            Frame.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, FrameHeight);
            float width = Frame.rect.width;
            if (width <= 1f) return;
            int count = 0;
            if (Choices != null)
                foreach (var button in Choices)
                    if (button != null && button.gameObject.activeSelf) count++;
            float choiceWidth = count > 0 ? Mathf.Min(560f, width * .36f) : 0f;
            float textWidth = width - LeftInset - RightInset - (count > 0 ? choiceWidth + 24f : 0f);
            if (ChoiceRoot != null)
            {
                if (ChoiceRoot.TryGetComponent<LayoutGroup>(out var group)) group.enabled = false;
                if (ChoiceRoot.TryGetComponent<ContentSizeFitter>(out var fitter)) fitter.enabled = false;
                TopLeft(ChoiceRoot, width - RightInset - choiceWidth, 14f, choiceWidth, ChoicesHeight(count));
            }
            int row = 0;
            if (Choices != null)
                foreach (var button in Choices)
                {
                    if (button == null || !button.gameObject.activeSelf) continue;
                    var rect = (RectTransform)button.transform;
                    if (ChoiceRoot != null && rect.parent != ChoiceRoot) rect.SetParent(ChoiceRoot, false);
                    TopLeft(rect, 0f, row++ * (ChoiceHeight + ChoiceSpacing), choiceWidth, ChoiceHeight);
                    if (button.TryGetComponent<LayoutElement>(out var element)) element.ignoreLayout = true;
                    foreach (var label in button.GetComponentsInChildren<TMP_Text>(true))
                    {
                        var labelRect = label.rectTransform;
                        labelRect.anchorMin = Vector2.zero;
                        labelRect.anchorMax = Vector2.one;
                        labelRect.pivot = new Vector2(.5f, .5f);
                        labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
                        labelRect.localScale = Vector3.one;
                        label.enableAutoSizing = true;
                        label.fontSize = label.fontSizeMax = 32f;
                        label.fontSizeMin = 18f;
                        label.textWrappingMode = TextWrappingModes.Normal;
                        label.overflowMode = TextOverflowModes.Overflow;
                        label.margin = new Vector4(12f, 2f, 12f, 2f);
                    }
                }
            if (Speaker != null)
            {
                TopLeft(Speaker.rectTransform, SpeakerInset, 16f, textWidth + LeftInset - SpeakerInset, 44f);
                Speaker.enableAutoSizing = true;
                Speaker.fontSize = Speaker.fontSizeMax = 32f;
                Speaker.fontSizeMin = 24f;
                Speaker.textWrappingMode = TextWrappingModes.NoWrap;
                Speaker.overflowMode = TextOverflowModes.Overflow;
            }
            bool footerVisible = Footer != null && Footer.gameObject.activeSelf && !string.IsNullOrEmpty(Footer.text);
            float bottom = footerVisible || Next != null && Next.gameObject.activeSelf ? 70f : 24f;
            var viewport = BodyScroll.viewport;
            TopLeft(viewport, LeftInset, 68f, textWidth, FrameHeight - 68f - bottom);
            if (Footer != null)
            {
                TopLeft(Footer.rectTransform, LeftInset, FrameHeight - 64f, textWidth, 48f);
                Footer.enableAutoSizing = true;
                Footer.fontSize = Footer.fontSizeMax = 24f;
                Footer.fontSizeMin = 18f;
                Footer.textWrappingMode = TextWrappingModes.Normal;
                Footer.overflowMode = TextOverflowModes.Overflow;
            }
            if (Next != null)
                TopLeft((RectTransform)Next.transform, width - 224f, FrameHeight - 64f, 200f, ChoiceHeight);
            Body.enableAutoSizing = false;
            Body.textWrappingMode = TextWrappingModes.Normal;
            Body.overflowMode = TextOverflowModes.Overflow;
            Body.margin = Vector4.zero;
            Body.alignment = TextAlignmentOptions.TopLeft;
            float requiredHeight = 0f;
            for (float size = BodyFontSize; size >= MinimumBodyFontSize; size--)
            {
                Body.fontSize = size;
                requiredHeight = Body.GetPreferredValues(Body.text, textWidth, Mathf.Infinity).y;
                if (requiredHeight <= viewport.rect.height) break;
            }
            TopLeft(Body.rectTransform, 0f, 0f, textWidth, Mathf.Max(viewport.rect.height, requiredHeight));
            Body.ForceMeshUpdate(true);
            if (resetScroll)
            {
                BodyScroll.StopMovement();
                BodyScroll.verticalNormalizedPosition = 1f;
            }
        }
        finally { m_Applying = false; }
    }

    public void OnPointerClick(UnityEngine.EventSystems.PointerEventData eventData)
    {
        if (eventData.button == UnityEngine.EventSystems.PointerEventData.InputButton.Left)
            BodyClicked.Invoke();
    }

    public bool ContainsPointer(Vector2 screenPosition)
    {
        if (Frame == null || !Frame.gameObject.activeInHierarchy) return false;
        var canvas = Frame.GetComponentInParent<Canvas>();
        var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        return RectTransformUtility.RectangleContainsScreenPoint(Frame, screenPosition, camera);
    }

    static void TopLeft(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
        rect.localScale = Vector3.one;
    }
}
