using System;
using System.Collections.Generic;
using System.Text;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.NPC;
using SpaceCasino.UI;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.House
{
    /// <summary>
    /// 「銀河開拓記」の画面。コードで組み立てる（<see cref="GiftPanelCtrl"/> と同じ作り）。
    ///
    /// 画面の土台は <see cref="HouseMiniGameScreenCanvas"/>（同じ GameObject に付いている）。
    /// UI Camera の ScreenSpaceCamera キャンバスに描き、筐体のディスプレイ
    /// （<see cref="HouseMiniGameScreen"/>）の投影へ毎フレーム合わせる・走査線・消灯/点灯は
    /// 土台の仕事で、ここは <see cref="HouseMiniGameScreenCanvas.Content"/> の下に盤面を組むだけ。
    ///
    /// ⚠️ <b>World Space Canvas で面に直接貼らないこと。</b> 家の屋内は z = −20000 にあり、
    ///    float の精度が 2mm 刻みになって枠線と文字が波打つ。理由の詳細は
    ///    <see cref="HouseMiniGameScreen"/> の注意書き。
    ///
    /// ⚠️ 部品は開いたときに 1 度だけ作り、以後は文字と表示・非表示を差し替えるだけにすること。
    ///    状態が届くたびに作り直すと、ゲームパッドのフォーカスが毎ターン外れる。
    ///
    /// ⚠️ 文言は開いた時点の言語で 1 度だけ引く。遊んでいるあいだ ESC は終了に使うので
    ///    設定画面を開けず、言語が変わることはない。
    ///
    /// ⚠️ 敵・隊員の行はボタンにしないこと。対象選択は<b>コマンドの段を差し替える</b>方式にしてある。
    ///    行をボタンにすると、選べない時間帯（相手を選んでいないとき）にも押せる見た目が残り、
    ///    ゲームパッドのフォーカスが盤面の表示部分をさまよう。
    /// </summary>
    public sealed class GalaxyPioneerUI : MonoBehaviour
    {
        /// <summary>
        /// 前後関係。家の暗転（700）より手前には出さない。
        /// 暗転は入退室の演出なので、そちらが上に来るのが正しい。
        /// </summary>
        private const int CANVAS_SORTING_ORDER = 690;

        /// <summary>
        /// 盤面の設計寸法。部品の配置はこの寸法を基準に固定ピクセルで書いてある。
        ///
        /// ⚠️ 画面には <see cref="CONTENT_SCALE"/> 倍に拡大して置く（2026-09-03 ユーザー判断:
        ///    囲いの枠を消し、筐体のディスプレイそのものを枠にする）。寸法を広げて組み直すのではなく
        ///    拡大で埋めるのは、20 か所以上ある固定配置を触らずに済ませるため。
        ///    ここを変えると列幅・ボタン列・通達の帯まで連動する。
        /// </summary>
        private const float PANEL_WIDTH = 1180f;
        private const float PANEL_HEIGHT = 720f;

        /// <summary>盤面の上端と画面の上端のあいだ（画面ピクセル。拡大の外側）。</summary>
        private const float CONTENT_MARGIN_TOP = 24f;

        /// <summary>盤面の下端と通達の帯のあいだ（画面ピクセル。拡大の外側）。</summary>
        private const float CONTENT_GAP_ABOVE_TICKER = 14f;

        /// <summary>
        /// 盤面と通達の帯の拡大率。上の余白・帯の下の余白・盤面と帯のあいだを除いた高さに、
        /// 盤面 720 と帯 34 を積んだものが収まる倍率（≒ 1.36）。
        /// 幅は 1180 × 1.36 ≒ 1600 で 1920 に収まるので、高さだけで決めてよい。
        /// </summary>
        private const float CONTENT_SCALE =
            (HouseMiniGameScreen.REFERENCE_HEIGHT - CONTENT_MARGIN_TOP - TICKER_BOTTOM - CONTENT_GAP_ABOVE_TICKER)
            / (PANEL_HEIGHT + TICKER_HEIGHT);

        // ---- 下側の段組み（パネル下端からの高さ）----
        //
        // ⚠️ コマンド／対象の 4 つと、はじめる・参加する・もういちど・やめる・もどるは
        //    <b>別の段</b>に置くこと。同じ段に置くと、コマンドが横 1048px を占めるのに対して
        //    「やめる」が中央寄りに来るため、両方が出る戦闘中に重なって字が読めなくなる
        //    （2026-08-31 の Play Mode 実測で確認した。テキストの出力だけでは見えない）。
        private const float FOOTER_ROW_Y = 24f;
        private const float COMMAND_ROW_Y = 100f;
        private const float BUTTON_HEIGHT = 62f;
        private const float NOTICE_BOTTOM = 174f;

        private const float COMMAND_BUTTON_WIDTH = 250f;
        private const float COMMAND_BUTTON_SPACING = 16f;

        /// <summary>コマンド／対象の段に並べられる数。</summary>
        private const int ACTION_SLOT_COUNT = 4;

        // ---- アーケード調の配色 ----
        //
        // ⚠️ RetroUiFactory の琥珀一色（メニューの配色）とは意図的に変えてある。ここは
        //    筐体のブラウン管に映る「別のゲーム」なので、メニューと同じ色だと画面が地続きに見える。
        //    敵＝赤・味方＝シアン・点＝黄、という 80 年代の配色に寄せている。
        /// <summary>
        /// 画面の地。
        /// ⚠️ 完全には塗り潰さないこと。筐体のガラス（<c>M_Screen</c>）に入れた発光を
        ///    ここから透かすことで、画面全体が「電源の入ったブラウン管」に見える。
        ///    不透明にすると、ガラスの発光が一切見えなくなる。
        /// </summary>
        private static readonly Color ScreenBg = HouseArcadePalette.ScreenBg;

        /// <summary>画面の地明かり（管の内側からの光）。中央だけがこの色でほんのり明るい。</summary>
        private static readonly Color ScreenGlow = HouseArcadePalette.ScreenGlow;

        // ---- 背景（Sandria のパララックス。Assets/Textures/House/GalaxyPioneer/Sandria） ----

        /// <summary>
        /// 背景の上に重ねる暗幕。素材は夕焼けの砂漠で明るいので、これが無いとシアンと黄の
        /// 文字が沈む。青みの強い暗幕で「夜のサンドリア」に寄せ、管の蛍光とも馴染ませる。
        ///
        /// ⚠️ 盤面の下に別の黒を敷かず、この 1 枚で読ませる。囲いの枠を消したので、盤面だけ
        ///    暗くすると暗さの段差がそのまま枠に見える。以前の「暗幕 0.68 ＋ 盤面の黒 0.45」
        ///    （合成で約 0.82）とほぼ同じ濃さをここに畳んである。2026-09-03 の Play 検証で、
        ///    0.62 ＋ 0.35 では TextDim の見出し（「区画の障害 硬化 Lv3」）が柱の絵に沈んだ。
        /// </summary>
        private static readonly Color BackgroundShade = new Color(0.02f, 0.03f, 0.08f, 0.80f);

        /// <summary>ぬしの区画で暗幕が帯びる赤み。</summary>
        private static readonly Color BackgroundShadeBoss = new Color(0.12f, 0.02f, 0.03f, 0.84f);

        /// <summary>
        /// 常時の流れ。最前層が 1 秒に進む UV。素材は 320px 幅なので約 1.3px/秒。
        /// ⚠️ 速くしないこと。戦闘中に景色が走ると「移動中」に見えて、ターン制と食い違う。
        /// </summary>
        private const float BG_DRIFT_UV_PER_SECOND = 0.004f;

        /// <summary>区画を 1 つ進んだときに流す UV（最前層）。半画面ぶん。</summary>
        private const float BG_ADVANCE_UV = 0.5f;

        /// <summary>区画を進む流れが収まる時定数（秒）。</summary>
        private const float BG_ADVANCE_TAU = 0.45f;

        /// <summary>
        /// 層の視差の指数。0（最奥）〜1（最前）を t として t^指数 を係数にする。
        /// 1 より大きくして、空と太陽をほとんど動かさない。
        /// </summary>
        private const float BG_PARALLAX_POWER = 1.6f;
        // 配色の実体は HouseArcadePalette（メニューと共用）。ここは短い別名。
        private static readonly Color FrameCyan = HouseArcadePalette.FrameCyan;
        private static readonly Color TextMain = HouseArcadePalette.TextMain;
        private static readonly Color TextDim = HouseArcadePalette.TextDim;
        private static readonly Color ScoreYellow = HouseArcadePalette.ScoreYellow;
        private static readonly Color EnemyRed = HouseArcadePalette.EnemyRed;
        private static readonly Color AllyCyan = HouseArcadePalette.AllyCyan;
        private static readonly Color EnergyGreen = HouseArcadePalette.EnergyGreen;
        private static readonly Color WarnOrange = HouseArcadePalette.WarnOrange;

        /// <summary>棒の消えている目盛りの色。塗り色を薄くして作る。</summary>
        private static Color Dimmed(Color c) => new Color(c.r, c.g, c.b, 0.16f);

        // ---- 上からの段組み（パネル上端からの距離）----
        private const float SCORE_ROW_TOP = 18f;
        private const float SECTOR_ROW_TOP = 66f;
        private const float FLAVOR_TOP = 98f;
        private const float BOARD_HEADER_TOP = 132f;
        private const float BOARD_TOP = 158f;
        // ⚠️ ログと重なるかを見るときは「行の枠の下端」ではなく**実際に描画される文字の下端**で測ること。
        //    行の枠（Root）は RectTransform だけの空オブジェクトで Mask を持たず、子をクリップしない。
        //    最終行の枠の下端は 158 + 2*54 + 50 = 316 だが、2 段目の文字は枠から 2px はみ出すので
        //    実際の下端は 158 + 2*54 + 52 = 318。ログ（330）まで 12px 空いている。
        private const float ENEMY_ROW_STEP = 54f;

        // ⚠️ 最下段の隊員行の下端が LOG_TOP に届かないこと。
        //    158 + 3*42 + 38 = 322 で、ログ（330）の上に 8px の余白が残る。
        private const float MEMBER_ROW_STEP = 42f;
        // ⚠️ ログの下端が NOTICE_BOTTOM(174) より下へ降りないこと（案内文と重なる）。
        //    720 − 330 − 180 = 210 で、案内文の上に収まる。高さを詰めると行が枠から溢れる。
        private const float LOG_TOP = 330f;
        private const float LOG_HEIGHT = 180f;

        // ---- 盤面の左右の列 ----
        private const float COLUMN_INSET = 30f;
        private const float COLUMN_GAP = 40f;
        private const float COLUMN_WIDTH = (PANEL_WIDTH - COLUMN_INSET * 2f - COLUMN_GAP) * 0.5f;

        // ---- 行の中の並び ----
        //
        // ⚠️ <b>名前は列いっぱいの幅を与え、棒と数値は次の段へ落とすこと。</b>
        //    固定幅の欄に名前と棒を横並びにすると、長い訳語で名前が棒の上へはみ出す。
        //    実際に踏んだ例: 敵の既定名「Незарегистрированный биосигнал」(RU・29文字) と
        //    「Unregistered Lifesign」(EN)、隊員の Steam 表示名（長さの保証が無い）＋階級＋弱体。
        //    TMP の既定は折り返しも切り詰めもしないので、そのまま右へ突き抜ける。
        //    保険として <see cref="ClampToBox"/> で折り返しを切り、はみ出しは切り詰める。
        private const float BAR_HEIGHT = 16f;
        private const float BAR_SEGMENT_SPACING = 3f;
        private const int HP_SEGMENTS = 12;

        // ⚠️ <see cref="ClampToBox"/> を掛けた欄は、<b>箱の高さを文字サイズの 1.5 倍以上にすること。</b>
        //    TMP の Truncate は縦にも効くので、行の高さに満たない箱に入れた文字は
        //    はみ出すのではなく**丸ごと消える**（2026-09-02 の Play Mode で隊員名が消えた）。

        // 敵の行（2 段。名前は列いっぱい、棒と数値と予告が下の段）
        private const float ENEMY_NAME_SIZE = 18f;   // 28px の箱に対して 1.55 倍（規則は 1.5 倍以上）
        private const float ENEMY_NAME_HEIGHT = 28f;
        private const float ENEMY_LINE2_TOP = 28f;
        private const float ENEMY_LINE2_SIZE = 16f;
        private const float ENEMY_LINE2_HEIGHT = 24f;
        private const float ENEMY_BAR_WIDTH = 150f;
        private const float ENEMY_VALUE_WIDTH = 100f;

        // 隊員の行（1 段。名前を広く取り、そのあとに棒と数値を並べる）
        private const float MEMBER_NAME_SIZE = 19f;
        private const float MEMBER_NAME_WIDTH = 250f;
        private const float MEMBER_NAME_HEIGHT = 30f;
        private const float MEMBER_VALUE_SIZE = 16f;
        private const float MEMBER_VALUE_HEIGHT = 26f;
        // 250 + 6 + 60 + 6 + 130 + 6 + 82 = 540 = COLUMN_WIDTH ちょうど
        private const float MEMBER_ENERGY_WIDTH = 60f;
        private const float MEMBER_HP_WIDTH = 130f;
        private const float MEMBER_VALUE_WIDTH = 82f;

        // ---- OAS 通達のティッカー（画面の下端。盤面の外側）----
        //
        // 盤面と同じ CONTENT_SCALE で拡大して、盤面の真下・画面の下端近くに流す。
        // 幅を盤面と同じにしておくと、拡大後も帯の両端が盤面の両端とそろう。
        private const float TICKER_WIDTH = PANEL_WIDTH;
        private const float TICKER_HEIGHT = 34f;
        /// <summary>帯の下端と画面の下端のあいだ（画面ピクセル。拡大の外側）。</summary>
        private const float TICKER_BOTTOM = 20f;
        private const float TICKER_FONT_SIZE = 20f;
        /// <summary>流れる速さ（盤面ピクセル／秒。画面では CONTENT_SCALE 倍。文字も同じ倍率なので、1 秒に流れる文字数は変わらない）。</summary>
        private const float TICKER_SPEED = 120f;

        // ---- 検閲の痕跡 ----
        //
        // 捕獲した宇宙人の累計（NpcDataRegistry.TotalCaptureCount）で段を決める。
        // ⚠️ 物語の「気づきの段階」は未実装なので、その代用として捕獲数を直接見る。
        //    段階システムが入ったらそちらへ差し替えること（Docs/Story_Setting.md §6）。
        private const int CENSOR_TIER1_CAPTURES = 1;   // 通達に [削除済] が混ざる
        private const int CENSOR_TIER2_CAPTURES = 3;   // ぬしの名前が一瞬だけ化ける
        private const int CENSOR_TIER3_CAPTURES = 6;   // 結果に「一部修正」が添えられる

        /// <summary>化ける間隔（秒）。この範囲で毎回引き直す。</summary>
        private const float REVEAL_INTERVAL_MIN = 4f;
        private const float REVEAL_INTERVAL_MAX = 9f;
        /// <summary>化けている時間（秒）。読める寸前で戻す。</summary>
        private const float REVEAL_HOLD_SECONDS = 0.09f;

        private GalaxyPioneerGame m_Game;
        private LocalizationLanguage m_Language;
        private TMP_FontAsset m_Font;

        // ---- 表示先 ----

        /// <summary>
        /// 画面の土台（同じ GameObject に付いている）。投影合わせ・走査線・消灯/点灯はこちらが持つ。
        /// 部品は <see cref="HouseMiniGameScreenCanvas.Content"/> の下に組む。
        /// </summary>
        private HouseMiniGameScreenCanvas m_Screen;

        // ---- 部品 ----

        private TMP_Text m_OperatorText;    // 点滅する操縦者番号（1UP の代わり）
        private TMP_Text m_ScoreText;       // いまの点（功績点）
        private TMP_Text m_HiScoreText;     // セーブに残っている最高点
        private TMP_Text m_StatusText;      // 区画・ターン
        private TMP_Text m_FlavorText;      // 開拓記録の一行
        private TMP_Text m_LogText;
        private TMP_Text m_NoticeText;      // 待機文・観戦・対象選択の案内
        private TMP_Text m_TickerText;      // OAS 通達

        /// <summary>ティッカーに流す文。開いたときに 1 度組む。</summary>
        private readonly List<string> m_TickerLines = new();
        private int m_TickerIndex;

        /// <summary>検閲の段（0〜3）。開いたときに 1 度決める。</summary>
        private int m_CensorTier;

        /// <summary>捕獲済みの種族名（自分の言語）。ぬしの名前を化けさせるのに使う。</summary>
        private readonly List<string> m_CapturedSpeciesNames = new();

        /// <summary>記録の一行の本来の文。化けたあとに戻す先。</summary>
        private string m_FlavorTrueText = string.Empty;

        /// <summary>記録の一行が「未登録の生命反応」の記録か（化けさせてよいか）。</summary>
        private bool m_FlavorIsBossLog;

        /// <summary>敵 1 体ぶんの行。棒は Image で組むので、文字と部品を分けて持つ。</summary>
        private sealed class EnemyRowView
        {
            public RectTransform Root;
            public TMP_Text Name;
            public RetroSegmentBar Bar;
            public TMP_Text Value;
            public TMP_Text Intent;

            /// <summary>いま出している敵の種別。-1 は出していない。</summary>
            public int Kind = -1;
            /// <summary>名前欄の本来の文。化けたあとに戻す先。</summary>
            public string TrueName = string.Empty;
            public bool Alive;
        }

        /// <summary>隊員 1 人ぶんの行。</summary>
        private sealed class MemberRowView
        {
            public RectTransform Root;
            public TMP_Text Name;
            public RetroSegmentBar Energy;
            public RetroSegmentBar Hp;
            public TMP_Text Value;
        }

        private readonly List<EnemyRowView> m_EnemyRows = new();
        private readonly List<MemberRowView> m_MemberRows = new();

        private readonly List<Button> m_CommandButtons = new();
        private readonly List<PioneerCommand> m_CommandOrder = new();

        private readonly List<Button> m_TargetButtons = new();
        private readonly List<TMP_Text> m_TargetLabels = new();

        /// <summary>進退の決断のボタン。コマンドの段と同じ場所を使い、決断中だけ出す。</summary>
        private readonly List<Button> m_DecisionButtons = new();
        private readonly List<PioneerCommand> m_DecisionOrder = new();

        /// <summary>強化の 3 択。こちらもコマンドの段と同じ場所を使う。</summary>
        private readonly List<Button> m_UpgradeButtons = new();
        private readonly List<TMP_Text> m_UpgradeLabels = new();

        /// <summary>
        /// 強化を送ってから、その結果が届くまでのあいだ立てておく錠。
        ///
        /// ⚠️ 強化だけは、送信中に届いた状態でボタンを戻してはいけない。他の人の操作でも
        ///    状態は配られるので、自分の要求がホストへ届く前に「自分は未選択」の状態が
        ///    返ってくる。戻すと 2 枚目を押せてしまい、<b>先に届いた方</b>が採用されるため、
        ///    最後に押した札とは違う札が永久に積まれる（コマンドと違って選び直せない）。
        /// ⚠️ 錠は「自分のコマンドが状態に載った」か「段階が変わった」で外すこと。
        /// ⚠️ 錠の逃げ道に <see cref="WatchSubmitAsync"/> を当てにしてはいけない。あちらは
        ///    <see cref="m_SubmitGeneration"/> で無効化される見張りで、その世代は
        ///    <b>他人の操作で配られた状態でも</b>進む。つまり、自分の要求が届く前に誰かが
        ///    動いた時点で見張りが死に、そのあと自分の要求が落ちても誰も錠を外さない
        ///    ——強化を選べないまま、卓全体がその人を待ち続ける（2026-09-02 の
        ///    レビュー 2 周目で、1 周目の修正が作った退行として見つかった）。
        ///    <see cref="WatchUpgradeAsync"/> が専用の見張りとして受け持つこと。
        /// </summary>
        private bool m_UpgradeSubmitted;

        /// <summary>
        /// 強化の錠の見張りの世代。<b>次の強化を押したときだけ</b>進む。
        /// ⚠️ <see cref="m_SubmitGeneration"/> と混ぜないこと。混ぜると、他人の操作で
        ///    配られた状態がこの見張りまで殺してしまう（上の注意書きの退行そのもの）。
        /// </summary>
        private int m_UpgradeWatchGeneration;

        /// <summary>敵の見出し。傾向適応の段数をここに添える。</summary>
        private TMP_Text m_EnemyHeaderText;

        /// <summary>背景の層（遠い順）。空なら背景なし（暗幕だけ）。</summary>
        private readonly List<RawImage> m_BackgroundLayers = new();

        /// <summary>背景の上に重ねる暗幕。ぬしの区画で赤みを帯びる。</summary>
        private Image m_BackgroundShade;

        /// <summary>
        /// 背景の流れ（最前層の UV）。
        /// ⚠️ 0〜1 に丸めないこと。層ごとに係数を掛けてから丸めるので、ここで丸めると
        ///    1 を跨いだ瞬間に奥の層だけ飛ぶ。float の精度は数時間分の値でも足りる。
        /// </summary>
        private float m_BackgroundOffset;

        /// <summary>区画を進んだときに流す残りの UV。指数的に減らして使い切る。</summary>
        private float m_BackgroundAdvanceLeft;

        /// <summary>直前に描いた区画。走行中でなければ 0。区画が進んだことを見るため。</summary>
        private int m_LastRenderedFloor;

        private bool m_BossShade;

        /// <summary>対象の段のボタンが、いまどの番号を指しているか。-1 は未使用。</summary>
        private readonly List<int> m_TargetIndices = new();

        private Button m_BackButton;
        private Button m_StartButton;
        private Button m_JoinButton;
        private Button m_PlayAgainButton;
        private Button m_QuitButton;
        private HouseMiniGameAudio m_Audio;
        private readonly GalaxyPioneerSoundCues m_SoundCues = new();

        /// <summary>セーブに残っている最高点。開いたときに 1 度だけ読む。</summary>
        private int m_BestScore;

        private TMP_Text m_ResultTitleText;
        private TMP_Text m_ResultScoreText;
        private TMP_Text m_ResultVerdictText;   // OAS 評価（＋検閲の一部修正）
        private TMP_Text m_ResultTrophyText;

        /// <summary>結果画面で出す文言。届いたら結果が消えるまで出し続ける。</summary>
        private string m_OutcomeLine = string.Empty;

        /// <summary>
        /// 対象を選んでいる最中のコマンド。<see cref="PioneerCommand.None"/> なら選んでいない。
        /// ⚠️ ここはクライアント側だけの状態で、決めるまでネットワークへ何も出さない。
        /// </summary>
        private PioneerCommand m_PendingCommand = PioneerCommand.None;

        private GalaxyPioneerState m_State;
        private bool m_HasState;

        private readonly StringBuilder m_Builder = new();

        /// <summary>
        /// 画面を作る。<see cref="HouseMiniGameHost"/> がカメラとカーソルを押さえたあとに呼ばれる。
        /// </summary>
#if UNITY_EDITOR
        /// <summary>表示用の状態だけを描画する。記録・通信・音声・非同期演出は開始しない。</summary>
        public static GalaxyPioneerUI CreateEditorPreview(Transform parent, LocalizationLanguage language,
            TMP_FontAsset font, GalaxyPioneerState state)
        {
            var screen = HouseMiniGameScreenCanvas.CreateEditorPreview(parent, language, font);
            var view = screen.gameObject.AddComponent<GalaxyPioneerUI>();
            view.m_Screen = screen;
            view.m_Language = language;
            view.m_Font = font;
            view.BuildUi();
            view.Render(state);
            OasGameUiStyle.Apply(screen.Content, font);
            return view;
        }
#endif

        public static GalaxyPioneerUI Create(GalaxyPioneerGame game)
        {
            if (game == null) return null;

            // 筐体にディスプレイ面があれば、その投影へ画面を合わせる。無ければ従来どおり全画面に出す
            // （シーンに直置きした試作筐体や、配線を忘れたプレハブでも遊べるようにするため）。
            // 言語・フォント（ドット風フォントは JP / EN だけ）・投影合わせ・走査線は土台が受け持つ。
            HouseMiniGameScreenCanvas screen = HouseMiniGameScreenCanvas.Create(
                "GalaxyPioneerUI", game.ScreenSurface, CANVAS_SORTING_ORDER);

            GalaxyPioneerUI view = screen.gameObject.AddComponent<GalaxyPioneerUI>();
            view.m_Game = game;
            view.m_Audio = screen.gameObject.AddComponent<HouseMiniGameAudio>();
            view.m_Screen = screen;
            view.m_Language = screen.Language;
            view.m_Font = screen.Font;

            try
            {
                view.ReadCensorState();

                view.m_BestScore = SaveManager.Instance != null
                    ? SaveManager.Instance.GetMiniGameBestScore(GalaxyPioneerGame.GAME_ID)
                    : 0;

                view.BuildUi();
                view.RefreshHiScore();
                view.BlinkOperatorAsync().Forget();
                view.StartTicker();
                if (view.m_BackgroundLayers.Count > 0) view.ScrollBackgroundAsync().Forget();

                // ⚠️ 部品を組み終えてから呼ぶこと。走査線を最前面に重ね、レイヤーを揃え、点灯する
                screen.Finish();

                // 捕獲が積み重なった操縦者の画面だけ、ときどき名前が化ける
                if (view.m_CensorTier >= 2 && view.m_CapturedSpeciesNames.Count > 0)
                    view.RevealAsync().Forget();

                // すでに状態が届いていれば、開いた瞬間から正しい画面にする
                if (game.TryGetState(out GalaxyPioneerState state)) view.Render(state);
                else view.RenderWaiting(game.WaitState);
            }
            catch
            {
                // ⚠️ 組み立てに失敗した土台を残さないこと。呼び出し側（HouseMiniGameHost.StartGame）は
                //    例外を見てメニューへ戻すが、ここで捨てないとキャンバスが参照の無いまま残る。
                screen.Dispose();
                throw;
            }

            return view;
        }

        /// <summary>
        /// ハイスコアの欄を書き直す。セーブから読めなければ空にする。
        /// ⚠️ 遊んでいる最中は変わらない値なので、毎ターン読み直さないこと
        ///    （記録が確定するのは <see cref="ShowOutcome"/> の時点だけ）。
        /// </summary>
        private void RefreshHiScore()
        {
            if (m_HiScoreText == null) return;

            if (m_BestScore <= 0)
            {
                m_HiScoreText.text = string.Empty;
                return;
            }

            m_HiScoreText.text =
                $"{GalaxyPioneerText.BestMerit(m_Language)} {m_BestScore.ToString("N0")}";
        }

        /// <summary>
        /// 操縦者番号を点滅させる（アーケードの 1UP の位置と役目）。
        /// ⚠️ Update は使わない（このプロジェクトの規約）。破棄でキャンセルされる UniTask で回す。
        /// </summary>
        private async UniTaskVoid BlinkOperatorAsync()
        {
            var token = this.GetCancellationTokenOnDestroy();
            var lit = ScoreYellow;
            var dark = new Color(ScoreYellow.r, ScoreYellow.g, ScoreYellow.b, 0.12f);
            bool on = true;

            while (true)
            {
                if (m_OperatorText == null) return;
                m_OperatorText.color = on ? lit : dark;
                on = !on;

                bool canceled = await UniTask
                    .Delay(System.TimeSpan.FromSeconds(0.5d), cancellationToken: token)
                    .SuppressCancellationThrow();
                if (canceled) return;
            }
        }

        // ------------------------------------------------------------------
        // 背景
        // ------------------------------------------------------------------

        /// <summary>
        /// 背景の層を敷く。素材は <see cref="GalaxyPioneerGame.BackgroundLayers"/>（遠い順）。
        ///
        /// ⚠️ RawImage で敷き、流れは uvRect で付ける。テクスチャの wrap は Repeat が前提で、
        ///    Clamp のままだと流した端が引き伸ばされる（取り込み設定で Repeat にしてある）。
        /// ⚠️ raycastTarget は false。全面を覆うので true だとボタンが押せない。
        /// </summary>
        private void BuildBackground(Transform screen)
        {
            Texture2D[] textures = m_Game != null ? m_Game.BackgroundLayers : null;
            if (textures == null || textures.Length == 0) return;

            var root = new GameObject("Background", typeof(RectTransform));
            root.transform.SetParent(screen, false);
            RetroUiFactory.Stretch((RectTransform)root.transform);

            for (int i = 0; i < textures.Length; i++)
            {
                if (textures[i] == null) continue;

                var go = new GameObject($"Layer{i}", typeof(RectTransform));
                go.transform.SetParent(root.transform, false);
                RetroUiFactory.Stretch((RectTransform)go.transform);

                RawImage image = go.AddComponent<RawImage>();
                image.texture = textures[i];
                image.raycastTarget = false;
                m_BackgroundLayers.Add(image);
            }

            if (m_BackgroundLayers.Count == 0)
            {
                Destroy(root);
                return;
            }

            m_BackgroundShade = RetroUiFactory.CreateImage(screen, "BackgroundShade", BackgroundShade);
            RetroUiFactory.Stretch(m_BackgroundShade.rectTransform);
        }

        /// <summary>
        /// 区画が進んだら景色を流し、ぬしの区画では暗幕を赤くする。<see cref="Render"/> の末尾で呼ぶ。
        /// ⚠️ 開いた瞬間と、募集へ戻ったときは流さないこと。途中から観戦に入った人の画面が
        ///    開いた直後に走ると、何が起きたのか分からない。
        /// </summary>
        private void UpdateBackground(in GalaxyPioneerState state, PioneerPhase phase)
        {
            if (m_BackgroundLayers.Count == 0) return;

            bool running = phase == PioneerPhase.Battle
                || phase == PioneerPhase.Upgrading
                || phase == PioneerPhase.Deciding;

            if (running && m_LastRenderedFloor > 0 && state.Floor > m_LastRenderedFloor)
            {
                // 何区画か一度に進んだ（取りこぼし）としても、流す量は 1 区画分に留める
                m_BackgroundAdvanceLeft += BG_ADVANCE_UV;
            }
            m_LastRenderedFloor = running ? state.Floor : 0;

            bool boss = running && GalaxyPioneerContent.IsBossFloor(state.Floor);
            if (boss != m_BossShade && m_BackgroundShade != null)
            {
                m_BossShade = boss;
                m_BackgroundShade.DOKill();
                m_BackgroundShade.DOColor(boss ? BackgroundShadeBoss : BackgroundShade, 0.6f)
                    .SetLink(gameObject);
            }
        }

        /// <summary>
        /// 背景をゆっくり流し続ける。区画を進んだ直後だけ速く流れて減衰する。
        /// ⚠️ Update は使わない（規約）。
        /// </summary>
        private async UniTaskVoid ScrollBackgroundAsync()
        {
            var token = this.GetCancellationTokenOnDestroy();
            while (true)
            {
                bool canceled = await UniTask.Yield(PlayerLoopTiming.Update, token)
                    .SuppressCancellationThrow();
                if (canceled || this == null) return;

                // 消灯しているあいだ（カメラ寄せ中）は動かさない。見えないのに 9 枚を毎フレーム組み直すのは無駄
                if (m_Screen != null && m_Screen.Group != null && m_Screen.Group.alpha <= 0f) continue;

                // ⚠️ deltaTime は頭打ちにする。読み込みで 1 フレーム飛んだときに景色が跳ぶ
                float dt = Mathf.Min(Time.deltaTime, 0.1f);
                float step = BG_DRIFT_UV_PER_SECOND * dt;

                if (m_BackgroundAdvanceLeft > 0f)
                {
                    float burst = m_BackgroundAdvanceLeft * (1f - Mathf.Exp(-dt / BG_ADVANCE_TAU));
                    m_BackgroundAdvanceLeft -= burst;
                    if (m_BackgroundAdvanceLeft < 0.0005f)
                    {
                        burst += m_BackgroundAdvanceLeft;
                        m_BackgroundAdvanceLeft = 0f;
                    }
                    step += burst;
                }

                m_BackgroundOffset += step;
                ApplyBackgroundOffset();
            }
        }

        /// <summary>層ごとの視差係数を掛けて uvRect に載せる。</summary>
        private void ApplyBackgroundOffset()
        {
            int count = m_BackgroundLayers.Count;
            for (int i = 0; i < count; i++)
            {
                float t = count <= 1 ? 0f : (float)i / (count - 1);
                float factor = Mathf.Pow(t, BG_PARALLAX_POWER);

                RawImage image = m_BackgroundLayers[i];
                Rect uv = image.uvRect;
                uv.x = Mathf.Repeat(m_BackgroundOffset * factor, 1f);
                image.uvRect = uv;
            }
        }

        /// <summary>画面を捨てる（土台の <see cref="HouseMiniGameScreenCanvas"/> ごと）。</summary>
        public void Dispose()
        {
            if (this == null) return;
            Destroy(gameObject);
        }

        /// <summary>
        /// 画面の操作を受け付けるかを切り替える。カメラが寄り切るまでの間 false にされる。
        /// 消灯・点灯は土台（<see cref="HouseMiniGameScreenCanvas.SetInteractable"/>）が受け持つ。
        /// </summary>
        public void SetInteractable(bool interactable)
        {
            if (this == null) return;
            m_Screen?.SetInteractable(interactable);
        }

        // ------------------------------------------------------------------
        // 組み立て
        // ------------------------------------------------------------------

        private void BuildUi()
        {
            // ディスプレイ面があれば投影に合わせる矩形の中に、無ければキャンバス直下に組む（土台が決める）
            Transform screen = m_Screen.Content;

            // ⚠️ 暗幕は「消灯したブラウン管の地」。筐体の画面いっぱいを覆うので、
            //    メニューの暗幕（琥珀寄り）ではなく、青みの強いほぼ黒にする。
            Image dim = RetroUiFactory.CreateImage(screen, "Dim", ScreenBg, blockRaycast: true);
            RetroUiFactory.Stretch(dim.rectTransform);

            // 背景の絵。暗幕の上・地明かりの下。素材が無ければ何も敷かない
            BuildBackground(screen);

            // 地明かり。暗幕の上・パネルの下に敷き、管の内側から光っているように見せる
            RetroUiFactory.CreateRadialGlow(screen, "Glow", ScreenGlow);

            // ⚠️ 盤面は透明のまま、枠も付けない（2026-09-03 ユーザー判断: 囲いの枠を消し、
            //    筐体のディスプレイそのものを枠にする）。地を暗くするのは暗幕 1 枚に任せる。
            //    画面の地を不透明にしないこと——2026-09-02 の注意書き（管の発光が消える）。
            //    透明でも raycast は受けるので、盤面の裏へクリックが抜けることはない。
            Image panel = RetroUiFactory.CreateImage(
                screen, "Panel", new Color(0f, 0f, 0f, 0f), blockRaycast: true);
            RectTransform panelRect = panel.rectTransform;
            // 上端を基準に拡大し、上の余白を固定したまま画面いっぱいに置く
            panelRect.anchorMin = new Vector2(0.5f, 1f);
            panelRect.anchorMax = new Vector2(0.5f, 1f);
            panelRect.pivot = new Vector2(0.5f, 1f);
            panelRect.anchoredPosition = new Vector2(0f, -CONTENT_MARGIN_TOP);
            panelRect.sizeDelta = new Vector2(PANEL_WIDTH, PANEL_HEIGHT);
            panelRect.localScale = new Vector3(CONTENT_SCALE, CONTENT_SCALE, 1f);

            // 得点行と盤面を分ける罫線
            Image rule = RetroUiFactory.CreateImage(panel.transform, "ScoreRule", Dimmed(FrameCyan));
            PlaceTopBox(rule.rectTransform, SCORE_ROW_TOP + 40f, 2f, COLUMN_INSET,
                        PANEL_WIDTH - COLUMN_INSET * 2f);

            BuildHeader(panel.transform);
            BuildBoards(panel.transform);
            BuildLog(panel.transform);
            BuildActionRow(panel.transform);
            BuildFooter(panel.transform);
            BuildResult(panel.transform);
            BuildTicker(screen);

            ApplyArcadePalette();

            // レイヤーは土台の Finish がまとめて掛ける（走査線を足したあとに 1 回）
        }

        /// <summary>
        /// 作り終えた部品をまとめてアーケード配色へ寄せる。
        ///
        /// ⚠️ 個々の生成箇所で色を書くより、ここで一度に掛けること。
        ///    生成箇所は 20 か所以上あり、1 つ書き忘れると琥珀色の部品が 1 個だけ残る
        ///    （2026-09-02 の Play Mode で、ボタンとログだけ元の色のまま出ていた）。
        /// </summary>
        private void ApplyArcadePalette()
        {
            m_LogText.color = TextMain;
            m_NoticeText.color = ScoreYellow;
            // ⚠️ 帯の上の文字は本文色にすること。TextDim だと地明かりの青緑に沈んで読めない
            m_TickerText.color = new Color(TextMain.r, TextMain.g, TextMain.b, 0.92f);

            m_ResultTitleText.color = ScoreYellow;
            m_ResultScoreText.color = TextMain;
            m_ResultVerdictText.color = ScoreYellow;
            m_ResultTrophyText.color = AllyCyan;

            for (int i = 0; i < m_CommandButtons.Count; i++) StyleButton(m_CommandButtons[i]);
            for (int i = 0; i < m_TargetButtons.Count; i++) StyleButton(m_TargetButtons[i]);
            for (int i = 0; i < m_DecisionButtons.Count; i++) StyleButton(m_DecisionButtons[i]);
            for (int i = 0; i < m_UpgradeButtons.Count; i++) StyleButton(m_UpgradeButtons[i]);

            StyleButton(m_StartButton);
            StyleButton(m_JoinButton);
            StyleButton(m_PlayAgainButton);
            StyleButton(m_BackButton);
            StyleButton(m_QuitButton);
        }

        /// <summary>
        /// 最上段の得点行と、その下の区画・ターン・記録。
        ///
        /// ⚠️ 得点行は段階に関わらず常に出すこと。アーケードの画面は点が消えない。
        ///    タイトルは筐体のマーキー看板が担うので、画面の中では小さく添えるだけにする。
        /// </summary>
        private void BuildHeader(Transform panel)
        {
            // 操縦者番号（点滅。アーケードの 1UP の位置）。名前ではなく番号で呼ぶ
            m_OperatorText = RetroUiFactory.CreateText(
                panel, "Operator",
                string.Format(GalaxyPioneerText.OperatorFormat(m_Language), ResolveOperatorNumber()),
                24f, TextAlignmentOptions.Left, m_Font);
            m_OperatorText.color = ScoreYellow;
            ClampToBox(m_OperatorText);
            // ⚠️ ClampToBox を掛けた欄の高さは文字サイズの 1.5 倍以上（24pt → 36px）。
            //    32px にしたら最高功績の欄が Play Mode で丸ごと消えた（2026-09-03）。
            PlaceTopBox(m_OperatorText.rectTransform, SCORE_ROW_TOP + 2f, 36f, COLUMN_INSET, 400f);

            // いまの点（功績点）。パネルの中央（x=590）に置く。9 文字程度なので 300px で足りる
            m_ScoreText = RetroUiFactory.CreateText(
                panel, "Score", string.Empty, 28f, TextAlignmentOptions.Center, m_Font);
            m_ScoreText.color = ScoreYellow;
            PlaceTopBox(m_ScoreText.rectTransform, SCORE_ROW_TOP, 36f, 440f, 300f);

            // 最高功績（セーブから読む。読めなければ空のまま）
            // ⚠️ 幅は 400px 取ること。RU の「ЛУЧШИЕ ЗАСЛУГИ 999,999」が既定フォントで
            //    300px 弱になり、狭い欄だと Truncate が数値の下の桁から削る。
            m_HiScoreText = RetroUiFactory.CreateText(
                panel, "HiScore", string.Empty, 24f, TextAlignmentOptions.Right, m_Font);
            m_HiScoreText.color = new Color(ScoreYellow.r, ScoreYellow.g, ScoreYellow.b, 0.72f);
            ClampToBox(m_HiScoreText);
            PlaceTopBox(m_HiScoreText.rectTransform, SCORE_ROW_TOP + 2f, 36f, 750f, 400f);

            // 区画・ターン
            m_StatusText = RetroUiFactory.CreateText(
                panel, "Status", string.Empty, 24f, TextAlignmentOptions.Left, m_Font);
            m_StatusText.color = AllyCyan;
            PlaceTopBox(m_StatusText.rectTransform, SECTOR_ROW_TOP, 30f, COLUMN_INSET, 560f);

            // 配布元（ORBITAL AMUSEMENT SYSTEMS）の認定札。題字は筐体のマーキーが担うので、
            // 画面の中は「誰が配ったか」だけを示す。
            // 文の幅に合わせた枠で囲み、印章のように見せる
            TMP_Text subtitle = RetroUiFactory.CreateText(
                panel, "Subtitle", GalaxyPioneerText.Subtitle(m_Language), 15f,
                TextAlignmentOptions.Center, m_Font);
            subtitle.color = new Color(ScoreYellow.r, ScoreYellow.g, ScoreYellow.b, 0.85f);
            ClampToBox(subtitle);
            subtitle.ForceMeshUpdate();
            // ⚠️ 枠の幅は文の幅から取ること。固定幅にすると、短い言語で枠の中が空く
            float tagWidth = Mathf.Clamp(subtitle.preferredWidth + 20f, 120f, 530f);
            PlaceTopBox(subtitle.rectTransform, SECTOR_ROW_TOP + 4f, 24f,
                        PANEL_WIDTH - COLUMN_INSET - tagWidth, tagWidth);
            RetroUiFactory.AddFrame(subtitle.rectTransform, 1f,
                new Color(ScoreYellow.r, ScoreYellow.g, ScoreYellow.b, 0.55f));

            m_FlavorText = RetroUiFactory.CreateText(
                panel, "Flavor", string.Empty, 19f, TextAlignmentOptions.Left, m_Font);
            m_FlavorText.color = TextMain;
            PlaceTopBox(m_FlavorText.rectTransform, FLAVOR_TOP, 28f, COLUMN_INSET,
                        PANEL_WIDTH - COLUMN_INSET * 2f);
        }

        /// <summary>
        /// 盤面。敵を左、隊員を右に並べる。
        ///
        /// ⚠️ 残量の棒は <see cref="RetroSegmentBar"/>（Image）で組むこと。文字の目盛りは
        ///    ■ や ・ が EN / RU のフォントに無くて豆腐になる（TMP の HasCharacter は
        ///    動的フォントで true を返すので、当てにして確かめられない）。
        /// ⚠️ 行はボタンにしないこと。対象選択はコマンドの段を差し替える方式にしてある
        ///    （クラスの注意書きを参照）。
        /// </summary>
        private void BuildBoards(Transform panel)
        {
            float rightColumn = COLUMN_INSET + COLUMN_WIDTH + COLUMN_GAP;

            // ---- 敵（左）----
            TMP_Text enemyHeader = RetroUiFactory.CreateText(
                panel, "EnemyHeader", GalaxyPioneerText.Enemies(m_Language), 17f,
                TextAlignmentOptions.Left, m_Font);
            enemyHeader.color = TextDim;
            // ⚠️ 見出しは傾向適応の段数を足して伸びるので、他の可変欄と同じく折り返さず切る。
            //    ClampToBox を掛けた欄の高さは文字サイズの 1.5 倍以上（17pt → 26px。BOARD_TOP と接する）。
            PlaceTopBox(enemyHeader.rectTransform, BOARD_HEADER_TOP, 26f, COLUMN_INSET, COLUMN_WIDTH);
            ClampToBox(enemyHeader);
            m_EnemyHeaderText = enemyHeader;

            for (int i = 0; i < GalaxyPioneerContent.MAX_ENEMIES; i++)
            {
                var view = new EnemyRowView();

                var rowGo = new GameObject($"Enemy{i}", typeof(RectTransform));
                rowGo.transform.SetParent(panel, false);
                view.Root = (RectTransform)rowGo.transform;
                PlaceTopBox(view.Root, BOARD_TOP + i * ENEMY_ROW_STEP, ENEMY_ROW_STEP - 4f,
                            COLUMN_INSET, COLUMN_WIDTH);

                // 1 段目：名前は列いっぱい（長い訳語でも棒の上へ乗らない）
                view.Name = RetroUiFactory.CreateText(
                    view.Root, "Name", string.Empty, ENEMY_NAME_SIZE, TextAlignmentOptions.Left, m_Font);
                view.Name.color = TextMain;
                ClampToBox(view.Name);
                PlaceInRow(view.Name.rectTransform, 0f, 0f, COLUMN_WIDTH, ENEMY_NAME_HEIGHT);

                // 2 段目：棒・数値・予告
                view.Bar = RetroSegmentBar.Create(
                    view.Root, "Hp", HP_SEGMENTS, ENEMY_BAR_WIDTH, BAR_HEIGHT, BAR_SEGMENT_SPACING,
                    EnemyRed, Dimmed(EnemyRed));
                PlaceInRow((RectTransform)view.Bar.transform, 8f, ENEMY_LINE2_TOP + 2f,
                           ENEMY_BAR_WIDTH, BAR_HEIGHT);

                view.Value = RetroUiFactory.CreateText(
                    view.Root, "Value", string.Empty, ENEMY_LINE2_SIZE, TextAlignmentOptions.Left, m_Font);
                view.Value.color = TextDim;
                ClampToBox(view.Value);
                PlaceInRow(view.Value.rectTransform, 8f + ENEMY_BAR_WIDTH + 8f, ENEMY_LINE2_TOP,
                           ENEMY_VALUE_WIDTH, ENEMY_LINE2_HEIGHT);

                view.Intent = RetroUiFactory.CreateText(
                    view.Root, "Intent", string.Empty, ENEMY_LINE2_SIZE, TextAlignmentOptions.Left, m_Font);
                view.Intent.color = WarnOrange;
                ClampToBox(view.Intent);
                PlaceInRow(view.Intent.rectTransform,
                           8f + ENEMY_BAR_WIDTH + 8f + ENEMY_VALUE_WIDTH + 8f, ENEMY_LINE2_TOP,
                           COLUMN_WIDTH - (8f + ENEMY_BAR_WIDTH + 8f + ENEMY_VALUE_WIDTH + 8f),
                           ENEMY_LINE2_HEIGHT);

                m_EnemyRows.Add(view);
            }

            // ---- 隊員（右）----
            TMP_Text partyHeader = RetroUiFactory.CreateText(
                panel, "PartyHeader", HouseMiniGameText.Players(m_Language), 17f,
                TextAlignmentOptions.Left, m_Font);
            partyHeader.color = TextDim;
            // 敵の見出しと同じ高さにして、横並びの文字の縦位置を揃える（縦は中央寄せ）
            PlaceTopBox(partyHeader.rectTransform, BOARD_HEADER_TOP, 26f, rightColumn, COLUMN_WIDTH);

            for (int i = 0; i < GalaxyPioneerContent.MAX_MEMBERS; i++)
            {
                var view = new MemberRowView();

                var rowGo = new GameObject($"Member{i}", typeof(RectTransform));
                rowGo.transform.SetParent(panel, false);
                view.Root = (RectTransform)rowGo.transform;
                PlaceTopBox(view.Root, BOARD_TOP + i * MEMBER_ROW_STEP, MEMBER_ROW_STEP - 4f,
                            rightColumn, COLUMN_WIDTH);

                // 1 段に収める。名前は 250px 取り、収まらない表示名は切り詰める
                // （Steam の表示名は長さの保証が無く、階級と弱体も同じ欄に入る）。
                view.Name = RetroUiFactory.CreateText(
                    view.Root, "Name", string.Empty, MEMBER_NAME_SIZE, TextAlignmentOptions.Left, m_Font);
                view.Name.color = TextMain;
                ClampToBox(view.Name);
                PlaceInRow(view.Name.rectTransform, 0f, 0f, MEMBER_NAME_WIDTH, MEMBER_NAME_HEIGHT);

                // EN は上限が強化で伸びるので、伸ばせるだけの目盛りを先に作っておく
                view.Energy = RetroSegmentBar.Create(
                    view.Root, "Energy", GalaxyPioneerContent.ENERGY_MAX * 3,
                    MEMBER_ENERGY_WIDTH, BAR_HEIGHT - 2f, 2f, EnergyGreen, Dimmed(EnergyGreen));
                PlaceInRow((RectTransform)view.Energy.transform, MEMBER_NAME_WIDTH + 6f, 8f,
                           MEMBER_ENERGY_WIDTH, BAR_HEIGHT - 2f);

                view.Hp = RetroSegmentBar.Create(
                    view.Root, "Hp", HP_SEGMENTS, MEMBER_HP_WIDTH, BAR_HEIGHT, BAR_SEGMENT_SPACING,
                    AllyCyan, Dimmed(AllyCyan));
                PlaceInRow((RectTransform)view.Hp.transform,
                           MEMBER_NAME_WIDTH + 6f + MEMBER_ENERGY_WIDTH + 6f, 7f,
                           MEMBER_HP_WIDTH, BAR_HEIGHT);

                view.Value = RetroUiFactory.CreateText(
                    view.Root, "Value", string.Empty, MEMBER_VALUE_SIZE, TextAlignmentOptions.Left, m_Font);
                view.Value.color = TextDim;
                ClampToBox(view.Value);
                PlaceInRow(view.Value.rectTransform,
                           MEMBER_NAME_WIDTH + 6f + MEMBER_ENERGY_WIDTH + 6f + MEMBER_HP_WIDTH + 6f, 2f,
                           MEMBER_VALUE_WIDTH, MEMBER_VALUE_HEIGHT);

                m_MemberRows.Add(view);
            }
        }

        /// <summary>
        /// ボタンをアーケード配色へ塗り替える。
        /// ⚠️ <see cref="RetroUiFactory.CreateButton"/> はメニューの琥珀色で作るので、
        ///    作りっぱなしにすると画面の中でボタンだけ別のゲームの色になる。
        ///    選択・ホバー時はシアンで反転させ、文字を黒に落とす（80 年代の反転表現）。
        /// </summary>
        private static void StyleButton(Button button) => HouseArcadePalette.StyleButton(button);

        /// <summary>パネル上端を基準に、左位置と幅で置く。</summary>
        private static void PlaceTopBox(RectTransform rect, float top, float height, float left, float width)
            => PlaceTop(rect, top, height, left, left + width - PANEL_WIDTH);

        /// <summary>
        /// 固定幅の欄からはみ出さないようにする。折り返さず、収まらない分は切り詰める。
        ///
        /// ⚠️ 省略記号（<see cref="TextOverflowModes.Ellipsis"/>）は使わないこと。TMP は
        ///    フォントの「…」を引くので、持っていない言語のフォントで豆腐になる
        ///    （■ や ・ を目盛りに使えないのと同じ理由）。黙って切るほうが安全。
        /// </summary>
        private static void ClampToBox(TMP_Text text)
        {
            if (text == null) return;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Truncate;
        }

        /// <summary>行の中に、行の左上を基準にして置く。</summary>
        private static void PlaceInRow(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private void BuildLog(Transform panel)
        {
            m_LogText = RetroUiFactory.CreateText(
                panel, "Log", string.Empty, 19f, TextAlignmentOptions.TopLeft, m_Font);
            RectTransform rect = m_LogText.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(30f, 0f);
            rect.offsetMax = new Vector2(-30f, 0f);
            // ⚠️ 下端が NOTICE_BOTTOM より下へ降りないようにすること（重なる）。
            //    LOG_TOP / LOG_HEIGHT の注意書きを参照。直値で書かないこと
            //    （定数を足しても直値が残っていると、定数を動かしても何も変わらない）。
            rect.anchoredPosition = new Vector2(0f, -LOG_TOP);
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, LOG_HEIGHT);

            m_NoticeText = RetroUiFactory.CreateText(
                panel, "Notice", string.Empty, 20f, TextAlignmentOptions.Center, m_Font);
            RectTransform noticeRect = m_NoticeText.rectTransform;
            noticeRect.anchorMin = new Vector2(0f, 0f);
            noticeRect.anchorMax = new Vector2(1f, 0f);
            noticeRect.pivot = new Vector2(0.5f, 0f);
            noticeRect.offsetMin = new Vector2(30f, NOTICE_BOTTOM);
            noticeRect.offsetMax = new Vector2(-30f, 0f);
            noticeRect.sizeDelta = new Vector2(noticeRect.sizeDelta.x, 30f);
        }

        /// <summary>
        /// コマンドの段と、その場所を差し替えて使う対象の段を作る。
        /// ⚠️ 同じ位置に重ねて置き、片方だけを出すこと。段を分けると縦に伸びてログが潰れる。
        /// </summary>
        private void BuildActionRow(Transform panel)
        {
            m_CommandOrder.Add(PioneerCommand.Attack);
            m_CommandOrder.Add(PioneerCommand.Skill);
            m_CommandOrder.Add(PioneerCommand.Guard);
            m_CommandOrder.Add(PioneerCommand.Rest);

            for (int i = 0; i < m_CommandOrder.Count; i++)
            {
                PioneerCommand command = m_CommandOrder[i];

                Button button = RetroUiFactory.CreateButton(
                    panel, $"Command{i}",
                    $"{GalaxyPioneerText.CommandName(command, m_Language)}\n" +
                    $"<size=70%>{GalaxyPioneerText.CommandHint(command, m_Language)}</size>",
                    24f, m_Font, () => OnCommandClicked(command));

                PlaceActionSlot((RectTransform)button.transform, i);
                m_CommandButtons.Add(button);
            }

            for (int i = 0; i < ACTION_SLOT_COUNT; i++)
            {
                int slot = i;
                Button button = RetroUiFactory.CreateButton(
                    panel, $"Target{i}", string.Empty, 24f, m_Font, () => OnTargetClicked(slot));

                PlaceActionSlot((RectTransform)button.transform, i);
                m_TargetButtons.Add(button);
                m_TargetLabels.Add(button.GetComponentInChildren<TMP_Text>(true));
                m_TargetIndices.Add(-1);
            }

            // 進退の決断。対象を取らないコマンドなので、押した瞬間に送られる
            // （OnCommandClicked が GetTargetKind を見て振り分ける）。
            m_DecisionOrder.Add(PioneerCommand.Retreat);
            m_DecisionOrder.Add(PioneerCommand.Advance);

            for (int i = 0; i < m_DecisionOrder.Count; i++)
            {
                PioneerCommand command = m_DecisionOrder[i];

                Button button = RetroUiFactory.CreateButton(
                    panel, $"Decision{i}",
                    $"{GalaxyPioneerText.CommandName(command, m_Language)}\n" +
                    $"<size=70%>{GalaxyPioneerText.CommandHint(command, m_Language)}</size>",
                    24f, m_Font, () => OnCommandClicked(command));

                // ⚠️ 2 つを段の中央に置くこと。端に寄せると、直前まで出ていた
                //    コマンドの段と位置が食い違い、惰性で押した指が別の意味を選ぶ。
                PlaceActionSlot((RectTransform)button.transform, i, m_DecisionOrder.Count);
                m_DecisionButtons.Add(button);
            }

            // 強化の 3 択。押した瞬間に「枠の番号」を送る（強化の種別番号ではない）。
            // ⚠️ 中身は毎回変わるので、ここでは空のまま作って RefreshUpgradeButtons が埋める。
            for (int i = 0; i < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; i++)
            {
                int slot = i;
                Button button = RetroUiFactory.CreateButton(
                    panel, $"Upgrade{i}", string.Empty, 22f, m_Font, () => OnUpgradeClicked(slot));

                PlaceActionSlot(
                    (RectTransform)button.transform, i, GalaxyPioneerContent.UPGRADE_CHOICE_COUNT);
                m_UpgradeButtons.Add(button);
                m_UpgradeLabels.Add(button.GetComponentInChildren<TMP_Text>(true));
            }
        }

        /// <summary>
        /// 段のなかの位置を決める。
        /// ⚠️ <paramref name="count"/> ぶんを<b>段の中央</b>に並べること。4 枠固定の格子に
        ///    嵌めると、2 つ・3 つのときだけ左に寄って、直前の段とボタンの位置がずれる。
        ///    （4 枠のうち内側 2 つ＝2 つを中央に並べた位置と一致するので、決断の段の
        ///      見た目は周回制のころから変わらない。）
        /// </summary>
        private static void PlaceActionSlot(RectTransform rect, int slot, int count = ACTION_SLOT_COUNT)
        {
            int slots = Mathf.Max(1, count);
            float total = slots * COMMAND_BUTTON_WIDTH + (slots - 1) * COMMAND_BUTTON_SPACING;
            float left = -total * 0.5f + COMMAND_BUTTON_WIDTH * 0.5f;

            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(
                left + slot * (COMMAND_BUTTON_WIDTH + COMMAND_BUTTON_SPACING), COMMAND_ROW_Y);
            rect.sizeDelta = new Vector2(COMMAND_BUTTON_WIDTH, BUTTON_HEIGHT);
        }

        private void BuildFooter(Transform panel)
        {
            // ⚠️ はじめる／参加する／もういちど／もどる は同時には出ないので同じ位置でよい。
            //    やめるだけは常に出るので、必ず別の x に置くこと。
            m_StartButton = CreateFooterButton(panel, "Start", HouseMiniGameText.Start(m_Language),
                new Vector2(-140f, FOOTER_ROW_Y), () => m_Game?.RequestStart());

            m_JoinButton = CreateFooterButton(panel, "Join", GalaxyPioneerText.Join(m_Language),
                new Vector2(-140f, FOOTER_ROW_Y), () => m_Game?.RequestJoin());

            m_PlayAgainButton = CreateFooterButton(panel, "Again", HouseMiniGameText.PlayAgain(m_Language),
                new Vector2(-140f, FOOTER_ROW_Y), () => m_Game?.RequestPlayAgain());

            m_BackButton = CreateFooterButton(panel, "Back", GalaxyPioneerText.Back(m_Language),
                new Vector2(-140f, FOOTER_ROW_Y), OnBackClicked);

            // 「やめる」は筐体を閉じるのではなく、ゲームを畳んで選択メニューへ戻る（ESC と同じ）
            m_QuitButton = CreateFooterButton(panel, "Quit", HouseMiniGameText.Quit(m_Language),
                new Vector2(140f, FOOTER_ROW_Y), () => HouseMiniGameHost.RequestExit());
        }

        private Button CreateFooterButton(
            Transform panel, string name, string label, Vector2 position, UnityEngine.Events.UnityAction onClick)
        {
            Button button = RetroUiFactory.CreateButton(panel, name, label, 26f, m_Font, () =>
            {
                HouseMiniGameAudio.Click();
                onClick?.Invoke();
            });

            RectTransform rect = (RectTransform)button.transform;
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(260f, BUTTON_HEIGHT);

            return button;
        }

        /// <summary>
        /// 結果画面。
        /// ⚠️ 最下段（トロフィー）の下端 386 + 120 = 506 が案内文の上端 516（720 − 174 − 30）を
        ///    越えないこと。OAS 評価を 1 段足したぶん、題と点を上へ詰めてある。
        /// </summary>
        private void BuildResult(Transform panel)
        {
            m_ResultTitleText = RetroUiFactory.CreateText(
                panel, "ResultTitle", string.Empty, 40f, TextAlignmentOptions.Center, m_Font);
            PlaceTop(m_ResultTitleText.rectTransform, 228f, 50f, 30f, -30f);

            m_ResultScoreText = RetroUiFactory.CreateText(
                panel, "ResultScore", string.Empty, 26f, TextAlignmentOptions.Center, m_Font);
            PlaceTop(m_ResultScoreText.rectTransform, 282f, 34f, 30f, -30f);

            // OAS 評価。検閲の段が深いと「一部修正」の 1 行が加わるので 2 行ぶん（20pt × 2 行 ≈ 56px）取る
            m_ResultVerdictText = RetroUiFactory.CreateText(
                panel, "ResultVerdict", string.Empty, 20f, TextAlignmentOptions.Top, m_Font);
            PlaceTop(m_ResultVerdictText.rectTransform, 320f, 60f, 30f, -30f);

            // ⚠️ 高さに余裕を持たせること。ここには「新記録！」＋トロフィー最大3行、
            //    または受け取れなかった断り書きが入り、4 行になることがある。
            m_ResultTrophyText = RetroUiFactory.CreateText(
                panel, "ResultTrophy", string.Empty, 22f, TextAlignmentOptions.Top, m_Font);
            PlaceTop(m_ResultTrophyText.rectTransform, 386f, 120f, 30f, -30f);
        }

        /// <summary>
        /// 画面の下端を流れる OAS 通達。パネルの外、画面の余白に置く。
        /// 帯の外へ出た文字が筐体のベゼルの上に描かれると画面から文字が漏れて見えるので、帯で切る。
        ///
        /// ⚠️ <b>帯は <see cref="Mask"/>（ステンシル）で切ること。<see cref="RectMask2D"/> は使えない。</b>
        ///    ドット風フォント（DotGothic16）は TextMeshPro/Mobile/Bitmap のマテリアルで、
        ///    RectMask2D の矩形クリップを掛けると文字が<b>丸ごと消える</b>（2026-09-03 の Play Mode で
        ///    実測。マスクを外すと出る）。Mask はマテリアルにステンシル ID を差し込む方式なので効く。
        /// </summary>
        private void BuildTicker(Transform screen)
        {
            // 帯。暗い地を敷いて文字を読めるようにし、その形でマスクする
            Image band = RetroUiFactory.CreateImage(screen, "Ticker", new Color(0f, 0f, 0f, 0.30f));
            RectTransform strip = band.rectTransform;
            strip.anchorMin = new Vector2(0.5f, 0f);
            strip.anchorMax = new Vector2(0.5f, 0f);
            strip.pivot = new Vector2(0.5f, 0f);
            strip.anchoredPosition = new Vector2(0f, TICKER_BOTTOM);
            strip.sizeDelta = new Vector2(TICKER_WIDTH, TICKER_HEIGHT);
            strip.localScale = new Vector3(CONTENT_SCALE, CONTENT_SCALE, 1f);   // 盤面と同じ倍率
            Mask mask = band.gameObject.AddComponent<Mask>();
            mask.showMaskGraphic = true;

            m_TickerText = RetroUiFactory.CreateText(
                strip, "TickerText", string.Empty, TICKER_FONT_SIZE,
                TextAlignmentOptions.MidlineLeft, m_Font);
            // 1 行を折り返さず、幅は文の長さに合わせて毎回決める
            m_TickerText.textWrappingMode = TextWrappingModes.NoWrap;
            m_TickerText.overflowMode = TextOverflowModes.Overflow;

            RectTransform rect = m_TickerText.rectTransform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = new Vector2(TICKER_WIDTH, 0f);
            rect.sizeDelta = new Vector2(10f, 0f);
        }

        /// <summary>
        /// 通達の文を組み、流し始める。
        /// 捕獲した操縦者の画面には、検閲の痕跡が混ざった通達を 3 本おきに差し込む。
        /// </summary>
        private void StartTicker()
        {
            m_TickerLines.Clear();
            m_TickerLines.AddRange(GalaxyPioneerText.TickerLines(m_Language));

            if (m_CensorTier >= 1)
            {
                string[] censored = GalaxyPioneerText.TickerCensoredLines(m_Language);
                for (int i = 0; i < censored.Length; i++)
                {
                    int at = Mathf.Min(m_TickerLines.Count, 3 * (i + 1) + i);
                    m_TickerLines.Insert(at, censored[i]);
                }
            }

            if (m_TickerLines.Count == 0) return;

            // ⚠️ 最初の 1 本は配布元のフルネームが入った文（貸与の通達）から流すこと。
            //    それ以外の文は略称（OAS）しか書いておらず、認定札を読む前にティッカーが
            //    目に入ると、略称が何の名前か分からないまま画面が始まる。
            //    以後はその並びのまま巡回する（フルネームの文が無ければ従来どおりランダムな位置から）。
            int full = m_TickerLines.FindIndex(line => line.Contains(GalaxyPioneerText.VENDOR));
            m_TickerIndex = full >= 0 ? full : UnityEngine.Random.Range(0, m_TickerLines.Count);
            RunTickerLine();
        }

        /// <summary>
        /// 1 本ぶん流す。帯の右端から入り、文の全体が左端を抜けたら次の文へ。
        /// ⚠️ 速さは「盤面ピクセル／秒」（帯のローカル座標。画面では CONTENT_SCALE 倍）で一定にすること。
        ///    時間を固定すると長い文だけ速くなる。
        /// </summary>
        private void RunTickerLine()
        {
            if (this == null || m_TickerText == null || m_TickerLines.Count == 0) return;

            string line = m_TickerLines[m_TickerIndex % m_TickerLines.Count];
            m_TickerIndex++;

            m_TickerText.text =
                $"<color=#{ColorUtility.ToHtmlStringRGB(ScoreYellow)}>"
                + GalaxyPioneerText.TickerPrefix(m_Language)
                + "</color> " + line;
            m_TickerText.ForceMeshUpdate();

            float width = Mathf.Max(1f, m_TickerText.preferredWidth);
            RectTransform rect = m_TickerText.rectTransform;
            rect.DOKill();
            rect.sizeDelta = new Vector2(width, 0f);
            rect.anchoredPosition = new Vector2(TICKER_WIDTH, 0f);

            float seconds = (TICKER_WIDTH + width) / TICKER_SPEED;
            rect.DOAnchorPosX(-width, seconds)
                .SetEase(Ease.Linear)
                .SetLink(gameObject)
                .OnComplete(RunTickerLine);
        }

        /// <summary>
        /// 検閲の段と、化けさせる先の種族名を、開いたときに 1 度だけ読む。
        /// ⚠️ 自分のセーブだけを見る。ゲスト滞在中も自分の捕獲数で決まる（物語の進行は
        ///    各自のセーブで個別、Docs/Story_Setting.md §8）。
        /// </summary>
        private void ReadCensorState()
        {
            m_CensorTier = 0;
            m_CapturedSpeciesNames.Clear();

            NpcDataRegistry registry = NpcDataRegistry.Instance;
            if (registry == null) return;

            int captures = registry.TotalCaptureCount;
            m_CensorTier = captures >= CENSOR_TIER3_CAPTURES ? 3
                : captures >= CENSOR_TIER2_CAPTURES ? 2
                : captures >= CENSOR_TIER1_CAPTURES ? 1
                : 0;
            if (m_CensorTier < 2) return;

            NpcSpawnManager spawner = NpcSpawnManager.Instance;
            foreach (KeyValuePair<string, NpcRuntimeData> pair in registry.GetAllData())
            {
                if (pair.Value == null || pair.Value.CaptureCount <= 0) continue;

                NpcDataSO data = spawner != null ? spawner.GetNpcData(pair.Key) : null;
                string speciesName = data != null ? data.GetDisplayName((int)m_Language) : null;
                if (!string.IsNullOrEmpty(speciesName)) m_CapturedSpeciesNames.Add(speciesName);
            }
        }

        /// <summary>
        /// 操縦者番号。SteamID の下 6 桁。
        /// ⚠️ 個人を特定できる値ではない（64 ビットのうち 6 桁）。ローカルテストや未解決なら 0 で、
        ///    そのときは 000000 になる。
        /// </summary>
        private static string ResolveOperatorNumber()
        {
            if (!Application.isPlaying) return "000000";
            ulong id = Network.NetworkSteamId.Local;
            return (id % 1000000UL).ToString("D6");
        }

        /// <summary>
        /// 記録の一行を書く。化けたあとに戻す先もここで控える。
        /// ⚠️ <see cref="m_FlavorText"/> に直接代入しないこと。戻す先がずれて、
        ///    化けた文が残るか、古い記録に戻る。
        /// </summary>
        private void SetFlavor(string text, Color color, bool bossLog)
        {
            m_FlavorTrueText = text;
            m_FlavorIsBossLog = bossLog;
            m_FlavorText.color = color;
            m_FlavorText.text = text;
        }

        /// <summary>
        /// ときどき、ぬしの名前と記録の一行が一瞬だけ捕獲済みの種族名に化ける。
        /// 「未登録の生命反応」が何だったのかを、読める寸前で引っ込める。
        ///
        /// ⚠️ 戻すときは本来の文（<see cref="EnemyRowView.TrueName"/> / <see cref="m_FlavorTrueText"/>）
        ///    へ戻すこと。化けているあいだに Render が走って文が変わっていても、
        ///    本来の文はそのとき更新されているので、正しい文へ戻る。
        /// ⚠️ 化ける相手が画面に無いときは黙って次を待つ。無理に別の行を化けさせない。
        /// </summary>
        private async UniTaskVoid RevealAsync()
        {
            var token = this.GetCancellationTokenOnDestroy();
            string bossName = GalaxyPioneerText.EnemyName(GalaxyPioneerContent.BOSS_KIND, m_Language);

            while (true)
            {
                float wait = UnityEngine.Random.Range(REVEAL_INTERVAL_MIN, REVEAL_INTERVAL_MAX);
                bool canceled = await UniTask
                    .Delay(TimeSpan.FromSeconds(wait), cancellationToken: token)
                    .SuppressCancellationThrow();
                if (canceled || this == null) return;
                if (m_CapturedSpeciesNames.Count == 0) return;

                string species =
                    m_CapturedSpeciesNames[UnityEngine.Random.Range(0, m_CapturedSpeciesNames.Count)];

                EnemyRowView boss = null;
                for (int i = 0; i < m_EnemyRows.Count; i++)
                {
                    EnemyRowView row = m_EnemyRows[i];
                    if (!row.Root.gameObject.activeSelf || !row.Alive) continue;
                    if (row.Kind != GalaxyPioneerContent.BOSS_KIND) continue;
                    boss = row;
                    break;
                }

                bool flavor = m_FlavorIsBossLog && m_FlavorText != null
                    && m_FlavorText.gameObject.activeInHierarchy;
                if (boss == null && !flavor) continue;

                if (boss != null) boss.Name.text = boss.TrueName.Replace(bossName, species);
                if (flavor)
                {
                    m_FlavorText.text = string.Format(
                        GalaxyPioneerText.BossLogRevealFormat(m_Language), species);
                }

                canceled = await UniTask
                    .Delay(TimeSpan.FromSeconds(REVEAL_HOLD_SECONDS), cancellationToken: token)
                    .SuppressCancellationThrow();
                if (canceled || this == null) return;

                if (boss != null) boss.Name.text = boss.TrueName;
                if (flavor) m_FlavorText.text = m_FlavorTrueText;
            }
        }

        /// <summary>パネル上端を基準に置く小道具。</summary>
        private static void PlaceTop(RectTransform rect, float top, float height, float leftInset, float rightInset)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(leftInset, 0f);
            rect.offsetMax = new Vector2(rightInset, 0f);
            rect.anchoredPosition = new Vector2((leftInset + rightInset) * 0.5f, -top);
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);
        }

        // ------------------------------------------------------------------
        // 入力
        // ------------------------------------------------------------------

        private void OnCommandClicked(PioneerCommand command)
        {
            HouseMiniGameAudio.Click();
            if (GalaxyPioneerContent.GetTargetKind(command) == PioneerTargetKind.None)
            {
                m_PendingCommand = PioneerCommand.None;
                MarkSubmitted();
                m_Game?.RequestCommand(command, -1);
                return;
            }

            // 対象を選ぶ段へ差し替える。ここまではネットワークへ何も出さない
            m_PendingCommand = command;
            if (m_HasState) Render(m_State);
        }

        /// <summary>
        /// 強化を選ぶ。
        /// ⚠️ 送るのは<b>枠の番号</b>である。強化の種別番号を送らないこと（権威側は
        ///    枠の番号として読むので、送り違えると別の強化を取ることになる）。
        /// ⚠️ ここで <c>Render(m_State)</c> を呼ばないこと。理由は
        ///    <see cref="OnTargetClicked"/> の注意書きと同じ。
        /// </summary>
        private void OnUpgradeClicked(int slot)
        {
            if (slot < 0 || slot >= GalaxyPioneerContent.UPGRADE_CHOICE_COUNT) return;

            // ⚠️ 2 枚目を押させないこと（理由は m_UpgradeSubmitted の注意書き）。
            if (m_UpgradeSubmitted) return;

            HouseMiniGameAudio.Click();
            m_UpgradeSubmitted = true;

            // ⚠️ 錠を掛けたら必ず専用の見張りを張ること。張り忘れると、要求が落ちた人が
            //    永久に選べなくなり、卓全体がその人を待ち続ける。
            WatchUpgradeAsync(++m_UpgradeWatchGeneration).Forget();

            MarkSubmitted();
            m_Game?.RequestCommand(PioneerCommand.Upgrade, slot);
        }

        private void OnTargetClicked(int slot)
        {
            if (m_PendingCommand == PioneerCommand.None) return;
            if (slot < 0 || slot >= m_TargetIndices.Count) return;

            int target = m_TargetIndices[slot];
            if (target < 0) return;

            HouseMiniGameAudio.Click();
            PioneerCommand command = m_PendingCommand;
            m_PendingCommand = PioneerCommand.None;

            // ⚠️ ここで Render(m_State) を呼ばないこと。ゲストでは自分のコマンドがまだ
            //    サーバーに反映されておらず、m_State は「送信前」のままである。
            //    その状態で描き直すと、コマンドの段が一瞬「まだ選べる」状態に戻り、
            //    二重送信を誘い、ゲームパッドのフォーカスも外れる。
            //    ボタンだけその場で落とし、正しい画面はサーバーの返事で作り直す。
            MarkSubmitted();
            m_Game?.RequestCommand(command, target);
        }

        /// <summary>返事が来なかったときに、選び直せる画面へ戻すまでの秒数。</summary>
        private const float SUBMIT_TIMEOUT_SECONDS = 5f;

        /// <summary>送信の世代。新しい状態が届くか、次の送信が起きると進む。</summary>
        private int m_SubmitGeneration;

        /// <summary>
        /// 送信した直後の見た目にする。押せるボタンを落とし、待っていることを出す。
        /// ⚠️ 状態を作り直さないこと。ここでの正しい状態はまだ手元に無い。
        /// </summary>
        private void MarkSubmitted()
        {
            for (int i = 0; i < m_CommandButtons.Count; i++) SetInteractable(m_CommandButtons[i], false);
            for (int i = 0; i < m_TargetButtons.Count; i++) SetInteractable(m_TargetButtons[i], false);

            // ⚠️ 決断のボタンも落とすこと。落とさないと、返事を待つあいだに連打でき、
            //    「もちかえる」と「すすむ」を続けて押せてしまう。権威側は 2 回目を
            //    弾くが、押した本人の画面では最後に押した方が通ったように見える。
            for (int i = 0; i < m_DecisionButtons.Count; i++) SetInteractable(m_DecisionButtons[i], false);

            // ⚠️ 強化の 3 択も同じ理由で落とす。こちらは押し直しが効かない
            //    （権威側が 1 つ目を受理した時点で確定する）ので、落とさないと
            //    「2 つ目を押したのに 1 つ目が入っていた」という食い違いが出る。
            for (int i = 0; i < m_UpgradeButtons.Count; i++) SetInteractable(m_UpgradeButtons[i], false);

            SetActive(m_BackButton, false);

            if (m_NoticeText != null)
                m_NoticeText.text = HouseMiniGameText.WaitingForPlayers(m_Language);

            // ⚠️ 返事が来ない場合の保険を必ず張ること。ボタンを落としたまま状態が届かないと、
            //    その人は二度と選べず、全員の手番がそのターンで止まる。
            //    サーバー側は受理しなかったときも状態を配るようにしてあるが、
            //    通信そのものが落ちた場合はここだけが頼りになる。
            WatchSubmitAsync(++m_SubmitGeneration).Forget();
        }

        /// <summary>
        /// 強化の錠だけを見張る。<see cref="SUBMIT_TIMEOUT_SECONDS"/> 経っても錠が
        /// 掛かったままなら外して、選び直せる画面へ戻す。
        ///
        /// ⚠️ <see cref="WatchSubmitAsync"/> と別に持つこと。あちらの世代は他人の操作でも
        ///    進むので、見張りとして当てにならない（m_UpgradeSubmitted の注意書き）。
        /// ⚠️ 世代を進めるのは<b>次の強化を押したとき</b>だけにすること。ここを
        ///    <see cref="Render"/> から進めると、他人の配信でまた見張りが死ぬ。
        /// </summary>
        private async UniTaskVoid WatchUpgradeAsync(int generation)
        {
            try
            {
                await UniTask.Delay(
                    TimeSpan.FromSeconds(SUBMIT_TIMEOUT_SECONDS),
                    cancellationToken: this.GetCancellationTokenOnDestroy());
            }
            catch (OperationCanceledException)
            {
                return;
            }

            // 次の強化が押された／すでに錠が外れているなら、この見張りは用済み
            if (generation != m_UpgradeWatchGeneration) return;
            if (!m_UpgradeSubmitted) return;

            m_UpgradeSubmitted = false;
            if (m_HasState) Render(m_State);
        }

        private async UniTaskVoid WatchSubmitAsync(int generation)
        {
            try
            {
                await UniTask.Delay(
                    TimeSpan.FromSeconds(SUBMIT_TIMEOUT_SECONDS),
                    cancellationToken: this.GetCancellationTokenOnDestroy());
            }
            catch (OperationCanceledException)
            {
                return;
            }

            // 新しい状態が届いた／別の送信が起きたなら、この見張りは用済み
            if (generation != m_SubmitGeneration) return;
            if (!m_HasState) return;

            // ⚠️ 強化の錠もここで外す。ただしこの見張りは他人の配信で無効化されるので、
            //    これを錠の逃げ道と考えないこと（WatchUpgradeAsync が本命である）。
            m_UpgradeSubmitted = false;

            Render(m_State);
        }

        private void OnBackClicked()
        {
            m_PendingCommand = PioneerCommand.None;
            if (m_HasState) Render(m_State);
        }

        // ------------------------------------------------------------------
        // 描画
        // ------------------------------------------------------------------

        /// <summary>
        /// まだ状態が届いていないときの表示（ゲストが開いた直後）。
        /// </summary>
        public void RenderWaiting(GalaxyPioneerGame.RemoteStateWait wait)
        {
            SetActive(m_StartButton, false);
            SetActive(m_JoinButton, false);
            SetActive(m_PlayAgainButton, false);
            SetActive(m_BackButton, false);
            SetDecisionButtonsActive(false);
            SetUpgradeButtonsActive(false);
            SetCommandButtonsActive(false);
            SetTargetButtonsActive(false);
            SetResultActive(false);

            m_StatusText.text = string.Empty;
            SetFlavor(string.Empty, TextMain, bossLog: false);
            m_LogText.text = string.Empty;
            m_NoticeText.text = wait == GalaxyPioneerGame.RemoteStateWait.Failed
                ? HouseMiniGameText.StateUnavailable(m_Language)
                : GalaxyPioneerText.LoadingState(m_Language);

            for (int i = 0; i < m_EnemyRows.Count; i++) m_EnemyRows[i].Root.gameObject.SetActive(false);
            for (int i = 0; i < m_MemberRows.Count; i++) m_MemberRows[i].Root.gameObject.SetActive(false);
        }

        /// <summary>届いた状態をそのまま描く。</summary>
        public void Render(GalaxyPioneerState state)
        {
            if (m_Audio != null) m_Audio.PlaySequence(m_SoundCues.Advance(state));
            m_State = state;
            m_HasState = true;

            // 権威側の返事が来た。送信の見張りは用済みにする
            m_SubmitGeneration++;

            var phase = (PioneerPhase)state.Phase;
            int localIndex = Application.isPlaying ? GalaxyPioneerGame.FindLocalMemberIndex(state)
                : state.MemberNames != null && state.MemberNames.Length > 0 ? 0 : -1;
            bool isMember = localIndex >= 0;
            bool canCommand = CanCommand(state, phase, localIndex);
            bool canDecide = CanDecide(state, phase, localIndex);
            // ⚠️ 錠を外すのはここ 1 か所にすること。自分のコマンドが状態に載ったか、
            //    段階そのものが変わったときだけ外れる。届いた状態が「まだ未選択」でも
            //    外さないので、送信中に他の人の配信が来ても 2 枚目は押せない。
            if (phase != PioneerPhase.Upgrading || !CanAct(state, localIndex))
                m_UpgradeSubmitted = false;

            bool canUpgrade = CanUpgrade(state, phase, localIndex) && !m_UpgradeSubmitted;

            // ⚠️ 選べない状況になったら、選びかけの対象は必ず捨てること。
            //    残すと「もう出せないコマンドの対象選択」が画面に残る。
            if (!canCommand) m_PendingCommand = PioneerCommand.None;

            // ⚠️ この並び順に意味がある。RenderResult は結果を閉じるときに盤面を出し直さず、
            //    先に走る RenderEnemies が新しい段階から出し直すのに任せている。
            //    RenderResult を先に呼ぶ形へ並べ替えると、結果を閉じた直後の 1 フレームだけ
            //    盤面が空のまま残る（無言で起きるので気づきにくい）。
            RenderStatus(state, phase);
            RenderEnemies(state, phase);
            RenderMembers(state);
            RenderLog(state);
            RenderActionRow(state, phase, isMember, canCommand, canDecide, canUpgrade);
            RenderFooter(state, phase, isMember, localIndex, canCommand, canDecide, canUpgrade);
            RenderResult(state, phase);
            UpdateBackground(state, phase);
        }

        /// <summary>
        /// 自分がいま何かを出せる状態か（生きていて、まだ選んでいない）。
        /// ⚠️ 段階はここでは見ない。戦闘のコマンドと進退の決断で共通の条件なので、
        ///    片方だけ直して食い違うことがないよう 1 か所にまとめてある。
        /// </summary>
        private static bool CanAct(in GalaxyPioneerState state, int localIndex)
        {
            if (localIndex < 0) return false;

            if (state.MemberHp == null || localIndex >= state.MemberHp.Length) return false;
            if (state.MemberHp[localIndex] <= 0) return false;

            if (state.MemberCommands == null || localIndex >= state.MemberCommands.Length) return false;
            return state.MemberCommands[localIndex] == (int)PioneerCommand.None;
        }

        /// <summary>自分がいまコマンドを出せるか。</summary>
        private static bool CanCommand(in GalaxyPioneerState state, PioneerPhase phase, int localIndex)
            => phase == PioneerPhase.Battle && CanAct(state, localIndex);

        /// <summary>自分がいま進退を選べるか。</summary>
        private static bool CanDecide(in GalaxyPioneerState state, PioneerPhase phase, int localIndex)
            => phase == PioneerPhase.Deciding && CanAct(state, localIndex);

        /// <summary>
        /// 自分がいま強化を選べるか。
        /// ⚠️ 提示が 1 つも無いときは選べないこと。上限つきの重ね掛けなので、深く潜れば
        ///    取り切って提示が空になる隊員が出る。権威側もその人を待たない。
        /// </summary>
        private static bool CanUpgrade(in GalaxyPioneerState state, PioneerPhase phase, int localIndex)
            => phase == PioneerPhase.Upgrading
            && CanAct(state, localIndex)
            && CountUpgradeOffers(state, localIndex) > 0;

        /// <summary>
        /// 配られた状態から、その隊員が積んでいる強化の段数を読む。
        /// ⚠️ 配列の長さを信じないこと。壊れた状態が届いても画面は生き残らせる。
        /// </summary>
        private static int ReadUpgradeStack(
            in GalaxyPioneerState state, int member, PioneerUpgrade upgrade)
        {
            if (state.MemberUpgradeStacks == null || member < 0) return 0;

            int index = member * GalaxyPioneerContent.UPGRADE_KIND_COUNT + (int)upgrade;
            return index >= 0 && index < state.MemberUpgradeStacks.Length
                ? state.MemberUpgradeStacks[index]
                : 0;
        }

        /// <summary>その隊員へいま提示されている強化の数。</summary>
        private static int CountUpgradeOffers(in GalaxyPioneerState state, int localIndex)
        {
            if (localIndex < 0 || state.MemberUpgradeOffers == null) return 0;

            int count = 0;
            int start = localIndex * GalaxyPioneerContent.UPGRADE_CHOICE_COUNT;

            for (int slot = 0; slot < GalaxyPioneerContent.UPGRADE_CHOICE_COUNT; slot++)
            {
                int index = start + slot;
                if (index < 0 || index >= state.MemberUpgradeOffers.Length) break;
                if (GalaxyPioneerContent.IsValidUpgrade(state.MemberUpgradeOffers[index])) count++;
            }

            return count;
        }

        private void RenderStatus(in GalaxyPioneerState state, PioneerPhase phase)
        {
            m_Builder.Clear();

            // ⚠️ 強化を選ぶ段階も入れること。抜かすと、その 1 画面だけ区画番号が消える。
            if (phase == PioneerPhase.Battle
                || phase == PioneerPhase.Deciding
                || phase == PioneerPhase.Upgrading)
            {
                m_Builder.Append(string.Format(GalaxyPioneerText.SectorFormat(m_Language), state.Floor));
                m_Builder.Append("   ");

                // ⚠️ 2 周目以降だけ出すこと。1 周目から「1 周目」と出ていると、
                //    区画番号と周回数のどちらが深さなのかが分からなくなる。
                int loop = GalaxyPioneerContent.GetLoop(state.Floor);
                if (loop > 1)
                {
                    m_Builder.Append(string.Format(GalaxyPioneerText.LoopFormat(m_Language), loop));
                    m_Builder.Append("   ");
                }

                if (phase == PioneerPhase.Battle)
                {
                    // ⚠️ 1 から数えること。区画に入った直後は解決済みターンが 0 なので、
                    //    そのまま出すと「0 ターン目」と表示される。
                    m_Builder.Append(string.Format(
                        GalaxyPioneerText.TurnFormat(m_Language), Mathf.Max(1, state.Turn)));
                    m_Builder.Append("   ");
                }
            }

            m_StatusText.text = m_Builder.ToString();

            // ⚠️ 点は区画・ターンと別の欄に出すこと。得点行は段階に関わらず常に出しておく
            //    （アーケードの画面は点が消えない）。
            m_Builder.Clear();
            m_Builder.Append(GalaxyPioneerText.Merit(m_Language));
            m_Builder.Append(' ');
            m_Builder.Append(state.Score.ToString("N0"));
            m_ScoreText.text = m_Builder.ToString();

            // ⚠️ 強化を選ぶあいだは、区画を整備し終えたことを出しておくこと。ここで
            //    区画の記録（FloorFlavor）を出すと、次の区画の話に見えてしまう。
            if (phase == PioneerPhase.Upgrading)
            {
                SetFlavor(GalaxyPioneerText.UpgradeFlavor(m_Language), WarnOrange, bossLog: false);
                return;
            }

            // ⚠️ 決断のときは、持ち帰った場合の点と、失敗したときに残る割合を必ず出すこと。
            //    出さないと「進んで失敗すると何を失うのか」が画面のどこにも無く、
            //    進むのが常に正解に見える。
            if (phase == PioneerPhase.Deciding)
            {
                SetFlavor(
                    string.Format(
                        GalaxyPioneerText.DecisionRiskFormat(m_Language),
                        state.ReturnScore.ToString("N0"),
                        Mathf.RoundToInt(GalaxyPioneerContent.DEFEAT_SCORE_RATIO * 100f)),
                    WarnOrange, bossLog: false);
                return;
            }

            if (phase != PioneerPhase.Battle)
            {
                SetFlavor(GalaxyPioneerText.RecruitingHint(m_Language), TextMain, bossLog: false);
                return;
            }

            // ⚠️ 悪化しているあいだは、区画の記録より警告を優先して出すこと。
            //    黙って敵が強くなると、下手だから負けたのか環境のせいなのか分からない。
            if (state.EnrageLevel > 0)
            {
                SetFlavor(
                    string.Format(GalaxyPioneerText.EnrageWarningFormat(m_Language), state.EnrageLevel),
                    WarnOrange, bossLog: false);
                return;
            }

            // ぬしの区画の記録だけは、検閲の痕跡で一瞬化ける対象になる
            SetFlavor(GalaxyPioneerText.FloorFlavor(state.Floor, m_Language), TextMain,
                      bossLog: GalaxyPioneerContent.IsBossFloor(state.Floor));
        }

        private void RenderEnemies(in GalaxyPioneerState state, PioneerPhase phase)
        {
            int count = state.EnemyKinds != null ? state.EnemyKinds.Length : 0;

            // ⚠️ 傾向適応の段数は敵の見出しに必ず添える。出さないと、周を重ねて敵が硬く・痛く
            //    なった理由が、こちらの下手さと区別できない（悪化と同じ理由）。
            //    ただし走行中だけ。結果・募集の画面では、前の走行の段数が状態に残っていても出さない。
            bool running = phase == PioneerPhase.Battle
                || phase == PioneerPhase.Upgrading
                || phase == PioneerPhase.Deciding;
            m_EnemyHeaderText.text = running && (state.AdaptHardening > 0 || state.AdaptToxicity > 0)
                ? GalaxyPioneerText.Enemies(m_Language) + "   "
                    + string.Format(
                        GalaxyPioneerText.AdaptationFormat(m_Language),
                        state.AdaptHardening, state.AdaptToxicity)
                : GalaxyPioneerText.Enemies(m_Language);

            for (int i = 0; i < m_EnemyRows.Count; i++)
            {
                EnemyRowView row = m_EnemyRows[i];

                // ⚠️ 配列の長さを別々に信じないこと。壊れた状態が届いても
                //    ここで落ちなければ画面は生き残る。
                bool valid = phase == PioneerPhase.Battle
                    && i < count
                    && state.EnemyHp != null && i < state.EnemyHp.Length
                    && state.EnemyMaxHp != null && i < state.EnemyMaxHp.Length;

                if (!valid)
                {
                    row.Root.gameObject.SetActive(false);
                    row.Kind = -1;
                    row.Alive = false;
                    continue;
                }

                row.Root.gameObject.SetActive(true);

                int hp = state.EnemyHp[i];
                string name = GalaxyPioneerText.EnemyName(state.EnemyKinds[i], m_Language);
                row.Kind = state.EnemyKinds[i];
                row.Alive = hp > 0;

                if (hp <= 0)
                {
                    row.Name.color = TextDim;
                    row.TrueName = $"<s>{name}</s>";
                    row.Name.text = row.TrueName;
                    row.Value.text = string.Empty;
                    row.Intent.text = string.Empty;
                    row.Bar.SetVisible(false);
                    continue;
                }

                row.Name.color = TextMain;
                // ⚠️ 名前は TrueName 経由で書くこと（検閲の痕跡で化けたあとの戻り先になる）
                row.TrueName = $"{i + 1}. {name}";
                row.Name.text = row.TrueName;

                row.Bar.SetVisible(true);
                row.Bar.SetValue(hp, state.EnemyMaxHp[i]);

                row.Value.text = $"{hp}/{state.EnemyMaxHp[i]}";

                var intent = PioneerEnemyIntent.None;
                if (state.EnemyIntents != null && i < state.EnemyIntents.Length)
                    intent = (PioneerEnemyIntent)state.EnemyIntents[i];

                if (intent == PioneerEnemyIntent.None)
                {
                    row.Intent.text = string.Empty;
                    continue;
                }

                string intentName = GalaxyPioneerText.IntentName(intent, m_Language);

                // ⚠️ 秒読みは残りターンを数字で添えること。「自壊まで」だけでは、
                //    倒し切れるかどうかを計算できない。
                if (intent == PioneerEnemyIntent.Countdown
                    && state.EnemyIntentValues != null
                    && i < state.EnemyIntentValues.Length)
                {
                    intentName = $"{intentName} {state.EnemyIntentValues[i]}";
                }

                row.Intent.text = string.Format(
                    GalaxyPioneerText.NextIntentFormat(m_Language), intentName);
            }
        }

        private void RenderMembers(in GalaxyPioneerState state)
        {
            int count = state.MemberNames != null ? state.MemberNames.Length : 0;

            for (int i = 0; i < m_MemberRows.Count; i++)
            {
                MemberRowView row = m_MemberRows[i];

                bool valid = i < count
                    && state.MemberPresent != null && i < state.MemberPresent.Length
                    && state.MemberHp != null && i < state.MemberHp.Length
                    && state.MemberMaxHp != null && i < state.MemberMaxHp.Length
                    && state.MemberLevel != null && i < state.MemberLevel.Length
                    && state.MemberEnergy != null && i < state.MemberEnergy.Length;

                if (!valid || !state.MemberPresent[i])
                {
                    row.Root.gameObject.SetActive(false);
                    continue;
                }

                row.Root.gameObject.SetActive(true);

                int hp = state.MemberHp[i];
                bool alive = hp > 0;

                // ⚠️ EN の上限も棒に出すこと。出さないと「EN上限 +2」の強化が画面のどこにも
                //    現れず、取った本人が効いているのか確かめられない（上限は しゃへい や
                //    ほきゅう で満タンに達して初めて見える性質のもの）。
                int energyMax = GalaxyPioneerContent.GetUpgradedEnergyMax(
                    ReadUpgradeStack(state, i, PioneerUpgrade.EnergyCap));

                row.Energy.SetActiveSegments(Mathf.Min(energyMax, row.Energy.Capacity));
                row.Energy.SetValue(state.MemberEnergy[i], energyMax);
                row.Energy.SetVisible(alive);

                row.Hp.SetValue(hp, state.MemberMaxHp[i]);
                row.Hp.SetVisible(true);

                m_Builder.Clear();
                m_Builder.Append(state.MemberNames[i]);
                m_Builder.Append("  <size=75%>");
                m_Builder.Append(GalaxyPioneerText.RankShort(m_Language));
                m_Builder.Append(state.MemberLevel[i]);

                int weaken = state.MemberWeakenTurns != null && i < state.MemberWeakenTurns.Length
                    ? state.MemberWeakenTurns[i]
                    : 0;
                if (weaken > 0)
                {
                    m_Builder.Append("  ");
                    m_Builder.AppendFormat(GalaxyPioneerText.WeakenedShortFormat(m_Language), weaken);
                }

                m_Builder.Append("</size>");

                row.Name.color = alive ? TextMain : TextDim;
                row.Name.text = m_Builder.ToString();

                m_Builder.Clear();
                m_Builder.Append(hp);
                m_Builder.Append('/');
                m_Builder.Append(state.MemberMaxHp[i]);

                // コマンドを選び終えた人には印を出す（誰を待っているのか分かるように）。
                // ⚠️ 印も ASCII にすること（■ や ・ は EN / RU のフォントに無い）。
                if (state.MemberCommands != null && i < state.MemberCommands.Length
                    && state.MemberCommands[i] != (int)PioneerCommand.None && alive)
                {
                    m_Builder.Append(" [*]");
                }

                row.Value.color = alive ? TextDim : Dimmed(TextDim);
                row.Value.text = m_Builder.ToString();
            }
        }

        private void RenderLog(in GalaxyPioneerState state)
        {
            if (state.Log == null || state.Log.Length == 0)
            {
                m_LogText.text = string.Empty;
                return;
            }

            m_Builder.Clear();

            for (int i = 0; i < state.Log.Length; i++)
            {
                string line = GalaxyPioneerText.FormatLog(state.Log[i], state.MemberNames, m_Language);
                if (string.IsNullOrEmpty(line)) continue;

                if (m_Builder.Length > 0) m_Builder.Append('\n');
                m_Builder.Append(line);
            }

            m_LogText.text = m_Builder.ToString();
        }

        /// <summary>
        /// コマンドの段。対象を選んでいるあいだは対象の段に差し替える。
        /// </summary>
        private void RenderActionRow(
            in GalaxyPioneerState state, PioneerPhase phase, bool isMember, bool canCommand,
            bool canDecide, bool canUpgrade)
        {
            bool selectingTarget = canCommand && m_PendingCommand != PioneerCommand.None;

            SetCommandButtonsActive(canCommand && !selectingTarget);
            SetTargetButtonsActive(selectingTarget);
            SetDecisionButtonsActive(canDecide);
            SetUpgradeButtonsActive(canUpgrade);

            if (canCommand && !selectingTarget) RefreshCommandAvailability(state);
            if (selectingTarget) RefreshTargetButtons(state);
            if (canUpgrade) RefreshUpgradeButtons(state);

            // 決断は資源も対象も要らないので、出ているあいだは常に押せる
            if (canDecide)
            {
                for (int i = 0; i < m_DecisionButtons.Count; i++)
                    SetInteractable(m_DecisionButtons[i], true);
            }
        }

        /// <summary>
        /// 強化の 3 択を、いま提示されている中身で埋める。
        ///
        /// ⚠️ 何段目を取るところなのかを必ず出すこと。上限に達した強化は提示から消えるので、
        ///    段数が見えないと「さっき出ていた札が出てこない」理由が画面から読めない。
        /// ⚠️ 余った枠は伏せること（提示が 3 つに満たないのは、取り切りが進んだ深い区画では
        ///    普通に起きる）。空のボタンを残すと、押せる見た目のまま何も起きない。
        /// </summary>
        private void RefreshUpgradeButtons(in GalaxyPioneerState state)
        {
            int localIndex = GalaxyPioneerGame.FindLocalMemberIndex(state);
            int offerBase = localIndex * GalaxyPioneerContent.UPGRADE_CHOICE_COUNT;

            for (int slot = 0; slot < m_UpgradeButtons.Count; slot++)
            {
                int offerIndex = offerBase + slot;
                int upgrade = localIndex >= 0
                    && state.MemberUpgradeOffers != null
                    && offerIndex >= 0
                    && offerIndex < state.MemberUpgradeOffers.Length
                    ? state.MemberUpgradeOffers[offerIndex]
                    : -1;

                if (!GalaxyPioneerContent.IsValidUpgrade(upgrade))
                {
                    SetActive(m_UpgradeButtons[slot], false);
                    continue;
                }

                int owned = ReadUpgradeStack(state, localIndex, (PioneerUpgrade)upgrade);
                int max = GalaxyPioneerContent.GetUpgradeMaxStacks((PioneerUpgrade)upgrade);

                m_UpgradeLabels[slot].text =
                    $"{GalaxyPioneerText.UpgradeName((PioneerUpgrade)upgrade, m_Language)}\n" +
                    $"<size=70%>{GalaxyPioneerText.UpgradeHint((PioneerUpgrade)upgrade, m_Language)}" +
                    $"  {GalaxyPioneerText.UpgradeStackLabel(owned + 1, max, m_Language)}</size>";

                SetActive(m_UpgradeButtons[slot], true);
                SetInteractable(m_UpgradeButtons[slot], true);
            }
        }

        /// <summary>いま押せないコマンドを落とす。</summary>
        private void RefreshCommandAvailability(in GalaxyPioneerState state)
        {
            int localIndex = GalaxyPioneerGame.FindLocalMemberIndex(state);
            int energy = state.MemberEnergy != null && localIndex >= 0 && localIndex < state.MemberEnergy.Length
                ? state.MemberEnergy[localIndex]
                : 0;

            for (int i = 0; i < m_CommandButtons.Count && i < m_CommandOrder.Count; i++)
            {
                bool usable = m_CommandOrder[i] switch
                {
                    // ⚠️ 全体攻撃はエネルギーが足りているときだけ。サーバー側も同じ条件で
                    //    弾くので、ここを緩めると「押せたのに何も起きない」ボタンになる。
                    PioneerCommand.Skill => energy >= GalaxyPioneerContent.SKILL_ENERGY_COST,
                    _ => true,
                };

                SetInteractable(m_CommandButtons[i], usable);
            }
        }

        /// <summary>
        /// 押せる・押せないを切り替える。
        /// ⚠️ interactable を変えただけでは見た目が追従しない。共有部品の
        ///    <see cref="SaveSlotRowView.Refresh"/> を必ず呼ぶこと（そこに理由がある）。
        /// </summary>
        private static void SetInteractable(Button button, bool value)
        {
            if (button == null) return;

            button.interactable = value;
            if (button.TryGetComponent(out SaveSlotRowView view)) view.Refresh();
        }

        /// <summary>対象の段のボタンを、いま選べる相手で埋める。</summary>
        private void RefreshTargetButtons(in GalaxyPioneerState state)
        {
            for (int i = 0; i < m_TargetIndices.Count; i++) m_TargetIndices[i] = -1;

            int localIndex = GalaxyPioneerGame.FindLocalMemberIndex(state);
            int energy = state.MemberEnergy != null && localIndex >= 0 && localIndex < state.MemberEnergy.Length
                ? state.MemberEnergy[localIndex]
                : 0;

            int slot = 0;

            if (GalaxyPioneerContent.GetTargetKind(m_PendingCommand) == PioneerTargetKind.Enemy)
            {
                int count = state.EnemyKinds != null ? state.EnemyKinds.Length : 0;
                for (int i = 0; i < count && slot < m_TargetButtons.Count; i++)
                {
                    if (state.EnemyHp == null || i >= state.EnemyHp.Length) break;
                    if (state.EnemyHp[i] <= 0) continue;

                    int maxHp = state.EnemyMaxHp != null && i < state.EnemyMaxHp.Length
                        ? state.EnemyMaxHp[i] : state.EnemyHp[i];

                    m_TargetIndices[slot] = i;
                    m_TargetLabels[slot].text =
                        $"{i + 1}. {GalaxyPioneerText.EnemyName(state.EnemyKinds[i], m_Language)}\n" +
                        $"<size=70%>{state.EnemyHp[i]}/{maxHp}</size>";
                    SetInteractable(m_TargetButtons[slot], true);
                    slot++;
                }
            }
            else
            {
                int count = state.MemberNames != null ? state.MemberNames.Length : 0;
                for (int i = 0; i < count && slot < m_TargetButtons.Count; i++)
                {
                    if (state.MemberPresent == null || i >= state.MemberPresent.Length) break;
                    if (!state.MemberPresent[i]) continue;
                    if (state.MemberHp == null || i >= state.MemberHp.Length) break;

                    int hp = state.MemberHp[i];
                    int maxHp = state.MemberMaxHp != null && i < state.MemberMaxHp.Length
                        ? state.MemberMaxHp[i] : hp;

                    // ⚠️ 倒れている相手を選ぶにはエネルギーが要る。足りないなら押せなくする
                    //    （サーバー側も同じ条件で弾く）。
                    bool usable = hp > 0 || energy >= GalaxyPioneerContent.REVIVE_ENERGY_COST;

                    m_TargetIndices[slot] = i;
                    m_TargetLabels[slot].text =
                        $"{state.MemberNames[i]}\n<size=70%>{hp}/{maxHp}" +
                        (hp <= 0 ? $" / EN-{GalaxyPioneerContent.REVIVE_ENERGY_COST}" : string.Empty) +
                        "</size>";
                    SetInteractable(m_TargetButtons[slot], usable);
                    slot++;
                }
            }

            // 余った枠は伏せる
            for (int i = slot; i < m_TargetButtons.Count; i++)
            {
                SetActive(m_TargetButtons[i], false);
                m_TargetIndices[i] = -1;
            }
        }

        private void RenderFooter(
            in GalaxyPioneerState state, PioneerPhase phase, bool isMember, int localIndex,
            bool canCommand, bool canDecide, bool canUpgrade)
        {
            bool recruiting = phase == PioneerPhase.Recruiting;
            bool result = phase == PioneerPhase.Result;
            bool selectingTarget = canCommand && m_PendingCommand != PioneerCommand.None;

            int presentCount = CountPresent(state);
            bool partyFull = presentCount >= GalaxyPioneerContent.MAX_MEMBERS;

            SetActive(m_StartButton, recruiting && isMember && !selectingTarget);
            SetActive(m_JoinButton, recruiting && !isMember && !partyFull);
            SetActive(m_PlayAgainButton, result && isMember);
            SetActive(m_BackButton, selectingTarget);

            m_NoticeText.text = BuildNotice(
                state, phase, isMember, localIndex, canCommand, canDecide, canUpgrade, partyFull,
                selectingTarget);
        }

        private string BuildNotice(
            in GalaxyPioneerState state, PioneerPhase phase, bool isMember, int localIndex,
            bool canCommand, bool canDecide, bool canUpgrade, bool partyFull, bool selectingTarget)
        {
            if (selectingTarget)
            {
                return GalaxyPioneerContent.GetTargetKind(m_PendingCommand) == PioneerTargetKind.Enemy
                    ? GalaxyPioneerText.ChooseEnemy(m_Language)
                    : GalaxyPioneerText.ChooseMember(m_Language);
            }

            // ⚠️ 決断と同じく、観戦者より先に見ること（下の「!isMember」に落とすと
            //    隊員でない人にだけ何も案内が出ない）。
            // ⚠️ 「取り切って提示が空の隊員」と「まだ選んでいない隊員」を分けて出すこと。
            //    どちらも押せる物が無い画面なので、同じ文言だと自分の番かどうかが分からない。
            if (phase == PioneerPhase.Upgrading)
            {
                if (!isMember) return GalaxyPioneerText.Spectating(m_Language);
                if (canUpgrade) return GalaxyPioneerText.UpgradePrompt(m_Language);

                return CountUpgradeOffers(state, localIndex) <= 0
                    ? GalaxyPioneerText.UpgradeExhausted(m_Language)
                    : HouseMiniGameText.WaitingForPlayers(m_Language);
            }

            // ⚠️ 観戦者より先に見ること。決断中は隊員も観戦者も同じ画面を見ているので、
            //    下の「!isMember」に先に落とすと、隊員でない人にだけ何も案内が出ない。
            if (phase == PioneerPhase.Deciding)
            {
                if (!isMember) return GalaxyPioneerText.Spectating(m_Language);

                return canDecide
                    ? GalaxyPioneerText.DecisionPrompt(m_Language)
                    : HouseMiniGameText.WaitingForPlayers(m_Language);
            }

            if (!isMember)
            {
                if (phase == PioneerPhase.Battle) return GalaxyPioneerText.Spectating(m_Language);
                if (phase == PioneerPhase.Recruiting && partyFull) return GalaxyPioneerText.PartyFull(m_Language);
                return HouseMiniGameText.BackToMenuHint(m_Language);
            }

            if (phase == PioneerPhase.Battle && !canCommand)
            {
                bool isDown = state.MemberHp != null && localIndex < state.MemberHp.Length
                    && state.MemberHp[localIndex] <= 0;

                return isDown
                    ? GalaxyPioneerText.Spectating(m_Language)
                    : HouseMiniGameText.WaitingForPlayers(m_Language);
            }

            // ゲスト滞在中は記録が残らないことを、遊び始める前に伝えておく
            if (Network.MultiplayerSession.IsGuest) return HouseMiniGameText.GuestNoRecord(m_Language);

            return HouseMiniGameText.BackToMenuHint(m_Language);
        }

        private void RenderResult(in GalaxyPioneerState state, PioneerPhase phase)
        {
            bool result = phase == PioneerPhase.Result;
            SetResultActive(result);

            if (!result)
            {
                m_OutcomeLine = string.Empty;
                return;
            }

            m_ResultTitleText.text = state.Cleared
                ? GalaxyPioneerText.ResultCleared(m_Language)
                : GalaxyPioneerText.ResultDefeated(m_Language);

            m_ResultScoreText.text =
                $"{GalaxyPioneerText.Merit(m_Language)} {state.Score:N0}";

            // OAS 評価。捕獲が積み重なった操縦者には「一部修正」が添えられる
            m_Builder.Clear();
            m_Builder.Append(GalaxyPioneerText.Verdict(state.Cleared, m_Language));
            if (m_CensorTier >= 3)
            {
                m_Builder.Append('\n');
                m_Builder.Append(GalaxyPioneerText.RecordAmended(m_Language));
            }
            m_ResultVerdictText.text = m_Builder.ToString();

            m_ResultTrophyText.text = m_OutcomeLine;
        }

        /// <summary>
        /// 記録とトロフィーの結果を出す。<see cref="GalaxyPioneerGame"/> が
        /// 結果へ移った瞬間に 1 度だけ呼ぶ。
        /// </summary>
        public void ShowOutcome(HouseMiniGameTrophyService.Outcome outcome)
        {
            // ⚠️ 得点行のハイスコアもここで書き直すこと。開いたときに 1 度読むだけだと、
            //    新記録を出しても上の欄は古い値のまま残り、「もういちど」で遊び続けるあいだ
            //    ずっと嘘を出し続ける（筐体を出て入り直すまで直らない）。
            if (outcome.BestScore > m_BestScore)
            {
                m_BestScore = outcome.BestScore;
                RefreshHiScore();
            }

            m_Builder.Clear();

            if (outcome.IsNewRecord)
            {
                m_Builder.Append(HouseMiniGameText.NewRecord(m_Language));
            }
            else
            {
                m_Builder.Append(GalaxyPioneerText.BestMerit(m_Language));
                m_Builder.Append(' ');
                m_Builder.Append(outcome.BestScore.ToString("N0"));
            }

            switch (outcome.Result)
            {
                case HouseMiniGameTrophyService.GrantResult.Granted when outcome.GrantedItems != null:
                    for (int i = 0; i < outcome.GrantedItems.Count; i++)
                    {
                        BuildObjectData item = outcome.GrantedItems[i];
                        if (item == null) continue;

                        string itemName = item.BuildObjNameText != null
                            ? item.BuildObjNameText.GetText(m_Language)
                            : string.Empty;
                        if (string.IsNullOrEmpty(itemName)) itemName = item.name;

                        m_Builder.Append('\n');
                        m_Builder.AppendFormat(
                            HouseMiniGameText.TrophyObtainedFormat(m_Language), itemName);
                    }
                    break;

                case HouseMiniGameTrophyService.GrantResult.InventoryFull:
                    m_Builder.Append('\n');
                    m_Builder.Append(HouseMiniGameText.TrophyInventoryFull(m_Language));
                    break;
            }

            m_OutcomeLine = m_Builder.ToString();

            // 結果画面はすでに描かれているので、この 1 行だけ差し替える
            if (m_ResultTrophyText != null) m_ResultTrophyText.text = m_OutcomeLine;
        }

        // ------------------------------------------------------------------
        // 小道具
        // ------------------------------------------------------------------

        private static int CountPresent(in GalaxyPioneerState state)
        {
            if (state.MemberPresent == null) return 0;

            int count = 0;
            for (int i = 0; i < state.MemberPresent.Length; i++)
            {
                if (state.MemberPresent[i]) count++;
            }
            return count;
        }

        private void SetCommandButtonsActive(bool active)
        {
            for (int i = 0; i < m_CommandButtons.Count; i++) SetActive(m_CommandButtons[i], active);
        }

        private void SetTargetButtonsActive(bool active)
        {
            // ⚠️ 出すときは全部いったん出してから RefreshTargetButtons が余りを伏せる。
            //    ここで伏せたままにすると、前回より対象が増えたときに枠が出てこない。
            for (int i = 0; i < m_TargetButtons.Count; i++) SetActive(m_TargetButtons[i], active);
        }

        private void SetDecisionButtonsActive(bool active)
        {
            for (int i = 0; i < m_DecisionButtons.Count; i++) SetActive(m_DecisionButtons[i], active);
        }

        /// <summary>
        /// 強化の 3 択の出し入れ。
        /// ⚠️ 出すときは全部いったん出すこと（<see cref="RefreshUpgradeButtons"/> が余りを伏せる）。
        ///    伏せたままにすると、前の区画で 2 択だった枠が 3 択に戻ったときに出てこない。
        /// </summary>
        private void SetUpgradeButtonsActive(bool active)
        {
            for (int i = 0; i < m_UpgradeButtons.Count; i++) SetActive(m_UpgradeButtons[i], active);
        }

        private void SetResultActive(bool active)
        {
            SetActive(m_ResultTitleText, active);
            SetActive(m_ResultScoreText, active);
            SetActive(m_ResultVerdictText, active);
            SetActive(m_ResultTrophyText, active);

            // 結果のあいだは盤面を伏せる（倒し切った敵の行が残ると読みにくい）。
            // ⚠️ 隊員の行も伏せること。右の列は結果の題（中央揃え・40pt）と同じ高さにあり、
            //    残すと題の右半分に隊員名が重なる。
            // ⚠️ 結果を閉じたあとの復帰は RenderEnemies / RenderMembers が状態から決め直すので、
            //    ここでは出し直さなくてよい（伏せるだけにする）。
            if (active)
            {
                for (int i = 0; i < m_EnemyRows.Count; i++)
                    m_EnemyRows[i].Root.gameObject.SetActive(false);
                for (int i = 0; i < m_MemberRows.Count; i++)
                    m_MemberRows[i].Root.gameObject.SetActive(false);
            }
            SetActive(m_LogText, !active);
        }

        private static void SetActive(Component target, bool active)
        {
            if (target == null) return;
            if (target.gameObject.activeSelf != active) target.gameObject.SetActive(active);
        }

    }
}
