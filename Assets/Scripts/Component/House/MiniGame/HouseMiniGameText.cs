using TextImport;

namespace SpaceCasino.House
{
    /// <summary>
    /// 家のミニゲームで共通に使う固定文言。
    ///
    /// ⚠️ CSV（<c>CasinoTextTableSO</c>）と <c>MultilingualText</c> を使っていないのは、
    ///    画面をコードで組み立てて実行時に生成しているため。生成したオブジェクトへ
    ///    MultilingualText を付けても UIcanvasCtrl の手動登録リスト（MultilingualTextList）には
    ///    載らず、言語切替で更新されない。<see cref="Notice.GameNewsUiText"/> と同じ理由・同じ作り。
    ///
    /// ⚠️ ミニゲーム中は設定画面を開けない（ESC はミニゲームの終了に使う）ので、
    ///    遊んでいる最中に言語が変わることはない。文言は画面を開いたときに 1 度引けばよい。
    /// </summary>
    public static class HouseMiniGameText
    {
        /// <summary>
        /// 筐体とゲームの発行元の社名。全言語で綴りを変えない（ブランド名は訳さない）。
        /// ⚠️ 文中で繰り返すときは <see cref="VENDOR_SHORT"/>（OAS）を使う。
        ///    フルネームはメニューの見出し・認定札・貸与の通達だけに置き、そこで略称の正体が分かるようにしてある。
        /// </summary>
        public const string VENDOR = "ORBITAL AMUSEMENT SYSTEMS";
        public const string VENDOR_SHORT = "OAS";

        /// <summary>ゲーム選択メニューの見出し。</summary>
        public static string SelectGame(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "GAME SELECT",
            LocalizationLanguage.CN => "选择游戏",
            LocalizationLanguage.RU => "ВЫБОР ИГРЫ",
            LocalizationLanguage.KO => "게임 선택",
            _                       => "ゲームをえらぶ",
        };

        /// <summary>ゲーム選択メニューの操作案内。</summary>
        public static string SelectHint(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "SELECT AND CONFIRM  /  ESC TO CLOSE",
            LocalizationLanguage.CN => "选择后确认  /  按 ESC 关闭",
            LocalizationLanguage.RU => "ВЫБЕРИТЕ И ПОДТВЕРДИТЕ  /  ESC — ЗАКРЫТЬ",
            LocalizationLanguage.KO => "선택 후 결정  /  ESC로 닫기",
            _                       => "えらんで決定  /  ESC で閉じる",
        };

        /// <summary>搭載ゲームが 1 本も無い筐体のメニューに出す一言。</summary>
        public static string NoGames(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "NO GAMES AVAILABLE",
            LocalizationLanguage.CN => "没有可玩的游戏",
            LocalizationLanguage.RU => "НЕТ ДОСТУПНЫХ ИГР",
            LocalizationLanguage.KO => "플레이할 수 있는 게임이 없습니다",
            _                       => "遊べるゲームがありません",
        };

        /// <summary>
        /// ゲームの中で出す「一覧へ戻る」案内。ESC はゲームを閉じて選択メニューへ戻る
        /// （筐体そのものを閉じるのは、メニューでもう一度 ESC）。
        /// </summary>
        public static string BackToMenuHint(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "ESC to return to the game list",
            LocalizationLanguage.CN => "按 ESC 返回游戏列表",
            LocalizationLanguage.RU => "ESC — к списку игр",
            LocalizationLanguage.KO => "ESC로 게임 목록으로",
            _                       => "ESC でゲーム一覧へもどる",
        };

        /// <summary>「はじめる」。</summary>
        public static string Start(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "START",
            LocalizationLanguage.CN => "开始",
            LocalizationLanguage.RU => "НАЧАТЬ",
            LocalizationLanguage.KO => "시작",
            _                       => "はじめる",
        };

        /// <summary>「やめる」。</summary>
        public static string Quit(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "QUIT",
            LocalizationLanguage.CN => "退出",
            LocalizationLanguage.RU => "ВЫЙТИ",
            LocalizationLanguage.KO => "그만두기",
            _                       => "やめる",
        };

        /// <summary>「もういちど」。</summary>
        public static string PlayAgain(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "PLAY AGAIN",
            LocalizationLanguage.CN => "再来一次",
            LocalizationLanguage.RU => "ЕЩЁ РАЗ",
            LocalizationLanguage.KO => "다시 하기",
            _                       => "もういちど",
        };

        /// <summary>参加者一覧の見出し。</summary>
        public static string Players(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "PLAYERS",
            LocalizationLanguage.CN => "参与者",
            LocalizationLanguage.RU => "УЧАСТНИКИ",
            LocalizationLanguage.KO => "참가자",
            _                       => "参加者",
        };

        /// <summary>ゲスト側の待機文。</summary>
        public static string WaitingForHost(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Waiting for the host to start...",
            LocalizationLanguage.CN => "等待房主开始……",
            LocalizationLanguage.RU => "Ожидание старта от хоста...",
            LocalizationLanguage.KO => "호스트가 시작하기를 기다리는 중...",
            _                       => "ホストが始めるのを待っています…",
        };

        /// <summary>
        /// 何度か要求しても状態が届かなかったとき。
        /// ⚠️ 「待っています」のまま放置しないこと。通信が切れているのか、ホストがまだ
        ///    何もしていないのかを、遊んでいる側から区別できなくなる。
        /// </summary>
        public static string StateUnavailable(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Could not reach the host. Close and try again.",
            LocalizationLanguage.CN => "无法与房主通信。请关闭后重试。",
            LocalizationLanguage.RU => "Нет связи с хостом. Закройте и попробуйте снова.",
            LocalizationLanguage.KO => "호스트와 통신할 수 없습니다. 닫고 다시 시도하세요.",
            _                       => "ホストと通信できませんでした。閉じてやり直してください",
        };

        /// <summary>他の参加者のコマンド待ち。</summary>
        public static string WaitingForPlayers(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Waiting for the others...",
            LocalizationLanguage.CN => "等待其他人……",
            LocalizationLanguage.RU => "Ожидание остальных...",
            LocalizationLanguage.KO => "다른 참가자를 기다리는 중...",
            _                       => "ほかの参加者を待っています…",
        };

        /// <summary>「スコア」。</summary>
        public static string Score(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "SCORE",
            LocalizationLanguage.CN => "得分",
            LocalizationLanguage.RU => "ОЧКИ",
            LocalizationLanguage.KO => "점수",
            _                       => "スコア",
        };

        /// <summary>「ハイスコア」。</summary>
        public static string BestScore(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "BEST",
            LocalizationLanguage.CN => "最高分",
            LocalizationLanguage.RU => "РЕКОРД",
            LocalizationLanguage.KO => "최고 점수",
            _                       => "ハイスコア",
        };

        /// <summary>ハイスコアを更新したときの一言。</summary>
        public static string NewRecord(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "NEW RECORD!",
            LocalizationLanguage.CN => "新纪录！",
            LocalizationLanguage.RU => "НОВЫЙ РЕКОРД!",
            LocalizationLanguage.KO => "신기록!",
            _                       => "新記録！",
        };

        /// <summary>トロフィー獲得。{0} にトロフィー名が入る。</summary>
        public static string TrophyObtainedFormat(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Obtained the trophy \"{0}\"",
            LocalizationLanguage.CN => "获得了奖杯「{0}」",
            LocalizationLanguage.RU => "Получен трофей «{0}»",
            LocalizationLanguage.KO => "트로피 '{0}'을(를) 획득했다",
            _                       => "トロフィー「{0}」を手に入れた",
        };

        /// <summary>インベントリが満杯でトロフィーを渡せなかったとき。</summary>
        public static string TrophyInventoryFull(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "The inventory is full, so the trophy could not be stored.",
            LocalizationLanguage.CN => "背包已满，无法收下奖杯。",
            LocalizationLanguage.RU => "Инвентарь полон — трофей не получен.",
            LocalizationLanguage.KO => "인벤토리가 가득 차 트로피를 받지 못했다.",
            _                       => "インベントリに空きがなく、トロフィーを受け取れませんでした",
        };

        /// <summary>ゲスト参加中は記録が残らないことの断り書き。</summary>
        public static string GuestNoRecord(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Records are not kept while you are visiting as a guest.",
            LocalizationLanguage.CN => "以访客身份游玩时不会保存记录。",
            LocalizationLanguage.RU => "В гостях результаты не сохраняются.",
            LocalizationLanguage.KO => "게스트로 참가하는 동안에는 기록이 남지 않습니다.",
            _                       => "ゲストで参加しているあいだは記録が残りません",
        };

        // ⚠️ 旧「ESC で閉じる」（CloseHint）は削除した。ゲーム中の ESC は筐体を閉じるのではなく
        //    ゲーム一覧へ戻るので、案内は BackToMenuHint を使う。筐体を閉じる案内は
        //    メニュー側の SelectHint に含まれている。
    }
}
