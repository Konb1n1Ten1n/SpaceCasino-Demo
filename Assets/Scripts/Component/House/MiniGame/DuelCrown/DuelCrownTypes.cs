using System;

namespace SpaceCasino.House
{
    public enum DuelCrownPhase { Lobby, Selecting, Reveal, Options, Result }
    public enum DuelCrownAction { Play, Choose, Continue, Ready, ToggleOpen, Rematch }

    /// <summary>送信先に見せてよい情報だけを格納する。裏向きは -1、空きは 0。</summary>
    [Serializable]
    public struct DuelCrownState
    {
        public int Revision;
        public DuelCrownPhase Phase;
        public bool OpenHands;
        public int Round;
        public int Viewer;
        public string[] Names;
        public bool[] Present;
        public bool[] Ready;
        public int[] Scores;
        public int[] Hands;
        public int[] Powers;
        public int[] DeckCounts;
        public int[] Discards;
        public int[] Forced;
        public int[] LastCards;
        public int[] LastPowers;
        public int RoundWinner;
        public int Winner;
        public bool Forfeit;
        public int OptionKind;
        public int[] ChoiceCards;
        public int[] ChoiceIndexes;
    }
}
