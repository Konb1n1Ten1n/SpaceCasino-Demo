using System.Collections.Generic;

namespace SpaceCasino.Story
{
    /// <summary>候補が空になったときに、どの制約を降ろして選び直したか。</summary>
    public enum StoryRelaxation
    {
        /// <summary>降ろしていない（通常）。</summary>
        None = 0,

        /// <summary>手順5（NotImmediatelyAfterKey）を無効にした。</summary>
        IgnoredNotImmediatelyAfter = 1,

        /// <summary>手順5に加えて手順7（PinToBundleEnd）も無効にした。</summary>
        IgnoredPinToBundleEnd = 2,
    }

    /// <summary>
    /// 次に出す行を選ぶ。MonoBehaviour ではない純粋なクラス（Editor から通し試行を回せるように）。
    ///
    /// ⚠️ 手順の順番そのものが仕様である。§4-1 の番号と1対1に対応させてある。
    /// </summary>
    public sealed class StorySelector
    {
        readonly List<StoryTextEntry> _candidates = new List<StoryTextEntry>();
        readonly List<StoryTextEntry> _forced = new List<StoryTextEntry>();

        /// <summary>次に出す行のキー。出す行が無ければ null。</summary>
        public string SelectNext(
            StoryTextTableSO table,
            StoryProgress progress,
            StoryBundle bundle,
            string lastShownKey,
            System.Random rng)
        {
            return SelectNext(table, progress, bundle, lastShownKey, rng, out _);
        }

        /// <summary>
        /// 次に出す行のキー。緩和が起きたかどうかも返す。
        /// ⚠️ 緩和は最後の安全網であって設計ではない。現在の制約表と ForceBeforeRemaining の下では
        ///    一度も発動しないはずである。発動＝制約表に矛盾がある。
        /// </summary>
        public string SelectNext(
            StoryTextTableSO table,
            StoryProgress progress,
            StoryBundle bundle,
            string lastShownKey,
            System.Random rng,
            out StoryRelaxation relaxation)
        {
            relaxation = StoryRelaxation.None;

            if (table == null || progress == null) return null;

            IReadOnlyList<StoryTextEntry> all = table.GetBundle(bundle);
            if (all.Count == 0) return null;

            int remaining = progress.RemainingInBundle(bundle);
            if (remaining <= 0) return null;

            // ── 手順1: PairAfterKey == 直前に出した行。他のどの条件より優先する ──
            // これが食い違いのペアを近接させる唯一の仕掛けであり、ここを他の規則に負けさせると壊れる
            if (!string.IsNullOrEmpty(lastShownKey))
            {
                _forced.Clear();
                for (int i = 0; i < all.Count; i++)
                {
                    StoryTextEntry entry = all[i];
                    if (!IsSelectable(entry, progress)) continue;
                    if (entry.PairAfterKey != lastShownKey) continue;

                    _forced.Add(entry);
                }

                if (_forced.Count > 0) return Pick(_forced, rng);
            }

            // ── 手順2: ForceBeforeRemaining。手順1にだけ負け、他のすべてに勝つ ──
            // ⚠️ 数えるのは抽選対象（News / Life）だけ。NPC トラックを混ぜると発火しない
            _forced.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                StoryTextEntry entry = all[i];
                if (!IsSelectable(entry, progress)) continue;
                if (entry.ForceBeforeRemaining <= 0) continue;
                if (remaining > entry.ForceBeforeRemaining) continue;

                // 前提行が未消化なら強制枠でも出せない（出しても回収が空振りする）
                if (!IsRequirementMet(entry, progress)) continue;

                _forced.Add(entry);
            }

            if (_forced.Count > 0) return Pick(_forced, rng);

            // ── 手順3〜9 ──
            string picked = BuildAndPick(all, progress, bundle, lastShownKey, rng,
                applyNotImmediatelyAfter: true, applyPinToBundleEnd: true, remaining);
            if (picked != null) return picked;

            // ── 緩和: まず手順5（NotImmediatelyAfterKey）を無効にして再評価 ──
            picked = BuildAndPick(all, progress, bundle, lastShownKey, rng,
                applyNotImmediatelyAfter: false, applyPinToBundleEnd: true, remaining);
            if (picked != null)
            {
                relaxation = StoryRelaxation.IgnoredNotImmediatelyAfter;
                return picked;
            }

            // ── 緩和: それでも空なら手順7（PinToBundleEnd）も無効にして再評価 ──
            picked = BuildAndPick(all, progress, bundle, lastShownKey, rng,
                applyNotImmediatelyAfter: false, applyPinToBundleEnd: false, remaining);
            if (picked != null)
            {
                relaxation = StoryRelaxation.IgnoredPinToBundleEnd;
                return picked;
            }

            // それでも空なら、その束は出し切ったものとして扱う
            return null;
        }

        string BuildAndPick(
            IReadOnlyList<StoryTextEntry> all,
            StoryProgress progress,
            StoryBundle bundle,
            string lastShownKey,
            System.Random rng,
            bool applyNotImmediatelyAfter,
            bool applyPinToBundleEnd,
            int remaining)
        {
            _candidates.Clear();

            for (int i = 0; i < all.Count; i++)
            {
                StoryTextEntry entry = all[i];

                // 手順3: 当該束の未消化かつ抽選対象（News / Life）
                if (!IsSelectable(entry, progress)) continue;

                // 手順4: RequiresShownKey が未消化の行を外す
                if (!IsRequirementMet(entry, progress)) continue;

                // 手順5: 直前に出た行の「直後禁止」に当たる行を外す
                if (applyNotImmediatelyAfter
                    && !string.IsNullOrEmpty(entry.NotImmediatelyAfterKey)
                    && entry.NotImmediatelyAfterKey == lastShownKey)
                    continue;

                // 手順6: 固定順グループは、未消化のうち OrderIndexInGroup が最小の1本だけ残す
                if (!string.IsNullOrEmpty(entry.OrderGroupId)
                    && !IsHeadOfOrderGroup(entry, all, progress))
                    continue;

                // 手順7: 末尾固定は、抽選対象の未消化の残りが 1 になるまで外す
                // ⚠️ 判定は「残り本数」であって「その回の候補プールが空かどうか」ではない
                if (applyPinToBundleEnd && entry.PinToBundleEnd && remaining > 1) continue;

                // 手順8: PairAfterKey を持つ行は、相方が未消化のあいだ外す
                // （相方より先に出ると、答えるべき相手がいない独り言になる）
                if (!string.IsNullOrEmpty(entry.PairAfterKey) && !progress.IsShown(entry.PairAfterKey))
                    continue;

                _candidates.Add(entry);
            }

            // 手順9
            return _candidates.Count > 0 ? Pick(_candidates, rng) : null;
        }

        /// <summary>その束の抽選対象で、まだ出していない行か。</summary>
        static bool IsSelectable(StoryTextEntry entry, StoryProgress progress)
        {
            // ⚠️ 判定は StoryTextEntry.IsDrawable に集約してある。
            //    RemainingInBundle が同じ判定を使うので、ここに独自の条件を足さないこと
            if (!progress.CanDrawNormally(entry)) return false;

            return !progress.IsShown(entry.Key);
        }

        static bool IsRequirementMet(StoryTextEntry entry, StoryProgress progress) =>
            string.IsNullOrEmpty(entry.RequiresShownKey) || progress.IsShown(entry.RequiresShownKey);

        /// <summary>固定順グループの中で、未消化のうち最小の OrderIndexInGroup を持つ行か。</summary>
        static bool IsHeadOfOrderGroup(
            StoryTextEntry entry, IReadOnlyList<StoryTextEntry> all, StoryProgress progress)
        {
            for (int i = 0; i < all.Count; i++)
            {
                StoryTextEntry other = all[i];
                if (other == null || other == entry) continue;
                if (other.OrderGroupId != entry.OrderGroupId) continue;

                // ⚠️ 「選べない行」を待ってはいけない。訳文の器が外れている等で IsDrawable が
                //    false になった行は、抽選対象に入らない＝永久に消化されない。それを
                //    「まだ順番が来ていない」と数えると、グループの後続が二度と選ばれなくなり、
                //    束が終わらない＝段階が二度と上がらない。しかもこの経路には
                //    §4-1 の緩和（手順5・手順7の解除）が用意されていないので、自力では戻れない。
                //    未設定の TextDataSO は「検証」がエラーとして必ず拾う。
                if (!progress.CanDrawNormally(other)) continue;

                if (progress.IsShown(other.Key)) continue;

                if (other.OrderIndexInGroup < entry.OrderIndexInGroup) return false;
            }

            return true;
        }

        static string Pick(List<StoryTextEntry> candidates, System.Random rng)
        {
            if (candidates.Count == 1) return candidates[0].Key;

            int index = rng != null ? rng.Next(candidates.Count) : 0;
            return candidates[index].Key;
        }
    }
}
