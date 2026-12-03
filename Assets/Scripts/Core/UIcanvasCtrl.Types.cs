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

/// <summary>チンチロの参加者の種別。</summary>
public enum ChinchiroParticipantKind
{
    /// <summary>未設定。既定値がNPC扱いにならないよう0はここに使う</summary>
    Unknown = 0,
    /// <summary>NPC</summary>
    Npc = 1,
    /// <summary>自分</summary>
    LocalPlayer = 2,
    /// <summary>他の実プレイヤー</summary>
    RemotePlayer = 3,
}

/// <summary>
/// 出目一覧に出す参加者の素性。
/// ⚠️ 表示名の文字列ではなく素性で持つこと。文字列で持つとラウンド途中で言語を変えたときに
/// 開始時の言語のまま残る。
/// </summary>
[Serializable]
public struct ChinchiroParticipantInfo
{
    public ChinchiroParticipantKind Kind;
    /// <summary>他プレイヤーの表示名。空ならローカライズした既定のラベルを使う</summary>
    public string RemoteName;
    /// <summary>NPCの通し番号（1始まり）</summary>
    public int NpcNumber;
}

/// <summary>出目一覧に出す各参加者の状態の種別。</summary>
public enum ChinchiroHandStatusKind
{
    /// <summary>まだ振っていない</summary>
    NotRolled = 0,
    /// <summary>役が確定した</summary>
    Hand = 1,
    /// <summary>振ったが役なし</summary>
    NoHand = 2,
    /// <summary>ベットしなかった</summary>
    NoBet = 3,
    /// <summary>親の即時決着で振らなかった</summary>
    DealerImmediate = 4,
}

/// <summary>
/// 出目一覧に出す状態。<see cref="ChinchiroParticipantInfo"/> と同じ理由で文字列にせず素性で持つ。
/// </summary>
public struct ChinchiroHandStatus
{
    public ChinchiroHandStatusKind Kind;
    public ChinchiroHand Hand;
    /// <summary>何回目のロールか（NoHand のときだけ使う）</summary>
    public int Attempt;
}

/// <summary>チンチロの役一覧パネルに出す「今回のあなたのベット上限」の表示種別。</summary>
public enum ChinchiroBetLimitDisplay
{
    /// <summary>行を出さない（卓に着いていない・ラウンド外）</summary>
    Hidden = 0,
    /// <summary>上限のチップ枚数を出す</summary>
    Amount = 1,
    /// <summary>自分が親でベットしないラウンド</summary>
    Dealer = 2,
    /// <summary>親の支払い余力が足りず上限0になったラウンド</summary>
    NotAllowedDealerShort = 3,
    /// <summary>自分のチップが足りず上限0になったラウンド</summary>
    NotAllowedNoChips = 4,
}

public enum StartDialogueIndex
{
    Start = 0,
    Setting = 1,
    Language = 2,
    Friend = 3,
}

/// <summary>
/// インタラクトプロンプトの対象種別。書式と表示位置の切替に使う。
///
/// ⚠️ 種別ごとに「書式文字列」を持つこと（例「話す {0}」「Talk to {0}」「Поговорить с {0}」）。
///    動詞と対象名を実行時に空白で連結すると、前置詞や助詞を置く場所が無く、
///    ロシア語・韓国語で文法的に成立しない表示になる。
/// ⚠️ 入口と出口を分けてあるのは、片方の書式では両方を賄えないため。
///    ロシア語は入口が「Войти в {0}」（〜へ入る）、出口は「Выйти {0}」（〜へ出る）で動詞から違う。
/// </summary>
public enum InteractPromptKind
{
    /// <summary>NPC（「話す {0}」・基準位置）</summary>
    Npc = 0,
    /// <summary>カジノ各ゲーム（「プレイ {0}」・CancelUI と同じ位置）</summary>
    CasinoGame = 1,
    /// <summary>漂流してきたスターチップの塊（「拾う {0}」・NPC と同じ位置）</summary>
    Collect = 2,
    /// <summary>家（ドローンステーション）の入口（「入る {0}」・NPC と同じ位置）</summary>
    DoorEnter = 3,
    /// <summary>家の屋内にある出口（「出る {0}」・NPC と同じ位置）</summary>
    DoorExit = 4,
    /// <summary>カジノ惑星の卓への着席</summary>
    TableSeat = 5,
}

public partial class UIcanvasCtrl : MonoBehaviour
{
    enum InputDeviceGroup
    {
        Unknown,
        KeyboardMouse,
        Gamepad
    }

    enum SettingNavigationRegion
    {
        None,
        Tabs,
        Content,
        Footer
    }

    enum LanguageNavigationRegion
    {
        None,
        Scroll,
        Close
    }

    enum ControllerButtonRole
    {
        Submit,
        Cancel,
        West,
        North,
        LeftTrigger,
        RightTrigger,
        LeftShoulder,
        RightShoulder
    }

    class SettingNavigationContext
    {
        public bool IsInGame;
        public Transform Root;
        public Button[] TabButtons;
        public RectTransform[] ElementGroups;
        public int TabIndex;
        public Button ApplyButton;
        public Button CloseButton;
        public Button BackStartDisplayButton;
        public RectTransform FooterContainer;
        public RectTransform RegionHighlight;
        public RectTransform ItemHighlight;
        public Vector2 RegionHighlightSizeOffset;
        public Vector2 ItemHighlightSizeOffset;
    }

    class LanguageNavigationContext
    {
        public Transform Root;
        public ScrollRect ScrollRect;
        public Button CloseButton;
        public RectTransform RegionHighlight;
    }

    const float INPUT_SWITCH_AXIS_THRESHOLD = 0.2f;

    const float INPUT_SWITCH_MOUSE_DELTA_THRESHOLD = 0.01f;

    const float UI_NAVIGATE_MIN_COMPONENT = 0.2f;

    const int ITEMS_PER_PAGE = 20;

    const int MIN_FRAMERATE = 30;

    const int MAX_FRAMERATE = 300;

    const int MIN_RENDER_SCALE_PERCENT = 50;

    const int MAX_RENDER_SCALE_PERCENT = 100;

    const float MIN_SENSITIVITY = 0.1f;

    const float MAX_SENSITIVITY = 5.0f;

    const int MIN_FOV = 60;

    const int MAX_FOV = 120;

    const string HOME_SCENE_NAME = "HomeScene";

    const string CASINO_SCENE_NAME = "CasinoScene";

    const string INTERACTION_PROMPT_TEXT = "Play ";

    const string WAITING_KEY_BIND_TEXT = "入力待ち...";

    const string SETTING_FOOTER_CONTAINER_NAME = "Close_Apply Button";

    const string SETTING_FOOTER_CONTAINER_ALT_NAME = "Apply_Close Button";

    const string SETTING_REGION_HIGHLIGHT_NAME = "SettingRegionHighlight";

    const string SETTING_ITEM_HIGHLIGHT_NAME = "SettingItemHighlight";

    const string SETTING_BACK_START_DISPLAY_BUTTON_NAME = "BackStartDisplayButton";

    const string RADIAL_MENU_ROOT_NAME = "RadialMenuRoot";

    const string RADIAL_MENU_RUNTIME_ITEM_PREFIX = "RadialMenuItem";

    const string LANGUAGE_SCROLL_VIEW_NAME = "Scroll View";

    const string LANGUAGE_CLOSE_BUTTON_NAME = "CloseButton";

    const string LANGUAGE_REGION_HIGHLIGHT_NAME = "LanguageRegionHighlight";

    const string LANGUAGE_ITEM_HIGHLIGHT_NAME = "LanguageItemHighlight";

    /// <summary>
    /// テスト用手動セーブ
    /// </summary>
    struct CanvasGroupSnapshot
    {
        public CanvasGroup Group;
        public float Alpha;
        public bool Interactable;
        public bool BlocksRaycasts;

        public CanvasGroupSnapshot(CanvasGroup group)
        {
            Group = group;
            Alpha = group != null ? group.alpha : 1f;
            Interactable = group != null && group.interactable;
            BlocksRaycasts = group != null && group.blocksRaycasts;
        }
    }

    struct BuildAnchorSnapResult
    {
        public Vector3 Position;
        public Quaternion Rotation;
    }

    class RaycastHitDistanceComparer : IComparer<RaycastHit>
    {
        public static readonly RaycastHitDistanceComparer Instance = new RaycastHitDistanceComparer();
        public int Compare(RaycastHit a, RaycastHit b) => a.distance.CompareTo(b.distance);
    }

    // 廃止

    // 廃止
    //ToDo 適応処理をしていない、コインの賭けがまだに1つずつであるので要修正

    // PlayCardのNPC数調整メソッド - ModelUICameraCtrlに移行したためコメントアウト

    [Serializable]
    public class RadialMenuItem
    {
        public string Label;
        public TextDataSO LocalizedLabel;
        public Sprite IconSprite;
        public RectTransform Root;
        public Image IconImage;
        public TextMeshProUGUI LabelText;
        public Color NormalColor = Color.white;
        public Color HighlightColor = new Color(1f, 0.85f, 0.2f, 1f);
        public float NormalScale = 1f;
        public float HighlightScale = 0f;
        [Tooltip("マルチプレイ中だけ表示する項目")]
        public bool MultiplayerOnly;
        public UnityEvent OnSelected = new UnityEvent();
    }

    [Serializable]
    public class MultiplayerMemberRow
    {
        public GameObject Root;
        public Image ColorIcon;
        public TMP_Text NameText;
        public TMP_Text TagText;
        public TMP_Text LocationText;

        public ulong SteamId { get; private set; }
        public Color DisplayedColor => ColorIcon != null ? ColorIcon.color : Color.clear;
        public string DisplayedName => NameText != null ? NameText.text : string.Empty;

        public void SetData(ulong steamId, string displayName, string tags, string location, Color color,
            TMP_FontAsset font)
        {
            SteamId = steamId;
            // 初回表示の非アクティブ行は、TMP を有効化してから高さを測る。
            // 先に測ると未初期化の preferredHeight が返り、長い名前が次行へはみ出す。
            if (Root != null && !Root.activeSelf) Root.SetActive(true);
            if (ColorIcon != null) ColorIcon.color = color;
            SetText(NameText, displayName, font);
            SetText(TagText, tags, font);
            SetText(LocationText, location, font);
            ResizeForWrappedName(displayName);
        }

        void ResizeForWrappedName(string displayName)
        {
            if (Root == null || NameText == null) return;
            RectTransform nameRect = NameText.rectTransform;
            NameText.ForceMeshUpdate();
            float width = nameRect.rect.width > 1f ? nameRect.rect.width : nameRect.sizeDelta.x;
            float nameHeight = NameText.GetPreferredValues(displayName ?? string.Empty,
                Mathf.Max(1f, width), Mathf.Infinity).y;
            float rowHeight = Mathf.Max(72f, Mathf.Ceil(nameHeight) + 16f);
            nameRect.sizeDelta = new Vector2(nameRect.sizeDelta.x, rowHeight - 14f);
            if (Root.transform is RectTransform rowRect)
                rowRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, rowHeight);
            if (Root.TryGetComponent<LayoutElement>(out var layout))
                layout.preferredHeight = rowHeight;
        }

        static void SetText(TMP_Text target, string value, TMP_FontAsset font)
        {
            if (target == null) return;
            target.text = value ?? string.Empty;
            if (font != null) target.font = font;
        }
    }

    public enum BuiltInKeyBindingAction
    {
        None,
        DisableCamera,
        ToggleUiVisibility,
        Screenshot,
        Dash,
        ZoomIn,
        ZoomOut,
        Interact,
        Cancel,
        BuildRotateClockwise,
        BuildRotateCounterClockwise,
        BuildCameraRotate,
        BuildAnchorSnap,
        ContextMenu,
        MoveUp,
        MoveDown,
        MoveLeft,
        MoveRight,
        ItemSliderNext,
        ItemSliderPrevious,
        ItemSliderUse,
        ItemSliderBulkUse,
        OpenTerrainEditing,
        RadialMenuKeyboardMouse,
        GameplayMenu,
        SystemMenu
    }

    [Serializable]
    public class KeyBindingUIItem
    {
        public string ActionLabel;
        public BuiltInKeyBindingAction BuiltInAction;
        public InputActionReference ActionReference;
        public InputAction Action;
        public int BindingIndex = 0;
        public string FallbackBindingPath;
        public Key FallbackKeyboardKey = Key.None;
        public Button ChangeButton;
        public TextMeshProUGUI CurrentKeyText;
        public Image BackgroundImage;
    }

    #pragma warning disable CS0649
    [Serializable]
    class KeyBindingOverrideCollection
    {
        public List<KeyBindingOverrideEntry> Bindings = new List<KeyBindingOverrideEntry>();
    }

    [Serializable]
    class KeyBindingOverrideEntry
    {
        public string ActionKey;
        public int BindingIndex;
        public bool HasOverride;
        public string OverridePath;
    }

    class KeyBindingRuntimeTarget
    {
        public string ActionKey;
        public InputAction Action;
        public int BindingIndex;
    }

    #pragma warning restore CS0649

    [Serializable]
    public class FixedUI
    {
        public UISet CancelSet;
        [Header("Notification")]
        [Tooltip("FixedUI 内の共通通知テキスト")]
        public TextMeshProUGUI NotificationText;
        [Tooltip("通知テキストが上昇する UI 座標の距離")]
        public Vector2 NotificationRiseOffset = new Vector2(0f, 80f);
        [Tooltip("上昇・フェードアウトを開始するまでの表示時間")]
        [Min(0f)] public float NotificationDisplayDuration = 0.2f;
        [Tooltip("通知テキストが上昇する時間。移動距離と合わせて上昇速度を調整します")]
        [Min(0.01f)] public float NotificationRiseDuration = 0.6f;
        [Tooltip("通知テキストがフェードアウトする時間")]
        [Min(0.01f)] public float NotificationFadeDuration = 0.6f;
        [Tooltip("通知テキストが上昇する際のイージング")]
        public Ease NotificationRiseEase = Ease.OutQuad;
        [Tooltip("通知テキストがフェードアウトする際のイージング")]
        public Ease NotificationFadeEase = Ease.InQuad;
        [Tooltip("通知本文の2行目以降に使うTMPリッチテキストのサイズ倍率（%）")]
        [Range(1, 100)] public int NotificationSecondaryTextSizePercent = 55;
        [Header("NPC Spawn Notification")]
        [Tooltip("NPC出現通知のCanvasGroup")]
        public CanvasGroup NpcSpawnNotificationCG;
        [Tooltip("NPC出現通知のテキスト")]
        public TextMeshProUGUI NpcSpawnNotificationText;
        [Tooltip("NPC出現通知のフェードイン後の表示保持秒数")]
        public float NpcSpawnNotificationDuration = 2.5f;

        [Header("Home Planet Growth Telop")]
        [Tooltip("緑化段階アップのテロップ全体のCanvasGroup。未割当ならテロップを出さずに進行する")]
        public CanvasGroup GrowthTelopCG;
        [Tooltip("「緑化段階 3」を表示するテキスト")]
        public TextMeshProUGUI GrowthTelopHeadingText;
        [Tooltip("「森」など段階の呼称を表示するテキスト")]
        public TextMeshProUGUI GrowthTelopStageNameText;
        [Tooltip("報酬の内訳を表示するテキスト。報酬が無いときは非表示にする")]
        public TextMeshProUGUI GrowthTelopRewardText;
        [Tooltip("テロップのフェードイン／フェードアウト秒数")]
        [Min(0f)] public float GrowthTelopFadeSeconds = 0.35f;
        [Tooltip("報酬カードを並べる親。HorizontalLayoutGroup を付けておくこと")]
        public RectTransform GrowthTelopRewardRow;
        [Tooltip("報酬カード1枚のテンプレート。非アクティブにしておき、実行時に複製して使う")]
        public RectTransform GrowthTelopRewardCardTemplate;
        [Tooltip("パネルがスライドインする距離（px）。下からせり上がる")]
        public float GrowthTelopSlideDistance = 60f;
        [Tooltip("報酬カードを1枚ずつ出すときの間隔（秒）")]
        [Min(0f)] public float GrowthTelopCardInterval = 0.15f;
        public SettingUI SettingSet;
        public RectTransform TooltipDialog;
        public TextMeshProUGUI TooltipTMP;

        public const float DISPLAY_DURA = 0.2f;

        [Serializable]
        public class SettingUI
        {
            public InputAction ShowSettingAction;
            public CanvasGroup MenuParentGroup;
            public Button[] SettingTabButton;
            public RectTransform[] SettingElementGroup;
            public Button ControlSettingTabButton;
            public RectTransform ControlSettingElementGroup;
            public RectTransform SettingFooterContainer;
            public RectTransform SettingRegionHighlight;
            public RectTransform SettingItemHighlight;
            [Header("Gamepad Highlight Size")]
            public Vector2 SettingRegionHighlightSizeOffset;
            public Vector2 SettingItemHighlightSizeOffset;
            public float TabMoveXDuration = 0.1f;
            [ReadOnly] public int SettingTabTargetIndex = -1;
            [ReadOnly] public CanvasGroup TargetHideDialogue;
            public TMP_Dropdown Resolution;
            public TMP_Dropdown ScreenMode;
            public Slider Framerate;
            public TMP_InputField FramerateValue;
            public Toggle VSync;
            public Toggle BackgroundFpsToggle;
            public Toggle MinimapToggle;
            public Slider RenderScale;
            public TMP_InputField RenderScaleValue;
            public TMP_Dropdown ShadowQuality;
            public TMP_Dropdown EffectQuality;
            public Slider MasterVolume;
            public TMP_InputField MasterVolumeValue;
            public Slider BgmVolume;
            public TMP_InputField BgmVolumeValue;
            public Slider SeVolume;
            public TMP_InputField SeVolumeValue;
            public Slider MouseSensitivity;
            public TMP_InputField MouseSensitivityValue;
            public Slider GamepadSensitivity;
            public TMP_InputField GamepadSensitivityValue;
            public Slider Fov;
            public TMP_InputField FovValue;
            public Button ApplyButton;
            public Button CloseButton;
            public Button ResetKeyBindingsButton;
            public Button BackStartDisplayButton;
            public bool IsAnimation;
            public Image StartSceneTabBackground;
            public KeyBindingUIItem DisableCameraBinding;
            public KeyBindingUIItem ToggleUiVisibilityBinding;
            public KeyBindingUIItem DashBinding;
            [Header("Key Bindings - Common")]
            public KeyBindingUIItem[] CommonKeyBindings;
            [Header("Key Bindings - KBM")]
            public KeyBindingUIItem[] KbmKeyBindings;
            [Header("Key Bindings - Gamepad")]
            public KeyBindingUIItem[] GamepadKeyBindings;
            [HideInInspector]
            public KeyBindingUIItem[] AdditionalKeyBindings;
        }
    }

    [Serializable]
    public class UISet
    {
        public CanvasGroup Group;
        public EventTrigger Trigger;
        public Image Frame;
        [Tooltip("キー表記ラベル（CancelUI の Image/Text (TMP)。未使用のUISetではnullのまま）")]
        public TMP_Text KeyText;
    }

    [Serializable]
    public class StartSceneUI
    {
        public bool IsAnimation;
        public CanvasGroup StartSceneParentCanvasGroup;
        public RectTransform StartSceneParent;
        public CanvasGroup TitleLogo;
        public ButtonSet[] Buttons; // 0:スタート 1:フレンドとスタート 2:設定 3:ゲーム終了 4:言語設定
        public CanvasGroup StartDialogue;
        public CanvasGroup SettingDialogue;
        public Button[] SettingTabButton;
        public RectTransform[] SettingElementGroup;
        public Button ControlSettingTabButton;
        public RectTransform ControlSettingElementGroup;
        public RectTransform SettingFooterContainer;
        public RectTransform SettingRegionHighlight;
        public RectTransform SettingItemHighlight;
        [Header("Gamepad Highlight Size")]
        public Vector2 SettingRegionHighlightSizeOffset;
        public Vector2 SettingItemHighlightSizeOffset;
        public Image StartSceneTabBackground;
        public float TabMoveXDuration = 0.1f;
        [ReadOnly] public int SettingTabTargetIndex = -1;
        [ReadOnly] public CanvasGroup TargetHideDialogue;
        public TMP_Dropdown Resolution;
        public TMP_Dropdown ScreenMode;
        public Slider Framerate;
        public TMP_InputField FramerateValue;
        public Toggle VSync;
        public Toggle BackgroundFpsToggle;
        public Toggle MinimapToggle;
        public Slider RenderScale;
        public TMP_InputField RenderScaleValue;
        public TMP_Dropdown ShadowQuality;
        public TMP_Dropdown EffectQuality;
        public Slider MasterVolume;
        public TMP_InputField MasterVolumeValue;
        public Slider BgmVolume;
        public TMP_InputField BgmVolumeValue;
        public Slider SeVolume;
        public TMP_InputField SeVolumeValue;
        public Slider MouseSensitivity;
        public TMP_InputField MouseSensitivityValue;
        public Slider GamepadSensitivity;
        public TMP_InputField GamepadSensitivityValue;
        public Slider Fov;
        public TMP_InputField FovValue;
        public Button ApplyButton;
        public Button CloseButton;
        public Button ResetKeyBindingsButton;
        public float HideMoveX = 0.5f;
        public float ShowDelay = 0.2f;
        public float HideDelay = 0.2f;
        public float TitleHideDelay = 1.0f;
        public KeyBindingUIItem DisableCameraBinding;
        public KeyBindingUIItem ToggleUiVisibilityBinding;
        public KeyBindingUIItem DashBinding;
        [Header("Key Bindings - Common")]
        public KeyBindingUIItem[] CommonKeyBindings;
        [Header("Key Bindings - KBM")]
        public KeyBindingUIItem[] KbmKeyBindings;
        [Header("Key Bindings - Gamepad")]
        public KeyBindingUIItem[] GamepadKeyBindings;
        [HideInInspector]
        public KeyBindingUIItem[] AdditionalKeyBindings;

        // 言語設定（タイトル画面専用）
        public CanvasGroup LanguageDialogue;
        public ScrollRect LanguageScrollRect;
        public RectTransform LanguageRegionHighlight;
        public RectTransform LanguageItemHighlight;
        public RectTransform LanguageButtonPrefab;
        public Button LanguageCloseButton;

        // マルチプレイ「友達と遊ぶ」ダイアログ（タイトル画面専用）
        public CanvasGroup FriendDialogue;
        public Button FriendInviteButton;
        public Button FriendJoinButton;
        public Button FriendCloseButton;
        public TMP_Text FriendStatusText;

        [Serializable]
        public class ButtonSet
        {
            public Image Img;
            public EventTrigger EvtTrigger;
        }
    }

    [Serializable]
    public class BuildModeUI
    {        public RectTransform BuildModeRoot;
        public RectTransform BuildModeParent;
        public RectTransform BuildDialogueParent;
        public Image BuildModeDialogue;
        public RectTransform BackIconParent;
        public RectTransform BackIconPrefab;
        public BuildIconCtrl ObjectIconPrefab;
        public Button UpButton;
        public Button DownButton;
        public TextMeshProUGUI PageCountTMP;
        public Button InventorySortButton;
        public Image CursorTrackingIcon;
        [Header("説明ペイン（右側・常設）")]
        [Tooltip("選択中アイテムの名前 TMP")]
        public TextMeshProUGUI DetailNameTMP;
        [Tooltip("選択中アイテムの説明 TMP")]
        public TextMeshProUGUI DetailDescriptionTMP;
        [Tooltip("選択中アイテムの所持数 TMP")]
        public TextMeshProUGUI DetailCountTMP;
        [Tooltip("配置を開始するボタン")]
        public Button DetailPlaceButton;
        public float BuildDialogueOpenHoverTime = 0.15f;
        public float BuildDialogueOpenDelay = 0.2f;
        public Vector2 BuildDialogueStartPosition;
        public Vector2 BuildDialogueTargetPosition;
    }

    [Serializable]
    public class MiningUI
    {
        public MiningSiteSO Phase1_MiningSite;
        public RectTransform MiningDialogueRoot;
        public RectTransform MiningDialogueParent;
        public MineStatusCtrl MineStatusPrefab;
        public RectTransform MineStatusListParent;
        public TextMeshProUGUI BuySpeedUpTMP;
        public TextMeshProUGUI BuyAutomaticTMP;
        public TextDataSO BuyAutomaticText;
        public TextDataSO BuyAutomaticAcquiredText;
        public float PriceMultiplier = 1.2f;
        public float MiningDialogueOpenHoverTime = 0.15f;
        public float MiningDialogueOpenDelay = 0.2f;
        public Vector2 MiningDialogueStartPosition;
        public Vector2 MiningDialogueTargetPosition;

        [Header("DetailGroup (B領域)")]
        [Tooltip("B-0: 労働者名 TMP")]
        public TextMeshProUGUI DetailWorkerNameTMP;
        [Tooltip("B-1: 労働者のセリフ TMP")]
        public TextMeshProUGUI DetailWorkerDialogueTMP;
        [Tooltip("B-2: 推定稼働限界 TMP（ラベル込みで更新）")]
        public TextMeshProUGUI DetailLifespanTMP;
        [Tooltip("B-3: 罪状 TMP（ラベル込みで更新）")]
        public TextMeshProUGUI DetailCrimeTMP;
        [Tooltip("罪状テキスト群 ScriptableObject")]
        public CrimeTextDataSO CrimeTextData;
        [Tooltip("B-2 ラベル用 TextDataSO（「推定稼働限界」）")]
        public TextDataSO LifespanLabelText;
        [Tooltip("B-3 ラベル用 TextDataSO（「罪状」）")]
        public TextDataSO CrimeLabelText;

        [Header("DetailGroup 採掘ボタン（カルテ側）")]
        [Tooltip("カルテ側の採掘開始ボタン。選択中の作業員の採掘を開始する")]
        public Button DetailActionButton;

        [Tooltip("採掘開始ボタンのラベル TMP")]
        public TextMeshProUGUI DetailActionLabelTMP;

        [Tooltip("開始ラベル用 TextDataSO（行プレハブと同じアセットを割り当てる）")]
        public TextDataSO DetailStartLabelText;

        [Tooltip("採掘中ラベル用 TextDataSO")]
        public TextDataSO DetailMiningLabelText;

        [Tooltip("自動採掘中ラベル用 TextDataSO")]
        public TextDataSO DetailAutoMiningLabelText;
    }

    [Serializable]
    public class ShopUI
    {
        public RectTransform ShopDialogueRoot;
        public RectTransform ShopDialogueParent;
        public RectTransform ProductDetailsParent;
        public Button PurchaseButton;
        public TMP_Text PurchaseButtonLabel;
        public TextMeshProUGUI ProductsName;
        public ScrollRect ProductsDescriptionScroll;
        public TextMeshProUGUI ProductsDescription;
        public TextMeshProUGUI ProductsPrice;
        [ReadOnly] public ShopIconCtrl TargetShopIconCtrl;
        [ReadOnly] public int TargetSlotIndex = -1;
        [Header("数量選択UI")]
        public Button DecreaseQuantityButton;
        public TextMeshProUGUI QuantityText;
        public Button IncreaseQuantityButton;
        public TextMeshProUGUI StockInfoText;
        [Header("次回更新時刻")]
        public TextMeshProUGUI NextRefreshTimeTMP;
        [Header("所持チップ")]
        [Tooltip("ダイアログ上部に出す所持チップ表示。書式は CasinoTextTableSO.ShopChipsHeldFormat")]
        public TextMeshProUGUI ChipsHeldTMP;
        [Header("更新通知")]
        public CanvasGroup RefreshNotificationCG;
        public TextMeshProUGUI RefreshNotificationText;
        public float RefreshNotificationDuration = 2.5f;
        public float ShopDialogueOpenHoverTime = 0.15f;
        public float ShopDialogueOpenDelay = 0.2f;
        public Vector2 ShopDialogueStartPosition;
        public Vector2 ShopDialogueTargetPosition;
        public Color[] Rarity_Color;
    }

    [Serializable]
    public class RouletteUI
    {
        public RectTransform RouletteParent;
        public TextMeshProUGUI ResultTMP;
        [Tooltip("リザルトVFXを合成するRawImage（ResultTMPの親の子として、テキストより背面に置く）")]
        public SpaceCasino.Casino.Result.UguiResultVfxSurface ResultVfxSurface;
    }

    [Serializable]
    public class ChinchiroUI
    {
        [Tooltip("Chinchiro_UIの親オブジェクト")]
        public GameObject Root;
        [Tooltip("勝敗表示パネル")]
        public GameObject ResultPanel;
        [Tooltip("勝敗を表示するTMPテキスト")]
        public TextMeshProUGUI ResultText;
        [Tooltip("リザルトVFXを合成するRawImage（ResultPanelの子として、ResultTextより背面に置く）")]
        public SpaceCasino.Casino.Result.UguiResultVfxSurface ResultVfxSurface;
        [Tooltip("サイコロを振る確認ダイアログの親オブジェクト")]
        public GameObject RollConfirmPanel;
        [Tooltip("サイコロを振る確認を確定するボタン")]
        public Button RollConfirmButton;
        [Tooltip("サイコロを振る確認ダイアログの文言")]
        public TextMeshProUGUI RollConfirmText;
        [Tooltip("現在ロールしている参加者と試行回数を表示するテキスト")]
        public TextMeshProUGUI RollTurnText;
        [Tooltip("結果カメラ中にダイスの開示状況と役を表示するテキスト")]
        public TextMeshProUGUI DiceRevealText;
        [Tooltip("ダイス開示UIで役名に使用するTMPリッチテキストのサイズ倍率（%）")]
        [Range(100, 200)] public int DiceRevealRoleSizePercent = 135;
        [Tooltip("NPCターン中に表示するスキップ・早送りボタンの親")]
        public GameObject NpcTurnControlRoot;
        [Tooltip("現在のNPCターンを即時解決するボタン")]
        public Button NpcSkipButton;
        [Tooltip("以降のNPCターンを即時解決するボタン")]
        public Button NpcFastForwardButton;
        [Tooltip("早送り有効中に表示するインジケータ（▶▶ ×3 テキストの親オブジェクト）")]
        public GameObject FastForwardIndicator;
        [Tooltip("早送り有効中の早送りボタンのティント色")]
        public Color FastForwardActiveColor = new Color(1f, 0.85f, 0.2f, 1f);
        [Tooltip("スキップ時に画面を覆うフェードの色")]
        public Color SkipTransitionColor = new Color(0f, 0f, 0f, 0.9f);
        [Tooltip("スキップ時のフェードイン・アウトそれぞれの秒数")]
        [Min(0.01f)] public float SkipTransitionFadeDuration = 0.12f;
        [Tooltip("親と全子の役一覧を表示するパネル")]
        public GameObject HandListPanel;
        [Tooltip("親と全子の現在の役を一覧表示するテキスト")]
        public TextMeshProUGUI HandListText;
        [Tooltip("役一覧で現在ロール中の参加者に使う文字色")]
        public Color HandListActiveColor = new Color(1f, 0.86f, 0.22f, 1f);
        [Tooltip("役一覧でロール中ではない参加者に使う文字色")]
        public Color HandListDefaultColor = Color.white;
        [Header("Role List")]
        [Tooltip("右下の役一覧タブに設定するEventTrigger")]
        public EventTrigger RoleListHoverTrigger;
        [Tooltip("役一覧パネルに設定するEventTrigger")]
        public EventTrigger RoleListPanelHoverTrigger;
        [Tooltip("上方向にスライド表示する役一覧パネル")]
        public RectTransform RoleListPanel;
        [Tooltip("役一覧パネルの透明度を制御するCanvasGroup")]
        public CanvasGroup RoleListCanvasGroup;
        [Tooltip("役とルールの本文を表示するテキスト。中身はコードから多言語で組み立てる")]
        public TextMeshProUGUI RoleListText;
        [Tooltip("役一覧を隠した状態のローカルUI座標")]
        public Vector2 RoleListHiddenAnchoredPosition;
        [Tooltip("役一覧を表示した状態のローカルUI座標")]
        public Vector2 RoleListShownAnchoredPosition;
        [Tooltip("役一覧のスライド・フェード時間")]
        [Min(0.01f)] public float RoleListSlideDuration = 0.2f;
        [Tooltip("タブまたはパネルからカーソルが外れてから閉じるまでの猶予時間")]
        [Min(0f)] public float RoleListHideDelay = 0.1f;
        [Tooltip("役一覧のスライド時のイージング")]
        public Ease RoleListSlideEase = Ease.OutQuad;
        [Tooltip("役一覧のフェード時のイージング")]
        public Ease RoleListFadeEase = Ease.OutQuad;
        [Tooltip("PlayCardと共用する終了/再戦UIの親")]
        public RendererGroupAlpha EndNextParent;
        [Tooltip("もう一度遊ぶ操作を受け取るEventTrigger")]
        public EventTrigger ReplayTrigger;
        [Tooltip("終了操作を受け取るEventTrigger")]
        public EventTrigger ExitTrigger;
    }

    [Serializable]
    public class PlayCardUI
    {


        [Header("Poker Banner")]
        public CanvasGroup PokerPhaseBannerGroup;

        public TextMeshProUGUI PlayerCountTMP;
        public TextMeshProUGUI ChipsHeldTMP;
        public TextMeshProUGUI PotChipTMP;
        public TextMeshProUGUI PokerPhaseTMP;
        public TextMeshProUGUI PokerNextPhaseTMP;
        public float PhaseBannerFadeDuration = 0.25f;
        public float PhaseBannerDisplayDuration = 1.5f;

    }

    [Serializable]
    public class NpcDialogueUI
    {
        public CompactNpcDialogueLayout Layout;
        [Header("会話UIルート")]
        public RectTransform DialogueParent;
        public CanvasGroup DialogueCanvasGroup;

        [Header("テキスト")]
        public TextMeshProUGUI NpcNameTMP;
        [Tooltip("会話テキスト（1エントリー分）。旧 Line1TMP/Line2TMP は不要になりました。")]
        public TextMeshProUGUI LineTMP;

        [Header("ボタン")]
        [Tooltip("次へ進むボタン（任意）")]
        public Button NextButton;

        [Header("選択肢ボタン（最大4つ）")]
        [Tooltip("選択肢ボタンの親 RectTransform。VerticalLayoutGroup をアタッチしておくと自動中央揃えが有効になります。")]
        public RectTransform ChoiceContainer;
        [Tooltip("インスペクターから Choice0〜Choice3 の Button を登録してください。")]
        public Button[] ChoiceButtons = new Button[4];
    }
}

public interface IKeyBindingActionProvider
{
    InputAction ResolveBuiltInAction(UIcanvasCtrl.BuiltInKeyBindingAction actionType);
    string GetLocalizedText(string fallback);
    Key FallbackToggleUiVisibilityKey { get; }
    Key FallbackScreenshotKey { get; }
}
