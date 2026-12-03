using System;
using SpaceCasino.Casino.Result;
using SpaceCasino.UI;
using TextImport;
using UnityEngine;
using System.Threading;
using Cysharp.Threading.Tasks;

public partial class UIcanvasCtrl
{
    CasinoRoundResultView m_RoundResultView;
    UnityEngine.Object m_RoundResultOwner;
    CasinoRoundResult m_RoundResult;
    CancellationTokenSource m_RoundResultVfxCts;
    SlotCtrl m_SlotPresentationOwner;
    public bool HasCasinoRoundResult => m_RoundResultView != null && m_RoundResultView.IsVisible;
    internal CasinoGameKind? GameUiResultKind => HasCasinoRoundResult ? m_RoundResult.Game : (CasinoGameKind?)null;
    public bool IsCasinoResultRevealing => m_RoundResultView != null && m_RoundResultView.IsRevealing;
    public bool CanCasinoSlotBet => m_SlotPresentationOwner != null && m_SlotPresentationOwner.CanGameUiBet;

    public void SetCasinoSlotPresentation(SlotCtrl source, bool active)
    {
        if (active) m_SlotPresentationOwner = source;
        else if (source == m_SlotPresentationOwner) m_SlotPresentationOwner = null;
        InvalidateNavigationTargetCache();
    }

    /// <summary>確定済みの精算を表示する。ここではセーブ・配当・ネットワーク状態を変更しない。</summary>
    public void PresentCasinoRoundResult(UnityEngine.Object source, CasinoRoundResult result,
        Action replay = null, Action leave = null, bool canReplay = true, bool visible = true, bool instant = false)
    {
        if (source == null || !IsCasinoPlaying) return;
        if (m_RoundResultView == null)
        {
            var root = OasGameUiStyle.Rect(transform, "CasinoRoundResult");
            m_RoundResultView = root.gameObject.AddComponent<CasinoRoundResultView>();
            m_RoundResultView.Build(GameUiFont);
        }
        m_RoundResultVfxCts?.Cancel(); m_RoundResultVfxCts?.Dispose(); m_RoundResultVfxCts = null;
        m_RoundResultOwner = source; m_RoundResult = result;
        m_RoundResultView.Show(result, m_CurrentLanguage, BuildCasinoResultDetail(result));
        m_RoundResultView.SetActions(replay, leave, canReplay);
        m_RoundResultView.SetPresentationMode(visible, instant);
        CasinoResultVfxDirector director = CasinoResultVfxDirector.Instance;
        if (visible && result.Game != CasinoGameKind.Slot && director != null)
        {
            m_RoundResultVfxCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
            director.PlayAsync(new CasinoResultContext(result.Outcome, (int)Math.Clamp(result.NetDelta, int.MinValue, int.MaxValue)),
                m_RoundResultView.VfxSurface, m_RoundResultVfxCts.Token).Forget();
        }
        InvalidateNavigationTargetCache();
    }

    public void ClearCasinoRoundResult(UnityEngine.Object source = null)
    {
        // 古い卓の非同期後始末が、新しい卓の結果を消さないよう所有者を照合する。
        if (source != null && source != m_RoundResultOwner) return;
        m_RoundResultVfxCts?.Cancel(); m_RoundResultVfxCts?.Dispose(); m_RoundResultVfxCts = null;
        m_RoundResultView?.Hide(); m_RoundResultOwner = null;
        InvalidateNavigationTargetCache();
    }

    /// <summary>スキップした入力・同じ押下の解放を再戦や賭けの決定へ渡さない。</summary>
    public bool ConsumeCasinoResultCommand() => m_RoundResultView != null && m_RoundResultView.ConsumeCommand();

    internal void RefreshCasinoRoundResult()
    {
        if (!HasCasinoRoundResult) return;
        if (!IsCasinoPlaying || m_RoundResultOwner == null) { ClearCasinoRoundResult(); return; }
        m_RoundResultView.SetFont(GameUiFont);
        m_RoundResultView.SetCopy(m_CurrentLanguage, BuildCasinoResultDetail(m_RoundResult));
        m_RoundResultView.Refresh(new Vector2(Screen.width, Screen.height));
    }

    string ResultCopy(string jp, string en, string cn, string ru, string ko)
        => CasinoRoundResult.Copy(m_CurrentLanguage, jp, en, cn, ru, ko);

    string BuildCasinoResultDetail(CasinoRoundResult result)
    {
        int a = result.PrimaryValue, b = result.SecondaryValue;
        string you = ResultCopy("あなた", "You", "你", "Вы", "나");
        string dealer = ResultCopy("ディーラー", "Dealer", "庄家", "Дилер", "딜러");
        switch (result.Reason)
        {
            case CasinoResultReason.RoulettePocket:
                return ResultCopy($"当選番号 {a}", $"Winning number {a}", $"中奖号码 {a}", $"Выпало число {a}", $"당첨 번호 {a}");
            case CasinoResultReason.SlotLines:
                return a > 0 ? ResultCopy($"{a}ライン成立", $"{a} winning lines", $"{a}条中奖线", $"Выигрышных линий: {a}", $"{a}개 라인 당첨") :
                    ResultCopy("成立したラインはありません", "No winning lines", "没有中奖线", "Нет выигрышных линий", "당첨 라인 없음");
            case CasinoResultReason.PokerFold:
                return result.Outcome == CasinoResultOutcome.Win ?
                    ResultCopy("他の参加者がフォールド", "All other players folded", "其他玩家均弃牌", "Остальные игроки сбросили карты", "다른 참가자가 모두 폴드") :
                    ResultCopy("フォールドで決着", "Hand decided by folds", "弃牌后决出胜负", "Раздача завершена после паса", "폴드로 승부 결정");
            case CasinoResultReason.PokerShowdown:
                string winner = ResultCopy("勝者", "Winner", "赢家", "Победитель", "승자");
                string localHand = b < 0 ? ResultCopy("フォールド", "Folded", "弃牌", "Пас", "폴드") : PokerResultRank(b);
                return $"{winner}: {PokerResultRank(a)}   ·   {you}: {localHand}";
            case CasinoResultReason.BaccaratTotals:
                string totals = ResultCopy($"プレイヤー {a}  対  バンカー {b}", $"Player {a}  vs  Banker {b}", $"闲家 {a}  对  庄家 {b}", $"Игрок {a}  /  Банкир {b}", $"플레이어 {a}  /  뱅커 {b}");
                var breakdown = new System.Collections.Generic.List<string>();
                if (result.WinningBaccaratBets != BaccaratWinningBet.None)
                    breakdown.Add(ResultCopy("的中", "Won", "中奖", "Выигрыш", "당첨") + ": " + BaccaratBetSummary(result.WinningBaccaratBets));
                if (result.PushedBaccaratBets != BaccaratWinningBet.None)
                    breakdown.Add(ResultCopy("本体返金", "Main refund", "主注退回", "Возврат", "본 베팅 환급"));
                if (result.LosingBaccaratBets != BaccaratWinningBet.None)
                    breakdown.Add(ResultCopy("はずれ", "Lost", "未中", "Проигрыш", "미당첨") + ": " + BaccaratBetSummary(result.LosingBaccaratBets));
                return breakdown.Count == 0 ? totals : totals + "\n" + string.Join(" · ", breakdown);
            case CasinoResultReason.BlackjackSurrender:
                return ResultCopy("サレンダー · 賭け額の半分を返却", "Surrender · half the bet returned", "投降 · 返还一半赌注", "Сдача · половина ставки возвращена", "서렌더 · 베팅액 절반 환급");
            case CasinoResultReason.BlackjackSplit:
                return ResultCopy($"2つの手札を精算 · {a} / {b}", $"Two hands settled · {a} / {b}", $"两手牌结算 · {a} / {b}", $"Расчёт двух рук · {a} / {b}", $"두 패 정산 · {a} / {b}");
            case CasinoResultReason.BlackjackTotals:
                return $"{you}: {a}   ·   {dealer}: {b}";
            case CasinoResultReason.ChinchiroHands:
                string local = result.LocalRolled ? FormatChinchiroHand(result.LocalHand) :
                    GetLocalizedCasinoText(m_CasinoTextTable?.ChinchiroResultNoRoll, "ロールなし");
                string parent = ChinchiroDealerLabel;
                string reason = $"{parent}: {FormatChinchiroHand(result.DealerHand)}   ·   {you}: {local}";
                if (result.BetForfeited) reason = GetLocalizedCasinoText(m_CasinoTextTable?.ChinchiroResultBetForfeitedLabel, "ベット没収") + "\n" + reason;
                return reason;
            default: return "";
        }
    }

    string BaccaratBetSummary(BaccaratWinningBet bets)
    {
        // 複数の賭けは種別数にまとめ、決着理由を短く保つ。フラグは精算データに保持する。
        int count = 0;
        for (int flags = (int)bets; flags != 0; flags &= flags - 1) count++;
        return count <= 1 ? BaccaratWinningBetNames(bets) :
            ResultCopy($"{count}種", $"{count} bets", $"{count}种", $"{count} ставки", $"{count}종");
    }

    string BaccaratWinningBetNames(BaccaratWinningBet bets)
    {
        var names = new System.Collections.Generic.List<string>();
        void Add(BaccaratWinningBet flag, string jp, string en, string cn, string ru, string ko)
        { if ((bets & flag) != 0) names.Add(ResultCopy(jp, en, cn, ru, ko)); }
        Add(BaccaratWinningBet.Player, "プレイヤー", "Player", "闲家", "Игрок", "플레이어");
        Add(BaccaratWinningBet.Banker, "バンカー", "Banker", "庄家", "Банкир", "뱅커");
        Add(BaccaratWinningBet.Tie, "タイ", "Tie", "和局", "Ничья", "타이");
        Add(BaccaratWinningBet.PlayerPair, "プレイヤーペア", "Player pair", "闲对", "Пара игрока", "플레이어 페어");
        Add(BaccaratWinningBet.BankerPair, "バンカーペア", "Banker pair", "庄对", "Пара банкира", "뱅커 페어");
        return string.Join(" · ", names);
    }

    string PokerResultRank(int rank)
    {
        string[] jp = { "ハイカード", "ワンペア", "ツーペア", "スリーカード", "ストレート", "フラッシュ", "フルハウス", "フォーカード", "ストレートフラッシュ", "ロイヤルフラッシュ" };
        string[] en = { "High card", "One pair", "Two pair", "Three of a kind", "Straight", "Flush", "Full house", "Four of a kind", "Straight flush", "Royal flush" };
        string[] cn = { "高牌", "一对", "两对", "三条", "顺子", "同花", "葫芦", "四条", "同花顺", "皇家同花顺" };
        string[] ru = { "Старшая карта", "Пара", "Две пары", "Тройка", "Стрит", "Флеш", "Фулл-хаус", "Каре", "Стрит-флеш", "Роял-флеш" };
        string[] ko = { "하이 카드", "원 페어", "투 페어", "트리플", "스트레이트", "플러시", "풀 하우스", "포 카드", "스트레이트 플러시", "로열 플러시" };
        int index = Mathf.Clamp(rank, 0, jp.Length - 1);
        return ResultCopy(jp[index], en[index], cn[index], ru[index], ko[index]);
    }
}
