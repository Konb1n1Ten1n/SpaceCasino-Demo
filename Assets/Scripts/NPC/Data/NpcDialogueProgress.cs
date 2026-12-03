using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// NPC会話の既読状態を読み書きする境界。EditModeテストではメモリ実装へ差し替える。
/// </summary>
public interface INpcDialogueProgressStore
{
    int CurrentSlot { get; }
    bool CanPersist { get; }
    string ReadShownStartIds();
    void WriteShownStartIds(string shownStartIds);
}

/// <summary>
/// 種族ごとの通常期／S4会話を、未読台本から重複なしで選ぶ。
/// 既読になるのは候補を決めた時点ではなく、先頭行が実際に表示された時点である。
/// </summary>
public sealed class NpcDialogueProgress
{
    readonly INpcDialogueProgressStore _store;
    readonly Func<int, int> _selectIndex;
    readonly Dictionary<int, List<string>> _sessionOnlyBySlot = new Dictionary<int, List<string>>();

    List<string> _shownOrder;
    int _loadedSlot = int.MinValue;
    bool _loadedCanPersist;
    string _loadedSerialized = string.Empty;

    /// <summary>実行時用。現在のSaveManagerへ接続する。</summary>
    public NpcDialogueProgress()
        : this(new SaveManagerProgressStore(), count => UnityEngine.Random.Range(0, count))
    {
    }

    /// <summary>テスト用に永続ストアと乱数選択を差し替える。</summary>
    public NpcDialogueProgress(INpcDialogueProgressStore store, Func<int, int> selectIndex = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _selectIndex = selectIndex ?? (count => UnityEngine.Random.Range(0, count));
    }

    /// <summary>現在の種族・段階で、未読の台本開始行を1本選ぶ。</summary>
    public NpcDialogueEntry SelectStart(NpcDialogueDataSO data, int stage)
    {
        if (data == null) return null;

        SynchronizeState();
        List<NpcDialogueEntry> candidates = CollectCandidates(data, stage);
        if (candidates.Count == 0) return data.StartEntry;

        var shown = new HashSet<string>(_shownOrder, StringComparer.Ordinal);
        var selectable = new List<NpcDialogueEntry>(candidates.Count);
        foreach (NpcDialogueEntry candidate in candidates)
        {
            if (!shown.Contains(candidate.LineId)) selectable.Add(candidate);
        }

        if (selectable.Count == 0)
        {
            // 一巡直後だけは直前と同じ台本を避ける。リセット自体は表示時まで確定しない。
            string previous = FindLastShown(candidates);
            foreach (NpcDialogueEntry candidate in candidates)
            {
                if (candidates.Count > 1 && candidate.LineId == previous) continue;
                selectable.Add(candidate);
            }
        }

        int index = NormalizeIndex(_selectIndex(selectable.Count), selectable.Count);
        return selectable[index];
    }

    /// <summary>先頭行が画面に出た時点で、その台本を既読にする。</summary>
    public void MarkShown(NpcDialogueDataSO data, int stage, string startId)
    {
        if (data == null || string.IsNullOrEmpty(startId)) return;

        SynchronizeState();
        List<NpcDialogueEntry> candidates = CollectCandidates(data, stage);
        if (candidates.Count == 0) return;

        var candidateIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (NpcDialogueEntry candidate in candidates)
            candidateIds.Add(candidate.LineId);

        if (!candidateIds.Contains(startId)) return;

        bool exhausted = true;
        var shown = new HashSet<string>(_shownOrder, StringComparer.Ordinal);
        foreach (string candidateId in candidateIds)
        {
            if (shown.Contains(candidateId)) continue;
            exhausted = false;
            break;
        }

        // このプールだけを再循環させ、他種族・他段階と未知の旧IDは保持する。
        if (exhausted)
            _shownOrder.RemoveAll(candidateIds.Contains);

        if (_shownOrder.Contains(startId)) return;

        _shownOrder.Add(startId);
        PersistIfAvailable();
    }

    void SynchronizeState()
    {
        int slot = _store.CurrentSlot;
        bool canPersist = _store.CanPersist;

        if (canPersist)
        {
            // 永続状態への復帰を非永続セッションの終了境界とし、
            // 全スロット分のセッション限定既読を持ち越さない。
            if (!_loadedCanPersist)
                _sessionOnlyBySlot.Clear();

            string serialized = NormalizeSerialized(_store.ReadShownStartIds());
            if (_shownOrder == null || slot != _loadedSlot || !_loadedCanPersist || serialized != _loadedSerialized)
            {
                _shownOrder = Parse(serialized);
                _loadedSerialized = serialized;
            }
        }
        else if (_shownOrder == null || slot != _loadedSlot || _loadedCanPersist)
        {
            if (!_sessionOnlyBySlot.TryGetValue(slot, out _shownOrder))
            {
                _shownOrder = new List<string>();
                _sessionOnlyBySlot.Add(slot, _shownOrder);
            }
            _loadedSerialized = string.Empty;
        }

        _loadedSlot = slot;
        _loadedCanPersist = canPersist;
    }

    void PersistIfAvailable()
    {
        if (!_loadedCanPersist) return;

        _loadedSerialized = string.Join("\n", _shownOrder);
        _store.WriteShownStartIds(_loadedSerialized);
    }

    string FindLastShown(List<NpcDialogueEntry> candidates)
    {
        var candidateIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (NpcDialogueEntry candidate in candidates)
            candidateIds.Add(candidate.LineId);

        for (int i = _shownOrder.Count - 1; i >= 0; i--)
        {
            if (candidateIds.Contains(_shownOrder[i])) return _shownOrder[i];
        }
        return null;
    }

    static List<NpcDialogueEntry> CollectCandidates(NpcDialogueDataSO data, int stage)
    {
        IReadOnlyList<NpcDialogueEntry> source = data.GetStartEntries(stage);
        var result = new List<NpcDialogueEntry>(source.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (NpcDialogueEntry entry in source)
        {
            if (entry == null || string.IsNullOrEmpty(entry.LineId) || !ids.Add(entry.LineId)) continue;
            result.Add(entry);
        }
        return result;
    }

    static int NormalizeIndex(int index, int count)
    {
        int normalized = index % count;
        return normalized < 0 ? normalized + count : normalized;
    }

    static string NormalizeSerialized(string serialized) => string.Join("\n", Parse(serialized));

    static List<string> Parse(string serialized)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(serialized)) return result;

        string normalized = serialized.Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (string raw in normalized.Split('\n'))
        {
            string id = raw.Trim();
            if (id.Length > 0 && seen.Add(id)) result.Add(id);
        }
        return result;
    }

    sealed class SaveManagerProgressStore : INpcDialogueProgressStore
    {
        public int CurrentSlot => SaveManager.Instance != null ? SaveManager.Instance.GetCurrentSlot() : 0;

        public bool CanPersist =>
            SaveManager.Instance != null && SaveManager.Instance.CanTrackNpcDialogueProgress;

        public string ReadShownStartIds() =>
            SaveManager.Instance != null ? SaveManager.Instance.NpcDialogueShownStartIds : string.Empty;

        public void WriteShownStartIds(string shownStartIds)
        {
            SaveManager.Instance?.SetNpcDialogueProgress(shownStartIds);
        }
    }
}
