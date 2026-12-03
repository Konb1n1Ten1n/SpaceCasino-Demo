using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>
    /// 緑化段階の到達報酬を付与する。
    /// 受領済みかどうかは SaveManager が持つ履歴で判定するため、
    /// 段階が下がって上がり直しても二重には配られない。
    /// </summary>
    public static class HomePlanetGrowthRewardGranter
    {
        /// <summary>報酬1件分の表示データ。</summary>
        public readonly struct RewardLine
        {
            /// <summary>建築アイテムのアイコン。スターチップ行など、アイコンが無い場合は null。</summary>
            public readonly Sprite Icon;

            /// <summary>カードに出す文言。</summary>
            public readonly string Label;

            public RewardLine(Sprite icon, string label)
            {
                Icon = icon;
                Label = label;
            }
        }

        /// <summary>付与の結果。テロップの表示に使う。</summary>
        public readonly struct GrantResult
        {
            public readonly bool HasAnything;

            /// <summary>ログ用の1行サマリー。</summary>
            public readonly string Summary;

            /// <summary>テロップに並べるカードの内容。報酬が無いときは空。</summary>
            public readonly IReadOnlyList<RewardLine> Lines;

            public GrantResult(bool hasAnything, string summary, IReadOnlyList<RewardLine> lines)
            {
                HasAnything = hasAnything;
                Summary = summary;
                Lines = lines ?? System.Array.Empty<RewardLine>();
            }
        }

        /// <summary>
        /// 指定した段階の報酬を付与する。
        /// 既に受領済み、または報酬定義が無い場合は何もせず空の結果を返す。
        /// </summary>
        public static GrantResult Grant(
            int stageIndex,
            HomePlanetGrowthRewardSO rewardData,
            BuildObjectInventory inventory,
            CharaSO character)
        {
            var empty = new GrantResult(false, string.Empty, null);

            SaveManager saveManager = SaveManager.Instance;
            if (saveManager == null || rewardData == null) return empty;

            // ⚠️ ゲスト滞在中は配らない。MarkGrowthRewardClaimed がゲストでは記録しないため、
            //    ここを通すと「チップは増えたのに受領記録が残らない」＝自分の惑星へ戻ってから
            //    同じ段階の報酬をもう一度受け取れる状態になる。
            //    （カットシーン再生中に招待を受諾するとこの窓に入る）
            if (SpaceCasino.Network.MultiplayerSession.IsGuest) return empty;

            if (saveManager.HasClaimedGrowthReward(stageIndex)) return empty;

            HomePlanetGrowthRewardSO.StageReward reward = rewardData.FindReward(stageIndex);
            if (reward == null) return empty;

            var lines = new List<string>();
            var rewardLines = new List<RewardLine>();
            int convertedStarChip = 0;

            // アセット名（BOD_Tree_Cone）ではなくプレイヤー向けの表示名を出すための言語。
            // UI が取れないときはアセット名へフォールバックする。
            UIcanvasCtrl uiForLanguage = CameraManager.Instance?.UICanvasCtrl;

            // ── 建築アイテム。インベントリの空きスロットへ入れ、入らない分は価格分のチップへ変換する。
            if (reward.Items != null && inventory != null && inventory.BuildObjList != null)
            {
                for (int i = 0; i < reward.Items.Count; i++)
                {
                    BuildObjectData item = reward.Items[i];
                    if (item == null) continue;

                    int emptySlot = inventory.BuildObjList.IndexOf(null);
                    if (emptySlot >= 0)
                    {
                        inventory.BuildObjList[emptySlot] = item;
                        string displayName = ResolveDisplayName(item, uiForLanguage);
                        lines.Add(displayName);
                        rewardLines.Add(new RewardLine(item.BuildObjIcon, displayName));
                    }
                    else
                    {
                        convertedStarChip += Mathf.Max(0, item.Price);
                    }
                }
            }

            // ── スターチップ
            int totalStarChip = reward.StarChip + convertedStarChip;
            if (totalStarChip > 0 && character != null)
            {
                character.StarChip += totalStarChip;
                lines.Add($"StarChip +{totalStarChip}");
                rewardLines.Add(new RewardLine(null, $"StarChip +{totalStarChip}"));
            }

            saveManager.MarkGrowthRewardClaimed(stageIndex);
            saveManager.MarkDirty();

            if (lines.Count == 0)
            {
                return empty;
            }

            var builder = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                if (i > 0) builder.Append(" / ");
                builder.Append(lines[i]);
            }

            string summary = builder.ToString();
            Debug.Log($"[HomePlanetGrowthRewardGranter] 段階 {stageIndex} の報酬を付与: {summary}"
                      + (convertedStarChip > 0
                          ? $"（インベントリが満杯のため {convertedStarChip} 分をチップへ変換）"
                          : string.Empty));

            return new GrantResult(true, summary, rewardLines);
        }

        /// <summary>
        /// 建築アイテムのプレイヤー向け表示名を返す。
        /// ローカライズ済みの名前が取れないときだけアセット名へフォールバックする。
        /// </summary>
        private static string ResolveDisplayName(BuildObjectData item, UIcanvasCtrl ui)
        {
            if (item.BuildObjNameText == null || ui == null)
            {
                return item.name;
            }

            string localized = item.BuildObjNameText.GetText(ui.CurrentLanguage);
            return string.IsNullOrEmpty(localized) ? item.name : localized;
        }
    }
}
