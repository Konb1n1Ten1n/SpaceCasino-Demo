using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

public struct ShopSlotState
{
    public BuildObjectData Data;
    public int MaxStock;
    public int RemainingStock;

    public bool IsSoldOut => Data == null || RemainingStock <= 0;

    public static readonly ShopSlotState Empty = new ShopSlotState(null, 0, 0);

    public ShopSlotState(BuildObjectData data, int maxStock, int remainingStock)
    {
        Data = data;
        MaxStock = maxStock;
        RemainingStock = remainingStock;
    }
}

[DisallowMultipleComponent]
public class ShopManager : GameManager<ShopManager>
{
    static readonly int[] DefaultRefreshHours = { 0, 3, 6, 9, 12, 15, 18, 21 };

    [SerializeField] ShopConfigSO m_Config;
    [SerializeField] BuildObjectInventory m_DataBase;

    ShopSlotState[] m_Slots;
    long m_LastRefreshTimestamp;
    bool m_HasInitialized;
    CancellationTokenSource m_TimerCts;

    public event Action OnShopRefreshed;
    public event Action OnShopRefreshedDuringPlay;

    /// <summary>在庫が変化したスロットのIndexを通知する（ホスト権威のネットワーク配信用）。</summary>
    public event Action<int> OnSlotStockChanged;

    public int SlotCount => m_Slots?.Length ?? 0;

    void OnDestroy()
    {
        StopRefreshTimer();
    }

    public void LoadFromSaveData(ShopSaveData saveData)
    {
        StopRefreshTimer();
        int slotCount = GetConfiguredSlotCount();
        m_Slots = new ShopSlotState[slotCount];

        if (saveData == null || saveData.Slots == null || saveData.Slots.Count == 0 || saveData.LastRefreshTimestamp <= 0)
        {
            RefreshInternal(false);
            m_HasInitialized = true;
            StartRefreshTimer().Forget();
            return;
        }

        m_LastRefreshTimestamp = saveData.LastRefreshTimestamp;
        DateTime lastRefresh = DateTimeOffset.FromUnixTimeSeconds(m_LastRefreshTimestamp).LocalDateTime;

        if (DateTime.Now >= GetNextRefreshTimeAfter(lastRefresh))
        {
            RefreshInternal(false);
            m_HasInitialized = true;
            StartRefreshTimer().Forget();
            return;
        }

        for (int i = 0; i < slotCount; i++)
        {
            if (i >= saveData.Slots.Count)
            {
                m_Slots[i] = ShopSlotState.Empty;
                continue;
            }

            ShopSlotSaveState savedSlot = saveData.Slots[i];
            BuildObjectData data = SaveManager.Instance?.GetBuildDataByDataIndex(savedSlot.DataIndex);
            int maxStock = Mathf.Max(0, savedSlot.MaxStock);
            int remainingStock = Mathf.Clamp(savedSlot.RemainingStock, 0, maxStock);
            m_Slots[i] = data != null
                ? new ShopSlotState(data, maxStock, remainingStock)
                : ShopSlotState.Empty;
        }

        m_HasInitialized = true;
        OnShopRefreshed?.Invoke();
        StartRefreshTimer().Forget();
    }

    public ShopSaveData CollectSaveData()
    {
        var saveData = new ShopSaveData
        {
            LastRefreshTimestamp = m_LastRefreshTimestamp,
            Slots = new List<ShopSlotSaveState>()
        };

        if (m_Slots == null)
            return saveData;

        foreach (ShopSlotState slot in m_Slots)
        {
            saveData.Slots.Add(new ShopSlotSaveState
            {
                DataIndex = slot.Data != null ? slot.Data.DataIndex : -1,
                MaxStock = slot.MaxStock,
                RemainingStock = slot.RemainingStock
            });
        }

        return saveData;
    }

    public ShopSlotState GetSlot(int index)
    {
        EnsureTutorialStock();
        if (m_Slots == null || index < 0 || index >= m_Slots.Length)
            return ShopSlotState.Empty;

        return m_Slots[index];
    }

    /// <summary>
    /// ゲスト専用: ホストから受信したショップラインナップで現在のスロットを丸ごと上書きする。
    /// セーブ／リフレッシュタイマー／MarkDirty には触れない。
    /// </summary>
    public void ApplyNetworkSnapshot(IReadOnlyList<ShopSlotSaveState> slots)
    {
        int slotCount = GetConfiguredSlotCount();
        m_Slots = new ShopSlotState[slotCount];

        for (int i = 0; i < slotCount; i++)
        {
            if (slots == null || i >= slots.Count || slots[i] == null)
            {
                m_Slots[i] = ShopSlotState.Empty;
                continue;
            }

            ShopSlotSaveState src = slots[i];
            BuildObjectData data = SaveManager.Instance?.GetBuildDataByDataIndex(src.DataIndex);
            int maxStock = Mathf.Max(0, src.MaxStock);
            int remainingStock = Mathf.Clamp(src.RemainingStock, 0, maxStock);
            m_Slots[i] = data != null
                ? new ShopSlotState(data, maxStock, remainingStock)
                : ShopSlotState.Empty;
        }

        OnShopRefreshed?.Invoke();
        OnShopRefreshedDuringPlay?.Invoke();
    }

    /// <summary>ゲスト専用: 1スロットの在庫だけをホスト権威の値へ更新する。</summary>
    public void ApplyNetworkSlotStock(int index, int remainingStock, int maxStock)
    {
        if (m_Slots == null || index < 0 || index >= m_Slots.Length)
            return;

        ShopSlotState slot = m_Slots[index];
        slot.MaxStock = Mathf.Max(0, maxStock);
        slot.RemainingStock = Mathf.Clamp(remainingStock, 0, slot.MaxStock);
        m_Slots[index] = slot;

        // 個別購入はトースト経路（OnShopRefreshedDuringPlay）ではなく、ホスト/ソロと同じ
        // 単一スロット更新イベントに統一する。UI はこれを購読して開いているダイアログを即時反映する。
        OnSlotStockChanged?.Invoke(index);
    }

    public DateTime GetNextRefreshTime()
    {
        if (m_LastRefreshTimestamp > 0)
        {
            DateTime lastRefresh = DateTimeOffset.FromUnixTimeSeconds(m_LastRefreshTimestamp).LocalDateTime;
            DateTime nextAfterLast = GetNextRefreshTimeAfter(lastRefresh);
            if (nextAfterLast > DateTime.Now)
                return nextAfterLast;
        }

        return GetNextRefreshTimeAfter(DateTime.Now);
    }

    /// <summary>更新処理と同じ設定から、UIに表示する現実時刻の一覧を返す。</summary>
    public string GetRefreshScheduleText() =>
        string.Join(" / ", Array.ConvertAll(GetRefreshHours(), hour => $"{hour:00}:00"));

    public bool TryPurchase(int slotIndex, int quantity)
    {
        if (m_Slots == null || slotIndex < 0 || slotIndex >= m_Slots.Length)
            return false;

        ShopSlotState slot = m_Slots[slotIndex];
        if (slot.Data == null || quantity <= 0 || slot.RemainingStock < quantity)
            return false;

        slot.RemainingStock -= quantity;
        m_Slots[slotIndex] = slot;
        SaveManager.Instance?.MarkDirty();
        OnSlotStockChanged?.Invoke(slotIndex);
        return true;
    }

#if UNITY_EDITOR || SPACECASINO_DEBUG
    /// <summary>デバッグツール用: ショップラインナップを即時再抽選する</summary>
    public void DebugForceRefresh() => RefreshInternal(true);

    /// <summary>デバッグツール用: 全建築オブジェクトのカタログ（DataBase）を公開する</summary>
    public BuildObjectInventory DebugDataBase => m_DataBase;
#endif

    void RefreshInternal(bool notifyDuringPlay)
    {
        int slotCount = GetConfiguredSlotCount();
        m_Slots = new ShopSlotState[slotCount];
        m_LastRefreshTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        List<BuildObjectData> candidates = BuildCandidateList();
        if (candidates.Count == 0)
        {
            Debug.LogWarning("[ShopManager] DataBase が設定されていないか空です");
            OnShopRefreshed?.Invoke();
            SaveManager.Instance?.MarkDirty();
            return;
        }

        Shuffle(candidates);

        for (int i = 0; i < slotCount; i++)
        {
            BuildObjectData data = candidates[i % candidates.Count];
            int minStock = Mathf.Max(1, data.MinStock);
            int maxStock = Mathf.Max(minStock, data.MaxStock);
            int stock = UnityEngine.Random.Range(minStock, maxStock + 1);
            m_Slots[i] = new ShopSlotState(data, stock, stock);
        }

        EnsureTutorialStock();

        OnShopRefreshed?.Invoke();

        if (notifyDuringPlay && m_HasInitialized)
            OnShopRefreshedDuringPlay?.Invoke();

        SaveManager.Instance?.MarkDirty();
    }

    void EnsureTutorialStock()
    {
        var save = SaveManager.Instance;
        if (m_Slots == null || save == null || !save.IsTutorialEnabled || save.TutorialProgress == null
            || save.TutorialProgress.Paused || SpaceCasino.Network.MultiplayerSession.IsActive) return;
        bool first = !SpaceCasino.UI.TutorialFlow.Done(SpaceCasino.UI.TutorialQuestId.BuyBuildObject);
        bool last = SpaceCasino.UI.TutorialFlow.Done(SpaceCasino.UI.TutorialQuestId.ReturnHome)
            && !SpaceCasino.UI.TutorialFlow.Done(SpaceCasino.UI.TutorialQuestId.BuildAfterReturn);
        if (!first && !last) return;
        int target = 0;
        int minimum = MinimumPrice;
        foreach (var item in BuildCandidateList())
        {
            if (first ? !SpaceCasino.UI.TutorialFlow.IsStarter(item) : item.Price != minimum) continue;
            if (target >= m_Slots.Length) break;
            var slot = m_Slots[target];
            if (slot.Data != item || slot.RemainingStock < 1)
            {
                m_Slots[target] = new ShopSlotState(item, Mathf.Max(1, item.MaxStock), Mathf.Max(1, item.MaxStock));
                save.MarkDirty();
            }
            target++;
            if (last) break;
        }
    }

    public int MinimumPrice
    {
        get
        {
            int price = int.MaxValue;
            foreach (var item in BuildCandidateList()) if (item.Price > 0) price = Mathf.Min(price, item.Price);
            return price;
        }
    }

    async UniTaskVoid StartRefreshTimer()
    {
        StopRefreshTimer();
        m_TimerCts = new CancellationTokenSource();
        CancellationToken token = m_TimerCts.Token;

        try
        {
            while (!token.IsCancellationRequested)
            {
                DateTime next = GetNextRefreshTime();
                double delayMs = Math.Max(0d, (next - DateTime.Now).TotalMilliseconds);
                await UniTask.Delay((int)Math.Min(delayMs, int.MaxValue), cancellationToken: token);
                RefreshInternal(true);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    void StopRefreshTimer()
    {
        m_TimerCts?.Cancel();
        m_TimerCts?.Dispose();
        m_TimerCts = null;
    }

    int GetConfiguredSlotCount()
    {
        return Mathf.Clamp(m_Config != null ? m_Config.SlotCount : 6, 1, 20);
    }

    List<BuildObjectData> BuildCandidateList()
    {
        var candidates = new List<BuildObjectData>();
        if (m_DataBase == null || m_DataBase.BuildObjList == null)
            return candidates;

        foreach (BuildObjectData data in m_DataBase.BuildObjList)
        {
            // 配布イベント専用の品はショップに並べない。
            // ⚠️ 除外するのは抽選だけで、マスタDBからは外さないこと（BuildObjectData の注意書き参照）。
            if (data != null && !data.ExcludeFromShop)
                candidates.Add(data);
        }

        return candidates;
    }

    void Shuffle(List<BuildObjectData> candidates)
    {
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
        }
    }

    /// <summary>指定時刻より後の直近リフレッシュ時刻（持ち帰り枠リセット判定に流用）。</summary>
    public DateTime GetNextRefreshTimeAfterPublic(DateTime from) => GetNextRefreshTimeAfter(from);

    DateTime GetNextRefreshTimeAfter(DateTime from)
    {
        int[] hours = GetRefreshHours();
        DateTime today = from.Date;

        for (int i = 0; i < hours.Length; i++)
        {
            DateTime candidate = today.AddHours(hours[i]);
            if (candidate > from)
                return candidate;
        }

        return today.AddDays(1).AddHours(hours[0]);
    }

    int[] GetRefreshHours()
    {
        int[] source = m_Config != null && m_Config.RefreshHours != null && m_Config.RefreshHours.Length > 0
            ? m_Config.RefreshHours
            : DefaultRefreshHours;

        var hours = new List<int>(source.Length);
        foreach (int hour in source)
        {
            int clampedHour = Mathf.Clamp(hour, 0, 23);
            if (!hours.Contains(clampedHour))
                hours.Add(clampedHour);
        }

        if (hours.Count == 0)
            hours.AddRange(DefaultRefreshHours);

        hours.Sort();
        return hours.ToArray();
    }
}
