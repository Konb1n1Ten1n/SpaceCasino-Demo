using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 配布イベントの受け取り処理。UI（GiftPanelCtrl）とセーブ（SaveManager）のあいだに立つ。
///
/// ⚠️ 受け取り判定と在庫の消費をここに集約すること。UI 側で
///    「空きがあるか」を見てから別の場所で追加すると、あいだにショップの購入が挟まったときに
///    上限を超える。<see cref="TryClaim"/> は空き確認と追加を続けて行う。
/// </summary>
public static class GiftService
{
    /// <summary>受け取りの結果。</summary>
    public enum ClaimResult
    {
        /// <summary>受け取れた</summary>
        Success,
        /// <summary>すでに受け取り済み</summary>
        AlreadyClaimed,
        /// <summary>インベントリに空きが足りない</summary>
        InventoryFull,
        /// <summary>配布行かインベントリが壊れている・セーブが未ロード</summary>
        Unavailable,
    }

    /// <summary>
    /// 指定の配布を受け取り済みか。セーブが未ロードのときは false（＝未受け取り）を返す。
    /// </summary>
    public static bool IsClaimed(int giftId)
    {
        SaveManager save = SaveManager.Instance;
        return save != null && save.IsGiftClaimed(giftId);
    }

    /// <summary>
    /// まだ受け取っていない配布を、カタログの並び順で返す。
    /// カタログが未設定・行が不正な場合は空のリストを返す。
    /// </summary>
    public static List<GiftCatalogSO.GiftEntry> CollectUnclaimed(GiftCatalogSO catalog)
    {
        var result = new List<GiftCatalogSO.GiftEntry>();
        if (catalog == null || catalog.Entries == null) return result;

        for (int i = 0; i < catalog.Entries.Count; i++)
        {
            GiftCatalogSO.GiftEntry entry = catalog.Entries[i];
            if (entry == null || !entry.IsValid) continue;
            if (IsClaimed(entry.GiftId)) continue;
            result.Add(entry);
        }

        return result;
    }

    /// <summary>
    /// 配布を受け取ってインベントリへ入れる。
    ///
    /// ⚠️ 追加を始める前に空き数をまとめて確かめること。1 個ずつ入れながら判定すると、
    ///    最後の 1 個で上限に当たったときに「半分だけ配られた受け取り済み」になり、
    ///    残りを受け取り直す手段が無くなる。足りなければ 1 個も入れずに
    ///    <see cref="ClaimResult.InventoryFull"/> を返す。
    /// </summary>
    public static ClaimResult TryClaim(GiftCatalogSO.GiftEntry entry, BuildObjectInventory inventory)
    {
        if (entry == null || !entry.IsValid || inventory == null) return ClaimResult.Unavailable;

        SaveManager save = SaveManager.Instance;
        if (save == null) return ClaimResult.Unavailable;

        // ⚠️ マルチプレイのゲスト滞在中は受け取らせないこと。
        //    SaveManager.MarkGiftClaimed はゲスト中の記録を黙って捨てる（ゲストのセーブは
        //    書き出されないため）ので、そのまま通すとアイテムだけ増えて「受け取り済み」が
        //    残らず、ゲストになるたび何度でも同じ配布を受け取れてしまう。
        //    HUD のアイコンは IsGiftHudAllowed が隠すが、あれは1秒ごとの見直しなので、
        //    一覧を開いたまま参加するとこの経路に入れる（参加はシーンを再ロードしない）。
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return ClaimResult.Unavailable;

        if (save.IsGiftClaimed(entry.GiftId)) return ClaimResult.AlreadyClaimed;
        if (inventory.FreeSlotCount < entry.Count) return ClaimResult.InventoryFull;

        for (int i = 0; i < entry.Count; i++)
        {
            if (inventory.TryAdd(entry.Item)) continue;

            // 空き数を確かめた直後なので通らないはずの経路。通ったらインベントリの
            // 上限の数え方が変わっているので、握りつぶさず記録する。
            // ⚠️ ここで受け取り済みの記録を止めないこと。止めると一覧に残り続け、
            //    押すたびに同じ失敗と同じ数の追加を繰り返してインベントリを埋める。
            Debug.LogError(
                $"[GiftService] 空きを確認したのに追加に失敗しました。GiftId={entry.GiftId} " +
                $"（{i + 1}/{entry.Count} 個目・空き={inventory.FreeSlotCount}）");
            break;
        }

        save.MarkGiftClaimed(entry.GiftId);
        return ClaimResult.Success;
    }
}
