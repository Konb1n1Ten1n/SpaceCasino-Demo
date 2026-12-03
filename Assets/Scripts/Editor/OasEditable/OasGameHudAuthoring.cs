using System;
using System.Collections.Generic;
using SpaceCasino.UI.Distortion;
using SpaceCasino.UI.Minimap;
using SpaceCasino.UI.OasEditable;
using TextImport;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SpaceCasino.Editor.OasEditable
{
    /// <summary>OasGameHudの保存済みHierarchyを明示操作で構築する。</summary>
    public static class OasGameHudAuthoring
    {
        public const string PrefabPath = "Assets/Prefabs/UI/OasGameHud.prefab";
        const string RootName = "OasGameHud";

        [MenuItem("Tools/OAS Editable HUD/1. Build Or Refresh Open HomeScene")]
        public static void BuildOrRefreshInOpenHomeScene()
        {
            ThrowIfPlaying();
            UIcanvasCtrl owner = Object.FindAnyObjectByType<UIcanvasCtrl>(FindObjectsInactive.Include);
            if (owner == null || owner.HomeSceneParent == null)
                throw new InvalidOperationException("開いているSceneにUIcanvasCtrl/HomeSceneParentがありません。");

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("OASゲームHUDを構築");
            RectTransform existingRoot = owner.HomeSceneParent.Find(RootName) as RectTransform;
            RectTransform root = existingRoot != null
                ? existingRoot
                : CreateRect(owner.HomeSceneParent, RootName);
            if (existingRoot != null)
                UnpackPrefabInstancesWithin(root);
            Undo.RegisterFullObjectHierarchyUndo(root.gameObject, "OASゲームHUDを更新");
            Stretch(root);
            root.localScale = Vector3.one;
            CanvasGroup hudGroup = EnsureComponent<CanvasGroup>(root.gameObject);
            OasGameHudView view = EnsureComponent<OasGameHudView>(root.gameObject);

            RectTransform common = EnsureRect(root, "CommonScaleRoot");
            Stretch(common);
            common.localScale = Vector3.one;
            OasResponsiveLayoutManager responsive = EnsureComponent<OasResponsiveLayoutManager>(common.gameObject);

            TMP_FontAsset font = owner.FontSettings != null
                ? owner.FontSettings.GetFont(owner.CurrentLanguage)
                : null;
            TopHud top = BuildTopHud(common, font);
            DialogueHud dialog = BuildCatalogueDialog(common, font);
            RectTransform modalLayer = EnsureRect(common, "ModalAndPlacementLayer");
            Stretch(modalLayer);
            modalLayer.SetAsLastSibling();
            DestroySavedChild(modalLayer, "BuildPlacementReason");
            DestroySavedChild(modalLayer, "InventoryHudConfirmation");

            BuildInventoryHudView buildView = EnsureComponent<BuildInventoryHudView>(dialog.BuildPage.gameObject);
            Undo.RegisterFullObjectHierarchyUndo(buildView.gameObject, "建築ページを構築");
            buildView.EditorRebuildSavedHierarchy();
            SetBuildPageLocalChromeVisible(buildView, false);
            if (buildView.PlacementReasonRoot != null)
                Undo.SetTransformParent(buildView.PlacementReasonRoot, modalLayer,
                    "配置理由HUDを共通overlayへ移動");
            if (buildView.ConfirmRoot != null)
            {
                Undo.SetTransformParent(buildView.ConfirmRoot, modalLayer,
                    "確認窓を共通modal layerへ移動");
                Stretch(buildView.ConfirmRoot);
                buildView.ConfirmRoot.SetAsLastSibling();
            }

            SerializedObject ownerSerialized = new SerializedObject(owner);
            OasHudThemeAssets themeAssets = ReadObject<OasHudThemeAssets>(ownerSerialized, "m_OasHudThemeAssets");
            if (themeAssets != null && themeAssets.BodyFontSettings != null)
                font = themeAssets.BodyFontSettings.GetFont(owner.CurrentLanguage);
            TMP_FontAsset headingFont = themeAssets != null && themeAssets.HeadingFontSettings != null
                ? themeAssets.HeadingFontSettings.GetFont(owner.CurrentLanguage)
                : font;
            buildView.EditorApplyPreviewLanguage(font, headingFont, owner.CurrentLanguage);

            GameObject existingGiftRoot = ReadObject<GameObject>(ownerSerialized, "m_GiftHudRoot");
            if (existingGiftRoot != null)
                UnpackPrefabInstancesWithin(existingGiftRoot.transform as RectTransform);
            Button existingTravelButton = ReadObject<Button>(ownerSerialized, "m_PlanetTravelHudButton");
            if (existingTravelButton != null)
                UnpackPrefabInstancesWithin(existingTravelButton.transform as RectTransform);
            owner.EditorBuildSavedGiftHud();
            owner.EditorBuildSavedPlanetTravelHud();
            ownerSerialized.Update();
            GameObject giftRoot = ReadObject<GameObject>(ownerSerialized, "m_GiftHudRoot");
            if (giftRoot != null)
            {
                Undo.SetTransformParent(giftRoot.transform, common, "配布HUDをOAS HUDへ移動");
                Stretch(giftRoot.transform as RectTransform);
            }
            Button travelButton = ReadObject<Button>(ownerSerialized, "m_PlanetTravelHudButton");
            if (travelButton != null)
                Undo.SetTransformParent(travelButton.transform, common, "惑星移動HUDをOAS HUDへ移動");

            ItemSliderCtrl slider = ReadObject<ItemSliderCtrl>(ownerSerialized, "m_ItemSliderCtrl");
            if (slider != null)
            {
                Undo.SetTransformParent(slider.transform, common, "アイテムスライダーをOAS HUDへ移動");
                UnpackPrefabInstancesWithin(slider.transform as RectTransform);
                Undo.RegisterFullObjectHierarchyUndo(slider.gameObject, "アイテムスライダーを保存形式へ変換");
                slider.EditorBuildSavedPresentation(owner);
                DisableLegacyPresentation(slider.gameObject);
                SetBottomSliderRect(slider.transform as RectTransform);
            }

            MinimapHud minimap = FindHomeMinimap(owner.HomeSceneParent);
            if (minimap != null)
            {
                Undo.SetTransformParent(minimap.transform, common, "ミニマップをOAS HUDへ移動");
                UnpackPrefabInstancesWithin(minimap.transform as RectTransform);
                Undo.RegisterFullObjectHierarchyUndo(minimap.gameObject, "ミニマップ表示を保存");
                minimap.EditorApplySavedPresentation();
                DisableLegacyPresentation(minimap.gameObject);
                SetRect(minimap.transform as RectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f),
                    new Vector2(-36f, 134f), new Vector2(270f, 164f), new Vector2(1f, 0f));
            }

            RectTransform serviceRoot = EnsureRect(common, "ServiceCardsRoot");
            CanvasGroup serviceGroup = EnsureComponent<CanvasGroup>(serviceRoot.gameObject);
            SetBottomLeftRect(serviceRoot);
            serviceGroup.alpha = 1f;
            serviceGroup.interactable = true;
            serviceGroup.blocksRaycasts = true;
            RectTransform homeServiceRoot = EnsureRect(serviceRoot, "HomeServiceCards");
            SetRect(homeServiceRoot, Vector2.zero, Vector2.zero, new Vector2(0f, 85f),
                new Vector2(461f, 159f), Vector2.zero);
            CanvasGroup homeServiceGroup = EnsureComponent<CanvasGroup>(homeServiceRoot.gameObject);
            CanvasGroup previousSideGroup = ReadObject<CanvasGroup>(ownerSerialized, "m_SideHudGroup");
            CanvasGroup legacySideGroup = null;
            Transform legacySideRoot = owner.HomeSceneParent.Find("ServiceSideHud");
            if (legacySideRoot != null) legacySideRoot.TryGetComponent(out legacySideGroup);
            SideHudTab shopTab = ReadObject<SideHudTab>(ownerSerialized, "m_ShopHudTab");
            SideHudTab miningTab = ReadObject<SideHudTab>(ownerSerialized, "m_MiningHudTab");
            SideHudTab multiplayerTab = ReadObject<SideHudTab>(ownerSerialized, "m_MultiplayerHudTab");
            CanvasGroup previousMultiplayerGroup = ReadObject<CanvasGroup>(ownerSerialized, "m_MultiplayerHudGroup");
            if (shopTab?.Button != null)
            {
                Undo.SetTransformParent(shopTab.Button.transform, homeServiceRoot, "ショップカードをOAS HUDへ移動");
                UnpackPrefabInstancesWithin(shopTab.Button.transform as RectTransform);
            }
            if (miningTab?.Button != null)
            {
                Undo.SetTransformParent(miningTab.Button.transform, homeServiceRoot, "スタッフカードをOAS HUDへ移動");
                UnpackPrefabInstancesWithin(miningTab.Button.transform as RectTransform);
            }
            if (multiplayerTab?.Button != null)
            {
                Undo.SetTransformParent(multiplayerTab.Button.transform, serviceRoot, "マルチプレイカードをOAS HUDへ移動");
                UnpackPrefabInstancesWithin(multiplayerTab.Button.transform as RectTransform);
            }
            shopTab?.EditorEnsureSavedPresentation(
                owner, new Vector2(0f, 85f), new Vector2(461f, 74f),
                ResolveServiceTitle(owner.CurrentLanguage, false), ResolveServicePreviewStatus(owner.CurrentLanguage, false));
            miningTab?.EditorEnsureSavedPresentation(
                owner, Vector2.zero, new Vector2(461f, 74f),
                ResolveServiceTitle(owner.CurrentLanguage, true), ResolveServicePreviewStatus(owner.CurrentLanguage, true));
            multiplayerTab?.EditorEnsureSavedPresentation(
                owner, Vector2.zero, new Vector2(461f, 74f),
                ResolveMultiplayerTitle(owner.CurrentLanguage), ResolveMultiplayerPreviewStatus(owner.CurrentLanguage));
            if (multiplayerTab?.Button != null)
            {
                CanvasGroup multiplayerGroup = EnsureComponent<CanvasGroup>(multiplayerTab.Button.gameObject);
                multiplayerGroup.alpha = 0f;
                multiplayerGroup.interactable = false;
                multiplayerGroup.blocksRaycasts = false;
                AssignObject(ownerSerialized, "m_MultiplayerHudGroup", multiplayerGroup);
                ReplaceArrayObject(ownerSerialized, "m_GlobalUiToggleTargets", previousMultiplayerGroup, multiplayerGroup);
            }
            AssignObject(ownerSerialized, "m_SideHudGroup", homeServiceGroup);
            ReplaceArrayObject(ownerSerialized, "m_CasinoPlanetHideTargets", previousSideGroup, homeServiceGroup);
            ReplaceArrayObject(ownerSerialized, "m_CasinoPlanetHideTargets", legacySideGroup, homeServiceGroup);
            ReplaceArrayObject(ownerSerialized, "m_GlobalUiToggleTargets", previousSideGroup, homeServiceGroup);
            ReplaceArrayObject(ownerSerialized, "m_GlobalUiToggleTargets", legacySideGroup, homeServiceGroup);

            SideHudPanelLayout shopLayout = ReadObject<SideHudPanelLayout>(ownerSerialized, "m_ShopSideLayout");
            if (shopLayout != null)
            {
                Undo.RegisterFullObjectHierarchyUndo(shopLayout.gameObject, "ショップページを保存形式へ変換");
                Undo.SetTransformParent(shopLayout.PageRoot, dialog.ShopPage, "ショップページをOAS HUDへ移動");
                Stretch(shopLayout.PageRoot);
                UnpackPrefabInstancesWithin(shopLayout.PageRoot);
                NormalizeShopRowTemplate(shopLayout);
                shopLayout.EditorBuildSavedShopPresentation(font, owner.CurrentLanguage);
                DisableLegacyPresentation(shopLayout.gameObject);
                if (shopLayout.Panel != null) Stretch(shopLayout.Panel);
                shopLayout.ApplySavedViewportLayout(false);
                if (shopLayout.CloseButton != null) shopLayout.CloseButton.SetActive(false);
                AssignObject(ownerSerialized, "m_ShopHudPanelHost", dialog.ShopPage);
            }

            ShopDetailHud shopDetail = BuildShopDetailHud(ownerSerialized, shopLayout, font);
            BalanceHud balance = BuildBalanceHud(ownerSerialized, common, font);
            if (balance.Root != null) DisableLegacyPresentation(balance.Root.gameObject);
            ReparentNotifications(ownerSerialized, common);

            responsive.EditorAssign(
                common,
                dialog.Outer,
                serviceRoot,
                slider != null ? slider.transform as RectTransform : null,
                minimap != null ? minimap.transform as RectTransform : null,
                balance.Root,
                buildView.PanelLayout,
                buildView.HeaderLayout,
                buildView.TabsLayout,
                buildView.FiltersLayout,
                buildView.ListLayout,
                buildView.DetailLayout,
                buildView.FooterLayout);
            // 再生成でも既存の保存済みプロファイルに旧寸法を残さない。
            foreach (var kind in new[] { OasResponsiveLayoutManager.EditorDensityProfile.Normal,
                         OasResponsiveLayoutManager.EditorDensityProfile.Compact })
            {
                var profile = responsive.EditorGetProfile(kind);
                profile.SliderMaxWidth = 480f;
                profile.SliderHeight = 170f;
            }
            EditorUtility.SetDirty(responsive);
            dialog.Controller.EditorAssign(
                dialog.Outer,
                dialog.Viewport,
                dialog.Strip,
                dialog.ShopPage,
                dialog.BuildPage,
                dialog.ShopGroup,
                dialog.BuildGroup,
                dialog.ShopTab,
                dialog.BuildTab,
                dialog.Close,
                dialog.ShopTabLabel,
                dialog.BuildTabLabel);
            view.EditorAssign(
                hudGroup,
                responsive,
                dialog.Controller,
                top.LocationRoot,
                top.Location,
                top.Oas,
                top.Menu,
                top.Photo,
                top.Camera,
                top.MenuLabel,
                top.PhotoLabel,
                top.CameraLabel,
                buildView,
                shopLayout,
                slider,
                minimap,
                serviceRoot);
            view.EditorAssignBalanceLabels(balance.Caption, balance.Currency);
            CanvasGroup balanceGroup = ReadObject<CanvasGroup>(ownerSerialized, "m_ChipsHudCanvasGroup");
            TMP_Text commonNotification = ReadObject<TMP_Text>(ownerSerialized, "Fixed.NotificationText");
            CanvasGroup npcNotification = ReadObject<CanvasGroup>(ownerSerialized, "Fixed.NpcSpawnNotificationCG");
            var conditionalRoots = new[]
            {
                giftRoot,
                travelButton != null ? travelButton.gameObject : null,
                commonNotification != null ? commonNotification.gameObject : null,
                npcNotification != null ? npcNotification.gameObject : null,
            };
            view.EditorAssignPreviewRoots(new[]
            {
                top.LocationRoot.gameObject,
                top.Menu.gameObject,
                top.Photo.gameObject,
                top.Camera.gameObject,
                balanceGroup != null ? balanceGroup.gameObject : null,
                serviceRoot.gameObject,
                slider != null ? slider.gameObject : null,
                minimap != null ? minimap.gameObject : null,
                conditionalRoots[0], conditionalRoots[1], conditionalRoots[2], conditionalRoots[3],
            }, conditionalRoots);
            AssignObject(ownerSerialized, "m_OasGameHudView", view);
            AssignObject(ownerSerialized, "m_ShopHudRarityText", shopDetail.Rarity);
            AssignObject(ownerSerialized, "m_ShopHudPurchaseStatusText", shopDetail.Status);
            AssignObject(ownerSerialized, "m_ShopHudSelectedLabel", shopDetail.Selected);
            AssignObject(ownerSerialized, "m_ShopHudDetailIcon", shopDetail.Icon);
            ownerSerialized.ApplyModifiedProperties();

            SetLayerRecursively(root, owner.HomeSceneParent.gameObject.layer);
            modalLayer.SetAsLastSibling();
            ApplyPersistentFonts(root, font, headingFont);
            ApplyPersistentFont(balance.Caption, font);
            ApplyPersistentFont(balance.Currency, headingFont);
            ApplyPersistentFont(ReadObject<TMP_Text>(ownerSerialized, "m_ChipsHeldTMP"), headingFont);
            responsive.ApplyLayoutNow();
            view.ApplyEditorPreview();
            EditorUtility.SetDirty(owner);
            EditorUtility.SetDirty(view);
            Undo.CollapseUndoOperations(undoGroup);
            Selection.activeGameObject = root.gameObject;
            Debug.Log("[OAS HUD] Hierarchyと参照を構築しました。Prefab/Sceneはまだ保存していません。", root);
        }

        [MenuItem("Tools/OAS Editable HUD/2. Save Prefab And Connect (No Scene Save)")]
        public static void SavePrefabAssetAndConnectCurrentHierarchy()
        {
            ThrowIfPlaying();
            UIcanvasCtrl owner = Object.FindAnyObjectByType<UIcanvasCtrl>(FindObjectsInactive.Include);
            RectTransform root = owner != null && owner.HomeSceneParent != null
                ? owner.HomeSceneParent.Find(RootName) as RectTransform
                : null;
            if (root == null)
                throw new InvalidOperationException("先にBuildOrRefreshInOpenHomeSceneを実行してください。");

            UnpackPrefabInstancesWithin(root);
            List<ExternalReference> externalReferences = CaptureAndClearExternalReferences(root);
            try
            {
                GameObject saved = PrefabUtility.SaveAsPrefabAssetAndConnect(
                    root.gameObject, PrefabPath, InteractionMode.UserAction);
                if (saved == null)
                    throw new InvalidOperationException("OasGameHud.prefabの保存に失敗しました。");
            }
            finally
            {
                RestoreExternalReferences(externalReferences);
            }

            EditorUtility.SetDirty(root.gameObject);
            Debug.Log("[OAS HUD] Prefabを保存してScene instanceへ接続しました。Sceneは保存していません。", root);
        }

        static TopHud BuildTopHud(RectTransform parent, TMP_FontAsset font)
        {
            RectTransform locationRoot = EnsureRect(parent, "LocationHud");
            SetRect(locationRoot, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -36f), new Vector2(284f, 47f), new Vector2(0.5f, 0.5f));
            OasRoundedGraphic locationSurface = OasHudTheme.AddSurface(locationRoot.gameObject, OasHudTheme.Panel, 3f, 1f);
            locationSurface.raycastTarget = false;
            TMP_Text oas = EnsureText(locationRoot, "OasLabel", "OAS", 11f,
                TextAlignmentOptions.Center, OasHudTheme.Action, font);
            SetOffsets(oas.rectTransform, Vector2.zero, new Vector2(0.2f, 1f),
                new Vector2(8f, 8f), new Vector2(-4f, -8f));
            TMP_Text location = EnsureText(locationRoot, "CurrentLocation", "ホーム惑星", 17f,
                TextAlignmentOptions.MidlineLeft, OasHudTheme.Body, font);
            SetOffsets(location.rectTransform, new Vector2(0.2f, 0f), Vector2.one,
                new Vector2(7f, 5f), new Vector2(-12f, -5f));

            Button menu = EnsureButton(parent, "MenuButton", "≡", font, out TMP_Text menuLabel);
            Button photo = EnsureButton(parent, "PhotoButton", string.Empty, font, out TMP_Text photoLabel);
            Button camera = EnsureButton(parent, "CameraButton", string.Empty, font, out TMP_Text cameraLabel);
            SetRect(menu.transform as RectTransform, Vector2.one, Vector2.one,
                new Vector2(-36f, -36f), new Vector2(46f, 46f), Vector2.one);
            SetRect(photo.transform as RectTransform, Vector2.one, Vector2.one,
                new Vector2(-90f, -36f), new Vector2(46f, 46f), Vector2.one);
            SetRect(camera.transform as RectTransform, Vector2.one, Vector2.one,
                new Vector2(-144f, -36f), new Vector2(46f, 46f), Vector2.one);
            OasHudTheme.AddCameraGlyph(photo.transform, false);
            OasHudTheme.AddCameraGlyph(camera.transform, true);
            menu.onClick.RemoveAllListeners();
            photo.onClick.RemoveAllListeners();
            camera.onClick.RemoveAllListeners();
            return new TopHud(locationRoot, location, oas, menu, photo, camera,
                menuLabel, photoLabel, cameraLabel);
        }

        static string ResolveServiceTitle(LocalizationLanguage language, bool staff) => (language, staff) switch
        {
            (LocalizationLanguage.EN, false) => "SHOP SHUTTLE",
            (LocalizationLanguage.CN, false) => "商店班车",
            (LocalizationLanguage.RU, false) => "МАГАЗИН-ШАТТЛ",
            (LocalizationLanguage.KO, false) => "상점 셔틀",
            (_, false) => "ショップ便",
            (LocalizationLanguage.EN, true) => "STAFF ROOM",
            (LocalizationLanguage.CN, true) => "员工室",
            (LocalizationLanguage.RU, true) => "КОМНАТА ПЕРСОНАЛА",
            (LocalizationLanguage.KO, true) => "스태프 룸",
            _ => "スタッフルーム",
        };

        static string ResolveServicePreviewStatus(LocalizationLanguage language, bool staff) => (language, staff) switch
        {
            (LocalizationLanguage.EN, false) => "RESTOCK SCHEDULE PENDING",
            (LocalizationLanguage.CN, false) => "正在读取更新时间",
            (LocalizationLanguage.RU, false) => "РАСПИСАНИЕ ЗАГРУЖАЕТСЯ",
            (LocalizationLanguage.KO, false) => "갱신 일정 확인 중",
            (_, false) => "更新予定を確認中",
            (LocalizationLanguage.EN, true) => "0 ACTIVE STAFF",
            (LocalizationLanguage.CN, true) => "0 名员工工作中",
            (LocalizationLanguage.RU, true) => "РАБОТАЮТ: 0",
            (LocalizationLanguage.KO, true) => "직원 0명 근무 중",
            _ => "0名がシフト中",
        };

        static string ResolveMultiplayerTitle(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "MULTIPLAYER",
            LocalizationLanguage.CN => "多人游戏",
            LocalizationLanguage.RU => "СЕТЕВАЯ ИГРА",
            LocalizationLanguage.KO => "멀티플레이",
            _ => "マルチプレイ",
        };

        static string ResolveMultiplayerPreviewStatus(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "VIEW SESSION MEMBERS",
            LocalizationLanguage.CN => "查看会话成员",
            LocalizationLanguage.RU => "УЧАСТНИКИ СЕССИИ",
            LocalizationLanguage.KO => "세션 참가자 보기",
            _ => "参加者一覧を開く",
        };

        static DialogueHud BuildCatalogueDialog(RectTransform parent, TMP_FontAsset font)
        {
            RectTransform outer = EnsureRect(parent, "ShopBuildDialog");
            SetRect(outer, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(32f, -83f), new Vector2(810f, 961f), new Vector2(0f, 1f));
            OasHudTheme.AddSurface(outer.gameObject, OasHudTheme.Panel, 9f, 1f);
            OasShopBuildDialog controller = EnsureComponent<OasShopBuildDialog>(outer.gameObject);

            RectTransform fixedHeader = EnsureRect(outer, "FixedHeader");
            SetOffsets(fixedHeader, new Vector2(0f, 1f), Vector2.one,
                new Vector2(20f, -64f), new Vector2(-20f, -12f));
            Button shopTab = EnsureButton(fixedHeader, "ShopTab", "SHOP", font, out TMP_Text shopTabLabel);
            Button buildTab = EnsureButton(fixedHeader, "BuildTab", "BUILD", font, out TMP_Text buildTabLabel);
            Button close = EnsureButton(fixedHeader, "Close", "×", font, out TMP_Text closeLabel);
            shopTab.transition = Selectable.Transition.None;
            buildTab.transition = Selectable.Transition.None;
            SetOffsets(shopTab.transform as RectTransform, Vector2.zero, new Vector2(0.24f, 1f),
                Vector2.zero, new Vector2(-5f, 0f));
            SetOffsets(buildTab.transform as RectTransform, new Vector2(0.24f, 0f), new Vector2(0.48f, 1f),
                new Vector2(5f, 0f), Vector2.zero);
            SetOffsets(close.transform as RectTransform, new Vector2(1f, 0f), Vector2.one,
                new Vector2(-46f, 2f), Vector2.zero);
            closeLabel.fontSize = 20f;
            shopTab.onClick.RemoveAllListeners();
            buildTab.onClick.RemoveAllListeners();
            close.onClick.RemoveAllListeners();

            RectTransform viewport = EnsureRect(outer, "PageViewport");
            SetOffsets(viewport, Vector2.zero, Vector2.one,
                new Vector2(0f, 10f), new Vector2(0f, -74f));
            Image maskGraphic = EnsureComponent<Image>(viewport.gameObject);
            maskGraphic.color = Color.white;
            maskGraphic.raycastTarget = false;
            Mask mask = EnsureComponent<Mask>(viewport.gameObject);
            mask.showMaskGraphic = false;

            RectTransform strip = EnsureRect(viewport, "PageStrip");
            strip.anchorMin = strip.anchorMax = Vector2.zero;
            strip.pivot = Vector2.zero;
            strip.anchoredPosition = Vector2.zero;
            RectTransform shopPage = EnsureRect(strip, "ShopPage");
            RectTransform buildPage = EnsureRect(strip, "BuildPage");
            CanvasGroup shopGroup = EnsureComponent<CanvasGroup>(shopPage.gameObject);
            CanvasGroup buildGroup = EnsureComponent<CanvasGroup>(buildPage.gameObject);
            return new DialogueHud(outer, viewport, strip, shopPage, buildPage,
                shopGroup, buildGroup, shopTab, buildTab, close,
                shopTabLabel, buildTabLabel, controller);
        }

        static ShopDetailHud BuildShopDetailHud(SerializedObject owner, SideHudPanelLayout layout, TMP_FontAsset font)
        {
            if (layout == null || layout.Details == null) return default;
            RectTransform details = layout.Details;
            Image icon = EnsureImage(details, "InventoryHudDetailIcon", Color.white);
            icon.preserveAspect = true;
            TMP_Text selected = EnsureText(details, "InventoryHudSelectedLabel", string.Empty, 10f,
                TextAlignmentOptions.TopLeft, OasHudTheme.Muted, font);
            TMP_Text rarity = EnsureText(details, "InventoryHudRarity", string.Empty, 12f,
                TextAlignmentOptions.TopLeft, OasHudTheme.Action, font);
            TMP_Text status = EnsureText(details, "InventoryHudPurchaseStatus", string.Empty, 13f,
                TextAlignmentOptions.MidlineLeft, OasHudTheme.Negative, font);
            layout.ApplySavedViewportLayout(false);
            return new ShopDetailHud(rarity, status, selected, icon);
        }

        static BalanceHud BuildBalanceHud(SerializedObject owner, RectTransform common, TMP_FontAsset font)
        {
            CanvasGroup group = ReadObject<CanvasGroup>(owner, "m_ChipsHudCanvasGroup");
            if (group == null) return default;
            RectTransform root = group.transform as RectTransform;
            Undo.SetTransformParent(root, common, "所持チップHUDをOAS HUDへ移動");
            UnpackPrefabInstancesWithin(root);
            RestoreBalanceChildren(root);
            SetRect(root, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(36f, -36f), new Vector2(300f, 88f), new Vector2(0f, 1f));
            OasRoundedGraphic surface = OasHudTheme.AddSurface(root.gameObject, OasHudTheme.Panel, 3f, 1f);
            surface.raycastTarget = false;
            TMP_Text held = ReadObject<TMP_Text>(owner, "m_ChipsHeldTMP");
            TMP_Text caption = EnsureText(root, "OasBalanceCaption", "所持チップ", 11f,
                TextAlignmentOptions.TopLeft, OasHudTheme.Muted, font);
            TMP_Text currency = EnsureText(root, "OasBalanceCurrency", "SC", 12f,
                TextAlignmentOptions.BottomRight, OasHudTheme.Action, font);
            SetOffsets(caption.rectTransform, Vector2.zero, Vector2.one,
                new Vector2(14f, 45f), new Vector2(-14f, -7f));
            if (held != null)
            {
                held.gameObject.SetActive(true);
                held.fontSize = 30f;
                held.color = OasHudTheme.Body;
                held.alignment = TextAlignmentOptions.BottomRight;
                held.textWrappingMode = TextWrappingModes.NoWrap;
                held.overflowMode = TextOverflowModes.Overflow;
                SetOffsets(held.rectTransform, Vector2.zero, Vector2.one,
                    new Vector2(14f, 7f), new Vector2(-48f, -30f));
            }
            SetOffsets(currency.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-44f, 7f), new Vector2(-14f, 31f));

            foreach (Graphic graphic in root.GetComponentsInChildren<Graphic>(true))
            {
                if (graphic == null || graphic == surface || graphic == held ||
                    graphic == caption || graphic == currency)
                    continue;
                graphic.enabled = false;
                bool containsSavedText =
                    (held != null && held.transform.IsChildOf(graphic.transform)) ||
                    caption.transform.IsChildOf(graphic.transform) ||
                    currency.transform.IsChildOf(graphic.transform);
                if (graphic.gameObject != root.gameObject && !containsSavedText)
                    graphic.gameObject.SetActive(false);
            }
            return new BalanceHud(root, caption, currency);
        }

        static void RestoreBalanceChildren(RectTransform root)
        {
            Transform visuals = root.Find("ContextBalanceVisuals");
            if (visuals == null) return;
            // プレビューでまとめた子を元へ戻し、既存のラベルや面を重複生成させない。
            while (visuals.childCount > 0)
                Undo.SetTransformParent(visuals.GetChild(0), root, "残高UIの編集用階層を戻す");
            Undo.DestroyObjectImmediate(visuals.gameObject);
        }

        static void ReparentNotifications(SerializedObject owner, RectTransform common)
        {
            TMP_Text commonText = ReadObject<TMP_Text>(owner, "Fixed.NotificationText");
            if (commonText != null)
            {
                Undo.SetTransformParent(commonText.transform, common, "共通通知をOAS HUDへ移動");
                UnpackPrefabInstancesWithin(commonText.rectTransform);
                SetRect(commonText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f),
                    new Vector2(-36f, 309f), new Vector2(460f, 76f), new Vector2(1f, 0f));
            }

            CanvasGroup npc = ReadObject<CanvasGroup>(owner, "Fixed.NpcSpawnNotificationCG");
            if (npc == null) return;
            RectTransform npcRect = npc.transform as RectTransform;
            Undo.SetTransformParent(npcRect, common, "NPC通知をOAS HUDへ移動");
            UnpackPrefabInstancesWithin(npcRect);
            SetRect(npcRect, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-36f, 309f), new Vector2(460f, 76f), new Vector2(1f, 0f));
            OasRoundedGraphic surface = OasHudTheme.AddSurface(npc.gameObject, OasHudTheme.Panel, 2f, 1f);
            surface.raycastTarget = false;
        }

        static void SetBuildPageLocalChromeVisible(BuildInventoryHudView view, bool visible)
        {
            if (view == null || view.BuildPanel == null) return;
            Transform tabs = view.BuildPanel.Find("CatalogueTabs");
            Transform close = view.BuildPanel.Find("Header/Close");
            if (tabs != null) tabs.gameObject.SetActive(visible);
            if (close != null) close.gameObject.SetActive(visible);
        }

        static void DisableLegacyPresentation(GameObject root)
        {
            if (root == null) return;
            UiDistortionTarget[] distortionTargets = root.GetComponentsInChildren<UiDistortionTarget>(true);
            for (int i = 0; i < distortionTargets.Length; i++)
            {
                Undo.RecordObject(distortionTargets[i], "旧UI歪みを無効化");
                distortionTargets[i].enabled = false;
            }
            RetroGrimeFlicker[] grimeFlickers = root.GetComponentsInChildren<RetroGrimeFlicker>(true);
            for (int i = 0; i < grimeFlickers.Length; i++)
            {
                Undo.RecordObject(grimeFlickers[i], "旧UI汚れ演出を無効化");
                grimeFlickers[i].enabled = false;
            }
        }

        static void DestroySavedChild(RectTransform parent, string childName)
        {
            Transform child = parent != null ? parent.Find(childName) : null;
            if (child != null) Undo.DestroyObjectImmediate(child.gameObject);
        }

        static void UnpackPrefabInstancesWithin(RectTransform root)
        {
            if (root == null) return;
            while (true)
            {
                Transform[] descendants = root.GetComponentsInChildren<Transform>(true);
                GameObject instanceRoot = null;
                for (int i = 0; i < descendants.Length; i++)
                {
                    GameObject candidate = descendants[i].gameObject;
                    if (!PrefabUtility.IsAnyPrefabInstanceRoot(candidate)) continue;
                    instanceRoot = candidate;
                    break;
                }
                if (instanceRoot == null) return;
                PrefabUtility.UnpackPrefabInstance(instanceRoot,
                    PrefabUnpackMode.Completely, InteractionMode.UserAction);
            }
        }

        static void NormalizeShopRowTemplate(SideHudPanelLayout layout)
        {
            if (layout == null || layout.ListContent == null)
                throw new InvalidOperationException("Shopの商品行Content参照がありません。");

            ShopIconCtrl[] sourceRows = layout.ListContent.GetComponentsInChildren<ShopIconCtrl>(true);
            if (sourceRows.Length == 0)
                throw new InvalidOperationException("移行元となるShop商品行がありません。");

            var rowRoots = new List<GameObject>();
            for (int i = 0; i < sourceRows.Length; i++)
            {
                GameObject rowRoot = sourceRows[i].gameObject;
                if (!rowRoots.Contains(rowRoot)) rowRoots.Add(rowRoot);
            }

            ShopIconCtrl template = null;
            int templateScore = -1;
            for (int i = 0; i < rowRoots.Count; i++)
            {
                GameObject rowRoot = rowRoots[i];
                ShopIconCtrl[] duplicates = rowRoot.GetComponents<ShopIconCtrl>();
                ShopIconCtrl keeper = SelectBestShopRowComponent(duplicates);
                if (keeper == null) continue;

                for (int j = 0; j < duplicates.Length; j++)
                    keeper.EditorMergeMissingReferencesFrom(duplicates[j]);
                keeper.EditorResolveSavedReferences();
                if (!keeper.EditorHasRequiredRowReferences(out string missing))
                    throw new InvalidOperationException(
                        $"Shop商品行 '{rowRoot.name}' の保存参照が不足しています: {missing}");

                for (int j = 0; j < duplicates.Length; j++)
                {
                    ShopIconCtrl duplicate = duplicates[j];
                    if (duplicate == null || duplicate == keeper) continue;
                    ReplaceObjectReferences(layout.PageRoot, duplicate, keeper);
                    Undo.DestroyObjectImmediate(duplicate);
                }

                NormalizeRowEventTrigger(layout.PageRoot, rowRoot, keeper);
                if (keeper.EditorReferenceScore <= templateScore) continue;
                template = keeper;
                templateScore = keeper.EditorReferenceScore;
            }

            if (template == null)
                throw new InvalidOperationException("ShopRowTemplateへ移行できる商品行がありません。");

            for (int i = 0; i < rowRoots.Count; i++)
            {
                GameObject rowRoot = rowRoots[i];
                if (rowRoot == null || rowRoot == template.gameObject) continue;
                if (rowRoot.TryGetComponent(out ShopIconCtrl row))
                    ReplaceObjectReferences(layout.PageRoot, row, template);
                Undo.DestroyObjectImmediate(rowRoot);
            }

            layout.EditorAdoptShopRowTemplate(template);
            EditorUtility.SetDirty(layout);
            EditorUtility.SetDirty(template);
        }

        static ShopIconCtrl SelectBestShopRowComponent(ShopIconCtrl[] components)
        {
            ShopIconCtrl best = null;
            int bestScore = -1;
            for (int i = 0; i < components.Length; i++)
            {
                ShopIconCtrl candidate = components[i];
                if (candidate == null || candidate.EditorReferenceScore <= bestScore) continue;
                best = candidate;
                bestScore = candidate.EditorReferenceScore;
            }
            return best;
        }

        static void NormalizeRowEventTrigger(RectTransform referenceRoot, GameObject rowRoot, ShopIconCtrl keeper)
        {
            EventTrigger[] triggers = rowRoot.GetComponents<EventTrigger>();
            EventTrigger retained = null;
            int retainedEntries = -1;
            for (int i = 0; i < triggers.Length; i++)
            {
                EventTrigger trigger = triggers[i];
                int entryCount = trigger != null && trigger.triggers != null ? trigger.triggers.Count : 0;
                if (entryCount <= retainedEntries) continue;
                retained = trigger;
                retainedEntries = entryCount;
            }
            if (retained == null)
            {
                retained = Undo.AddComponent<EventTrigger>(rowRoot);
                retained.triggers = new List<EventTrigger.Entry>();
            }

            for (int i = 0; i < triggers.Length; i++)
            {
                EventTrigger duplicate = triggers[i];
                if (duplicate == null || duplicate == retained) continue;
                ReplaceObjectReferences(referenceRoot, duplicate, retained);
                Undo.DestroyObjectImmediate(duplicate);
            }

            retained.triggers = new List<EventTrigger.Entry>();
            var entry = new EventTrigger.Entry
            {
                eventID = EventTriggerType.PointerClick,
                callback = new EventTrigger.TriggerEvent(),
            };
            UnityAction<BaseEventData> select = keeper.SelectIconFromPointer;
            UnityEventTools.AddPersistentListener(entry.callback, select);
            retained.triggers.Add(entry);
            EditorUtility.SetDirty(retained);
        }

        static void ReplaceObjectReferences(RectTransform root, Object source, Object replacement)
        {
            if (root == null || source == null || replacement == null || source == replacement) return;
            Component[] components = root.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                Component component = components[i];
                if (component == null || component is Transform || component == source) continue;
                SerializedObject serialized = new SerializedObject(component);
                SerializedProperty property = serialized.GetIterator();
                bool changed = false;
                while (property.Next(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference ||
                        property.objectReferenceValue != source)
                        continue;
                    property.objectReferenceValue = replacement;
                    changed = true;
                }
                if (!changed) continue;
                serialized.ApplyModifiedProperties();
                EditorUtility.SetDirty(component);
            }
        }

        static void SetBottomSliderRect(RectTransform rect)
        {
            if (rect == null) return;
            SetRect(rect, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 114f), new Vector2(480f, 170f), new Vector2(0.5f, 0.5f));
            rect.localScale = Vector3.one;
        }

        static void SetBottomLeftRect(RectTransform rect)
        {
            if (rect == null) return;
            SetRect(rect, Vector2.zero, Vector2.zero,
                new Vector2(36f, 49f), new Vector2(461f, 244f), Vector2.zero);
            rect.localScale = Vector3.one;
        }

        static MinimapHud FindHomeMinimap(RectTransform home)
        {
            MinimapHud[] all = Object.FindObjectsByType<MinimapHud>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
                if (all[i] != null && all[i].transform.IsChildOf(home)) return all[i];
            return all.Length > 0 ? all[0] : null;
        }

        static List<ExternalReference> CaptureAndClearExternalReferences(RectTransform root)
        {
            var result = new List<ExternalReference>();
            Component[] components = root.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                Component component = components[i];
                if (component == null || component is Transform) continue;
                SerializedObject serialized = new SerializedObject(component);
                SerializedProperty property = serialized.GetIterator();
                while (property.Next(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    Object value = property.objectReferenceValue;
                    if (value == null || EditorUtility.IsPersistent(value)) continue;
                    Transform referenced = value is GameObject go
                        ? go.transform
                        : value is Component referencedComponent ? referencedComponent.transform : null;
                    if (referenced != null && (referenced == root || referenced.IsChildOf(root))) continue;
                    result.Add(new ExternalReference(component, property.propertyPath, value));
                    property.objectReferenceValue = null;
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            return result;
        }

        static void RestoreExternalReferences(List<ExternalReference> references)
        {
            for (int i = 0; i < references.Count; i++)
            {
                ExternalReference entry = references[i];
                if (entry.Component == null) continue;
                SerializedObject serialized = new SerializedObject(entry.Component);
                SerializedProperty property = serialized.FindProperty(entry.PropertyPath);
                if (property == null) continue;
                property.objectReferenceValue = entry.Value;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(entry.Component);
            }
        }

        static RectTransform EnsureRect(Transform parent, string name)
        {
            Transform existing = parent.Find(name);
            if (existing is RectTransform rect) return rect;
            return CreateRect(parent, name);
        }

        static RectTransform CreateRect(Transform parent, string name)
        {
            var gameObject = new GameObject(name, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(gameObject, $"{name}を作成");
            RectTransform rect = (RectTransform)gameObject.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        static T EnsureComponent<T>(GameObject target) where T : Component
        {
            if (target.TryGetComponent(out T existing)) return existing;
            return Undo.AddComponent<T>(target);
        }

        static TMP_Text EnsureText(Transform parent, string name, string value, float size,
            TextAlignmentOptions alignment, Color color, TMP_FontAsset font)
        {
            RectTransform rect = EnsureRect(parent, name);
            TextMeshProUGUI text = EnsureComponent<TextMeshProUGUI>(rect.gameObject);
            text.text = value;
            text.fontSize = size;
            text.alignment = alignment;
            text.color = color;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            if (font != null) text.font = font;
            return text;
        }

        static Button EnsureButton(Transform parent, string name, string labelValue,
            TMP_FontAsset font, out TMP_Text label)
        {
            RectTransform rect = EnsureRect(parent, name);
            OasRoundedGraphic surface = OasHudTheme.AddSurface(rect.gameObject, OasHudTheme.Card, 5f, 1f);
            Button button = EnsureComponent<Button>(rect.gameObject);
            button.targetGraphic = surface;
            button.transition = Selectable.Transition.ColorTint;
            label = EnsureText(rect, "Label", labelValue, 16f,
                TextAlignmentOptions.Center, OasHudTheme.Body, font);
            Stretch(label.rectTransform);
            return button;
        }

        static Image EnsureImage(Transform parent, string name, Color color)
        {
            RectTransform rect = EnsureRect(parent, name);
            Image image = EnsureComponent<Image>(rect.gameObject);
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        static void Stretch(RectTransform rect)
        {
            if (rect == null) return;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        static void SetOffsets(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 offsetMin, Vector2 offsetMax)
        {
            if (rect == null) return;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            rect.localScale = Vector3.one;
        }

        static void SetRect(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 position, Vector2 size, Vector2 pivot)
        {
            if (rect == null) return;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            rect.localRotation = Quaternion.identity;
            rect.localScale = Vector3.one;
        }

        static T ReadObject<T>(SerializedObject serialized, string path) where T : Object
        {
            return serialized.FindProperty(path)?.objectReferenceValue as T;
        }

        static void AssignObject(SerializedObject serialized, string path, Object value)
        {
            SerializedProperty property = serialized.FindProperty(path);
            if (property == null)
                throw new InvalidOperationException($"UIcanvasCtrlのSerializedPropertyが見つかりません: {path}");
            property.objectReferenceValue = value;
        }

        static void ReplaceArrayObject(SerializedObject serialized, string path, Object previous, Object replacement)
        {
            if (previous == null || replacement == null || previous == replacement) return;
            SerializedProperty array = serialized.FindProperty(path);
            if (array == null || !array.isArray) return;
            for (int i = 0; i < array.arraySize; i++)
            {
                SerializedProperty element = array.GetArrayElementAtIndex(i);
                if (element.objectReferenceValue == previous)
                    element.objectReferenceValue = replacement;
            }
        }

        static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            for (int i = 0; i < root.childCount; i++) SetLayerRecursively(root.GetChild(i), layer);
        }

        static void ApplyPersistentFonts(Transform root, TMP_FontAsset body, TMP_FontAsset heading)
        {
            if (root == null) return;
            TMP_Text[] texts = root.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                TMP_Text text = texts[i];
                string objectName = text.gameObject.name;
                bool useHeading = objectName.IndexOf("Heading", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  objectName.IndexOf("Title", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  objectName.IndexOf("Count", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  objectName.IndexOf("Price", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  objectName.IndexOf("Total", StringComparison.OrdinalIgnoreCase) >= 0;
                ApplyPersistentFont(text, useHeading ? heading : body);
            }
        }

        static void ApplyPersistentFont(TMP_Text text, TMP_FontAsset font)
        {
            if (text == null || font == null) return;
            text.font = font;
            text.fontSharedMaterial = font.material;
            EditorUtility.SetDirty(text);
        }

        static void ThrowIfPlaying()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Play中またはPlay移行中はOAS HUDを構築・保存できません。");
        }

        readonly struct ExternalReference
        {
            public readonly Component Component;
            public readonly string PropertyPath;
            public readonly Object Value;

            public ExternalReference(Component component, string propertyPath, Object value)
            {
                Component = component;
                PropertyPath = propertyPath;
                Value = value;
            }
        }

        readonly struct TopHud
        {
            public readonly RectTransform LocationRoot;
            public readonly TMP_Text Location;
            public readonly TMP_Text Oas;
            public readonly Button Menu;
            public readonly Button Photo;
            public readonly Button Camera;
            public readonly TMP_Text MenuLabel;
            public readonly TMP_Text PhotoLabel;
            public readonly TMP_Text CameraLabel;

            public TopHud(RectTransform root, TMP_Text location, TMP_Text oas,
                Button menu, Button photo, Button camera,
                TMP_Text menuLabel, TMP_Text photoLabel, TMP_Text cameraLabel)
            {
                LocationRoot = root;
                Location = location;
                Oas = oas;
                Menu = menu;
                Photo = photo;
                Camera = camera;
                MenuLabel = menuLabel;
                PhotoLabel = photoLabel;
                CameraLabel = cameraLabel;
            }
        }

        readonly struct DialogueHud
        {
            public readonly RectTransform Outer;
            public readonly RectTransform Viewport;
            public readonly RectTransform Strip;
            public readonly RectTransform ShopPage;
            public readonly RectTransform BuildPage;
            public readonly CanvasGroup ShopGroup;
            public readonly CanvasGroup BuildGroup;
            public readonly Button ShopTab;
            public readonly Button BuildTab;
            public readonly Button Close;
            public readonly TMP_Text ShopTabLabel;
            public readonly TMP_Text BuildTabLabel;
            public readonly OasShopBuildDialog Controller;

            public DialogueHud(RectTransform outer, RectTransform viewport, RectTransform strip,
                RectTransform shopPage, RectTransform buildPage, CanvasGroup shopGroup,
                CanvasGroup buildGroup, Button shopTab, Button buildTab, Button close,
                TMP_Text shopTabLabel, TMP_Text buildTabLabel, OasShopBuildDialog controller)
            {
                Outer = outer;
                Viewport = viewport;
                Strip = strip;
                ShopPage = shopPage;
                BuildPage = buildPage;
                ShopGroup = shopGroup;
                BuildGroup = buildGroup;
                ShopTab = shopTab;
                BuildTab = buildTab;
                Close = close;
                ShopTabLabel = shopTabLabel;
                BuildTabLabel = buildTabLabel;
                Controller = controller;
            }
        }

        readonly struct ShopDetailHud
        {
            public readonly TMP_Text Rarity;
            public readonly TMP_Text Status;
            public readonly TMP_Text Selected;
            public readonly Image Icon;

            public ShopDetailHud(TMP_Text rarity, TMP_Text status, TMP_Text selected, Image icon)
            {
                Rarity = rarity;
                Status = status;
                Selected = selected;
                Icon = icon;
            }
        }

        readonly struct BalanceHud
        {
            public readonly RectTransform Root;
            public readonly TMP_Text Caption;
            public readonly TMP_Text Currency;

            public BalanceHud(RectTransform root, TMP_Text caption, TMP_Text currency)
            {
                Root = root;
                Caption = caption;
                Currency = currency;
            }
        }
    }

    [CustomEditor(typeof(OasGameHudView))]
    public sealed class OasGameHudViewEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Edit Mode Preview", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("HUD")) SetPreview(OasHudPreviewMode.Hud);
                if (GUILayout.Button("SHOP")) SetPreview(OasHudPreviewMode.Shop);
                if (GUILayout.Button("BUILD")) SetPreview(OasHudPreviewMode.Build);
                if (GUILayout.Button("CONFIRM")) SetPreview(OasHudPreviewMode.Confirm);
                if (GUILayout.Button("すべてのUIをプレビュー")) OasAllUiPreviewWindow.Open();
            }
            var view = (OasGameHudView)target;
            OasResponsiveLayoutEditorUi.DrawCaptureControls(view != null ? view.LayoutManager : null);
        }

        void SetPreview(OasHudPreviewMode mode)
        {
            var view = (OasGameHudView)target;
            if (view == null || view.ShopBuildDialog == null) return;
            Undo.RecordObject(view.ShopBuildDialog, "OAS HUDプレビューを切り替え");
            view.ShopBuildDialog.SetPreviewMode(mode);
            view.ApplyEditorPreview();
            EditorUtility.SetDirty(view.ShopBuildDialog);
        }
    }
}
