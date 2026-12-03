using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace TextImport.Editor
{
    public class LocalizationEditorWindow : EditorWindow
    {
        // ------------------------------------------------------------------ //
        // Constants
        // ------------------------------------------------------------------ //
        private const string PrefKeyAuthKey = "DeepL_AuthKey";
        private const string PrefKeyCsvPath = "DeepL_CsvPath";
        private const string PrefKeySoFolder = "DeepL_SoFolder";
        private const string PrefKeyCsvOnly = "DeepL_CsvOnly";

        private const string DeepLEndpoint = "https://api-free.deepl.com/v2/translate";
        private const int DeepLRequestSafeBytes = 120 * 1024;
        private const int DeepLMaxTextsPerRequest = 50;

        private static readonly string[] TargetLanguages = { "EN", "CN", "RU", "KO" };

        private static readonly Dictionary<string, string> DeepLLangCode = new Dictionary<string, string>
        {
            { "EN", "EN-US" },
            { "CN", "ZH" },
            { "RU", "RU" },
            { "KO", "KO" },
        };

        private static readonly Regex PunctuationRegex = new Regex(
            @"[.,!?;:\-\u3001\u3002\uff0c\uff01\uff1f\uff1b\uff1a\u300c\u300d\u300e\u300f\u3010\u3011\u2019\u2018\u201c\u201d]+$",
            RegexOptions.Compiled);

        // ------------------------------------------------------------------ //
        // Fields
        // ------------------------------------------------------------------ //
        private string _authKey = string.Empty;
        private string _csvPath = string.Empty;
        private string _soFolder = "Assets/Resources/Localization";
        private bool _csvOnly;
        private bool _isBusy;
        private string _statusMessage = string.Empty;
        private Vector2 _scroll;

        // ------------------------------------------------------------------ //
        // EditorWindow lifecycle
        // ------------------------------------------------------------------ //
        [MenuItem("Tools/Localization/CSV Translator")]
        public static void ShowWindow()
        {
            GetWindow<LocalizationEditorWindow>("CSV Translator");
        }

        private void OnEnable()
        {
            _authKey = EditorPrefs.GetString(PrefKeyAuthKey, string.Empty);
            _csvPath = EditorPrefs.GetString(PrefKeyCsvPath, string.Empty);
            _soFolder = EditorPrefs.GetString(PrefKeySoFolder, _soFolder);
            _csvOnly = EditorPrefs.GetBool(PrefKeyCsvOnly, false);
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("DeepL CSV Translator", EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            // --- Auth Key ---
            EditorGUILayout.LabelField("DeepL Auth Key (Free)");
            EditorGUI.BeginChangeCheck();
            _authKey = EditorGUILayout.PasswordField(_authKey);
            if (EditorGUI.EndChangeCheck())
                EditorPrefs.SetString(PrefKeyAuthKey, _authKey);

            EditorGUILayout.Space(4);

            // --- CSV Path ---
            EditorGUILayout.LabelField("CSV File");
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(string.IsNullOrEmpty(_csvPath) ? "(not selected)" : _csvPath,
                    EditorStyles.miniLabel, GUILayout.ExpandWidth(true));

                if (GUILayout.Button("Browse…", GUILayout.Width(72)))
                {
                    var path = EditorUtility.OpenFilePanel("Select CSV", Application.dataPath, "csv");
                    if (!string.IsNullOrEmpty(path))
                    {
                        _csvPath = path;
                        EditorPrefs.SetString(PrefKeyCsvPath, _csvPath);
                    }
                }
            }

            EditorGUILayout.Space(4);

            // --- SO Output Folder ---
            EditorGUILayout.LabelField("ScriptableObject Output Folder (relative to project)");
            EditorGUI.BeginChangeCheck();
            _soFolder = EditorGUILayout.TextField(_soFolder);
            if (EditorGUI.EndChangeCheck())
                EditorPrefs.SetString(PrefKeySoFolder, _soFolder);

            EditorGUI.BeginChangeCheck();
            _csvOnly = EditorGUILayout.ToggleLeft(
                "CSV only (do not generate or update ScriptableObjects)", _csvOnly);
            if (EditorGUI.EndChangeCheck())
                EditorPrefs.SetBool(PrefKeyCsvOnly, _csvOnly);

            EditorGUILayout.Space(8);

            bool csvMissing = string.IsNullOrEmpty(_csvPath);

            // --- Run Translation Button ---
            using (new EditorGUI.DisabledScope(_isBusy || csvMissing || string.IsNullOrEmpty(_authKey)))
            {
                if (GUILayout.Button("Run Translation", GUILayout.Height(32)))
                    RunAsync();
            }

            EditorGUILayout.Space(4);

            // --- Generate Missing SOs Button ---
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("SO Generation Tools", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "CSVの各行のキーに対応するSOファイルがフォルダに存在しない場合のみ、\n" +
                "新しくSOを生成します。翻訳は行いません（CSVの値をそのまま書き込みます）。",
                MessageType.None);

            using (new EditorGUI.DisabledScope(_isBusy || csvMissing))
            {
                if (GUILayout.Button("Generate Missing SOs", GUILayout.Height(28)))
                    RunGenerateMissingSosAsync();
            }

            EditorGUILayout.Space(4);

            // --- Strip Punctuation Button ---
            EditorGUILayout.LabelField("Punctuation Tools", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "CSVの全翻訳テキスト末尾の句読点を除去し、CSVとSOを更新します。\n" +
                "Lock=TRUE の行はスキップされます。",
                MessageType.None);

            using (new EditorGUI.DisabledScope(_isBusy || csvMissing))
            {
                if (GUILayout.Button("Strip Punctuation & Apply", GUILayout.Height(28)))
                    RunStripPunctuationAsync();
            }

            // --- Status ---
            if (!string.IsNullOrEmpty(_statusMessage))
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.HelpBox(_statusMessage, MessageType.Info);
            }

            EditorGUILayout.EndScrollView();
        }

        // ------------------------------------------------------------------ //
        // Orchestration — Translation
        // ------------------------------------------------------------------ //
        private async void RunAsync()
        {
            _isBusy = true;
            _statusMessage = "Processing…";
            Repaint();

            try
            {
                await ProcessCsvAsync(_csvPath, _authKey, _soFolder, _csvOnly);
                _statusMessage = _csvOnly
                    ? "✔ Done! All translations saved to CSV."
                    : "✔ Done! All translations applied and assets saved.";
            }
            catch (Exception ex)
            {
                _statusMessage = $"✖ Error: {ex.Message}";
                Debug.LogException(ex);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                _isBusy = false;
                Repaint();
            }
        }

        // ------------------------------------------------------------------ //
        // Orchestration — Strip Punctuation
        // ------------------------------------------------------------------ //
        private async void RunStripPunctuationAsync()
        {
            _isBusy = true;
            _statusMessage = "Stripping punctuation…";
            Repaint();

            try
            {
                await StripPunctuationAsync(_csvPath, _soFolder);
                _statusMessage = "✔ Punctuation stripped and assets saved.";
            }
            catch (Exception ex)
            {
                _statusMessage = $"✖ Error: {ex.Message}";
                Debug.LogException(ex);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                _isBusy = false;
                Repaint();
            }
        }

        // ------------------------------------------------------------------ //
        // Orchestration — Generate Missing SOs
        // ------------------------------------------------------------------ //
        private async void RunGenerateMissingSosAsync()
        {
            _isBusy = true;
            _statusMessage = "Generating missing SOs…";
            Repaint();

            try
            {
                int created = await GenerateMissingSosAsync(_csvPath, _soFolder);
                _statusMessage = $"✔ Done! {created} new SO(s) created.";
            }
            catch (Exception ex)
            {
                _statusMessage = $"✖ Error: {ex.Message}";
                Debug.LogException(ex);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                _isBusy = false;
                Repaint();
            }
        }

        // ------------------------------------------------------------------ //
        // Core processing — Translation
        // ------------------------------------------------------------------ //
        private static async Task ProcessCsvAsync(
            string csvPath, string authKey, string soFolder, bool csvOnly)
        {
            // 1. Read CSV（他プロセスがファイルを開いていても読めるよう全体を読み込む）
            var fullText = ReadAllTextShared(csvPath);
            var rawLines = SplitCsvIntoRows(fullText);

            if (rawLines.Count < 2)
                throw new InvalidDataException("CSV is empty or has no data rows.");

            // 2. Parse header → column index map
            var headerMap = ParseHeader(rawLines[0]);
            ValidateHeaders(headerMap);

            // 3. Parse rows
            var rows = new List<CsvRow>();
            for (int i = 1; i < rawLines.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(rawLines[i])) continue;
                rows.Add(ParseRow(rawLines[i], headerMap));
            }

            // 日本語更新を先に確定保存する。再実行時に完了済みの言語を再び消さないためのチェックポイント。
            bool prepared = false;
            foreach (CsvRow row in rows)
            {
                if (row.Lock) continue;
                if (row.JP == row.LastJP) continue;

                row.EN = string.Empty;
                row.CN = string.Empty;
                row.RU = string.Empty;
                row.KO = string.Empty;
                row.LastJP = row.JP;
                prepared = true;
            }

            if (prepared)
                SaveCsv(csvPath, rawLines[0], rows, headerMap);

            using var http = new HttpClient();
            await TranslateInBatchesAsync(
                http, authKey, csvPath, rawLines[0], rows, headerMap);

            if (csvOnly) return;

            EditorUtility.DisplayProgressBar("CSV Translator", "Updating ScriptableObjects…", 0.97f);
            EnsureFolderExists(soFolder);
            foreach (CsvRow row in rows)
                SaveOrUpdateSO(row, soFolder);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        /// <summary>
        /// 同じ言語・文脈・文分割設定のセルをまとめ、成功したリクエストごとにCSVへ保存する。
        /// </summary>
        private static async Task TranslateInBatchesAsync(
            HttpClient http, string authKey, string csvPath, string headerLine,
            List<CsvRow> rows, Dictionary<string, int> headerMap)
        {
            var cells = new List<TranslationCell>();
            foreach (CsvRow row in rows)
            {
                if (row.Lock || string.IsNullOrWhiteSpace(row.JP)) continue;

                bool isSingleWord = IsSingleWord(row.JP);
                foreach (string language in TargetLanguages)
                {
                    if (!string.IsNullOrEmpty(GetLang(row, language))) continue;
                    cells.Add(new TranslationCell
                    {
                        Row = row,
                        TargetLanguage = language,
                        Context = row.Context ?? string.Empty,
                        IsSingleWord = isSingleWord,
                    });
                }
            }

            int completed = 0;
            foreach (var group in cells.GroupBy(cell => new
                     {
                         cell.TargetLanguage,
                         cell.Context,
                         cell.IsSingleWord,
                     }))
            {
                var batch = new List<TranslationCell>();
                foreach (TranslationCell cell in group)
                {
                    batch.Add(cell);
                    bool tooMany = batch.Count > DeepLMaxTextsPerRequest;
                    bool tooLarge = EstimateRequestBytes(batch) >= DeepLRequestSafeBytes;
                    if (!tooMany && !tooLarge) continue;

                    batch.RemoveAt(batch.Count - 1);
                    if (batch.Count == 0)
                        throw new InvalidDataException($"{cell.Row.Key}: DeepLリクエストの上限内へ収まりません");

                    completed += await TranslateBatchAndCheckpointAsync(
                        http, authKey, csvPath, headerLine, rows, headerMap, batch, completed, cells.Count);
                    batch.Clear();
                    batch.Add(cell);

                    if (EstimateRequestBytes(batch) >= DeepLRequestSafeBytes)
                        throw new InvalidDataException($"{cell.Row.Key}: DeepLリクエストの上限内へ収まりません");
                }

                if (batch.Count > 0)
                {
                    completed += await TranslateBatchAndCheckpointAsync(
                        http, authKey, csvPath, headerLine, rows, headerMap, batch, completed, cells.Count);
                }
            }
        }

        static async Task<int> TranslateBatchAndCheckpointAsync(
            HttpClient http, string authKey, string csvPath, string headerLine,
            List<CsvRow> rows, Dictionary<string, int> headerMap,
            List<TranslationCell> batch, int completed, int total)
        {
            EditorUtility.DisplayProgressBar(
                "CSV Translator",
                $"Translating {completed + 1}-{completed + batch.Count}/{total} → {batch[0].TargetLanguage}",
                total > 0 ? (float)completed / total : 1f);

            List<string> translated = await TranslateBatchAsync(http, authKey, batch);
            if (translated.Count != batch.Count)
                throw new InvalidDataException(
                    $"DeepL応答数が送信数と一致しません（送信{batch.Count}件、応答{translated.Count}件）");
            if (translated.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException("DeepL応答に空の翻訳が含まれているため、このバッチは保存しません");

            // 件数を検証し切るまでは行へ適用しない。順番はDeepLの応答順と送信順を対応させる。
            for (int i = 0; i < batch.Count; i++)
            {
                string value = batch[i].IsSingleWord
                    ? StripTrailingPunctuation(translated[i])
                    : translated[i];
                SetLang(batch[i].Row, batch[i].TargetLanguage, value);
            }

            // ここまで成功したセルを直ちに保存し、中断時も次回は残りの空欄から再開する。
            SaveCsv(csvPath, headerLine, rows, headerMap);
            return batch.Count;
        }

        static int EstimateRequestBytes(List<TranslationCell> batch)
        {
            List<KeyValuePair<string, string>> fields = BuildTranslateFields(batch);
            int bytes = 0;
            for (int i = 0; i < fields.Count; i++)
            {
                if (i > 0) bytes++;
                bytes += GetFormEncodedByteCount(fields[i].Key);
                bytes++;
                bytes += GetFormEncodedByteCount(fields[i].Value);
            }
            return bytes;
        }

        static int GetFormEncodedByteCount(string value)
        {
            string encoded = Uri.EscapeDataString(value ?? string.Empty).Replace("%20", "+");
            return Encoding.UTF8.GetByteCount(encoded);
        }

        // ------------------------------------------------------------------ //
        // Core processing — Strip Punctuation
        // ------------------------------------------------------------------ //
        private static async Task StripPunctuationAsync(string csvPath, string soFolder)
        {
            await Task.Yield();

            // 他プロセスがファイルを開いていても読めるよう全体を読み込む
            var fullText = ReadAllTextShared(csvPath);
            var rawLines = SplitCsvIntoRows(fullText);

            if (rawLines.Count < 2)
                throw new InvalidDataException("CSV is empty or has no data rows.");

            var headerMap = ParseHeader(rawLines[0]);
            ValidateHeaders(headerMap);

            var rows = new List<CsvRow>();
            for (int i = 1; i < rawLines.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(rawLines[i])) continue;
                rows.Add(ParseRow(rawLines[i], headerMap));
            }

            int total = rows.Count;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                EditorUtility.DisplayProgressBar("Strip Punctuation",
                    $"Processing {i + 1}/{total}: {row.Key}", (float)i / total);

                if (row.Lock) continue;

                row.EN = StripTrailingPunctuation(row.EN);
                row.CN = StripTrailingPunctuation(row.CN);
                row.RU = StripTrailingPunctuation(row.RU);
                row.KO = StripTrailingPunctuation(row.KO);
            }

            EditorUtility.DisplayProgressBar("Strip Punctuation", "Saving CSV…", 0.90f);
            SaveCsv(csvPath, rawLines[0], rows, headerMap);

            EditorUtility.DisplayProgressBar("Strip Punctuation", "Updating ScriptableObjects…", 0.95f);
            EnsureFolderExists(soFolder);
            foreach (var row in rows)
                SaveOrUpdateSO(row, soFolder);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        // ------------------------------------------------------------------ //
        // Core processing — Generate Missing SOs
        // ------------------------------------------------------------------ //
        private static async Task<int> GenerateMissingSosAsync(string csvPath, string soFolder)
        {
            await Task.Yield();

            var fullText = ReadAllTextShared(csvPath);
            var rawLines = SplitCsvIntoRows(fullText);

            if (rawLines.Count < 2)
                throw new InvalidDataException("CSV is empty or has no data rows.");

            var headerMap = ParseHeader(rawLines[0]);
            ValidateHeaders(headerMap);

            var rows = new List<CsvRow>();
            for (int i = 1; i < rawLines.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(rawLines[i])) continue;
                rows.Add(ParseRow(rawLines[i], headerMap));
            }

            EnsureFolderExists(soFolder);

            int created = 0;
            int total = rows.Count;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (string.IsNullOrWhiteSpace(row.Key)) continue;
                if (IsDialogueKey(row.Key)) continue;

                EditorUtility.DisplayProgressBar("Generate Missing SOs",
                    $"Checking {i + 1}/{total}: {row.Key}", (float)i / total);

                var assetPath = $"{soFolder}/{row.Key}.asset";
                if (AssetDatabase.LoadAssetAtPath<TextDataSO>(assetPath) != null)
                    continue;   // 既に存在する場合はスキップ

                var so = ScriptableObject.CreateInstance<TextDataSO>();
                so.key = row.Key;
                so.translations = new System.Collections.Generic.List<TranslationData>
                {
                    new TranslationData { language = LocalizationLanguage.JP, text = row.JP },
                    new TranslationData { language = LocalizationLanguage.EN, text = row.EN },
                    new TranslationData { language = LocalizationLanguage.CN, text = row.CN },
                    new TranslationData { language = LocalizationLanguage.RU, text = row.RU },
                    new TranslationData { language = LocalizationLanguage.KO, text = row.KO },
                };
                AssetDatabase.CreateAsset(so, assetPath);
                EditorUtility.SetDirty(so);
                created++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return created;
        }

        // ------------------------------------------------------------------ //
        // CSV I/O helpers — FileShare.ReadWrite で他プロセスのロックを回避
        // ------------------------------------------------------------------ //
        /// <summary>
        /// Excel等が開いていても読み込めるよう、ファイル全体のテキストを取得する。
        /// FileShare.ReadWrite を指定することで共有違反を回避する。
        /// </summary>
        private static string ReadAllTextShared(string path)
        {
            using var fs = new FileStream(path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            return sr.ReadToEnd();
        }

        /// <summary>
        /// 全テキストから、ダブルクォーテーション内の改行を考慮して行リストを抽出する。
        /// </summary>
        private static List<string> SplitCsvIntoRows(string fullText)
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
                }
                else if ((c == '\n' || c == '\r') && !inQuotes)
                {
                    // クォーテーション外の改行は「行の終わり」
                    if (c == '\r' && i + 1 < fullText.Length && fullText[i + 1] == '\n')
                    {
                        i++; // \r\n の場合は \n をスキップ
                    }
                    rows.Add(sb.ToString());
                    sb.Clear();
                }
                else
                {
                    sb.Append(c);
                }
            }

            if (sb.Length > 0)
            {
                rows.Add(sb.ToString());
            }

            return rows;
        }

        /// <summary>
        /// Excel等が開いていても書き込めるCSV保存。
        /// FileShare.ReadWrite を指定して上書き保存する。
        /// </summary>
        private static void SaveCsv(string csvPath, string headerLine, List<CsvRow> rows, Dictionary<string, int> headerMap)
        {
            var sb = new StringBuilder();
            sb.AppendLine(headerLine);
            foreach (var row in rows)
                sb.AppendLine(BuildCsvLine(row, headerMap));

            var bytes = Encoding.UTF8.GetBytes(sb.ToString());

            using var fs = new FileStream(csvPath,
                FileMode.Truncate,      // 既存内容を消してから書く
                FileAccess.Write,
                FileShare.ReadWrite);   // ← ここがポイント
            fs.Write(bytes, 0, bytes.Length);
        }

        // ------------------------------------------------------------------ //
        // CSV parsing helpers
        // ------------------------------------------------------------------ //
        private static Dictionary<string, int> ParseHeader(string headerLine)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var cols = SplitCsvLine(headerLine);
            for (int i = 0; i < cols.Count; i++)
                map[cols[i].Trim()] = i;
            return map;
        }

        private static void ValidateHeaders(Dictionary<string, int> map)
        {
            var required = new[] { "Key", "JP", "Last_JP", "EN", "CN", "RU", "KO", "Context", "Lock" };
            foreach (var h in required)
            {
                if (!map.ContainsKey(h))
                    throw new InvalidDataException($"Required CSV column '{h}' not found in header.");
            }
        }

        private static CsvRow ParseRow(string line, Dictionary<string, int> headerMap)
        {
            var cols = SplitCsvLine(line);

            string Get(string key)
            {
                if (!headerMap.TryGetValue(key, out int idx)) return string.Empty;
                return idx < cols.Count ? cols[idx] : string.Empty;
            }

            return new CsvRow
            {
                Key = Get("Key"),
                JP = Get("JP"),
                LastJP = Get("Last_JP"),
                EN = Get("EN"),
                CN = Get("CN"),
                RU = Get("RU"),
                KO = Get("KO"),
                Context = Get("Context"),
                Lock = Get("Lock").Equals("TRUE", StringComparison.OrdinalIgnoreCase),
            };
        }

        // RFC 4180-compliant CSV line splitter
        private static List<string> SplitCsvLine(string line)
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
                else
                {
                    if (c == '"')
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
            }

            result.Add(sb.ToString());
            return result;
        }

        private static string BuildCsvLine(CsvRow row, Dictionary<string, int> headerMap)
        {
            int colCount = headerMap.Count;
            var cols = new string[colCount];

            void Set(string key, string value)
            {
                if (headerMap.TryGetValue(key, out int idx))
                    cols[idx] = QuoteCsvField(value);
            }

            Set("Key", row.Key);
            Set("JP", row.JP);
            Set("Last_JP", row.LastJP);
            Set("EN", row.EN);
            Set("CN", row.CN);
            Set("RU", row.RU);
            Set("KO", row.KO);
            Set("Context", row.Context);
            Set("Lock", row.Lock ? "TRUE" : "FALSE");

            return string.Join(",", cols.Select(c => c ?? string.Empty));
        }

        private static string QuoteCsvField(string value)
        {
            if (value == null) return string.Empty;
            if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
                return $"\"{value.Replace("\"", "\"\"")}\"";
            return value;
        }

        // ------------------------------------------------------------------ //
        // Language get/set helpers
        // ------------------------------------------------------------------ //
        private static string GetLang(CsvRow row, string lang)
        {
            return lang switch
            {
                "EN" => row.EN,
                "CN" => row.CN,
                "RU" => row.RU,
                "KO" => row.KO,
                _ => string.Empty,
            };
        }

        private static void SetLang(CsvRow row, string lang, string value)
        {
            switch (lang)
            {
                case "EN": row.EN = value; break;
                case "CN": row.CN = value; break;
                case "RU": row.RU = value; break;
                case "KO": row.KO = value; break;
            }
        }

        // ------------------------------------------------------------------ //
        // Punctuation helpers
        // ------------------------------------------------------------------ //

        /// <summary>スペースを含まない場合に「単語のみ」と判定する。</summary>
        private static bool IsSingleWord(string jp)
        {
            if (string.IsNullOrWhiteSpace(jp)) return false;
            return !jp.Trim().Contains(' ') && !jp.Trim().Contains('　');
        }

        /// <summary>文字列末尾の句読点を除去して返す。</summary>
        private static string StripTrailingPunctuation(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return PunctuationRegex.Replace(text.Trim(), string.Empty).Trim();
        }

        // ------------------------------------------------------------------ //
        // DeepL API
        // ------------------------------------------------------------------ //
        private static async Task<List<string>> TranslateBatchAsync(
            HttpClient http, string authKey, List<TranslationCell> batch)
        {
            if (batch == null || batch.Count == 0) return new List<string>();

            List<KeyValuePair<string, string>> fields = BuildTranslateFields(batch);

            using var request = new HttpRequestMessage(HttpMethod.Post, DeepLEndpoint);
            request.Headers.Add("Authorization", $"DeepL-Auth-Key {authKey}");
            request.Content = new FormUrlEncodedContent(fields);

            using var response = await http.SendAsync(request);
            string json = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"DeepL API error {(int)response.StatusCode}: {response.ReasonPhrase}\n応答本文: {json}");
            }

            return ParseDeepLResponse(json);
        }

        static List<KeyValuePair<string, string>> BuildTranslateFields(List<TranslationCell> batch)
        {
            TranslationCell first = batch[0];
            if (!DeepLLangCode.TryGetValue(first.TargetLanguage, out string deepLCode))
                deepLCode = first.TargetLanguage;

            var fields = new List<KeyValuePair<string, string>>(batch.Count + 4);
            foreach (TranslationCell cell in batch)
                fields.Add(new KeyValuePair<string, string>("text", cell.Row.JP));

            fields.Add(new KeyValuePair<string, string>("source_lang", "JA"));
            fields.Add(new KeyValuePair<string, string>("target_lang", deepLCode));

            if (first.IsSingleWord)
                fields.Add(new KeyValuePair<string, string>("split_sentences", "0"));

            string context = first.IsSingleWord
                ? (string.IsNullOrWhiteSpace(first.Context)
                    ? "Single word. No punctuation."
                    : $"{first.Context} Single word. No punctuation.")
                : first.Context;
            if (!string.IsNullOrWhiteSpace(context))
                fields.Add(new KeyValuePair<string, string>("context", context));

            return fields;
        }

        private static List<string> ParseDeepLResponse(string json)
        {
            DeepLResponse parsed = JsonUtility.FromJson<DeepLResponse>(json);
            if (parsed?.translations == null)
                throw new FormatException("DeepL応答のtranslations配列を読み取れませんでした");

            var result = new List<string>(parsed.translations.Length);
            foreach (DeepLTranslation translation in parsed.translations)
            {
                if (translation == null)
                    throw new FormatException("DeepL応答に空の翻訳要素が含まれています");
                result.Add(translation.text ?? string.Empty);
            }
            return result;
        }

        // ------------------------------------------------------------------ //
        // ScriptableObject helpers
        // ------------------------------------------------------------------ //
        private static void EnsureFolderExists(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath)) return;

            var parts = folderPath.Split('/');
            var current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static void SaveOrUpdateSO(CsvRow row, string soFolder)
        {
            if (string.IsNullOrWhiteSpace(row.Key)) return;
            if (IsDialogueKey(row.Key)) return;

            var assetPath = $"{soFolder}/{row.Key}.asset";
            var so = AssetDatabase.LoadAssetAtPath<TextDataSO>(assetPath);

            if (so == null)
            {
                so = CreateInstance<TextDataSO>();
                so.key = row.Key;
                AssetDatabase.CreateAsset(so, assetPath);
            }

            so.key = row.Key;
            so.translations = new System.Collections.Generic.List<TranslationData>
            {
                new TranslationData { language = LocalizationLanguage.JP, text = row.JP },
                new TranslationData { language = LocalizationLanguage.EN, text = row.EN },
                new TranslationData { language = LocalizationLanguage.CN, text = row.CN },
                new TranslationData { language = LocalizationLanguage.RU, text = row.RU },
                new TranslationData { language = LocalizationLanguage.KO, text = row.KO },
            };

            EditorUtility.SetDirty(so);
        }

        static bool IsDialogueKey(string key) =>
            !string.IsNullOrEmpty(key) && key.StartsWith("NPC_TALK_", StringComparison.Ordinal);

        // ------------------------------------------------------------------ //
        // Data model
        // ------------------------------------------------------------------ //
        private sealed class CsvRow
        {
            public string Key { get; set; } = string.Empty;
            public string JP { get; set; } = string.Empty;
            public string LastJP { get; set; } = string.Empty;
            public string EN { get; set; } = string.Empty;
            public string CN { get; set; } = string.Empty;
            public string RU { get; set; } = string.Empty;
            public string KO { get; set; } = string.Empty;
            public string Context { get; set; } = string.Empty;
            public bool Lock { get; set; }
        }

        private sealed class TranslationCell
        {
            public CsvRow Row;
            public string TargetLanguage;
            public string Context;
            public bool IsSingleWord;
        }

        [Serializable]
        private sealed class DeepLResponse
        {
            public DeepLTranslation[] translations;
        }

        [Serializable]
        private sealed class DeepLTranslation
        {
            public string text;
        }
    }
}
