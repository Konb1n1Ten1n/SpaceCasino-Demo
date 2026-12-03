using System;
using Cysharp.Threading.Tasks;
using MessagePack;
using SpaceCasino.Network;
using SpaceCasino.RabbitHomeworld;
using UnityEngine;

public partial class SaveManager
{
    bool m_RabbitHouseSaving;
    public event Action RabbitHouseProgressChanged;
    public bool HasRabbitHouseReward(int house, bool secret) =>
        _currentSaveData?.RabbitHouseClaimedRewards?.Contains(RabbitHouseRules.RewardId(house, secret)) == true;
    public bool HasRabbitHouseDiary(int house) => _currentSaveData?.RabbitHouseReadDiaries?.Contains(house) == true;
    public bool HasRabbitHouseSecret(int house) => _currentSaveData?.RabbitHouseRevealedSecrets?.Contains(house) == true;

    public async UniTask<bool> CommitRabbitHouseProgressAsync(int house, RabbitHouseProgressAction action)
    {
        if (m_RabbitHouseSaving || !CanWriteRabbitHouseProgress()) return false;
        m_RabbitHouseSaving = true;
        SaveData owner = _currentSaveData;
        int slot = _config?.CurrentSlot ?? 1;
        bool guest = MultiplayerSession.IsGuest;
        try
        {
            // 既存の非同期保存が後から古い残高で置換しないよう完了を待つ。
            while (_slotWriteTail != null)
            {
                await _slotWriteTail.Task;
                await UniTask.Yield();
            }
            if (!CanWriteRabbitHouseProgress() || !ReferenceEquals(owner, _currentSaveData) ||
                slot != (_config?.CurrentSlot ?? 1) || guest != MultiplayerSession.IsGuest) return false;
            if (guest) WriteGuestCarryOverToCurrentSaveData();
            else WriteRuntimeStateToCurrentSaveData();
            var snapshot = MessagePackSerializer.Deserialize<SaveData>(MessagePackSerializer.Serialize(owner));
            if (!RabbitHouseRules.TryApply(snapshot, house, action, out _)) return false;
            // チップと個人記録を同じスナップショットへ同期保存する。成功前に実残高を増やさない。
            SaveFileManager.SaveRabbitHouseAtomically(snapshot, slot);
            owner.RabbitHouseClaimedRewards = snapshot.RabbitHouseClaimedRewards;
            owner.RabbitHouseReadDiaries = snapshot.RabbitHouseReadDiaries;
            owner.RabbitHouseRevealedSecrets = snapshot.RabbitHouseRevealedSecrets;
            owner.StarChip = snapshot.StarChip;
            _characterData.StarChip = snapshot.StarChip;
            RabbitHouseProgressChanged?.Invoke();
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError($"[うさぎ住宅] 個人の探索記録を保存できませんでした: {exception}");
            return false;
        }
        finally { m_RabbitHouseSaving = false; }
    }

    bool CanWriteRabbitHouseProgress() => this != null && _currentSaveData != null && _characterData != null &&
        IsLoadCompleted && !IsSlotWriteSuppressed && !_isQuitting;
}
