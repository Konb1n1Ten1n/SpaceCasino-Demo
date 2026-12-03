using System.Collections.Generic;

namespace SpaceCasino.RabbitHomeworld
{
    public enum RabbitHouseProgressAction { ReadDiary, RevealSecret, CollectNormal, CollectSecret }
    public enum RabbitHouseInteractionKind { Diary, Chips, SecretChips, Lamp, Radio, Lid, Drawer, SecretBox }

    public static class RabbitHouseRules
    {
        public const int HouseCount = 6;
        public static bool IsSnagonHouse(int house) => house >= HouseCount && house < 2 * HouseCount;
        public static bool HasSecret(int house) => house == 1 || house == 3 || house == 5 ||
            house == HouseCount || house == HouseCount + 2 || house == HouseCount + 4;
        public static string RewardId(int house, bool secret) =>
            (IsSnagonHouse(house) ? "snagon-shelter-" + (house - HouseCount) : "rabbit-village-" + house) +
            (secret ? "/secret" : "/chips");

        // 保存する値は配置側や呼び出し元が渡す金額を信用せず、ここで決める。
        public static bool TryApply(SaveData data, int house, RabbitHouseProgressAction action, out int reward)
        {
            reward = 0;
            if (data == null || house < 0 || house >= 2 * HouseCount) return false;
            if (action == RabbitHouseProgressAction.ReadDiary)
            {
                data.RabbitHouseReadDiaries ??= new List<int>();
                if (!data.RabbitHouseReadDiaries.Contains(house)) data.RabbitHouseReadDiaries.Add(house);
                return true;
            }
            if (action == RabbitHouseProgressAction.RevealSecret)
            {
                if (!HasSecret(house)) return false;
                data.RabbitHouseRevealedSecrets ??= new List<int>();
                if (!data.RabbitHouseRevealedSecrets.Contains(house)) data.RabbitHouseRevealedSecrets.Add(house);
                return true;
            }
            bool secret = action == RabbitHouseProgressAction.CollectSecret;
            if (action != RabbitHouseProgressAction.CollectNormal && !secret) return false;
            if (!secret && IsSnagonHouse(house)) return false;
            if (secret && (!HasSecret(house) || data.RabbitHouseRevealedSecrets?.Contains(house) != true)) return false;
            string id = RewardId(house, secret);
            data.RabbitHouseClaimedRewards ??= new List<string>();
            if (data.RabbitHouseClaimedRewards.Contains(id)) return false;
            reward = secret ? 20 : 10;
            if (data.StarChip > int.MaxValue - reward) return false;
            int balance = DemoBuild.ClampStarChip(data.StarChip + reward);
            // 上限で受け取れないときは取得済みにせず、その場へ残す。
            if (balance != data.StarChip + reward) return false;
            data.StarChip = balance;
            data.RabbitHouseClaimedRewards.Add(id);
            return true;
        }
    }
}
