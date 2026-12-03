using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.House
{
    /// <summary>
    /// 「銀河開拓記」の中身そのもの。<b>権威を持つ側だけ</b>がこれを回す
    /// （ソロなら自分、マルチならホスト）。ゲストは結果を受け取って描くだけ。
    ///
    /// ⚠️ Unity のオブジェクトにも Mirror にも触らないこと。ここが純粋なままなら、
    ///    ソロとホストで同じ 1 本の道を通せる。
    ///
    /// ⚠️ 隊員の並びは戦闘のあいだ変えないこと。ログの隊員番号がこの並びを指しており、
    ///    抜けた人を詰めると過去のログが別人の名前で描き直される。抜けた人は
    ///    <see cref="Member.Present"/> を false にして席だけ残す。
    ///
    /// ⚠️ 隊員の識別は SteamID で行う。接続 ID を使わない理由は
    ///    <see cref="GalaxyPioneerState.MemberSteamIds"/> の注意書きを読むこと。
    ///
    /// 遊びの骨格:
    ///   ターンの頭で敵が「次に何をするか」を決めて見せる（<see cref="PioneerEnemyIntent"/>）。
    ///   隊員はそれを見てから、狙う相手・しゃへい・補給・全体攻撃を決める。
    ///   全員そろったら 隊員 → 敵 の順に解決する。
    /// </summary>
    public sealed class GalaxyPioneerBattle
    {
        private sealed class Member
        {
            public ulong SteamId;

            /// <summary>まだ席に居るか。抜けたら false にして席だけ残す。</summary>
            public bool Present;

            public string Name;
            public int Hp;
            public int Level;
            public int Energy;
            public PioneerCommand Command;

            /// <summary>選んだ対象の番号。対象を取らないコマンドは -1。</summary>
            public int CommandTarget;

            public bool Guarding;

            /// <summary>弱体の残りターン。0 なら弱体していない。</summary>
            public int WeakenTurns;

            /// <summary>
            /// 戦闘中に抜けたときの最大 HP。スコアの HP ボーナスで、抜けた枠を
            /// <b>分母にだけ</b>残して数えるために控える。
            /// <b>0 なら「戦闘中に抜けた枠ではない」</b>の意味も兼ねる。
            ///
            /// ⚠️ 抜けたときの HP は控えないこと。控えて分子に入れると、
            ///    <see cref="CalculateHpBonus"/> に書いたとおり「元気なうちに抜ける」が
            ///    得になる。
            /// </summary>
            public int DepartedMaxHp;

            /// <summary>
            /// 積んだ強化の段数。添字は <see cref="PioneerUpgrade"/> の値。
            /// ⚠️ 走行のあいだだけのもの。<see cref="ResetMemberForNewRun"/> で必ず消すこと。
            /// </summary>
            public readonly int[] Upgrades = new int[GalaxyPioneerContent.UPGRADE_KIND_COUNT];

            /// <summary>
            /// いま提示している強化。空き枠は -1。
            /// ⚠️ 隊員ごとに別々に振ること。同じ 3 択を全員に見せると、
            ///    「毎回違う隊員になる」という今回の狙いがそのまま消える。
            /// </summary>
            public readonly int[] Offers = new int[GalaxyPioneerContent.UPGRADE_CHOICE_COUNT];

            /// <summary>提示している強化の数（0〜<see cref="GalaxyPioneerContent.UPGRADE_CHOICE_COUNT"/>）。</summary>
            public int OfferCount;

            /// <summary>その強化を何段積んでいるか。</summary>
            public int StackOf(PioneerUpgrade upgrade)
            {
                int index = (int)upgrade;
                return GalaxyPioneerContent.IsValidUpgrade(index) ? Upgrades[index] : 0;
            }

            /// <summary>その強化を持っているか。</summary>
            public bool Has(PioneerUpgrade upgrade) => StackOf(upgrade) > 0;

            /// <summary>強化を反映した最大 HP。</summary>
            public int MaxHp
                => GalaxyPioneerContent.GetUpgradedMaxHp(Level, StackOf(PioneerUpgrade.MaxHp));

            /// <summary>強化を反映したエネルギーの上限。</summary>
            public int EnergyMax
                => GalaxyPioneerContent.GetUpgradedEnergyMax(StackOf(PioneerUpgrade.EnergyCap));

            /// <summary>
            /// 強化と弱体を反映した攻撃力。
            /// ⚠️ 強化を先に掛け、弱体を最後に掛けること。順を入れ替えると丸めがずれて、
            ///    「強化したのに弱体中の攻撃力が変わらない」段が出る。
            /// </summary>
            public int Attack
            {
                get
                {
                    int raw = Mathf.Max(
                        1,
                        Mathf.RoundToInt(
                            GalaxyPioneerContent.GetAttack(Level)
                            * GalaxyPioneerContent.GetUpgradedAttackMultiplier(
                                StackOf(PioneerUpgrade.Attack))));

                    if (WeakenTurns <= 0) return raw;
                    return Mathf.Max(1, Mathf.RoundToInt(raw * GalaxyPioneerContent.WEAKEN_ATTACK_RATIO));
                }
            }

            /// <summary>行動できるか。</summary>
            public bool IsAlive => Present && Hp > 0;
        }

        private sealed class Enemy
        {
            public int Kind;
            public int Hp;
            public int MaxHp;

            /// <summary>単体攻撃に使う攻撃力（人数で割り増してある）。</summary>
            public int Attack;

            /// <summary>
            /// 全体攻撃に使う攻撃力。
            /// ⚠️ <see cref="Attack"/> と分けてあるのは意図的である。理由は
            ///    <see cref="GalaxyPioneerContent.GetEnemySweepAttack"/> の注意書きを読むこと。
            /// </summary>
            public int SweepAttack;

            /// <summary>このターンに行うこと。ターンの頭で決めて隊員に見せる。</summary>
            public PioneerEnemyIntent Intent;

            /// <summary>周期の位置（ぬしなど、決まった順番で動く敵が使う）。</summary>
            public int IntentStep;

            /// <summary>
            /// 予告に添える数値。いまは自壊までの残りターンだけが使う。
            /// ⚠️ 配信すること（<see cref="GalaxyPioneerState.EnemyIntentValues"/>）。
            ///    残りターンが見えないと、倒し切るか耐えるかを選べない。
            /// </summary>
            public int IntentValue;

            public bool IsAlive => Hp > 0;
        }

        private readonly List<Member> m_Members = new();
        private readonly List<Enemy> m_Enemies = new();
        private readonly List<PioneerLogEntry> m_Log = new();

        /// <summary>全体攻撃の巻き添えで倒れた敵を、殴り終えてからまとめて数えるための控え。</summary>
        private readonly List<Enemy> m_DownedBuffer = new();

        private System.Random m_Rng = new System.Random();

        /// <summary>この区画で誰か倒れたか。誰も倒れずに抜けると加点する。</summary>
        private bool m_AnyDownThisFloor;

        /// <summary>いまの区画に入ってからの経過ターン。長居の判定に使う。</summary>
        private int m_FloorTurn;

        /// <summary>悪化が始まったことを 1 度だけ知らせるための控え。</summary>
        private bool m_EnrageAnnounced;

        // ---- 傾向適応（2026-09-03）。1 周ごとに隊の癖を読んで敵を寄せる ----

        /// <summary>外殻硬化の段数。攻撃寄りの隊に対して敵の HP が上がる。走行ごとに 0 から。</summary>
        public int AdaptHardening { get; private set; }

        /// <summary>毒性強化の段数。粘り寄りの隊に対して敵の攻撃力が上がる。走行ごとに 0 から。</summary>
        public int AdaptToxicity { get; private set; }

        /// <summary>
        /// いまの周で隊が攻撃寄りの行動をした重み
        /// （コマンド 1 回 = 1、札 1 枚 = <see cref="GalaxyPioneerContent.ADAPT_PICK_WEIGHT"/>）。
        /// </summary>
        private int m_LoopOffenseWeight;

        /// <summary>いまの周で隊が粘り寄りの行動をした重み。</summary>
        private int m_LoopSustainWeight;

        /// <summary>
        /// いまの悪化段数。0 なら通常。
        /// ⚠️ 区画番号を渡すこと。悪化が始まるまでの猶予は周回が進むほど短くなる。
        /// </summary>
        public int EnrageLevel => GalaxyPioneerContent.GetEnrageLevel(m_FloorTurn, Floor);

        public PioneerPhase Phase { get; private set; } = PioneerPhase.Recruiting;

        /// <summary>
        /// 走行中（戦闘か、強化選び・進退の決断の最中）か。
        /// ⚠️ 「戦闘中か」で書き分けないこと。決断中も強化選び中も走行の一部で、
        ///    離脱の扱いも待ちの数え方も戦闘中と同じでなければならない。
        /// </summary>
        private bool IsRunning
            => Phase == PioneerPhase.Battle
            || Phase == PioneerPhase.Deciding
            || Phase == PioneerPhase.Upgrading;

        /// <summary>いま挑んでいる区画（1 始まり）。募集中は 0。</summary>
        public int Floor { get; private set; }

        public int Turn { get; private set; }

        public int Score { get; private set; }

        /// <summary>記録を持ち帰って終わったか。結果画面の出し分けに使う。</summary>
        public bool Cleared { get; private set; }

        /// <summary>
        /// いま「持ち帰る」を選んだときに確定する点。<see cref="PioneerPhase.Deciding"/>
        /// 以外では 0 を返す。
        /// </summary>
        /// <remarks>
        /// ⚠️ <see cref="FinishBattle"/> の持ち帰り側と<b>同じ式・同じ丸め</b>で出すこと。
        ///    画面はこの値を「いま持ち帰ると N 点」と断言して出すので、ずれた瞬間に
        ///    画面が嘘をつく。飽和も同じ <see cref="GalaxyPioneerContent.ClampScore"/> を通す。
        /// </remarks>
        public int ReturnScore
            => Phase == PioneerPhase.Deciding
                ? GalaxyPioneerContent.ClampScore(
                    (long)Score + GalaxyPioneerContent.RETURN_BONUS + CalculateHpBonus())
                : 0;

        /// <summary>まだ席に居る隊員の数。0 になったらセッションを畳んでよい。</summary>
        public int PresentMemberCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < m_Members.Count; i++)
                {
                    if (m_Members[i].Present) count++;
                }
                return count;
            }
        }

        /// <summary>その人がこの隊に居るか。</summary>
        public bool HasMember(ulong steamId) => FindMember(steamId) != null;

        /// <summary>
        /// その人がまだ今ターンのコマンドを選んでいないか。
        /// ⚠️ 進退の決断（<see cref="PioneerPhase.Deciding"/>）も強化選び
        ///    （<see cref="PioneerPhase.Upgrading"/>）も待ちに含めること。含めないと、
        ///    待っているあいだ「誰を待っているのか」が画面から消える。
        /// ⚠️ 提示できる強化が無い隊員は待ちに数えないこと
        ///    （<see cref="IsEveryoneReady"/> と同じ扱いにする）。数えると、その人が
        ///    永久に「未選択」のまま画面に残る。
        /// </summary>
        public bool IsWaitingCommandFrom(ulong steamId)
        {
            if (!IsRunning) return false;

            Member member = FindMember(steamId);
            if (member == null || !member.IsAlive) return false;
            if (Phase == PioneerPhase.Upgrading && member.OfferCount <= 0) return false;

            return member.Command == PioneerCommand.None;
        }

        // ------------------------------------------------------------------
        // 参加・離脱
        // ------------------------------------------------------------------

        /// <summary>
        /// 隊に加わる。募集中で、まだ席が空いていて、二重参加でないときだけ通る。
        /// </summary>
        public bool TryJoin(ulong steamId, string name)
        {
            if (Phase != PioneerPhase.Recruiting) return false;
            if (HasMember(steamId)) return false;
            if (PresentMemberCount >= GalaxyPioneerContent.MAX_MEMBERS) return false;

            // 抜けた席が残っていれば再利用する（募集中は並びを気にしなくてよい）
            Member reusable = null;
            for (int i = 0; i < m_Members.Count; i++)
            {
                if (!m_Members[i].Present) { reusable = m_Members[i]; break; }
            }

            Member member = reusable ?? new Member();
            member.SteamId = steamId;
            member.Present = true;
            member.Name = SanitizeName(name);
            ResetMemberForNewRun(member);

            if (reusable == null) m_Members.Add(member);

            AddLog(PioneerLogCode.Joined, m_Members.IndexOf(member), -1, -1, 0);
            return true;
        }

        /// <summary>
        /// 隊から抜ける。戦闘中は席を残したまま抜けた印だけを付ける
        /// （ログの隊員番号を壊さないため）。
        /// </summary>
        public void Leave(ulong steamId)
        {
            Member member = FindMember(steamId);
            if (member == null) return;

            int index = m_Members.IndexOf(member);

            // ⚠️ 抜けた時点の最大 HP をここで控えること。スコアの分母に残すのに使う。
            //    控えるのは走行中（戦闘・強化選び・決断）の離脱だけでよい。募集中・結果画面で
            //    抜けた枠は TryStart / ResetToRecruiting が畳むので、スコアに関わらない。
            // ⚠️ 決断中・強化選び中を外さないこと（<see cref="IsRunning"/> が両方を含む）。
            //    外すと、区画を抜けた直後に離脱した席だけ分母から消え、残った側の
            //    残り HP の割合が上がる（＝抜けるのが得になる）。
            if (IsRunning) member.DepartedMaxHp = member.MaxHp;

            // ⚠️ SteamID も 0 に戻すこと。残したままだと、抜けた席が
            //    FindMember に引っかかって「席にいないのに行動できる」状態になる。
            member.SteamId = 0;
            member.Present = false;
            member.Hp = 0;
            member.Command = PioneerCommand.None;
            member.CommandTarget = -1;
            member.Guarding = false;
            member.WeakenTurns = 0;

            AddLog(PioneerLogCode.Left, index, -1, -1, 0);

            if (!IsRunning) return;

            // 全員居なくなったら走行は終わり。放っておくと「誰も行動しないまま
            // 敵の攻撃だけを待ち続ける」セッションが残る。
            // ⚠️ 決断中に全員抜けた場合も失敗として畳むこと。持ち帰りの意思表示が
            //    無いまま席を立ったので、成功にすると「抜ければ確実に持ち帰れる」になる。
            if (!HasAnyAliveMember())
            {
                FinishBattle(returned: false);
                return;
            }

            // 抜けた人の分の「待ち」が消えたので、揃っていれば解決する
            if (IsEveryoneReady()) ResolveReadyMembers();
        }

        // ------------------------------------------------------------------
        // 開始・進行
        // ------------------------------------------------------------------

        /// <summary>戦闘を始める。募集中で、隊員が 1 人以上いるときだけ通る。</summary>
        public bool TryStart(int seed)
        {
            if (Phase != PioneerPhase.Recruiting) return false;
            if (PresentMemberCount <= 0) return false;

            m_Rng = new System.Random(seed);

            // 抜けたままの席は、戦闘に入る前にここで畳む（並びを固定するのは開始以降）
            m_Members.RemoveAll(m => !m.Present);
            for (int i = 0; i < m_Members.Count; i++) ResetMemberForNewRun(m_Members[i]);

            Phase = PioneerPhase.Battle;
            Floor = 0;
            Turn = 0;
            Score = 0;
            Cleared = false;
            m_Log.Clear();
            ResetAdaptation();

            EnterFloor(1);
            return true;
        }

        /// <summary>
        /// コマンドを受け付ける。全員分そろったらそのターンを解決する。
        /// 戻り値は「そのコマンドを<b>受理したか</b>」であり、ターンが解決したかではない。
        ///
        /// ⚠️ ここでターンの解決有無を返してはいけない。呼び出し側がそれを配信の可否に
        ///    使うため、最後の 1 人が選ぶまで「その人が選び終えた」が誰の画面にも出ず、
        ///    協力プレイで相手の入力状況が見えないまま固まって見える。
        ///    受理そのものを返し、選んだ時点の状態も必ず配らせること。
        /// </summary>
        /// <param name="target">
        /// 対象の番号。<see cref="GalaxyPioneerContent.GetTargetKind"/> が
        /// <see cref="PioneerTargetKind.None"/> を返すコマンドでは無視される。
        /// </param>
        public bool SubmitCommand(ulong steamId, PioneerCommand command, int target)
        {
            if (command == PioneerCommand.None) return false;
            if (!Enum.IsDefined(typeof(PioneerCommand), command)) return false;

            // ⚠️ 段階とコマンドの種類を必ず突き合わせること。片方しか見ないと、
            //    戦闘中に「持ち帰る」を出して区画を飛ばせるし、決断中に「こうげき」を
            //    出して敵の居ない盤面を殴らせることになる。
            bool isDecision = IsDecisionCommand(command);
            bool isUpgrade = command == PioneerCommand.Upgrade;

            if (isDecision)
            {
                if (Phase != PioneerPhase.Deciding) return false;
            }
            else if (isUpgrade)
            {
                if (Phase != PioneerPhase.Upgrading) return false;
            }
            else if (Phase != PioneerPhase.Battle)
            {
                return false;
            }

            Member member = FindMember(steamId);
            if (member == null || !member.IsAlive) return false;

            // ⚠️ 選び直しは受け付けない。受け付けると、他の人が待っているあいだに
            //    何度でも上書きでき、配信のたびに「選び終えた」印が付いたり消えたりする。
            if (member.Command != PioneerCommand.None) return false;

            // ⚠️ 対象と資源の妥当性はここで全部見る。解決時まで持ち越すと、
            //    「押せたのに何も起きない」コマンドが生まれる。
            if (isDecision) target = -1;
            else if (isUpgrade)
            {
                // ⚠️ 提示した枠の中からしか取らせないこと。ここを緩めると、画面を通さずに
                //    Command を投げるだけで、提示されていない強化を好きなだけ選べる。
                if (target < 0 || target >= member.OfferCount) return false;

                int upgrade = member.Offers[target];
                if (!GalaxyPioneerContent.IsValidUpgrade(upgrade)) return false;

                ApplyUpgrade(member, m_Members.IndexOf(member), (PioneerUpgrade)upgrade);
            }
            else if (!ValidateCommand(member, command, ref target)) return false;

            // 受理したものだけを傾向として数える（弾いたものまで数えると傾向を偽装できる）
            CountCommandTendency(command);

            member.Command = command;
            member.CommandTarget = target;

            // ⚠️ 「持ち帰る」は<b>その場で成立させること</b>。1 人でも選べば隊全体が持ち帰る
            //    決まりなので、他の人の返事を待つ理由がそもそも無い。
            //    待たせると、受理済みの「持ち帰る」を抱えたまま送信者が離脱したときに
            //    その意思が黙って消える（Leave が Command を None に戻し、
            //    ResolveDecision は席に居る人しか見ないため）。押した本人が
            //    そのまま端末を離れるのは自然な流れなので、確実に踏む。
            if (command == PioneerCommand.Retreat)
            {
                ResolveDecision();
                return true;
            }

            if (IsEveryoneReady()) ResolveReadyMembers();

            return true;
        }

        /// <summary>進退の決断を表すコマンドか。</summary>
        private static bool IsDecisionCommand(PioneerCommand command)
            => command == PioneerCommand.Retreat || command == PioneerCommand.Advance;

        /// <summary>
        /// 全員がそろったときの解決。いまの段階で行き先を振り分ける。
        /// ⚠️ 呼び出し側で段階を見て分岐しないこと。<see cref="Leave"/> と
        ///    <see cref="SubmitCommand"/> の 2 か所から呼ばれるので、片方だけ直すと
        ///    「1 人抜けて全員そろった決断」がターン解決に流れる。
        /// </summary>
        private void ResolveReadyMembers()
        {
            if (Phase == PioneerPhase.Upgrading) EnterDeciding();
            else if (Phase == PioneerPhase.Deciding) ResolveDecision();
            else ResolveTurn();
        }

        /// <summary>
        /// 進退の決断をまとめる。
        ///
        /// ⚠️ 1 人でも「持ち帰る」を選んだら隊全体が持ち帰る（2026-09-01 のユーザー判断）。
        ///    多数決にしないのは、誰か 1 人が危ないと思った時点で止められるようにするため。
        ///    逆にすると、深く潜りたい 1 人に全員が付き合わされて全滅する事故が起きる。
        /// </summary>
        private void ResolveDecision()
        {
            bool retreat = false;

            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                if (!member.IsAlive) continue;
                if (member.Command == PioneerCommand.Retreat) { retreat = true; break; }
            }

            for (int i = 0; i < m_Members.Count; i++)
            {
                m_Members[i].Command = PioneerCommand.None;
                m_Members[i].CommandTarget = -1;
            }

            if (retreat)
            {
                FinishBattle(returned: true);
                return;
            }

            // ⚠️ 段階を戻してから区画へ入ること。EnterFloor は段階を触らない
            //    （TryStart から呼ばれるときは既に戦闘中になっている）。
            Phase = PioneerPhase.Battle;
            EnterFloor(Floor + 1);
        }

        /// <summary>
        /// そのコマンドを本当に出せるか。出せるなら <paramref name="target"/> を正規化する。
        /// </summary>
        private bool ValidateCommand(Member member, PioneerCommand command, ref int target)
        {
            switch (GalaxyPioneerContent.GetTargetKind(command))
            {
                case PioneerTargetKind.Enemy:
                    if (target < 0 || target >= m_Enemies.Count) return false;
                    if (!m_Enemies[target].IsAlive) return false;
                    break;

                case PioneerTargetKind.Member:
                    if (target < 0 || target >= m_Members.Count) return false;
                    if (!m_Members[target].Present) return false;

                    // 倒れている相手を起こすにはエネルギーが要る
                    if (m_Members[target].Hp <= 0
                        && member.Energy < GalaxyPioneerContent.REVIVE_ENERGY_COST)
                    {
                        return false;
                    }
                    break;

                default:
                    target = -1;
                    break;
            }

            // 全体攻撃はエネルギーが足りているときだけ選べる
            if (command == PioneerCommand.Skill
                && member.Energy < GalaxyPioneerContent.SKILL_ENERGY_COST)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// 結果画面から募集中へ戻す。隊員はそのまま残る。<b>戻したか</b>を返す。
        ///
        /// ⚠️ 戻り値を捨てないこと。結果画面以外で押されたときに「受理した」と扱うと、
        ///    何も変わっていない盤面を全員へ配ることになり、1 人の連打で全員分の
        ///    フル配信を起こせてしまう。
        /// </summary>
        public bool ResetToRecruiting()
        {
            if (Phase != PioneerPhase.Result) return false;

            Phase = PioneerPhase.Recruiting;
            Floor = 0;
            Turn = 0;
            Score = 0;
            Cleared = false;
            m_FloorTurn = 0;
            m_EnrageAnnounced = false;
            m_Enemies.Clear();
            m_Log.Clear();
            ResetAdaptation();

            // 抜けたままの席をここで畳む
            m_Members.RemoveAll(m => !m.Present);
            for (int i = 0; i < m_Members.Count; i++) ResetMemberForNewRun(m_Members[i]);
            return true;
        }

        private static void ResetMemberForNewRun(Member member)
        {
            member.Level = 1;

            // ⚠️ 強化を消してから HP を入れること。最大 HP は強化を見て決まるので、
            //    先に HP を入れると前の走行の最大 HP で始まる。
            // ⚠️ セーブには何も残らない（強化を持っているのはこの盤面だけ）。ここで
            //    消し損ねることが「前の走行の強化を引き継いで始まる」唯一の経路である。
            System.Array.Clear(member.Upgrades, 0, member.Upgrades.Length);
            ClearOffers(member);

            member.Hp = member.MaxHp;
            member.Energy = GalaxyPioneerContent.ENERGY_START;
            member.Command = PioneerCommand.None;
            member.CommandTarget = -1;
            member.Guarding = false;
            member.WeakenTurns = 0;

            // ⚠️ 前の戦いで抜けたときの控えも消すこと。残すと、席を再利用した別人の
            //    スコアに前の人の分母が混ざる。
            member.DepartedMaxHp = 0;
        }

        // ------------------------------------------------------------------
        // 強化（区画クリアごとに 1 つ選ぶ）
        // ------------------------------------------------------------------

        /// <summary>提示の抽選に使う控え。使い回して毎回の確保を避ける。</summary>
        private readonly List<int> m_OfferPool = new();

        private static void ClearOffers(Member member)
        {
            for (int i = 0; i < member.Offers.Length; i++) member.Offers[i] = -1;
            member.OfferCount = 0;
        }

        /// <summary>
        /// 強化を選ぶ段階へ入る。
        ///
        /// ⚠️ 提示できる強化が誰にも無いときは、この段階を<b>飛ばして</b>決断へ進むこと。
        ///    飛ばさないと、押せるものが 1 つも無い画面で全員が固まる。
        ///    数値系 6 種が上限なしになった（2026-09-03）ので、生きている隊員には必ず
        ///    3 つ提示でき、いまはここへ来ない。それでも外さないこと——上限を戻したときに
        ///    真っ先に踏む穴で、<see cref="GalaxyPioneerContent.GetUpgradeMaxStacks"/> だけ
        ///    直して済ませられるのはこの分岐が残っているからである。
        /// </summary>
        private void EnterUpgrading()
        {
            bool anyOffer = false;

            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                ClearOffers(member);

                if (!member.IsAlive) continue;

                BuildOffersFor(member);
                if (member.OfferCount > 0) anyOffer = true;
            }

            if (!anyOffer)
            {
                EnterDeciding();
                return;
            }

            Phase = PioneerPhase.Upgrading;
        }

        /// <summary>
        /// その隊員へ提示する強化を抽選する。
        ///
        /// ⚠️ 上限に達した種別を外すこと。外さないと「取っても何も起きない」札が
        ///    提示に混ざり、選択そのものが薄まる。
        /// ⚠️ 提示のあいだで重複させないこと。同じ札が 2 枠を占めると、実質 2 択になる。
        /// ⚠️ 抽選は <see cref="m_Rng"/> でだけ引くこと。<see cref="UnityEngine.Random"/> を
        ///    混ぜると、同じ種から始めた走行が再現しなくなり、テストがたまに落ちる。
        /// </summary>
        private void BuildOffersFor(Member member)
        {
            m_OfferPool.Clear();

            for (int kind = 0; kind < GalaxyPioneerContent.UPGRADE_KIND_COUNT; kind++)
            {
                int max = GalaxyPioneerContent.GetUpgradeMaxStacks((PioneerUpgrade)kind);
                if (member.Upgrades[kind] < max) m_OfferPool.Add(kind);
            }

            int count = Mathf.Min(GalaxyPioneerContent.UPGRADE_CHOICE_COUNT, m_OfferPool.Count);

            for (int slot = 0; slot < count; slot++)
            {
                int pick = m_Rng.Next(slot, m_OfferPool.Count);

                // 選んだものを先頭側へ寄せて、残りから次を引く（部分シャッフル）
                (m_OfferPool[slot], m_OfferPool[pick]) = (m_OfferPool[pick], m_OfferPool[slot]);
                member.Offers[slot] = m_OfferPool[slot];
            }

            member.OfferCount = count;
        }

        /// <summary>
        /// 強化を 1 段積む。
        ///
        /// ⚠️ 最大 HP を上げたときは、増えたぶんをその場の HP にも足すこと。足さないと
        ///    「最大 HP を上げたのに割合が下がる」ことになり、持ち帰りの HP 加点
        ///    （<see cref="CalculateHpBonus"/>）でも損をする。上限で頭打ちにもしないこと
        ///    ——増分はまだ埋まっていない枠なので、必ず入る。
        /// ⚠️ 上限を越えて積まないこと。提示の側で外してあるが、両方で見ておく
        ///    （提示は画面の都合、上限は遊びの都合で、別々の理由で変わりうる）。
        /// </summary>
        private void ApplyUpgrade(Member member, int memberIndex, PioneerUpgrade upgrade)
        {
            int kind = (int)upgrade;
            if (!GalaxyPioneerContent.IsValidUpgrade(kind)) return;
            if (member.Upgrades[kind] >= GalaxyPioneerContent.GetUpgradeMaxStacks(upgrade)) return;

            int beforeMaxHp = member.MaxHp;

            member.Upgrades[kind]++;

            // 札の選び方も傾向に数える（コマンドより重い。理由は ADAPT_PICK_WEIGHT の注記）
            if (GalaxyPioneerContent.IsOffensiveUpgrade(upgrade))
                m_LoopOffenseWeight += GalaxyPioneerContent.ADAPT_PICK_WEIGHT;
            else if (GalaxyPioneerContent.IsSustainUpgrade(upgrade))
                m_LoopSustainWeight += GalaxyPioneerContent.ADAPT_PICK_WEIGHT;

            if (upgrade == PioneerUpgrade.MaxHp)
            {
                member.Hp = Mathf.Min(member.MaxHp, member.Hp + (member.MaxHp - beforeMaxHp));
            }

            // ⚠️ エネルギーの上限を上げても、その場では満たさないこと。満たすと
            //    「上限+2」が「いますぐ全体攻撃 1 回ぶん」に化けて、他の札と釣り合わない。

            AddLog(PioneerLogCode.UpgradeGained, memberIndex, -1, -1, kind);
        }

        // ------------------------------------------------------------------
        // 敵の意図（ターンの頭で決めて見せる）
        // ------------------------------------------------------------------

        /// <summary>
        /// 生きている敵の次の行動を決める。
        ///
        /// ⚠️ 溜め（<see cref="PioneerEnemyIntent.Charge"/>）の次は<b>必ず</b>強打にすること。
        ///    ここを種別ごとの都合で崩すと、見せた予告が嘘になり、しゃへいを選ぶ意味が消える。
        /// </summary>
        private void DecideIntents()
        {
            for (int i = 0; i < m_Enemies.Count; i++)
            {
                Enemy enemy = m_Enemies[i];
                if (!enemy.IsAlive) { enemy.Intent = PioneerEnemyIntent.None; continue; }

                // 溜めたら必ず撃つ。周期は進めない（強打のあとに周期の続きへ戻る）
                if (enemy.Intent == PioneerEnemyIntent.Charge)
                {
                    enemy.Intent = PioneerEnemyIntent.Heavy;
                    continue;
                }

                // 自壊種の秒読み。
                // ⚠️ 秒読みは他の周期と混ぜないこと。混ぜると「あと 1」を見せてから
                //    別の行動に変わる余地ができ、予告が嘘になる。
                if (enemy.Kind == GalaxyPioneerContent.KIND_BURSTER)
                {
                    enemy.IntentValue = Mathf.Max(0, enemy.IntentValue - 1);
                    enemy.Intent = enemy.IntentValue <= 0
                        ? PioneerEnemyIntent.Burst
                        : PioneerEnemyIntent.Countdown;
                    continue;
                }

                enemy.Intent = DecideIntentFor(enemy);
                enemy.IntentStep++;
            }
        }

        private PioneerEnemyIntent DecideIntentFor(Enemy enemy)
        {
            switch (enemy.Kind)
            {
                // 岩塊：溜めて強打。硬いので、殴り切るか耐えるかの二択になる
                case 0:
                    return PioneerEnemyIntent.Charge;

                // 砂嵐：毎ターン全体攻撃。長引くほど効くので先に消したい
                case 1:
                    return PioneerEnemyIntent.Sweep;

                // 苔獣：傷ついた仲間がいれば癒す。残すと他の敵が落ちない
                case 2:
                    return HasWoundedOtherEnemy(enemy)
                        ? PioneerEnemyIntent.Mend
                        : PioneerEnemyIntent.Strike;

                // 発光菌：まだ弱っていない隊員を狙って弱体化させる
                case 3:
                    return HasWeakenableMember()
                        ? PioneerEnemyIntent.Weaken
                        : PioneerEnemyIntent.Strike;

                // ぬし：決まった周期。半分削ると全体攻撃を混ぜてくる
                case GalaxyPioneerContent.BOSS_KIND:
                {
                    bool secondPhase = enemy.Hp * 2 <= enemy.MaxHp;
                    int step = ((enemy.IntentStep % 3) + 3) % 3;

                    if (step == 2) return PioneerEnemyIntent.Charge;
                    if (step == 0 && secondPhase) return PioneerEnemyIntent.Sweep;
                    return PioneerEnemyIntent.Strike;
                }

                // 衛士：周期の最後だけ殴りに来る。そこが後ろへ手を伸ばす窓になる
                case GalaxyPioneerContent.KIND_GUARDIAN:
                {
                    int cycle = GalaxyPioneerContent.GUARDIAN_COVER_CYCLE;
                    int step = ((enemy.IntentStep % cycle) + cycle) % cycle;
                    return step == cycle - 1 ? PioneerEnemyIntent.Strike : PioneerEnemyIntent.Cover;
                }

                // 反射殻：跳ね返す turn と殴る turn を交互に。殴ってよい turn を選ばせる
                case GalaxyPioneerContent.KIND_REFLECTOR:
                {
                    int cycle = GalaxyPioneerContent.REFLECTOR_CYCLE;
                    int step = ((enemy.IntentStep % cycle) + cycle) % cycle;
                    return step == cycle - 1 ? PioneerEnemyIntent.Strike : PioneerEnemyIntent.Reflect;
                }

                // 吸奪体：奪える相手が居るときだけ奪う。居なければ殴る
                case GalaxyPioneerContent.KIND_DRAINER:
                    return HasDrainableMember()
                        ? PioneerEnemyIntent.Drain
                        : PioneerEnemyIntent.Strike;

                default:
                    return PioneerEnemyIntent.Strike;
            }
        }

        private bool HasWoundedOtherEnemy(Enemy self)
        {
            for (int i = 0; i < m_Enemies.Count; i++)
            {
                Enemy other = m_Enemies[i];
                if (other == self || !other.IsAlive) continue;
                if (other.Hp < other.MaxHp) return true;
            }
            return false;
        }

        /// <summary>
        /// 弱体を掛けられる隊員が居るか。
        /// ⚠️ 弱体を受けない強化を持つ隊員を外すこと。外さないと、全員が無効化しているのに
        ///    発光菌が「よわらせる」を予告し、必ず空振りする（予告が意味を持たなくなる）。
        ///    <see cref="WeakenOneMember"/> と同じ条件にしておくこと。
        /// </summary>
        private bool HasWeakenableMember()
        {
            for (int i = 0; i < m_Members.Count; i++)
            {
                if (IsWeakenable(m_Members[i])) return true;
            }
            return false;
        }

        private static bool IsWeakenable(Member member)
            => member.IsAlive
            && member.WeakenTurns <= 0
            && !member.Has(PioneerUpgrade.WardWeaken);

        private bool HasDrainableMember()
        {
            for (int i = 0; i < m_Members.Count; i++)
            {
                if (m_Members[i].IsAlive && m_Members[i].Energy > 0) return true;
            }
            return false;
        }

        /// <summary>
        /// いま単体攻撃を肩代わりしている敵。居なければ null。
        ///
        /// ⚠️ 「かばう」を予告している turn だけ効かせること。生きているあいだ常に
        ///    肩代わりさせると、衛士を倒すまで後ろの敵に一切手が届かず、
        ///    狙う順の判断が「衛士から」の一択に潰れる。
        /// ⚠️ 全体攻撃（<see cref="ResolveSkill"/>）では肩代わりさせないこと。
        ///    全体攻撃は全員に当てるものなので、肩代わりの余地がそもそも無い。
        ///    ここが衛士に対する答えの 1 つになっている。
        /// </summary>
        private Enemy FindCoveringEnemy()
        {
            for (int i = 0; i < m_Enemies.Count; i++)
            {
                Enemy enemy = m_Enemies[i];
                if (enemy.IsAlive && enemy.Intent == PioneerEnemyIntent.Cover) return enemy;
            }
            return null;
        }

        // ------------------------------------------------------------------
        // ターンの解決
        // ------------------------------------------------------------------

        private void ResolveTurn()
        {
            Turn++;
            m_FloorTurn++;

            // ⚠️ 悪化は「始まったこと」を必ず知らせること。黙って痛くなると、
            //    こちらの下手さと区別が付かない。
            if (!m_EnrageAnnounced && EnrageLevel > 0)
            {
                m_EnrageAnnounced = true;
                AddLog(PioneerLogCode.EnrageBegan, -1, -1, -1, 0);
            }

            ResolveMemberActions();

            // 隊員の行動で敵が全滅したら、そのまま次の区画へ
            if (!HasAnyAliveEnemy())
            {
                ClearFloor();
                return;
            }

            ResolveEnemyActions();
            EndOfTurn();

            if (!HasAnyAliveMember())
            {
                FinishBattle(returned: false);
                return;
            }

            // ⚠️ 敵の手番でも敵が全滅しうる。自壊種は自分から消えるので、ここを見ないと
            //    最後の 1 体が自壊した区画だけ、抜けるのが 1 ターン遅れる（その間、
            //    隊員は敵の居ない盤面へコマンドを出すことになる）。
            // ⚠️ 全滅の判定より<b>あと</b>に置くこと。自壊が隊を全滅させたのなら、
            //    それは失敗であって区画の突破ではない。
            if (!HasAnyAliveEnemy())
            {
                ClearFloor();
                return;
            }

            // ⚠️ 打ち切りが無いと、双方が毎ターン回復し合って決着しない戦闘が普通に起きる
            //    （回復役と補給が噛み合った場合）。悪化だけでは押し切れない組み合わせも
            //    ありうるので、最後は必ず止める。
            if (m_FloorTurn >= GalaxyPioneerContent.GetFloorTurnHardLimit(Floor))
            {
                AddLog(PioneerLogCode.FloorTimeout, -1, -1, -1, Floor);
                for (int i = 0; i < m_Members.Count; i++) m_Members[i].Hp = 0;
                FinishBattle(returned: false);
                return;
            }

            DecideIntents();
        }

        private void ResolveMemberActions()
        {
            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                if (!member.IsAlive) continue;

                // ⚠️ 敵が全滅したからといって、ここで return してはいけない。
                //    それをやると、まだ行動していない後ろの隊員の手番が丸ごと消える
                //    （しゃへいのエネルギー、補給、立て直しが理由なく無かったことになる）。
                //    殴る先が無いコマンドだけを飛ばし、自分に効くコマンドは通すこと。
                bool enemiesRemain = HasAnyAliveEnemy();

                switch (member.Command)
                {
                    case PioneerCommand.Skill:
                        if (!enemiesRemain) continue;
                        ResolveSkill(member, i);
                        break;

                    case PioneerCommand.Guard:
                        member.Guarding = true;
                        member.Energy = Mathf.Min(
                            member.EnergyMax,
                            member.Energy
                                + GalaxyPioneerContent.GetUpgradedGuardEnergyGain(
                                    member.StackOf(PioneerUpgrade.GuardEnergy)));
                        AddLog(PioneerLogCode.MemberGuard, i, -1, -1, 0);
                        break;

                    case PioneerCommand.Rest:
                        ResolveRest(member, i);
                        break;

                    // ⚠️ 未選択で来ることはない（全員そろってから解決する）が、
                    //    来たときに素通りさせるとその隊員の手番だけ静かに消える。
                    //    通常攻撃に倒しておく。
                    default:
                        if (!enemiesRemain) continue;
                        ResolveAttack(member, i);
                        break;
                }
            }
        }

        private void ResolveAttack(Member member, int memberIndex)
        {
            Enemy target = ResolveEnemyTarget(member.CommandTarget);
            if (target == null) return;

            // 庇っている敵が居れば、そちらが受ける。
            // ⚠️ 振り替えたことをログに出すこと。黙って別の敵に入ると、狙った相手の
            //    HP が減らない理由が画面から読めない。
            Enemy cover = FindCoveringEnemy();
            if (cover != null && cover != target)
            {
                AddLog(PioneerLogCode.EnemyCovered, -1, -1, cover.Kind, 0);
                target = cover;
            }

            int damage = member.Attack + RollAttackVariance(member);
            target.Hp = Mathf.Max(0, target.Hp - damage);
            AddLog(PioneerLogCode.MemberAttack, memberIndex, -1, target.Kind, damage);

            // ⚠️ 吸収は<b>単体攻撃だけ</b>に効かせること。全体攻撃にも乗せると、敵 3 体を
            //    まとめて殴るたびに 3 倍の量を吸うことになり、ターンを 1 つも使わずに
            //    回復し続けられる。区画に居座れる時間で難度を作っている以上、
            //    「ターンを食わない回復」は青天井にしてはいけない。
            //    （全体攻撃を例外にするのは、かばう・はねかえすと同じ扱いである。）
            HealFromLifeSteal(member, memberIndex, damage);

            // ⚠️ 反射は<b>ダメージを入れたあと</b>に処理すること。先に返すと、
            //    こちらが倒れた場合に相手へダメージが入らず、
            //    「倒れながら道連れにする」が成立しなくなる。
            // ⚠️ 予告している turn だけ返すこと（Intent を見る）。常時にすると
            //    「殴ってはいけない相手」ではなく「殴れない相手」になる。
            if (target.Intent == PioneerEnemyIntent.Reflect)
            {
                int reflected = Mathf.Max(
                    1, Mathf.RoundToInt(damage * GalaxyPioneerContent.REFLECT_RATIO));

                ApplyDamageToMember(
                    member, memberIndex, reflected, target.Kind, PioneerLogCode.EnemyReflect);
            }

            if (!target.IsAlive) OnEnemyDown(target);
        }

        /// <summary>
        /// 攻撃の振れ幅を振る。
        /// ⚠️ 「振れ幅なし」の強化は<b>最大値で固定</b>である。平均が上がるだけでなく、
        ///    倒し切れるかどうかの計算が立つようになるのがこの札の値打ちなので、
        ///    期待値だけ合わせて振り続ける実装にしないこと。
        /// </summary>
        private int RollAttackVariance(Member member)
        {
            if (member.Has(PioneerUpgrade.SteadyAim)) return GalaxyPioneerContent.MEMBER_ATTACK_VARIANCE;

            return m_Rng.Next(0, GalaxyPioneerContent.MEMBER_ATTACK_VARIANCE + 1);
        }

        /// <summary>
        /// 与えた damage の一部を自分の HP へ戻す。
        /// ⚠️ 倒れている隊員を回復させないこと。跳ね返しで倒れた直後にここへ来る経路があり、
        ///    素通しにすると<b>自力で立ち上がる</b>ことになる（立て直しはエネルギーを
        ///    払って行うものなので、その決まりが崩れる）。
        /// </summary>
        private void HealFromLifeSteal(Member member, int memberIndex, int damage)
        {
            if (!member.IsAlive) return;

            int stacks = member.StackOf(PioneerUpgrade.LifeSteal);
            if (stacks <= 0) return;

            int heal = Mathf.RoundToInt(damage * GalaxyPioneerContent.GetUpgradedLifeStealRatio(stacks));
            if (heal <= 0) return;

            int before = member.Hp;
            member.Hp = Mathf.Min(member.MaxHp, member.Hp + heal);

            if (member.Hp > before)
                AddLog(PioneerLogCode.MemberLifeSteal, memberIndex, -1, -1, member.Hp - before);
        }

        /// <summary>
        /// 狙う敵を決める。
        /// ⚠️ 選んだ相手が先に倒れていたら、生きている先頭へ振り替えること。
        ///    協力プレイでは自分より前の隊員が同じ敵を倒しうるので、
        ///    そのまま空振りさせると「誰かと同じ相手を狙うと手番が消える」ゲームになる。
        /// </summary>
        private Enemy ResolveEnemyTarget(int index)
        {
            if (index >= 0 && index < m_Enemies.Count && m_Enemies[index].IsAlive)
                return m_Enemies[index];

            return FindFirstAliveEnemy();
        }

        private void ResolveSkill(Member member, int memberIndex)
        {
            if (member.Energy < GalaxyPioneerContent.SKILL_ENERGY_COST)
            {
                // 受付時に弾いているので通らないはずの経路。通ったときに手番を消さない
                AddLog(PioneerLogCode.MemberSkillFailed, memberIndex, -1, -1, 0);
                ResolveAttack(member, memberIndex);
                return;
            }

            member.Energy -= GalaxyPioneerContent.SKILL_ENERGY_COST;

            int perTarget = Mathf.Max(
                1,
                Mathf.RoundToInt(
                    member.Attack
                    * GalaxyPioneerContent.GetUpgradedSkillPowerRatio(
                        member.StackOf(PioneerUpgrade.SkillPower))));

            int total = 0;

            // ⚠️ 撃破の記録は殴り終えてから行うこと。加点とログを途中で挟むと、
            //    ログの並びが「全体攻撃の宣言より前に撃破」になって読めなくなる。
            m_DownedBuffer.Clear();

            for (int i = 0; i < m_Enemies.Count; i++)
            {
                Enemy enemy = m_Enemies[i];
                if (!enemy.IsAlive) continue;

                int damage = perTarget + RollAttackVariance(member);
                enemy.Hp = Mathf.Max(0, enemy.Hp - damage);
                total += damage;

                if (!enemy.IsAlive) m_DownedBuffer.Add(enemy);
            }

            AddLog(PioneerLogCode.MemberSkill, memberIndex, -1, -1, total);

            for (int i = 0; i < m_DownedBuffer.Count; i++) OnEnemyDown(m_DownedBuffer[i]);
            m_DownedBuffer.Clear();
        }

        private void ResolveRest(Member member, int memberIndex)
        {
            Member target = ResolveMemberTarget(member.CommandTarget, member);
            int targetIndex = m_Members.IndexOf(target);

            if (target.Hp <= 0)
            {
                // 倒れている相手を立て直す
                if (member.Energy < GalaxyPioneerContent.REVIVE_ENERGY_COST)
                {
                    // 受付時に弾いているので通らないはずの経路。手番を捨てず自分の回復に倒す
                    HealMember(member, member, memberIndex, memberIndex);
                    return;
                }

                member.Energy -= GalaxyPioneerContent.REVIVE_ENERGY_COST;

                // ⚠️ 割合は<b>施す側</b>の強化で決めること。倒れている相手の強化で決めると、
                //    誰が起こしても同じ量になり、補給を伸ばした隊員の値打ちが消える。
                int revived = Mathf.Max(
                    1,
                    Mathf.RoundToInt(
                        target.MaxHp
                        * GalaxyPioneerContent.GetUpgradedReviveHealRatio(
                            member.StackOf(PioneerUpgrade.RestHeal))));
                target.Hp = Mathf.Min(target.MaxHp, revived);

                AddLog(PioneerLogCode.MemberRevive, memberIndex, targetIndex, -1, target.Hp);
                return;
            }

            HealMember(member, target, memberIndex, targetIndex);
        }

        private void HealMember(Member actor, Member target, int actorIndex, int targetIndex)
        {
            int heal = Mathf.Max(
                1,
                Mathf.RoundToInt(
                    target.MaxHp
                    * GalaxyPioneerContent.GetUpgradedRestHealRatio(
                        actor.StackOf(PioneerUpgrade.RestHeal))));
            int before = target.Hp;

            target.Hp = Mathf.Min(target.MaxHp, target.Hp + heal);
            actor.Energy = Mathf.Min(actor.EnergyMax, actor.Energy + 1);

            AddLog(PioneerLogCode.MemberRest, actorIndex, targetIndex, -1, target.Hp - before);
        }

        /// <summary>
        /// 補給の対象を決める。
        /// ⚠️ 選んだ相手が席を離れていたら自分に倒すこと。空振りさせない。
        /// </summary>
        private Member ResolveMemberTarget(int index, Member fallback)
        {
            if (index >= 0 && index < m_Members.Count && m_Members[index].Present)
                return m_Members[index];

            return fallback;
        }

        private void ResolveEnemyActions()
        {
            for (int i = 0; i < m_Enemies.Count; i++)
            {
                Enemy enemy = m_Enemies[i];
                if (!enemy.IsAlive) continue;

                switch (enemy.Intent)
                {
                    case PioneerEnemyIntent.Charge:
                        AddLog(PioneerLogCode.EnemyCharge, -1, -1, enemy.Kind, 0);
                        break;

                    case PioneerEnemyIntent.Heavy:
                        StrikeOneMember(enemy, GalaxyPioneerContent.HEAVY_POWER_RATIO, 3,
                            PioneerLogCode.EnemyHeavy, isHeavy: true);
                        break;

                    case PioneerEnemyIntent.Sweep:
                        SweepAllMembers(enemy);
                        break;

                    // ⚠️ 予告した回復・弱体の相手が居なくなっていても、殴りに切り替えないこと。
                    //    予告を見て「このターンは殴られない」と読んで動いた側が、
                    //    自分で相手を倒したせいで殴られる、という裏切りになる。
                    //    空振りさせて、空振りしたことをログに出す。
                    case PioneerEnemyIntent.Mend:
                        if (!MendOtherEnemy(enemy))
                            AddLog(PioneerLogCode.EnemyIntentFizzled, -1, -1, enemy.Kind, 0);
                        break;

                    case PioneerEnemyIntent.Weaken:
                        if (!WeakenOneMember(enemy))
                            AddLog(PioneerLogCode.EnemyIntentFizzled, -1, -1, enemy.Kind, 0);
                        break;

                    case PioneerEnemyIntent.Drain:
                        if (!DrainOneMember(enemy))
                            AddLog(PioneerLogCode.EnemyIntentFizzled, -1, -1, enemy.Kind, 0);
                        break;

                    // ⚠️ かばう・はねかえす・秒読みは、隊員の手番のあいだに効き終わっている
                    //    （それぞれ ResolveAttack と DecideIntents が見ている）。
                    //    ここで殴りに倒さないこと。予告と違う行動になる。
                    case PioneerEnemyIntent.Cover:
                    case PioneerEnemyIntent.Reflect:
                    case PioneerEnemyIntent.Countdown:
                        break;

                    case PioneerEnemyIntent.Burst:
                        BurstSelf(enemy);
                        break;

                    default:
                        StrikeOneMember(enemy, 1f, 2, PioneerLogCode.EnemyAttack);
                        break;
                }

                if (!HasAnyAliveMember()) return;
            }
        }

        /// <summary>いまの悪化を反映した値にする。</summary>
        private int Enraged(int baseValue)
        {
            float multiplier = GalaxyPioneerContent.GetEnrageMultiplier(EnrageLevel);
            return Mathf.Max(1, Mathf.RoundToInt(baseValue * multiplier));
        }

        /// <param name="isHeavy">
        /// 溜めたあとの強打か。強打を半減する強化がこれを見る。
        /// ⚠️ ログの符号で見分けないこと。符号は表示の都合で変わりうるもので、
        ///    遊びの決まりをそこにぶら下げると、表示を直しただけで効果が消える。
        /// </param>
        private void StrikeOneMember(
            Enemy enemy, float powerRatio, int variance, PioneerLogCode code, bool isHeavy = false)
        {
            int targetIndex = PickRandomAliveMemberIndex();
            if (targetIndex < 0) return;

            Member target = m_Members[targetIndex];

            int damage = Mathf.Max(1, Mathf.RoundToInt(Enraged(enemy.Attack) * powerRatio))
                       + m_Rng.Next(0, variance + 1);

            // ⚠️ しゃへいの半減より<b>前</b>に掛けること。ApplyDamageToMember の中で
            //    しゃへいの半減が入るので、両方乗ると 1/4 になる。これは意図した重ねがけで、
            //    「予告された強打をしゃへいで受ける」がこの札の使いどころになる。
            if (isHeavy && target.Has(PioneerUpgrade.HeavyGuard))
            {
                damage = Mathf.Max(
                    1, Mathf.RoundToInt(damage * GalaxyPioneerContent.UPGRADE_HEAVY_GUARD_RATIO));
            }

            ApplyDamageToMember(target, targetIndex, damage, enemy.Kind, code);
        }

        private void SweepAllMembers(Enemy enemy)
        {
            int perMember = Mathf.Max(
                1, Mathf.RoundToInt(Enraged(enemy.SweepAttack) * GalaxyPioneerContent.SWEEP_POWER_RATIO));

            AddLog(PioneerLogCode.EnemySweep, -1, -1, enemy.Kind, perMember);

            // ⚠️ 途中で全滅しても最後まで回すこと。先頭だけ殴って抜けると、
            //    同じ全体攻撃が人によって当たったり当たらなかったりする。
            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                if (!member.IsAlive) continue;

                int damage = perMember + m_Rng.Next(0, 3);
                ApplyDamageToMember(member, i, damage, enemy.Kind, PioneerLogCode.None);
            }
        }

        private void ApplyDamageToMember(
            Member target, int targetIndex, int damage, int enemyKind, PioneerLogCode code)
        {
            if (target.Guarding) damage = Mathf.Max(1, damage / 2);

            target.Hp = Mathf.Max(0, target.Hp - damage);

            if (code != PioneerLogCode.None)
                AddLog(code, -1, targetIndex, enemyKind, damage);

            if (target.Hp <= 0)
            {
                m_AnyDownThisFloor = true;
                AddLog(PioneerLogCode.MemberDown, -1, targetIndex, -1, 0);
            }
        }

        /// <summary>傷ついた仲間を癒す。相手がいなければ false。</summary>
        private bool MendOtherEnemy(Enemy healer)
        {
            Enemy worst = null;
            int worstMissing = 0;

            for (int i = 0; i < m_Enemies.Count; i++)
            {
                Enemy other = m_Enemies[i];
                if (other == healer || !other.IsAlive) continue;

                int missing = other.MaxHp - other.Hp;
                if (missing <= 0 || missing <= worstMissing) continue;

                worst = other;
                worstMissing = missing;
            }

            if (worst == null) return false;

            int heal = Mathf.Max(
                1, Mathf.RoundToInt(worst.MaxHp * GalaxyPioneerContent.MEND_HEAL_RATIO));
            int before = worst.Hp;
            worst.Hp = Mathf.Min(worst.MaxHp, worst.Hp + heal);

            AddLog(PioneerLogCode.EnemyMend, -1, -1, worst.Kind, worst.Hp - before);
            return true;
        }

        /// <summary>
        /// 隊員 1 人のエネルギーを奪う。奪える相手がいなければ false。
        /// ⚠️ 0 の相手から奪ったことにしないこと。空振りとして扱い、
        ///    予告どおり「何も起きなかった」を見せる。
        /// </summary>
        private bool DrainOneMember(Enemy enemy)
        {
            int count = 0;
            for (int i = 0; i < m_Members.Count; i++)
            {
                if (m_Members[i].IsAlive && m_Members[i].Energy > 0) count++;
            }
            if (count <= 0) return false;

            int pick = m_Rng.Next(0, count);
            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                if (!member.IsAlive || member.Energy <= 0) continue;
                if (pick > 0) { pick--; continue; }

                int taken = Mathf.Min(member.Energy, GalaxyPioneerContent.DRAIN_AMOUNT);
                member.Energy -= taken;

                AddLog(PioneerLogCode.EnemyDrain, -1, i, enemy.Kind, taken);
                return true;
            }

            return false;
        }

        /// <summary>
        /// 自壊する。隊全体に大ダメージを与えて自分も消える。
        ///
        /// ⚠️ 加点しないこと。倒したのではなく<b>倒し切れなかった</b>結果なので、
        ///    撃破と同じ扱いにすると「放っておくのが得」になる。
        /// ⚠️ 全体攻撃用の攻撃力を使うこと。単体用は人数で割り増してあるので、
        ///    4 人のときだけ被害が人数倍になる（GetEnemySweepAttack の注記）。
        /// </summary>
        private void BurstSelf(Enemy enemy)
        {
            int perMember = Mathf.Max(
                1,
                Mathf.RoundToInt(
                    Enraged(enemy.SweepAttack) * GalaxyPioneerContent.BURST_POWER_RATIO));

            AddLog(PioneerLogCode.EnemyBurst, -1, -1, enemy.Kind, perMember);

            // ⚠️ 途中で全滅しても最後まで回すこと（SweepAllMembers と同じ理由）
            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                if (!member.IsAlive) continue;

                ApplyDamageToMember(member, i, perMember, enemy.Kind, PioneerLogCode.None);
            }

            enemy.Hp = 0;
            enemy.Intent = PioneerEnemyIntent.None;
        }

        /// <summary>まだ弱っていない隊員を弱体化する。相手がいなければ false。</summary>
        private bool WeakenOneMember(Enemy enemy)
        {
            int count = 0;
            for (int i = 0; i < m_Members.Count; i++)
            {
                if (IsWeakenable(m_Members[i])) count++;
            }
            if (count <= 0) return false;

            int pick = m_Rng.Next(0, count);
            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                if (!IsWeakenable(member)) continue;
                if (pick > 0) { pick--; continue; }

                // ⚠️ +1 しておくこと。このターンの終わりに 1 減るので、
                //    そのまま入れると効いている時間が 1 ターン短くなる。
                member.WeakenTurns = GalaxyPioneerContent.WEAKEN_TURNS + 1;
                AddLog(PioneerLogCode.EnemyWeaken, -1, i, enemy.Kind, GalaxyPioneerContent.WEAKEN_TURNS);
                return true;
            }

            return false;
        }

        private void EndOfTurn()
        {
            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                member.Guarding = false;
                member.Command = PioneerCommand.None;
                member.CommandTarget = -1;

                if (member.WeakenTurns <= 0) continue;

                member.WeakenTurns--;
                if (member.WeakenTurns == 0 && member.IsAlive)
                    AddLog(PioneerLogCode.WeakenExpired, -1, i, -1, 0);
            }
        }

        private void OnEnemyDown(Enemy enemy)
        {
            AddScore(GalaxyPioneerContent.GetEnemyScore(enemy.Kind));
            enemy.Intent = PioneerEnemyIntent.None;
            AddLog(PioneerLogCode.EnemyDown, -1, -1, enemy.Kind, 0);
        }

        /// <summary>
        /// 点を加える。<b>加点は必ずここを通すこと。</b>
        /// ⚠️ 直接 <c>Score +=</c> と書くと、周回に終わりが無いぶん理屈の上では int を
        ///    越えられる。越えた瞬間に負の点がそのままセーブへ書かれるので、
        ///    <see cref="GalaxyPioneerContent.SCORE_MAX"/> で飽和させる。
        /// ⚠️ 飽和は <see cref="GalaxyPioneerContent.ClampScore"/> に任せること。ここに
        ///    独自の頭打ちを書くと、持ち帰りの予告（<see cref="ReturnScore"/>）と
        ///    式が分かれて、上限のところで画面と実際が食い違う。
        /// </summary>
        private void AddScore(long amount)
        {
            if (amount <= 0) return;

            Score = GalaxyPioneerContent.ClampScore(Score + amount);
        }

        // ------------------------------------------------------------------
        // 区画の進行
        // ------------------------------------------------------------------

        private void EnterFloor(int floor)
        {
            Floor = floor;
            m_AnyDownThisFloor = false;
            m_FloorTurn = 0;
            m_EnrageAnnounced = false;

            m_Enemies.Clear();

            int partySize = Mathf.Max(1, CountAliveMembers());
            int[] kinds = GalaxyPioneerContent.BuildEncounterKinds(floor, partySize, m_Rng);

            for (int i = 0; i < kinds.Length && i < GalaxyPioneerContent.MAX_ENEMIES; i++)
            {
                int kind = kinds[i];
                // ⚠️ 周回の成長と傾向適応は、人数の重みを掛けた素の値に<b>あとから</b>掛ける
                //    （GalaxyPioneerContent.ScaleEnemyHp の注記）。
                int hp = GalaxyPioneerContent.ScaleEnemyHp(
                    GalaxyPioneerContent.GetEnemyHp(kind, floor, partySize), floor, AdaptHardening);

                m_Enemies.Add(new Enemy
                {
                    Kind = kind,
                    Hp = hp,
                    MaxHp = hp,
                    Attack = GalaxyPioneerContent.ScaleEnemyAttack(
                        GalaxyPioneerContent.GetEnemyAttack(kind, floor, partySize),
                        floor, AdaptToxicity),
                    SweepAttack = GalaxyPioneerContent.ScaleEnemyAttack(
                        GalaxyPioneerContent.GetEnemySweepAttack(kind, floor, partySize),
                        floor, AdaptToxicity),
                    Intent = PioneerEnemyIntent.None,
                    IntentStep = 0,

                    // ⚠️ 秒読みは湧いた時点で入れること。0 のまま始めると、区画に入った
                    //    最初の DecideIntents でいきなり自壊が予告される。
                    //    +1 しておくのは、その DecideIntents が 1 減らすため。
                    IntentValue = kind == GalaxyPioneerContent.KIND_BURSTER
                        ? GalaxyPioneerContent.BURST_COUNTDOWN + 1
                        : 0,
                });
            }

            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                member.Command = PioneerCommand.None;
                member.CommandTarget = -1;
                member.Guarding = false;

                // ⚠️ 倒れている隊員にも入れてよい。区画に入るのはクリア直後だけで、
                //    そこでは全員立っている（ClearFloor が立て直す）。
                if (member.Has(PioneerUpgrade.FullEnergyOnFloor)) member.Energy = member.EnergyMax;
            }

            AddLog(PioneerLogCode.FloorEnter, -1, -1, -1, floor);

            // ⚠️ 区画に入った直後にも必ず決めること。決めないと最初のターンだけ
            //    予告が空になり、しゃへいを選ぶ判断材料が無い状態で始まる。
            DecideIntents();
        }

        private void ClearFloor()
        {
            AddScore(GalaxyPioneerContent.FLOOR_CLEAR_SCORE_PER_FLOOR * (long)Floor);
            if (!m_AnyDownThisFloor) AddScore(GalaxyPioneerContent.NO_DOWN_FLOOR_BONUS);

            // 手際の加点は区画ごとに出す（理由は FLOOR_TURN_BONUS_MAX の注記）
            AddScore(
                GalaxyPioneerContent.FLOOR_TURN_BONUS_MAX
                    - m_FloorTurn * (long)GalaxyPioneerContent.FLOOR_TURN_BONUS_DECAY);

            AddLog(PioneerLogCode.FloorClear, -1, -1, -1, Floor);

            // 階級を上げ、倒れていた隊員も立て直す。
            // ⚠️ 立て直しを入れないと、序盤で倒れた人が最後まで見ているだけになる。
            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                if (!member.Present) continue;

                // ⚠️ 上限を掛けないこと。周回に終わりが無いので、上限を掛けると
                //    深く潜るほど敵だけが伸びて、数値の勝負として一方的になる。
                //    難度は階級ではなく軟限界の縮みで作っている
                //    （GalaxyPioneerContent.FLOOR_TURN_SOFT_LIMIT_STEP の注記）。
                member.Level += 1;

                bool wasWeakened = member.WeakenTurns > 0;
                member.WeakenTurns = 0;

                AddLog(PioneerLogCode.LevelUp, i, -1, -1, member.Level);

                int heal = Mathf.Max(
                    1,
                    Mathf.RoundToInt(
                        member.MaxHp
                        * GalaxyPioneerContent.GetUpgradedFloorClearHealRatio(
                            member.StackOf(PioneerUpgrade.FloorClearHeal))));
                member.Hp = Mathf.Min(member.MaxHp, member.Hp + heal);
                member.Energy = Mathf.Min(member.EnergyMax, member.Energy + 1);

                // ⚠️ 区画クリアでまとめて解くときもログを出すこと。効果だけ黙って消えると、
                //    攻撃力が戻った理由が画面から読めない（ターン経過で切れたときは
                //    EndOfTurn 側が出している）。
                // ⚠️ 立て直しより<b>あと</b>に出すこと。前に出すと、倒れたままの隊員に
                //    「鈍りが解けた」が出る。EndOfTurn 側は IsAlive を見て倒れている人を
                //    外しているので、そこと食い違う。立て直しの回復量は必ず 1 以上なので、
                //    ここまで来れば Present な隊員は全員立っている。
                if (wasWeakened) AddLog(PioneerLogCode.WeakenExpired, -1, i, -1, 0);
            }

            ClearPendingCommands();

            // ⚠️ 予告を消すこと。残すと強化・決断の画面に前の区画の敵の予告が出たままになる。
            for (int i = 0; i < m_Enemies.Count; i++) m_Enemies[i].Intent = PioneerEnemyIntent.None;

            // ⚠️ 勝手に次の区画へ進めないこと。強化を選ばせ、そのうえで進退を選ばせるのが
            //    この作りの中心である。選ばせないと失うものが無く、進み続けるのが常に正解になる。
            // 周の切れ目（ぬしを倒した）で、その周の傾向を読んで敵を寄せる。
            // ⚠️ 強化の提示より前に出すこと。あとに出すと、適応のログが強化を選んだ行の
            //    あとに並び、「札を取ったから硬くなった」と読まれる。
            if (GalaxyPioneerContent.IsBossFloor(Floor)) AdaptToLoop();

            // ⚠️ 強化を先に置くこと（2026-09-02 のユーザー判断）。何を得たかを見てから
            //    進退を決められるようにするためで、順を入れ替えると決断の材料が 1 つ減る。
            EnterUpgrading();
        }

        // ------------------------------------------------------------------
        // 傾向適応
        // ------------------------------------------------------------------

        private void ResetAdaptation()
        {
            AdaptHardening = 0;
            AdaptToxicity = 0;
            m_LoopOffenseWeight = 0;
            m_LoopSustainWeight = 0;
        }

        /// <summary>
        /// 受理したコマンドを傾向として数える。
        /// 決断と強化はここでは数えない（強化は <see cref="ApplyUpgrade"/> が札で数える）。
        /// </summary>
        private void CountCommandTendency(PioneerCommand command)
        {
            switch (command)
            {
                case PioneerCommand.Attack:
                case PioneerCommand.Skill:
                    m_LoopOffenseWeight++;
                    break;

                case PioneerCommand.Guard:
                case PioneerCommand.Rest:
                    m_LoopSustainWeight++;
                    break;
            }
        }

        /// <summary>
        /// ぬしを倒した時点で、その周の傾向を読んで敵を寄せる。
        /// ⚠️ 周の切れ目でだけ呼ぶこと。区画ごとに寄せると、札 1 枚の偏りで敵が跳ねる。
        ///    「徐々に」が要件である（2026-09-03 のユーザー判断）。
        /// </summary>
        private void AdaptToLoop()
        {
            GalaxyPioneerContent.SplitAdaptation(
                m_LoopOffenseWeight, m_LoopSustainWeight, out int hardening, out int toxicity);

            AdaptHardening += hardening;
            AdaptToxicity += toxicity;
            m_LoopOffenseWeight = 0;
            m_LoopSustainWeight = 0;

            // ⚠️ 2 つの段数は Amount に 100 進で詰める（PioneerLogCode.EnvironmentAdapted の注記）
            AddLog(PioneerLogCode.EnvironmentAdapted, -1, -1, -1, hardening * 100 + toxicity);
        }

        /// <summary>
        /// 進退を選ぶ段階へ入る。強化を全員が選び終えたあと、または誰にも提示できる
        /// 強化が無かったときに通る。
        /// </summary>
        private void EnterDeciding()
        {
            Phase = PioneerPhase.Deciding;
            ClearPendingCommands();
        }

        /// <summary>
        /// 選びかけを畳む。
        /// ⚠️ 段階が変わるところでは必ず通すこと。残すと、前の段階のコマンドを持ったまま
        ///    次の段階に入り、その隊員だけ「選び終えている」ことになる。
        /// </summary>
        private void ClearPendingCommands()
        {
            for (int i = 0; i < m_Members.Count; i++)
            {
                m_Members[i].Command = PioneerCommand.None;
                m_Members[i].CommandTarget = -1;
                m_Members[i].Guarding = false;
            }
        }

        /// <summary>
        /// 走行を終える。<paramref name="returned"/> が真なら記録を持ち帰れたということ。
        ///
        /// ⚠️ 失敗したときは、それまでに積んだ点へ <see cref="GalaxyPioneerContent.DEFEAT_SCORE_RATIO"/>
        ///    を<b>最後にまとめて掛ける</b>こと。区画ごとに削ると、同じ深さで失敗しても
        ///    どこで削られたかによって点が変わる。
        /// ⚠️ 失敗した側に残り HP の加点を足さないこと。負けて終わる道（全滅・打ち切り）は
        ///    どれも全員の HP を 0 にして来るので足しても 0 だが、将来 HP を残したまま
        ///    負ける道を足すと、そこだけ罰の前に加点が乗ってしまう。
        /// </summary>
        private void FinishBattle(bool returned)
        {
            Cleared = returned;

            if (returned)
            {
                AddScore(GalaxyPioneerContent.RETURN_BONUS);
                AddScore(CalculateHpBonus());
                AddLog(PioneerLogCode.Returned, -1, -1, -1, Floor);
            }
            else
            {
                Score = Mathf.RoundToInt(Score * GalaxyPioneerContent.DEFEAT_SCORE_RATIO);
                AddLog(PioneerLogCode.Defeat, -1, -1, -1, Floor);
            }

            Phase = PioneerPhase.Result;

            for (int i = 0; i < m_Members.Count; i++)
            {
                m_Members[i].Command = PioneerCommand.None;
                m_Members[i].CommandTarget = -1;
                m_Members[i].Guarding = false;
            }

            for (int i = 0; i < m_Enemies.Count; i++) m_Enemies[i].Intent = PioneerEnemyIntent.None;
        }

        /// <summary>
        /// 残り HP からの加点。
        ///
        /// ⚠️ 戦闘中に抜けた席は、<b>分母にだけ残し、分子には 0 を入れること</b>。
        ///    抜け方によって点が変わってはいけない。理由は 2 つあり、どちらか片方だけ
        ///    塞いでも、もう片方が開く。
        ///      ・分母からも外すと、瀕死の隊員が終わり際に抜けるだけで残った側の割合が
        ///        上がる（元の作り）。
        ///      ・抜けた時点の HP を分子に入れると、今度は<b>元気なうちに抜ける</b>のが
        ///        得になる。打ち切り（FLOOR_TURN_HARD_LIMIT）と全滅はどちらも
        ///        残った全員の HP を 0 にして終わるので、負けが見えた時点で満タンの
        ///        まま 1 人抜ければ、その満タン分だけ隊の割合が持ち上がってしまう。
        ///    分子を必ず 0 にすれば、抜けるのは「最後まで戦って HP 0 で終わる」のと
        ///    同じか、それより悪い扱いにしかならず、<b>この加点では</b>抜ける得が消える。
        ///
        /// ⚠️ かつて残っていた「抜けると得」の穴は、手際の加点を<b>区画ごと</b>に
        ///    移したときに閉じている。走り通しの合計ターンで出していたころは、抜けて
        ///    戦闘が早く終わるぶん残った側の点が上がった（2026-08-31 の実測で
        ///    2 人・6 ターン目の離脱により 456 点 → 488 点。差 32 点はちょうど
        ///    4 ターン分だった）。区画ごとなら、抜けてもその区画のターンは減らない
        ///    ——むしろ火力が減って伸びる——ので、逆向きに働く。
        ///    ⚠️ 手際の加点を走り通しの合計ターンへ戻すと、この穴も一緒に戻る。
        ///
        /// ⚠️ この扱いは「最後まで戦った人が損をしない」よりも「抜けても得をしない」を
        ///    優先した結果である（2026-08-31 のユーザー判断で方針を変更）。
        ///    そのぶん、通信が切れただけの人も抜けた扱いになり、残った隊員の点が下がる。
        /// ⚠️ 分母には抜けた時点の最大 HP を使うこと。抜けた席の Level はそこで止まる
        ///    （区画クリアの立て直しは Present な席にしか掛からない）ので、早く抜けた席ほど
        ///    分母に載る量が小さく、罰も軽くなる。
        /// ⚠️ 募集中・結果画面で抜けた席はここに来ない。TryStart / ResetToRecruiting が
        ///    先に畳んでおり、控え（DepartedMaxHp）も 0 のままである。
        ///
        /// ⚠️ 「抜けても得をしない」が成り立っているのは、この式だけの力ではない。
        ///    離れた 1 か所に寄りかかっているので、そこを変えるときはここも見直すこと。
        ///      ・負けで終わる道（全滅・打ち切り）が、<b>残った全員の Hp を必ず 0 にする</b>
        ///        こと。分子が 0 なら分母が何であれ寄与は 0 で、抜ける時期で差が付かない。
        ///        負けても HP を残す仕様にすると、この式を触らなくても
        ///        「早く抜けた方が得」が戻る。
        ///    （周回制にする前にもう 1 つ、「最終区画のクリアだけ立て直しループを通らない」
        ///     という寄りかかりがあった。区画に終わりが無くなり、どの区画クリアも
        ///     同じ道を通るようになったので、そちらは消えている。）
        ///
        /// ⚠️ この加点は<b>持ち帰ったときにしか</b>足さない。負けた側は罰の割合を
        ///    掛けるだけである（FinishBattle の注記）。
        /// </summary>
        private int CalculateHpBonus()
        {
            int hp = 0;
            int maxHp = 0;

            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];

                if (member.Present)
                {
                    hp += member.Hp;
                    maxHp += member.MaxHp;
                    continue;
                }

                // 戦闘中に抜けた席。分子には足さない（上の 2 つ目の理由）
                maxHp += member.DepartedMaxHp;
            }

            if (maxHp <= 0) return 0;
            return Mathf.RoundToInt(GalaxyPioneerContent.HP_BONUS_MAX * (hp / (float)maxHp));
        }

        // ------------------------------------------------------------------
        // 補助
        // ------------------------------------------------------------------

        /// <summary>
        /// 席に居る隊員を SteamID で引く。
        /// ⚠️ 席を離れた枠（Present == false）は必ず外すこと。抜けた枠の SteamID は 0 に
        ///    戻しているが、Steam 未初期化のソロも 0 になるため、Present も併せて見る。
        /// </summary>
        private Member FindMember(ulong steamId)
        {
            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                if (member.Present && member.SteamId == steamId) return member;
            }
            return null;
        }

        /// <summary>
        /// 待っている人がもう居ないか。
        ///
        /// ⚠️ 強化選びでは、提示できる強化が無い隊員を待ちから外すこと。上限つきの
        ///    重ね掛けなので、深く潜れば取り切る隊員が必ず出る。外さないと、その隊員が
        ///    何も押せないまま全員が固まる。
        /// ⚠️ 「1 人も待っていない」を <c>true</c> にしてよいのは、生きている隊員が
        ///    1 人でも居るときだけ。全員居なくなった盤面で true を返すと、
        ///    誰も居ない隊のままターンが解決していく。
        /// </summary>
        private bool IsEveryoneReady()
        {
            bool anyAlive = false;
            bool upgrading = Phase == PioneerPhase.Upgrading;

            for (int i = 0; i < m_Members.Count; i++)
            {
                Member member = m_Members[i];
                if (!member.IsAlive) continue;

                anyAlive = true;

                if (upgrading && member.OfferCount <= 0) continue;
                if (member.Command == PioneerCommand.None) return false;
            }

            return anyAlive;
        }

        private bool HasAnyAliveMember()
        {
            for (int i = 0; i < m_Members.Count; i++)
            {
                if (m_Members[i].IsAlive) return true;
            }
            return false;
        }

        private int CountAliveMembers()
        {
            int count = 0;
            for (int i = 0; i < m_Members.Count; i++)
            {
                if (m_Members[i].IsAlive) count++;
            }
            return count;
        }

        private bool HasAnyAliveEnemy()
        {
            for (int i = 0; i < m_Enemies.Count; i++)
            {
                if (m_Enemies[i].IsAlive) return true;
            }
            return false;
        }

        private Enemy FindFirstAliveEnemy()
        {
            for (int i = 0; i < m_Enemies.Count; i++)
            {
                if (m_Enemies[i].IsAlive) return m_Enemies[i];
            }
            return null;
        }

        private int PickRandomAliveMemberIndex()
        {
            int aliveCount = CountAliveMembers();
            if (aliveCount <= 0) return -1;

            int pick = m_Rng.Next(0, aliveCount);
            for (int i = 0; i < m_Members.Count; i++)
            {
                if (!m_Members[i].IsAlive) continue;
                if (pick == 0) return i;
                pick--;
            }

            return -1;
        }

        private void AddLog(PioneerLogCode code, int memberIndex, int targetMember, int enemyKind, int amount)
        {
            m_Log.Add(new PioneerLogEntry
            {
                Code = (int)code,
                MemberIndex = memberIndex,
                TargetMember = targetMember,
                EnemyKind = enemyKind,
                Amount = amount,
            });

            int overflow = m_Log.Count - GalaxyPioneerContent.LOG_CAPACITY;
            if (overflow > 0) m_Log.RemoveRange(0, overflow);
        }

        /// <summary>
        /// 表示名を整える。
        /// ⚠️ クライアントが名乗った文字列をそのまま持たないこと。長さの上限を掛けないと、
        ///    1 人で状態の同期を際限なく膨らませられる。
        /// </summary>
        private static string SanitizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Player";

            string trimmed = name.Trim();
            return trimmed.Length <= 16 ? trimmed : trimmed.Substring(0, 16);
        }

        // ------------------------------------------------------------------
        // 配信用の状態
        // ------------------------------------------------------------------

        /// <summary>いまの状態をまるごと作る。これをそのまま全員へ配る。</summary>
        public GalaxyPioneerState BuildState()
        {
            int memberCount = m_Members.Count;
            int enemyCount = m_Enemies.Count;

            var state = new GalaxyPioneerState
            {
                Phase = (int)Phase,
                Floor = Floor,
                Turn = Turn,
                Score = Score,
                Cleared = Cleared,
                ReturnScore = ReturnScore,
                EnrageLevel = Phase == PioneerPhase.Battle ? EnrageLevel : 0,
                AdaptHardening = AdaptHardening,
                AdaptToxicity = AdaptToxicity,
                MemberSteamIds = new ulong[memberCount],
                MemberPresent = new bool[memberCount],
                MemberNames = new string[memberCount],
                MemberHp = new int[memberCount],
                MemberMaxHp = new int[memberCount],
                MemberLevel = new int[memberCount],
                MemberEnergy = new int[memberCount],
                MemberWeakenTurns = new int[memberCount],
                MemberCommands = new int[memberCount],
                MemberCommandTargets = new int[memberCount],
                MemberUpgradeOffers = new int[memberCount * GalaxyPioneerContent.UPGRADE_CHOICE_COUNT],
                MemberUpgradeStacks = new int[memberCount * GalaxyPioneerContent.UPGRADE_KIND_COUNT],
                EnemyKinds = new int[enemyCount],
                EnemyHp = new int[enemyCount],
                EnemyMaxHp = new int[enemyCount],
                EnemyIntents = new int[enemyCount],
                EnemyIntentValues = new int[enemyCount],
                Log = m_Log.ToArray(),
            };

            for (int i = 0; i < memberCount; i++)
            {
                Member member = m_Members[i];
                state.MemberSteamIds[i] = member.SteamId;
                state.MemberPresent[i] = member.Present;
                state.MemberNames[i] = member.Name;
                state.MemberHp[i] = member.Hp;
                state.MemberMaxHp[i] = member.MaxHp;
                state.MemberLevel[i] = member.Level;
                state.MemberEnergy[i] = member.Energy;
                state.MemberWeakenTurns[i] = member.WeakenTurns;
                state.MemberCommands[i] = (int)member.Command;
                state.MemberCommandTargets[i] = member.CommandTarget;

                // ⚠️ 提示は<b>強化を選ぶ段階だけ</b>載せること。載せたままにすると、
                //    戦闘中の画面が前の区画の提示を掴んで描ける状態が残る。
                int offerBase = i * GalaxyPioneerContent.UPGRADE_CHOICE_COUNT;
                for (int slot = 0; slot < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; slot++)
                {
                    state.MemberUpgradeOffers[offerBase + slot] =
                        Phase == PioneerPhase.Upgrading && slot < member.OfferCount
                            ? member.Offers[slot]
                            : -1;
                }

                int stackBase = i * GalaxyPioneerContent.UPGRADE_KIND_COUNT;
                for (int kind = 0; kind < GalaxyPioneerContent.UPGRADE_KIND_COUNT; kind++)
                {
                    state.MemberUpgradeStacks[stackBase + kind] = member.Upgrades[kind];
                }
            }

            for (int i = 0; i < enemyCount; i++)
            {
                Enemy enemy = m_Enemies[i];
                state.EnemyKinds[i] = enemy.Kind;
                state.EnemyHp[i] = enemy.Hp;
                state.EnemyMaxHp[i] = enemy.MaxHp;
                state.EnemyIntents[i] = (int)enemy.Intent;
                state.EnemyIntentValues[i] = enemy.IntentValue;
            }

            return state;
        }
    }
}
