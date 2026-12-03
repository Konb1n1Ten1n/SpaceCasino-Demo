using UnityEngine;

namespace SpaceCasino.House
{
    /// <summary>
    /// 「銀河開拓記」の中身（区画構成・敵の性質・数値調整）。
    ///
    /// 家に置いてある古いゲーム機で遊べる、体制側が配っている開拓ものの RPG という体裁。
    /// 明るく健全な調子で通し、こちらから意味を説明しない。
    ///
    /// ⚠️ 数値をここに集約すること。<see cref="GalaxyPioneerBattle"/> に直接書くと、
    ///    トロフィーの閾値（<see cref="HouseMiniGameTrophySO"/>）との釣り合いを取り直すときに
    ///    どこを触ればよいのか分からなくなる。
    ///
    /// ⚠️ 敵は「HP と攻撃力の違うだけの的」にしないこと。それをやると、最善手が
    ///    「こうげきを押し続ける」に収束して選択が消える（2026-08-31 の実測で、
    ///    素朴な方策と最善手の勝率差がほとんど出なかった）。種別ごとに
    ///    <see cref="PioneerEnemyIntent"/> の並びを変え、狙う順番と防御のタイミングに
    ///    正解が生まれるようにしてある。
    /// </summary>
    public static class GalaxyPioneerContent
    {
        // ---- 全体の構成 ----

        /// <summary>
        /// 1 周ぶんの区画の数。周の最後が「ぬし」。
        ///
        /// ⚠️ これは<b>1 周の長さ</b>であって、遊びの終わりではない。区画に上限は無く、
        ///    5 区画ごとに「ぬし」が出て 1 周が終わる。終わりを決めるのは
        ///    <see cref="PioneerPhase.Deciding"/> での「持ち帰る」か、全滅である。
        /// </summary>
        public const int LOOP_FLOOR_COUNT = 5;

        // ---- 敵の種別番号 ----
        //
        // ⚠️ 値を動かさないこと。種別番号はネットワークとログにそのまま流れる。
        //    そのため後から足した 4 種は、「ぬし」より<b>後ろ</b>の 5〜8 に並んでいる。
        //    見た目の並びは悪いが、既存の番号を詰め直すほうが害が大きい。

        public const int KIND_ROCK = 0;
        public const int KIND_SANDSTORM = 1;
        public const int KIND_MOSS = 2;
        public const int KIND_FUNGUS = 3;

        /// <summary>「ぬし」の種別番号。</summary>
        public const int BOSS_KIND = 4;

        public const int KIND_GUARDIAN = 5;
        public const int KIND_BURSTER = 6;
        public const int KIND_REFLECTOR = 7;
        public const int KIND_DRAINER = 8;

        /// <summary>その区画が何周目か（1 始まり）。</summary>
        public static int GetLoop(int floor)
            => Mathf.Max(1, (Mathf.Max(1, floor) - 1) / LOOP_FLOOR_COUNT + 1);

        /// <summary>その区画が周の中の何番目か（1〜<see cref="LOOP_FLOOR_COUNT"/>）。</summary>
        public static int GetFloorInLoop(int floor)
            => (Mathf.Max(1, floor) - 1) % LOOP_FLOOR_COUNT + 1;

        /// <summary>その区画に「ぬし」が出るか。</summary>
        public static bool IsBossFloor(int floor)
            => GetFloorInLoop(floor) == LOOP_FLOOR_COUNT;

        /// <summary>1 つの隊に入れる人数の上限。</summary>
        public const int MAX_MEMBERS = 4;

        /// <summary>1 区画に出る敵の数の上限（画面の行数と揃えること）。</summary>
        public const int MAX_ENEMIES = 3;

        /// <summary>画面に出しておくログの行数。</summary>
        public const int LOG_CAPACITY = 8;

        // ---- 隊員 ----

        public const int MEMBER_BASE_MAX_HP = 58;
        public const int MEMBER_MAX_HP_PER_LEVEL = 12;
        public const int MEMBER_BASE_ATTACK = 10;
        public const int MEMBER_ATTACK_PER_LEVEL = 3;

        /// <summary>攻撃の振れ幅（0〜この値が加算される）。</summary>
        public const int MEMBER_ATTACK_VARIANCE = 4;

        /// <summary>全体攻撃の威力（通常攻撃に対する割合）。</summary>
        public const float SKILL_POWER_RATIO = 0.60f;

        public const int ENERGY_START = 2;
        public const int ENERGY_MAX = 4;
        public const int SKILL_ENERGY_COST = 2;

        /// <summary>倒れた隊員を立て直すのに要るエネルギー。</summary>
        public const int REVIVE_ENERGY_COST = 2;

        /// <summary>補給で回復する割合（対象の最大 HP に対する）。</summary>
        public const float REST_HEAL_RATIO = 0.22f;

        /// <summary>立て直したときに戻る HP の割合。</summary>
        public const float REVIVE_HEAL_RATIO = 0.35f;

        /// <summary>区画を整備し終えたときに回復する割合（最大 HP に対する）。</summary>
        public const float FLOOR_CLEAR_HEAL_RATIO = 0.35f;

        /// <summary>弱体化しているあいだの攻撃力の倍率。</summary>
        public const float WEAKEN_ATTACK_RATIO = 0.60f;

        /// <summary>弱体化が続くターン数。</summary>
        public const int WEAKEN_TURNS = 2;

        // ---- スコア ----
        //
        // ⚠️ 配分は「どこまで進めたか」が点に出るようにしてある。踏破の一撃で大半が入る配分に
        //    すると、点数が「全滅＝低い」「踏破＝高い」の 2 山に割れ、トロフィーの中間段階が
        //    実質的に踏破と同じ条件になる（2026-08-31 の実測で確認した）。

        /// <summary>
        /// 区画を 1 つ整備し終えるごとに「区画番号 × これ」。
        /// ⚠️ 区画番号を掛けているので、累計は深さの<b>二次式</b>で伸びる。これが
        ///    「深く潜るほど大きく報われる」を作っている中心なので、定数倍に変えないこと。
        ///
        /// ⚠️ トロフィーの閾値（<c>HouseMiniGameTrophy_GalaxyPioneer.asset</c>）はこの式から
        ///    引いてある。区画 F まで潜って持ち帰ったときの点はおおよそ
        ///    <c>125·F·(F+1) + 230·F</c>（区画クリア点＋手際と無傷の加点。敵の撃破点を
        ///    含まないぶん、実測より少し下に出る）。
        ///    <b>強化の強さや敵の伸びを変えたら、到達区画が動くのでこの線も引き直すこと。</b>
        ///    いまの線（2026-09-03・強化無限＋周回成長＋傾向適応）は
        ///    「ぬしを N 体倒した直後に持ち帰った点」の中央値の少し下に置いてある
        ///    （銅 18,000 ≒ 区画 10・銀 36,000 ≒ 区画 15・金 60,000 ≒ 区画 20）。
        ///    実測の持ち帰り点の中央値は 区画 10 で 18,840〜19,220・区画 15 で 37,050〜37,680・
        ///    区画 20 で 61,400〜62,180。単純方策の到達区画の中央値は ソロ 22〜25 / 4 人 24〜25 で、
        ///    金はその 8 割前後に当たる（以前の線も中央値の 85% に金を置いていた）。
        ///    引き直すときは「弱い敵を殴る（または HP 60% 未満でほきゅう）・提示の 1 枚目を取る・
        ///    常に進む」の方策を seed 0〜47 で回し、Deciding ごとの <c>ReturnScore</c> を
        ///    区画別に集めて中央値を読む。
        /// </summary>
        public const int FLOOR_CLEAR_SCORE_PER_FLOOR = 250;

        /// <summary>
        /// 点の上限。
        ///
        /// ⚠️ 区画に上限が無いので、素直に足し続けると理屈の上では int を越える。
        ///    区画クリア点だけで累計は 125 × n × (n+1) なので、約 4,144 区画で
        ///    <see cref="int.MaxValue"/> に届く。2026-09-03 の実測（強化無限＋周回成長＋
        ///    傾向適応・48 回×4 条件）での到達深度は最大 44 区画なので現実には届かないが、
        ///    越えた瞬間に<b>負の点が
        ///    そのままセーブへ書かれる</b>ので、飽和させて塞いである。
        /// </summary>
        public const int SCORE_MAX = 1000000000;

        /// <summary>
        /// 点を範囲に収める。
        ///
        /// ⚠️ <b>加点する側と、持ち帰りの予告の側で別々に書かないこと。</b>
        ///    片方だけ飽和させると、画面が断言する「いま持ち帰ると N 点」と
        ///    実際に確定する点が、上限のところで食い違う。
        ///    実際 2026-09-01 に、加点側（AddScore）だけ飽和させて予告側を素の加算のまま
        ///    残し、その食い違いを作り込んだ。両方ここを通すこと。
        /// ⚠️ 引数は long で受けること。int で受けると、渡す式のほうが先に溢れる。
        /// </summary>
        public static int ClampScore(long raw)
        {
            if (raw <= 0) return 0;
            return raw > SCORE_MAX ? SCORE_MAX : (int)raw;
        }

        /// <summary>記録を持ち帰れたときの加点。</summary>
        public const int RETURN_BONUS = 600;

        /// <summary>残り HP の割合から与える加点の上限。</summary>
        public const int HP_BONUS_MAX = 500;

        /// <summary>
        /// 全滅・打ち切りで終わったときに手元へ残る割合。
        ///
        /// ⚠️ これが 1.0 だと「降りる」理由が消える。周回制にする前は全滅でも
        ///    点が丸ごと入っていたので、進み続けるのが常に正解だった。
        /// ⚠️ 0 にしないのは、深く潜って失敗した人が浅く降りた人を必ず下回るのを
        ///    避けるため（2026-09-01 のユーザー判断）。
        /// </summary>
        public const float DEFEAT_SCORE_RATIO = 0.30f;

        /// <summary>
        /// 手際（その区画に居座ったターン数の少なさ）から、区画ごとに与える加点の上限。
        ///
        /// ⚠️ 走り通しの合計ターンで出さないこと。周回に終わりが無いので、深く潜るほど
        ///    加点が 0 に張り付き、<b>浅い方が手際よく見える</b>逆転が起きる。
        /// ⚠️ 区画ごとにしたことで、離脱で得をする穴も 1 つ閉じている。合計ターンで
        ///    出していたころは、抜けて戦闘が早く終わるぶん残った側の点が上がった
        ///    （2026-08-31 の実測で 456→488 点）。区画ごとなら、抜けても
        ///    その区画のターンは減らない（むしろ火力が減って増える）。
        /// </summary>
        public const int FLOOR_TURN_BONUS_MAX = 150;

        /// <summary>
        /// 1 ターンごとに区画の手際の加点から引く量。
        /// ⚠️ 実際のターン数（通常 5〜6・ぬし 12〜14）で 0 に張り付かない値にすること。
        /// </summary>
        public const int FLOOR_TURN_BONUS_DECAY = 10;

        /// <summary>誰も倒れずに区画を抜けたときの加点（区画ごと）。</summary>
        public const int NO_DOWN_FLOOR_BONUS = 120;

        // ---- 敵の意図の威力 ----

        /// <summary>強打の倍率（溜めた次のターン）。</summary>
        public const float HEAVY_POWER_RATIO = 2.20f;

        /// <summary>全体攻撃の倍率（1 人あたり）。</summary>
        public const float SWEEP_POWER_RATIO = 0.55f;

        /// <summary>回復役が仲間を癒す量（対象の最大 HP に対する）。</summary>
        public const float MEND_HEAL_RATIO = 0.15f;

        // ---- 追加した 4 種の数値 ----

        /// <summary>
        /// 衛士が「かばう」を予告する周期。この周期のうち 1 回だけ「こうげき」に変わる。
        /// ⚠️ 全部かばうようにしないこと。後ろの敵に永久に手が届かなくなり、
        ///    「衛士から順に倒す」以外の答えが消える。庇わない turn が突破口になる。
        /// </summary>
        public const int GUARDIAN_COVER_CYCLE = 3;

        /// <summary>
        /// 反射殻が「はねかえす」を予告する周期。この周期のうち 1 回だけ「こうげき」に変わる。
        /// </summary>
        public const int REFLECTOR_CYCLE = 2;

        /// <summary>反射で殴った隊員へ返る割合（与えたダメージに対する）。</summary>
        public const float REFLECT_RATIO = 0.5f;

        /// <summary>自壊種が湧いてから自壊するまでのターン数。</summary>
        public const int BURST_COUNTDOWN = 3;

        /// <summary>
        /// 自壊の威力（全体攻撃用の攻撃力に対する 1 人あたりの倍率）。
        /// ⚠️ 全体攻撃用の値を使うこと。単体用を使うと人数で割り増しされ、
        ///    4 人のときだけ理不尽になる（GetEnemySweepAttack の注記）。
        /// </summary>
        public const float BURST_POWER_RATIO = 2.2f;

        /// <summary>吸奪体が 1 回に奪うエネルギー。</summary>
        public const int DRAIN_AMOUNT = 1;

        // ---- 長引かせない仕組み ----
        //
        // ⚠️ これは飾りではなく、無いと<b>決着しない戦闘</b>が普通に起きる。
        //    苔獣が毎ターン仲間を癒し、隊員も毎ターン補給していると、どちらも減らないまま
        //    無限に続く（2026-08-31 の実測：ソロ 60 戦のうち 45 戦が 500 ターン経っても終わらなかった）。
        //    区画に長居するほど環境が悪化して押し切られるようにし、それでも決まらなければ打ち切る。

        /// <summary>1 周目の軟限界。この turn 数を超えて同じ区画に留まると敵の攻撃が上がり始める。</summary>
        public const int FLOOR_TURN_SOFT_LIMIT_BASE = 14;

        /// <summary>
        /// 1 周進むごとに軟限界を縮める量。<b>難度はここだけで作っている。</b>
        ///
        /// ⚠️ 数値（敵の HP・攻撃力）で難度を作ろうとしないこと。2026-09-01 の実測で
        ///    2 つとも潰れている。
        ///      ・いまの一次式をそのまま区画 6 以降へ延ばし、階級の上限を外すと、
        ///        「敵 1 体を倒すターン」も「隊員が落ちるターン」も一定値に収束する
        ///        （区画 100 でも余裕 1.44）。<b>永久に終わらないだけで難しくならない。</b>
        ///      ・周回ごとに敵を複利で強くすると、HP と攻撃力の両方に掛かるので
        ///        余裕には<b>二乗</b>で効く。×1.25 でも 2 周目に余裕 0.98 で即詰みになり、
        ///        目盛りが細かすぎて調整できない。
        ///    残ったのが「居座れる時間を縮める」で、これは既にある悪化の仕組みを
        ///    そのまま使えるうえ、段数が画面に出ているので理由も伝わる。
        ///
        /// ⚠️ この作りは「粘る手」を狙い撃ちにしている。実測で 100% 踏破していた
        ///    「HP 60% で補給し続ける」はターンを食う手なので、深く潜るほど自分の首を
        ///    絞める。ここを緩めると、また 1 つの手順で解けるゲームに戻る。
        /// </summary>
        public const int FLOOR_TURN_SOFT_LIMIT_STEP = 2;

        /// <summary>
        /// 硬限界は軟限界からこれだけ後ろ。
        /// ⚠️ 悪化の上限段数と釣り合わせること。margin より小さい上限を置くと、
        ///    打ち切りに達する前に悪化が頭打ちになり、そこから先は<b>粘れば粘るほど得</b>になる。
        /// </summary>
        public const int FLOOR_TURN_HARD_MARGIN = 14;

        /// <summary>
        /// 硬限界の下限。深く潜っても、区画には必ずこれだけのターンを与える。
        /// ⚠️ 軟限界と違ってこちらは<b>正の下限を持たせること</b>。0 以下まで縮むと、
        ///    入った瞬間に打ち切られて何もできない区画ができる。
        /// </summary>
        public const int FLOOR_TURN_HARD_LIMIT_MIN = 8;

        /// <summary>悪化 1 段あたりの敵ダメージの増分。</summary>
        public const float ENRAGE_STEP = 0.25f;

        /// <summary>
        /// 悪化の上限段数。
        /// ⚠️ <see cref="FLOOR_TURN_HARD_MARGIN"/> 以上にしておくこと。2026-09-01 の実測では
        ///    上限 8（＝×3.0）が 4 人の連鎖回復に押し切られ、区画 120 まで進めてしまった。
        ///    打ち切りに達するまで悪化が伸び続けるようにして初めて、粘る手が止まる。
        /// </summary>
        public const int ENRAGE_MAX_LEVEL = 16;

        /// <summary>
        /// その区画の軟限界（悪化が始まるターン数）。
        ///
        /// ⚠️ <b>下限で止めないこと。</b>止めるとそこから先は難度が上がらなくなり、
        ///    そこを生き延びた隊は事実上どこまでも進める（2026-09-01 の実測：下限 4 で
        ///    止めたところ、ソロは区画 15 で終わるのに 4 人は中央値 120 まで進んだ）。
        ///    負まで下げてよい。負なら「入った時点で既に悪化している」という意味になり、
        ///    深さに応じて悪化の初期値がそのまま上がっていく。
        /// </summary>
        public static int GetFloorTurnSoftLimit(int floor)
            => FLOOR_TURN_SOFT_LIMIT_BASE - FLOOR_TURN_SOFT_LIMIT_STEP * (GetLoop(floor) - 1);

        /// <summary>その区画の硬限界（ここまで来たら区画は失敗として打ち切る）。</summary>
        public static int GetFloorTurnHardLimit(int floor)
            => Mathf.Max(
                FLOOR_TURN_HARD_LIMIT_MIN,
                GetFloorTurnSoftLimit(floor) + FLOOR_TURN_HARD_MARGIN);

        /// <summary>その区画での経過ターンから、いまの悪化段数を出す。</summary>
        public static int GetEnrageLevel(int floorTurn, int floor)
        {
            return Mathf.Clamp(floorTurn - GetFloorTurnSoftLimit(floor), 0, ENRAGE_MAX_LEVEL);
        }

        /// <summary>悪化段数から敵ダメージの倍率を出す。</summary>
        public static float GetEnrageMultiplier(int enrageLevel)
        {
            return 1f + ENRAGE_STEP * Mathf.Max(0, enrageLevel);
        }

        // ---- 敵 ----

        /// <summary>敵 1 種の定義。</summary>
        public readonly struct EnemyDef
        {
            public readonly int BaseHp;
            public readonly int BaseAttack;
            public readonly int Score;

            public EnemyDef(int baseHp, int baseAttack, int score)
            {
                BaseHp = baseHp;
                BaseAttack = baseAttack;
                Score = score;
            }
        }

        /// <summary>
        /// 敵の定義。並びが種別番号（<see cref="GalaxyPioneerText.EnemyName"/> と対応）。
        /// ⚠️ 並べ替えないこと。種別番号はネットワークとログでそのまま流れる。
        ///
        /// 0 岩塊  … 硬い。溜めてから強打を撃つ。放っておくと一撃が重い
        /// 1 砂嵐  … 脆い。毎ターン全体攻撃。長引くほど効いてくるので先に消したい
        /// 2 苔獣  … 仲間を癒す。残すと他の敵が落ちない
        /// 3 発光菌… 脆い。隊員の攻撃力を下げる。放置すると火力が出なくなる
        /// 4 ぬし  … 決まった周期で溜め・強打・全体攻撃を回す。半分削ると周期が変わる
        /// 5 衛士  … 硬い。庇う turn は他の敵への単体攻撃を肩代わりする。狙う順が強制される
        /// 6 自壊種… 秒読みのあと全体に大ダメージ。耐えるのではなく倒し切る相手
        /// 7 反射殻… 跳ね返す turn に単体攻撃を返す。全体攻撃には返さない。殴る turn を選ぶ
        /// 8 吸奪体… 隊員のエネルギーを奪う。全体攻撃と立て直しが止まる
        ///
        /// ⚠️ 追加した 4 種は「決断の型」が既存と被らないように選んである。
        ///    HP と攻撃力だけ違う的を足しても、最善手は「こうげきを押し続ける」に
        ///    戻るだけで、選択は増えない。
        /// </summary>
        private static readonly EnemyDef[] s_Enemies =
        {
            new EnemyDef(34,  6, 70),   // 0 岩塊
            new EnemyDef(15,  7, 80),   // 1 砂嵐
            new EnemyDef(26,  5, 90),   // 2 苔獣
            new EnemyDef(14,  4, 70),   // 3 発光菌
            new EnemyDef(88,  7, 400),  // 4 未登録の生命反応（ぬし）
            new EnemyDef(46,  6, 110),  // 5 衛士
            new EnemyDef(20,  8, 100),  // 6 自壊種
            new EnemyDef(30,  6, 110),  // 7 反射殻
            new EnemyDef(22,  5, 100),  // 8 吸奪体
        };

        /// <summary>
        /// 通常区画に出てよい「役割を持つ」種別。岩塊（役割なしの埋め草）とぬしは入らない。
        ///
        /// ⚠️ ここから選ぶときは<b>種別ごとに 1 体まで</b>にすること。とくに砂嵐は毎ターン
        ///    確定で全体攻撃を撃つので、2〜3 体並ぶと 1 人あたりの被弾が想定の 2〜3 倍になり、
        ///    <see cref="GetEnemySweepAttack"/> が保っている「全体攻撃の総量は人数に比例」が
        ///    その区画だけ崩れる。自壊種も、複数並ぶと秒読みが重なって避けようがなくなる。
        /// </summary>
        private static readonly int[] s_RoleKinds =
        {
            KIND_SANDSTORM, KIND_MOSS, KIND_FUNGUS,
            KIND_GUARDIAN, KIND_BURSTER, KIND_REFLECTOR, KIND_DRAINER,
        };

        /// <summary>
        /// 1 周目の抽選箱。既存の 4 種だけで、<b>周回制にする前とまったく同じ中身</b>である。
        ///
        /// ⚠️ 埋め草を岩塊に固定しないこと。2026-09-02 にそれをやって 1 周目だけ
        ///    明確に重くなった（岩塊は最も HP が高く強打も持つ）。実測では 4 人で
        ///    殴り続けても区画 4 で止まり、1 周を抜けられなくなっていた。
        /// ⚠️ 新しい 4 種をここに入れないこと。1 周目は扱い方を教える場所なので、
        ///    反射殻や自壊種にいきなり出会わせない。
        /// </summary>
        private static readonly int[] s_FirstLoopPool =
        {
            KIND_ROCK, KIND_SANDSTORM, KIND_MOSS, KIND_FUNGUS,
        };

        /// <summary>2 周目以降の抽選箱。岩塊（埋め草）と役割持ち 7 種。</summary>
        private static readonly int[] s_LaterLoopPool =
        {
            KIND_ROCK,
            KIND_SANDSTORM, KIND_MOSS, KIND_FUNGUS,
            KIND_GUARDIAN, KIND_BURSTER, KIND_REFLECTOR, KIND_DRAINER,
        };

        /// <summary>種別の数。</summary>
        public static int EnemyKindCount => s_Enemies.Length;

        /// <summary>種別番号が範囲内か。受信したデータをそのまま添字に使わないための番人。</summary>
        public static bool IsValidEnemyKind(int kind) => kind >= 0 && kind < s_Enemies.Length;

        /// <summary>その種別の加点。範囲外は 0。</summary>
        public static int GetEnemyScore(int kind) => IsValidEnemyKind(kind) ? s_Enemies[kind].Score : 0;

        /// <summary>
        /// 区画ごとの敵の数。最後の区画は「ぬし」1 体。
        ///
        /// ⚠️ 人数でも増減させること。敵は 1 体につき 1 回殴るので、数を据え置くと
        ///    ソロだけ毎ターン全部の攻撃を 1 人で受けることになる
        ///    （2026-08-31 の実測：ソロは 3 区画目で 50% が全滅していた）。
        ///    HP と攻撃力の倍率だけでは、この「殴られる回数」の差は埋まらない。
        /// ⚠️ <see cref="MAX_ENEMIES"/> を超えないこと。画面の行数がそれで決まっている。
        /// </summary>
        public static int GetEnemyCount(int floor, int partySize)
        {
            if (IsBossFloor(floor)) return 1;

            // ⚠️ 周の中での位置で決めること。区画番号そのままだと 2 周目以降が
            //    すべて「3 体」に張り付き、周の起伏（1 体から始まって増えていく）が消える。
            int baseCount = GetFloorInLoop(floor) switch
            {
                1 => 1,
                2 => 2,
                3 => 3,
                _ => 3,
            };

            float partyScale = 0.6f + 0.2f * Mathf.Clamp(partySize, 1, MAX_MEMBERS);
            return Mathf.Clamp(Mathf.RoundToInt(baseCount * partyScale), 1, MAX_ENEMIES);
        }

        /// <summary>
        /// 人数によるこの区画の「1 体あたりの重み」。
        ///
        /// 狙いは <b>総量を人数に比例させる</b>ことの 1 点だけである。
        ///   隊の火力       … 人数に比例する
        ///   敵の総 HP      … 体数 × 1体のHP。これを人数に比例させると、掃討にかかるターンが人数によらず一定になる
        ///   敵の総ダメージ … 体数 × 1体の攻撃力。これも人数に比例させると、1 人あたりの被弾が一定になる
        ///
        /// ⚠️ 体数と倍率を別々に人数で増やさないこと。二重に掛かって、人数が多いほど
        ///    一方的に不利（または有利）になる。2026-08-31 の実測では、
        ///    体数だけ増やしたときソロ 94% / 4人 46%、倍率だけ増やしたときソロ 0% と、
        ///    どちらも壊れた。体数から逆算して 1 体あたりを決めるのが正しい。
        /// </summary>
        private static float GetPartyLoadScale(int floor, int partySize)
        {
            int soloCount = GetEnemyCount(floor, 1);
            int nowCount = GetEnemyCount(floor, partySize);
            if (nowCount <= 0 || soloCount <= 0) return 1f;

            return Mathf.Max(1f, partySize * soloCount / (float)nowCount);
        }

        /// <summary>その区画・その人数での敵の HP。</summary>
        public static int GetEnemyHp(int kind, int floor, int partySize)
        {
            if (!IsValidEnemyKind(kind)) return 1;

            float floorScale = 1f + FLOOR_HP_STEP * Mathf.Max(0, floor - 1);
            float partyScale = GetPartyLoadScale(floor, partySize);
            return Mathf.Max(1, Mathf.RoundToInt(s_Enemies[kind].BaseHp * floorScale * partyScale));
        }

        /// <summary>
        /// その区画・その人数での敵の攻撃力。
        /// ⚠️ 攻撃側の傾きは HP より緩くしてある（<see cref="PARTY_ATTACK_SOFTEN"/>）。
        ///    協力プレイを「同じ難度でわずかに安全」に寄せるための差である。
        /// </summary>
        public static int GetEnemyAttack(int kind, int floor, int partySize)
        {
            if (!IsValidEnemyKind(kind)) return 1;

            float floorScale = 1f + FLOOR_ATTACK_STEP * Mathf.Max(0, floor - 1);
            float partyScale = 1f + PARTY_ATTACK_SOFTEN * (GetPartyLoadScale(floor, partySize) - 1f);
            return Mathf.Max(1, Mathf.RoundToInt(s_Enemies[kind].BaseAttack * floorScale * partyScale));
        }

        /// <summary>
        /// その区画・その人数での、全体攻撃に使う攻撃力。
        ///
        /// ⚠️ 全体攻撃だけは人数で割り増してはいけない。単体攻撃は生存者の 1 人へ飛ぶので
        ///    人数が増えるほど 1 人あたりの被弾が薄まるが、全体攻撃は<b>全員に等しく当たる</b>ため
        ///    薄まらない。同じ倍率を掛けると、4 人のときだけ被弾が人数倍になる
        ///    （2026-08-31 の実測：同じ方策でソロ 96% / 4 人 44% しか最終区画へ到達しなかった）。
        ///    体数の比で割り戻して、1 人あたりの合計を人数によらず一定にする。
        /// </summary>
        public static int GetEnemySweepAttack(int kind, int floor, int partySize)
        {
            if (!IsValidEnemyKind(kind)) return 1;

            int soloCount = GetEnemyCount(floor, 1);
            int nowCount = GetEnemyCount(floor, partySize);
            float countRatio = nowCount > 0 ? soloCount / (float)nowCount : 1f;

            float floorScale = 1f + FLOOR_ATTACK_STEP * Mathf.Max(0, floor - 1);
            return Mathf.Max(1, Mathf.RoundToInt(s_Enemies[kind].BaseAttack * floorScale * countRatio));
        }

        /// <summary>区画が 1 つ進むごとに敵の HP へ掛かる増分。</summary>
        public const float FLOOR_HP_STEP = 0.28f;

        /// <summary>区画が 1 つ進むごとに敵の攻撃力へ掛かる増分。</summary>
        public const float FLOOR_ATTACK_STEP = 0.22f;

        /// <summary>人数ぶんの攻撃力の割り増しをどれだけ緩めるか（1 で緩めない）。</summary>
        public const float PARTY_ATTACK_SOFTEN = 0.85f;

        // ---- 周回の成長と傾向適応（2026-09-03。強化を無限にしたぶん、敵も伸ばす） ----
        //
        // ⚠️ 2026-09-01 の「数値で難度を作らない」は、強化が 2 段上限だったときの結論である。
        //    上限を外した隊は 階級 × 段数 で区画の<b>二次</b>で伸びるので、敵が一次のままだと
        //    単純な打ち方でも区画 5,000 まで死ななくなる（2026-09-03 の実測：ソロ 4,935〜5,080、
        //    4 人は 2 万手で区画 1,564〜1,587 でも終わらず）。
        //    ここでは「周ごとに一定率」を区画ごとの一次式に<b>掛けて</b>、敵も二次で追わせる。
        //    軟限界の縮み（FLOOR_TURN_SOFT_LIMIT_STEP）は据え置きで、終わりを作るのは相変わらずそちら。
        // ⚠️ 傾向適応は「区画ごと」ではなく「周ごと」に寄せること（ユーザー要件は「徐々に」）。
        //    区画ごとに寄せると、札 1 枚の偏りで敵が跳ねて、何が原因か画面から読めなくなる。

        /// <summary>1 周進むごとに敵の HP と攻撃力へ掛かる増分。区画ごとの一次式に掛ける。</summary>
        public const float LOOP_GROWTH_STEP = 0.10f;

        /// <summary>周回の成長の倍率。1 周目は 1。</summary>
        public static float GetLoopGrowthMultiplier(int floor)
            => 1f + LOOP_GROWTH_STEP * (GetLoop(floor) - 1);

        /// <summary>周ごとに配る適応の段数。硬化と毒性に、その周の傾向で振り分ける。</summary>
        public const int ADAPT_LEVELS_PER_LOOP = 2;

        /// <summary>外殻硬化 1 段あたりの敵 HP の増分。攻撃寄りの隊に対して積む。</summary>
        public const float ADAPT_HARDENING_STEP = 0.10f;

        /// <summary>毒性強化 1 段あたりの敵攻撃力の増分。粘り寄りの隊に対して積む。</summary>
        public const float ADAPT_TOXICITY_STEP = 0.08f;

        /// <summary>
        /// 「偏っている」と見なす攻撃寄りの割合。これ以上なら全段を硬化へ、
        /// (1 − これ) 以下なら全段を毒性へ、あいだなら折半する。
        /// </summary>
        public const float ADAPT_BIAS_THRESHOLD = 0.62f;

        /// <summary>
        /// 強化の札 1 枚を、コマンド何回ぶんの重みで数えるか。
        /// 札は 1 区画に 1 枚、コマンドは 1 区画に 5〜6 回なので、同じ 1 では札が埋もれる。
        /// </summary>
        public const int ADAPT_PICK_WEIGHT = 4;

        /// <summary>外殻硬化の倍率。</summary>
        public static float GetHardeningMultiplier(int level)
            => 1f + ADAPT_HARDENING_STEP * Mathf.Max(0, level);

        /// <summary>毒性強化の倍率。</summary>
        public static float GetToxicityMultiplier(int level)
            => 1f + ADAPT_TOXICITY_STEP * Mathf.Max(0, level);

        /// <summary>
        /// 人数の重みを掛けた素の HP に、周回の成長と外殻硬化を掛ける。
        /// ⚠️ <see cref="GetEnemyHp"/> の中に入れないこと。人数の釣り合いを見るテストが
        ///    素の値を使っており、周回や適応が混ざると人数の比較にならない。
        /// </summary>
        public static int ScaleEnemyHp(int baseHp, int floor, int hardening)
            => Mathf.Max(1, Mathf.RoundToInt(
                baseHp * GetLoopGrowthMultiplier(floor) * GetHardeningMultiplier(hardening)));

        /// <summary>人数の重みを掛けた素の攻撃力に、周回の成長と毒性強化を掛ける。</summary>
        public static int ScaleEnemyAttack(int baseAttack, int floor, int toxicity)
            => Mathf.Max(1, Mathf.RoundToInt(
                baseAttack * GetLoopGrowthMultiplier(floor) * GetToxicityMultiplier(toxicity)));

        /// <summary>攻撃寄りの札か（こうげき・掃討波・固定）。</summary>
        public static bool IsOffensiveUpgrade(PioneerUpgrade upgrade)
            => upgrade == PioneerUpgrade.Attack
            || upgrade == PioneerUpgrade.SkillPower
            || upgrade == PioneerUpgrade.SteadyAim;

        /// <summary>
        /// 粘り寄りの札か（最大 HP・ほきゅう・区画の回復・吸収・強打半減）。
        /// EN 系 3 種と弱体無効は攻めにも粘りにも使えるので、どちらにも数えない。
        /// </summary>
        public static bool IsSustainUpgrade(PioneerUpgrade upgrade)
            => upgrade == PioneerUpgrade.MaxHp
            || upgrade == PioneerUpgrade.RestHeal
            || upgrade == PioneerUpgrade.FloorClearHeal
            || upgrade == PioneerUpgrade.LifeSteal
            || upgrade == PioneerUpgrade.HeavyGuard;

        /// <summary>
        /// その周の重みから、配る段数を硬化と毒性に振り分ける。
        /// 重みが無い周（全部 EN 系の札で、コマンドも無かった）は折半。
        /// </summary>
        public static void SplitAdaptation(
            int offenseWeight, int sustainWeight, out int hardening, out int toxicity)
        {
            int total = offenseWeight + sustainWeight;
            float share = total > 0 ? offenseWeight / (float)total : 0.5f;

            if (share >= ADAPT_BIAS_THRESHOLD)
            {
                hardening = ADAPT_LEVELS_PER_LOOP;
                toxicity = 0;
            }
            else if (share <= 1f - ADAPT_BIAS_THRESHOLD)
            {
                hardening = 0;
                toxicity = ADAPT_LEVELS_PER_LOOP;
            }
            else
            {
                hardening = ADAPT_LEVELS_PER_LOOP / 2;
                toxicity = ADAPT_LEVELS_PER_LOOP - hardening;
            }
        }

        /// <summary>
        /// その区画に出る敵の種別を決める。
        ///
        /// ⚠️ 種別を完全な無作為にしないこと。「回復役だけ 3 体」「弱体役だけ 3 体」のような
        ///    遊びにならない編成が出る。区画ごとに「必ず入れる 1 体」を決め、残りだけ振る。
        /// </summary>
        public static int[] BuildEncounterKinds(int floor, int partySize, System.Random rng)
        {
            if (IsBossFloor(floor)) return new[] { BOSS_KIND };

            int count = GetEnemyCount(floor, partySize);
            int loop = GetLoop(floor);
            var kinds = new int[count];

            // ⚠️ 1 周目だけは並びを固定すること。岩塊 → 砂嵐 → 苔獣 → 発光菌 と
            //    扱い方を 1 つずつ教える順番で、ここを無作為にすると、初めての人が
            //    何も学べないまま反射殻や自壊種に出会って終わる。
            // ⚠️ 逆に 2 周目以降も固定したままにしないこと。出る順番が毎回同じだと、
            //    覚えた手順がそのまま通り、8 種類に増やした意味が消える。
            int feature = loop == 1
                ? GetFloorInLoop(floor) switch
                {
                    1 => KIND_ROCK,      // 岩塊：溜めと強打を覚える
                    2 => KIND_SANDSTORM, // 砂嵐：先に消すべき相手を覚える
                    3 => KIND_MOSS,      // 苔獣：回復役を覚える
                    _ => KIND_FUNGUS,    // 発光菌：弱体を覚える
                }
                : s_RoleKinds[rng.Next(0, s_RoleKinds.Length)];

            kinds[0] = feature;

            // 役割持ちは種別ごとに 1 体まで（理由は s_RoleKinds の注記）。
            // あぶれた枠は岩塊（役割を持たない硬いだけの相手）で埋める。
            var used = new System.Collections.Generic.HashSet<int>();
            int roleCount = 0;

            if (feature != KIND_ROCK) { used.Add(feature); roleCount = 1; }

            // ⚠️ 1 周目は抽選箱も上限も、周回制にする前と同じにしてあること。
            //    ここを絞ると 1 周目だけ埋め草が岩塊に寄り、教える場所が一番重くなる。
            int[] pool = loop == 1 ? s_FirstLoopPool : s_LaterLoopPool;
            int maxRoles = loop == 1 ? MAX_ENEMIES : GetMaxRoleEnemies(loop);

            for (int i = 1; i < count; i++)
            {
                int kind = pool[rng.Next(0, pool.Length)];

                // 岩塊は何体並んでも壊れないので、重複を許すのはここだけ。
                // 役割持ちは、重複したときと枠を使い切ったときに岩塊へ落とす。
                if (kind == KIND_ROCK || roleCount >= maxRoles || !used.Add(kind))
                {
                    kinds[i] = KIND_ROCK;
                    continue;
                }

                kinds[i] = kind;
                roleCount++;
            }
            return kinds;
        }

        /// <summary>
        /// その周で 1 区画に入れてよい「役割持ち」の数。
        ///
        /// ⚠️ 周回で濃くすること。役割持ちが常に 1 体だと、深く潜っても
        ///    やることが変わらない。ただし <see cref="MAX_ENEMIES"/> を超えないこと
        ///    （画面の行数がそれで決まっている）。
        ///
        /// ⚠️ 「2 周目の上限が 1 周目（上限なし＝3）より低いので密度が下がる」は<b>誤り</b>。
        ///    抽選箱が 4 種から 8 種へ増えるぶんで相殺され、実測の 1 区画あたりの役割数は
        ///    1 周 1.83 → 2 周 1.93 → 3 周 2.38 → 以降 2.40 と単調に増える
        ///    （2026-09-02・4 人・敵 3 体の区画・各 2000 回）。上限 2 がしているのは、
        ///    <b>2 周目を新種の顔見せとして緩やかにする</b>ことである。
        ///    この窪みを直そうとして上限を外すと、2 周目がいきなり 2.4 に跳ねる。
        /// </summary>
        public static int GetMaxRoleEnemies(int loop)
            => Mathf.Clamp(2 + (Mathf.Max(1, loop) - 1) / 2, 1, MAX_ENEMIES);

        // ------------------------------------------------------------------
        // 強化（区画クリアごとに 1 つ選ぶ）
        // ------------------------------------------------------------------
        //
        // ⚠️ 強化は<b>隊員ごと</b>に積む（2026-09-02 のユーザー判断）。狙いは
        //    「覚えた一本道を無効にすること」で、毎回違う隊員になれば、実測で踏破率 100% を
        //    出した「HP が最大の 60% を切ったら補給する」のような単一解が固定化しない。
        //
        // ⚠️ 強化で<b>敵</b>を触らないこと。難度は敵の数値ではなく「区画に居座れる時間」
        //    （FLOOR_TURN_SOFT_LIMIT_STEP）で作ってある。強化に合わせて敵を強くすると、
        //    2026-09-01 に潰した「複利は余裕に二乗で効く」がこちら側から再発する。
        //
        // ⚠️ 火力の強化と粘りの強化は、深く潜るほど価値が逆を向く。これは事故ではなく
        //    この作りの中心である。粘る手はターンを食い、軟限界が縮む深さでは自分の首を
        //    絞めるので、深く潜るほど「早く倒し切る」側に寄る。ここを崩さないこと。

        /// <summary>1 回に提示する強化の数。</summary>
        public const int UPGRADE_CHOICE_COUNT = 3;

        /// <summary>強化の種別の数（<see cref="PioneerUpgrade"/> の <c>None</c> を除く）。</summary>
        public const int UPGRADE_KIND_COUNT = 12;

        /// <summary>その値が強化の種別として正しいか。</summary>
        public static bool IsValidUpgrade(int upgrade)
            => upgrade >= 0 && upgrade < UPGRADE_KIND_COUNT;

        /// <summary>
        /// 上限なしを表す段数。<see cref="GetUpgradeMaxStacks"/> がこれを返す種別は、
        /// 何段でも重ねられる。
        /// ⚠️ 比較は必ず「<c>段数 &lt; 上限</c>」の形で書くこと。<c>上限 - 段数</c> のような
        ///    引き算は int.MaxValue で溢れる。
        /// </summary>
        public const int UPGRADE_STACKS_UNLIMITED = int.MaxValue;

        /// <summary>その強化が何段でも重ねられるか。</summary>
        public static bool IsUpgradeUnlimited(PioneerUpgrade upgrade)
            => GetUpgradeMaxStacks(upgrade) == UPGRADE_STACKS_UNLIMITED;

        /// <summary>
        /// その強化を何段まで重ねられるか。
        ///
        /// 数値で伸びる 6 種（攻撃・最大 HP・全体攻撃・補給・区画の回復・吸収）は
        /// <b>上限なし</b>（2026-09-03 のユーザー判断で、それまでの 2 段上限を外した）。
        /// 伸びは 1 段ごとの<b>足し算</b>（+20% ずつ）で、掛け算では重ねない。
        /// ⚠️ 上限を外したぶん、深く潜るほど「粘る手」が強くなることは承知のうえの判断である
        ///    （2026-09-01 の実測では、HP と攻撃の両方に掛かる伸びは余裕に二乗で効いた）。
        ///    難度を戻したくなったら、敵を強くするのではなく、ここへ上限を戻すこと。
        /// ⚠️ 回復系は最大 HP で頭打ちになるので、区画の回復は 4 段目以降、吸収も高段では
        ///    効きが伸びない。提示から外す仕組みは持たない（何段でも取れるのが仕様）。
        /// ⚠️ 効果が「有る・無い」の 2 択のもの（振れ幅なし・弱体無効・強打半減・
        ///    区画開始時に満タン）は必ず 1 段のままにすること。2 段目に意味が無いので、
        ///    提示枠を潰すだけの外れ選択肢になる。しゃへいの EN と EN 上限は数値だが、
        ///    「いま 2 段のもの」を無限にするという指示の外なので 1 段のまま。
        /// </summary>
        public static int GetUpgradeMaxStacks(PioneerUpgrade upgrade)
        {
            return upgrade switch
            {
                PioneerUpgrade.Attack => UPGRADE_STACKS_UNLIMITED,
                PioneerUpgrade.MaxHp => UPGRADE_STACKS_UNLIMITED,
                PioneerUpgrade.SkillPower => UPGRADE_STACKS_UNLIMITED,
                PioneerUpgrade.RestHeal => UPGRADE_STACKS_UNLIMITED,
                PioneerUpgrade.GuardEnergy => 1,
                PioneerUpgrade.EnergyCap => 1,
                PioneerUpgrade.FloorClearHeal => UPGRADE_STACKS_UNLIMITED,
                PioneerUpgrade.LifeSteal => UPGRADE_STACKS_UNLIMITED,
                PioneerUpgrade.SteadyAim => 1,
                PioneerUpgrade.WardWeaken => 1,
                PioneerUpgrade.HeavyGuard => 1,
                PioneerUpgrade.FullEnergyOnFloor => 1,
                _ => 0,
            };
        }

        /// <summary>1 段あたりの攻撃力の伸び。</summary>
        public const float UPGRADE_ATTACK_STEP = 0.20f;

        /// <summary>1 段あたりの最大 HP の伸び。</summary>
        public const float UPGRADE_MAX_HP_STEP = 0.25f;

        /// <summary>1 段あたりの全体攻撃の威力の伸び。</summary>
        public const float UPGRADE_SKILL_STEP = 0.25f;

        /// <summary>1 段あたりの補給の回復量の伸び。</summary>
        public const float UPGRADE_REST_STEP = 0.40f;

        /// <summary>1 段あたりのしゃへいで戻るエネルギーの増分。</summary>
        public const int UPGRADE_GUARD_ENERGY_STEP = 1;

        /// <summary>1 段あたりのエネルギー上限の増分。</summary>
        public const int UPGRADE_ENERGY_CAP_STEP = 2;

        /// <summary>1 段あたりの区画クリア回復の増分（割合そのものに足す）。</summary>
        public const float UPGRADE_FLOOR_HEAL_STEP = 0.20f;

        /// <summary>1 段あたりの吸収の割合。</summary>
        public const float UPGRADE_LIFE_STEAL_STEP = 0.20f;

        /// <summary>強打半減の倍率。</summary>
        public const float UPGRADE_HEAVY_GUARD_RATIO = 0.5f;

        /// <summary>強化を反映した攻撃力の倍率。</summary>
        public static float GetUpgradedAttackMultiplier(int stacks)
            => 1f + UPGRADE_ATTACK_STEP * Mathf.Max(0, stacks);

        /// <summary>強化を反映した最大 HP。</summary>
        public static int GetUpgradedMaxHp(int level, int stacks)
            => Mathf.Max(
                1,
                Mathf.RoundToInt(GetMaxHp(level) * (1f + UPGRADE_MAX_HP_STEP * Mathf.Max(0, stacks))));

        /// <summary>強化を反映した全体攻撃の倍率。</summary>
        public static float GetUpgradedSkillPowerRatio(int stacks)
            => SKILL_POWER_RATIO * (1f + UPGRADE_SKILL_STEP * Mathf.Max(0, stacks));

        /// <summary>強化を反映した補給の回復割合。</summary>
        public static float GetUpgradedRestHealRatio(int stacks)
            => REST_HEAL_RATIO * (1f + UPGRADE_REST_STEP * Mathf.Max(0, stacks));

        /// <summary>
        /// 強化を反映した立て直しの回復割合。
        /// ⚠️ 補給と同じ強化で伸ばすこと。画面ではどちらも「ほきゅう」1 つのコマンドなので、
        ///    片方だけ伸びると「回復量が増える」という説明が嘘になる。
        /// </summary>
        public static float GetUpgradedReviveHealRatio(int stacks)
            => REVIVE_HEAL_RATIO * (1f + UPGRADE_REST_STEP * Mathf.Max(0, stacks));

        /// <summary>強化を反映した、しゃへいで戻るエネルギー。</summary>
        public static int GetUpgradedGuardEnergyGain(int stacks)
            => 1 + UPGRADE_GUARD_ENERGY_STEP * Mathf.Max(0, stacks);

        /// <summary>
        /// 強化を反映したエネルギーの上限。
        /// ⚠️ <see cref="ENERGY_MAX"/> を直に使っている場所を残さないこと。1 か所でも
        ///    残ると、そこだけ上限 4 で頭打ちになり、上げた意味が黙って消える。
        /// </summary>
        public static int GetUpgradedEnergyMax(int stacks)
            => ENERGY_MAX + UPGRADE_ENERGY_CAP_STEP * Mathf.Max(0, stacks);

        /// <summary>強化を反映した区画クリア時の回復割合。</summary>
        public static float GetUpgradedFloorClearHealRatio(int stacks)
            => FLOOR_CLEAR_HEAL_RATIO + UPGRADE_FLOOR_HEAL_STEP * Mathf.Max(0, stacks);

        /// <summary>強化を反映した吸収の割合。</summary>
        public static float GetUpgradedLifeStealRatio(int stacks)
            => UPGRADE_LIFE_STEAL_STEP * Mathf.Max(0, stacks);

        /// <summary>その階級での最大 HP。</summary>
        public static int GetMaxHp(int level)
            => MEMBER_BASE_MAX_HP + MEMBER_MAX_HP_PER_LEVEL * Mathf.Max(0, level - 1);

        /// <summary>その階級での攻撃力（弱体は含まない）。</summary>
        public static int GetAttack(int level)
            => MEMBER_BASE_ATTACK + MEMBER_ATTACK_PER_LEVEL * Mathf.Max(0, level - 1);

        /// <summary>そのコマンドが選ぶ対象の種類。</summary>
        public static PioneerTargetKind GetTargetKind(PioneerCommand command)
        {
            return command switch
            {
                PioneerCommand.Attack => PioneerTargetKind.Enemy,
                PioneerCommand.Rest => PioneerTargetKind.Member,
                _ => PioneerTargetKind.None,
            };
        }
    }
}
