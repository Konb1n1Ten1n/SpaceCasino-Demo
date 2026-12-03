using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SpaceCasino.House;
using SpaceCasino.UI;
using SpaceCasino.UI.OasEditable;
using TextImport;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SpaceCasino.Editor.OasEditable
{
    /// <summary>実UIの表示部品だけを複製する。Awake、進行、購入、保存、送信は実行しない。</summary>
    public sealed class OasAllUiPreviewWindow : EditorWindow
    {
        sealed class Entry { public string Label; public Transform Source; public string Special; }
        readonly List<Entry> m_Entries = new List<Entry>();
        readonly Dictionary<Canvas, bool> m_Canvases = new Dictionary<Canvas, bool>();
        readonly Dictionary<Renderer, bool> m_Renderers = new Dictionary<Renderer, bool>();
        readonly Dictionary<UnityEngine.Object, UnityEngine.Object> m_Map = new Dictionary<UnityEngine.Object, UnityEngine.Object>();
        UIcanvasCtrl m_Owner;
        GameObject m_Root;
        GameObject m_DynamicRoot;
        Canvas m_Reference;
        int m_Selected;
        int m_State;
        LocalizationLanguage m_Language;
        Vector2 m_Scroll;
        TMP_FontAsset m_Font;
        string[] m_CasinoPages = Array.Empty<string>();
        int m_CasinoSelected;
        Scene m_PreviewScene;
        Camera m_PreviewCamera;
        RenderTexture m_PreviewTexture;
        int m_Resolution;
        int m_SettingsPage;
        bool m_ShowComponents;
        int m_RequestedWidth;
        int m_RequestedHeight;
        readonly Dictionary<OasResponsiveLayoutManager, bool> m_SourceLayoutPause = new Dictionary<OasResponsiveLayoutManager, bool>();
        bool m_RefreshQueued;
        public RenderTexture PreviewTexture => m_PreviewTexture;

        [MenuItem("Tools/OAS/すべてのUIをプレビュー")]
        public static void Open() => GetWindow<OasAllUiPreviewWindow>("UIプレビュー");

        void OnEnable()
        {
            Undo.postprocessModifications += OnSourceModified;
            Undo.undoRedoPerformed += QueueSourceRefresh;
            EditorApplication.projectChanged += QueueSourceRefresh;
            EditorApplication.playModeStateChanged += OnPlayMode;
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.quitting += Clear;
            Discover();
        }
        void OnDisable()
        {
            Undo.postprocessModifications -= OnSourceModified;
            Undo.undoRedoPerformed -= QueueSourceRefresh;
            EditorApplication.projectChanged -= QueueSourceRefresh;
            EditorApplication.delayCall -= RefreshAfterSourceChange;
            m_RefreshQueued = false;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            AssemblyReloadEvents.beforeAssemblyReload -= Clear;
            EditorApplication.quitting -= Clear;
            Clear();
        }
        void OnPlayMode(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode) Clear();
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                // 停止後は実行中の参照を捨て、編集シーンの表示元を取り直す。
                Discover();
                Repaint();
            }
        }

        public void Discover()
        {
            string selectedId = m_Selected >= 0 && m_Selected < m_Entries.Count ? ScreenIds[m_Selected] : null;
            m_Entries.Clear();
            m_Owner = FindFirstObjectByType<UIcanvasCtrl>(FindObjectsInactive.Include);
            if (m_Owner == null) return;
            var seen = new HashSet<Transform>();
            m_Entries.Add(new Entry { Label = "探索HUD", Special = "hud" });
            m_Entries.Add(new Entry { Label = "ラジアルメニュー", Special = "radial" });
            m_Entries.Add(new Entry { Label = "カジノ操作・得点・ルール", Special = "casino" });
            m_Entries.Add(new Entry { Label = "セーブ選択", Special = "save" });
            m_Entries.Add(new Entry { Label = "セーブ削除確認", Special = "delete" });
            m_Entries.Add(new Entry { Label = "共通確認ダイアログ", Special = "confirm" });
            m_Entries.Add(new Entry { Label = "ギフト", Special = "gift" });
            m_Entries.Add(new Entry { Label = "整地", Special = "terrain" });
            m_Entries.Add(new Entry { Label = "次の目標・操作案内", Special = "tutorial" });
            m_Entries.Add(new Entry { Label = "筐体・ゲーム一覧", Special = "arcade" });
            foreach (PioneerPhase phase in Enum.GetValues(typeof(PioneerPhase)))
                m_Entries.Add(new Entry { Label = "銀河開拓記・" + phase, Special = "pioneer:" + (int)phase });
            for (int i = 0; i < 8; i++)
                m_Entries.Add(new Entry { Label = "DuelCrown・" + new[] { "入口", "ルール", "通信待ち", "ロビー", "手札選択", "公開", "効果選択", "結果" }[i], Special = "duel:" + i });
            AddSerializedEntries(m_Owner, seen);
            // 起動時にバンドルから結線されるカジノUIも、ゲームを起動せず列挙する。
            foreach (CasinoGameUiBundle bundle in m_Owner.GetComponentsInChildren<CasinoGameUiBundle>(true))
                AddSerializedEntries(bundle, seen);
            foreach (PaintCanvasUI palette in m_Owner.GetComponentsInChildren<PaintCanvasUI>(true))
                AddSerializedEntries(palette, seen);
            foreach (CanvasGroup group in m_Owner.GetComponentsInChildren<CanvasGroup>(true))
                if (seen.Add(group.transform))
                    m_Entries.Add(new Entry { Label = Friendly(group.name), Source = group.transform });
            Entry[] components = m_Entries.Skip(23).ToArray();
            m_Entries.RemoveRange(23, m_Entries.Count - 23);
            OasGameHudView hud = m_Owner.GetComponentInChildren<OasGameHudView>(true);
            if (hud?.ShopBuildDialog != null)
            {
                m_Entries.Add(new Entry { Label = "ショップ", Source = hud.ShopBuildDialog.transform, Special = "shop" });
                m_Entries.Add(new Entry { Label = "建築一覧", Source = hud.ShopBuildDialog.transform, Special = "build" });
            }
            string[] paths = {
                "m_MiningGroup.MiningDialogueRoot", "StartScene.StartSceneParentCanvasGroup", "StartScene.SettingDialogue",
                "Fixed.SettingSet.MenuParentGroup", "StartScene.LanguageDialogue", "StartScene.FriendDialogue",
                "m_GameMenu.HomeGroup", "m_GameMenu.SystemHomeGroup", "m_GameMenu.TravelConfirmGroup",
                "m_GameMenu.SessionCloseConfirmGroup", "m_Feedback.FormGroup", "m_Feedback.ConsentGroup",
                "m_MultiplayerDialogGroup", "m_SessionHudCanvasGroup", "m_JoinConfirmDialogue", "m_SessionDisconnectDialogue",
                "m_TableLobbyGroup", "m_SessionNoticeGroup", "m_BuildGroup.BuildModeRoot", "m_BuildConfirmDialogue",
                "Fixed.GrowthTelopCG", "m_NpcDialogueGroup.DialogueParent", "Chinchiro.HandListPanel",
                "Chinchiro.RollConfirmPanel", "Chinchiro.ResultPanel", "Chinchiro.RoleListPanel", "m_Root"
            };
            foreach (string path in paths)
            {
                Entry entry = components.FirstOrDefault(e => e.Label.EndsWith("[" + path + "]", StringComparison.Ordinal));
                if (entry == null) continue;
                entry.Label = Friendly(entry.Source.name);
                m_Entries.Add(entry);
            }
            foreach (string name in new[] { "NoticePanel", "NewsDetailPanel", "Minimap", "StoryBubble" })
            {
                Entry entry = components.FirstOrDefault(e => e.Source != null && e.Source.name == name);
                if (entry != null && !m_Entries.Contains(entry)) { entry.Label = Friendly(name); m_Entries.Add(entry); }
            }
            m_Entries.Add(new Entry { Label = "チンチロ・手番", Special = "chinchiroturn" });
            m_Entries.Add(new Entry { Label = "チンチロ・振り直し", Special = "chinchiroreroll" });
            if (m_ShowComponents)
                m_Entries.AddRange(components.Where(e => !m_Entries.Contains(e)).Select(e =>
                    new Entry { Label = "部品確認・" + e.Label, Source = e.Source }));
            int restored = selectedId != null ? Array.IndexOf(ScreenIds, selectedId) : -1;
            m_Selected = restored >= 0 ? restored : Mathf.Clamp(m_Selected, 0, m_Entries.Count - 1);
        }

        void AddSerializedEntries(UnityEngine.Object owner, HashSet<Transform> seen)
        {
            SerializedProperty iterator = new SerializedObject(owner).GetIterator();
            while (iterator.Next(true))
            {
                if (iterator.propertyType != SerializedPropertyType.ObjectReference) continue;
                Component component = iterator.objectReferenceValue as Component;
                if (component == null && iterator.objectReferenceValue is GameObject go)
                    component = go.transform;
                if (component == null || !component.gameObject.scene.IsValid()) continue;
                bool candidate = component is CanvasGroup || component is RectTransform &&
                    (iterator.propertyPath.EndsWith("Root", StringComparison.Ordinal) ||
                     iterator.propertyPath.EndsWith("Parent", StringComparison.Ordinal) ||
                     iterator.propertyPath.EndsWith("Dialogue", StringComparison.Ordinal) ||
                     iterator.propertyPath.EndsWith("Panel", StringComparison.Ordinal) ||
                     iterator.propertyPath.EndsWith("Indicator", StringComparison.Ordinal) ||
                     iterator.propertyPath.Contains("SettingElementGroup"));
                if (!candidate || !seen.Add(component.transform) || component.transform == m_Owner.transform) continue;
                m_Entries.Add(new Entry { Label = Friendly(component.name) + "  [" + iterator.propertyPath + "]", Source = component.transform });
            }
        }

        void OnGUI()
        {
            EditorGUILayout.HelpBox("下の画像または「大きな画面で表示」で確認できます。商品・在庫・ゲーム進行は表示用の見本です。保存・ゲーム初期化・操作イベントを呼びません。閉じる／Play開始で元の表示へ戻ります。", MessageType.Info);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("Play中は通常のゲームUIを確認してください。", MessageType.Info);
                return;
            }
            if (GUILayout.Button("シーン内のUIを再検出")) { Clear(); Discover(); }
            EditorGUI.BeginChangeCheck();
            m_ShowComponents = EditorGUILayout.Toggle("旧UIを含む部品も表示", m_ShowComponents);
            if (EditorGUI.EndChangeCheck()) { Clear(); Discover(); }
            if (m_Owner == null || m_Entries.Count == 0) { EditorGUILayout.LabelField("シーン内にUIcanvasCtrlがありません。"); return; }
            EditorGUI.BeginChangeCheck();
            m_Selected = EditorGUILayout.Popup("画面", m_Selected, m_Entries.Select(e => e.Label).ToArray());
            m_State = EditorGUILayout.Popup("補足状態", m_State, new[] { "通常", "利用不可・チップ不足", "所持品なし", "他者の手番", "結果", "長文", "ホスト", "ゲスト" });
            m_Language = (LocalizationLanguage)EditorGUILayout.EnumPopup("言語", m_Language);
            if (IsSettingsRoot(m_Entries[m_Selected].Source))
                m_SettingsPage = EditorGUILayout.Popup("設定ページ", m_SettingsPage, new[] { "画面", "カメラ", "音量", "操作" });
            if (m_Entries[m_Selected].Special == "casino" && m_CasinoPages.Length > 0)
                m_CasinoSelected = EditorGUILayout.Popup("カジノ表示", m_CasinoSelected, m_CasinoPages);
            bool changed = EditorGUI.EndChangeCheck();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("表示") || changed) ShowSelected();
                if (GUILayout.Button("プレビューを解除")) Clear();
            }
            EditorGUI.BeginChangeCheck();
            m_Resolution = EditorGUILayout.Popup("表示解像度", m_Resolution, new[] { "1920×1080", "1366×768" });
            if (EditorGUI.EndChangeCheck() && m_Root != null) { m_RequestedWidth = 0; m_RequestedHeight = 0; RenderPreview(); }
            if (m_PreviewTexture != null)
            {
                Rect imageRect = GUILayoutUtility.GetAspectRect((float)m_PreviewTexture.width / m_PreviewTexture.height);
                EditorGUI.DrawPreviewTexture(imageRect, m_PreviewTexture, null, ScaleMode.ScaleToFit);
                if (GUILayout.Button("大きな画面で表示")) OasAllUiPreviewImageWindow.Open(m_PreviewTexture);
            }
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            for (int i = 0; i < m_Entries.Count; i++)
            {
                if (GUILayout.Button(m_Entries[i].Label, EditorStyles.miniButton))
                { m_Selected = i; m_CasinoSelected = 0; ShowSelected(); }
            }
            EditorGUILayout.EndScrollView();
        }

        public void ShowScreen(int index, int state = 0)
        {
            m_Selected = Mathf.Clamp(index, 0, m_Entries.Count - 1); m_State = state;
            ShowSelected();
        }
        public string[] ScreenNames => m_Entries.Select(e => e.Label).ToArray();
        public string[] ScreenIds => m_Entries.Select(e => e.Source == null
            ? "dynamic/" + e.Special : HierarchyPath(e.Source) + (string.IsNullOrEmpty(e.Special) ? "" : "#" + e.Special)).ToArray();

        static string HierarchyPath(Transform source)
        {
            string path = source.name;
            while (source.parent != null) { source = source.parent; path = source.name + "/" + path; }
            return path;
        }

        /// <summary>同じ表示部品を使い、ゲーム進行を初期化せず条件を再描画する。</summary>
        public void ShowConfigured(string screen, int state, LocalizationLanguage language, int width, int height)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("停止中だけプレビューできます。");
            if (width < 320 || height < 240 || width > 4096 || height > 4096) throw new ArgumentOutOfRangeException("解像度は320×240から4096×4096の範囲です。");
            if (state < 0 || state > 7) throw new ArgumentOutOfRangeException(nameof(state));
            string[] ids = ScreenIds;
            int index = Array.FindIndex(ids, id => string.Equals(id, screen, StringComparison.Ordinal));
            if (index < 0) throw new ArgumentException("画面IDをlistで確認してください。", nameof(screen));
            m_Selected = index; m_State = state; m_Language = language;
            m_RequestedWidth = width; m_RequestedHeight = height;
            ShowSelected();
        }

        void ApplyLongTextSample()
        {
            if (m_State == 5 && m_Root != null)
            {
                string special = m_Entries[m_Selected].Special;
                TMP_Text sample = special == "shop" ? DisplayReference<TMP_Text>(m_Owner, "m_ShopGroup.ProductsDescription") :
                    special == "build" ? m_Map.Keys.OfType<BuildInventoryHudView>().Select(view => DisplayReference<TMP_Text>(view, "m_DetailDescription")).FirstOrDefault(text => text != null) : null;
                TMP_Text productName = special == "shop" ? DisplayReference<TMP_Text>(m_Owner, "m_ShopGroup.ProductsName") :
                    special == "build" ? m_Map.Keys.OfType<BuildInventoryHudView>().Select(view => DisplayReference<TMP_Text>(view, "m_DetailName")).FirstOrDefault(text => text != null) : null;
                if (special is "shop" or "build" && (productName == null || string.IsNullOrWhiteSpace(productName.text)))
                    throw new InvalidOperationException("商品候補がないため長文の商品説明を表示できません。空一覧の状態で確認してください。");
                sample ??= m_Root.GetComponentsInChildren<TMP_Text>(true).Concat(m_DynamicRoot != null ? m_DynamicRoot.GetComponentsInChildren<TMP_Text>(true) : Array.Empty<TMP_Text>())
                    .Where(t => t.gameObject.activeInHierarchy && !string.IsNullOrWhiteSpace(t.text) && t.GetComponentInParent<Button>() == null)
                    .OrderByDescending(t => t.name == "Message" || t.name.Contains("Description", StringComparison.Ordinal))
                    .ThenByDescending(t => t.text.Length)
                    .FirstOrDefault();
                if (sample == null) throw new InvalidOperationException("この画面には長文見本の対象がありません。長文確認は未対応です。");
                if (sample != null) sample.text = SampleCopy("表示幅と改行を確かめるための長い説明文です。操作を取り消すと元の画面へ戻ります。", "This longer description checks wrapping and available space. Cancel returns to the previous screen.", "这是一段用于确认显示宽度和换行的较长说明。取消操作后将返回原来的画面。", "Это длинное описание для проверки ширины и переноса строк. Отмена возвращает на предыдущий экран.", "표시 폭과 줄바꿈을 확인하는 긴 설명입니다. 취소하면 이전 화면으로 돌아갑니다.");
            }
        }

        public void RefreshConfigured()
        {
            string[] ids = ScreenIds;
            if (m_Selected < 0 || m_Selected >= ids.Length) throw new InvalidOperationException("表示元をlistで確認し、showで選択してください。");
            string id = ids[m_Selected];
            ShowConfigured(id, m_State, m_Language,
                m_RequestedWidth > 0 ? m_RequestedWidth : (m_Resolution == 0 ? 1920 : 1366),
                m_RequestedHeight > 0 ? m_RequestedHeight : (m_Resolution == 0 ? 1080 : 768));
        }

        public void ClosePreview() => Clear();

        public string CaptureConfigured(string path)
        {
            if (m_PreviewTexture == null) throw new InvalidOperationException("表示後に撮影してください。");
            string full = System.IO.Path.GetFullPath(path);
            string assets = System.IO.Path.GetFullPath(Application.dataPath).TrimEnd('/', '\\') + System.IO.Path.DirectorySeparatorChar;
            if (full.StartsWith(assets, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("画像はAssets外に保存してください。");
            var previous = RenderTexture.active;
            var image = new Texture2D(m_PreviewTexture.width, m_PreviewTexture.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = m_PreviewTexture;
                image.ReadPixels(new Rect(0, 0, image.width, image.height), 0, 0); image.Apply();
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full));
                using var output = new System.IO.FileStream(full, System.IO.FileMode.CreateNew, System.IO.FileAccess.Write);
                byte[] png = image.EncodeToPNG(); output.Write(png, 0, png.Length);
                return full;
            }
            finally { RenderTexture.active = previous; DestroyImmediate(image); }
        }

        UndoPropertyModification[] OnSourceModified(UndoPropertyModification[] changes)
        {
            if (changes.Any(c => c.currentValue.target != null && (m_Map.ContainsKey(c.currentValue.target) || c.currentValue.target is ScriptableObject))) QueueSourceRefresh();
            return changes;
        }
        void QueueSourceRefresh()
        {
            if (m_Root == null || m_RefreshQueued || EditorApplication.isPlayingOrWillChangePlaymode) return;
            m_RefreshQueued = true; EditorApplication.delayCall += RefreshAfterSourceChange;
        }
        void RefreshAfterSourceChange()
        {
            m_RefreshQueued = false;
            if (this != null && m_Root != null && !EditorApplication.isPlayingOrWillChangePlaymode) RefreshConfigured();
        }
        public void ShowSettingsPage(int page)
        {
            m_SettingsPage = Mathf.Clamp(page, 0, 3);
            ShowSelected();
        }

        void ShowSelected()
        {
            try { ShowSelectedCore(); }
            catch { Clear(); throw; }
        }

        void ShowSelectedCore()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Clear();
            if (m_Owner == null || m_Entries.Count == 0) return;
            m_Reference = m_Owner.GetComponentInParent<Canvas>();
            if (m_Reference == null) m_Reference = m_Owner.GetComponentsInChildren<Canvas>(true).FirstOrDefault();
            m_Font = m_Owner.FontSettings != null ? m_Owner.FontSettings.GetFont(m_Language) : m_Owner.GameUiFont;
            foreach (var layout in m_Owner.GetComponentsInChildren<OasResponsiveLayoutManager>(true))
            {
                m_SourceLayoutPause[layout] = layout.EditorAutomaticLayoutPaused;
                layout.EditorPauseAutomaticLayout();
            }
            // 表示専用シーンなら、クローンを通常のUGUIとして描画しながらScene保存から除外できる。
            m_PreviewScene = EditorSceneManager.NewPreviewScene();
            EditorSceneManager.SetSceneCullingMask(m_PreviewScene, EditorSceneManager.GetSceneCullingMask(m_Owner.gameObject.scene));
            m_Root = new GameObject("OasAllUiPreview", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            SceneManager.MoveGameObjectToScene(m_Root, m_PreviewScene);
            m_Root.hideFlags = HideFlags.HideInInspector;
            m_Root.TryGetComponent(out Canvas canvas);
            // 停止中はカメラスタックが初期化されないため、表示専用Canvasで重ねる。
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 2000;
            m_Root.layer = m_Reference != null ? m_Reference.gameObject.layer : 5;
            m_Root.TryGetComponent(out CanvasScaler scaler);
            if (m_Reference != null && m_Reference.TryGetComponent(out CanvasScaler originalScaler)) EditorUtility.CopySerialized(originalScaler, scaler);
            else { scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920, 1080); }
            foreach (Canvas original in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (original == canvas || !original.gameObject.scene.IsValid()) continue;
                m_Canvases[original] = original.enabled; original.enabled = false;
            }
            ModelUICameraCtrl model = FindFirstObjectByType<ModelUICameraCtrl>(FindObjectsInactive.Include);
            if (model != null)
                foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
                { m_Renderers[renderer] = renderer.forceRenderingOff; renderer.forceRenderingOff = true; }
            Entry entry = m_Entries[m_Selected];
            if (entry.Special == "save" || entry.Special == "delete")
            {
                m_DynamicRoot = SaveSlotSelectCtrl.CreateEditorPreview(canvas, m_Font, entry.Special == "delete").gameObject;
            }
            else if (entry.Special == "radial")
            {
                RectTransform root = OasGameUiStyle.Rect(m_Root.transform, "ラジアル");
                OasGameUiStyle.Stretch(root);
                var view = root.gameObject.AddComponent<OasRadialMenuView>();
                string[] tools = OasGameUiText.ToolLabels(m_Language);
                string camera = m_Language switch { LocalizationLanguage.EN => "Camera", LocalizationLanguage.CN => "视角",
                    LocalizationLanguage.RU => "Камера", LocalizationLanguage.KO => "카메라", _ => "カメラ" };
                view.Build(new[] { tools[3], tools[1], camera, tools[2], tools[0] },
                    new[] { 3, 1, 4, 2, 0 }.Select(i => OasGameUiText.RadialPurpose(m_Language, i)).ToArray(),
                    new[] { "planet", "alien", "camera", "hammer", "storefront" }, m_Font,
                    OasGameUiText.RadialHints(m_Language), m_Language);
                view.Select(4, m_State != 1);
            }
            else if (entry.Special == "casino" && model != null)
            {
                RectTransform root = OasGameUiStyle.Rect(m_Root.transform, "カジノ");
                OasGameUiStyle.Stretch(root);
                var view = root.gameObject.AddComponent<OasCasinoCanvasView>();
                view.Bind(m_Owner, model, m_Font, true, m_Language);
                m_CasinoPages = view.PreviewPages;
                m_CasinoSelected = Mathf.Clamp(m_CasinoSelected, 0, Mathf.Max(0, m_CasinoPages.Length - 1));
                if (m_CasinoPages.Length > 0) view.SetPreviewPage(m_CasinoPages[m_CasinoSelected]);
            }
            else if (entry.Special == "confirm")
                m_DynamicRoot = RetroConfirmDialog.CreateEditorPreview(canvas, m_Font).gameObject;
            else if (entry.Special == "gift")
                m_DynamicRoot = GiftPanelCtrl.CreateEditorPreview(canvas, m_Font).gameObject;
            else if (entry.Special == "terrain") BuildTerrainPresentation();
            else if (entry.Special == "tutorial") TutorialQuestCtrl.CreateEditorPreview(m_Root.transform, m_Owner, m_Language, m_Font);
            else if (entry.Special == "chinchiroturn" || entry.Special == "chinchiroreroll")
                BuildChinchiroStatus(entry.Special == "chinchiroreroll");
            else if (entry.Special == "arcade")
            {
                HouseArcadeCabinet cabinet = FindFirstObjectByType<HouseArcadeCabinet>(FindObjectsInactive.Include);
                if (cabinet == null || cabinet.GetComponentsInChildren<HouseMiniGameBase>(true).Length == 0)
                    foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs" }))
                    {
                        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                        cabinet = prefab != null ? prefab.GetComponentInChildren<HouseArcadeCabinet>(true) : null;
                        if (cabinet != null && cabinet.GetComponentsInChildren<HouseMiniGameBase>(true).Length > 0) break;
                        cabinet = null;
                    }
                HouseArcadeMenuUI.CreateEditorPreview(m_Root.transform, cabinet, m_Language, m_Font);
            }
            else if (entry.Special != null && entry.Special.StartsWith("pioneer:", StringComparison.Ordinal))
                GalaxyPioneerUI.CreateEditorPreview(m_Root.transform, m_Language, m_Font,
                    OasMiniGamePreviewSamples.Pioneer((PioneerPhase)int.Parse(entry.Special.Substring(8))));
            else if (entry.Special != null && entry.Special.StartsWith("duel:", StringComparison.Ordinal))
            {
                int page = int.Parse(entry.Special.Substring(5));
                DuelCrownUI.CreateEditorPreview(m_Root.transform, m_Language, m_Font, page,
                    OasMiniGamePreviewSamples.Duel((DuelCrownPhase)Mathf.Max(0, page - 3)));
            }
            else if (entry.Special == "hud")
            {
                OasGameHudView hud = m_Owner.GetComponentInChildren<OasGameHudView>(true);
                if (hud != null) CloneBranch(hud.transform);
                else if (m_Owner.HomeSceneParent != null) CloneBranch(m_Owner.HomeSceneParent);
                foreach (Transform child in m_Root.GetComponentsInChildren<Transform>(true))
                    if (child.name == "OasGameToolbelt" || child.name.Contains("ServiceCards")) child.gameObject.SetActive(false);
                if (hud != null)
                {
                    var roots = new SerializedObject(hud).FindProperty("m_RuntimeConditionalHudRoots");
                    for (int i = 0; roots != null && i < roots.arraySize; i++)
                        if (roots.GetArrayElementAtIndex(i).objectReferenceValue is GameObject source && m_Map.TryGetValue(source, out var copy) && copy is GameObject target) target.SetActive(false);
                }
            }
            else if (entry.Source != null)
            {
                Transform copy = CloneBranch(entry.Source);
                foreach (CanvasGroup group in copy.GetComponentsInChildren<CanvasGroup>(true)) group.alpha = 1f;
            }
            RemapReferences();
            if (entry.Special == "hud")
            {
                Transform toolbeltHost = m_Map.Values.OfType<OasResponsiveLayoutManager>()
                    .Select(layout => layout.CommonScaleRoot).FirstOrDefault(root => root != null);
                BuildToolbelt(toolbeltHost != null ? toolbeltHost : m_Root.transform);
            }
            ApplyDisplayLocalization();
            foreach (SideHudPanelLayout layout in m_Map.Values.OfType<SideHudPanelLayout>())
                layout.ApplyShopFilterLanguage(m_Font, m_Language);
            foreach (BuildInventoryHudView layout in m_Map.Values.OfType<BuildInventoryHudView>())
                layout.EditorApplyPreviewLanguage(m_Font, m_Font, m_Language);
            ApplyCatalogueSamples();
            ApplyDisplaySamples(entry);
            OasGameUiStyle.Apply(m_Root.transform, m_Font);
            if (m_DynamicRoot != null) OasGameUiStyle.Apply(m_DynamicRoot.transform, m_Font);
            ApplyLanguagePreviewFonts(entry);
            ApplySettingsPreview(entry);
            ApplyCataloguePage(entry);
            if (m_State != 0 && entry.Special != "shop" && entry.Special != "build") AddState(m_Root.transform);
            SetFlags(m_Root.transform);
            if (m_DynamicRoot != null) SetFlags(m_DynamicRoot.transform);
            RenderPreview();
            EditorApplication.QueuePlayerLoopUpdate();
            SceneView.RepaintAll();
        }

        Transform CloneBranch(Transform source)
        {
            if (m_Map.TryGetValue(source, out UnityEngine.Object existing)) return (Transform)existing;
            Transform parent = source.parent == null || source.parent.TryGetComponent<Canvas>(out _)
                ? m_Root.transform : CloneAncestors(source.parent);
            return CloneTree(source, parent, true);
        }

        static bool IsSettingsRoot(Transform source) => source != null &&
            (source.name == "SettingDialogue" || source.name == "SettingDailogue");

        void ApplySettingsPreview(Entry entry)
        {
            if (m_Owner.StartScene != null)
                ApplySettingsPreview(entry, m_Owner.StartScene.SettingElementGroup,
                    m_Owner.StartScene.SettingTabButton, m_Owner.StartScene.ControlSettingElementGroup,
                    m_Owner.StartScene.ControlSettingTabButton, m_Owner.StartScene.StartSceneTabBackground);
            if (m_Owner.Fixed?.SettingSet != null)
                ApplySettingsPreview(entry, m_Owner.Fixed.SettingSet.SettingElementGroup,
                    m_Owner.Fixed.SettingSet.SettingTabButton, m_Owner.Fixed.SettingSet.ControlSettingElementGroup,
                    m_Owner.Fixed.SettingSet.ControlSettingTabButton, m_Owner.Fixed.SettingSet.StartSceneTabBackground);
        }

        void ApplySettingsPreview(Entry entry, RectTransform[] pages, Button[] tabs,
            RectTransform controlPage, Button controlTab, Image marker)
        {
            var groups = (pages ?? Array.Empty<RectTransform>()).Where(x => x != null).ToList();
            var buttons = (tabs ?? Array.Empty<Button>()).Where(x => x != null).ToList();
            if (controlPage != null && !groups.Contains(controlPage)) groups.Add(controlPage);
            if (controlTab != null && !buttons.Contains(controlTab)) buttons.Add(controlTab);
            int selected = groups.IndexOf(entry.Source as RectTransform);
            if (selected < 0) selected = Mathf.Clamp(m_SettingsPage, 0, Mathf.Max(0, groups.Count - 1));
            for (int i = 0; i < groups.Count; i++)
                if (m_Map.TryGetValue(groups[i], out UnityEngine.Object page) && page is Transform clone)
                    clone.gameObject.SetActive(i == selected);
            for (int i = 0; i < buttons.Count; i++)
                if (m_Map.TryGetValue(buttons[i], out UnityEngine.Object tab) && tab is Button button &&
                    button.TryGetComponent(out OasSelectableView view)) view.SetPageSelected(i == selected);
            if (marker != null && m_Map.TryGetValue(marker, out UnityEngine.Object image) && image is Graphic graphic)
                foreach (Graphic child in graphic.GetComponentsInChildren<Graphic>(true)) child.enabled = false;
        }

        void BuildChinchiroStatus(bool reroll)
        {
            RectTransform panel = OasGameUiStyle.Rect(m_Root.transform, reroll ? "振り直し案内" : "手番案内");
            OasGameUiStyle.Place(panel, new Vector2(0, 1), new Vector2(36, -28), new Vector2(380, 104));
            panel.gameObject.AddComponent<Image>().color = OasHudTheme.Panel;
            string value = m_Language switch {
                LocalizationLanguage.EN => reroll ? "No hand\nRoll again 2/3" : "Dealer's turn\nRoll 1/3",
                LocalizationLanguage.CN => reroll ? "未成牌\n重掷 2/3" : "庄家回合\n掷骰 1/3",
                LocalizationLanguage.RU => reroll ? "Нет комбинации\nПовтор 2/3" : "Ход дилера\nБросок 1/3",
                LocalizationLanguage.KO => reroll ? "유효한 패 없음\n다시 굴리기 2/3" : "딜러 차례\n굴리기 1/3",
                _ => reroll ? "親は目なし\n振り直し 2/3" : "親の番\nロール 1/3"
            };
            TMP_Text text = OasGameUiStyle.Text(panel, "案内", value, reroll ? 26 : 27, m_Font);
            OasGameUiStyle.Stretch(text.rectTransform);
            text.margin = new Vector4(18, 12, 18, 12);
            text.alignment = TextAlignmentOptions.TopLeft;
            text.enableAutoSizing = true; text.fontSizeMin = 22; text.fontSizeMax = reroll ? 26 : 27;
            m_DynamicRoot = panel.gameObject;
        }

        void BuildTerrainPresentation()
        {
            // このメソッドはUIを組み立てるだけ。入力・見積もり・地形更新は呼ばない。
            FieldInfo[] fields = typeof(UIcanvasCtrl).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Where(f => f.Name.StartsWith("m_Terrain", StringComparison.Ordinal)).ToArray();
            object[] values = fields.Select(f => f.GetValue(m_Owner)).ToArray();
            RectTransform previousParent = m_Owner.HomeSceneParent;
            try
            {
                FieldInfo panel = fields.First(f => f.Name == "m_TerrainPanel");
                panel.SetValue(m_Owner, null);
                m_Owner.HomeSceneParent = (RectTransform)m_Root.transform;
                typeof(UIcanvasCtrl).GetMethod("EnsureTerrainPanel", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(m_Owner, null);
                foreach (Button button in m_Root.GetComponentsInChildren<Button>(true)) button.onClick.RemoveAllListeners();
                foreach (Slider slider in m_Root.GetComponentsInChildren<Slider>(true)) slider.onValueChanged.RemoveAllListeners();
                foreach (TMP_InputField input in m_Root.GetComponentsInChildren<TMP_InputField>(true)) input.onEndEdit.RemoveAllListeners();
            }
            finally
            {
                m_Owner.HomeSceneParent = previousParent;
                for (int i = 0; i < fields.Length; i++) fields[i].SetValue(m_Owner, values[i]);
            }
        }
        Transform CloneAncestors(Transform source)
        {
            if (m_Map.TryGetValue(source, out UnityEngine.Object existing)) return (Transform)existing;
            Transform parent = source.parent == null || source.parent.TryGetComponent<Canvas>(out _)
                ? m_Root.transform : CloneAncestors(source.parent);
            Transform clone = CloneNode(source, parent);
            if (clone.TryGetComponent(out CanvasGroup group)) group.alpha = 1;
            clone.gameObject.SetActive(true);
            return clone;
        }
        Transform CloneTree(Transform source, Transform parent, bool selected = false)
        {
            Transform clone = CloneNode(source, parent);
            clone.gameObject.SetActive(selected || source.gameObject.activeSelf);
            if (selected && clone.TryGetComponent(out CanvasGroup group)) group.alpha = 1;
            foreach (Transform child in source) CloneTree(child, clone);
            return clone;
        }
        Transform CloneNode(Transform source, Transform parent)
        {
            var go = new GameObject(source.name, typeof(RectTransform));
            go.layer = m_Root.layer;
            go.transform.SetParent(parent, false);
            RectTransform clone = (RectTransform)go.transform;
            clone.gameObject.hideFlags = HideFlags.HideInInspector;
            m_Map[source] = clone; m_Map[source.gameObject] = clone.gameObject;
            if (source is RectTransform rect)
            {
                clone.anchorMin = rect.anchorMin; clone.anchorMax = rect.anchorMax; clone.pivot = rect.pivot;
                clone.sizeDelta = rect.sizeDelta; clone.anchoredPosition3D = rect.anchoredPosition3D;
                clone.localRotation = rect.localRotation; clone.localScale = rect.localScale;
            }
            else { clone.localPosition = source.localPosition; clone.localRotation = source.localRotation; clone.localScale = source.localScale; }
            PaintCanvasUI palette = source.GetComponentInParent<PaintCanvasUI>();
            if (source.TryGetComponent(out OasPreserveArtwork _) || palette != null && palette.IsPaletteColor(source))
                clone.gameObject.AddComponent<OasPreserveArtwork>();
            foreach (Component component in source.GetComponents<Component>())
            {
                if (component == null || component is Transform || component is CanvasRenderer || component is Canvas) continue;
                Type type = component.GetType();
                // 表示専用の型だけを作る。ゲームのMonoBehaviourと操作コールバックは複製しない。
                bool display = component is Graphic || component is CanvasGroup || component is LayoutGroup ||
                    component is LayoutElement || component is ContentSizeFitter || component is AspectRatioFitter ||
                    component is Mask || component is RectMask2D || component is OasResponsiveLayoutManager || component is SideHudPanelLayout || component is BuildInventoryHudView;
                if (!display) continue;
                Component copy = clone.gameObject.AddComponent(type);
                EditorUtility.CopySerialized(component, copy);
                m_Map[component] = copy;
                if (copy is Graphic graphic) graphic.raycastTarget = false;
            }
            if (source.TryGetComponent(out Button button))
            {
                Button copy = clone.gameObject.AddComponent<Button>();
                copy.interactable = button.interactable;
                copy.transition = Selectable.Transition.None;
                m_Map[button] = copy;
            }
            // 操作部は値と描画参照だけを写し、元のイベントを複製しない。
            if (source.TryGetComponent(out Slider slider))
            {
                Slider copy = clone.gameObject.AddComponent<Slider>();
                copy.enabled = false;
                m_Map[slider] = copy;
            }
            if (source.TryGetComponent(out Toggle toggle))
            {
                Toggle copy = clone.gameObject.AddComponent<Toggle>();
                copy.enabled = false;
                m_Map[toggle] = copy;
            }
            if (source.TryGetComponent(out ScrollRect scroll))
            {
                ScrollRect copy = clone.gameObject.AddComponent<ScrollRect>();
                copy.enabled = false;
                copy.horizontal = scroll.horizontal;
                copy.vertical = scroll.vertical;
                copy.movementType = scroll.movementType;
                m_Map[scroll] = copy;
            }
            if (source.TryGetComponent(out TMP_InputField input))
            {
                TMP_InputField copy = clone.gameObject.AddComponent<TMP_InputField>();
                copy.enabled = false;
                copy.transition = Selectable.Transition.None;
                m_Map[input] = copy;
            }
            if (source.TryGetComponent(out TMP_Dropdown dropdown))
            {
                TMP_Dropdown copy = clone.gameObject.AddComponent<TMP_Dropdown>();
                copy.enabled = false;
                copy.transition = Selectable.Transition.None;
                m_Map[dropdown] = copy;
            }
            return clone;
        }
        void RemapReferences()
        {
            foreach (var pair in m_Map)
            {
                if (pair.Key is OasResponsiveLayoutManager or SideHudPanelLayout or BuildInventoryHudView && pair.Value is MonoBehaviour displayLayout)
                {
                    var serialized = new SerializedObject(displayLayout);
                    var property = serialized.GetIterator();
                    while (property.Next(true))
                    {
                        if (property.propertyType != SerializedPropertyType.ObjectReference || IsComponentIdentity(property.propertyPath)) continue;
                        var reference = property.objectReferenceValue;
                        if (reference == null || EditorUtility.IsPersistent(reference)) continue;
                        property.objectReferenceValue = m_Map.TryGetValue(reference, out var mapped) ? mapped : null;
                    }
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    displayLayout.enabled = false;
                    if (displayLayout is OasResponsiveLayoutManager layout)
                    {
                        layout.EditorResumeAutomaticLayout(true);
                        layout.SetPanelOpen(m_Entries[m_Selected].Special is "shop" or "build");
                    }
                }
                if (pair.Key is Slider source && pair.Value is Slider slider)
                {
                    slider.minValue = source.minValue; slider.maxValue = source.maxValue;
                    slider.wholeNumbers = source.wholeNumbers; slider.direction = source.direction;
                    slider.fillRect = Remapped<RectTransform>(source.fillRect);
                    slider.handleRect = Remapped<RectTransform>(source.handleRect);
                    slider.targetGraphic = Remapped<Graphic>(source.targetGraphic);
                    slider.SetValueWithoutNotify(source.value);
                }
                else if (pair.Key is Toggle original && pair.Value is Toggle toggle)
                {
                    toggle.graphic = Remapped<Graphic>(original.graphic);
                    toggle.targetGraphic = Remapped<Graphic>(original.targetGraphic);
                    toggle.SetIsOnWithoutNotify(original.isOn);
                }
                else if (pair.Key is ScrollRect scroll && pair.Value is ScrollRect scrollCopy)
                {
                    scrollCopy.content = Remapped(scroll.content);
                    scrollCopy.viewport = Remapped(scroll.viewport);
                }
                else if (pair.Key is TMP_InputField input && pair.Value is TMP_InputField inputCopy)
                {
                    inputCopy.targetGraphic = Remapped(input.targetGraphic);
                    inputCopy.textViewport = Remapped(input.textViewport);
                    inputCopy.contentType = input.contentType;
                    inputCopy.lineType = input.lineType;
                    inputCopy.characterValidation = input.characterValidation;
                    inputCopy.characterLimit = input.characterLimit;
                    inputCopy.textComponent = Remapped(input.textComponent);
                    inputCopy.placeholder = Remapped(input.placeholder);
                    inputCopy.SetTextWithoutNotify(input.text);
                }
                else if (pair.Key is TMP_Dropdown dropdown && pair.Value is TMP_Dropdown dropdownCopy)
                {
                    dropdownCopy.targetGraphic = Remapped(dropdown.targetGraphic);
                    dropdownCopy.captionText = Remapped(dropdown.captionText);
                    dropdownCopy.captionImage = Remapped(dropdown.captionImage);
                    dropdownCopy.itemText = Remapped(dropdown.itemText);
                    dropdownCopy.itemImage = Remapped(dropdown.itemImage);
                    dropdownCopy.template = Remapped(dropdown.template);
                    dropdownCopy.options = dropdown.options.Select(option => new TMP_Dropdown.OptionData(option.text, option.image, option.color)).ToList();
                    dropdownCopy.SetValueWithoutNotify(dropdown.value);
                }
            }
            foreach (Transform source in m_Map.Keys.OfType<Transform>())
            {
                if (source.TryGetComponent(out TMP_Dropdown dropdown))
                {
                    Graphic surface = Remapped<Graphic>(dropdown.targetGraphic);
                    if (surface != null) { surface.material = null; surface.color = OasHudTheme.Card; }
                    TMP_Text caption = Remapped<TMP_Text>(dropdown.captionText);
                    if (caption != null && string.IsNullOrWhiteSpace(caption.text))
                        caption.text = dropdown.options.Count > dropdown.value ? dropdown.options[dropdown.value].text : "選択してください";
                }
                if (source.TryGetComponent(out TMP_InputField field))
                {
                    Graphic surface = Remapped<Graphic>(field.targetGraphic);
                    if (surface != null) { surface.material = null; surface.color = OasHudTheme.Card; }
                }
            }
            foreach (UnityEngine.Object target in m_Map.Values.ToArray())
            {
                if (target is not Component || target is Transform) continue;
                var serialized = new SerializedObject(target);
                SerializedProperty property = serialized.GetIterator();
                while (property.Next(true))
                    if (property.propertyType == SerializedPropertyType.ObjectReference && !IsComponentIdentity(property.propertyPath) && property.objectReferenceValue != null &&
                        m_Map.TryGetValue(property.objectReferenceValue, out UnityEngine.Object replacement))
                        property.objectReferenceValue = replacement;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        static bool IsComponentIdentity(string property) => property is "m_Script" or "m_GameObject" or
            "m_CorrespondingSourceObject" or "m_PrefabInstance" or "m_PrefabAsset";

        T Remapped<T>(T source) where T : UnityEngine.Object => source != null &&
            m_Map.TryGetValue(source, out UnityEngine.Object copy) ? copy as T : null;

        T DisplayReference<T>(UnityEngine.Object source, string field) where T : UnityEngine.Object
            => Remapped(new SerializedObject(source).FindProperty(field)?.objectReferenceValue as T);

        void ApplyCataloguePage(Entry entry)
        {
            if (entry.Special != "shop" && entry.Special != "build" || entry.Source == null ||
                !entry.Source.TryGetComponent(out OasShopBuildDialog source)) return;
            bool build = entry.Special == "build";
            TMP_Text shopLabel = DisplayReference<TMP_Text>(source, "m_ShopTabLabel");
            TMP_Text buildLabel = DisplayReference<TMP_Text>(source, "m_BuildTabLabel");
            if (shopLabel != null) shopLabel.text = SampleCopy("ショップ", "Shop", "商店", "Магазин", "상점");
            if (buildLabel != null) buildLabel.text = SampleCopy("建築", "Build", "建造", "Строительство", "건축");
            RectTransform viewport = DisplayReference<RectTransform>(source, "m_PageViewport");
            RectTransform strip = DisplayReference<RectTransform>(source, "m_PageStrip");
            RectTransform shopPage = DisplayReference<RectTransform>(source, "m_ShopPage");
            RectTransform buildPage = DisplayReference<RectTransform>(source, "m_BuildPage");
            Canvas.ForceUpdateCanvases();
            if (viewport != null && strip != null)
            {
                Vector2 size = viewport.rect.size;
                strip.anchoredPosition = new Vector2(build ? -size.x : 0f, strip.anchoredPosition.y);
                strip.sizeDelta = new Vector2(size.x * 2f, size.y);
                foreach (RectTransform page in new[] { shopPage, buildPage })
                    if (page != null)
                    {
                        page.anchorMin = page.anchorMax = page.pivot = Vector2.zero;
                        page.sizeDelta = size;
                        page.anchoredPosition = new Vector2(page == buildPage ? size.x : 0f, 0f);
                        page.gameObject.SetActive(page == buildPage ? build : !build);
                        // 保存時に閉じていたページの表示本体だけを開く。テンプレートや別ページは開かない。
                        foreach (Transform child in page)
                            if (child.name == "BuildInventoryPanel" || child.name == "ShopUI") child.gameObject.SetActive(true);
                    }
            }
            foreach (string field in new[] { "m_ShopPageGroup", "m_BuildPageGroup" })
            {
                CanvasGroup group = DisplayReference<CanvasGroup>(source, field);
                if (group != null) { group.alpha = 1f; group.blocksRaycasts = false; }
            }
            foreach (string field in new[] { "m_ShopTab", "m_BuildTab" })
            {
                Button tab = DisplayReference<Button>(source, field);
                if (tab == null) continue;
                tab.interactable = true;
                foreach (Graphic graphic in tab.GetComponentsInChildren<Graphic>(true))
                    if (graphic.enabled) ShowPreviewAncestors(graphic.transform);
                OasGameUiStyle.ApplyButton(tab);
                if (tab.TryGetComponent(out OasSelectableView view)) view.SetPageSelected((field == "m_BuildTab") == build);
            }
        }

        void ApplyDisplaySamples(Entry entry)
        {
            if (entry.Special == "hud")
            {
                TMP_Text balance = DisplayReference<TMP_Text>(m_Owner, "m_ChipsHeldTMP");
                if (balance != null)
                {
                    balance.text = m_State == 1 ? "0" : "12,000";
                    ShowPreviewAncestors(balance.transform);
                    // 元の残高カードに属する表示だけを復帰し、同居する操作案内の条件は保つ。
                    var property = new SerializedObject(m_Owner).FindProperty("m_ChipsHudCanvasGroup");
                    if (property?.objectReferenceValue is CanvasGroup sourceBalance)
                        foreach (Graphic graphic in sourceBalance.GetComponentsInChildren<Graphic>(true))
                            if (graphic.enabled && graphic.GetComponentInParent<InteractionPromptGuideView>() == null &&
                                m_Map.TryGetValue(graphic, out UnityEngine.Object copy) && copy is Graphic visual)
                                ShowPreviewAncestors(visual.transform);
                }
            }
            if (entry.Source == null) return;
            string name = entry.Source.name;
            if (name == "TalkParent" && m_Map.TryGetValue(entry.Source, out UnityEngine.Object dialogueCopy))
            {
                Transform dialogue = (Transform)dialogueCopy;
                foreach (TMP_Text text in dialogue.GetComponentsInChildren<TMP_Text>(true))
                {
                    text.maxVisibleCharacters = text.maxVisibleWords = text.maxVisibleLines = int.MaxValue;
                    if (text.name == "Name") text.text = SampleCopy("会話プレビュー", "Dialogue preview", "对话预览", "Просмотр диалога", "대화 미리보기");
                    else if (text.name.StartsWith("Message", StringComparison.Ordinal))
                        text.text = SampleCopy("ここに会話文が表示されます。", "Dialogue appears here.", "对话显示在这里。", "Здесь отображается диалог.", "여기에 대화가 표시됩니다.");
                }
                string[] choices = { SampleCopy("話を聞く", "Listen", "听取", "Выслушать", "이야기 듣기"),
                    SampleCopy("スタッフについて", "About staff", "关于员工", "О персонале", "직원에 대해"),
                    SampleCopy("ショップについて", "About the shop", "关于商店", "О магазине", "상점에 대해"),
                    SampleCopy("会話を終える", "End dialogue", "结束对话", "Завершить диалог", "대화 끝내기") };
                Button[] buttons = dialogue.GetComponentsInChildren<Button>(true)
                    .Where(button => button.transform.parent?.name == "ChoiceContainer").ToArray();
                for (int i = 0; i < buttons.Length && i < choices.Length; i++)
                    foreach (TMP_Text label in buttons[i].GetComponentsInChildren<TMP_Text>(true)) label.text = choices[i];
            }
            if (name == "ChinchiroRoleListPanel" && m_Map.TryGetValue(entry.Source, out UnityEngine.Object roleCopy))
                OasGameUiStyle.Place((RectTransform)roleCopy, new Vector2(1, 0), new Vector2(-36, 96), new Vector2(560, 610));
            if (name == "MiningUI")
            {
                RectTransform panel = DisplayReference<RectTransform>(m_Owner, "m_MiningGroup.MiningDialogueParent");
                if (panel != null)
                    panel.anchoredPosition = new SerializedObject(m_Owner).FindProperty("m_MiningGroup.MiningDialogueTargetPosition").vector2Value;
                Transform list = DisplayReference<RectTransform>(m_Owner, "m_MiningGroup.MineStatusListParent");
                MineStatusCtrl template = new SerializedObject(m_Owner).FindProperty("m_MiningGroup.MineStatusPrefab")?.objectReferenceValue as MineStatusCtrl;
                if (list != null && template != null && list.childCount == 0 && m_State != 2)
                {
                    Transform row = CloneTree(template.transform, list, true);
                    if (row is RectTransform rect) rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, ((RectTransform)list).rect.width);
                    SetSampleText(template, "_nameTMP", "No. 0001");
                    SetSampleText(template, "_durationTMP", "01:37");
                    SetSampleText(template, "_chipTMP", "23");
                    SetSampleText(template, "_actionButtonTMP", SampleCopy("採掘", "Mine", "采矿", "Добыча", "채굴"));
                }
                SetSampleText(m_Owner, "m_MiningGroup.DetailWorkerNameTMP", SampleCopy("スタッフを選択してください", "Select a staff member", "请选择员工", "Выберите сотрудника", "스태프를 선택하세요"));
                SetSampleText(m_Owner, "m_MiningGroup.DetailWorkerDialogueTMP", SampleCopy("採掘を始めるか、報酬を受け取れます。", "Start mining or collect a reward.", "开始采矿或领取奖励。", "Начните добычу или получите награду.", "채굴을 시작하거나 보상을 받으세요."));
                SetSampleText(m_Owner, "m_MiningGroup.BuySpeedUpTMP", "1,000 SC");
                SetSampleText(m_Owner, "m_MiningGroup.BuyAutomaticTMP", "3,000 SC");
            }
            if (name == "LanguageDialogue")
            {
                ScrollRect scroll = m_Owner.StartScene?.LanguageScrollRect;
                RectTransform content = Remapped(scroll?.content);
                RectTransform template = m_Owner.StartScene?.LanguageButtonPrefab;
                if (content != null && template != null && content.childCount == 0)
                {
                    string[] names = { "日本語", "English", "简体中文", "Русский", "한국어" };
                    Transform first = CloneTree(template, content, true);
                    for (int i = 0; i < names.Length; i++)
                    {
                        Transform row = i == 0 ? first : Instantiate(first, content, false);
                        row.name = "PreviewLanguage" + i;
                        foreach (TMP_Text label in row.GetComponentsInChildren<TMP_Text>(true))
                        { label.text = names[i]; label.fontSize = label.fontSizeMax = 26f; label.fontSizeMin = 22f; }
                    }
                }
            }
            if (name == "TravelConfirmGroup")
            {
                SetSampleText(m_Owner, "m_GameMenu.TravelOriginText", SampleCopy("ホーム惑星", "Home planet", "家园星球", "Домашняя планета", "홈 행성"));
                SetSampleText(m_Owner, "m_GameMenu.TravelDestinationText", SampleCopy("カジノ惑星", "Casino planet", "赌场星球", "Планета казино", "카지노 행성"));
                SetSampleText(m_Owner, "m_GameMenu.TravelChipsText", "1,200 SC");
                SetDisplayLabel("OriginLabel", SampleCopy("現在地", "From", "当前位置", "Откуда", "현재 위치"));
                SetDisplayLabel("DestLabel", SampleCopy("行き先", "To", "目的地", "Куда", "목적지"));
                SetDisplayLabel("ChipsLabel", SampleCopy("所持チップ", "Chips", "持有筹码", "Фишки", "보유 칩"));
                SetButtonLabel(DisplayReference<Button>(m_Owner, "m_GameMenu.TravelConfirmButton"), SampleCopy("移動する", "Travel", "出发", "Отправиться", "이동"));
                SetButtonLabel(DisplayReference<Button>(m_Owner, "m_GameMenu.TravelCancelButton"), SampleCopy("戻る", "Back", "返回", "Назад", "뒤로"));
            }
            if (name == "SessionCloseConfirmGroup")
            {
                SetSampleText(m_Owner, "m_GameMenu.SessionCloseMessageText", SampleCopy("タイトルに戻ると、参加中のプレイヤーとの接続を終了します。", "Returning to the title ends the connection with all players.", "返回标题画面将断开所有玩家的连接。", "Возврат к заглавному экрану отключит всех игроков.", "타이틀로 돌아가면 모든 플레이어의 연결이 종료됩니다."));
                SetSampleText(m_Owner, "m_GameMenu.SessionCloseConfirmLabel", SampleCopy("終了する", "End session", "结束会话", "Завершить сеанс", "종료"));
                SetSampleText(m_Owner, "m_GameMenu.SessionCloseCancelLabel", SampleCopy("戻る", "Back", "返回", "Назад", "뒤로"));
            }
            if (name == "MultiplayerDialog" || name == "SessionHud")
            {
                RectTransform panel = DisplayReference<RectTransform>(m_Owner, "m_MultiplayerDialogPanel");
                if (panel != null) { panel.gameObject.SetActive(true); panel.anchoredPosition = new Vector2(76f, 0f); }
                SetSampleText(m_Owner, "m_SessionMemberListText", m_State == 7
                    ? SampleCopy("プレイヤー2  [ホスト]\nあなた  カジノ惑星\nプレイヤー3  ホーム惑星", "Player 2 [Host]\nYou  Casino planet\nPlayer 3  Home planet", "玩家2 [房主]\n你  赌场星球\n玩家3  家园星球", "Игрок 2 [Хост]\nВы  Планета казино\nИгрок 3  Домашняя планета", "플레이어2 [호스트]\n나  카지노 행성\n플레이어3  홈 행성")
                    : SampleCopy("あなた  [ホスト]\nプレイヤー2  カジノ惑星\nプレイヤー3  ホーム惑星", "You [Host]\nPlayer 2  Casino planet\nPlayer 3  Home planet", "你 [房主]\n玩家2  赌场星球\n玩家3  家园星球", "Вы [Хост]\nИгрок 2  Планета казино\nИгрок 3  Домашняя планета", "나 [호스트]\n플레이어2  카지노 행성\n플레이어3  홈 행성"));
                SerializedProperty members = new SerializedObject(m_Owner).FindProperty("m_SessionMemberRows");
                if (members != null && members.isArray)
                    for (int i = 0; i < members.arraySize; i++)
                    {
                        string prefix = "m_SessionMemberRows.Array.data[" + i + "].";
                        GameObject row = DisplayReference<GameObject>(m_Owner, prefix + "Root");
                        if (row == null) continue;
                        row.SetActive(i < 3);
                        SetSampleText(m_Owner, prefix + "NameText", i == 0 ? SampleCopy("あなた", "You", "你", "Вы", "나") : SampleCopy("プレイヤー", "Player ", "玩家", "Игрок ", "플레이어") + (i + 1));
                        SetSampleText(m_Owner, prefix + "TagText", i == (m_State == 7 ? 1 : 0) ? SampleCopy("ホスト", "Host", "房主", "Хост", "호스트") : SampleCopy("参加中", "Joined", "已加入", "В сеансе", "참가 중"));
                        SetSampleText(m_Owner, prefix + "LocationText", i == 1 ? SampleCopy("カジノ惑星", "Casino planet", "赌场星球", "Планета казино", "카지노 행성") : SampleCopy("ホーム惑星", "Home planet", "家园星球", "Домашняя планета", "홈 행성"));
                    }
            }
            if (name == "ChinchiroHandList")
            {
                SetSampleText(m_Owner, "Chinchiro.HandListText", SampleCopy("出目一覧\nNPC 2（親）：出目 5\nあなた：未ロール\nNPC 1：未ロール\nNPC 3：未ロール", "Rolls\nNPC 2 (Dealer): 5\nYou: not rolled\nNPC 1: not rolled\nNPC 3: not rolled", "掷骰结果\nNPC 2（庄家）：5\n你：未掷骰\nNPC 1：未掷骰\nNPC 3：未掷骰", "Броски\nNPC 2 (Дилер): 5\nВы: не бросали\nNPC 1: не бросал\nNPC 3: не бросал", "주사위 결과\nNPC 2 (딜러): 5\n나: 굴리기 전\nNPC 1: 굴리기 전\nNPC 3: 굴리기 전"));
                Button[] rows = m_Root.GetComponentsInChildren<Button>(true);
                string[] labels = {
                    SampleCopy("NPC 2（親）　出目 5", "NPC 2 (Dealer)  5", "NPC 2（庄家）  5", "NPC 2 (Дилер)  5", "NPC 2 (딜러)  5"),
                    SampleCopy("あなた　未ロール", "You  Not rolled", "你  未掷骰", "Вы  Не бросали", "나  굴리기 전"),
                    SampleCopy("NPC 1　未ロール", "NPC 1  Not rolled", "NPC 1  未掷骰", "NPC 1  Не бросал", "NPC 1  굴리기 전"),
                    SampleCopy("NPC 3　未ロール", "NPC 3  Not rolled", "NPC 3  未掷骰", "NPC 3  Не бросал", "NPC 3  굴리기 전") };
                for (int i = 0; i < rows.Length; i++)
                {
                    SetButtonLabel(rows[i], labels[Mathf.Min(i, labels.Length - 1)]);
                    foreach (Outline outline in rows[i].GetComponentsInChildren<Outline>(true)) outline.enabled = false;
                }
            }
            if (name == "RollConfirm")
                SetSampleText(m_Owner, "Chinchiro.RollConfirmText", SampleCopy("サイコロを振る\nクリックしてロールを開始", "Roll dice\nClick to start", "掷骰子\n点击开始", "Бросить кости\nНажмите для начала", "주사위 굴리기\n클릭하여 시작"));
            if (name == "Result")
                SetSampleText(m_Owner, "Chinchiro.ResultText", SampleCopy("LOSE\n−400\n親：出目 5\nあなた：ヒフミ", "LOSE\n−400\nDealer: 5\nYou: 1-2-3", "LOSE\n−400\n庄家：5\n你：1-2-3", "LOSE\n−400\nДилер: 5\nВы: 1-2-3", "LOSE\n−400\n딜러: 5\n나: 1-2-3"));
            if (name == "ChinchiroRoleListPanel")
                SetSampleText(m_Owner, "Chinchiro.RoleListText", SampleCopy("チンチロの役\nピンゾロ　1・1・1\nゾロ目　同じ目が3つ\nシゴロ　4・5・6\n通常の役　同じ目2つと、残り1つ\nヒフミ　1・2・3\n目なし　役ができていない", "Chinchiro hands\nTriple ones: 1-1-1\nTriples: three matching dice\n4-5-6\nPoint: a pair and one other die\n1-2-3\nNo hand: no valid combination", "骰宝牌型\n三个1：1-1-1\n豹子：三个相同点数\n4-5-6\n点数：一对加一个不同点数\n1-2-3\n无役：没有有效组合", "Комбинации\nТри единицы: 1-1-1\nТройка: три одинаковых числа\n4-5-6\nОчко: пара и третья кость\n1-2-3\nНет комбинации", "친치로 족보\n1-1-1\n트리플: 같은 숫자 3개\n4-5-6\n일반: 같은 숫자 2개와 나머지 1개\n1-2-3\n족보 없음"));
        }

        void ShowPreviewAncestors(Transform child)
        {
            for (Transform parent = child; parent != null && parent != m_Root.transform; parent = parent.parent)
            {
                parent.gameObject.SetActive(true);
                if (parent.TryGetComponent(out CanvasGroup group)) group.alpha = 1;
            }
        }

        string SampleCopy(string jp, string en, string cn, string ru, string ko) => m_Language switch
        { LocalizationLanguage.EN => en, LocalizationLanguage.CN => cn, LocalizationLanguage.RU => ru, LocalizationLanguage.KO => ko, _ => jp };

        void ApplyDisplayLocalization()
        {
            foreach (MultilingualText source in m_Owner.GetComponentsInChildren<MultilingualText>(true))
            {
                var serialized = new SerializedObject(source);
                TMP_Text text = DisplayReference<TMP_Text>(source, "m_TMP");
                var data = serialized.FindProperty("m_TextData")?.objectReferenceValue as TextImport.TextDataSO;
                if (text != null && data != null) text.text = data.GetText(m_Language);
            }
        }

        void ApplyLanguagePreviewFonts(Entry entry)
        {
            if (entry.Source?.name != "LanguageDialogue" || m_Owner.FontSettings == null) return;
            for (int i = 0; i < 5; i++)
                foreach (Transform row in m_Root.GetComponentsInChildren<Transform>(true))
                    if (row.name == "PreviewLanguage" + i)
                        foreach (TMP_Text text in row.GetComponentsInChildren<TMP_Text>(true))
                        {
                            TMP_FontAsset font = m_Owner.FontSettings.GetFont((LocalizationLanguage)i);
                            if (font != null) { text.font = font; text.fontSharedMaterial = font.material; }
                        }
        }

        void SetDisplayLabel(string name, string value)
        {
            foreach (TMP_Text text in m_Root.GetComponentsInChildren<TMP_Text>(true))
                if (text.name == name) text.text = value;
        }

        static void SetButtonLabel(Button button, string value)
        {
            if (button == null) return;
            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = value;
        }

        void ApplyCatalogueSamples(bool createRows = true)
        {
            Transform[] templates = m_Map.Keys.OfType<Transform>()
                .Where(t => t.name == "ShopRowTemplate" || t.name == "InventoryRowTemplate").Select(Remapped).ToArray();
            if (templates.Length == 0) return;
            BuildObjectInventory database = AssetDatabase.LoadAssetAtPath<BuildObjectInventory>("Assets/SOdata/BuildObjectDataBase.asset");
            BuildObjectData[] products = database?.BuildObjList?.Where(d => d != null && !d.ExcludeFromShop && d.BuildObjIcon != null)
                .Take(3).ToArray() ?? Array.Empty<BuildObjectData>();
            foreach (Transform template in createRows ? templates : Array.Empty<Transform>())
            {
                bool shop = template.name == "ShopRowTemplate";
                bool empty = products.Length == 0 || m_State == 2;
                template.gameObject.SetActive(!empty);
                if (empty) continue;
                for (int i = 0; i < products.Length; i++)
                {
                    // 複製元は表示専用クローン。購入や所持品の部品・イベントは含まない。
                    Transform row = i == 0 ? template : Instantiate(template, template.parent, false);
                    row.name = "見本商品" + i;
                    BuildObjectData data = products[i];
                    foreach (Image icon in row.GetComponentsInChildren<Image>(true))
                        if (icon.name == "Icon") { icon.sprite = data.BuildObjIcon; icon.color = Color.white; icon.enabled = true; }
                    foreach (TMP_Text text in row.GetComponentsInChildren<TMP_Text>(true))
                    {
                        switch (text.name)
                        {
                            case "Name": case "NameText": text.text = ProductName(data); break;
                            case "PriceText": text.text = data.Price.ToString("N0"); text.fontSize = text.fontSizeMax = 30f; text.fontSizeMin = 24f; break;
                            case "StockText": text.text = StockSample(); text.fontSize = text.fontSizeMax = 24f; text.fontSizeMin = 20f; break;
                            case "Stars": case "RarityStars": text.text = new string('★', Mathf.Clamp(data.Rarity, 1, 3)); break;
                            case "Count": text.text = "×3"; break;
                            case "Reason": text.text = string.Empty; break;
                            case "SoldOutMark": text.gameObject.SetActive(false); break;
                        }
                    }
                    if (shop && row is RectTransform rect &&
                        row.Find("PriceText") != null) ShopIconCtrl.ApplyReadableRowGeometry(rect);
                }
            }
            bool buildEmpty = m_State == 2 || products.Length == 0;
            foreach (SideHudPanelLayout layout in m_Map.Values.OfType<SideHudPanelLayout>())
                layout.SetShopFilterResult(products.Length, buildEmpty);
            foreach (TMP_Text label in m_Root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (label.name == "Count" &&
                    (label.transform.parent.name == "ShopInventoryFilters" || label.transform.parent.name == "Filters"))
                {
                    int count = buildEmpty ? 0 : products.Length;
                    label.text = SampleCopy(count + "件", count + " items", count + "项", count + " предм.", count + "개");
                }
                if (label.name == "Empty")
                {
                    label.gameObject.SetActive(buildEmpty);
                    if (buildEmpty && string.IsNullOrWhiteSpace(label.text)) label.text = m_Language switch
                    {
                        LocalizationLanguage.EN => "No items. Buy a building in the shop.",
                        LocalizationLanguage.CN => "没有物品。可在商店购买建筑。",
                        LocalizationLanguage.RU => "Нет предметов. Купите постройку в магазине.",
                        LocalizationLanguage.KO => "아이템이 없습니다. 상점에서 건물을 구매하세요.",
                        _ => "所持品がありません。ショップで建築物を購入できます。"
                    };
                }
            }
            // ヘッダーは実行時レイアウトがフォントを設定するため、クローンにも同じ読みやすさを適用する。
            foreach (TMP_Text label in m_Root.GetComponentsInChildren<TMP_Text>(true))
                if (label.name == "FilterCaption")
                {
                    label.fontSize = label.fontSizeMax = 18f; label.fontSizeMin = 14f;
                    label.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 22f);
                }
            foreach (SideHudPanelLayout source in m_Map.Keys.OfType<SideHudPanelLayout>())
            {
                // ApplyShopFilterLanguageと同様に旧見出しを空にし、保存済みの短いヘッダーへ重ねない。
                foreach (string field in new[] { "m_ShopHeading", "m_ShopDescription" })
                {
                    TMP_Text heading = DisplayReference<TMP_Text>(source, field);
                    if (heading != null) heading.text = string.Empty;
                }
                TMP_Text refresh = DisplayReference<TMP_Text>(source, "m_ShopRefreshText");
                if (refresh != null) refresh.text = SampleCopy("次の更新 00:45", "Refresh 00:45", "刷新 00:45", "Обновление 00:45", "갱신 00:45");
                TMP_Text legacy = DisplayReference<TMP_Text>(source, "m_ShopRefreshSource");
                if (legacy != null && legacy != refresh) legacy.gameObject.SetActive(false);
            }
            BuildObjectData first = m_State == 2 ? null : products.FirstOrDefault();
            SetSampleText(m_Owner, "m_ShopGroup.ProductsName", first != null ? ProductName(first) : string.Empty);
            SetSampleText(m_Owner, "m_ShopGroup.ProductsDescription", first != null ? ProductDescription(first) : string.Empty);
            SetSampleText(m_Owner, "m_ShopGroup.ProductsPrice", first != null ? first.Price.ToString("N0") : string.Empty);
            SetSampleText(m_Owner, "m_ShopGroup.StockInfoText", first != null ? StockSample() : string.Empty);
            SetSampleText(m_Owner, "m_ShopHudSelectedLabel", first != null ? SampleCopy("選択したアイテム", "Selected item", "所选物品", "Выбранный предмет", "선택한 아이템") : string.Empty);
            string rarity = first != null ? new string('★', Mathf.Clamp(first.Rarity, 0, 3)) + new string('☆', 3 - Mathf.Clamp(first.Rarity, 0, 3)) : string.Empty;
            SetSampleText(m_Owner, "m_ShopHudRarityText", first != null ? rarity + "　" + SampleCopy($"レア度 {first.Rarity}/3", $"Rarity {first.Rarity}/3", $"稀有度 {first.Rarity}/3", $"Редкость {first.Rarity}/3", $"희귀도 {first.Rarity}/3") : string.Empty);
            TMP_Text status = DisplayReference<TMP_Text>(m_Owner, "m_ShopHudPurchaseStatusText");
            if (status != null)
            {
                status.text = first == null ? string.Empty : m_State == 1
                    ? SampleCopy("チップが不足しています", "Not enough chips", "筹码不足", "Недостаточно фишек", "칩이 부족합니다")
                    : SampleCopy("購入できます", "Available", "可以购买", "Можно купить", "구매할 수 있습니다");
                status.color = m_State == 1 ? new Color32(218, 101, 85, 255) : new Color32(122, 199, 157, 255);
            }
            SetSampleIcon(m_Owner, "m_ShopHudDetailIcon", first != null ? first.BuildObjIcon : null);
            foreach (BuildInventoryHudView source in m_Map.Keys.OfType<Transform>()
                .Select(t => t.TryGetComponent(out BuildInventoryHudView view) ? view : null).Where(v => v != null))
            {
                if (buildEmpty)
                {
                    foreach (string field in new[] { "m_DetailName", "m_DetailDescription", "m_DetailCounts", "m_DetailReason", "m_DetailStars" })
                        SetSampleText(source, field, string.Empty);
                    SetSampleIcon(source, "m_DetailIcon", null);
                    continue;
                }
                SetSampleText(source, "m_DetailName", ProductName(first));
                SetSampleText(source, "m_DetailDescription", ProductDescription(first));
                SetSampleText(source, "m_DetailStars", SampleCopy($"レア度 {first.Rarity}/3", $"Rarity {first.Rarity}/3", $"稀有度 {first.Rarity}/3", $"Редкость {first.Rarity}/3", $"희귀도 {first.Rarity}/3"));
                SetSampleText(source, "m_DetailCounts", SampleCopy("未配置 ×3", "Not placed ×3", "未放置 ×3", "Не размещено ×3", "미배치 ×3"));
                SetSampleText(source, "m_DetailReason", m_State == 1 ? SampleCopy("現在地では配置できません", "Cannot place here", "无法在此放置", "Нельзя разместить здесь", "현재 위치에 배치할 수 없습니다") : string.Empty);
                SetSampleIcon(source, "m_DetailIcon", first.BuildObjIcon);
            }
        }

        string StockSample() => m_Language switch
        {
            LocalizationLanguage.EN => "Stock 3 / 3", LocalizationLanguage.CN => "剩余 3 / 3",
            LocalizationLanguage.RU => "Осталось 3 / 3", LocalizationLanguage.KO => "재고 3 / 3", _ => "残り 3 / 3"
        };

        string ProductName(BuildObjectData data) => data.BuildObjNameText != null ? data.BuildObjNameText.GetText(m_Language) : data.name;
        string ProductDescription(BuildObjectData data) => data.BuildObjDescriptionText != null ? data.BuildObjDescriptionText.GetText(m_Language) : string.Empty;
        void SetSampleText(UnityEngine.Object source, string property, string value)
        {
            var reference = new SerializedObject(source).FindProperty(property)?.objectReferenceValue as TMP_Text;
            // カジノ参照はAwakeで所有者へ結線されるため、停止中は保存済みバンドルから読む。
            if (reference == null && source == m_Owner && property.StartsWith("Chinchiro.", StringComparison.Ordinal))
                foreach (CasinoGameUiBundle bundle in m_Owner.GetComponentsInChildren<CasinoGameUiBundle>(true))
                {
                    reference = new SerializedObject(bundle).FindProperty(property)?.objectReferenceValue as TMP_Text;
                    if (reference != null) break;
                }
            TMP_Text copy = Remapped(reference);
            if (copy != null)
            {
                // 見本は内容だけを差し替え、実画面の文字サイズと折返し条件を保持する。
                copy.text = value;
            }
        }
        void SetSampleIcon(UnityEngine.Object source, string property, Sprite value)
        {
            var reference = new SerializedObject(source).FindProperty(property)?.objectReferenceValue as Image;
            Image copy = Remapped(reference);
            if (copy != null) { copy.sprite = value; copy.color = Color.white; copy.enabled = value != null; }
        }

        void BuildToolbelt(Transform parent)
        {
            RectTransform root = OasGameUiStyle.Rect(parent, "OasGameToolbelt");
            OasGameUiStyle.Place(root, Vector2.zero, new Vector2(36, 94), new Vector2(510, 118));
            string[] names = OasGameUiText.ToolLabels(m_Language);
            string[] icons = { "storefront", "alien", "hammer", "planet" };
            for (int i = 0; i < 4; i++)
            {
                RectTransform item = OasGameUiStyle.Rect(root, "Tool" + i);
                OasGameUiStyle.Place(item, Vector2.zero, new Vector2(i * 130, 0), new Vector2(118, 112));
                item.gameObject.AddComponent<Image>().color = OasHudTheme.Card;
                OasGameUiStyle.ReplaceIcon(item, icons[i], new Vector2(0, 22), 37);
                TMP_Text label = OasGameUiStyle.Text(item, "Name", names[i], 21, m_Font);
                OasGameUiStyle.Place(label.rectTransform, new Vector2(.5f, 0), new Vector2(0, 5), new Vector2(118, 36));
                label.alignment = TextAlignmentOptions.Center;
            }
        }
        void AddState(Transform parent)
        {
            // 長文と役割は本体の見本データに反映し、警告欄を追加しない。
            if (m_State < 1 || m_State > 4) return;
            string[] samples = { "",
                SampleCopy("チップが足りません。賭け額を下げるか、スタッフの採掘報酬を受け取ってください。", "Not enough chips. Lower your bet or collect mining rewards.", "筹码不足。请降低下注额或领取采矿奖励。", "Недостаточно фишек. Уменьшите ставку или получите награду за добычу.", "칩이 부족합니다. 베팅을 줄이거나 채굴 보상을 받으세요."),
                SampleCopy("所持品がありません。ショップで建築物を購入できます。", "No items. Buy buildings in the shop.", "没有物品。可在商店购买建筑。", "Нет предметов. Купите постройки в магазине.", "보유 아이템이 없습니다. 상점에서 건축물을 구매하세요."),
                SampleCopy("他のプレイヤーの手番です。卓の進行をお待ちください。", "Another player's turn. Wait for the table.", "其他玩家的回合。请等待。", "Ход другого игрока. Подождите.", "다른 플레이어의 차례입니다. 기다려 주세요."),
                SampleCopy("ラウンド終了。再戦するか、離席を選べます。", "Round over. Play again or leave the table.", "本轮结束。可再次游戏或离席。", "Раунд окончен. Играйте снова или покиньте стол.", "라운드 종료. 다시 플레이하거나 자리를 떠나세요.") };
            TMP_Text text = OasGameUiStyle.Text(parent, "プレビュー補足", samples[m_State], 25, m_Font);
            OasGameUiStyle.Place(text.rectTransform, new Vector2(.5f, 0), new Vector2(0, 28), new Vector2(1000, 60));
            text.alignment = TextAlignmentOptions.Center;
        }
        public void Clear()
        {
            OasAllUiPreviewImageWindow.SetTexture(null);
            if (m_PreviewCamera != null) m_PreviewCamera.targetTexture = null;
            if (m_DynamicRoot != null) DestroyImmediate(m_DynamicRoot);
            if (m_Root != null) DestroyImmediate(m_Root);
            if (m_PreviewScene.IsValid()) EditorSceneManager.ClosePreviewScene(m_PreviewScene);
            m_PreviewScene = default;
            m_PreviewCamera = null;
            if (m_PreviewTexture != null) { m_PreviewTexture.Release(); DestroyImmediate(m_PreviewTexture); }
            m_PreviewTexture = null;
            foreach (var pair in m_Canvases) if (pair.Key != null) pair.Key.enabled = pair.Value;
            foreach (var pair in m_Renderers) if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value;
            m_Canvases.Clear(); m_Renderers.Clear(); m_Map.Clear();
            foreach (var pair in m_SourceLayoutPause)
                if (pair.Key != null && !pair.Value) pair.Key.EditorResumeAutomaticLayout(true);
            m_SourceLayoutPause.Clear();
            m_Root = m_DynamicRoot = null;
        }
        static void SetFlags(Transform root)
        {
            root.gameObject.hideFlags = HideFlags.HideInInspector;
            foreach (Transform child in root) SetFlags(child);
        }

        void RenderPreview()
        {
            if (m_Root == null || !m_PreviewScene.IsValid()) return;
            if (m_DynamicRoot != null && m_DynamicRoot.scene != m_PreviewScene)
            {
                m_DynamicRoot.transform.SetParent(null, false);
                SceneManager.MoveGameObjectToScene(m_DynamicRoot, m_PreviewScene);
            }
            // 動的UIは親のレイヤーを継承しない。全表示部品を専用カメラの対象へ揃える。
            foreach (Transform child in m_Root.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = m_Root.layer;
            if (m_DynamicRoot != null)
                foreach (Transform child in m_DynamicRoot.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = m_Root.layer;
            int width = m_RequestedWidth > 0 ? m_RequestedWidth : (m_Resolution == 0 ? 1920 : 1366);
            int height = m_RequestedHeight > 0 ? m_RequestedHeight : (m_Resolution == 0 ? 1080 : 768);
            if (m_PreviewCamera == null)
            {
                var cameraObject = new GameObject("OasUiDisplayCamera", typeof(Camera));
                SceneManager.MoveGameObjectToScene(cameraObject, m_PreviewScene);
                cameraObject.TryGetComponent(out m_PreviewCamera);
                m_PreviewCamera.enabled = false;
                m_PreviewCamera.orthographic = true;
                m_PreviewCamera.clearFlags = CameraClearFlags.SolidColor;
                m_PreviewCamera.backgroundColor = OasHudTheme.Panel;
                m_PreviewCamera.cullingMask = 1 << m_Root.layer;
                m_PreviewCamera.nearClipPlane = .1f;
                m_PreviewCamera.farClipPlane = 100f;
                m_PreviewCamera.transform.position = new Vector3(0, 0, -20);
                m_PreviewCamera.overrideSceneCullingMask = EditorSceneManager.GetSceneCullingMask(m_PreviewScene);
            }
            if (m_PreviewTexture == null || m_PreviewTexture.width != width || m_PreviewTexture.height != height)
            {
                OasAllUiPreviewImageWindow.SetTexture(null);
                m_PreviewCamera.targetTexture = null;
                if (m_PreviewTexture != null) { m_PreviewTexture.Release(); DestroyImmediate(m_PreviewTexture); }
                m_PreviewTexture = new RenderTexture(width, height, 24) { hideFlags = HideFlags.HideAndDontSave };
                m_PreviewTexture.Create();
                m_PreviewCamera.targetTexture = m_PreviewTexture;
            }
            float scale = PreviewScale(width, height);
            m_PreviewCamera.orthographicSize = height / (2f * scale);
            var canvases = m_Root.GetComponentsInChildren<Canvas>(true).ToList();
            if (m_DynamicRoot != null) canvases.AddRange(m_DynamicRoot.GetComponentsInChildren<Canvas>(true));
            foreach (Canvas canvas in canvases.Distinct())
            {
                if (canvas.rootCanvas != canvas) continue;
                if (canvas.TryGetComponent(out CanvasScaler scaler)) scaler.enabled = false;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = m_PreviewCamera;
                canvas.planeDistance = 1f;
                canvas.scaleFactor = scale;
                var rect = (RectTransform)canvas.transform;
                rect.sizeDelta = new Vector2(width / scale, height / scale);
                rect.localScale = Vector3.one;
                rect.SetPositionAndRotation(new Vector3(0, 0, -19), Quaternion.identity);
            }
            Canvas.ForceUpdateCanvases();
            foreach (var layout in m_Map.Values.OfType<OasResponsiveLayoutManager>()) layout.ApplyLayoutNow();
            Canvas.ForceUpdateCanvases();
            ApplyCataloguePage(m_Entries[m_Selected]);
            Canvas.ForceUpdateCanvases();
            var responsive = m_Map.Values.OfType<OasResponsiveLayoutManager>().FirstOrDefault();
            foreach (var layout in m_Map.Values.OfType<SideHudPanelLayout>())
            {
                layout.ApplySavedViewportLayout(responsive != null && responsive.IsCompact);
                layout.EditorApplySavedShopTextStyle();
            }
            foreach (var layout in m_Map.Values.OfType<BuildInventoryHudView>()) layout.SetCompactLayout(responsive != null && responsive.IsCompact);
            ApplyCatalogueSamples(false);
            ApplyLongTextSample();
            if (m_Entries[m_Selected].Special == "shop" && DisplayReference<TMP_Text>(m_Owner, "m_ShopGroup.ProductsDescription") is TMP_Text description)
                description.text = NpcDialogueLineBreaker.BalanceTwoLines(description.text,
                    description.rectTransform.rect.width - description.margin.x - description.margin.z,
                    value => description.GetPreferredValues(value, Mathf.Infinity, Mathf.Infinity).x);
            Canvas.ForceUpdateCanvases();
            // 停止中のTMPは次のフレームを待つため、変更後の文字と矩形から表示メッシュを確定する。
            foreach (TMP_Text text in m_Root.GetComponentsInChildren<TMP_Text>(true))
            { text.isOrthographic = true; text.ForceMeshUpdate(true, true); }
            if (m_DynamicRoot != null)
                foreach (TMP_Text text in m_DynamicRoot.GetComponentsInChildren<TMP_Text>(true))
                { text.isOrthographic = true; text.ForceMeshUpdate(true, true); }
            Canvas.ForceUpdateCanvases();
            // 商品選択直後と同じ先頭位置へ揃える。表示専用ScrollRectなので入力・元イベントは動かさない。
            foreach (ScrollRect scroll in m_Map.Values.OfType<ScrollRect>())
                if (scroll.content != null) scroll.normalizedPosition = new Vector2(0f, 1f);
            m_PreviewCamera.Render();
            OasAllUiPreviewImageWindow.SetTexture(m_PreviewTexture);
            Repaint();
        }

        float PreviewScale(int width, int height)
        {
            if (m_Reference == null || !m_Reference.TryGetComponent(out CanvasScaler scaler))
                return Mathf.Min(width / 1920f, height / 1080f);
            if (scaler.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize) return Mathf.Max(.01f, scaler.scaleFactor);
            float x = width / Mathf.Max(1f, scaler.referenceResolution.x);
            float y = height / Mathf.Max(1f, scaler.referenceResolution.y);
            return scaler.screenMatchMode switch
            {
                CanvasScaler.ScreenMatchMode.Expand => Mathf.Min(x, y),
                CanvasScaler.ScreenMatchMode.Shrink => Mathf.Max(x, y),
                _ => Mathf.Pow(2f, Mathf.Lerp(Mathf.Log(x, 2f), Mathf.Log(y, 2f), scaler.matchWidthOrHeight))
            };
        }
        static string Friendly(string name) => name switch
        {
            "StartSceneParent" => "タイトル全体", "StartDialogue" => "タイトル操作", "SettingDialogue" or "SettingDailogue" => "設定",
            "MiningUI" => "スタッフ", "ShopUI" => "ショップ", "BuildUI" => "建築操作", "BuildDialogue" => "建築一覧",
            "GameMenuGroup" => "ゲームメニュー", "TravelConfirmGroup" => "惑星移動確認", "FeedbackGroup" => "フィードバック",
            "TableLobby" => "卓の待機ロビー", "LanguageDialogue" => "言語選択", "FriendDialogue" => "フレンド",
            "Form" => "フィードバック入力", "ConsentGroup" => "フィードバック送信の確認", "SystemHomeGroup" => "システムメニュー",
            "MenuHome" => "ゲームメニュー", "SessionCloseConfirmGroup" => "セッション終了確認", "MultiplayerDialog" => "マルチプレイ",
            "SessionHud" => "参加メンバー", "PaletteRoot" => "お絵描き", "ChinchiroHandList" => "チンチロ・出目一覧",
            "RollConfirm" => "チンチロ・ロール操作", "Result" => "チンチロ・結果", "ChinchiroRoleListPanel" => "チンチロ・役一覧",
            _ => name
        };
    }

    /// <summary>UGUIの実際の描画結果を表示する。ゲーム入力や初期化は実行しない。</summary>
    public sealed class OasAllUiPreviewImageWindow : EditorWindow
    {
        static OasAllUiPreviewImageWindow s_Window;
        RenderTexture m_Texture;
        public static void Open(RenderTexture texture)
        {
            s_Window = GetWindow<OasAllUiPreviewImageWindow>("UI表示");
            s_Window.minSize = new Vector2(640, 360);
            s_Window.m_Texture = texture;
            s_Window.Show();
        }
        public static void SetTexture(RenderTexture texture)
        {
            if (s_Window == null) return;
            s_Window.m_Texture = texture;
            s_Window.Repaint();
        }
        void OnDisable() { if (s_Window == this) s_Window = null; }
        void OnGUI()
        {
            if (m_Texture == null) { EditorGUILayout.LabelField("UIプレビューで画面を選択してください。"); return; }
            EditorGUI.DrawPreviewTexture(new Rect(0, 0, position.width, position.height), m_Texture, null, ScaleMode.ScaleToFit);
        }
    }
}
