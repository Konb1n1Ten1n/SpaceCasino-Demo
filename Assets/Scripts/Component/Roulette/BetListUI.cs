using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

public class BetListUI : MonoBehaviour
{
    [SerializeField] ScrollRect m_ScrollRect;
    [SerializeField] RectTransform m_Content;
    [SerializeField] BetEntryItem m_ItemPrefab;
    [SerializeField] RectTransform m_HighlightRect;
    [SerializeField] CharaSO m_PlayerData;
    [SerializeReference] BetEntryFormatter m_Formatter = new NumberAmountFormatter();

    readonly Dictionary<BettingDividend, BetEntryItem> m_EntryMap = new Dictionary<BettingDividend, BetEntryItem>();
    readonly Dictionary<BettingDividend, int> m_ChipCounts = new Dictionary<BettingDividend, int>();

    BetEntryItem m_CurrentFocusedItem;

    public IReadOnlyDictionary<BettingDividend, int> ChipCounts => m_ChipCounts;

    void OnEnable()
    {
        m_EntryMap.Clear();
        m_ChipCounts.Clear();
        m_CurrentFocusedItem = null;

        foreach (Transform child in m_Content)
            Destroy(child.gameObject);

        if (m_HighlightRect != null)
            m_HighlightRect.gameObject.SetActive(false);
    }

    void Update()
    {
        // ハイライトのスクロール追従
        if (m_CurrentFocusedItem != null && m_HighlightRect != null && m_HighlightRect.gameObject.activeSelf)
        {
            UpdateHighlightPosition(m_CurrentFocusedItem);
        }
    }

    /// <summary>
    /// ベットを設定する（新規作成または更新）
    /// </summary>
    public void SetBet(BettingDividend role, int chipCount)
    {
        if (chipCount <= 0)
        {
            RemoveEntry(role);
            return;
        }

        m_ChipCounts[role] = chipCount;

        if (m_EntryMap.TryGetValue(role, out var existing))
        {
            existing.SetChipCount(chipCount);
        }
        else
        {
            CreateNewEntry(role, chipCount);
        }
    }

    /// <summary>
    /// 新規エントリを作成
    /// </summary>
    void CreateNewEntry(BettingDividend role, int chipCount)
    {
        var item = Instantiate(m_ItemPrefab, m_Content);
        item.Initialize(role, chipCount, this, m_Formatter);
        item.SetName(m_Formatter.FormatName(role));

        m_EntryMap[role] = item;
        m_ChipCounts[role] = chipCount;

        ScrollToBottomNextFrameAsync().Forget();
    }

    /// <summary>
    /// エントリを削除
    /// </summary>
    public void RemoveEntry(BettingDividend role)
    {
        if (!m_EntryMap.TryGetValue(role, out var entry)) return;

        if (m_CurrentFocusedItem == entry)
        {
            m_CurrentFocusedItem = null;
            if (m_HighlightRect != null)
                m_HighlightRect.gameObject.SetActive(false);
        }

        Destroy(entry.gameObject);
        m_EntryMap.Remove(role);
        m_ChipCounts.Remove(role);
    }

    /// <summary>
    /// 全てのベットを一括でクリアする
    /// </summary>
    public void ClearAllBets()
    {
        foreach (var entry in m_EntryMap.Values)
        {
            if (entry != null)
                Destroy(entry.gameObject);
        }

        m_EntryMap.Clear();
        m_ChipCounts.Clear();

        m_CurrentFocusedItem = null;
        if (m_HighlightRect != null)
            m_HighlightRect.gameObject.SetActive(false);
    }

    /// <summary>
    /// 指定したベットエリアのInputFieldにフォーカスを当てる
    /// </summary>
    public void FocusInputField(BettingDividend role)
    {
        if (m_EntryMap.TryGetValue(role, out var item))
        {
            item.FocusInput();
        }
    }

    /// <summary>
    /// BetEntryItemから呼ばれる：フォーカス取得時
    /// </summary>
    public void OnItemFocused(BetEntryItem item)
    {
        // 既に別のアイテムがフォーカスされている場合は解除
        if (m_CurrentFocusedItem != null && m_CurrentFocusedItem != item)
        {
            m_CurrentFocusedItem.UnfocusInput();
        }

        m_CurrentFocusedItem = item;

        if (m_HighlightRect != null)
        {
            m_HighlightRect.gameObject.SetActive(true);
            UpdateHighlightPosition(item);
        }
    }

    /// <summary>
    /// BetEntryItemから呼ばれる：フォーカス喪失時
    /// </summary>
    public void OnItemUnfocused(BetEntryItem item)
    {
        if (m_CurrentFocusedItem == item)
        {
            m_CurrentFocusedItem = null;

            if (m_HighlightRect != null)
                m_HighlightRect.gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// BetEntryItemから呼ばれる：値が変更された時
    /// </summary>
    public void OnItemValueChanged(BettingDividend role, int newValue)
    {
        m_ChipCounts[role] = newValue;
    }

    /// <summary>
    /// 指定ロール以外に割り当て済みのチップ合計を差し引いた上限を返す
    /// </summary>
    public int GetMaxAllowedForRole(BettingDividend role)
    {
        if (m_PlayerData == null)
            return int.MaxValue;

        int otherEntriesTotal = 0;
        foreach (var kvp in m_ChipCounts)
        {
            if (!kvp.Key.Equals(role))
                otherEntriesTotal += kvp.Value;
        }

        return Mathf.Max(0, m_PlayerData.StarChip - otherEntriesTotal);
    }

    /// <summary>
    /// 全てのフォーカスを解除
    /// </summary>
    public void ClearFocus()
    {
        if (m_CurrentFocusedItem != null)
        {
            m_CurrentFocusedItem.UnfocusInput();
            m_CurrentFocusedItem = null;
        }

        if (m_HighlightRect != null)
            m_HighlightRect.gameObject.SetActive(false);
    }

    /// <summary>
    /// ハイライトの位置を更新（スクロール追従）
    /// </summary>
    void UpdateHighlightPosition(BetEntryItem item)
    {
        if (m_HighlightRect == null || item == null) return;

        RectTransform itemRect = item.RectTransform;
        m_HighlightRect.position = itemRect.position;
        m_HighlightRect.sizeDelta = itemRect.sizeDelta;
    }

    async UniTaskVoid ScrollToBottomNextFrameAsync()
    {
        await UniTask.Yield();
        if (m_ScrollRect != null)
            m_ScrollRect.verticalNormalizedPosition = 0f;
    }

    // ---- ハイブリッドナビゲーション用追加メソッド ----

    /// <summary>現在フォーカスされている BetEntryItem を返す</summary>
    public BetEntryItem GetCurrentFocusedItem() => m_CurrentFocusedItem;

    public bool TryAdjustFocusedBet(int delta)
    {
        if (m_CurrentFocusedItem == null)
            return false;

        bool changed = m_CurrentFocusedItem.AdjustChipCount(delta);
        if (changed && m_HighlightRect != null)
            UpdateHighlightPosition(m_CurrentFocusedItem);

        return changed;
    }

    /// <summary>フォーカスを一つ上の項目に移動する</summary>
    public bool TryMoveFocusUp()
    {
        var items = GetOrderedEntries();
        if (items.Count == 0) return false;
        if (m_CurrentFocusedItem == null)
        {
            items[items.Count - 1].FocusInput();
            return true;
        }

        int idx = items.IndexOf(m_CurrentFocusedItem);
        if (idx <= 0) return false;

        items[idx - 1].FocusInput();
        return true;
    }

    /// <summary>フォーカスを一つ下の項目に移動する</summary>
    public bool TryMoveFocusDown()
    {
        var items = GetOrderedEntries();
        if (items.Count == 0) return false;
        if (m_CurrentFocusedItem == null)
        {
            items[0].FocusInput();
            return true;
        }

        int idx = items.IndexOf(m_CurrentFocusedItem);
        if (idx < 0 || idx >= items.Count - 1) return false;

        items[idx + 1].FocusInput();
        return true;
    }

    private List<BetEntryItem> GetOrderedEntries()
    {
        var list = new List<BetEntryItem>();
        for (int i = 0; i < m_Content.childCount; i++)
        {
            var child = m_Content.GetChild(i);
            BetEntryItem item = null;
            child?.TryGetComponent<BetEntryItem>(out item);
            if (item != null)
                list.Add(item);
        }
        return list;
    }
}
