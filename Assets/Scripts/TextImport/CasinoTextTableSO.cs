using UnityEngine;

namespace TextImport
{
    [CreateAssetMenu(fileName = "CasinoTextTable", menuName = "Localization/CasinoTextTableSO")]
    public class CasinoTextTableSO : ScriptableObject
    {
        // ─────────────────────────────────────────
        // Poker Phase Text Data
        // ─────────────────────────────────────────
        [Header("Poker Phase Text Data")]
        public TextDataSO PreflopPhaseText;
        public TextDataSO PreflopDescText;
        public TextDataSO FlopPhaseText;
        public TextDataSO FlopDescText;
        public TextDataSO TurnPhaseText;
        public TextDataSO TurnDescText;
        public TextDataSO RiverPhaseText;
        public TextDataSO RiverDescText;
        public TextDataSO ShowdownPhaseText;
        public TextDataSO ShowdownDescText;

        // ─────────────────────────────────────────
        // Button Tooltip Text Data
        // ─────────────────────────────────────────
        [Header("Button Tooltip Text Data")]
        // Poker
        public TextDataSO FoldTooltip;
        public TextDataSO CheckTooltip;
        public TextDataSO BetTooltip;
        public TextDataSO CallTooltip;
        public TextDataSO RaiseTooltip;
        // Baccarat
        public TextDataSO BaccaratPlayerTooltip;
        public TextDataSO BaccaratBankerTooltip;
        public TextDataSO BaccaratTieTooltip;
        public TextDataSO BaccaratPlayerPairTooltip;
        public TextDataSO BaccaratBankerPairTooltip;
        // Blackjack
        public TextDataSO BlackjackHitTooltip;
        public TextDataSO BlackjackStandTooltip;
        public TextDataSO BlackjackDoubleTooltip;
        public TextDataSO BlackjackSplitTooltip;
        public TextDataSO BlackjackSurrenderTooltip;
        public TextDataSO BlackjackInsuranceTooltip;

        // ─────────────────────────────────────────
        // Chinchiro UI Text Data
        // ─────────────────────────────────────────
        [Header("Chinchiro UI Text Data")]
        public TextDataSO ChinchiroSkipLabel;          // 「スキップ」
        public TextDataSO ChinchiroFastForwardLabel;   // 「早送り」
        public TextDataSO ChinchiroRoleListLabel;      // 「役一覧」
        public TextDataSO ChinchiroCancelLabel;        // 「キャンセル」
        public TextDataSO ChinchiroNextLabel;          // 「次へ」
        public TextDataSO ChinchiroEndLabel;           // 「終了」
        public TextDataSO ChinchiroDealerNoticeLabel;  // 「あなたが親です。子のベットを待っています」
        public TextDataSO ChinchiroNoBetNoticeLabel;   // 「チップが不足しているため、このラウンドはベットできません」
        public TextDataSO ChinchiroNoBetDealerShortNoticeLabel; // 「親の支払い余力が不足しているため、このラウンドはベットできません」

        // ─────────────────────────────────────────
        // Demo (体験版) Text Data
        // ─────────────────────────────────────────
        [Header("Demo Text Data")]
        public TextDataSO DemoLockedGameNoticeLabel;   // 「このゲームは製品版で解放されます」
        public TextDataSO DemoChipCapNoticeLabel;      // 「体験版のチップ所持上限に達しました」
        public TextDataSO DemoGrowthCapNoticeLabel;    // 「体験版の緑化はここまで。続きは製品版で」

        public TextDataSO ChinchiroDecisionLabel;      // 「決定」
        public TextDataSO ChinchiroRollPromptLabel;    // 「サイコロを振る」
        public TextDataSO ChinchiroRerollPromptFormat; // 「振り直し {0}/{1}」
        public TextDataSO ChinchiroClickToRollLabel;   // 「クリックしてロールを開始」
        public TextDataSO ChinchiroRoleNamePinzoro;    // 「ピンゾロ」
        public TextDataSO ChinchiroRoleNameArashi;     // 「嵐」
        public TextDataSO ChinchiroRoleNameShigoro;    // 「シゴロ」
        public TextDataSO ChinchiroRoleNameDemeFormat; // 「出目 {0}」
        public TextDataSO ChinchiroRoleNameHifumi;     // 「ヒフミ」
        public TextDataSO ChinchiroRoleNameNone;       // 「目なし」

        // ─────────────────────────────────────────
        // Chinchiro Rule Panel Text Data
        // （役一覧パネルに出す役の説明とルール。数字はコードの定数を {0}{1} で差し込む）
        // ─────────────────────────────────────────
        [Header("Chinchiro Rule Panel Text Data")]
        [Tooltip("役の行。{0}=役名 {1}=倍率")]
        public TextDataSO ChinchiroRuleRolePinzoroFormat;
        [Tooltip("役の行。{0}=役名 {1}=倍率")]
        public TextDataSO ChinchiroRuleRoleArashiFormat;
        [Tooltip("役の行。{0}=役名 {1}=倍率")]
        public TextDataSO ChinchiroRuleRoleShigoroFormat;
        [Tooltip("役の行。{0}=倍率（役名は文中に直接書く）")]
        public TextDataSO ChinchiroRuleRoleDemeFormat;
        [Tooltip("役の行。{0}=役名 {1}=倍率")]
        public TextDataSO ChinchiroRuleRoleHifumiFormat;
        [Tooltip("役の行。{0}=役名 {1}=ロール回数")]
        public TextDataSO ChinchiroRuleRoleNoneFormat;
        [Tooltip("倍率が受取にも支払いにも効くことの説明")]
        public TextDataSO ChinchiroRulePayoutText;
        [Tooltip("引き分け時のベットの扱い")]
        public TextDataSO ChinchiroRuleDrawText;
        [Tooltip("両者目なし時のベットの扱い")]
        public TextDataSO ChinchiroRuleNoHandDrawText;
        [Tooltip("ルール節の見出し（進行）")]
        public TextDataSO ChinchiroRuleFlowHeading;
        [Tooltip("1ラウンドの進行順。{0}=子の人数")]
        public TextDataSO ChinchiroRuleFlowTextFormat;
        [Tooltip("ロール回数の決まり。{0}=ロール回数")]
        public TextDataSO ChinchiroRuleRollTextFormat;
        [Tooltip("ルール節の見出し（ベット）")]
        public TextDataSO ChinchiroRuleBetHeading;
        [Tooltip("親が賭けない代わりに支払う側であることの説明")]
        public TextDataSO ChinchiroRuleBetDealerText;
        [Tooltip("ベット上限の決まり方。{0}=最大倍率")]
        public TextDataSO ChinchiroRuleBetCapTextFormat;
        [Tooltip("マルチでの上限の分け合い")]
        public TextDataSO ChinchiroRuleBetShareText;
        [Tooltip("実際のベット上限。{0}=チップ枚数")]
        public TextDataSO ChinchiroRuleBetLimitFormat;
        [Tooltip("自分が親のラウンドの上限表示")]
        public TextDataSO ChinchiroRuleBetLimitDealerText;
        [Tooltip("親の余力不足で上限0になったラウンドの上限表示")]
        public TextDataSO ChinchiroRuleBetLimitNoneText;
        [Tooltip("自分のチップ不足で上限0になったラウンドの上限表示")]
        public TextDataSO ChinchiroRuleBetLimitNoChipsText;

        // ─────────────────────────────────────────
        // Chinchiro 参加者ラベル・進行表示
        // ─────────────────────────────────────────
        [Header("Chinchiro Participant / Status Text Data")]
        [Tooltip("自分を指すラベル")]
        public TextDataSO ChinchiroLabelYou;
        [Tooltip("NPC参加者のラベル。{0}=連番")]
        public TextDataSO ChinchiroLabelNpcFormat;
        [Tooltip("名前が取れない他プレイヤーのラベル")]
        public TextDataSO ChinchiroLabelRemotePlayer;
        [Tooltip("親（胴元）のラベル")]
        public TextDataSO ChinchiroLabelDealer;
        [Tooltip("出目一覧パネルの見出し")]
        public TextDataSO ChinchiroHandListHeading;
        [Tooltip("出目一覧で親の行に付ける表記。{0}=参加者名")]
        public TextDataSO ChinchiroHandListDealerSuffixFormat;
        [Tooltip("まだ振っていない参加者の状態")]
        public TextDataSO ChinchiroStatusNotRolled;
        [Tooltip("役が出なかった参加者の状態。{0}=現在の回数 {1}=最大回数")]
        public TextDataSO ChinchiroStatusNoHandFormat;
        [Tooltip("ベットしなかった参加者の状態")]
        public TextDataSO ChinchiroStatusNoBet;
        [Tooltip("親の即時決着で振らなかった参加者の状態")]
        public TextDataSO ChinchiroStatusDealerImmediate;
        [Tooltip("誰の手番かの表示。{0}=参加者名")]
        public TextDataSO ChinchiroRollTurnNameFormat;
        [Tooltip("何回目のロールかの表示。{0}=現在の回数 {1}=最大回数")]
        public TextDataSO ChinchiroRollCountFormat;
        [Tooltip("振り直し通知の1行目。{0}=参加者名")]
        public TextDataSO ChinchiroRerollNoticeFormat;
        [Tooltip("リザルトで自分が振らなかった場合の表示")]
        public TextDataSO ChinchiroResultNoRoll;
        [Tooltip("リザルトで両者目なしの引き分けのときに出す見出し")]
        public TextDataSO ChinchiroResultBetForfeitedLabel;
        [Tooltip("サイコロ1〜6の目の表記。半角スペース区切りで6個")]
        public TextDataSO ChinchiroDiceFaceList;
        [Tooltip("サイコロ3個を並べるときの区切り")]
        public TextDataSO ChinchiroDiceSeparator;

        [Header("Key Binding UI Text Data")]
        public TextDataSO KeyBindingWaitingLabel;       // 「入力待ち...」

        // ─────────────────────────────────────────
        // ShowDown Text Data
        // ─────────────────────────────────────────
        [Header("ShowDown – Poker Hand Names (role base only)")]
        public TextDataSO SD_RoyalFlush;
        /// <summary>テンプレート例: "ストレートフラッシュ ({0}ハイ)" / "Straight Flush ({0} High)"</summary>
        public TextDataSO SD_StraightFlushFmt;
        /// <summary>テンプレート例: "フォーカード ({0})" / "Four of a Kind ({0})"</summary>
        public TextDataSO SD_FourOfAKindFmt;
        /// <summary>テンプレート例: "フルハウス ({0}s over {1}s)" / "Full House ({0}s over {1}s)"</summary>
        public TextDataSO SD_FullHouseFmt;
        /// <summary>テンプレート例: "フラッシュ ({0}ハイ)" / "Flush ({0} High)"</summary>
        public TextDataSO SD_FlushFmt;
        /// <summary>テンプレート例: "ストレート ({0}ハイ)" / "Straight ({0} High)"</summary>
        public TextDataSO SD_StraightFmt;
        /// <summary>テンプレート例: "スリーカード ({0})" / "Three of a Kind ({0})"</summary>
        public TextDataSO SD_ThreeOfAKindFmt;
        /// <summary>テンプレート例: "ツーペア ({0}s & {1}s)" / "Two Pair ({0}s & {1}s)"</summary>
        public TextDataSO SD_TwoPairFmt;
        /// <summary>テンプレート例: "ワンペア ({0}s)" / "One Pair ({0}s)"</summary>
        public TextDataSO SD_OnePairFmt;
        /// <summary>テンプレート例: "ハイカード ({0}ハイ)" / "High Card ({0} High)"</summary>
        public TextDataSO SD_HighCardFmt;
        public TextDataSO SD_Folded;
        public TextDataSO SD_AllOthersFolded;

        [Header("ShowDown – Baccarat Results")]
        public TextDataSO SD_BaccaratTieWin;
        public TextDataSO SD_BaccaratPlayerWin;
        public TextDataSO SD_BaccaratBankerWin;

        [Header("ShowDown – Blackjack Results")]
        public TextDataSO SD_BJYouWin;
        public TextDataSO SD_BJDealerWins;
        public TextDataSO SD_BJPush;
        public TextDataSO SD_BJBust;
        public TextDataSO SD_BJBlackjack;
        public TextDataSO SD_BJSurrendered;
        /// <summary>テンプレート例: "Hand {0}: {1}" / "ハンド {0}: {1}"</summary>
        public TextDataSO SD_BJSplitLineFmt;
        // Split結果語（SD_BJYouWin/SD_BJDealerWins/SD_BJPush/SD_BJBustと共用）
        [Header("Build Object Ground Decal Text Data")]
        public TextDataSO BuildObjGroundDecalAsphaltName;
        public TextDataSO BuildObjGroundDecalAsphaltDescription;
        public TextDataSO BuildObjGroundDecalFlooringName;
        public TextDataSO BuildObjGroundDecalFlooringDescription;
        public TextDataSO BuildObjGroundDecalBlockName;
        public TextDataSO BuildObjGroundDecalBlockDescription;
        public TextDataSO BuildObjGroundDecalSandName;
        public TextDataSO BuildObjGroundDecalSandDescription;
        public TextDataSO BuildObjGroundDecalSnowName;
        public TextDataSO BuildObjGroundDecalSnowDescription;
        public TextDataSO BuildObjGroundDecalMetalName;
        public TextDataSO BuildObjGroundDecalMetalDescription;

        // ─────────────────────────────────────────
        // Shop UI Text Data
        // ─────────────────────────────────────────
        [Header("Shop UI Text Data")]
        /// <summary>テンプレート例: "残り {0} / {1}"</summary>
        public TextDataSO ShopStockInfoFormat;
        /// <summary>テンプレート例: "次回更新: {0}"</summary>
        public TextDataSO ShopNextRefreshTimeFormat;
        public TextDataSO ShopRefreshNotificationText;
        /// <summary>テンプレート例: "所持チップ: {0}"</summary>
        public TextDataSO ShopChipsHeldFormat;

        // ─────────────────────────────────────────
        // NPC UI Text Data
        // ─────────────────────────────────────────
        [Header("NPC UI Text Data")]
        public TextDataSO NpcSpawnNotificationText;

        [Header("Home Planet Growth Text Data")]
        [Tooltip("緑化段階アップのテロップ見出し。{0} に段階番号が入る")]
        public TextDataSO GrowthTelopHeadingText;

        [Tooltip("緑化段階の呼称。添字が段階番号（0=荒野 … 4=緑の星）。" +
                 "未設定の段階は HomePlanetGrowthRewardSO の日本語をそのまま出す")]
        public TextDataSO[] GrowthStageNameTexts;

        [Tooltip("報酬の見出し")]
        public TextDataSO GrowthRewardHeadingText;

        // ─────────────────────────────────────────
        // Multiplayer Text Data
        // ─────────────────────────────────────────
        [Header("Multiplayer / 切断ダイアログ")]
        [Tooltip("ホストとの接続が切れたとき")]
        public TextDataSO MpDisconnectHostText;

        [Tooltip("ホストの惑星情報（地形シード）を受信できなかったとき")]
        public TextDataSO MpDisconnectHostPlanetInfoText;

        [Tooltip("自分側の参加準備が終わらなかったとき")]
        public TextDataSO MpDisconnectJoinPrepareText;

        [Tooltip("ホストの惑星の地形を再現できなかったとき")]
        public TextDataSO MpDisconnectTerrainFailedText;

        [Header("Multiplayer / 参加ローディング")]
        [Tooltip("ローディング見出し。{0} に進捗パーセンテージが入る（例: \"Now Loading {0}%\"）")]
        public TextDataSO MpLoadingHeadingFormat;

        [Tooltip("工程名: 参加の準備")]
        public TextDataSO MpLoadingPrepareText;

        [Tooltip("工程名: ホスト情報の受信")]
        public TextDataSO MpLoadingReceiveHostInfoText;

        [Tooltip("工程名: 地形の生成")]
        public TextDataSO MpLoadingGenerateTerrainText;

        [Tooltip("工程名: 地形の適用")]
        public TextDataSO MpLoadingApplyTerrainText;

        [Tooltip("工程名: 建築物の受信")]
        public TextDataSO MpLoadingReceiveObjectsText;

        [Header("Multiplayer / セッション終了確認（ホストがタイトルへ戻るとき）")]
        [Tooltip("確認文言。未設定なら日本語の既定文が出る")]
        public TextDataSO MpHostSessionCloseConfirmText;

        [Tooltip("確認窓の「終了する」ラベル")]
        public TextDataSO MpHostSessionCloseOkText;

        [Tooltip("確認窓の「中止」ラベル")]
        public TextDataSO MpHostSessionCloseCancelText;

        [Header("Multiplayer / 建築")]
        [Tooltip("他プレイヤーが移動中の建築物を掴もうとしたとき。未設定でも日本語の既定文が出る")]
        public TextDataSO MpBuildObjectBusyText;

        // ─────────────────────────────────────────
        // Multiplayer / 着席を断られた理由
        // 未設定でも日本語の既定文が出る（UIcanvasCtrl.ResolveSeatClaimFailedText）
        // ─────────────────────────────────────────
        [Header("Multiplayer / 着席拒否の理由")]
        [Tooltip("他の卓が使用中（同時にアクティブにできる卓は1卓のみ）")]
        public TextDataSO MpSeatOtherTableActiveText;

        [Tooltip("この卓がラウンド進行中で途中参加できない")]
        public TextDataSO MpSeatRoundInProgressText;

        [Tooltip("この卓の着席者が全員ベット確定済みで、次のラウンド待ち")]
        public TextDataSO MpSeatBetsClosedText;

        [Tooltip("この卓が満席")]
        public TextDataSO MpSeatTableFullText;

        [Tooltip("ホストがこの卓に着席しておらず、進行を回せない")]
        public TextDataSO MpSeatHostNotSeatedText;
    }
}
