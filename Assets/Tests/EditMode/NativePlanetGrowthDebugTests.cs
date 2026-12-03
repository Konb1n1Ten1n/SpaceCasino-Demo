using NUnit.Framework;
using SpaceCasino.Network;
using SpaceCasino.RabbitHomeworld;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class NativePlanetGrowthDebugTests
{
    const string ModalPath = "Assets/Prefabs/RabbitHomeworld/RabbitModal.prefab";

    [Test]
    public void GrowthSyncDetectsDebugPresentationEvenWhenStageAndParametersAreIdentical()
    {
        var normal = new HomePlanetGrowthNetData
        {
            StageIndex = 3, GreenPoints = 720, LakeFillRatio = .8f,
            VegetationMultiplier = 1.5f, Greenness = .7f
        };
        var temporary = normal;
        temporary.IsDebugOverride = true;
        Assert.That(temporary.Equals(normal), Is.False,
            "同じ段階から一時表示へ切り替えた場合もSyncVarの変更として検出する");
        Assert.That(new System.Collections.Generic.HashSet<HomePlanetGrowthNetData> { normal, temporary }.Count,
            Is.EqualTo(2));
        temporary.IsDebugOverride = false;
        Assert.That(temporary.Equals(normal), Is.True, "解除通知は通常表示と一致する");
    }

    [Test]
    public void ModalBindsExistingViewsWithoutDuplicatesAndSupportsPointerAndSelection()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<RabbitHomeworldPanel>(ModalPath);
        Assert.That(prefab, Is.Not.Null);
        var panel = Object.Instantiate(prefab);
        var events = new GameObject("選択表示の検証", typeof(EventSystem));
        try
        {
            panel.RefreshChoiceViews();
            panel.RefreshChoiceViews();
            foreach (var button in panel.Buttons)
            {
                Assert.That(button.GetComponents<SaveSlotRowView>().Length, Is.EqualTo(1));
                Assert.That(button.TryGetComponent<SaveSlotRowView>(out var view), Is.True);
                Assert.That(button.TryGetComponent<Image>(out var background), Is.True);
                var text = button.GetComponentInChildren<TMP_Text>(true);
                var palette = OasHudTheme.For(button.transform);
                button.interactable = true;
                view.Refresh();
                Assert.That(background.color, Is.EqualTo(palette.Panel));
                view.OnPointerEnter(new PointerEventData(EventSystem.current));
                Assert.That(background.color, Is.EqualTo(palette.Selected));
                Assert.That(text.color, Is.EqualTo(palette.SelectedText));
                view.OnPointerExit(new PointerEventData(EventSystem.current));
                view.OnSelect(new BaseEventData(EventSystem.current));
                Assert.That(background.color, Is.EqualTo(palette.Selected));
                view.OnDeselect(new BaseEventData(EventSystem.current));
                Assert.That(background.color, Is.EqualTo(palette.Panel));
            }
        }
        finally { Object.DestroyImmediate(panel.gameObject); Object.DestroyImmediate(events); }
    }

    [Test]
    public void DisabledModalChoiceCannotLookEnabled()
    {
        var panel = Object.Instantiate(AssetDatabase.LoadAssetAtPath<RabbitHomeworldPanel>(ModalPath));
        try
        {
            var button = panel.Buttons[0];
            button.interactable = false;
            panel.RefreshChoiceViews();
            Assert.That(button.TryGetComponent<SaveSlotRowView>(out var view), Is.True);
            Assert.That(button.TryGetComponent<Image>(out var background), Is.True);
            var palette = OasHudTheme.For(button.transform);
            view.OnPointerEnter(null);
            view.OnSelect(null);
            Assert.That(background.color, Is.EqualTo(palette.Detail));
            Assert.That(button.GetComponentInChildren<TMP_Text>(true).color, Is.EqualTo(palette.Muted));
            // 非表示・再表示のOnDisableはEditModeでは呼ばれないため、実Playの受入で確認する。
        }
        finally { Object.DestroyImmediate(panel.gameObject); }
    }
}
