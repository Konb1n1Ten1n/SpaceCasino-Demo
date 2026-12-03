using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>
    /// ホーム惑星の緑化段階に到達したときの報酬。
    /// 段階番号は HomePlanetTerrainProfileSO の GrowthThresholds の添字と一致させること。
    /// </summary>
    [CreateAssetMenu(
        fileName = "HomePlanetGrowthReward",
        menuName = "SpaceCasino/HomePlanet/Growth Reward")]
    public sealed class HomePlanetGrowthRewardSO : ScriptableObject
    {
        [System.Serializable]
        public sealed class StageReward
        {
            [Tooltip("この報酬を配る緑化段階の番号（0 始まり）")]
            [Min(0)] public int StageIndex;

            [Tooltip("段階の呼称のフォールバック。CasinoTextTableSO.GrowthStageNameTexts に" +
                     "多言語の呼称が入っていればそちらが優先され、ここの値は使われない。" +
                     "未入力なら既定の呼称を使う")]
            public string StageName;

            [Tooltip("インベントリへ直接入れる建築アイテム。空きが足りない分は価格分のスターチップへ変換する")]
            public List<BuildObjectData> Items = new List<BuildObjectData>();

            [Tooltip("付与するスターチップ")]
            [Min(0)] public int StarChip;
        }

        [Tooltip("段階ごとの報酬。StageIndex が重複していると先に見つかった方が使われる")]
        [SerializeField] private List<StageReward> _rewards = new List<StageReward>();

        [Tooltip("StageName が未入力の段階に使う既定の呼称。添字が段階番号に対応する。" +
                 "これも CasinoTextTableSO.GrowthStageNameTexts が未配線のときだけ画面に出る")]
        [SerializeField] private string[] _defaultStageNames =
        {
            "荒野", "芽吹き", "草原", "森", "緑の星"
        };

        /// <summary>指定した段階の報酬を返す。定義が無ければ null。</summary>
        public StageReward FindReward(int stageIndex)
        {
            for (int i = 0; i < _rewards.Count; i++)
            {
                if (_rewards[i] != null && _rewards[i].StageIndex == stageIndex)
                {
                    return _rewards[i];
                }
            }

            return null;
        }

        /// <summary>段階の呼称を返す。定義が無ければ既定の呼称、それも無ければ空文字。</summary>
        public string ResolveStageName(int stageIndex)
        {
            StageReward reward = FindReward(stageIndex);
            if (reward != null && !string.IsNullOrEmpty(reward.StageName))
            {
                return reward.StageName;
            }

            if (_defaultStageNames != null &&
                stageIndex >= 0 && stageIndex < _defaultStageNames.Length)
            {
                return _defaultStageNames[stageIndex];
            }

            return string.Empty;
        }
    }
}
