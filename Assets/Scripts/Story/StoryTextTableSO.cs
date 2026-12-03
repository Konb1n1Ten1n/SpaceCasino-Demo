using System.Collections.Generic;
using TextImport;
using UnityEngine;

namespace SpaceCasino.Story
{
    /// <summary>原稿の束（気づきの段階）。値は <see cref="SaveData.StoryStageIndex"/> と同じ 1〜4。</summary>
    public enum StoryBundle : byte
    {
        Stage1 = 1,
        Stage2 = 2,
        Stage3 = 3,
        Stage4 = 4,
    }

    /// <summary>原稿のトラック。抽選対象は <see cref="News"/> と <see cref="Life"/> だけ。</summary>
    public enum StoryTrack : byte
    {
        News = 0,
        Life = 1,
        Npc = 2,
    }

    /// <summary>
    /// 辞書の1件。<see cref="Bundle"/> と <see cref="Track"/> はキー文字列から機械的に決まるので、
    /// 取り込みツール（StoryScriptImportWindow）が埋める。人が手で入れない。
    /// </summary>
    [System.Serializable]
    public sealed class StoryTextEntry
    {
        [Tooltip("STORY_S1_NEWS_01 形式のキー")]
        public string Key;

        [Tooltip("訳文の器。OutputData/Story/<Key>.asset")]
        public TextDataSO Text;

        [Tooltip("STORY_SPEAKER_ANCHOR 等。空なら話者ラベルを出さない")]
        public string SpeakerKey;

        [Tooltip("キーの S1〜S4 から決まる")]
        public StoryBundle Bundle = StoryBundle.Stage1;

        [Tooltip("キーの NEWS / LIFE / NPC から決まる")]
        public StoryTrack Track = StoryTrack.News;

        [Tooltip("固定順グループの名前。空＝順序自由")]
        public string OrderGroupId;

        [Tooltip("グループ内の順番（0 始まり）。OrderGroupId が空なら無視")]
        public int OrderIndexInGroup;

        [Tooltip("束の最後の1本として出す")]
        public bool PinToBundleEnd;

        [Tooltip("このキーが既に出ていなければ、この行を出さない")]
        public string RequiresShownKey;

        [Tooltip("このキーを出した次の枠で必ずこの行を出す")]
        public string PairAfterKey;

        [Tooltip("直前に出たのがこのキーなら、この行は出さない")]
        public string NotImmediatelyAfterKey;

        [Tooltip("抽選対象の未消化がこの本数以下になったら最優先で出す。0＝無効")]
        public int ForceBeforeRemaining;

        /// <summary>話者ラベル用のキーか（本文ではない）。</summary>
        public bool IsSpeaker =>
            !string.IsNullOrEmpty(Key) && Key.StartsWith(StoryTextTableSO.SPEAKER_KEY_PREFIX);

        /// <summary>
        /// 吹き出しの抽選対象になりうる行か（消化済みかどうかは見ない）。
        ///
        /// ⚠️ StorySelector の候補作りと StoryProgress.RemainingInBundle の数え方は、
        ///    かならずこの1つの判定を共有すること。片方だけが訳文の器の欠けた行を弾くと、
        ///    「選べないのに未消化として数え続ける」行が生まれ、束が永久に終わらない
        ///    ＝段階が二度と上がらない（症状は無音）。
        /// </summary>
        public bool IsDrawable =>
            !string.IsNullOrEmpty(Key) && !IsSpeaker && Track != StoryTrack.Npc && Text != null;

        internal bool IsEndingBroadcast =>
            Bundle == StoryBundle.Stage4 && Track == StoryTrack.News && OrderGroupId == "S4_BROADCAST";

        /// <summary>
        /// 順序制約のメタを1つでも持っているか。
        ///
        /// ⚠️ タイトル画面の抽選はこれが false の行だけを対象にする。
        ///    「続いて」「以上」「ただいま」のような放送内の相対位置を前提にした行が、
        ///    前触れなく単独で出るのを防ぐため（§5-3 / T-20）。
        /// </summary>
        public bool HasAnyOrderMeta =>
            !string.IsNullOrEmpty(OrderGroupId)
            || PinToBundleEnd
            || !string.IsNullOrEmpty(RequiresShownKey)
            || !string.IsNullOrEmpty(PairAfterKey)
            || !string.IsNullOrEmpty(NotImmediatelyAfterKey)
            || ForceBeforeRemaining > 0;
    }

    /// <summary>
    /// 文字列キー（STORY_S1_NEWS_01 形式）から <see cref="TextDataSO"/> を引く索引。
    ///
    /// 既存の <see cref="CasinoTextTableSO"/> は「文言1つにつき名前付きフィールド1個」方式で、
    /// 81本を足す方式ではない。CSV・DeepL ツール・<see cref="TextDataSO"/> は無改造で流用し、
    /// 索引だけをここに新設する。
    /// </summary>
    [CreateAssetMenu(fileName = "StoryTextTable", menuName = "Story/StoryTextTableSO")]
    public sealed class StoryTextTableSO : ScriptableObject
    {
        /// <summary>話者ラベルのキー接頭辞。これで始まるエントリは本文ではない。</summary>
        public const string SPEAKER_KEY_PREFIX = "STORY_SPEAKER_";

        [SerializeField, Tooltip("原稿81本＋話者14本。取り込みツールと「フォルダから索引を再構築」が埋める")]
        List<StoryTextEntry> m_Entries = new List<StoryTextEntry>();

        /// <summary>索引の中身（Editor ツール用）。ランタイムから並べ替えないこと。</summary>
        public List<StoryTextEntry> Entries => m_Entries;

        /// <summary>
        /// キー→エントリ。
        /// ⚠️ 呼ばれる回数が読めないので、リストを毎回線形探索しない。
        /// </summary>
        Dictionary<string, StoryTextEntry> m_Index;

        /// <summary>束（＋トラック）ごとの引き当て。抽選のたびに新しいリストを作らないためのキャッシュ。</summary>
        Dictionary<int, List<StoryTextEntry>> m_BundleCache;

#if UNITY_EDITOR
        /// <summary>訳が無いことを警告済みのキー。毎フレーム出さないための控え。</summary>
        readonly HashSet<string> m_MissingTranslationWarned = new HashSet<string>();
#endif

        void OnEnable()
        {
            RebuildIndex();
        }

        /// <summary>索引を組み直す。Editor でエントリを触ったあとにも呼ぶこと。</summary>
        public void RebuildIndex()
        {
            m_Index = new Dictionary<string, StoryTextEntry>(m_Entries.Count);
            m_BundleCache = new Dictionary<int, List<StoryTextEntry>>();

            for (int i = 0; i < m_Entries.Count; i++)
            {
                StoryTextEntry entry = m_Entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.Key)) continue;

                // 重複キーは先勝ち。後勝ちにすると「検証」で気づく前に静かに中身が入れ替わる
                if (!m_Index.ContainsKey(entry.Key))
                    m_Index.Add(entry.Key, entry);
            }
        }

        void EnsureIndex()
        {
            if (m_Index == null) RebuildIndex();
        }

        public bool TryGet(string key, out StoryTextEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(key)) return false;

            EnsureIndex();
            return m_Index.TryGetValue(key, out entry);
        }

        /// <summary>
        /// 束の行を返す。話者キーは常に外す。
        /// <paramref name="track"/> に値を渡すとそのトラックだけに絞る。
        /// </summary>
        public IReadOnlyList<StoryTextEntry> GetBundle(StoryBundle bundle, StoryTrack? track = null)
        {
            EnsureIndex();

            int cacheKey = ((int)bundle << 8) | (track.HasValue ? (int)track.Value + 1 : 0);
            if (m_BundleCache.TryGetValue(cacheKey, out List<StoryTextEntry> cached))
                return cached;

            var list = new List<StoryTextEntry>();
            for (int i = 0; i < m_Entries.Count; i++)
            {
                StoryTextEntry entry = m_Entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.Key)) continue;
                if (entry.IsSpeaker) continue;
                if (entry.Bundle != bundle) continue;
                if (track.HasValue && entry.Track != track.Value) continue;

                list.Add(entry);
            }

            m_BundleCache[cacheKey] = list;
            return list;
        }

        /// <summary>
        /// 訳文を引く。訳が空なら日本語へ落とす。
        ///
        /// ⚠️ 空文字をそのまま画面に出してはいけない。翻訳（STEP 6）は UI 完成後なので、
        ///    実装中は JP 以外が全部空である期間が必ずある。
        /// </summary>
        public string GetText(string key, LocalizationLanguage lang)
        {
            if (!TryGet(key, out StoryTextEntry entry) || entry.Text == null)
                return string.Empty;

            string text = entry.Text.GetText(lang);
            if (!string.IsNullOrEmpty(text)) return text;

            if (lang != LocalizationLanguage.JP)
            {
#if UNITY_EDITOR
                // ⚠️ 1回だけ。毎フレーム出すとコンソールが埋まる
                if (m_MissingTranslationWarned.Add($"{key}:{lang}"))
                    Debug.LogWarning($"[StoryTextTable] {key} の {lang} の訳がありません。日本語で出します");
#endif
                return entry.Text.GetText(LocalizationLanguage.JP);
            }

            return string.Empty;
        }
    }
}
