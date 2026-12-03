using UnityEngine;

namespace SpaceCasino.Casino.Result
{
    /// <summary>カジノ各ゲーム共通のリザルト種別。</summary>
    public enum CasinoResultOutcome
    {
        /// <summary>引き分け。</summary>
        Draw = 0,
        /// <summary>勝ち。</summary>
        Win = 1,
        /// <summary>負け。</summary>
        Lose = 2,
    }

    /// <summary>リザルト演出1回分の入力値。</summary>
    public readonly struct CasinoResultContext
    {
        /// <summary>勝敗種別。</summary>
        public readonly CasinoResultOutcome Outcome;
        /// <summary>収支（プラスが獲得、マイナスが損失）。表示専用で計算には使わない。</summary>
        public readonly int NetDelta;

        public CasinoResultContext(CasinoResultOutcome outcome, int netDelta)
        {
            Outcome = outcome;
            NetDelta = netDelta;
        }

        /// <summary>収支の符号から勝敗を決める。0 は引き分け扱い。</summary>
        public static CasinoResultContext FromNetDelta(int netDelta)
        {
            CasinoResultOutcome outcome = netDelta switch
            {
                > 0 => CasinoResultOutcome.Win,
                < 0 => CasinoResultOutcome.Lose,
                _ => CasinoResultOutcome.Draw,
            };
            return new CasinoResultContext(outcome, netDelta);
        }
    }
}
