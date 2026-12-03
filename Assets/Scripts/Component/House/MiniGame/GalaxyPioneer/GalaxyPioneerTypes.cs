namespace SpaceCasino.House
{
    /// <summary>
    /// 「銀河開拓記」の進行段階。
    /// ⚠️ 値はネットワークでそのまま流れる。並べ替えないこと。
    /// </summary>
    public enum PioneerPhase
    {
        /// <summary>参加者を募っている（誰でも参加・開始できる）</summary>
        Recruiting = 0,

        /// <summary>戦闘中。この段階では新しい参加者を入れない</summary>
        Battle = 1,

        /// <summary>結果表示。「もういちど」で <see cref="Recruiting"/> へ戻る</summary>
        Result = 2,

        /// <summary>
        /// 区画を整備し終えて、進退を選んでいる段階。
        /// ここで「持ち帰る」を選ぶと記録が確定し、「進む」を選ぶと次の区画へ入る。
        ///
        /// ⚠️ この段階を挟まずに次の区画へ進めないこと。挟まないと、失敗したときに
        ///    失うものが無くなり、どこまでも進むのが常に正解になる。
        /// </summary>
        Deciding = 3,

        /// <summary>
        /// 区画を整備し終えて、強化を選んでいる段階。<see cref="Deciding"/> の<b>手前</b>に入る。
        ///
        /// ⚠️ 決断より先に置くこと（2026-09-02 のユーザー判断）。何を得たかを見てから
        ///    進退を決められるようにするためで、逆にすると「何が貰えるか分からないまま
        ///    進むかを決める」ことになり、決断の材料が 1 つ減る。
        /// ⚠️ 提示できる強化が 1 つも無い隊員は、この段階で待たない
        ///    （<see cref="GalaxyPioneerBattle"/> が選択済みとして扱う）。全員が
        ///    取り切っていれば、この段階そのものを飛ばして <see cref="Deciding"/> へ進む。
        ///    飛ばさないと、誰も選べない画面で全員が固まる。
        /// </summary>
        Upgrading = 4
    }

    /// <summary>
    /// 隊員が選べるコマンド。
    /// ⚠️ 値はネットワークでそのまま流れる。並べ替えないこと。
    /// </summary>
    public enum PioneerCommand
    {
        /// <summary>まだ選んでいない</summary>
        None = -1,

        /// <summary>単体攻撃。狙う敵を選ぶ</summary>
        Attack = 0,

        /// <summary>全体攻撃。エネルギーを消費する。対象は選ばない</summary>
        Skill = 1,

        /// <summary>防御。そのターンの被ダメージが半分になり、エネルギーが 1 回復する</summary>
        Guard = 2,

        /// <summary>
        /// 補給。対象の隊員を回復する。倒れている相手を選ぶと、エネルギーを払って立て直す
        /// </summary>
        Rest = 3,

        /// <summary>
        /// 持ち帰る。<see cref="PioneerPhase.Deciding"/> でだけ出せる。
        /// ⚠️ 1 人でも選んだら隊全体が持ち帰る（2026-09-01 のユーザー判断）。多数決に
        ///    しないのは、誰か 1 人が危ないと思った時点で止められるようにするため。
        /// </summary>
        Retreat = 4,

        /// <summary>先へ進む。<see cref="PioneerPhase.Deciding"/> でだけ出せる</summary>
        Advance = 5,

        /// <summary>
        /// 強化を 1 つ選ぶ。<see cref="PioneerPhase.Upgrading"/> でだけ出せる。
        /// 対象には<b>提示された枠の番号</b>（0〜<see cref="GalaxyPioneerContent.UPGRADE_CHOICE_COUNT"/>-1）
        /// を渡す。強化の種別番号ではない。
        ///
        /// ⚠️ 枠の番号で受けること。種別番号で受けると、提示されていない強化を
        ///    直接指定して取れてしまう（送信は Command なので画面を通さず叩ける）。
        /// </summary>
        Upgrade = 6
    }

    /// <summary>
    /// 区画クリアごとに 1 つ選ぶ強化。<b>隊員ごと</b>に積む。
    ///
    /// ⚠️ 値はネットワークでそのまま流れる。並べ替えず、末尾に足すこと。
    /// ⚠️ 走行のあいだだけのもので、セーブには残らない。残すと 1 回積んだ隊が
    ///    そのまま次の走行を始めることになり、深さの記録が積み上げ勝負になる。
    ///    （<see cref="GalaxyPioneerBattle"/> の中にしか置かないこと。セーブへ書かれるのは
    ///     結果画面へ移った瞬間のスコアだけである。）
    /// ⚠️ 同じ強化を何段まで重ねられるかは <see cref="GalaxyPioneerContent.GetUpgradeMaxStacks"/>
    ///    が持つ。攻撃・最大 HP・全体攻撃・補給・区画の回復・吸収の 6 種は上限なし、それ以外
    ///    （有る・無しの 4 種と、しゃへいの EN・EN 上限）は 1 段——理由はそこの注意書きにある。
    /// </summary>
    public enum PioneerUpgrade
    {
        /// <summary>強化ではない（提示枠が空いていることを表す）</summary>
        None = -1,

        /// <summary>攻撃力が上がる</summary>
        Attack = 0,

        /// <summary>最大 HP が上がる（増えた分はその場で回復する）</summary>
        MaxHp = 1,

        /// <summary>全体攻撃の威力が上がる</summary>
        SkillPower = 2,

        /// <summary>補給の回復量が増える（立て直しの量にも効く）</summary>
        RestHeal = 3,

        /// <summary>しゃへいで戻るエネルギーが増える</summary>
        GuardEnergy = 4,

        /// <summary>エネルギーの上限が上がる</summary>
        EnergyCap = 5,

        /// <summary>区画を整備し終えたときの回復量が増える</summary>
        FloorClearHeal = 6,

        /// <summary>単体攻撃で与えた damage の一部を自分の HP へ吸収する</summary>
        LifeSteal = 7,

        /// <summary>攻撃の振れ幅が無くなり、常に最大値で当たる</summary>
        SteadyAim = 8,

        /// <summary>弱体を受けない</summary>
        WardWeaken = 9,

        /// <summary>強打の被害が半分になる</summary>
        HeavyGuard = 10,

        /// <summary>区画へ入るときエネルギーが満タンになる</summary>
        FullEnergyOnFloor = 11
    }

    /// <summary>
    /// そのコマンドが選ぶ対象の種類。画面の対象選択と、サーバー側の検証が同じ表を見る。
    /// </summary>
    public enum PioneerTargetKind
    {
        /// <summary>対象を選ばない</summary>
        None = 0,

        /// <summary>敵を 1 体選ぶ</summary>
        Enemy = 1,

        /// <summary>隊員を 1 人選ぶ（自分も選べる）</summary>
        Member = 2
    }

    /// <summary>
    /// 敵が「次に何をするか」。
    ///
    /// ⚠️ これはターンの<b>頭で決めて隊員に見せる</b>。見せることが遊びの中心で、
    ///    しゃへい・狙う相手・エネルギーの使いどころが、すべてこの表示から決まる。
    ///    隠すと、残るのは「こうげきを押し続けるだけ」の作業になる。
    /// ⚠️ 値はネットワークでそのまま流れる。並べ替えないこと。
    /// </summary>
    public enum PioneerEnemyIntent
    {
        None = 0,

        /// <summary>単体を殴る</summary>
        Strike = 1,

        /// <summary>隊全体を薄く殴る</summary>
        Sweep = 2,

        /// <summary>溜める。このターンは何もしないが、次のターンに強打が来る</summary>
        Charge = 3,

        /// <summary>溜めた分の強打。単体に大ダメージ</summary>
        Heavy = 4,

        /// <summary>傷ついた他の敵を回復する</summary>
        Mend = 5,

        /// <summary>隊員 1 人の攻撃力を下げる</summary>
        Weaken = 6,

        /// <summary>
        /// 他の敵への単体攻撃を肩代わりする。
        /// ⚠️ 常時の性質にしないこと。予告した turn だけ効くから、
        ///    「かばっていない turn を狙う」という読みが成立する。
        /// </summary>
        Cover = 7,

        /// <summary>
        /// 自壊までの秒読み。残りターンは <see cref="GalaxyPioneerState.EnemyIntentValues"/> に入る。
        /// </summary>
        Countdown = 8,

        /// <summary>秒読みを終えて自壊する。隊全体に大ダメージを与えて自分も消える</summary>
        Burst = 9,

        /// <summary>
        /// 単体攻撃を受けると一部を跳ね返す。全体攻撃には跳ね返さない。
        /// ⚠️ こちらも予告した turn だけ。<see cref="Cover"/> と同じ理由。
        /// </summary>
        Reflect = 10,

        /// <summary>隊員 1 人のエネルギーを奪う</summary>
        Drain = 11
    }

    /// <summary>
    /// 戦闘ログの種別。
    ///
    /// ⚠️ ログは「組み立て済みの文字列」ではなく、この符号と数値で送る。
    ///    参加者の言語はそれぞれ違うので、文字列で送ると必ずどちらかの言語で表示される。
    ///    受け取った側が自分の言語で組み立てること（<see cref="GalaxyPioneerText.FormatLog"/>）。
    /// ⚠️ 値はネットワークでそのまま流れる。並べ替えず、末尾に足すこと。
    /// </summary>
    public enum PioneerLogCode
    {
        None = 0,

        /// <summary>隊員が攻撃した（Member / EnemyKind / ダメージ）</summary>
        MemberAttack = 1,

        /// <summary>隊員が全体攻撃を放った（Member / - / 合計ダメージ）</summary>
        MemberSkill = 2,

        /// <summary>エネルギー不足で全体攻撃が通常攻撃になった（Member）</summary>
        MemberSkillFailed = 3,

        /// <summary>隊員が防御した（Member）</summary>
        MemberGuard = 4,

        /// <summary>隊員が補給した（Member=主体 / TargetMember=対象 / 回復量）</summary>
        MemberRest = 5,

        /// <summary>敵を排除した（- / EnemyKind）</summary>
        EnemyDown = 6,

        /// <summary>敵が単体を殴った（TargetMember / EnemyKind / ダメージ）</summary>
        EnemyAttack = 7,

        /// <summary>隊員が行動不能になった（TargetMember）</summary>
        MemberDown = 8,

        /// <summary>区画へ入った（- / - / 区画番号）</summary>
        FloorEnter = 9,

        /// <summary>区画を整備し終えた（- / - / 区画番号）</summary>
        FloorClear = 10,

        /// <summary>
        /// 全区画の整備を完了した。
        /// ⚠️ 周回制にしたので<b>もう発行されない</b>（終わりが無いので「完了」が無い）。
        ///    値は動かさないため残してある。成功して終わるのは <see cref="Returned"/>。
        /// </summary>
        Victory = 11,

        /// <summary>隊が全滅した（- / - / 到達した区画）</summary>
        Defeat = 12,

        /// <summary>参加した（Member）</summary>
        Joined = 13,

        /// <summary>抜けた（Member）</summary>
        Left = 14,

        /// <summary>隊員の階級が上がった（Member / - / 新しい階級）</summary>
        LevelUp = 15,

        /// <summary>敵が溜めに入った（- / EnemyKind）</summary>
        EnemyCharge = 16,

        /// <summary>敵の強打（TargetMember / EnemyKind / ダメージ）</summary>
        EnemyHeavy = 17,

        /// <summary>敵の全体攻撃（- / EnemyKind / 1 人あたりのダメージ）</summary>
        EnemySweep = 18,

        /// <summary>敵が味方の敵を回復した（- / EnemyKind=回復した側 / 回復量）</summary>
        EnemyMend = 19,

        /// <summary>敵が隊員を弱体化した（TargetMember / EnemyKind / 残りターン）</summary>
        EnemyWeaken = 20,

        /// <summary>隊員が立て直された（Member=主体 / TargetMember=対象 / 回復量）</summary>
        MemberRevive = 21,

        /// <summary>弱体が解けた（TargetMember）</summary>
        WeakenExpired = 22,

        /// <summary>区画に長居して環境が悪化し始めた</summary>
        EnrageBegan = 23,

        /// <summary>長引きすぎて区画を打ち切った</summary>
        FloorTimeout = 24,

        /// <summary>予告した相手が居なくなり、敵の行動が空振りした（- / - / EnemyKind）</summary>
        EnemyIntentFizzled = 25,

        /// <summary>記録を持ち帰った（- / - / 到達した区画）</summary>
        Returned = 26,

        /// <summary>庇う敵が単体攻撃を肩代わりした（- / - / EnemyKind=庇った敵）</summary>
        EnemyCovered = 27,

        /// <summary>敵の外殻が攻撃を跳ね返した（TargetMember=殴った隊員 / EnemyKind / ダメージ）</summary>
        EnemyReflect = 28,

        /// <summary>敵が隊員のエネルギーを奪った（TargetMember / EnemyKind / 奪った量）</summary>
        EnemyDrain = 29,

        /// <summary>敵が自壊した（- / - / EnemyKind / 1 人あたりのダメージ）</summary>
        EnemyBurst = 30,

        /// <summary>隊員が強化を選んだ（Member / - / - / <see cref="PioneerUpgrade"/>）</summary>
        UpgradeGained = 31,

        /// <summary>
        /// 隊員が与えた damage の一部を吸収した（Member / - / - / 回復量）。
        /// ⚠️ <see cref="MemberRest"/> で代用しないこと。補給は手番を 1 つ使うコマンドで、
        ///    こちらは殴ったついでに戻る分である。同じ行で出すと、ログを読んだ人が
        ///    「補給していないのに補給と出ている」と受け取る。
        /// </summary>
        MemberLifeSteal = 32,

        /// <summary>
        /// 周の切れ目で環境が隊の傾向に適応した（- / - / - / Amount = 硬化の段数 × 100 + 毒性の段数）。
        /// ⚠️ TargetMember に段数を入れないこと。FormatLog はそこを隊員番号として名前に引く。
        /// </summary>
        EnvironmentAdapted = 33
    }

    /// <summary>
    /// 戦闘ログ 1 行分。文字列にするのは受信側。
    /// ⚠️ 敵は番号ではなく<b>種別</b>で持つこと。区画が変わると敵の配列は作り直されるため、
    ///    番号で持つと過去のログが別の敵の名前で描き直される。
    /// </summary>
    public struct PioneerLogEntry
    {
        /// <summary><see cref="PioneerLogCode"/></summary>
        public int Code;

        /// <summary>行動した隊員の番号。無ければ -1</summary>
        public int MemberIndex;

        /// <summary>行動を受けた隊員の番号。無ければ -1</summary>
        public int TargetMember;

        /// <summary>関係する敵の種別。無ければ -1</summary>
        public int EnemyKind;

        /// <summary>ダメージ・回復量・区画番号・残りターンなど</summary>
        public int Amount;
    }

    /// <summary>
    /// 画面を描くのに必要な全部。ホストが毎回まるごと作って配る。
    ///
    /// ⚠️ 差分ではなく毎回まるごと送ること。取りこぼしや順序の入れ替わりが起きても、
    ///    最後に届いた 1 通で正しい画面になる。ルーレットで踏んだ「途中の同期が抜けると
    ///    永久に終わらない」を最初から避けるための作りである。
    /// </summary>
    public struct GalaxyPioneerState
    {
        /// <summary><see cref="PioneerPhase"/></summary>
        public int Phase;

        /// <summary>いま挑んでいる区画（1 始まり）</summary>
        public int Floor;

        /// <summary>この戦闘で経過したターン数</summary>
        public int Turn;

        /// <summary>現在のスコア</summary>
        public int Score;

        /// <summary>記録を持ち帰って終わったか（結果画面の出し分けに使う）</summary>
        public bool Cleared;

        /// <summary>
        /// いま「持ち帰る」を選んだときに確定する点。<see cref="PioneerPhase.Deciding"/>
        /// 以外では 0。
        ///
        /// ⚠️ 画面側で組み立てないこと。帰還の加点と残り HP の加点が要るうえ、
        ///    残り HP の分母には<b>戦闘中に抜けた席</b>が入る。抜けた席の最大 HP は
        ///    配信していないので、画面側では正しい値を出せない。
        /// </summary>
        public int ReturnScore;

        /// <summary>
        /// 区画に長居したことで敵が強くなっている度合い。0 なら通常。
        /// ⚠️ 画面に必ず出すこと。出さないと、急に痛くなった理由が分からない。
        /// </summary>
        public int EnrageLevel;

        /// <summary>
        /// 外殻硬化の段数。周ごとに隊の傾向を読んで積まれ、敵の HP を上げる。走行ごとに 0 から。
        /// ⚠️ 画面に必ず出すこと（<see cref="AdaptToxicity"/> も）。出さないと、周を重ねて
        ///    敵が硬くなった理由が、こちらの下手さと区別できない。
        /// </summary>
        public int AdaptHardening;

        /// <summary>毒性強化の段数。粘り寄りの隊に対して積まれ、敵の攻撃力を上げる。</summary>
        public int AdaptToxicity;

        // ---- 隊員。並びは戦闘のあいだ変えない（ログの隊員番号がこれを指す） ----

        /// <summary>
        /// 隊員の SteamID。
        ///
        /// ⚠️ 接続 ID ではなく SteamID で持つこと。Mirror のクライアントは
        ///    「サーバーから見た自分の接続 ID」を知らないので、接続 ID で持つと
        ///    受け取った側が自分の行を特定できない。SteamID なら
        ///    <see cref="Network.NetworkSteamId.Local"/> で自分の値が引ける。
        /// </summary>
        public ulong[] MemberSteamIds;

        /// <summary>まだ席に居るか。抜けた隊員は false（席だけ残る）</summary>
        public bool[] MemberPresent;

        public string[] MemberNames;
        public int[] MemberHp;
        public int[] MemberMaxHp;
        public int[] MemberLevel;
        public int[] MemberEnergy;

        /// <summary>弱体の残りターン。0 なら弱体していない</summary>
        public int[] MemberWeakenTurns;

        /// <summary><see cref="PioneerCommand"/>。未選択は -1</summary>
        public int[] MemberCommands;

        /// <summary>選んだ対象の番号。対象を取らないコマンドと未選択は -1</summary>
        public int[] MemberCommandTargets;

        /// <summary>
        /// いま提示している強化（<see cref="PioneerUpgrade"/>）。空き枠は -1。
        ///
        /// 隊員 i の j 番目の枠は <c>[i * UPGRADE_CHOICE_COUNT + j]</c>。
        /// ⚠️ 二次元配列・ギザギザ配列にしないこと。Mirror は自動生成の書き手を作れず、
        ///    無言で配信できなくなる（既存の配列はすべて 1 次元にしてある）。
        /// ⚠️ 全隊員ぶん配ること。自分の枠だけ配ると、観戦者と離脱者の画面で
        ///    添字の意味がずれる。
        /// </summary>
        public int[] MemberUpgradeOffers;

        /// <summary>
        /// 隊員がすでに積んだ強化の段数。
        /// 隊員 i の種別 k は <c>[i * UpgradeKindCount + k]</c>（k は
        /// <see cref="PioneerUpgrade"/> の値そのもの）。
        ///
        /// ⚠️ 段数まで配ること。画面が「あと何段積めるか」を出すのに要る。
        ///    出さないと、上限に達した強化が提示から消えた理由が読めない。
        /// </summary>
        public int[] MemberUpgradeStacks;

        // ---- 敵。区画が変わるたびに作り直す ----

        public int[] EnemyKinds;
        public int[] EnemyHp;
        public int[] EnemyMaxHp;

        /// <summary>そのターンに敵が行うこと（<see cref="PioneerEnemyIntent"/>）</summary>
        public int[] EnemyIntents;

        /// <summary>
        /// 予告に添える数値。いまは自壊までの残りターンだけが使う。使わない敵は 0。
        ///
        /// ⚠️ 秒読みは<b>数字で見せること</b>。「自壊する」とだけ出しても、あと何ターンで
        ///    倒し切ればよいのかが分からず、倒すか耐えるかの判断ができない。
        /// </summary>
        public int[] EnemyIntentValues;

        /// <summary>直近のログ（古い順）</summary>
        public PioneerLogEntry[] Log;
    }
}
