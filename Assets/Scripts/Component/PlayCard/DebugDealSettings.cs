// デバッグ用カード指定設定（エディター専用）
// PlayCardCtrl がシャッフル後にこのデータを参照してカードを差し替えます。
// 1プレイセッションの開始時に消費され、自動的にクリアされます。

using System;
using System.Collections.Generic;

public enum CasinoDebugSuit
{
    Spade,
    Heart,
    Diamond,
    Club,
    Joker,
}

public enum CasinoDebugRank
{
    Joker = 0,
    Ace   = 1,
    Two   = 2,
    Three = 3,
    Four  = 4,
    Five  = 5,
    Six   = 6,
    Seven = 7,
    Eight = 8,
    Nine  = 9,
    Ten   = 10,
    Jack  = 11,
    Queen = 12,
    King  = 13,
}

[Serializable]
public class CasinoDebugPokerHandEntry
{
    public bool enabled = false;
    public CasinoDebugCardEntry card1 = new CasinoDebugCardEntry();
    public CasinoDebugCardEntry card2 = new CasinoDebugCardEntry();
}

[Serializable]
public class CasinoDebugCardEntry
{
    public bool enabled = false;
    public CasinoDebugSuit suit = CasinoDebugSuit.Spade;
    public CasinoDebugRank rank = CasinoDebugRank.Ace;
}

public static class CasinoDebugDealSettings
{
    public static List<CasinoDebugPokerHandEntry> PokerHands = new List<CasinoDebugPokerHandEntry>();

    public static CasinoDebugCardEntry BaccaratPlayer1   = new CasinoDebugCardEntry();
    public static CasinoDebugCardEntry BaccaratBanker1   = new CasinoDebugCardEntry();
    public static CasinoDebugCardEntry BaccaratPlayer2   = new CasinoDebugCardEntry();
    public static CasinoDebugCardEntry BaccaratBanker2   = new CasinoDebugCardEntry();
    public static CasinoDebugCardEntry BaccaratPlayer3rd = new CasinoDebugCardEntry();
    public static CasinoDebugCardEntry BaccaratBanker3rd = new CasinoDebugCardEntry();

    public static CasinoDebugCardEntry BlackjackNextHit = new CasinoDebugCardEntry();

    // ブラックジャック初期配布（Player1→Dealer1→Player2→Dealer2の順）
    public static CasinoDebugCardEntry BlackjackInitPlayer1 = new CasinoDebugCardEntry();
    public static CasinoDebugCardEntry BlackjackInitDealer1 = new CasinoDebugCardEntry();
    public static CasinoDebugCardEntry BlackjackInitPlayer2 = new CasinoDebugCardEntry();
    public static CasinoDebugCardEntry BlackjackInitDealer2 = new CasinoDebugCardEntry();

    public static void Clear()
    {
        foreach (var h in PokerHands) { h.enabled = false; h.card1.enabled = false; h.card2.enabled = false; }
        BaccaratPlayer1.enabled   = false;
        BaccaratBanker1.enabled   = false;
        BaccaratPlayer2.enabled   = false;
        BaccaratBanker2.enabled   = false;
        BaccaratPlayer3rd.enabled = false;
        BaccaratBanker3rd.enabled = false;
        BlackjackNextHit.enabled     = false;
        BlackjackInitPlayer1.enabled = false;
        BlackjackInitDealer1.enabled = false;
        BlackjackInitPlayer2.enabled = false;
        BlackjackInitDealer2.enabled = false;
    }

    public static void SwapCards(UnityEngine.GameObject[] spawnCards, int targetIndex, int swapWithIndex)
    {
        if (targetIndex < 0 || swapWithIndex < 0) return;
        if (targetIndex == swapWithIndex) return;
        (spawnCards[targetIndex], spawnCards[swapWithIndex]) = (spawnCards[swapWithIndex], spawnCards[targetIndex]);
    }
}