using System;
using System.Collections.Generic;

namespace SpaceCasino.RabbitHomeworld
{
    public enum GamePlanetId { Home = 0, Casino = 1, RabbitHomeworld = 3, SnagonHomeworld = 4 }
    public enum RabbitQuestState { NotAccepted = 0, Accepted = 1, ObjectiveComplete = 2, Reported = 3 }
    public enum RabbitResidentRole { Gardener = 0, LanternMaker = 1, DeliveryMerchant = 2, Traveler = 3 }
    public enum RabbitWorldAction { AcceptQuest, ReportQuest, DeliverSeeds, FindLanternPart, LightWaymark, Recruit }

    /// <summary>保存形式と現地の判定を揃える。時刻・ホストの到達段階は呼び出し元で確定する。</summary>
    public static class RabbitHomeworldRules
    {
        public const int UnlockGrowthStage = 3;
        public const int QuestCount = 3;
        public const int TravelerCount = 2;
        public const long TravelerCooldownSeconds = 60 * 60;
        public static bool CanVisit(int worldMaxGrowthStage, bool isDemo) =>
            !isDemo && worldMaxGrowthStage >= UnlockGrowthStage;

        public static RabbitQuestState GetState(IReadOnlyList<int> states, int questId)
        {
            if (questId < 0 || questId >= QuestCount || states == null || questId >= states.Count)
                return RabbitQuestState.NotAccepted;
            int value = states[questId];
            return value >= 0 && value <= (int)RabbitQuestState.Reported
                ? (RabbitQuestState)value : RabbitQuestState.NotAccepted;
        }

        public static bool CanAdvance(RabbitQuestState current, RabbitQuestState next) =>
            current >= RabbitQuestState.NotAccepted && current < RabbitQuestState.Reported &&
            (int)next == (int)current + 1;

        public static int ShopForProduct(int productId) => productId >= 0 && productId < 9 ? productId / 3 : -1;
        public static bool IsProductUnlocked(int productId, IReadOnlyList<int> states) =>
            ShopForProduct(productId) >= 0 && (productId % 3 != 2 ||
            GetState(states, ShopForProduct(productId)) == RabbitQuestState.Reported);

        public static bool CanRespawn(long availableUnix, long nowUnix) => availableUnix <= nowUnix;
        public static long NextRespawnUnix(long nowUnix) => checked(nowUnix + TravelerCooldownSeconds);
    }
}
