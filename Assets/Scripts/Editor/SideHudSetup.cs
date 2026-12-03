using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TextImport;
using TMPro;
using SpaceCasino.UI.Minimap;
using SpaceCasino.UI.Distortion;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>既存のサービス画面を共用する左HUDを、現在のHomeSceneに配線する。</summary>
public static class SideHudSetup
{
    [MenuItem("SpaceCasino/UI/ショップ・スタッフ左HUDを設定")]
    public static void Setup()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Edit Modeで実行してください。");
        var ui = UnityEngine.Object.FindFirstObjectByType<UIcanvasCtrl>(FindObjectsInactive.Include);
        if (ui == null || ui.gameObject.scene.name != "HomeScene") throw new InvalidOperationException("HomeSceneのUIが見つかりません。");
        var so = new SerializedObject(ui);
        if (so.FindProperty("m_SideHudGroup").objectReferenceValue != null)
            throw new InvalidOperationException("左HUDは設定済みです。既存設定を保持しました。");
        Undo.RegisterFullObjectHierarchyUndo(ui.gameObject, "左HUDを設定");
        var slide = Ref<RectTransform>(so, "m_SlideUIParent");
        var shop = Ref<RectTransform>(so, "m_ShopGroup.ShopDialogueParent");
        var mining = Ref<RectTransform>(so, "m_MiningGroup.MiningDialogueParent");
        var shopButton = Ref<Button>(so, "m_GameMenu.ShopButton");
        var miningButton = Ref<Button>(so, "m_GameMenu.MiningButton");
        var hud = Rect("ServiceSideHud", slide.parent);
        var fixedUi = slide.parent.Find("FixedUI");
        if (fixedUi != null) hud.SetSiblingIndex(fixedUi.GetSiblingIndex());
        Stretch(hud);
        var group = hud.gameObject.AddComponent<CanvasGroup>();
        var host = Rect("PanelHost", hud); Stretch(host);
        var tabs = Rect("Tabs", hud); Stretch(tabs);
        var shopTab = Tab(ui, tabs, shopButton, false, 104f);
        var miningTab = Tab(ui, tabs, miningButton, true, -104f);
        var shopLayout = SetupLayout(ui, shop, false);
        var miningLayout = SetupLayout(ui, mining, true);
        so.Update();
        so.FindProperty("m_SideHudGroup").objectReferenceValue = group;
        so.FindProperty("m_SideHudPanelHost").objectReferenceValue = host;
        so.FindProperty("m_ShopHudTab").objectReferenceValue = shopTab;
        so.FindProperty("m_MiningHudTab").objectReferenceValue = miningTab;
        so.FindProperty("m_ShopSideLayout").objectReferenceValue = shopLayout;
        so.FindProperty("m_MiningSideLayout").objectReferenceValue = miningLayout;
        foreach (string field in new[] { "m_GlobalUiToggleTargets", "m_CasinoPlanetHideTargets" })
        {
            var array = so.FindProperty(field);
            int index = array.arraySize++;
            array.GetArrayElementAtIndex(index).objectReferenceValue = group;
        }
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(ui);
        EditorSceneManager.MarkSceneDirty(ui.gameObject.scene);
        Debug.Log("ショップ・スタッフルームの左HUD設定が完了しました。");
    }

    [MenuItem("SpaceCasino/UI/マルチプレイ左HUDを設定")]
    public static void SetupMultiplayer()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Edit Modeで実行してください。");
        var ui = UnityEngine.Object.FindFirstObjectByType<UIcanvasCtrl>(FindObjectsInactive.Include);
        if (ui == null || ui.gameObject.scene.name != "HomeScene")
            throw new InvalidOperationException("HomeSceneのUIが見つかりません。");

        var so = new SerializedObject(ui);
        if (so.FindProperty("m_MultiplayerHudGroup").objectReferenceValue != null)
            throw new InvalidOperationException("マルチプレイ左HUDは設定済みです。既存設定を保持しました。");

        CanvasGroup sessionHud = Ref<CanvasGroup>(so, "m_SessionHudCanvasGroup");
        if (sessionHud == null)
            throw new InvalidOperationException("既存SessionHudが未配線です。既存操作を再利用できないため中止しました。");
        CanvasGroup sideHud = Ref<CanvasGroup>(so, "m_SideHudGroup");
        if (sideHud == null)
            throw new InvalidOperationException("先に「ショップ・スタッフ左HUDを設定」を実行してください。");

        Undo.RegisterFullObjectHierarchyUndo(ui.gameObject, "マルチプレイ左HUDを設定");
        RectTransform slide = Ref<RectTransform>(so, "m_SlideUIParent");
        if (slide == null || slide.parent == null)
            throw new InvalidOperationException("SlideUIParentの親が見つかりません。");

        Dictionary<string, TextDataSO> texts = CreateMultiplayerTextAssets();
        AppendMultiplayerCsvRows(texts);

        RectTransform tabRoot = Rect("MultiplayerSideHud", slide.parent);
        Stretch(tabRoot);
        CanvasGroup tabGroup = tabRoot.gameObject.AddComponent<CanvasGroup>();
        tabGroup.alpha = 0f;
        tabGroup.interactable = false;
        tabGroup.blocksRaycasts = false;
        Button sourceButton = Ref<Button>(so, "m_GameMenu.ShopButton");
        SideHudTab tab = Tab(ui, tabRoot, sourceButton, false, 312f);
        tab.name = "MultiplayerTab";
        tab.Multiplayer = true;
        ConfigureMultilingualLabel(ui, tab.GetComponentInChildren<TMP_Text>(true), texts["MultiplayerHud_Tab"]);

        RectTransform dialogRoot = Rect("MultiplayerDialog", slide.parent);
        Stretch(dialogRoot);
        CanvasGroup dialogGroup = dialogRoot.gameObject.AddComponent<CanvasGroup>();
        dialogGroup.alpha = 0f;
        dialogGroup.interactable = false;
        dialogGroup.blocksRaycasts = false;

        RectTransform panel = sessionHud.transform as RectTransform;
        panel.SetParent(dialogRoot, false);
        panel.anchorMin = panel.anchorMax = new Vector2(0f, 0.5f);
        panel.pivot = new Vector2(0f, 0.5f);
        panel.anchoredPosition = new Vector2(-624f, 0f);
        panel.sizeDelta = new Vector2(620f, 780f);
        if (!panel.TryGetComponent<Image>(out var panelImage)) panelImage = panel.gameObject.AddComponent<Image>();
        panelImage.color = new Color(0.055f, 0.043f, 0.026f, 0.98f);
        panelImage.raycastTarget = true;
        if (!panel.TryGetComponent<Outline>(out var panelOutline)) panelOutline = panel.gameObject.AddComponent<Outline>();
        panelOutline.effectColor = new Color(1f, 0.706f, 0.369f, 0.72f);
        panelOutline.effectDistance = new Vector2(2f, -2f);

        TMP_Text oldMemberText = Ref<TMP_Text>(so, "m_SessionMemberListText");
        TMP_FontAsset font = oldMemberText != null ? oldMemberText.font : null;
        if (oldMemberText != null) oldMemberText.gameObject.SetActive(false);

        TMP_Text title = CreateText("Title", panel, font, 30f, TextAlignmentOptions.MidlineLeft);
        Box(title.rectTransform, Vector2.up, Vector2.up, 24f, -18f, 520f, 50f);
        title.color = new Color(1f, 0.706f, 0.369f);
        ConfigureMultilingualLabel(ui, title, texts["MultiplayerHud_Title"]);

        RectTransform viewport = Rect("MemberViewport", panel);
        Box(viewport, Vector2.up, Vector2.up, 24f, -82f, 572f, 490f);
        MaskViewport(viewport);
        RectTransform content = Rect("Content", viewport);
        content.anchorMin = Vector2.up;
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1f);
        content.sizeDelta = new Vector2(0f, 624f);
        var vertical = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vertical.spacing = 6f;
        vertical.padding = new RectOffset(4, 4, 4, 4);
        vertical.childControlWidth = true;
        vertical.childControlHeight = true;
        vertical.childForceExpandWidth = true;
        vertical.childForceExpandHeight = false;
        var scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        ConfigureScroll(scroll);
        var contentFitter = content.gameObject.AddComponent<ContentSizeFitter>();
        contentFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var rows = new UIcanvasCtrl.MultiplayerMemberRow[SpaceCasino.Network.MultiplayerPlayerPalette.Capacity];
        for (int i = 0; i < rows.Length; i++)
            rows[i] = CreateMemberRow(content, font, i);

        Button invite = Ref<Button>(so, "m_SessionInviteButton");
        Button leave = Ref<Button>(so, "m_SessionLeaveButton");
        Button follow = Ref<Button>(so, "m_SessionFollowButton");
        ConfigureSessionButton(ui, invite, panel, -145f, 42f, 270f, texts["MultiplayerHud_Invite"]);
        ConfigureSessionButton(ui, leave, panel, 145f, 42f, 270f, texts["MultiplayerHud_Leave"]);
        ConfigureSessionButton(ui, follow, panel, 0f, 108f, 560f, texts["MultiplayerHud_Follow"]);

        RectTransform closeRect = Rect("CloseButton", panel);
        closeRect.anchorMin = closeRect.anchorMax = closeRect.pivot = Vector2.one;
        closeRect.anchoredPosition = new Vector2(-16f, -16f);
        closeRect.sizeDelta = new Vector2(46f, 46f);
        Image closeImage = closeRect.gameObject.AddComponent<Image>();
        closeImage.color = new Color(0.25f, 0.14f, 0.055f, 1f);
        Button closeButton = closeRect.gameObject.AddComponent<Button>();
        closeButton.targetGraphic = closeImage;
        UnityEventTools.AddPersistentListener(closeButton.onClick, ui.CloseMultiplayerHudDialog);
        TMP_Text closeLabel = CreateText("Label", closeRect, font, 24f, TextAlignmentOptions.Center);
        Stretch(closeLabel.rectTransform);
        closeLabel.text = "X";
        closeLabel.color = new Color(1f, 0.706f, 0.369f);

        CanvasGroup notice = Ref<CanvasGroup>(so, "m_SessionNoticeGroup");
        if (notice != null && notice.transform.IsChildOf(panel))
        {
            RectTransform noticeRect = notice.transform as RectTransform;
            noticeRect.SetParent(slide.parent, false);
            noticeRect.anchorMin = noticeRect.anchorMax = new Vector2(0.5f, 1f);
            noticeRect.pivot = new Vector2(0.5f, 1f);
            noticeRect.anchoredPosition = new Vector2(0f, -92f);
            noticeRect.SetAsLastSibling();
        }

        AddMultiplayerRadialItem(ui, texts["MultiplayerHud_Tab"]);

        so.Update();
        so.FindProperty("m_MultiplayerHudGroup").objectReferenceValue = tabGroup;
        so.FindProperty("m_MultiplayerHudTab").objectReferenceValue = tab;
        so.FindProperty("m_MultiplayerDialogGroup").objectReferenceValue = dialogGroup;
        so.FindProperty("m_MultiplayerDialogPanel").objectReferenceValue = panel;
        so.FindProperty("m_SessionMemberScroll").objectReferenceValue = scroll;
        SerializedProperty rowArray = so.FindProperty("m_SessionMemberRows");
        rowArray.arraySize = rows.Length;
        for (int i = 0; i < rows.Length; i++)
            AssignMemberRow(rowArray.GetArrayElementAtIndex(i), rows[i]);
        AssignText(so, "m_MultiplayerYouTagText", texts["MultiplayerHud_You"]);
        AssignText(so, "m_MultiplayerHostTagText", texts["MultiplayerHud_Host"]);
        AssignText(so, "m_MultiplayerConnectingText", texts["MultiplayerHud_Connecting"]);
        AssignText(so, "m_MultiplayerHomePlanetText", texts["MultiplayerHud_HomePlanet"]);
        AssignText(so, "m_MultiplayerCasinoPlanetText", texts["MultiplayerHud_CasinoPlanet"]);
        AssignText(so, "m_MultiplayerHouseInteriorText", texts["MultiplayerHud_HouseInterior"]);
        AppendObjectToArray(so.FindProperty("m_GlobalUiToggleTargets"), tabGroup);
        AppendObjectToArray(so.FindProperty("m_GlobalUiToggleTargets"), dialogGroup);
        RemoveObjectFromArray(so.FindProperty("m_CasinoPlanetHideTargets"), sessionHud);
        RemoveObjectFromArray(so.FindProperty("m_CasinoPlanetHideTargets"), tabGroup);
        RemoveObjectFromArray(so.FindProperty("m_CasinoPlanetHideTargets"), dialogGroup);
        so.ApplyModifiedPropertiesWithoutUndo();

        RestyleMultiplayerDialog(ui);

        sessionHud.alpha = 0f;
        sessionHud.interactable = false;
        sessionHud.blocksRaycasts = false;
        dialogRoot.gameObject.SetActive(false);
        tabRoot.gameObject.SetActive(true);
        EditorUtility.SetDirty(ui);
        EditorSceneManager.MarkSceneDirty(ui.gameObject.scene);
        AssetDatabase.SaveAssets();
        Debug.Log("マルチプレイ左HUD、参加者行、ラジアル項目、5言語文言の設定が完了しました。");
    }

    [MenuItem("SpaceCasino/UI/マルチプレイ参加者ダイアログをOAS化")]
    public static void RestyleMultiplayerDialog()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Edit Modeで実行してください。");
        var ui = UnityEngine.Object.FindFirstObjectByType<UIcanvasCtrl>(FindObjectsInactive.Include);
        if (ui == null || ui.gameObject.scene.name != "HomeScene")
            throw new InvalidOperationException("HomeSceneのUIが見つかりません。");
        RestyleMultiplayerDialog(ui);
    }

    static void RestyleMultiplayerDialog(UIcanvasCtrl ui)
    {
        var so = new SerializedObject(ui);
        CanvasGroup sessionHud = Ref<CanvasGroup>(so, "m_SessionHudCanvasGroup");
        CanvasGroup dialogGroup = Ref<CanvasGroup>(so, "m_MultiplayerDialogGroup");
        RectTransform panel = Ref<RectTransform>(so, "m_MultiplayerDialogPanel");
        ScrollRect scroll = Ref<ScrollRect>(so, "m_SessionMemberScroll");
        Button invite = Ref<Button>(so, "m_SessionInviteButton");
        Button leave = Ref<Button>(so, "m_SessionLeaveButton");
        Button follow = Ref<Button>(so, "m_SessionFollowButton");
        SerializedProperty rows = so.FindProperty("m_SessionMemberRows");
        if (sessionHud == null || dialogGroup == null || panel == null ||
            panel != sessionHud.transform || !panel.IsChildOf(dialogGroup.transform) ||
            scroll == null || scroll.viewport == null || scroll.content == null ||
            !scroll.transform.IsChildOf(panel) || rows == null || rows.arraySize == 0 ||
            invite == null || leave == null || follow == null ||
            !invite.transform.IsChildOf(panel) || !leave.transform.IsChildOf(panel) ||
            !follow.transform.IsChildOf(panel))
            throw new InvalidOperationException("配線済みのマルチプレイ参加者ダイアログが見つかりません。変更せず中止しました。");

        Transform titleTransform = panel.Find("Title");
        Transform closeTransform = panel.Find("CloseButton");
        TMP_Text title = null;
        Button close = null;
        if (titleTransform != null) titleTransform.TryGetComponent(out title);
        if (closeTransform != null) closeTransform.TryGetComponent(out close);
        if (title == null || close == null ||
            !title.TryGetComponent<MultilingualText>(out _) ||
            !HasMultilingualLabel(invite) || !HasMultilingualLabel(leave) ||
            !HasMultilingualLabel(follow) || close.GetComponentsInChildren<TMP_Text>(true).Length == 0)
            throw new InvalidOperationException("参加者ダイアログの見出しまたは操作ボタンが未配線です。変更せず中止しました。");

        for (int i = 0; i < rows.arraySize; i++)
        {
            SerializedProperty row = rows.GetArrayElementAtIndex(i);
            GameObject root = row.FindPropertyRelative("Root").objectReferenceValue as GameObject;
            if (root == null || !root.transform.IsChildOf(scroll.content) ||
                row.FindPropertyRelative("ColorIcon").objectReferenceValue == null ||
                row.FindPropertyRelative("NameText").objectReferenceValue == null ||
                row.FindPropertyRelative("TagText").objectReferenceValue == null ||
                row.FindPropertyRelative("LocationText").objectReferenceValue == null)
                throw new InvalidOperationException($"参加者行 {i + 1} が未配線です。変更せず中止しました。");
        }

        Undo.RegisterFullObjectHierarchyUndo(ui.gameObject, "マルチプレイ参加者ダイアログをOAS化");
        ApplySessionSurface(panel.gameObject, OasHudTheme.Panel, 9f);
        title.color = OasHudTheme.Action;
        title.fontSize = 28f;
        title.enableAutoSizing = true;
        title.fontSizeMin = 22f;
        title.fontSizeMax = 28f;

        for (int i = 0; i < rows.arraySize; i++)
        {
            SerializedProperty row = rows.GetArrayElementAtIndex(i);
            GameObject root = row.FindPropertyRelative("Root").objectReferenceValue as GameObject;
            TMP_Text name = row.FindPropertyRelative("NameText").objectReferenceValue as TMP_Text;
            TMP_Text tags = row.FindPropertyRelative("TagText").objectReferenceValue as TMP_Text;
            TMP_Text location = row.FindPropertyRelative("LocationText").objectReferenceValue as TMP_Text;
            ApplySessionSurface(root, i % 2 == 0 ? OasHudTheme.Card : OasHudTheme.Detail, 6f, false);
            name.color = OasHudTheme.Body;
            tags.color = OasHudTheme.Action;
            location.color = OasHudTheme.Muted;
        }

        ApplySessionButton(invite, OasHudTheme.Action, OasHudTheme.SelectedText);
        ApplySessionButton(leave, OasHudTheme.Card, OasHudTheme.Body);
        ApplySessionButton(follow, OasHudTheme.Detail, OasHudTheme.Body);
        ApplySessionButton(close, OasHudTheme.Card, OasHudTheme.Action);

        // 実行時の SessionHud_Distort ラッパーを作らせず、スライド位置も固定する。
        foreach (UiDistortionTarget target in sessionHud.GetComponentsInChildren<UiDistortionTarget>(true))
            target.enabled = false;

        EditorUtility.SetDirty(ui);
        EditorSceneManager.MarkSceneDirty(ui.gameObject.scene);
        Debug.Log("マルチプレイ参加者ダイアログのOAS外観と揺れ停止を保存しました。");
    }

    static bool HasMultilingualLabel(Button button)
    {
        return button.GetComponentsInChildren<TMP_Text>(true)
            .Any(label => label.TryGetComponent<MultilingualText>(out _));
    }

    static void ApplySessionButton(Button button, Color fill, Color textColor)
    {
        OasRoundedGraphic surface = ApplySessionSurface(button.gameObject, fill, 6f);
        button.targetGraphic = surface;
        button.transition = Selectable.Transition.ColorTint;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1f, 0.88f, 0.72f);
        colors.pressedColor = new Color(0.85f, 0.7f, 0.56f);
        colors.selectedColor = colors.highlightedColor;
        button.colors = colors;
        foreach (TMP_Text label in button.GetComponentsInChildren<TMP_Text>(true))
            label.color = textColor;
    }

    static OasRoundedGraphic ApplySessionSurface(GameObject target, Color fill, float radius,
        bool raycastTarget = true)
    {
        OasRoundedGraphic surface = OasHudTheme.AddSurface(target, fill, radius, 1f);
        surface.raycastTarget = raycastTarget;
        if (target.TryGetComponent<Outline>(out var outline)) outline.enabled = false;
        return surface;
    }

    [MenuItem("SpaceCasino/UI/マルチプレイ左HUDをアップグレード")]
    public static void UpgradeMultiplayer()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Edit Modeで実行してください。");
        var ui = UnityEngine.Object.FindFirstObjectByType<UIcanvasCtrl>(FindObjectsInactive.Include);
        if (ui == null || ui.gameObject.scene.name != "HomeScene")
            throw new InvalidOperationException("HomeSceneのUIが見つかりません。");

        var so = new SerializedObject(ui);
        SerializedProperty rows = so.FindProperty("m_SessionMemberRows");
        ScrollRect scroll = Ref<ScrollRect>(so, "m_SessionMemberScroll");
        if (rows == null || rows.arraySize == 0 || scroll == null || scroll.content == null)
            throw new InvalidOperationException("マルチプレイ左HUDが未設定です。先に設定メニューを実行してください。");

        Undo.RegisterFullObjectHierarchyUndo(ui.gameObject, "マルチプレイ左HUDをアップグレード");
        Sprite playerSprite = ResolveMinimapPlayerSprite();
        for (int i = 0; i < rows.arraySize; i++)
        {
            SerializedProperty row = rows.GetArrayElementAtIndex(i);
            GameObject root = row.FindPropertyRelative("Root").objectReferenceValue as GameObject;
            TMP_Text name = row.FindPropertyRelative("NameText").objectReferenceValue as TMP_Text;
            Image icon = row.FindPropertyRelative("ColorIcon").objectReferenceValue as Image;
            ConfigureMemberRowPresentation(root, name, icon, playerSprite);
        }

        if (!scroll.content.TryGetComponent<ContentSizeFitter>(out var fitter))
            fitter = scroll.content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        if (scroll.content.TryGetComponent<VerticalLayoutGroup>(out var vertical))
            vertical.childControlHeight = true;
        EditorUtility.SetDirty(ui);
        EditorSceneManager.MarkSceneDirty(ui.gameObject.scene);
        Debug.Log("マルチプレイ左HUDの長い名前と参加者アイコンを更新しました。");
    }

    static readonly (string Key, string JP, string EN, string CN, string RU, string KO, string Context)[]
        MultiplayerTexts =
        {
            ("MultiplayerHud_Tab", "マルチプレイ", "Multiplayer", "多人游戏", "Сетевая игра", "멀티플레이", "左HUDとラジアルメニューのマルチプレイ項目。"),
            ("MultiplayerHud_Title", "参加者一覧", "Players", "参与者列表", "Участники", "참가자 목록", "マルチプレイパネルの参加者一覧見出し。"),
            ("MultiplayerHud_Invite", "招待", "Invite", "邀请", "Пригласить", "초대", "現在のセッションへ友達を招待するボタン。"),
            ("MultiplayerHud_Leave", "退出", "Leave", "退出", "Выйти", "나가기", "現在のセッションから退出するボタン。"),
            ("MultiplayerHud_Follow", "メンバーの惑星へ移動", "Travel to Member's Planet", "前往成员所在星球", "Перейти на планету участника", "멤버의 행성으로 이동", "別の惑星にいる参加者のところへ移動するボタン。"),
            ("MultiplayerHud_You", "自分", "You", "自己", "Вы", "나", "参加者一覧で自分に付ける識別ラベル。"),
            ("MultiplayerHud_Host", "ホスト", "Host", "房主", "Хост", "호스트", "参加者一覧でホストに付ける識別ラベル。"),
            ("MultiplayerHud_Connecting", "接続中", "Connecting", "连接中", "Подключение", "연결 중", "参加者色やアバター情報の同期を待っている状態。"),
            ("MultiplayerHud_HomePlanet", "ホーム惑星", "Home Planet", "家园星球", "Домашняя планета", "홈 행성", "参加者の現在地。ホーム惑星の地表。"),
            ("MultiplayerHud_CasinoPlanet", "カジノ惑星", "Casino Planet", "赌场星球", "Планета-казино", "카지노 행성", "参加者の現在地。カジノ惑星の地表。"),
            ("MultiplayerHud_HouseInterior", "屋内", "Inside", "室内", "В помещении", "실내", "参加者の現在地。家（ドローンステーション）の屋内。"),
        };

    static Dictionary<string, TextDataSO> CreateMultiplayerTextAssets()
    {
        const string root = "Assets/Scripts/TextImport/OutputData/HomeSceneUI";
        EnsureAssetFolder(root);
        var result = new Dictionary<string, TextDataSO>(MultiplayerTexts.Length);
        foreach (var entry in MultiplayerTexts)
        {
            string path = $"{root}/{entry.Key}.asset";
            TextDataSO data = AssetDatabase.LoadAssetAtPath<TextDataSO>(path);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<TextDataSO>();
                data.name = entry.Key;
                data.key = entry.Key;
                data.translations = new List<TranslationData>
                {
                    new TranslationData { language = LocalizationLanguage.JP, text = entry.JP },
                    new TranslationData { language = LocalizationLanguage.EN, text = entry.EN },
                    new TranslationData { language = LocalizationLanguage.CN, text = entry.CN },
                    new TranslationData { language = LocalizationLanguage.RU, text = entry.RU },
                    new TranslationData { language = LocalizationLanguage.KO, text = entry.KO },
                };
                AssetDatabase.CreateAsset(data, path);
            }
            result.Add(entry.Key, data);
        }
        return result;
    }

    static void AppendMultiplayerCsvRows(Dictionary<string, TextDataSO> _)
    {
        const string assetPath = "Assets/Scripts/TextImport/CSV/HomeUIImport.csv";
        string absolutePath = Path.GetFullPath(assetPath);
        string existing = File.Exists(absolutePath) ? File.ReadAllText(absolutePath) :
            "Key,JP,Last_JP,EN,CN,RU,KO,Context,Lock\r\n";
        var additions = new List<string>();
        foreach (var entry in MultiplayerTexts)
        {
            if (existing.IndexOf(entry.Key + ",", StringComparison.Ordinal) >= 0) continue;
            additions.Add(string.Join(",", new[]
            {
                Csv(entry.Key), Csv(entry.JP), Csv(entry.JP), Csv(entry.EN), Csv(entry.CN),
                Csv(entry.RU), Csv(entry.KO), Csv(entry.Context), "FALSE"
            }));
        }
        if (additions.Count == 0) return;
        if (!existing.EndsWith("\n", StringComparison.Ordinal)) existing += "\r\n";
        File.WriteAllText(absolutePath, existing + string.Join("\r\n", additions) + "\r\n");
        AssetDatabase.ImportAsset(assetPath);
    }

    static string Csv(string value)
    {
        value ??= string.Empty;
        return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0
            ? value
            : '"' + value.Replace("\"", "\"\"") + '"';
    }

    static void EnsureAssetFolder(string path)
    {
        string current = "Assets";
        foreach (string segment in path.Substring("Assets/".Length).Split('/'))
        {
            string next = current + "/" + segment;
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, segment);
            current = next;
        }
    }

    static UIcanvasCtrl.MultiplayerMemberRow CreateMemberRow(RectTransform parent, TMP_FontAsset font, int index)
    {
        RectTransform rowRect = Rect($"MemberRow{index + 1}", parent);
        rowRect.sizeDelta = new Vector2(0f, 72f);
        var layout = rowRect.gameObject.AddComponent<LayoutElement>();
        layout.preferredHeight = 72f;
        Image background = rowRect.gameObject.AddComponent<Image>();
        background.color = index % 2 == 0
            ? new Color(1f, 0.71f, 0.37f, 0.075f)
            : new Color(1f, 1f, 1f, 0.025f);
        background.raycastTarget = false;
        var row = new UIcanvasCtrl.MultiplayerMemberRow { Root = rowRect.gameObject };

        RectTransform iconRect = Rect("ColorIcon", rowRect);
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, 1f);
        iconRect.pivot = new Vector2(0f, 1f);
        iconRect.anchoredPosition = new Vector2(12f, -18f);
        iconRect.sizeDelta = new Vector2(26f, 26f);
        row.ColorIcon = iconRect.gameObject.AddComponent<Image>();
        row.ColorIcon.color = SpaceCasino.Network.MultiplayerPlayerPalette.NeutralColor;
        row.ColorIcon.raycastTarget = false;
        row.ColorIcon.sprite = ResolveMinimapPlayerSprite();
        row.ColorIcon.preserveAspect = true;

        row.NameText = CreateText("Name", rowRect, font, 21f, TextAlignmentOptions.TopLeft);
        Box(row.NameText.rectTransform, Vector2.up, Vector2.up, 52f, -7f, 300f, 58f);
        row.NameText.richText = false;
        row.NameText.textWrappingMode = TextWrappingModes.Normal;
        row.NameText.overflowMode = TextOverflowModes.Overflow;

        row.TagText = CreateText("Tags", rowRect, font, 16f, TextAlignmentOptions.TopRight);
        Box(row.TagText.rectTransform, Vector2.one, Vector2.one, -12f, -8f, 186f, 25f);
        row.TagText.color = new Color(1f, 0.706f, 0.369f);
        row.TagText.textWrappingMode = TextWrappingModes.NoWrap;
        row.TagText.richText = false;

        row.LocationText = CreateText("Location", rowRect, font, 17f, TextAlignmentOptions.BottomRight);
        Box(row.LocationText.rectTransform, Vector2.one, Vector2.one, -12f, -37f, 186f, 25f);
        row.LocationText.color = new Color(0.76f, 0.82f, 0.88f);
        row.LocationText.textWrappingMode = TextWrappingModes.NoWrap;
        row.LocationText.richText = false;
        row.Root.SetActive(false);
        return row;
    }

    static void ConfigureMemberRowPresentation(GameObject root, TMP_Text name, Image icon, Sprite playerSprite)
    {
        if (root != null && !root.TryGetComponent<LayoutElement>(out _))
        {
            var layout = root.AddComponent<LayoutElement>();
            layout.preferredHeight = 72f;
        }
        if (name != null)
        {
            name.richText = false;
            name.textWrappingMode = TextWrappingModes.Normal;
            name.overflowMode = TextOverflowModes.Overflow;
            name.rectTransform.sizeDelta = new Vector2(300f, 58f);
        }
        if (icon != null)
        {
            icon.sprite = playerSprite;
            icon.preserveAspect = true;
        }
    }

    static Sprite ResolveMinimapPlayerSprite()
    {
        MinimapHud minimap = UnityEngine.Object.FindFirstObjectByType<MinimapHud>(FindObjectsInactive.Include);
        if (minimap == null) return null;
        var serialized = new SerializedObject(minimap);
        Image image = serialized.FindProperty("m_SelfArrowImage").objectReferenceValue as Image;
        RectTransform arrow = serialized.FindProperty("m_SelfArrow").objectReferenceValue as RectTransform;
        if (image == null && arrow != null && !arrow.TryGetComponent(out image))
            image = arrow.GetComponentsInChildren<Image>(true).FirstOrDefault();
        return image != null ? image.sprite : null;
    }

    static void ConfigureSessionButton(UIcanvasCtrl ui, Button button, RectTransform panel,
        float x, float y, float width, TextDataSO textData)
    {
        if (button == null) return;
        RectTransform rect = button.transform as RectTransform;
        rect.SetParent(panel, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, 54f);
        if (!button.TryGetComponent<Image>(out var image)) image = button.gameObject.AddComponent<Image>();
        image.color = new Color(0.09f, 0.063f, 0.031f, 0.98f);
        image.type = Image.Type.Sliced;
        button.targetGraphic = image;
        if (!button.TryGetComponent<Outline>(out var outline)) outline = button.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(1f, 0.706f, 0.369f, 0.56f);
        outline.effectDistance = new Vector2(1f, -1f);
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1f, 0.72f, 0.4f);
        colors.pressedColor = new Color(1f, 0.52f, 0.16f);
        colors.selectedColor = colors.highlightedColor;
        button.colors = colors;
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.fontSize = 20f;
            label.enableAutoSizing = true;
            label.fontSizeMin = 13f;
            label.fontSizeMax = 20f;
            label.color = new Color(1f, 0.706f, 0.369f);
            label.textWrappingMode = TextWrappingModes.Normal;
            ConfigureMultilingualLabel(ui, label, textData);
        }
    }

    static void ConfigureMultilingualLabel(UIcanvasCtrl ui, TMP_Text label, TextDataSO textData)
    {
        if (label == null) return;
        if (!label.TryGetComponent<MultilingualText>(out var multilingual))
            multilingual = label.gameObject.AddComponent<MultilingualText>();
        var serialized = new SerializedObject(multilingual);
        serialized.FindProperty("m_TMP").objectReferenceValue = label;
        serialized.FindProperty("m_TextData").objectReferenceValue = textData;
        serialized.FindProperty("m_UIcanvasCtrl").objectReferenceValue = ui;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        if (!ui.MultilingualTextList.Contains(multilingual)) ui.MultilingualTextList.Add(multilingual);
        multilingual.SetText(ui.CurrentLanguage);
    }

    static TMP_Text CreateText(string name, Transform parent, TMP_FontAsset font, float size,
        TextAlignmentOptions alignment)
    {
        RectTransform rect = Rect(name, parent);
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    static void AddMultiplayerRadialItem(UIcanvasCtrl ui, TextDataSO labelData)
    {
        FieldInfo field = typeof(UIcanvasCtrl).GetField("m_RadialMenuItems",
            BindingFlags.Instance | BindingFlags.NonPublic);
        var items = field?.GetValue(ui) as List<UIcanvasCtrl.RadialMenuItem>;
        if (items == null || items.Count == 0)
            throw new InvalidOperationException("ラジアルメニュー項目が未配線です。");
        if (items.Any(item => item != null && item.MultiplayerOnly)) return;

        UIcanvasCtrl.RadialMenuItem source = items.FirstOrDefault(item => item?.Root != null);
        if (source == null) throw new InvalidOperationException("複製元のラジアル項目が見つかりません。");
        RectTransform root = UnityEngine.Object.Instantiate(source.Root, source.Root.parent);
        root.name = "Multiplayer";
        foreach (MultilingualText stale in root.GetComponentsInChildren<MultilingualText>(true))
            UnityEngine.Object.DestroyImmediate(stale);
        Image icon = root.GetComponentInChildren<Image>(true);
        TextMeshProUGUI label = root.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null) label.text = labelData.GetText(ui.CurrentLanguage);

        var selected = new UnityEvent();
        UnityEventTools.AddPersistentListener(selected, ui.OpenMultiplayerHudDialogFromRadial);
        items.Add(new UIcanvasCtrl.RadialMenuItem
        {
            Label = "Multiplayer",
            LocalizedLabel = labelData,
            IconSprite = source.IconSprite,
            Root = root,
            IconImage = icon,
            LabelText = label,
            NormalColor = source.NormalColor,
            HighlightColor = source.HighlightColor,
            NormalScale = source.NormalScale,
            HighlightScale = source.HighlightScale,
            MultiplayerOnly = true,
            OnSelected = selected,
        });
        root.gameObject.SetActive(false);
        EditorUtility.SetDirty(ui);
    }

    static void AssignText(SerializedObject so, string propertyName, TextDataSO text)
    {
        so.FindProperty(propertyName).objectReferenceValue = text;
    }

    static void AssignMemberRow(SerializedProperty property, UIcanvasCtrl.MultiplayerMemberRow row)
    {
        property.FindPropertyRelative("Root").objectReferenceValue = row.Root;
        property.FindPropertyRelative("ColorIcon").objectReferenceValue = row.ColorIcon;
        property.FindPropertyRelative("NameText").objectReferenceValue = row.NameText;
        property.FindPropertyRelative("TagText").objectReferenceValue = row.TagText;
        property.FindPropertyRelative("LocationText").objectReferenceValue = row.LocationText;
    }

    static void AppendObjectToArray(SerializedProperty array, UnityEngine.Object value)
    {
        if (array == null || value == null) return;
        for (int i = 0; i < array.arraySize; i++)
        {
            if (array.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
        }
        int index = array.arraySize++;
        array.GetArrayElementAtIndex(index).objectReferenceValue = value;
    }

    static void RemoveObjectFromArray(SerializedProperty array, UnityEngine.Object value)
    {
        if (array == null || value == null) return;
        for (int i = array.arraySize - 1; i >= 0; i--)
        {
            if (array.GetArrayElementAtIndex(i).objectReferenceValue != value) continue;
            array.DeleteArrayElementAtIndex(i);
            if (i < array.arraySize && array.GetArrayElementAtIndex(i).objectReferenceValue == null)
                array.DeleteArrayElementAtIndex(i);
        }
    }

    static T Ref<T>(SerializedObject so, string path) where T : UnityEngine.Object => so.FindProperty(path).objectReferenceValue as T;

    static SideHudTab Tab(UIcanvasCtrl ui, RectTransform parent, Button source, bool mining, float y)
    {
        var rect = Rect(mining ? "StaffRoomTab" : "ShopTab", parent);
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = new Vector2(8f, y);
        rect.sizeDelta = new Vector2(60f, 192f);
        var image = rect.gameObject.AddComponent<Image>();
        var sourceImage = source.targetGraphic as Image;
        image.sprite = sourceImage != null ? sourceImage.sprite : null;
        image.type = Image.Type.Sliced;
        image.color = new Color(0.09f, 0.063f, 0.031f, 0.96f);
        var outline = rect.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(1f, 0.706f, 0.369f, 0.5f);
        outline.effectDistance = new Vector2(1f, -1f);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.highlightedColor = new Color(1f, 0.7f, 0.35f);
        colors.pressedColor = new Color(1f, 0.5f, 0.1f);
        button.colors = colors;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        var tab = rect.gameObject.AddComponent<SideHudTab>();
        tab.Owner = ui; tab.Mining = mining; tab.Button = button;
        var sourceLabel = source.GetComponentsInChildren<MultilingualText>(true).First();
        var label = UnityEngine.Object.Instantiate(sourceLabel.gameObject, rect).GetComponentInChildren<MultilingualText>(true);
        label.gameObject.name = "Label";
        var labelRect = label.transform as RectTransform;
        labelRect.anchorMin = labelRect.anchorMax = labelRect.pivot = new Vector2(0.5f, 0.5f);
        labelRect.anchoredPosition = Vector2.zero;
        labelRect.localScale = Vector3.one;
        labelRect.localEulerAngles = new Vector3(0f, 0f, 90f);
        labelRect.sizeDelta = new Vector2(172f, 44f);
        if (label.TryGetComponent<TMP_Text>(out var text))
        {
            text.fontSize = 22f; text.enableAutoSizing = true; text.fontSizeMin = 14f; text.fontSizeMax = 22f;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.raycastTarget = false;
        }
        ui.MultilingualTextList.Add(label);
        return tab;
    }

    static SideHudPanelLayout SetupLayout(UIcanvasCtrl ui, RectTransform panel, bool mining)
    {
        var layout = panel.gameObject.AddComponent<SideHudPanelLayout>();
        layout.Mining = mining; layout.Panel = panel; layout.PageRoot = panel.parent as RectTransform;
        var phase = panel.Find(mining ? "MiningList_Phase1" : "ShopList_Phase1");
        layout.List = phase.Find(mining ? "Mining/ListParentGroup" : "Shop") as RectTransform;
        layout.Details = phase.Find(mining ? "DetailGroup" : "ProductDetails") as RectTransform;
        if (mining)
        {
            layout.ListScroll = layout.List.GetComponentInChildren<ScrollRect>(true);
            layout.ListContent = layout.ListScroll.content;
            layout.DetailScroll = MiningDetailScroll(layout.Details);
        }
        else
        {
            var rows = layout.List.GetComponentsInChildren<ShopIconCtrl>(true);
            var content = Rect("Rows", layout.List);
            content.anchorMin = new Vector2(0f, 1f); content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1f); content.sizeDelta = new Vector2(0f, 672f);
            foreach (var row in rows) row.transform.SetParent(content, false);
            MaskViewport(layout.List);
            var scroll = layout.List.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = layout.List; scroll.content = content;
            ConfigureScroll(scroll);
            layout.ListScroll = scroll; layout.ListContent = content;
            layout.DetailScroll = layout.Details.GetComponentInChildren<ScrollRect>(true);
        }
        var close = Rect("SideCloseButton", panel);
        close.anchorMin = close.anchorMax = close.pivot = Vector2.one;
        close.anchoredPosition = new Vector2(-14f, -14f); close.sizeDelta = new Vector2(44f, 44f);
        var image = close.gameObject.AddComponent<Image>(); image.color = new Color(0.25f, 0.14f, 0.055f, 1f);
        var button = close.gameObject.AddComponent<Button>(); button.targetGraphic = image;
        UnityEventTools.AddPersistentListener(button.onClick, ui.CloseSideHudPanel);
        var labelRect = Rect("Label", close); Stretch(labelRect);
        var text = labelRect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = panel.GetComponentInChildren<TMP_Text>(true).font;
        text.text = "X"; text.fontSize = 24; text.alignment = TextAlignmentOptions.Center;
        text.color = new Color(1f, 0.706f, 0.369f); text.raycastTarget = false;
        layout.CloseButton = close.gameObject; close.gameObject.SetActive(false);
        return layout;
    }

    static ScrollRect MiningDetailScroll(RectTransform details)
    {
        var names = new[] { "NameText", "LinesText", "ReachTheLimitText", "GuiltText" };
        var texts = names.Select(n => details.Find(n) as RectTransform).ToArray();
        var viewport = Rect("DetailViewport", details);
        viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(28f, 110f); viewport.offsetMax = new Vector2(-28f, -62f);
        MaskViewport(viewport);
        var content = Rect("Content", viewport);
        content.anchorMin = Vector2.up; content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1f); content.sizeDelta = new Vector2(0f, 444f);
        foreach (var text in texts)
        {
            var pos = text.anchoredPosition; var size = text.sizeDelta;
            text.SetParent(content, false);
            text.anchoredPosition = new Vector2(0f, pos.y + 62f);
            text.sizeDelta = new Vector2(0f, size.y);
        }
        var scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport; scroll.content = content; ConfigureScroll(scroll);
        return scroll;
    }

    static void ConfigureScroll(ScrollRect scroll)
    {
        scroll.horizontal = false; scroll.vertical = true; scroll.scrollSensitivity = 32f;
        scroll.movementType = ScrollRect.MovementType.Clamped;
    }

    static void MaskViewport(RectTransform viewport)
    {
        if (!viewport.TryGetComponent<Image>(out var image)) image = viewport.gameObject.AddComponent<Image>();
        image.enabled = true;
        image.material = null;
        image.color = Color.white;
        if (!viewport.TryGetComponent<Mask>(out var mask)) mask = viewport.gameObject.AddComponent<Mask>();
        mask.showMaskGraphic = false;
    }
    static RectTransform Rect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform)); go.layer = 5;
        var rect = go.transform as RectTransform; rect.SetParent(parent, false); return rect;
    }
    static void Box(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax,
        float x, float y, float width, float height)
    {
        if (rect == null) return;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = new Vector2(anchorMax.x, anchorMax.y);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);
    }
    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}
