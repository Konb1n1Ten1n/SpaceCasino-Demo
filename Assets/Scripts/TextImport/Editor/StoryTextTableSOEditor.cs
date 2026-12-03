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
    /// <see cref="StoryTextTableSO"/> のインスペクタ。索引の再構築と検証。
    ///
    /// ⚠️ 検証は Console に<b>まとめて1回</b>出す。81本ぶんの Debug.LogError を並べない。
    /// </summary>
    // ⚠️ 基底クラスは必ず UnityEditor.Editor と書くこと。この asmdef は SpaceCasino.Editor を
    //    参照しており、その中に namespace SpaceCasino.Editor があるため、素の Editor は
    //    「型ではなく名前空間」と解釈されてコンパイルが通らない（CS0118）。
    [CustomEditor(typeof(StoryTextTableSO))]
    public sealed class StoryTextTableSOEditor : UnityEditor.Editor
    {
        /// <summary>束通し試行の回数（1束あたり）。制約どうしが噛み合わなくなったことを実機の前に捕まえる。</summary>
        const int BUNDLE_TRIAL_COUNT = 10000;

        public override void OnInspectorGUI()
        {
            var table = (StoryTextTableSO)target;

            EditorGUILayout.HelpBox(
                "原稿の権威は Docs/Story_NewsScript_Draft.md です。\n" +
                "話者・束・トラック・順序制約は Tools/Localization/Story Script Importer が書きます。\n" +
                "訳文の紐づけは下の「フォルダから索引を再構築」で行います。",
                MessageType.Info);

            EditorGUILayout.Space();

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("フォルダから索引を再構築", GUILayout.Height(28)))
                    RebuildFromFolder(table);

                if (GUILayout.Button("検証", GUILayout.Height(28)))
                    Validate(table);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"エントリ数: {table.Entries.Count}", EditorStyles.boldLabel);
            EditorGUILayout.Space();

            base.OnInspectorGUI();
        }

        // ================================================================== //
        // 索引の再構築
        // ================================================================== //

        /// <summary>
        /// OutputData/Story/ を走査して索引を組み直す。
        ///
        /// ⚠️ 突き合わせるのは<b>アセット名ではなく中身の <see cref="TextDataSO.key"/></b>。
        ///    メタ欄（話者・束・トラック・順序制約）は既存エントリから引き継ぐ。
        /// </summary>
        static void RebuildFromFolder(StoryTextTableSO table)
        {
            string folder = StoryScriptImportWindow.TEXT_SO_FOLDER;
            if (!AssetDatabase.IsValidFolder(folder))
            {
                EditorUtility.DisplayDialog("索引の再構築",
                    $"フォルダがありません: {folder}\n" +
                    "先に Story Script Importer と「Generate Missing SOs」を回してください。", "OK");
                return;
            }

            // 既存のメタを引き継ぐための控え
            var previous = new Dictionary<string, StoryTextEntry>(StringComparer.Ordinal);
            foreach (StoryTextEntry entry in table.Entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Key)) continue;
                previous[entry.Key] = entry;
            }

            string[] guids = AssetDatabase.FindAssets("t:TextDataSO", new[] { folder });
            var rebuilt = new List<StoryTextEntry>(guids.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var duplicates = new List<string>();
            var keyless = new List<string>();

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var so = AssetDatabase.LoadAssetAtPath<TextDataSO>(path);
                if (so == null) continue;

                if (string.IsNullOrEmpty(so.key))
                {
                    keyless.Add(path);
                    continue;
                }

                if (!seen.Add(so.key))
                {
                    duplicates.Add($"{so.key} ({path})");
                    continue;
                }

                StoryTextEntry entry = previous.TryGetValue(so.key, out StoryTextEntry old)
                    ? old
                    : new StoryTextEntry { Key = so.key };

                entry.Text = so;

                // メタが無い（＝取り込みツールを通っていない）行は、キーから決まる分だけ補う
                if (!entry.IsSpeaker)
                {
                    try
                    {
                        entry.Bundle = StoryScriptImportWindow.ResolveBundle(so.key);
                        entry.Track = StoryScriptImportWindow.ResolveTrack(so.key);
                    }
                    catch (InvalidDataException)
                    {
                        // 束・トラックを判別できないキー。検証で拾う
                    }
                }

                rebuilt.Add(entry);
            }

            rebuilt.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));

            table.Entries.Clear();
            table.Entries.AddRange(rebuilt);
            table.RebuildIndex();

            EditorUtility.SetDirty(table);
            AssetDatabase.SaveAssets();

            var report = new StringBuilder();
            report.AppendLine($"[StoryTextTable] 索引を再構築しました: {rebuilt.Count} 件");

            var dropped = previous.Keys.Where(k => !seen.Contains(k)).ToList();
            if (dropped.Count > 0)
                report.AppendLine($"  索引から外れたキー ({dropped.Count}): {Join(dropped)}");
            if (duplicates.Count > 0)
                report.AppendLine($"  key が重複しているアセット ({duplicates.Count}): {Join(duplicates)}");
            if (keyless.Count > 0)
                report.AppendLine($"  key が空のアセット ({keyless.Count}): {Join(keyless)}");

            Debug.Log(report.ToString());
        }

        // ================================================================== //
        // 検証
        // ================================================================== //

        static void Validate(StoryTextTableSO table)
        {
            // ⚠️ 先に索引を組み直すこと。GetBundle は束ごとのリストをキャッシュしており、
            //    Inspector のリスト UI で直接エントリを触っても更新されない。
            //    組み直さずに検証すると、束通し試行を含む主要チェックが「一つ前の状態」に対して走り、
            //    直したはずの矛盾を「問題なし」と報告する。
            table.RebuildIndex();

            var errors = new List<string>();
            var warnings = new List<string>();

            var byKey = new Dictionary<string, StoryTextEntry>(StringComparer.Ordinal);
            foreach (StoryTextEntry entry in table.Entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Key)) continue;
                if (!byKey.TryAdd(entry.Key, entry)) errors.Add($"[重複] キーが2件以上あります: {entry.Key}");
            }

            // 1. 固定表と索引の突き合わせ
            ValidateAgainstFixedTables(byKey, errors);

            // 2. 訳が空のセル（STEP 6 まで残ってよいので警告）
            ValidateTranslations(table, warnings);

            // 3 / 6 / 7. 参照先・循環・訳文の器
            ValidateReferences(table, byKey, errors);

            // 4 / 5. 末尾固定と固定順グループ
            ValidateOrderMeta(table, errors);

            // 8. 束通し（最重要）
            ValidateBundleRuns(table, errors);

            var report = new StringBuilder();
            report.AppendLine($"[StoryTextTable] 検証: エントリ {table.Entries.Count} 件");
            report.AppendLine($"  エラー {errors.Count} 件 / 警告 {warnings.Count} 件");

            if (errors.Count > 0)
            {
                report.AppendLine();
                report.AppendLine("── エラー ──");
                foreach (string line in errors) report.AppendLine($"  {line}");
            }

            if (warnings.Count > 0)
            {
                report.AppendLine();
                report.AppendLine("── 警告 ──");
                foreach (string line in warnings) report.AppendLine($"  {line}");
            }

            if (errors.Count > 0) Debug.LogError(report.ToString());
            else if (warnings.Count > 0) Debug.LogWarning(report.ToString());
            else Debug.Log(report.ToString() + "\n  問題は見つかりませんでした。");
        }

        static void ValidateAgainstFixedTables(
            Dictionary<string, StoryTextEntry> byKey, List<string> errors)
        {
            foreach ((string key, string _) in StoryScriptImportWindow.SpeakerKeys)
            {
                if (!byKey.ContainsKey(key))
                    errors.Add($"[話者] 固定表にあるが索引に無い: {key}");
            }

            Dictionary<string, StoryScriptImportWindow.OrderMeta> orderTable =
                StoryScriptImportWindow.BuildOrderMetaTable();

            foreach (string key in orderTable.Keys)
            {
                if (!byKey.ContainsKey(key))
                    errors.Add($"[順序] 固定表にあるが索引に無い: {key}");
            }

            foreach (KeyValuePair<string, StoryTextEntry> pair in byKey)
            {
                StoryTextEntry entry = pair.Value;
                if (entry.IsSpeaker) continue;
                if (!entry.HasAnyOrderMeta) continue;

                if (!orderTable.ContainsKey(pair.Key))
                    errors.Add($"[順序] 索引に順序制約があるが固定表に無い: {pair.Key}（取り込みツールを回し直してください）");
            }

            foreach (KeyValuePair<string, StoryTextEntry> pair in byKey)
            {
                StoryTextEntry entry = pair.Value;
                if (entry.IsSpeaker) continue;
                if (string.IsNullOrEmpty(entry.SpeakerKey)) continue;

                if (!byKey.ContainsKey(entry.SpeakerKey))
                    errors.Add($"[話者] {pair.Key} の話者キーが索引に無い: {entry.SpeakerKey}");
            }
        }

        static void ValidateTranslations(StoryTextTableSO table, List<string> warnings)
        {
            foreach (LocalizationLanguage lang in Enum.GetValues(typeof(LocalizationLanguage)))
            {
                var missing = new List<string>();

                foreach (StoryTextEntry entry in table.Entries)
                {
                    if (entry == null || string.IsNullOrEmpty(entry.Key) || entry.Text == null) continue;
                    if (string.IsNullOrEmpty(entry.Text.GetText(lang))) missing.Add(entry.Key);
                }

                if (missing.Count > 0)
                    warnings.Add($"[訳] {lang} の空欄 {missing.Count} 件: {Join(missing)}");
            }
        }

        static void ValidateReferences(
            StoryTextTableSO table, Dictionary<string, StoryTextEntry> byKey, List<string> errors)
        {
            var nullText = new List<string>();

            foreach (StoryTextEntry entry in table.Entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Key)) continue;

                if (entry.Text == null) nullText.Add(entry.Key);

                CheckReference(entry.Key, nameof(entry.RequiresShownKey), entry.RequiresShownKey, byKey, errors);
                CheckReference(entry.Key, nameof(entry.PairAfterKey), entry.PairAfterKey, byKey, errors);
                CheckReference(entry.Key, nameof(entry.NotImmediatelyAfterKey), entry.NotImmediatelyAfterKey, byKey, errors);
            }

            if (nullText.Count > 0)
                errors.Add($"[訳文] TextDataSO が未設定 {nullText.Count} 件: {Join(nullText)}");

            // 6. RequiresShownKey の循環参照
            foreach (StoryTextEntry entry in table.Entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.RequiresShownKey)) continue;

                var visited = new HashSet<string>(StringComparer.Ordinal) { entry.Key };
                string cursor = entry.RequiresShownKey;

                while (!string.IsNullOrEmpty(cursor))
                {
                    if (!visited.Add(cursor))
                    {
                        errors.Add($"[循環] RequiresShownKey が循環しています: {entry.Key} → … → {cursor}");
                        break;
                    }

                    cursor = byKey.TryGetValue(cursor, out StoryTextEntry next) ? next.RequiresShownKey : null;
                }
            }
        }

        static void CheckReference(
            string ownerKey, string field, string value,
            Dictionary<string, StoryTextEntry> byKey, List<string> errors)
        {
            if (string.IsNullOrEmpty(value)) return;
            if (byKey.ContainsKey(value)) return;

            errors.Add($"[参照] {ownerKey} の {field} の参照先が索引にありません: {value}");
        }

        static void ValidateOrderMeta(StoryTextTableSO table, List<string> errors)
        {
            // 4. 同じ束に PinToBundleEnd が2本以上
            foreach (StoryBundle bundle in Enum.GetValues(typeof(StoryBundle)))
            {
                List<StoryTextEntry> pinned = table.GetBundle(bundle)
                    .Where(e => e != null && e.PinToBundleEnd && e.Track != StoryTrack.Npc)
                    .ToList();

                if (pinned.Count > 1)
                {
                    errors.Add($"[末尾固定] {bundle} に PinToBundleEnd が {pinned.Count} 本あります: " +
                               Join(pinned.Select(e => e.Key).ToList()));
                }
            }

            // 5. OrderGroupId 内の OrderIndexInGroup に欠番・重複
            var groups = new Dictionary<string, List<StoryTextEntry>>(StringComparer.Ordinal);
            foreach (StoryTextEntry entry in table.Entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.OrderGroupId)) continue;

                if (!groups.TryGetValue(entry.OrderGroupId, out List<StoryTextEntry> list))
                {
                    list = new List<StoryTextEntry>();
                    groups.Add(entry.OrderGroupId, list);
                }

                list.Add(entry);
            }

            foreach (KeyValuePair<string, List<StoryTextEntry>> pair in groups)
            {
                var indices = pair.Value.Select(e => e.OrderIndexInGroup).OrderBy(v => v).ToList();

                for (int i = 0; i < indices.Count; i++)
                {
                    if (indices[i] == i) continue;

                    errors.Add($"[固定順] グループ {pair.Key} の OrderIndexInGroup に欠番か重複があります: " +
                               $"[{string.Join(", ", indices)}]");
                    break;
                }

                // 束をまたぐ固定順グループは選定できない（GetBundle が束ごとに候補を作るため）
                int bundleCount = pair.Value.Select(e => e.Bundle).Distinct().Count();
                if (bundleCount > 1)
                    errors.Add($"[固定順] グループ {pair.Key} が複数の束にまたがっています");
            }
        }

        /// <summary>
        /// 束を最後まで消化する試行を各束1万回まわす。
        /// ⚠️ 緩和が一度でも発動したら失敗として報告する。制約どうしが噛み合わなくなったことを、
        ///    実機で遭遇する前に捕まえる唯一の手段である。
        /// </summary>
        static void ValidateBundleRuns(StoryTextTableSO table, List<string> errors)
        {
            try
            {
                foreach (StoryBundle bundle in Enum.GetValues(typeof(StoryBundle)))
                {
                    int drawable = table.GetBundle(bundle).Count(e => e != null && e.IsDrawable);
                    if (drawable == 0) continue;

                    var rng = new System.Random(12345);
                    var selector = new StorySelector();

                    // ⚠️ 先行する束は「出し切った」状態から始めること。§3-6 の進行条件により、
                    //    その束に入った時点で前の束は必ず消化済みである。
                    //    これをしないと、束をまたぐ RequiresShownKey
                    //    （S3_NEWS_10 → S1_NEWS_07 / S4_LIFE_05 → S2_LIFE_08）が
                    //    永久に未達になり、出し切れない偽の失敗が出る。
                    var priorKeys = new List<string>();
                    foreach (StoryBundle earlier in Enum.GetValues(typeof(StoryBundle)))
                    {
                        if ((int)earlier >= (int)bundle) continue;

                        priorKeys.AddRange(table.GetBundle(earlier)
                            .Where(e => e != null && e.IsDrawable)
                            .Select(e => e.Key));
                    }

                    int relaxedTrials = 0;
                    int incompleteTrials = 0;
                    string firstRelaxationSample = null;
                    string firstIncompleteSample = null;

                    for (int trial = 0; trial < BUNDLE_TRIAL_COUNT; trial++)
                    {
                        if ((trial & 0x3FF) == 0)
                        {
                            EditorUtility.DisplayProgressBar(
                                "StoryTextTable 検証",
                                $"{bundle} の束通し {trial}/{BUNDLE_TRIAL_COUNT}",
                                (float)trial / BUNDLE_TRIAL_COUNT);
                        }

                        var progress = new StoryProgress(table, null, detached: true);
                        for (int i = 0; i < priorKeys.Count; i++) progress.MarkShown(priorKeys[i]);

                        var order = new List<string>(drawable);
                        bool relaxed = false;

                        while (true)
                        {
                            string key = selector.SelectNext(
                                table, progress, bundle, progress.LastShownKey, rng,
                                out StoryRelaxation relaxation);

                            if (relaxation != StoryRelaxation.None) relaxed = true;
                            if (string.IsNullOrEmpty(key)) break;

                            progress.MarkShown(key);
                            order.Add(key);
                        }

                        if (relaxed)
                        {
                            relaxedTrials++;
                            firstRelaxationSample ??= string.Join(" → ", order);
                        }

                        if (order.Count != drawable)
                        {
                            incompleteTrials++;
                            firstIncompleteSample ??= string.Join(" → ", order);
                        }
                    }

                    if (relaxedTrials > 0)
                    {
                        errors.Add($"[束通し] {bundle} で緩和が {relaxedTrials}/{BUNDLE_TRIAL_COUNT} 回発動しました。" +
                                   $"順序制約に矛盾があります\n      例: {firstRelaxationSample}");
                    }

                    if (incompleteTrials > 0)
                    {
                        errors.Add($"[束通し] {bundle} が出し切れない試行が {incompleteTrials}/{BUNDLE_TRIAL_COUNT} 回。" +
                                   $"抽選対象 {drawable} 本\n      例: {firstIncompleteSample}");
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        static string Join(List<string> values)
        {
            IEnumerable<string> head = values.Take(10);
            string suffix = values.Count > 10 ? " …" : string.Empty;
            return $"{string.Join(", ", head)}{suffix}";
        }
    }
}
