using System.Collections.Generic;
using SpaceCasino.NPC;
using UnityEngine;

namespace SpaceCasino.Story
{
    /// <summary>
    /// 物語の進行（段階と消化済みキー）の読み書きをまとめる。
    /// 権威は現在のスロットの <see cref="SaveData"/>（Key 22 / 23）。
    ///
    /// ランタイムでは <see cref="HashSet{T}"/> を持ち、毎回文字列を分解しない。
    /// </summary>
    public sealed class StoryProgress
    {
        /// <summary>StoryShownKeys の区切り。List&lt;string&gt; を持ち込まないための1本の文字列。</summary>
        const char SEPARATOR = '\n';

        readonly StoryTextTableSO _table;
        readonly StoryConfigSO _config;

        readonly HashSet<string> _shown = new HashSet<string>();

        /// <summary>出した順。末尾が <see cref="LastShownKey"/> になる。</summary>
        readonly List<string> _shownOrder = new List<string>();

        int _stage = 1;

        /// <summary>どのスロットの内容を載せているか。0 は未ロード。</summary>
        int _loadedSlot;
        object _loadedSave;

        /// <summary>
        /// セーブに触らない「素振り」用か。
        /// ⚠️ Editor の束通し試行（StoryTextTable の「検証」）だけが true で使う。
        ///    ランタイムで true にすると、進行が一切保存されないまま吹き出しが出続ける。
        /// </summary>
        readonly bool _detached;

        public StoryProgress(StoryTextTableSO table, StoryConfigSO config, bool detached = false)
        {
            _table = table;
            _config = config;
            _detached = detached;
        }

        /// <summary>いま到達している段階（1〜4）。0 は来ない（SaveManager 側でクランプ済み）。</summary>
        public int CurrentStage => _stage;

        /// <summary>いま抽選の対象になっている束。</summary>
        public StoryBundle CurrentBundle => (StoryBundle)Mathf.Clamp(_stage, 1, 4);

        /// <summary>
        /// 最後に出した行。
        /// ⚠️ メモリだけで持ってはいけない。StoryShownKeys の末尾から復元すること。
        ///    これが無いと、セッションを跨いだときに PairAfterKey の強制枠が発火しない。
        /// </summary>
        public string LastShownKey { get; private set; } = string.Empty;

        public bool IsShown(string key) =>
            !string.IsNullOrEmpty(key) && _shown.Contains(key);

        /// <summary>
        /// 消化を記録する。
        /// ⚠️ 表示の「開始時」に呼び、中断されても取り消さない。取り消すと同じ行が出続ける。
        /// ⚠️ 記録できないセッション（ゲスト・読めないセーブ・ロード未完了）では捨てる。
        /// </summary>
        public void MarkShown(string key)
        {
            if (string.IsNullOrEmpty(key)) return;

            SaveManager save = _detached ? null : SaveManager.Instance;
            if (!_detached && (save == null || !save.CanTrackStoryProgress)) return;

            if (!_shown.Add(key))
            {
                // 既出。並びだけ末尾へ寄せて、文字列が際限なく伸びないようにする
                _shownOrder.Remove(key);
            }

            _shownOrder.Add(key);
            LastShownKey = key;

            if (!_detached)
            {
                Flush(save);
                RecordStage3CompletionIfReady(save);
            }
        }

        /// <summary>
        /// 抽選対象（News / Life）の未消化本数。
        ///
        /// ⚠️ 束の全行を数えてはいけない。NPC トラックは §4-0 により恒久的に抽選対象外で、
        ///    永遠に消化されない。混ぜると ForceBeforeRemaining と PinToBundleEnd の判定が
        ///    しきい値に一度も到達せず、詰み防止の仕掛けが丸ごと死ぬ。
        /// </summary>
        public int RemainingInBundle(StoryBundle bundle)
        {
            if (_table == null) return 0;

            int remaining = 0;
            IReadOnlyList<StoryTextEntry> entries = _table.GetBundle(bundle);
            for (int i = 0; i < entries.Count; i++)
            {
                StoryTextEntry entry = entries[i];
                if (!CanDrawNormally(entry)) continue;
                if (_shown.Contains(entry.Key)) continue;

                remaining++;
            }

            return remaining;
        }

        internal bool CanDrawNormally(StoryTextEntry entry) =>
            entry != null && entry.IsDrawable && (_detached || !entry.IsEndingBroadcast);

        /// <summary>
        /// 条件を満たしていれば1段だけ上げる。
        ///
        /// 条件は「捕獲累計がしきい値以上」<b>かつ</b>「その段の抽選対象を出し切ったこと」。
        /// ⚠️ 段階を下げてはいけない。下げると回収済みの行が未消化に戻り、伏線が二度出る。
        /// ⚠️ S4（クリア後）はエンディング到達が条件で、本書の範囲では到達しない。3 で止める。
        /// </summary>
        public bool TryAdvanceStage(out int newStage)
        {
            newStage = _stage;

            if (_config == null || _table == null || _detached) return false;
            if (_stage >= 3) return false;

            SaveManager save = SaveManager.Instance;
            if (save == null || !save.CanTrackStoryProgress) return false;

            int totalCaptures = NpcDataRegistry.Instance != null
                ? NpcDataRegistry.Instance.TotalCaptureCount
                : 0;

            if (totalCaptures < _config.GetCaptureThresholdForNextStage(_stage)) return false;
            if (RemainingInBundle(CurrentBundle) > 0) return false;

            _stage++;
            newStage = _stage;
            Flush(save);
            return true;
        }

        /// <summary>
        /// セーブから読み直す。
        /// ⚠️ ここでも 1〜4 にクランプすること。範囲外の値のまま StoryBundle へキャストすると
        ///    「どの行も入っていない束」を引いて無音になる（例外は出ないので気づけない）。
        /// </summary>
        public void LoadFromSave()
        {
            _shown.Clear();
            _shownOrder.Clear();
            LastShownKey = string.Empty;
            _stage = 1;
            _loadedSlot = 0;
            _loadedSave = null;

            SaveManager save = SaveManager.Instance;
            if (save == null) return;

            _loadedSlot = save.GetCurrentSlot();
            _loadedSave = save.StorySaveIdentity;
            _stage = Mathf.Clamp(save.StoryStageIndex, 1, 4);

            string raw = save.StoryShownKeys;
            if (string.IsNullOrEmpty(raw)) return;

            string[] keys = raw.Split(SEPARATOR);
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i].Trim();
                if (key.Length == 0) continue;

                // ⚠️ 索引に無いキーもそのまま残す。原稿から行を消したときに
                //    既存セーブの記録を落とさないため（T-6）。抽選には影響しない
                if (_shown.Add(key)) _shownOrder.Add(key);
            }

            if (_shownOrder.Count > 0)
                LastShownKey = _shownOrder[_shownOrder.Count - 1];

            RecordStage3CompletionIfReady(save);
        }

        void RecordStage3CompletionIfReady(SaveManager save)
        {
            if (!_detached && _stage == 3 && _table != null &&
                !save.StoryStage3CompletedPlayTime.HasValue && RemainingInBundle(StoryBundle.Stage3) == 0)
                save.RecordStoryStage3Completion();
        }

        /// <summary>掴んでいるスロットが変わっていれば読み直す。</summary>
        public void EnsureLoadedForCurrentSlot()
        {
            SaveManager save = SaveManager.Instance;
            if (save == null) return;

            if (_loadedSlot == save.GetCurrentSlot() && ReferenceEquals(_loadedSave, save.StorySaveIdentity)) return;

            LoadFromSave();
        }

        /// <summary>新しいスロットを掴む前に空にする。</summary>
        public void ResetForNewSlot()
        {
            _shown.Clear();
            _shownOrder.Clear();
            LastShownKey = string.Empty;
            _stage = 1;
            _loadedSlot = 0;
            _loadedSave = null;
        }

        void Flush(SaveManager save)
        {
            // ⚠️ SaveAsync は叩かない。MarkDirty 経由で 180 秒のオートセーブに乗せる
            save.SetStoryProgress(_stage, string.Join(SEPARATOR.ToString(), _shownOrder));
        }
    }
}
