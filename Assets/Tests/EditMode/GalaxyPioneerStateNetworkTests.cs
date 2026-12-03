using Mirror;
using NUnit.Framework;
using SpaceCasino.House;

namespace SpaceCasino.Tests.EditMode
{
    /// <summary>
    /// 配信する状態（<see cref="GalaxyPioneerState"/>）が、Mirror の書き手と読み手を
    /// 往復しても同じ値で戻ることの契約テスト。
    ///
    /// <b>ここで守れること</b>: 状態に足したフィールドが<b>本当に配信される</b>こと。
    /// Mirror は自動生成の書き手を作れない型（ギザギザ配列・多次元配列・辞書など）を
    /// 足しても<b>コンパイルは通り</b>、実行時に無言で配信が壊れる。ゲスト側だけ画面が
    /// 止まるので、ソロで遊んでいるあいだは誰も気付かない。
    /// ここが赤くなれば、実機 2 台を立ち上げる前に気付ける。
    ///
    /// <b>ここでは守れないこと（誤解しないこと）</b>:
    /// <list type="bullet">
    /// <item>実際の <c>Rpc</c> / <c>TargetRpc</c> の配線（<c>HouseMiniGameNetworkSync</c>）は
    /// 通っていない。呼び出しを丸ごと消してもここは緑のままである。</item>
    /// <item>受け取った側の描画（<c>GalaxyPioneerUI.Render</c>）も通っていない。</item>
    /// <item>ホスト離脱・観戦者への送り直し・途中離脱の横断は<b>実機 2 台でしか確かめられない</b>。</item>
    /// </list>
    ///
    /// ⚠️ 状態にフィールドを足したら、必ずここの突き合わせにも足すこと。足し忘れると
    ///    「往復しても同じ」を名乗りながら、新しいフィールドだけ見ていないテストになる。
    /// ⚠️ <b>値が入っている状態で往復させること。</b>全部 0 の配列を往復させても、
    ///    書き出しを丸ごと消したテストが緑のまま通る。突き合わせの前に「本当に値が
    ///    入っているか」を必ず確かめること（2026-09-02 のレビューで、段数がどのテストでも
    ///    0 のままだったのを見つけた）。
    ///
    /// ⚠️ このテストが動くのは、<see cref="GalaxyPioneerState"/> の書き手と読み手を
    ///    Mirror の weaver が作ってくれているからである。weaver が作るのは
    ///    <c>[Command]</c> / <c>[ClientRpc]</c> / <c>[TargetRpc]</c> の引数型と
    ///    <c>NetworkMessage</c> 実装型、および<b>そこから辿れるフィールドの型</b>で、
    ///    いまは <c>HouseMiniGameNetworkSync</c> の Rpc がこの型を直接受けている。
    ///    ⚠️ 別の型に包んでもフィールドとして辿れるので書き手は作られる（weaver は
    ///       public フィールドを再帰的にたどる）。危ないのは、この型が<b>どの
    ///       ネットワーク署名からも辿れなくなった</b>ときで、そのとき Mirror は例外ではなく
    ///       <c>Debug.LogError</c> を出して書き込みを黙って捨てる。ここは
    ///       「往復した値が違う」ではなく「書き手が見つからない」という別の顔で落ちる。
    /// </summary>
    public sealed class GalaxyPioneerStateNetworkTests
    {
        private const ulong P1 = 1001UL;
        private const ulong P2 = 1002UL;

        /// <summary>Mirror の書き手と読み手を実際に通す。</summary>
        private static GalaxyPioneerState RoundTrip(GalaxyPioneerState state)
        {
            using (NetworkWriterPooled writer = NetworkWriterPool.Get())
            {
                writer.Write(state);

                using (NetworkReaderPooled reader = NetworkReaderPool.Get(writer.ToArray()))
                {
                    GalaxyPioneerState back = reader.Read<GalaxyPioneerState>();

                    // ⚠️ 読み残しが無いことも見ること。読み手が途中で止まっていても、
                    //    そこまでの値は一致するので、突き合わせだけでは気付けない。
                    Assert.AreEqual(
                        0, reader.Remaining,
                        "読み残しがある（書いた量と読んだ量が食い違っている）");

                    return back;
                }
            }
        }

        private static void AssertSame(in GalaxyPioneerState a, in GalaxyPioneerState b, string what)
        {
            Assert.AreEqual(a.Phase, b.Phase, $"{what}: Phase");
            Assert.AreEqual(a.Floor, b.Floor, $"{what}: Floor");
            Assert.AreEqual(a.Turn, b.Turn, $"{what}: Turn");
            Assert.AreEqual(a.Score, b.Score, $"{what}: Score");
            Assert.AreEqual(a.Cleared, b.Cleared, $"{what}: Cleared");
            Assert.AreEqual(a.ReturnScore, b.ReturnScore, $"{what}: ReturnScore");
            Assert.AreEqual(a.EnrageLevel, b.EnrageLevel, $"{what}: EnrageLevel");
            Assert.AreEqual(a.AdaptHardening, b.AdaptHardening, $"{what}: AdaptHardening");
            Assert.AreEqual(a.AdaptToxicity, b.AdaptToxicity, $"{what}: AdaptToxicity");

            CollectionAssert.AreEqual(a.MemberSteamIds, b.MemberSteamIds, $"{what}: MemberSteamIds");
            CollectionAssert.AreEqual(a.MemberPresent, b.MemberPresent, $"{what}: MemberPresent");
            CollectionAssert.AreEqual(a.MemberNames, b.MemberNames, $"{what}: MemberNames");
            CollectionAssert.AreEqual(a.MemberHp, b.MemberHp, $"{what}: MemberHp");
            CollectionAssert.AreEqual(a.MemberMaxHp, b.MemberMaxHp, $"{what}: MemberMaxHp");
            CollectionAssert.AreEqual(a.MemberLevel, b.MemberLevel, $"{what}: MemberLevel");
            CollectionAssert.AreEqual(a.MemberEnergy, b.MemberEnergy, $"{what}: MemberEnergy");
            CollectionAssert.AreEqual(
                a.MemberWeakenTurns, b.MemberWeakenTurns, $"{what}: MemberWeakenTurns");
            CollectionAssert.AreEqual(a.MemberCommands, b.MemberCommands, $"{what}: MemberCommands");
            CollectionAssert.AreEqual(
                a.MemberCommandTargets, b.MemberCommandTargets, $"{what}: MemberCommandTargets");

            // 第 3 段階で足した 2 本。ここが抜けると、ゲストの画面に強化の 3 択が出ない
            CollectionAssert.AreEqual(
                a.MemberUpgradeOffers, b.MemberUpgradeOffers, $"{what}: MemberUpgradeOffers");
            CollectionAssert.AreEqual(
                a.MemberUpgradeStacks, b.MemberUpgradeStacks, $"{what}: MemberUpgradeStacks");

            CollectionAssert.AreEqual(a.EnemyKinds, b.EnemyKinds, $"{what}: EnemyKinds");
            CollectionAssert.AreEqual(a.EnemyHp, b.EnemyHp, $"{what}: EnemyHp");
            CollectionAssert.AreEqual(a.EnemyMaxHp, b.EnemyMaxHp, $"{what}: EnemyMaxHp");
            CollectionAssert.AreEqual(a.EnemyIntents, b.EnemyIntents, $"{what}: EnemyIntents");
            CollectionAssert.AreEqual(
                a.EnemyIntentValues, b.EnemyIntentValues, $"{what}: EnemyIntentValues");

            int logCount = a.Log != null ? a.Log.Length : -1;
            Assert.AreEqual(logCount, b.Log != null ? b.Log.Length : -1, $"{what}: Log の件数");

            if (a.Log == null) return;

            for (int i = 0; i < a.Log.Length; i++)
            {
                Assert.AreEqual(a.Log[i].Code, b.Log[i].Code, $"{what}: Log[{i}].Code");
                Assert.AreEqual(
                    a.Log[i].MemberIndex, b.Log[i].MemberIndex, $"{what}: Log[{i}].MemberIndex");
                Assert.AreEqual(
                    a.Log[i].TargetMember, b.Log[i].TargetMember, $"{what}: Log[{i}].TargetMember");
                Assert.AreEqual(
                    a.Log[i].EnemyKind, b.Log[i].EnemyKind, $"{what}: Log[{i}].EnemyKind");
                Assert.AreEqual(a.Log[i].Amount, b.Log[i].Amount, $"{what}: Log[{i}].Amount");
            }
        }

        /// <summary>戦闘を進めて、強化を選ぶ段階の状態を作る。作れなければ null。</summary>
        private static GalaxyPioneerBattle PlayToUpgrading(int seed, params ulong[] members)
        {
            var battle = new GalaxyPioneerBattle();
            for (int i = 0; i < members.Length; i++) battle.TryJoin(members[i], "P" + i);
            if (!battle.TryStart(seed)) return null;

            int submits = 0;
            while (battle.Phase == PioneerPhase.Battle && submits++ < 2000)
            {
                GalaxyPioneerState state = battle.BuildState();

                int member = -1;
                for (int i = 0; i < state.MemberSteamIds.Length; i++)
                {
                    if (state.MemberPresent[i] && state.MemberHp[i] > 0
                        && state.MemberCommands[i] == (int)PioneerCommand.None)
                    {
                        member = i;
                        break;
                    }
                }
                if (member < 0) break;

                int target = -1;
                for (int e = 0; e < state.EnemyKinds.Length; e++)
                {
                    if (state.EnemyHp[e] > 0) { target = e; break; }
                }

                if (target < 0
                    || !battle.SubmitCommand(
                        state.MemberSteamIds[member], PioneerCommand.Attack, target))
                {
                    battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1);
                }
            }

            return battle.Phase == PioneerPhase.Upgrading ? battle : null;
        }

        [Test]
        public void 強化の段階の状態はMirrorを往復しても同じ値で戻る()
        {
            // ⚠️ 強化の段階で確かめること。提示（MemberUpgradeOffers）が入るのはこの段階だけで、
            //    戦闘中の状態で見ると -1 ばかりの配列を突き合わせて緑になる。
            GalaxyPioneerBattle battle = null;
            for (int seed = 0; seed < 60 && battle == null; seed++) battle = PlayToUpgrading(seed, P1, P2);

            Assert.IsNotNull(battle, "強化の場面が作れず、検証できなかった");

            GalaxyPioneerState state = battle.BuildState();

            // 前提：提示が実際に入っていること（入っていなければ何も確かめていない）
            bool anyOffer = false;
            for (int i = 0; i < state.MemberUpgradeOffers.Length; i++)
            {
                if (GalaxyPioneerContent.IsValidUpgrade(state.MemberUpgradeOffers[i])) anyOffer = true;
            }
            Assert.IsTrue(anyOffer, "提示が 1 つも入っておらず、配信を確かめられない");

            AssertSame(state, RoundTrip(state), "強化の段階");
        }

        [Test]
        public void 強化を選んだあとの状態もMirrorを往復しても同じ値で戻る()
        {
            // ⚠️ 段数（MemberUpgradeStacks）が実際に入っている状態で往復させること。
            //    提示の段階では段数はまだ全部 0 なので、そこだけを見ていると
            //    「段数の書き出しを丸ごと消す」壊し方が緑のまま通る。
            GalaxyPioneerBattle battle = null;
            for (int seed = 0; seed < 60 && battle == null; seed++) battle = PlayToUpgrading(seed, P1, P2);

            Assert.IsNotNull(battle, "強化の場面が作れず、検証できなかった");

            // 待っている隊員に順に取らせて、決断の段階まで進める。
            // ⚠️ 1 周につき 1 人しか取らせないので、上限は「隊の人数」で足りる。
            //    +1 は、最後の 1 人が取って段階が動いたことを見てから抜けるための 1 周ぶん。
            for (int i = 0; i < GalaxyPioneerContent.MAX_MEMBERS + 1; i++)
            {
                if (battle.Phase != PioneerPhase.Upgrading) break;

                GalaxyPioneerState now = battle.BuildState();
                bool took = false;

                for (int m = 0; m < now.MemberSteamIds.Length && !took; m++)
                {
                    if (!now.MemberPresent[m] || now.MemberHp[m] <= 0) continue;
                    if (now.MemberCommands[m] != (int)PioneerCommand.None) continue;

                    int start = m * GalaxyPioneerContent.UPGRADE_CHOICE_COUNT;
                    for (int slot = 0; slot < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; slot++)
                    {
                        if (!GalaxyPioneerContent.IsValidUpgrade(now.MemberUpgradeOffers[start + slot]))
                            continue;

                        took = battle.SubmitCommand(
                            now.MemberSteamIds[m], PioneerCommand.Upgrade, slot);
                        break;
                    }
                }

                if (!took) break;
            }

            GalaxyPioneerState state = battle.BuildState();

            // 前提：段数が実際に積まれていること
            int total = 0;
            for (int i = 0; i < state.MemberUpgradeStacks.Length; i++) total += state.MemberUpgradeStacks[i];
            Assert.Greater(total, 0, "段数が 1 つも積まれておらず、配信を確かめられない");

            AssertSame(state, RoundTrip(state), "強化を選んだあと");
        }

        [Test]
        public void 戦闘中の状態はMirrorを往復しても同じ値で戻る()
        {
            var battle = new GalaxyPioneerBattle();
            battle.TryJoin(P1, "P1");
            battle.TryJoin(P2, "P2");
            Assert.IsTrue(battle.TryStart(7), "開始できなかった");

            GalaxyPioneerState state = battle.BuildState();

            // 前提：敵と予告が入っていること
            Assert.Greater(state.EnemyKinds.Length, 0, "敵が居ない状態で配信を確かめようとしている");
            Assert.AreEqual(
                state.EnemyKinds.Length, state.EnemyIntentValues.Length,
                "予告に添える数値の配列長が敵の数と合っていない");

            AssertSame(state, RoundTrip(state), "戦闘中");
        }

        [Test]
        public void 隊員が一人も居ない状態でも往復できる()
        {
            // ⚠️ 長さ 0 の配列で落ちないこと。誰も居ない盤面はセッションを畳む直前に作られる。
            var battle = new GalaxyPioneerBattle();
            GalaxyPioneerState state = battle.BuildState();

            Assert.AreEqual(0, state.MemberSteamIds.Length, "前提が崩れている（隊員が居る）");
            Assert.AreEqual(0, state.MemberUpgradeOffers.Length, "隊員 0 なのに提示の枠がある");

            AssertSame(state, RoundTrip(state), "隊員 0");
        }

        [Test]
        public void 途中で抜けた席を含む状態も往復できる()
        {
            // ⚠️ 抜けた席は残したまま配る（ログの隊員番号がその並びを指すため）。
            //    席だけ残った状態でも配信が壊れないことを見る。
            GalaxyPioneerBattle battle = null;
            for (int seed = 0; seed < 60 && battle == null; seed++) battle = PlayToUpgrading(seed, P1, P2);

            Assert.IsNotNull(battle, "強化の場面が作れず、検証できなかった");

            battle.Leave(P2);

            GalaxyPioneerState state = battle.BuildState();

            Assert.AreEqual(2, state.MemberPresent.Length, "抜けた席が詰められている");
            Assert.IsFalse(state.MemberPresent[1], "抜けたはずの席が残っている扱いになっていない");

            AssertSame(state, RoundTrip(state), "抜けた席あり");
        }

        [Test]
        public void 配列がnullの状態でも往復できる()
        {
            // ⚠️ 盤面が作る状態に null は入らないが、受け取る側は「壊れた状態が届いても
            //    画面が生き残る」ことを前提に書いてある（GalaxyPioneerUI の配列長の検査）。
            //    その前提が Mirror の往復でも保たれる（null が null で戻る）ことを見ておく。
            var state = new GalaxyPioneerState
            {
                Phase = (int)PioneerPhase.Upgrading,
                Floor = 3,
                Turn = 9,
                Score = 1234,
                Cleared = false,
                ReturnScore = 5678,
                EnrageLevel = 2,
                AdaptHardening = 4,
                AdaptToxicity = 1,
            };

            GalaxyPioneerState back = RoundTrip(state);

            // ⚠️ 一部の配列だけを見ないこと。<see cref="AssertSame"/> は null 同士も
            //    突き合わせられるので、こちらも同じ突き合わせを通すこと。3 本だけ
            //    名指しで見ていると、他の 14 本の扱いが変わっても緑のまま通る
            //    （2026-09-02 のレビューの指摘）。
            AssertSame(state, back, "配列が null");

            Assert.IsNull(back.MemberUpgradeOffers, "null の配列が null で戻っていない");
            Assert.IsNull(back.MemberUpgradeStacks, "null の配列が null で戻っていない");
            Assert.IsNull(back.Log, "null の配列が null で戻っていない");
        }
    }
}
