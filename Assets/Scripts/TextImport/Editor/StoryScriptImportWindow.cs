using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SpaceCasino.Story;
using TextImport;
using UnityEditor;
using UnityEngine;

namespace SpaceCasino.TextImportEditor
{
    /// <summary>
    /// 原稿 md（Docs/Story_NewsScript_Draft.md）を機械で読んで、
    /// 翻訳用 CSV と索引 SO のメタ欄（話者・束・トラック・順序制約）を生成する。
    ///
    /// <b>md → CSV は一方向。</b> CSV から md へは戻さない。CSV は生成物である。
    /// 行が長すぎる等の実測結果が出たら、<b>原稿を直してから</b>ここを回し直すこと。
    /// 取り込み後の CSV を手で直して原稿と食い違わせてはいけない。
    ///
    /// ⚠️ CSV に列を足してはいけない。LocalizationEditorWindow.BuildCsvLine は既知9列しか
    ///    書き戻さず、ヘッダ行だけ verbatim で残るので「見た目は残り、値だけ消える」。
    ///    だから話者と順序制約は CSV ではなく索引 SO 側に持つ。
    /// </summary>
    public sealed class StoryScriptImportWindow : EditorWindow
    {
        public const string SCRIPT_MD_PATH = "Docs/Story_NewsScript_Draft.md";
        public const string CSV_PATH = "Assets/Scripts/TextImport/CSV/StoryTextImport.csv";
        public const string TEXT_SO_FOLDER = "Assets/Scripts/TextImport/OutputData/Story";
        public const string TABLE_ASSET_PATH = "Assets/Scripts/TextImport/OutputData/StoryTextTable.asset";

        const string CSV_HEADER = "Key,JP,Last_JP,EN,CN,RU,KO,Context,Lock";

        [MenuItem("Tools/Localization/Story Script Importer")]
        static void Open()
        {
            GetWindow<StoryScriptImportWindow>("Story Script Importer").minSize = new Vector2(460f, 240f);
        }

        Vector2 _scroll;
        string _lastReport = string.Empty;

        void OnGUI()
        {
            EditorGUILayout.LabelField("原稿 → CSV ＋ 索引メタ", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                $"入力 : {SCRIPT_MD_PATH}\n" +
                $"出力 : {CSV_PATH}\n" +
                $"       {TABLE_ASSET_PATH}（話者・束・トラック・順序制約）\n\n" +
                "原稿の日本語が権威です。CSV を手で直さないでください。\n" +
                "実行後は LocalizationEditorWindow の「Generate Missing SOs」→ " +
                "StoryTextTable の「フォルダから索引を再構築」→「検証」の順に回します。",
                MessageType.Info);

            EditorGUILayout.Space();

            if (GUILayout.Button("原稿を取り込む", GUILayout.Height(30)))
                Run();

            EditorGUILayout.Space();

            if (!string.IsNullOrEmpty(_lastReport))
            {
                _scroll = EditorGUILayout.BeginScrollView(_scroll);
                EditorGUILayout.TextArea(_lastReport, GUILayout.ExpandHeight(true));
                EditorGUILayout.EndScrollView();
            }
        }

        void Run()
        {
            try
            {
                _lastReport = Import();
                Debug.Log($"[StoryScriptImport] 取り込み完了\n{_lastReport}");
            }
            catch (Exception e)
            {
                _lastReport = $"失敗: {e.Message}";
                Debug.LogError($"[StoryScriptImport] {e}");
                EditorUtility.DisplayDialog("Story Script Importer", _lastReport, "OK");
            }
        }

        // ================================================================== //
        // 原稿の解析
        // ================================================================== //

        /// <summary>原稿1行ぶん。</summary>
        public sealed class ScriptLine
        {
            public string Key;
            public string SpeakerLabel;
            public string SpeakerKey;
            public string Body;
            public StoryBundle Bundle;
            public StoryTrack Track;
        }

        /// <summary>
        /// 原稿から本文行を拾う。
        ///
        /// ⚠️ 「STORY_ を含む行を全部拾う」実装にしてはいけない。原稿は解説の引用ブロック（&gt;）の
        ///    中でキー名を大量に引用しており、そこまで取り込んでしまう。
        ///    かならず「行頭が - `STORY_ である行」だけを拾うこと。
        /// </summary>
        public static List<ScriptLine> ParseScript(string markdown)
        {
            var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var result = new List<ScriptLine>();

            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i];

                // 行頭（インデントなし）の "- `STORY_" だけを本文行とみなす。
                // 引用ブロック（"> - `STORY_"）と見出し（#）はここで落ちる
                if (!raw.StartsWith("- `STORY_", StringComparison.Ordinal)) continue;

                int keyEnd = raw.IndexOf('`', 3);
                if (keyEnd < 0)
                    throw new InvalidDataException($"{i + 1} 行目: キーの閉じバッククォートがありません: {raw}");

                string key = raw.Substring(3, keyEnd - 3).Trim();

                string speakerLabel = string.Empty;
                int open = raw.IndexOf('〈', keyEnd);
                if (open >= 0)
                {
                    int close = raw.IndexOf('〉', open);
                    if (close < 0)
                        throw new InvalidDataException($"{i + 1} 行目: 話者タグ 〈…〉 が閉じていません: {raw}");

                    speakerLabel = raw.Substring(open + 1, close - open - 1).Trim();
                }

                // 本文は次の行から。次のキー行または空行までを本文とし、改行は \n で保つ
                var body = new StringBuilder();
                for (int j = i + 1; j < lines.Length; j++)
                {
                    string next = lines[j];
                    if (string.IsNullOrWhiteSpace(next)) break;
                    if (next.StartsWith("- `STORY_", StringComparison.Ordinal)) break;
                    if (next.StartsWith(">", StringComparison.Ordinal)) break;
                    if (next.StartsWith("#", StringComparison.Ordinal)) break;

                    if (body.Length > 0) body.Append('\n');
                    body.Append(next.Trim());
                    i = j;
                }

                if (body.Length == 0)
                    throw new InvalidDataException($"{key} の本文が空です（原稿 {i + 1} 行目付近）");

                result.Add(new ScriptLine
                {
                    Key = key,
                    SpeakerLabel = speakerLabel,
                    SpeakerKey = ResolveSpeakerKey(key, speakerLabel),
                    Body = body.ToString(),
                    Bundle = ResolveBundle(key),
                    Track = ResolveTrack(key),
                });
            }

            return result;
        }

        /// <summary>キー文字列の S1〜S4 から束を決める。</summary>
        public static StoryBundle ResolveBundle(string key)
        {
            if (key.StartsWith("STORY_S1_", StringComparison.Ordinal)) return StoryBundle.Stage1;
            if (key.StartsWith("STORY_S2_", StringComparison.Ordinal)) return StoryBundle.Stage2;
            if (key.StartsWith("STORY_S3_", StringComparison.Ordinal)) return StoryBundle.Stage3;
            if (key.StartsWith("STORY_S4_", StringComparison.Ordinal)) return StoryBundle.Stage4;

            throw new InvalidDataException($"束を判別できないキーです: {key}");
        }

        /// <summary>キー文字列の NEWS / LIFE / NPC からトラックを決める。</summary>
        public static StoryTrack ResolveTrack(string key)
        {
            if (key.Contains("_NEWS_")) return StoryTrack.News;
            if (key.Contains("_LIFE_")) return StoryTrack.Life;
            if (key.Contains("_NPC_")) return StoryTrack.Npc;

            throw new InvalidDataException($"トラックを判別できないキーです: {key}");
        }

        // ================================================================== //
        // 話者（14個）— 原稿の 〈…〉 表記 → STORY_SPEAKER_* の固定表
        // ================================================================== //

        /// <summary>話者キー → 画面に出すラベル（日本語）。〈〉は表示しない。</summary>
        public static readonly (string Key, string Label)[] SpeakerKeys =
        {
            ("STORY_SPEAKER_ANCHOR",         "キャスター"),
            ("STORY_SPEAKER_REGIME",         "政権発表"),
            ("STORY_SPEAKER_UNKNOWN",        "？"),
            ("STORY_SPEAKER_NEIGHBOR",       "隣室"),
            ("STORY_SPEAKER_COWORKER",       "同僚"),
            ("STORY_SPEAKER_COWORKERS",      "同僚ふたり"),
            ("STORY_SPEAKER_NOTICE",         "通知"),
            ("STORY_SPEAKER_BOSS",           "上司"),
            ("STORY_SPEAKER_MOTHER",         "母"),
            ("STORY_SPEAKER_CARETAKER",      "管理人"),
            ("STORY_SPEAKER_SNS",            "SNS"),
            ("STORY_SPEAKER_NPC",            "NPC"),
            ("STORY_SPEAKER_FIRST",          "最初の相手"),
            ("STORY_SPEAKER_FIRST_DISTANT",  "最初の相手・遠くから"),
        };

        static readonly Dictionary<string, string> s_LabelToSpeakerKey =
            SpeakerKeys.ToDictionary(p => p.Label, p => p.Key, StringComparer.Ordinal);

        /// <summary>
        /// 〈…〉の中身から話者キーを引く。
        /// ⚠️ 未知の話者は黙って空にせず、エラーで止めること。空にすると原稿に話者を足したときに
        ///    無言で話者ラベルの無い行が増える。
        /// </summary>
        public static string ResolveSpeakerKey(string key, string label)
        {
            if (string.IsNullOrEmpty(label)) return string.Empty;

            if (s_LabelToSpeakerKey.TryGetValue(label, out string speakerKey)) return speakerKey;

            throw new InvalidDataException(
                $"{key} の話者「{label}」が固定表にありません。" +
                "StoryScriptImportWindow.SpeakerKeys に追加してください");
        }

        // ================================================================== //
        // 順序制約（原稿 §9 の写し）— 原稿からは機械で読めないので固定表で持つ
        // ⚠️ この表と原稿 §9 が食い違ったら原稿が正。
        // ================================================================== //

        /// <summary>1件ぶんの順序制約。</summary>
        public sealed class OrderMeta
        {
            public string OrderGroupId = string.Empty;
            public int OrderIndexInGroup;
            public bool PinToBundleEnd;
            public string RequiresShownKey = string.Empty;
            public string PairAfterKey = string.Empty;
            public string NotImmediatelyAfterKey = string.Empty;
            public int ForceBeforeRemaining;
        }

        public static Dictionary<string, OrderMeta> BuildOrderMetaTable()
        {
            var table = new Dictionary<string, OrderMeta>(StringComparer.Ordinal);

            OrderMeta Get(string key)
            {
                if (!table.TryGetValue(key, out OrderMeta meta))
                {
                    meta = new OrderMeta();
                    table.Add(key, meta);
                }
                return meta;
            }

            // 固定順グループ
            for (int i = 0; i < 6; i++)
            {
                OrderMeta meta = Get($"STORY_S3_NPC_R{i + 1:00}");
                meta.OrderGroupId = "S3_R";
                meta.OrderIndexInGroup = i;
            }

            Get("STORY_S4_NPC_04").OrderGroupId = "S4_FIRST";
            Get("STORY_S4_NPC_04").OrderIndexInGroup = 0;
            Get("STORY_S4_NPC_05").OrderGroupId = "S4_FIRST";
            Get("STORY_S4_NPC_05").OrderIndexInGroup = 1;

            for (int i = 0; i < 6; i++)
            {
                OrderMeta meta = Get($"STORY_S4_NEWS_{i + 1:00}");
                meta.OrderGroupId = "S4_BROADCAST";
                meta.OrderIndexInGroup = i;
            }

            // 束の末尾に固定（「続いて」「以上」が放送内の相対位置を前提にしているため）
            Get("STORY_S1_NEWS_10").PinToBundleEnd = true;
            Get("STORY_S3_NEWS_09").PinToBundleEnd = true;

            // 07 は 03 を必要とし、かつ 03 の直後を禁じる
            // （直後に出すと「07 が 03 の言い直し」に読まれ、序盤 S1_NEWS_06 の答え合わせにならない）
            Get("STORY_S3_NEWS_07").RequiresShownKey = "STORY_S3_NEWS_03";
            Get("STORY_S3_NEWS_07").NotImmediatelyAfterKey = "STORY_S3_NEWS_03";

            // ⚠️ 03 を遅く出しすぎると 07 の置き場が無くなり、S3 は構造的に詰む。
            //    残り5本の時点で必ず出すことで「03 → 間に1本 → 07 → 09」が必ず作れる。
            //    この値は S3 の18本と現在の制約表に対して導いたもの。
            //    原稿に行を足したら「検証」の束通し試行で必ず再確認すること。
            Get("STORY_S3_NEWS_03").ForceBeforeRemaining = 5;

            // 食い違いのペア。生活音がニュースに答える形なので、必ずニュースが先
            Get("STORY_S3_LIFE_02").PairAfterKey = "STORY_S3_NEWS_01";
            Get("STORY_S3_LIFE_04").PairAfterKey = "STORY_S3_NEWS_08";

            // 束をまたぐ回収
            Get("STORY_S3_NEWS_10").RequiresShownKey = "STORY_S1_NEWS_07";
            Get("STORY_S4_LIFE_05").RequiresShownKey = "STORY_S2_LIFE_08";

            return table;
        }

        // ================================================================== //
        // 取り込み本体
        // ================================================================== //

        string Import()
        {
            string mdPath = Path.Combine(GetProjectRoot(), SCRIPT_MD_PATH);
            if (!File.Exists(mdPath))
                throw new FileNotFoundException($"原稿が見つかりません: {mdPath}");

            List<ScriptLine> script = ParseScript(File.ReadAllText(mdPath, Encoding.UTF8));
            if (script.Count == 0)
                throw new InvalidDataException("原稿から1行も拾えませんでした。書式が変わっていないか確認してください");

            // ---- CSV の行を組み立てる（本文 + 話者） ----
            var incoming = new List<(string Key, string JP, string Context)>();
            foreach (ScriptLine line in script)
                incoming.Add((line.Key, line.Body, BuildContext(line)));

            foreach ((string key, string label) in SpeakerKeys)
                incoming.Add((key, label, "吹き出しの話者ラベル。短い名詞1語で訳すこと。"));

            string csvPath = Path.Combine(GetProjectRoot(), CSV_PATH);
            Dictionary<string, string[]> existing = ReadExistingCsv(csvPath, out string headerLine);

            var newKeys = new List<string>();
            var changedKeys = new List<string>();
            var sb = new StringBuilder();
            sb.AppendLine(headerLine);

            var writtenKeys = new HashSet<string>(StringComparer.Ordinal);

            foreach ((string key, string jp, string context) in incoming)
            {
                if (!writtenKeys.Add(key))
                    throw new InvalidDataException($"キーが重複しています: {key}");

                if (existing.TryGetValue(key, out string[] row))
                {
                    bool locked = row[8].Equals("TRUE", StringComparison.OrdinalIgnoreCase);
                    if (locked)
                    {
                        // 手で TRUE にした行は一切上書きしない
                        sb.AppendLine(JoinCsv(row));
                        continue;
                    }

                    if (row[1] != jp) changedKeys.Add(key);

                    // ⚠️ Last_JP は既存の値をそのまま残す。日本語が変わった行だけ Last_JP が
                    //    古いまま残り、次の DeepL 実行で訳し直される（jpChanged 判定に乗る）
                    sb.AppendLine(JoinCsv(new[]
                    {
                        key, jp, row[2], row[3], row[4], row[5], row[6], context, "FALSE",
                    }));
                }
                else
                {
                    newKeys.Add(key);
                    sb.AppendLine(JoinCsv(new[]
                    {
                        key, jp, string.Empty, string.Empty, string.Empty,
                        string.Empty, string.Empty, context, "FALSE",
                    }));
                }
            }

            // ⚠️ 原稿から消えたキーを自動で削除しない。StoryShownKeys に残った既存セーブが参照する
            var removedKeys = existing.Keys.Where(k => !writtenKeys.Contains(k)).ToList();
            foreach (string key in removedKeys)
                sb.AppendLine(JoinCsv(existing[key]));

            Directory.CreateDirectory(Path.GetDirectoryName(csvPath) ?? string.Empty);
            File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(false));

            // ---- 索引 SO のメタ欄 ----
            int metaWritten = WriteTableMeta(script);

            AssetDatabase.Refresh();

            var report = new StringBuilder();
            report.AppendLine($"取り込んだ行数 : {script.Count}（本文） + {SpeakerKeys.Length}（話者） = {incoming.Count}");
            report.AppendLine($"新規キー       : {newKeys.Count}{Preview(newKeys)}");
            report.AppendLine($"日本語が変わった: {changedKeys.Count}{Preview(changedKeys)}");
            report.AppendLine($"原稿から消えた : {removedKeys.Count}{Preview(removedKeys)}（CSV には残してあります。手で消さないこと）");
            report.AppendLine($"索引へ書いたメタ: {metaWritten} 件");
            report.AppendLine();
            report.AppendLine("次の手順: LocalizationEditorWindow の「Generate Missing SOs」→ " +
                              "StoryTextTable の「フォルダから索引を再構築」→「検証」");
            return report.ToString();
        }

        static string Preview(List<string> keys)
        {
            if (keys.Count == 0) return string.Empty;

            IEnumerable<string> head = keys.Take(10);
            string suffix = keys.Count > 10 ? " …" : string.Empty;
            return $" [{string.Join(", ", head)}{suffix}]";
        }

        static string BuildContext(ScriptLine line)
        {
            string stage = line.Bundle switch
            {
                StoryBundle.Stage1 => "序盤",
                StoryBundle.Stage2 => "中盤",
                StoryBundle.Stage3 => "終盤",
                _ => "クリア後",
            };

            string kind = line.Track switch
            {
                StoryTrack.News => "テレビニュース／政権発表の読み上げ",
                StoryTrack.Life => "主人公の周囲から聞こえる生活音",
                _ => "宇宙人（NPC）の台詞",
            };

            string speaker = string.IsNullOrEmpty(line.SpeakerLabel)
                ? string.Empty
                : $"話者は「{line.SpeakerLabel}」。";

            return $"{stage}の{kind}。{speaker}画面下部の黒帯に最大2行で表示する。";
        }

        // ================================================================== //
        // 索引 SO のメタ欄
        // ================================================================== //

        /// <summary>
        /// 索引 SO へ束・トラック・話者・順序制約を書く。
        /// 訳文（TextDataSO）の紐づけは「フォルダから索引を再構築」が担当する。
        /// </summary>
        static int WriteTableMeta(List<ScriptLine> script)
        {
            StoryTextTableSO table = LoadOrCreateTable();
            Dictionary<string, OrderMeta> orderTable = BuildOrderMetaTable();

            int written = 0;

            foreach (ScriptLine line in script)
            {
                StoryTextEntry entry = FindOrAddEntry(table, line.Key);
                entry.SpeakerKey = line.SpeakerKey;
                entry.Bundle = line.Bundle;
                entry.Track = line.Track;

                OrderMeta meta = orderTable.TryGetValue(line.Key, out OrderMeta found)
                    ? found
                    : new OrderMeta();

                entry.OrderGroupId = meta.OrderGroupId;
                entry.OrderIndexInGroup = meta.OrderIndexInGroup;
                entry.PinToBundleEnd = meta.PinToBundleEnd;
                entry.RequiresShownKey = meta.RequiresShownKey;
                entry.PairAfterKey = meta.PairAfterKey;
                entry.NotImmediatelyAfterKey = meta.NotImmediatelyAfterKey;
                entry.ForceBeforeRemaining = meta.ForceBeforeRemaining;

                if (entry.Text == null) entry.Text = LoadTextAsset(line.Key);

                written++;
            }

            // 話者キーも索引に載せる（本文ではないので束・トラックは使われない）
            foreach ((string key, string _) in SpeakerKeys)
            {
                StoryTextEntry entry = FindOrAddEntry(table, key);
                if (entry.Text == null) entry.Text = LoadTextAsset(key);
                written++;
            }

            table.RebuildIndex();
            EditorUtility.SetDirty(table);
            AssetDatabase.SaveAssets();
            return written;
        }

        public static StoryTextTableSO LoadOrCreateTable()
        {
            var table = AssetDatabase.LoadAssetAtPath<StoryTextTableSO>(TABLE_ASSET_PATH);
            if (table != null) return table;

            EnsureFolder(Path.GetDirectoryName(TABLE_ASSET_PATH).Replace('\\', '/'));

            table = CreateInstance<StoryTextTableSO>();
            AssetDatabase.CreateAsset(table, TABLE_ASSET_PATH);
            AssetDatabase.SaveAssets();
            return table;
        }

        public static StoryTextEntry FindOrAddEntry(StoryTextTableSO table, string key)
        {
            for (int i = 0; i < table.Entries.Count; i++)
            {
                if (table.Entries[i] != null && table.Entries[i].Key == key) return table.Entries[i];
            }

            var entry = new StoryTextEntry { Key = key };
            table.Entries.Add(entry);
            return entry;
        }

        public static TextDataSO LoadTextAsset(string key) =>
            AssetDatabase.LoadAssetAtPath<TextDataSO>($"{TEXT_SO_FOLDER}/{key}.asset");

        // ================================================================== //
        // CSV I/O — 既存 CSV は9列固定。列を増やさないこと
        // ⚠️ NpcLineImportWindow も同じ実装を呼ぶ（9列の扱いを2箇所に持たない）。
        //    public にしてあるのはそのためで、外から呼ばれる前提の API である。
        // ================================================================== //

        public static Dictionary<string, string[]> ReadExistingCsv(string csvPath, out string headerLine)
        {
            headerLine = CSV_HEADER;
            var result = new Dictionary<string, string[]>(StringComparer.Ordinal);

            if (!File.Exists(csvPath)) return result;

            string text = File.ReadAllText(csvPath, Encoding.UTF8);
            List<string> rows = SplitCsvIntoRows(text);
            if (rows.Count == 0) return result;

            headerLine = rows[0];

            for (int i = 1; i < rows.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(rows[i])) continue;

                List<string> cols = SplitCsvLine(rows[i]);
                while (cols.Count < 9) cols.Add(string.Empty);

                string key = cols[0].Trim();
                if (key.Length == 0) continue;

                result[key] = cols.Take(9).ToArray();
            }

            return result;
        }

        public static string JoinCsv(IReadOnlyList<string> cols)
        {
            var quoted = new string[cols.Count];
            for (int i = 0; i < cols.Count; i++) quoted[i] = QuoteCsvField(cols[i]);
            return string.Join(",", quoted);
        }

        static string QuoteCsvField(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
                return $"\"{value.Replace("\"", "\"\"")}\"";
            return value;
        }

        /// <summary>ダブルクォート内の改行を考慮して行に割る（LocalizationEditorWindow と同じ扱い）。</summary>
        public static List<string> SplitCsvIntoRows(string fullText)
        {
            var rows = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < fullText.Length; i++)
            {
                char c = fullText[i];

                if (c == '"')
                {
                    inQuotes = !inQuotes;
                    sb.Append(c);
                    continue;
                }

                if (!inQuotes && (c == '\n' || c == '\r'))
                {
                    if (c == '\r' && i + 1 < fullText.Length && fullText[i + 1] == '\n') i++;
                    rows.Add(sb.ToString());
                    sb.Clear();
                    continue;
                }

                sb.Append(c);
            }

            if (sb.Length > 0) rows.Add(sb.ToString());
            return rows;
        }

        public static List<string> SplitCsvLine(string line)
        {
            var result = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            sb.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                else if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    result.Add(sb.ToString());
                    sb.Clear();
                }
                else
                {
                    sb.Append(c);
                }
            }

            result.Add(sb.ToString());
            return result;
        }

        // ================================================================== //
        // パス
        // ================================================================== //

        public static string GetProjectRoot() =>
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;

        public static void EnsureFolder(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath)) return;

            string parent = Path.GetDirectoryName(assetFolderPath)?.Replace('\\', '/');
            string leaf = Path.GetFileName(assetFolderPath);

            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureFolder(parent);

            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
