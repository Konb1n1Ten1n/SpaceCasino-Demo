using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public partial class UIcanvasCtrl
{
    BuildInventoryHudView m_InventoryHudView;
    bool m_InventoryHudInitialized;
    CanvasGroup m_LegacyBuildDialogueGroup;
    bool m_LegacyBuildDialogueGroupAdded;
    float m_LegacyBuildDialogueAlpha = 1f;
    bool m_LegacyBuildDialogueInteractable = true;
    bool m_LegacyBuildDialogueBlocksRaycasts = true;
    readonly List<BuildInventoryHudEntry> m_BuildHudEntries = new List<BuildInventoryHudEntry>();
    readonly List<BuildObjectData> m_BuildHudCatalogueCache = new List<BuildObjectData>();
    readonly Dictionary<int, int> m_BuildHudPlacedCountsCache = new Dictionary<int, int>();
    int m_BuildHudSelectedDataIndex = -1;
    int m_BuildHudPreviousDisplayIndex = -1;
    bool m_BuildHudSourceCacheDirty = true;

    [SerializeField] TMP_Text m_ShopHudRarityText;
    [SerializeField] TMP_Text m_ShopHudPurchaseStatusText;
    [SerializeField] TMP_Text m_ShopHudSelectedLabel;
    [SerializeField] Image m_ShopHudDetailIcon;
    int m_ShopHudSelectedDataIndex = -1;
    int m_ShopHudPreviousDisplayIndex = -1;
    bool m_ShopHudApplyingFilter;

    bool m_ShopPurchaseConfirmOpen;
    bool m_ShopPurchaseSubmitting;
    ShopPurchaseSnapshot m_ShopPurchaseSnapshot;
    int m_InventoryHudAppliedLanguage = int.MinValue;
    BuildPlacementHudReason m_BuildPlacementHudReason;
    bool m_InventoryHudCancelConsumed;
    int m_InventoryHudCancelNeutralFrame = -1;

    readonly struct ShopPurchaseSnapshot
    {
        public readonly int SlotIndex;
        public readonly int DataIndex;
        public readonly int Quantity;
        public readonly bool CarryHome;
        public readonly int LocalShopId;

        public ShopPurchaseSnapshot(int slotIndex, int dataIndex, int quantity, bool carryHome, int localShopId)
        {
            SlotIndex = slotIndex;
            DataIndex = dataIndex;
            Quantity = quantity;
            CarryHome = carryHome;
            LocalShopId = localShopId;
        }
    }

    bool IsBuildInventoryHudVisible => m_InventoryHudView != null && m_InventoryHudView.IsBuildVisible;
    internal bool IsInventoryHudInputBlocked =>
        IsBuildInventoryHudVisible || IsInventoryHudEditing || IsInventoryHudModalOpen ||
        m_IsShowShopDialogue || m_IsShowMiningDialogue;

    void InitializeInventoryHud()
    {
        if (m_InventoryHudInitialized)
        {
            RefreshInventoryHudLanguage();
            return;
        }

        BindOasEditableHud();
        if (m_InventoryHudView == null)
        {
            Debug.LogError("[OAS HUD] 保存済みBuildInventoryHudViewが未割当のため、建築一覧を初期化できません。", this);
            return;
        }
        EnsureMockBHudTheme();
        if (!m_InventoryHudView.Initialize(
                m_OasHudThemeRuntime, m_FontSettings?.GetFont(m_CurrentLanguage), m_CurrentLanguage))
            return;
        m_InventoryHudInitialized = true;
        m_InventoryHudView.FiltersChanged += OnBuildHudFiltersChanged;
        m_InventoryHudView.SelectionChanged += OnBuildHudSelectionChanged;
        m_InventoryHudView.PlaceRequested += OnBuildHudPlaceRequested;
        m_InventoryHudView.TerrainRequested += OnBuildHudTerrainRequested;
        m_InventoryHudView.ShopRequested += OnBuildHudShopRequested;
        m_InventoryHudView.CloseRequested += OnBuildHudCloseRequested;

        OnInventoryChanged -= OnInventoryHudInventoryChanged;
        OnInventoryChanged += OnInventoryHudInventoryChanged;
        OnBuildObjectPlaced -= OnInventoryHudBuildPlaced;
        OnBuildObjectPlaced += OnInventoryHudBuildPlaced;
        RefreshInventoryHudLanguage();
        EnsureShopInventoryHud();
        SuppressLegacyBuildDialoguePresentation();
    }

    void DisposeInventoryHud()
    {
        OnInventoryChanged -= OnInventoryHudInventoryChanged;
        OnBuildObjectPlaced -= OnInventoryHudBuildPlaced;
        m_BuildPlacementHudReason = BuildPlacementHudReason.None;

        if (m_InventoryHudView != null)
        {
            m_InventoryHudView.FiltersChanged -= OnBuildHudFiltersChanged;
            m_InventoryHudView.SelectionChanged -= OnBuildHudSelectionChanged;
            m_InventoryHudView.PlaceRequested -= OnBuildHudPlaceRequested;
            m_InventoryHudView.TerrainRequested -= OnBuildHudTerrainRequested;
            m_InventoryHudView.ShopRequested -= OnBuildHudShopRequested;
            m_InventoryHudView.CloseRequested -= OnBuildHudCloseRequested;
        }
        m_InventoryHudInitialized = false;

        RestoreLegacyBuildDialoguePresentation();
        if (m_ShopSideLayout != null)
        {
            m_ShopSideLayout.SetShopFilterChangedHandler(null);
            m_ShopSideLayout.SetShopBuildTabHandler(null);
        }
        m_BuildHudCatalogueCache.Clear();
        m_BuildHudPlacedCountsCache.Clear();
        m_BuildHudSourceCacheDirty = true;
    }

    void SuspendInventoryHud()
    {
        m_InventoryHudView?.DismissConfirmation();
        m_InventoryHudView?.SetBuildVisible(false);
        SetBuildPlacementHudReason(BuildPlacementHudReason.None);
        m_ShopPurchaseConfirmOpen = false;
        m_ShopPurchaseSubmitting = false;
        m_InventoryHudCancelConsumed = false;
        m_InventoryHudCancelNeutralFrame = -1;
    }

    void RefreshInventoryHudLanguage()
    {
        RefreshMockBHudLanguage();
        TMP_FontAsset font = m_OasHudThemeRuntime != null && m_OasHudThemeRuntime.BodyFont != null
            ? m_OasHudThemeRuntime.BodyFont
            : m_FontSettings?.GetFont(m_CurrentLanguage);
        m_ItemSliderCtrl?.ApplyMockBTheme(m_OasHudThemeRuntime);
        m_ItemSliderCtrl?.RefreshLanguagePresentation(font);
        ResolveShopPurchaseButtonReferences();
        if (m_ShopGroup.PurchaseButtonLabel != null)
        {
            if (m_OasHudThemeRuntime != null) m_OasHudThemeRuntime.ApplyBody(m_ShopGroup.PurchaseButtonLabel);
            else if (font != null) m_ShopGroup.PurchaseButtonLabel.font = font;
        }
        m_InventoryHudAppliedLanguage = (int)m_CurrentLanguage;
        if (m_InventoryHudView == null) return;
        m_InventoryHudView.ApplyLanguage(m_OasHudThemeRuntime, font, m_CurrentLanguage);
        m_OasShopBuildDialog?.ApplyLanguage(m_OasHudThemeRuntime, font, m_CurrentLanguage);
        RefreshBuildPlacementHudReasonPresentation();
        m_ShopSideLayout?.ApplyShopFilterLanguage(font, m_CurrentLanguage);
        if (m_IsShowShopDialogue)
            ApplyShopStateToUI();
        RefreshInventoryHudInputPrompts();
    }

    void SetBuildPlacementHudReason(BuildPlacementHudReason reason)
    {
        if (m_BuildPlacementHudReason == reason && m_InventoryHudView != null)
            return;

        m_BuildPlacementHudReason = reason;
        if (reason != BuildPlacementHudReason.None && m_InventoryHudView == null)
            InitializeInventoryHud();
        RefreshBuildPlacementHudReasonPresentation();
    }

    void RefreshBuildPlacementHudReasonPresentation()
    {
        m_InventoryHudView?.SetPlacementReason(
            BuildInventoryHudCopy.PlacementReason(m_CurrentLanguage, m_BuildPlacementHudReason));
    }

    void RefreshInventoryHudLanguageIfChanged()
    {
        if (m_InventoryHudAppliedLanguage != (int)m_CurrentLanguage)
            RefreshInventoryHudLanguage();
    }

    void ShowBuildInventoryHud()
    {
        bool wasVisible = IsBuildInventoryHudVisible;
        InitializeInventoryHud();
        if (m_InventoryHudView == null || !m_InventoryHudView.IsReady) return;

        RefreshInventoryHudLanguage();
        if (m_LegacyBuildDialogueGroup == null)
            SuppressLegacyBuildDialoguePresentation();
        SetInventorySliderPanelSuppressed(true);
        m_InventoryHudView.SetBuildVisible(true);
        RefreshMockBHudPresentation();
        m_InventoryHudView.SetContext(IsInsideHouse);
        if (!wasVisible && m_ItemSliderCtrl != null &&
            m_ItemSliderCtrl.TryGetCurrentDataIndex(out int sliderDataIndex))
            m_BuildHudSelectedDataIndex = sliderDataIndex;
        RefreshBuildInventoryHud(true);
        if (IsGamepadActive) m_InventoryHudView.FocusDefault();
    }

    void HideBuildInventoryHud(bool restoreSlider)
    {
        if (m_InventoryHudView != null)
            m_InventoryHudView.SetBuildVisible(false);
        RefreshMockBHudPresentation();
        if (restoreSlider)
            SetInventorySliderPanelSuppressed(false);
    }

    void SetInventorySliderPanelSuppressed(bool suppressed)
    {
        if (m_ItemSliderCtrl == null) return;
        if (suppressed)
        {
            m_ItemSliderCtrl.FadeOut();
            m_ItemSliderCtrl.SlideTo(new Vector2(0f, -140f), 0.18f);
        }
        else
        {
            m_ItemSliderCtrl.ReturnToBase(0.18f);
            m_ItemSliderCtrl.FadeIn();
        }
    }

    void SuppressLegacyBuildDialoguePresentation()
    {
        RectTransform legacy = m_BuildGroup.BuildDialogueParent;
        if (legacy == null) return;
        if (!legacy.TryGetComponent(out m_LegacyBuildDialogueGroup))
        {
            m_LegacyBuildDialogueGroup = legacy.gameObject.AddComponent<CanvasGroup>();
            m_LegacyBuildDialogueGroupAdded = true;
        }

        m_LegacyBuildDialogueAlpha = m_LegacyBuildDialogueGroup.alpha;
        m_LegacyBuildDialogueInteractable = m_LegacyBuildDialogueGroup.interactable;
        m_LegacyBuildDialogueBlocksRaycasts = m_LegacyBuildDialogueGroup.blocksRaycasts;
        m_LegacyBuildDialogueGroup.alpha = 0f;
        m_LegacyBuildDialogueGroup.interactable = false;
        m_LegacyBuildDialogueGroup.blocksRaycasts = false;
    }

    void RestoreLegacyBuildDialoguePresentation()
    {
        if (m_LegacyBuildDialogueGroup == null) return;
        m_LegacyBuildDialogueGroup.alpha = m_LegacyBuildDialogueAlpha;
        m_LegacyBuildDialogueGroup.interactable = m_LegacyBuildDialogueInteractable;
        m_LegacyBuildDialogueGroup.blocksRaycasts = m_LegacyBuildDialogueBlocksRaycasts;
        if (m_LegacyBuildDialogueGroupAdded)
            Destroy(m_LegacyBuildDialogueGroup);
        m_LegacyBuildDialogueGroup = null;
        m_LegacyBuildDialogueGroupAdded = false;
    }

    void RefreshBuildInventoryHud(bool rebuildSources = false)
    {
        if (m_InventoryHudView == null || !m_InventoryHudView.IsBuildVisible) return;

        if (rebuildSources || m_BuildHudSourceCacheDirty)
            RebuildBuildInventoryHudSourceCache();
        List<BuildInventoryHudEntry> entries = BuildInventoryHudModel.BuildInventoryEntries(
            m_BuildHudCatalogueCache,
            BOInventory,
            m_BuildHudPlacedCountsCache,
            IsInsideHouse,
            m_CurrentLanguage,
            m_InventoryHudView.CurrentFilter);

        m_BuildHudEntries.Clear();
        m_BuildHudEntries.AddRange(entries);
        if (m_BuildHudSelectedDataIndex < 0 && m_ItemSliderCtrl != null)
            m_BuildHudSelectedDataIndex = m_ItemSliderCtrl.CurrentDataIndex;

        int selectedIndex = BuildInventoryHudModel.ResolveSelectionIndex(
            m_BuildHudEntries, m_BuildHudSelectedDataIndex, m_BuildHudPreviousDisplayIndex);
        m_BuildHudPreviousDisplayIndex = selectedIndex;
        m_BuildHudSelectedDataIndex = selectedIndex >= 0
            ? m_BuildHudEntries[selectedIndex].DataIndex
            : -1;
        m_InventoryHudView.SetEntries(m_BuildHudEntries, m_BuildHudSelectedDataIndex, selectedIndex);
        if (m_BuildHudSelectedDataIndex >= 0)
            m_ItemSliderCtrl?.SelectDataIndex(m_BuildHudSelectedDataIndex);
        InvalidateNavigationTargetCache();
    }

    void RebuildBuildInventoryHudSourceCache()
    {
        m_BuildHudCatalogueCache.Clear();
        m_BuildHudCatalogueCache.AddRange(CollectBuildInventoryHudCatalogue());
        m_BuildHudPlacedCountsCache.Clear();
        foreach (KeyValuePair<int, int> pair in CollectPlacedBuildObjectCounts())
            m_BuildHudPlacedCountsCache[pair.Key] = pair.Value;
        m_BuildHudSourceCacheDirty = false;
    }

    List<BuildObjectData> CollectBuildInventoryHudCatalogue()
    {
        var byIndex = new Dictionary<int, BuildObjectData>();
        BuildObjectData[] loaded = Resources.FindObjectsOfTypeAll<BuildObjectData>();
        for (int i = 0; i < loaded.Length; i++)
        {
            BuildObjectData data = loaded[i];
            if (data != null && !byIndex.ContainsKey(data.DataIndex))
                byIndex.Add(data.DataIndex, data);
        }

        if (BOInventory?.BuildObjList != null)
        {
            for (int i = 0; i < BOInventory.BuildObjList.Count; i++)
            {
                BuildObjectData data = BOInventory.BuildObjList[i];
                if (data != null && !byIndex.ContainsKey(data.DataIndex))
                    byIndex.Add(data.DataIndex, data);
            }
        }

        if (ShopManager.Instance != null)
        {
            for (int i = 0; i < ShopManager.Instance.SlotCount; i++)
            {
                BuildObjectData data = ShopManager.Instance.GetSlot(i).Data;
                if (data != null && !byIndex.ContainsKey(data.DataIndex))
                    byIndex.Add(data.DataIndex, data);
            }
        }

        var result = new List<BuildObjectData>(byIndex.Values);
        result.Sort((a, b) => a.DataIndex.CompareTo(b.DataIndex));
        return result;
    }

    Dictionary<int, int> CollectPlacedBuildObjectCounts()
    {
        var result = new Dictionary<int, int>();
        if (ActivePlanetTransform == null) return result;

        PlacedObjectMarker[] markers = ActivePlanetTransform.GetComponentsInChildren<PlacedObjectMarker>(true);
        for (int i = 0; i < markers.Length; i++)
        {
            PlacedObjectMarker marker = markers[i];
            if (marker == null) continue;
            result.TryGetValue(marker.DataIndex, out int count);
            result[marker.DataIndex] = count + 1;
        }
        return result;
    }

    void OnBuildHudFiltersChanged(BuildInventoryHudFilter filter)
    {
        RefreshBuildInventoryHud();
    }

    void OnBuildHudSelectionChanged(int dataIndex, int displayIndex)
    {
        m_BuildHudSelectedDataIndex = dataIndex;
        m_BuildHudPreviousDisplayIndex = displayIndex;
        m_ItemSliderCtrl?.SelectDataIndex(dataIndex);
    }

    void OnBuildHudPlaceRequested(BuildInventoryHudEntry entry)
    {
        if (entry == null || !entry.CanPlace || entry.Data == null) return;
        StartBuildModeWithData(entry.Data);
        if (onBuildMode) CloseBuildDialogue();
    }

    void OnBuildHudTerrainRequested()
    {
        if (m_TerrainMenuButton != null && m_TerrainMenuButton.IsInteractable())
            m_TerrainMenuButton.onClick.Invoke();
    }

    void OnBuildHudShopRequested()
    {
        OnOasCataloguePageRequested(SpaceCasino.UI.OasEditable.OasCataloguePage.Shop);
    }

    void OnBuildHudCloseRequested()
    {
        CloseBuildDialogue();
    }

    void OnInventoryHudInventoryChanged()
    {
        m_BuildHudSourceCacheDirty = true;
        RefreshBuildInventoryHud();
        if (m_IsShowShopDialogue) ApplyShopInventoryHudFilter();
    }

    void OnInventoryHudBuildPlaced(BuildObjectData data)
    {
        m_BuildHudSourceCacheDirty = true;
        RefreshBuildInventoryHud();
    }

    void EnsureShopInventoryHud()
    {
        if (m_ShopSideLayout == null) return;
        EnsureMockBHudTheme();
        m_ShopSideLayout.EnsureShopFilterUi(
            m_OasHudThemeRuntime,
            m_OasHudThemeRuntime != null ? m_OasHudThemeRuntime.BodyFont : m_FontSettings?.GetFont(m_CurrentLanguage),
            m_CurrentLanguage);
        m_ShopSideLayout.SetShopFilterChangedHandler(ApplyShopInventoryHudFilter);
        m_ShopSideLayout.SetShopBuildTabHandler(OnShopHudBuildRequested);
        EnsureShopDetailHudLabels();
        m_ShopSideLayout.RefreshMockBLayout();
    }

    void EnsureShopDetailHudLabels()
    {
        if (m_ShopHudRarityText == null || m_ShopHudSelectedLabel == null ||
            m_ShopHudDetailIcon == null || m_ShopHudPurchaseStatusText == null)
            Debug.LogError("[OAS HUD] Shop詳細の保存済み参照が不足しています。OasGameHudAuthoringを実行してください。", this);
    }

    void RememberShopHudSelection(ShopIconCtrl icon)
    {
        BuildObjectData data = icon != null ? icon.ReturnBOD() : null;
        if (data == null) return;
        m_ShopHudSelectedDataIndex = data.DataIndex;

        List<BuildInventoryHudEntry> visible = GetFilteredShopEntries();
        for (int i = 0; i < visible.Count; i++)
        {
            if (visible[i].SourceSlotIndex == icon.SlotIndex)
            {
                m_ShopHudPreviousDisplayIndex = i;
                break;
            }
        }
    }

    void ApplyShopInventoryHudFilter()
    {
        if (m_ShopHudApplyingFilter || !m_IsShowShopDialogue ||
            m_ShopGroup.ShopDialogueParent == null || ShopManager.Instance == null)
            return;

        EnsureShopInventoryHud();
        m_ShopHudApplyingFilter = true;
        try
        {
            List<BuildInventoryHudEntry> entries = GetFilteredShopEntries();
            int selectedIndex = BuildInventoryHudModel.ResolveSelectionIndex(
                entries, m_ShopHudSelectedDataIndex, m_ShopHudPreviousDisplayIndex);
            m_ShopHudPreviousDisplayIndex = selectedIndex;
            m_ShopHudSelectedDataIndex = selectedIndex >= 0 ? entries[selectedIndex].DataIndex : -1;

            var visibleSlots = new HashSet<int>();
            for (int i = 0; i < entries.Count; i++) visibleSlots.Add(entries[i].SourceSlotIndex);

            IReadOnlyList<ShopIconCtrl> icons = m_ShopSideLayout != null
                ? m_ShopSideLayout.RuntimeShopRows
                : System.Array.Empty<ShopIconCtrl>();
            ShopIconCtrl selectedIcon = null;
            for (int i = 0; i < icons.Count; i++)
            {
                ShopIconCtrl icon = icons[i];
                if (icon == null) continue;
                bool visible = visibleSlots.Contains(icon.SlotIndex);
                icon.gameObject.SetActive(visible);
                if (selectedIndex >= 0 && visible && icon.SlotIndex == entries[selectedIndex].SourceSlotIndex)
                    selectedIcon = icon;
            }

            m_ShopSideLayout?.SetShopFilterResult(entries.Count, entries.Count == 0);
            m_ShopSideLayout?.RefreshRows();

            if (selectedIcon != null)
            {
                m_ShopGroup.TargetShopIconCtrl = selectedIcon;
                m_ShopGroup.TargetSlotIndex = selectedIcon.SlotIndex;
                ApplySelectedShopItem(false);
            }
            else
            {
                m_ShopGroup.TargetShopIconCtrl = null;
                m_ShopGroup.TargetSlotIndex = -1;
                ApplyShopSelectionToRows();
                ShowShopDetailsPlaceholder();
                UpdateShopHudDetailRarity(null);
            }
            InvalidateNavigationTargetCache();
        }
        finally
        {
            m_ShopHudApplyingFilter = false;
        }
    }

    List<BuildInventoryHudEntry> GetFilteredShopEntries()
    {
        BuildInventoryHudFilter filter = m_ShopSideLayout != null
            ? m_ShopSideLayout.ShopFilter
            : new BuildInventoryHudFilter(string.Empty, 0, 0, true);
        return IsRabbitShop ? GetRabbitShopEntries(filter) :
            BuildInventoryHudModel.BuildShopEntries(ShopManager.Instance, m_CurrentLanguage, filter);
    }

    void UpdateShopHudDetailRarity(BuildObjectData data)
    {
        EnsureShopDetailHudLabels();
        if (m_ShopHudRarityText == null) return;
        m_OasHudThemeRuntime?.ApplyBody(m_ShopHudRarityText);
        m_ShopHudRarityText.text = data == null
            ? string.Empty
            : BuildInventoryHudModel.Stars(data.Rarity) + "　" +
              BuildInventoryHudCopy.ShopRarity(m_CurrentLanguage, data.Rarity);
        if (m_ShopHudSelectedLabel != null)
        {
            m_OasHudThemeRuntime?.ApplyBody(m_ShopHudSelectedLabel);
            m_ShopHudSelectedLabel.text = data == null
                ? string.Empty
                : BuildInventoryHudCopy.SelectedItem(m_CurrentLanguage);
        }
        if (m_ShopHudDetailIcon != null)
        {
            m_ShopHudDetailIcon.sprite = data != null ? data.BuildObjIcon : null;
            m_ShopHudDetailIcon.enabled = data != null && data.BuildObjIcon != null;
        }
    }

    void OnShopHudBuildRequested()
    {
        if (!m_IsShowShopDialogue) return;
        OnOasCataloguePageRequested(SpaceCasino.UI.OasEditable.OasCataloguePage.Build);
    }

    void UpdateShopHudPurchaseStatus(BuildObjectData data, ShopSlotState slot, int purchasableMax)
    {
        EnsureShopDetailHudLabels();
        if (m_ShopHudPurchaseStatusText == null || data == null) return;
        if (m_OasHudThemeRuntime != null) m_OasHudThemeRuntime.ApplyBody(m_ShopHudPurchaseStatusText);
        else
        {
            TMP_FontAsset font = m_FontSettings?.GetFont(m_CurrentLanguage);
            if (font != null) m_ShopHudPurchaseStatusText.font = font;
        }

        string status;
        if (slot.IsSoldOut)
            status = BuildInventoryHudCopy.SoldOut(m_CurrentLanguage);
        else if (SpaceCasino.Network.MultiplayerSession.IsGuest && m_ShopCarryHomeSelected &&
                 (SaveManager.Instance == null || SaveManager.Instance.GetGuestCarryHomeRemaining() <= 0))
            status = BuildInventoryHudCopy.CarryHomeFull(m_CurrentLanguage);
        else if (purchasableMax <= 0)
            status = BuildInventoryHudCopy.InventoryFull(m_CurrentLanguage);
        else
        {
            int quantity = Mathf.Clamp(m_ShopSelectedQuantity, 1, purchasableMax);
            int total = data.Price * quantity;
            int support = !IsRabbitShop && quantity == 1
                ? SpaceCasino.UI.TutorialFlow.PurchaseSupport(data, total, m_PlayerData.StarChip)
                : 0;
            status = (long)m_PlayerData.StarChip + support < total
                ? BuildInventoryHudCopy.BalanceShortage(m_CurrentLanguage)
                : BuildInventoryHudCopy.Available(m_CurrentLanguage);
        }

        m_ShopHudPurchaseStatusText.text = status;
        bool available = status == BuildInventoryHudCopy.Available(m_CurrentLanguage);
        m_ShopHudPurchaseStatusText.color = available
            ? new Color32(122, 199, 157, 255)
            : new Color32(218, 101, 85, 255);
        if (m_ShopGroup.PurchaseButton != null)
            m_ShopGroup.PurchaseButton.interactable = available;
    }

    void RequestShopPurchaseConfirmation()
    {
        if (m_ShopPurchaseConfirmOpen || m_ShopPurchaseSubmitting ||
            m_ShopGroup.TargetShopIconCtrl == null)
            return;

        BuildObjectData data = m_ShopGroup.TargetShopIconCtrl.ReturnBOD();
        if (data == null) return;

        ShopSlotState slot = GetSelectedShopSlot(m_ShopGroup.TargetSlotIndex, data);
        int max = GetShopPurchasableMax(slot);
        int quantity = Mathf.Clamp(m_ShopSelectedQuantity, 1, Mathf.Max(1, max));
        bool carryHome = SpaceCasino.Network.MultiplayerSession.IsGuest && m_ShopCarryHomeSelected;

        // 既存処理が購入不能と判断する状態では確認窓を出さず、同じ失敗経路へ委譲する。
        if (max <= 0 || slot.IsSoldOut)
        {
            SelectBuyButtonAsync().Forget();
            return;
        }

        // 初期化済みの一覧を再構築すると、選んだ数量が1へ戻ってしまう。
        if (!m_InventoryHudInitialized) InitializeInventoryHud();
        if (m_InventoryHudView == null || !m_InventoryHudView.IsReady) return;
        string itemName = data.BuildObjNameText != null
            ? data.BuildObjNameText.GetText(m_CurrentLanguage)
            : data.name;
        m_ShopPurchaseSnapshot = new ShopPurchaseSnapshot(
            m_ShopGroup.TargetSlotIndex, data.DataIndex, quantity, carryHome, IsRabbitShop ? m_RabbitShopId : -1);
        bool confirmationShown = m_InventoryHudView.ShowConfirmation(
            BuildInventoryHudCopy.PurchaseConfirmation(
                m_CurrentLanguage, itemName, quantity, data.Price * quantity, carryHome),
            BuildInventoryHudCopy.Confirm(m_CurrentLanguage),
            BuildInventoryHudCopy.Cancel(m_CurrentLanguage),
            m_ShopGroup.PurchaseButton != null ? m_ShopGroup.PurchaseButton.gameObject : null,
            () => ConfirmShopPurchaseAsync().Forget(),
            CancelShopPurchaseConfirmation);
        if (!confirmationShown)
        {
            m_ShopPurchaseConfirmOpen = false;
            SetOasConfirmationActive(false);
            return;
        }
        m_ShopPurchaseConfirmOpen = true;
        SetOasConfirmationActive(true);
        InvalidateNavigationTargetCache();
    }

    async UniTask ConfirmShopPurchaseAsync()
    {
        if (!m_ShopPurchaseConfirmOpen || m_ShopPurchaseSubmitting) return;
        m_ShopPurchaseSubmitting = true;
        m_InventoryHudView?.SetConfirmationBusy(true);
        try
        {
            if (!IsShopPurchaseSnapshotCurrent())
            {
                if (m_ShopHudPurchaseStatusText != null)
                    m_ShopHudPurchaseStatusText.text = BuildInventoryHudCopy.ChangedBeforeConfirmation(m_CurrentLanguage);
                return;
            }

            await SelectBuyButtonAsync();
        }
        finally
        {
            m_ShopPurchaseSubmitting = false;
            m_ShopPurchaseConfirmOpen = false;
            m_InventoryHudView?.DismissConfirmation();
            m_InventoryHudView?.SetConfirmationBusy(false);
            SetOasConfirmationActive(false);
            InvalidateNavigationTargetCache();
        }
    }

    bool IsShopPurchaseSnapshotCurrent()
    {
        if (m_ShopPurchaseSnapshot.LocalShopId != (IsRabbitShop ? m_RabbitShopId : -1)) return false;
        if (m_ShopGroup.TargetShopIconCtrl == null ||
            m_ShopGroup.TargetSlotIndex != m_ShopPurchaseSnapshot.SlotIndex ||
            m_ShopSelectedQuantity != m_ShopPurchaseSnapshot.Quantity)
            return false;

        bool carryHome = SpaceCasino.Network.MultiplayerSession.IsGuest && m_ShopCarryHomeSelected;
        if (carryHome != m_ShopPurchaseSnapshot.CarryHome) return false;

        BuildObjectData selected = m_ShopGroup.TargetShopIconCtrl.ReturnBOD();
        ShopSlotState current = GetSelectedShopSlot(m_ShopPurchaseSnapshot.SlotIndex, selected);
        return selected != null && current.Data != null &&
               selected.DataIndex == m_ShopPurchaseSnapshot.DataIndex &&
               current.Data.DataIndex == m_ShopPurchaseSnapshot.DataIndex &&
               current.RemainingStock >= m_ShopPurchaseSnapshot.Quantity &&
               GetShopPurchasableMax(current) >= m_ShopPurchaseSnapshot.Quantity;
    }

    void CancelShopPurchaseConfirmation()
    {
        m_ShopPurchaseConfirmOpen = false;
        m_ShopPurchaseSubmitting = false;
        SetOasConfirmationActive(false);
        InvalidateNavigationTargetCache();
    }

    void DismissShopPurchaseConfirmation()
    {
        m_ShopPurchaseConfirmOpen = false;
        m_ShopPurchaseSubmitting = false;
        m_InventoryHudView?.DismissConfirmation();
        SetOasConfirmationActive(false);
        InvalidateNavigationTargetCache();
    }

    bool HandleInventoryHudPriorityCancel()
    {
        if (TryConsumeInventoryHudCancelLatch()) return true;

        if (!WasCancelPressedThisFrame()) return false;

        return TryCancelInventoryHudPriorityLayer();
    }

    /// <summary>
    /// Updateより先に届く設定用InputActionからも、現在の最前面だけを閉じる。
    /// 確認窓、入力中フィルター、建築一覧の順で処理し、同じ押下を下位UIへ流さない。
    /// </summary>
    bool TryCancelInventoryHudPriorityLayer()
    {
        if (TryCancelInventoryHudConfirmation()) return true;

        if (m_InventoryHudView != null && m_InventoryHudView.TryCancelFilterEditing())
        {
            BeginInventoryHudCancelConsumption();
            return true;
        }
        if (m_ShopSideLayout != null && m_ShopSideLayout.TryCancelShopFilterEditing())
        {
            BeginInventoryHudCancelConsumption();
            return true;
        }
        if (IsBuildInventoryHudVisible)
        {
            BeginInventoryHudCancelConsumption();
            CloseBuildDialogue();
            TryRestoreHomeCameraAfterSlideUiEscAsync().Forget();
            return true;
        }
        return false;
    }

    /// <summary>
    /// 設定用InputActionなど、Updateより先に届く取消経路からも確認窓を最優先で閉じる。
    /// 同じ物理押下が別の取消経路へ続けて届いてもショップ本体までは閉じない。
    /// </summary>
    bool TryCancelInventoryHudConfirmation()
    {
        if (m_InventoryHudView == null || !m_InventoryHudView.IsConfirmationVisible)
            return false;

        BeginInventoryHudCancelConsumption();
        if (m_ShopPurchaseSubmitting)
            return true;

        m_InventoryHudView.CancelConfirmation();
        m_ShopPurchaseConfirmOpen = false;
        InvalidateNavigationTargetCache();
        return true;
    }

    /// <summary>最前面UIで消費した取消入力を、離した直後まで下位UIへ流さない。</summary>
    bool TryConsumeInventoryHudCancelLatch()
    {
        if (!m_InventoryHudCancelConsumed)
            return false;

        bool held = (m_CancelAction != null && m_CancelAction.IsPressed()) ||
                    IsControllerButtonPressed(ControllerButtonRole.Cancel);
        if (held)
        {
            m_InventoryHudCancelNeutralFrame = -1;
            return true;
        }

        if (m_InventoryHudCancelNeutralFrame < 0)
            m_InventoryHudCancelNeutralFrame = Time.frameCount;
        if (Time.frameCount <= m_InventoryHudCancelNeutralFrame + 1)
            return true;

        m_InventoryHudCancelConsumed = false;
        m_InventoryHudCancelNeutralFrame = -1;
        return false;
    }

    void BeginInventoryHudCancelConsumption()
    {
        m_InventoryHudCancelConsumed = true;
        m_InventoryHudCancelNeutralFrame = -1;
    }

    bool IsInventoryHudEditing =>
        (m_InventoryHudView != null && m_InventoryHudView.IsFilterEditing()) ||
        (m_ShopSideLayout != null && m_ShopSideLayout.IsShopFilterEditing);

    bool IsInventoryHudDropdownExpanded =>
        m_InventoryHudView?.IsAnyDropdownExpanded() == true ||
        m_ShopSideLayout?.IsAnyShopDropdownExpanded == true;

    bool IsInventoryHudModalOpen =>
        m_InventoryHudView != null && m_InventoryHudView.IsConfirmationVisible;

    bool AddInventoryHudPriorityNavigationTargets(List<GameObject> targets)
    {
        if (m_InventoryHudView == null) return false;
        if (!m_InventoryHudView.IsConfirmationVisible && !m_InventoryHudView.IsBuildVisible)
            return false;
        m_InventoryHudView.AddNavigationTargets(targets);
        return true;
    }

    void RevealInventoryHudSelection(GameObject selected)
    {
        m_InventoryHudView?.RevealSelection(selected);
    }

    void RefreshInventoryHudInputPrompts()
    {
        m_ItemSliderCtrl?.RefreshInputPresentation();
        if (m_InventoryHudView == null) return;
        bool gamepad = IsGamepadActive;
        m_InventoryHudView.SetInputPrompts(
            ResolveInventoryHudPrompt(m_InteractAction, gamepad, gamepad ? "A" : "Enter"),
            ResolveInventoryHudPrompt(m_CancelAction, gamepad, gamepad ? "B" : "Esc"));
    }

    string ResolveInventoryHudPrompt(InputAction action, bool gamepad, string fallback)
    {
        if (action == null) return fallback;
        string path = null;
        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding binding = action.bindings[i];
            string effectivePath = binding.effectivePath;
            if (string.IsNullOrEmpty(effectivePath) || binding.isComposite) continue;
            bool bindingIsGamepad = effectivePath.StartsWith("<Gamepad>", StringComparison.OrdinalIgnoreCase);
            bool bindingIsKeyboard = effectivePath.StartsWith("<Keyboard>", StringComparison.OrdinalIgnoreCase);
            if ((gamepad && bindingIsGamepad) || (!gamepad && bindingIsKeyboard))
            {
                path = effectivePath;
                break;
            }
        }

        if (!string.IsNullOrEmpty(path) && m_InputPromptIconSet != null)
        {
            string icon = m_InputPromptIconSet.GetGlyphTag(path, gamepad, false);
            if (!string.IsNullOrEmpty(icon)) return icon;
        }

        if (!string.IsNullOrEmpty(path))
        {
            string display = InputControlPath.ToHumanReadableString(
                path, InputControlPath.HumanReadableStringOptions.OmitDevice);
            if (!string.IsNullOrEmpty(display)) return display;
        }
        return fallback;
    }
}
