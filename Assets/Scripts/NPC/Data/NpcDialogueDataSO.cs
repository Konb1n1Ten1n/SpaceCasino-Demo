using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

/// <summary>
/// NPCの会話データ（CSVからインポートして生成）。
/// LineId による分岐・選択肢に対応。1NPCにつき1アセット。
/// </summary>
[CreateAssetMenu(fileName = "NpcDialogueData", menuName = "NPC/NpcDialogueDataSO")]
public class NpcDialogueDataSO : ScriptableObject
{
    public string NpcId;

    [Tooltip("会話エントリーリスト。先頭行が開始エントリーになります。")]
    public List<NpcDialogueEntry> Entries = new List<NpcDialogueEntry>();

    // ランタイム検索用辞書（LineId → Entry）
    private Dictionary<string, NpcDialogueEntry> _lookup;

    /// <summary>台本の先頭行。BuildLookup が CSV の構造から機械的に求める。</summary>
    private List<NpcDialogueEntry> _scriptStarts;

    /// <summary>S1〜S3で共有する台本の先頭行。</summary>
    private List<NpcDialogueEntry> _preScriptStarts;

    /// <summary>S4専用台本の先頭行。</summary>
    private List<NpcDialogueEntry> _stage4ScriptStarts;

    /// <summary>クリア後（S4）専用の台本だと分かる LineId の目印。</summary>
    private const string STAGE4_MARK = "_S4_";

    /// <summary>辞書を構築する（初回 GetEntry 呼び出し時に自動実行）。</summary>
    public void BuildLookup()
    {
        _lookup = new Dictionary<string, NpcDialogueEntry>(Entries.Count);
        foreach (var entry in Entries)
        {
            if (!string.IsNullOrEmpty(entry.LineId) && !_lookup.ContainsKey(entry.LineId))
                _lookup[entry.LineId] = entry;
        }

        BuildScriptStarts();
    }

    /// <summary>
    /// 台本の先頭行を洗い出す。<b>「どこからも NextId で指されていない行」＝台本の入口</b>とする。
    ///
    /// ⚠️ 先頭行の一覧を SO に持たせない。CSV には既に分岐が全部書いてあるので、
    ///    二重に持つと CSV を直したときに片方だけ古くなる（原稿 §5 の 6 行固定形）。
    /// </summary>
    private void BuildScriptStarts()
    {
        _scriptStarts = new List<NpcDialogueEntry>();
        _preScriptStarts = new List<NpcDialogueEntry>();
        _stage4ScriptStarts = new List<NpcDialogueEntry>();

        var referenced = new HashSet<string>();
        foreach (var entry in Entries)
        {
            if (entry == null) continue;

            if (!string.IsNullOrEmpty(entry.NextId)) referenced.Add(entry.NextId);

            if (entry.Choices == null) continue;
            foreach (var choice in entry.Choices)
            {
                if (choice != null && !string.IsNullOrEmpty(choice.NextId))
                    referenced.Add(choice.NextId);
            }
        }

        foreach (var entry in Entries)
        {
            if (entry == null || string.IsNullOrEmpty(entry.LineId)) continue;
            if (referenced.Contains(entry.LineId)) continue;

            _scriptStarts.Add(entry);
            if (IsStage4Script(entry))
                _stage4ScriptStarts.Add(entry);
            else
                _preScriptStarts.Add(entry);
        }
    }

    /// <summary>
    /// その段階で使える台本の先頭行を返す。
    /// S1〜S3は共通プール、S4は専用プールとし、該当プールが空のときだけ全台本へ戻す。
    /// </summary>
    /// <param name="stage">1〜4。<see cref="SpaceCasino.NPC.NpcLines.CurrentStage"/> から渡す</param>
    public IReadOnlyList<NpcDialogueEntry> GetStartEntries(int stage)
    {
        if (_lookup == null) BuildLookup();
        if (_scriptStarts == null || _scriptStarts.Count == 0)
            return System.Array.Empty<NpcDialogueEntry>();

        List<NpcDialogueEntry> candidates = stage >= 4 ? _stage4ScriptStarts : _preScriptStarts;
        return candidates != null && candidates.Count > 0 ? candidates : _scriptStarts;
    }

    /// <summary>
    /// その段階で使う台本を1本引く。会話の開始時に1回だけ呼び、途中で替えない（原稿 §9-4）。
    ///
    /// S4 用の台本（LineId に <c>_S4_</c> を含む）は S4 でだけ引き、
    /// S1〜S3 では共通プール（S4 印の無い台本）から引く。該当が無ければ全台本へ戻す。
    /// </summary>
    /// <param name="stage">1〜4。<see cref="SpaceCasino.NPC.NpcLines.CurrentStage"/> から渡す</param>
    public NpcDialogueEntry GetStartEntry(int stage)
    {
        IReadOnlyList<NpcDialogueEntry> candidates = GetStartEntries(stage);
        return candidates.Count > 0 ? candidates[Random.Range(0, candidates.Count)] : StartEntry;
    }

    private static bool IsStage4Script(NpcDialogueEntry entry) =>
        entry != null && !string.IsNullOrEmpty(entry.LineId) && entry.LineId.Contains(STAGE4_MARK);

    /// <summary>LineId でエントリーを取得する。見つからない場合は null。</summary>
    public NpcDialogueEntry GetEntry(string lineId)
    {
        if (_lookup == null) BuildLookup();
        _lookup.TryGetValue(lineId, out var e);
        return e;
    }

    /// <summary>会話の開始エントリー（先頭要素）。</summary>
    public NpcDialogueEntry StartEntry => Entries.Count > 0 ? Entries[0] : null;
}

// ────────────────────────────────────────────
// エントリーのタイプ
// ────────────────────────────────────────────

public enum NpcDialogueType
{
    Dialogue,   // 通常テキスト → NextId へ進む
    Choice,     // 選択肢表示  → Choices[n].NextId へ分岐
    End,        // 会話終了
}

// ────────────────────────────────────────────
// 1エントリー分の会話データ
// ────────────────────────────────────────────

[System.Serializable]
public class NpcDialogueEntry
{
    [Tooltip("行の一意ID（例: start / q1 / end_a）")]
    public string LineId;

    public NpcDialogueType Type;

    [Tooltip("JPテキスト。セル内改行はそのまま反映されます。")]
    [TextArea(1, 6)] public string JP;
    [TextArea(1, 6)] public string EN;
    [TextArea(1, 6)] public string CN;
    [TextArea(1, 6)] public string RU;
    [TextArea(1, 6)] public string KO;

    [Tooltip("Dialogueタイプ時の次のLineId。空またはendで会話終了。")]
    public string NextId;

    [Tooltip("Choiceタイプ時の選択肢（最大4つ）。")]
    public List<NpcDialogueChoice> Choices = new List<NpcDialogueChoice>();

    /// <param name="langIndex">0=JP 1=EN 2=CN 3=RU 4=KO</param>
    public string GetText(int langIndex)
    {
        string raw = langIndex switch
        {
            1 => string.IsNullOrEmpty(EN) ? JP : EN,
            2 => string.IsNullOrEmpty(CN) ? JP : CN,
            3 => string.IsNullOrEmpty(RU) ? JP : RU,
            4 => string.IsNullOrEmpty(KO) ? JP : KO,
            _ => JP,
        };
        return raw ?? string.Empty;
    }

    public bool IsEnd =>
        Type == NpcDialogueType.End ||
        (Type == NpcDialogueType.Dialogue && string.IsNullOrEmpty(NextId)) ||
        (Type == NpcDialogueType.Dialogue && NextId.ToLowerInvariant() == "end");
}

// ────────────────────────────────────────────
// 選択肢1つ分
// ────────────────────────────────────────────

[System.Serializable]
public class NpcDialogueChoice
{
    public string JP;
    public string EN;
    public string CN;
    public string RU;
    public string KO;

    [Tooltip("この選択肢を選んだときのジャンプ先LineId。空またはendで会話終了。")]
    public string NextId;

    public string GetLabel(int langIndex)
    {
        return (langIndex switch
        {
            1 => string.IsNullOrEmpty(EN) ? JP : EN,
            2 => string.IsNullOrEmpty(CN) ? JP : CN,
            3 => string.IsNullOrEmpty(RU) ? JP : RU,
            4 => string.IsNullOrEmpty(KO) ? JP : KO,
            _ => JP,
        }) ?? string.Empty;
    }

    public bool IsEnd =>
        string.IsNullOrEmpty(NextId) || NextId.ToLowerInvariant() == "end";
}

/// <summary>
/// 表示本文を、実際のフォント幅に合わせて均等な行へ整形する。
/// 原稿や翻訳データには手を加えず、表示時だけ改行を差し込む。
/// </summary>
public static class NpcDialogueLineBreaker
{
    const float SCORE_EPSILON = 0.01f;

    /// <summary>
    /// 1行に収まらない本文を、単語境界またはCJK文字境界で幅が最も近い2行に分ける。
    /// </summary>
    /// <param name="text">表示する原文</param>
    /// <param name="availableWidth">最大フォントサイズでの1行幅</param>
    /// <param name="measureWidth">最大フォントサイズで文字列の描画幅を返す関数</param>
    public static string BalanceTwoLines(
        string text, float availableWidth, System.Func<string, float> measureWidth)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('\r') >= 0 || text.IndexOf('\n') >= 0 ||
            text.IndexOf('<') >= 0 ||
            measureWidth == null || availableWidth <= 0f || float.IsNaN(availableWidth))
            return text ?? string.Empty;

        if (measureWidth(text) <= availableWidth + SCORE_EPSILON)
            return text;

        string bestLeft = null;
        string bestRight = null;
        float bestDifference = float.PositiveInfinity;
        float bestMaximum = float.PositiveInfinity;
        int bestPriority = int.MaxValue;
        int bestIndex = int.MaxValue;

        for (int i = 1; i < text.Length; i++)
        {
            if (IsNonBreakingWhitespace(text[i - 1]) || IsNonBreakingWhitespace(text[i]))
                continue;

            bool whitespaceBoundary = IsBreakableWhitespace(text[i - 1]) || IsBreakableWhitespace(text[i]);
            if (!whitespaceBoundary && !IsUnspacedCjk(text[i - 1]) && !IsUnspacedCjk(text[i]))
                continue;

            string left = TrimBreakableWhitespaceEnd(text.Substring(0, i));
            string right = TrimBreakableWhitespaceStart(text.Substring(i));
            if (left.Length == 0 || right.Length == 0 ||
                IsNonBreakingWhitespace(left[left.Length - 1]) || IsNonBreakingWhitespace(right[0]) ||
                !IsLegalBoundary(left, right))
                continue;

            float leftWidth = measureWidth(left);
            float rightWidth = measureWidth(right);
            float maximum = Mathf.Max(leftWidth, rightWidth);
            if (maximum > availableWidth + SCORE_EPSILON)
                continue;

            float difference = Mathf.Abs(leftWidth - rightWidth);
            int priority = whitespaceBoundary ? 0 : IsPunctuationBoundary(left, right) ? 1 : 2;
            if (!IsBetterCandidate(difference, priority, maximum, i,
                    bestDifference, bestPriority, bestMaximum, bestIndex))
                continue;

            bestLeft = left;
            bestRight = right;
            bestDifference = difference;
            bestMaximum = maximum;
            bestPriority = priority;
            bestIndex = i;
        }

        return bestLeft == null ? text : bestLeft + "\n" + bestRight;
    }

    /// <summary>
    /// チュートリアル本文の既存改行をソフト改行として扱い、必要な最少行数の中で幅を均等化する。
    /// </summary>
    public static string BalanceWrappedLines(
        string text, float availableWidth, System.Func<string, float> measureWidth)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('<') >= 0 ||
            measureWidth == null || availableWidth <= 0f || float.IsNaN(availableWidth))
            return text ?? string.Empty;

        string lineFeedText = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (lineFeedText.IndexOf("\n\n", System.StringComparison.Ordinal) < 0)
            return BalanceWrappedParagraph(lineFeedText, availableWidth, measureWidth);

        var result = new StringBuilder(lineFeedText.Length);
        int paragraphStart = 0;
        while (paragraphStart < lineFeedText.Length)
        {
            int paragraphBreak = lineFeedText.IndexOf("\n\n", paragraphStart, System.StringComparison.Ordinal);
            if (paragraphBreak < 0)
            {
                result.Append(BalanceWrappedParagraph(
                    lineFeedText.Substring(paragraphStart), availableWidth, measureWidth));
                break;
            }

            result.Append(BalanceWrappedParagraph(
                lineFeedText.Substring(paragraphStart, paragraphBreak - paragraphStart),
                availableWidth,
                measureWidth));
            int paragraphEnd = paragraphBreak;
            while (paragraphEnd < lineFeedText.Length && lineFeedText[paragraphEnd] == '\n') paragraphEnd++;
            result.Append(lineFeedText, paragraphBreak, paragraphEnd - paragraphBreak);
            paragraphStart = paragraphEnd;
        }
        return result.ToString();
    }

    static string BalanceWrappedParagraph(
        string text, float availableWidth, System.Func<string, float> measureWidth)
    {
        string normalized = NormalizeSoftLineBreaks(text);
        float totalWidth = measureWidth(normalized);
        if (totalWidth <= availableWidth + SCORE_EPSILON)
            return normalized;
        if (normalized.Length > 600)
            return normalized;

        var positions = new List<int> { 0 };
        for (int i = 1; i < normalized.Length; i++)
        {
            if (IsNonBreakingWhitespace(normalized[i - 1]) || IsNonBreakingWhitespace(normalized[i]))
                continue;
            if (IsBreakableWhitespace(normalized[i - 1]))
                continue;

            bool whitespaceBoundary = IsBreakableWhitespace(normalized[i - 1]) || IsBreakableWhitespace(normalized[i]);
            if (!whitespaceBoundary && !IsUnspacedCjk(normalized[i - 1]) && !IsUnspacedCjk(normalized[i]))
                continue;

            string left = TrimBreakableWhitespaceEnd(normalized.Substring(0, i));
            string right = TrimBreakableWhitespaceStart(normalized.Substring(i));
            if (left.Length == 0 || right.Length == 0 || !IsLegalBoundary(left, right))
                continue;

            positions.Add(i);
        }
        positions.Add(normalized.Length);

        int last = positions.Count - 1;
        int maximumLineCount = Mathf.Min(6, last);
        float[] characterWidthPrefix = MeasureCharacterWidthPrefix(normalized, measureWidth);
        for (int lineCount = 2; lineCount <= maximumLineCount; lineCount++)
        {
            double[,] costs = new double[lineCount + 1, positions.Count];
            int[,] previous = new int[lineCount + 1, positions.Count];
            for (int line = 0; line <= lineCount; line++)
            {
                for (int point = 0; point < positions.Count; point++)
                {
                    costs[line, point] = double.PositiveInfinity;
                    previous[line, point] = -1;
                }
            }

            costs[0, 0] = 0d;
            float targetWidth = characterWidthPrefix[normalized.Length] / lineCount;
            for (int line = 1; line <= lineCount; line++)
            {
                for (int end = line; end <= last; end++)
                {
                    for (int start = line - 1; start < end; start++)
                    {
                        if (double.IsPositiveInfinity(costs[line - 1, start])) continue;

                        GetSegmentBounds(normalized, positions[start], positions[end],
                            out int segmentStart, out int segmentEnd);
                        if (segmentStart >= segmentEnd) continue;

                        float segmentWidth = characterWidthPrefix[segmentEnd] - characterWidthPrefix[segmentStart];
                        if (segmentWidth > availableWidth + SCORE_EPSILON) continue;

                        double difference = segmentWidth - targetWidth;
                        double candidateCost = costs[line - 1, start] + difference * difference;
                        if (candidateCost + SCORE_EPSILON >= costs[line, end]) continue;

                        costs[line, end] = candidateCost;
                        previous[line, end] = start;
                    }
                }
            }

            if (double.IsPositiveInfinity(costs[lineCount, last])) continue;

            var lines = new string[lineCount];
            int current = last;
            for (int line = lineCount; line > 0; line--)
            {
                int start = previous[line, current];
                lines[line - 1] = ExtractSegment(normalized, positions[start], positions[current]);
                current = start;
            }
            bool fits = true;
            for (int line = 0; line < lines.Length; line++)
            {
                if (measureWidth(lines[line]) <= availableWidth + SCORE_EPSILON) continue;
                fits = false;
                break;
            }
            if (!fits) continue;
            return string.Join("\n", lines);
        }

        return normalized;
    }

    static string NormalizeSoftLineBreaks(string text)
    {
        var builder = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char current = text[i];
            if (current != '\r' && current != '\n')
            {
                builder.Append(current);
                continue;
            }

            while (i + 1 < text.Length && (text[i + 1] == '\r' || text[i + 1] == '\n')) i++;
            char previous = builder.Length > 0 ? builder[builder.Length - 1] : '\0';
            char next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (previous != '\0' && next != '\0' &&
                !IsBreakableWhitespace(previous) && !IsBreakableWhitespace(next) &&
                (!IsUnspacedCjk(previous) || !IsUnspacedCjk(next)))
                builder.Append(' ');
        }
        return builder.ToString();
    }

    static string ExtractSegment(string text, int start, int end) =>
        TrimBreakableWhitespaceEnd(TrimBreakableWhitespaceStart(text.Substring(start, end - start)));

    static void GetSegmentBounds(string text, int start, int end, out int trimmedStart, out int trimmedEnd)
    {
        trimmedStart = start;
        while (trimmedStart < end && IsBreakableWhitespace(text[trimmedStart])) trimmedStart++;
        trimmedEnd = end;
        while (trimmedEnd > trimmedStart && IsBreakableWhitespace(text[trimmedEnd - 1])) trimmedEnd--;
    }

    static float[] MeasureCharacterWidthPrefix(string text, System.Func<string, float> measureWidth)
    {
        var prefix = new float[text.Length + 1];
        for (int i = 0; i < text.Length; i++)
        {
            int characterLength = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
                ? 2 : 1;
            float width = measureWidth(text.Substring(i, characterLength));
            prefix[i + 1] = prefix[i] + width;
            if (characterLength == 1) continue;

            prefix[i + 2] = prefix[i + 1];
            i++;
        }
        return prefix;
    }

    static bool IsBetterCandidate(
        float difference, int priority, float maximum, int index,
        float bestDifference, int bestPriority, float bestMaximum, int bestIndex)
    {
        if (difference < bestDifference - SCORE_EPSILON) return true;
        if (difference > bestDifference + SCORE_EPSILON) return false;
        if (priority != bestPriority) return priority < bestPriority;
        if (maximum < bestMaximum - SCORE_EPSILON) return true;
        if (maximum > bestMaximum + SCORE_EPSILON) return false;
        return index < bestIndex;
    }

    static bool IsLegalBoundary(string left, string right)
    {
        char leftLast = left[left.Length - 1];
        char rightFirst = right[0];
        if (char.IsSurrogate(leftLast) || char.IsSurrogate(rightFirst)) return false;

        TMP_Settings.LineBreakingTable rules = TMP_Settings.linebreakingRules;
        return (rules?.leadingCharacters == null || !rules.leadingCharacters.Contains(leftLast)) &&
               (rules?.followingCharacters == null || !rules.followingCharacters.Contains(rightFirst));
    }

    static bool IsPunctuationBoundary(string left, string right) =>
        char.IsPunctuation(left[left.Length - 1]) || char.IsPunctuation(right[0]);

    static bool IsBreakableWhitespace(char c) => char.IsWhiteSpace(c) && !IsNonBreakingWhitespace(c);

    static bool IsNonBreakingWhitespace(char c) =>
        c == '\u00a0' || c == '\u202f' || c == '\ufeff';

    static string TrimBreakableWhitespaceEnd(string value)
    {
        int length = value.Length;
        while (length > 0 && IsBreakableWhitespace(value[length - 1])) length--;
        return length == value.Length ? value : value.Substring(0, length);
    }

    static string TrimBreakableWhitespaceStart(string value)
    {
        int start = 0;
        while (start < value.Length && IsBreakableWhitespace(value[start])) start++;
        return start == 0 ? value : value.Substring(start);
    }

    static bool IsUnspacedCjk(char c) =>
        c >= '\u2e80' && c <= '\u9fff' || c >= '\uf900' && c <= '\ufaff' ||
        c >= '\uff00' && c <= '\uffef';
}
