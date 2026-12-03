using System;
using System.Collections.Generic;

namespace SpaceCasino.House
{
    /// <summary>再描画・準備更新では鳴らさず、実際の決闘の段階遷移だけを音にする。</summary>
    public sealed class DuelCrownSoundCues
    {
        private bool m_Initialized;
        private int m_Revision;
        private DuelCrownPhase m_Phase;
        private readonly List<SeType> m_Cues = new();

        public IReadOnlyList<SeType> Advance(in DuelCrownState state)
        {
            m_Cues.Clear();
            bool changed = m_Initialized && (state.Revision != m_Revision || state.Phase != m_Phase);
            if (changed)
            {
                if (state.Phase == DuelCrownPhase.Selecting)
                    m_Cues.Add(m_Phase == DuelCrownPhase.Lobby ? SeType.ArcadeStart : SeType.PlayCardBlackjackDealCard);
                else if (state.Phase == DuelCrownPhase.Reveal || state.Phase == DuelCrownPhase.Result)
                {
                    if (!state.Forfeit) m_Cues.Add(SeType.PlayCardBlackjackHoleCardReveal);
                    int winner = state.Phase == DuelCrownPhase.Result ? state.Winner : state.RoundWinner;
                    bool final = state.Phase == DuelCrownPhase.Result;
                    // 観戦者には特定の席の勝利を「あなたの勝利」として鳴らさない。
                    m_Cues.Add(winner < 0 || state.Viewer < 0 ? SeType.ArcadeDraw
                        : winner == state.Viewer ? (final ? SeType.ArcadeVictory : SeType.ArcadeRoundWin)
                        : (final ? SeType.ArcadeDefeat : SeType.ArcadeRoundLose));
                }
            }
            m_Initialized = true;
            m_Revision = state.Revision;
            m_Phase = state.Phase;
            return m_Cues;
        }
    }

    /// <summary>表示用スナップショットの変化を判定する。ゲームの計算・通信形式は変更しない。</summary>
    public sealed class GalaxyPioneerSoundCues
    {
        private bool m_Initialized;
        private int m_Phase, m_Floor, m_Turn;
        private long m_Upgrades;
        private PioneerLogEntry[] m_Log = Array.Empty<PioneerLogEntry>();
        private readonly List<SeType> m_Cues = new();

        public IReadOnlyList<SeType> Advance(in GalaxyPioneerState state)
        {
            m_Cues.Clear();
            long upgrades = 0;
            if (state.MemberUpgradeStacks != null)
                foreach (int stack in state.MemberUpgradeStacks) upgrades += stack;
            PioneerLogEntry[] log = state.Log ?? Array.Empty<PioneerLogEntry>();
            var phase = (PioneerPhase)state.Phase;
            if (m_Initialized)
            {
                if (phase == PioneerPhase.Recruiting) { }
                else if (phase == PioneerPhase.Result)
                {
                    if (m_Phase != state.Phase) m_Cues.Add(state.Cleared ? SeType.ArcadeVictory : SeType.ArcadeDefeat);
                }
                else if (m_Phase == (int)PioneerPhase.Recruiting || state.Floor > m_Floor)
                    m_Cues.Add(SeType.ArcadeStart);
                else if (upgrades > m_Upgrades)
                    m_Cues.Add(SeType.ArcadeUpgrade);
                else if (state.Turn != m_Turn || state.Phase != m_Phase)
                {
                    int start = FindOverlap(m_Log, log);
                    // ログが一周すべて同じ内容でも、新しいターンなら新しい行動である。
                    if (start == log.Length && state.Turn != m_Turn) start = 0;
                    SeType action = SeType.None;
                    bool damage = false;
                    for (int i = start; i < log.Length; i++)
                    {
                        switch ((PioneerLogCode)log[i].Code)
                        {
                            case PioneerLogCode.MemberAttack:
                            case PioneerLogCode.MemberSkillFailed:
                                if (action == SeType.None) action = SeType.ArcadeAttack;
                                break;
                            case PioneerLogCode.MemberSkill: action = SeType.ArcadeSkill; break;
                            case PioneerLogCode.MemberGuard:
                                if (action == SeType.None) action = SeType.ArcadeGuard;
                                break;
                            case PioneerLogCode.MemberRest:
                            case PioneerLogCode.MemberRevive: action = SeType.ArcadeHeal; break;
                            case PioneerLogCode.EnemyAttack:
                            case PioneerLogCode.EnemyHeavy:
                            case PioneerLogCode.EnemySweep:
                            case PioneerLogCode.EnemyBurst:
                            case PioneerLogCode.EnemyReflect: damage = true; break;
                        }
                    }
                    if (action != SeType.None) m_Cues.Add(action);
                    if (damage) m_Cues.Add(SeType.ArcadeDamage);
                    if ((phase == PioneerPhase.Upgrading || phase == PioneerPhase.Deciding)
                        && m_Phase == (int)PioneerPhase.Battle) m_Cues.Add(SeType.ArcadeRoundWin);
                }
            }
            m_Initialized = true;
            m_Phase = state.Phase; m_Floor = state.Floor; m_Turn = state.Turn; m_Upgrades = upgrades;
            m_Log = (PioneerLogEntry[])log.Clone();
            return m_Cues;
        }

        private static int FindOverlap(PioneerLogEntry[] previous, PioneerLogEntry[] current)
        {
            for (int length = Math.Min(previous.Length, current.Length); length > 0; length--)
            {
                bool matches = true;
                for (int i = 0; i < length; i++)
                {
                    PioneerLogEntry a = previous[previous.Length - length + i], b = current[i];
                    if (a.Code != b.Code || a.MemberIndex != b.MemberIndex || a.TargetMember != b.TargetMember
                        || a.EnemyKind != b.EnemyKind || a.Amount != b.Amount) { matches = false; break; }
                }
                if (matches) return length;
            }
            return 0;
        }
    }
}
