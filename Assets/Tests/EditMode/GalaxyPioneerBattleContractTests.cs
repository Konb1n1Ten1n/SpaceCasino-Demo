using System.Collections.Generic;
using NUnit.Framework;
using SpaceCasino.House;

namespace SpaceCasino.Tests.EditMode
{
    /// <summary>
    /// 家のミニゲーム「銀河開拓記」の戦闘ロジック（<see cref="GalaxyPioneerBattle"/>）の契約テスト。
    ///
    /// ⚠️ 別実装のシミュレータを書かないこと。本物の <see cref="GalaxyPioneerBattle"/> を
    ///    <b>公開 API だけ</b>（TryJoin / TryStart / SubmitCommand / Leave / BuildState）で回す。
    ///    内部を覗いて確かめると、内部を変えただけでテストが落ちるようになり、
    ///    「遊びとして何が保証されているか」を書いたものではなくなる。
    /// ⚠️ 乱数は <see cref="GalaxyPioneerBattle.TryStart"/> の種で固定される。種を渡さずに
    ///    書くと、たまに落ちるテストになる。
    /// ⚠️ Unity にも Mirror にも触らない層なので EditMode で回せる。Play Mode に
    ///    持っていかないこと（遅くなるだけで、確かめられることは増えない）。
    /// </summary>
    public sealed class GalaxyPioneerBattleContractTests
    {
        private const ulong P1 = 1001UL;
        private const ulong P2 = 1002UL;
        private const ulong P3 = 1003UL;
        private const ulong P4 = 1004UL;
        private const ulong STRANGER = 9999UL;

        /// <summary>種を変えて何度も試すときの回数。</summary>
        private const int SWEEP_RUNS = 120;

        // ------------------------------------------------------------------
        // 補助
        // ------------------------------------------------------------------

        /// <summary>コマンドの選び方。テストごとに差し替える。</summary>
        private delegate PioneerCommand Policy(GalaxyPioneerState state, int member, out int target);

        private static GalaxyPioneerBattle Recruit(params ulong[] members)
        {
            var battle = new GalaxyPioneerBattle();
            for (int i = 0; i < members.Length; i++)
            {
                Assert.IsTrue(battle.TryJoin(members[i], "P" + i), $"{i} 人目の参加が通らなかった");
            }
            return battle;
        }

        private static GalaxyPioneerBattle StartBattle(int seed, params ulong[] members)
        {
            GalaxyPioneerBattle battle = Recruit(members);
            Assert.IsTrue(battle.TryStart(seed), "開始が通らなかった");
            return battle;
        }

        /// <summary>いま手番を待っている隊員の番号。居なければ -1。</summary>
        private static int FindWaitingMember(GalaxyPioneerState state)
        {
            for (int i = 0; i < state.MemberSteamIds.Length; i++)
            {
                if (state.MemberPresent[i] && state.MemberHp[i] > 0 && state.MemberCommands[i] < 0) return i;
            }
            return -1;
        }

        private static int FindWeakestAliveEnemy(GalaxyPioneerState state)
        {
            int best = -1;
            int bestHp = int.MaxValue;
            for (int e = 0; e < state.EnemyKinds.Length; e++)
            {
                if (state.EnemyHp[e] <= 0) continue;
                if (state.EnemyHp[e] >= bestHp) continue;

                bestHp = state.EnemyHp[e];
                best = e;
            }
            return best;
        }

        /// <summary>
        /// そのターンに<b>攻撃を予告している</b>生きた敵の数。
        ///
        /// ⚠️ 効き目を見るテストは、これが 0 のターンだけを見ること。ターンは
        ///    隊員 → 敵 の順に解決するので、回復や立て直しで上がった HP が
        ///    同じターンの敵フェーズでそのまま削られる。混ぜると、回復の実装が
        ///    正しくても<b>無関係な敵の火力調整で赤くなる</b>テストになる。
        /// </summary>
        private static int CountAttackIntents(GalaxyPioneerState state)
        {
            int count = 0;

            for (int e = 0; e < state.EnemyKinds.Length; e++)
            {
                if (state.EnemyHp[e] <= 0) continue;

                var intent = (PioneerEnemyIntent)state.EnemyIntents[e];
                if (intent == PioneerEnemyIntent.Strike
                    || intent == PioneerEnemyIntent.Sweep
                    || intent == PioneerEnemyIntent.Heavy
                    // ⚠️ 自壊も「予告された攻撃」である。数え落とすと、自壊した
                    //    ターンが「攻撃の予告が無いのに HP が減った」と読まれる。
                    || intent == PioneerEnemyIntent.Burst
                    // ⚠️ 反射もここに数えること。返ってくるのは<b>こちらが殴ったとき</b>
                    //    だけだが、予告した turn に HP が減りうるという点では同じで、
                    //    数え落とすと予告どおりの反射が「不意打ち」に見えてしまう。
                    || intent == PioneerEnemyIntent.Reflect)
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountAliveEnemies(GalaxyPioneerState state)
        {
            int count = 0;
            for (int e = 0; e < state.EnemyKinds.Length; e++)
            {
                if (state.EnemyHp[e] > 0) count++;
            }
            return count;
        }

        private static PioneerCommand GuardOnly(GalaxyPioneerState state, int member, out int target)
        {
            target = -1;
            return PioneerCommand.Guard;
        }

        private static PioneerCommand AttackWeakest(GalaxyPioneerState state, int member, out int target)
        {
            target = FindWeakestAliveEnemy(state);
            if (target < 0) return PioneerCommand.Guard;

            return PioneerCommand.Attack;
        }

        /// <summary>戦闘・強化・決断のいずれかで、まだ走行が続いているか。</summary>
        private static bool IsRunning(GalaxyPioneerBattle battle)
            => battle.Phase == PioneerPhase.Battle
            || battle.Phase == PioneerPhase.Deciding
            || battle.Phase == PioneerPhase.Upgrading;

        /// <summary>
        /// 区画のあいだの段階（強化・決断）を 1 手ぶん進める。進めたなら true。
        ///
        /// ⚠️ 場面を探すループには必ず挟むこと。挟まないと最初の区画クリアで
        ///    <c>Phase == Battle</c> が崩れてループが抜け、<b>区画 1 しか見ない</b>
        ///    テストになる。区画 1 は敵 1 体で種別も岩塊だけなので、倒れた敵・
        ///    倒れた隊員・弱体や回復の予告がどれも現れない。実際、挟み忘れた状態では
        ///    5 本が「場面が見つからず検証できなかった」で落ちた。
        /// ⚠️ 強化の段階も必ず通すこと（2026-09-02 に区画クリアの手前へ挟まった）。
        ///    決断だけを見ていると、区画 1 の強化選びでループが止まり、上と同じ穴が開く。
        /// </summary>
        private static bool AdvanceBetweenFloors(GalaxyPioneerBattle battle)
        {
            if (battle.Phase == PioneerPhase.Upgrading) return TakeOneUpgrade(battle);
            if (battle.Phase != PioneerPhase.Deciding) return false;

            GalaxyPioneerState state = battle.BuildState();
            int member = FindWaitingMember(state);
            if (member < 0) return false;

            return battle.SubmitCommand(
                state.MemberSteamIds[member], PioneerCommand.Advance, -1);
        }

        /// <summary>
        /// 強化の段階で、待っている隊員 1 人に先頭の提示を取らせる。取らせたなら true。
        ///
        /// ⚠️ 提示が空の隊員は待ちに数えられていないので、<see cref="FindWaitingMember"/> が
        ///    その人を返しても受理されない。受理されなかったことをそのまま返し、
        ///    呼び出し側のループが空回りしないようにすること。
        /// </summary>
        private static bool TakeOneUpgrade(GalaxyPioneerBattle battle)
        {
            GalaxyPioneerState state = battle.BuildState();

            // ⚠️ 先頭の未選択者だけを見ないこと。取り切って提示が空の隊員は
            //    いつまでも未選択のまま残るので、その人を掴むとループが空回りする。
            for (int member = 0; member < state.MemberSteamIds.Length; member++)
            {
                if (!state.MemberPresent[member] || state.MemberHp[member] <= 0) continue;
                if (state.MemberCommands[member] != (int)PioneerCommand.None) continue;

                int slot = FindFirstOfferSlot(state, member);
                if (slot < 0) continue;

                return battle.SubmitCommand(
                    state.MemberSteamIds[member], PioneerCommand.Upgrade, slot);
            }

            return false;
        }

        /// <summary>そのログコードが直近のログに含まれているか（ログは LOG_CAPACITY 件の巻き取り式）。</summary>
        private static bool HasLog(GalaxyPioneerState state, PioneerLogCode code)
        {
            if (state.Log == null) return false;
            for (int i = 0; i < state.Log.Length; i++)
            {
                if (state.Log[i].Code == (int)code) return true;
            }
            return false;
        }

        /// <summary>
        /// 強化の段階で、待っている隊員 1 人に<b>攻撃寄り</b>の札を優先して取らせる。
        /// 攻撃寄りが無ければ粘り寄りでない札、それも無ければ先頭の札。取らせたなら true。
        /// ⚠️ 傾向適応のテストで使う。先頭の札を無条件に取ると、粘り寄りの札（重み 4）を
        ///    何枚か引いただけで「攻め続けた」にならず、閾値の際でテストが揺れる。
        /// </summary>
        private static bool TakeOffensiveUpgrade(GalaxyPioneerBattle battle)
        {
            GalaxyPioneerState state = battle.BuildState();

            for (int member = 0; member < state.MemberSteamIds.Length; member++)
            {
                if (!state.MemberPresent[member] || state.MemberHp[member] <= 0) continue;
                if (state.MemberCommands[member] != (int)PioneerCommand.None) continue;

                int start = member * GalaxyPioneerContent.UPGRADE_CHOICE_COUNT;
                int offensive = -1;
                int neutral = -1;
                int first = -1;
                for (int slot = 0; slot < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; slot++)
                {
                    int index = start + slot;
                    if (index >= state.MemberUpgradeOffers.Length) break;
                    int upgrade = state.MemberUpgradeOffers[index];
                    if (!GalaxyPioneerContent.IsValidUpgrade(upgrade)) continue;

                    var kind = (PioneerUpgrade)upgrade;
                    if (first < 0) first = slot;
                    if (offensive < 0 && GalaxyPioneerContent.IsOffensiveUpgrade(kind)) offensive = slot;
                    if (neutral < 0 && !GalaxyPioneerContent.IsSustainUpgrade(kind)) neutral = slot;
                }

                int chosen = offensive >= 0 ? offensive : neutral >= 0 ? neutral : first;
                if (chosen < 0) continue;

                return battle.SubmitCommand(
                    state.MemberSteamIds[member], PioneerCommand.Upgrade, chosen);
            }

            return false;
        }

        /// <summary>その隊員に提示されている最初の枠。提示が無ければ -1。</summary>
        private static int FindFirstOfferSlot(GalaxyPioneerState state, int member)
        {
            if (state.MemberUpgradeOffers == null || member < 0) return -1;

            int start = member * GalaxyPioneerContent.UPGRADE_CHOICE_COUNT;
            for (int slot = 0; slot < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; slot++)
            {
                int index = start + slot;
                if (index >= state.MemberUpgradeOffers.Length) break;
                if (GalaxyPioneerContent.IsValidUpgrade(state.MemberUpgradeOffers[index])) return slot;
            }
            return -1;
        }

        /// <summary>その隊員が提示された中から特定の強化を選ぶ。提示に無ければ false。</summary>
        private static bool TakeUpgrade(
            GalaxyPioneerBattle battle, int member, PioneerUpgrade upgrade)
        {
            GalaxyPioneerState state = battle.BuildState();
            if (state.MemberUpgradeOffers == null) return false;

            int start = member * GalaxyPioneerContent.UPGRADE_CHOICE_COUNT;
            for (int slot = 0; slot < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; slot++)
            {
                int index = start + slot;
                if (index >= state.MemberUpgradeOffers.Length) break;
                if (state.MemberUpgradeOffers[index] != (int)upgrade) continue;

                return battle.SubmitCommand(
                    state.MemberSteamIds[member], PioneerCommand.Upgrade, slot);
            }
            return false;
        }

        /// <summary>その隊員が積んでいる強化の段数。</summary>
        private static int StackOf(GalaxyPioneerState state, int member, PioneerUpgrade upgrade)
        {
            if (state.MemberUpgradeStacks == null) return 0;

            int index = member * GalaxyPioneerContent.UPGRADE_KIND_COUNT + (int)upgrade;
            return index >= 0 && index < state.MemberUpgradeStacks.Length
                ? state.MemberUpgradeStacks[index]
                : 0;
        }

        /// <summary>
        /// 決着まで回して最後の状態を返す。
        ///
        /// ⚠️ 打ち切りの上限を大きく取ること。「終わらない」を検出するのがこの上限の役目で、
        ///    小さすぎると終わる戦闘まで落とす。
        /// ⚠️ <paramref name="retreatAtFloor"/> を必ず指定できるようにしておくこと。
        ///    区画に終わりが無いので、進み続ける方策では全滅するまで止まらない。
        ///    区画 1 つあたり数ターンなので、止めないとテストが桁違いに遅くなる。
        /// </summary>
        private static GalaxyPioneerState PlayToEnd(
            GalaxyPioneerBattle battle,
            Policy policy,
            int retreatAtFloor = GalaxyPioneerContent.LOOP_FLOOR_COUNT,
            int maxSubmits = 20000)
        {
            int submits = 0;

            while (IsRunning(battle))
            {
                Assert.Less(submits++, maxSubmits, "決着しないまま上限に達した");

                GalaxyPioneerState state = battle.BuildState();
                int member = FindWaitingMember(state);
                if (member < 0) break;

                // ⚠️ 強化を先に見ること。決断の手前に入る段階なので、ここを飛ばすと
                //    「待っている人が居るのに誰も選べない」で break し、決着していない
                //    盤面を最後の状態として返してしまう。
                if ((PioneerPhase)state.Phase == PioneerPhase.Upgrading)
                {
                    // 提示が空の隊員は待ちに数えられていない。取れる人が居なければ
                    // 段階そのものが進むはずなので、ここで空回りしたら止める。
                    Assert.IsTrue(TakeOneUpgrade(battle), "強化を選べないまま止まった");
                    continue;
                }

                if ((PioneerPhase)state.Phase == PioneerPhase.Deciding)
                {
                    PioneerCommand decision = state.Floor >= retreatAtFloor
                        ? PioneerCommand.Retreat
                        : PioneerCommand.Advance;

                    Assert.IsTrue(
                        battle.SubmitCommand(state.MemberSteamIds[member], decision, -1),
                        "進退の決断が受理されなかった");
                    continue;
                }

                PioneerCommand command = policy(state, member, out int target);

                if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                {
                    // 選べない場面ではしゃへいに落とす。しゃへいは対象を取らないので必ず通る
                    Assert.IsTrue(
                        battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1),
                        "しゃへいすら受理されなかった");
                }
            }

            return battle.BuildState();
        }

        // ------------------------------------------------------------------
        // 参加と開始
        // ------------------------------------------------------------------

        [Test]
        public void 募集中は上限まで参加でき_それを超えると断られる()
        {
            var battle = new GalaxyPioneerBattle();

            for (int i = 0; i < GalaxyPioneerContent.MAX_MEMBERS; i++)
            {
                Assert.IsTrue(battle.TryJoin((ulong)(2000 + i), "P" + i), $"{i + 1} 人目が入れなかった");
            }

            Assert.IsFalse(
                battle.TryJoin(3000UL, "あふれた人"),
                "上限を超えて参加できてしまった");
            Assert.AreEqual(GalaxyPioneerContent.MAX_MEMBERS, battle.PresentMemberCount);
        }

        [Test]
        public void 同じ人は二重に参加できない()
        {
            var battle = new GalaxyPioneerBattle();

            Assert.IsTrue(battle.TryJoin(P1, "本人"));
            Assert.IsFalse(battle.TryJoin(P1, "本人をかたる"), "二重参加が通ってしまった");
            Assert.AreEqual(1, battle.PresentMemberCount);
        }

        [Test]
        public void 隊員が居なければ開始できない()
        {
            var battle = new GalaxyPioneerBattle();

            Assert.IsFalse(battle.TryStart(1), "無人で開始できてしまった");
            Assert.AreEqual(PioneerPhase.Recruiting, battle.Phase);
        }

        [Test]
        public void 戦闘中は参加できない()
        {
            GalaxyPioneerBattle battle = StartBattle(1, P1);

            Assert.IsFalse(battle.TryJoin(P2, "乱入"), "戦闘中に参加できてしまった");
        }

        [Test]
        public void 戦闘中に二重で開始できない()
        {
            GalaxyPioneerBattle battle = StartBattle(2, P1);

            Assert.IsFalse(battle.TryStart(3), "戦闘中に開始し直せてしまった");
        }

        [Test]
        public void 募集中に抜けた席は開始時に畳まれる()
        {
            GalaxyPioneerBattle battle = Recruit(P1, P2);
            battle.Leave(P2);

            Assert.AreEqual(1, battle.PresentMemberCount);
            Assert.IsTrue(battle.TryStart(4));

            GalaxyPioneerState state = battle.BuildState();
            Assert.AreEqual(1, state.MemberSteamIds.Length, "抜けた席が畳まれていない");
            Assert.AreEqual(P1, state.MemberSteamIds[0]);
        }

        // ------------------------------------------------------------------
        // コマンドの検証
        // ------------------------------------------------------------------

        [Test]
        public void 戦闘中でなければコマンドは受理されない()
        {
            GalaxyPioneerBattle battle = Recruit(P1);

            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.Guard, -1),
                "募集中にコマンドが通ってしまった");
        }

        [Test]
        public void 未定義のコマンド値は受理されない()
        {
            GalaxyPioneerBattle battle = StartBattle(5, P1);

            Assert.IsFalse(
                battle.SubmitCommand(P1, (PioneerCommand)99, -1),
                "定義に無いコマンドが通ってしまった");
            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.None, -1),
                "未選択を表す値が通ってしまった");
        }

        [Test]
        public void 隊に居ない人のコマンドは受理されない()
        {
            GalaxyPioneerBattle battle = StartBattle(6, P1);

            Assert.IsFalse(
                battle.SubmitCommand(STRANGER, PioneerCommand.Guard, -1),
                "隊に居ない人のコマンドが通ってしまった");
        }

        [Test]
        public void 範囲外の敵は狙えない()
        {
            GalaxyPioneerBattle battle = StartBattle(7, P1);
            GalaxyPioneerState state = battle.BuildState();

            Assert.IsFalse(battle.SubmitCommand(P1, PioneerCommand.Attack, -1), "対象 -1 が通ってしまった");
            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.Attack, state.EnemyKinds.Length),
                "配列の外の敵が通ってしまった");
            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.Attack, int.MaxValue),
                "極端な番号が通ってしまった");
        }

        [Test]
        public void 倒れている敵は狙えない()
        {
            // 敵が 2 体以上いる区画で 1 体だけ倒し、その死体を狙えないことを見る
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2);
                int submits = 0;

                while (IsRunning(battle) && submits < 2000)
                {
                    if (AdvanceBetweenFloors(battle)) continue;

                    GalaxyPioneerState state = battle.BuildState();

                    int dead = -1;
                    for (int e = 0; e < state.EnemyKinds.Length; e++)
                    {
                        if (state.EnemyHp[e] <= 0) { dead = e; break; }
                    }

                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    if (dead >= 0 && CountAliveEnemies(state) > 0)
                    {
                        Assert.IsFalse(
                            battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Attack, dead),
                            $"倒れている敵 {dead} を狙えてしまった（seed {seed}）");
                        return;
                    }

                    submits++;
                    PioneerCommand command = AttackWeakest(state, member, out int target);
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                    {
                        battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1);
                    }
                }
            }

            Assert.Fail("倒れた敵が残っている場面が見つからず、検証できなかった");
        }

        [Test]
        public void 同じターンに二度コマンドを出せない()
        {
            // ⚠️ 2 人以上でないと、1 人目の送信でターンが解決して選択が消えてしまう
            GalaxyPioneerBattle battle = StartBattle(8, P1, P2);

            Assert.IsTrue(battle.SubmitCommand(P1, PioneerCommand.Guard, -1));
            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.Guard, -1),
                "同じターンに選び直せてしまった");
        }

        [Test]
        public void 抜けた相手への補給は受理されない()
        {
            GalaxyPioneerBattle battle = StartBattle(9, P1, P2);

            GalaxyPioneerState before = battle.BuildState();
            int p2Index = -1;
            for (int i = 0; i < before.MemberSteamIds.Length; i++)
            {
                if (before.MemberSteamIds[i] == P2) p2Index = i;
            }
            Assert.GreaterOrEqual(p2Index, 0, "P2 の席が見つからない");

            battle.Leave(P2);

            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.Rest, p2Index),
                "抜けた相手へ補給できてしまった");
        }

        [Test]
        public void エネルギーが足りなければ全体攻撃は選べない()
        {
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2);
                int submits = 0;

                while (IsRunning(battle) && submits++ < 2000)
                {
                    if (AdvanceBetweenFloors(battle)) continue;

                    GalaxyPioneerState state = battle.BuildState();
                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    if (state.MemberEnergy[member] < GalaxyPioneerContent.SKILL_ENERGY_COST)
                    {
                        Assert.IsFalse(
                            battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Skill, -1),
                            $"エネルギー {state.MemberEnergy[member]} で全体攻撃が通ってしまった（seed {seed}）");
                        return;
                    }

                    // エネルギーを使い切らせるため、選べるときは全体攻撃を選ぶ
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Skill, -1))
                    {
                        battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1);
                    }
                }
            }

            Assert.Fail("エネルギー不足の場面が見つからず、検証できなかった");
        }

        [Test]
        public void 対象を取らないコマンドの対象は正規化される()
        {
            GalaxyPioneerBattle battle = StartBattle(10, P1, P2);

            Assert.IsTrue(battle.SubmitCommand(P1, PioneerCommand.Guard, 3), "しゃへいが通らなかった");

            GalaxyPioneerState state = battle.BuildState();
            int p1Index = state.MemberSteamIds[0] == P1 ? 0 : 1;

            Assert.AreEqual(
                -1, state.MemberCommandTargets[p1Index],
                "対象を取らないコマンドに対象が残っている");
        }

        // ------------------------------------------------------------------
        // 進行と終了
        // ------------------------------------------------------------------

        [Test]
        public void しゃへいだけ選び続けても必ず終わる()
        {
            // ⚠️ これが落ちたら、長引かせない仕組み（環境悪化＋打ち切り）が壊れている。
            //    実測では、外すとソロ 60 戦中 45 戦が 500 ターン経っても終わらなかった。
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1);
                GalaxyPioneerState final = PlayToEnd(battle, GuardOnly);

                Assert.AreEqual(
                    PioneerPhase.Result, (PioneerPhase)final.Phase,
                    $"しゃへいだけで決着しなかった（seed {seed}）");
            }
        }

        [Test]
        public void こうげきだけ選び続けても必ず終わる()
        {
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                for (int party = 1; party <= GalaxyPioneerContent.MAX_MEMBERS; party++)
                {
                    var members = new List<ulong>();
                    for (int i = 0; i < party; i++) members.Add((ulong)(4000 + i));

                    GalaxyPioneerBattle battle = StartBattle(seed * 10 + party, members.ToArray());
                    GalaxyPioneerState final = PlayToEnd(battle, AttackWeakest);

                    Assert.AreEqual(
                        PioneerPhase.Result, (PioneerPhase)final.Phase,
                        $"こうげきだけで決着しなかった（seed {seed} / {party} 人）");
                }
            }
        }

        [Test]
        public void 敗北で終わったとき席に残っている隊員のHPは全員0()
        {
            // ⚠️ スコアの HP ボーナスで「抜けても得をしない」が成り立つ前提そのもの。
            //    負けても HP が残る仕様にすると、CalculateHpBonus を触らなくても
            //    「早く抜けた方が得」が戻る。
            int checkedRuns = 0;

            for (int seed = 0; seed < SWEEP_RUNS && checkedRuns < 20; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1);
                GalaxyPioneerState final = PlayToEnd(battle, GuardOnly);

                if (final.Cleared) continue;

                checkedRuns++;
                for (int i = 0; i < final.MemberSteamIds.Length; i++)
                {
                    if (!final.MemberPresent[i]) continue;

                    Assert.AreEqual(
                        0, final.MemberHp[i],
                        $"敗北なのに隊員 {i} の HP が残っている（seed {seed}）");
                }
            }

            Assert.Greater(checkedRuns, 0, "敗北で終わる戦闘が見つからず、検証できなかった");
        }

        [Test]
        public void 全員が抜けたら戦闘は終わる()
        {
            GalaxyPioneerBattle battle = StartBattle(11, P1, P2);

            battle.Leave(P1);
            battle.Leave(P2);

            Assert.AreEqual(0, battle.PresentMemberCount);
            Assert.AreEqual(
                PioneerPhase.Result, battle.Phase,
                "誰も居ないのに戦闘が続いている");
        }

        [Test]
        public void 倒れている隊員はコマンドを出せない()
        {
            // ⚠️ 画面は倒れている人にボタンを出さないが、送信は Command なので UI を通さず叩ける。
            //    ここを開けると、倒れた人が動けたり、ターンの解決が二重に走ったりする。
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2);
                int submits = 0;

                while (IsRunning(battle) && submits++ < 2000)
                {
                    if (AdvanceBetweenFloors(battle)) continue;

                    GalaxyPioneerState state = battle.BuildState();

                    for (int i = 0; i < state.MemberSteamIds.Length; i++)
                    {
                        if (!state.MemberPresent[i] || state.MemberHp[i] > 0) continue;

                        Assert.IsFalse(
                            battle.SubmitCommand(state.MemberSteamIds[i], PioneerCommand.Guard, -1),
                            $"倒れている隊員 {i} がコマンドを出せてしまった（seed {seed}）");
                        return;
                    }

                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    PioneerCommand command = AttackWeakest(state, member, out int target);
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                    {
                        if (!battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                    }
                }
            }

            Assert.Fail("倒れたまま席に残る隊員が居る場面が見つからず、検証できなかった");
        }

        // ------------------------------------------------------------------
        // コマンドの効き目
        //
        // ⚠️ 「選べるか」だけでなく「効いたか」も見ること。受理の判定だけ確かめていると、
        //    全体攻撃が敵を回復する向きに壊れても気付けない。
        // ------------------------------------------------------------------

        [Test]
        public void 全体攻撃は敵のHPを削る()
        {
            // ⚠️ ソロで回すこと。2 人以上だと 1 人が出しただけではターンが解決しないので、
            //    送信の直後に状態を読んでも何も起きておらず、効き目を見られない
            //    （最初こう書いて落とした）。
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1);
                int submits = 0;

                while (IsRunning(battle) && submits++ < 2000)
                {
                    if (AdvanceBetweenFloors(battle)) continue;

                    GalaxyPioneerState state = battle.BuildState();
                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    // 敵が回復を予告していると相殺されるので、そのターンは避ける
                    bool mending = false;
                    int aliveEnemies = 0;
                    int hpBefore = 0;
                    for (int e = 0; e < state.EnemyKinds.Length; e++)
                    {
                        if (state.EnemyHp[e] <= 0) continue;

                        aliveEnemies++;
                        hpBefore += state.EnemyHp[e];
                        if (state.EnemyIntents[e] == (int)PioneerEnemyIntent.Mend) mending = true;
                    }

                    bool usable = state.MemberEnergy[member] >= GalaxyPioneerContent.SKILL_ENERGY_COST;

                    if (usable && !mending && aliveEnemies > 0
                        && battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Skill, -1))
                    {
                        GalaxyPioneerState after = battle.BuildState();

                        int hpAfter = 0;
                        for (int e = 0; e < after.EnemyKinds.Length; e++) hpAfter += after.EnemyHp[e];

                        // 区画が変わっていたら敵の配列ごと入れ替わっているので比べられない
                        if (after.Floor == state.Floor)
                        {
                            Assert.Less(
                                hpAfter, hpBefore,
                                $"全体攻撃を放ったのに敵の HP が減っていない（seed {seed}）");
                            return;
                        }
                        continue;
                    }

                    PioneerCommand command = AttackWeakest(state, member, out int target);
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                    {
                        if (!battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                    }
                }
            }

            Assert.Fail("全体攻撃を試せる場面が見つからず、検証できなかった");
        }

        [Test]
        public void 補給は自分のHPを回復する()
        {
            // ⚠️ ソロで回す理由は 全体攻撃は敵のHPを削る と同じ。
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1);
                int submits = 0;

                while (IsRunning(battle) && submits++ < 2000)
                {
                    if (AdvanceBetweenFloors(battle)) continue;

                    GalaxyPioneerState state = battle.BuildState();
                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    // 同じターンに殴られると差し引きが分からないので、攻撃の予告が無いターンだけ見る
                    bool hurt = state.MemberHp[member] < state.MemberMaxHp[member];

                    if (hurt && CountAttackIntents(state) == 0
                        && battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Rest, member))
                    {
                        GalaxyPioneerState after = battle.BuildState();
                        if (after.Floor == state.Floor && after.MemberPresent[member])
                        {
                            Assert.Greater(
                                after.MemberHp[member], state.MemberHp[member],
                                $"補給したのに HP が増えていない（seed {seed}）");
                            return;
                        }
                        continue;
                    }

                    PioneerCommand command = AttackWeakest(state, member, out int target);
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                    {
                        if (!battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                    }
                }
            }

            Assert.Fail("負傷したまま殴られないターンが見つからず、検証できなかった");
        }

        [Test]
        public void 立て直しで倒れた仲間が復帰する()
        {
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2);
                int submits = 0;

                while (IsRunning(battle) && submits++ < 2000)
                {
                    if (AdvanceBetweenFloors(battle)) continue;

                    GalaxyPioneerState state = battle.BuildState();
                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    int downed = -1;
                    for (int i = 0; i < state.MemberSteamIds.Length; i++)
                    {
                        if (state.MemberPresent[i] && state.MemberHp[i] <= 0) { downed = i; break; }
                    }

                    // ⚠️ 補給のテストと同じガードを必ず掛けること。掛けないと、起こした直後に
                    //    同じターンの敵フェーズで殴り倒され、立て直しが正しくても落ちる。
                    if (downed >= 0
                        && CountAttackIntents(state) == 0
                        && state.MemberEnergy[member] >= GalaxyPioneerContent.REVIVE_ENERGY_COST
                        && battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Rest, downed))
                    {
                        GalaxyPioneerState after = battle.BuildState();
                        if (after.Floor == state.Floor && after.MemberPresent[downed])
                        {
                            Assert.Greater(
                                after.MemberHp[downed], 0,
                                $"立て直したのに倒れたままになっている（seed {seed}）");
                            return;
                        }
                        continue;
                    }

                    PioneerCommand command = AttackWeakest(state, member, out int target);
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                    {
                        if (!battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                    }
                }
            }

            Assert.Fail("倒れた仲間を立て直せる場面が見つからず、検証できなかった");
        }

        // ------------------------------------------------------------------
        // 敵の予告
        // ------------------------------------------------------------------

        [Test]
        public void 開始直後から生きている敵全員に予告が入っている()
        {
            // ⚠️ 予告が空だと、しゃへいを選ぶ判断材料が無い状態で最初のターンが始まる。
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1);
                GalaxyPioneerState state = battle.BuildState();

                for (int e = 0; e < state.EnemyKinds.Length; e++)
                {
                    if (state.EnemyHp[e] <= 0) continue;

                    Assert.AreNotEqual(
                        (int)PioneerEnemyIntent.None, state.EnemyIntents[e],
                        $"敵 {e} の予告が空のまま始まった（seed {seed}）");
                }
            }
        }

        [Test]
        public void 溜めの次のターンは必ず強打になる()
        {
            int observed = 0;

            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2);
                GalaxyPioneerState prev = battle.BuildState();
                int submits = 0;

                while (IsRunning(battle) && submits++ < 2000)
                {
                    if (AdvanceBetweenFloors(battle)) continue;

                    int member = FindWaitingMember(prev);
                    if (member < 0) break;

                    PioneerCommand command = GuardOnly(prev, member, out int target);
                    if (!battle.SubmitCommand(prev.MemberSteamIds[member], command, target)) break;

                    GalaxyPioneerState next = battle.BuildState();

                    // ターンが解決し、かつ同じ区画にいるときだけ、敵の番号が一致する
                    if (next.Turn != prev.Turn && next.Floor == prev.Floor
                        && (PioneerPhase)next.Phase == PioneerPhase.Battle)
                    {
                        for (int e = 0; e < prev.EnemyKinds.Length && e < next.EnemyKinds.Length; e++)
                        {
                            if (prev.EnemyIntents[e] != (int)PioneerEnemyIntent.Charge) continue;
                            if (next.EnemyHp[e] <= 0) continue;

                            observed++;
                            Assert.AreEqual(
                                (int)PioneerEnemyIntent.Heavy, next.EnemyIntents[e],
                                $"溜めの次が強打ではなかった（seed {seed} / 敵 {e}）");
                        }
                    }

                    prev = next;
                }
            }

            Assert.Greater(observed, 0, "溜めが一度も出ず、検証できなかった");
        }

        [Test]
        public void 予告していない攻撃は飛んでこない()
        {
            // ⚠️ 予告した行動を別の行動にすり替えないこと。対象が居なくなったら空振りさせる。
            //
            // ⚠️ ログの増分で見ないこと。ログは LOG_CAPACITY（8 件）の巻き取り式なので、
            //    「前回の件数から今回の件数まで」を index で数える書き方は、飽和した瞬間に
            //    一度も回らなくなる。実測では解決したターンの 92.5% が既に飽和していて、
            //    その書き方は<b>何も確かめないまま緑になっていた</b>。
            //    代わりに隊員の HP を見る。攻撃を予告した敵が 0 のターンに誰かの HP が
            //    減っていたら、予告していない攻撃が飛んだということである。
            // ⚠️ しゃへいだけで回さないこと。敵を削らないと区画が進まず、回復役や
            //    弱体役の出てくる後半の区画に一度も到達しない。
            //
            // ⚠️ このテストが見張れる範囲には限界がある。攻撃を予告した敵が 1 体でも
            //    居るターンは丸ごと対象から外れるので、「岩塊が強打を撃つ裏で苔獣が
            //    回復の予告を攻撃にすり替える」型は素通しになる。HP だけを見ている以上、
            //    どの敵がやったのかを切り分けられないため。
            //    逆向き（予告したとおりに動いたか）は 弱体を予告した敵は実際に弱体させる が持つ。
            //    回復の予告について同じ形のテストは、傷ついた敵が居るターンに回復予告が
            //    そろう場面を実測で見つけられず（2 人・200 種で 0 件）、まだ書けていない。
            int watchedTurns = 0;
            int softIntents = 0;

            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2, P3, P4);
                GalaxyPioneerState prev = battle.BuildState();
                int submits = 0;

                while (IsRunning(battle) && submits++ < 2000)
                {
                    if (AdvanceBetweenFloors(battle)) continue;

                    int member = FindWaitingMember(prev);
                    if (member < 0) break;

                    int attackIntents = CountAttackIntents(prev);
                    for (int e = 0; e < prev.EnemyKinds.Length; e++)
                    {
                        if (prev.EnemyHp[e] <= 0) continue;

                        var intent = (PioneerEnemyIntent)prev.EnemyIntents[e];
                        if (intent == PioneerEnemyIntent.Mend || intent == PioneerEnemyIntent.Weaken)
                        {
                            softIntents++;
                        }
                    }

                    PioneerCommand command = AttackWeakest(prev, member, out int target);
                    if (!battle.SubmitCommand(prev.MemberSteamIds[member], command, target))
                    {
                        if (!battle.SubmitCommand(prev.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                    }

                    GalaxyPioneerState next = battle.BuildState();

                    // ⚠️ 区画が変わったターンは外すこと。立て直しで HP が動くので混ざる。
                    // ⚠️ 硬限界で打ち切られたターンも外すこと。打ち切りは予告なしに全員の HP を
                    //    0 にする（仕様）。強化を無限にして敵を伸ばした 2026-09-03 以降は、
                    //    4 人でも 2,000 手のうちに打ち切りへ届く走行がある。
                    //    ⚠️ 「走行が終わったターン」で外さないこと。予告なしの一撃で全滅した
                    //       ターンも走行が終わるので、このテストが最も見たい最悪の形が抜ける
                    //       （2026-09-03 のレビュー指摘）。打ち切りのログで見分ける。
                    if (next.Turn != prev.Turn && next.Floor == prev.Floor && attackIntents == 0
                        && !HasLog(next, PioneerLogCode.FloorTimeout))
                    {
                        watchedTurns++;
                        for (int i = 0; i < prev.MemberSteamIds.Length && i < next.MemberSteamIds.Length; i++)
                        {
                            if (!prev.MemberPresent[i] || !next.MemberPresent[i]) continue;

                            Assert.GreaterOrEqual(
                                next.MemberHp[i], prev.MemberHp[i],
                                $"攻撃の予告が無いターンに隊員 {i} の HP が減った（seed {seed}）");
                        }
                    }

                    prev = next;
                }
            }

            Assert.Greater(watchedTurns, 0, "攻撃の予告が無いターンが見つからず、検証できなかった");
            Assert.Greater(softIntents, 0, "回復・弱体の予告が一度も出ず、すり替えを検証できなかった");
        }

        [Test]
        public void 弱体を予告した敵は実際に弱体させる()
        {
            // ⚠️ 上のテストは「予告していない攻撃が飛んでこない」しか見ていない。
            //    逆向き（予告したのに何もしない／別のことをする）を見るのがこちら。
            int observed = 0;

            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2);
                GalaxyPioneerState prev = battle.BuildState();
                int submits = 0;

                while (IsRunning(battle) && submits++ < 2000)
                {
                    if (AdvanceBetweenFloors(battle)) continue;

                    int member = FindWaitingMember(prev);
                    if (member < 0) break;

                    int announcer = -1;
                    for (int e = 0; e < prev.EnemyKinds.Length; e++)
                    {
                        if (prev.EnemyHp[e] <= 0) continue;
                        if (prev.EnemyIntents[e] == (int)PioneerEnemyIntent.Weaken) announcer = e;
                    }

                    int weakenable = 0;
                    for (int i = 0; i < prev.MemberSteamIds.Length; i++)
                    {
                        if (prev.MemberPresent[i] && prev.MemberHp[i] > 0 && prev.MemberWeakenTurns[i] <= 0)
                        {
                            weakenable++;
                        }
                    }

                    PioneerCommand command = AttackWeakest(prev, member, out int target);
                    if (!battle.SubmitCommand(prev.MemberSteamIds[member], command, target))
                    {
                        if (!battle.SubmitCommand(prev.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                    }

                    GalaxyPioneerState next = battle.BuildState();

                    // ⚠️ 予告した敵が隊員の手番で倒されたら空振りが正しい。生き残った場合だけ見る。
                    bool announcerSurvived = announcer >= 0
                        && announcer < next.EnemyHp.Length
                        && next.EnemyHp[announcer] > 0;

                    if (announcerSurvived && weakenable > 0
                        && next.Turn != prev.Turn && next.Floor == prev.Floor)
                    {
                        bool weakened = false;
                        for (int i = 0; i < prev.MemberSteamIds.Length && i < next.MemberSteamIds.Length; i++)
                        {
                            if (next.MemberWeakenTurns[i] > prev.MemberWeakenTurns[i]) weakened = true;
                        }

                        observed++;
                        Assert.IsTrue(
                            weakened,
                            $"弱体を予告し、対象も居たのに誰も弱体しなかった（seed {seed}）");
                    }

                    prev = next;
                }
            }

            Assert.Greater(observed, 0, "弱体の予告と対象がそろう場面が見つからず、検証できなかった");
        }

        // ------------------------------------------------------------------
        // スコア
        // ------------------------------------------------------------------

        [Test]
        public void 決断の直前に抜けてもHPの取り分は増えない()
        {
            // ⚠️ これが落ちたら CalculateHpBonus の「抜けても得をしない」が壊れている。
            //    分母から外すと瀕死の離脱で残った側が得をし、抜けた時点の HP を分子に
            //    入れると今度は元気なうちに抜けるのが得になる。どちらの向きも許さない。
            //
            // ⚠️ 離脱するのは<b>戦闘が終わったあと</b>（決断の最中）にすること。戦闘の
            //    途中で抜けさせると、残った側が受ける攻撃の数が変わって戦いそのものが
            //    分岐し、点の差が HP の取り分によるものか偶然かを区別できなくなる。
            //    決断中の離脱なら、そこまでの戦闘は 2 つの走行で完全に同一で、
            //    差が出るとすれば CalculateHpBonus からしか出ない。
            //
            // ⚠️ ここで確かめられるのは<b>持ち帰った側だけ</b>である。負けたときは
            //    この加点を足さずに罰の割合を掛けるだけなので、この経路には来ない。
            int compared = 0;

            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                int stayed = RunPairToFirstReturn(seed, leaveBeforeDecision: false);
                int left = RunPairToFirstReturn(seed, leaveBeforeDecision: true);

                // どちらかが最初の区画を抜けられずに全滅した種は比べようがない
                if (stayed < 0 || left < 0) continue;

                compared++;
                Assert.LessOrEqual(
                    left, stayed,
                    $"決断の直前に抜けた方が高い点になった（seed {seed} / 抜けた {left} > 残った {stayed}）");
            }

            Assert.Greater(compared, 0, "比べられる種が 1 つも無く、検証できなかった");
        }

        /// <summary>
        /// 2 人で最初の区画を殴り倒し、決断で持ち帰る。<paramref name="leaveBeforeDecision"/>
        /// が真なら、決断へ移った直後に P2 が抜ける。確定した点を返す（全滅したら -1）。
        /// </summary>
        private static int RunPairToFirstReturn(int seed, bool leaveBeforeDecision)
        {
            GalaxyPioneerBattle battle = StartBattle(seed, P1, P2);
            bool left = false;
            int submits = 0;

            while (IsRunning(battle))
            {
                if (submits++ > 20000) break;

                GalaxyPioneerState state = battle.BuildState();

                // 強化は決断の手前に入る。ここを通さないと決断まで辿り着かない
                if ((PioneerPhase)state.Phase == PioneerPhase.Upgrading)
                {
                    if (!TakeOneUpgrade(battle)) break;
                    continue;
                }

                if ((PioneerPhase)state.Phase == PioneerPhase.Deciding)
                {
                    if (leaveBeforeDecision && !left)
                    {
                        battle.Leave(P2);
                        left = true;
                        continue;
                    }

                    int decider = FindWaitingMember(battle.BuildState());
                    if (decider < 0) break;

                    battle.SubmitCommand(
                        battle.BuildState().MemberSteamIds[decider], PioneerCommand.Retreat, -1);
                    continue;
                }

                int member = FindWaitingMember(state);
                if (member < 0) break;

                PioneerCommand command = AttackWeakest(state, member, out int target);
                if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                {
                    if (!battle.SubmitCommand(
                            state.MemberSteamIds[member], PioneerCommand.Guard, -1))
                    {
                        break;
                    }
                }
            }

            GalaxyPioneerState final = battle.BuildState();
            return final.Cleared ? final.Score : -1;
        }

        [Test]
        public void 開始直後はスコアとターンが0で区画は1()
        {
            GalaxyPioneerBattle battle = StartBattle(12, P1);
            GalaxyPioneerState state = battle.BuildState();

            Assert.AreEqual(0, state.Score, "開始直後にスコアが乗っている");
            Assert.AreEqual(0, state.Turn, "開始直後にターンが進んでいる");
            Assert.AreEqual(1, state.Floor, "最初の区画は 1 のはず");
            Assert.IsFalse(state.Cleared);
        }

        [Test]
        public void 持ち帰って終わったときだけClearedが立つ()
        {
            const int RETREAT_AT = 3;
            int cleared = 0;
            int defeated = 0;

            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(
                    seed, P1, P2, P3, P4);
                GalaxyPioneerState final = PlayToEnd(battle, AttackWeakest, retreatAtFloor: RETREAT_AT);

                Assert.AreEqual(PioneerPhase.Result, (PioneerPhase)final.Phase);

                if (final.Cleared)
                {
                    cleared++;

                    // ⚠️ 「踏破したから最終区画に居る」ではない。終わりが無いので、
                    //    持ち帰ると決めた区画がそのまま到達点になる。
                    Assert.AreEqual(
                        RETREAT_AT, final.Floor,
                        $"持ち帰ったのに、決めた区画と到達点が食い違う（seed {seed}）");
                }
                else
                {
                    defeated++;
                }
            }

            Assert.Greater(cleared, 0, "一度も持ち帰れず、検証できなかった");

            // ⚠️ 敗北の数は Assert しないこと。4 人でこうげき連打なら踏破率は 99.9% で、
            //    敗北が 0 件でも仕様どおりである。「対称に見えるから」で
            //    Assert.Greater(defeated, 0) を書くと、正しい調整で落ちるテストになる。
            //    敗北側の確かめは「敗北で終わったとき席に残っている隊員の HP は全員 0」が持つ。
            _ = defeated;
        }

        // ------------------------------------------------------------------
        // 進退の決断（周回制）
        // ------------------------------------------------------------------

        /// <summary>
        /// 最初の区画を殴り倒して、進退の決断まで進める。
        /// ⚠️ 強化の段階を素通りさせること。区画クリアの直後に挟まるので、戦闘だけ回して
        ///    止めると Deciding ではなく Upgrading で返り、決断のテストが軒並み
        ///    「場面が作れなかった」になる。
        /// </summary>
        private static GalaxyPioneerBattle PlayToFirstDecision(int seed, params ulong[] members)
        {
            GalaxyPioneerBattle battle = StartBattle(seed, members);
            int submits = 0;

            while (battle.Phase == PioneerPhase.Battle && submits++ < 2000)
            {
                GalaxyPioneerState state = battle.BuildState();
                int member = FindWaitingMember(state);
                if (member < 0) break;

                PioneerCommand command = AttackWeakest(state, member, out int target);
                if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                {
                    battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1);
                }
            }

            while (battle.Phase == PioneerPhase.Upgrading && submits++ < 2000)
            {
                if (!TakeOneUpgrade(battle)) break;
            }

            return battle;
        }

        [Test]
        public void 区画を抜けても勝手に次へは進まない()
        {
            // ⚠️ これが落ちたら押し引きが丸ごと消えている。決断を挟まずに次の区画へ入ると、
            //    失うものが無いので進み続けるのが常に正解になる。
            int reached = 0;

            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = PlayToFirstDecision(seed, P1, P2);
                if (battle.Phase != PioneerPhase.Deciding) continue;

                reached++;
                GalaxyPioneerState state = battle.BuildState();

                Assert.AreEqual(1, state.Floor, $"決断のときに区画が先へ進んでいる（seed {seed}）");
                Assert.Greater(
                    state.ReturnScore, state.Score,
                    "持ち帰ったときの点が、いまの点を上回っていない（帰還の加点が乗っていない）");

                // ⚠️ 「上回っている」だけでは足りない。帰還の加点さえ乗っていれば通るので、
                //    残り HP の加点が抜けても丸めが変わっても検出できない。画面はこの値を
                //    「いま持ち帰ると N 点」と<b>断言して出す</b>ので、実際に持ち帰った点と
                //    完全に一致しなければ画面が嘘をつくことになる。必ず突き合わせること。
                int predicted = state.ReturnScore;
                Assert.IsTrue(
                    battle.SubmitCommand(state.MemberSteamIds[0], PioneerCommand.Retreat, -1),
                    "決断中に持ち帰るが通らなかった");

                Assert.AreEqual(
                    predicted, battle.BuildState().Score,
                    $"画面に出す予告と、実際に確定した点が食い違う（seed {seed}）");
            }

            Assert.Greater(reached, 0, "一度も決断に到達せず、検証できなかった");
        }

        [Test]
        public void 段階と食い違うコマンドは受理されない()
        {
            // ⚠️ 段階とコマンドの種類は必ず突き合わせること。片方しか見ないと、
            //    戦闘中に「持ち帰る」で区画を飛ばせるし、決断中に「こうげき」で
            //    敵の居ない盤面を殴らせることになる。
            GalaxyPioneerBattle fighting = StartBattle(21, P1);
            Assert.IsFalse(
                fighting.SubmitCommand(P1, PioneerCommand.Retreat, -1),
                "戦闘中に持ち帰るが通ってしまった");
            Assert.IsFalse(
                fighting.SubmitCommand(P1, PioneerCommand.Advance, -1),
                "戦闘中に進むが通ってしまった");

            GalaxyPioneerBattle deciding = null;
            for (int seed = 0; seed < SWEEP_RUNS && deciding == null; seed++)
            {
                GalaxyPioneerBattle candidate = PlayToFirstDecision(seed, P1);
                if (candidate.Phase == PioneerPhase.Deciding) deciding = candidate;
            }
            Assert.IsNotNull(deciding, "決断の場面が作れず、検証できなかった");

            Assert.IsFalse(
                deciding.SubmitCommand(P1, PioneerCommand.Attack, 0),
                "決断中にこうげきが通ってしまった");
            Assert.IsFalse(
                deciding.SubmitCommand(P1, PioneerCommand.Guard, -1),
                "決断中にしゃへいが通ってしまった");

            Assert.IsTrue(
                deciding.SubmitCommand(P1, PioneerCommand.Retreat, -1),
                "決断中に持ち帰るが通らなかった");
        }

        [Test]
        public void 一人でも持ち帰るを選べば隊は持ち帰る()
        {
            // ⚠️ 多数決にしないこと（2026-09-01 のユーザー判断）。誰か 1 人が危ないと
            //    思った時点で止められるようにするための決め方で、逆にすると
            //    深く潜りたい 1 人に全員が付き合わされる。
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = PlayToFirstDecision(seed, P1, P2, P3, P4);
                if (battle.Phase != PioneerPhase.Deciding) continue;

                // 3 人が「進む」、最後の 1 人だけ「持ち帰る」
                Assert.IsTrue(battle.SubmitCommand(P1, PioneerCommand.Advance, -1));
                Assert.IsTrue(battle.SubmitCommand(P2, PioneerCommand.Advance, -1));
                Assert.IsTrue(battle.SubmitCommand(P3, PioneerCommand.Advance, -1));

                Assert.AreEqual(
                    PioneerPhase.Deciding, battle.Phase,
                    "全員そろう前に決断が解決してしまった");

                Assert.IsTrue(battle.SubmitCommand(P4, PioneerCommand.Retreat, -1));

                Assert.AreEqual(
                    PioneerPhase.Result, battle.Phase,
                    $"1 人が持ち帰るを選んだのに進んでしまった（seed {seed}）");
                Assert.IsTrue(battle.Cleared, "持ち帰ったのに Cleared が立っていない");
                return;
            }

            Assert.Fail("決断の場面が作れず、検証できなかった");
        }

        [Test]
        public void 全員が進むを選ぶと次の区画へ入る()
        {
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = PlayToFirstDecision(seed, P1, P2);
                if (battle.Phase != PioneerPhase.Deciding) continue;

                Assert.IsTrue(battle.SubmitCommand(P1, PioneerCommand.Advance, -1));
                Assert.IsTrue(battle.SubmitCommand(P2, PioneerCommand.Advance, -1));

                Assert.AreEqual(PioneerPhase.Battle, battle.Phase, "戦闘へ戻っていない");

                GalaxyPioneerState state = battle.BuildState();
                Assert.AreEqual(2, state.Floor, "次の区画へ入っていない");
                Assert.Greater(state.EnemyKinds.Length, 0, "次の区画に敵が居ない");

                // ⚠️ 予告は区画に入った時点で入っていること。空だと、しゃへいを選ぶ
                //    判断材料が無いまま最初のターンが始まる。
                for (int e = 0; e < state.EnemyKinds.Length; e++)
                {
                    Assert.AreNotEqual(
                        (int)PioneerEnemyIntent.None, state.EnemyIntents[e],
                        "区画に入った直後に予告が空の敵が居る");
                }
                return;
            }

            Assert.Fail("決断の場面が作れず、検証できなかった");
        }

        [Test]
        public void 決断中に全員抜けたら失敗として畳まれる()
        {
            // ⚠️ 成功にしないこと。持ち帰る意思表示が無いまま席を立っているので、
            //    成功扱いにすると「抜ければ確実に持ち帰れる」抜け道になる。
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = PlayToFirstDecision(seed, P1, P2);
                if (battle.Phase != PioneerPhase.Deciding) continue;

                battle.Leave(P1);
                Assert.AreEqual(PioneerPhase.Deciding, battle.Phase, "1 人抜けただけで畳まれた");

                battle.Leave(P2);
                Assert.AreEqual(PioneerPhase.Result, battle.Phase, "全員抜けても畳まれていない");
                Assert.IsFalse(battle.Cleared, "全員抜けたのに持ち帰り扱いになっている");
                return;
            }

            Assert.Fail("決断の場面が作れず、検証できなかった");
        }

        [Test]
        public void 全滅すると積んだ点より必ず減る()
        {
            // ⚠️ 「持ち帰った点 > 全滅した点」だけを見ないこと。それは罰を丸ごと外しても
            //    通ってしまう（点は進むあいだ増える一方なので、帰還の加点があるぶん
            //    持ち帰りの方が高くなるのは罰と無関係に成り立つ）。
            //    ここで見るのは<b>負けた瞬間に点が減っていること</b>そのものである。
            //    罰が無ければ、最後に盤上にあった点を必ず上回るか同じになる。
            int compared = 0;

            for (int seed = 0; seed < SWEEP_RUNS && compared < 20; seed++)
            {
                GalaxyPioneerBattle battle = PlayToFirstDecision(seed, P1);
                if (battle.Phase != PioneerPhase.Deciding) continue;

                // 進む直前に積み上がっていた点。ここから先も点は増える一方なので、
                // 全滅したときの点がこれを下回るのは、罰が掛かったときだけである。
                int carried = battle.BuildState().Score;
                if (carried <= 0) continue;

                // しゃへいだけで進み続ければ、敵を倒せないので必ず打ち切られる
                GalaxyPioneerState lost = PlayToEnd(battle, GuardOnly, retreatAtFloor: int.MaxValue);

                Assert.IsFalse(lost.Cleared, "しゃへいだけで進み続けたのに持ち帰れてしまった");
                Assert.Less(
                    lost.Score, carried,
                    $"全滅したのに、進む直前に積んでいた点より減っていない（seed {seed} / "
                        + $"{carried} → {lost.Score}）");

                compared++;
            }

            Assert.Greater(compared, 0, "決断の場面が作れず、検証できなかった");
        }

        [Test]
        public void 持ち帰るを選んだ本人が抜けてもその意思は消えない()
        {
            // ⚠️ 「1 人でも持ち帰るを選べば持ち帰る」は、押した本人がそのまま端末を
            //    離れても成り立たなければ意味が無い。押してから閉じるのは自然な流れで、
            //    そこだけ意思が消えると、残った人が知らないうちに深く連れて行かれる。
            //    受理した時点で成立させることで塞いでいる（SubmitCommand の注記）。
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = PlayToFirstDecision(seed, P1, P2);
                if (battle.Phase != PioneerPhase.Deciding) continue;

                Assert.IsTrue(battle.SubmitCommand(P1, PioneerCommand.Retreat, -1));

                // 受理した時点で成立するので、もう相手を待っていない
                Assert.AreEqual(
                    PioneerPhase.Result, battle.Phase,
                    "持ち帰るを受理したのに、まだ相手を待っている");
                Assert.IsTrue(battle.Cleared, "持ち帰ったのに Cleared が立っていない");

                // 押した本人が抜けても結果は動かない
                battle.Leave(P1);
                Assert.AreEqual(PioneerPhase.Result, battle.Phase, "離脱で結果が覆った");
                Assert.IsTrue(battle.Cleared, "離脱で持ち帰りが取り消された");

                // 残った人が「進む」を出しても、もう進まない
                Assert.IsFalse(
                    battle.SubmitCommand(P2, PioneerCommand.Advance, -1),
                    "結果画面なのに進むが受理された");
                return;
            }

            Assert.Fail("決断の場面が作れず、検証できなかった");
        }

        [Test]
        public void 点の飽和は上限を越えた値を切り詰める()
        {
            // ⚠️ 実際に遊んで飽和させることはできない。区画クリア点だけで int に届くのは
            //    約 4,144 区画で、実測の到達深度は最大 40 区画である。だから
            //    「普通に遊んで上限を越えなかった」を見るテストは<b>飽和の行を消しても通る</b>
            //    （実際そう書いて 1 度指摘された）。切り詰めそのものを直に確かめること。
            Assert.AreEqual(
                GalaxyPioneerContent.SCORE_MAX,
                GalaxyPioneerContent.ClampScore(GalaxyPioneerContent.SCORE_MAX),
                "上限ちょうどが変わってしまう");
            Assert.AreEqual(
                GalaxyPioneerContent.SCORE_MAX,
                GalaxyPioneerContent.ClampScore((long)GalaxyPioneerContent.SCORE_MAX + 1),
                "上限を 1 越えた値が切り詰められない");
            Assert.AreEqual(
                GalaxyPioneerContent.SCORE_MAX,
                GalaxyPioneerContent.ClampScore(long.MaxValue),
                "int を大きく越えた値が切り詰められない");

            // ⚠️ 負を 0 に倒すことも見ること。倒さないと、万一負になった値が
            //    そのままセーブのハイスコアへ書かれる。
            Assert.AreEqual(0, GalaxyPioneerContent.ClampScore(-1), "負が 0 に倒れない");
            Assert.AreEqual(0, GalaxyPioneerContent.ClampScore(long.MinValue), "負の極値が 0 に倒れない");

            // 範囲内はそのまま通ること（何でも 0 や上限にしてしまう実装を弾く）
            Assert.AreEqual(0, GalaxyPioneerContent.ClampScore(0));
            Assert.AreEqual(1, GalaxyPioneerContent.ClampScore(1));
            Assert.AreEqual(123456, GalaxyPioneerContent.ClampScore(123456));
            Assert.AreEqual(
                GalaxyPioneerContent.SCORE_MAX - 1,
                GalaxyPioneerContent.ClampScore(GalaxyPioneerContent.SCORE_MAX - 1));
        }

        [Test]
        public void 普通に遊んだ範囲では点が負にも上限超えにもならない()
        {
            // ⚠️ 上のテストの代わりにはならない（飽和の行を消しても通る）。
            //    ここで見るのは「加点の経路のどこかで符号や桁が壊れていないか」だけ。
            for (int seed = 0; seed < 20; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2, P3, P4);
                GalaxyPioneerState final = PlayToEnd(battle, AttackWeakest, retreatAtFloor: int.MaxValue);

                Assert.GreaterOrEqual(final.Score, 0, $"点が負になった（seed {seed}）");
                Assert.LessOrEqual(
                    final.Score, GalaxyPioneerContent.SCORE_MAX,
                    $"点が上限を越えた（seed {seed}）");
            }
        }

        // ------------------------------------------------------------------
        // 追加した 4 種の敵
        // ------------------------------------------------------------------

        /// <summary>
        /// その種別の敵が出る場面を、種を振って探す。見つからなければ null。
        ///
        /// ⚠️ <b>ソロで探すこと。</b>2 人以上だと、1 人がコマンドを出しただけでは
        ///    ターンが解決せず盤面が動かない。効き目を見るテストを 2 人で書いて
        ///    「何も起きない」を 4 本まとめて踏んだ（2026-09-02）。
        /// ⚠️ 見つからなかったときに黙って通さないこと。呼び出し側で必ず
        ///    <c>Assert.IsNotNull</c> すること。空振りしたまま緑になるのが一番まずい。
        /// </summary>
        /// <param name="minAliveEnemies">生きている敵がこの数以上の場面だけを拾う。</param>
        /// <param name="maxAliveEnemies">生きている敵がこの数以下の場面だけを拾う。</param>
        /// <remarks>
        /// ⚠️ 体数まで指定できるようにしてあるのは飾りではない。ソロの区画は 1〜2 体しか
        ///    出ないので、体数を見ずに探すと、肩代わりを見たいのに<b>敵が 1 体しか居ない</b>
        ///    場面を掴んでしまい、庇う相手が居ないまま空振りする（2026-09-02 に踏んだ）。
        /// </remarks>
        private static GalaxyPioneerBattle FindSoloBattleWith(
            int kind, int maxSeeds, int minAliveEnemies = 1, int maxAliveEnemies = int.MaxValue)
        {
            for (int seed = 0; seed < maxSeeds; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1);
                int submits = 0;

                while (IsRunning(battle) && submits++ < 4000)
                {
                    GalaxyPioneerState state = battle.BuildState();

                    if ((PioneerPhase)state.Phase == PioneerPhase.Battle)
                    {
                        int found = FindEnemyOfKind(state, kind);
                        int alive = CountAliveEnemies(state);
                        if (found >= 0 && alive >= minAliveEnemies && alive <= maxAliveEnemies)
                            return battle;
                    }

                    if (AdvanceBetweenFloors(battle)) continue;

                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    PioneerCommand command = AttackWeakest(state, member, out int target);
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                    {
                        if (!battle.SubmitCommand(
                                state.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                    }
                }
            }

            return null;
        }

        /// <summary>その種別の生きた敵の番号。居なければ -1。</summary>
        private static int FindEnemyOfKind(GalaxyPioneerState state, int kind)
        {
            for (int e = 0; e < state.EnemyKinds.Length; e++)
            {
                if (state.EnemyKinds[e] == kind && state.EnemyHp[e] > 0) return e;
            }
            return -1;
        }

        [Test]
        public void 追加した種別はすべて通常区画に出る()
        {
            // ⚠️ 抽選箱に入れ忘れた種別は、定義だけあって一生出てこない。
            //    実装したつもりで存在しない敵、という壊れ方を塞ぐ。
            int[] wanted =
            {
                GalaxyPioneerContent.KIND_GUARDIAN,
                GalaxyPioneerContent.KIND_BURSTER,
                GalaxyPioneerContent.KIND_REFLECTOR,
                GalaxyPioneerContent.KIND_DRAINER,
            };

            var seen = new HashSet<int>();
            var rng = new System.Random(1234);

            for (int floor = GalaxyPioneerContent.LOOP_FLOOR_COUNT + 1; floor <= 40; floor++)
            {
                if (GalaxyPioneerContent.IsBossFloor(floor)) continue;

                for (int trial = 0; trial < 60; trial++)
                {
                    foreach (int kind in GalaxyPioneerContent.BuildEncounterKinds(floor, 4, rng))
                        seen.Add(kind);
                }
            }

            foreach (int kind in wanted)
            {
                Assert.IsTrue(seen.Contains(kind), $"種別 {kind} が一度も出てこない（抽選箱に入っていない）");
            }
        }

        [Test]
        public void 一周目の編成は既存の四種のままで岩塊に偏らない()
        {
            // ⚠️ 「新しい種別が出ないこと」だけを見ては<b>足りない</b>。それだけだと、
            //    抽選箱を岩塊だけにしても通ってしまう。実際 2026-09-02 に埋め草が
            //    全部岩塊へ寄る形で壊し、4 人でも区画 4 で止まるまで重くなった。
            //    岩塊は最も HP が高く強打も持つので、偏るだけで難度が変わる。
            //    <b>4 種すべてが埋め草として出ること</b>まで見る。
            // ⚠️ 数えるのは<b>埋め草の枠（1 番目以降）だけ</b>にすること。0 番目は区画で
            //    固定された「主役」で、1 周目は岩塊→砂嵐→苔獣→発光菌が必ず出る。
            //    主役まで数えると「4 種すべて出る」が主役だけで自動的に成立し、
            //    抽選箱を岩塊だけに変えても通ってしまう（このテストが塞ぐはずの回帰そのもの）。
            var rng = new System.Random(99);
            var fillCounts = new Dictionary<int, int>();
            int totalFills = 0;
            int maxRolesSeen = 0;

            for (int floor = 1; floor <= GalaxyPioneerContent.LOOP_FLOOR_COUNT; floor++)
            {
                if (GalaxyPioneerContent.IsBossFloor(floor)) continue;

                for (int trial = 0; trial < 400; trial++)
                {
                    int[] kinds = GalaxyPioneerContent.BuildEncounterKinds(floor, 4, rng);
                    int roles = 0;

                    for (int i = 0; i < kinds.Length; i++)
                    {
                        // ⚠️ <b>ぬし（BOSS_KIND）も弾くこと。</b>1 周目の通常区画で許されるのは
                        //    0〜3 の 4 種だけである。`<=` で書くとぬしの混入を見逃す。
                        Assert.Less(
                            kinds[i], GalaxyPioneerContent.BOSS_KIND,
                            $"1 周目の通常区画 {floor} に出てはいけない種別 {kinds[i]} が出た");

                        if (kinds[i] != GalaxyPioneerContent.KIND_ROCK) roles++;

                        if (i == 0) continue;

                        fillCounts.TryGetValue(kinds[i], out int c);
                        fillCounts[kinds[i]] = c + 1;
                        totalFills++;
                    }

                    if (roles > maxRolesSeen) maxRolesSeen = roles;
                }
            }

            Assert.Greater(totalFills, 0, "埋め草の枠が一度も無く、偏りを確かめられなかった");

            // ⚠️ 比率だけでは弱い。役割持ちの枠を 1 つ削る程度の退行（1 周目の上限を
            //    3 → 2 にするなど）は、岩塊率が 58% → 64% に動くだけで比率の網をすり抜ける。
            //    <b>「役割持ち 3 体の編成が起こりうるか」を構造として見る</b>ほうが確実で、
            //    しかも閾値の綱渡りが要らない。1 周目の上限を下げれば、ここが必ず落ちる。
            Assert.AreEqual(
                GalaxyPioneerContent.MAX_ENEMIES, maxRolesSeen,
                $"1 周目に役割持ちが {GalaxyPioneerContent.MAX_ENEMIES} 体そろう編成が一度も出ない"
                    + $"（最大 {maxRolesSeen} 体）。役割持ちの枠が削られている");

            // 抽選箱は {岩塊, 砂嵐, 苔獣, 発光菌} の 4 択。重複した役割持ちは岩塊へ落ちるので、
            // 実測では岩塊 58.0% / 役割持ちが各 13.7〜14.5% に落ち着く
            // （2026-09-02・seed を 40 通り振っても岩塊は 54.6〜57.8% の範囲）。
            // ⚠️ 「岩塊が多すぎないか」だけでは弱い。役割持ちが 1 種でも抽選箱から
            //    抜けたり、ほとんど引かれなくなったりする退行を捕まえるため、
            //    <b>種別ごとに下限</b>を置く。自然値 14% に対して 5% なら十分な余裕がある。
            int[] roleKinds =
            {
                GalaxyPioneerContent.KIND_SANDSTORM,
                GalaxyPioneerContent.KIND_MOSS,
                GalaxyPioneerContent.KIND_FUNGUS,
            };

            foreach (int kind in roleKinds)
            {
                fillCounts.TryGetValue(kind, out int count);
                double ratio = count / (double)totalFills;

                Assert.Greater(
                    ratio, 0.05,
                    $"1 周目の埋め草に種別 {kind} がほとんど出ない（{ratio:P1}）。"
                        + "抽選箱から抜けたか、岩塊へ落とされすぎている");
            }

            fillCounts.TryGetValue(GalaxyPioneerContent.KIND_ROCK, out int rockFills);
            double rockRatio = rockFills / (double)totalFills;
            Assert.Less(
                rockRatio, 0.75,
                $"1 周目の埋め草が岩塊に偏っている（{rockRatio:P0}）");
        }

        [Test]
        public void 役割を持つ種別は一区画に一体まで()
        {
            // ⚠️ とくに砂嵐。毎ターン確定で全体攻撃を撃つので、2 体並ぶと 1 人あたりの
            //    被弾が倍になり、GetEnemySweepAttack が保っている「総量は人数に比例」が
            //    その区画だけ崩れる。自壊種も、複数だと秒読みが重なって避けようがない。
            var rng = new System.Random(4321);

            for (int floor = 1; floor <= 40; floor++)
            {
                for (int trial = 0; trial < 60; trial++)
                {
                    int[] kinds = GalaxyPioneerContent.BuildEncounterKinds(floor, 4, rng);
                    var counts = new Dictionary<int, int>();

                    foreach (int kind in kinds)
                    {
                        counts.TryGetValue(kind, out int c);
                        counts[kind] = c + 1;
                    }

                    foreach (KeyValuePair<int, int> pair in counts)
                    {
                        // 岩塊とぬしだけは例外（岩塊は役割を持たない埋め草）
                        if (pair.Key == GalaxyPioneerContent.KIND_ROCK) continue;
                        if (pair.Key == GalaxyPioneerContent.BOSS_KIND) continue;

                        Assert.AreEqual(
                            1, pair.Value,
                            $"区画 {floor} に種別 {pair.Key} が {pair.Value} 体出た");
                    }
                }
            }
        }

        [Test]
        public void 衛士はかばう予告のときだけ肩代わりする()
        {
            // ⚠️ 常時にしないこと。倒すまで後ろへ手が届かず、狙う順の判断が
            //    「衛士から」の一択に潰れる。庇わない turn が突破口になる。
            //
            // ⚠️ ここは<b>敵の HP</b> で見る。敵の HP は隊員の手番でしか動かないので、
            //    同じターンに敵の手番が挟まっても混ざらない。
            GalaxyPioneerBattle battle = FindSoloBattleWith(
                GalaxyPioneerContent.KIND_GUARDIAN, SWEEP_RUNS, minAliveEnemies: 2);
            Assert.IsNotNull(battle, "衛士の出る場面が作れず、検証できなかった");

            int coveredTurns = 0;
            int openTurns = 0;
            int submits = 0;

            while (IsRunning(battle) && submits++ < 2000)
            {
                if (AdvanceBetweenFloors(battle)) continue;

                GalaxyPioneerState prev = battle.BuildState();
                int guard = FindEnemyOfKind(prev, GalaxyPioneerContent.KIND_GUARDIAN);
                if (guard < 0) break;

                // 衛士以外の生きた敵を狙う。居なければ肩代わりを観測できない
                int other = -1;
                for (int e = 0; e < prev.EnemyKinds.Length; e++)
                {
                    if (e != guard && prev.EnemyHp[e] > 0) { other = e; break; }
                }
                if (other < 0) break;

                int member = FindWaitingMember(prev);
                if (member < 0) break;

                bool covering = (PioneerEnemyIntent)prev.EnemyIntents[guard] == PioneerEnemyIntent.Cover;

                if (!battle.SubmitCommand(prev.MemberSteamIds[member], PioneerCommand.Attack, other))
                    break;

                GalaxyPioneerState next = battle.BuildState();
                if (next.Floor != prev.Floor) break;
                if (next.EnemyHp.Length <= other || next.EnemyHp.Length <= guard) break;

                if (covering)
                {
                    coveredTurns++;
                    Assert.AreEqual(
                        prev.EnemyHp[other], next.EnemyHp[other],
                        "かばうと予告していたのに、狙った敵の HP が減った");
                    Assert.Less(
                        next.EnemyHp[guard], prev.EnemyHp[guard],
                        "かばうと予告していたのに、衛士が肩代わりしていない");
                }
                else
                {
                    openTurns++;
                    Assert.Less(
                        next.EnemyHp[other], prev.EnemyHp[other],
                        "かばうと予告していない turn なのに、狙った敵に通らなかった");
                }

                if (coveredTurns > 0 && openTurns > 0) return;
            }

            Assert.Greater(coveredTurns, 0, "かばう turn を一度も観測できなかった");
            Assert.Greater(openTurns, 0, "かばわない turn を一度も観測できなかった（常時かばっている）");
        }

        [Test]
        public void 反射殻は単体攻撃を返し全体攻撃には返さない()
        {
            // ⚠️ 反射殻が<b>唯一の敵</b>で、しかも「はねかえす」を予告している turn だけを見る。
            //    その turn は反射殻が敵の手番で何もしないので、隊員の HP が動いたなら
            //    それは反射しかありえない。ほかの turn は敵の攻撃と混ざって切り分けられない。
            //
            // ⚠️ ここで確かめられないこと: 「はねかえす」を予告していない turn に
            //    単体攻撃が返らないこと。その turn の反射殻はこちらを殴ってくるので、
            //    HP の減りが殴りなのか反射なのかを HP からは分けられない。
            //    常時反射していないことは、下の「全体攻撃には返さない」側が担保する
            //    （常時なら全体攻撃でも返るはずなので）。
            bool sawAttackReflect = false;
            bool sawSkillNoReflect = false;

            for (int attempt = 0; attempt < 2 && !(sawAttackReflect && sawSkillNoReflect); attempt++)
            {
                GalaxyPioneerBattle battle = FindSoloBattleWith(
                    GalaxyPioneerContent.KIND_REFLECTOR, SWEEP_RUNS, maxAliveEnemies: 1);
                Assert.IsNotNull(battle, "反射殻が単独で出る場面が作れず、検証できなかった");

                int submits = 0;

                while (IsRunning(battle) && submits++ < 2000)
                {
                    if (AdvanceBetweenFloors(battle)) continue;

                    GalaxyPioneerState prev = battle.BuildState();
                    int shell = FindEnemyOfKind(prev, GalaxyPioneerContent.KIND_REFLECTOR);
                    if (shell < 0 || CountAliveEnemies(prev) != 1) break;

                    int member = FindWaitingMember(prev);
                    if (member < 0) break;

                    bool reflecting =
                        (PioneerEnemyIntent)prev.EnemyIntents[shell] == PioneerEnemyIntent.Reflect;

                    if (!reflecting)
                    {
                        // 予告が合わない turn は、しゃへいで送って次を待つ
                        if (!battle.SubmitCommand(
                                prev.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                        continue;
                    }

                    // ⚠️ しゃへい中は被ダメージが半分になるので、しゃへいした次の turn に
                    //    反射量を見ないこと。ここは直前が非しゃへいか否かに関わらず、
                    //    「減ったかどうか」しか見ないので影響しない。
                    bool useSkill = sawAttackReflect
                        && prev.MemberEnergy[member] >= GalaxyPioneerContent.SKILL_ENERGY_COST;

                    int hpBefore = prev.MemberHp[member];
                    int shellHpBefore = prev.EnemyHp[shell];

                    bool ok = useSkill
                        ? battle.SubmitCommand(prev.MemberSteamIds[member], PioneerCommand.Skill, -1)
                        : battle.SubmitCommand(prev.MemberSteamIds[member], PioneerCommand.Attack, shell);
                    if (!ok) break;

                    GalaxyPioneerState next = battle.BuildState();
                    if (next.Floor != prev.Floor) break;
                    if (next.MemberHp.Length <= member) break;

                    if (useSkill)
                    {
                        sawSkillNoReflect = true;
                        Assert.AreEqual(
                            hpBefore, next.MemberHp[member],
                            "全体攻撃なのに反射が返ってきた");

                        if (next.EnemyHp.Length > shell && next.EnemyHp[shell] > 0)
                        {
                            Assert.Less(
                                next.EnemyHp[shell], shellHpBefore,
                                "全体攻撃が反射殻に通っていない");
                        }
                    }
                    else
                    {
                        sawAttackReflect = true;
                        Assert.Less(
                            next.MemberHp[member], hpBefore,
                            "はねかえすと予告していたのに、殴った隊員へ返っていない");
                    }

                    if (sawAttackReflect && sawSkillNoReflect) return;
                }
            }

            Assert.IsTrue(sawAttackReflect, "単体攻撃が反射される場面を観測できなかった");
            Assert.IsTrue(sawSkillNoReflect, "全体攻撃が反射されない場面を観測できなかった");
        }

        [Test]
        public void 反射殻は予告していないターンには返さない()
        {
            // ⚠️ これが無いと、反射を<b>常時</b>に戻す改変が素通りする。上のテストは
            //    予告している turn しか殴らないので、条件を外しても全部緑のままになる。
            //
            // ⚠️ HP では見分けられない。予告していない turn の反射殻はこちらを殴ってくるので、
            //    HP の減りが殴りなのか反射なのかを分けられない。だから<b>ログ</b>で見る。
            //    「反射の予告が出ている turn には一切殴らない」方策で回し、
            //    それでも反射のログが 1 行でも出たら、予告と無関係に返している。
            GalaxyPioneerBattle battle = FindSoloBattleWith(
                GalaxyPioneerContent.KIND_REFLECTOR, SWEEP_RUNS, maxAliveEnemies: 1);
            Assert.IsNotNull(battle, "反射殻が単独で出る場面が作れず、検証できなかった");

            int attackedOnQuietTurns = 0;
            int submits = 0;

            while (IsRunning(battle) && submits++ < 2000)
            {
                if (AdvanceBetweenFloors(battle)) continue;

                GalaxyPioneerState state = battle.BuildState();
                int shell = FindEnemyOfKind(state, GalaxyPioneerContent.KIND_REFLECTOR);
                if (shell < 0) break;

                int member = FindWaitingMember(state);
                if (member < 0) break;

                bool reflecting =
                    (PioneerEnemyIntent)state.EnemyIntents[shell] == PioneerEnemyIntent.Reflect;

                bool ok = reflecting
                    ? battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1)
                    : battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Attack, shell);
                if (!ok) break;

                if (!reflecting) attackedOnQuietTurns++;

                // ⚠️ 毎ターン見ること。ログは 8 件の巻き取り式なので、最後にまとめて
                //    見ると古い行が押し出されて見逃す。
                GalaxyPioneerState next = battle.BuildState();
                for (int l = 0; l < next.Log.Length; l++)
                {
                    Assert.AreNotEqual(
                        (int)PioneerLogCode.EnemyReflect, next.Log[l].Code,
                        "はねかえすと予告していない turn に殴っただけで反射が返った");
                }
            }

            Assert.Greater(
                attackedOnQuietTurns, 0,
                "反射を予告していない turn に殴る場面が無く、検証できなかった");
        }

        [Test]
        public void 自壊種は秒読みのあと自壊して消える()
        {
            GalaxyPioneerBattle battle = FindSoloBattleWith(
                GalaxyPioneerContent.KIND_BURSTER, SWEEP_RUNS);
            Assert.IsNotNull(battle, "自壊種の出る場面が作れず、検証できなかった");

            int submits = 0;
            int lastCountdown = int.MaxValue;
            bool sawCountdown = false;

            while (IsRunning(battle) && submits++ < 2000)
            {
                if (AdvanceBetweenFloors(battle)) continue;

                GalaxyPioneerState state = battle.BuildState();
                int burster = FindEnemyOfKind(state, GalaxyPioneerContent.KIND_BURSTER);

                if (burster >= 0
                    && (PioneerEnemyIntent)state.EnemyIntents[burster] == PioneerEnemyIntent.Countdown)
                {
                    sawCountdown = true;

                    // ⚠️ 残りターンを配ること。見えないと倒し切れるか計算できない。
                    Assert.Greater(
                        state.EnemyIntentValues[burster], 0,
                        "秒読み中なのに残りターンが配信されていない");
                    Assert.Less(
                        state.EnemyIntentValues[burster], lastCountdown,
                        "秒読みが減っていない");

                    lastCountdown = state.EnemyIntentValues[burster];
                }

                int member = FindWaitingMember(state);
                if (member < 0) break;

                // ⚠️ 殴らずに待つこと。倒してしまうと自壊を観測できない。
                if (!battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1))
                    break;

                GalaxyPioneerState next = battle.BuildState();
                if (next.Turn == state.Turn) continue;

                for (int l = 0; l < next.Log.Length; l++)
                {
                    if (next.Log[l].Code != (int)PioneerLogCode.EnemyBurst) continue;

                    Assert.IsTrue(sawCountdown, "秒読みを見せずに自壊した");
                    Assert.Greater(next.Log[l].Amount, 0, "自壊のダメージが 0 になっている");
                    Assert.AreEqual(
                        -1, FindEnemyOfKind(next, GalaxyPioneerContent.KIND_BURSTER),
                        "自壊したのに生き残っている");
                    return;
                }
            }

            Assert.Fail("自壊を観測できなかった");
        }

        [Test]
        public void 吸奪体はエネルギーを奪う()
        {
            GalaxyPioneerBattle battle = FindSoloBattleWith(
                GalaxyPioneerContent.KIND_DRAINER, SWEEP_RUNS);
            Assert.IsNotNull(battle, "吸奪体の出る場面が作れず、検証できなかった");

            int submits = 0;

            while (IsRunning(battle) && submits++ < 2000)
            {
                if (AdvanceBetweenFloors(battle)) continue;

                GalaxyPioneerState prev = battle.BuildState();
                int drainer = FindEnemyOfKind(prev, GalaxyPioneerContent.KIND_DRAINER);
                if (drainer < 0) break;

                int member = FindWaitingMember(prev);
                if (member < 0) break;

                bool draining =
                    (PioneerEnemyIntent)prev.EnemyIntents[drainer] == PioneerEnemyIntent.Drain;
                int energyBefore = prev.MemberEnergy[member];

                // ⚠️ しゃへいは EN を 1 増やすので、奪われた分と相殺して見えなくなる。
                //    補給も増やす。こうげきで手番を送ること。
                PioneerCommand command = AttackWeakest(prev, member, out int target);
                if (command != PioneerCommand.Attack) break;
                if (!battle.SubmitCommand(prev.MemberSteamIds[member], command, target)) break;

                GalaxyPioneerState next = battle.BuildState();
                if (next.Turn == prev.Turn || next.Floor != prev.Floor) break;
                if (next.MemberHp.Length <= member || next.MemberHp[member] <= 0) break;

                if (!draining || energyBefore <= 0) continue;

                Assert.Less(
                    next.MemberEnergy[member], energyBefore,
                    "EN 奪取を予告したのに、EN が減っていない");
                return;
            }

            Assert.Fail("EN 奪取を観測できなかった");
        }

        // ------------------------------------------------------------------
        // 難度の傾斜
        // ------------------------------------------------------------------

        [Test]
        public void 軟限界は周回ごとに縮み続け下限で止まらない()
        {
            // ⚠️ 下限で止めると、そこから先は難度が上がらなくなる。2026-09-01 の実測では
            //    下限 4 で止めたところ、ソロは区画 15 で終わるのに 4 人は中央値 120 まで
            //    進んだ。負まで下げてよい（＝入った時点で既に悪化している）。
            int previous = int.MaxValue;

            for (int loop = 1; loop <= 12; loop++)
            {
                int floor = (loop - 1) * GalaxyPioneerContent.LOOP_FLOOR_COUNT + 1;
                int soft = GalaxyPioneerContent.GetFloorTurnSoftLimit(floor);

                Assert.Less(soft, previous, $"{loop} 周目で軟限界が縮んでいない（{soft}）");
                previous = soft;
            }

            // 深いところでは、入った時点で既に悪化していること
            int deep = 11 * GalaxyPioneerContent.LOOP_FLOOR_COUNT + 1;
            Assert.Greater(
                GalaxyPioneerContent.GetEnrageLevel(1, deep), 0,
                "十分深いのに、入った時点の悪化が 0 のまま");
        }

        [Test]
        public void 硬限界は必ず正で悪化が頭打ちになる前に来ない()
        {
            for (int loop = 1; loop <= 30; loop++)
            {
                int floor = (loop - 1) * GalaxyPioneerContent.LOOP_FLOOR_COUNT + 1;
                int hard = GalaxyPioneerContent.GetFloorTurnHardLimit(floor);

                // ⚠️ 0 以下まで縮むと、入った瞬間に打ち切られて何もできない区画ができる
                Assert.GreaterOrEqual(
                    hard, GalaxyPioneerContent.FLOOR_TURN_HARD_LIMIT_MIN,
                    $"{loop} 周目の硬限界が下限を割っている（{hard}）");
            }

            // ⚠️ 悪化の上限が打ち切りより手前に来ると、そこから先は
            //    粘れば粘るほど得になる（痛くならないのに時間だけ使える）。
            Assert.GreaterOrEqual(
                GalaxyPioneerContent.ENRAGE_MAX_LEVEL,
                GalaxyPioneerContent.FLOOR_TURN_HARD_MARGIN,
                "悪化の上限が、打ち切りに達する前に頭打ちになる");
        }

        [Test]
        public void 階級に上限が無く区画を抜けるたび上がる()
        {
            // ⚠️ 上限を掛けると、周回に終わりが無いので深く潜るほど敵だけが伸びて
            //    数値の勝負として一方的になる。難度は階級ではなく軟限界の縮みで作っている。
            int deepestLevel = 0;

            for (int seed = 0; seed < SWEEP_RUNS && deepestLevel <= GalaxyPioneerContent.LOOP_FLOOR_COUNT; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2, P3, P4);
                int submits = 0;

                while (IsRunning(battle) && submits++ < 20000)
                {
                    GalaxyPioneerState state = battle.BuildState();
                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    // 強化は決断の手前に入る。通さないと決断へ辿り着かない
                    if ((PioneerPhase)state.Phase == PioneerPhase.Upgrading)
                    {
                        if (!TakeOneUpgrade(battle)) break;
                        continue;
                    }

                    if ((PioneerPhase)state.Phase == PioneerPhase.Deciding)
                    {
                        deepestLevel = System.Math.Max(deepestLevel, state.MemberLevel[member]);

                        // 1 周を 2 つぶん越えたら十分
                        if (state.Floor > GalaxyPioneerContent.LOOP_FLOOR_COUNT * 2) break;

                        battle.SubmitCommand(
                            state.MemberSteamIds[member], PioneerCommand.Advance, -1);
                        continue;
                    }

                    PioneerCommand command = AttackWeakest(state, member, out int target);
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                        battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1);
                }
            }

            Assert.Greater(
                deepestLevel, GalaxyPioneerContent.LOOP_FLOOR_COUNT,
                $"1 周ぶんで階級が頭打ちになっている（{deepestLevel}）");
        }

        // ------------------------------------------------------------------
        // もういちど
        // ------------------------------------------------------------------

        [Test]
        public void 結果画面でなければもういちどは通らない()
        {
            // ⚠️ ここが true を返すと、何も変わっていない盤面を全員へ配ることになり、
            //    1 人の連打で全員分のフル配信を起こせてしまう。
            GalaxyPioneerBattle recruiting = Recruit(P1);
            Assert.IsFalse(recruiting.ResetToRecruiting(), "募集中に通ってしまった");

            GalaxyPioneerBattle fighting = StartBattle(13, P1);
            Assert.IsFalse(fighting.ResetToRecruiting(), "戦闘中に通ってしまった");
        }

        [Test]
        public void もういちどで募集中へ戻り進行が初期化される()
        {
            GalaxyPioneerBattle battle = StartBattle(14, P1, P2);
            PlayToEnd(battle, GuardOnly);
            Assert.AreEqual(PioneerPhase.Result, battle.Phase, "結果画面まで進まなかった");

            Assert.IsTrue(battle.ResetToRecruiting(), "結果画面から戻せなかった");

            GalaxyPioneerState state = battle.BuildState();
            Assert.AreEqual((int)PioneerPhase.Recruiting, state.Phase);
            Assert.AreEqual(0, state.Score, "スコアが残っている");
            Assert.AreEqual(0, state.Turn, "ターンが残っている");
            Assert.AreEqual(0, state.Floor, "区画が残っている");
            Assert.IsFalse(state.Cleared, "踏破の印が残っている");
            Assert.AreEqual(0, state.EnemyKinds.Length, "敵が残っている");
        }

        [Test]
        public void もういちどのときに抜けた席は畳まれる()
        {
            GalaxyPioneerBattle battle = StartBattle(15, P1, P2);
            battle.Leave(P2);
            PlayToEnd(battle, GuardOnly);

            Assert.IsTrue(battle.ResetToRecruiting());

            GalaxyPioneerState state = battle.BuildState();
            Assert.AreEqual(1, state.MemberSteamIds.Length, "抜けた席が畳まれていない");
            Assert.AreEqual(P1, state.MemberSteamIds[0]);
        }

        [Test]
        public void もういちどのあとは前の戦いの控えが残らない()
        {
            // 抜けた席の控え（スコアの分母）が次の戦いへ漏れないことを、
            // 「同じ人だけで始め直した戦い」と「一度も抜けていない戦い」の点で見る。
            GalaxyPioneerBattle dirty = StartBattle(16, P1, P2);
            dirty.Leave(P2);
            PlayToEnd(dirty, GuardOnly);
            Assert.IsTrue(dirty.ResetToRecruiting());
            Assert.IsTrue(dirty.TryStart(17));
            int dirtyScore = PlayToEnd(dirty, GuardOnly).Score;

            GalaxyPioneerBattle clean = StartBattle(17, P1);
            int cleanScore = PlayToEnd(clean, GuardOnly).Score;

            Assert.AreEqual(
                cleanScore, dirtyScore,
                "前の戦いで抜けた席の控えが、次の戦いのスコアに残っている");
        }

        // ------------------------------------------------------------------
        // 人数による重さ
        // ------------------------------------------------------------------

        [Test]
        public void 敵の総量は全部の区画で人数に比例する()
        {
            // ⚠️ 体数と 1 体あたりの倍率を両方とも人数で増やすと二重に掛かる。
            //    実測では、体数だけ増やすとソロ 94%／4 人 46%、倍率だけ増やすとソロ 0% になった。
            //
            // ⚠️ 戦闘を開始して BuildState を見る形で書かないこと。開始直後は必ず区画 1 で、
            //    区画 1（と最終区画）は人数によらず敵 1 体なので、GetPartyLoadScale の
            //    体数による補正（soloCount / nowCount）がちょうど 1 に潰れる。
            //    そこだけ見ていると、補正を丸ごと削っても気付けない。
            //    体数が人数で変わるのは区画 2〜4 なので、<b>全区画</b>を直に引いて確かめる。
            //    ⚠️ 1 周ぶんで止めないこと。周回に終わりが無いので、2 周目以降で
            //       体数の決め方（周の中での位置で決める）が崩れても気付けない。
            for (int floor = 1; floor <= GalaxyPioneerContent.LOOP_FLOOR_COUNT * 2; floor++)
            {
                double soloPerMember = TotalEnemyLoad(floor, 1);

                for (int party = 2; party <= GalaxyPioneerContent.MAX_MEMBERS; party++)
                {
                    double perMember = TotalEnemyLoad(floor, party) / party;
                    double ratio = perMember / soloPerMember;

                    Assert.That(
                        ratio, Is.InRange(0.8, 1.25),
                        $"区画 {floor} で 1 人あたりの敵の総量が偏っている"
                            + $"（{party} 人 / ソロ比 {ratio:0.00} 倍）");
                }
            }
        }

        [Test]
        public void 全体攻撃の威力だけは人数で割り増さない()
        {
            // ⚠️ 単体攻撃は 1 人に飛ぶので人数で薄まるが、全体攻撃は全員に当たるので薄まらない。
            //    そこまで人数で増やすと、人数が多いほど一方的に不利になる。
            for (int floor = 1; floor <= GalaxyPioneerContent.LOOP_FLOOR_COUNT * 2; floor++)
            {
                for (int kind = 0; kind < GalaxyPioneerContent.EnemyKindCount; kind++)
                {
                    int solo = GalaxyPioneerContent.GetEnemySweepAttack(kind, floor, 1);
                    int full = GalaxyPioneerContent.GetEnemySweepAttack(
                        kind, floor, GalaxyPioneerContent.MAX_MEMBERS);

                    Assert.LessOrEqual(
                        full, solo,
                        $"全体攻撃が人数で強くなっている（区画 {floor} / 敵 {kind} / "
                            + $"ソロ {solo} → {GalaxyPioneerContent.MAX_MEMBERS} 人 {full}）");
                }
            }
        }

        /// <summary>その区画・その人数での敵の総 HP（体数 × 1 体あたり）。</summary>
        private static double TotalEnemyLoad(int floor, int party)
        {
            int count = GalaxyPioneerContent.GetEnemyCount(floor, party);
            double total = 0;

            // 敵の種別は区画で決まるが、ここで見たいのは人数による偏りだけなので
            // 種別をひととおり均した値で比べる
            for (int kind = 0; kind < GalaxyPioneerContent.EnemyKindCount; kind++)
            {
                total += count * (double)GalaxyPioneerContent.GetEnemyHp(kind, floor, party);
            }

            return total / GalaxyPioneerContent.EnemyKindCount;
        }

        // ------------------------------------------------------------------
        // 強化（区画クリアごとの 3 択）
        // ------------------------------------------------------------------

        /// <summary>
        /// 強化の段階へ進める。<b>ソロで</b>作ること。
        /// ⚠️ 2 人以上だと 1 人が出しただけではターンが解決せず、盤面が動かない。
        /// </summary>
        private static GalaxyPioneerBattle PlayToFirstUpgrade(int seed)
        {
            GalaxyPioneerBattle battle = StartBattle(seed, P1);
            int submits = 0;

            while (battle.Phase == PioneerPhase.Battle && submits++ < 2000)
            {
                GalaxyPioneerState state = battle.BuildState();
                int member = FindWaitingMember(state);
                if (member < 0) break;

                PioneerCommand command = AttackWeakest(state, member, out int target);
                if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                {
                    battle.SubmitCommand(state.MemberSteamIds[member], PioneerCommand.Guard, -1);
                }
            }

            return battle;
        }

        /// <summary>強化の場面をひとつ探す。作れなければ null。</summary>
        private static GalaxyPioneerBattle FindSoloUpgradeScene(int maxSeeds = SWEEP_RUNS)
        {
            for (int seed = 0; seed < maxSeeds; seed++)
            {
                GalaxyPioneerBattle battle = PlayToFirstUpgrade(seed);
                if (battle.Phase == PioneerPhase.Upgrading) return battle;
            }
            return null;
        }

        [Test]
        public void 区画を抜けると強化を選ぶ段階へ入り決断はその後に来る()
        {
            // ⚠️ 順序そのものが仕様である（2026-09-02 のユーザー判断）。決断を先にすると
            //    「何が貰えるか分からないまま進むかを決める」ことになり、材料が 1 つ減る。
            GalaxyPioneerBattle battle = FindSoloUpgradeScene();
            Assert.IsNotNull(battle, "強化の場面が作れず、検証できなかった");

            GalaxyPioneerState state = battle.BuildState();
            Assert.AreEqual((int)PioneerPhase.Upgrading, state.Phase, "強化の段階に入っていない");
            Assert.AreEqual(1, state.Floor, "強化を選ぶ前に区画が進んでいる");

            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.Advance, -1),
                "強化の段階で進むが通ってしまった");
            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.Retreat, -1),
                "強化の段階で持ち帰るが通ってしまった");
            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.Attack, 0),
                "強化の段階でこうげきが通ってしまった");

            Assert.IsTrue(TakeOneUpgrade(battle), "強化が受理されなかった");
            Assert.AreEqual(
                PioneerPhase.Deciding, battle.Phase, "強化のあと決断へ進んでいない");
            Assert.AreEqual(1, battle.BuildState().Floor, "決断の前に区画が進んでいる");
        }

        [Test]
        public void 最初の提示は三つで重複しない()
        {
            GalaxyPioneerBattle battle = FindSoloUpgradeScene();
            Assert.IsNotNull(battle, "強化の場面が作れず、検証できなかった");

            GalaxyPioneerState state = battle.BuildState();

            var seen = new HashSet<int>();
            int offered = 0;

            for (int slot = 0; slot < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; slot++)
            {
                int upgrade = state.MemberUpgradeOffers[slot];
                if (!GalaxyPioneerContent.IsValidUpgrade(upgrade)) continue;

                offered++;
                Assert.IsTrue(seen.Add(upgrade), $"同じ強化が 2 枠に出ている（{upgrade}）");
            }

            Assert.AreEqual(
                GalaxyPioneerContent.UPGRADE_CHOICE_COUNT, offered,
                "1 区画目なのに提示が 3 つに満たない");

            // ⚠️ 提示されていない枠を直接指定して取れないこと。ここが通ると、画面を通さず
            //    Command を投げるだけで好きな強化を取れる。
            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.Upgrade, -1), "枠 -1 が通ってしまった");
            Assert.IsFalse(
                battle.SubmitCommand(
                    P1, PioneerCommand.Upgrade, GalaxyPioneerContent.UPGRADE_CHOICE_COUNT),
                "枠の外が通ってしまった");
            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.Upgrade, int.MaxValue),
                "極端な枠が通ってしまった");
        }

        [Test]
        public void 選んだ強化は段数として積まれ選び直しはできない()
        {
            GalaxyPioneerBattle battle = FindSoloUpgradeScene();
            Assert.IsNotNull(battle, "強化の場面が作れず、検証できなかった");

            GalaxyPioneerState before = battle.BuildState();
            int slot = FindFirstOfferSlot(before, 0);
            int picked = before.MemberUpgradeOffers[slot];

            Assert.AreEqual(
                0, StackOf(before, 0, (PioneerUpgrade)picked), "選ぶ前から積まれている");

            Assert.IsTrue(
                battle.SubmitCommand(P1, PioneerCommand.Upgrade, slot), "強化が受理されなかった");

            Assert.AreEqual(
                1, StackOf(battle.BuildState(), 0, (PioneerUpgrade)picked),
                "選んだ強化が積まれていない");

            // ⚠️ 選び直しを通すと、決断へ移るまで何度でも積める
            Assert.IsFalse(
                battle.SubmitCommand(P1, PioneerCommand.Upgrade, slot), "選び直しが通ってしまった");
        }

        [Test]
        public void 提示は隊員ごとに別々に振られる()
        {
            // ⚠️ 全員に同じ 3 択を見せると、「毎回違う隊員になる」という狙いがそのまま消える。
            //    ⚠️ たまたま一致することはあるので、1 回だけ見て断じないこと。
            //    ⚠️ 4 人なら組は 6 つある。1 組だけ見て緑にすると、残りの隊員が
            //       誰かの複製でも通る。全部の組で「違う提示を見た」まで探すこと。
            const int NEEDED_PAIRS = 6;

            var differedPairs = new HashSet<(int, int)>();
            int compared = 0;
            int differed = 0;

            for (int seed = 0; seed < SWEEP_RUNS && differed < NEEDED_PAIRS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2, P3, P4);
                int submits = 0;

                while (battle.Phase == PioneerPhase.Battle && submits++ < 2000)
                {
                    GalaxyPioneerState turn = battle.BuildState();
                    int member = FindWaitingMember(turn);
                    if (member < 0) break;

                    PioneerCommand command = AttackWeakest(turn, member, out int target);
                    if (!battle.SubmitCommand(turn.MemberSteamIds[member], command, target))
                        battle.SubmitCommand(turn.MemberSteamIds[member], PioneerCommand.Guard, -1);
                }

                if (battle.Phase != PioneerPhase.Upgrading) continue;

                GalaxyPioneerState state = battle.BuildState();
                compared++;

                // ⚠️ 先頭の 2 人だけを比べないこと。「P1/P2 は別抽選、P3/P4 は P1 の複製」
                //    という壊し方をそのまま通してしまう。全員ぶんの組を見ること。
                int stride = GalaxyPioneerContent.UPGRADE_CHOICE_COUNT;
                int members = state.MemberSteamIds.Length;

                for (int a = 0; a < members && differed < NEEDED_PAIRS; a++)
                {
                    for (int b = a + 1; b < members && differed < NEEDED_PAIRS; b++)
                    {
                        for (int slot = 0; slot < stride; slot++)
                        {
                            if (state.MemberUpgradeOffers[a * stride + slot]
                                == state.MemberUpgradeOffers[b * stride + slot])
                            {
                                continue;
                            }

                            // この組は別々に振られている
                            differedPairs.Add((a, b));
                            differed = differedPairs.Count;
                            break;
                        }
                    }
                }
            }

            Assert.Greater(compared, 0, "4 人の強化の場面が作れず、検証できなかった");
            Assert.AreEqual(
                NEEDED_PAIRS, differedPairs.Count,
                "隊員ごとに提示が振られていない組がある"
                    + $"（別々だと確かめられた組: {differedPairs.Count} / {NEEDED_PAIRS}）");
        }

        [Test]
        public void 上限まで積んだ強化は提示から消える()
        {
            // ⚠️ 上限は難度の要である。上限まで積んでもなお提示に出ると、そこから
            //    取り続けられてしまい、上限を掛けた意味が無くなる。
            var maxed = new List<PioneerUpgrade>();
            int examined = 0;

            for (int seed = 0; seed < SWEEP_RUNS * 4 && maxed.Count == 0; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1);
                var stacks = new Dictionary<PioneerUpgrade, int>();
                int submits = 0;

                while (IsRunning(battle) && submits++ < 4000)
                {
                    GalaxyPioneerState state = battle.BuildState();

                    if ((PioneerPhase)state.Phase == PioneerPhase.Upgrading)
                    {
                        examined++;

                        // 上限に達した強化が提示に混ざっていないことを、毎回その場で見る
                        for (int slot = 0; slot < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; slot++)
                        {
                            int upgrade = state.MemberUpgradeOffers[slot];
                            if (!GalaxyPioneerContent.IsValidUpgrade(upgrade)) continue;

                            var kind = (PioneerUpgrade)upgrade;
                            int owned = stacks.TryGetValue(kind, out int n) ? n : 0;

                            Assert.Less(
                                owned, GalaxyPioneerContent.GetUpgradeMaxStacks(kind),
                                $"上限まで積んだ {kind} が提示に出ている");
                        }

                        // ⚠️ 上限なしの札ばかり取ると、いつまでも上限に届かず検証にならない
                        //    （2026-09-03 に数値系 6 種の上限を外した）。上限ありの札が
                        //    提示されていればそれを優先して取る。
                        int takeSlot = FindFirstOfferSlot(state, 0);
                        for (int slot = 0; slot < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; slot++)
                        {
                            int candidate = state.MemberUpgradeOffers[slot];
                            if (!GalaxyPioneerContent.IsValidUpgrade(candidate)) continue;
                            if (GalaxyPioneerContent.IsUpgradeUnlimited((PioneerUpgrade)candidate)) continue;
                            takeSlot = slot;
                            break;
                        }

                        var takenKind = (PioneerUpgrade)state.MemberUpgradeOffers[takeSlot];
                        stacks[takenKind] = (stacks.TryGetValue(takenKind, out int c) ? c : 0) + 1;

                        if (stacks[takenKind] >= GalaxyPioneerContent.GetUpgradeMaxStacks(takenKind)
                            && !maxed.Contains(takenKind))
                        {
                            maxed.Add(takenKind);
                        }

                        Assert.IsTrue(
                            battle.SubmitCommand(
                                state.MemberSteamIds[0], PioneerCommand.Upgrade, takeSlot),
                            "強化が受理されなかった");
                        continue;
                    }

                    if (AdvanceBetweenFloors(battle)) continue;

                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    PioneerCommand command = AttackWeakest(state, member, out int target);
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                    {
                        if (!battle.SubmitCommand(
                                state.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                    }
                }
            }

            Assert.Greater(examined, 0, "強化の場面が作れず、検証できなかった");
            Assert.Greater(maxed.Count, 0, "上限まで積める場面に一度も届かず、検証できなかった");
        }

        [Test]
        public void 上限なしの強化は何段でも積める()
        {
            // 2026-09-03 に数値系 6 種の上限を外した。旧上限の 2 段を越えて積めることを、
            // 攻撃の強化が提示されるたびに取る走行で見る。
            int best = 0;

            for (int seed = 0; seed < SWEEP_RUNS * 4 && best < 3; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1);
                int submits = 0;

                while (IsRunning(battle) && submits++ < 4000)
                {
                    GalaxyPioneerState state = battle.BuildState();

                    if ((PioneerPhase)state.Phase == PioneerPhase.Upgrading)
                    {
                        if (!TakeUpgrade(battle, 0, PioneerUpgrade.Attack))
                            Assert.IsTrue(TakeOneUpgrade(battle), "強化が受理されなかった");

                        int stacks = StackOf(battle.BuildState(), 0, PioneerUpgrade.Attack);
                        if (stacks > best) best = stacks;
                        continue;
                    }

                    if (AdvanceBetweenFloors(battle)) continue;

                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    PioneerCommand command = AttackWeakest(state, member, out int target);
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                    {
                        if (!battle.SubmitCommand(
                                state.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                    }
                }
            }

            Assert.GreaterOrEqual(
                best, 3, "攻撃の強化を 3 段以上積めた走行が無かった（旧上限の 2 段が残っている）");
        }

        // ------------------------------------------------------------------
        // 周回の成長と傾向適応（2026-09-03）
        // ------------------------------------------------------------------

        [Test]
        public void 傾向の振り分けは偏りで決まる()
        {
            int perLoop = GalaxyPioneerContent.ADAPT_LEVELS_PER_LOOP;

            GalaxyPioneerContent.SplitAdaptation(30, 5, out int h, out int t);
            Assert.AreEqual(perLoop, h, "攻撃寄りなのに硬化へ全段入っていない");
            Assert.AreEqual(0, t, "攻撃寄りなのに毒性へ入った");

            GalaxyPioneerContent.SplitAdaptation(5, 30, out h, out t);
            Assert.AreEqual(0, h, "粘り寄りなのに硬化へ入った");
            Assert.AreEqual(perLoop, t, "粘り寄りなのに毒性へ全段入っていない");

            GalaxyPioneerContent.SplitAdaptation(10, 10, out h, out t);
            Assert.AreEqual(perLoop, h + t, "折半で段数の合計が変わった");
            Assert.Greater(h, 0, "折半なのに硬化が 0");
            Assert.Greater(t, 0, "折半なのに毒性が 0");

            // ⚠️ 重みが無い周でも段数は配る。配らないと「何もしなければ敵が伸びない」抜け道になる
            GalaxyPioneerContent.SplitAdaptation(0, 0, out h, out t);
            Assert.AreEqual(perLoop, h + t, "重みが無い周で段数が配られていない");
        }

        [Test]
        public void 攻め続けた隊には周の切れ目で外殻硬化が積まれ敵が硬くなる()
        {
            // こうげきしか押さない隊で 1 周を抜け、2 周目の敵が素の HP より硬いことを見る
            bool verified = false;

            for (int seed = 0; seed < SWEEP_RUNS && !verified; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2, P3, P4);
                int submits = 0;

                while (IsRunning(battle) && submits++ < 4000)
                {
                    GalaxyPioneerState state = battle.BuildState();

                    if ((PioneerPhase)state.Phase == PioneerPhase.Battle
                        && state.Floor == GalaxyPioneerContent.LOOP_FLOOR_COUNT + 1)
                    {
                        Assert.AreEqual(
                            GalaxyPioneerContent.ADAPT_LEVELS_PER_LOOP, state.AdaptHardening,
                            "攻め続けた周の切れ目で硬化が全段積まれていない");
                        Assert.AreEqual(0, state.AdaptToxicity, "攻め続けたのに毒性が積まれた");

                        bool logged = false;
                        for (int i = 0; i < state.Log.Length; i++)
                        {
                            if (state.Log[i].Code != (int)PioneerLogCode.EnvironmentAdapted) continue;
                            logged = true;
                            Assert.AreEqual(
                                GalaxyPioneerContent.ADAPT_LEVELS_PER_LOOP * 100, state.Log[i].Amount,
                                "適応のログに詰めた段数が違う");
                        }
                        Assert.IsTrue(logged, "適応のログが出ていない");

                        int party = 0;
                        for (int i = 0; i < state.MemberPresent.Length; i++)
                        {
                            if (state.MemberPresent[i] && state.MemberHp[i] > 0) party++;
                        }
                        for (int e = 0; e < state.EnemyKinds.Length; e++)
                        {
                            int plain = GalaxyPioneerContent.GetEnemyHp(state.EnemyKinds[e], state.Floor, party);
                            Assert.Greater(
                                state.EnemyMaxHp[e], plain,
                                $"2 周目の敵が素の HP のまま（種別 {state.EnemyKinds[e]}・seed {seed}）");
                        }

                        verified = true;
                        break;
                    }

                    // ⚠️ 札も攻撃寄りを優先して取ること（TakeOffensiveUpgrade の注記）。
                    //    こうげきだけ押していても、札で粘り寄りを引き続けると閾値を割る。
                    if ((PioneerPhase)state.Phase == PioneerPhase.Upgrading)
                    {
                        Assert.IsTrue(TakeOffensiveUpgrade(battle), "強化が受理されなかった");
                        continue;
                    }
                    if (AdvanceBetweenFloors(battle)) continue;

                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    PioneerCommand command = AttackWeakest(state, member, out int target);
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                    {
                        if (!battle.SubmitCommand(
                                state.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                    }
                }
            }

            Assert.IsTrue(verified, "2 周目へ入る場面が作れず、検証できなかった");
        }

        [Test]
        public void 適応と周回の成長は走行を跨いで残らない()
        {
            bool verified = false;

            for (int seed = 0; seed < SWEEP_RUNS && !verified; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2, P3, P4);
                GalaxyPioneerState final = PlayToEnd(
                    battle, AttackWeakest, retreatAtFloor: GalaxyPioneerContent.LOOP_FLOOR_COUNT + 1);

                if (final.AdaptHardening + final.AdaptToxicity <= 0) continue;

                Assert.IsTrue(battle.ResetToRecruiting(), "募集へ戻れなかった");
                GalaxyPioneerState fresh = battle.BuildState();
                Assert.AreEqual(0, fresh.AdaptHardening, "前の走行の硬化が残っている");
                Assert.AreEqual(0, fresh.AdaptToxicity, "前の走行の毒性が残っている");
                verified = true;
            }

            Assert.IsTrue(verified, "適応が積まれた走行が作れず、検証できなかった");
        }

        [Test]
        public void 火力の強化はダメージに出る()
        {
            // ⚠️ ソロで、敵の攻撃予告が無いターンを選ぶこと。混ぜると、上がった HP や
            //    与えた damage が同じターンの敵フェーズで打ち消され、実装が正しくても赤くなる。
            // ⚠️ ログの件数で数えないこと（8 件の巻き取り式で、解決したターンの多くが飽和済み）。
            //    ここでは「敵の HP がどれだけ減ったか」を直接見る。
            int compared = 0;

            for (int seed = 0; seed < SWEEP_RUNS && compared == 0; seed++)
            {
                GalaxyPioneerBattle plain = PlayToFirstUpgrade(seed);
                GalaxyPioneerBattle boosted = PlayToFirstUpgrade(seed);

                if (plain.Phase != PioneerPhase.Upgrading) continue;
                if (!TakeUpgrade(boosted, 0, PioneerUpgrade.Attack)) continue;

                // 素の側は、火力以外の何かを取って同じ段階まで進める
                GalaxyPioneerState offers = plain.BuildState();
                int neutral = -1;
                for (int slot = 0; slot < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; slot++)
                {
                    int upgrade = offers.MemberUpgradeOffers[slot];
                    if (!GalaxyPioneerContent.IsValidUpgrade(upgrade)) continue;
                    if ((PioneerUpgrade)upgrade == PioneerUpgrade.Attack) continue;

                    // ⚠️ 攻撃に触らない札を選ぶこと。振れ幅なしを掴むと damage が動く
                    if ((PioneerUpgrade)upgrade == PioneerUpgrade.SteadyAim) continue;

                    neutral = slot;
                    break;
                }
                if (neutral < 0) continue;

                Assert.IsTrue(
                    plain.SubmitCommand(P1, PioneerCommand.Upgrade, neutral), "強化が受理されなかった");

                Assert.IsTrue(plain.SubmitCommand(P1, PioneerCommand.Advance, -1), "進むが通らなかった");
                Assert.IsTrue(boosted.SubmitCommand(P1, PioneerCommand.Advance, -1), "進むが通らなかった");

                // ⚠️ 同じ種から始めた同じ盤面なので、殴る相手も振れ幅も一致する。
                //    片方だけ別の行動を挟むと、その時点で乱数がずれて比べられなくなる。
                int plainDealt = DealFirstAttack(plain);
                int boostedDealt = DealFirstAttack(boosted);

                // ⚠️ 倒し切った側は「削れた HP ＝残っていた HP」で頭打ちになるので、
                //    大小を比べても意味が無い。その種は飛ばして次を探すこと。
                if (plainDealt < 0 || boostedDealt < 0) continue;

                Assert.Greater(
                    boostedDealt, plainDealt,
                    $"火力を強化しても damage が増えていない（seed {seed}）");
                compared++;
            }

            Assert.Greater(compared, 0, "比べられる場面が作れず、検証できなかった");
        }

        /// <summary>
        /// 先頭の敵を 1 回殴り、実際に減った HP を返す。倒し切った（＝削れた量が
        /// 残 HP で頭打ちになった）ときは -1。
        /// </summary>
        private static int DealFirstAttack(GalaxyPioneerBattle battle)
        {
            GalaxyPioneerState before = battle.BuildState();
            int target = FindWeakestAliveEnemy(before);
            if (target < 0) return -1;

            int hpBefore = before.EnemyHp[target];

            battle.SubmitCommand(before.MemberSteamIds[0], PioneerCommand.Attack, target);

            GalaxyPioneerState after = battle.BuildState();

            // 倒し切っていたら、区画が変わって敵の配列が作り直されていることもある
            if ((PioneerPhase)after.Phase != PioneerPhase.Battle) return -1;
            if (target >= after.EnemyHp.Length || after.EnemyHp[target] <= 0) return -1;

            return hpBefore - after.EnemyHp[target];
        }

        [Test]
        public void 最大HPの強化は現在HPも同じだけ押し上げる()
        {
            // ⚠️ 足さないと「最大 HP を上げたのに HP の割合が下がる」ことになり、
            //    持ち帰りの HP 加点でも損をする。
            int compared = 0;

            for (int seed = 0; seed < SWEEP_RUNS && compared == 0; seed++)
            {
                GalaxyPioneerBattle battle = PlayToFirstUpgrade(seed);
                if (battle.Phase != PioneerPhase.Upgrading) continue;

                GalaxyPioneerState before = battle.BuildState();
                if (!TakeUpgrade(battle, 0, PioneerUpgrade.MaxHp)) continue;

                GalaxyPioneerState after = battle.BuildState();

                int gainedMax = after.MemberMaxHp[0] - before.MemberMaxHp[0];
                Assert.Greater(gainedMax, 0, "最大 HP が増えていない");
                Assert.AreEqual(
                    gainedMax, after.MemberHp[0] - before.MemberHp[0],
                    "増えた最大 HP のぶんが現在 HP に入っていない");

                compared++;
            }

            Assert.Greater(compared, 0, "最大 HP を取れる場面が作れず、検証できなかった");
        }

        [Test]
        public void 弱体を受けない強化を持つ隊員は狙われない()
        {
            // ⚠️ 発光菌は「弱らせられる相手が居るときだけ」よわらせるを予告する。
            //    ソロで無効化していれば、予告そのものが出ないのが正しい。
            // ⚠️ 発光菌に出会うまで種を替えて探すこと。1 つの走行で終わらせると、
            //    弱体を出す敵に一度も会わないまま緑になる（実装を壊しても落ちない）。
            int examined = 0;

            for (int seed = 0; seed < SWEEP_RUNS * 4 && examined == 0; seed++)
            {
                GalaxyPioneerBattle battle = PlayToFirstUpgrade(seed);
                if (battle.Phase != PioneerPhase.Upgrading) continue;
                if (!TakeUpgrade(battle, 0, PioneerUpgrade.WardWeaken)) continue;
                if (!battle.SubmitCommand(P1, PioneerCommand.Advance, -1)) continue;

                RunAndCheckNoWeaken(battle, ref examined);
            }

            Assert.Greater(
                examined, 0,
                "生きた発光菌のターンを 1 つも見ておらず、弱体無効を検証できなかった");
        }

        /// <summary>
        /// 弱体無効の隊員だけの走行を最後まで回し、よわらせるが予告されないことを見る。
        /// <paramref name="fungusTurns"/> には、生きた発光菌を見たターン数を足す。
        /// </summary>
        private static void RunAndCheckNoWeaken(GalaxyPioneerBattle battle, ref int fungusTurns)
        {
            int examined = fungusTurns;

            int submits = 0;
            while (IsRunning(battle) && submits++ < 4000)
            {
                GalaxyPioneerState state = battle.BuildState();

                if ((PioneerPhase)state.Phase == PioneerPhase.Battle)
                {
                    for (int e = 0; e < state.EnemyKinds.Length; e++)
                    {
                        if (state.EnemyHp[e] <= 0) continue;

                        // ⚠️ 発光菌を実際に見たターンだけを数えること。数えないと、
                        //    弱体を出す敵に一度も出会わないまま「よわらせるは出なかった」で
                        //    緑になる（実装を壊しても落ちないテストになる）。
                        if (state.EnemyKinds[e] == GalaxyPioneerContent.KIND_FUNGUS) examined++;

                        Assert.AreNotEqual(
                            (int)PioneerEnemyIntent.Weaken, state.EnemyIntents[e],
                            "弱体を受けない隊員しか居ないのに、よわらせるが予告された");
                    }

                    Assert.AreEqual(0, state.MemberWeakenTurns[0], "無効のはずの弱体が入っている");
                }

                if (AdvanceBetweenFloors(battle)) continue;

                int member = FindWaitingMember(state);
                if (member < 0) break;

                PioneerCommand command = AttackWeakest(state, member, out int target);
                if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                {
                    if (!battle.SubmitCommand(
                            state.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                }
            }

            fungusTurns = examined;
        }

        /// <summary>
        /// 同じ種で 2 つ走らせ、片方だけに <paramref name="upgrade"/> を取らせる。
        ///
        /// ⚠️ もう片方には<b>測る対象に触らない札</b>を取らせること。何も取らせないと
        ///    段階が進まないし、火力や HP を動かす札を取らせると比較にならない。
        ///    エネルギーだけを触る札（しゃへい／EN上限）は、殴るだけの方策では効き目が
        ///    現れないので対照に使える。
        /// ⚠️ 乱数は種で固定されている。片方だけ余分にコマンドを出すと、そこから
        ///    乱数がずれて比べられなくなる。両方に同じ手順を踏ませること。
        /// </summary>
        private static bool TryPairedRun(
            int seed, PioneerUpgrade upgrade,
            out GalaxyPioneerBattle boosted, out GalaxyPioneerBattle plain)
        {
            boosted = PlayToFirstUpgrade(seed);
            plain = PlayToFirstUpgrade(seed);

            if (boosted.Phase != PioneerPhase.Upgrading) return false;
            if (!TakeUpgrade(boosted, 0, upgrade)) return false;

            if (!TakeUpgrade(plain, 0, PioneerUpgrade.GuardEnergy)
                && !TakeUpgrade(plain, 0, PioneerUpgrade.EnergyCap))
            {
                return false;
            }

            return boosted.SubmitCommand(P1, PioneerCommand.Advance, -1)
                && plain.SubmitCommand(P1, PioneerCommand.Advance, -1);
        }

        [Test]
        public void 振れ幅なしの強化で攻撃が最大値に固定される()
        {
            // ⚠️ 「固定されている」だけを見ないこと。素の側で振れ幅が出ることも
            //    同時に確かめないと、乱数を殺す実装ミスを通してしまう。
            // ⚠️ 階級ごとに分けて集めること。区画を抜けると攻撃力が上がるので、
            //    まとめて比べると強化があっても揺れて見える。
            Dictionary<int, List<int>> steady = CollectAttackDamage(PioneerUpgrade.SteadyAim);
            Dictionary<int, List<int>> plain = CollectAttackDamage(PioneerUpgrade.None);

            int steadyChecked = 0;
            int comparedWithPlain = 0;

            foreach (KeyValuePair<int, List<int>> pair in steady)
            {
                if (pair.Value.Count < 2) continue;

                steadyChecked++;
                for (int i = 1; i < pair.Value.Count; i++)
                {
                    Assert.AreEqual(
                        pair.Value[0], pair.Value[i],
                        $"振れ幅なしのはずが damage が揺れている（階級 {pair.Key}）");
                }

                // ⚠️ 「一定である」だけでは足りない。最小値で一定になる壊し方
                //    （振れ幅を 0 で固定する）をそのまま通してしまう。素の側の
                //    どの damage も上回らないことまで見ること。
                if (!plain.TryGetValue(pair.Key, out List<int> plainAtLevel)) continue;

                for (int i = 0; i < plainAtLevel.Count; i++)
                {
                    Assert.GreaterOrEqual(
                        pair.Value[0], plainAtLevel[i],
                        $"最大固定のはずが、素の側の damage を下回った（階級 {pair.Key}）");
                }

                comparedWithPlain++;
            }

            bool plainVaried = false;
            foreach (KeyValuePair<int, List<int>> pair in plain)
            {
                for (int i = 1; i < pair.Value.Count && !plainVaried; i++)
                {
                    if (pair.Value[i] != pair.Value[0]) plainVaried = true;
                }
            }

            Assert.Greater(steadyChecked, 0, "同じ階級で 2 回以上殴れず、検証できなかった");
            Assert.Greater(
                comparedWithPlain, 0, "素の側と同じ階級の標本が無く、最大値かどうかを見られなかった");
            Assert.IsTrue(plainVaried, "素の側の damage が一度も揺れず、対照になっていない");
        }

        /// <summary>
        /// ソロで殴り続け、<b>階級ごとに</b>実際に与えた damage を集める。
        /// <paramref name="upgrade"/> が <see cref="PioneerUpgrade.None"/> 以外なら、
        /// 提示に出た時点でそれを取る（出なければその走行は素のまま進む）。
        /// </summary>
        private static Dictionary<int, List<int>> CollectAttackDamage(PioneerUpgrade upgrade)
        {
            var byLevel = new Dictionary<int, List<int>>();

            for (int seed = 0; seed < 24; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1);
                bool taken = upgrade == PioneerUpgrade.None;
                int submits = 0;

                while (IsRunning(battle) && submits++ < 400)
                {
                    GalaxyPioneerState state = battle.BuildState();

                    if ((PioneerPhase)state.Phase == PioneerPhase.Upgrading)
                    {
                        if (!taken && TakeUpgrade(battle, 0, upgrade)) { taken = true; continue; }

                        // ⚠️ 目当ての札が出ないうちに他を取ると火力が動く。エネルギーだけを
                        //    触る札に逃がし、それも無ければその走行は捨てる。
                        if (!TakeUpgrade(battle, 0, PioneerUpgrade.GuardEnergy)
                            && !TakeUpgrade(battle, 0, PioneerUpgrade.EnergyCap))
                        {
                            break;
                        }
                        continue;
                    }

                    if (AdvanceBetweenFloors(battle)) continue;

                    // ⚠️ 弱体を受けている turn は攻撃力が別の式になる。混ぜない
                    if (state.MemberWeakenTurns[0] > 0) break;

                    int dealt = DealFirstAttack(battle);
                    if (dealt < 0) continue;
                    if (!taken) continue;

                    int level = state.MemberLevel[0];
                    if (!byLevel.TryGetValue(level, out List<int> list))
                    {
                        list = new List<int>();
                        byLevel[level] = list;
                    }
                    list.Add(dealt);
                }
            }

            return byLevel;
        }

        [Test]
        public void しゃへいの強化でエネルギーが多く戻り上限も上がる()
        {
            // ⚠️ 上限を上げる強化は、上限まで貯めて初めて画面に出る。実際に 4 を
            //    越えられることを見ること（GetUpgradedEnergyMax を読むだけでは、
            //    戦闘側が ENERGY_MAX で頭打ちにしていても気付けない）。
            int checkedGuard = 0;
            int checkedCap = 0;

            for (int seed = 0; seed < SWEEP_RUNS && (checkedGuard == 0 || checkedCap == 0); seed++)
            {
                GalaxyPioneerBattle battle = PlayToFirstUpgrade(seed);
                if (battle.Phase != PioneerPhase.Upgrading) continue;

                bool tookGuard = TakeUpgrade(battle, 0, PioneerUpgrade.GuardEnergy);
                if (!tookGuard && !TakeUpgrade(battle, 0, PioneerUpgrade.EnergyCap)) continue;
                if (!battle.SubmitCommand(P1, PioneerCommand.Advance, -1)) continue;

                if (tookGuard && checkedGuard == 0)
                {
                    // ⚠️ 上限まで 2 以上空けてから見ること。残り 1 だと上限で頭打ちになり、
                    //    強化が効いていても +1 しか観測できない（区画へ入った直後は
                    //    区画クリアの +1 が乗っていて、まず空きが足りない）。
                    //    全体攻撃で 2 使って空きを作る。
                    if (!SpendEnergyForGuardTest(battle)) continue;

                    GalaxyPioneerState before = battle.BuildState();
                    if (before.MemberEnergy[0] > GalaxyPioneerContent.ENERGY_MAX - 2) continue;

                    Assert.IsTrue(
                        battle.SubmitCommand(P1, PioneerCommand.Guard, -1), "しゃへいが通らなかった");

                    int gained = battle.BuildState().MemberEnergy[0] - before.MemberEnergy[0];

                    // ⚠️ 期待値を GetUpgradedGuardEnergyGain から作るだけにしないこと。
                    //    その関数を「常に 1」に壊すと期待値も 1 になり、テストが自分の
                    //    尻尾を追って緑になる（2026-09-02 の変異テストで実際に通った）。
                    //    素の 1 より多いことを直に見ること。
                    Assert.Greater(gained, 1, "しゃへいで戻るエネルギーが強化されていない");
                    Assert.AreEqual(
                        GalaxyPioneerContent.GetUpgradedGuardEnergyGain(1), gained,
                        "しゃへいで戻る量が、強化の表と食い違っている");

                    checkedGuard++;
                    continue;
                }

                if (tookGuard || checkedCap > 0) continue;

                // EN 上限。しゃへいを繰り返して、素の上限 4 を越えられることを見る
                int submits = 0;
                while (battle.Phase == PioneerPhase.Battle && submits++ < 20)
                {
                    if (!battle.SubmitCommand(P1, PioneerCommand.Guard, -1)) break;

                    if (battle.BuildState().MemberEnergy[0] > GalaxyPioneerContent.ENERGY_MAX)
                    {
                        checkedCap++;
                        break;
                    }
                }
            }

            Assert.Greater(checkedGuard, 0, "しゃへいの強化を確かめられなかった");
            Assert.Greater(
                checkedCap, 0,
                $"EN が素の上限 {GalaxyPioneerContent.ENERGY_MAX} を越えられず、上限の強化が効いていない");
        }

        /// <summary>
        /// 全体攻撃でエネルギーを使い、しゃへいの効き目を測れる空きを作る。
        /// 作れなければ false（敵を倒し切って区画が変わった場合など）。
        /// </summary>
        private static bool SpendEnergyForGuardTest(GalaxyPioneerBattle battle)
        {
            int guard = 0;
            while (battle.Phase == PioneerPhase.Battle && guard++ < 8)
            {
                GalaxyPioneerState state = battle.BuildState();
                if (state.MemberEnergy[0] <= GalaxyPioneerContent.ENERGY_MAX - 2) return true;
                if (state.MemberEnergy[0] < GalaxyPioneerContent.SKILL_ENERGY_COST) return false;

                if (!battle.SubmitCommand(P1, PioneerCommand.Skill, -1)) return false;
            }

            return battle.Phase == PioneerPhase.Battle
                && battle.BuildState().MemberEnergy[0] <= GalaxyPioneerContent.ENERGY_MAX - 2;
        }

        [Test]
        public void 区画開始時にエネルギーが満タンになる強化()
        {
            int compared = 0;

            for (int seed = 0; seed < SWEEP_RUNS && compared == 0; seed++)
            {
                GalaxyPioneerBattle battle = PlayToFirstUpgrade(seed);
                if (battle.Phase != PioneerPhase.Upgrading) continue;

                // ⚠️ 満タンでない状態で取ること。満タンなら効き目が見えない
                if (battle.BuildState().MemberEnergy[0] >= GalaxyPioneerContent.ENERGY_MAX) continue;
                if (!TakeUpgrade(battle, 0, PioneerUpgrade.FullEnergyOnFloor)) continue;

                Assert.IsTrue(battle.SubmitCommand(P1, PioneerCommand.Advance, -1), "進むが通らなかった");

                Assert.AreEqual(
                    GalaxyPioneerContent.ENERGY_MAX, battle.BuildState().MemberEnergy[0],
                    "区画へ入ってもエネルギーが満タンになっていない");

                compared++;
            }

            Assert.Greater(compared, 0, "比べられる場面が作れず、検証できなかった");
        }

        [Test]
        public void 区画開始の満タンは上げたあとの上限まで満たす()
        {
            // ⚠️ 「満タン」を ENERGY_MAX と書くと、EN 上限を上げた隊員が 4/6 で区画を
            //    始めることになり、上げた意味が黙って消える。上限を上げた状態で見ること
            //    （2026-09-02 のレビュー 2 周目の指摘）。
            int compared = 0;

            for (int seed = 0; seed < SWEEP_RUNS * 2 && compared == 0; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1);
                int submits = 0;

                while (IsRunning(battle) && submits++ < 400 && compared == 0)
                {
                    GalaxyPioneerState state = battle.BuildState();

                    if ((PioneerPhase)state.Phase == PioneerPhase.Upgrading)
                    {
                        // 目当ての 2 枚を優先し、無ければ何でも取る（エネルギー以外は
                        // この検証に関わらない）
                        if (!TakeUpgrade(battle, 0, PioneerUpgrade.FullEnergyOnFloor)
                            && !TakeUpgrade(battle, 0, PioneerUpgrade.EnergyCap)
                            && !TakeOneUpgrade(battle))
                        {
                            break;
                        }
                        continue;
                    }

                    if ((PioneerPhase)state.Phase == PioneerPhase.Deciding)
                    {
                        int capStacks = StackOf(state, 0, PioneerUpgrade.EnergyCap);
                        bool ready = capStacks > 0
                            && StackOf(state, 0, PioneerUpgrade.FullEnergyOnFloor) > 0;

                        int max = GalaxyPioneerContent.GetUpgradedEnergyMax(capStacks);
                        bool measurable = ready && state.MemberEnergy[0] < max;

                        if (!battle.SubmitCommand(P1, PioneerCommand.Advance, -1)) break;
                        if (!measurable) continue;

                        Assert.Greater(
                            max, GalaxyPioneerContent.ENERGY_MAX,
                            "上限が上がっていない状態で測ろうとしている（検証の前提が崩れている）");

                        int filled = battle.BuildState().MemberEnergy[0];

                        // ⚠️ GetUpgradedEnergyMax との突き合わせ<b>だけ</b>にしないこと。
                        //    戦闘側も同じ関数を呼ぶので、段数と上限の対応表そのものが
                        //    壊れると期待値も一緒に壊れて緑のままになる（2026-09-02 の
                        //    レビュー 3 周目の指摘）。素の上限を越えたことを直に見る。
                        Assert.Greater(
                            filled, GalaxyPioneerContent.ENERGY_MAX,
                            "区画へ入ったときの満タンが、素の上限で頭打ちになっている");

                        Assert.AreEqual(
                            max, filled,
                            "区画へ入ったときに、上げたあとの上限まで満たされていない");

                        compared++;
                        continue;
                    }

                    int member = FindWaitingMember(state);
                    if (member < 0) break;

                    PioneerCommand command = AttackWeakest(state, member, out int target);
                    if (!battle.SubmitCommand(state.MemberSteamIds[member], command, target))
                    {
                        if (!battle.SubmitCommand(
                                state.MemberSteamIds[member], PioneerCommand.Guard, -1)) break;
                    }
                }
            }

            Assert.Greater(
                compared, 0, "EN 上限と区画満タンを両方持つ場面が作れず、検証できなかった");
        }

        [Test]
        public void 掃討波の強化で全体攻撃の合計が増える()
        {
            int compared = 0;

            for (int seed = 0; seed < SWEEP_RUNS && compared == 0; seed++)
            {
                if (!TryPairedRun(seed, PioneerUpgrade.SkillPower,
                        out GalaxyPioneerBattle boosted, out GalaxyPioneerBattle plain))
                {
                    continue;
                }

                int b = DealSkill(boosted);
                int p = DealSkill(plain);
                if (b < 0 || p < 0) continue;

                Assert.Greater(b, p, $"掃討波を強化しても合計 damage が増えていない（seed {seed}）");
                compared++;
            }

            Assert.Greater(compared, 0, "比べられる場面が作れず、検証できなかった");
        }

        /// <summary>
        /// 全体攻撃を 1 回撃ち、敵全体から実際に減った HP の合計を返す。
        /// エネルギー不足・倒し切りで比べられないときは -1。
        /// </summary>
        private static int DealSkill(GalaxyPioneerBattle battle)
        {
            GalaxyPioneerState before = battle.BuildState();
            if (before.MemberEnergy[0] < GalaxyPioneerContent.SKILL_ENERGY_COST) return -1;

            int total = 0;
            for (int e = 0; e < before.EnemyHp.Length; e++) total += before.EnemyHp[e];

            if (!battle.SubmitCommand(before.MemberSteamIds[0], PioneerCommand.Skill, -1)) return -1;

            GalaxyPioneerState after = battle.BuildState();

            // 倒し切って区画が変わったら比べられない
            if ((PioneerPhase)after.Phase != PioneerPhase.Battle) return -1;
            if (after.EnemyHp.Length != before.EnemyHp.Length) return -1;

            int remain = 0;
            for (int e = 0; e < after.EnemyHp.Length; e++)
            {
                if (after.EnemyHp[e] <= 0) return -1;
                remain += after.EnemyHp[e];
            }

            return total - remain;
        }

        [Test]
        public void 吸収の強化で殴ると自分のHPが戻る()
        {
            // ⚠️ 満タンでは効き目が見えない。傷ついたターンを待つこと。
            // ⚠️ 敵の攻撃予告が無いターンで見ること。混ぜると、戻った HP が
            //    同じターンの敵フェーズで削られて検出できない。
            int compared = 0;

            for (int seed = 0; seed < SWEEP_RUNS * 2 && compared == 0; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1);
                bool taken = false;
                int submits = 0;

                while (IsRunning(battle) && submits++ < 400 && compared == 0)
                {
                    GalaxyPioneerState state = battle.BuildState();

                    if ((PioneerPhase)state.Phase == PioneerPhase.Upgrading)
                    {
                        if (!taken)
                        {
                            if (!TakeUpgrade(battle, 0, PioneerUpgrade.LifeSteal)) break;
                            taken = true;
                            continue;
                        }

                        // 取ったあとは HP を触らない札だけを取る（回復量が混ざらないように）
                        if (!TakeUpgrade(battle, 0, PioneerUpgrade.GuardEnergy)
                            && !TakeUpgrade(battle, 0, PioneerUpgrade.EnergyCap))
                        {
                            break;
                        }
                        continue;
                    }

                    if (AdvanceBetweenFloors(battle)) continue;

                    // 傷ついていて、そのターンに敵の攻撃予告が無いときだけ測れる
                    bool measurable = taken
                        && CountAttackIntents(state) == 0
                        && state.MemberHp[0] > 0
                        && state.MemberHp[0] < state.MemberMaxHp[0];

                    int before = state.MemberHp[0];
                    int dealt = DealFirstAttack(battle);
                    if (dealt < 0) continue;
                    if (!measurable) continue;

                    Assert.Greater(
                        battle.BuildState().MemberHp[0], before,
                        $"吸収の強化を取って殴ったのに HP が戻っていない（seed {seed}）");
                    compared++;
                }
            }

            Assert.Greater(compared, 0, "傷ついた状態で殴れる場面が作れず、検証できなかった");
        }

        [Test]
        public void 補給の強化は施す側の段数で効く()
        {
            // ⚠️ 受ける側の段数で決めると、誰が起こしても同じ量になり、補給を伸ばした
            //    隊員の値打ちが消える。回復量は「相手の最大 HP × 施す側の割合」なので、
            //    <b>同じ相手（P2）</b>を、補給の段数が多い側と少ない側が別々のターンに
            //    補給して、その量を比べる。
            // ⚠️ 2 人なので、1 人が出しただけではターンが解決しない。必ず両方出すこと。
            // ⚠️ 誰がどの札を取るかを縛らないこと。縛ると提示が合わずに場面が作れない
            //    （2026-09-02 に、対照用の札だけを取らせようとして 480 種すべて空振りした）。
            //    代わりに、測るその瞬間の段数を状態から読んで、条件が揃ったときだけ測る。
            int compared = 0;

            for (int seed = 0; seed < SWEEP_RUNS * 2 && compared == 0; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2);

                int healedByBoosted = -1;
                int healedByPlain = -1;
                int measuredMaxHp = -1;

                int submits = 0;
                while (IsRunning(battle) && submits++ < 600 && compared == 0)
                {
                    GalaxyPioneerState state = battle.BuildState();

                    if ((PioneerPhase)state.Phase == PioneerPhase.Upgrading)
                    {
                        if (!TakeOneUpgrade(battle)) break;
                        continue;
                    }

                    // ⚠️ 2 人なので、進むも<b>両方</b>が出さないと解決しない。P1 だけ出して
                    //    次へ進んだつもりになると、2 周目の submit が弾かれてループが抜け、
                    //    区画 1 の 3 ターンぶんしか見ないテストになる（2026-09-02 に踏んだ）。
                    if ((PioneerPhase)state.Phase == PioneerPhase.Deciding)
                    {
                        if (!AdvanceBetweenFloors(battle)) break;
                        continue;
                    }

                    int boostedStacks = StackOf(state, 0, PioneerUpgrade.RestHeal);
                    int plainStacks = StackOf(state, 1, PioneerUpgrade.RestHeal);

                    // ⚠️ 回復量は<b>ログから読む</b>こと。HP の増分で測ると、同じターンの
                    //    敵フェーズで削られた分が混ざる。敵の攻撃予告が無いターンを待つ手も
                    //    あるが、2 体とも殴らないターンはめったに来ず、場面が作れない
                    //    （2026-09-02 に 480 種すべて空振りした）。
                    // ⚠️ 上限で頭打ちになると量が truncate される。P2 が十分に傷ついている
                    //    ときだけ測る。
                    // ⚠️ 2 回の測定で相手の最大 HP が変わっていたら比べないこと（区画を
                    //    抜けると階級が上がる）。
                    bool measurable = boostedStacks > plainStacks
                        && state.MemberHp[0] > 0
                        && state.MemberHp[1] > 0
                        && state.MemberHp[1] * 2 < state.MemberMaxHp[1];

                    if (measurable)
                    {
                        if (measuredMaxHp >= 0 && measuredMaxHp != state.MemberMaxHp[1])
                        {
                            // 相手が育った。測り直す
                            healedByBoosted = -1;
                            healedByPlain = -1;
                        }

                        measuredMaxHp = state.MemberMaxHp[1];

                        bool boostedTurn = healedByBoosted < 0;

                        // 補給する側だけを替え、相手は必ず P2。もう 1 人はしゃへいで
                        // ターンを進める（しゃへいは HP を触らない）
                        int healerIndex = boostedTurn ? 0 : 1;
                        ulong healer = boostedTurn ? P1 : P2;
                        ulong other = boostedTurn ? P2 : P1;

                        Assert.IsTrue(
                            battle.SubmitCommand(healer, PioneerCommand.Rest, 1),
                            "補給が通らなかった");
                        Assert.IsTrue(
                            battle.SubmitCommand(other, PioneerCommand.Guard, -1),
                            "しゃへいが通らなかった");

                        int healed = FindLoggedRestAmount(battle.BuildState(), healerIndex, 1);
                        if (healed < 0) continue;

                        if (boostedTurn) healedByBoosted = healed;
                        else healedByPlain = healed;

                        if (healedByBoosted >= 0 && healedByPlain >= 0)
                        {
                            Assert.Greater(
                                healedByBoosted, healedByPlain,
                                "補給の強化が施す側ではなく受ける側で効いている"
                                    + $"（強化した側 {healedByBoosted} 段{boostedStacks} / "
                                    + $"素の側 {healedByPlain} 段{plainStacks}・seed {seed}）");

                            compared++;
                        }

                        continue;
                    }

                    // 測れないターンは、両方が殴って先へ進める
                    for (int m = 0; m < 2; m++)
                    {
                        GalaxyPioneerState turn = battle.BuildState();
                        int waiting = FindWaitingMember(turn);
                        if (waiting < 0) break;

                        PioneerCommand command = AttackWeakest(turn, waiting, out int target);
                        if (!battle.SubmitCommand(turn.MemberSteamIds[waiting], command, target))
                            battle.SubmitCommand(turn.MemberSteamIds[waiting], PioneerCommand.Guard, -1);
                    }
                }
            }

            Assert.Greater(compared, 0, "同じ相手を 2 人が補給できる場面が作れず、検証できなかった");
        }

        /// <summary>
        /// そのターンのログから、補給で実際に回復した量を読む。見つからなければ -1。
        ///
        /// ⚠️ ログの<b>件数</b>で数えないこと（8 件の巻き取り式で、解決したターンの
        ///    ほとんどが飽和している）。ここでやっているのは、符号と主体・対象の一致で
        ///    その 1 行を<b>探す</b>ことであり、件数には依存しない。
        /// </summary>
        private static int FindLoggedRestAmount(GalaxyPioneerState state, int actor, int target)
        {
            if (state.Log == null) return -1;

            for (int i = state.Log.Length - 1; i >= 0; i--)
            {
                PioneerLogEntry entry = state.Log[i];
                if (entry.Code != (int)PioneerLogCode.MemberRest) continue;
                if (entry.MemberIndex != actor || entry.TargetMember != target) continue;

                return entry.Amount;
            }

            return -1;
        }

        [Test]
        public void 強化は走行をまたいで残らない()
        {
            // ⚠️ 残ると、1 回積んだ隊がそのまま次の走行を始めることになり、
            //    深さの記録が積み上げ勝負になる。セーブに書かれないだけでは足りず、
            //    同じ盤面を使い回す「もういちど」でも消えていなければならない。
            GalaxyPioneerBattle battle = FindSoloUpgradeScene();
            Assert.IsNotNull(battle, "強化の場面が作れず、検証できなかった");

            Assert.IsTrue(TakeOneUpgrade(battle), "強化が受理されなかった");

            GalaxyPioneerState picked = battle.BuildState();
            int totalStacks = 0;
            for (int k = 0; k < GalaxyPioneerContent.UPGRADE_KIND_COUNT; k++)
                totalStacks += picked.MemberUpgradeStacks[k];

            Assert.AreEqual(1, totalStacks, "強化が 1 段積まれていない");

            // 持ち帰って結果画面へ出し、そこから募集中へ戻す
            Assert.IsTrue(battle.SubmitCommand(P1, PioneerCommand.Retreat, -1), "持ち帰りが通らなかった");
            Assert.AreEqual(PioneerPhase.Result, battle.Phase, "結果画面へ移っていない");
            Assert.IsTrue(battle.ResetToRecruiting(), "募集中へ戻せなかった");

            GalaxyPioneerState fresh = battle.BuildState();
            for (int k = 0; k < GalaxyPioneerContent.UPGRADE_KIND_COUNT; k++)
            {
                Assert.AreEqual(
                    0, fresh.MemberUpgradeStacks[k], $"前の走行の強化が残っている（{k}）");
            }

            Assert.AreEqual(
                GalaxyPioneerContent.GetMaxHp(1), fresh.MemberMaxHp[0],
                "最大 HP に前の走行の強化が残っている");

            // ⚠️ 開始（TryStart）側でも消えていること。もういちどを通さずに
            //    次の走行へ入る道が別にある。
            Assert.IsTrue(battle.TryStart(99), "開始できなかった");
            Assert.AreEqual(
                GalaxyPioneerContent.GetMaxHp(1), battle.BuildState().MemberMaxHp[0],
                "開始しても前の走行の強化が残っている");
        }

        [Test]
        public void 強化を選ばないまま抜けると残りだけで決断へ進む()
        {
            // ⚠️ 抜けた人の待ちが消えないと、その卓は永久に決断へ進まない。
            for (int seed = 0; seed < SWEEP_RUNS; seed++)
            {
                GalaxyPioneerBattle battle = StartBattle(seed, P1, P2);
                int submits = 0;

                while (battle.Phase == PioneerPhase.Battle && submits++ < 2000)
                {
                    GalaxyPioneerState turn = battle.BuildState();
                    int member = FindWaitingMember(turn);
                    if (member < 0) break;

                    PioneerCommand command = AttackWeakest(turn, member, out int target);
                    if (!battle.SubmitCommand(turn.MemberSteamIds[member], command, target))
                        battle.SubmitCommand(turn.MemberSteamIds[member], PioneerCommand.Guard, -1);
                }

                if (battle.Phase != PioneerPhase.Upgrading) continue;

                GalaxyPioneerState state = battle.BuildState();
                int slot = FindFirstOfferSlot(state, 0);
                Assert.IsTrue(
                    battle.SubmitCommand(P1, PioneerCommand.Upgrade, slot), "強化が受理されなかった");

                Assert.AreEqual(
                    PioneerPhase.Upgrading, battle.Phase, "1 人選んだだけで段階が進んだ");

                battle.Leave(P2);

                Assert.AreEqual(
                    PioneerPhase.Deciding, battle.Phase,
                    "選ばないまま抜けた人を待ち続けている");
                return;
            }

            Assert.Fail("2 人の強化の場面が作れず、検証できなかった");
        }
    }
}
