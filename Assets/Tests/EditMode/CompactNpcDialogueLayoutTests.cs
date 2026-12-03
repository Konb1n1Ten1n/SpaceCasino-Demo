using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class CompactNpcDialogueLayoutTests
{
    GameObject m_Canvas;
    TMP_FontAsset m_Font;

    [SetUp]
    public void SetUp()
    {
        m_Canvas = new GameObject("LayoutTest", typeof(RectTransform), typeof(Canvas));
        m_Canvas.TryGetComponent<Canvas>(out var canvas);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        m_Font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(m_Canvas);

    TMP_Text Text(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        go.TryGetComponent<TextMeshProUGUI>(out var text);
        text.font = m_Font;
        return text;
    }

    CompactNpcDialogueLayout Create(int choiceCount, string body)
    {
        var frame = new GameObject("Frame", typeof(RectTransform));
        frame.transform.SetParent(m_Canvas.transform, false);
        var rect = (RectTransform)frame.transform;
        rect.sizeDelta = new Vector2(1920f, 320f);
        var name = Text(rect, "Name");
        name.text = "Speaker";
        var line = Text(rect, "Body");
        line.text = body;
        var choices = new GameObject("Choices", typeof(RectTransform));
        choices.transform.SetParent(rect, false);
        var buttons = Enumerable.Range(0, 5).Select(i =>
        {
            var go = new GameObject("Choice" + i, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(choices.transform, false);
            go.TryGetComponent<Button>(out var button);
            Text(go.transform, "Label").text = "Choice";
            go.SetActive(i < choiceCount);
            return button;
        }).ToArray();
        return CompactNpcDialogueLayout.Configure(rect, name, line, (RectTransform)choices.transform, buttons);
    }

    [Test]
    public void ChoiceLabelUsesTheResizedButtonWidthForLocalizedText()
    {
        var layout = Create(2, "Body");
        var button = layout.Choices[1];
        var label = button.GetComponentInChildren<TMP_Text>();
        label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(.5f, .5f);
        label.rectTransform.sizeDelta = new Vector2(317.9f, 50.8f);
        label.text = "Let me think about it for a moment";
        layout.Refresh();
        var buttonRect = (RectTransform)button.transform;
        Assert.That(label.rectTransform.rect.width, Is.EqualTo(buttonRect.rect.width).Within(.01f));
        Assert.That(label.rectTransform.rect.height, Is.EqualTo(buttonRect.rect.height).Within(.01f));
    }

    [Test]
    public void FrameOwnsSpeakerAndPaddingClickRouting()
    {
        var layout = Create(0, "Body");
        var image = layout.Frame.gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        layout.Speaker.raycastTarget = false;
        CompactNpcDialogueLayout.Configure(layout.Frame, layout.Speaker, layout.Body, layout.ChoiceRoot, layout.Choices);
        Canvas.ForceUpdateCanvases();
        Assert.That(image.raycastTarget, Is.True);
        int clicks = 0;
        layout.BodyClicked.AddListener(() => clicks++);
        var padding = layout.Frame.TransformPoint(new Vector3(layout.Frame.rect.xMin + 20f, layout.Frame.rect.yMin + 20f));
        var speaker = layout.Speaker.rectTransform.TransformPoint(layout.Speaker.rectTransform.rect.center);
        foreach (var point in new[] { padding, speaker })
        {
            var position = RectTransformUtility.WorldToScreenPoint(null, point);
            Assert.That(RectTransformUtility.RectangleContainsScreenPoint(layout.Frame, position), Is.True);
            Assert.That(image.Raycast(position, null), Is.True);
            var target = ExecuteEvents.GetEventHandler<IPointerClickHandler>(layout.Speaker.gameObject);
            Assert.That(target, Is.EqualTo(layout.Frame.gameObject));
            ExecuteEvents.Execute(target, new PointerEventData(EventSystem.current)
                { position = position, button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
        }
        Assert.That(clicks, Is.EqualTo(2));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    [TestCase(5)]
    public void BodyAndChoiceRegionsRemainSeparateAndInsideFrame(int count)
    {
        var layout = Create(count, "A short sentence.");
        Assert.That(layout.Frame.rect.height, Is.EqualTo(320f));
        Assert.That(layout.Body.fontSize, Is.EqualTo(36f));
        Assert.That(layout.BodyScroll.viewport.anchoredPosition.x, Is.EqualTo(102.7f).Within(.01f));
        Assert.That(layout.BodyScroll.viewport.rect.height, Is.GreaterThan(0f));
        var bodyRight = layout.BodyScroll.viewport.anchoredPosition.x + layout.BodyScroll.viewport.rect.width;
        if (count > 0)
        {
            Assert.That(bodyRight, Is.LessThanOrEqualTo(layout.ChoiceRoot.anchoredPosition.x - 24f + .01f));
            foreach (var button in layout.Choices.Where(x => x.gameObject.activeSelf))
                Assert.That(((RectTransform)button.transform).rect.height, Is.EqualTo(52f));
            Assert.That(layout.ChoiceRoot.rect.height, Is.LessThanOrEqualTo(306f));
        }
        else Assert.That(bodyRight, Is.EqualTo(1920f - 102.7f).Within(.01f));
    }

    [Test]
    public void LongBodyUsesMinimumFontAndScrollableUntruncatedContent()
    {
        var layout = Create(5, string.Join(" ", Enumerable.Repeat("Long dialogue text", 600)));
        Assert.That(layout.Body.fontSize, Is.EqualTo(24f));
        Assert.That(layout.BodyScroll.content.rect.height, Is.GreaterThan(layout.BodyScroll.viewport.rect.height));
        Assert.That(layout.Body.overflowMode, Is.EqualTo(TextOverflowModes.Overflow));
        Assert.That(layout.Body.text, Does.EndWith("Long dialogue text"));
        Assert.That(layout.BodyScroll.vertical, Is.True);
    }

    [Test]
    public void RefreshAfterHidingChoicesReturnsBodyWidthAndResetsScroll()
    {
        var layout = Create(5, string.Join(" ", Enumerable.Repeat("Long dialogue text", 600)));
        float narrow = layout.BodyScroll.viewport.rect.width;
        layout.BodyScroll.verticalNormalizedPosition = 0f;
        foreach (var button in layout.Choices) button.gameObject.SetActive(false);
        layout.Refresh();
        Assert.That(layout.BodyScroll.viewport.rect.width, Is.GreaterThan(narrow));
        Assert.That(layout.Body.fontSize, Is.EqualTo(24f));
        Assert.That(layout.BodyScroll.verticalNormalizedPosition, Is.EqualTo(1f));
    }

    [Test]
    public void OnlyPrimaryClickAdvancesDialogue()
    {
        var layout = Create(0, "Text");
        int clicks = 0;
        layout.BodyClicked.AddListener(() => clicks++);
        layout.OnPointerClick(new PointerEventData(null) { button = PointerEventData.InputButton.Right });
        Assert.That(clicks, Is.Zero);
        layout.OnPointerClick(new PointerEventData(null) { button = PointerEventData.InputButton.Left });
        Assert.That(clicks, Is.EqualTo(1));
    }

    [Test]
    public void QuestCaptionUpdatesTheMainLabelRatherThanTheFirstNumericBadge()
    {
        var go = new GameObject("Quest", typeof(RectTransform), typeof(Button));
        go.transform.SetParent(m_Canvas.transform, false);
        go.TryGetComponent<Button>(out var button);
        var index = Text(go.transform, "Index");
        index.text = "02";
        var label = Text(go.transform, "Label");
        label.text = "Labor room";
        var subLabel = Text(go.transform, "SubLabel");
        subLabel.text = "LABOR ROOM";
        PlanetQuestJournalView.SetQuestMenuCaption(button, "Tasks");
        Assert.That(PlanetQuestJournalView.FindButtonLabel(button), Is.SameAs(label));
        Assert.That(label.text, Is.EqualTo("Tasks"));
        Assert.That(index.text, Is.EqualTo("04"));
        Assert.That(subLabel.enabled, Is.False);
    }
}
