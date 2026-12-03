using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.House
{
    /// <summary>
    /// ミニゲームの結果からハイスコアとトロフィーを確定させる。
    /// UI（各ミニゲーム）とセーブ（SaveManager）のあいだに立つ。
    ///
    /// ⚠️ 判定と受け取りをここに集約すること。<see cref="GiftService"/> と同じ理由で、
    ///    「空きを見てから別の場所で追加する」とその間に購入が挟まったときに上限を超える。
    ///
    /// ⚠️ 呼ぶのは<b>各自のクライアント</b>で、自分の結果に対してだけ。ホストが全員分を
    ///    まとめて配ろうとしないこと。ゲストのセーブはホスト側には無い。
    /// </summary>
    public static class HouseMiniGameTrophyService
    {
        /// <summary>受け取りの結果。</summary>
        public enum GrantResult
        {
            /// <summary>新しく届いた段階が無かった（すでに全部持っている場合も含む）</summary>
            Nothing,

            /// <summary>受け取れた</summary>
            Granted,

            /// <summary>インベントリに空きが足りず、1 個も受け取れなかった</summary>
            InventoryFull,

            /// <summary>セーブ未ロード・ゲスト滞在中・一覧が未設定など、そもそも配れない</summary>
            Unavailable
        }

        /// <summary>1 回の遊びの結果をまとめたもの。</summary>
        public readonly struct Outcome
        {
            /// <summary>ハイスコアを更新したか。</summary>
            public readonly bool IsNewRecord;

            /// <summary>更新後のハイスコア。</summary>
            public readonly int BestScore;

            public readonly GrantResult Result;

            /// <summary>今回新しく受け取ったトロフィー。</summary>
            public readonly List<BuildObjectData> GrantedItems;

            public Outcome(bool isNewRecord, int bestScore, GrantResult result, List<BuildObjectData> granted)
            {
                IsNewRecord = isNewRecord;
                BestScore = bestScore;
                Result = result;
                GrantedItems = granted;
            }
        }

        /// <summary>
        /// スコアを記録し、届いた段階のトロフィーを渡す。
        ///
        /// ⚠️ 追加を始める前に、渡す個数分の空きをまとめて確かめること。1 個ずつ入れながら
        ///    判定すると、途中で上限に当たったときに「半分だけ配られた受け取り済み」になり、
        ///    残りを取り直す手段が無くなる（<see cref="GiftService.TryClaim"/> と同じ設計）。
        ///
        /// ⚠️ ただし「空きを確認したのに追加に失敗した」ときの倒し方は
        ///    <see cref="GiftService.TryClaim"/> と<b>わざと逆</b>にしてある。あちらは受け取り済みを
        ///    立てて一覧から消す（消さないと押すたびに同じ失敗を繰り返してインベントリが埋まるため）。
        ///    こちらは立てない。トロフィーは一覧から押して取るものではなく、次に遊べば
        ///    ハイスコア基準で再び配布対象に戻るので、立てると「持っていないのに受け取り済み」で
        ///    永久に取れなくなるほうが悪い。どちらも到達しないはずの経路だが、
        ///    前例に合わせ直さないこと。
        /// </summary>
        public static Outcome Commit(int gameId, int score, HouseMiniGameTrophySO catalog)
        {
            SaveManager save = SaveManager.Instance;
            if (save == null)
                return new Outcome(false, 0, GrantResult.Unavailable, null);

            // ⚠️ ゲスト滞在中は何も記録しない。SaveManager 側も黙って捨てるので、ここで
            //    止めないと「アイテムだけ増えて受け取り済みが残らない」＝ゲストになるたび
            //    同じトロフィーを何度でも取れる、という穴になる（配布で踏んだのと同じ穴）。
            if (Network.MultiplayerSession.IsGuest)
                return new Outcome(false, save.GetMiniGameBestScore(gameId), GrantResult.Unavailable, null);

            bool isNewRecord = save.TryUpdateMiniGameBestScore(gameId, score);
            int best = save.GetMiniGameBestScore(gameId);

            if (catalog == null)
                return new Outcome(isNewRecord, best, GrantResult.Unavailable, null);

            BuildObjectInventory inventory = save.BuildInventory;
            if (inventory == null)
                return new Outcome(isNewRecord, best, GrantResult.Unavailable, null);

            // ⚠️ 判定は「今回の点」ではなく「ハイスコア」で行う。今回の点で見ると、
            //    一度金に届いた人が次に低い点を出したときに何も起きないのは正しいが、
            //    受け取り漏れ（インベントリ満杯で流れた分）を取り戻せなくなる。
            var pending = new List<HouseMiniGameTrophySO.Tier>();

            // ⚠️ 同じ TrophyId が一覧に 2 行あっても 1 回しか配らないこと。受け取り済みの記録は
            //    TrophyId 単位なので、そのまま並べると 1 行目で記録されたあと 2 行目も
            //    「まだ記録されていない」ままこの時点の判定を通り抜け、同じ段階の品が 2 個入る。
            //    一覧側の OnValidate は警告を出すだけで止めない。
            var seenTrophyIds = new HashSet<int>();

            foreach (HouseMiniGameTrophySO.Tier tier in catalog.CollectReached(best))
            {
                if (save.IsMiniGameTrophyClaimed(tier.TrophyId)) continue;
                if (!seenTrophyIds.Add(tier.TrophyId)) continue;

                pending.Add(tier);
            }

            if (pending.Count == 0)
                return new Outcome(isNewRecord, best, GrantResult.Nothing, null);

            if (inventory.FreeSlotCount < pending.Count)
                return new Outcome(isNewRecord, best, GrantResult.InventoryFull, null);

            var granted = new List<BuildObjectData>(pending.Count);

            for (int i = 0; i < pending.Count; i++)
            {
                HouseMiniGameTrophySO.Tier tier = pending[i];

                if (!inventory.TryAdd(tier.Item))
                {
                    // 空き数を確かめた直後なので通らないはずの経路。通ったらインベントリの
                    // 数え方が変わっているので、握りつぶさず記録する。
                    // ⚠️ ここで受け取り済みの記録を止めること。止めないと、持っていないのに
                    //    「受け取り済み」になって永久に取れなくなる。
                    Debug.LogError(
                        $"[HouseMiniGameTrophy] 空きを確認したのに追加に失敗しました。" +
                        $"TrophyId={tier.TrophyId}（{i + 1}/{pending.Count} 個目・" +
                        $"空き={inventory.FreeSlotCount}）");
                    break;
                }

                save.MarkMiniGameTrophyClaimed(tier.TrophyId);
                granted.Add(tier.Item);
            }

            if (granted.Count == 0)
                return new Outcome(isNewRecord, best, GrantResult.InventoryFull, null);

            return new Outcome(isNewRecord, best, GrantResult.Granted, granted);
        }
    }
}
