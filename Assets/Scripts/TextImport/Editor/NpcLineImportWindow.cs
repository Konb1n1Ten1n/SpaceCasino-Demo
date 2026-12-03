using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SpaceCasino.NPC;
using TextImport;
using UnityEditor;
using UnityEngine;

namespace SpaceCasino.TextImportEditor
{
    /// <summary>
    /// 宇宙人の声と会話の原稿を機械で読んで、
    /// 翻訳用 CSV・索引 SO・勧誘会話 CSV・罪状アセットへ流し込む。
    ///
    /// <b>原稿 → 生成物は一方向。</b> 生成物から原稿へは戻さない。
    /// 文言を直すときは<b>原稿を直してから</b>ここを回し直すこと。
    ///
    /// <see cref="StoryScriptImportWindow"/> と行の書式は同じで、拾う接頭辞だけが違う
    /// （あちらは <c>- `STORY_</c>、こちらは <c>- `NPC_</c>）。CSV の 9 列の扱いは
    /// あちらの実装をそのまま呼んでいる（2箇所に持たない）。
    ///
    /// 手順:
    ///   1. 「原稿を取り込む」          → NpcLinesImport.csv ＋ NpcLineTable.asset
    ///   2. CSV Translator で翻訳       → 会話はCSVのみ、短文はOutputData/NpcLines/*.asset
    ///   3. 「訳文を索引に結び直す」    → 索引の Text 欄を埋める
    ///   4. 「勧誘台本を会話CSVへ」     → npcid_*.csv ＋ NpcDialogueData の再生成
    ///   5. 「罪状を流し込む」          → CrimeTextData.asset
    /// </summary>
    public sealed class NpcLineImportWindow : EditorWindow
    {
        public const string SCRIPT_MD_PATH = "Docs/Story_NpcLines_Draft.md";
        public const string TALK_SCRIPT_MD_PATH = "Docs/Story_NpcTalk_Draft.md";
        public const string CSV_PATH = "Assets/Scripts/TextImport/CSV/NpcLinesImport.csv";
        public const string TEXT_SO_FOLDER = "Assets/Scripts/TextImport/OutputData/NpcLines";
        public const string TABLE_ASSET_PATH = "Assets/Scripts/TextImport/OutputData/NpcLineTable.asset";

        public const string CRIME_ASSET_PATH = "Assets/SOdata/NPC/Shared/CrimeTextData.asset";
        public const string DIALOGUE_SO_FOLDER = "Assets/Resources/NpcDialogue";

        /// <summary>罪状の既存件数。<b>この 7 件より前に新しい罪状を挿してはいけない。</b></summary>
        /// <remarks>
        /// <see cref="NpcRuntimeData.CrimeTextIndex"/> は配列の添字そのものをセーブに持っている。
        /// 前に挿すと、既に捕獲済みの個体の罪状が全部ずれる。
        /// </remarks>
        public const int CRIME_EXISTING_COUNT = 7;

        /// <summary>選択肢のラベル。全台本で共通（原稿 §5）。</summary>
        public const string CHOICE_YES_KEY = "NPC_TALK_CHOICE_YES";
        public const string CHOICE_LATER_KEY = "NPC_TALK_CHOICE_LATER";
        const string CHOICE_YES_JP = "いいよ！";
        const string CHOICE_LATER_JP = "少し考えさせて";

        /// <summary>捕獲へ派生する行の目印。<see cref="UIcanvasCtrl"/> が LineId の中を見る。</summary>
        const string CAPTURE_MARK = "_[CAPTURE]";

        // 会話の種族定義を一箇所に集め、話者検査・翻訳文脈・書き出し先で共用する。
        static readonly (string Species, string CsvPath, string Speaker, string Culture)[] TALK_SPECIES =
        {
            ("RABBIT", "Assets/SOdata/NPC/npcid_rabbit/npcid_rabbit.csv", "うさぎ星人",
                "うさぎ星人。低重力の風原と灯りの集落で、跳躍・配達・共同建築・祭りを大切にする。英語の種族名はRabbit alien。"),
            ("SNAGON", "Assets/SOdata/NPC/npcid_snagon/npcid_snagon.csv", "スネーゴン",
                "スネーゴン。寒冷地表と地熱洞窟で、暖石・鱗の手入れ・昼寝・風読み・語り継ぎを大切にする。英語の種族名はSnagon。"),
            ("DAILEON", "Assets/SOdata/NPC/npcid_daileon/npcid_daileon.csv", "ダイレオン",
                "ダイレオン。英語名Daileon。一人称はオレ。格好つけたがりの世話焼きで、褒められると照れる。結晶・光・思い出の石を大切にする。気取った発言と素直な本音のずれを自然に訳す。"),
            ("ICECARGOT", "Assets/SOdata/NPC/npcid_icecargot/npcid_icecargot.csv", "アイスカルゴ",
                "アイスカルゴ。英語名Icecargot。一人称はぼく。柔らかな口調ののんびり旅人で、木陰や涼しい道への評価には厳しい。殻は家。暑さに弱い宇宙生物で、食品そのものではない。"),
            ("PANDANGO", "Assets/SOdata/NPC/npcid_pandango/npcid_pandango.csv", "パンダンゴ",
                "パンダンゴ。英語名Pandango。一人称はぼく。休憩の準備まで几帳面な怠け者で、好きな手仕事には熱心。バランス・共同作業・お茶の文化。大真面目に休む段取りを語る可笑しさを保つ。"),
            ("CANDYARMADILLO", "Assets/SOdata/NPC/npcid_candyarmadillo/npcid_candyarmadillo.csv", "キャンディアルマジロ",
                "キャンディアルマジロ。英語名Candy Armadillo。一人称はあたし。用心深い冒険好きで、旅支度ばかり増える。殻の模様・甘い香り・贈り物の文化。慎重さと好奇心のずれを軽快に訳す。"),
            ("BAGGHOST", "Assets/SOdata/NPC/npcid_bagghost/npcid_bagghost.csv", "袋おばけ",
                "袋おばけ。英語名Bag Ghost。一人称はわたし。人懐っこく礼儀正しすぎるいたずら好き。風・物音・拾い物の宝物・かくれんぼの文化。丁寧な気遣いといたずらのずれを保つ。死者とは断定しない。"),
        };

        /// <summary>原稿で使ってよい話者タグ（原稿 §1-1）。</summary>
        static readonly string[] SPEAKER_LABELS = TALK_SPECIES.Select(item => item.Speaker)
            .Concat(new[] { "同席者", "Pairuca", "罪状" }).ToArray();

        static readonly Regex TALK_KEY_REGEX = new Regex(
            @"^NPC_TALK_(" + string.Join("|", TALK_SPECIES.Select(item => Regex.Escape(item.Species))) +
            @")_(PRE|S4)_(ARR|HOME|SKILL|SIGHT|HOPE|FREE|NAME|WORK|TRAVEL|LIFE)_([0-9]{3})_(0[1-6])$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        static readonly string[] PRE_THEMES = { "ARR", "HOME", "SKILL", "SIGHT", "HOPE" };
        static readonly string[] STAGE4_THEMES = { "FREE", "NAME", "WORK", "TRAVEL", "LIFE" };

        static readonly string[] FORBIDDEN_TALK_TERMS =
        {
            "政府", "政権", "OAS", "オーエーエス", "開発局", "強制労働", "奴隷", "監禁",
            "誘拐", "搾取", "捕獲", "円", "ドル", "ユーロ", "人民元", "ウォン", "ルーブル",
        };

        static readonly string[] PRE_UNSETTLING_TERMS =
        {
            "帰れない", "逃げたい", "助けて", "閉じ込め", "無理やり", "働かされ", "怖い", "苦しい",
        };

        /// <summary>キーの接頭辞。ここに無い接頭辞は誤字とみなして止める。</summary>
        static readonly string[] KEY_PREFIXES =
        {
            "NPC_MINE_", "NPC_TABLE_PAIRUCA_CARD_", "NPC_TABLE_SEAT_", "NPC_TALK_", "NPC_CRIME_",
        };

        [MenuItem("Tools/Localization/NPC Line Importer")]
        static void Open()
        {
            GetWindow<NpcLineImportWindow>("NPC Line Importer").minSize = new Vector2(480f, 300f);
        }

        Vector2 _scroll;
        string _lastReport = string.Empty;

        void OnGUI()
        {
            EditorGUILayout.LabelField("宇宙人の声 原稿 → CSV ／ 索引 ／ 会話 ／ 罪状", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                $"入力 : {SCRIPT_MD_PATH}\n" +
                $"       {TALK_SCRIPT_MD_PATH}\n" +
                $"出力 : {CSV_PATH}\n" +
                $"       {TABLE_ASSET_PATH}\n" +
                $"       {TEXT_SO_FOLDER}/<Key>.asset（会話以外をCSV Translatorが作る）\n\n" +
                "原稿の日本語が権威です。CSV を手で直さないでください。",
                MessageType.Info);

            EditorGUILayout.Space();

            if (GUILayout.Button("1. 原稿を取り込む（CSV ＋ 索引）", GUILayout.Height(28)))
                Run(ImportScript);

            EditorGUILayout.HelpBox(
                "2. CSV Translator（Tools/Localization/CSV Translator）で\n" +
                $"   CSV に {CSV_PATH}、SO フォルダに {TEXT_SO_FOLDER} を指定します。\n" +
                "   会話を一括翻訳するときはCSV onlyを有効にします。",
                MessageType.None);

            if (GUILayout.Button("3. 訳文の器を索引に結び直す", GUILayout.Height(24)))
                Run(RelinkTable);

            if (GUILayout.Button("4. 勧誘台本を会話 CSV へ書き出す", GUILayout.Height(24)))
                Run(ExportTalkScripts);

            if (GUILayout.Button("5. 罪状を CrimeTextData へ流し込む", GUILayout.Height(24)))
                Run(ImportCrimes);

            EditorGUILayout.Space();

            if (!string.IsNullOrEmpty(_lastReport))
            {
                _scroll = EditorGUILayout.BeginScrollView(_scroll);
                EditorGUILayout.TextArea(_lastReport, GUILayout.ExpandHeight(true));
                EditorGUILayout.EndScrollView();
            }
        }

        void Run(Func<string> action)
        {
            try
            {
                _lastReport = action();
                Debug.Log($"[NpcLineImport] 完了\n{_lastReport}");
            }
            catch (Exception e)
            {
                _lastReport = $"失敗: {e.Message}";
                Debug.LogError($"[NpcLineImport] {e}");
                EditorUtility.DisplayDialog("NPC Line Importer", _lastReport, "OK");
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
            public string Body;
        }

        /// <summary>
        /// 原稿から本文行を拾う。
        ///
        /// ⚠️ 「NPC_ を含む行を全部拾う」実装にしてはいけない。原稿は解説の表や引用ブロックで
        ///    キー名を大量に引用している。かならず「行頭が - `NPC_ である行」だけを拾うこと。
        /// </summary>
        public static List<ScriptLine> ParseScript(string markdown)
        {
            var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var result = new List<ScriptLine>();

            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i];
                if (!raw.StartsWith("- `NPC_", StringComparison.Ordinal)) continue;

                int keyEnd = raw.IndexOf('`', 3);
                if (keyEnd < 0)
                    throw new InvalidDataException($"{i + 1} 行目: キーの閉じバッククォートがありません: {raw}");

                string key = raw.Substring(3, keyEnd - 3).Trim();
                if (!KEY_PREFIXES.Any(p => key.StartsWith(p, StringComparison.Ordinal)))
                    throw new InvalidDataException($"{i + 1} 行目: 見覚えのないキーです（誤字？）: {key}");

                string speakerLabel = string.Empty;
                int open = raw.IndexOf('〈', keyEnd);
                if (open >= 0)
                {
                    int close = raw.IndexOf('〉', open);
                    if (close < 0)
                        throw new InvalidDataException($"{i + 1} 行目: 話者タグ 〈…〉 が閉じていません: {raw}");

                    speakerLabel = raw.Substring(open + 1, close - open - 1).Trim();
                }

                if (Array.IndexOf(SPEAKER_LABELS, speakerLabel) < 0)
                    throw new InvalidDataException(
                        $"{key} の話者「{speakerLabel}」が原稿 §1-1 の表にありません");

                // 本文は次の行から。次のキー行・空行・引用・見出しで終わる
                var body = new StringBuilder();
                for (int j = i + 1; j < lines.Length; j++)
                {
                    string next = lines[j];
                    if (string.IsNullOrWhiteSpace(next)) break;
                    if (next.StartsWith("- `NPC_", StringComparison.Ordinal)) break;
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
                    Body = body.ToString(),
                });
            }

            return result;
        }

        /// <summary>
        /// 記号だけの本（「……」など）か。訳さずに 5 言語とも同じ記号を使う＝Lock=TRUE にする。
        ///
        /// ⚠️ 語が1文字でも入っていたら false。原稿 §8-2 の一覧はこの判定で機械的に決まる
        ///    （手で並べた一覧を持つと、原稿に足したときに片方だけ古くなる）。
        /// </summary>
        public static bool IsSymbolOnly(string body)
        {
            if (string.IsNullOrEmpty(body)) return false;

            foreach (char c in body)
            {
                if (c == '…' || c == '‥' || c == '。' || c == '、' || c == '・'
                    || c == '.' || c == ',' || c == ' ' || c == '　' || c == '\n') continue;

                return false;
            }

            return true;
        }

        /// <summary>DeepL に渡す 1 文（原稿 §8-1 の写し）。</summary>
        public static string BuildContext(string key)
        {
            if (key.StartsWith("NPC_MINE_", StringComparison.Ordinal))
            {
                if (key.Contains("_S1_"))
                    return "惑星に流れ着いた宇宙人が、村を手伝うつもりで採掘している。明るく元気。" +
                           "一人称は「ボク」（うさぎ星人）／「オイラ」（スネーゴン）。「村長さん」はプレイヤーの呼び名。";
                if (key.Contains("_S2_"))
                    return "同じ宇宙人が疲れてきている。体と時間の話だけで、不満や告発は言わない。弱く、まだ礼儀正しい。";
                if (key.Contains("_S3_"))
                    return "ほとんど沈黙。省略記号と途切れた一語だけ。文を補完しない。";

                return "同じ宇宙人が、今は自分の意思で掘っている。穏やかで、少し照れくさい。";
            }

            if (key.StartsWith("NPC_TABLE_PAIRUCA_", StringComparison.Ordinal))
                return "テレビゲーム会社の運営スタッフ（ディーラー）の接客文。丁寧語。感情を出さない。政治的な語は使わない。";

            if (key.StartsWith("NPC_TABLE_SEAT_", StringComparison.Ordinal))
            {
                return key.Contains("_S4_")
                    ? "同じ客が、今は自分で来て自分で帰れる。軽く、明るい。"
                    : "カジノの卓に座る客の小さな独り言。負けた愚痴にも、帰れない者の呟きにも読めるように、どちらにも寄せない。";
            }

            if (key.StartsWith("NPC_TALK_", StringComparison.Ordinal))
            {
                Match match = TALK_KEY_REGEX.Match(key);
                if (!match.Success)
                    return "宇宙人との会話で使う短い選択肢。";

                bool stage4 = match.Groups[2].Value == "S4";
                string culture = Array.Find(TALK_SPECIES, item => item.Species == match.Groups[1].Value).Culture;

                return stage4
                    ? culture + " 自由になった後、自分の名前・仕事・故郷との往来・共同生活を自分の意思で選ぶ。『村長さん』とは呼ばない。"
                    : culture + " 漂着後も好意的で無邪気。プレイヤーを『村長さん』と呼び、手伝いたい希望を明るく申し出る。";
            }

            if (key.StartsWith("NPC_CRIME_", StringComparison.Ordinal))
                return "役所の書類に書かれた罪名。名詞句で、「〜した罪」で終わる。皮肉は訳に足さない。";

            return string.Empty;
        }

        // ================================================================== //
        // 1. 原稿 → CSV ＋ 索引
        // ================================================================== //

        public static string ImportScript()
        {
            string projectRoot = StoryScriptImportWindow.GetProjectRoot();
            var script = new List<ScriptLine>();
            foreach (string assetPath in new[] { SCRIPT_MD_PATH, TALK_SCRIPT_MD_PATH })
            {
                string mdPath = Path.Combine(projectRoot, assetPath);
                if (!File.Exists(mdPath))
                    throw new FileNotFoundException($"原稿が見つかりません: {mdPath}");

                script.AddRange(ParseScript(File.ReadAllText(mdPath, Encoding.UTF8)));
            }

            if (script.Count == 0)
                throw new InvalidDataException("原稿から1行も拾えませんでした。書式が変わっていないか確認してください");

            var incoming = new List<(string Key, string JP, string Context, bool Lock)>();
            foreach (ScriptLine line in script)
            {
                if (IsTalkKey(line.Key))
                {
                    Match talkMatch = TALK_KEY_REGEX.Match(line.Key);
                    if (!talkMatch.Success)
                        throw new InvalidDataException($"旧形式または不正な会話キーです: {line.Key}");

                    string expectedSpeaker = Array.Find(TALK_SPECIES,
                        item => item.Species == talkMatch.Groups[1].Value).Speaker;
                    if (line.SpeakerLabel != expectedSpeaker)
                        throw new InvalidDataException(
                            $"{line.Key}: 話者は「{expectedSpeaker}」である必要があります");
                }

                incoming.Add((line.Key, line.Body, BuildContext(line.Key), IsSymbolOnly(line.Body)));
            }

            // 選択肢のラベルは原稿の本文行では無い（全台本で共通の 2 本）ので、ここで足す
            incoming.Add((CHOICE_YES_KEY, CHOICE_YES_JP,
                "宇宙人の申し出を受け入れる選択肢のボタン文言。短く、くだけた了承。", false));
            incoming.Add((CHOICE_LATER_KEY, CHOICE_LATER_JP,
                "宇宙人の申し出をいったん保留する選択肢のボタン文言。断りではなく先送り。", false));

            string csvPath = Path.Combine(StoryScriptImportWindow.GetProjectRoot(), CSV_PATH);
            Dictionary<string, string[]> existing =
                StoryScriptImportWindow.ReadExistingCsv(csvPath, out string headerLine);

            var newKeys = new List<string>();
            var changedKeys = new List<string>();
            var writtenKeys = new HashSet<string>(StringComparer.Ordinal);
            var sb = new StringBuilder();
            sb.AppendLine(headerLine);

            foreach ((string key, string jp, string context, bool locked) in incoming)
            {
                if (!writtenKeys.Add(key))
                    throw new InvalidDataException($"キーが重複しています: {key}");

                string lockCell = locked ? "TRUE" : "FALSE";

                if (existing.TryGetValue(key, out string[] row))
                {
                    if (row[1] != jp) changedKeys.Add(key);

                    // ⚠️ Lock=TRUE の行も日本語・文脈・Lock を原稿から書き直すこと。
                    //    ここを「触らない」にすると、記号だけの本を原稿で直しても永久に反映されず、
                    //    語のある本へ書き直しても Lock が TRUE のまま残って訳されない。
                    //    この Lock は人が手で付けるのではなく IsSymbolOnly が機械で決めている
                    //    （StoryScriptImportWindow は手で付ける前提なので、あちらは上書きしない）。
                    //    手で入れた訳（EN〜KO）と Last_JP はそのまま残す。
                    //    記号そのものを変えたときは、5 言語ぶんを手で直すこと。

                    // ⚠️ Last_JP は既存の値をそのまま残す。日本語が変わった行だけ Last_JP が古いまま
                    //    残り、次の DeepL 実行で訳し直される
                    sb.AppendLine(StoryScriptImportWindow.JoinCsv(new[]
                    {
                        key, jp, row[2], row[3], row[4], row[5], row[6], context, lockCell,
                    }));
                }
                else
                {
                    newKeys.Add(key);
                    sb.AppendLine(StoryScriptImportWindow.JoinCsv(new[]
                    {
                        key, jp, string.Empty, string.Empty, string.Empty,
                        string.Empty, string.Empty, context, lockCell,
                    }));
                }
            }

            // 短文と罪状は従来どおり残す。会話だけは今回の原稿を権威として旧キーを残さない。
            var removedKeys = existing.Keys.Where(k => !writtenKeys.Contains(k)).ToList();
            foreach (string key in removedKeys)
            {
                if (IsTalkKey(key)) continue;
                sb.AppendLine(StoryScriptImportWindow.JoinCsv(existing[key]));
            }

            Directory.CreateDirectory(Path.GetDirectoryName(csvPath) ?? string.Empty);
            File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(false));
            AssetDatabase.Refresh();

            int deletedTalkTextAssets = DeleteTalkTextAssets();
            int linked = WriteTable(writtenKeys);

            int lockedCount = incoming.Count(x => x.Lock);
            var report = new StringBuilder();
            report.AppendLine($"取り込んだ行数 : {script.Count}（原稿） + 2（選択肢ラベル） = {incoming.Count}");
            report.AppendLine($"新規キー       : {newKeys.Count}{Preview(newKeys)}");
            report.AppendLine($"日本語が変わった: {changedKeys.Count}{Preview(changedKeys)}");
            int removedTalkCount = removedKeys.Count(IsTalkKey);
            report.AppendLine($"原稿から消えた : {removedKeys.Count}{Preview(removedKeys)}" +
                              $"（旧会話 {removedTalkCount} 行は削除、その他は保持）");
            report.AppendLine($"Lock=TRUE      : {lockedCount}（記号だけの本。訳さず手で入れる）");
            report.AppendLine($"旧会話TextDataSO削除: {deletedTalkTextAssets}");
            report.AppendLine($"索引の行数     : {linked}");
            report.AppendLine();
            report.AppendLine("次の手順: CSV Translator で翻訳 → 「訳文の器を索引に結び直す」");
            return report.ToString();
        }

        static string Preview(List<string> keys)
        {
            if (keys.Count == 0) return string.Empty;

            IEnumerable<string> head = keys.Take(10);
            string suffix = keys.Count > 10 ? " …" : string.Empty;
            return $" [{string.Join(", ", head)}{suffix}]";
        }

        // ================================================================== //
        // 3. 索引（キー → プール → 訳文の器）
        // ================================================================== //

        public static string RelinkTable()
        {
            Dictionary<string, string[]> csv = ReadCsvOrThrow();
            int linked = WriteTable(new HashSet<string>(csv.Keys, StringComparer.Ordinal));

            NpcLineTableSO table = LoadOrCreateTable();
            int missing = table.Entries.Count(e => e != null && e.Text == null);

            return $"索引の行数: {linked}\n" +
                   $"訳文の器がまだ無い行: {missing}" +
                   (missing > 0 ? "（CSV Translator の翻訳 or Generate Missing SOs を先に回してください）" : "");
        }

        /// <summary>索引へキー・プール名・訳文の器を書く。</summary>
        static int WriteTable(HashSet<string> keys)
        {
            NpcLineTableSO table = LoadOrCreateTable();

            // 勧誘会話は専用NpcDialogueDataSOから直接読むため、短文索引と中間TextDataSOには載せない。
            table.Entries.RemoveAll(entry => entry != null && IsTalkKey(entry.Key));

            foreach (string key in keys)
            {
                if (IsTalkKey(key)) continue;
                NpcLineEntry entry = FindOrAddEntry(table, key);
                entry.PoolId = NpcLineTableSO.ResolvePoolId(key);
                entry.Text = AssetDatabase.LoadAssetAtPath<TextDataSO>($"{TEXT_SO_FOLDER}/{key}.asset");
            }

            table.RebuildIndex();
            EditorUtility.SetDirty(table);
            AssetDatabase.SaveAssets();
            return table.Entries.Count;
        }

        /// <summary>会話専用データへ移行済みのNPC_TALK TextDataSOだけを限定削除する。</summary>
        static int DeleteTalkTextAssets()
        {
            if (!AssetDatabase.IsValidFolder(TEXT_SO_FOLDER)) return 0;

            string folderPrefix = TEXT_SO_FOLDER.TrimEnd('/') + "/";
            int deleted = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:TextDataSO", new[] { TEXT_SO_FOLDER }))
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid).Replace('\\', '/');
                if (!assetPath.StartsWith(folderPrefix, StringComparison.Ordinal)) continue;

                string fileName = Path.GetFileName(assetPath);
                if (!fileName.StartsWith("NPC_TALK_", StringComparison.Ordinal)
                    || !fileName.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!AssetDatabase.DeleteAsset(assetPath))
                    throw new IOException($"旧会話TextDataSOを削除できませんでした: {assetPath}");

                deleted++;
            }

            return deleted;
        }

        static bool IsTalkKey(string key) =>
            !string.IsNullOrEmpty(key) && key.StartsWith("NPC_TALK_", StringComparison.Ordinal);

        public static NpcLineTableSO LoadOrCreateTable()
        {
            var table = AssetDatabase.LoadAssetAtPath<NpcLineTableSO>(TABLE_ASSET_PATH);
            if (table != null) return table;

            StoryScriptImportWindow.EnsureFolder(
                Path.GetDirectoryName(TABLE_ASSET_PATH).Replace('\\', '/'));

            table = CreateInstance<NpcLineTableSO>();
            AssetDatabase.CreateAsset(table, TABLE_ASSET_PATH);
            AssetDatabase.SaveAssets();
            return table;
        }

        static NpcLineEntry FindOrAddEntry(NpcLineTableSO table, string key)
        {
            for (int i = 0; i < table.Entries.Count; i++)
            {
                if (table.Entries[i] != null && table.Entries[i].Key == key) return table.Entries[i];
            }

            var entry = new NpcLineEntry { Key = key };
            table.Entries.Add(entry);
            return entry;
        }

        // ================================================================== //
        // 4. 勧誘台本 → 会話 CSV
        // ================================================================== //

        /// <summary>訳文つきの1行。</summary>
        sealed class Localized
        {
            public string JP = string.Empty;
            public string EN = string.Empty;
            public string CN = string.Empty;
            public string RU = string.Empty;
            public string KO = string.Empty;
        }

        public static string ExportTalkScripts()
        {
            Dictionary<string, string[]> csv = ReadCsvOrThrow();

            Localized yes = Pick(csv, CHOICE_YES_KEY);
            Localized later = Pick(csv, CHOICE_LATER_KEY);
            EnsureAllLanguages(CHOICE_YES_KEY, yes);
            EnsureAllLanguages(CHOICE_LATER_KEY, later);

            var report = new StringBuilder();
            var uniqueScriptSignatures = new HashSet<string>(StringComparer.Ordinal);

            // ⚠️ 全種族ぶんを先に組み立て切ってから書く。種族ごとに「組んで書く」を繰り返すと、
            //    後続の種族の原稿が壊れていたときに、先行種族だけ新しい状態で止まる
            var pending = new List<(string CsvPath, int ScriptCount, List<string[]> Rows)>();

            foreach (string key in csv.Keys.Where(IsTalkKey))
            {
                if (key == CHOICE_YES_KEY || key == CHOICE_LATER_KEY) continue;
                if (!TALK_KEY_REGEX.IsMatch(key))
                    throw new InvalidDataException($"旧形式または不正な会話キーが残っています: {key}");
            }

            foreach (var definition in TALK_SPECIES)
            {
                string species = definition.Species;
                string csvPath = definition.CsvPath;
                string prefix = $"NPC_TALK_{species}_";
                var scripts = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
                foreach (string key in csv.Keys)
                {
                    if (!key.StartsWith(prefix, StringComparison.Ordinal)) continue;

                    Match match = TALK_KEY_REGEX.Match(key);
                    if (!match.Success)
                        throw new InvalidDataException($"会話キーの形式が不正です: {key}");

                    string period = match.Groups[2].Value;
                    string theme = match.Groups[3].Value;
                    int scriptNumber = int.Parse(match.Groups[4].Value);
                    string[] allowedThemes = period == "S4" ? STAGE4_THEMES : PRE_THEMES;
                    if (Array.IndexOf(allowedThemes, theme) < 0)
                        throw new InvalidDataException($"{key}: {period} ではテーマ {theme} を使えません");
                    if (scriptNumber < 1 || scriptNumber > 25)
                        throw new InvalidDataException($"{key}: テーマ内の台本番号は001〜025にしてください");

                    int lastSeparator = key.LastIndexOf('_');
                    string scriptId = key.Substring(0, lastSeparator);

                    if (!scripts.TryGetValue(scriptId, out List<string> lines))
                    {
                        lines = new List<string>();
                        scripts.Add(scriptId, lines);
                    }
                    lines.Add(key);
                }

                if (scripts.Count != 250)
                    throw new InvalidDataException(
                        $"{species} の台本数が250本ではありません（{scripts.Count}本）");

                var rows = new List<string[]>();
                foreach (string period in new[] { "PRE", "S4" })
                {
                    string[] themes = period == "S4" ? STAGE4_THEMES : PRE_THEMES;
                    foreach (string theme in themes)
                    {
                        for (int number = 1; number <= 25; number++)
                        {
                            string scriptId = $"NPC_TALK_{species}_{period}_{theme}_{number:000}";
                            if (!scripts.TryGetValue(scriptId, out List<string> keys))
                                throw new InvalidDataException($"必要な台本がありません: {scriptId}");

                            keys.Sort(StringComparer.Ordinal);
                            ValidateTalkScript(scriptId, period, keys, csv, uniqueScriptSignatures);
                            rows.AddRange(BuildScriptRows(scriptId, keys, csv, yes, later));
                        }
                    }
                }

                if (rows.Count != 1500)
                    throw new InvalidDataException($"{species} の会話行数が1,500行ではありません（{rows.Count}行）");

                pending.Add((csvPath, scripts.Count, rows));
            }

            int expectedScripts = TALK_SPECIES.Length * 250;
            int expectedRows = expectedScripts * 6;
            if (pending.Sum(item => item.ScriptCount) != expectedScripts || pending.Sum(item => item.Rows.Count) != expectedRows)
                throw new InvalidDataException($"会話全体が{expectedScripts:N0}台本／{expectedRows:N0}行になっていません");

            // 全種族を検査し切った後で、それぞれのCSVを全面置換する。
            foreach ((string csvPath, int scriptCount, List<string[]> rows) in pending)
                WriteDialogueCsv(csvPath, rows);

            AssetDatabase.Refresh();

            foreach ((string csvPath, int scriptCount, List<string[]> rows) in pending)
            {
                string npcId = Path.GetFileNameWithoutExtension(csvPath);
                ClosedBetaDebugWindow.ImportNpcDialogueCsv(
                    Path.Combine(StoryScriptImportWindow.GetProjectRoot(), csvPath),
                    DIALOGUE_SO_FOLDER, out string message);

                report.AppendLine($"{npcId}: 台本 {scriptCount} 本 / {rows.Count} 行を全面再生成 → {message}");
            }

            AssetDatabase.Refresh();
            report.AppendLine();
            report.AppendLine($"合計{expectedScripts:N0}台本／{expectedRows:N0}行。原稿にない旧会話行は残していません。");
            return report.ToString();
        }

        static void ValidateTalkScript(
            string scriptId, string period, List<string> keys, Dictionary<string, string[]> csv,
            HashSet<string> uniqueScriptSignatures)
        {
            if (keys.Count != 6)
                throw new InvalidDataException($"{scriptId} が6行ではありません（{keys.Count}行）");

            bool mentionsVillageChief = false;
            var normalizedBodies = new List<string>(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                string expected = $"{scriptId}_{i + 1:00}";
                if (keys[i] != expected)
                    throw new InvalidDataException($"{scriptId}: {i + 1:00}行目がありません（実際: {keys[i]}）");

                Localized text = Pick(csv, keys[i]);
                EnsureAllLanguages(keys[i], text);

                string jp = (text.JP ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
                int lineBreaks = jp.Count(c => c == '\n');
                int characterCount = jp.Count(c => c != '\n');
                if (lineBreaks > 1 || characterCount > 48)
                    throw new InvalidDataException(
                        $"{keys[i]}: 日本語は2行・48文字以内にしてください（改行{lineBreaks}個、{characterCount}文字）");

                normalizedBodies.Add(jp.Trim());

                foreach (string forbidden in FORBIDDEN_TALK_TERMS)
                {
                    if (jp.IndexOf(forbidden, StringComparison.OrdinalIgnoreCase) >= 0)
                        throw new InvalidDataException($"{keys[i]} に禁止語「{forbidden}」があります");
                }

                if (period == "S4" && jp.Contains("村長さん"))
                    throw new InvalidDataException($"{keys[i]}: S4では「村長さん」を使えません");

                if (period == "PRE")
                {
                    mentionsVillageChief |= jp.Contains("村長さん");
                    foreach (string unsettling in PRE_UNSETTLING_TERMS)
                    {
                        if (jp.Contains(unsettling))
                            throw new InvalidDataException($"{keys[i]}: 通常期に露骨な不穏表現「{unsettling}」があります");
                    }
                }
            }

            if (period == "PRE" && !mentionsVillageChief)
                throw new InvalidDataException($"{scriptId}: 通常期の台本に「村長さん」がありません");

            // 承諾・保留など自然に再利用される1行は許容し、6本文がすべて同じ台本だけを拒否する。
            string scriptSignature = string.Join("\u001e", normalizedBodies);
            if (!uniqueScriptSignatures.Add(scriptSignature))
                throw new InvalidDataException($"6行の日本語本文が完全重複する台本があります: {scriptId}");
        }

        static void EnsureAllLanguages(string key, Localized text)
        {
            if (string.IsNullOrWhiteSpace(text.JP) || string.IsNullOrWhiteSpace(text.EN)
                || string.IsNullOrWhiteSpace(text.CN) || string.IsNullOrWhiteSpace(text.RU)
                || string.IsNullOrWhiteSpace(text.KO))
            {
                throw new InvalidDataException($"{key}: 5言語のいずれかが空です");
            }
        }

        /// <summary>原稿 §5 の 6 行固定形から、会話 CSV の 6 行を作る。</summary>
        static List<string[]> BuildScriptRows(
            string poolId, List<string> keys, Dictionary<string, string[]> csv,
            Localized yes, Localized later)
        {
            // 05 だけは LineId に [CAPTURE] を含める（UIcanvasCtrl が LineId の中を見る）
            string LineIdOf(int index) => index == 4 ? keys[index] + CAPTURE_MARK : keys[index];

            var rows = new List<string[]>();

            for (int i = 0; i < 6; i++)
            {
                Localized text = Pick(csv, keys[i]);
                var row = new string[32];
                for (int c = 0; c < row.Length; c++) row[c] = string.Empty;

                row[0] = LineIdOf(i);
                row[2] = text.JP;
                row[3] = text.EN;
                row[4] = text.CN;
                row[5] = text.RU;
                row[6] = text.KO;

                if (i < 3)
                {
                    row[1] = "Dialogue";
                    row[7] = LineIdOf(i + 1);
                }
                else if (i == 3)
                {
                    row[1] = "Choice";

                    row[8] = yes.JP; row[9] = yes.EN; row[10] = yes.CN;
                    row[11] = yes.RU; row[12] = yes.KO; row[13] = LineIdOf(4);

                    row[14] = later.JP; row[15] = later.EN; row[16] = later.CN;
                    row[17] = later.RU; row[18] = later.KO; row[19] = LineIdOf(5);
                }
                else
                {
                    row[1] = "End";
                }

                rows.Add(row);
            }

            if (!rows[3][13].Contains("[CAPTURE]"))
                throw new InvalidDataException($"{poolId}: 承諾の分岐先に [CAPTURE] が入っていません");
            if (rows[3][19].Contains("[CAPTURE]"))
                throw new InvalidDataException($"{poolId}: 保留の分岐先に [CAPTURE] が入っています");
            if (rows[0][7] != rows[1][0] || rows[1][7] != rows[2][0] || rows[2][7] != rows[3][0]
                || rows[3][13] != rows[4][0] || rows[3][19] != rows[5][0])
            {
                throw new InvalidDataException($"{poolId}: 01→02→03→04または選択肢の分岐先が不正です");
            }
            if (rows[4][1] != "End" || rows[5][1] != "End")
                throw new InvalidDataException($"{poolId}: 05/06はEndである必要があります");

            return rows;
        }

        /// <summary>
        /// 会話 CSV をヘッダーと当該種族の生成済み台本だけで全面再生成する。
        /// </summary>
        static void WriteDialogueCsv(string assetPath, List<string[]> generated)
        {
            string fullPath = Path.Combine(StoryScriptImportWindow.GetProjectRoot(), assetPath);
            if (!File.Exists(fullPath))
                throw new FileNotFoundException($"会話 CSV が見つかりません: {fullPath}");

            List<string> rawRows =
                StoryScriptImportWindow.SplitCsvIntoRows(File.ReadAllText(fullPath, Encoding.UTF8));
            if (rawRows.Count == 0)
                throw new InvalidDataException($"会話 CSV が空です: {assetPath}");

            var sb = new StringBuilder();
            sb.AppendLine(rawRows[0]);

            foreach (string[] row in generated)
                sb.AppendLine(StoryScriptImportWindow.JoinCsv(row));

            File.WriteAllText(fullPath, sb.ToString(), new UTF8Encoding(false));
        }

        // ================================================================== //
        // 5. 罪状 → CrimeTextData
        // ================================================================== //

        public static string ImportCrimes()
        {
            Dictionary<string, string[]> csv = ReadCsvOrThrow();

            var keys = csv.Keys
                .Where(k => k.StartsWith("NPC_CRIME_", StringComparison.Ordinal))
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            if (keys.Count == 0) throw new InvalidDataException("CSV に罪状の行がありません");

            // 添字はキーの番号そのもの（NPC_CRIME_08 → _entries[7]）。連番が飛んでいたら止める
            var indexed = new List<(int Index, string Key)>();
            foreach (string key in keys)
            {
                string tail = key.Substring("NPC_CRIME_".Length);
                if (!int.TryParse(tail, out int number))
                    throw new InvalidDataException($"罪状のキーの番号が読めません: {key}");

                indexed.Add((number - 1, key));
            }

            indexed.Sort((a, b) => a.Index.CompareTo(b.Index));

            if (indexed[0].Index != CRIME_EXISTING_COUNT)
                throw new InvalidDataException(
                    $"罪状は NPC_CRIME_{CRIME_EXISTING_COUNT + 1:00} から始める必要があります" +
                    $"（既存 {CRIME_EXISTING_COUNT} 件の前に挿すと、捕獲済み個体の罪状が全部ずれる）");

            for (int i = 1; i < indexed.Count; i++)
            {
                if (indexed[i].Index != indexed[i - 1].Index + 1)
                    throw new InvalidDataException($"罪状の番号が飛んでいます: {indexed[i - 1].Key} → {indexed[i].Key}");
            }

            var crime = AssetDatabase.LoadAssetAtPath<CrimeTextDataSO>(CRIME_ASSET_PATH);
            if (crime == null)
                throw new FileNotFoundException($"罪状アセットが見つかりません: {CRIME_ASSET_PATH}");

            var so = new SerializedObject(crime);
            SerializedProperty entries = so.FindProperty("_entries");
            if (entries == null || !entries.isArray)
                throw new InvalidDataException("CrimeTextDataSO の _entries が読めません");

            if (entries.arraySize < CRIME_EXISTING_COUNT)
                throw new InvalidDataException(
                    $"既存の罪状が {entries.arraySize} 件しかありません（{CRIME_EXISTING_COUNT} 件を前提にしています）");

            int total = CRIME_EXISTING_COUNT + indexed.Count;
            entries.arraySize = total;

            foreach ((int index, string key) in indexed)
            {
                Localized text = Pick(csv, key);
                SerializedProperty element = entries.GetArrayElementAtIndex(index);
                element.FindPropertyRelative("TextJP").stringValue = text.JP;
                element.FindPropertyRelative("TextEN").stringValue = text.EN;
                element.FindPropertyRelative("TextCN").stringValue = text.CN;
                element.FindPropertyRelative("TextRU").stringValue = text.RU;
                element.FindPropertyRelative("TextKO").stringValue = text.KO;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(crime);
            AssetDatabase.SaveAssets();

            int untranslated = indexed.Count(p => string.IsNullOrEmpty(Pick(csv, p.Key).EN));
            return $"罪状: 既存 {CRIME_EXISTING_COUNT} 件を残し、{indexed.Count} 件を追記（合計 {total} 件）\n" +
                   $"訳文が空の行: {untranslated}";
        }

        // ================================================================== //
        // CSV 読み出し
        // ================================================================== //

        static Dictionary<string, string[]> ReadCsvOrThrow()
        {
            string csvPath = Path.Combine(StoryScriptImportWindow.GetProjectRoot(), CSV_PATH);
            if (!File.Exists(csvPath))
                throw new FileNotFoundException($"CSV がありません。先に「原稿を取り込む」を実行してください: {csvPath}");

            List<string> rawRows = StoryScriptImportWindow.SplitCsvIntoRows(
                File.ReadAllText(csvPath, Encoding.UTF8));
            var uniqueKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 1; i < rawRows.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(rawRows[i])) continue;
                List<string> columns = StoryScriptImportWindow.SplitCsvLine(rawRows[i]);
                string key = columns.Count > 0 ? columns[0].Trim() : string.Empty;
                if (key.Length > 0 && !uniqueKeys.Add(key))
                    throw new InvalidDataException($"CSV のキーが重複しています: {key}");
            }

            Dictionary<string, string[]> csv = StoryScriptImportWindow.ReadExistingCsv(csvPath, out _);
            if (csv.Count == 0) throw new InvalidDataException("CSV に行がありません");

            return csv;
        }

        static Localized Pick(Dictionary<string, string[]> csv, string key)
        {
            if (!csv.TryGetValue(key, out string[] row))
                throw new InvalidDataException($"CSV に {key} がありません。先に「原稿を取り込む」を実行してください");

            return new Localized
            {
                JP = row[1],
                EN = row[3],
                CN = row[4],
                RU = row[5],
                KO = row[6],
            };
        }
    }
}
