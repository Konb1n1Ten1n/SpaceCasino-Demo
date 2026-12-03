using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Threading;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class Casino_CameraMoveCtrl : MonoBehaviour
{
    public InputAction DisableCameraAction;
    public InputAction DashAction;
    // 新Input System: WASD/左スティックなどの移動入力。x=左右、y=前後として扱う。
    public InputAction MoveAction;
    // 新Input System: マウスdelta/右スティックなどの視点操作入力。
    public InputAction LookAction;
    public InputAction RadialMenuAction;
    public InputAction ZoomInAction;
    public InputAction ZoomOutAction;

    InputAction m_CameraClickAction;
    InputAction m_CancelCameraAction;

    [Header("ターゲット設定")]
    [SerializeField] Transform m_Target;
    public Camera MainCamera;
    [SerializeField] UIcanvasCtrl m_UICanvasCtrl;
    [SerializeField] Transform m_TargetFrontObject;

    // CameraManager から取得する設定（デフォルト値を用意）
    float m_MoveSpeed = 50f;
    float m_Acceleration = 5f;
    float m_Deceleration = 3f;
    [SerializeField, Min(1f)] float m_SprintSpeedMultiplier = 1.8f;

    float m_Distance = 10f;
    float m_MinDistance = 2f;
    float m_MaxDistance = 20f;
    float m_ZoomSpeed = 2f;
    bool m_DistanceInitialized;

    float m_FloatAmplitude = 0.2f;
    float m_FloatSpeed = 1f;
    // 浮遊揺れの倍率と中心オフセット。寄り画のあいだだけ絞るために
    // SetFloatingAnimationOverride / ClearFloatingAnimationOverride で切り替える
    float m_FloatingScaleCurrent = 1f;
    float m_FloatingScaleTarget = 1f;
    float m_FloatingScaleFrom = 1f;
    float m_FloatingOffsetCurrent;
    float m_FloatingOffsetTarget;
    float m_FloatingOffsetFrom;
    // 0→1 で From から Target へ補間する進捗。1 で補間完了
    float m_FloatingBlendT = 1f;
    const float FloatingAnimationBlendSeconds = 0.25f;

    bool m_FirstPersonMode = false;
    float m_MouseSensitivity = 2f;
    bool m_LastLookInputFromGamepad;
    float m_FirstPersonMoveSpeed = 5f;
    float m_MinPitch = -80f;
    float m_MaxPitch = 80f;
    [SerializeField, Range(0f, 1f)] float m_CameraControlSoundInputDeadzone = 0.08f;

    // 床からの高さ（レイキャストで検出した床位置からどれだけ上に置くか）
    [SerializeField] float m_FloorOffset = 2f;
    [SerializeField] LayerMask m_FloorLayer = ~0; // デフォルトは全部

    [Header("カメラ設定")]
    [SerializeField] float m_EyeHeight = 1.5f; // プレイヤーの目の高さ

    // クリック可能なオブジェクトのレイヤー
    [Header("クリック検出設定")]
    [SerializeField] LayerMask m_ClickableLayer = ~0;

    float m_FloatTime;
    Vector2 m_CurrentVelocity;
    float m_Yaw;
    float m_Pitch;
    Ray m_InteractionObjectRay;
    RaycastHit m_InteractionObjectHit = new RaycastHit();
    ICasinoInteractable m_CurrentInteractable;
    GameObject m_LastHitObject;
    float m_InteractionRayDistance = 5f;

    [SerializeField, ReadOnly] bool m_CameraControlEnabled = false;
    [ReadOnly] public bool InteractionFixedCamera;

    [SerializeField, Tooltip("有効化時に歩行カメラ操作を自動開始する。ゲーム用カメラとしてのみ使う場合（HomeSceneの卓セッション）は false にする")]
    bool m_EnableControlOnStart = true;

    [SerializeField] CharacterController m_CharacterController;
    float m_VerticalVelocity = 0f;
    public bool IsCameraControlEnabled => m_CameraControlEnabled;
    public InputAction CameraClickAction => m_CameraClickAction;
    public bool IsRadialMenuHoldActive => m_IsRadialMenuHoldActive;
    public int CurrentRadialSelectedSlice => _radialSelectedSlice;
    public float CurrentRadialInputAngle => _radialInputAngle;
    public float CurrentRadialInputStrength => _radialInputStrength;

    [Header("Radial Menu Debug")]
    [SerializeField] bool _showRadialDebug;
    [SerializeField, Range(2, 16)] int _radialSliceCount = 8;
    [SerializeField, Range(0f, 1f)] float _radialDeadZone = 0.25f;
    [SerializeField] float _radialDebugRadius = 96f;
    [SerializeField] Vector2 _radialDebugScreenOffset = Vector2.zero;
    [SerializeField, ReadOnly] Vector2 _radialInput;
    [SerializeField, ReadOnly] float _radialInputAngle;
    [SerializeField, ReadOnly] float _radialInputStrength;
    [SerializeField, ReadOnly] int _radialSelectedSlice = -1;
    bool m_IsRadialMenuHoldActive;
    bool m_ShowCursorOnRelease;
    bool m_IsRadialMenuKeyboardMouseInput;
    bool m_RadialMouseStartedLocked;
    Vector2 m_RadialMouseStartPosition;
    Vector2 m_RadialMouseAccumulatedDelta;
    int m_RadialMouseDeltaReadFrame = -1;
    const float RadialMouseFullStrengthPixels = 120f;
    Action m_OnSettingsChangedHandler;
    static Texture2D s_RadialDebugTexture;
    bool m_StartedOnce;

    public bool IsRadialMenuKeyboardMouseInput =>
        m_IsRadialMenuHoldActive && m_IsRadialMenuKeyboardMouseInput;

    void OnEnable()
    {
        // このリグは卓セッションごと SetActive(true/false) されるが、GameObject を落としても
        // フィールドは保持される。着席拒否・15秒タイムアウト・惑星ワープのように
        // ゲーム側の解放処理を通らずにセッションが終わると寄り画用の絞りが残るため、
        // 有効化のたびに既定へ戻す（初回はフィールド初期化子と同値なので、
        // m_StartedOnce による早期 return より前に置いても実質何も起きない。防御的に前へ出している）。
        // 位相も戻すのは、CasinoTableSessionCtrl が localPosition = Vector3.zero で作る
        // 「視点ジャンプをゼロにする」ポーズに揃えるため。ハンドオフまでに数フレーム進むので
        // ぴったり 0 にはならないが、残差は従来の ±35mm から 1〜2mm に縮む
        m_FloatTime = 0f;
        ClearFloatingAnimationOverride(immediate: true);

        // 初回アクティブ化時は Start が初期化を担当する（OnEnable → Start の順で呼ばれる）。
        // 再アクティブ化時のみ、OnDisable で破棄した InputAction 等を再構築する。
        if (!m_StartedOnce)
            return;

        CameraManager.Instance.Casino_MainCameraCtrl = this;

        // 再配置後の transform から Yaw/Pitch を再同期する
        Vector3 euler = transform.eulerAngles;
        m_Yaw = euler.y;
        m_Pitch = euler.x > 180f ? euler.x - 360f : euler.x;

        var mgr = CameraManager.Instance;
        if (mgr != null)
        {
            ApplySettings(mgr);
            m_OnSettingsChangedHandler = () => ApplySettings(mgr);
            mgr.OnSettingsChanged += m_OnSettingsChangedHandler;
        }

        // ゲーム用カメラとしてのみ使う場合（m_EnableControlOnStart=false）は
        // 有効化時に自前で姿勢を初期化しない（床スナップ・Yaw/Pitch再構成による視点ジャンプを防ぐ。
        // ポーズは CasinoTableSessionCtrl が有効化後に設定する）
        if (m_EnableControlOnStart)
        {
            SnapToFloor();
            UpdateCameraPosition();
        }
        InitializeInputActions();
        if (m_EnableControlOnStart)
            EnableCameraControl();
    }

    void Start()
    {
        m_StartedOnce = true;
        CameraManager.Instance.Casino_MainCameraCtrl = this;

        if (m_Target == null)
        {
            Debug.LogWarning("ターゲットが設定されていません。ファーストパーソンとして動作します。");
        }

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        Vector3 euler = transform.eulerAngles;
        m_Yaw = euler.y;
        m_Pitch = euler.x;

        // カメラが誤ってターゲットの子になっていると位置が追随してしまう可能性がある。
        if (m_Target != null && transform.parent == m_Target)
            transform.SetParent(null);

        // CameraManager があれば設定を適用して変更通知を購読
        var mgr = CameraManager.Instance;
        if (mgr != null)
        {
            ApplySettings(mgr);
            m_OnSettingsChangedHandler = () => ApplySettings(mgr);
            mgr.OnSettingsChanged += m_OnSettingsChangedHandler;
        }

        // 初期位置を床に合わせてスナップ
        // （ゲーム用カメラ専用時は姿勢初期化を行わない。OnEnable 側と同じ理由）
        if (m_EnableControlOnStart)
        {
            SnapToFloor();
            UpdateCameraPosition();
        }
        InitializeInputActions();
        if (m_EnableControlOnStart)
            EnableCameraControl();
    }

    void OnDisable()
    {
        CancelRadialMenuHold(false);
        StopCameraControlMoveSE();
        var mgr = CameraManager.Instance;
        if (mgr != null && m_OnSettingsChangedHandler != null)
            mgr.OnSettingsChanged -= m_OnSettingsChangedHandler;

        if (DisableCameraAction != null)
        {
            DisableCameraAction.started -= OnDisableCameraHoldStarted;
            DisableCameraAction.canceled -= OnDisableCameraHoldCanceled;
        }

        if (m_CancelCameraAction != null)
            m_CancelCameraAction.performed -= OnCancelCameraPressed;

        DisposeInputAction(ref DisableCameraAction);
        DisposeInputAction(ref DashAction);
        DisposeInputAction(ref MoveAction);
        DisposeInputAction(ref LookAction);
        DisposeInputAction(ref RadialMenuAction);
        DisposeInputAction(ref ZoomInAction);
        DisposeInputAction(ref ZoomOutAction);
        DisposeInputAction(ref m_CameraClickAction);
        DisposeInputAction(ref m_CancelCameraAction);
    }

    void InitializeInputActions()
    {
        // 既定バインドは旧操作と同じキーを使い、キーコンフィグではAction側だけを差し替える。
        DisableCameraAction = new InputAction("DisableCamera", InputActionType.Button);
        DisableCameraAction.AddBinding("<Keyboard>/space");
        // ゲームパッドのLT/RT長押し中だけカメラ操作を止め、リングメニュー入力を読む。
        // LBはUIのベット額調整ショートカットに転用するため除外。
        DisableCameraAction.AddBinding("<Gamepad>/leftTrigger");
        DisableCameraAction.AddBinding("<Gamepad>/rightTrigger");
        DisableCameraAction.AddBinding("<Joystick>/button5");
        DisableCameraAction.AddBinding("<Joystick>/button7");
        DisableCameraAction.AddBinding("*/{SecondaryTrigger}");
        DisableCameraAction.AddBinding("*/{PrimaryTrigger}");
        DisableCameraAction.started += OnDisableCameraHoldStarted;
        DisableCameraAction.canceled += OnDisableCameraHoldCanceled;
        DisableCameraAction.Enable();

        m_CancelCameraAction = new InputAction("CancelCameraControl", InputActionType.Button);
        m_CancelCameraAction.AddBinding("<Keyboard>/escape");
        m_CancelCameraAction.AddBinding("<Gamepad>/buttonEast");
        m_CancelCameraAction.AddBinding("<Gamepad>/start");
        m_CancelCameraAction.AddBinding("<Joystick>/button2");
        m_CancelCameraAction.AddBinding("*/{Cancel}");
        m_CancelCameraAction.AddBinding("*/{Back}");
        m_CancelCameraAction.performed += OnCancelCameraPressed;
        m_CancelCameraAction.Enable();

        DashAction = new InputAction("Dash", InputActionType.Button);
        DashAction.AddBinding("<Gamepad>/leftStickPress");
        DashAction.AddBinding("<Joystick>/button10");
        DashAction.AddCompositeBinding("OptionalModifier")
            .With("Modifier", "")
            .With("Binding", "<Keyboard>/leftShift");
        DashAction.Enable();

        MoveAction = CreateDefaultMoveAction();
        MoveAction.Enable();

        RadialMenuAction = new InputAction("Radial Menu", InputActionType.Value, "<Gamepad>/leftStick");
        RadialMenuAction.AddBinding("<Gamepad>/dpad");
        RadialMenuAction.AddBinding("<Joystick>/stick");
        RadialMenuAction.AddBinding("*/{Primary2DMotion}");
        RadialMenuAction.Enable();

        LookAction = new InputAction("Look", InputActionType.PassThrough);
        LookAction.expectedControlType = "Vector2";
        LookAction.AddBinding("<Mouse>/delta");
        LookAction.AddBinding("*/{Secondary2DMotion}");
        LookAction.AddCompositeBinding("2DVector(mode=1)")
            .With("Up", "<Gamepad>/rightStick/up")
            .With("Down", "<Gamepad>/rightStick/down")
            .With("Left", "<Gamepad>/rightStick/left")
            .With("Right", "<Gamepad>/rightStick/right");
        LookAction.Enable();

        m_CameraClickAction = new InputAction("CameraClick", InputActionType.Button);
        m_CameraClickAction.AddBinding("<Mouse>/leftButton");
        m_CameraClickAction.AddBinding("<Gamepad>/buttonSouth");
        m_CameraClickAction.AddBinding("<Joystick>/trigger");
        m_CameraClickAction.AddBinding("<Joystick>/button1");
        m_CameraClickAction.AddBinding("*/{Submit}");
        m_CameraClickAction.AddBinding("*/{PrimaryAction}");
        m_CameraClickAction.Enable();

        ZoomInAction = new InputAction("ZoomIn", InputActionType.Button);
        ZoomInAction.AddBinding("<Mouse>/scroll/up");
        ZoomInAction.Enable();

        ZoomOutAction = new InputAction("ZoomOut", InputActionType.Button);
        ZoomOutAction.AddBinding("<Mouse>/scroll/down");
        ZoomOutAction.Enable();
    }

    InputAction CreateDefaultMoveAction()
    {
        var action = new InputAction("Move", InputActionType.Value);
        action.expectedControlType = "Vector2";
        action.AddCompositeBinding("2DVector(mode=1)")
            .With("Up", "<Keyboard>/w")
            .With("Down", "<Keyboard>/s")
            .With("Left", "<Keyboard>/a")
            .With("Right", "<Keyboard>/d");
        action.AddCompositeBinding("2DVector(mode=1)")
            .With("Up", "<Gamepad>/leftStick/up")
            .With("Down", "<Gamepad>/leftStick/down")
            .With("Left", "<Gamepad>/leftStick/left")
            .With("Right", "<Gamepad>/leftStick/right");
        action.AddBinding("<Joystick>/stick");
        action.AddBinding("<Joystick>/{Hatswitch}");
        action.AddBinding("*/{Primary2DMotion}");
        action.AddBinding("*/{Hatswitch}");
        return action;
    }

    static void DisposeInputAction(ref InputAction action)
    {
        if (action == null) return;
        action.Disable();
        action.Dispose();
        action = null;
    }

    Vector2 ReadMoveInput() => MoveAction != null ? MoveAction.ReadValue<Vector2>() : Vector2.zero;
    //Vector2 ReadLookInput() => LookAction != null ? LookAction.ReadValue<Vector2>() : Vector2.zero;
    Vector2 ReadLookInput()
    {
        if (LookAction == null) return Vector2.zero;
        Vector2 val = LookAction.ReadValue<Vector2>();
        bool usedJoystickFallback = false;

        // 一部デバイスは Gamepad ではなく Joystick として認識され、右スティックが z/rz 軸で届く。
        // その場合 LookAction の <Gamepad>/rightStick は反応しないため、z/rz からフォールバックする。
        if (val.sqrMagnitude <= 0.000001f)
        {
            Vector2 fallback = ReadJoystickLookFallback();
            if (fallback.sqrMagnitude > 0.000001f)
            {
                val = fallback;
                usedJoystickFallback = true;
            }
        }

        // 現在の入力がゲームパッド由来だった場合のみ、数値をマウス並みに増幅させる。
        // activeControl の型ではなく device 判定にすることで、rightStick 入力を安定して検出する。
        var activeControl = LookAction.activeControl;
        bool isPadLikeInput = usedJoystickFallback || (activeControl != null && (activeControl.device is Gamepad || activeControl.device is Joystick));
        m_LastLookInputFromGamepad = isPadLikeInput;

        if (isPadLikeInput)
        {
            float gamepadSensitivity = CameraManager.Instance != null ? CameraManager.Instance.GamepadLookSensitivity : 1f;
            val *= gamepadSensitivity * 800f * Time.deltaTime;
        }
        
        return val;
    }

    float GetLookSensitivityScale() => m_LastLookInputFromGamepad ? 1f : m_MouseSensitivity;

    Vector2 ReadJoystickLookFallback()
    {
        var joystick = Joystick.current;
        if (joystick == null) return Vector2.zero;

        var zAxis = joystick.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("z");
        var rzAxis = joystick.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("rz");
        if (zAxis == null || rzAxis == null)
        {
            zAxis = joystick.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("rx");
            rzAxis = joystick.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("ry");
        }
        if (zAxis == null || rzAxis == null) return Vector2.zero;

        float x = zAxis.ReadValue();
        float y = rzAxis.ReadValue();
        Vector2 fallback = new Vector2(x, y);

        // 微小ノイズ除去
        if (fallback.sqrMagnitude < 0.0004f)
            return Vector2.zero;

        return fallback;
    }

    float ReadZoomInput()
    {
        float zoomIn = ZoomInAction != null && ZoomInAction.IsPressed() ? 1f : 0f;
        float zoomOut = ZoomOutAction != null && ZoomOutAction.IsPressed() ? 1f : 0f;
        return zoomIn - zoomOut;
    }

    void UpdateCameraControlSE(Vector2 lookInput, float movementSpeedNormalized, float zoomInput, bool forceRotateActive = false)
    {
        float deadzoneSqr = m_CameraControlSoundInputDeadzone * m_CameraControlSoundInputDeadzone;
        bool isRotating = forceRotateActive ||
                          lookInput.sqrMagnitude > deadzoneSqr ||
                          Mathf.Abs(zoomInput) > m_CameraControlSoundInputDeadzone;
        AudioManager.Instance?.UpdateCameraControlMoveSE(movementSpeedNormalized);
        AudioManager.Instance?.SetCameraControlRotateSEActive(isRotating);
    }

    void StopCameraControlMoveSE() => AudioManager.Instance?.StopCameraControlSE();
    bool WasCameraClickPressedThisFrame() => m_CameraClickAction != null && m_CameraClickAction.WasPressedThisFrame();

    void UpdateRadialMenuInput()
    {
        if (m_IsRadialMenuKeyboardMouseInput)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                ApplyRadialMenuInput(Vector2.zero);
                return;
            }

            Vector2 mouseDisplacement;
            if (m_RadialMouseStartedLocked)
            {
                if (m_RadialMouseDeltaReadFrame != Time.frameCount)
                {
                    m_RadialMouseAccumulatedDelta += mouse.delta.ReadValue();
                    m_RadialMouseDeltaReadFrame = Time.frameCount;
                }
                mouseDisplacement = m_RadialMouseAccumulatedDelta;
            }
            else
            {
                mouseDisplacement = mouse.position.ReadValue() - m_RadialMouseStartPosition;
            }

            ApplyRadialMenuInput(Vector2.ClampMagnitude(
                mouseDisplacement / RadialMouseFullStrengthPixels, 1f));
            return;
        }

        ApplyRadialMenuInput(RadialMenuAction != null
            ? RadialMenuAction.ReadValue<Vector2>()
            : Vector2.zero);
    }

    void ApplyRadialMenuInput(Vector2 input)
    {
        _radialInput = input;
        _radialInputStrength = _radialInput.magnitude;

        if (_radialInputStrength < _radialDeadZone)
        {
            _radialInputAngle = 0f;
            _radialSelectedSlice = -1;
            return;
        }

        // 上方向を0度として、時計回りにスライス番号を計算する。
        _radialInputAngle = Mathf.Atan2(_radialInput.x, _radialInput.y) * Mathf.Rad2Deg;
        if (_radialInputAngle < 0f)
            _radialInputAngle += 360f;

        int sliceCount = GetEffectiveRadialSliceCount();
        float sliceAngle = 360f / sliceCount;
        _radialSelectedSlice = Mathf.FloorToInt((_radialInputAngle + sliceAngle * 0.5f) / sliceAngle) % sliceCount;
    }

    void ResetRadialMenuInput()
    {
        _radialInput = Vector2.zero;
        _radialInputAngle = 0f;
        _radialInputStrength = 0f;
        _radialSelectedSlice = -1;
        m_RadialMouseStartPosition = Vector2.zero;
        m_RadialMouseAccumulatedDelta = Vector2.zero;
        m_RadialMouseDeltaReadFrame = -1;
    }

    int GetEffectiveRadialSliceCount()
    {
        int fallbackSliceCount = Mathf.Max(2, _radialSliceCount);
        return m_UICanvasCtrl != null
            ? m_UICanvasCtrl.GetRadialMenuSliceCount(fallbackSliceCount)
            : fallbackSliceCount;
    }

    void SyncRadialMenuUiSelection()
    {
        m_UICanvasCtrl?.UpdateRadialMenuSelection(_radialSelectedSlice, GetEffectiveRadialSliceCount());
    }

    public void CancelRadialMenuHold(bool restoreCameraControl = true)
    {
        if (!m_IsRadialMenuHoldActive)
            return;

        bool wasKeyboardMouseInput = m_IsRadialMenuKeyboardMouseInput;
        m_IsRadialMenuHoldActive = false;
        m_IsRadialMenuKeyboardMouseInput = false;
        ResetRadialMenuInput();
        m_UICanvasCtrl?.EndRadialMenu(false);
        if (wasKeyboardMouseInput)
            m_UICanvasCtrl?.NotifyKeyboardMouseRadialMenuCanceled();
        if (!restoreCameraControl)
            return;
        if (m_UICanvasCtrl != null && m_UICanvasCtrl.IsCameraControlBlockedByUi)
        {
            DisableCameraControlForGameplayUi(!m_UICanvasCtrl.IsGamepadActive);
            return;
        }

        EnableCameraControl();
    }

    public bool BeginKeyboardMouseRadialMenu()
    {
        return TryBeginRadialMenu(true);
    }

    public void CompleteKeyboardMouseRadialMenu()
    {
        if (!m_IsRadialMenuHoldActive || !m_IsRadialMenuKeyboardMouseInput)
            return;

        CompleteRadialMenuHold();
    }

#if UNITY_EDITOR
    void OnGUI()
    {
        if (!_showRadialDebug)
            return;

        DrawRadialDebugGui();
    }

    void DrawRadialDebugGui()
    {
        int sliceCount = GetEffectiveRadialSliceCount();
        float radius = Mathf.Max(24f, _radialDebugRadius);
        Vector2 center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f) + _radialDebugScreenOffset;
        float sliceAngle = 360f / sliceCount;
        float halfSlice = sliceAngle * 0.5f;

        DrawGuiCircle(center, radius * Mathf.Clamp01(_radialDeadZone), new Color(0.35f, 0.35f, 0.35f, 0.8f), 48, 2f);
        DrawGuiCircle(center, radius, new Color(1f, 1f, 1f, 0.55f), 64, 2f);

        for (int i = 0; i < sliceCount; i++)
        {
            float boundaryAngle = i * sliceAngle - halfSlice;
            Color color = i == _radialSelectedSlice || ((i + 1) % sliceCount) == _radialSelectedSlice
                ? Color.yellow
                : new Color(1f, 1f, 1f, 0.35f);
            DrawGuiLine(center, center + AngleToGuiDirection(boundaryAngle) * radius, color, 2f);
        }

        if (_radialSelectedSlice >= 0)
        {
            float centerAngle = _radialSelectedSlice * sliceAngle;
            DrawGuiLine(center, center + AngleToGuiDirection(centerAngle) * radius, new Color(1f, 0.2f, 0.1f, 0.9f), 4f);
        }

        if (_radialInputStrength >= _radialDeadZone)
            DrawGuiLine(center, center + AngleToGuiDirection(_radialInputAngle) * radius * Mathf.Clamp01(_radialInputStrength), Color.red, 3f);

        GUI.Label(new Rect(center.x + radius + 12f, center.y - 36f, 220f, 80f),
            $"Angle: {_radialInputAngle:0.0}\nStrength: {_radialInputStrength:0.00}\nSlice: {_radialSelectedSlice}");
    }

    static Vector2 AngleToGuiDirection(float angle)
    {
        float rad = angle * Mathf.Deg2Rad;
        return new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad));
    }

    static void DrawGuiCircle(Vector2 center, float radius, Color color, int segments, float width)
    {
        if (radius <= 0f) return;

        Vector2 prev = center + AngleToGuiDirection(0f) * radius;
        for (int i = 1; i <= segments; i++)
        {
            float angle = 360f * i / segments;
            Vector2 next = center + AngleToGuiDirection(angle) * radius;
            DrawGuiLine(prev, next, color, width);
            prev = next;
        }
    }

    static void DrawGuiLine(Vector2 start, Vector2 end, Color color, float width)
    {
        if (s_RadialDebugTexture == null)
        {
            s_RadialDebugTexture = new Texture2D(1, 1);
            s_RadialDebugTexture.SetPixel(0, 0, Color.white);
            s_RadialDebugTexture.Apply();
        }

        Matrix4x4 matrix = GUI.matrix;
        Color previousColor = GUI.color;
        Vector2 delta = end - start;
        float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
        float length = delta.magnitude;

        GUI.color = color;
        GUIUtility.RotateAroundPivot(angle, start);
        GUI.DrawTexture(new Rect(start.x, start.y - width * 0.5f, length, width), s_RadialDebugTexture);
        GUI.matrix = matrix;
        GUI.color = previousColor;
    }
#endif

    void Update()
    {
        UpdateFloatingAnimation();
        if (m_IsRadialMenuHoldActive)
        {
            UpdateRadialMenuInput();
            SyncRadialMenuUiSelection();
        }

        if (m_UICanvasCtrl != null && m_UICanvasCtrl.IsCameraControlBlockedByUi)
        {
            StopCameraControlMoveSE();
            if (m_CameraControlEnabled)
                DisableCameraControlForGameplayUi(!m_UICanvasCtrl.IsGamepadActive);
            return;
        }

        HandleCameraControlInput();
        UpdateInteractionDetection();
    }

    void LateUpdate()
    {
        if (m_UICanvasCtrl != null && m_UICanvasCtrl.IsCameraControlBlockedByUi)
        {
            StopCameraControlMoveSE();
            return;
        }
        if (!m_CameraControlEnabled)
        {
            StopCameraControlMoveSE();
            return;
        }

        if (m_FirstPersonMode)
            FirstPersonCameraMove();
        else
            PlaneCameraMove();
    }

    /// <summary>
    /// カメラの浮遊揺れを寄り画の都合に合わせて絞る。被写体まで数十cmしかない寄り画では、
    /// 揺れ幅（CasinoCameraSetting.FloatAmplitude = 0.035m）が画面の高さに対して大きすぎ、
    /// 被写体が枠外へ流れて読めなくなるため。
    /// <paramref name="scale"/> は揺れ幅の倍率（0〜1 にクランプする。1 で通常、0 で完全停止）、
    /// <paramref name="centerOffset"/> は揺れの中心を目の高さから上下にずらす量（m、±0.5 にクランプする）。
    /// <paramref name="immediate"/> は補間の有無。使い分けは呼び出す瞬間のカメラで決まる。
    /// ・カットでカメラが飛ぶ瞬間（UIcanvasCtrl.PlayGameTransitionAsync のコールバック内）＝ true。
    ///   あの遷移は暗転を廃止した同期のカット切り替えなので、カットと同時に変えれば差分は原理的に見えない。
    ///   ここで補間すると、カットで隠せたはずの差分が表示中のドリフト
    ///   （試算で最大5.6cm・通常の揺れの約6倍速）として見えてしまう。
    /// ・カメラが静止している、または DOTween で滑らかに動いている最中（チンチロのダイス寄せ）＝ false。
    ///   即座に変えると差分がそのまま段差として出る。
    /// </summary>
    public void SetFloatingAnimationOverride(float scale, float centerOffset, bool immediate = false)
    {
        // NaN / Infinity を入れると Lerp で自己伝播し、以後どんな値を渡しても復帰できなくなる。
        // クランプでは防げない（Mathf.Clamp01(NaN) は比較がすべて false になり NaN をそのまま返す）
        if (!float.IsFinite(scale) || !float.IsFinite(centerOffset))
        {
            Debug.LogWarning($"[Casino_CameraMoveCtrl] 浮遊揺れに有限でない値が渡されたため無視した（scale={scale}, centerOffset={centerOffset}）");
            return;
        }

        // インスペクタ側の [Range] と同じ範囲に揃える（コード経由だけ無制限にしない）
        ApplyFloatingAnimationTarget(
            Mathf.Clamp01(scale), Mathf.Clamp(centerOffset, -0.5f, 0.5f), immediate);
    }

    /// <summary>
    /// 寄り画用の絞りを解除して既定の揺れへ戻す。
    /// リグは卓セッションごとに SetActive で入れ替わり、絞った値はそのまま持ち越されるため、
    /// 寄り画から出る経路では必ずこれを呼ぶこと。
    /// </summary>
    public void ClearFloatingAnimationOverride(bool immediate = false)
    {
        ApplyFloatingAnimationTarget(1f, 0f, immediate);
    }

    void ApplyFloatingAnimationTarget(float scale, float centerOffset, bool immediate)
    {
        if (immediate)
        {
            // 補間を挟まず現在値ごと確定させる。ここだけは下の早期 return を通さない
            // （前セッションの絞りが残っている状態を確実に上書きするため）
            m_FloatingScaleFrom = m_FloatingScaleCurrent = m_FloatingScaleTarget = scale;
            m_FloatingOffsetFrom = m_FloatingOffsetCurrent = m_FloatingOffsetTarget = centerOffset;
            m_FloatingBlendT = 1f;
            return;
        }

        // 同じ値で呼び直されても補間をやり直さない（毎フレーム呼ばれても揺れが止まらないようにする）。
        // m_FloatingBlendT >= 1 なら Current は Target と Mathf.Approximately の範囲で一致するので
        // （Lerp(from, target, 1f) は最大1ULPずれるが許容幅の方が数桁大きい）、Target との比較で足りる
        if (Mathf.Approximately(scale, m_FloatingScaleTarget) &&
            Mathf.Approximately(centerOffset, m_FloatingOffsetTarget))
            return;

        // 補間の途中で切り替わっても段差が出ないよう、起点は「今の値」から取り直す
        m_FloatingScaleFrom = m_FloatingScaleCurrent;
        m_FloatingOffsetFrom = m_FloatingOffsetCurrent;
        m_FloatingScaleTarget = scale;
        m_FloatingOffsetTarget = centerOffset;
        m_FloatingBlendT = 0f;
    }

    void UpdateFloatingAnimation()
    {
        if (MainCamera == null || MainCamera.transform.parent != transform)
            return;

        m_FloatTime += Time.deltaTime * m_FloatSpeed;

        // 倍率と中心オフセットを同じ時間で補間する。
        // オフセットは m 単位で値が小さく、倍率と同じ MoveTowards では一瞬で到達して段差になるため、
        // 0→1 の正規化した進捗で両方をまとめて動かす
        if (m_FloatingBlendT < 1f)
        {
            m_FloatingBlendT = Mathf.Min(1f, m_FloatingBlendT + Time.deltaTime / FloatingAnimationBlendSeconds);
            m_FloatingScaleCurrent = Mathf.Lerp(m_FloatingScaleFrom, m_FloatingScaleTarget, m_FloatingBlendT);
            m_FloatingOffsetCurrent = Mathf.Lerp(m_FloatingOffsetFrom, m_FloatingOffsetTarget, m_FloatingBlendT);
        }

        float yOffset = Mathf.Sin(m_FloatTime) * m_FloatAmplitude * m_FloatingScaleCurrent;

        // 【修正】Y=0ではなく、目の高さを基準にして浮遊アニメーションを適用する
        MainCamera.transform.localPosition =
            new Vector3(0f, m_EyeHeight + m_FloatingOffsetCurrent + yOffset, 0f);
    }

    void HandleCameraControlInput()
    {
        if (m_IsRadialMenuHoldActive)
            return;

        // ゲームプレイ中はUI外クリックでのカメラ操作再開を禁止する（惑星セッション・CasinoScene共通）
        UIcanvasCtrl ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
        if (ui != null && ui.IsCasinoPlaying)
            return;

        if (WasCameraClickPressedThisFrame() && !m_CameraControlEnabled)
        {
            if (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject())
            {
                // 視点を動かせるようにする
                if (!InteractionFixedCamera) EnableCameraControl();
            }
        }
    }

    void UpdateInteractionDetection()
    {
        if (m_CameraControlEnabled)
        {
            m_InteractionObjectRay = new Ray(MainCamera.transform.position, MainCamera.transform.forward);
            ICasinoInteractable newInteractable = null;

            if (Physics.Raycast(m_InteractionObjectRay, out m_InteractionObjectHit, m_InteractionRayDistance, m_ClickableLayer, QueryTriggerInteraction.Collide))
            {
                GameObject hitObject = m_InteractionObjectHit.transform.gameObject;

                if (hitObject != m_LastHitObject)
                {
                    m_InteractionObjectHit.transform.TryGetComponent<ICasinoInteractable>(out newInteractable);
                    if (newInteractable == null)
                        newInteractable = m_InteractionObjectHit.transform.GetComponentInParent<ICasinoInteractable>();
                    m_LastHitObject = hitObject;
                }
                else
                {
                    newInteractable = m_CurrentInteractable;
                    if (newInteractable != null && !m_UICanvasCtrl.IsInteractionPromptContextVisible)
                    {
                        GameObject promptTarget = newInteractable is Component component
                            ? component.gameObject
                            : hitObject;
                        m_UICanvasCtrl.DisplayInteractionPrompt(
                            newInteractable.InteractionPrompt, InteractPromptKind.CasinoGame, promptTarget);
                    }
                }
            }
            else
                m_LastHitObject = null;

            if (newInteractable != m_CurrentInteractable)
            {
                if (newInteractable != null)
                {
                    GameObject promptTarget = newInteractable is Component component
                        ? component.gameObject
                        : m_InteractionObjectHit.transform.gameObject;
                    m_UICanvasCtrl.DisplayInteractionPrompt(
                        newInteractable.InteractionPrompt, InteractPromptKind.CasinoGame, promptTarget);
                }
                else
                    m_UICanvasCtrl.HideInteractionPrompt();
                m_CurrentInteractable = newInteractable;
            }

            if (WasCameraClickPressedThisFrame())
                if (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject())
                {
                    if (m_CurrentInteractable != null)
                    {
                        // ドローンのアームアクション演出（カジノ卓インタラクト）
                        PlayerDroneSignals.RaiseArmAction();

                        m_CurrentInteractable?.InteractEvent?.Invoke();
                        m_UICanvasCtrl.HideInteractionPrompt();
                    }
                }
        }
    }

    public void EnableCameraControl()
    {
        // ゲーム用カメラ専用モード（惑星セッションのリグ）では、
        // いかなる経路からも歩行・視点操作を有効化しない
        if (!m_EnableControlOnStart)
            return;

        m_CameraControlEnabled = true;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        if (m_CharacterController != null) m_CharacterController.enabled = true;
    }

    /// <summary>
    /// スクリプトによるカメラ移動後に内部のYaw/Pitch値を同期する。
    /// カメラ操作を再有効化したとき視点がスナップしないよう、必ず呼ぶこと。
    /// </summary>
    public void SyncYawPitch(float yaw, float pitch)
    {
        m_Yaw = yaw;
        m_Pitch = pitch;
    }

    /// <summary>現在の内部Yaw/Pitch値を返す。</summary>
    public (float yaw, float pitch) GetYawPitch() => (m_Yaw, m_Pitch);

    // Yaw/Pitch分解の基準フレーム。通常はワールド（identity）。
    // 傾いた卓のセッション中は卓のワールド回転が入り、分解・合成が卓ローカル系で行われる
    Quaternion m_ReferenceFrame = Quaternion.identity;

    /// <summary>
    /// Yaw/Pitch分解の基準フレームを設定する（傾いた卓でのゲームセッション用。卓のワールド回転を渡す）。
    /// </summary>
    public void SetReferenceFrame(Quaternion frame) => m_ReferenceFrame = frame;

    /// <summary>基準フレームをワールド（identity）へ戻す。</summary>
    public void ResetReferenceFrame() => m_ReferenceFrame = Quaternion.identity;

    /// <summary>
    /// ワールド回転をYaw/Pitchに分解してカメラをアニメーションさせ、内部値を同期する。
    /// 分解は基準フレーム相対で行うため、傾いた卓でもロールが破綻しない。
    /// </summary>
    public async UniTask TweenToRotation(Quaternion target, float duration, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Vector3 euler = (Quaternion.Inverse(m_ReferenceFrame) * target).eulerAngles;
        float targetYaw = euler.y;
        float targetPitch = euler.x > 180f ? euler.x - 360f : euler.x;

        Sequence seq = DOTween.Sequence();
        _ = seq.Join(transform.DORotateQuaternion(m_ReferenceFrame * Quaternion.Euler(0f, targetYaw, 0f), duration));
        if (MainCamera != null)
            _ = seq.Join(MainCamera.transform.DOLocalRotateQuaternion(Quaternion.Euler(targetPitch, 0f, 0f), duration));

        bool awaitCompleted = false;
        try
        {
            // CancelAwaitは停止処理へ再入しない。停止の所有者をfinallyだけにする。
            await seq.ToUniTask(TweenCancelBehaviour.CancelAwait, cancellationToken: cancellationToken);
            awaitCompleted = true;
            cancellationToken.ThrowIfCancellationRequested();
            SyncYawPitch(targetYaw, targetPitch);
        }
        finally
        {
            // 中断した回転が退席後のカメラ姿勢を上書きしないよう、必ず停止する。
            if (!awaitCompleted && seq.active)
                seq.Kill();
        }
    }

    /// <summary>
    /// Yaw/Pitchを直接指定してカメラをアニメーションさせ、内部値を同期する（基準フレーム相対）。
    /// </summary>
    public async UniTask TweenToYawPitch(float yaw, float pitch, float duration)
    {
        Sequence seq = DOTween.Sequence();
        _ = seq.Join(transform.DORotateQuaternion(m_ReferenceFrame * Quaternion.Euler(0f, yaw, 0f), duration));
        if (MainCamera != null)
            _ = seq.Join(MainCamera.transform.DOLocalRotateQuaternion(Quaternion.Euler(pitch, 0f, 0f), duration));

        await seq.AsyncWaitForCompletion().AsUniTask();
        SyncYawPitch(yaw, pitch);
    }

    /// <summary>
    /// ワールド回転を tween せず即時に適用する（暗転中の瞬間移動用）。
    /// 分解・合成は基準フレーム相対で行い、内部 Yaw/Pitch も同期する（<see cref="TweenToRotation"/> の即時版）。
    /// </summary>
    public void SnapToRotation(Quaternion target)
    {
        Vector3 euler = (Quaternion.Inverse(m_ReferenceFrame) * target).eulerAngles;
        float targetYaw = euler.y;
        float targetPitch = euler.x > 180f ? euler.x - 360f : euler.x;

        transform.rotation = m_ReferenceFrame * Quaternion.Euler(0f, targetYaw, 0f);
        if (MainCamera != null)
            MainCamera.transform.localRotation = Quaternion.Euler(targetPitch, 0f, 0f);
        SyncYawPitch(targetYaw, targetPitch);
    }

    /// <summary>
    /// Yaw/Pitch を tween せず即時に適用する（暗転中の瞬間移動用。基準フレーム相対。<see cref="TweenToYawPitch"/> の即時版）。
    /// </summary>
    public void SnapToYawPitch(float yaw, float pitch)
    {
        transform.rotation = m_ReferenceFrame * Quaternion.Euler(0f, yaw, 0f);
        if (MainCamera != null)
            MainCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        SyncYawPitch(yaw, pitch);
    }

    public void DisableCameraControl(bool? interaction = false)
    {
        InteractionFixedCamera = interaction ?? false;
        ApplyDisableCameraControl(true);
    }

    public void DisableCameraControlForGameplayUi(bool showCursor)
    {
        InteractionFixedCamera = false;
        ApplyDisableCameraControl(showCursor);
    }

    void ApplyDisableCameraControl(bool showCursor)
    {
        StopCameraControlMoveSE();
        m_CameraControlEnabled = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = showCursor;
        m_CurrentVelocity = Vector2.zero;
        m_VerticalVelocity = 0f;
        if (m_CharacterController != null) m_CharacterController.enabled = false;
    }

    void OnDisableCameraHoldStarted(InputAction.CallbackContext context)
    {
        if (IsKeyboardMouseDisableCameraControl(context))
        {
#if SPACECASINO_DEBUG
            if (SaveManager.Instance?.IsEndingPreviewPlaying == true) return;
#endif
            m_ShowCursorOnRelease = m_CameraControlEnabled;
            return;
        }
        TryBeginRadialMenu(false);
    }

    bool TryBeginRadialMenu(bool keyboardMouseInput)
    {
        if (m_IsRadialMenuHoldActive)
            return false;
        if (m_UICanvasCtrl != null &&
            (m_UICanvasCtrl.IsCameraControlBlockedByUi || m_UICanvasCtrl.IsPlayCardRuleReadyShortcutActive))
        {
            return false;
        }
        // ゲームプレイ中はリングメニューを開かせない（各ゲームの DisableCameraAction 無効化の保険）
        if (m_UICanvasCtrl != null && m_UICanvasCtrl.IsCasinoPlaying)
            return false;

        if (m_UICanvasCtrl == null || !m_UICanvasCtrl.BeginRadialMenu(GetEffectiveRadialSliceCount()))
            return false;

        m_IsRadialMenuHoldActive = true;
        m_IsRadialMenuKeyboardMouseInput = keyboardMouseInput;
        m_RadialMouseStartedLocked = keyboardMouseInput && Cursor.lockState == CursorLockMode.Locked;
        m_RadialMouseStartPosition = keyboardMouseInput && Mouse.current != null
            ? Mouse.current.position.ReadValue()
            : Vector2.zero;
        m_RadialMouseAccumulatedDelta = Vector2.zero;
        m_RadialMouseDeltaReadFrame = m_RadialMouseStartedLocked ? Time.frameCount : -1;
        if (keyboardMouseInput)
            ApplyRadialMenuInput(Vector2.zero);
        else
            UpdateRadialMenuInput();
        SyncRadialMenuUiSelection();
        DisableCameraControl();
        return true;
    }

    void OnDisableCameraHoldCanceled(InputAction.CallbackContext context)
    {
        if (IsKeyboardMouseDisableCameraControl(context))
        {
#if SPACECASINO_DEBUG
            if (SaveManager.Instance?.IsEndingPreviewPlaying == true)
            {
                m_ShowCursorOnRelease = false;
                return;
            }
#endif
            if (m_ShowCursorOnRelease) DisableCameraControl();
            m_ShowCursorOnRelease = false;
            return;
        }
        if (m_IsRadialMenuKeyboardMouseInput)
            return;
        if (!m_IsRadialMenuHoldActive)
            return;

        CompleteRadialMenuHold();
    }

    void CompleteRadialMenuHold()
    {
        UpdateRadialMenuInput();
        SyncRadialMenuUiSelection();
        bool shouldExecuteRadialSelection = _radialSelectedSlice >= 0;
        m_IsRadialMenuHoldActive = false;
        m_IsRadialMenuKeyboardMouseInput = false;
        ResetRadialMenuInput();
        m_UICanvasCtrl?.EndRadialMenu(shouldExecuteRadialSelection);
        if (m_UICanvasCtrl != null && m_UICanvasCtrl.IsCameraControlBlockedByUi)
        {
            DisableCameraControlForGameplayUi(!m_UICanvasCtrl.IsGamepadActive);
            return;
        }

        // ゲームプレイ中はカメラ操作を再有効化しない
        if (m_UICanvasCtrl != null && m_UICanvasCtrl.IsCasinoPlaying)
            return;

        EnableCameraControl();
    }

    bool IsKeyboardMouseDisableCameraControl(InputAction.CallbackContext context)
    {
        return context.control?.device is Keyboard or Mouse;
    }

    void OnCancelCameraPressed(InputAction.CallbackContext context)
    {
#if SPACECASINO_DEBUG
        if (SaveManager.Instance?.IsEndingPreviewPlaying == true) return;
#endif
        if (m_IsRadialMenuHoldActive)
        {
            CancelRadialMenuHold();
            return;
        }

        if (m_CameraControlEnabled)
            DisableCameraControl();
    }

    void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
            CancelRadialMenuHold();
    }

    void PlaneCameraMove()
    {
        if (m_Target == null) return;

        // マウスで視点回転（ワールドの上方向を軸に Yaw、カメラ右方向で Pitch）
        Vector2 mouseDelta = ReadLookInput();
        float lookSensitivity = GetLookSensitivityScale();
        if (Mathf.Abs(mouseDelta.x) > 0.01f)
            m_Yaw += mouseDelta.x * lookSensitivity * 0.1f;

        // 通常の FPS 操作に合わせて、マウスを上に動かすと視点も上に移動するように符号を反転
        m_Pitch -= mouseDelta.y * lookSensitivity * 0.1f;
        m_Pitch = Mathf.Clamp(m_Pitch, m_MinPitch, m_MaxPitch);

        // WASD 入力
        Vector2 inputVector = ReadMoveInput();

        // 慣性の適用
        if (inputVector.magnitude > 0f)
            m_CurrentVelocity = Vector2.Lerp(m_CurrentVelocity, inputVector, m_Acceleration * Time.deltaTime);
        else
            m_CurrentVelocity = Vector2.Lerp(m_CurrentVelocity, Vector2.zero, m_Deceleration * Time.deltaTime);

        // 1人称ドローン演出用にWASD移動強度を発行する（マウスの視点回転では発行されない）
        PlayerDroneSignals.SetMoveIntensity(m_CurrentVelocity.magnitude * GetSprintMultiplier());

        // カメラ自体を平面上で移動（第一人称 操作）
        Vector3 horizontalMove = Vector3.zero;
        if (m_CurrentVelocity.magnitude > 0.01f)
        {
            Quaternion yawOnly = Quaternion.Euler(0f, m_Yaw, 0f);
            Vector3 forward = yawOnly * Vector3.forward;
            Vector3 right = yawOnly * Vector3.right;
            Vector3 move = (forward * m_CurrentVelocity.y + right * m_CurrentVelocity.x).normalized;
            horizontalMove = move * m_MoveSpeed * GetSprintMultiplier() * m_CurrentVelocity.magnitude * Time.deltaTime;
        }

        UpdateCameraControlSE(mouseDelta, m_CurrentVelocity.magnitude, 0f);
        ApplyGravityAndMove(horizontalMove);
        UpdateCameraPosition();
    }

    void ApplySettings(CameraManager mgr)
    {
        if (mgr == null) return;

        m_MoveSpeed = mgr.CasinoCameraSettings.MoveSpeed;
        m_Acceleration = mgr.CasinoCameraSettings.Acceleration;
        m_Deceleration = mgr.CasinoCameraSettings.Deceleration;

        m_MinDistance = mgr.CasinoCameraSettings.MinDistance;
        m_MaxDistance = mgr.CasinoCameraSettings.MaxDistance;
        m_ZoomSpeed = mgr.CasinoCameraSettings.ZoomSpeed;

        if (!m_DistanceInitialized)
        {
            m_Distance = mgr.CasinoCameraSettings.Distance;
            m_DistanceInitialized = true;
        }
        else
        {
            m_Distance = Mathf.Clamp(m_Distance, m_MinDistance, m_MaxDistance);
        }

        m_FloatAmplitude = mgr.CasinoCameraSettings.FloatAmplitude;
        m_FloatSpeed = mgr.CasinoCameraSettings.FloatSpeed;

        m_FirstPersonMode = mgr.FirstPersonMode;
        m_MouseSensitivity = mgr.MouseSensitivity;
        m_FirstPersonMoveSpeed = mgr.FirstPersonMoveSpeed;
        m_MinPitch = mgr.MinPitch;
        m_MaxPitch = mgr.MaxPitch;
    }

    void FirstPersonCameraMove()
    {
        if (m_Target == null) return;

        Vector2 mouseDelta = ReadLookInput();
        float lookSensitivity = GetLookSensitivityScale();
        m_Yaw += mouseDelta.x * lookSensitivity * 0.1f;
        // マウス上で視点を上に移動させる挙動に合わせる
        m_Pitch -= mouseDelta.y * lookSensitivity * 0.1f;
        m_Pitch = Mathf.Clamp(m_Pitch, m_MinPitch, m_MaxPitch);

        UpdateCameraPosition();

        Vector2 moveInput = ReadMoveInput();
        Vector3 moveDir = Vector3.zero;
        moveDir += transform.forward * moveInput.y;
        moveDir += transform.right * moveInput.x;

        // 1人称ドローン演出用にWASD移動強度を発行する（マウスの視点回転では発行されない）
        PlayerDroneSignals.SetMoveIntensity(Mathf.Clamp01(moveInput.magnitude) * GetSprintMultiplier());

        Vector3 horizontalMove = Vector3.zero;
        if (moveDir.magnitude > 0f)
        {
            moveDir.Normalize();
            horizontalMove = moveDir * m_FirstPersonMoveSpeed * GetSprintMultiplier() * Time.deltaTime;
        }

        ApplyGravityAndMove(horizontalMove);

        // もしターゲットが設定されている場合はターゲットもカメラ位置に同期（必要なら外してください）
        if (m_Target != null)
            m_Target.position = transform.position;

        // マウスホイールで移動速度調整
        float scroll = ReadZoomInput();
        m_FirstPersonMoveSpeed += scroll * 0.5f;
        m_FirstPersonMoveSpeed = Mathf.Max(1f, m_FirstPersonMoveSpeed);

        UpdateCameraControlSE(mouseDelta, moveInput.magnitude, scroll);
    }

    // 初期配置時のみ使用：床にスナップする（CharacterControllerを一時無効化）
    float GetSprintMultiplier()
    {
        bool isDashPressed = DashAction != null && DashAction.IsPressed();

        return isDashPressed
            ? Mathf.Max(1f, m_SprintSpeedMultiplier)
            : 1f;
    }

    void SnapToFloor()
    {
        Vector3 pos = transform.position;
        Vector3 rayOrigin = new Vector3(pos.x, pos.y + 50f, pos.z);
        if (Physics.Raycast(rayOrigin, Vector3.down, out RaycastHit hit, 100f, m_FloorLayer, QueryTriggerInteraction.Ignore))
        {
            m_CharacterController.enabled = false;
            transform.position = new Vector3(pos.x, hit.point.y + m_FloorOffset, pos.z);
            m_CharacterController.enabled = true;
        }
    }

    void UpdateCameraPosition()
    {
        // 【修正】体（キャラクター全体）は左右（Yaw）のみ回転させる（基準フレーム相対）
        transform.rotation = m_ReferenceFrame * Quaternion.Euler(0f, m_Yaw, 0f);

        // 【修正】首（カメラ自体）は上下（Pitch）のみ回転させる
        if (MainCamera != null)
        {
            MainCamera.transform.localRotation = Quaternion.Euler(m_Pitch, 0f, 0f);
        }
    }

    void ApplyGravityAndMove(Vector3 horizontalMotion)
    {
        if (m_CharacterController.isGrounded && m_VerticalVelocity < 0f)
            m_VerticalVelocity = -2f;
        else
            m_VerticalVelocity += Physics.gravity.y * Time.deltaTime;

        Vector3 motion = horizontalMotion + Vector3.up * m_VerticalVelocity * Time.deltaTime;
        m_CharacterController.Move(motion);
    }

    void OnDrawGizmos()
    {
        if (MainCamera == null) return;

        if (m_LastHitObject != null)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawLine(m_InteractionObjectRay.origin, m_InteractionObjectHit.point);
            Gizmos.DrawWireSphere(m_InteractionObjectHit.point, 0.1f);
        }
        else
        {
            Gizmos.color = Color.red;
            Gizmos.DrawRay(m_InteractionObjectRay.origin, m_InteractionObjectRay.direction * m_InteractionRayDistance);
        }
    }

    [ContextMenu("Set Pos")]
    void SetTargetObjectFrontPos()
    {
        m_CharacterController.enabled = false;
        transform.position = new Vector3(m_TargetFrontObject.position.x, transform.position.y, m_TargetFrontObject.position.z);
        m_CharacterController.enabled = true;
    }
}
