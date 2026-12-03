using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Threading;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Sequence = DG.Tweening.Sequence;

public partial class UIcanvasCtrl : MonoBehaviour, IKeyBindingActionProvider
{
    /// <summary>
    /// 建築モードの出入りを通知する（true で開始、false で終了）。
    /// ホーム惑星の緑化演出が、建築中に割り込まないよう終了を待つのに使う。
    /// </summary>
    public event Action<bool> OnBuildModeChanged;

    bool m_OnBuildMode;
    public bool onBuildMode
    {
        get => m_OnBuildMode;
        set
        {
            if (m_OnBuildMode == value) return;
            m_OnBuildMode = value;
            OnBuildModeChanged?.Invoke(value);
        }
    }

    bool m_OnOverviewMode;
    public bool onOverviewMode
    {
        get => m_OnOverviewMode;
        set
        {
            if (m_OnOverviewMode == value) return;
            m_OnOverviewMode = value;

            // 俯瞰へ切り替わったら建築オブジェクトの右クリックメニューを畳む。
            // タイトルへの復帰（ReturnToTitleCoreAsync）もここを通るので、入口はこの1箇所で足りる。
            // ⚠️ 代入より後に呼ぶこと。HideContextMenu 内のカメラ操作復元は onOverviewMode を
            //    見て見送る作りなので、先に閉じると俯瞰・上昇演出の最中に操作を戻してしまう。
            if (value && IsContextMenuVisible)
                HideContextMenu();

            // 建築オブジェクトのLOD距離感も概観／通常で切り替える。
            // ⚠️ 代入箇所に個別に書くと Home_CameraMoveCtrl 側の代入（周回開始・周回再開）が漏れる。
            ApplyBuildObjectViewProfile();
        }
    }

    bool m_IsCasinoPlaying;
    public bool IsCasinoPlaying
    {
        get => m_IsCasinoPlaying;
        set
        {
            if (m_IsCasinoPlaying == value) return;
            m_IsCasinoPlaying = value;

            // カジノでゲームを開始したら常設HUDを非表示にし、終了したら復元する。
            // 非表示対象は既存の m_GlobalUiToggleTargets（F11「UI表示切り替え」と同じ対象群）を流用する。
            if (value)
                HideGlobalUiForCasinoPlay();
            else
                RestoreGlobalUiForCasinoPlay();
        }
    }

    public LocalizationLanguage CurrentLanguage => m_CurrentLanguage;

    public FontSettingsSO FontSettings => m_FontSettings;

    [Header("UIセット参照")]
    [Tooltip("ビルドオブジェクトのインベントリデータ SO")]
    public BuildObjectInventory BOInventory;

    [Tooltip("概観カメラの移動先 Transform")]
    public Transform OverviewCamPos;

    [Tooltip("ホームシーン UI 全体の親 RectTransform")]
    public RectTransform HomeSceneParent;

    [Tooltip("常時表示の固定 UI セット")]
    public FixedUI Fixed;

    [Tooltip("タイトル・スタート画面の UI セット")]
    public StartSceneUI StartScene;

    [Tooltip("ルーレット UI セット")]
    public RouletteUI Roulette;

    [Tooltip("プレイカードゲーム（ポーカー・バカラ・ブラックジャック）UI セット")]
    public PlayCardUI PlayCard;

    [Tooltip("チンチロ専用UIの参照設定")]
    public ChinchiroUI Chinchiro = new ChinchiroUI();

    [Tooltip("NPC インタラクション操作案内テキスト")]
    public TextMeshProUGUI InteractionPrompt;

    [Tooltip("インタラクトプロンプト全体のルート（表示/非表示でトグルする。キーキャップとラベルの親）")]
    [SerializeField] GameObject m_InteractionPromptRoot;

    [Tooltip("インタラクトキーの表記ラベル（KBM=\"LMB\" / パッド=\"A\"）。CancelUI の Image/Text (TMP) 相当")]
    [SerializeField] TMP_Text m_InteractionPromptKeyText;

    [Tooltip("常時HUDのゲーム内メニューボタンに表示するキー")]
    [SerializeField] TMP_Text m_HudGameplayMenuKeyText;

    [Tooltip("キーキャップの下地画像（外側の黒板と内側の白板）。Kenney のアイコンは枠まで含んだ絵なので、出すときは両方隠す")]
    [SerializeField] Image[] m_InteractionPromptKeyCapBackgrounds;

    // ⚠️ かつてここに m_InteractionPromptKeyIconColor（アイコン時のキー表記の色）があったが、
    //    アイコンの色は &lt;sprite&gt; タグの color 属性で指定する方式に変えたため意味を持たなくなった。
    //    TMP のスプライトは文字色を参照しない（tint 指定時のみ乗算する）ので、
    //    ここに色を置いても永久に無視される。色は InputPromptIconSetSO 側で調整すること。

    [Tooltip("Kenney 入力アイコンの定義。未設定なら従来どおり文字でキー名を出す")]
    [SerializeField] SpaceCasino.UI.InputPromptIconSetSO m_InputPromptIconSet;

    [Tooltip("操作方法チュートリアルのクエストリスト")]
    [SerializeField] SpaceCasino.UI.TutorialQuestCtrl m_TutorialQuestCtrl;

    /// <summary>Kenney 入力アイコンの定義（未設定なら null）。</summary>
    public SpaceCasino.UI.InputPromptIconSetSO InputPromptIconSet => m_InputPromptIconSet;

    /// <summary>インタラクトプロンプトの表示ルート（外部からの表示状態確認用）。</summary>
    public GameObject InteractionPromptRoot => m_InteractionPromptRoot;

    // インタラクト案内の書式。{0} に対象名が入る。
    // ⚠️ 動詞だけを持たせて実行時に空白連結しないこと。前置詞・助詞を置く場所が無くなり、
    //    ロシア語（Поговорить с 〜）や韓国語（〜에게 말 걸기）が成立しない。
    // ⚠️ {0} は必ず残すこと。落ちている書式が来た場合は対象名だけを出す
    //    （FormatInteractionPrompt が握って対象名へ落とす）。

    [Tooltip("インタラクト案内（NPC対象）：多言語「話す {0}」の TextDataSO。{0} にNPC名が入る")]
    [SerializeField] TextDataSO m_InteractFormatTalk;

    [Tooltip("インタラクト案内（カジノゲーム対象）：多言語「プレイ {0}」の TextDataSO。{0} に卓名が入る")]
    [SerializeField] TextDataSO m_InteractFormatPlay;

    [Tooltip("インタラクト案内（漂流スターチップ対象）：多言語「拾う {0}」の TextDataSO。{0} に「スターチップ 400」が入る")]
    [SerializeField] TextDataSO m_InteractFormatCollect;

    [Tooltip("インタラクト案内（家の入口）：多言語「入る {0}」の TextDataSO。{0} に「家」が入る")]
    [SerializeField] TextDataSO m_InteractFormatEnter;

    [Tooltip("インタラクト案内（家の出口）：多言語「出る {0}」の TextDataSO。{0} に「外」が入る")]
    [SerializeField] TextDataSO m_InteractFormatExit;

    [Tooltip("漂流スターチップの対象名：多言語「スターチップ {0}」の TextDataSO。{0} に枚数が入る")]
    [SerializeField] TextDataSO m_StarChipDriftPromptFormat;

    [Tooltip("カジノゲーム対象時のプロンプト表示位置（CancelUI と同じアンカー位置に設定する）")]
    [SerializeField] Vector2 m_InteractionPromptCasinoAnchoredPos;

    // ── InteractionPromptGroup の退避移動（ShopUI/BuildUI 連動） ──
    Vector2 m_InteractionPromptBaseAnchoredPos;
    bool m_InteractionPromptBaseCaptured;
    // ShopUI/BuildUI 開放中の退避オフセット（表示トグル時にも反映する）
    Vector2 m_InteractionPromptSlideOffset;
    Tween m_InteractionPromptPosTween;

    /// <summary>InteractionPromptGroup ルートの RectTransform。</summary>
    RectTransform InteractionPromptRootRect =>
        m_InteractionPromptRoot != null ? m_InteractionPromptRoot.transform as RectTransform : null;

    /// <summary>初回に基準アンカー位置を捕捉する（以降は再捕捉しない）。</summary>
    void EnsureInteractionPromptBaseCaptured()
    {
        if (m_InteractionPromptBaseCaptured) return;
        RectTransform rt = InteractionPromptRootRect;
        if (rt == null) return;
        m_InteractionPromptBaseAnchoredPos = rt.anchoredPosition;
        m_InteractionPromptBaseCaptured = true;
    }

    /// <summary>現在の退避オフセットぶんだけプロンプトを移動させる（表示中のみ即時反映される）。</summary>
    public Vector2 InteractionPromptCurrentSlideOffset => m_InteractionPromptSlideOffset;

    /// <summary>
    /// InteractionPromptGroup を退避位置（基準 + offset）へ移動する。ItemSlider の SlideTo と同じ挙動。
    /// 非表示中はオフセットのみ保持し、表示時に反映する。
    /// </summary>
    public void SlideInteractionPromptTo(Vector2 offset, float duration)
    {
        EnsureInteractionPromptBaseCaptured();
        m_InteractionPromptSlideOffset = offset;

        RectTransform rt = InteractionPromptRootRect;
        if (rt == null) return;

        m_InteractionPromptPosTween?.Kill();
        Vector2 target = m_InteractionPromptBaseAnchoredPos + offset;
        if (duration <= 0f || !rt.gameObject.activeInHierarchy)
        {
            rt.anchoredPosition = target;
            return;
        }
        m_InteractionPromptPosTween = rt.DOAnchorPos(target, duration).SetEase(Ease.OutQuad).SetLink(gameObject);
    }

    /// <summary>InteractionPromptGroup を基準位置へ戻す。ItemSlider の ReturnToBase と同じ挙動。</summary>
    public void ReturnInteractionPromptToBase(float duration)
    {
        EnsureInteractionPromptBaseCaptured();
        m_InteractionPromptSlideOffset = Vector2.zero;

        RectTransform rt = InteractionPromptRootRect;
        if (rt == null) return;

        m_InteractionPromptPosTween?.Kill();
        if (duration <= 0f || !rt.gameObject.activeInHierarchy)
        {
            rt.anchoredPosition = m_InteractionPromptBaseAnchoredPos;
            return;
        }
        m_InteractionPromptPosTween = rt.DOAnchorPos(m_InteractionPromptBaseAnchoredPos, duration).SetEase(Ease.OutQuad).SetLink(gameObject);
    }

    [Tooltip("シーン内の多言語テキストコンポーネント一覧")]
    public List<MultilingualText> MultilingualTextList = new List<MultilingualText>();

    [Header("タイトルロゴ地域切替（Steam IP地域）")]
    [Tooltip("TitleCanvas 配下のタイトルロゴ Image（Image (1)）")]
    [SerializeField] Image m_TitleLogoImage;

    [Tooltip("日本地域(JP)用タイトルロゴ（Red_v2_SpaceCasinoタイトル）")]
    [SerializeField] Sprite m_TitleLogoSpriteJP;

    [Tooltip("日本以外の地域用タイトルロゴ（Red_v2_PlanetOrbitタイトル）")]
    [SerializeField] Sprite m_TitleLogoSpriteNonJP;

    [Header("フォント・テキスト設定")]
    [Tooltip("ゲーム全体で使用するフォント設定 SO")]
    [SerializeField] FontSettingsSO m_FontSettings;

    [Tooltip("フェーズバナー・ツールチップ用フォント設定 SO")]
    [SerializeField] FontSettingsSO m_PhaseFontSettings;

    [Tooltip("フルスクリーンの多言語表示テキスト SO")]
    [SerializeField] TextDataSO m_ScreenModeLabel_FullScreen;

    [Tooltip("フルスクリーンウィンドウの多言語表示テキスト SO")]
    [SerializeField] TextDataSO m_ScreenModeLabel_FullScreenWindow;

    [Tooltip("ウィンドウモードの多言語表示テキスト SO")]
    [SerializeField] TextDataSO m_ScreenModeLabel_Windowed;

    [Tooltip("品質「高」の多言語表示テキスト SO")]
    [SerializeField] TextDataSO m_QualityLabel_High;

    [Tooltip("品質「中」の多言語表示テキスト SO")]
    [SerializeField] TextDataSO m_QualityLabel_Middle;

    [Tooltip("品質「低」の多言語表示テキスト SO")]
    [SerializeField] TextDataSO m_QualityLabel_Low;

    [Tooltip("品質「オフ」の多言語表示テキスト SO")]
    [SerializeField] TextDataSO m_QualityLabel_Off;

    [Header("プレイヤー・カメラ参照")]
    [Tooltip("プレイヤーキャラクターデータ SO（StarChip 残高など）")]
    [SerializeField] CharaSO m_PlayerData;
    internal int? PlayerChipBalance => m_PlayerData != null ? m_PlayerData.StarChip : null;

    [Tooltip("メインカメラ。null の場合は Camera.main を自動取得")]
    [SerializeField] Camera m_MainCamera;

    [Tooltip("UI 描画専用カメラ")]
    [SerializeField] Camera m_UICamera;

    [Tooltip("ホームシーンのカメラ移動制御コンポーネント")]
    [SerializeField] Home_CameraMoveCtrl m_Home_CameraMoveCtrl;

    [Tooltip("カメラ移動（概観↔惑星）のイージング")]
    [SerializeField] Ease m_CameraMoveEase = Ease.InOutSine;

    [Tooltip("インタラクションのレイキャスト対象レイヤー")]
    [SerializeField] LayerMask m_TargetLayer = -1;

    [Header("ホームシーン UI 参照")]
    [Tooltip("ホームシーン UI 全体を包む CanvasGroup（フェードイン/アウト管理）")]
    [SerializeField] CanvasGroup m_HomeSceneParentCanvasGroup;

    [Tooltip("建築モード UI グループ")]
    [SerializeField] BuildModeUI m_BuildGroup;

    [Tooltip("採掘ダイアログ UI グループ")]
    [SerializeField] MiningUI m_MiningGroup;

    [Tooltip("ショップダイアログ UI グループ")]
    [SerializeField] ShopUI m_ShopGroup;

    [Tooltip("建築配置時にカーソル位置に追従するオブジェクト")]
    [SerializeField] Transform m_BuildCursorObject;

    [Tooltip("建築確認ダイアログの RectTransform")]
    [SerializeField] RectTransform m_BuildConfirmDialogue;

    [Tooltip("惑星オブジェクトの Transform")]
    [SerializeField] Transform m_PlanetTransform;

    [Tooltip("建築プレビュー表示用のサンプル GameObject")]
    [SerializeField] GameObject m_SampleBuildObject;

    [Tooltip("シネマティックレターボックス Image")]
    [SerializeField] Image m_Letterbox;

    [Tooltip("ホールドアイテムインジケータの親 RectTransform")]
    [SerializeField] RectTransform m_HoldIndicatorParent;

    [Tooltip("惑星移動ロード画面のオーバーレイ Image")]
    [SerializeField] Image m_PlanetMoveLoadScreenImg;

    [Tooltip("惑星移動ロード画面のマテリアル")]
    [SerializeField] Material m_PlanetMoveLoadScreenMat;

    [Header("シーン遷移グリッチ演出")]
    [Tooltip("グリッチアウト（遷移開始・画面を歪ませる）の再生時間（秒）")]
    [SerializeField, Min(0f)] float m_SceneTransitionGlitchOutDuration = 0.35f;

    [Tooltip("グリッチイン（新シーン表示・歪みが収まる）の再生時間（秒）")]
    [SerializeField, Min(0f)] float m_SceneTransitionGlitchInDuration = 0.35f;

    Material m_RuntimePlanetMoveLoadScreenMat;

    GameObject m_RuntimeSceneTransitionGlitchCanvasObject;

    Image m_RuntimeSceneTransitionGlitchImage;

    [Header("起動時ブラックスクリーン")]
    [Tooltip("起動時、全ての初期化が完了するまで画面全体を覆う不透明な黒スクリーンの CanvasGroup")]
    [SerializeField] CanvasGroup m_BootBlackScreenCanvasGroup;

    [Tooltip("黒スクリーンのアイリスワイプにかける時間（秒）")]
    [SerializeField, Min(0f)] float m_BootBlackScreenFadeDuration = 0.6f;

    [Tooltip("黒スクリーンのアイリスワイプ用マテリアル（BootIrisWipe）")]
    [SerializeField] Material m_BootBlackScreenMat;

    Material m_RuntimeBootBlackScreenMat;

    [Header("スライドUI")]
    [Tooltip("スライドUI の親 RectTransform")]
    [SerializeField] RectTransform m_SlideUIParent;

    [Tooltip("アイテムスライダーコントローラー")]
    [SerializeField] ItemSliderCtrl m_ItemSliderCtrl;

    [Header("キー割り当て 重複警告表示")]
    [Tooltip("他のアクションと同じキーが割り当てられた場合の背景色")]
    [SerializeField] Color m_KeyBindingConflictColor = Color.red;

    [Tooltip("キー割り当て項目の通常時の背景色")]
    [SerializeField] Color m_KeyBindingDefaultColor = Color.white;

    [Header("チップ表示")]
    [Tooltip("所持チップ数を表示する TMP テキスト")]
    [SerializeField] TextMeshProUGUI m_ChipsHeldTMP;

    [Tooltip("所持チップHUD（CoinDialogue）の CanvasGroup。" +
             "カジノ卓のプレイ中HUD非表示ではここだけ隠さず残す。F11 の一括トグルには従う")]
    [SerializeField] CanvasGroup m_ChipsHudCanvasGroup;

    [Tooltip("チップ増減を浮かせて表示する TMP プレハブ")]
    [SerializeField] TextMeshProUGUI m_ChipsDeltaPrefab;

    [Tooltip("チップ増減テキストを生成する親 RectTransform")]
    [SerializeField] RectTransform m_ChipsDeltaParent;

    [Tooltip("チップ増加時の表示色")]
    [SerializeField] Color m_ChipsDeltaIncreaseColor = Color.green;

    [Tooltip("チップ減少時の表示色")]
    [SerializeField] Color m_ChipsDeltaDecreaseColor = Color.red;

    [Tooltip("チップ表示をカウントアップするアニメーション秒数")]
    [SerializeField] float m_ChipsCountUpDuration = 0.5f;

    [Tooltip("チップ増減テキストが上昇する距離（UI 座標）")]
    [SerializeField] float m_ChipsDeltaMoveDistance = 100f;

    [Tooltip("チップ増減テキストの上昇・フェードアウト秒数")]
    [SerializeField] float m_ChipsDeltaMoveDuration = 1.0f;

    [Tooltip("チップ増減時に一瞬発光させる計器グラフィック（CreamWindow など）")]
    [SerializeField] Graphic[] m_ChipsFlashGraphics;

    [Tooltip("チップ増減時にパンチスケールさせる数字の RectTransform（未設定なら省略）")]
    [SerializeField] RectTransform m_ChipsPunchTarget;

    [Tooltip("増加時の発光色")]
    [SerializeField] Color m_ChipsFlashIncreaseColor = new Color(1f, 0.706f, 0.369f, 1f);

    [Tooltip("減少時の発光色")]
    [SerializeField] Color m_ChipsFlashDecreaseColor = new Color(0.769f, 0.239f, 0.169f, 1f);

    [Tooltip("発光の往復秒数")]
    [SerializeField] float m_ChipsFlashDuration = 0.28f;

    [Tooltip("数字パンチスケールの強さ（0で無効）")]
    [SerializeField] float m_ChipsPunchScale = 0.12f;

    [Header("ビルドアイコン操作")]
    [Tooltip("ビルドアイコンクリック時のスケール倍率")]
    [SerializeField] float m_IconClickScaleMultiplier = 0.9f;

    [Tooltip("ビルドアイコンドラッグ中のアルファ値")]
    [SerializeField] float m_IconDragAlpha = 0.5f;

    [Header("ページ切り替え")]
    [Tooltip("ページ切り替えアニメーション秒数")]
    [SerializeField] float m_PageSwitchDuration = 0.3f;

    [Tooltip("ページ切り替えのイージング")]
    [SerializeField] Ease m_PageSwitchEase = Ease.OutQuad;

    [Tooltip("ページ端ホバーでページ送りが始まるまでの UI 座標割合（0〜1）")]
    [SerializeField] float m_PageEdgeHoverThreshold = 0.1f;

    [Tooltip("ページ端ホバーからページ送りが始まるまでの時間（秒）")]
    [SerializeField] float m_PageEdgeHoverTime = 1.0f;

    [Header("UI 汎用")]
    [Tooltip("無効化されたボタンの色")]
    [SerializeField] Color m_DisabledButtonColor = new Color(0.5f, 0.5f, 0.5f, 1f);

    [Tooltip("ドラッグ中カーソルアイコンのオフセット（UI 座標）")]
    [SerializeField] Vector2 m_CursorIconOffset = new Vector2(0f, 20f);

    [Tooltip("ツールチップとカーソルの間のオフセット（UI 座標）")]
    [SerializeField] Vector2 m_TooltipCursorOffset = new Vector2(15f, -15f);

    [Header("スタートボタン演出")]
    [Tooltip("スタートボタンのホバー・クリックアニメーション秒数")]
    [SerializeField] float m_StartButtonAnimationDuration = 0.2f;

    [Tooltip("スタートボタンのホバー時スケール倍率")]
    [SerializeField] float m_StartButtonHoverScale = 1.2f;

    [Tooltip("スタートボタンのクリック時スケール倍率")]
    [SerializeField] float m_StartButtonClickScale = 0.9f;

    [Tooltip("建築モード切替時のフェードアニメーション秒数")]
    [SerializeField] float m_ArchitectureModeAnimDuration = 0.2f;

    [Header("シーン設定")]
    [Tooltip("true のとき、タイトル UI を表示せずにゲームを即開始する")]
    [SerializeField] bool m_NotDisplayStartMenu;

    /// <summary>
    /// タイトル画面（スタートメニュー）を表示中で、まだゲーム本編に入っていない間 true。
    /// この間はショップ更新・NPC出現・採掘完了などのイベント通知（表示・通知音）を抑制する。
    /// Awake で初期値を確定し、スタート押下（GameStartButtonAsync）で false、
    /// タイトル復帰（InGame_ReturnToTitleAsync）で再び true になる。
    /// DisableDomainReload 環境で static が Play セッションを跨いで残留しても、
    /// HomeScene/CasinoScene の Awake で必ず再設定するため前回値の影響を受けない。
    /// </summary>
    public static bool IsTitleScreenActive { get; private set; }

    /// <summary>
    /// 建築オブジェクトの LOD 距離感を、いまの画面状態から決めて描画側へ伝える。
    /// タイトルは第一印象、概観は惑星全体を眺める用途で、それぞれ専用の距離設定を持つ。
    /// ⚠️ IsTitleScreenActive / onOverviewMode を変えた直後に必ず呼ぶこと。
    ///    呼び忘れても遠景で最下段に落ちないよう BuildObjectBrgRenderer 側に保険はあるが、
    ///    タイトルと概観の区別はここでしか付かない。
    /// </summary>
    void ApplyBuildObjectViewProfile()
    {
        SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer.ViewProfile profile;
        if (IsTitleScreenActive)
            profile = SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer.ViewProfile.Title;
        else if (onOverviewMode)
            profile = SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer.ViewProfile.Overview;
        else
            profile = SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer.ViewProfile.Normal;

        SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer.ApplyViewProfile(profile);
    }

    [Tooltip("セーブデータがない場合に使用するデフォルト言語")]
    [SerializeField] LocalizationLanguage m_DefaultLanguage;

    [Tooltip("true のときカジノシーン専用の制御が有効になる")]
    [SerializeField] bool m_OnCasinoScene;

    [Header("UI Navigation")]
    [Tooltip("UI ナビゲーション入力のデッドゾーン（スティック倒し量）")]
    [SerializeField, Min(0f)] float m_UiNavigationDeadzone = 0.5f;

    [Tooltip("UI ナビゲーション長押し繰り返しが始まるまでの遅延秒数")]
    [SerializeField, Min(0.01f)] float m_UiNavigationRepeatDelay = 0.35f;

    [Tooltip("UI ナビゲーション長押し繰り返し間隔秒数")]
    [SerializeField, Min(0.01f)] float m_UiNavigationRepeatInterval = 0.1f;

    [Tooltip("設定画面での右スティックスクロール速度")]
    [SerializeField, Min(0.01f)] float m_SettingRightStickScrollSpeed = 1.2f;

    readonly List<GameObject> m_CachedNavigationTargets = new List<GameObject>();

    bool m_NavigationTargetsDirty = true;

    [Header("コンテキストメニュー")]
    [Tooltip("配置済みビルドオブジェクトのレイヤーマスク")]
    [SerializeField] LayerMask m_BuildObjectLayer;

    [Tooltip("右クリックコンテキストメニューの RectTransform")]
    [SerializeField] RectTransform m_BuildContextMenu;

    [Tooltip("コンテキストメニュー：移動ボタン")]
    [SerializeField] Button m_ContextMoveButton;

    [Tooltip("コンテキストメニュー：回収ボタン")]
    [SerializeField] Button m_ContextCollectButton;

    [Tooltip("コンテキストメニュー：削除ボタン")]
    [SerializeField] Button m_ContextDeleteButton;

    [Tooltip("コンテキストメニューのカーソルからのオフセット（UI 座標）")]
    [SerializeField] Vector2 m_ContextMenuOffset = new Vector2(20f, 0f);

    [Tooltip("コンテキストメニューのフェードアニメーション秒数")]
    [SerializeField] float m_ContextMenuAnimDuration = 0.2f;

    [Header("Build Anchor Snap Guide")]
    [Tooltip("スナップガイドラインのマテリアル")]
    [SerializeField] Material m_BuildSnapGuideMaterial;

    [Tooltip("スナップガイドラインの幅")]
    [SerializeField, Min(0.001f)] float m_BuildSnapGuideWidth = 0.035f;

    [Tooltip("スナップガイドラインの分割数")]
    [SerializeField, Range(2, 128)] int m_BuildSnapGuideResolution = 32;

    [Tooltip("スナップガイドラインの惑星面からの高さオフセット")]
    [SerializeField, Min(0f)] float m_BuildSnapGuideHeightOffset = 0.05f;

    [Tooltip("スナップのグリッド間隔（角度単位）")]
    [SerializeField] float m_BuildSnapStep = 2.0f;

    [Tooltip("スナップガイドラインの色")]
    [SerializeField] Color m_BuildSnapGuideColor = new Color(0f, 0.9f, 1f, 0.85f);

    [Header("Global Hotkeys")]
    [Tooltip("UI 全体表示/非表示切り替えキー")]
    [SerializeField] Key m_ToggleUiVisibilityKey = Key.F11;

    [Tooltip("スクリーンショット撮影キー")]
    [SerializeField] Key m_ScreenshotKey = Key.F9;

    [Tooltip("フィードバック送信ウィンドウの開閉キー")]
    [SerializeField] Key m_FeedbackKey = Key.F8;

    [Tooltip("UI 表示/非表示切り替えの対象 CanvasGroup 配列")]
    [SerializeField] CanvasGroup[] m_GlobalUiToggleTargets;

    [Tooltip("カジノ惑星滞在中に非表示にするホーム惑星HUDの CanvasGroup 配列（移動ボタン・卓インタラクト表示は含めない）")]
    [SerializeField] CanvasGroup[] m_CasinoPlanetHideTargets;

    [Tooltip("画面中央のレティクル（照準）の CanvasGroup。お絵描き中など画面中央を狙わない場面で一時的に隠す")]
    [SerializeField] CanvasGroup m_CrosshairCanvasGroup;

    [Tooltip("スクリーンショット保存フォルダ名")]
    [SerializeField] string m_ScreenshotFolderName = "Screenshots";

    [Header("カジノ遷移")]
    [Tooltip("カジノへ行くボタン。NPC 会話中は無効化される")]
    [SerializeField] Button m_GoCasinoButton;

    [Header("惑星間カメラ移動（1シーン運用）")]
    [Tooltip("true のときシーンロードではなくカメラ移動でカジノ惑星と往復する")]
    [SerializeField] bool m_UseSingleScenePlanetTravel = false;

    [Tooltip("true のとき、到着後に出発元の惑星を停止して軽量化する")]
    [SerializeField] bool m_SuspendDepartedPlanet = true;

    [Tooltip("true のとき、出発元の惑星を非アクティブ化せず「遠景モード」で空に残す（挙動は止めて描画だけ残す）。"
        + "false にすると従来どおり丸ごと非アクティブ化する")]
    [SerializeField] bool m_KeepDepartedPlanetVisible = true;

    [Tooltip("HomeScene 内に配置したカジノ惑星（静的惑星モードの PlanetCtrl）")]
    [SerializeField] PlanetCtrl m_CasinoPlanetCtrl;
    public PlanetCtrl CasinoPlanet => m_CasinoPlanetCtrl;

    [Tooltip("カジノ惑星の着地地点（Portal_Base 中央に置いた PlayerSpawnPoint）。未割当なら従来どおり出発惑星側の面へ降りる")]
    [SerializeField] Transform m_CasinoPlanetSpawnPoint;

    [Tooltip("惑星間フライトの秒数")]
    [SerializeField, Min(0.1f)] float m_PlanetTravelDuration = 4.0f;

    [Tooltip("到着時の惑星表面からのカメラ高さ")]
    [SerializeField, Min(1f)] float m_PlanetTravelHoverHeight = 10f;

    [Tooltip("惑星間フライトのイージング")]
    [SerializeField] Ease m_PlanetTravelEase = Ease.InOutSine;

    [Tooltip("カジノ惑星滞在中に再生するBGM")]
    [SerializeField] BgmType m_CasinoPlanetBgmType = BgmType.Casino;

    [Header("惑星間ワープ演出")]
    [Tooltip("true のとき惑星間移動をワープ演出（加速→テレポート→減速）で行う。false は従来のフライト移動")]
    [SerializeField] bool m_UseWarpTravel = true;

    [Tooltip("ワープオーバーレイ用シェーダー（UI/SpaceCasino/PlanetWarpOverlay）")]
    [SerializeField] Shader m_WarpOverlayShader;

    [Tooltip("加速フェーズの秒数（星流しストリークが立ち上がる）")]
    [SerializeField, Min(0.05f)] float m_WarpAccelDuration = 0.45f;

    [Tooltip("フラッシュが画面を覆いきるまでの秒数")]
    [SerializeField, Min(0.05f)] float m_WarpFlashInDuration = 0.15f;

    [Tooltip("フラッシュ保持秒数（この間にカメラがテレポートする）")]
    [SerializeField, Min(0f)] float m_WarpHoldDuration = 0.2f;

    [Tooltip("フラッシュ明け〜減速着地の秒数")]
    [SerializeField, Min(0.05f)] float m_WarpDecelDuration = 0.5f;

    // ワープオーバーレイのランタイム資源（グリッチ遷移と同じ生成・破棄パターン）
    Material m_RuntimeWarpOverlayMat;

    GameObject m_RuntimeWarpOverlayCanvasObject;

    Image m_RuntimeWarpOverlayImage;

    // カジノ惑星に滞在中かどうか（1シーン運用時のみ使用）
    SpaceCasino.RabbitHomeworld.GamePlanetId m_CurrentPlanetId;
    bool m_IsAtCasinoPlanet
    {
        get => m_CurrentPlanetId == SpaceCasino.RabbitHomeworld.GamePlanetId.Casino;
        set => m_CurrentPlanetId = value ? SpaceCasino.RabbitHomeworld.GamePlanetId.Casino : SpaceCasino.RabbitHomeworld.GamePlanetId.Home;
    }
    public bool IsAtCasinoPlanet => m_IsAtCasinoPlanet;
    public SpaceCasino.RabbitHomeworld.GamePlanetId CurrentPlanetId => m_CurrentPlanetId;
    public bool IsAtHomePlanet => m_CurrentPlanetId == SpaceCasino.RabbitHomeworld.GamePlanetId.Home;

    /// <summary>
    /// 惑星間移動アニメーション中かどうか。移動中はカメラ操作・入力を全面ブロックするため
    /// Home_CameraMoveCtrl から参照する。
    /// </summary>
    public bool IsMovingToPlanet => m_IsMovingToPlanet;

    /// <summary>
    /// ホーム惑星の緑化段階アップのカットシーン再生中かどうか。
    /// HomePlanetGrowthCutsceneDirector が設定する。
    /// </summary>
    public bool IsGrowthCutscenePlaying { get; set; }

    /// <summary>
    /// 何らかのカットシーンで入力を全面ブロックすべきかどうか。
    /// 惑星間移動・緑化演出・タイトル↔惑星の遷移（降下／上昇）のいずれでも true になる。
    /// </summary>
    public bool IsCinematicInputBlocked =>
        m_CinematicInputBlockDepth > 0 || m_IsMovingToPlanet || IsGrowthCutscenePlaying;

    /// <summary>
    /// 入力ブロックの入れ子の深さ。BeginCinematicInputBlock / EndCinematicInputBlock で増減する。
    /// ⚠️ 単純な bool にしてはならない。タイトル復帰は「ホーム帰還 → 上昇」と入れ子で
    ///    ブロックを張るため、内側の End で解除されると外側の演出中に操作が通ってしまう。
    /// </summary>
    int m_CinematicInputBlockDepth;

    /// <summary>
    /// ブロック中に無効化した EventSystem。解除時に同じインスタンスを再有効化するために保持する。
    /// ⚠️ 解除時に EventSystem.current から引き直してはならない。
    ///    enabled = false にした時点で Unity は EventSystem.current を null にするため、
    ///    current 経由では対象を見失い、UIが無効のまま二度と戻らなくなる（実測で確認済み）。
    /// </summary>
    EventSystem m_CinematicBlockDisabledEventSystem;

    /// <summary>
    /// カジノ卓のゲームセッション中かどうか。CasinoTableSessionCtrl が設定し、
    /// Home_CameraMoveCtrl が入力ゲートとして参照する（セッション中はゲーム側カメラが入力を担当するため）。
    /// プロパティ名は第2段階の入力ゲート実装（Home_CameraMoveCtrl 4箇所）をそのまま流用するため変更しない。
    /// </summary>
    public bool IsCasinoPlazaModeActive { get; set; }

    [Header("Radial Menu")]
    [Tooltip("ラジアルメニューのルート RectTransform")]
    [SerializeField] RectTransform m_RadialMenuRoot;

    [Tooltip("ラジアルメニューの表示/非表示を制御する CanvasGroup")]
    [SerializeField] CanvasGroup m_RadialMenuCanvasGroup;

    [Tooltip("ラジアルメニューの項目リスト")]
    [SerializeField] List<RadialMenuItem> m_RadialMenuItems = new List<RadialMenuItem>();

    [Tooltip("true のとき項目を自動的に円形配置する")]
    [SerializeField] bool m_RadialMenuAutoLayout = true;

    [Tooltip("ラジアルメニュー項目の中心からの距離（UI 座標）")]
    [SerializeField] float m_RadialMenuItemRadius = 140f;

    [Tooltip("ラジアルメニューのフェードイン/アウト秒数")]
    [SerializeField] float m_RadialMenuFadeDuration = 0.12f;

    [Tooltip("ラジアルメニュー項目ハイライトのアニメーション秒数")]
    [SerializeField] float m_RadialMenuHighlightDuration = 0.12f;

    [Tooltip("ラジアルメニュー項目ハイライト時のスケール倍率")]
    [SerializeField] float m_RadialMenuDefaultHighlightScale = 1.16f;

    [Tooltip("概観カメラ切り替え項目のラベル文字列")]
    [SerializeField] string m_RadialMenuOverviewCameraLabel = "Overview Camera";

    [Tooltip("惑星カメラ切り替え項目のラベル文字列")]
    [SerializeField] string m_RadialMenuPlanetCameraLabel = "Planet Camera";

    [Tooltip("ラジアルメニュー表示時のイージング")]
    [SerializeField] Ease m_RadialMenuShowEase = Ease.OutQuad;

    [Tooltip("ラジアルメニュー項目ハイライト時のイージング")]
    [SerializeField] Ease m_RadialMenuHighlightEase = Ease.OutBack;

    [Header("NPC インタラクション")]
    [Tooltip("NPC レイキャスト対象レイヤーマスク")]
    [SerializeField] LayerMask m_NpcLayer;

    [Tooltip("NPC との会話開始距離")]
    [SerializeField, Min(0.1f)] float m_NpcInteractionDistance = 8f;

    [Tooltip("NPC インタラクション範囲のギズモ色")]
    [SerializeField] Color m_NpcInteractionRangeColor = new Color(0f, 0.8f, 1f, 0.35f);

    [Tooltip("NPC 会話ダイアログ UI グループ")]
    [SerializeField] NpcDialogueUI m_NpcDialogueGroup;

    [Tooltip("シーンで使用する NPC 会話データ SO の一覧")]
    [SerializeField] List<NpcDialogueDataSO> m_NpcDialogueDataList = new List<NpcDialogueDataSO>();

    bool m_ShowBuildConfirmDialogue;

    bool m_isMovingToggleCamera;

    bool m_IsTooltipVisible;

    GameObject m_TooltipSourceObject;

    int m_GameplayCameraRestoreVersion;

    // 建築モード プレビュー関連
    GameObject m_BuildPreviewObject;

    GameObject m_SnapAnchorObject;

    LineRenderer m_BuildSnapGuideLine;

    Material m_BuildSnapGuideRuntimeMaterial;

    float m_BuildPreviewRotationAngle = 0f;

    bool m_IsBuildRightClickRotating;

    const float BUILD_ROTATE_STEP = 45f;

    Vector3 m_SavedCameraPosition;

    Vector3 m_SavedCameraRotation;

    RectTransform[] m_HoldItemRects;

    CanvasGroup[] m_HoldItemGroups;

    Texture2D m_ScreenTexture;

    int m_PreviousChipCount;

    bool m_IsFirstApply = true;

    int m_CurrentPage;

    int m_TotalPages;

    RectTransform[] m_BackIconSlots;

    BuildIconCtrl[] m_BuildIcons;

    BuildObjectData m_SelectedBuildObject;

    int m_SelectedGlobalIndex = -1;

    bool m_IsPageSwitching;

    Ray m_LastNpcInteractionRay;

    bool m_HasLastNpcInteractionRay;

    Color m_OriginalUpButtonColor;

    Color m_OriginalDownButtonColor;

    int m_DraggingFromGlobalIndex = -1;

    bool m_IsShowBuildDialogue;

    bool m_IsShowMiningDialogue;

    bool m_IsShowShopDialogue;

    int m_ShopSelectedQuantity = 1;

    ShopManager m_ShopManager;

    bool m_ShopManagerEventsSubscribed;

    NpcSpawnManager m_NpcSpawnManager;

    bool m_NpcSpawnManagerEventsSubscribed;

    readonly List<RaycastResult> m_UiRaycastResults = new List<RaycastResult>();

    readonly RaycastHit[] m_BuildObjectRaycastHits = new RaycastHit[32];

    int m_GameplayMenuClosedFrame = -1;

    bool m_IsMovingToPlanet;

    System.Collections.Generic.List<MineStatusCtrl> m_MineStatusList = new System.Collections.Generic.List<MineStatusCtrl>();

    MineStatusCtrl m_SelectedMineStatus;

    // 既存配置オブジェクトの移動モード
    GameObject m_MovingPlacedObject;

    int m_MovingPlacedObjectDataIndex = -1;

    bool m_IsMovingExistingObject;

    int m_BuildPlacementStartedFrame = -1;

    Vector3 m_MovingPlacedObjectOriginalPosition;

    Quaternion m_MovingPlacedObjectOriginalRotation;

    // 移動前の経路探索用の影響範囲（外接球）。動かしたあとでは取り直せないので掴んだ時点で控える。
    // 半径が0以下なら未取得（PlanetCtrl 側が新位置の半径で代用する）
    Vector3 m_MovingPlacedObjectOriginalAreaCenter;

    float m_MovingPlacedObjectOriginalAreaRadius;

    // 掴み中として物理・配置判定・経路探索・セーブから外している配置物の UniqueId。
    // null/空 は掴んでいない。実体が他プレイヤーに撤去されても解除できるよう、
    // GameObject 参照ではなく ID で持つ
    string m_GrabExclusionUniqueId;

    // 上の掴みを始めた場所が家の屋内だったか。
    // ⚠️ 解除のときに IsInsideHouse を見てはいけない。掴んだまま屋外へ引き戻される経路
    //    （ForceExitOutdoor）があるため、そのとき解除要求が屋外の同期へ飛び、
    //    屋内の掴みが解けないまま残る（その家具は当たり判定が切られたままになる）。
    bool m_GrabExclusionWasHouseInterior;

    // 惑星マテリアルプロパティブロック
    Renderer m_PlanetRenderer;

    MaterialPropertyBlock m_PlanetMPB;

    Tween m_ArchitectureModeTween;

    // 右クリックコンテキストメニュー
    public bool IsContextMenuVisible { get; private set; }

    public bool IsCameraToggleMoving => m_isMovingToggleCamera;

    bool m_IsContextMenuEnabled = false;

    GameObject m_ContextMenuTargetObject;

    int m_ContextMenuTargetDataIndex = -1;

    CanvasGroup m_ContextMenuCanvasGroup;

    Sequence m_ContextMenuSequence;

    GameObject m_ContextMenuHighlightedObject;

    // 建築モードで選択中に BRG 描画から一時的に外したオブジェクト（値は復帰用の DataIndex）
    readonly Dictionary<GameObject, int> m_BrgDetachedForSelection = new Dictionary<GameObject, int>();

    // 右クリック／スナップ元の選択判定は BuildObjectSelection（共通処理）が担当する。
    // 走査用のバッファもそちらが持つので、ここには置かない。

    // 建築可否判定のキャッシュ（位置・回転が変わったフレームだけ再判定する）
    GameObject m_BuildPlacementValidityTarget;

    Vector3 m_BuildPlacementValidityPosition;

    Quaternion m_BuildPlacementValidityRotation;

    bool m_BuildPlacementValidityCached;

    bool m_BuildPlacementValidityResult;

    string m_BuildPlacementValidityReason;

    bool m_IsGlobalUiHidden;

    readonly List<CanvasGroupSnapshot> m_GlobalUiSnapshots = new List<CanvasGroupSnapshot>();

    // SlideUIGroup（m_SlideUIParent）配下の CanvasGroup 収集用の再利用バッファ
    readonly List<CanvasGroup> m_SlideUiCanvasGroupBuffer = new List<CanvasGroup>();

    // カジノ惑星滞在中のホームHUD非表示状態と退避スナップショット（m_GlobalUi系とは独立）
    bool m_IsCasinoPlanetHomeUiHidden;

    readonly List<CanvasGroupSnapshot> m_CasinoPlanetUiSnapshots = new List<CanvasGroupSnapshot>();

    // レティクル単体の一時非表示状態（m_GlobalUi系とは操作対象を分ける。詳細は SetCrosshairSuppressed）
    bool m_IsCrosshairSuppressed;

    bool m_CrosshairActiveBeforeSuppress;

    int m_RadialMenuSelectedIndex = -1;

    bool m_IsRadialMenuVisible;

    Tween m_RadialMenuFadeTween;

    Action<InputAction.CallbackContext> m_SettingDialoguePerformedHandler;

    CancellationTokenSource m_BuildDialogueCts;

    CancellationTokenSource m_MiningDialogueCts;

    CancellationTokenSource m_ShopDialogueCts;

    CancellationTokenSource m_RefreshNotificationCts;

    CancellationTokenSource m_NpcSpawnNotificationCts;

    public event Action<BuildObjectData> OnBuildObjectPlaced;

    public event Action OnBuildCancelled;

    /// <summary>建築以外の経路（デバッグ追加・回収・ショップ購入）でインベントリ内容が変化したときに発火する</summary>
    public event Action OnInventoryChanged;

    bool[] m_IsButtonHovered;

    bool[] m_IsButtonPressed;

    Tween[] m_ButtonScaleTweens;

    Tween[] m_ButtonAlphaTweens;

    Resolution[] m_SupportedResolutions;

    int m_PreviousResolutionIndex;

    FullScreenMode m_PreviousScreenMode;

    int m_PreviousFramerate;

    /// <summary>
    /// 現在 NPC 会話中かどうかを外部スクリプト（Home_CameraMoveCtrl など）が参照するためのプロパティ
    /// </summary>
    public bool IsNpcDialogueActive => m_IsNpcTalking;

    public bool IsBuildPlacementCameraRotating => m_IsBuildRightClickRotating;

    public bool IsGameplayMenuUiActive =>
        m_IsShowBuildDialogue || m_IsShowMiningDialogue || m_IsShowShopDialogue || m_IsSessionHudDialogOpen;

    public bool IsCameraControlBlockedByUi =>
        IsGameplayMenuUiActive ||
        (m_TerrainActive && (m_TerrainApplying || m_TerrainControlsFocused ||
            (m_TerrainHeightInput != null && m_TerrainHeightInput.isFocused))) ||
        IsContextMenuVisible ||
        m_IsGameMenuVisible ||
        m_IsFeedbackVisible ||
        // ⚠️ コードで組み立てるモーダル（配布一覧・家の入室確認）もここに入れること。
        //    これらは UI の暗幕でクリックは塞ぐが、ワールドへの Physics レイは別経路なので、
        //    入れないと開いている裏で NPC 会話・お絵描き・家の出入りが成立してしまう。
        m_IsGiftPanelOpen ||
        m_IsHouseConfirmOpen ||
        // 家のミニゲームも同じ理由でここに入れる（全画面 UI だがワールドへのレイは別経路）
        SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying ||
        IsSettingOrLanguageDialogueActive();

    // NPC 会話状態
    bool m_IsNpcTalking = false;

    NpcDialogueDataSO m_CurrentNpcDialogue;

    string m_CurrentEntryId;

    string m_CurrentNpcId;

    /// <summary>話しかけた NPC の個体。同 Id の群れから会話・捕獲の相手を取り違えないために持つ</summary>
    SpaceCasino.NPC.NPCBrain m_CurrentNpcBrain;

    bool m_IsWaitingChoiceInput;

    /// <summary>
    /// 「いいよ！」を押したあとの一言（台本の 05 行）を表示中で、この会話が閉じたら捕獲へ進むか。
    /// ⚠️ 承諾はもう押されているので、どの経路で会話が閉じても捕獲は必ず走らせる。
    /// </summary>
    bool m_PendingNpcCaptureOnDialogueEnd;

    bool m_NpcDialogueJustStarted;

 // 会話開始フレームのクリック二重実行防止

    // 設定画面を開いたときの前の状態（Close時のリバート用）
    // 音量（Master/BGM/SE）は即時反映・即時保存に変更したため、スナップショット／リバート対象から除外している。
    float m_PreviousMouseSensitivity;

    float m_PreviousGamepadSensitivity;

    int m_PreviousFov;

    LocalizationLanguage m_CurrentLanguage;

    [SerializeField] CasinoTextTableSO m_CasinoTextTable;

    [Tooltip("セーブスロット選択画面の文言。未設定のものは日本語の既定値が出る")]
    [SerializeField] SaveSlotSelectTextSet m_SaveSlotTexts = new SaveSlotSelectTextSet();

    [Tooltip("ショップ右ペインの未選択時プレースホルダ文言（「商品を選択してください」）")]
    [SerializeField] TextDataSO m_ShopSelectPromptText;

    [Tooltip("労働部屋カルテの未選択時プレースホルダ文言（「作業員を選択してください」）")]
    [SerializeField] TextDataSO m_MiningSelectPromptText;

    [Tooltip("建築ダイアログ説明ペインの未選択時プレースホルダ文言（「建築物を選択してください」）")]
    [SerializeField] TextDataSO m_BuildSelectPromptText;

    [SerializeField] BgmType m_SceneBgmType = BgmType.Casino;
    [SerializeField] BgmType m_TitleScreenBgmType = BgmType.Title;

    string GetLocalizedCasinoText(TextDataSO so, string fallback)
    {
        if (so == null) return fallback;
        string text = so.GetText(m_CurrentLanguage);
        return string.IsNullOrEmpty(text) ? fallback : text;
    }

    /// <summary>
    /// コードで文言を差し込むテキストへ、現在の言語のフォントを当てる。
    ///
    /// MultilingualText は「SOの文言をそのまま流し込む」静的ラベル専用で、フォント適用も
    /// その中で行われる。書式や状態で文言が変わる動的テキストには付けられない（言語切替の
    /// たびに文言を上書きされてしまう）ため、フォントだけをここで補う。
    /// UpdateCasinoButtonLabel と同じ扱い。
    /// </summary>
    public void ApplyLocalizedFont(TMP_Text target)
    {
        if (target == null) return;
        TMP_FontAsset font = m_FontSettings != null ? m_FontSettings.GetFont(m_CurrentLanguage) : null;
        if (font != null) target.font = font;
    }

    KeyBindingController m_KeyBindingCtrl;

    CancellationTokenSource m_KeyBindingCts;

    InputAction m_ToggleUiVisibilityAction;

    InputAction m_ScreenshotAction;

    InputAction m_FeedbackAction;

    // UI入力もコード生成Actionに集約し、マウス/キーボード/ゲームパッドを同じ経路で扱う。
    InputAction m_UiPointAction;

    InputAction m_UiNavigateAction;

    InputAction m_UiSecondaryNavigateAction;

    InputAction m_InteractAction;

    InputAction m_CancelAction;

    InputAction m_BuildRotateClockwiseAction;

    InputAction m_BuildRotateCounterClockwiseAction;

    InputAction m_BuildCameraRotateAction;

    InputAction m_BuildCameraLookAction;

    InputAction m_BuildAnchorSnapAction;

    InputAction m_ContextMenuAction;

    bool m_LastUiInputUsesPointer = true;

    [Header("入力デバイス検出")]
    [Tooltip("現在アクティブな入力デバイスグループ（ReadOnly）")]
    [SerializeField, ReadOnly] InputDeviceGroup m_ActiveInputDeviceGroup = InputDeviceGroup.Unknown;

    InputDevice m_LastInputDevice;

    bool m_InputDeviceDetectionRegistered;

    bool m_StartControlTabListenerRegistered;

    bool m_InGameControlTabListenerRegistered;

    InputDeviceGroup m_LastPresentedInputDeviceGroup = InputDeviceGroup.Unknown;

    Vector2 m_LastUiNavigationDirection;

    bool m_LastUiNavigationWasSecondary;

    float m_NextUiNavigationTime;

    bool m_WaitForStartMenuNavigationRelease;

    int m_SettingNavigationRootId;

    SettingNavigationRegion m_SelectedSettingRegion = SettingNavigationRegion.None;

    bool m_SettingDetailNavigationActive;

    int m_SettingDetailExitFrame = -1;

    bool m_SettingRightStickScrollActive;

    // ドロップダウン展開中、SettingItemHighlight を展開項目へ追従表示しているかどうか。
    bool m_SettingDropdownItemHighlightActive;

    // ドロップダウン展開中に生成する、項目追従用の SettingItemHighlight 複製（リストと一緒に破棄される）。
    RectTransform m_SettingDropdownHighlightClone;

    Tween m_SettingAutoScrollTween;

    // 設定画面を開いた直後、実際にUIナビゲーション入力が行われるまでハイライト表示を抑制する。
    bool m_SuppressSettingRegionHighlightUntilNavigation;

    int m_LanguageNavigationRootId;

    LanguageNavigationRegion m_SelectedLanguageRegion = LanguageNavigationRegion.None;

    bool m_LanguageDetailNavigationActive;

    GameObject m_NavigationHoveredObject;

    bool m_NavigationHoveredObjectHasPointerHover;

    bool m_SettingNavigationEventsSuppressed;

    bool m_PreviousSendNavigationEvents = true;

    EventSystem m_SettingSuppressedEventSystem;

    readonly Dictionary<Transform, Vector3> m_CasinoNavigationHighlightScales = new Dictionary<Transform, Vector3>();

    readonly Dictionary<Transform, Tween> m_CasinoNavigationHighlightTweens = new Dictionary<Transform, Tween>();

    readonly Dictionary<Transform, Vector3> m_HomeNavigationHighlightScales = new Dictionary<Transform, Vector3>();

    readonly Dictionary<Transform, Tween> m_HomeNavigationHighlightTweens = new Dictionary<Transform, Tween>();

    readonly Dictionary<TMP_Text, string> m_ShopPurchaseOriginalTmpLabels = new Dictionary<TMP_Text, string>();

    readonly Dictionary<Text, string> m_ShopPurchaseOriginalLegacyLabels = new Dictionary<Text, string>();

    readonly Dictionary<TMP_Text, string> m_PlayCardRuleDecisionOriginalLabels = new Dictionary<TMP_Text, string>();

    readonly Dictionary<RectTransform, RectTransform> m_ItemHighlightOriginalParents = new Dictionary<RectTransform, RectTransform>();

    readonly Dictionary<RectTransform, int> m_ItemHighlightOriginalSiblingIndexes = new Dictionary<RectTransform, int>();

    readonly Dictionary<int, GameObject> m_LastSelectedByScope = new Dictionary<int, GameObject>();

    readonly HashSet<string> m_RuntimeControllerBindingKeys = new HashSet<string>();

    bool m_RuntimeControllerBindingRefreshQueued = true;

    bool m_UiNavigationSubmittedThisFrame;

    GameObject m_GamepadAnimatedSubmitTarget;

    int m_InGameSettingMenuOpenedFrame = -1;

    public bool IsGamepadActive => m_ActiveInputDeviceGroup == InputDeviceGroup.Gamepad;

    public bool IsKeyboardMouseActive => m_ActiveInputDeviceGroup == InputDeviceGroup.KeyboardMouse;

    public bool IsPlayCardRuleReadyShortcutActive => TryGetPlayCardRuleDecisionTarget(out _);

    void Awake()
    {
        if (m_OnCasinoScene)
            m_CurrentPlanetId = SpaceCasino.RabbitHomeworld.GamePlanetId.Casino;
        BindOasEditableHud();
        SetInteractionReticle(null);
        if (StartScene.StartSceneParentCanvasGroup != null &&
            StartScene.TitleLogo != null)
        {
            StartScene.StartSceneParentCanvasGroup.alpha = 0;
            StartScene.TitleLogo.alpha = 0;
        }

        bool isReturningFromCasino = StartSceneManager.Instance != null && StartSceneManager.Instance.ReturnedFromCasino;

        // タイトル画面を実際に表示する経路でのみ通知抑制を有効にする。
        // カジノシーン・タイトル非表示デバッグ起動・カジノ帰還（即インゲーム）は最初からゲーム本編扱い。
        IsTitleScreenActive = !m_OnCasinoScene && !m_NotDisplayStartMenu && !isReturningFromCasino;

        // 物語の吹き出し（タイトル）。
        // ⚠️ 上は条件式の代入で false になり得る（カジノシーンからの起動・スタートメニュー
        //    非表示デバッグ起動・カジノからの帰還）。無条件に通知すると、タイトル画面が
        //    出ていない起動でもタイトル用の吹き出しが出る。
        // ⚠️ この時点では StoryDirector がまだ起きていないことがあり、その場合は false が返る。
        //    受け取ってもらえなかったぶんは InitializeStory が通知し直す。
        if (IsTitleScreenActive)
        {
            m_StoryTitleShownNotified = SpaceCasino.Story.StoryDirector.Notify(
                SpaceCasino.Story.StoryTriggerId.TitleShown);
        }

        ApplyBuildObjectViewProfile();

        if (m_BootBlackScreenCanvasGroup != null)
        {
            if (isReturningFromCasino)
            {
                // カジノから戻った場合はシーン遷移グリッチ演出が既に画面切り替えを担っているため、
                // 起動時ブラックスクリーン・アイリスワイプは表示しない
                m_BootBlackScreenCanvasGroup.alpha = 0f;
                m_BootBlackScreenCanvasGroup.gameObject.SetActive(false);
            }
            else
            {
                m_BootBlackScreenCanvasGroup.alpha = 1f;
                m_BootBlackScreenCanvasGroup.gameObject.SetActive(true);

                // シェーダーの初回コンパイル・マテリアル適用によるヒッチを、
                // ワイプ開始時ではなくロード待機中（黒画面でまだ何も見えていない間）に発生させておく
                if (m_BootBlackScreenMat != null &&
                    m_BootBlackScreenCanvasGroup.TryGetComponent<Image>(out var blackScreenImage))
                {
                    m_RuntimeBootBlackScreenMat = Instantiate(m_BootBlackScreenMat);
                    m_RuntimeBootBlackScreenMat.SetFloat("_AspectRatio", (float)Screen.width / Screen.height);
                    m_RuntimeBootBlackScreenMat.SetFloat("_Progress", 0f);
                    blackScreenImage.material = m_RuntimeBootBlackScreenMat;
                }
            }
        }

        // タイトルボタンのマテリアルInstantiate・初回シェーダー適用によるヒッチを、
        // アイリスワイプ再生中ではなくロード待機中に発生させておく
        InitializeStartButtonStates();
    }

    void Start()
    {
        SetInit().Forget();
        InitializeMultiplayerSessionHooks();
        AutoStartLocalTestSessionAsync().Forget();

        // 入力アイコンのフォントは <font> タグで名指しするため、先に名前を登録しておく。
        m_InputPromptIconSet?.Initialize();

        // チュートリアルは内部でセーブの読込完了を待つので、ここで着火して構わない。
        if (m_TutorialQuestCtrl != null)
            m_TutorialQuestCtrl.Initialize(this);

        // 物語の吹き出しも同じく、セーブの読込完了は StoryDirector 側で待つ。
        InitializeStory();

        // 配布アイコンの表示条件を定期的に見直す（UIcanvasCtrl.Gift.cs）。
        // セーブの読込完了も惑星への着地も内部で見るので、ここで着火してよい。
        RunGiftHudLoopAsync().Forget();
    }

    async UniTask SetInit()
    {
        if (m_MainCamera == null)
        {
            m_MainCamera = Camera.main;
        }

        // シーン切替後の無音区間をできるだけ短くするため、SaveManagerの非同期初期化・言語適用より前にBGM再生を開始する。
        // startsInGameの判定に使うフィールドはいずれもInspector設定値またはStartSceneManagerの即時参照可能な値のため、
        // SaveManagerの初期化完了を待つ必要はない。
        // カジノシーン、タイトル非表示設定、カジノから戻った直後はインゲームBGMを再生する。
        bool startsInGame = m_OnCasinoScene ||
            m_NotDisplayStartMenu ||
            (StartSceneManager.Instance != null && StartSceneManager.Instance.ReturnedFromCasino);
        AudioManager.Instance?.PlayBgm(startsInGame ? m_SceneBgmType : m_TitleScreenBgmType);

        // ブートログを初期化と並走させる。各行は以降の ReportBootStage() が上げた段階を待って出るため、
        // ここより後ろで開始すると「初期化の進行度」ではなくただの飾りになる。
        StartBootPostSequence();

        // サムネイル撮影中に HUD を隠す手続きを差し替える（シーン再ロードのたびに張り直す）
        RegisterThumbnailHudHook();

        InitializeGlobalHotkeyActions();
        InitializeFeedbackUi();
        InitializeUiInputActions();
        EnsureInGameSettingAction(Fixed?.SettingSet);
        EnsureKeyBindingController();
        InitializeSettingDropdowns();
        InGame_InitializeSettingDropdowns().Forget();

        SetInGameSettingActionEnabled(ShouldEnableInGameSettingAction());

        InitHoldItems();
        BindCasinoGameUi();
        CameraManager.Instance.UICanvasCtrl = this;

        // ⚠️ ミニマップは OnEnable で UIcanvasCtrl から抑制状態を取り直すが、
        //    参照が入るのはこの行なので、それより先に有効化されたぶんはここで配り直す。
        //    参照が揃った瞬間が、通知を待たない唯一の同期点になる
        UpdateMinimapUiSuppression();

        SubscribeShopManagerEvents();
        SubscribeNpcSpawnManagerEvents();

        if (SaveManager.Instance != null)
        {
            await SaveManager.Instance.InitializeAsync();

            // スロット選択でスロットを切り替えたときは、シーンを作り直したうえでその番号を読む。
            // ⚠️ 予約は必ずここで消費すること。残すと以後のシーン再ロード
            //    （マルチ参加・切断復帰）まで同じ番号に引きずられる。
            int bootSlot = ConsumePendingSaveSlot();
            if (bootSlot <= 0) bootSlot = SaveManager.Instance.ResolveBootSlot();

            // ⚠️ セーブの有無は LoadAsync より前に見ること。新規セーブのとき LoadCoreAsync が
            //    内部で SaveAsync() を走らせるので、読込後に見ると必ず「存在する」になる。
            ReportBootSaveSlotExisted(bootSlot > 0 && SaveManager.Instance.SlotExists(bootSlot));
            ReportBootStage(BootStage.SaveInitialized);

            if (bootSlot > 0)
            {
                await SaveManager.Instance.LoadAsync(bootSlot);
            }
            else
            {
                // セーブが1つも無い初回起動。固定シードの惑星をタイトル背景として組み立てるだけで、
                // ディスクには何も書かない。スロットを選んだ時点でシーンごと作り直す。
                await SaveManager.Instance.LoadTitleShowcaseAsync();
            }

            ReportBootStage(BootStage.SaveLoaded);
        }
        else
        {
            // SaveManager が居ない経路（デバッグ起動等）でもブートログを進める。
            // ここを報告しないと、ログが打ち切り時刻まで同じ行で止まったままになる。
            ReportBootStage(BootStage.SaveLoaded);
        }

        // ソロプレイ中に招待を受諾した場合、UIcanvasCtrl.JoinFromInGameAsync が参加予約を積んで
        // HomeScene を再ロードする。SteamLobbyService は dontDestroyOnLoad で Start() が
        // 二度と走らないため、シーン側であるここから消化を促す（未予約なら即 return する）。
        SpaceCasino.Network.SteamLobbyService.Instance?.TryConsumePendingLobby();

        // SaveManager 初期化完了後に ShopManager が生成される場合への対応。
        // m_ShopManagerEventsSubscribed が true なら内部で即 return するので二重登録は起きない。
        SubscribeShopManagerEvents();

        // 設定をロード後に言語を適用
        SettingsData settings = SaveManager.Instance?.GetSettings();
        if (settings != null)
        {
            // 初回起動（config.dat 新規作成）時は OS のシステム言語をデフォルトにする
            if (SaveManager.Instance.IsFirstConfigBoot)
            {
                settings.Language = (int)GetSystemDefaultLanguage();
                SaveManager.Instance.SaveConfigAsync().Forget();
            }
            m_CurrentLanguage = (LocalizationLanguage)settings.Language;
            ApplySavedKeyBindingOverrides(settings.KeyBindingOverridesJson);
        }
        else
        {
            m_CurrentLanguage = m_DefaultLanguage;
        }

        ApplyLanguage(m_CurrentLanguage);

        // Steamのプレイ地域に応じてタイトルロゴを差し替える（Steam初期化済みのこの時点で1回だけ評価）
        ApplyTitleLogoByRegion();

        InitializeLanguageScrollRect();
        ReportBootStage(BootStage.LanguageApplied);

        // LoadAsync完了後にインベントリを初期化（セーブデータ反映済みの状態で）
        InitBuildInventory();
        InitShopQuantitySelector();
        EnsureMockBHudTheme();
        InitializeInventoryHud();

        ApplyChipsHeldUI();
        ApplyMineStatusText();
        RebuildMineStatusList();
        InitializeMockBHud();
        InitFixedTrigger();

        // NpcDataRegistry が SetInit より後に生成されるケースへの対応として
        // ここでも購読を確実に行う（OnEnable 時点で Instance が null だった場合のフォールバック）
        var registry = SpaceCasino.NPC.NpcDataRegistry.Instance;
        if (registry != null)
        {
            registry.OnDataChanged -= OnNpcDataChanged;
            registry.OnDataChanged += OnNpcDataChanged;
        }

        m_IsContextMenuEnabled = true;

        // 惑星メッシュのスキャン・復元が完了するまで待機し、タイトル表示前の背景状態を保証する。
        if (m_PlanetTransform != null && m_PlanetTransform.TryGetComponent<PlanetCtrl>(out var planetCtrl))
        {
            await UniTask.WaitUntil(() => planetCtrl.IsReady, cancellationToken: this.GetCancellationTokenOnDestroy());
        }

        // 惑星が無い経路（カジノシーン等）でも必ず報告する。報告漏れはブートログの停滞になる
        ReportBootStage(BootStage.PlanetReady);

        // 単一シーン運用では、起動時に滞在していない側（カジノ惑星）を停止・非表示にして軽量化する
        if (m_UseSingleScenePlanetTravel && m_SuspendDepartedPlanet && !m_IsAtCasinoPlanet)
        {
            SuspendCasinoPlanetOnBootAsync().Forget();
        }
        else
        {
            // カジノ惑星を止めない構成では、装飾モブが起動直後から湧く。経路グラフは
            // 「要求されるまで作らない」設定なので、黒画面のうちにここで作っておく。
            RequestCasinoPlanetPathGraph();
        }

        // ここでブートログの残り行が出揃い、同時にスキップが解禁される。
        // 必ず FadeOutBootBlackScreenAsync（ログの完走待ち）より前に報告すること。
        // 逆順にすると、最終行を待っているログと、ログを待っているワイプとで相互待ちになる。
        ReportBootStage(BootStage.Completed);

        // 全ての初期化完了後、黒スクリーンと次の UI 演出を同じタイミングでクロスフェードさせる。
        FadeOutBootBlackScreenAsync().Forget();

        // タイトルボタンの状態配列・マテリアルは Awake() で初期化済み
        // （どちらの経路でも必ず初期化される。ホバー・決定処理が未初期化のまま
        // NullReferenceException で中断しないようにするため）。

        // スロット選択でシーンを作り直した起動なら、その続き（自動降下・友達ダイアログ）を始める。
        // ⚠️ カジノ帰還の分岐より前で呼ぶこと。ここで予約を消費しておかないと、
        //    どちらの経路を通っても予約が残り、以後のシーン再ロードに持ち越される。
        //    2つの経路が同時に成立することは無い（ReloadSceneForSlot が ReturnedFromCasino を降ろす）。
        bool showTitleUiOnBoot = HandlePendingSlotSelectionAfterBoot();

        // カジノから戻った場合はタイトルUIを非表示にしてHomeSceneParentをフェードイン表示
        if (StartSceneManager.Instance != null && StartSceneManager.Instance.ReturnedFromCasino)
        {
            StartSceneManager.Instance.ReturnedFromCasino = false;

            onOverviewMode = false;

            // タイトルUI・スタートUIを即座に非アクティブ化
            if (StartScene.StartSceneParentCanvasGroup != null)
            {
                StartScene.StartSceneParentCanvasGroup.alpha = 0f;
                StartScene.StartSceneParentCanvasGroup.gameObject.SetActive(false);
            }

            if (StartScene.TitleLogo != null)
            {
                StartScene.TitleLogo.alpha = 0f;
            }

            // カジノ帰還時はタイトルを表示しないため、タイトルUI用オーバーレイカメラも停止する
            DisableTitleUiRendering();

            // HomeSceneParentをフェードインで表示
            m_HomeSceneParentCanvasGroup.alpha = 0.0f;
            m_HomeSceneParentCanvasGroup.gameObject.SetActive(true);

            // カジノ帰還時もアイテムスライダーを入力待ちで準備する
            // （通常起動時は GameStartButtonAsync() が同じ処理を行っている）
            m_ItemSliderCtrl?.PrepareSlider();

            try
            {
                await DOTween.To(
                    () => m_HomeSceneParentCanvasGroup.alpha,
                    x => m_HomeSceneParentCanvasGroup.alpha = x,
                    1.0f, 1.0f
                ).ToUniTask();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SetInit] カジノ復帰フェードイン中断: {e.Message}");
                m_HomeSceneParentCanvasGroup.alpha = 1.0f;
            }

            StartScene.IsAnimation = false;
            SetInGameSettingActionEnabled(true);
            RestoreGameplayCameraControlAfterModalUiClosed();
        }
        else if (showTitleUiOnBoot)
        {
            // 通常起動時のみタイトルロゴ・ボタンのフェードイン演出を開始する。
            InstanceStartButton().Forget();
        }
    }

    /// <summary>
    /// Canvas 配下の CasinoGameUiBundle と 3DUIリグ側の CasinoEndNextUiRefs から
    /// カジノゲームUI参照を取り込む。Inspector で直接設定済みのセクションは上書きしない
    /// （CasinoScene では従来どおり直接参照が優先される）。
    /// </summary>
    void BindCasinoGameUi()
    {
        CasinoGameUiBundle[] bundles = GetComponentsInChildren<CasinoGameUiBundle>(true);
        foreach (CasinoGameUiBundle bundle in bundles)
        {
            if (bundle == null)
                continue;

            if (Chinchiro?.Root == null && bundle.Chinchiro?.Root != null)
                Chinchiro = bundle.Chinchiro;
            if (Roulette?.RouletteParent == null && bundle.Roulette?.RouletteParent != null)
                Roulette = bundle.Roulette;
            if (PlayCard?.PokerPhaseBannerGroup == null && bundle.PlayCard?.PokerPhaseBannerGroup != null)
                PlayCard = bundle.PlayCard;
        }

        // EndNext（終了/再戦）UIの実体は 3DUI リグ側にあるため、リグから取り込む
        if (Chinchiro != null && Chinchiro.EndNextParent == null)
        {
            CasinoEndNextUiRefs endNext = FindAnyObjectByType<CasinoEndNextUiRefs>(FindObjectsInactive.Include);
            if (endNext != null)
            {
                Chinchiro.EndNextParent = endNext.EndNextParent;
                Chinchiro.ReplayTrigger = endNext.ReplayTrigger;
                Chinchiro.ExitTrigger = endNext.ExitTrigger;
            }
        }
    }

    void Update()
    {
        m_UiNavigationSubmittedThisFrame = false;
        m_ChinchiroGamepadShortcutConsumedThisFrame = false;
        UpdateContextHud();
        PollActiveInputDevice();
        RefreshInventoryHudLanguageIfChanged();
        UpdateShopPurchaseShortcutPresentation();
        UpdatePlayCardRuleDecisionShortcutPresentation();
        UpdateChinchiroInputPromptTexts();
        RefreshInteractionPromptGuide();

        // ⚠️ 惑星間移動・タイトル↔惑星の遷移・緑化カットシーンの最中は、
        //    プレイヤー入力を拾う処理を一切呼ばない。
        //    （メニュー開閉・右クリック選択・NPC会話・会話送り・F11/F8 がここから先にある）
        //    表示更新だけは続けたいので、早期 return の前に入力デバイス表示だけ反映する。
        if (IsCinematicInputBlocked)
        {
            CloseTerrainEditing();
            // スクリーンショットだけは演出中も撮れるままにする（カジノプレイ中と同じ方針）
            if (m_ScreenshotAction != null && m_ScreenshotAction.WasPressedThisFrame())
                CaptureGameScreenshot();

            ApplyActiveInputDevicePresentation();
            return;
        }

        HandleTerrainEditingShortcut();
        if (HandleTerrainEditingInput()) { ApplyActiveInputDevicePresentation(); return; }

        // カタログの展開中Dropdownは標準EventSystemだけへ委譲し、
        // 背面の独自ナビゲーションやゲーム入力へ同じ操作を流さない。
        if (IsInventoryHudDropdownExpanded)
        {
            HandleUiNavigationInput();
            ApplyActiveInputDevicePresentation();
            return;
        }

        // 確認窓・検索編集は背面のメニューやグローバル入力より先に処理する。
        if (HandleInventoryHudPriorityCancel()) { ApplyActiveInputDevicePresentation(); return; }
        if (IsInventoryHudEditing) { ApplyActiveInputDevicePresentation(); return; }

        m_ChinchiroGamepadShortcutConsumedThisFrame = HandleChinchiroGamepadShortcuts();
        HandleUiNavigationInput();
        if (IsInventoryHudModalOpen) { ApplyActiveInputDevicePresentation(); return; }
        if (HandleContextHudPriorityInput()) { ApplyActiveInputDevicePresentation(); return; }
        HandleGlobalHotkeys();

        DetectObjectUnderCursor();
        DetectRightClickOnPlacedObject();
        HandleContextMenuDismiss();
        HideBuildDialogue();
        HideMiningDialogue();
        HideShopDialogue();
        UpdateTooltipPosition();
        DetectNpcInteraction();

        // 採掘ダイアログを開いている間、選択中NPC の推定稼働限界と採掘ボタン状態をリアルタイム更新する
        if (m_IsShowMiningDialogue && m_SelectedMineStatus != null)
        {
            UpdateDetailLifespan(m_SelectedMineStatus);
            UpdateDetailActionButton(m_SelectedMineStatus);
        }

        // 会話中：選択肢待ち以外はクリックで進行
        // ただし会話開始と同一フレームはスキップ（開始クリックが進行クリックに重複するのを防ぐ）
        if (m_IsNpcTalking && m_RabbitModal == null && !m_IsWaitingChoiceInput)
        {
            if (m_NpcDialogueJustStarted)
            {
                m_NpcDialogueJustStarted = false;
            }
            else if (WasInteractPressedThisFrame() && !m_UiNavigationSubmittedThisFrame)
            {
                AdvanceNpcDialogue();
            }
        }

        ApplyActiveInputDevicePresentation();
    }

    private Vector3[] _cachedPlanetVertices;

    private int[] _cachedPlanetTriangles;

    private List<Vector3> _candidateEdges = new List<Vector3>();

    void OnDestroy()
    {
        ForceExitVisitHouse();
        DisposeVisitHouseScene();
        if (m_RabbitWorld != null) m_RabbitWorld.StateChanged -= OnRabbitWorldUiChanged;
        m_RabbitModalLifetime?.Cancel(); m_RabbitModalLifetime?.Dispose();
        DisposeMockBHud();
        DisposeInventoryHud();
        DisposeTerrainEditingUi();
        ReleaseMultiplayerSessionHooks();

        RestoreSettingNativeNavigationSuppression();
        m_KeyBindingCtrl?.CancelOperation();
        KillSceneScopedUiTweens();
        if (!m_IsMovingToPlanet)
            CleanupSceneTransitionGlitchResources();
        RestoreContextMenuHighlight();
        if (m_IsGlobalUiHidden)
            RestoreGlobalUiVisibility();
        if (m_IsCasinoPlanetHomeUiHidden)
            RestoreHomeUiForCasinoPlanet();

        // ビルドモード中にシーンが破棄されると、BuildPlacementHologramController.TargetStates に
        // 生成済みホログラムマテリアル（HideAndDontSave）が残留し続けるため、
        // Destroy前に必ず HideBuildOutline() でホログラム状態を解除する
        if (m_MovingPlacedObject != null)
        {
            HideBuildOutline(m_MovingPlacedObject);
            m_MovingPlacedObject = null;
        }

        if (m_BuildPreviewObject != null)
        {
            HideBuildOutline(m_BuildPreviewObject);
            Destroy(m_BuildPreviewObject);
            m_BuildPreviewObject = null;
        }

        // 選択中に BRG から外したままのオブジェクトが残っていたら必ず戻す（フェイルセーフ）
        ReattachAllBrgDetachedObjects();

        if (m_BuildSnapGuideLine != null)
        {
            Destroy(m_BuildSnapGuideLine.gameObject);
            m_BuildSnapGuideLine = null;
        }

        if (m_BuildSnapGuideRuntimeMaterial != null)
        {
            Destroy(m_BuildSnapGuideRuntimeMaterial);
            m_BuildSnapGuideRuntimeMaterial = null;
        }

        RemoveFixedTrigger();
        RemoveStartSettingListeners();
        RemoveInGameSettingListeners();
        DisposeInGameSettingAction();
        UnregisterInputDeviceDetection();
        DisposeGlobalHotkeyActions();
        DisposeUiInputActions();
        KillRadialMenuTweens();
        m_BuildDialogueCts?.Cancel();
        m_BuildDialogueCts?.Dispose();
        m_BuildDialogueCts = null;

        m_MiningDialogueCts?.Cancel();
        m_MiningDialogueCts?.Dispose();
        m_MiningDialogueCts = null;

        m_ShopDialogueCts?.Cancel();
        m_ShopDialogueCts?.Dispose();
        m_ShopDialogueCts = null;

        m_RefreshNotificationCts?.Cancel();
        m_RefreshNotificationCts?.Dispose();
        m_RefreshNotificationCts = null;

        m_NpcSpawnNotificationCts?.Cancel();
        m_NpcSpawnNotificationCts?.Dispose();
        m_NpcSpawnNotificationCts = null;

        UnsubscribeShopManagerEvents();
        UnsubscribeNpcSpawnManagerEvents();

        KillTween(ref m_ArchitectureModeTween);

        if (m_ButtonScaleTweens != null)
        {
            for (int i = 0; i < m_ButtonScaleTweens.Length; i++)
            {
                KillTween(ref m_ButtonScaleTweens[i]);
            }
        }

        if (m_ButtonAlphaTweens != null)
        {
            for (int i = 0; i < m_ButtonAlphaTweens.Length; i++)
            {
                KillTween(ref m_ButtonAlphaTweens[i]);
            }
        }
    }

    void OnEnable()
    {
        StartMockBHudLifetime();
        StartSideHudLifetime();
        StartPlanetTravelHudLifetime();
        m_KeyBindingCts ??= new CancellationTokenSource();
        SubscribeShopManagerEvents();
        SubscribeNpcSpawnManagerEvents();
        SubscribeTitleNewsPanel();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
#endif
        // 捕獲時に即座にUI一覧を更新するためイベントを購読する
        if (SpaceCasino.NPC.NpcDataRegistry.Instance != null)
            SpaceCasino.NPC.NpcDataRegistry.Instance.OnDataChanged += OnNpcDataChanged;
        RegisterInputDeviceDetection();
    }

    void OnDisable()
    {
        ForceExitVisitHouse();
        StopMockBHudLifetime();
        SuspendInventoryHud();
        StopPlanetTravelHudLifetime();
        StopShopRefreshDisplay();
        StopSideHudLifetime();
        CloseTerrainEditing();
        UnsubscribeShopManagerEvents();
        UnsubscribeNpcSpawnManagerEvents();
        UnsubscribeTitleNewsPanel();
        m_RefreshNotificationCts?.Cancel();
        m_RefreshNotificationCts?.Dispose();
        m_RefreshNotificationCts = null;
        m_NpcSpawnNotificationCts?.Cancel();
        m_NpcSpawnNotificationCts?.Dispose();
        m_NpcSpawnNotificationCts = null;
        RestoreSettingNativeNavigationSuppression();
        m_KeyBindingCtrl?.CancelOperation();
        m_KeyBindingCts?.Cancel();
        m_KeyBindingCts?.Dispose();
        m_KeyBindingCts = null;
        m_KeyBindingCtrl = null;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
#endif
        RemoveFixedTrigger();
        UnregisterInputDeviceDetection();
        if (SpaceCasino.NPC.NpcDataRegistry.Instance != null)
            SpaceCasino.NPC.NpcDataRegistry.Instance.OnDataChanged -= OnNpcDataChanged;
    }

    void SubscribeShopManagerEvents()
    {
        if (m_ShopManagerEventsSubscribed)
            return;

        if (m_ShopManager == null)
            m_ShopManager = FindAnyObjectByType<ShopManager>();
        if (m_ShopManager == null)
            return;

        m_ShopManager.OnShopRefreshed -= OnShopRefreshed;
        m_ShopManager.OnShopRefreshed += OnShopRefreshed;
        m_ShopManager.OnShopRefreshedDuringPlay -= OnShopRefreshedDuringPlay;
        m_ShopManager.OnShopRefreshedDuringPlay += OnShopRefreshedDuringPlay;
        m_ShopManager.OnSlotStockChanged -= OnShopSlotStockChanged;
        m_ShopManager.OnSlotStockChanged += OnShopSlotStockChanged;
        m_ShopManagerEventsSubscribed = true;
    }

    void UnsubscribeShopManagerEvents()
    {
        if (m_ShopManager != null)
        {
            m_ShopManager.OnShopRefreshed -= OnShopRefreshed;
            m_ShopManager.OnShopRefreshedDuringPlay -= OnShopRefreshedDuringPlay;
            m_ShopManager.OnSlotStockChanged -= OnShopSlotStockChanged;
        }

        m_ShopManagerEventsSubscribed = false;
    }

    void SubscribeNpcSpawnManagerEvents()
    {
        if (m_NpcSpawnManagerEventsSubscribed)
            return;

        if (m_NpcSpawnManager == null)
            m_NpcSpawnManager = NpcSpawnManager.Instance != null
                ? NpcSpawnManager.Instance
                : FindAnyObjectByType<NpcSpawnManager>();
        if (m_NpcSpawnManager == null)
            return; // CasinoScene には NpcSpawnManager が存在しない

        m_NpcSpawnManager.OnNpcSpawnedDuringPlay -= OnNpcSpawnedDuringPlay;
        m_NpcSpawnManager.OnNpcSpawnedDuringPlay += OnNpcSpawnedDuringPlay;
        m_NpcSpawnManagerEventsSubscribed = true;
    }

    void UnsubscribeNpcSpawnManagerEvents()
    {
        if (m_NpcSpawnManager != null)
        {
            m_NpcSpawnManager.OnNpcSpawnedDuringPlay -= OnNpcSpawnedDuringPlay;
        }

        m_NpcSpawnManagerEventsSubscribed = false;
    }

#if UNITY_EDITOR
    void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
    {
        if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
            if (m_Letterbox != null)
                m_Letterbox.material.SetFloat("_BeltSize", 0);
    }

#endif

    void OnDrawGizmosSelected()
    {
        Camera interactionCamera = m_MainCamera != null ? m_MainCamera : Camera.main;
        if (interactionCamera == null) return;

        float interactionDistance = Mathf.Max(0.1f, m_NpcInteractionDistance);
        Ray drawRay = m_HasLastNpcInteractionRay
            ? m_LastNpcInteractionRay
            : new Ray(interactionCamera.transform.position, interactionCamera.transform.forward);
        Vector3 rayDirection = drawRay.direction.sqrMagnitude > 0f ? drawRay.direction.normalized : interactionCamera.transform.forward;
        Vector3 rayEnd = drawRay.origin + rayDirection * interactionDistance;

        Gizmos.color = m_NpcInteractionRangeColor;
        Gizmos.DrawLine(drawRay.origin, rayEnd);
        Gizmos.DrawWireSphere(drawRay.origin, interactionDistance);
        Gizmos.DrawWireSphere(rayEnd, Mathf.Min(0.25f, interactionDistance * 0.05f));
    }

    CancellationTokenSource m_PhaseBannerCts;

    Sequence m_NotificationSequence;

    Vector2 m_NotificationDefaultAnchoredPosition;

    bool m_NotificationPositionCached;

    int m_NotificationRequestId;

    Sequence m_ChinchiroRoleListSequence;

    Tween m_ChinchiroRoleListHideDelay;

    bool m_ChinchiroRoleListInitialized;

    bool m_ChinchiroRoleListEventsRegistered;

    bool m_ChinchiroRoleListPinnedByGamepad;

    bool m_ChinchiroGamepadShortcutConsumedThisFrame;

    readonly ChinchiroHandStatus[] m_ChinchiroChildHandStatuses = new ChinchiroHandStatus[4];

    /// <summary>
    /// 出目一覧に出す参加者スロットごとの素性。ChinchiroCtrl から実際の席の主体で渡される。
    /// マルチではスロット0が自分とは限らないため、UI側で決め打ちしてはいけない。
    /// </summary>
    readonly ChinchiroParticipantInfo[] m_ChinchiroParticipantInfos = new ChinchiroParticipantInfo[4];

    ChinchiroBetLimitDisplay m_ChinchiroBetLimitDisplay = ChinchiroBetLimitDisplay.Hidden;

    int m_ChinchiroBetLimitAmount;

    /// <summary>役一覧パネルを組み立てたときの言語。言語が変わったら組み直す</summary>
    LocalizationLanguage m_ChinchiroRuleTextLanguage = (LocalizationLanguage)(-1);

    /// <summary>役一覧パネルの組み直しが必要か。毎フレーム文字列を作らないためのフラグ</summary>
    bool m_ChinchiroRuleTextDirty = true;

    /// <summary>役一覧パネルを隠したときに見えている高さ。プレハブの初期値から一度だけ求める</summary>
    float m_ChinchiroRoleListHiddenPeek = float.NaN;

    /// <summary>本文に合わせて高さを変えたあとの隠し位置。未計算なら設定値を使う</summary>
    Vector2? m_ChinchiroRoleListHiddenOverride;

    /// <summary>役一覧パネルが表示状態か。高さを変えたときの置き直しに使う</summary>
    bool m_ChinchiroRoleListShown;

    /// <summary>役一覧パネルの高さを決めたときのキャンバス高。解像度変更の検出に使う</summary>
    float m_ChinchiroRoleListFittedCanvasHeight = float.NaN;

    readonly int[] m_ChinchiroDiceRevealValues = new int[3];

    /// <summary>ダイス開示で最後に渡された役。言語切替で組み直すときに使う</summary>
    ChinchiroHand m_ChinchiroDiceRevealHand;

    /// <summary>ダイス開示で役名まで出す段階に来ているか</summary>
    bool m_ChinchiroDiceRevealShowRole;

    /// <summary>手番表示の対象スロット。負数なら手番表示は組み立てない</summary>
    int m_ChinchiroRollTurnParticipantIndex = -1;

    /// <summary>手番表示の試行回数</summary>
    int m_ChinchiroRollTurnAttempt = 1;

    /// <summary>サイコロの目の表記。言語ごとに1度だけ表を引いて使い回す</summary>
    string[] m_ChinchiroDiceFaces;

    /// <summary>サイコロの目の表を作ったときの言語</summary>
    LocalizationLanguage m_ChinchiroDiceFacesLanguage = (LocalizationLanguage)(-1);

    ChinchiroHandStatus m_ChinchiroDealerHandStatus;

    // ── リザルトの再構築用。言語を変えたときに作り直せるよう素材を持っておく ──
    bool m_HasChinchiroResult;
    int m_ChinchiroResultNetDelta;
    ChinchiroHand m_ChinchiroResultDealerHand;
    ChinchiroHand m_ChinchiroResultLocalHand;
    bool m_ChinchiroResultLocalRolled;
    bool m_ChinchiroResultLocalIsDealer;

    int m_ChinchiroActiveHandParticipantIndex = -1;

    int m_ChinchiroDealerParticipantIndex = -1;

    int m_ChinchiroRollConfirmAttempt = 1;

    UnityAction m_ChinchiroNpcSkipAction;

    UnityAction m_ChinchiroNpcFastForwardAction;

    CanvasGroup m_ChinchiroSkipTransitionGroup;

#if UNITY_EDITOR || SPACECASINO_DEBUG
    #region Debug Tools Accessors

    /// <summary>デバッグツール用: プレイヤーデータ（StarChip 残高の読み書きに使用）</summary>
    public CharaSO DebugPlayerData => m_PlayerData;

    /// <summary>
    /// デバッグツール用: 建築オブジェクトをインベントリへ追加する。
    /// ショップ購入と同じく null スロットを優先して埋め、UI更新とセーブダーティ化まで行う。
    /// </summary>
    public void DebugAddBuildObject(BuildObjectData bod)
    {
        if (bod == null || BOInventory == null || BOInventory.BuildObjList == null) return;

        // 上限（DEFAULT_INVENTORY_SIZE）に達している場合は追加しない
        if (!BOInventory.TryAdd(bod))
        {
            AudioManager.Instance.PlaySE(SeType.GetFailure);
            Debug.Log($"[DebugTools] インベントリが上限({BuildObjectInventory.DEFAULT_INVENTORY_SIZE})のため {bod.name} を追加できません");
            return;
        }

        RefreshInventory();
        OnInventoryChanged?.Invoke();
        SaveManager.Instance?.MarkDirty();
        Debug.Log($"[DebugTools] インベントリに {bod.name} を追加しました");
    }

    /// <summary>
    /// デバッグツール用: 所持チップ（StarChip）を設定する。
    /// 表示への即時反映とセーブダーティ化まで行う。
    /// </summary>
    public void DebugSetStarChip(int value)
    {
        if (m_PlayerData == null) return;

        m_PlayerData.StarChip = Mathf.Max(0, value);
        ApplyChipsHeldUI();
        SaveManager.Instance?.MarkDirty();
        Debug.Log($"[DebugTools] StarChip を {m_PlayerData.StarChip} に設定しました");
    }

    #endregion
#endif
}
