using System;
using System.Collections.Generic;
using DG.Tweening;
using SpaceCasino.UI.Distortion;
using SpaceCasino.UI;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class ItemSliderCtrl : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    const float HOLD_DELAY = 0.4f;
    const float HOLD_INTERVAL = 0.15f;
    // スライダーが「見えている」とみなす実効 alpha のしきい値
    const float VISIBLE_ALPHA_THRESHOLD = 0.001f;
    // 表示アイコン数はスロット配列の要素数から決定する
    int SlotCount => m_SlotRects != null && m_SlotRects.Length > 0 ? m_SlotRects.Length : 5;
    int CenterRole => SlotCount / 2;

    [SerializeField] UIcanvasCtrl m_UIcanvasCtrl;
    [SerializeField] Home_CameraMoveCtrl m_CameraMoveCtrl;

    [Header("スロット (インデックス 0-4: 左外・左・中央・右・右外)")]
    [SerializeField] RectTransform[] m_SlotRects = new RectTransform[5];
    [SerializeField] Image[] m_SlotIcons = new Image[5];
    [SerializeField] Image[] m_SlotBackgrounds = new Image[5];
    [SerializeField] CanvasGroup[] m_SlotCGs = new CanvasGroup[5];
    [SerializeField] GameObject[] m_SlotCountBadges = new GameObject[5];
    [SerializeField] TextMeshProUGUI[] m_SlotCountTexts = new TextMeshProUGUI[5];
    [Tooltip("各スロットのアイコンに所持数バッジを出すか。false なら下部の集約表示のみ")]
    [SerializeField] bool m_ShowSlotCountBadges = true;

    [Header("アイテム名テキスト")]
    [SerializeField] TextMeshProUGUI m_ItemNameText;
    [SerializeField] CanvasGroup m_ItemNameCG;
    [Tooltip("中央アイテムの所持数を表示する TMP（例: ×12）。未設定なら表示しない")]
    [SerializeField] TextMeshProUGUI m_ItemCountText;

    [Header("表示")]
    [SerializeField] CanvasGroup m_SliderCanvasGroup;
    [SerializeField] float m_FadeDuration = 0.25f;

    [Header("操作ヒント")]
    [SerializeField] TextMeshProUGUI m_LeftHintText;
    [SerializeField] TextMeshProUGUI m_RightHintText;
    [SerializeField] string m_KeyboardLeftHint = "Q";
    [SerializeField] string m_KeyboardRightHint = "E";
    [SerializeField] string m_GamepadLeftHint = "◄";
    [SerializeField] string m_GamepadRightHint = "►";

    [Header("カルーセルアニメーション設定")]
    [Tooltip("5枠がViewportに収まる範囲で使う最大間隔。実効間隔は共通レイアウト反映後に算出する")]
    [SerializeField] float m_SlotSpacing = 84f;
    [SerializeField] float m_CenterScale = 1f;
    [SerializeField] float m_SideScale = 0.78f;
    [SerializeField] float m_OuterScale = 0.65f;
    [SerializeField] float m_SideAlpha = 0.6f;
    [Tooltip("外側スロット（中央から2つ離れた枠）の不透明度。0で非表示、薄いゴースト表示は0.2前後")]
    [SerializeField] float m_OuterAlpha = 0.22f;
    [SerializeField] float m_SlideDuration = 0.22f;
    [SerializeField] Ease m_SlideEase = Ease.OutCubic;
    [SerializeField] float m_NameFadeDuration = 0.1f;

    readonly List<UniqueItem> m_UniqueItems = new List<UniqueItem>(BuildObjectInventory.DEFAULT_INVENTORY_SIZE);

    RectTransform m_RectTransform;
    Vector2 m_BaseAnchoredPosition;
    InputAction m_NextItemAction;
    InputAction m_PrevItemAction;
    InputAction m_UseItemAction;
    InputAction m_BulkUseAction;

    public InputAction NextItemAction { get { InitializeInputActions(); return m_NextItemAction; } }
    public InputAction PrevItemAction { get { InitializeInputActions(); return m_PrevItemAction; } }
    public InputAction UseItemAction { get { InitializeInputActions(); return m_UseItemAction; } }
    public InputAction BulkUseAction { get { InitializeInputActions(); return m_BulkUseAction; } }
    IDisposable m_DeviceChangeSubscription;
    BuildObjectData m_CurrentBulkData;
    int m_CurrentIndex;
    int m_SlotRoleOffset;
    float m_HoldTimer;
    int m_HoldDirection;
    bool m_HoldRepeating;
    bool m_IsShown;
    float m_LastInteractionTime;
    bool m_PointerOver;
    bool m_MarqueeVisible;
    bool m_IsGamepadMode;
    bool m_IsBulkMode;
    bool m_IsSubscribedToBuildEvents;
    Sequence m_SlideSequence;
    Tween m_FadeTween;
    Tween m_NameFadeTween;
    Tween m_PositionTween;
    float[] m_RoleX;
    float[] m_RoleScale;
    float[] m_RoleAlpha;
    float m_EffectiveSlotSpacing;
    [Header("保存済みモックB表示")]
    [SerializeField] TextMeshProUGUI[] m_SlotRarityStars;
    [SerializeField] Image[] m_SlotRarityBadges;
    [SerializeField] TextMeshProUGUI m_CurrentRarityStars;
    [SerializeField] TextMeshProUGUI m_CurrentDescriptionText;
    [SerializeField] TextMeshProUGUI m_ActionHintText;
    [SerializeField] InventoryHudMarquee m_NameMarquee;
    [SerializeField] InventoryHudMarquee m_DescriptionMarquee;
    [SerializeField] LayoutElement m_NameViewportLayout;
    OasHudThemeRuntime m_OasTheme;

    struct UniqueItem
    {
        public BuildObjectData Data;
        public int Count;

        public UniqueItem(BuildObjectData data, int count)
        {
            Data = data;
            Count = count;
        }
    }

    void Awake()
    {
        if (TryGetComponent(out m_RectTransform))
            m_BaseAnchoredPosition = m_RectTransform.anchoredPosition;

        if (m_SliderCanvasGroup == null)
            TryGetComponent(out m_SliderCanvasGroup);

        InitializeInputActions();
        UpdateHintTexts();
        RebuildRoleArrays();
        BindSavedInventoryHudPresentation();
    }

    void Start()
    {
        if (!m_IsShown)
            gameObject.SetActive(false);
    }

    void OnRectTransformDimensionsChange()
    {
    }

    void OnEnable()
    {
        SubscribeDeviceDetection();
        SubscribeBuildEvents();
        UpdateHintTexts();
        m_MarqueeVisible = !IsSliderEffectivelyVisible();
        RefreshMarqueeVisibility();
    }

    void OnDisable()
    {
        m_PointerOver = false;
        UnsubscribeDeviceDetection();
        UnsubscribeBuildEvents();
        m_SlideSequence?.Kill();
        m_FadeTween?.Kill();
        m_NameFadeTween?.Kill();
        m_PositionTween?.Kill();
        ResetHoldState();
        EndBulkMode();
    }

    void OnDestroy()
    {
        DroneCameraFilterCtrl.UnregisterUiExclusion(m_RectTransform);
        DisposeInputActions();
    }

    void InitializeInputActions()
    {
        if (m_NextItemAction != null) return;

        m_NextItemAction = new InputAction("ItemSliderNext", InputActionType.Button);
        m_NextItemAction.AddBinding("<Gamepad>/dpad/right");
        m_NextItemAction.AddCompositeBinding("OptionalModifier")
            .With("Modifier", "")
            .With("Binding", "<Keyboard>/e");
        m_NextItemAction.Enable();

        m_PrevItemAction = new InputAction("ItemSliderPrev", InputActionType.Button);
        m_PrevItemAction.AddBinding("<Gamepad>/dpad/left");
        m_PrevItemAction.AddCompositeBinding("OptionalModifier")
            .With("Modifier", "")
            .With("Binding", "<Keyboard>/q");
        m_PrevItemAction.Enable();

        m_UseItemAction = new InputAction("ItemSliderUse", InputActionType.Button);
        m_UseItemAction.AddBinding("<Gamepad>/rightShoulder");
        m_UseItemAction.AddCompositeBinding("OptionalModifier")
            .With("Modifier", "")
            .With("Binding", "<Keyboard>/f");
        m_UseItemAction.Enable();

        m_BulkUseAction = new InputAction("ItemSliderBulkUse", InputActionType.Button);
        m_BulkUseAction.AddBinding("<Gamepad>/leftShoulder");
        m_BulkUseAction.AddCompositeBinding("OptionalModifier")
            .With("Modifier", "<Keyboard>/shift")
            .With("Binding", "<Keyboard>/f");
        m_BulkUseAction.Enable();
    }

    void DisposeInputActions()
    {
        DisposeAction(ref m_NextItemAction);
        DisposeAction(ref m_PrevItemAction);
        DisposeAction(ref m_UseItemAction);
        DisposeAction(ref m_BulkUseAction);
    }

    static void DisposeAction(ref InputAction action)
    {
        if (action == null) return;
        action.Disable();
        action.Dispose();
        action = null;
    }

    void SubscribeDeviceDetection()
    {
        m_DeviceChangeSubscription ??= InputSystem.onAnyButtonPress.Call(OnAnyButtonPressed);
    }

    void UnsubscribeDeviceDetection()
    {
        m_DeviceChangeSubscription?.Dispose();
        m_DeviceChangeSubscription = null;
    }

    void SubscribeBuildEvents()
    {
        if (m_IsSubscribedToBuildEvents || m_UIcanvasCtrl == null) return;

        m_UIcanvasCtrl.OnBuildObjectPlaced += OnBuildObjectPlaced;
        m_UIcanvasCtrl.OnBuildCancelled += OnBuildCancelled;
        m_UIcanvasCtrl.OnInventoryChanged += OnInventoryChangedExternal;
        m_IsSubscribedToBuildEvents = true;
    }

    void UnsubscribeBuildEvents()
    {
        if (!m_IsSubscribedToBuildEvents || m_UIcanvasCtrl == null) return;

        m_UIcanvasCtrl.OnBuildObjectPlaced -= OnBuildObjectPlaced;
        m_UIcanvasCtrl.OnBuildCancelled -= OnBuildCancelled;
        m_UIcanvasCtrl.OnInventoryChanged -= OnInventoryChangedExternal;
        m_IsSubscribedToBuildEvents = false;
    }

    /// <summary>
    /// 建築以外の経路（デバッグ追加・回収・ショップ購入）でインベントリが変化したとき、
    /// スライダーの表示内容を即時再構築する
    /// </summary>
    void OnInventoryChangedExternal()
    {
        RefreshDisplayedInventory();
    }

    void OnAnyButtonPressed(InputControl control)
    {
        bool isGamepad = control.device is Gamepad;
        if (m_IsGamepadMode == isGamepad) return;

        m_IsGamepadMode = isGamepad;
        UpdateHintTexts();
    }

    void Update()
    {
        // 入力判定と同じ表示基準で、親CanvasGroupによるHUD退避にも追従する。
        RefreshMarqueeVisibility();
        if (!CanInteractWithSlider())
        {
            if (CanWakeFromNavigation())
            {
                FadeIn();
                HandleNavigationInput();
            }
            else if (m_HoldDirection != 0 && m_FadeTween?.IsActive() == true &&
                     m_UIcanvasCtrl?.CanOpenExplorationItemSlider == true)
            {
                HandleNavigationInput();
            }
            else
            {
                ResetHoldState();
            }
            return;
        }

        HandleNavigationInput();
        HandleUseInput();
        float readableDuration = Mathf.Max(6f,
            m_NameMarquee?.FirstCycleDuration ?? 0f,
            m_DescriptionMarquee?.FirstCycleDuration ?? 0f);
        if (!m_PointerOver && Time.unscaledTime - m_LastInteractionTime >= readableDuration)
            FadeOut();
    }

    bool CanWakeFromNavigation()
    {
        if (!m_IsShown || !IsCameraControlActive() ||
            m_UIcanvasCtrl?.CanOpenExplorationItemSlider != true)
            return false;
        return (m_NextItemAction != null && m_NextItemAction.WasPressedThisFrame() &&
                !IsBoundToCameraMovement(m_NextItemAction)) ||
               (m_PrevItemAction != null && m_PrevItemAction.WasPressedThisFrame() &&
                !IsBoundToCameraMovement(m_PrevItemAction));
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        m_PointerOver = true;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        m_PointerOver = false;
        m_LastInteractionTime = Time.unscaledTime;
    }

    void MarkInteraction()
    {
        m_LastInteractionTime = Time.unscaledTime;
    }

    void OnCanvasGroupChanged() => RefreshMarqueeVisibility();

    void RefreshMarqueeVisibility()
    {
        bool visible = IsSliderEffectivelyVisible();
        if (m_MarqueeVisible == visible) return;
        m_MarqueeVisible = visible;
        m_NameMarquee?.SetVisible(visible);
        m_DescriptionMarquee?.SetVisible(visible);
    }

    bool IsCameraControlActive()
    {
        return m_CameraMoveCtrl != null && m_CameraMoveCtrl.IsCameraControlEnabled;
    }

    bool CanInteractWithSlider()
    {
        return IsCameraControlActive() && CanInteractWithSliderPointer();
    }

    bool CanInteractWithSliderPointer()
    {
        if (!IsSliderEffectivelyVisible()) return false;
        if (m_SliderCanvasGroup != null &&
            (!m_SliderCanvasGroup.interactable || !m_SliderCanvasGroup.blocksRaycasts))
            return false;
        return m_UIcanvasCtrl == null ||
               (!m_UIcanvasCtrl.IsInventoryHudInputBlocked && !m_UIcanvasCtrl.onBuildMode);
    }

    /// <summary>
    /// スライダーが実際にプレイヤーから見えているかを判定する。
    /// HUD の退避（カジノ惑星滞在中・タイトル画面・惑星間移動中・F11 の表示トグルなど）は
    /// CanvasGroup の alpha を 0 にするだけで GameObject は有効なまま残るため、
    /// これを見ないと画面に何も出ていないのに Q / E の切替が働き、SE だけが鳴る。
    /// 退避対象の CanvasGroup は自身とは限らず親階層に置かれている場合があるので、
    /// 自分自身から親をたどって実効 alpha（掛け合わせた値）で判定する。
    /// </summary>
    bool IsSliderEffectivelyVisible()
    {
        if (!m_IsShown) return false;

        float effectiveAlpha = 1f;
        Transform current = transform;
        while (current != null)
        {
            if (current.TryGetComponent(out CanvasGroup group))
            {
                effectiveAlpha *= group.alpha;
                if (effectiveAlpha <= VISIBLE_ALPHA_THRESHOLD) return false;

                // ignoreParentGroups が true の CanvasGroup より上の親 alpha は効かないので遡上を打ち切る
                if (group.ignoreParentGroups) break;
            }

            current = current.parent;
        }

        return effectiveAlpha > VISIBLE_ALPHA_THRESHOLD;
    }

    void HandleNavigationInput()
    {
        if (m_NextItemAction != null && m_NextItemAction.WasPressedThisFrame() && !IsBoundToCameraMovement(m_NextItemAction))
        {
            NavigateItem(1);
            BeginHoldRepeat(1);
            return;
        }

        if (m_PrevItemAction != null && m_PrevItemAction.WasPressedThisFrame() && !IsBoundToCameraMovement(m_PrevItemAction))
        {
            NavigateItem(-1);
            BeginHoldRepeat(-1);
            return;
        }

        if (m_HoldDirection == 0) return;

        bool isHeld = (m_HoldDirection == 1 && m_NextItemAction != null && m_NextItemAction.IsPressed() && !IsBoundToCameraMovement(m_NextItemAction))
                   || (m_HoldDirection == -1 && m_PrevItemAction != null && m_PrevItemAction.IsPressed() && !IsBoundToCameraMovement(m_PrevItemAction));

        if (!isHeld)
        {
            ResetHoldState();
            return;
        }

        m_HoldTimer += Time.deltaTime;
        float threshold = m_HoldRepeating ? HOLD_INTERVAL : HOLD_DELAY;
        if (m_HoldTimer < threshold) return;

        NavigateItem(m_HoldDirection);
        m_HoldTimer = 0f;
        m_HoldRepeating = true;
    }

    /// <summary>
    /// スライダー入力とカメラ移動入力が同じ物理キーで発火している場合は、移動を優先してスライダー側を無視する
    /// </summary>
    bool IsBoundToCameraMovement(InputAction action)
    {
        if (action == null || m_CameraMoveCtrl == null || m_CameraMoveCtrl.MoveAction == null)
            return false;

        InputControl activeControl = action.activeControl;
        if (activeControl == null)
            return false;

        foreach (InputControl moveControl in m_CameraMoveCtrl.MoveAction.controls)
        {
            if (moveControl == activeControl)
                return true;
        }

        return false;
    }

    void BeginHoldRepeat(int direction)
    {
        m_HoldDirection = direction;
        m_HoldTimer = 0f;
        m_HoldRepeating = false;
    }

    void ResetHoldState()
    {
        m_HoldDirection = 0;
        m_HoldTimer = 0f;
        m_HoldRepeating = false;
    }

    void HandleUseInput()
    {
        // カジノ惑星滞在中は建築モードへ入れないので、使用キー（F / Shift+F）自体を受け付けない。
        // StartBuildModeWithData 側でも弾いているが、ここで止めないと使用SEが鳴り一括モードだけが立つ。
        if (m_UIcanvasCtrl == null || m_UIcanvasCtrl.IsBuildModeBlocked) return;

        if (m_BulkUseAction != null && m_BulkUseAction.WasPressedThisFrame())
        {
            BulkUseCurrentItem();
            return;
        }

        if (m_UseItemAction != null && m_UseItemAction.WasPressedThisFrame())
            UseCurrentItem();
    }

    void NavigateItem(int direction)
    {
        MarkInteraction();
        int itemCount = BuildUniqueItemList();
        if (itemCount == 0) return;

        m_CurrentIndex = WrapIndex(m_CurrentIndex, itemCount);

        if (m_SlideSequence != null && m_SlideSequence.IsActive())
            m_SlideSequence.Complete();

        AudioManager.Instance.PlaySE(SeType.ItemSliderNavigate);

        m_CurrentIndex = WrapIndex(m_CurrentIndex + direction, itemCount);
        PlayCarouselAnimation(direction, itemCount);
    }

    void PlayCarouselAnimation(int direction, int itemCount)
    {
        float[] roleX = GetRoleX();
        float[] roleScale = GetRoleScale();
        float[] roleAlpha = GetRoleAlpha();

        m_SlideSequence = DOTween.Sequence();

        for (int role = 0; role < SlotCount; role++)
        {
            int slot = GetSlotIndex(role);
            if (!IsSlotValid(slot) || m_SlotRects[slot] == null) continue;

            int targetRole = role - direction;
            float toX;
            float toScale;
            float toAlpha;

            if (targetRole < 0)
            {
                toX = -3f * EffectiveSlotSpacing;
                toScale = m_OuterScale;
                toAlpha = 0f;
            }
            else if (targetRole >= SlotCount)
            {
                toX = 3f * EffectiveSlotSpacing;
                toScale = m_OuterScale;
                toAlpha = 0f;
            }
            else
            {
                toX = roleX[targetRole];
                toScale = roleScale[targetRole];
                toAlpha = roleAlpha[targetRole];
            }

            m_SlideSequence.Join(m_SlotRects[slot].DOAnchorPosX(toX, m_SlideDuration).SetEase(m_SlideEase));
            m_SlideSequence.Join(m_SlotRects[slot].DOScale(toScale, m_SlideDuration).SetEase(m_SlideEase));
            if (m_SlotCGs[slot] != null)
                m_SlideSequence.Join(m_SlotCGs[slot].DOFade(toAlpha, m_SlideDuration));
        }

        if (m_ItemNameCG != null)
        {
            m_NameFadeTween?.Kill();
            m_SlideSequence.Join(m_ItemNameCG.DOFade(0f, m_NameFadeDuration));
        }

        m_SlideSequence.OnComplete(() => OnCarouselComplete(direction, roleX, roleScale, roleAlpha, itemCount));
    }

    void OnCarouselComplete(int direction, float[] roleX, float[] roleScale, float[] roleAlpha, int itemCount)
    {
        int outRole = direction > 0 ? 0 : SlotCount - 1;
        int recycleRole = direction > 0 ? SlotCount - 1 : 0;
        int outSlot = GetSlotIndex(outRole);

        if (IsSlotValid(outSlot) && m_SlotRects[outSlot] != null)
        {
            m_SlotRects[outSlot].anchoredPosition = new Vector2(roleX[recycleRole], 0f);
            m_SlotRects[outSlot].localScale = Vector3.one * roleScale[recycleRole];
        }

        if (IsSlotValid(outSlot) && m_SlotCGs[outSlot] != null)
            m_SlotCGs[outSlot].alpha = roleAlpha[recycleRole];

        m_SlotRoleOffset = WrapIndex(m_SlotRoleOffset + direction, SlotCount);
        RefreshAllSlotData(itemCount);
        UpdateItemNameText(itemCount);

        if (m_ItemNameCG != null)
        {
            m_NameFadeTween?.Kill();
            m_NameFadeTween = m_ItemNameCG.DOFade(1f, m_NameFadeDuration);
        }
    }

    void RefreshAllSlotData(int itemCount)
    {
        if (itemCount == 0)
        {
            ClearAllSlots();
            return;
        }

        m_CurrentIndex = WrapIndex(m_CurrentIndex, itemCount);
        for (int role = 0; role < SlotCount; role++)
        {
            int slot = GetSlotIndex(role);
            if (TryGetUniqueItemForRole(role, itemCount, out UniqueItem item))
                SetSlotData(slot, item.Data, item.Count);
            else
                SetSlotData(slot, null, 0);
        }
    }

    void UseCurrentItem()
    {
        UseCurrentItem(false);
    }

    void UseCurrentItemFromPointer()
    {
        UseCurrentItem(true);
    }

    void UseCurrentItem(bool pointerInput)
    {
        if (!(pointerInput ? CanInteractWithSliderPointer() : CanInteractWithSlider())) return;
        if (!TryGetCurrentUniqueItem(out UniqueItem item)) return;

        EndBulkMode();
        AudioManager.Instance.PlaySE(SeType.ItemUseSingleBuild);
        m_UIcanvasCtrl?.StartBuildModeWithData(item.Data);
    }

    void BulkUseCurrentItem()
    {
        if (!TryGetCurrentUniqueItem(out UniqueItem item)) return;

        m_IsBulkMode = true;
        m_CurrentBulkData = item.Data;
        AudioManager.Instance.PlaySE(SeType.ItemUseBulkBuild);
        m_UIcanvasCtrl?.StartBuildModeWithData(m_CurrentBulkData);
    }

    void OnBuildObjectPlaced(BuildObjectData data)
    {
        if (!m_IsBulkMode || data == null || m_CurrentBulkData == null ||
            data.DataIndex != m_CurrentBulkData.DataIndex)
        {
            RefreshDisplayedInventory();
            return;
        }

        BuildUniqueItemList();
        int remainingCount = GetUniqueItemCount(m_CurrentBulkData.DataIndex);
        if (remainingCount <= 0)
        {
            EndBulkMode();
            RefreshDisplayedInventory();
            return;
        }

        int nextIndex = FindUniqueItemIndex(m_CurrentBulkData.DataIndex);
        if (nextIndex >= 0)
            m_CurrentIndex = nextIndex;

        InitializeSlots(m_UniqueItems.Count);
        m_UIcanvasCtrl?.StartBuildModeWithData(m_CurrentBulkData);
    }

    void OnBuildCancelled()
    {
        EndBulkMode();
        RefreshDisplayedInventory();
    }

    void EndBulkMode()
    {
        m_IsBulkMode = false;
        m_CurrentBulkData = null;
    }

    public void PrepareSlider()
    {
        m_IsShown = true;
        gameObject.SetActive(true);
        InitializeInputActions();
        SubscribeBuildEvents();
        SubscribeDeviceDetection();
        UpdateHintTexts();
        EndBulkMode();

        if (m_SliderCanvasGroup != null)
        {
            m_SliderCanvasGroup.alpha = 0f;
            m_SliderCanvasGroup.interactable = false;
            m_SliderCanvasGroup.blocksRaycasts = false;
        }

        int itemCount = BuildUniqueItemList();
        m_CurrentIndex = itemCount > 0 ? WrapIndex(m_CurrentIndex, itemCount) : 0;
        m_SlotRoleOffset = 0;
        InitializeSlots(itemCount);
    }

    public void ShowSlider()
    {
        PrepareSlider();
        AudioManager.Instance.PlaySE(SeType.ItemSliderShow);
        FadeIn();
    }

    public void HideSlider()
    {
        m_IsShown = false;
        gameObject.SetActive(false);
    }

    // ItemSlider配下のRectMask2D。非表示中はクリップ処理を止めるためフェードと連動して無効化する
    RectMask2D m_SliderRectMask;
    bool m_SliderRectMaskResolved;

    RectMask2D GetSliderRectMask()
    {
        if (!m_SliderRectMaskResolved)
        {
            m_SliderRectMaskResolved = true;
            m_SliderRectMask = GetComponentInChildren<RectMask2D>(true);
        }
        return m_SliderRectMask;
    }

    public void FadeIn()
    {
        if (m_SliderCanvasGroup == null) return;
        MarkInteraction();

        m_NameMarquee?.SetVisible(true);
        m_DescriptionMarquee?.SetVisible(true);

        m_FadeTween?.Kill();
        // 表示を開始する前にクリップを再有効化する
        RectMask2D mask = GetSliderRectMask();
        if (mask != null)
            mask.enabled = true;
        m_SliderCanvasGroup.blocksRaycasts = false;
        m_SliderCanvasGroup.interactable = false;
        m_FadeTween = m_SliderCanvasGroup.DOFade(1f, m_FadeDuration)
            .SetEase(Ease.OutQuad)
            .OnComplete(() =>
            {
                if (m_SliderCanvasGroup != null)
                {
                    m_SliderCanvasGroup.interactable = true;
                    m_SliderCanvasGroup.blocksRaycasts = true;
                }
            });
    }

    public void FadeOut()
    {
        if (m_SliderCanvasGroup == null) return;
        m_PointerOver = false;

        m_NameMarquee?.SetVisible(false);
        m_DescriptionMarquee?.SetVisible(false);

        m_FadeTween?.Kill();
        m_SliderCanvasGroup.interactable = false;
        m_SliderCanvasGroup.blocksRaycasts = false;
        m_FadeTween = m_SliderCanvasGroup.DOFade(0f, m_FadeDuration)
            .SetEase(Ease.InQuad)
            .OnComplete(() =>
            {
                if (m_SliderCanvasGroup != null)
                {
                    m_SliderCanvasGroup.interactable = false;
                    m_SliderCanvasGroup.blocksRaycasts = false;
                }
                // 完全に隠れたらクリップ処理を止める（FadeInで再有効化される）
                RectMask2D maskToDisable = GetSliderRectMask();
                if (maskToDisable != null)
                    maskToDisable.enabled = false;
            });
    }

    public void SlideTo(Vector2 offset, float duration)
    {
        if (m_RectTransform == null) return;

        m_PositionTween?.Kill();
        Vector2 targetPosition = m_BaseAnchoredPosition + offset;
        if (duration <= 0f)
        {
            m_RectTransform.anchoredPosition = targetPosition;
            return;
        }

        m_PositionTween = m_RectTransform
            .DOAnchorPos(targetPosition, duration)
            .SetEase(Ease.OutQuad);
    }

    public void ReturnToBase(float duration)
    {
        if (m_RectTransform == null) return;

        m_PositionTween?.Kill();
        if (duration <= 0f)
        {
            m_RectTransform.anchoredPosition = m_BaseAnchoredPosition;
            return;
        }

        m_PositionTween = m_RectTransform
            .DOAnchorPos(m_BaseAnchoredPosition, duration)
            .SetEase(Ease.OutQuad);
    }

    void InitializeSlots(int itemCount)
    {
        EnsureRoleArrays();
        bool hasItems = itemCount > 0;

        float[] roleX = GetRoleX();
        float[] roleScale = GetRoleScale();
        float[] roleAlpha = GetRoleAlpha();

        for (int role = 0; role < SlotCount; role++)
        {
            int slot = GetSlotIndex(role);
            if (!IsSlotValid(slot)) continue;

            if (m_SlotRects[slot] != null)
            {
                m_SlotRects[slot].anchoredPosition = new Vector2(roleX[role], 0f);
                m_SlotRects[slot].localScale = Vector3.one * roleScale[role];
            }

            if (m_SlotCGs[slot] != null)
                m_SlotCGs[slot].alpha = roleAlpha[role];

            if (hasItems)
            {
                if (TryGetUniqueItemForRole(role, itemCount, out UniqueItem item))
                    SetSlotData(slot, item.Data, item.Count);
                else
                    SetSlotData(slot, null, 0);
            }
            else
            {
                SetSlotData(slot, null, 0);
            }

            if (HasSlotBackground(slot)) m_SlotBackgrounds[slot].enabled = false;
        }

        if (m_ItemNameCG != null)
            m_ItemNameCG.alpha = hasItems ? 1f : 0f;

        UpdateItemNameText(itemCount);
    }

    void RefreshDisplayedInventory()
    {
        int itemCount = BuildUniqueItemList();
        m_CurrentIndex = itemCount > 0 ? WrapIndex(m_CurrentIndex, itemCount) : 0;
        InitializeSlots(itemCount);
    }

    int BuildUniqueItemList()
    {
        int previousIndex = m_CurrentIndex;
        int selectedDataIndex = CurrentDataIndex;
        m_UniqueItems.Clear();

        var list = m_UIcanvasCtrl?.BOInventory?.BuildObjList;
        if (list == null) return 0;

        for (int i = 0; i < list.Count; i++)
        {
            BuildObjectData data = list[i];
            if (data == null || (m_UIcanvasCtrl != null && !m_UIcanvasCtrl.IsBuildObjectPlaceableHere(data)))
                continue;

            int uniqueIndex = FindUniqueItemIndex(data.DataIndex);
            if (uniqueIndex >= 0)
            {
                UniqueItem item = m_UniqueItems[uniqueIndex];
                item.Count++;
                m_UniqueItems[uniqueIndex] = item;
            }
            else
            {
                m_UniqueItems.Add(new UniqueItem(data, 1));
            }
        }

        if (m_UniqueItems.Count == 0)
            m_CurrentIndex = 0;
        else
        {
            int retainedIndex = FindUniqueItemIndex(selectedDataIndex);
            m_CurrentIndex = retainedIndex >= 0
                ? retainedIndex
                : Mathf.Clamp(previousIndex, 0, m_UniqueItems.Count - 1);
        }

        return m_UniqueItems.Count;
    }

    bool TryGetCurrentUniqueItem(out UniqueItem item)
    {
        int itemCount = BuildUniqueItemList();
        if (itemCount == 0)
        {
            item = default;
            return false;
        }

        m_CurrentIndex = WrapIndex(m_CurrentIndex, itemCount);
        item = m_UniqueItems[m_CurrentIndex];
        return item.Data != null;
    }

    int FindUniqueItemIndex(int dataIndex)
    {
        for (int i = 0; i < m_UniqueItems.Count; i++)
        {
            if (m_UniqueItems[i].Data != null && m_UniqueItems[i].Data.DataIndex == dataIndex)
                return i;
        }

        return -1;
    }

    int GetUniqueItemCount(int dataIndex)
    {
        int index = FindUniqueItemIndex(dataIndex);
        return index >= 0 ? m_UniqueItems[index].Count : 0;
    }

    void UpdateItemNameText(int itemCount)
    {
        bool valid = itemCount > 0 && m_CurrentIndex >= 0 && m_CurrentIndex < m_UniqueItems.Count;

        if (m_ItemNameText != null)
        {
            if (!valid)
            {
                SetNameContent(string.Empty);
            }
            else
            {
                BuildObjectData data = m_UniqueItems[m_CurrentIndex].Data;
                SetNameContent(data != null && data.BuildObjNameText != null && m_UIcanvasCtrl != null
                    ? data.BuildObjNameText.GetText(m_UIcanvasCtrl.CurrentLanguage)
                    : string.Empty);
            }
        }

        if (m_ItemCountText != null)
            m_ItemCountText.text = valid ? $"×{m_UniqueItems[m_CurrentIndex].Count}" : string.Empty;

        BuildObjectData selected = valid ? m_UniqueItems[m_CurrentIndex].Data : null;
        if (m_CurrentRarityStars != null)
            m_CurrentRarityStars.text = selected != null ? BuildInventoryHudModel.Stars(selected.Rarity) : string.Empty;
        if (m_CurrentDescriptionText != null)
            m_DescriptionMarquee?.SetContent(selected != null && selected.BuildObjDescriptionText != null && m_UIcanvasCtrl != null
                ? selected.BuildObjDescriptionText.GetText(m_UIcanvasCtrl.CurrentLanguage)
                : string.Empty);
        RefreshMarqueeLayout();
    }

    void SetNameContent(string value)
    {
        if (m_NameMarquee != null) m_NameMarquee.SetContent(value);
        else if (m_ItemNameText != null) m_ItemNameText.text = value;
    }

    void RefreshMarqueeLayout()
    {
        if (m_NameViewportLayout != null && m_ItemNameText != null && m_RectTransform != null)
        {
            float countWidth = m_ItemCountText != null
                ? m_ItemCountText.GetPreferredValues(m_ItemCountText.text, Mathf.Infinity, Mathf.Infinity).x : 0f;
            float available = Mathf.Max(0f, m_RectTransform.rect.width * 0.8f - countWidth - 12f);
            float preferred = m_ItemNameText.GetPreferredValues(m_ItemNameText.text, Mathf.Infinity, Mathf.Infinity).x;
            m_NameViewportLayout.preferredWidth = Mathf.Min(available, preferred + 1f);
            if (m_NameViewportLayout.transform.parent is RectTransform row)
                LayoutRebuilder.MarkLayoutForRebuild(row);
        }
        m_NameMarquee?.RefreshLayout();
        m_DescriptionMarquee?.RefreshLayout();
    }

    void SetSlotData(int slot, BuildObjectData data, int count)
    {
        // 保存済み枠の入力可否も表示データに揃える。HUD全体の遮断は親CanvasGroupに任せる。
        if (IsSlotValid(slot) && m_SlotCGs[slot] != null)
        {
            m_SlotCGs[slot].interactable = data != null;
            m_SlotCGs[slot].blocksRaycasts = data != null;
        }
        SetSlotIcon(slot, data);
        SetSlotBackground(slot, data);
        SetSlotCount(slot, data != null ? count : 0);
        if (m_SlotRarityStars != null && slot >= 0 && slot < m_SlotRarityStars.Length && m_SlotRarityStars[slot] != null)
            m_SlotRarityStars[slot].text = data != null ? BuildInventoryHudModel.Stars(data.Rarity) : string.Empty;
        if (m_SlotRarityBadges != null && slot >= 0 && slot < m_SlotRarityBadges.Length && m_SlotRarityBadges[slot] != null)
        {
            m_SlotRarityBadges[slot].gameObject.SetActive(data != null);
            if (data != null) m_SlotRarityBadges[slot].color = m_UIcanvasCtrl != null
                ? m_UIcanvasCtrl.GetShopIconCenterColor(data.Rarity)
                : Color.white;
        }
    }

    void SetSlotIcon(int slot, BuildObjectData data)
    {
        if (!IsSlotValid(slot) || m_SlotIcons[slot] == null) return;

        if (data != null && data.BuildObjIcon != null)
        {
            m_SlotIcons[slot].sprite = data.BuildObjIcon;
            m_SlotIcons[slot].enabled = true;
            return;
        }

        m_SlotIcons[slot].sprite = null;
        m_SlotIcons[slot].enabled = false;
    }

    void SetSlotBackground(int slot, BuildObjectData data)
    {
        if (!HasSlotBackground(slot)) return;
        m_SlotBackgrounds[slot].enabled = false;
    }

    void SetSlotCount(int slot, int count)
    {
        bool showCount = count >= 1 && m_ShowSlotCountBadges;

        if (m_SlotCountBadges != null && slot >= 0 && slot < m_SlotCountBadges.Length && m_SlotCountBadges[slot] != null)
            m_SlotCountBadges[slot].SetActive(showCount);

        if (m_SlotCountTexts != null && slot >= 0 && slot < m_SlotCountTexts.Length && m_SlotCountTexts[slot] != null)
            m_SlotCountTexts[slot].text = showCount ? count.ToString() : string.Empty;
    }

    void ClearAllSlots()
    {
        for (int slot = 0; slot < SlotCount; slot++)
            SetSlotData(slot, null, 0);
    }

    void UpdateHintTexts()
    {
        if (m_LeftHintText != null)
            m_LeftHintText.text = ResolvePrompt(m_PrevItemAction, false,
                m_IsGamepadMode ? m_GamepadLeftHint : m_KeyboardLeftHint);

        if (m_RightHintText != null)
            m_RightHintText.text = ResolvePrompt(m_NextItemAction, false,
                m_IsGamepadMode ? m_GamepadRightHint : m_KeyboardRightHint);

        if (m_ActionHintText != null)
        {
            string use = ResolvePrompt(m_UseItemAction, false, m_IsGamepadMode ? "RB" : "F");
            string bulk = ResolvePrompt(m_BulkUseAction, true, m_IsGamepadMode ? "LB" : "Shift+F");
            m_ActionHintText.text = $"{use}  /  {bulk}";
        }
    }

    public void RefreshInputPresentation() => UpdateHintTexts();

    public void RefreshLanguagePresentation(TMP_FontAsset font)
    {
        if (m_UIcanvasCtrl == null) return;
        if (font != null)
        {
            if (m_ItemNameText != null) m_ItemNameText.font = font;
            if (m_ItemCountText != null) m_ItemCountText.font = font;
            if (m_LeftHintText != null) m_LeftHintText.font = font;
            if (m_RightHintText != null) m_RightHintText.font = font;
            if (m_CurrentRarityStars != null) m_CurrentRarityStars.font = font;
            if (m_CurrentDescriptionText != null) m_CurrentDescriptionText.font = font;
            if (m_ActionHintText != null) m_ActionHintText.font = font;
            if (m_SlotRarityStars != null)
                for (int i = 0; i < m_SlotRarityStars.Length; i++)
                    if (m_SlotRarityStars[i] != null) m_SlotRarityStars[i].font = font;
        }
        UpdateItemNameText(m_UniqueItems.Count);
    }

    internal void ApplyMockBTheme(OasHudThemeRuntime theme)
    {
        m_OasTheme = theme;
        if (theme == null) return;
        theme.ApplyBody(m_ItemNameText);
        theme.ApplyHeading(m_ItemCountText);
        theme.ApplyBody(m_LeftHintText);
        theme.ApplyBody(m_RightHintText);
        theme.ApplyBody(m_CurrentDescriptionText);
        theme.ApplyBody(m_ActionHintText);
        if (m_SlotRarityStars != null)
            for (int i = 0; i < m_SlotRarityStars.Length; i++)
                theme.ApplyBody(m_SlotRarityStars[i]);
    }

    static void ConfigureActionLabel(TMP_Text label)
    {
        if (label == null) return;
        label.enableAutoSizing = true;
        label.fontSizeMin = 9f;
        label.fontSizeMax = 15f;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
    }

    bool TryGetUniqueItemForRole(int role, int itemCount, out UniqueItem item)
    {
        int relative = role - CenterRole;
        int rank = relative == 0 ? 0 : relative > 0 ? relative * 2 - 1 : -relative * 2;
        if (rank >= Mathf.Min(itemCount, SlotCount))
        {
            item = default;
            return false;
        }

        item = m_UniqueItems[WrapIndex(m_CurrentIndex + relative, itemCount)];
        return item.Data != null;
    }

    public int CurrentDataIndex =>
        m_CurrentIndex >= 0 && m_CurrentIndex < m_UniqueItems.Count && m_UniqueItems[m_CurrentIndex].Data != null
            ? m_UniqueItems[m_CurrentIndex].Data.DataIndex
            : -1;

    public bool TryGetCurrentDataIndex(out int dataIndex)
    {
        BuildUniqueItemList();
        dataIndex = CurrentDataIndex;
        return dataIndex >= 0;
    }

    public void SelectDataIndex(int dataIndex)
    {
        int itemCount = BuildUniqueItemList();
        int index = FindUniqueItemIndex(dataIndex);
        if (index < 0) return;
        m_CurrentIndex = index;
        InitializeSlots(itemCount);
    }

    internal void SelectSlotFromPointer(int physicalSlot)
    {
        // 移動中は表示データと選択インデックスの更新時点が異なるため、クリックを受け付けない。
        if (m_SlideSequence?.IsActive() == true) return;
        if (!CanInteractWithSliderPointer()) return;
        int itemCount = BuildUniqueItemList();
        for (int role = 0; role < SlotCount; role++)
        {
            if (GetSlotIndex(role) != physicalSlot ||
                !TryGetUniqueItemForRole(role, itemCount, out UniqueItem item))
                continue;
            int index = FindUniqueItemIndex(item.Data.DataIndex);
            if (index >= 0)
            {
                m_CurrentIndex = index;
                AudioManager.Instance.PlaySE(SeType.ItemSliderNavigate);
                InitializeSlots(itemCount);
            }
            return;
        }
    }

    internal void ScrollFromPointer(float delta)
    {
        if (!CanInteractWithSliderPointer()) return;
        if (Mathf.Abs(delta) > 0.01f) NavigateItem(delta > 0f ? -1 : 1);
    }

#if UNITY_EDITOR
    void EnsureInventoryHudPresentation()
    {
        ConfigureInventoryHudFrame();
        m_SlotRarityStars = new TextMeshProUGUI[SlotCount];
        m_SlotRarityBadges = new Image[SlotCount];
        TMP_FontAsset font = m_ItemNameText != null ? m_ItemNameText.font : null;
        for (int slot = 0; slot < SlotCount; slot++)
        {
            if (!IsSlotValid(slot) || m_SlotRects[slot] == null) continue;
            RectTransform root = m_SlotRects[slot];
            SliderInventoryIcon pointer = root.gameObject.TryGetComponent(out SliderInventoryIcon existing)
                ? existing
                : root.gameObject.AddComponent<SliderInventoryIcon>();
            pointer.Bind(this, slot);

            RectTransform badgeRect = CreateRuntimeRect(root, "InventoryHudRarityBadge");
            m_SlotRarityBadges[slot] = badgeRect.gameObject.AddComponent<Image>();
            m_SlotRarityBadges[slot].raycastTarget = false;
            SetRuntimeAnchors(badgeRect, new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(5f, 0f));

            m_SlotRarityStars[slot] = CreateRuntimeText(root, "InventoryHudRarityStars", font, 10f,
                TextAlignmentOptions.Bottom, new Vector2(0.08f, 0.02f), new Vector2(0.92f, 0.23f),
                Vector2.zero, Vector2.zero);
            m_SlotRarityStars[slot].color = OasHudTheme.Action;

        }

        m_CurrentRarityStars = null;
        m_CurrentDescriptionText = CreateRuntimeText(transform, "InventoryHudDescription", font, 15f, TextAlignmentOptions.Top,
            new Vector2(0.21f, 0.04f), new Vector2(0.54f, 0.25f), Vector2.zero, Vector2.zero);
        m_CurrentDescriptionText.overflowMode = TextOverflowModes.Ellipsis;
        m_ActionHintText = CreateRuntimeText(transform, "InventoryHudActionHints", font, 15f, TextAlignmentOptions.Center,
            new Vector2(0.36f, 0.86f), new Vector2(0.64f, 0.98f), Vector2.zero, Vector2.zero);
        m_ActionHintText.overflowMode = TextOverflowModes.Overflow;
        m_ActionHintText.textWrappingMode = TextWrappingModes.NoWrap;

        EditorCompactSavedPresentation();
    }

    void ConfigureInventoryHudFrame()
    {
        if (m_RectTransform == null) return;

        // 既存マスクの内側へ、カルーセル・説明・操作を全て収める下部中央HUDに広げる。
        m_RectTransform.anchorMin = new Vector2(0.5f, 0f);
        m_RectTransform.anchorMax = new Vector2(0.5f, 0f);
        m_RectTransform.pivot = new Vector2(0.5f, 0.5f);
        ApplyMockBSliderLayout();
        OasRoundedGraphic surface = OasHudTheme.AddSurface(gameObject, OasHudTheme.Panel, 6f, 1f);
        surface.raycastTarget = false;
        if (TryGetComponent(out RectMask2D legacyRootMask)) legacyRootMask.enabled = false;
        DroneCameraFilterCtrl.RegisterUiExclusion(m_RectTransform, 6f);
        if (transform.Find("Viewport") is RectTransform viewport)
            SetRuntimeAnchors(viewport, new Vector2(0.05f, 0.34f), new Vector2(0.95f, 0.86f), Vector2.zero, Vector2.zero);
        if (transform.Find("NameRow") is RectTransform nameRow)
            SetRuntimeAnchors(nameRow, new Vector2(0.2f, 0.24f), new Vector2(0.57f, 0.38f), Vector2.zero, Vector2.zero);
        Transform oldNamePlate = transform.Find("NamePlate");
        if (oldNamePlate != null)
            oldNamePlate.gameObject.SetActive(false);
        if (m_LeftHintText != null)
        {
            m_LeftHintText.rectTransform.anchorMin = new Vector2(0.025f, 0.6f);
            m_LeftHintText.rectTransform.anchorMax = new Vector2(0.025f, 0.6f);
            m_LeftHintText.rectTransform.anchoredPosition = Vector2.zero;
        }
        if (m_RightHintText != null)
        {
            m_RightHintText.rectTransform.anchorMin = new Vector2(0.975f, 0.6f);
            m_RightHintText.rectTransform.anchorMax = new Vector2(0.975f, 0.6f);
            m_RightHintText.rectTransform.anchoredPosition = Vector2.zero;
        }
        if (TryGetComponent(out UiDistortionTarget distortionTarget))
        {
            distortionTarget.Apply(0f, 0f, null);
            distortionTarget.enabled = false;
        }
        DisableLegacySliderDecoration(transform, "PanelFrame");
        DisableLegacySliderDecoration(transform, "ScanLines");
        DisableLegacySliderDecoration(transform, "GrimeVignette");
        DisableLegacySliderDecoration(transform, "DustScratches");
        DisableLegacySliderDecoration(transform, "Background");
        DisableLegacySliderDecoration(transform, "CenterSelectFrame");
        for (int i = 0; i < transform.childCount; i++)
        {
            Transform child = transform.GetChild(i);
            if ((child.name == "KeyCap" || child.name.Contains("Scratch") ||
                 child.name.Contains("Scanline") || child.name.Contains("ScanLines") || child.name.Contains("Corner")) &&
                child.TryGetComponent(out Graphic _))
                child.gameObject.SetActive(false);
        }
        for (int slot = 0; slot < SlotCount; slot++)
        {
            if (!IsSlotValid(slot) || m_SlotRects[slot] == null) continue;
            DisableLegacySliderDecoration(m_SlotRects[slot], "Frame");
            DisableLegacySliderDecoration(m_SlotRects[slot], "Background");
            if (HasSlotBackground(slot)) m_SlotBackgrounds[slot].enabled = false;
            OasRoundedGraphic slotSurface = OasHudTheme.AddSurface(
                m_SlotRects[slot].gameObject, OasHudTheme.Card, 5f, 1f);
            slotSurface.raycastTarget = true;
        }
        m_BaseAnchoredPosition = m_RectTransform.anchoredPosition;
    }
#endif

    void BindSavedInventoryHudPresentation()
    {
        if (m_RectTransform == null || m_NameMarquee == null || m_DescriptionMarquee == null ||
            m_SlotRarityStars == null || m_SlotRarityStars.Length != SlotCount)
        {
            Debug.LogError("[OAS HUD] ItemSliderの保存済み参照が不足しています。OasGameHudAuthoringを実行してください。", this);
            return;
        }

        for (int slot = 0; slot < SlotCount; slot++)
        {
            if (!IsSlotValid(slot) || m_SlotRects[slot] == null) continue;
            if (m_SlotRects[slot].TryGetComponent(out SliderInventoryIcon pointer))
                pointer.Bind(this, slot);
        }
        DroneCameraFilterCtrl.RegisterUiExclusion(m_RectTransform, 6f);
    }

#if UNITY_EDITOR
    static void DisableLegacySliderDecoration(Transform root, string objectName)
    {
        if (root == null) return;
        foreach (Graphic graphic in root.GetComponentsInChildren<Graphic>(true))
            if (graphic != null && graphic.name.Equals(objectName, StringComparison.OrdinalIgnoreCase) &&
                graphic is not TMP_Text && graphic is not OasRoundedGraphic)
            {
                graphic.enabled = false;
                graphic.gameObject.SetActive(false);
            }
    }

    internal void RefreshMockBResponsiveLayout()
    {
        ApplyResponsiveSlotLayout();
    }

    void ApplyMockBSliderLayout()
    {
        if (m_RectTransform != null) m_BaseAnchoredPosition = m_RectTransform.anchoredPosition;
    }
#endif

#if UNITY_EDITOR
    public void EditorBuildSavedPresentation(UIcanvasCtrl owner)
    {
        if (Application.isPlaying)
            throw new InvalidOperationException("Play中はItemSliderを再構築できません。");
        m_UIcanvasCtrl = owner;
        if (!TryGetComponent(out m_RectTransform))
            throw new InvalidOperationException("ItemSliderのRectTransformが見つかりません。");
        if (m_SliderCanvasGroup == null)
            TryGetComponent(out m_SliderCanvasGroup);
        m_ShowSlotCountBadges = true;
        m_BaseAnchoredPosition = m_RectTransform.anchoredPosition;
        RebuildRoleArrays();
        string[] generatedNames =
        {
            "InventoryHudDescription", "InventoryHudActionHints", "InventoryHudOpenList", "InventoryHudPlace",
        };
        for (int i = 0; i < generatedNames.Length; i++)
        {
            Transform child = transform.Find(generatedNames[i]);
            if (child != null) DestroyImmediate(child.gameObject);
        }
        for (int slot = 0; slot < SlotCount; slot++)
        {
            if (!IsSlotValid(slot) || m_SlotRects[slot] == null) continue;
            Transform badge = m_SlotRects[slot].Find("InventoryHudRarityBadge");
            if (badge != null) DestroyImmediate(badge.gameObject);
            Transform stars = m_SlotRects[slot].Find("InventoryHudRarityStars");
            if (stars != null) DestroyImmediate(stars.gameObject);
        }
        EnsureInventoryHudPresentation();
    }

    /// <summary>既存の保存済みHUDを、縦位置を保ったまま小型表示へ変換する。</summary>
    public void EditorCompactSavedPresentation()
    {
        if (Application.isPlaying)
            throw new InvalidOperationException("Play中はItemSliderを変更できません。");
        if (!TryGetComponent(out m_RectTransform)) return;
        foreach (string obsolete in new[] { "InventoryHudOpenList", "InventoryHudPlace" })
        {
            Transform child = transform.Find(obsolete);
            if (child != null) DestroyImmediate(child.gameObject);
        }
        m_SlotSpacing = 84f;
        if (transform.Find("Viewport") is RectTransform viewport)
        {
            viewport.anchorMin = new Vector2(0.1f, viewport.anchorMin.y);
            viewport.anchorMax = new Vector2(0.9f, viewport.anchorMax.y);
            viewport.offsetMin = new Vector2(0f, viewport.offsetMin.y);
            viewport.offsetMax = new Vector2(0f, viewport.offsetMax.y);
        }
        if (transform.Find("NameRow") is RectTransform nameRow)
        {
            nameRow.anchorMin = new Vector2(0.5f, nameRow.anchorMin.y);
            nameRow.anchorMax = new Vector2(0.5f, nameRow.anchorMax.y);
            nameRow.pivot = new Vector2(0.5f, nameRow.pivot.y);
            nameRow.anchoredPosition = new Vector2(0f, nameRow.anchoredPosition.y);
        }
        if (m_ItemNameText != null)
        {
            m_ItemNameText.fontSize = 20f;
            m_NameMarquee = CreateSavedMarquee(m_ItemNameText, "NameViewport");
            m_NameViewportLayout = m_NameMarquee.gameObject.TryGetComponent(out LayoutElement layout)
                ? layout : m_NameMarquee.gameObject.AddComponent<LayoutElement>();
            m_NameViewportLayout.minWidth = 0f;
            m_NameViewportLayout.flexibleWidth = 0f;
            m_NameViewportLayout.preferredHeight = 28f;
        }
        if (m_CurrentDescriptionText != null)
        {
            m_DescriptionMarquee = CreateSavedMarquee(m_CurrentDescriptionText, "InventoryHudDescription");
            RectTransform rect = (RectTransform)m_DescriptionMarquee.transform;
            rect.anchorMin = new Vector2(0.1f, rect.anchorMin.y);
            rect.anchorMax = new Vector2(0.9f, rect.anchorMax.y);
            rect.offsetMin = new Vector2(0f, rect.offsetMin.y);
            rect.offsetMax = new Vector2(0f, rect.offsetMax.y);
        }
        ConfigureCompactHint(m_LeftHintText, 0.05f);
        ConfigureCompactHint(m_RightHintText, 0.95f);
        if (m_ActionHintText != null)
        {
            m_ActionHintText.fontSize = 24f;
            m_ActionHintText.enableAutoSizing = false;
            m_ActionHintText.textWrappingMode = TextWrappingModes.NoWrap;
            SetRuntimeAnchors(m_ActionHintText.rectTransform, new Vector2(0.25f, 0.9f),
                new Vector2(0.75f, 0.9f), new Vector2(0f, -14f), new Vector2(0f, 14f));
        }
        ApplyResponsiveSlotLayout();
        UnityEditor.EditorUtility.SetDirty(this);
    }

    static void ConfigureCompactHint(TMP_Text text, float anchorX)
    {
        if (text == null) return;
        text.fontSize = 24f;
        text.enableAutoSizing = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        RectTransform rect = text.rectTransform;
        rect.anchorMin = new Vector2(anchorX, rect.anchorMin.y);
        rect.anchorMax = new Vector2(anchorX, rect.anchorMax.y);
        rect.anchoredPosition = new Vector2(0f, rect.anchoredPosition.y);
        rect.sizeDelta = new Vector2(40f, 32f);
    }

    static InventoryHudMarquee CreateSavedMarquee(TMP_Text text, string viewportName)
    {
        if (text.transform.parent != null && text.transform.parent.name == viewportName &&
            text.transform.parent.TryGetComponent(out InventoryHudMarquee existing))
            return existing;
        RectTransform source = text.rectTransform;
        RectTransform viewport = CreateRuntimeRect(source.parent, viewportName);
        viewport.SetSiblingIndex(source.GetSiblingIndex());
        viewport.anchorMin = source.anchorMin;
        viewport.anchorMax = source.anchorMax;
        viewport.pivot = source.pivot;
        viewport.sizeDelta = source.sizeDelta;
        viewport.anchoredPosition = source.anchoredPosition;
        viewport.localScale = source.localScale;
        source.SetParent(viewport, false);
        if (source.name == viewportName) source.name = "DescriptionText";
        text.enableAutoSizing = false;
        // Bitmap系フォントにも対応するステンシルマスクを使う。
        Image image = viewport.gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        Mask mask = viewport.gameObject.AddComponent<Mask>();
        mask.showMaskGraphic = false;
        InventoryHudMarquee marquee = viewport.gameObject.AddComponent<InventoryHudMarquee>();
        marquee.EditorConfigure(text, viewport);
        return marquee;
    }
#endif

    string ResolvePrompt(InputAction action, bool includeCompositeModifier, string fallback)
    {
        if (action == null) return fallback;
        bool wantGamepad = m_IsGamepadMode;
        var parts = new List<string>(2);
        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding binding = action.bindings[i];
            string path = binding.effectivePath;
            if (string.IsNullOrEmpty(path) || binding.isComposite) continue;
            bool isGamepad = path.StartsWith("<Gamepad>", StringComparison.OrdinalIgnoreCase);
            bool isKeyboard = path.StartsWith("<Keyboard>", StringComparison.OrdinalIgnoreCase);
            if ((wantGamepad && !isGamepad) || (!wantGamepad && !isKeyboard)) continue;
            if (!includeCompositeModifier && binding.isPartOfComposite &&
                string.Equals(binding.name, "Modifier", StringComparison.OrdinalIgnoreCase))
                continue;
            string iconPath = string.Equals(path, "<Keyboard>/shift", StringComparison.OrdinalIgnoreCase)
                ? "<Keyboard>/leftShift"
                : path;
            string label = m_UIcanvasCtrl?.InputPromptIconSet?.GetGlyphTag(iconPath, wantGamepad, false);
            if (string.IsNullOrEmpty(label))
                label = InputControlPath.ToHumanReadableString(path, InputControlPath.HumanReadableStringOptions.OmitDevice);
            if (!string.IsNullOrEmpty(label)) parts.Add(label);
            if (!binding.isPartOfComposite || wantGamepad) break;
        }
        return parts.Count > 0 ? string.Join("+", parts) : fallback;
    }

#if UNITY_EDITOR
    static RectTransform CreateRuntimeRect(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static TextMeshProUGUI CreateRuntimeText(Transform parent, string name, TMP_FontAsset font, float size,
        TextAlignmentOptions alignment, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        RectTransform rect = CreateRuntimeRect(parent, name);
        SetRuntimeAnchors(rect, anchorMin, anchorMax, offsetMin, offsetMax);
        TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = new Color32(243, 230, 206, 255);
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.Normal;
        return text;
    }

    static Button CreateRuntimeButton(Transform parent, string name, TMP_FontAsset font, string label,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        RectTransform rect = CreateRuntimeRect(parent, name);
        SetRuntimeAnchors(rect, anchorMin, anchorMax, offsetMin, offsetMax);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = new Color32(237, 137, 63, 255);
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        TextMeshProUGUI text = CreateRuntimeText(rect, "Label", font, 16f, TextAlignmentOptions.Center,
            Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
        text.text = label;
        text.color = new Color32(36, 27, 22, 255);
        text.enableAutoSizing = true;
        text.fontSizeMin = 12f;
        text.fontSizeMax = 16f;
        return button;
    }

    static void SetRuntimeAnchors(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }
#endif

    int GetSlotIndex(int role)
    {
        return WrapIndex(role + m_SlotRoleOffset, SlotCount);
    }

    bool IsSlotValid(int slot)
    {
        return slot >= 0
            && m_SlotRects != null
            && m_SlotIcons != null
            && m_SlotCGs != null
            && slot < m_SlotRects.Length
            && slot < m_SlotIcons.Length
            && slot < m_SlotCGs.Length;
    }

    bool HasSlotBackground(int slot)
    {
        return m_SlotBackgrounds != null
            && slot >= 0
            && slot < m_SlotBackgrounds.Length
            && m_SlotBackgrounds[slot] != null;
    }

    void RebuildRoleArrays()
    {
        int slotCount = SlotCount;
        int centerRole = CenterRole;
        m_RoleX = new float[slotCount];
        m_RoleScale = new float[slotCount];
        m_RoleAlpha = new float[slotCount];

        for (int role = 0; role < slotCount; role++)
        {
            int distance = Mathf.Abs(role - centerRole);
            m_RoleX[role] = (role - centerRole) * EffectiveSlotSpacing;
            m_RoleScale[role] = distance == 0 ? m_CenterScale : distance == 1 ? m_SideScale : m_OuterScale;
            m_RoleAlpha[role] = distance == 0 ? 1f : distance == 1 ? m_SideAlpha : m_OuterAlpha;
        }
    }

    float[] GetRoleX() => m_RoleX;
    float[] GetRoleScale() => m_RoleScale;
    float[] GetRoleAlpha() => m_RoleAlpha;

    float EffectiveSlotSpacing => m_EffectiveSlotSpacing > 0f
        ? m_EffectiveSlotSpacing
        : Mathf.Max(0f, m_SlotSpacing);

    internal void ApplyResponsiveSlotLayout()
    {
        if (m_RectTransform == null && !TryGetComponent(out m_RectTransform)) return;
        RectTransform viewport = transform.Find("Viewport") as RectTransform;
        float viewportWidth = viewport != null ? viewport.rect.width : m_RectTransform.rect.width;
        if (viewportWidth <= 0f) return;

        int outerDistance = Mathf.Max(1, SlotCount / 2);
        float neighborScale = Mathf.Max(m_CenterScale + m_SideScale, m_SideScale + m_OuterScale) * 0.5f;
        float fittedSize = Mathf.Max(0f, (viewportWidth - outerDistance * 16f) /
            Mathf.Max(0.001f, outerDistance * 2f * neighborScale + m_OuterScale));
        float heightLimit = viewport != null ? viewport.rect.height / Mathf.Max(0.001f, m_CenterScale) : 72f;
        float slotSize = Mathf.Min(72f, fittedSize, Mathf.Max(0f, heightLimit));
        if (m_SlotRects != null)
            for (int i = 0; i < m_SlotRects.Length; i++)
                if (m_SlotRects[i] != null)
                {
                    m_SlotRects[i].sizeDelta = Vector2.one * slotSize;
                    if (m_SlotIcons != null && i < m_SlotIcons.Length && m_SlotIcons[i] != null)
                        m_SlotIcons[i].rectTransform.sizeDelta = Vector2.one * (slotSize * 0.8625f);
                }

        float maxSlotWidth = 0f;
        if (m_SlotRects != null)
            for (int i = 0; i < m_SlotRects.Length; i++)
                if (m_SlotRects[i] != null) maxSlotWidth = Mathf.Max(maxSlotWidth, m_SlotRects[i].rect.width);
        float outerHalfWidth = maxSlotWidth * Mathf.Max(0f, m_OuterScale) * 0.5f;
        float fittingSpacing = Mathf.Max(0f, (viewportWidth * 0.5f - outerHalfWidth) / outerDistance);
        m_EffectiveSlotSpacing = Mathf.Min(Mathf.Max(0f, m_SlotSpacing), fittingSpacing);

        bool interruptedSlide = Application.isPlaying && m_SlideSequence != null && m_SlideSequence.IsActive();
        if (interruptedSlide)
            m_SlideSequence.Kill(false);
        m_SlideSequence = null;
        if (Application.isPlaying)
        {
            m_NameFadeTween?.Kill(false);
            m_NameFadeTween = null;
            int itemCount = BuildUniqueItemList();
            if (interruptedSlide)
            {
                RefreshAllSlotData(itemCount);
                UpdateItemNameText(itemCount);
            }
            if (m_ItemNameCG != null) m_ItemNameCG.alpha = itemCount > 0 ? 1f : 0f;
        }
        RebuildRoleArrays();
        SnapSlotsToCurrentRoles();
        RefreshMarqueeLayout();
    }

    void SnapSlotsToCurrentRoles()
    {
        if (m_RoleX == null || m_RoleScale == null || m_RoleAlpha == null) return;
        for (int role = 0; role < SlotCount; role++)
        {
            int slot = GetSlotIndex(role);
            if (!IsSlotValid(slot)) continue;
            if (m_SlotRects[slot] != null)
            {
                m_SlotRects[slot].anchoredPosition = new Vector2(m_RoleX[role], 0f);
                m_SlotRects[slot].localScale = Vector3.one * m_RoleScale[role];
            }
            if (m_SlotCGs[slot] != null) m_SlotCGs[slot].alpha = m_RoleAlpha[role];
        }
    }

    void EnsureRoleArrays()
    {
        int slotCount = SlotCount;
        if (m_RoleX != null && m_RoleX.Length == slotCount &&
            m_RoleScale != null && m_RoleScale.Length == slotCount &&
            m_RoleAlpha != null && m_RoleAlpha.Length == slotCount)
            return;
        RebuildRoleArrays();
    }

    static int WrapIndex(int index, int count)
    {
        return count <= 0 ? 0 : (index % count + count) % count;
    }
}
