using TextImport;

namespace SpaceCasino.Notice
{
    /// <summary>
    /// ニュースUIの固定文言。
    ///
    /// ⚠️ CSV（<c>CasinoTextTableSO</c>）と <c>MultilingualText</c> を使っていないのは、
    ///    見出し行が実行時に複製されるため。複製したオブジェクトへ MultilingualText を付けても
    ///    UIcanvasCtrl の手動登録リスト（MultilingualTextList）には載らず、言語切替で更新されない。
    ///    ここは3語だけなので、表を直接持って言語切替のたびに引き直す。
    /// </summary>
    public static class GameNewsUiText
    {
        /// <summary>パネル見出し。</summary>
        public static string Header(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "■ NEWS",
            LocalizationLanguage.CN => "■ 新闻",
            LocalizationLanguage.RU => "■ НОВОСТИ",
            LocalizationLanguage.KO => "■ 소식",
            _                       => "■ ニュース",
        };

        /// <summary>「すべて既読」ボタン。</summary>
        public static string MarkAllRead(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "MARK ALL READ",
            LocalizationLanguage.CN => "全部已读",
            LocalizationLanguage.RU => "ПРОЧИТАНО",
            LocalizationLanguage.KO => "모두 읽음",
            _                       => "すべて既読",
        };

        /// <summary>詳細ウィンドウの「閉じる」ボタン。</summary>
        public static string Close(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "CLOSE",
            LocalizationLanguage.CN => "关闭",
            LocalizationLanguage.RU => "ЗАКРЫТЬ",
            LocalizationLanguage.KO => "닫기",
            _                       => "閉じる",
        };

        /// <summary>未読バッジ。表記は全言語共通にする（短さと視認性を優先）。</summary>
        public const string NewBadge = "NEW";
    }
}
