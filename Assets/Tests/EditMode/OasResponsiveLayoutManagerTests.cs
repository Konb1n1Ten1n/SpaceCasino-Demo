#if UNITY_EDITOR
using NUnit.Framework;
using SpaceCasino.UI.OasEditable;
using UnityEngine;
using UnityEngine.UI;

public sealed class OasResponsiveLayoutManagerTests
{
    GameObject m_Root;
    int m_UndoGroup;
    OasResponsiveLayoutManager m_Manager;
    RectTransform m_Common;
    RectTransform m_Outer;
    RectTransform m_BottomLeft;
    RectTransform m_Slider;
    RectTransform m_BottomRight;
    RectTransform m_Balance;
    VerticalLayoutGroup m_DialogueLayout;
    LayoutElement m_Header;
    LayoutElement m_Tabs;
    LayoutElement m_Filters;
    LayoutElement m_List;
    LayoutElement m_Detail;
    LayoutElement m_Footer;
    LayoutElement m_Row;

    [SetUp]
    public void SetUp()
    {
        // テスト前の履歴を巻き込まない専用グループを確保する。
        UnityEditor.Undo.IncrementCurrentGroup();
        m_UndoGroup = UnityEditor.Undo.GetCurrentGroup();
        m_Root = new GameObject("CommonScaleRoot", typeof(RectTransform));
        m_Common = (RectTransform)m_Root.transform;
        SetCenteredRect(m_Common, Vector2.zero, new Vector2(1920f, 1080f));
        m_Manager = m_Root.AddComponent<OasResponsiveLayoutManager>();

        m_Outer = CreateRect(m_Common, "ShopBuildOuter");
        SetTopLeftRect(m_Outer, new Vector2(32f, -83f), new Vector2(810f, 961f));

        m_BottomLeft = CreateRect(m_Common, "ServiceCardsRoot");
        SetCenteredRect(m_BottomLeft, new Vector2(-700f, -350f), new Vector2(200f, 160f));
        m_Slider = CreateRect(m_Common, "ItemSlider");
        SetCenteredRect(m_Slider, new Vector2(0f, 114f), new Vector2(760f, 156f));
        m_BottomRight = CreateRect(m_Common, "Minimap");
        SetCenteredRect(m_BottomRight, new Vector2(700f, -350f), new Vector2(200f, 160f));
        m_Balance = CreateRect(m_Common, "BalanceRoot");
        SetTopLeftRect(m_Balance, new Vector2(36f, -36f), new Vector2(200f, 60f));

        RectTransform dialogue = CreateRect(m_Common, "DialogueLayout");
        m_DialogueLayout = dialogue.gameObject.AddComponent<VerticalLayoutGroup>();
        m_Header = CreateLayout(m_Common, "Header");
        m_Tabs = CreateLayout(m_Common, "Tabs");
        m_Filters = CreateLayout(m_Common, "Filters");
        m_List = CreateLayout(m_Common, "List");
        m_Detail = CreateLayout(m_Common, "Detail");
        m_Footer = CreateLayout(m_Common, "Footer");
        RectTransform row = CreateRect((RectTransform)m_List.transform, "BuildRowTemplate");
        row.gameObject.AddComponent<BuildInventoryHudRowView>();
        m_Row = row.gameObject.AddComponent<LayoutElement>();

        m_Manager.EditorAssign(
            m_Common,
            m_Outer,
            m_BottomLeft,
            m_Slider,
            m_BottomRight,
            m_Balance,
            m_DialogueLayout,
            m_Header,
            m_Tabs,
            m_Filters,
            m_List,
            m_Detail,
            m_Footer);
        m_Manager.SetPanelOpen(false);
        m_Manager.EditorApplyProfileNow(OasResponsiveLayoutManager.EditorDensityProfile.Normal);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            InvokeEditorPlayGuard("CancelPendingConfirmation");
        }
        finally
        {
            try
            {
                // 対象とテストSceneが生きている間に戻し、終了後のScene復元へ履歴を残さない。
                UnityEditor.Undo.RevertAllDownToGroup(m_UndoGroup);
            }
            finally
            {
                Object.DestroyImmediate(m_Root);
            }
        }
    }

    [TestCase("CaptureCurrentProfile")]
    [TestCase("DiscardCurrentChanges")]
    public void 後始末は対象のUndoだけ戻し先行履歴のUndoとRedoを残す(string operation)
    {
        // 外側の編集は、内側のケースが所有するUndoより前に確定させる。
        string originalName = m_Root.name;
        UnityEditor.Undo.RecordObject(m_Root, "先行するテストの編集");
        m_Root.name = "先行する編集を保持";
        UnityEditor.Undo.FlushUndoRecordObjects();

        var inner = new OasResponsiveLayoutManagerTests();
        try
        {
            inner.SetUp();
            inner.m_Slider.anchoredPosition += new Vector2(19f, 0f);
            System.Type operations = System.Type.GetType(
                "SpaceCasino.Editor.OasEditable.OasResponsiveLayoutEditorOperations, SpaceCasino.Editor", true);
            operations.GetMethod(operation).Invoke(null, new object[] { inner.m_Manager });
            UnityEditor.Undo.FlushUndoRecordObjects();
        }
        finally
        {
            inner.TearDown();
        }

        Assert.That(inner.m_Root == null, Is.True);
        Assert.That(m_Root.name, Is.EqualTo("先行する編集を保持"));
        UnityEditor.Undo.PerformUndo();
        Assert.That(m_Root.name, Is.EqualTo(originalName));
        Assert.That(inner.m_Root == null, Is.True);
        UnityEditor.Undo.PerformRedo();
        Assert.That(m_Root.name, Is.EqualTo("先行する編集を保持"));
        Assert.That(inner.m_Root == null, Is.True);
    }

    [Test]
    public void NormalとCompactを別々に取り込んでも他方へ漏れない()
    {
        SetCenteredRect(m_Slider, new Vector2(21f, 127f), new Vector2(640f, 170f));
        m_Manager.EditorCaptureCurrentLayout(OasResponsiveLayoutManager.EditorDensityProfile.Normal);
        OasResponsiveLayoutManager.DensityProfile normal = m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal);
        float normalWidth = normal.SliderMaxWidth;
        float normalHeight = normal.SliderHeight;
        float normalX = normal.SliderHorizontalOffset;
        float normalY = normal.SliderVerticalPosition;

        SetCenteredRect(m_Slider, new Vector2(-34f, 88f), new Vector2(520f, 132f));
        m_Manager.EditorCaptureCurrentLayout(OasResponsiveLayoutManager.EditorDensityProfile.Compact);
        OasResponsiveLayoutManager.DensityProfile compact = m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Compact);

        Assert.That(normal.SliderMaxWidth, Is.EqualTo(normalWidth));
        Assert.That(normal.SliderHeight, Is.EqualTo(normalHeight));
        Assert.That(normal.SliderHorizontalOffset, Is.EqualTo(normalX));
        Assert.That(normal.SliderVerticalPosition, Is.EqualTo(normalY));
        Assert.That(compact.SliderMaxWidth, Is.EqualTo(520f).Within(0.01f));
        Assert.That(compact.SliderHeight, Is.EqualTo(132f).Within(0.01f));
        Assert.That(compact.SliderHorizontalOffset, Is.EqualTo(-34f).Within(0.01f));
        Assert.That(compact.SliderVerticalPosition, Is.EqualTo(88f).Within(0.01f));
    }

    [Test]
    public void Capture後に同じProfileをApplyすると対象値が往復一致する()
    {
        SetTopLeftRect(m_Outer, new Vector2(45f, -91f), new Vector2(700f, 870f));
        SetCenteredRect(m_Slider, new Vector2(25f, 123f), new Vector2(620f, 170f));
        SetBalance(m_Balance, new Vector2(0.1f, 0.9f), new Vector2(0.2f, 0.8f),
            new Vector2(44f, -52f));
        m_DialogueLayout.padding = new RectOffset(13, 17, 19, 23);
        m_DialogueLayout.spacing = 11f;
        SetLayoutHeight(m_Header, 111f);
        SetLayoutHeight(m_Tabs, 42f);
        SetLayoutHeight(m_Filters, 73f);
        m_List.minHeight = 123f;
        SetLayoutHeight(m_Detail, 177f);
        SetLayoutHeight(m_Footer, 69f);
        SetLayoutHeight(m_Row, 81f);
        m_Manager.EditorCaptureCurrentLayout(OasResponsiveLayoutManager.EditorDensityProfile.Normal);

        m_Manager.SetPanelOpen(true);
        SetBalance(m_Balance, new Vector2(0.9f, 0.95f), new Vector2(0.8f, 0.85f),
            new Vector2(-48f, -57f));
        m_Manager.EditorCaptureCurrentLayout(OasResponsiveLayoutManager.EditorDensityProfile.Normal);

        SetTopLeftRect(m_Outer, new Vector2(3f, -4f), new Vector2(300f, 200f));
        SetCenteredRect(m_Slider, new Vector2(-200f, 4f), new Vector2(100f, 50f));
        m_DialogueLayout.padding = new RectOffset(1, 2, 3, 4);
        m_DialogueLayout.spacing = 2f;
        SetLayoutHeight(m_Header, 12f);
        SetLayoutHeight(m_Tabs, 13f);
        SetLayoutHeight(m_Filters, 14f);
        m_List.minHeight = 15f;
        SetLayoutHeight(m_Detail, 16f);
        SetLayoutHeight(m_Footer, 17f);
        SetLayoutHeight(m_Row, 18f);

        m_Manager.SetPanelOpen(false);
        m_Manager.EditorApplyProfileNow(OasResponsiveLayoutManager.EditorDensityProfile.Normal);
        Assert.That(m_Outer.anchoredPosition.x, Is.EqualTo(45f).Within(0.01f));
        Assert.That(m_Outer.anchoredPosition.y, Is.EqualTo(-91f).Within(0.01f));
        Assert.That(m_Outer.rect.width, Is.EqualTo(700f).Within(0.01f));
        Assert.That(m_Outer.rect.height, Is.EqualTo(870f).Within(0.01f));
        Assert.That(m_Slider.rect.width, Is.EqualTo(620f).Within(0.01f));
        Assert.That(m_Slider.rect.height, Is.EqualTo(170f).Within(0.01f));
        Assert.That(m_Slider.anchoredPosition.x, Is.EqualTo(25f).Within(0.01f));
        Assert.That(m_Slider.anchoredPosition.y, Is.EqualTo(123f).Within(0.01f));
        AssertVector2(m_Balance.anchorMin, new Vector2(0.1f, 0.9f));
        AssertVector2(m_Balance.pivot, new Vector2(0.2f, 0.8f));
        AssertVector2(m_Balance.anchoredPosition, new Vector2(44f, -52f));
        Assert.That(m_DialogueLayout.padding.left, Is.EqualTo(13));
        Assert.That(m_DialogueLayout.padding.right, Is.EqualTo(17));
        Assert.That(m_DialogueLayout.padding.top, Is.EqualTo(19));
        Assert.That(m_DialogueLayout.padding.bottom, Is.EqualTo(23));
        Assert.That(m_DialogueLayout.spacing, Is.EqualTo(11f).Within(0.01f));
        Assert.That(m_Header.preferredHeight, Is.EqualTo(111f).Within(0.01f));
        Assert.That(m_Tabs.preferredHeight, Is.EqualTo(42f).Within(0.01f));
        Assert.That(m_Filters.preferredHeight, Is.EqualTo(73f).Within(0.01f));
        Assert.That(m_List.minHeight, Is.EqualTo(123f).Within(0.01f));
        Assert.That(m_Detail.preferredHeight, Is.EqualTo(177f).Within(0.01f));
        Assert.That(m_Footer.preferredHeight, Is.EqualTo(69f).Within(0.01f));
        Assert.That(m_Row.preferredHeight, Is.EqualTo(81f).Within(0.01f));

        m_Manager.SetPanelOpen(true);
        m_Manager.EditorApplyProfileNow(OasResponsiveLayoutManager.EditorDensityProfile.Normal);
        AssertVector2(m_Balance.anchorMin, new Vector2(0.9f, 0.95f));
        AssertVector2(m_Balance.pivot, new Vector2(0.8f, 0.85f));
        AssertVector2(m_Balance.anchoredPosition, new Vector2(-48f, -57f));
    }

    [Test]
    public void 未反映差分は変更後だけ検出され取り込み後に消える()
    {
        Assert.That(m_Manager.EditorTryGetUnappliedChanges(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal, out _), Is.False);

        m_Slider.anchoredPosition += new Vector2(3f, 0f);
        Assert.That(m_Manager.EditorTryGetUnappliedChanges(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal, out string summary), Is.True);
        StringAssert.Contains("ItemSliderのX位置", summary);

        m_Manager.EditorCaptureCurrentLayout(OasResponsiveLayoutManager.EditorDensityProfile.Normal);
        Assert.That(m_Manager.EditorTryGetUnappliedChanges(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal, out _), Is.False);
    }

    [Test]
    public void 自動Clamp済みの幅は最大幅として誤取り込みしない()
    {
        OasResponsiveLayoutManager.DensityProfile profile = m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal);
        profile.SliderMaxWidth = 760f;
        profile.DialogueLeft = 1200f;
        profile.DialogueWidth = 810f;

        // 左右の占有領域とgapによるスライダー利用可能幅を700にする。
        SetCenteredRect(m_BottomLeft, new Vector2(-560f, -350f), new Vector2(200f, 160f));
        SetCenteredRect(m_BottomRight, new Vector2(372f, -350f), new Vector2(200f, 160f));
        m_Manager.EditorApplyProfileNow(OasResponsiveLayoutManager.EditorDensityProfile.Normal);
        Assert.That(m_Slider.rect.width, Is.EqualTo(700f).Within(0.01f));
        Assert.That(m_Outer.rect.width, Is.EqualTo(700f).Within(0.01f));

        m_Manager.EditorCaptureCurrentLayout(OasResponsiveLayoutManager.EditorDensityProfile.Normal);
        Assert.That(profile.SliderMaxWidth, Is.EqualTo(760f).Within(0.01f));
        Assert.That(profile.DialogueWidth, Is.EqualTo(810f).Within(0.01f));

        m_Slider.sizeDelta = new Vector2(650f, m_Slider.sizeDelta.y);
        m_Outer.sizeDelta = new Vector2(640f, m_Outer.sizeDelta.y);
        m_Manager.EditorCaptureCurrentLayout(OasResponsiveLayoutManager.EditorDensityProfile.Normal);
        Assert.That(profile.SliderMaxWidth, Is.EqualTo(650f).Within(0.01f));
        Assert.That(profile.DialogueWidth, Is.EqualTo(640f).Within(0.01f));
    }

    [Test]
    public void 左余白変更後の自動Clamp幅はDialogue最大幅を保持する()
    {
        OasResponsiveLayoutManager.DensityProfile profile = m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal);
        profile.DialogueLeft = 32f;
        profile.DialogueWidth = 810f;

        // 新しい左余白に対する利用可能幅700へ手動で合わせた状態を取り込む。
        SetTopLeftRect(m_Outer, new Vector2(1200f, -83f), new Vector2(700f, 961f));
        m_Manager.EditorCaptureCurrentLayout(OasResponsiveLayoutManager.EditorDensityProfile.Normal);

        Assert.That(profile.DialogueLeft, Is.EqualTo(1200f).Within(0.01f));
        Assert.That(profile.DialogueWidth, Is.EqualTo(810f).Within(0.01f));
        Assert.That(m_Outer.rect.width, Is.EqualTo(700f).Within(0.01f));
        Assert.That(m_Manager.EditorTryGetUnappliedChanges(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal, out _), Is.False);
    }

    [Test]
    public void PlayGuardの破棄決定はProfileを変えずEdit値を再適用で消す()
    {
        OasResponsiveLayoutManager.DensityProfile profile = m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal);
        float sliderMaxWidth = profile.SliderMaxWidth;
        float dialogueWidth = profile.DialogueWidth;
        m_Manager.EditorApplyProfileNow(OasResponsiveLayoutManager.EditorDensityProfile.Normal);

        m_Slider.sizeDelta = new Vector2(333f, 77f);
        m_Slider.anchoredPosition = new Vector2(222f, 15f);
        SetTopLeftRect(m_Outer, new Vector2(300f, -10f), new Vector2(410f, 420f));
        Assert.That(m_Manager.EditorTryGetUnappliedChanges(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal, out _), Is.True);
        Assert.That(OasResponsiveLayoutPlayGuardLogic.Decide(
                true, false, OasPlayGuardChoice.DiscardAndContinue),
            Is.EqualTo(OasPlayGuardDecision.DiscardAndRestart));

        m_Manager.EditorDiscardCurrentLayoutChanges(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal);

        Assert.That(profile.SliderMaxWidth, Is.EqualTo(sliderMaxWidth).Within(0.01f));
        Assert.That(profile.DialogueWidth, Is.EqualTo(dialogueWidth).Within(0.01f));
        Assert.That(m_Manager.EditorTryGetUnappliedChanges(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal, out _), Is.False);
    }

    [TestCase(false, false, OasPlayGuardChoice.Cancel, OasPlayGuardDecision.Continue)]
    [TestCase(true, true, OasPlayGuardChoice.Cancel, OasPlayGuardDecision.Continue)]
    [TestCase(true, false, OasPlayGuardChoice.Capture, OasPlayGuardDecision.CaptureAndStop)]
    [TestCase(true, false, OasPlayGuardChoice.DiscardAndContinue, OasPlayGuardDecision.DiscardAndRestart)]
    [TestCase(true, false, OasPlayGuardChoice.Cancel, OasPlayGuardDecision.Stop)]
    public void PlayGuardの選択とSkip状態を純粋判定できる(
        bool hasChanges,
        bool skipOnce,
        OasPlayGuardChoice choice,
        OasPlayGuardDecision expected)
    {
        Assert.That(OasResponsiveLayoutPlayGuardLogic.Decide(hasChanges, skipOnce, choice),
            Is.EqualTo(expected));
    }

    [Test]
    public void 非モーダルのPlay確認を中止しても編集値とプロファイルが残る()
    {
        m_Slider.anchoredPosition += new Vector2(17f, 0f);
        Vector2 editedPosition = m_Slider.anchoredPosition;
        string normal = JsonUtility.ToJson(m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal));
        string compact = JsonUtility.ToJson(m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Compact));

        InvokeEditorPlayGuard("OnPlayModeStateChanged", UnityEditor.PlayModeStateChange.ExitingEditMode);
        Assert.That(ReadPendingConfirmation(), Is.True);
        Assert.That(UnityEditor.EditorApplication.isPlaying, Is.False);
        Assert.That(InvokeEditorPlayGuard("TryResolvePendingConfirmation", OasPlayGuardChoice.Cancel), Is.EqualTo(true));
        Assert.That(ReadPendingConfirmation(), Is.False);
        AssertVector2(m_Slider.anchoredPosition, editedPosition);
        Assert.That(JsonUtility.ToJson(m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal)), Is.EqualTo(normal));
        Assert.That(JsonUtility.ToJson(m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Compact)), Is.EqualTo(compact));
    }

    [Test]
    public void 確認中に解像度判定が変わっても取り込み先プロファイルを保持する()
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var width = typeof(OasResponsiveLayoutManager).GetField("m_CompactWidth", flags);
        var height = typeof(OasResponsiveLayoutManager).GetField("m_CompactHeight", flags);
        // 他のSceneやGame Viewの寸法を変更せず、テスト対象だけの境界判定を切り替える。
        width.SetValue(m_Manager, 1f);
        height.SetValue(m_Manager, 1f);
        Assert.That(m_Manager.EditorActiveProfile, Is.EqualTo(OasResponsiveLayoutManager.EditorDensityProfile.Normal));
        m_Slider.anchoredPosition += new Vector2(19f, 0f);
        InvokeEditorPlayGuard("OnPlayModeStateChanged", UnityEditor.PlayModeStateChange.ExitingEditMode);
        Assert.That(ReadPendingConfirmation(), Is.True);
        string compact = JsonUtility.ToJson(m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Compact));

        width.SetValue(m_Manager, 10000f);
        Assert.That(m_Manager.EditorActiveProfile, Is.EqualTo(OasResponsiveLayoutManager.EditorDensityProfile.Normal));
        Assert.That(InvokeEditorPlayGuard("TryResolvePendingConfirmation", OasPlayGuardChoice.Capture), Is.EqualTo(true));
        Assert.That(ReadPendingConfirmation(), Is.False);
        Assert.That(m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Normal).SliderHorizontalOffset, Is.EqualTo(19f));
        Assert.That(JsonUtility.ToJson(m_Manager.EditorGetProfile(
            OasResponsiveLayoutManager.EditorDensityProfile.Compact)), Is.EqualTo(compact));
        Assert.That(UnityEditor.EditorApplication.isPlaying, Is.False);
    }

    [Test]
    public void 確認待ち中にCanvasのピクセル寸法が変わっても中止後まで編集値が残る()
    {
        var canvasRoot = new GameObject("PixelSizeProbe", typeof(RectTransform), typeof(Canvas), typeof(Camera));
        canvasRoot.TryGetComponent(out Canvas canvas);
        canvasRoot.TryGetComponent(out Camera camera);
        camera.enabled = false;
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = camera;
        var normal = new RenderTexture(1920, 1080, 0);
        var compact = new RenderTexture(1366, 768, 0);
        normal.Create();
        compact.Create();
        try
        {
            camera.targetTexture = normal;
            m_Root.transform.SetParent(canvasRoot.transform, false);
            Canvas.ForceUpdateCanvases();
            m_Manager.ApplyLayoutNow();
            m_Slider.anchoredPosition += new Vector2(27f, 0f);
            Vector2 editedPosition = m_Slider.anchoredPosition;
            InvokeEditorPlayGuard("OnPlayModeStateChanged", UnityEditor.PlayModeStateChange.ExitingEditMode);
            Assert.That(m_Manager.EditorAutomaticLayoutPaused, Is.True);

            camera.targetTexture = compact;
            Canvas.ForceUpdateCanvases();
            Assert.That(canvas.pixelRect.width, Is.EqualTo(1366f));
            Assert.That(canvas.pixelRect.height, Is.EqualTo(768f));
            AssertVector2(m_Slider.anchoredPosition, editedPosition);
            Assert.That(m_Manager.EditorActiveProfile, Is.EqualTo(OasResponsiveLayoutManager.EditorDensityProfile.Normal));

            InvokeEditorPlayGuard("TryResolvePendingConfirmation", OasPlayGuardChoice.Cancel);
            Canvas.ForceUpdateCanvases();
            Assert.That(m_Manager.EditorAutomaticLayoutPaused, Is.False);
            AssertVector2(m_Slider.anchoredPosition, editedPosition);
        }
        finally
        {
            m_Root.transform.SetParent(null, false);
            camera.targetTexture = null;
            Object.DestroyImmediate(canvasRoot);
            normal.Release();
            compact.Release();
            Object.DestroyImmediate(normal);
            Object.DestroyImmediate(compact);
        }
    }

    static System.Type EditorPlayGuardType => System.Type.GetType(
        "SpaceCasino.Editor.OasEditable.OasResponsiveLayoutPlayGuard, SpaceCasino.Editor", true);

    static object InvokeEditorPlayGuard(string methodName, params object[] arguments)
    {
        return EditorPlayGuardType.GetMethod(methodName,
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic).Invoke(null, arguments);
    }

    static bool ReadPendingConfirmation()
    {
        return (bool)EditorPlayGuardType.GetProperty("HasPendingConfirmation").GetValue(null);
    }

    static RectTransform CreateRect(RectTransform parent, string name)
    {
        var gameObject = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)gameObject.transform;
        rect.SetParent(parent, false);
        return rect;
    }

    static LayoutElement CreateLayout(RectTransform parent, string name)
    {
        return CreateRect(parent, name).gameObject.AddComponent<LayoutElement>();
    }

    static void SetCenteredRect(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    static void SetTopLeftRect(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    static void SetBalance(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 position)
    {
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
    }

    static void SetLayoutHeight(LayoutElement layout, float height)
    {
        layout.minHeight = height;
        layout.preferredHeight = height;
    }

    static void AssertVector2(Vector2 actual, Vector2 expected)
    {
        Assert.That(actual.x, Is.EqualTo(expected.x).Within(0.001f));
        Assert.That(actual.y, Is.EqualTo(expected.y).Within(0.001f));
    }
}
#endif
