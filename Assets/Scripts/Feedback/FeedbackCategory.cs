namespace SpaceCasino.Feedback
{
    /// <summary>
    /// フィードバックの種別。
    /// ToWireValue が返す文字列は Worker 側の ALLOWED_CATEGORIES と一致させること。
    /// </summary>
    public enum FeedbackCategory
    {
        Bug = 0,
        Request = 1,
        Impression = 2,
        Other = 3,
    }

    public static class FeedbackCategoryExtensions
    {
        /// <summary>サーバーへ送るカテゴリ識別子を返す。</summary>
        public static string ToWireValue(this FeedbackCategory category)
        {
            switch (category)
            {
                case FeedbackCategory.Bug: return "bug";
                case FeedbackCategory.Request: return "request";
                case FeedbackCategory.Impression: return "impression";
                default: return "other";
            }
        }
    }
}
