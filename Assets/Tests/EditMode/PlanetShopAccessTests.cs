using System.Reflection;
using NUnit.Framework;
using SpaceCasino.Network;
using SpaceCasino.RabbitHomeworld;
using UnityEngine;

public sealed class PlanetShopAccessTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    GameObject m_Root;
    UIcanvasCtrl m_Ui;
    ShopManager m_Shop;
    RabbitHomeworldController m_World;
    RabbitHomeworldContent m_Content;
    BuildObjectData m_NormalProduct, m_LocalProduct;
    object m_PreviousRole, m_PreviousShop, m_PreviousQuitting, m_PreviousWorld;

    [SetUp]
    public void SetUp()
    {
        m_PreviousRole = RoleField.GetValue(null);
        m_PreviousShop = ShopField.GetValue(null);
        m_PreviousQuitting = QuittingField.GetValue(null);
        m_PreviousWorld = WorldField.GetValue(null);
        RoleField.SetValue(null, MultiplayerRole.None);
        m_Root = new GameObject("惑星ショップの検証");
        m_Root.SetActive(false);
        m_Ui = m_Root.AddComponent<UIcanvasCtrl>();
        m_Ui.StartScene = new UIcanvasCtrl.StartSceneUI();
        m_Ui.Fixed = new UIcanvasCtrl.FixedUI();
        Set("m_BuildGroup", new UIcanvasCtrl.BuildModeUI());
        Set("m_MiningGroup", new UIcanvasCtrl.MiningUI());
        Set("m_ShopGroup", new UIcanvasCtrl.ShopUI());
        m_Shop = m_Root.AddComponent<ShopManager>();
        m_World = m_Root.AddComponent<RabbitHomeworldController>();
        m_Content = ScriptableObject.CreateInstance<RabbitHomeworldContent>();
        m_NormalProduct = ScriptableObject.CreateInstance<BuildObjectData>();
        m_LocalProduct = ScriptableObject.CreateInstance<BuildObjectData>();
        m_NormalProduct.DataIndex = 101;
        m_LocalProduct.DataIndex = 202;
        m_Content.Products[0] = m_LocalProduct;
        m_World.Content = m_Content;
        typeof(ShopManager).GetField("m_Slots", Private).SetValue(m_Shop,
            new[] { new ShopSlotState(m_NormalProduct, 5, 3) });
        ShopField.SetValue(null, m_Shop);
        QuittingField.SetValue(null, false);
        WorldField.SetValue(null, m_World);
    }

    [TearDown]
    public void TearDown()
    {
        UnityEngine.Object.DestroyImmediate(m_Root);
        UnityEngine.Object.DestroyImmediate(m_Content);
        UnityEngine.Object.DestroyImmediate(m_NormalProduct);
        UnityEngine.Object.DestroyImmediate(m_LocalProduct);
        RoleField.SetValue(null, m_PreviousRole);
        ShopField.SetValue(null, m_PreviousShop);
        QuittingField.SetValue(null, m_PreviousQuitting);
        WorldField.SetValue(null, m_PreviousWorld);
    }

    [TestCase(GamePlanetId.Home)]
    [TestCase(GamePlanetId.Casino)]
    [TestCase(GamePlanetId.RabbitHomeworld)]
    [TestCase(GamePlanetId.SnagonHomeworld)]
    public void NormalShopUsesTheSameStockOnEveryPlanet(GamePlanetId planet)
    {
        SetPlanet(planet);
        var slot = Slot(m_LocalProduct);
        Assert.That(slot.Data, Is.SameAs(m_NormalProduct));
        Assert.That(slot.MaxStock, Is.EqualTo(5));
        Assert.That(slot.RemainingStock, Is.EqualTo(3));
    }

    [TestCase(GamePlanetId.Home)]
    [TestCase(GamePlanetId.Casino)]
    [TestCase(GamePlanetId.RabbitHomeworld)]
    [TestCase(GamePlanetId.SnagonHomeworld)]
    public void ShopIsAvailableButMiningKeepsItsHomeRestriction(GamePlanetId planet)
    {
        SetPlanet(planet);
        m_Root.SetActive(true);
        Assert.That(m_Ui.CanUseSideHudTab(false), Is.True);
        Assert.That(m_Ui.CanUseSideHudTab(true), Is.EqualTo(planet == GamePlanetId.Home));
        RoleField.SetValue(null, MultiplayerRole.Guest);
        Assert.That(m_Ui.CanUseSideHudTab(false), Is.True);
        Assert.That(m_Ui.CanUseSideHudTab(true), Is.False);
    }

    [TestCase("m_IsMovingToPlanet")]
    [TestCase("m_IsNpcTalking")]
    [TestCase("m_IsCasinoPlaying")]
    [TestCase("m_TerrainActive")]
    [TestCase("m_OnBuildMode")]
    public void ShopStillRejectsBlockedGameplayStates(string field)
    {
        SetPlanet(GamePlanetId.Casino);
        m_Root.SetActive(true);
        Set(field, true);
        Assert.That(m_Ui.CanUseSideHudTab(false), Is.False);
    }

    [Test]
    public void ClosingLocalShopRestoresNormalStockAndClearsQuantityAndSelection()
    {
        SetPlanet(GamePlanetId.RabbitHomeworld);
        Set("m_RabbitShopId", 0);
        Set("m_ShopSelectedQuantity", 4);
        Set("m_ShopHudSelectedDataIndex", m_LocalProduct.DataIndex);
        Set("m_ShopHudPreviousDisplayIndex", 2);
        Assert.That(Slot().Data, Is.SameAs(m_LocalProduct));
        Invoke("CloseShopDialogue", false);
        Assert.That(Slot(m_LocalProduct).Data, Is.SameAs(m_NormalProduct));
        Assert.That(Get<int>("m_RabbitShopId"), Is.EqualTo(-1));
        Assert.That(Get<int>("m_ShopSelectedQuantity"), Is.EqualTo(1));
        Assert.That(Get<int>("m_ShopHudSelectedDataIndex"), Is.EqualTo(-1));
        Assert.That(Get<int>("m_ShopHudPreviousDisplayIndex"), Is.EqualTo(-1));
    }

    [TestCase("m_ShopPurchaseSubmitting")]
    [TestCase("m_RabbitPurchasePending")]
    public void MerchantAccessRejectsPendingPurchasesAfterValidAccessIsEstablished(string field)
    {
        SetPlanet(GamePlanetId.RabbitHomeworld);
        var resident = CreateNearbyMerchant();
        Assert.That(CanOpenMerchant(resident), Is.True);
        Set(field, true);
        Assert.That(CanOpenMerchant(resident), Is.False);
    }

    [TestCase(GamePlanetId.Home, 0)]
    [TestCase(GamePlanetId.RabbitHomeworld, 3)]
    [TestCase(GamePlanetId.RabbitHomeworld, -1)]
    public void InvalidNpcIsRejectedWithValidProximityAndWorld(GamePlanetId planet, int residentIndex)
    {
        SetPlanet(GamePlanetId.RabbitHomeworld);
        var resident = CreateNearbyMerchant();
        Assert.That(CanOpenMerchant(resident), Is.True);
        SetPlanet(planet);
        resident.Initialize(m_World, residentIndex, "shop-test");
        Assert.That(CanOpenMerchant(resident), Is.False);
    }

    RabbitHomeworldResident CreateNearbyMerchant()
    {
        var cameraRoot = new GameObject("店員との距離検証", typeof(Camera));
        cameraRoot.transform.SetParent(m_Root.transform, false);
        cameraRoot.TryGetComponent(out Camera camera);
        Set("m_MainCamera", camera);
        var resident = m_Root.AddComponent<RabbitHomeworldResident>();
        resident.Initialize(m_World, 0, "shop-test");
        return resident;
    }
    bool CanOpenMerchant(RabbitHomeworldResident resident) =>
        (bool)Invoke("CanOpenRabbitShopDialogue", resident);
    void SetPlanet(GamePlanetId planet)
    {
        Set("m_CurrentPlanetId", planet);
    }
    ShopSlotState Slot(BuildObjectData fallback = null) =>
        (ShopSlotState)Invoke("GetSelectedShopSlot", 0, fallback);
    object Invoke(string method, params object[] args) =>
        typeof(UIcanvasCtrl).GetMethod(method, Private).Invoke(m_Ui, args);
    void Set(string field, object value) => typeof(UIcanvasCtrl).GetField(field, Private).SetValue(m_Ui, value);
    T Get<T>(string field) => (T)typeof(UIcanvasCtrl).GetField(field, Private).GetValue(m_Ui);
    static FieldInfo RoleField => typeof(MultiplayerSession).GetField("<Role>k__BackingField", Static);
    static FieldInfo ShopField => typeof(GameManager<ShopManager>).GetField("m_Instance", Static);
    static FieldInfo QuittingField => typeof(GameManager<ShopManager>).GetField("m_IsQuitting", Static);
    static FieldInfo WorldField => typeof(RabbitHomeworldController).GetField("<Instance>k__BackingField", Static);
}
