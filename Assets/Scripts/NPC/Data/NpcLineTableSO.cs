using System;
using System.Collections.Generic;
using TextImport;
using UnityEngine;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// 索引の1件。<see cref="PoolId"/> はキー文字列から機械で決まるので、
    /// 取り込みツール（NpcLineImportWindow）が埋める。人が手で入れない。
    /// </summary>
    [Serializable]
    public sealed class NpcLineEntry
    {
        [Tooltip("NPC_MINE_RABBIT_S1_01 形式のキー")]
        public string Key;

        [Tooltip("訳文の器。OutputData/NpcLines/<Key>.asset")]
        public TextDataSO Text;

        [Tooltip("キーの末尾の連番を落としたもの。抽選はこの単位で行う")]
        public string PoolId;

        /// <summary>抽選の対象になりうるか。訳文の器が無い行は選ばない。</summary>
        public bool IsDrawable => !string.IsNullOrEmpty(Key) && Text != null;
    }

    /// <summary>
    /// 宇宙人の声（原稿 <c>Docs/Story_NpcLines_Draft.md</c>）の索引。
    /// キー接頭辞（＝プール）ごとに <see cref="TextDataSO"/> を並べ、直近履歴を避けて1本引く。
    ///
    /// <see cref="SpaceCasino.Story.StoryTextTableSO"/> と同型だが、<b>消化の記録を持たない</b>のが違い。
    /// あちらは「束を出し切ったら段階が上がる」ので消化がセーブに載るが、こちらは同じ本が
    /// 何度出てもよい。⚠️ 直近履歴をセーブに持たせないこと（原稿 §9-1）。
    /// </summary>
    [CreateAssetMenu(fileName = "NpcLineTable", menuName = "NPC/NpcLineTableSO")]
    public sealed class NpcLineTableSO : ScriptableObject
    {
        [SerializeField, Tooltip("原稿の全キー。取り込みツールが埋める")]
        List<NpcLineEntry> m_Entries = new List<NpcLineEntry>();

        /// <summary>索引の中身（Editor ツール用）。ランタイムから並べ替えないこと。</summary>
        public List<NpcLineEntry> Entries => m_Entries;

        Dictionary<string, NpcLineEntry> m_Index;
        Dictionary<string, List<NpcLineEntry>> m_Pools;

        /// <summary>プールごとの直近履歴（新しいものが末尾）。セーブに持たない。</summary>
        readonly Dictionary<string, List<string>> m_History = new Dictionary<string, List<string>>();

        void OnEnable()
        {
            RebuildIndex();
        }

        /// <summary>索引を組み直す。Editor でエントリを触ったあとにも呼ぶこと。</summary>
        public void RebuildIndex()
        {
            m_Index = new Dictionary<string, NpcLineEntry>(m_Entries.Count);
            m_Pools = new Dictionary<string, List<NpcLineEntry>>();
            m_History.Clear();

            for (int i = 0; i < m_Entries.Count; i++)
            {
                NpcLineEntry entry = m_Entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.Key)) continue;

                // 重複キーは先勝ち。後勝ちにすると静かに中身が入れ替わる（StoryTextTableSO と同じ）
                if (!m_Index.ContainsKey(entry.Key)) m_Index.Add(entry.Key, entry);

                if (string.IsNullOrEmpty(entry.PoolId)) continue;
                if (!m_Pools.TryGetValue(entry.PoolId, out List<NpcLineEntry> pool))
                {
                    pool = new List<NpcLineEntry>();
                    m_Pools.Add(entry.PoolId, pool);
                }
                pool.Add(entry);
            }
        }

        void EnsureIndex()
        {
            if (m_Index == null || m_Pools == null) RebuildIndex();
        }

        /// <summary>
        /// キー末尾の連番を落としてプール名にする。
        /// 例 NPC_MINE_RABBIT_S1_01 → NPC_MINE_RABBIT_S1 ／ NPC_CRIME_08 → NPC_CRIME。
        ///
        /// ⚠️ 取り込みツールとランタイムで別々に実装しないこと。ここ1箇所である。
        /// </summary>
        public static string ResolvePoolId(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;

            int last = key.LastIndexOf('_');
            if (last <= 0 || last == key.Length - 1) return key;

            for (int i = last + 1; i < key.Length; i++)
            {
                if (!char.IsDigit(key[i])) return key;
            }

            return key.Substring(0, last);
        }

        public bool TryGet(string key, out NpcLineEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(key)) return false;

            EnsureIndex();
            return m_Index.TryGetValue(key, out entry);
        }

        /// <summary>プールの行数（訳文の器の無い行も数える）。0 なら「プールが無い」。</summary>
        public int GetPoolSize(string poolId)
        {
            if (string.IsNullOrEmpty(poolId)) return 0;

            EnsureIndex();
            return m_Pools.TryGetValue(poolId, out List<NpcLineEntry> pool) ? pool.Count : 0;
        }

        /// <summary>
        /// プールから1本引く。<b>プールが空なら false を返す。</b>
        ///
        /// ⚠️ 呼ぶ側は false を「空文字を表示する」に読み替えてはいけない（原稿 §9-3）。
        ///    Pairuca の S4・同席者の S3 は「プールが無い」＝吹き出しを出さない、が仕様である。
        /// </summary>
        public bool TryDrawKey(string poolId, out string key)
        {
            key = null;
            if (string.IsNullOrEmpty(poolId)) return false;

            EnsureIndex();
            if (!m_Pools.TryGetValue(poolId, out List<NpcLineEntry> pool) || pool.Count == 0) return false;

            List<string> history = GetHistory(poolId);

            // 直近に出した本を避ける。全部が履歴に入っていたら履歴を無視して引く
            NpcLineEntry picked = PickExcluding(pool, history);
            if (picked == null) picked = PickExcluding(pool, null);
            if (picked == null) return false;

            key = picked.Key;
            PushHistory(history, key, pool.Count);
            return true;
        }

        /// <summary>プールから1本引いて訳文まで解決する。訳が空なら日本語へ落ちる。</summary>
        public bool TryDrawText(string poolId, LocalizationLanguage lang, out string text)
        {
            text = null;
            if (!TryDrawKey(poolId, out string key)) return false;

            text = GetText(key, lang);

            // 訳も日本語も空の器は「引けなかった」と同じに扱う。空の吹き出しを出さない
            return !string.IsNullOrEmpty(text);
        }

        /// <summary>訳文を引く。訳が空なら日本語へ落とす（StoryTextTableSO と同じ扱い）。</summary>
        public string GetText(string key, LocalizationLanguage lang)
        {
            if (!TryGet(key, out NpcLineEntry entry) || entry.Text == null) return string.Empty;

            string text = entry.Text.GetText(lang);
            if (!string.IsNullOrEmpty(text)) return text;

            return lang != LocalizationLanguage.JP
                ? entry.Text.GetText(LocalizationLanguage.JP)
                : string.Empty;
        }

        /// <summary>
        /// 直近履歴を捨てる。索引を差し替えるとき（<see cref="NpcLines.SetTable"/>）に呼んでいる。
        /// ⚠️ セーブスロットの切り替えでは呼んでいない。履歴はスロットをまたいで残るが、
        ///    これはセーブに載せない「同じ本を続けて出さない」ためだけの控えなので実害は無い。
        /// </summary>
        public void ClearHistory()
        {
            m_History.Clear();
        }

        NpcLineEntry PickExcluding(List<NpcLineEntry> pool, List<string> exclude)
        {
            // 候補数を数えてから n 番目を取る（候補リストを毎回作らないため）
            int candidates = 0;
            for (int i = 0; i < pool.Count; i++)
            {
                if (!IsCandidate(pool[i], exclude)) continue;
                candidates++;
            }

            if (candidates == 0) return null;

            int target = UnityEngine.Random.Range(0, candidates);
            for (int i = 0; i < pool.Count; i++)
            {
                if (!IsCandidate(pool[i], exclude)) continue;
                if (target-- == 0) return pool[i];
            }

            return null;
        }

        static bool IsCandidate(NpcLineEntry entry, List<string> exclude)
        {
            if (entry == null || !entry.IsDrawable) return false;
            return exclude == null || !exclude.Contains(entry.Key);
        }

        List<string> GetHistory(string poolId)
        {
            if (!m_History.TryGetValue(poolId, out List<string> history))
            {
                history = new List<string>();
                m_History.Add(poolId, history);
            }
            return history;
        }

        /// <summary>履歴の長さはプールの3分の1が目安（原稿 §9-1）。プール全部は覚えない。</summary>
        static void PushHistory(List<string> history, string key, int poolSize)
        {
            history.Remove(key);
            history.Add(key);

            int limit = poolSize <= 1 ? 0 : Mathf.Clamp(poolSize / 3, 1, poolSize - 1);
            while (history.Count > limit) history.RemoveAt(0);
        }
    }
}
