using System;
using System.Collections.Generic;
using TextImport;
using UnityEngine;

/// <summary>
/// 配布イベントのカタログ。HUD の配布アイコンから開く一覧の内容はここが権威。
///
/// 配布物を増やすときはこのアセットに行を足すだけでよい。受け取り済みかどうかは
/// <see cref="SaveData.ClaimedGiftIds"/> に <see cref="GiftEntry.GiftId"/> で記録されるため、
/// <b>一度でも配布した行の GiftId は絶対に変えない・使い回さないこと。</b>
/// 変えると、受け取り済みのプレイヤーにもう一度同じ物が配られる（または別の物が
/// 受け取り済み扱いになって永久に受け取れなくなる）。
/// </summary>
[CreateAssetMenu(fileName = "GiftCatalog", menuName = "Inventory Data/GiftCatalog")]
public class GiftCatalogSO : ScriptableObject
{
    /// <summary>配布1件。</summary>
    [Serializable]
    public class GiftEntry
    {
        [Tooltip("配布ID。1以上・カタログ内で一意。セーブに書かれるので後から変更しないこと")]
        public int GiftId;

        [Tooltip("配布する建築オブジェクト")]
        public BuildObjectData Item;

        [Tooltip("配布個数。インベントリの空きがこの数に満たないときは受け取れない")]
        [Min(1)] public int Count = 1;

        [Tooltip("一覧に出す見出し。未設定なら建築オブジェクトの名前を使う")]
        public TextDataSO TitleText;

        [Tooltip("一覧に出す説明。未設定なら建築オブジェクトの説明を使う")]
        public TextDataSO DescriptionText;

        /// <summary>この行が配布として成立しているか（ID と中身が埋まっているか）。</summary>
        public bool IsValid => GiftId > 0 && Item != null && Count >= 1;
    }

    [Tooltip("配布する内容。上から順に一覧へ並ぶ")]
    public List<GiftEntry> Entries = new List<GiftEntry>();

    /// <summary>
    /// GiftId から行を引く。見つからなければ null。
    /// </summary>
    public GiftEntry FindById(int giftId)
    {
        if (Entries == null) return null;
        for (int i = 0; i < Entries.Count; i++)
        {
            GiftEntry entry = Entries[i];
            if (entry != null && entry.GiftId == giftId) return entry;
        }
        return null;
    }

#if UNITY_EDITOR
    /// <summary>
    /// ID の重複と未設定を編集中に見つける。実行時の挙動には影響しない。
    /// ⚠️ 重複を放置すると、片方を受け取っただけでもう片方も受け取り済みになる。
    /// </summary>
    private void OnValidate()
    {
        if (Entries == null) return;

        var seen = new HashSet<int>();
        for (int i = 0; i < Entries.Count; i++)
        {
            GiftEntry entry = Entries[i];
            if (entry == null) continue;

            if (entry.GiftId <= 0)
            {
                Debug.LogWarning($"[GiftCatalogSO] {name} の {i} 番目の配布に GiftId が設定されていません（1以上が必要）。", this);
                continue;
            }

            if (!seen.Add(entry.GiftId))
                Debug.LogWarning($"[GiftCatalogSO] {name} で GiftId={entry.GiftId} が重複しています。", this);

            if (entry.Item == null)
                Debug.LogWarning($"[GiftCatalogSO] {name} の GiftId={entry.GiftId} に建築オブジェクトが設定されていません。", this);
        }
    }
#endif
}
