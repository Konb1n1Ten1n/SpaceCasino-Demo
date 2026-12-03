using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// クローズドベータテスト（CBT）用デバッグウィンドウ
/// Tools > SpaceCasino > CBT Debug Window から起動
/// </summary>
public class ClosedBetaDebugWindow : EditorWindow
    {
        // ------------------------------------------------------------------ //
        // Constants
        // ------------------------------------------------------------------ //
        private const string PrefKeyNpcCsvFolder = "CBT_NpcCsvFolder";
        private const string PrefKeyNpcDialogueSoFolder = "CBT_NpcDialogueSoFolder";
        private const string PrefKeyBuildObjectDataBasePath = "CBT_BuildObjectDataBasePath";
        private const string PrefKeyBuildObjectDataFolder = "CBT_BuildObjectDataFolder";
        private const string DefaultBuildObjectDataBasePath = "Assets/SOdata/BuildObjectDataBase.asset";
        private const string DefaultBuildObjectDataFolder = "Assets/SOdata/BuildObjectDatas";
        private const int BuildObjectDataBaseTabIndex = 3;
        private const int TabCount = 4;

        // ------------------------------------------------------------------ //
        // Tabs
        // ------------------------------------------------------------------ //
        private int _selectedTab = 0;
        private readonly Vector2[] _tabScrollPositions = new Vector2[TabCount];
        private readonly string[] _tabLabels = { "CBT 設定", "NPC 会話 CSV", "NPC スポーン状態" };
        private readonly string[] _secondTabLabels = { "BuildObjectDataBase" };

        // ------------------------------------------------------------------ //
        // CBT Settings
        // ------------------------------------------------------------------ //
        private ClosedBetaConfigSO _closedBetaConfig;

        // ------------------------------------------------------------------ //
        // NPC Dialogue CSV
        // ------------------------------------------------------------------ //
        private string _npcCsvFolder = "Assets/NpcDialogue";
        private string _npcDialogueSoFolder = "Assets/Resources/NpcDialogue";
        private Vector2 _csvScroll;
        private string _statusMessage = string.Empty;

        // ------------------------------------------------------------------ //
        // NPC Spawn Debug
        // ------------------------------------------------------------------ //
        private string _npcSpawnStatusMessage = string.Empty;
        private bool _isRefreshing = false;

        // ------------------------------------------------------------------ //
        // BuildObjectDataBase
        // ------------------------------------------------------------------ //
        private BuildObjectInventory _buildObjectDataBase;
        private string _buildObjectDataBasePath = DefaultBuildObjectDataBasePath;
        private string _buildObjectDataFolder = DefaultBuildObjectDataFolder;
        private string _buildObjectDataBaseStatusMessage = string.Empty;

        // ------------------------------------------------------------------ //
        // EditorWindow lifecycle
        // ------------------------------------------------------------------ //
        [MenuItem("Tools/SpaceCasino/CBT Debug Window")]
        public static void ShowWindow()
        {
            GetWindow<ClosedBetaDebugWindow>("CBT Debug");
        }

        private void OnEnable()
        {
            _npcCsvFolder = EditorPrefs.GetString(PrefKeyNpcCsvFolder, "Assets/NpcDialogue");
            _npcDialogueSoFolder = EditorPrefs.GetString(PrefKeyNpcDialogueSoFolder, "Assets/Resources/NpcDialogue");
            _buildObjectDataBasePath = EditorPrefs.GetString(PrefKeyBuildObjectDataBasePath, DefaultBuildObjectDataBasePath);
            _buildObjectDataFolder = EditorPrefs.GetString(PrefKeyBuildObjectDataFolder, DefaultBuildObjectDataFolder);
            LoadBuildObjectDataBase();
        }

        private void OnGUI()
        {
            DrawTabRows();
            EditorGUILayout.Space(4);

            _selectedTab = Mathf.Clamp(_selectedTab, 0, TabCount - 1);
            _tabScrollPositions[_selectedTab] = EditorGUILayout.BeginScrollView(_tabScrollPositions[_selectedTab]);
            try
            {
                switch (_selectedTab)
                {
                    case 0: DrawCbtSettingsTab(); break;
                    case 1: DrawNpcDialogueCsvTab(); break;
                    case 2: DrawNpcSpawnDebugTab(); break;
                    case BuildObjectDataBaseTabIndex: DrawBuildObjectDataBaseTab(); break;
                }
            }
            finally
            {
                EditorGUILayout.EndScrollView();
            }
        }

        private void DrawTabRows()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            for (int i = 0; i < _tabLabels.Length; i++)
            {
                DrawTabButton(i, _tabLabels[i]);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            for (int i = 0; i < _secondTabLabels.Length; i++)
            {
                DrawTabButton(BuildObjectDataBaseTabIndex + i, _secondTabLabels[i]);
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawTabButton(int tabIndex, string label)
        {
            bool selected = _selectedTab == tabIndex;
            if (GUILayout.Toggle(selected, label, EditorStyles.toolbarButton, GUILayout.ExpandWidth(true)) && !selected)
            {
                _selectedTab = tabIndex;
            }
        }

        // ================================================================== //
        // Tab 0: CBT 設定
        // ================================================================== //
        private void DrawCbtSettingsTab()
        {
            EditorGUILayout.LabelField("クローズドベータテスト設定", EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            _closedBetaConfig = (ClosedBetaConfigSO)EditorGUILayout.ObjectField(
                "ClosedBetaConfigSO", _closedBetaConfig, typeof(ClosedBetaConfigSO), false);

            if (_closedBetaConfig == null)
            {
                EditorGUILayout.HelpBox("ClosedBetaConfigSO をドロップするか、下のボタンで新規作成してください。", MessageType.Info);
                if (GUILayout.Button("新規作成"))
                {
                    CreateClosedBetaConfigSO();
                }
                return;
            }

            SerializedObject so = new SerializedObject(_closedBetaConfig);
            so.Update();

            EditorGUILayout.PropertyField(so.FindProperty("InitialStarChip"),
                new GUIContent("初期チップ額"));
            EditorGUILayout.PropertyField(so.FindProperty("InitialInventoryItems"),
                new GUIContent("初期インベントリ"), true);

            if (so.ApplyModifiedProperties())
            {
                EditorUtility.SetDirty(_closedBetaConfig);
                AssetDatabase.SaveAssets();
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.HelpBox(
                "このアセットをインスペクターで SaveManager の ClosedBetaConfig スロットに割り当ててください。\n" +
                "設定は新規セーブ作成時のみ適用されます。",
                MessageType.Info);
        }

        private void CreateClosedBetaConfigSO()
        {
            const string defaultPath = "Assets/Resources";
            if (!Directory.Exists(defaultPath))
                Directory.CreateDirectory(defaultPath);

            string assetPath = AssetDatabase.GenerateUniqueAssetPath(
                $"{defaultPath}/ClosedBetaConfig.asset");

            var asset = CreateInstance<ClosedBetaConfigSO>();
            AssetDatabase.CreateAsset(asset, assetPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            _closedBetaConfig = asset;
            Debug.Log($"[CBT Debug] Created ClosedBetaConfigSO at {assetPath}");
        }

        private void DrawBuildObjectDataBaseTab()
        {
            EditorGUILayout.LabelField("BuildObjectDataBase 管理", EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            EditorGUI.BeginChangeCheck();
            _buildObjectDataBase = (BuildObjectInventory)EditorGUILayout.ObjectField(
                "DataBase", _buildObjectDataBase, typeof(BuildObjectInventory), false);
            if (EditorGUI.EndChangeCheck())
            {
                string assetPath = _buildObjectDataBase != null ? AssetDatabase.GetAssetPath(_buildObjectDataBase) : _buildObjectDataBasePath;
                if (!string.IsNullOrEmpty(assetPath))
                {
                    _buildObjectDataBasePath = assetPath;
                    EditorPrefs.SetString(PrefKeyBuildObjectDataBasePath, _buildObjectDataBasePath);
                }
            }

            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            _buildObjectDataBasePath = EditorGUILayout.TextField("DB Path", _buildObjectDataBasePath);
            if (EditorGUI.EndChangeCheck())
                EditorPrefs.SetString(PrefKeyBuildObjectDataBasePath, _buildObjectDataBasePath);

            if (GUILayout.Button("Load", GUILayout.Width(72)))
                LoadBuildObjectDataBase();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            _buildObjectDataFolder = EditorGUILayout.TextField("Data Folder", _buildObjectDataFolder);
            if (EditorGUI.EndChangeCheck())
                EditorPrefs.SetString(PrefKeyBuildObjectDataFolder, _buildObjectDataFolder);

            if (GUILayout.Button("Default", GUILayout.Width(72)))
            {
                _buildObjectDataBasePath = DefaultBuildObjectDataBasePath;
                _buildObjectDataFolder = DefaultBuildObjectDataFolder;
                EditorPrefs.SetString(PrefKeyBuildObjectDataBasePath, _buildObjectDataBasePath);
                EditorPrefs.SetString(PrefKeyBuildObjectDataFolder, _buildObjectDataFolder);
                LoadBuildObjectDataBase();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4);

            if (_buildObjectDataBase == null)
            {
                EditorGUILayout.HelpBox("BuildObjectDataBase を読み込めません。DB Path を確認してください。", MessageType.Warning);
                if (GUILayout.Button("DB Path に新規作成", GUILayout.Height(28)))
                    CreateBuildObjectDataBase();
                DrawBuildObjectDataBaseStatus();
                return;
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("未登録を追加", GUILayout.Height(28)))
                AddMissingBuildObjectDataToDataBase();
            if (GUILayout.Button("DataIndex順にソート", GUILayout.Height(28)))
                SortBuildObjectDataBase();
            if (GUILayout.Button("Null削除", GUILayout.Height(28)))
                RemoveNullBuildObjectDataBaseEntries();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4);
            DrawBuildObjectDataBaseValidation();

            SerializedObject so = new SerializedObject(_buildObjectDataBase);
            so.Update();

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(so.FindProperty("BuildObjList"), true);
            if (EditorGUI.EndChangeCheck())
            {
                so.ApplyModifiedProperties();
                MarkBuildObjectDataBaseDirty();
            }
            else
            {
                so.ApplyModifiedProperties();
            }

            DrawBuildObjectDataBaseStatus();
        }

        private void LoadBuildObjectDataBase()
        {
            _buildObjectDataBase = AssetDatabase.LoadAssetAtPath<BuildObjectInventory>(_buildObjectDataBasePath);
            _buildObjectDataBaseStatusMessage = _buildObjectDataBase != null
                ? $"Loaded: {_buildObjectDataBasePath}"
                : $"Not found: {_buildObjectDataBasePath}";
        }

        private void CreateBuildObjectDataBase()
        {
            if (string.IsNullOrWhiteSpace(_buildObjectDataBasePath) || !_buildObjectDataBasePath.StartsWith("Assets/"))
            {
                _buildObjectDataBaseStatusMessage = "DB Path は Assets/ 配下を指定してください。";
                return;
            }

            string folder = Path.GetDirectoryName(_buildObjectDataBasePath)?.Replace("\\", "/");
            if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
                AssetDatabase.Refresh();
            }

            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(_buildObjectDataBasePath) != null)
            {
                _buildObjectDataBaseStatusMessage = "DB Path に既存アセットがあります。";
                LoadBuildObjectDataBase();
                return;
            }

            var asset = CreateInstance<BuildObjectInventory>();
            AssetDatabase.CreateAsset(asset, _buildObjectDataBasePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            _buildObjectDataBase = asset;
            EditorPrefs.SetString(PrefKeyBuildObjectDataBasePath, _buildObjectDataBasePath);
            _buildObjectDataBaseStatusMessage = $"Created: {_buildObjectDataBasePath}";
        }

        private void AddMissingBuildObjectDataToDataBase()
        {
            List<BuildObjectData> foundData = FindBuildObjectDataAssets();
            if (foundData.Count == 0)
            {
                _buildObjectDataBaseStatusMessage = $"BuildObjectData が見つかりません: {_buildObjectDataFolder}";
                return;
            }

            var existing = new HashSet<BuildObjectData>(_buildObjectDataBase.BuildObjList.Where(data => data != null));
            int added = 0;
            foreach (BuildObjectData data in foundData)
            {
                if (!existing.Add(data))
                    continue;

                _buildObjectDataBase.BuildObjList.Add(data);
                added++;
            }

            SortBuildObjectDataBase(false);
            _buildObjectDataBaseStatusMessage = $"{added} 件追加しました。";
        }

        private void SortBuildObjectDataBase(bool updateStatus = true)
        {
            _buildObjectDataBase.BuildObjList.Sort((a, b) =>
            {
                if (a == b) return 0;
                if (a == null) return 1;
                if (b == null) return -1;

                int indexCompare = a.DataIndex.CompareTo(b.DataIndex);
                return indexCompare != 0 ? indexCompare : string.CompareOrdinal(a.name, b.name);
            });

            MarkBuildObjectDataBaseDirty();
            if (updateStatus)
                _buildObjectDataBaseStatusMessage = "DataIndex順にソートしました。";
        }

        private void RemoveNullBuildObjectDataBaseEntries()
        {
            int removed = _buildObjectDataBase.BuildObjList.RemoveAll(data => data == null);
            MarkBuildObjectDataBaseDirty();
            _buildObjectDataBaseStatusMessage = $"{removed} 件のNullを削除しました。";
        }

        private List<BuildObjectData> FindBuildObjectDataAssets()
        {
            if (!AssetDatabase.IsValidFolder(_buildObjectDataFolder))
                return new List<BuildObjectData>();

            string[] guids = AssetDatabase.FindAssets("t:BuildObjectData", new[] { _buildObjectDataFolder });
            return guids
                .Select(guid => AssetDatabase.LoadAssetAtPath<BuildObjectData>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(data => data != null)
                .OrderBy(data => data.DataIndex)
                .ThenBy(data => data.name)
                .ToList();
        }

        private void DrawBuildObjectDataBaseValidation()
        {
            List<BuildObjectData> list = _buildObjectDataBase.BuildObjList;
            int nullCount = list.Count(data => data == null);
            List<IGrouping<int, BuildObjectData>> duplicateGroups = list
                .Where(data => data != null)
                .GroupBy(data => data.DataIndex)
                .Where(group => group.Count() > 1)
                .ToList();
            List<BuildObjectData> missingPrefabList = list
                .Where(data => data != null && data.BuildObjPrefab == null)
                .ToList();

            EditorGUILayout.LabelField($"登録数: {list.Count} / 有効: {list.Count - nullCount}", EditorStyles.boldLabel);

            if (duplicateGroups.Count > 0)
            {
                string message = string.Join("\n", duplicateGroups.Select(group =>
                    $"{group.Key}: {string.Join(", ", group.Select(data => data.name))}"));
                EditorGUILayout.HelpBox($"DataIndex が重複しています。\n{message}", MessageType.Error);
            }

            if (nullCount > 0)
                EditorGUILayout.HelpBox($"Null が {nullCount} 件あります。", MessageType.Warning);

            if (missingPrefabList.Count > 0)
            {
                string message = string.Join(", ", missingPrefabList.Select(data => data.name));
                EditorGUILayout.HelpBox($"Prefab未設定: {message}", MessageType.Warning);
            }

            if (duplicateGroups.Count == 0 && nullCount == 0 && missingPrefabList.Count == 0)
                EditorGUILayout.HelpBox("検証結果: 問題なし", MessageType.Info);
        }

        private void DrawBuildObjectDataBaseStatus()
        {
            if (!string.IsNullOrEmpty(_buildObjectDataBaseStatusMessage))
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.HelpBox(_buildObjectDataBaseStatusMessage, MessageType.Info);
            }
        }

        private void MarkBuildObjectDataBaseDirty()
        {
            _buildObjectDataBase.InvalidateLookup();
            EditorUtility.SetDirty(_buildObjectDataBase);
            AssetDatabase.SaveAssets();
        }

        // ================================================================== //
        // Tab 1: NPC 会話 CSV
        // ================================================================== //
        private void DrawNpcDialogueCsvTab()
        {
            EditorGUILayout.LabelField("NPC 会話 CSV → NpcDialogueDataSO インポート", EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            EditorGUI.BeginChangeCheck();
            _npcCsvFolder        = EditorGUILayout.TextField("CSV フォルダ",    _npcCsvFolder);
            _npcDialogueSoFolder = EditorGUILayout.TextField("出力 SO フォルダ", _npcDialogueSoFolder);
            if (EditorGUI.EndChangeCheck())
            {
                EditorPrefs.SetString(PrefKeyNpcCsvFolder,        _npcCsvFolder);
                EditorPrefs.SetString(PrefKeyNpcDialogueSoFolder, _npcDialogueSoFolder);
            }

            EditorGUILayout.Space(4);

            _csvScroll = EditorGUILayout.BeginScrollView(_csvScroll, GUILayout.Height(200));
            if (Directory.Exists(_npcCsvFolder))
            {
                string[] csvFiles = Directory.GetFiles(_npcCsvFolder, "*.csv");
                if (csvFiles.Length == 0)
                {
                    EditorGUILayout.LabelField("CSVファイルが見つかりません。");
                }
                else
                {
                    foreach (string f in csvFiles)
                    {
                        EditorGUILayout.BeginHorizontal();
                        EditorGUILayout.LabelField(Path.GetFileName(f), GUILayout.ExpandWidth(true));
                        if (GUILayout.Button("インポート", GUILayout.Width(80)))
                            ImportSingleCsv(f);
                        EditorGUILayout.EndHorizontal();
                    }
                }
            }
            else
            {
                EditorGUILayout.HelpBox("指定したCSVフォルダが存在しません。", MessageType.Warning);
            }
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space(4);

            if (GUILayout.Button("全CSVをインポート"))
                ImportAllCsvs();

            EditorGUILayout.Space(4);
            EditorGUILayout.HelpBox(
                "CSVフォーマット（1行目はヘッダー）:\n" +
                "LineId, Type(Dialogue/Choice/End), JP, EN, CN, RU, KO, NextId,\n" +
                "Choice0JP, Choice0EN, Choice0CN, Choice0RU, Choice0KO, Choice0NextId,\n" +
                "Choice1JP...（最大4択）\n" +
                "ファイル名が NpcId になります（例: TavernKeeper.csv）\n" +
                "セル内改行（RFC4180）はそのまま反映されます。",
                MessageType.Info);

            if (!string.IsNullOrEmpty(_statusMessage))
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.HelpBox(_statusMessage, MessageType.Info);
            }
        }

        private void ImportAllCsvs()
        {
            if (!Directory.Exists(_npcCsvFolder))
            {
                _statusMessage = "CSVフォルダが存在しません。";
                return;
            }

            string[] csvFiles = Directory.GetFiles(_npcCsvFolder, "*.csv");
            int count = 0;
            foreach (string f in csvFiles)
            {
                ImportSingleCsv(f);
                count++;
            }
            _statusMessage = $"{count} 件のCSVをインポートしました。";
            AssetDatabase.Refresh();
        }

        private void ImportSingleCsv(string csvPath)
        {
            ImportNpcDialogueCsv(csvPath, _npcDialogueSoFolder, out _statusMessage);
        }

        /// <summary>
        /// 会話 CSV を 1 本読み込んで <see cref="NpcDialogueDataSO"/> を作り直す。
        ///
        /// ⚠️ CSV → SO の変換はここ1箇所だけに置くこと。
        ///    勧誘台本を書き出す NpcLineImportWindow もこれを呼ぶ（2箇所に持たない）。
        /// </summary>
        public static void ImportNpcDialogueCsv(string csvPath, string soFolder, out string statusMessage)
        {
            string npcId = Path.GetFileNameWithoutExtension(csvPath);

            if (!Directory.Exists(soFolder))
                Directory.CreateDirectory(soFolder);

            string assetPath = $"{soFolder}/{npcId}Dialogue.asset";

            NpcDialogueDataSO so = AssetDatabase.LoadAssetAtPath<NpcDialogueDataSO>(assetPath);
            bool isNew = so == null;
            if (isNew)
                so = CreateInstance<NpcDialogueDataSO>();

            so.NpcId = npcId;
            so.Entries.Clear();

            // ── RFC4180 準拠の全文パーサー（セル内改行対応）─────────────────
            string fullText = File.ReadAllText(csvPath, Encoding.UTF8)
                                  .Replace("\r\n", "\n").Replace('\r', '\n');

            List<List<string>> rows = ParseCsvFull(fullText);

            bool skippedHeader = false;
            foreach (List<string> cols in rows)
            {
                if (!skippedHeader) { skippedHeader = true; continue; }
                if (cols.Count == 0 || cols.All(c => string.IsNullOrWhiteSpace(c))) continue;

                string Col(int i) => i < cols.Count ? cols[i].Trim() : string.Empty;

                // 基本列：LineId(0), Type(1), JP(2), EN(3), CN(4), RU(5), KO(6), NextId(7)
                string lineId  = Col(0);
                string typeStr = Col(1);
                NpcDialogueType type = typeStr.ToUpperInvariant() switch
                {
                    "CHOICE" => NpcDialogueType.Choice,
                    "END"    => NpcDialogueType.End,
                    _        => NpcDialogueType.Dialogue,
                };

                var entry = new NpcDialogueEntry
                {
                    LineId = lineId,
                    Type   = type,
                    JP     = Col(2),
                    EN     = Col(3),
                    CN     = Col(4),
                    RU     = Col(5),
                    KO     = Col(6),
                    NextId = Col(7),
                };

                // 選択肢列（最大4択）: Choice0JP(8)..Choice0NextId(13), Choice1JP(14)...
                if (type == NpcDialogueType.Choice)
                {
                    for (int c = 0; c < 4; c++)
                    {
                        int base_ = 8 + c * 6;
                        string cJP = Col(base_);

                        // ⚠️ ラベルが空なら、そこから先に選択肢は無い。
                        //    以前は「列が足りないときだけ」打ち切っていたが、CSV が 32 列そろっていると
                        //    空の選択肢まで取り込んでしまい、会話に空のボタンが2つ並ぶ
                        //    （ShowChoiceButtons は Choices.Count のぶんだけボタンを出す）
                        if (string.IsNullOrEmpty(cJP)) break;

                        var choice = new NpcDialogueChoice
                        {
                            JP     = cJP,
                            EN     = Col(base_ + 1),
                            CN     = Col(base_ + 2),
                            RU     = Col(base_ + 3),
                            KO     = Col(base_ + 4),
                            NextId = Col(base_ + 5),
                        };
                        entry.Choices.Add(choice);
                    }
                }

                so.Entries.Add(entry);
            }

            so.BuildLookup();

            if (isNew)
                AssetDatabase.CreateAsset(so, assetPath);
            else
            {
                EditorUtility.SetDirty(so);
                AssetDatabase.SaveAssets();
            }

            statusMessage = $"{npcId}: {so.Entries.Count} エントリーをインポートしました。";
            Debug.Log($"[CBT Debug] Imported NPC dialogue '{npcId}' ({so.Entries.Count} entries) → {assetPath}");
        }

        /// <summary>
        /// RFC4180 準拠の CSV 全文パーサー。セル内の改行・カンマ・"" エスケープに対応。
        /// </summary>
        private static List<List<string>> ParseCsvFull(string text)
        {
            var rows = new List<List<string>>();
            var row  = new List<string>();
            var cell = new StringBuilder();
            bool inQuote = false;
            int  i = 0;

            while (i < text.Length)
            {
                char c = text[i];

                if (inQuote)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            cell.Append('"');
                            i += 2;
                        }
                        else
                        {
                            inQuote = false;
                            i++;
                        }
                    }
                    else
                    {
                        cell.Append(c);
                        i++;
                    }
                }
                else
                {
                    if (c == '"')
                    {
                        inQuote = true;
                        i++;
                    }
                    else if (c == ',')
                    {
                        row.Add(cell.ToString());
                        cell.Clear();
                        i++;
                    }
                    else if (c == '\n')
                    {
                        row.Add(cell.ToString());
                        cell.Clear();
                        rows.Add(row);
                        row = new List<string>();
                        i++;
                    }
                    else
                    {
                        cell.Append(c);
                        i++;
                    }
                }
            }

            // 末尾セル・行の処理
            if (cell.Length > 0 || row.Count > 0)
            {
                row.Add(cell.ToString());
                rows.Add(row);
            }

            return rows;
        }

        // ================================================================== //
        // Tab 2: NPC スポーン状態
        // ================================================================== //
        private void DrawNpcSpawnDebugTab()
        {
            EditorGUILayout.LabelField("NPC スポーン状態デバッグ", EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("このタブは実行中のみ使用できます。", MessageType.Info);
                return;
            }

            NpcSpawnManager spawnManager = Object.FindAnyObjectByType<NpcSpawnManager>();
            if (spawnManager == null)
            {
                EditorGUILayout.HelpBox("NpcSpawnManager が見つかりません。シーンに配置されているか確認してください。", MessageType.Warning);
                return;
            }

            var npcDataList = spawnManager.GetAllNpcDataList();
            if (npcDataList == null || npcDataList.Count == 0)
            {
                EditorGUILayout.HelpBox("NPC データが登録されていません。", MessageType.Info);
                return;
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField($"登録 NPC 数: {npcDataList.Count}", EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            // 条件キャッシュ更新ボタン
            EditorGUILayout.BeginHorizontal();
            GUI.enabled = !_isRefreshing;
            if (GUILayout.Button(_isRefreshing ? "更新中..." : "条件判定を更新", GUILayout.Height(30)))
            {
                RefreshConditionCache(spawnManager);
            }
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(4);

            foreach (var npcData in npcDataList)
            {
                if (npcData == null) continue;

                string npcId = npcData.NpcId;
                bool isSpawned = spawnManager.IsNpcSpawned(npcId);
                bool conditionMet = spawnManager.IsConditionMet(npcId);
                float cooldownRemaining = spawnManager.GetRespawnCooldownRemaining(npcId);

                EditorGUILayout.BeginVertical(EditorStyles.helpBox);

                // NPC ID と状態
                EditorGUILayout.LabelField($"NPC ID: {npcId}", EditorStyles.boldLabel);

                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("スポーン状態:", GUILayout.Width(120));
                EditorGUILayout.LabelField(isSpawned ? "✓ スポーン済み" : "✗ 未スポーン", isSpawned ? EditorStyles.boldLabel : EditorStyles.label);
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("出現条件:", GUILayout.Width(120));
                EditorGUILayout.LabelField(conditionMet ? "✓ 満たしている" : "✗ 満たしていない", conditionMet ? EditorStyles.boldLabel : EditorStyles.label);
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("クールダウン:", GUILayout.Width(120));
                if (cooldownRemaining > 0f)
                {
                    int minutes = Mathf.FloorToInt(cooldownRemaining / 60f);
                    int seconds = Mathf.FloorToInt(cooldownRemaining % 60f);
                    EditorGUILayout.LabelField($"{minutes}分 {seconds}秒", EditorStyles.label);
                }
                else if (cooldownRemaining == 0f)
                {
                    EditorGUILayout.LabelField("クールダウン完了", EditorStyles.boldLabel);
                }
                else
                {
                    EditorGUILayout.LabelField("なし", EditorStyles.label);
                }
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.Space(4);

                // デバッグボタン
                EditorGUILayout.BeginHorizontal();

                GUI.enabled = !isSpawned;
                if (GUILayout.Button("強制スポーン", GUILayout.Height(24)))
                {
                    spawnManager.DebugForceSpawn(npcId);
                    _npcSpawnStatusMessage = $"{npcId} を強制スポーンしました。";
                }
                GUI.enabled = true;

                GUI.enabled = isSpawned;
                if (GUILayout.Button("強制デスポーン", GUILayout.Height(24)))
                {
                    spawnManager.DebugForceDespawn(npcId);
                    _npcSpawnStatusMessage = $"{npcId} を強制デスポーンしました。";
                }
                GUI.enabled = true;

                if (GUILayout.Button("クールダウンリセット", GUILayout.Height(24)))
                {
                    spawnManager.DebugResetCaptureTimestamp(npcId);
                    _npcSpawnStatusMessage = $"{npcId} のクールダウンをリセットしました。";
                }

                EditorGUILayout.EndHorizontal();

                EditorGUILayout.EndVertical();
                EditorGUILayout.Space(4);
            }

            EditorGUILayout.Space(4);

            if (GUILayout.Button("全NPC再評価", GUILayout.Height(30)))
            {
                spawnManager.EvaluateAllNpcs().Forget();
                _npcSpawnStatusMessage = "全NPCの出現条件を再評価しました。";
            }

            if (!string.IsNullOrEmpty(_npcSpawnStatusMessage))
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.HelpBox(_npcSpawnStatusMessage, MessageType.Info);
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.HelpBox(
                "【使い方】\n" +
                "・条件判定を更新: 現在の建築ポイントで全NPCの出現条件を計算してキャッシュします\n" +
                "・強制スポーン: 条件無視で即座にNPCを出現させます\n" +
                "・強制デスポーン: スポーン済みNPCを消去します\n" +
                "・クールダウンリセット: 捕獲後の再出現待機時間をリセットします\n" +
                "・全NPC再評価: 建築ポイントや条件を再計算して自動でスポーン/デスポーンします",
                MessageType.Info);
        }

        /// <summary>
        /// 非同期で条件キャッシュを更新する
        /// </summary>
        private async void RefreshConditionCache(NpcSpawnManager spawnManager)
        {
            _isRefreshing = true;
            _npcSpawnStatusMessage = "条件判定を更新中...";
            Repaint();

            try
            {
                await spawnManager.RefreshConditionCacheAsync();
                _npcSpawnStatusMessage = "条件判定を更新しました。";
            }
            catch (System.Exception ex)
            {
                _npcSpawnStatusMessage = $"エラー: {ex.Message}";
                Debug.LogError($"[ClosedBetaDebugWindow] Refresh failed: {ex}");
            }
            finally
            {
                _isRefreshing = false;
                Repaint();
            }
        }
    }
