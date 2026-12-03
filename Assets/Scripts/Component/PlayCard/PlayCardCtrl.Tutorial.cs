using System;
using UnityEngine;
using SpaceCasino.UI;
using System.Threading;
using Cysharp.Threading.Tasks;

public partial class PlayCardCtrl
{
    bool TutorialCards => TutorialCasino.Owns(this);
    CancellationTokenSource m_TutorialCardsCts;
    CancellationToken TutorialCardToken => m_LocalCardFlowToken.CanBeCanceled ? m_LocalCardFlowToken :
        m_TutorialCardsCts?.Token ?? destroyCancellationToken;

    UniTask TutorialAwait(UniTask task) => task.AttachExternalCancellation(TutorialCardToken);
    UniTask<T> TutorialAwait<T>(UniTask<T> task) => task.AttachExternalCancellation(TutorialCardToken);
    // 既存のDOTween Taskを、キャンセル可能なUniTaskへ変換する。
    UniTask TutorialAwait(System.Threading.Tasks.Task task) => task.AsUniTask().AttachExternalCancellation(TutorialCardToken);
    UniTask<T> TutorialAwait<T>(System.Threading.Tasks.Task<T> task) => task.AsUniTask().AttachExternalCancellation(TutorialCardToken);

    void BeginTutorialCards(TutorialCasinoGame game)
    {
        SetTutorialBaccaratChoices(false);
        m_TutorialCardsCts?.Dispose();
        m_TutorialCardsCts = null;
        TutorialCasino.Begin(this, m_CharaSO, game, ReleaseObject);
        if (TutorialCards) m_TutorialCardsCts = new CancellationTokenSource();
    }

    void CancelTutorialCards()
    {
        m_LocalCardFlowCts?.Cancel();
        SetTutorialBaccaratChoices(false);
        bool refunded = TutorialCasino.Cancel(this);
        m_TutorialCardsCts?.Cancel();
        if (!refunded) return;
        // 中断後の卓内残高の書き戻しでも返金を失わない。
        foreach (var slot in m_PlayerSlots)
            if (slot.isLocalPlayer) slot.chips = m_CharaSO.StarChip;
    }

    void SetTutorialBaccaratChoices(bool limit)
    {
        var baccarat = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard?.BaccaratGroup;
        if (baccarat == null) return;
        if (baccarat.BettingBanker != null) baccarat.BettingBanker.gameObject.SetActive(!limit);
        if (baccarat.BettingTie != null) baccarat.BettingTie.gameObject.SetActive(!limit);
        if (baccarat.PlayerPair != null) baccarat.PlayerPair.gameObject.SetActive(!limit);
        if (baccarat.BakerPair != null) baccarat.BakerPair.gameObject.SetActive(!limit);
    }

    void PrepareTutorialDeck()
    {
        if (!TutorialCards) return;
        int position = 0;
        void Put(Suit suit, Rank rank)
        {
            int found = Array.FindIndex(m_SpawnCards, position, card =>
            {
                var data = CardData.GetOrCreate(card);
                return data.suit == suit && data.rank == rank;
            });
            if (found < 0) throw new InvalidOperationException("初回案内の配札に必要なカードがありません。");
            (m_SpawnCards[position], m_SpawnCards[found]) = (m_SpawnCards[found], m_SpawnCards[position]);
            position++;
        }

        switch (TutorialCasino.Game)
        {
            case TutorialCasinoGame.Poker:
                int npc = 0;
                foreach (var slot in m_PlayerSlots)
                {
                    if (slot.isLocalPlayer) { Put(Suit.Club, Rank.Ace); Put(Suit.Heart, Rank.Ace); }
                    else { Put(Suit.Diamond, (Rank)(2 + npc)); Put(Suit.Club, (Rank)(5 + npc)); npc++; }
                }
                Put(Suit.Spade, Rank.Ace); Put(Suit.Heart, Rank.King); Put(Suit.Diamond, Rank.King);
                Put(Suit.Spade, Rank.Four); Put(Suit.Club, Rank.Nine);
                break;
            case TutorialCasinoGame.Baccarat:
                Put(Suit.Spade, Rank.Ace); Put(Suit.Heart, Rank.King);
                Put(Suit.Diamond, Rank.Eight); Put(Suit.Club, Rank.Seven);
                break;
            case TutorialCasinoGame.Blackjack:
                Put(Suit.Spade, Rank.Eight); Put(Suit.Heart, Rank.Ten);
                Put(Suit.Diamond, Rank.Five); Put(Suit.Club, Rank.Seven); Put(Suit.Heart, Rank.Seven);
                break;
        }
    }

    bool TutorialBlackjackAction(string action)
    {
        if (!TutorialCards) return true;
        return action == (m_BlackjackPlayerCards.Count == 2 ? "Hit" : "Stand");
    }
}
