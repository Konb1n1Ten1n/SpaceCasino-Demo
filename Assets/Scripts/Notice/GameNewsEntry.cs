using System;
using TextImport;

namespace SpaceCasino.Notice
{
    /// <summary>
    /// ゲーム内ニュース1件。言語ごとの見出しと本文を持ち、その言語が無ければ日本語へ落とす。
    ///
    /// ⚠️ 言語の添字は <see cref="LocalizationLanguage"/> の値そのもの。
    ///    列挙子を増やしても落ちないよう、配列長は列挙子の数から取る（決め打ちしない）。
    /// </summary>
    public sealed class GameNewsEntry
    {
        /// <summary>言語の数。<see cref="LocalizationLanguage"/> に列挙子が増えても追随する。</summary>
        static readonly int s_LanguageCount = Enum.GetValues(typeof(LocalizationLanguage)).Length;

        readonly string[] m_Titles = new string[s_LanguageCount];
        readonly string[] m_Bodies = new string[s_LanguageCount];

        /// <summary>既読管理の鍵。配信側で記事ごとに一意にすること。</summary>
        public string Id { get; }

        /// <summary>配信日（表示用の文字列。書式は配信側に任せる）。</summary>
        public string Date { get; }

        public GameNewsEntry(string id, string date)
        {
            // ⚠️ 改行は必ず落とすこと。既読IDは config.dat へ改行区切りで保存しているので、
            //    ID の中に改行が混じると保存と読み込みで別物になり、既読が二度と一致しなくなる。
            Id = SanitizeId(id);
            Date = string.IsNullOrWhiteSpace(date) ? string.Empty : date.Trim();
        }

        /// <summary>既読IDとして安全な形へ整える。空・空白のみなら空文字。</summary>
        public static string SanitizeId(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return string.Empty;

            return id.Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        /// <summary>指定言語の文面を差し込む。空文字は「未指定」として扱う。</summary>
        public void SetText(LocalizationLanguage language, string title, string body)
        {
            int index = (int)language;
            if (index < 0 || index >= s_LanguageCount) return;

            m_Titles[index] = Normalize(title);
            m_Bodies[index] = Normalize(body);
        }

        /// <summary>見出し。<see cref="Pick"/> の順で言語を落とす。</summary>
        public string GetTitle(LocalizationLanguage language) => Pick(m_Titles, language);

        /// <summary>本文。<see cref="Pick"/> の順で言語を落とす。</summary>
        public string GetBody(LocalizationLanguage language) => Pick(m_Bodies, language);

        /// <summary>どこかの言語に表示できる中身があるか。</summary>
        public bool HasContent
        {
            get
            {
                for (int i = 0; i < s_LanguageCount; i++)
                {
                    if (HasAny(i)) return true;
                }

                return false;
            }
        }

        /// <summary>
        /// 見出し・本文それぞれについて、現在の言語 → 日本語 → 中身のある言語のどれか、の順に落とす。
        ///
        /// ⚠️ 見出しと本文で「同じ1言語にそろえる」実装にしてはいけない。
        ///    判断の基準は「記事が持っている文章を出さないことが最悪」であり、
        ///    言語がそろっていることではない。
        ///    例: 英語の見出しと日本語の本文しか無い記事を英語で開いたとき、
        ///    そろえる実装だと本文が空になる（記事の中身が読めなくなる）。
        ///    別々に落とせば「見出しは英語・本文は日本語」と混ざるが、両方読める。
        /// ⚠️ 最後の「どれか」も省かないこと。英語だけ入れた記事を日本語環境で開くと、
        ///    見出しも本文も空の行と空のウィンドウが出る。
        /// </summary>
        static string Pick(string[] source, LocalizationLanguage language)
        {
            int index = (int)language;
            if (index >= 0 && index < source.Length && !string.IsNullOrEmpty(source[index]))
                return source[index];

            int fallback = (int)LocalizationLanguage.JP;
            if (fallback >= 0 && fallback < source.Length && !string.IsNullOrEmpty(source[fallback]))
                return source[fallback];

            for (int i = 0; i < source.Length; i++)
            {
                if (!string.IsNullOrEmpty(source[i])) return source[i];
            }

            return string.Empty;
        }

        /// <summary>その言語に見出しか本文のどちらかが入っているか。</summary>
        bool HasAny(int index) =>
            !string.IsNullOrEmpty(m_Titles[index]) || !string.IsNullOrEmpty(m_Bodies[index]);

        static string Normalize(string value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
