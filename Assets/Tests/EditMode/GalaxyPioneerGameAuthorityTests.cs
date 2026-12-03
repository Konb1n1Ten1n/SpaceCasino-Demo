using NUnit.Framework;
using SpaceCasino.House;
using UnityEngine;

namespace SpaceCasino.Tests.EditMode
{
    /// <summary>
    /// 筐体（<see cref="GalaxyPioneerGame"/>）の<b>権威側の経路</b>の契約テスト。
    ///
    /// 進行の権威は 1 か所にしかない。ソロなら自分、マルチならホストである。
    /// ここで確かめるのはソロ（＝未接続で自分が権威）の側。
    ///
    /// <b>ここで守れること</b>: 無効な要求が段階を動かさない・例外を出さない・
    /// 自分の選択を「選び終えた」まま固めない。受理された要求はちゃんとターンを解決する。
    ///
    /// <b>ここでは守れないこと（誤解しないこと）</b>:
    /// <list type="bullet">
    /// <item><see cref="GalaxyPioneerGame.RequestCommand"/> の <c>RepublishToSelf()</c> が
    /// 実際に走ったかは<b>見張れていない</b>。受理されなかったコマンドは盤面を一切変えないので、
    /// 送り直した状態は手元の状態と値が同じになる。呼び出しを丸ごと消してもここは全部緑のままである。
    /// 効き目が出るのは画面の再描画（<c>GalaxyPioneerUI.Render</c>）だが、下記のとおり
    /// このテストは画面を開かないため観測できない。<b>Play Mode か実機 2 台でしか確かめられない。</b></item>
    /// <item><c>ServerHandleStart</c> の「隊に居る人だけが開始できる」判定にも到達していない。
    /// 参加しないと盤面が作られず、その手前の <c>m_Battle == null</c> で弾かれるため。
    /// 公開 API だけでは「盤面はあるが自分は隊に居ない」を作れない。</item>
    /// <item>マルチのゲスト側（Command → ServerAnswerRejection → TargetRpc）は Mirror の
    /// セッションが要るので扱えない。<b>実機 2 台での横断検証は別に必要である。</b></item>
    /// </list>
    ///
    /// ⚠️ 結果画面まで進めないこと。段階が結果へ移ると
    ///    <see cref="HouseMiniGameTrophyService"/> が動き、<b>実際のセーブに書き込む</b>。
    ///    テストで踏破させるとハイスコアとトロフィーが本物のセーブに入る。
    /// ⚠️ 画面（<c>OnOpened</c>）は開かないこと。カメラとカーソルを押さえる
    ///    <see cref="HouseMiniGameHost"/> を通ることになり、エディタの状態が汚れる。
    ///    ここで見たいのは要求の受理と差し戻しだけなので、公開の Request 系だけを叩く。
    /// </summary>
    public sealed class GalaxyPioneerGameAuthorityTests
    {
        private GameObject m_Object;
        private GalaxyPioneerGame m_Game;

        [SetUp]
        public void SetUp()
        {
            // ⚠️ この一群は「未接続なので自分が権威」を前提にしている。同じアセンブリに
            //    Mirror を使うテストが増えて後始末を忘れると IsAuthority が偽へ倒れ、
            //    ここが丸ごと「要求を投げるが何も起きない経路」に化けて、
            //    緑のまま意味を失う。前提が崩れていたら気付けるようにしておく。
            Assert.IsFalse(
                Network.HouseMiniGameNetworkSync.Active,
                "ネットワークセッションが残っている。ソロ前提のこのテストは成立しない");

            m_Object = new GameObject("GalaxyPioneerGame(テスト用)");
            m_Game = m_Object.AddComponent<GalaxyPioneerGame>();
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Object != null) Object.DestroyImmediate(m_Object);

            m_Object = null;
            m_Game = null;
        }

        /// <summary>いま自分の席が何を選んでいるか。席が無ければ null。</summary>
        private static PioneerCommand? FindLocalCommand(in GalaxyPioneerState state)
        {
            int index = GalaxyPioneerGame.FindLocalMemberIndex(state);
            if (index < 0) return null;

            return (PioneerCommand)state.MemberCommands[index];
        }

        [Test]
        public void ソロなら参加も開始も自分で通る()
        {
            // ⚠️ 未接続なら IsAuthority は常に真。ソロとマルチで別の道を作っていないことの確認でもある。
            m_Game.RequestJoin();

            Assert.IsTrue(m_Game.TryGetState(out GalaxyPioneerState joined), "参加しても状態が配られていない");
            Assert.AreEqual((int)PioneerPhase.Recruiting, joined.Phase);
            Assert.IsTrue(
                GalaxyPioneerGame.IsLocalMemberPresent(joined),
                "参加したのに自分の席が無い");

            m_Game.RequestStart();

            Assert.IsTrue(m_Game.TryGetState(out GalaxyPioneerState started));
            Assert.AreEqual((int)PioneerPhase.Battle, started.Phase, "開始しても戦闘に入っていない");
            Assert.AreEqual(1, started.Floor, "最初の区画は 1 のはず");
        }

        [Test]
        public void 受理されないコマンドで段階も自分の選択も動かない()
        {
            // ⚠️ このテストは RepublishToSelf の見張りには<b>なっていない</b>。
            //    受理されなかったコマンドは盤面を一切変えないので、送り直した状態は
            //    手元の状態と値が同じになり、呼び出しを消しても緑のままである。
            //    ここで守れるのは「無効な値で段階が動かない」「選び終えた印が残らない」
            //    「例外で落ちない」までで、送り直し自体は Play Mode か実機 2 台の担当。
            m_Game.RequestJoin();
            m_Game.RequestStart();

            Assert.IsTrue(m_Game.TryGetState(out GalaxyPioneerState before));
            Assert.AreEqual((int)PioneerPhase.Battle, before.Phase);
            Assert.AreEqual(
                PioneerCommand.None, FindLocalCommand(before),
                "開始直後なのに何か選んだことになっている");

            // 対象を取るコマンドに、ありえない対象を渡す（受理されない）
            m_Game.RequestCommand(PioneerCommand.Attack, -1);

            Assert.IsTrue(
                m_Game.TryGetState(out GalaxyPioneerState after),
                "受理されなかったあと、描くべき状態が手元から消えている");
            Assert.AreEqual(
                (int)PioneerPhase.Battle, after.Phase,
                "受理されなかっただけで段階が動いている");
            Assert.AreEqual(
                PioneerCommand.None, FindLocalCommand(after),
                "受理されなかったのに「選び終えた」状態のままになっている（選び直せない）");
        }

        [Test]
        public void 範囲外の敵や未定義のコマンドでも手番は止まらない()
        {
            m_Game.RequestJoin();
            m_Game.RequestStart();

            Assert.IsTrue(m_Game.TryGetState(out GalaxyPioneerState battle));
            int enemyCount = battle.EnemyKinds.Length;

            m_Game.RequestCommand(PioneerCommand.Attack, enemyCount);
            m_Game.RequestCommand(PioneerCommand.Attack, int.MaxValue);
            m_Game.RequestCommand((PioneerCommand)99, -1);
            m_Game.RequestCommand(PioneerCommand.None, -1);

            Assert.IsTrue(m_Game.TryGetState(out GalaxyPioneerState after));
            Assert.AreEqual((int)PioneerPhase.Battle, after.Phase, "無効な値で段階が動いた");
            Assert.AreEqual(
                PioneerCommand.None, FindLocalCommand(after),
                "無効な値を送ったあと、選び直せない状態になっている");
        }

        [Test]
        public void 受理されたコマンドは状態に反映される()
        {
            // ⚠️ 受理と非受理の両方を見ること。片方だけだと、常に受理する／常に拒否する
            //    どちらの壊れ方も通ってしまう。
            m_Game.RequestJoin();
            m_Game.RequestStart();

            Assert.IsTrue(m_Game.TryGetState(out GalaxyPioneerState before));
            int turnBefore = before.Turn;

            // しゃへいは対象を取らないので必ず受理される。
            // ソロでは自分が出した時点で全員そろうため、そのままターンが解決する。
            m_Game.RequestCommand(PioneerCommand.Guard, -1);

            Assert.IsTrue(m_Game.TryGetState(out GalaxyPioneerState after));
            Assert.Greater(
                after.Turn, turnBefore,
                "受理されたのにターンが進んでいない（配信されていない）");
        }

        /// <summary>
        /// 戦闘を進めて強化の段階まで持っていく。届かなければ false。
        ///
        /// ⚠️ 結果画面まで進めないこと（<see cref="HouseMiniGameTrophyService"/> が動き、
        ///    実際のセーブに書き込む）。強化の段階は区画 1 をクリアした直後なので、
        ///    そこで止まれば安全である。
        ///
        /// ⚠️ <b>この安全は、区画 1 の数値がいまのままであることに寄りかかっている。</b>
        ///    2026-09-02 に数えた根拠はこう:
        ///      ・区画 1・ソロの敵は岩塊 1 体で固定（<c>BuildEncounterKinds</c> の 1 周目は
        ///        並びが決まっており、<c>GetEnemyCount(1, 1)</c> は 1）。HP 34・攻撃 6。
        ///      ・隊員は階級 1 で攻撃 10＋振れ幅 0〜4。<b>毎ターン最低 10</b> 入るので、
        ///        遅くとも 4 ターンで倒し切る。
        ///      ・岩塊は溜め→強打の交互で、隊員の攻撃で倒れたターンは敵の手番が来ない。
        ///        受けるのは強打 1 発（13〜16）だけで、HP 58 に対して余裕がある。
        ///    <b>区画 1 の敵数・敵の攻撃力・隊員の初期値を動かしたら、ここを数え直すこと。</b>
        ///    崩れると、このテストは EditMode を回すたび本物のセーブへ書き込む側に倒れる。
        ///
        /// ⚠️ 結果画面に入ってしまったら<b>黙って false を返さない</b>こと。書き込みは
        ///    <c>RequestCommand</c> の中で同期的に終わっているので、静かに失敗させると
        ///    「セーブを汚したのに気付かない」になる。そこは <see cref="Assert.Fail"/> で落とす。
        /// </summary>
        private bool PlayToUpgrading()
        {
            m_Game.RequestJoin();
            m_Game.RequestStart();

            for (int i = 0; i < 40; i++)
            {
                if (!m_Game.TryGetState(out GalaxyPioneerState state)) return false;

                var phase = (PioneerPhase)state.Phase;
                if (phase == PioneerPhase.Upgrading) return true;

                if (phase == PioneerPhase.Result)
                {
                    Assert.Fail(
                        "区画 1 で結果画面に入った。区画 1 の数値が変わって、テストが"
                            + "本物のセーブへ書き込んだ可能性がある（PlayToUpgrading の注意書きを読むこと）");
                }

                if (phase != PioneerPhase.Battle) return false;

                int target = -1;
                for (int e = 0; e < state.EnemyKinds.Length; e++)
                {
                    if (state.EnemyHp[e] > 0) { target = e; break; }
                }
                if (target < 0) return false;

                m_Game.RequestCommand(PioneerCommand.Attack, target);
            }

            return false;
        }

        [Test]
        public void 強化は提示された枠の番号でだけ受理される()
        {
            // ⚠️ 送信は Command なので画面を通さず叩ける。枠の範囲を権威側で見ていないと、
            //    提示されていない強化を好きなだけ取れる。
            Assert.IsTrue(PlayToUpgrading(), "強化の段階まで進めず、検証できなかった");

            Assert.IsTrue(m_Game.TryGetState(out GalaxyPioneerState before));

            int stacksBefore = 0;
            for (int k = 0; k < GalaxyPioneerContent.UPGRADE_KIND_COUNT; k++)
                stacksBefore += before.MemberUpgradeStacks[k];
            Assert.AreEqual(0, stacksBefore, "選ぶ前から強化が積まれている");

            m_Game.RequestCommand(PioneerCommand.Upgrade, -1);
            m_Game.RequestCommand(PioneerCommand.Upgrade, GalaxyPioneerContent.UPGRADE_CHOICE_COUNT);
            m_Game.RequestCommand(PioneerCommand.Upgrade, int.MaxValue);

            Assert.IsTrue(
                m_Game.TryGetState(out GalaxyPioneerState after),
                "受理されなかったあと、描くべき状態が手元から消えている");
            Assert.AreEqual(
                (int)PioneerPhase.Upgrading, after.Phase, "無効な枠で段階が動いた");
            Assert.AreEqual(
                PioneerCommand.None, FindLocalCommand(after),
                "無効な枠を送ったあと、選び直せない状態になっている");

            int stacksAfter = 0;
            for (int k = 0; k < GalaxyPioneerContent.UPGRADE_KIND_COUNT; k++)
                stacksAfter += after.MemberUpgradeStacks[k];
            Assert.AreEqual(0, stacksAfter, "無効な枠なのに強化が積まれた");
        }

        [Test]
        public void 段階に合わないコマンドは強化の段階でも弾かれる()
        {
            Assert.IsTrue(PlayToUpgrading(), "強化の段階まで進めず、検証できなかった");

            // 戦闘のコマンドも、進退の決断も、この段階では出せない
            m_Game.RequestCommand(PioneerCommand.Attack, 0);
            m_Game.RequestCommand(PioneerCommand.Guard, -1);
            m_Game.RequestCommand(PioneerCommand.Advance, -1);
            m_Game.RequestCommand(PioneerCommand.Retreat, -1);

            Assert.IsTrue(m_Game.TryGetState(out GalaxyPioneerState after));
            Assert.AreEqual(
                (int)PioneerPhase.Upgrading, after.Phase,
                "強化の段階で、別の段階のコマンドが通っている");
            Assert.AreEqual(
                PioneerCommand.None, FindLocalCommand(after),
                "弾かれたのに「選び終えた」状態のままになっている");
        }

        [Test]
        public void 強化を選ぶと決断へ進み提示は配信から消える()
        {
            Assert.IsTrue(PlayToUpgrading(), "強化の段階まで進めず、検証できなかった");

            Assert.IsTrue(m_Game.TryGetState(out GalaxyPioneerState before));

            int slot = -1;
            for (int i = 0; i < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; i++)
            {
                if (GalaxyPioneerContent.IsValidUpgrade(before.MemberUpgradeOffers[i])) { slot = i; break; }
            }
            Assert.GreaterOrEqual(slot, 0, "提示が 1 つも配信されていない");

            int picked = before.MemberUpgradeOffers[slot];

            m_Game.RequestCommand(PioneerCommand.Upgrade, slot);

            Assert.IsTrue(m_Game.TryGetState(out GalaxyPioneerState after));
            Assert.AreEqual(
                (int)PioneerPhase.Deciding, after.Phase, "強化を選んでも決断へ進んでいない");
            Assert.AreEqual(
                1, after.MemberUpgradeStacks[picked], "選んだ強化が積まれていない");

            // ⚠️ 提示は強化の段階でだけ載せること。残ると、決断の画面が前の 3 択を
            //    掴んで描ける状態になる。
            for (int i = 0; i < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; i++)
            {
                Assert.IsFalse(
                    GalaxyPioneerContent.IsValidUpgrade(after.MemberUpgradeOffers[i]),
                    "決断へ移ったのに提示が配信に残っている");
            }
        }

        [Test]
        public void 盤面が無いうちは開始要求で戦闘が始まらない()
        {
            // ⚠️ 名前のとおりのことしか見ていない。「隊に居ない人は開始できない」を
            //    確かめているつもりで書くと嘘になる。参加しないと盤面が作られないので、
            //    ServerHandleStart は HasMember の手前の m_Battle == null で弾かれ、
            //    その判定には一度も到達しない。公開 API だけでは
            //    「盤面はあるが自分は隊に居ない」を作れないため、ここは埋められない。
            //
            // ⚠️ `if (TryGetState(...)) { Assert... }` と書かないこと。この場面では状態が
            //    一度も配られないので、if の中に Assert を入れると到達しないまま緑になる。
            m_Game.RequestStart();

            bool hasState = m_Game.TryGetState(out GalaxyPioneerState state);
            bool inBattle = hasState && state.Phase == (int)PioneerPhase.Battle;

            Assert.IsFalse(inBattle, "参加していないのに戦闘が始まった");
        }
    }
}
