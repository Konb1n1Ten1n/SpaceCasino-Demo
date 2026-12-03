using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SpaceCasino.RabbitHomeworld;
using SpaceCasino.UI;
using TextImport;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SpaceCasino.EditorTools
{
    public static class DialogueQuestUiAuthoring
    {
        const string TextRoot = "Assets/SOdata/RabbitHomeworld/Text/";
        const string ContentPath = "Assets/SOdata/RabbitHomeworld/RabbitHomeworldContent.asset";
        const string CsvPath = "Assets/Scripts/TextImport/CSV/RabbitHomeworldImport.csv";
        public static readonly string[][] QuestTextRows =
        {
            new[] { "quest_menu_title", "依頼", "Tasks", "委托", "Поручения", "의뢰" },
            new[] { "quest_menu_empty", "受注中の依頼はありません", "No active tasks", "没有进行中的委托", "Нет активных поручений", "진행 중인 의뢰가 없습니다" },
            new[] { "quest_state_active", "進行中", "In progress", "进行中", "В процессе", "진행 중" },
            new[] { "quest_state_report", "報告待ち", "Ready to report", "待报告", "Пора отчитаться", "보고 대기" },
            new[] { "quest_next_seeds", "配達道具店の店員に種の袋を渡す", "Hand the seed bag to the delivery shopkeeper", "把种子袋交给配送用具店的店员", "Передать семена хозяину лавки для курьеров", "배달 도구점 점원에게 씨앗 주머니 전달하기" },
            new[] { "quest_next_part", "平原の道沿いで丸い部品を探して調べる", "Find and inspect the round part beside the path in the plains", "在平原的路边找到圆形零件并调查", "Найти и осмотреть круглую деталь у тропы на равнине", "평원의 길가에서 둥근 부품을 찾아 조사하기" },
            new[] { "quest_next_waymark", "丘の道しるべ灯を調べて点ける", "Inspect and light the waymark on the hill", "调查并点亮山丘上的路标灯", "Осмотреть и зажечь фонарь-указатель на холме", "언덕의 길잡이 등불을 조사해 켜기" },
            new[] { "quest_report0", "園芸屋の店員に話しかけて「頼み事を報告する」を選ぶ", "Speak to the gardener and select ‘Report back’", "与园艺店店员交谈并选择“报告完成”", "Поговорить с садовником и выбрать «Сообщить о выполнении»", "원예점 점원에게 말을 걸어 ‘완료 보고’ 선택하기" },
            new[] { "quest_report1", "灯り工房の店員に話しかけて「頼み事を報告する」を選ぶ", "Speak to the lantern maker and select ‘Report back’", "与灯具工坊店员交谈并选择“报告完成”", "Поговорить с мастером фонарей и выбрать «Сообщить о выполнении»", "등불 공방 점원에게 말을 걸어 ‘완료 보고’ 선택하기" },
            new[] { "quest_report2", "配達道具店の店員に話しかけて「頼み事を報告する」を選ぶ", "Speak to the delivery shopkeeper and select ‘Report back’", "与配送用具店店员交谈并选择“报告完成”", "Поговорить с хозяином лавки для курьеров и выбрать «Сообщить о выполнении»", "배달 도구점 점원에게 말을 걸어 ‘완료 보고’ 선택하기" },
            new[] { "quest_menu_hint", "Tab→依頼で確認できます。", "Check your tasks in Tab → Tasks.", "可在Tab→委托中查看。", "Список доступен в Tab → Поручения.", "Tab→의뢰에서 확인할 수 있습니다." }
        };

        [MenuItem("Tools/SpaceCasino/会話UIと依頼一覧を更新")]
        public static void Apply()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Play Mode中は会話UIを保存できません。");
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new InvalidOperationException("未保存のシーンがあるため、会話UIの更新を中止しました。");
            var scene = SceneManager.GetActiveScene();
            var ui = Object.FindFirstObjectByType<UIcanvasCtrl>(FindObjectsInactive.Include);
            if (scene.path != "Assets/Scenes/HomeScene.unity" || ui == null)
                throw new InvalidOperationException("HomeSceneの会話UIが見つかりません。");
            var so = new SerializedObject(ui);
            var npc = so.FindProperty("m_NpcDialogueGroup");
            var root = (RectTransform)npc.FindPropertyRelative("DialogueParent").objectReferenceValue;
            var frame = root.Find("BackGround") as RectTransform;
            var speaker = (TMP_Text)npc.FindPropertyRelative("NpcNameTMP").objectReferenceValue;
            var body = (TMP_Text)npc.FindPropertyRelative("LineTMP").objectReferenceValue;
            var choices = (RectTransform)npc.FindPropertyRelative("ChoiceContainer").objectReferenceValue;
            var buttonsProperty = npc.FindPropertyRelative("ChoiceButtons");
            var buttons = Enumerable.Range(0, buttonsProperty.arraySize)
                .Select(i => (Button)buttonsProperty.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
            var next = (Button)npc.FindPropertyRelative("NextButton").objectReferenceValue;
            var layout = CompactNpcDialogueLayout.Configure(frame, speaker, body, choices, buttons, next);
            if (layout == null) throw new InvalidOperationException("HomeSceneの会話UIが見つかりません。");
            frame.SetAsLastSibling();
            npc.FindPropertyRelative("Layout").objectReferenceValue = layout;
            SynchronizeQuestTexts();
            ConfigureQuestMenu(so, speaker.font);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(ui);
            UpdateRabbitPrefab(frame);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        public static void ConfigureRabbitPanel(RabbitHomeworldPanel panel)
        {
            var frame = panel.DialogueLayout != null ? panel.DialogueLayout.Frame : (RectTransform)panel.Header.transform.parent;
            frame.anchorMin = Vector2.zero;
            frame.anchorMax = Vector2.right;
            frame.pivot = new Vector2(.5f, 0f);
            frame.anchoredPosition = Vector2.zero;
            frame.sizeDelta = new Vector2(0f, CompactNpcDialogueLayout.FrameHeight);
            if (panel.TryGetComponent<Image>(out var dim)) dim.color = RetroUiFactory.ScreenDim;
            var choiceRoot = frame.Find("Choices") as RectTransform;
            if (choiceRoot == null)
            {
                choiceRoot = new GameObject("Choices", typeof(RectTransform)).transform as RectTransform;
                choiceRoot.SetParent(frame, false);
            }
            panel.DialogueLayout = CompactNpcDialogueLayout.Configure(frame, panel.Header, panel.Body,
                choiceRoot, panel.Buttons, null, panel.Footer);
        }

        static void UpdateRabbitPrefab(RectTransform homeFrame)
        {
            const string path = "Assets/Prefabs/RabbitHomeworld/RabbitModal.prefab";
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                root.TryGetComponent<RabbitHomeworldPanel>(out var panel);
                ConfigureRabbitPanel(panel);
                var frame = panel.DialogueLayout.Frame;
                frame.anchorMin = homeFrame.anchorMin;
                frame.anchorMax = homeFrame.anchorMax;
                frame.pivot = homeFrame.pivot;
                frame.anchoredPosition = homeFrame.anchoredPosition;
                frame.sizeDelta = homeFrame.sizeDelta;
                panel.DialogueLayout.Refresh();
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static void ConfigureQuestMenu(SerializedObject so, TMP_FontAsset font)
        {
            var menu = so.FindProperty("m_GameMenu");
            var mining = (Button)menu.FindPropertyRelative("MiningButton").objectReferenceValue;
            var menuRoot = (CanvasGroup)menu.FindPropertyRelative("MenuRootGroup").objectReferenceValue;
            var buttonProperty = so.FindProperty("m_QuestMenuButton");
            var button = buttonProperty.objectReferenceValue as Button;
            if (button == null)
            {
                button = Object.Instantiate(mining, mining.transform.parent);
                button.name = "QuestMenuButton";
                button.onClick = new Button.ButtonClickedEvent();
                var rect = (RectTransform)button.transform;
                rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, -288f);
                var list = (RectTransform)mining.transform.parent;
                float oldHeight = list.rect.height;
                float height = Mathf.Max(oldHeight, 370f);
                list.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                list.anchoredPosition -= new Vector2(0f, (height - oldHeight) * (1f - list.pivot.y));
                buttonProperty.objectReferenceValue = button;
            }
            var title = AssetDatabase.LoadAssetAtPath<TextDataSO>(TextRoot + "Rabbit_quest_menu_title.asset");
            PlanetQuestJournalView.SetQuestMenuCaption(button, title.GetText(LocalizationLanguage.JP));
            var pageProperty = so.FindProperty("m_QuestJournalView");
            var page = pageProperty.objectReferenceValue as PlanetQuestJournalView;
            if (page == null)
            {
                var background = RetroUiFactory.CreateImage(menuRoot.transform, "QuestJournal", OasHudTheme.For(menuRoot.transform).Panel, true);
                var rect = background.rectTransform;
                rect.anchorMin = new Vector2(.16f, .1f);
                rect.anchorMax = new Vector2(.84f, .9f);
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                RetroUiFactory.AddFrame(rect, 2, OasHudTheme.Action);
                page = background.gameObject.AddComponent<PlanetQuestJournalView>();
                page.Title = RetroUiFactory.CreateText(rect, "Title", "", 36f, TextAlignmentOptions.TopLeft, font);
                StretchBand(page.Title.rectTransform, 24f, 54f);
                var viewport = RetroUiFactory.CreateImage(rect, "Viewport", Color.white, true);
                viewport.rectTransform.anchorMin = Vector2.zero;
                viewport.rectTransform.anchorMax = Vector2.one;
                viewport.rectTransform.offsetMin = new Vector2(32f, 104f);
                viewport.rectTransform.offsetMax = new Vector2(-32f, -96f);
                viewport.gameObject.AddComponent<Mask>().showMaskGraphic = false;
                page.Scroll = viewport.gameObject.AddComponent<ScrollRect>();
                page.Scroll.viewport = viewport.rectTransform;
                page.Scroll.horizontal = false;
                page.Scroll.inertia = false;
                page.Scroll.scrollSensitivity = 48f;
                page.Scroll.movementType = ScrollRect.MovementType.Clamped;
                var rows = new GameObject("Rows", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
                page.Rows = (RectTransform)rows.transform;
                page.Rows.SetParent(viewport.transform, false);
                page.Rows.anchorMin = Vector2.up;
                page.Rows.anchorMax = Vector2.one;
                page.Rows.pivot = new Vector2(.5f, 1f);
                page.Rows.sizeDelta = Vector2.zero;
                rows.TryGetComponent<VerticalLayoutGroup>(out var group);
                group.spacing = 28f;
                group.childControlWidth = group.childControlHeight = true;
                group.childForceExpandWidth = true;
                group.childForceExpandHeight = false;
                rows.TryGetComponent<ContentSizeFitter>(out var fitter);
                fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                page.Scroll.content = page.Rows;
                page.RowTemplate = RetroUiFactory.CreateText(page.Rows, "RowTemplate", "", 28f, TextAlignmentOptions.TopLeft, font);
                page.RowTemplate.raycastTarget = false;
                page.RowTemplate.gameObject.SetActive(false);
                page.Empty = RetroUiFactory.CreateText(viewport.transform, "Empty", "", 32f, TextAlignmentOptions.TopLeft, font);
                RetroUiFactory.Stretch(page.Empty.rectTransform);
                page.Empty.raycastTarget = false;
                page.BackButton = RetroUiFactory.CreateButton(rect, "Back", "", 32f, font, null);
                var back = (RectTransform)page.BackButton.transform;
                back.anchorMin = back.anchorMax = back.pivot = Vector2.zero;
                back.anchoredPosition = new Vector2(32f, 24f);
                back.sizeDelta = new Vector2(200f, 52f);
                pageProperty.objectReferenceValue = page;
            }
            page.TitleData = title;
            page.EmptyData = AssetDatabase.LoadAssetAtPath<TextDataSO>(TextRoot + "Rabbit_quest_menu_empty.asset");
            page.BackData = AssetDatabase.LoadAssetAtPath<TextDataSO>("Assets/Scripts/TextImport/OutputData/HomeSceneUI/SaveSlot_Back.asset");
            page.Refresh();
            page.gameObject.SetActive(false);
        }

        static void StretchBand(RectTransform rect, float top, float height)
        {
            rect.anchorMin = Vector2.up;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -top);
            rect.sizeDelta = new Vector2(-64f, height);
        }

        public static void SynchronizeQuestTexts()
        {
            var languages = new[] { LocalizationLanguage.JP, LocalizationLanguage.EN, LocalizationLanguage.CN, LocalizationLanguage.RU, LocalizationLanguage.KO };
            var content = AssetDatabase.LoadAssetAtPath<RabbitHomeworldContent>(ContentPath);
            var entries = new List<RabbitHomeworldText>(content.Texts);
            string originalCsv = File.ReadAllText(CsvPath);
            string lineEnding = originalCsv.Contains("\r\n") ? "\r\n" : "\n";
            var csv = originalCsv.Split(new[] { lineEnding }, StringSplitOptions.None).ToList();
            foreach (var row in QuestTextRows)
            {
                string key = "Rabbit_" + row[0];
                string path = TextRoot + key + ".asset";
                var text = AssetDatabase.LoadAssetAtPath<TextDataSO>(path);
                if (text == null)
                {
                    text = ScriptableObject.CreateInstance<TextDataSO>();
                    AssetDatabase.CreateAsset(text, path);
                }
                text.key = key;
                text.translations.Clear();
                for (int i = 0; i < languages.Length; i++)
                    text.translations.Add(new TranslationData { language = languages[i], text = row[i + 1] });
                EditorUtility.SetDirty(text);
                AssetDatabase.SaveAssetIfDirty(text);
                var entry = entries.Find(x => x != null && x.Key == row[0]);
                if (entry == null) entries.Add(new RabbitHomeworldText { Key = row[0], Text = text });
                else entry.Text = text;
                string line = string.Join(",", new[] { key, row[1], row[1], row[2], row[3], row[4], row[5], "", "TRUE" }
                    .Select(x => "\"" + x.Replace("\"", "\"\"") + "\""));
                int index = csv.FindIndex(x => x.StartsWith(key + ",", StringComparison.Ordinal) || x.StartsWith("\"" + key + "\",", StringComparison.Ordinal));
                if (index < 0)
                    csv.Insert(csv.Count > 0 && csv[csv.Count - 1].Length == 0 ? csv.Count - 1 : csv.Count, line);
                else csv[index] = line;
            }
            content.Texts = entries.ToArray();
            EditorUtility.SetDirty(content);
            AssetDatabase.SaveAssetIfDirty(content);
            File.WriteAllText(CsvPath, string.Join(lineEnding, csv), new UTF8Encoding(true));
            AssetDatabase.ImportAsset(CsvPath);
        }
    }
}
