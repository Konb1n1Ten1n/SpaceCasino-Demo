using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class MultiplayerMemberRowTests
{
    GameObject m_CanvasObject;

    [TearDown]
    public void TearDown()
    {
        if (m_CanvasObject != null) Object.DestroyImmediate(m_CanvasObject);
    }

    [Test]
    public void SetData_FirstActivationMeasuresWrappedNameWithoutTruncation()
    {
        m_CanvasObject = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
        var root = new GameObject("MemberRow", typeof(RectTransform), typeof(LayoutElement));
        root.transform.SetParent(m_CanvasObject.transform, false);
        var rootRect = root.transform as RectTransform;
        rootRect.sizeDelta = new Vector2(560f, 72f);
        root.SetActive(false);

        var nameObject = new GameObject("Name", typeof(RectTransform));
        nameObject.transform.SetParent(root.transform, false);
        var name = nameObject.AddComponent<TextMeshProUGUI>();
        name.font = TMP_Settings.defaultFontAsset;
        name.fontSize = 21f;
        name.textWrappingMode = TextWrappingModes.Normal;
        name.overflowMode = TextOverflowModes.Overflow;
        name.rectTransform.sizeDelta = new Vector2(300f, 58f);

        var row = new UIcanvasCtrl.MultiplayerMemberRow
        {
            Root = root,
            NameText = name,
        };

        const string longName =
            "Long Participant Name 0123456789 Long Participant Name 0123456789 " +
            "Long Participant Name 0123456789 Long Participant Name 0123456789";
        row.SetData(123UL, longName, string.Empty, string.Empty, Color.cyan, name.font);
        name.ForceMeshUpdate();

        Assert.That(root.TryGetComponent(out LayoutElement layout), Is.True);
        Assert.That(root.activeSelf, Is.True);
        Assert.That(layout.preferredHeight, Is.GreaterThan(72f));
        Assert.That(name.preferredHeight, Is.LessThanOrEqualTo(name.rectTransform.rect.height + 0.1f));
        Assert.That(name.isTextTruncated, Is.False);
    }
}
