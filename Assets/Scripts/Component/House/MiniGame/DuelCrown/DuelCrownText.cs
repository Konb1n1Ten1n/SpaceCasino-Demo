using TextImport;

namespace SpaceCasino.House
{
    /// <summary>役職と効果を同じ場所に持ち、手札・説明書・結果表示で共用する。</summary>
    public static class DuelCrownText
    {
        public static string Pick(LocalizationLanguage l, string jp, string en, string cn, string ru, string ko)
            => l switch { LocalizationLanguage.JP => jp, LocalizationLanguage.CN => cn,
                LocalizationLanguage.RU => ru, LocalizationLanguage.KO => ko, _ => en };

        public static string Summary(LocalizationLanguage l) => Pick(l, "王冠をめぐるカード決闘 / CPU・2人対戦",
            "A duel for the crown / CPU or 2 players", "王冠卡牌决斗 / 电脑或双人", "Дуэль за корону / ИИ или 2 игрока", "왕관을 건 카드 결투 / CPU·2인 대전");
        public static string Connecting(LocalizationLanguage l) => Pick(l, "ホストに接続中...", "Connecting to host...",
            "正在连接主机...", "Подключение к хосту...", "호스트에 연결 중...");

        public static string CardName(int card, LocalizationLanguage l)
        {
            string[] jp = { "", "奴隷", "平民", "医師", "商人", "魔女", "賢者", "騎士", "貴族", "教皇", "国王", "女王" };
            string[] en = { "", "Slave", "Commoner", "Doctor", "Merchant", "Witch", "Sage", "Knight", "Noble", "Pope", "King", "Queen" };
            string[] cn = { "", "奴隶", "平民", "医师", "商人", "女巫", "贤者", "骑士", "贵族", "教皇", "国王", "女王" };
            string[] ru = { "", "Раб", "Простолюдин", "Лекарь", "Купец", "Ведьма", "Мудрец", "Рыцарь", "Вельможа", "Папа", "Король", "Королева" };
            string[] ko = { "", "노예", "평민", "의사", "상인", "마녀", "현자", "기사", "귀족", "교황", "국왕", "여왕" };
            if (card < 1 || card > 11) return "?";
            return Pick(l, jp[card], en[card], cn[card], ru[card], ko[card]);
        }

        public static string Effect(int card, LocalizationLanguage l) => card switch
        {
            1 => Pick(l, "国王・女王に勝ち、相手の得点を1減らす。", "Defeat King or Queen; they lose 1 point.", "击败国王或女王，并使对方减1分。", "Побеждает короля и королеву. Противник теряет 1 очко.", "국왕·여왕에게 승리하고 상대 점수를 1 깎습니다."),
            2 => Pick(l, "騎士・貴族・教皇に必ず勝つ。", "Always defeat Knight, Noble and Pope.", "必定击败骑士、贵族和教皇。", "Побеждает рыцаря, вельможу и папу.", "기사·귀족·교황에게 반드시 승리합니다."),
            3 => Pick(l, "次のターン、自分の数値が2上がる。", "Your next card gains +2 power.", "下回合自己的数值增加2。", "Следующая карта получает +2 к силе.", "다음 턴에 자신의 수치가 2 증가합니다."),
            4 => Pick(l, "このカードで勝つと2点獲得。", "Win with this card to gain 2 points.", "用此牌获胜可得2分。", "Победа этой картой приносит 2 очка.", "이 카드로 승리하면 2점을 얻습니다."),
            5 => Pick(l, "補正後の数値を相手と入れ替える。", "Swap both powers after bonuses.", "与对手交换加成后的数值。", "Меняет итоговую силу карт местами.", "보정 후의 수치를 상대와 맞바꿉니다."),
            6 => Pick(l, "手札に残してターンを終えるたびに数値+1。", "Gain +1 each turn kept in hand.", "每留在手中一回合，数值增加1。", "За каждый ход в руке получает +1 к силе.", "손에 남긴 채 턴을 마칠 때마다 수치가 1 증가합니다."),
            7 => Pick(l, "得点で負けているとき、数値が3上がる。", "Gain +3 power when behind on points.", "分数落后时，数值增加3。", "При отставании по очкам получает +3 к силе.", "점수가 뒤처져 있으면 수치가 3 증가합니다."),
            8 => Pick(l, "次に補充するカードを山札から選ぶ。", "Choose your next draw from the deck.", "从牌堆中选择下一张补充的牌。", "Позволяет выбрать следующую карту из колоды.", "덱에서 다음에 보충할 카드를 고릅니다."),
            9 => Pick(l, "相手の残りの手札から、次に出す1枚を指定。", "Force a remaining enemy card next turn.", "指定对手剩余手牌中的一张，下回合强制打出。", "Заставляет противника сыграть выбранную карту в следующем ходу.", "상대의 남은 손패 중 다음에 낼 카드 한 장을 지정합니다."),
            10 => Pick(l, "必ず勝つ。ただし奴隷に負け、王・女王とは引き分け。", "Always win, except against Slave, King or Queen.", "必定获胜，但输给奴隶，与国王或女王打平。", "Побеждает всех, кроме раба. С королём и королевой — ничья.", "반드시 승리하지만 노예에게 지고 국왕·여왕과는 비깁니다."),
            11 => Pick(l, "引き分けにし、相手の得点を1減らす。奴隷には負ける。", "Draw and remove 1 enemy point. Lose to Slave.", "打平并使对方减1分，但输给奴隶。", "Ничья; противник теряет 1 очко. Проигрывает рабу.", "비기고 상대 점수를 1 깎습니다. 노예에게는 집니다."),
            _ => string.Empty
        };

        public static string Rule(bool open, LocalizationLanguage l) => open
            ? Pick(l, "手札公開", "Open hands", "公开手牌", "Открытые карты", "손패 공개")
            : Pick(l, "手札非公開", "Hidden hands", "隐藏手牌", "Закрытые карты", "손패 비공개");
    }
}
