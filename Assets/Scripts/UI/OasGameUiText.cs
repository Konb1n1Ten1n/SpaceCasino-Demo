using TextImport;

namespace SpaceCasino.UI
{
    /// <summary>生成UIの短い案内。停止中プレビューも同じ文言を使用する。</summary>
    public static class OasGameUiText
    {
        static string Pick(LocalizationLanguage language, string jp, string en, string cn, string ru, string ko)
            => language switch { LocalizationLanguage.EN => en, LocalizationLanguage.CN => cn,
                LocalizationLanguage.RU => ru, LocalizationLanguage.KO => ko, _ => jp };

        public static string RadialTitle(LocalizationLanguage language) => Pick(language,
            "何をしますか？", "Choose an action", "选择操作", "Выберите действие", "무엇을 할까요?");
        public static string NextObjective(LocalizationLanguage language) => Pick(language,
            "次の目標", "Next objective", "下一个目标", "Следующая цель", "다음 목표");
        public static string RadialDirection(LocalizationLanguage language) => Pick(language,
            "方向を選択", "Choose a direction", "选择方向", "Выберите направление", "방향 선택");
        public static string HostOnly(LocalizationLanguage language) => Pick(language,
            "ホスト専用", "Host only", "仅限房主", "Только для хозяина", "호스트 전용");
        public static string[] ToolLabels(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => new[] { "Shop", "Staff", "Build", "Travel" },
            LocalizationLanguage.CN => new[] { "商店", "员工", "建造", "星球移动" },
            LocalizationLanguage.RU => new[] { "Магазин", "Персонал", "Строить", "Перелёт" },
            LocalizationLanguage.KO => new[] { "상점", "직원", "건축", "행성 이동" },
            _ => new[] { "ショップ", "スタッフ", "建築", "惑星移動" },
        };
        public static string RadialHints(LocalizationLanguage language) => Pick(language,
            "方向を選択    開く操作を離して決定    キャンセルで閉じる",
            "Choose a direction    Release to confirm    Cancel to close",
            "选择方向    松开确认    取消关闭",
            "Выберите направление    Отпустите для выбора    Отмена — закрыть",
            "방향 선택    놓아서 결정    취소로 닫기");
        public static string RadialPurpose(LocalizationLanguage language, int kind)
        {
            string[][] lines = {
                new[] { "商品を選んで購入", "Choose and buy an item", "选择并购买商品", "Выбор и покупка товаров", "상품 선택 및 구매" },
                new[] { "スタッフの状態とシフトを管理", "Manage staff and shifts", "管理员工状态和排班", "Персонал и смены", "직원 상태 및 근무 관리" },
                new[] { "所持品を配置・移動・回収", "Place, move or collect objects", "放置、移动或回收物品", "Размещение и сбор объектов", "물건 배치 · 이동 · 회수" },
                new[] { "ホームとカジノの間を移動", "Travel between home and casino", "往返家园与赌场", "Перелёт между домом и казино", "홈과 카지노 사이 이동" },
                new[] { "惑星を見る視点を切り替える", "Switch the planet camera", "切换星球视角", "Смена вида планеты", "행성 시점 전환" },
                new[] { "参加者の確認・招待・離脱", "Members, invites and leaving", "查看成员、邀请或离开", "Участники, приглашения и выход", "참가자 확인 · 초대 · 나가기" },
            };
            int index = kind >= 0 && kind < lines.Length ? kind : 0;
            string[] line = lines[index];
            return Pick(language, line[0], line[1], line[2], line[3], line[4]);
        }

        /// <summary>旧卓UIの固定ラベルだけを翻訳し、数値・進行中の本文はそのまま表示する。</summary>
        public static string CasinoBalanceCaption(LocalizationLanguage language)
            => Pick(language, "所持チップ", "Your chips", "持有筹码", "Ваши фишки", "보유 칩");

        public static string CasinoBetCaption(LocalizationLanguage language)
            => Pick(language, "賭け額", "Bet", "赌注", "Ставка", "베팅액");

        public static string CasinoStopCaption(LocalizationLanguage language)
            => Pick(language, "停止", "Stop", "停止", "Стоп", "정지");

        public static string CasinoOpponentCaption(LocalizationLanguage language)
            => Pick(language, "対戦相手", "Opponent", "对手", "Соперник", "상대");

        public static string CasinoPlayersCaption(LocalizationLanguage language)
            => Pick(language, "参加人数", "Players", "人数", "Игроки", "참가 인원");

        public static string CasinoNextCaption(LocalizationLanguage language)
            => Pick(language, "次", "Next", "下一阶段", "Далее", "다음");

        public static string CasinoDisplayCopy(string value, LocalizationLanguage language)
        {
            if (string.IsNullOrEmpty(value)) return value;
            string[] lines = value.Replace("\r", "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
                lines[i] = lines[i].Trim().ToUpperInvariant() switch
                {
                    "POKER" => Pick(language, "ポーカー", "Poker", "扑克", "Покер", "포커"),
                    "BACCARAT" => Pick(language, "バカラ", "Baccarat", "百家乐", "Баккара", "바카라"),
                    "BLACKJACK" => Pick(language, "ブラックジャック", "Blackjack", "二十一点", "Блэкджек", "블랙잭"),
                    "END" => Pick(language, "離席する", "Leave table", "离桌", "Покинуть стол", "자리 떠나기"),
                    "終了" => Pick(language, "離席する", "Leave table", "离桌", "Покинуть стол", "자리 떠나기"),
                    "BANKERWIN" => Pick(language, "バンカーの勝ち", "Banker wins", "庄家胜", "Банкир победил", "뱅커 승리"),
                    "PLAYERWIN" => Pick(language, "プレイヤーの勝ち", "Player wins", "闲家胜", "Игрок победил", "플레이어 승리"),
                    "WIN" => Pick(language, "勝利", "Win", "胜利", "Победа", "승리"),
                    "LOSE" => Pick(language, "敗北", "Lose", "失败", "Поражение", "패배"),
                    "PREFLOP" => Pick(language, "プリフロップ", "Preflop", "翻牌前", "Префлоп", "프리플롭"),
                    "FLOP" => Pick(language, "フロップ", "Flop", "翻牌", "Флоп", "플롭"),
                    "TURN" => Pick(language, "ターン", "Turn", "转牌", "Тёрн", "턴"),
                    "RIVER" => Pick(language, "リバー", "River", "河牌", "Ривер", "리버"),
                    "SHOWDOWN" => Pick(language, "ショーダウン", "Showdown", "摊牌", "Вскрытие", "쇼다운"),
                    "NEXT" => Pick(language, "次へ", "Next", "继续", "Далее", "다음"),
                    "DECISION" or "CONFIRMED" => Pick(language, "決定", "Confirm", "确认", "Подтвердить", "결정"),
                    "B" => Pick(language, "中止", "Cancel", "取消", "Отмена", "취소"),
                    "<" => Pick(language, "消す", "Delete", "删除", "Стереть", "삭제"),
                    "FOLD" => Pick(language, "フォールド", "Fold", "弃牌", "Пас", "폴드"),
                    "CHECK" => Pick(language, "チェック", "Check", "过牌", "Чек", "체크"),
                    "BET" => Pick(language, "ベット", "Bet", "下注", "Ставка", "베팅"),
                    "CALL" => Pick(language, "コール", "Call", "跟注", "Колл", "콜"),
                    "RAISE" => Pick(language, "レイズ", "Raise", "加注", "Рейз", "레이즈"),
                    "POT" => Pick(language, "ポット", "Pot", "底池", "Банк", "팟"),
                    "PLAYER" => Pick(language, "プレイヤー", "Player", "闲家", "Игрок", "플레이어"),
                    "BANKER" => Pick(language, "バンカー", "Banker", "庄家", "Банкир", "뱅커"),
                    "TIE" => Pick(language, "引き分け", "Tie", "和局", "Ничья", "무승부"),
                    "PLAYERPAIR" => Pick(language, "プレイヤーペア", "Player pair", "闲对", "Пара игрока", "플레이어 페어"),
                    "BAKERPAIR" or "BANKERPAIR" => Pick(language, "バンカーペア", "Banker pair", "庄对", "Пара банкира", "뱅커 페어"),
                    "HIT" => Pick(language, "ヒット", "Hit", "要牌", "Ещё карту", "히트"),
                    "STAND" => Pick(language, "スタンド", "Stand", "停牌", "Хватит", "스탠드"),
                    "DOUBLE" => Pick(language, "ダブル", "Double", "加倍", "Удвоить", "더블"),
                    "SPLIT" => Pick(language, "スプリット", "Split", "分牌", "Разделить", "스플릿"),
                    "SURRENDER" => Pick(language, "サレンダー", "Surrender", "投降", "Сдаться", "서렌더"),
                    "YES" => Pick(language, "はい", "Yes", "是", "Да", "예"),
                    "NO" => Pick(language, "いいえ", "No", "否", "Нет", "아니요"),
                    "DEALERHANDVALUE" => Pick(language, "ディーラー", "Dealer", "庄家", "Дилер", "딜러"),
                    "DEALER" => Pick(language, "ディーラー", "Dealer", "庄家", "Дилер", "딜러"),
                    "PLAYERHANDVALUE" => Pick(language, "あなたの手札", "Your hand", "你的手牌", "Ваша рука", "내 패"),
                    "SECONDPLAYERHANDVALUE" => Pick(language, "もう一方の手札", "Other hand", "另一手牌", "Вторая рука", "다른 패"),
                    "PLACE YOUR BET" => Pick(language, "賭ける", "Place bet", "下注", "Сделать ставку", "베팅하기"),
                    "READY" => Pick(language, "準備完了", "Ready", "准备就绪", "Готов", "준비 완료"),
                    "SPIN THE WHEEL" => Pick(language, "ルーレットを回す", "Spin wheel", "转动轮盘", "Крутить рулетку", "룰렛 돌리기"),
                    _ => lines[i]
                };
            return string.Join("\n", lines);
        }
    }
}
