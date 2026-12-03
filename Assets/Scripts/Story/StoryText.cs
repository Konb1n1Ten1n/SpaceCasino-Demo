using TextImport;
using UnityEngine;

namespace SpaceCasino.Story
{
    /// <summary>
    /// <see cref="StoryTextTableSO"/> への参照を1箇所に集める静的ファサード。
    ///
    /// ⚠️ 静的フィールドを持つので Domain Reload OFF 対策が要る（下の RuntimeInitializeOnLoadMethod）。
    ///    Editor は Domain Reload を切っているため、これが無いと前回の Play で入れた索引が残る。
    ///    UIcanvasCtrl.Notice.cs の ResetUpdateNoticeToastState と同じ理由。
    /// </summary>
    public static class StoryText
    {
        static StoryTextTableSO s_Table;

        /// <summary>索引を差す。UIcanvasCtrl の初期化から1回だけ呼ぶ。</summary>
        public static void SetTable(StoryTextTableSO table) => s_Table = table;

        public static bool IsReady => s_Table != null;

        /// <summary>索引そのもの。抽選（StorySelector）だけが直接触る。</summary>
        public static StoryTextTableSO Table => s_Table;

        /// <summary>訳文を引く。索引が無い・キーが無いときは空文字。</summary>
        public static string Get(string key, LocalizationLanguage lang)
        {
            if (s_Table == null || string.IsNullOrEmpty(key)) return string.Empty;
            return s_Table.GetText(key, lang);
        }

        /// <summary>
        /// {0} を含む行のための版。
        ///
        /// ⚠️ 原稿で {0} を使うのは STORY_S4_NPC_04（ボクの名前、{0}。）ただ1本で、
        ///    個体名の供給元は個体単位化（Docs/NpcIndividualModel_Instruction.md）の担当である。
        ///    本書の範囲では呼ばれない。器だけ置いてある。
        /// </summary>
        public static string Get(string key, LocalizationLanguage lang, params object[] args)
        {
            string text = Get(key, lang);
            if (string.IsNullOrEmpty(text) || args == null || args.Length == 0) return text;

            try
            {
                return string.Format(text, args);
            }
            catch (System.FormatException e)
            {
                // 訳文側の {0} が壊れていても画面を落とさない。素の文を出す
                Debug.LogWarning($"[StoryText] {key} の書式が不正です: {e.Message}");
                return text;
            }
        }

        /// <summary>キーからエントリ（話者・順序制約）を引く。</summary>
        public static bool TryGetEntry(string key, out StoryTextEntry entry)
        {
            entry = null;
            return s_Table != null && s_Table.TryGet(key, out entry);
        }

#if UNITY_EDITOR
        /// <summary>Domain Reload を切っていると static が Play をまたいで残るため、毎回の再生で戻す。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStoryTextTable() => SetTable(null);
#endif
    }
}
