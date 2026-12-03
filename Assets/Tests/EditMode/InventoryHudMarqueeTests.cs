#if UNITY_EDITOR
using NUnit.Framework;
using SpaceCasino.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public sealed class InventoryHudMarqueeTests
{
    GameObject m_Root;
    RectTransform m_Viewport;
    TMP_Text m_Text;
    InventoryHudMarquee m_Marquee;

    [SetUp]
    public void SetUp()
    {
        m_Root = new GameObject("テストCanvas", typeof(RectTransform), typeof(Canvas));
        var viewport = new GameObject("表示枠", typeof(RectTransform), typeof(Image), typeof(Mask));
        viewport.transform.SetParent(m_Root.transform, false);
        m_Viewport = (RectTransform)viewport.transform;
        m_Viewport.sizeDelta = new Vector2(120f, 28f);
        var text = new GameObject("文字", typeof(RectTransform), typeof(TextMeshProUGUI));
        text.transform.SetParent(viewport.transform, false);
        text.TryGetComponent(out m_Text);
        m_Text.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Fonts/ShinRetroMaruGothic-Medium SDF.asset");
        Assert.That(m_Text.font, Is.Not.Null);
        m_Text.fontSize = 20f;
        m_Marquee = viewport.AddComponent<InventoryHudMarquee>();
        m_Marquee.EditorConfigure(m_Text, m_Viewport);
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(m_Root);

    static void ApplyLayout()
    {
        Canvas.ForceUpdateCanvases();
        Canvas.ForceUpdateCanvases();
    }

    [Test]
    public void 短い文字は中央で静止し省略しない()
    {
        m_Marquee.SetContent("あい");
        ApplyLayout();
        Assert.That(m_Marquee.IsOverflowing, Is.False);
        Assert.That(m_Text.horizontalAlignment, Is.EqualTo(HorizontalAlignmentOptions.Center));
        Assert.That(m_Text.rectTransform.rect.width, Is.EqualTo(m_Viewport.rect.width).Within(0.01f));
        Assert.That(m_Text.text, Is.EqualTo("あい"));
        Assert.That(m_Text.enableAutoSizing, Is.False);
    }

    [Test]
    public void 長い文字は全文幅を保持し表示枠を広げない()
    {
        m_Marquee.SetContent("あいうえおかきくけこさしすせそたちつてと");
        ApplyLayout();
        Assert.That(m_Marquee.IsOverflowing, Is.True);
        Assert.That(m_Text.rectTransform.rect.width, Is.GreaterThan(m_Viewport.rect.width));
        Assert.That(m_Viewport.rect.width, Is.EqualTo(120f));
        Assert.That(m_Text.horizontalAlignment, Is.EqualTo(HorizontalAlignmentOptions.Left));
        Assert.That(m_Text.overflowMode, Is.EqualTo(TextOverflowModes.Overflow));
        Assert.That(m_Text.textWrappingMode, Is.EqualTo(TextWrappingModes.NoWrap));
    }

    [Test]
    public void 幅変更と文字変更で先頭に戻り再判定する()
    {
        m_Marquee.SetContent("あいうえおかきくけこ");
        ApplyLayout();
        Assert.That(m_Marquee.IsOverflowing, Is.True);
        m_Text.rectTransform.anchoredPosition = new Vector2(-70f, 0f);
        m_Viewport.sizeDelta = new Vector2(500f, 28f);
        m_Marquee.RefreshLayout();
        ApplyLayout();
        Assert.That(m_Marquee.IsOverflowing, Is.False);
        Assert.That(m_Text.rectTransform.anchoredPosition.x, Is.EqualTo(0f));
        m_Marquee.SetContent(string.Empty);
        ApplyLayout();
        Assert.That(m_Marquee.IsOverflowing, Is.False);
        Assert.That(m_Text.text, Is.Empty);
    }

    [Test]
    public void 改行だけ表示上の空白にする()
    {
        const string source = "あ\r\nい\nう\rえ";
        m_Marquee.SetContent(source);
        Assert.That(m_Text.text, Is.EqualTo("あ い う え"));
        Assert.That(source, Is.EqualTo("あ\r\nい\nう\rえ"));
    }

    [Test]
    public void CanvasGroupで隠す時も位置を戻し再表示で再計測する()
    {
        m_Marquee.SetContent("あいうえおかきくけこさしすせそ");
        ApplyLayout();
        m_Text.rectTransform.anchoredPosition = new Vector2(-35f, 0f);
        m_Marquee.SetVisible(false);
        Assert.That(m_Text.rectTransform.anchoredPosition.x, Is.EqualTo(0f));
        m_Marquee.SetContent("あい");
        m_Marquee.SetVisible(true);
        ApplyLayout();
        Assert.That(m_Marquee.IsOverflowing, Is.False);
    }

    [Test]
    public void 破棄後の予約中レイアウトで例外を出さない()
    {
        m_Marquee.SetContent("あいうえおかきくけこさしすせそ");
        Object.DestroyImmediate(m_Root);
        m_Root = null;
        Assert.DoesNotThrow(ApplyLayout);
    }
}
#endif
