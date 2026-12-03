using System;
using System.Collections.Generic;
using System.Text;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SpaceCasino.Notice
{
    /// <summary>
    /// ゲーム内ニュースの既読状態。config.dat（セーブスロットではない設定ファイル）に
    /// 改行区切りのIDとして持つので、どのスロットで遊んでも既読は共通になる。
    /// </summary>
    public static class GameNewsReadState
    {
        /// <summary>
        /// 保存するIDの上限。古い順に捨てる。
        /// 記事は増え続けるので、上限を置かないと config.dat が際限なく太る。
        /// </summary>
        const int MAX_STORED_IDS = 200;

        /// <summary>既読ID。並びは「古い順」で、あふれたら先頭から捨てる。</summary>
        static readonly List<string> s_Ids = new List<string>();

        static readonly HashSet<string> s_IdSet = new HashSet<string>(StringComparer.Ordinal);

        static bool s_Loaded;

        /// <summary>OnChanged の再入を防ぐ（購読側が IsRead を呼ぶため）。</summary>
        static bool s_Notifying;

        /// <summary>既読状態が変わったときに発火する（UIの再描画用）。</summary>
        public static event Action OnChanged;

#if UNITY_EDITOR
        /// <summary>
        /// Domain Reload を切っていると static が Play をまたいで残るため、毎回の再生で戻す。
        /// これが無いと、1回目の Play で読んだ既読が2回目の Play にも居座り、
        /// config.dat を書き換えても反映されない。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStateOnPlay()
        {
            s_Ids.Clear();
            s_IdSet.Clear();
            s_Loaded = false;
            s_Notifying = false;
            OnChanged = null;
        }
#endif

        /// <summary>
        /// config.dat から既読IDを読み込む（初回のみ）。読めたら true。
        ///
        /// ⚠️ SaveManager がまだ config.dat を読み終えていないときに s_Loaded を立ててはいけない。
        ///    立てると「既読ゼロ」で確定してしまい、次の保存でディスク上の既読履歴を丸ごと消す。
        ///    Instance があるだけでは足りない（_config は InitializeAsync の途中で入る）。
        /// </summary>
        public static bool EnsureLoaded()
        {
            if (s_Loaded) return true;

            SaveManager manager = SaveManager.Instance;
            if (manager == null || !manager.IsConfigLoaded) return false;

            string raw = manager.GetReadNewsIds();
            s_Loaded = true;

            if (!string.IsNullOrEmpty(raw))
            {
                foreach (string line in raw.Split('\n'))
                {
                    string id = line.Trim();
                    if (id.Length == 0) continue;
                    if (!s_IdSet.Add(id)) continue;

                    s_Ids.Add(id);
                }
            }

            // ⚠️ 読めた瞬間に必ず知らせること。config.dat の読込より先にニュースが届くと、
            //    全記事が未読の見た目で並んだあと、既読を読み込んでも誰も描き直さない。
            Notify();
            return true;
        }

        /// <summary>
        /// 既読が変わったことを購読側へ知らせる。
        /// 購読側は描き直しの中で IsRead → EnsureLoaded を呼ぶので、再入を弾く。
        /// </summary>
        static void Notify()
        {
            if (s_Notifying) return;

            s_Notifying = true;
            try
            {
                OnChanged?.Invoke();
            }
            catch (Exception e)
            {
                // 購読側の例外で既読の保存まで巻き添えにしない
                Debug.LogError($"[News] 既読更新の通知で例外が発生しました: {e}");
            }
            finally
            {
                s_Notifying = false;
            }
        }

        /// <summary>
        /// そのIDが既読か。
        /// まだ config.dat を読めていないときは false（＝未読扱い）にする。
        /// ここで既読と答えてしまうと、読めていないだけの記事を既読として塗り潰すことになる。
        /// </summary>
        public static bool IsRead(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (!EnsureLoaded()) return false;

            return s_IdSet.Contains(id);
        }

        /// <summary>1件を既読にする。状態が変わったときだけ保存する。</summary>
        public static void MarkRead(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (!EnsureLoaded()) return;   // 読めていない状態で書くと既存の履歴を消す
            if (!AddInternal(id)) return;

            Persist();
        }

        /// <summary>渡された記事をまとめて既読にする（「すべて既読」用）。</summary>
        public static void MarkAllRead(IReadOnlyList<GameNewsEntry> entries)
        {
            if (entries == null || entries.Count == 0) return;
            if (!EnsureLoaded()) return;

            bool changed = false;
            for (int i = 0; i < entries.Count; i++)
            {
                GameNewsEntry entry = entries[i];
                if (entry == null) continue;
                if (AddInternal(entry.Id)) changed = true;
            }

            if (!changed) return;

            Persist();
        }

        /// <summary>未読が1件でもあるか。</summary>
        public static bool HasUnread(IReadOnlyList<GameNewsEntry> entries)
        {
            if (entries == null) return false;
            if (!EnsureLoaded()) return false;

            for (int i = 0; i < entries.Count; i++)
            {
                GameNewsEntry entry = entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.Id)) continue;
                if (!s_IdSet.Contains(entry.Id)) return true;
            }

            return false;
        }

        /// <summary>実際に追加されたら true。既に既読なら false（保存を走らせない）。</summary>
        static bool AddInternal(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (!s_IdSet.Add(id)) return false;

            s_Ids.Add(id);

            // あふれた分は古い順に捨てる
            while (s_Ids.Count > MAX_STORED_IDS)
            {
                s_IdSet.Remove(s_Ids[0]);
                s_Ids.RemoveAt(0);
            }

            return true;
        }

        static void Persist()
        {
            Notify();

            SaveManager manager = SaveManager.Instance;
            if (manager == null || !manager.IsConfigLoaded)
            {
                Debug.LogWarning("[News] config.dat が未読込のため既読を保存できませんでした。");
                return;
            }

            var builder = new StringBuilder();
            for (int i = 0; i < s_Ids.Count; i++)
            {
                if (i > 0) builder.Append('\n');
                builder.Append(s_Ids[i]);
            }

            // 書き込みは SaveManager 側で直列化・リトライされる。ここでは待たない
            manager.SaveReadNewsIdsAsync(builder.ToString()).Forget();
        }
    }
}
