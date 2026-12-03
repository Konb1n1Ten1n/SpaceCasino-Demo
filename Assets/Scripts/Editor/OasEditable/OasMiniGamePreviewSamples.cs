using SpaceCasino.House;

namespace SpaceCasino.Editor.OasEditable
{
    /// <summary>表示確認用サンプル。ゲーム本体や保存データには渡さない。</summary>
    public static class OasMiniGamePreviewSamples
    {
        public static GalaxyPioneerState Pioneer(PioneerPhase phase) => new GalaxyPioneerState
        {
            Phase = (int)phase, Floor = 3, Turn = 2, Score = 1250, ReturnScore = 1850, Cleared = true,
            MemberSteamIds = new ulong[] { 1, 2 }, MemberPresent = new[] { true, true },
            MemberNames = new[] { "プレイヤー", "スタッフ" }, MemberHp = new[] { 80, 65 },
            MemberMaxHp = new[] { 100, 100 }, MemberLevel = new[] { 2, 2 }, MemberEnergy = new[] { 3, 2 },
            MemberWeakenTurns = new[] { 0, 0 }, MemberCommands = new[] { -1, -1 },
            MemberCommandTargets = new[] { -1, -1 }, MemberUpgradeOffers = new[] { 0, 1, 2, 3, 4, 5 },
            MemberUpgradeStacks = new int[32], EnemyKinds = new[] { 0, 1 }, EnemyHp = new[] { 70, 45 },
            EnemyMaxHp = new[] { 100, 80 }, EnemyIntents = new[] { 1, 2 }, EnemyIntentValues = new[] { 12, 8 },
            Log = System.Array.Empty<PioneerLogEntry>(),
        };

        public static DuelCrownState Duel(DuelCrownPhase phase) => new DuelCrownState
        {
            Phase = phase, Viewer = 0, Revision = 1, Round = 3, Names = new[] { "プレイヤー", "CPU" },
            Present = new[] { true, true }, Ready = new[] { false, false }, Scores = new[] { 2, 1 },
            Hands = new[] { 1, 7, 10, -1, -1, -1 }, Powers = new[] { 1, 7, 10, -1, -1, -1 },
            DeckCounts = new[] { 6, 6 }, Discards = new[] { 12, 20 }, Forced = new[] { -1, -1 },
            LastCards = phase == DuelCrownPhase.Lobby || phase == DuelCrownPhase.Selecting ? new[] { 0, 0 } : new[] { 7, 3 },
            LastPowers = new[] { 7, 3 }, RoundWinner = 0, Winner = phase == DuelCrownPhase.Result ? 0 : -1,
            OptionKind = phase == DuelCrownPhase.Options ? 2 : 0,
            ChoiceCards = new[] { 2, 8, 9 }, ChoiceIndexes = new[] { 0, 1, 2 },
        };
    }
}
