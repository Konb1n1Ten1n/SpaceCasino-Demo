using System;
using System.Collections.Generic;

namespace SpaceCasino.House
{
    /// <summary>
    /// DuelKingdom の現行ルールを筐体用に実装した対戦本体。Unity・通信・表示には依存しない。
    /// 参照: TatApp-Games/DuelKingdom 8c65f07f、BoardState.cs。
    /// 選択の待ち合わせと情報の秘匿もここで行い、CPUと対人戦で同じ規則を使う。
    /// </summary>
    public sealed class DuelCrownBattle
    {
        private sealed class Seat
        {
            public ulong Id;
            public string Name;
            public bool Present, Cpu, Ready, Doctor;
            public int Sage, Score, Selected = -1, Forced = -1, Option = -1, Discards;
            public readonly int[] Hand = new int[3];
            public readonly List<int> Deck = new();
        }

        private readonly Seat[] m_Seats = { new Seat(), new Seat() };
        private readonly Random m_Random;
        private readonly int[] m_LastCards = new int[2];
        private readonly int[] m_LastPowers = new int[2];
        private int m_RoundWinner = -1;
        private int m_Winner = -1;
        private bool m_Forfeit;
        public DuelCrownPhase Phase { get; private set; }
        public int Revision { get; private set; } = 1;
        public int Round { get; private set; }
        public bool OpenHands { get; private set; } = true;

        public DuelCrownBattle(int seed) => m_Random = new Random(seed);

        public int FindPlayer(ulong id)
        {
            for (int i = 0; i < 2; i++)
                if (m_Seats[i].Present && !m_Seats[i].Cpu && m_Seats[i].Id == id) return i;
            return -1;
        }

        public bool Join(ulong id, string name)
        {
            if (FindPlayer(id) >= 0) return true;
            if (Phase != DuelCrownPhase.Lobby) return false;
            for (int i = 0; i < 2; i++)
            {
                if (m_Seats[i].Present) continue;
                m_Seats[i] = new Seat { Id = id, Name = CleanName(name), Present = true };
                return true;
            }
            return false;
        }

        public void AddCpu()
        {
            if (Phase == DuelCrownPhase.Lobby && m_Seats[0].Present && !m_Seats[1].Present)
                m_Seats[1] = new Seat { Name = "CPU", Present = true, Cpu = true, Ready = true };
        }

        public bool Leave(ulong id)
        {
            int p = FindPlayer(id);
            if (p < 0) return false;
            m_Seats[p].Present = false;
            if (Phase != DuelCrownPhase.Lobby && Phase != DuelCrownPhase.Result)
            {
                m_Forfeit = true;
                m_Winner = 1 - p;
                SetPhase(DuelCrownPhase.Result);
            }
            if (!m_Seats[0].Present && (!m_Seats[1].Present || m_Seats[1].Cpu)) ResetLobby();
            return true;
        }

        /// <summary>同じ段階の同時選択は受理するが、前の段階の遅延・重複入力は受理しない。</summary>
        public bool Submit(ulong id, int revision, DuelCrownAction action, int target = -1)
        {
            int p = FindPlayer(id);
            if (p < 0 || revision != Revision) return false;
            return SubmitSeat(p, action, target);
        }

        private bool SubmitSeat(int p, DuelCrownAction action, int target)
        {
            Seat seat = m_Seats[p];
            switch (action)
            {
                case DuelCrownAction.ToggleOpen:
                    if (Phase != DuelCrownPhase.Lobby || p != FirstPresent()) return false;
                    OpenHands = !OpenHands;
                    foreach (Seat s in m_Seats) s.Ready = s.Cpu;
                    Revision++;
                    return true;
                case DuelCrownAction.Ready:
                    if (Phase != DuelCrownPhase.Lobby || seat.Ready) return false;
                    seat.Ready = true;
                    if (m_Seats[0].Present && m_Seats[1].Present && m_Seats[0].Ready && m_Seats[1].Ready)
                        StartMatch();
                    return true;
                case DuelCrownAction.Play:
                    if (Phase != DuelCrownPhase.Selecting || seat.Selected >= 0
                        || target < 0 || target >= 3 || seat.Hand[target] == 0
                        || (seat.Forced >= 0 && seat.Forced != target)) return false;
                    seat.Selected = target;
                    seat.Ready = true;
                    if (m_Seats[0].Selected >= 0 && m_Seats[1].Selected >= 0) ResolveRound();
                    return true;
                case DuelCrownAction.Continue:
                    if (Phase != DuelCrownPhase.Reveal || seat.Ready) return false;
                    seat.Ready = true;
                    if (m_Seats[0].Ready && m_Seats[1].Ready) BeginOptions();
                    return true;
                case DuelCrownAction.Choose:
                    if (Phase != DuelCrownPhase.Options || seat.Ready || !Choices(p).Contains(target)) return false;
                    seat.Option = target;
                    seat.Ready = true;
                    if (m_Seats[0].Ready && m_Seats[1].Ready) NextRound();
                    return true;
                case DuelCrownAction.Rematch:
                    if (Phase != DuelCrownPhase.Result) return false;
                    ResetLobby();
                    return true;
                default: return false;
            }
        }

        private int FirstPresent() => m_Seats[0].Present ? 0 : 1;

        private void ResetLobby()
        {
            for (int i = 0; i < 2; i++)
            {
                Seat old = m_Seats[i];
                m_Seats[i] = new Seat { Id = old.Id, Name = old.Name, Present = old.Present,
                    Cpu = old.Cpu, Ready = old.Cpu };
            }
            m_Forfeit = false;
            Round = 0;
            m_Winner = m_RoundWinner = -1;
            Array.Clear(m_LastCards, 0, 2);
            Array.Clear(m_LastPowers, 0, 2);
            SetPhase(DuelCrownPhase.Lobby);
        }

        private void StartMatch()
        {
            foreach (Seat seat in m_Seats)
            {
                var cards = new List<int>();
                for (int c = 1; c <= 11; c++) cards.Add(c);
                for (int i = cards.Count - 1; i > 0; i--)
                {
                    int j = m_Random.Next(i + 1);
                    (cards[i], cards[j]) = (cards[j], cards[i]);
                }
                cards.CopyTo(0, seat.Hand, 0, 3);
                seat.Deck.Clear();
                seat.Deck.AddRange(cards.GetRange(3, 8));
                seat.Score = seat.Sage = seat.Discards = 0;
                seat.Selected = seat.Forced = seat.Option = -1;
                seat.Doctor = seat.Ready = false;
            }
            Round = 1;
            SetPhase(DuelCrownPhase.Selecting);
        }

        /// <summary>効果の優先順は奴隷、女王、国王、平民、数値補正、魔女。</summary>
        public static int Compare(int a, int b, int powerA, int powerB)
        {
            if (a == 1 && b >= 10) return 0;
            if (b == 1 && a >= 10) return 1;
            if (a == 11 || b == 11 || (a == 10 && b == 10)) return -1;
            if (a == 10) return 0;
            if (b == 10) return 1;
            if (a == 2 && b >= 7 && b <= 9) return 0;
            if (b == 2 && a >= 7 && a <= 9) return 1;
            if (a == 5 || b == 5) (powerA, powerB) = (powerB, powerA);
            return powerA == powerB ? -1 : powerA > powerB ? 0 : 1;
        }

        private int Power(int p, int card)
        {
            Seat s = m_Seats[p];
            if (card <= 0 || card >= 10) return card;
            return card + (s.Doctor ? 2 : 0) + (card == 6 ? s.Sage : 0)
                + (card == 7 && s.Score < m_Seats[1 - p].Score ? 3 : 0);
        }

        private void ResolveRound()
        {
            for (int p = 0; p < 2; p++)
            {
                Seat s = m_Seats[p];
                m_LastCards[p] = s.Hand[s.Selected];
                m_LastPowers[p] = Power(p, m_LastCards[p]);
                s.Discards |= 1 << m_LastCards[p];
                s.Ready = false;
            }
            int a = m_LastCards[0], b = m_LastCards[1];
            m_RoundWinner = Compare(a, b, m_LastPowers[0], m_LastPowers[1]);
            bool assassination = (a == 1 && b >= 10) || (b == 1 && a >= 10);
            if (assassination)
            {
                m_Seats[m_RoundWinner].Score++;
                m_Seats[1 - m_RoundWinner].Score--;
            }
            else if (a == 11 || b == 11)
            {
                if (a == 11) m_Seats[1].Score--;
                if (b == 11) m_Seats[0].Score--;
            }
            else if (m_RoundWinner >= 0)
                m_Seats[m_RoundWinner].Score += m_LastCards[m_RoundWinner] == 4 ? 2 : 1;

            foreach (Seat s in m_Seats) s.Score = Math.Max(0, Math.Min(5, s.Score));
            if (Round >= 11 || m_Seats[0].Score >= 5 || m_Seats[1].Score >= 5)
            {
                m_Winner = m_Seats[0].Score == m_Seats[1].Score ? -1 : m_Seats[0].Score > m_Seats[1].Score ? 0 : 1;
                SetPhase(DuelCrownPhase.Result);
            }
            else SetPhase(DuelCrownPhase.Reveal);
        }

        private int OptionKind(int p)
        {
            if (m_LastCards[p] == 8 && m_Seats[p].Deck.Count > 0) return 1;
            if (m_LastCards[p] == 9 && Choices(p).Count > 0) return 2;
            return 0;
        }

        private List<int> Choices(int p)
        {
            var result = new List<int>();
            if (m_LastCards[p] == 8)
                for (int i = 0; i < m_Seats[p].Deck.Count; i++) result.Add(i);
            else if (m_LastCards[p] == 9)
                for (int i = 0; i < 3; i++)
                    if (m_Seats[1 - p].Hand[i] != 0 && m_Seats[1 - p].Selected != i) result.Add(i);
            return result;
        }

        private void BeginOptions()
        {
            for (int p = 0; p < 2; p++)
            {
                m_Seats[p].Option = -1;
                m_Seats[p].Ready = OptionKind(p) == 0;
            }
            if (m_Seats[0].Ready && m_Seats[1].Ready) NextRound();
            else SetPhase(DuelCrownPhase.Options);
        }

        private void NextRound()
        {
            // 全員分の指定をドロー前に確定する。補充カードは教皇の指定対象に含めない。
            for (int p = 0; p < 2; p++) m_Seats[p].Forced = -1;
            for (int p = 0; p < 2; p++)
                if (m_LastCards[p] == 9 && m_Seats[p].Option >= 0)
                    m_Seats[1 - p].Forced = m_Seats[p].Option;
            for (int p = 0; p < 2; p++)
            {
                Seat s = m_Seats[p];
                int empty = s.Selected;
                s.Hand[empty] = 0;
                s.Doctor = m_LastCards[p] == 3;
                if (Array.IndexOf(s.Hand, 6) >= 0) s.Sage++;
                if (s.Deck.Count > 0)
                {
                    int draw = m_LastCards[p] == 8 && s.Option >= 0 ? s.Option : 0;
                    s.Hand[empty] = s.Deck[draw];
                    s.Deck.RemoveAt(draw);
                }
                s.Selected = -1;
                s.Option = -1;
                s.Ready = false;
            }
            Round++;
            SetPhase(DuelCrownPhase.Selecting);
        }

        private void SetPhase(DuelCrownPhase phase) { Phase = phase; Revision++; }

        /// <summary>CPUは相手の確定済み入力を参照しない。非公開では相手の手札も参照しない。</summary>
        public void AdvanceCpu()
        {
            // 公開確認から効果選択へ進んだ場合も、人間の入力が必要になるまでCPUの操作を終える。
            // 受理された操作だけを続けるため、選択済み・人間待ち・終局では止まる。
            bool progressed;
            do
            {
                progressed = false;
                for (int p = 0; p < 2; p++)
                {
                    Seat s = m_Seats[p];
                    if (!s.Cpu || !s.Present || s.Ready) continue;
                    if (Phase == DuelCrownPhase.Selecting) progressed |= SubmitSeat(p, DuelCrownAction.Play, ChoosePlay(p));
                    else if (Phase == DuelCrownPhase.Reveal) progressed |= SubmitSeat(p, DuelCrownAction.Continue, -1);
                    else if (Phase == DuelCrownPhase.Options)
                    {
                        List<int> choices = Choices(p);
                        if (choices.Count > 0) progressed |= SubmitSeat(p, DuelCrownAction.Choose, choices[m_Random.Next(choices.Count)]);
                    }
                }
            } while (progressed);
        }

        private int ChoosePlay(int p)
        {
            Seat s = m_Seats[p], other = m_Seats[1 - p];
            if (s.Forced >= 0) return s.Forced;
            var choices = new List<int>();
            for (int i = 0; i < 3; i++) if (s.Hand[i] != 0) choices.Add(i);
            if (!OpenHands) return choices[m_Random.Next(choices.Count)];
            float best = float.NegativeInfinity;
            int selected = choices[0];
            foreach (int i in choices)
            {
                int card = s.Hand[i];
                float score = (float)m_Random.NextDouble() * 0.05f;
                for (int j = 0; j < 3; j++)
                {
                    int opponent = other.Hand[j];
                    if (opponent == 0 || (other.Forced >= 0 && other.Forced != j)) continue;
                    int result = Compare(card, opponent, Power(p, card), Power(1 - p, opponent));
                    if (result == 0) score += card == 4 ? 2f : 1f;
                    else if (result == 1) score -= opponent == 4 ? 2f : 1f;
                    if (card == 1 && opponent >= 10) score += Math.Min(1, other.Score);
                    if (card == 11 && opponent != 1) score += Math.Min(1, other.Score);
                }
                if (score > best) { best = score; selected = i; }
            }
            return selected;
        }

        public DuelCrownState BuildState(ulong viewer)
        {
            int v = FindPlayer(viewer);
            var state = new DuelCrownState {
                Revision = Revision, Phase = Phase, OpenHands = OpenHands, Round = Round, Viewer = v,
                Names = new string[2], Present = new bool[2], Ready = new bool[2], Scores = new int[2],
                Hands = new int[6], Powers = new int[6], DeckCounts = new int[2], Discards = new int[2],
                Forced = new[] { -1, -1 }, LastCards = (int[])m_LastCards.Clone(), LastPowers = (int[])m_LastPowers.Clone(),
                RoundWinner = m_RoundWinner, Winner = m_Winner, Forfeit = m_Forfeit,
                ChoiceCards = Array.Empty<int>(), ChoiceIndexes = Array.Empty<int>() };
            for (int p = 0; p < 2; p++)
            {
                Seat s = m_Seats[p];
                state.Names[p] = s.Name ?? string.Empty;
                state.Present[p] = s.Present;
                state.Ready[p] = s.Ready;
                state.Scores[p] = s.Score;
                state.DeckCounts[p] = s.Deck.Count;
                state.Discards[p] = s.Discards;
                if (p == v || OpenHands) state.Forced[p] = s.Forced;
                for (int h = 0; h < 3; h++)
                {
                    int card = s.Hand[h];
                    if (Phase != DuelCrownPhase.Selecting && s.Selected == h) card = 0;
                    int shown = card == 0 || p == v || OpenHands ? card : -1;
                    state.Hands[p * 3 + h] = shown;
                    state.Powers[p * 3 + h] = shown > 0 ? Power(p, card) : shown;
                }
            }
            if (v >= 0 && Phase == DuelCrownPhase.Options && !m_Seats[v].Ready)
            {
                state.OptionKind = OptionKind(v);
                state.ChoiceIndexes = Choices(v).ToArray();
                state.ChoiceCards = new int[state.ChoiceIndexes.Length];
                for (int i = 0; i < state.ChoiceCards.Length; i++)
                    state.ChoiceCards[i] = state.OptionKind == 1 ? m_Seats[v].Deck[state.ChoiceIndexes[i]]
                        : OpenHands ? m_Seats[1 - v].Hand[state.ChoiceIndexes[i]] : -1;
            }
            return state;
        }

        private static string CleanName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Player";
            name = name.Replace("\r", " ").Replace("\n", " ").Replace("<", "").Replace(">", "");
            return name.Length <= 24 ? name : name.Substring(0, 24);
        }
    }
}
