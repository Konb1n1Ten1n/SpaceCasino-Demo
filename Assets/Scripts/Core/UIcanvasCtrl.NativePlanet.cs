using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.Network;
using SpaceCasino.RabbitHomeworld;
using SpaceCasino.SnagonHomeworld;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

public partial class UIcanvasCtrl
{
    [SerializeField] PlanetDestinationDefinition[] m_PlanetDestinations;
    [SerializeField] RabbitHomeworldPanel m_RabbitModalPrefab;
    [SerializeField] TMP_Text m_RabbitVisitHud;
    RabbitHomeworldPanel m_RabbitModal;
    CancellationTokenSource m_RabbitModalLifetime;
    RabbitHomeworldController m_RabbitWorld;
    RabbitHomeworldAmbientResident m_RabbitAmbientTalk;
    int m_RabbitShopId = -1;
    bool m_RabbitActionPending;
    bool m_RabbitPurchasePending;
    RabbitHomeworldController CurrentNativeWorld => RabbitHomeworldController.ForPlanet(m_CurrentPlanetId);
    bool IsRabbitShop => m_RabbitShopId >= 0 && CurrentNativeWorld != null;
    bool IsAtSnagonPlanet => m_CurrentPlanetId == GamePlanetId.SnagonHomeworld;
    string SnagonPlanetText => SnagonHomeworldController.DestinationLabel(m_CurrentLanguage);
    string RabbitText(string key) => RabbitHomeworldController.Instance?.Content?.GetText(key, m_CurrentLanguage) ?? string.Empty;
    string NativeText(RabbitHomeworldController world, string key) =>
        world != null && world.IsSnagon && world.Content != null && world.Content.TryGetText(key, m_CurrentLanguage, out var text)
            ? text : RabbitText(key);

    public PlanetDestinationDefinition ResolvePlanetDestination(GamePlanetId id)
    {
        if (m_PlanetDestinations != null)
            foreach (var entry in m_PlanetDestinations)
                if (entry != null && entry.Id == id && entry.Root != null)
                {
                    // 既存シーンの行先参照を保ち、追加した惑星Prefab側の注視点だけを補完する。
                    var rabbit = RabbitHomeworldController.Instance;
                    if (id == GamePlanetId.RabbitHomeworld && entry.ArrivalLookAt == null &&
                        rabbit != null && entry.Root == rabbit.Planet)
                        entry.ArrivalLookAt = rabbit.ArrivalLookAt;
                    return entry;
                }
        if (id == GamePlanetId.Home)
            return new PlanetDestinationDefinition { Id = id, Root = SaveManager.Instance?.GetPlanetCtrl(), Bgm = m_SceneBgmType,
                AllowsBuilding = true, Hud = PlanetHudMode.Home };
        if (id == GamePlanetId.Casino)
            return new PlanetDestinationDefinition { Id = id, Root = m_CasinoPlanetCtrl, ArrivalPoint = m_CasinoPlanetSpawnPoint,
                Bgm = m_CasinoPlanetBgmType, Hud = PlanetHudMode.Casino };
        if (id == GamePlanetId.SnagonHomeworld && SnagonHomeworldController.Instance != null)
            return SnagonHomeworldController.Instance.Destination;
        return null;
    }
    bool CanTravelToPlanet(GamePlanetId destination)
    {
        if (IsInsideVisitHouse || IsVisitHouseTransitioning) return false;
        if (destination == m_CurrentPlanetId || m_IsNpcTalking || m_IsShowShopDialogue || m_RabbitModal != null ||
            m_RabbitActionPending || m_RabbitPurchasePending || m_ShopPurchaseSubmitting ||
            RabbitHomeworldController.AnyRecruiting) return false;
        if (destination == GamePlanetId.RabbitHomeworld &&
            (!m_UseSingleScenePlanetTravel || RabbitHomeworldController.Instance == null || !RabbitHomeworldController.Instance.IsUnlocked)) return false;
        if (destination == GamePlanetId.SnagonHomeworld &&
            (!m_UseSingleScenePlanetTravel || SnagonHomeworldController.Instance == null || !SnagonHomeworldController.Instance.IsUnlocked)) return false;
        return destination == GamePlanetId.Home || destination == GamePlanetId.Casino ||
            ResolvePlanetDestination(destination)?.Root != null;
    }
    async UniTaskVoid InitializeRabbitHomeworldUiAsync()
    {
        try
        {
            await UniTask.WaitUntil(() => RabbitHomeworldController.Instance != null &&
                RabbitHomeworldController.Instance.IsReady && RabbitHomeworldController.Instance.Planet != null &&
                RabbitHomeworldController.Instance.Planet.IsReady, cancellationToken: this.GetCancellationTokenOnDestroy());
            m_RabbitWorld = RabbitHomeworldController.Instance;
            m_RabbitWorld.StateChanged += OnRabbitWorldUiChanged;
            if (m_CurrentPlanetId != GamePlanetId.RabbitHomeworld && !MultiplayerSession.IsActive)
                SuspendPlanetDestination(GamePlanetId.RabbitHomeworld);
            OnRabbitWorldUiChanged();
        }
        catch (OperationCanceledException) { }
    }
    async UniTaskVoid InitializeSnagonHomeworldSuspensionAsync()
    {
        try
        {
            await UniTask.WaitUntil(() => SnagonHomeworldController.Instance != null &&
                SnagonHomeworldController.Instance.IsReady && !m_IsMovingToPlanet,
                cancellationToken: this.GetCancellationTokenOnDestroy());
            if (m_CurrentPlanetId != GamePlanetId.SnagonHomeworld && !MultiplayerSession.IsActive)
                SuspendPlanetDestination(GamePlanetId.SnagonHomeworld);
            var world = RabbitHomeworldController.Snagon;
            if (world != null)
            {
                world.StateChanged += OnRabbitWorldUiChanged;
                this.GetCancellationTokenOnDestroy().Register(() =>
                {
                    if (world != null) world.StateChanged -= OnRabbitWorldUiChanged;
                });
                OnRabbitWorldUiChanged();
            }
        }
        catch (OperationCanceledException) { }
    }
    void OnRabbitWorldUiChanged()
    {
        RefreshQuestJournal();
        RefreshRabbitQuestResultGuidance();
        RefreshRabbitVisitHud();
        if (!IsRabbitShop || !m_IsShowShopDialogue) return;
        var selectedData = m_ShopGroup.TargetShopIconCtrl != null ? m_ShopGroup.TargetShopIconCtrl.ReturnBOD() : null;
        int selectedQuantity = m_ShopSelectedQuantity;
        ApplyShopStateToUI();
        // 別の依頼や住民の更新では、同じ商品の購入数量を維持する。
        if (selectedData != null && m_ShopGroup.TargetShopIconCtrl != null &&
            m_ShopGroup.TargetShopIconCtrl.ReturnBOD() == selectedData)
        {
            m_ShopSelectedQuantity = selectedQuantity;
            RefreshCurrentShopQuantityUI();
        }
    }
    void RefreshRabbitVisitHud()
    {
        if (m_RabbitVisitHud != null)
        {
            m_RabbitVisitHud.gameObject.SetActive(!IsInsideVisitHouse && m_CurrentPlanetId == GamePlanetId.RabbitHomeworld &&
                !IsTitleScreenActive && !m_IsGlobalUiHidden && !m_IsGameMenuVisible && m_RabbitModal == null &&
                !m_IsShowShopDialogue && !IsSettingOrLanguageDialogueActive());
            m_RabbitVisitHud.text = RabbitText("visit_hint");
            var font = m_FontSettings?.GetFont(m_CurrentLanguage);
            if (font != null) m_RabbitVisitHud.font = font;
        }
    }
    void ResumePlanetDestination(GamePlanetId id)
    {
        var root = ResolvePlanetDestination(id)?.Root;
        if (root == null) return;
        if (id == GamePlanetId.RabbitHomeworld || id == GamePlanetId.SnagonHomeworld)
        {
            root.gameObject.SetActive(true);
            SpaceCasino.PlanetEnvironment.PlanetDistantView.ExitIfDistant(root.gameObject);
            RabbitHomeworldController.ForPlanet(id)?.SetResidentsSuspended(false);
        }
        else ResumePlanet(root, id == GamePlanetId.Casino);
    }
    void SuspendPlanetDestination(GamePlanetId id)
    {
        var root = ResolvePlanetDestination(id)?.Root;
        if (root == null) return;
        if (id == GamePlanetId.RabbitHomeworld || id == GamePlanetId.SnagonHomeworld)
        {
            RabbitHomeworldController.ForPlanet(id)?.SetResidentsSuspended(true);
            ApplyDepartedPlanetSuspension(root, isCasino: false);
        }
        else SuspendPlanet(root, id == GamePlanetId.Casino);
    }
    void ApplyPlanetDestinationHud(GamePlanetId id)
    {
        // 故郷ではホームの採掘・建築を閉じる。現地の商品は店員との会話から開く。
        var hud = ResolvePlanetDestination(id)?.Hud ?? PlanetHudMode.Home;
        ApplyPlanetTravelHudSwitch(hud != PlanetHudMode.Home);
        if (m_RabbitVisitHud != null) m_RabbitVisitHud.gameObject.SetActive(hud == PlanetHudMode.RabbitHomeworld);
    }
    public void OpenPlanetDestinationSelector()
    {
        if (IsInsideVisitHouse || IsVisitHouseTransitioning) return;
        if (m_IsMovingToPlanet || m_IsNpcTalking || m_IsShowShopDialogue || IsInsideHouse || IsCasinoPlaying || m_RabbitModalPrefab == null) return;
        bool unlocked = RabbitHomeworldController.Instance != null && RabbitHomeworldController.Instance.IsUnlocked;
        bool snagonUnlocked = SnagonHomeworldController.Instance != null && SnagonHomeworldController.Instance.IsUnlocked;
        OpenRabbitModal(RabbitText("destinations"), RabbitText("travel_hint"), true,
            (RabbitText("home"), () => SelectPlanetDestination(GamePlanetId.Home), m_CurrentPlanetId != GamePlanetId.Home),
            (RabbitText("casino"), () => SelectPlanetDestination(GamePlanetId.Casino), m_CurrentPlanetId != GamePlanetId.Casino),
            (RabbitText("rabbit") + (unlocked ? "" : "\n" + RabbitText("visit_locked")),
                () => SelectPlanetDestination(GamePlanetId.RabbitHomeworld), unlocked && m_CurrentPlanetId != GamePlanetId.RabbitHomeworld),
            (SnagonHomeworldController.DestinationLabel(m_CurrentLanguage) + (snagonUnlocked ? "" : "\n" + RabbitText("visit_locked")),
                () => SelectPlanetDestination(GamePlanetId.SnagonHomeworld), snagonUnlocked && m_CurrentPlanetId != GamePlanetId.SnagonHomeworld));
    }
    void SelectPlanetDestination(GamePlanetId id)
    { CloseRabbitModal(); OnClickMovementDialogueButton(id).Forget(); }

    void OpenRabbitModal(string title, string body, bool oas,
        params (string text, Action action, bool enabled)[] choices)
    {
        if (m_RabbitModalPrefab == null || m_RabbitModal != null || m_IsNpcTalking) return;
        // メニューの片付けで店IDを消さないよう、現地の会話を開く前に閉じる。
        HideGameMenu(true, false);
        CloseBuildDialogue(false); CloseMiningDialogue(false); CloseShopDialogue(false);
        HideInteractionPrompt();
        m_RabbitModal = Instantiate(m_RabbitModalPrefab, transform);
        m_RabbitModal.transform.SetAsLastSibling();
        m_RabbitModal.SetText(title, body, oas ? RabbitText("oas_footer") : RabbitText("resident_voice"),
            m_FontSettings?.GetFont(m_CurrentLanguage));
        int count = Math.Min(choices.Length, m_RabbitModal.Buttons.Length - 1);
        for (int i = 0; i < m_RabbitModal.Buttons.Length; i++)
        {
            var button = m_RabbitModal.Buttons[i];
            bool isClose = i == count;
            button.gameObject.SetActive(i <= count);
            if (i > count) continue;
            button.interactable = isClose || choices[i].enabled;
            var label = button.GetComponentInChildren<TMP_Text>(true);
            label.text = isClose ? RabbitText("close") : choices[i].text;
            button.onClick.RemoveAllListeners();
            if (isClose) button.onClick.AddListener(CloseRabbitModal);
            else { Action action = choices[i].action; button.onClick.AddListener(() => action?.Invoke()); }
        }
        m_RabbitModal.RefreshChoiceViews();
        m_IsNpcTalking = true;
        RefreshRabbitVisitHud();
        RefreshMockBHudPresentation();
        m_Home_CameraMoveCtrl?.DisableCameraControlForDialogue();
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        m_RabbitModalLifetime = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        WatchRabbitModalCancelAsync(m_RabbitModalLifetime.Token).Forget();
        InvalidateNavigationTargetCache();
        foreach (var button in m_RabbitModal.Buttons)
            if (button.gameObject.activeInHierarchy && button.interactable)
            { EventSystem.current?.SetSelectedGameObject(button.gameObject); break; }
    }
    async UniTaskVoid WatchRabbitModalCancelAsync(CancellationToken ct)
    {
        try
        {
            await UniTask.NextFrame(cancellationToken: ct);
            await UniTask.WaitUntil(() => WasCancelPressedThisFrame() || IsTitleScreenActive, cancellationToken: ct);
            CloseRabbitModal();
        }
        catch (OperationCanceledException) { }
    }
    void CloseRabbitModal()
    {
        m_RabbitQuestResultPanel = null;
        if (m_RabbitAmbientTalk != null) m_RabbitAmbientTalk.EndTalk();
        m_RabbitAmbientTalk = null;
        m_RabbitModalLifetime?.Cancel(); m_RabbitModalLifetime?.Dispose(); m_RabbitModalLifetime = null;
        if (m_RabbitModal == null) return;
        Destroy(m_RabbitModal.gameObject); m_RabbitModal = null;
        m_IsNpcTalking = false;
        RefreshRabbitVisitHud();
        RefreshMockBHudPresentation();
        if (!m_IsMovingToPlanet && !IsTitleScreenActive) m_Home_CameraMoveCtrl?.EnableCameraControlForDialogue();
        InvalidateNavigationTargetCache();
    }
    void OpenRabbitShopDialogue(RabbitHomeworldResident resident)
    {
        if (!CanOpenRabbitShopDialogue(resident)) return;
        CloseRabbitModal();
        OpenShopDialogueAsync(resident.AnchorIndex).Forget();
    }
    bool CanOpenRabbitShopDialogue(RabbitHomeworldResident resident)
    {
        var world = CurrentNativeWorld;
        return world != null &&
            resident != null && resident.World == world && resident.AnchorIndex >= 0 && resident.AnchorIndex < 3 &&
            IsNearRabbitResident(resident) && !m_RabbitActionPending && !m_RabbitPurchasePending &&
            !m_ShopPurchaseSubmitting && !m_IsMovingToPlanet;
    }
    bool IsNearRabbitResident(RabbitHomeworldResident resident) => resident != null && m_MainCamera != null &&
        (m_MainCamera.transform.position - resident.transform.position).sqrMagnitude <= 30f * 30f;
    void OpenRabbitResident(RabbitHomeworldResident resident)
    {
        CloseRabbitModal();
        if (!IsNearRabbitResident(resident) || m_RabbitActionPending || resident.World != CurrentNativeWorld) return;
        var world = resident.World;
        int shop = resident.AnchorIndex;
        if (resident.Role == RabbitResidentRole.Traveler)
        {
            string id = resident.IndividualId;
            string offer = MultiplayerSession.IsGuest ? "traveler_offer_host" : "traveler_offer";
            if (world.IsSnagon && SaveManager.Instance != null && SaveManager.Instance.StoryStageIndex >= 4) offer += "_after";
            bool canRecruit = MultiplayerSession.IsGuest || world.CanRecruit;
            string message = NativeText(world, offer);
            if (!canRecruit) message += "\n\n" + NativeText(world, "recruit_occupied");
            OpenRabbitModal(NativeText(world, "traveler"), message, false,
                (RabbitText("accept_help"), () => ActInRabbitWorldAsync(RabbitWorldAction.Recruit, -1, id).Forget(), canRecruit));
            return;
        }
        RabbitQuestState state = world.GetQuestState(shop);
        var choices = new List<(string, Action, bool)>();
        choices.Add((RabbitText("shop"), () => OpenRabbitShopDialogue(resident), true));
        if (shop == 2 && world.GetQuestState(0) == RabbitQuestState.Accepted)
            choices.Add((NativeText(world, "deliver_seeds"), () => ActInRabbitWorldAsync(RabbitWorldAction.DeliverSeeds, 2).Forget(), true));
        if (state == RabbitQuestState.NotAccepted)
            choices.Add((RabbitText("accept_quest"), () => ActInRabbitWorldAsync(RabbitWorldAction.AcceptQuest, shop).Forget(), true));
        else if (state == RabbitQuestState.ObjectiveComplete)
            choices.Add((RabbitText("report_quest"), () => ActInRabbitWorldAsync(RabbitWorldAction.ReportQuest, shop).Forget(), true));
        string greeting = "merchant" + shop;
        if (world.IsSnagon && SaveManager.Instance != null && SaveManager.Instance.StoryStageIndex >= 4) greeting += "_after";
        string body = NativeText(world, greeting) + "\n\n" + NativeText(world, "quest" + shop + "_" + (int)state);
        OpenRabbitModal(NativeText(world, "shop" + shop), body, false, choices.ToArray());
    }
    async UniTaskVoid ActInRabbitWorldAsync(RabbitWorldAction action, int shop, string individualId = null)
    {
        if (m_RabbitActionPending) return;
        m_RabbitActionPending = true;
        CloseRabbitModal();
        try
        {
            var world = CurrentNativeWorld;
            if (world == null) return;
            var planet = world.WorldId;
            bool ok = MultiplayerSession.IsGuest
                ? RabbitHomeworldNetworkSync.Instance != null && await RabbitHomeworldNetworkSync.Instance.RequestActionAsync(action, shop, individualId, planet)
                : world.TryAct(action, shop, individualId);
            if (this == null || world == null) return;
            if (ok && !MultiplayerSession.IsGuest && (!world.IsSnagon || action != RabbitWorldAction.Recruit))
                SaveManager.Instance?.SaveImmediateAsync().Forget();
            AudioManager.Instance?.PlaySE(ok ? SeType.ButtonClick : SeType.GetFailure);
            if (!IsTitleScreenActive && m_CurrentPlanetId == planet)
            {
                string result = !ok ? "action_failed" : action switch
                {
                    RabbitWorldAction.AcceptQuest => "accepted",
                    RabbitWorldAction.ReportQuest => "reported",
                    RabbitWorldAction.DeliverSeeds => "seeds_delivered",
                    RabbitWorldAction.FindLanternPart => "part_found",
                    RabbitWorldAction.LightWaymark => "waymark_lit",
                    RabbitWorldAction.Recruit => "departure_started",
                    _ => "action_failed"
                };
                int questId = action == RabbitWorldAction.DeliverSeeds ? 0 :
                    action == RabbitWorldAction.FindLanternPart ? 1 :
                    action == RabbitWorldAction.LightWaymark ? 2 : shop;
                OpenRabbitModal(NativeText(world, "rabbit"), NativeText(world, result), true);
                if (ok && action != RabbitWorldAction.Recruit && action != RabbitWorldAction.ReportQuest)
                {
                    m_RabbitQuestResultPanel = m_RabbitModal;
                    m_RabbitQuestResultKey = result;
                    m_RabbitQuestResultId = questId;
                    m_RabbitQuestResultMinimum = action == RabbitWorldAction.AcceptQuest ?
                        RabbitQuestState.Accepted : RabbitQuestState.ObjectiveComplete;
                    RefreshRabbitQuestResultGuidance();
                }
            }
        }
        finally { m_RabbitActionPending = false; }
    }
    void DetectRabbitHomeworldInteraction()
    {
        if (m_IsNpcTalking || m_IsShowShopDialogue || m_RabbitActionPending || m_MainCamera == null || m_IsMovingToPlanet ||
            IsAtSnagonPlanet && (IsCameraControlBlockedByUi || IsCinematicInputBlocked)) return;
        var ray = m_MainCamera.ScreenPointToRay(ReadWorldInteractionScreenPosition());
        if (!Physics.Raycast(ray, out var hit, 30f, ~0, QueryTriggerInteraction.Collide))
        { HideInteractionPrompt(); return; }
        if (TryDetectVisitHouseDoor(hit)) return;
        if (TryDetectRabbitHouseInteraction(hit)) return;
        var resident = hit.collider.GetComponentInParent<RabbitHomeworldResident>();
        var world = CurrentNativeWorld;
        var ambient = hit.collider.GetComponentInParent<RabbitHomeworldAmbientResident>();
        if (ambient != null && !ambient.IsSuspended && ambient.Brain != null && ambient.Brain.NpcDataSO != null)
        {
            string title = ambient.Brain.NpcDataSO.GetDisplayName((int)m_CurrentLanguage);
            DisplayInteractionPrompt(title, InteractPromptKind.Npc, ambient.gameObject);
            if (WasInteractPressedThisFrame() && !IsPointerOverNativeUi()) OpenRabbitAmbient(ambient, title);
            return;
        }
        if (resident != null && resident.World == world)
        {
            DisplayInteractionPrompt(NativeText(world, resident.Role == RabbitResidentRole.Traveler ? "traveler" : "shop" + resident.AnchorIndex),
                InteractPromptKind.Npc, resident.gameObject);
            if (WasInteractPressedThisFrame() && !IsPointerOverNativeUi()) OpenRabbitResident(resident);
            return;
        }
        RabbitWorldAction? action = null;
        if (world != null && world.LanternPart != null && hit.transform.IsChildOf(world.LanternPart) && world.GetQuestState(1) == RabbitQuestState.Accepted)
            action = RabbitWorldAction.FindLanternPart;
        if (world != null && world.Waymark != null && hit.transform.IsChildOf(world.Waymark) && world.GetQuestState(2) == RabbitQuestState.Accepted)
            action = RabbitWorldAction.LightWaymark;
        if (action.HasValue)
        {
            DisplayInteractionPrompt(NativeText(world, action == RabbitWorldAction.FindLanternPart ? "find_part" : "light_waymark"), InteractPromptKind.Npc, hit.collider.gameObject);
            if (WasInteractPressedThisFrame() && !IsPointerOverNativeUi()) ActInRabbitWorldAsync(action.Value, -1).Forget();
        }
        else HideInteractionPrompt();
    }

    void OpenRabbitAmbient(RabbitHomeworldAmbientResident resident, string title)
    {
        if (resident == null || m_RabbitModal != null || m_RabbitModalPrefab == null || m_IsNpcTalking ||
            m_IsShowShopDialogue || m_IsMovingToPlanet || m_MainCamera == null ||
            (m_MainCamera.transform.position - resident.transform.position).sqrMagnitude > 30f * 30f ||
            !resident.BeginTalk(m_MainCamera.transform)) return;
        m_RabbitAmbientTalk = resident;
        try
        {
            OpenRabbitModal(title, resident.GetDialogue(m_CurrentLanguage), false);
            if (m_RabbitModal == null)
            {
                resident.EndTalk();
                m_RabbitAmbientTalk = null;
            }
        }
        catch
        {
            CloseRabbitModal();
            throw;
        }
    }
    bool IsPointerOverNativeUi()
    {
        if (EventSystem.current == null) return false;
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = ReadUiScreenPosition() }, hits);
        foreach (var result in hits)
            if (result.gameObject.GetComponentInParent<UnityEngine.UI.Selectable>() != null) return true;
        return false;
    }

    async UniTask PurchaseRabbitProductAsync()
    {
        if (m_RabbitPurchasePending || !IsRabbitShop || m_ShopGroup.TargetShopIconCtrl == null) return;
        var world = CurrentNativeWorld;
        int shopId = m_RabbitShopId;
        int productId = m_ShopGroup.TargetSlotIndex;
        var slot = GetSelectedShopSlot(productId);
        var product = slot.Data;
        bool carryHome = MultiplayerSession.IsGuest && m_ShopCarryHomeSelected;
        int quantity = m_ShopSelectedQuantity;
        if (world == null || product == null || m_PlayerData == null || quantity < 1 ||
            GetShopPurchasableMax(slot) < quantity || !world.ValidatePurchase(shopId, productId, quantity) ||
            (long)product.Price * quantity > m_PlayerData.StarChip) return;
        m_RabbitPurchasePending = true;
        try
        {
            bool accepted = !MultiplayerSession.IsGuest || RabbitHomeworldNetworkSync.Instance != null &&
                await RabbitHomeworldNetworkSync.Instance.RequestPurchaseAsync(shopId, productId, quantity, world.WorldId);
            if (this == null || world == null || !accepted || CurrentNativeWorld != world || !IsRabbitShop || m_RabbitShopId != shopId ||
                !world.ValidatePurchase(shopId, productId, quantity) ||
                (long)product.Price * quantity > m_PlayerData.StarChip) return;
            // 無限在庫なので、応答中に満杯になった場合は受け取れた個数だけを決済する。
            // 商品・購入先・数量は要求前に確定した値を使い、トグルの変更は次の購入に反映する。
            int delivered = 0;
            int inventoryFree = BOInventory != null ? Math.Max(0, BOInventory.FreeSlotCount - m_PendingPlaceRestoreCount) : 0;
            for (int i = 0; i < quantity; i++)
            {
                bool added = carryHome ? SaveManager.Instance != null && SaveManager.Instance.TryAddGuestCarryHome(product) :
                    delivered < inventoryFree && BOInventory != null && BOInventory.TryAdd(product);
                if (!added) break;
                delivered++;
            }
            if (delivered == 0) return;
            m_PlayerData.StarChip -= checked(product.Price * delivered);
            AudioManager.Instance?.PlaySE(SeType.ShopPurchaseConfirm);
            ApplyChipsHeldUI(); RefreshInventory();
            SpaceCasino.UI.TutorialQuestCtrl.Notify(SpaceCasino.UI.TutorialQuestId.BuyBuildObject);
            m_ShopSelectedQuantity = 1;
            RefreshCurrentShopQuantityUI();
            if (MultiplayerSession.IsGuest)
            {
                // チップと購入先の専用枠を同じセーブへ書き、再参加でも購入品を保持する。
                if (!carryHome) SaveManager.Instance.SaveGuestHostFrame(m_GuestActiveHostSteamId, BOInventory);
                await SaveManager.Instance.SaveGuestChipsAsync();
            }
            else await SaveManager.Instance.SaveImmediateAsync();
        }
        finally { m_RabbitPurchasePending = false; }
    }
    ShopSlotState GetSelectedShopSlot(int productId, BuildObjectData fallback = null)
    {
        if (!IsRabbitShop) return ShopManager.Instance != null ? ShopManager.Instance.GetSlot(productId) : new ShopSlotState(fallback, 1, 1);
        var world = CurrentNativeWorld;
        var product = world?.Content?.GetProduct(m_RabbitShopId, productId);
        bool unlocked = world != null && world.IsProductUnlocked(productId);
        return product != null ? new ShopSlotState(product, 40, unlocked ? 40 : 0) : ShopSlotState.Empty;
    }
    void ApplyRabbitShopStateToUI()
    {
        if (m_ShopSideLayout == null) return;
        var icons = m_ShopSideLayout.EnsureRuntimeShopRows(3);
        for (int i = 0; i < icons.Count; i++)
        {
            var icon = icons[i];
            icon.gameObject.SetActive(i < 3);
            if (i >= 3) continue;
            int productId = m_RabbitShopId * 3 + i;
            var slot = GetSelectedShopSlot(productId);
            icon.SetSlotIndex(productId); icon.SetBOD(slot.Data);
            icon.ApplyInventoryHudTheme(m_OasHudThemeRuntime, m_FontSettings?.GetFont(m_CurrentLanguage));
            icon.SetStock(slot.RemainingStock, slot.MaxStock);
            if (slot.IsSoldOut) icon.FilterIconImage(); else icon.ResetSoldState();
            icon.SetLocalShopAvailability(NativeText(CurrentNativeWorld, slot.IsSoldOut ? "quest_locked" : "unlimited_stock"));
        }
        RefreshShopChipsHeldText(); UpdateNextRefreshTimeDisplay();
        m_ShopSideLayout.RefreshRows(); ApplyShopInventoryHudFilter();
    }
    List<BuildInventoryHudEntry> GetRabbitShopEntries(BuildInventoryHudFilter filter)
    {
        var result = new List<BuildInventoryHudEntry>();
        for (int i = 0; i < 3; i++)
        {
            int id = m_RabbitShopId * 3 + i;
            var slot = GetSelectedShopSlot(id);
            if (slot.Data == null) continue;
            if (!filter.ShowUnavailable && slot.IsSoldOut) continue;
            if (!string.IsNullOrWhiteSpace(filter.Search) &&
                slot.Data.BuildObjNameText.GetText(m_CurrentLanguage).IndexOf(filter.Search, StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (filter.Rarity > 0 && slot.Data.Rarity != filter.Rarity) continue;
            if (filter.CategoryIndex > 0 && (int)slot.Data.GreenPointCategory != filter.CategoryIndex - 1) continue;
            result.Add(new BuildInventoryHudEntry(slot.Data, 0, 0, id, slot.RemainingStock, slot.MaxStock,
                slot.IsSoldOut ? BuildInventoryHudUnavailableReason.SoldOut : BuildInventoryHudUnavailableReason.None));
        }
        return result;
    }
}
