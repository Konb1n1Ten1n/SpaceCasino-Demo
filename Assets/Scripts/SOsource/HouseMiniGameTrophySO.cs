using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 家のミニゲームで配るトロフィーの一覧。ミニゲーム 1 本につき 1 枚割り当てる。
///
/// トロフィーは<b>売り物ではない</b>建築オブジェクトとして渡す。中身の <see cref="BuildObjectData"/> には
/// 次を必ず設定すること（ここでは強制できないので、設定漏れは <see cref="Validate"/> が警告する）。
///
/// - <c>PlaceArea = Indoor</c>（家の中にしか飾れない）
/// - <c>ExcludeFromShop = true</c>（ショップの抽選に出さない）
///
/// ⚠️ トロフィーの <see cref="BuildObjectData"/> も、マスタ DB（BuildObjectInventory）から
///    絶対に消さないこと。飾ってある実体はマスタ DB の DataIndex から作り直されるため、
///    消すとセーブに残った配置物が復元できない。
/// </summary>
[CreateAssetMenu(fileName = "HouseMiniGameTrophy", menuName = "Inventory Data/HouseMiniGameTrophySO")]
public class HouseMiniGameTrophySO : ScriptableObject
{
    /// <summary>段階 1 つ分。</summary>
    [Serializable]
    public class Tier
    {
        [Tooltip("セーブに残る一意な番号。⚠️ 一度配ったら変えないこと。" +
                 "変えると受け取り済みの記録が別の段階のものとして読まれ、同じトロフィーが二度出る。" +
                 "ゲームをまたいで重複しない値にすること（例: ゲームID×100＋段階）")]
        public int TrophyId;

        [Tooltip("この点に届いたら配る")]
        public int RequiredScore;

        [Tooltip("配る建築オブジェクト。PlaceArea = Indoor / ExcludeFromShop = true にすること")]
        public BuildObjectData Item;

        public bool IsValid => TrophyId > 0 && RequiredScore > 0 && Item != null;
    }

    [SerializeField, Tooltip("段階。必要点の小さい順に並べておくと読みやすいが、順序は問わない")]
    private List<Tier> m_Tiers = new List<Tier>();

    public IReadOnlyList<Tier> Tiers => m_Tiers;

    /// <summary>
    /// その点数で届いている段階を、必要点の小さい順に返す。
    /// ⚠️ 「一番上の段階だけ」を返さないこと。初回でいきなり金に届いた人が
    ///    銅と銀を永久に取り逃す。
    /// </summary>
    public List<Tier> CollectReached(int score)
    {
        var reached = new List<Tier>();

        for (int i = 0; i < m_Tiers.Count; i++)
        {
            Tier tier = m_Tiers[i];
            if (tier == null || !tier.IsValid) continue;
            if (score < tier.RequiredScore) continue;

            reached.Add(tier);
        }

        reached.Sort((a, b) => a.RequiredScore.CompareTo(b.RequiredScore));
        return reached;
    }

#if UNITY_EDITOR
    /// <summary>
    /// 設定漏れを Editor で知らせる。TrophyId の重複と、置き場所・ショップ除外の設定を見る。
    /// </summary>
    private void OnValidate()
    {
        var seen = new HashSet<int>();

        for (int i = 0; i < m_Tiers.Count; i++)
        {
            Tier tier = m_Tiers[i];
            if (tier == null) continue;

            if (tier.TrophyId > 0 && !seen.Add(tier.TrophyId))
                Debug.LogWarning($"[{name}] TrophyId {tier.TrophyId} が重複しています。", this);

            if (tier.Item == null) continue;

            if (tier.Item.PlaceArea != BuildPlaceArea.Indoor)
            {
                Debug.LogWarning(
                    $"[{name}] トロフィー「{tier.Item.name}」の PlaceArea が Indoor ではありません。" +
                    "家の中専用にする想定です。", this);
            }

            if (!tier.Item.ExcludeFromShop)
            {
                Debug.LogWarning(
                    $"[{name}] トロフィー「{tier.Item.name}」の ExcludeFromShop が false です。" +
                    "ショップの抽選に出てしまいます。", this);
            }
        }
    }
#endif
}
