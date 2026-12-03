#if UNITY_EDITOR
using System.Reflection;
using DG.Tweening;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

public sealed class ItemSliderPointerTests
{
    const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    GameObject m_Root;
    ItemSliderCtrl m_Slider;
    CanvasGroup m_ParentGroup;
    CanvasGroup m_SlotGroup;
    RectTransform m_Slot;
    Image m_SlotGraphic;
    BuildObjectData m_Data;

    [SetUp]
    public void SetUp()
    {
        m_Root = new GameObject("スライダー入力の検証", typeof(RectTransform), typeof(Canvas));
        m_Root.TryGetComponent(out Canvas canvas);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var sliderRoot = new GameObject("ItemSlider", typeof(RectTransform), typeof(CanvasGroup));
        sliderRoot.SetActive(false);
        sliderRoot.transform.SetParent(m_Root.transform, false);
        sliderRoot.TryGetComponent(out m_ParentGroup);
        m_Slider = sliderRoot.AddComponent<ItemSliderCtrl>();
        var slot = new GameObject("Slot0", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
        slot.transform.SetParent(sliderRoot.transform, false);
        slot.TryGetComponent(out m_Slot);
        m_Slot.sizeDelta = new Vector2(100f, 100f);
        slot.TryGetComponent(out m_SlotGroup);
        slot.TryGetComponent(out m_SlotGraphic);
        // 保存済みHUDで発生していた遮断状態から開始する。
        m_SlotGroup.interactable = false;
        m_SlotGroup.blocksRaycasts = false;
        var icon = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        icon.transform.SetParent(slot.transform, false);
        icon.TryGetComponent(out Image iconImage);
        SetField("m_SlotRects", new[] { m_Slot });
        SetField("m_SlotCGs", new[] { m_SlotGroup });
        SetField("m_SlotIcons", new[] { iconImage });
        SetField("m_SliderCanvasGroup", m_ParentGroup);
        SetField("m_IsShown", true);
        m_Data = ScriptableObject.CreateInstance<BuildObjectData>();
        m_Data.DataIndex = 123;
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(m_Root);
        Object.DestroyImmediate(m_Data);
    }

    [Test]
    public void アイテム割当で保存済み枠がレイキャストを受ける()
    {
        Assign(m_Data);
        Assert.That(m_SlotGroup.interactable, Is.True);
        Assert.That(m_SlotGroup.blocksRaycasts, Is.True);
        Assert.That(m_SlotGroup.ignoreParentGroups, Is.False);
        Assert.That(RaycastHitsSlot(), Is.True);
    }

    [Test]
    public void 空枠は割当前と割当解除後の両方で入力を遮る()
    {
        Assign(null);
        Assert.That(m_SlotGroup.blocksRaycasts, Is.False);
        Assign(m_Data);
        Assign(null);
        Assert.That(m_SlotGroup.interactable, Is.False);
        Assert.That(m_SlotGroup.blocksRaycasts, Is.False);
        Assert.That(RaycastHitsSlot(), Is.False);
    }

    [Test]
    public void 枠の割当更新は親の入力遮断を解除しない()
    {
        m_ParentGroup.interactable = false;
        m_ParentGroup.blocksRaycasts = false;
        Assign(m_Data);
        Assert.That(m_ParentGroup.interactable, Is.False);
        Assert.That(m_ParentGroup.blocksRaycasts, Is.False);
        Assert.That(RaycastHitsSlot(), Is.False);
        Assert.That(CanInteract(), Is.False);
    }

    [TestCase(false, 1f)]
    [TestCase(true, 0f)]
    public void 非表示の状態は枠が埋まっていても操作できない(bool shown, float alpha)
    {
        Assign(m_Data);
        SetField("m_IsShown", shown);
        m_ParentGroup.alpha = alpha;
        Assert.That(CanInteract(), Is.False);
    }

    [Test]
    public void カルーセル移動中のクリックは選択と表示を更新しない()
    {
        var ownerRoot = new GameObject("検証用の所有UI");
        ownerRoot.SetActive(false);
        ownerRoot.transform.SetParent(m_Root.transform, false);
        var owner = ownerRoot.AddComponent<UIcanvasCtrl>();
        var inventory = ScriptableObject.CreateInstance<BuildObjectInventory>();
        var neighbor = ScriptableObject.CreateInstance<BuildObjectData>();
        neighbor.DataIndex = m_Data.DataIndex + 1;
        var texture = new Texture2D(2, 2);
        Sprite centerIcon = Sprite.Create(texture, new Rect(0f, 0f, 2f, 2f), Vector2.one * 0.5f);
        Sprite neighborIcon = Sprite.Create(texture, new Rect(0f, 0f, 2f, 2f), Vector2.one * 0.5f);
        m_Data.BuildObjIcon = centerIcon;
        neighbor.BuildObjIcon = neighborIcon;
        owner.BOInventory = inventory;
        inventory.BuildObjList.Add(m_Data);
        inventory.BuildObjList.Add(neighbor);
        var rects = new RectTransform[3];
        var groups = new CanvasGroup[3];
        var icons = new Image[3];
        rects[0] = m_Slot;
        groups[0] = m_SlotGroup;
        icons[0] = ((Image[])typeof(ItemSliderCtrl).GetField("m_SlotIcons", PrivateInstance).GetValue(m_Slider))[0];
        for (int i = 1; i < rects.Length; i++)
        {
            var slot = new GameObject($"検証枠{i}", typeof(RectTransform), typeof(CanvasGroup));
            slot.transform.SetParent(m_Slider.transform, false);
            slot.TryGetComponent(out rects[i]);
            slot.TryGetComponent(out groups[i]);
            var icon = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            icon.transform.SetParent(slot.transform, false);
            icon.TryGetComponent(out icons[i]);
        }
        SetField("m_SlotRects", rects);
        SetField("m_SlotCGs", groups);
        SetField("m_SlotIcons", icons);
        SetField("m_UIcanvasCtrl", owner);
        m_Slider.SelectDataIndex(m_Data.DataIndex);
        Assert.That(icons[1].sprite, Is.SameAs(centerIcon));
        Assert.That(icons[2].sprite, Is.SameAs(neighborIcon));
        Sequence moving = DOTween.Sequence().AppendInterval(1f).Pause();
        SetField("m_SlideSequence", moving);
        try
        {
            // 通常なら別の品へ切り替わる隣枠を押し、選択と中央・隣の表示が保たれることを確認する。
            Assert.DoesNotThrow(() => typeof(ItemSliderCtrl).GetMethod("SelectSlotFromPointer", PrivateInstance)
                .Invoke(m_Slider, new object[] { 2 }));
            Assert.That(m_Slider.CurrentDataIndex, Is.EqualTo(m_Data.DataIndex));
            Assert.That(icons[1].sprite, Is.SameAs(centerIcon));
            Assert.That(icons[2].sprite, Is.SameAs(neighborIcon));
            Assert.That(moving.IsActive(), Is.True);
        }
        finally
        {
            moving.Kill();
            SetField("m_SlideSequence", null);
            SetField("m_UIcanvasCtrl", null);
            m_Data.BuildObjIcon = null;
            Object.DestroyImmediate(inventory);
            Object.DestroyImmediate(neighbor);
            Object.DestroyImmediate(centerIcon);
            Object.DestroyImmediate(neighborIcon);
            Object.DestroyImmediate(texture);
        }
    }

    bool CanInteract() => (bool)typeof(ItemSliderCtrl).GetMethod("CanInteractWithSliderPointer", PrivateInstance)
        .Invoke(m_Slider, null);

    void Assign(BuildObjectData data) => typeof(ItemSliderCtrl).GetMethod("SetSlotData", PrivateInstance)
        .Invoke(m_Slider, new object[] { 0, data, data != null ? 1 : 0 });

    void SetField(string name, object value) => typeof(ItemSliderCtrl).GetField(name, PrivateInstance).SetValue(m_Slider, value);

    bool RaycastHitsSlot()
    {
        // EditModeでは描画深度が未確定のため、UGUIの実フィルター判定を直接検証する。
        m_Slider.enabled = false;
        m_Slider.gameObject.SetActive(true);
        Canvas.ForceUpdateCanvases();
        return m_SlotGraphic.Raycast(RectTransformUtility.WorldToScreenPoint(null, m_Slot.position), null);
    }
}
#endif
