using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Sequence = DG.Tweening.Sequence;

public class ModelUICameraCtrl : MonoBehaviour
{
    const float BUTTON_HOVER_SCALE = 1.1f;
    const float BUTTON_CLICK_SCALE = 0.95f;

    public Transform PlayerUIDisplayGroupParent;
    public GameObject PokerPlayerUIDisplayPrefab;
    public RenderTexture NPCCameraRenderTextureTemplate;

    public FixedUI Fixed;
    public SlotUI Slot;
    public PlayCardUI PlayCard;
    public RouletteUI Roulette;
    [ReadOnly] public bool isClickAnimation;
    public GameObject[] AnimationButtonObjs; // Enter Exit Up Down のイベントタイプが登録されているUI配列

    [SerializeField] CharaSO m_CharaSO;
    [SerializeField] Camera m_Camera;
    [SerializeField, Range(0, 1)] float m_Time;
    [SerializeField] FontSettingsSO m_FontSettings;
    public Camera ModelCamera => m_Camera;

    Dictionary <GameObject, Vector3> m_DefaultRotations = new Dictionary<GameObject, Vector3>();
    readonly Dictionary<GameObject, Tween> m_ButtonRotationTweens = new Dictionary<GameObject, Tween>();
    GameObject m_CurrentRotationHoveredObject;
    bool m_CurrentRotationHoverUsesMouse;

    Dictionary<GameObject, Vector3> m_DefaultScales = new Dictionary<GameObject, Vector3>();
    readonly Dictionary<GameObject, Tween> m_ButtonScaleTweens = new Dictionary<GameObject, Tween>();
    GameObject m_CurrentScaleHoveredObject;

    Dictionary<GameObject, Vector3> m_DefaultClickScales = new Dictionary<GameObject, Vector3>();
    GameObject m_CurrentClickScaleObject;
    readonly HashSet<GameObject> m_SuppressedButtonScaleTargets = new HashSet<GameObject>();
    readonly Dictionary<GameObject, Vector3> m_SuppressedButtonScaleDefaults = new Dictionary<GameObject, Vector3>();

    CancellationTokenSource m_Cts;

    [Header("アニメーション設定")]
    [SerializeField] float m_MaxTiltAngleX = 15f;       // 最大の傾き角度
    [SerializeField] float m_MaxTiltAngleY = 15f;       // 最大の傾き角度
    [SerializeField] Vector2 m_TiltSensitivity;    // 傾きの敏感さ（オブジェクトの大きさによって調整）
    [SerializeField] float m_SmoothSpeed = 10f;        // 追従する際の滑らかさ
    [SerializeField] float m_ReturnDuration = 0.2f;    // 離れた時に元の角度に戻るまでの時間

    private void Start()
    {
        CameraManager.Instance.ModelUICameraCtrl = this;

        ConvertMaterials();

        // 所持チップの3Dパネルは廃止した（表示先は画面左上のHUD）。起動時点で確実に消しておく
        HideChipsHeldPanelImmediate();
    }

    private void Update()
    {
        Time.timeScale = m_Time;

        UpdateMouseHover();
    }

    private void OnDisable()
    {
        RestoreCurrentButtonAnimationState();
        DisposeCancellationToken();
    }

    private void OnDestroy()
    {
        RestoreCurrentButtonAnimationState();
        DisposeCancellationToken();
    }

    void DisposeCancellationToken()
    {
        m_Cts?.Cancel();
        m_Cts?.Dispose();
        m_Cts = null;
    }

    void UpdateMouseHover()
    {
        if (m_CurrentRotationHoveredObject != null && m_CurrentRotationHoverUsesMouse)
        {
            if (Mouse.current == null || m_Camera == null) return;
            if (CameraManager.Instance?.UICanvasCtrl != null && CameraManager.Instance.UICanvasCtrl.IsGamepadActive) return;

            Vector2 mousePos = Mouse.current.position.ReadValue();
            Ray ray = m_Camera.ScreenPointToRay(mousePos);

            Transform parent = m_CurrentRotationHoveredObject.transform.parent;
            Collider collider = parent != null ? parent.GetComponent<Collider>() : null;

            if (collider != null && collider.Raycast(ray, out RaycastHit hitInfo, 100f))
            {
                Vector3 localPoint = m_CurrentRotationHoveredObject.transform.InverseTransformPoint(hitInfo.point);

                float tiltX = localPoint.y * m_TiltSensitivity.x;
                float tiltY = -localPoint.x * m_TiltSensitivity.y;

                tiltX = Mathf.Clamp(tiltX, -m_MaxTiltAngleX, m_MaxTiltAngleX);
                tiltY = Mathf.Clamp(tiltY, -m_MaxTiltAngleY, m_MaxTiltAngleY);

                Vector3 defaultRot = m_DefaultRotations[m_CurrentRotationHoveredObject];
                Quaternion targetRotation = Quaternion.Euler(defaultRot.x + tiltX, defaultRot.y + tiltY, defaultRot.z);

                m_CurrentRotationHoveredObject.transform.localRotation = Quaternion.Slerp(
                    m_CurrentRotationHoveredObject.transform.localRotation,
                    targetRotation,
                    Time.deltaTime * m_SmoothSpeed
                );
            }
        }
    }

    bool TryGetButtonAnimationTarget(BaseEventData evt, out GameObject targetObject)
    {
        targetObject = null;

        PointerEventData pointerData = evt as PointerEventData;
        if (pointerData == null)
            return false;

        GameObject hitObject = pointerData.pointerCurrentRaycast.gameObject;
        if (hitObject == null)
            hitObject = pointerData.pointerEnter;
        if (hitObject == null)
            hitObject = pointerData.pointerPress;
        if (hitObject == null)
            return false;

        Transform hitTransform = hitObject.transform;
        targetObject = hitTransform.childCount > 0
            ? hitTransform.GetChild(0).gameObject
            : hitObject;

        return targetObject != null;
    }

    bool ShouldUseMouseTiltForPointerEvent(BaseEventData evt)
    {
        PointerEventData pointerData = evt as PointerEventData;
        if (pointerData == null || Mouse.current == null)
            return false;

        Vector2 mousePosition = Mouse.current.position.ReadValue();
        return (pointerData.position - mousePosition).sqrMagnitude <= 16f;
    }

    GameObject GetButtonAnimationTargetFromObject(GameObject sourceObject)
    {
        if (sourceObject == null)
            return null;

        Transform sourceTransform = sourceObject.transform;
        return sourceTransform.childCount > 0
            ? sourceTransform.GetChild(0).gameObject
            : sourceObject;
    }

    public void SetButtonScaleAnimationSuppressed(GameObject sourceObject, bool suppressed)
    {
        GameObject targetObject = GetButtonAnimationTargetFromObject(sourceObject);
        if (targetObject == null)
            return;

        if (suppressed)
        {
            if (!m_SuppressedButtonScaleDefaults.ContainsKey(targetObject))
                m_SuppressedButtonScaleDefaults[targetObject] = GetKnownButtonDefaultScale(targetObject);

            m_SuppressedButtonScaleTargets.Add(targetObject);
            RestoreSuppressedButtonScale(targetObject);
            return;
        }

        m_SuppressedButtonScaleTargets.Remove(targetObject);
        RestoreSuppressedButtonScale(targetObject);
        m_SuppressedButtonScaleDefaults.Remove(targetObject);
    }

    bool IsButtonScaleAnimationSuppressed(GameObject targetObject)
    {
        return targetObject != null && m_SuppressedButtonScaleTargets.Contains(targetObject);
    }

    void RestoreSuppressedButtonScale(GameObject targetObject)
    {
        if (targetObject == null)
            return;

        KillButtonScaleTween(targetObject);
        if (m_SuppressedButtonScaleDefaults.TryGetValue(targetObject, out Vector3 defaultScale))
            targetObject.transform.localScale = defaultScale;
    }

    Vector3 GetKnownButtonDefaultScale(GameObject targetObject)
    {
        if (targetObject == null)
            return Vector3.one;

        if (m_DefaultScales.TryGetValue(targetObject, out Vector3 hoverDefaultScale))
            return hoverDefaultScale;

        if (m_DefaultClickScales.TryGetValue(targetObject, out Vector3 clickDefaultScale))
            return clickDefaultScale;

        return targetObject.transform.localScale;
    }

    void KillButtonRotationTween(GameObject targetObject)
    {
        if (targetObject == null)
            return;

        if (m_ButtonRotationTweens.TryGetValue(targetObject, out Tween tween))
        {
            tween?.Kill();
            m_ButtonRotationTweens.Remove(targetObject);
        }
    }

    void KillButtonScaleTween(GameObject targetObject)
    {
        if (targetObject == null)
            return;

        if (m_ButtonScaleTweens.TryGetValue(targetObject, out Tween tween))
        {
            tween?.Kill();
            m_ButtonScaleTweens.Remove(targetObject);
        }
    }

    void RestoreButtonRotation(GameObject targetObject, bool animated)
    {
        if (targetObject == null)
            return;

        if (!m_DefaultRotations.TryGetValue(targetObject, out Vector3 defaultRotation))
            return;

        KillButtonRotationTween(targetObject);
        if (animated && targetObject.activeInHierarchy)
        {
            m_ButtonRotationTweens[targetObject] = targetObject.transform
                .DOLocalRotate(defaultRotation, m_ReturnDuration)
                .SetEase(Ease.OutBack)
                .OnComplete(() => m_ButtonRotationTweens.Remove(targetObject))
                .OnKill(() => m_ButtonRotationTweens.Remove(targetObject));
        }
        else
            targetObject.transform.localEulerAngles = defaultRotation;
    }

    void RestoreButtonScale(GameObject targetObject, bool animated)
    {
        if (targetObject == null)
            return;

        Vector3 defaultScale = GetKnownButtonDefaultScale(targetObject);
        KillButtonScaleTween(targetObject);
        if (animated && targetObject.activeInHierarchy)
        {
            m_ButtonScaleTweens[targetObject] = targetObject.transform
                .DOScale(defaultScale, m_ReturnDuration)
                .SetEase(Ease.OutBack)
                .OnComplete(() => m_ButtonScaleTweens.Remove(targetObject))
                .OnKill(() => m_ButtonScaleTweens.Remove(targetObject));
        }
        else
            targetObject.transform.localScale = defaultScale;
    }

    void AnimateButtonScale(GameObject targetObject, Vector3 targetScale, bool animated, TweenCallback onComplete = null)
    {
        if (targetObject == null)
            return;

        KillButtonScaleTween(targetObject);
        if (animated && targetObject.activeInHierarchy)
        {
            bool completed = false;
            m_ButtonScaleTweens[targetObject] = targetObject.transform
                .DOScale(targetScale, m_ReturnDuration)
                .SetEase(Ease.OutBack)
                .OnComplete(() =>
                {
                    completed = true;
                    m_ButtonScaleTweens.Remove(targetObject);
                    onComplete?.Invoke();
                })
                .OnKill(() =>
                {
                    m_ButtonScaleTweens.Remove(targetObject);
                    if (!completed)
                        onComplete?.Invoke();
                });
            return;
        }

        targetObject.transform.localScale = targetScale;
        onComplete?.Invoke();
    }

    Vector3 GetHoverButtonScale(GameObject targetObject)
    {
        return GetKnownButtonDefaultScale(targetObject) * BUTTON_HOVER_SCALE;
    }

    bool IsPointerStillOverButtonTarget(BaseEventData evt, GameObject targetObject)
    {
        if (targetObject == null)
            return false;

        PointerEventData pointerData = evt as PointerEventData;
        if (pointerData == null)
            return m_CurrentScaleHoveredObject == targetObject;

        if (IsObjectRelatedToButtonTarget(pointerData.pointerCurrentRaycast.gameObject, targetObject))
            return true;

        if (IsObjectRelatedToButtonTarget(pointerData.pointerEnter, targetObject))
            return true;

        if (pointerData.hovered != null)
        {
            for (int i = 0; i < pointerData.hovered.Count; i++)
            {
                if (IsObjectRelatedToButtonTarget(pointerData.hovered[i], targetObject))
                    return true;
            }
        }

        return false;
    }

    bool IsObjectRelatedToButtonTarget(GameObject hitObject, GameObject targetObject)
    {
        if (hitObject == null || targetObject == null)
            return false;

        Transform hit = hitObject.transform;
        Transform target = targetObject.transform;
        if (hit == target || hit.IsChildOf(target) || target.IsChildOf(hit))
            return true;

        GameObject normalizedTarget = GetButtonAnimationTargetFromObject(hitObject);
        return normalizedTarget == targetObject;
    }

    void RestoreCurrentButtonAnimationState()
    {
        List<GameObject> rotationTargets = new List<GameObject>(m_ButtonRotationTweens.Keys);
        for (int i = 0; i < rotationTargets.Count; i++)
            RestoreButtonRotation(rotationTargets[i], false);

        List<GameObject> scaleTargets = new List<GameObject>(m_ButtonScaleTweens.Keys);
        for (int i = 0; i < scaleTargets.Count; i++)
            RestoreButtonScale(scaleTargets[i], false);

        RestoreButtonRotation(m_CurrentRotationHoveredObject, false);
        RestoreButtonScale(m_CurrentScaleHoveredObject, false);
        RestoreButtonScale(m_CurrentClickScaleObject, false);

        m_CurrentRotationHoveredObject = null;
        m_CurrentScaleHoveredObject = null;
        m_CurrentClickScaleObject = null;
        m_CurrentRotationHoverUsesMouse = false;
        isClickAnimation = false;
    }

    public void ButtonEnterAnimation(BaseEventData evt)
    {
        if (!TryGetButtonAnimationTarget(evt, out GameObject targetObject)) return;

        if (m_CurrentRotationHoveredObject != null && m_CurrentRotationHoveredObject != targetObject)
            RestoreButtonRotation(m_CurrentRotationHoveredObject, true);

        m_CurrentRotationHoveredObject = targetObject;
        m_CurrentRotationHoverUsesMouse = ShouldUseMouseTiltForPointerEvent(evt);

        if (!m_DefaultRotations.ContainsKey(targetObject))
        {
            m_DefaultRotations[targetObject] = targetObject.transform.localEulerAngles;
        }

        KillButtonRotationTween(targetObject);
        if (!m_CurrentRotationHoverUsesMouse)
            targetObject.transform.localEulerAngles = m_DefaultRotations[targetObject];
    }

    public void ButtonOutAnimation(BaseEventData evt)
    {
        TryGetButtonAnimationTarget(evt, out GameObject targetFromEvent);
        GameObject exitingObject = targetFromEvent != null ? targetFromEvent : m_CurrentRotationHoveredObject;

        if (exitingObject != null)
        {
            if (m_CurrentRotationHoveredObject == exitingObject)
            {
                m_CurrentRotationHoveredObject = null;
                m_CurrentRotationHoverUsesMouse = false;
            }

            RestoreButtonRotation(exitingObject, true);
        }
    }

    public void ButtonEnterScaleAnimetion(BaseEventData evt)
    {
        if (!TryGetButtonAnimationTarget(evt, out GameObject targetObject)) return;

        if (m_CurrentScaleHoveredObject != null && m_CurrentScaleHoveredObject != targetObject)
            RestoreButtonScale(m_CurrentScaleHoveredObject, true);

        if (IsButtonScaleAnimationSuppressed(targetObject))
        {
            RestoreSuppressedButtonScale(targetObject);
            return;
        }

        m_CurrentScaleHoveredObject = targetObject;

        if (!m_DefaultScales.ContainsKey(targetObject))
        {
            m_DefaultScales[targetObject] = targetObject.transform.localScale;
        }

        AnimateButtonScale(targetObject, GetHoverButtonScale(targetObject), true);
    }

    public void ButtonExitScaleAnimetion(BaseEventData evt)
    {
        TryGetButtonAnimationTarget(evt, out GameObject targetFromEvent);
        GameObject exitingObject = targetFromEvent != null ? targetFromEvent : m_CurrentScaleHoveredObject;

        if (exitingObject != null)
        {
            if (m_CurrentScaleHoveredObject == exitingObject)
                m_CurrentScaleHoveredObject = null;

            if (IsButtonScaleAnimationSuppressed(exitingObject))
            {
                RestoreSuppressedButtonScale(exitingObject);
                return;
            }

            RestoreButtonScale(exitingObject, true);
        }
    }

    public void ButtonClickDownAnimation(BaseEventData evt)
    {
        if (!TryGetButtonAnimationTarget(evt, out GameObject targetObject)) return;

        if (IsButtonScaleAnimationSuppressed(targetObject))
        {
            RestoreSuppressedButtonScale(targetObject);
            return;
        }

        m_CurrentClickScaleObject = targetObject;

        if (!m_DefaultClickScales.ContainsKey(targetObject))
        {
            m_DefaultClickScales[targetObject] = GetKnownButtonDefaultScale(targetObject);
        }

        isClickAnimation = true;
        AnimateButtonScale(targetObject, m_DefaultClickScales[targetObject] * BUTTON_CLICK_SCALE, true);
    }

    public async void ButtonClickUpAnimation(BaseEventData evt)
    {
        m_Cts?.Cancel();
        m_Cts?.Dispose();
        m_Cts = new CancellationTokenSource();
        CancellationToken token = m_Cts.Token;

        TryGetButtonAnimationTarget(evt, out GameObject targetFromEvent);
        GameObject exitingObject = m_CurrentClickScaleObject != null ? m_CurrentClickScaleObject : targetFromEvent;

        if (exitingObject != null)
        {
            if (m_CurrentClickScaleObject == exitingObject)
                m_CurrentClickScaleObject = null;

            if (IsButtonScaleAnimationSuppressed(exitingObject))
            {
                RestoreSuppressedButtonScale(exitingObject);
                isClickAnimation = false;
                return;
            }

            if (!m_DefaultClickScales.ContainsKey(exitingObject))
                m_DefaultClickScales[exitingObject] = GetKnownButtonDefaultScale(exitingObject);

            bool pointerStillOver = IsPointerStillOverButtonTarget(evt, exitingObject);
            if (pointerStillOver)
            {
                m_CurrentScaleHoveredObject = exitingObject;
                AnimateButtonScale(exitingObject, GetHoverButtonScale(exitingObject), true, () => isClickAnimation = false);
                return;
            }

            if (m_CurrentScaleHoveredObject == exitingObject)
                m_CurrentScaleHoveredObject = null;
            if (m_CurrentRotationHoveredObject == exitingObject)
                m_CurrentRotationHoveredObject = null;
            m_CurrentRotationHoverUsesMouse = false;

            AnimateButtonScale(exitingObject, GetKnownButtonDefaultScale(exitingObject), true, () => isClickAnimation = false);
            RestoreButtonRotation(exitingObject, true);

            if (m_DefaultClickScales.ContainsKey(exitingObject))
            {
                KillButtonScaleTween(exitingObject);
                m_ButtonScaleTweens[exitingObject] = exitingObject.transform
                    .DOScale(m_DefaultClickScales[exitingObject], m_ReturnDuration)
                    .SetEase(Ease.OutBack)
                    .OnComplete(() =>
                    {
                        m_ButtonScaleTweens.Remove(exitingObject);
                        isClickAnimation = false;
                    })
                    .OnKill(() =>
                    {
                        m_ButtonScaleTweens.Remove(exitingObject);
                        isClickAnimation = false;
                    });

                try
                {
                    await UniTask.WaitUntil(() => !isClickAnimation);

                    RestoreButtonRotation(exitingObject, true);

                    // 非アクティブになるまで待機。キャンセルされたら例外が飛ぶ
                    await UniTask.WaitUntil(() => !exitingObject.activeInHierarchy, cancellationToken: token);

                    // --- ここに、非アクティブになった後の処理を書く ---
                    if (m_DefaultRotations.ContainsKey(exitingObject))
                        exitingObject.transform.localEulerAngles = m_DefaultRotations[exitingObject];
                    if (m_DefaultScales.ContainsKey(exitingObject))
                        exitingObject.transform.localScale = m_DefaultScales[exitingObject];
                }
                catch (OperationCanceledException)
                {
                    // 待機中に再度この関数が呼ばれ、キャンセルされた場合はここに来る
                    // 以降の処理は実行されず、静かに終わる
                }
            }
        }
    }

    void RegisterButtonAction(GameObject targetObj, EventTriggerType eventType, UnityAction<BaseEventData> action)
    {
        if (targetObj == null) return;
        if (!targetObj.TryGetComponent<EventTrigger>(out EventTrigger trigger))
        {
            trigger = targetObj.AddComponent<EventTrigger>();
        }

        // 新しいエントリーを作成して登録
        EventTrigger.Entry entry = new EventTrigger.Entry();
        entry.eventID = eventType;
        entry.callback.AddListener(action);
        trigger.triggers.Add(entry);
    }

    /// <summary>
    /// NPC数を増減させるメソッド（EventTrigger用）
    /// </summary>
    /// <param name="onPlus">true: +1, false: -1</param>
    public void NPCCountAdjustment(bool onPlus)
    {
        if (PlayCard == null || PlayCard.PokerGroup == null) return;

        PlayCard.NPCCount = Mathf.Clamp(
            PlayCard.NPCCount + (onPlus ? 1 : -1), 
            1, 
            PlayCardUI.Porker.MAX_NPC_COUNT
        );

        if (PlayCard.NPCCountFieldText != null)
        {
            PlayCard.NPCCountFieldText.text = PlayCard.NPCCount.ToString();
        }
    }

    /// <summary>
    /// マテリアルの初期化
    /// </summary>
    public void ConvertMaterials()
    {
        var renderer = Fixed.ChipsHeldPanel.MeshR;

        Material[] sourceMats = renderer.sharedMaterials;
        Material[] newMats = new Material[sourceMats.Length];

        for (int i = 0; i < sourceMats.Length; i++)
        {
            if (sourceMats[i] != null)
            {
                newMats[i] = new Material(sourceMats[i]);
            }
        }

        renderer.materials = newMats;

        Fixed.FlameAlpha = Fixed.FlameMaterial.color.a;
        Fixed.InnerAlpha = Fixed.InnerMaterial.color.a;
    }

    /// <summary>
    /// 表示するチップ
    /// </summary>
    /// <param name="displayNum">0:表示しない 1:所持チップ表示 2:ポット表示 3:両方表示</param>
    /// <returns></returns>
    public async UniTask ShowChips(int displayNum, Boolean? onFirstHide = false)
    {
        // 所持チップの3Dパネルは廃止したので、どの displayNum で呼ばれても出さない
        HideChipsHeldPanelImmediate();

        bool showPot = displayNum == 2 || displayNum == 3;

        // 既にポットが出ているなら作り直さない（フェードをやり直さないための元のガードと同じ意図）
        if (showPot && Fixed.PotGroup != null && Fixed.PotGroup.gameObject.activeSelf)
            return;

        if (onFirstHide.Value) await HideChips();

        // 所持チップ表示が無くなったため、ポットを出さない指定は「何も出さない」と同義になる
        if (!showPot) return;

        /*
        Color tramsparentInnerColor = new Color(
            Fixed.InnerMaterial.color.r, 
            Fixed.InnerMaterial.color.g,
            Fixed.InnerMaterial.color.b,
            0);
        Color tramsparentFlameColor = new Color(
            Fixed.FlameMaterial.color.r,
            Fixed.FlameMaterial.color.g,
            Fixed.FlameMaterial.color.b,
            0);
        Fixed.ChipsHeldPanel.MeshR.materials[0].SetColor("_Color", tramsparentInnerColor);
        Fixed.ChipsHeldPanel.MeshR.materials[1].SetColor("_Color", tramsparentFlameColor);
        Fixed.ChipsHeldPanel.MeshR.materials[2].SetColor("_Color", tramsparentInnerColor);
        Fixed.ChipsHeldPanel.MeshR.materials[3].SetColor("_Color", tramsparentFlameColor);

        Fixed.PotPanel.MeshR.materials[0].SetColor("_Color", tramsparentInnerColor);
        Fixed.PotPanel.MeshR.materials[1].SetColor("_Color", tramsparentFlameColor);
        Fixed.PotPanel.MeshR.materials[2].SetColor("_Color", tramsparentInnerColor);
        Fixed.PotPanel.MeshR.materials[3].SetColor("_Color", tramsparentFlameColor);

        Fixed.ChipsHeldPanel.TMP.color = new Color(
            Fixed.ChipsHeldPanel.TMP.color.r,
            Fixed.ChipsHeldPanel.TMP.color.g,
            Fixed.ChipsHeldPanel.TMP.color.b,
            0.0f
            );
        Fixed.PotPanel.TMP_1.color = new Color(
            Fixed.PotPanel.TMP_1.color.r,
            Fixed.PotPanel.TMP_1.color.g,
            Fixed.PotPanel.TMP_1.color.b,
            0.0f
            );
        */

        // 隣に並ぶ所持チップパネルが無くなったので、ポットは常に単独表示位置（SinglePosX）へ置く
        Fixed.PotPanel.MeshR.transform.position = new Vector3(
            Fixed.SinglePosX,
            Fixed.PotPanel.MeshR.transform.position.y,
            Fixed.PotPanel.MeshR.transform.position.z
            );

        /*
        if (onChipsHeld()) Fixed.ChipsHeldPanel.MeshR.gameObject.SetActive(true);
        if (onPot()) Fixed.PotPanel.MeshR.gameObject.SetActive(true);

        Sequence seq = DOTween.Sequence();
        for (int i = 0; i < Fixed.ChipsHeldPanel.MeshR.materials.Length; i++)
        {
            if (onChipsHeld()) 
                seq.Join(Fixed.ChipsHeldPanel.MeshR.materials[i].DOFade(1.0f, FixedUI.DISPLAY_DURA));
            if (onPot())
                seq.Join(Fixed.PotPanel.MeshR.materials[i].DOFade(1.0f, FixedUI.DISPLAY_DURA));
        }
        if (onChipsHeld()) seq.Join(Fixed.ChipsHeldPanel.TMP.DOFade(1.0f, FixedUI.DISPLAY_DURA));
        if (onPot()) seq.Join(Fixed.PotPanel.TMP_1.DOFade(1.0f, FixedUI.DISPLAY_DURA));
        */

        await ShowGroup(Fixed.PotGroup);
    }

    /// <summary>
    /// 所持チップの3Dパネルを即座に消す。
    /// 表示先は画面左上のHUD（UIcanvasCtrl の所持チップ表示）へ一本化したため、
    /// この3Dパネルは一瞬でも画面に出さない。
    /// </summary>
    void HideChipsHeldPanelImmediate()
    {
        if (Fixed.ChipsHeldGroup == null)
            return;

        Fixed.ChipsHeldGroup.Alpha = 0.0f;
        if (Fixed.ChipsHeldGroup.gameObject.activeSelf)
            Fixed.ChipsHeldGroup.gameObject.SetActive(false);
    }

    /// <summary>
    /// チップ非表示
    /// </summary>
    public async UniTask HideChips(Boolean? onEndShow = false)
    {
        /*
        bool onChipsHeld = Fixed.ChipsHeldPanel.MeshR.gameObject.activeSelf;
        bool onPot = Fixed.PotPanel.MeshR.gameObject.activeSelf;

        List<UniTask> tasks = new List<UniTask>();
        if (onChipsHeld) tasks.Add(HideGroup(Fixed.ChipsHeldGroup));
        if (onPot) tasks.Add(HideGroup(Fixed.PotGroup));
        */

        await UniTask.WhenAll(
            HideGroup(Fixed.ChipsHeldGroup),
            HideGroup(Fixed.PotGroup)
            );

        if (onEndShow.Value) await ShowChips(1);

        /*
        Sequence seq = DOTween.Sequence();
        for (int i = 0; i < Fixed.ChipsHeldPanel.MeshR.materials.Length; i++)
        {
            if (onChipsHeld)
                seq.Join(Fixed.ChipsHeldPanel.MeshR.materials[i].DOFade(0.0f, FixedUI.DISPLAY_DURA));
            if (onPot)
                seq.Join(Fixed.PotPanel.MeshR.materials[i].DOFade(0.0f, FixedUI.DISPLAY_DURA));
        }
        if (onChipsHeld) seq.Join(Fixed.ChipsHeldPanel.TMP.DOFade(0.0f, FixedUI.DISPLAY_DURA));
        if (onPot) seq.Join(Fixed.PotPanel.TMP_1.DOFade(0.0f, FixedUI.DISPLAY_DURA));

        await seq.AsyncWaitForCompletion().AsUniTask();

        if (onChipsHeld) Fixed.ChipsHeldPanel.MeshR.gameObject.SetActive(false);
        if (onPot) Fixed.PotPanel.MeshR.gameObject.SetActive(false);

        if (onEndShow.Value) await ShowChips(1);
        */
    }

    /// <summary>
    /// UIの値を現在の所持チップの値にセット。
    ///
    /// 所持チップの表示先は画面左上のHUDへ一本化した（3Dパネルは廃止）。
    /// カジノの各ゲームはチップが動くたびにここを呼ぶため、HUDの更新もここから行う。
    /// 3Dパネル側のカウントアップは非表示のまま残してある（await の所要時間＝各ゲームの
    /// 演出タイミングを変えないため）。
    /// </summary>
    public async UniTask SetCurrentChipsHeldValue()
    {
        CameraManager.Instance?.UICanvasCtrl?.ApplyChipsHeldUI();

        var myChip = Fixed.ChipsHeldPanel;
        StringBuilder sb = new StringBuilder();
        float dura = 0.2f;

        if (int.TryParse(myChip.TMP_1.text, out int currentPot))
        {
            await DOTween.To(
            () => currentPot,
            x =>
            {
                currentPot = x;
                sb.Clear();
                sb.Append(currentPot);

                myChip.TMP_1.SetText(sb);
            },
            m_CharaSO.StarChip,
            dura
            ).AsyncWaitForCompletion().AsUniTask();
        }
    }

    public async UniTask ShowFirstPanel()
    {
        AudioManager.Instance.PlaySE(SeType.PlayCardFirstPanelShow);

        // ルール確認画面から戻ったとき、直前にクリックしたボタンの
        // 拡大スケール・回転が残留しないよう既定状態へ戻す
        RestoreCurrentButtonAnimationState();

        Tween fadeInTw = DOTween.To(
            () => PlayCard.PlayingCard_FirstMenuGroup.FirstMenuGroup.Alpha,
            x => PlayCard.PlayingCard_FirstMenuGroup.FirstMenuGroup.Alpha = x,
            1.0f,
            PlayCardUI.RULE_DISPLAY_DURATION
            )
            .OnStart(() =>
            {
                PlayCard.PlayingCard_FirstMenuGroup.FirstMenuGroup.Alpha = 0.0f;
                PlayCard.PlayingCard_FirstMenuGroup.FirstMenuGroup.gameObject.SetActive(true);
            });

        await fadeInTw.AsyncWaitForCompletion().AsUniTask();
        CameraManager.Instance?.UICanvasCtrl?.FocusPlayCardRuleDefaultTarget();
    }

    public async UniTask HideFirstPanel()
    {
        if (PlayCard.PlayingCard_FirstMenuGroup.FirstMenuGroup.Alpha <= 0.0f ||
            !PlayCard.PlayingCard_FirstMenuGroup.FirstMenuGroup.gameObject.activeSelf)
            return;
        AudioManager.Instance.PlaySE(SeType.PlayCardFirstPanelHide);
        Tween fadeOutTw = DOTween.To(
            () => PlayCard.PlayingCard_FirstMenuGroup.FirstMenuGroup.Alpha,
            x => PlayCard.PlayingCard_FirstMenuGroup.FirstMenuGroup.Alpha = x,
            0.0f,
            PlayCardUI.RULE_DISPLAY_DURATION
            )
            .OnComplete(() =>
            {
                PlayCard.PlayingCard_FirstMenuGroup.FirstMenuGroup.gameObject.SetActive(false);
            });

        await fadeOutTw.AsyncWaitForCompletion().AsUniTask();
        CameraManager.Instance?.UICanvasCtrl?.FocusPlayCardInputDefaultTarget();
    }

    public async UniTask ShowRule(CasinoRuleSO rule)
    {
        AudioManager.Instance.PlaySE(SeType.PlayCardRuleShow);
        PlayCard.RuleGroup.Alpha = 0.0f;

        Tween fadeInTw = DOTween.To(
                () => PlayCard.RuleGroup.Alpha,
                x => PlayCard.RuleGroup.Alpha = x,
                1.0f, PlayCardUI.RULE_DISPLAY_DURATION)
                .OnStart(() =>
                {
                    var lang = (TextImport.LocalizationLanguage)SaveManager.Instance.GetSettings().Language;
                    var phaseFont = m_FontSettings?.GetFont(lang);
                    PlayCard.RuleTitleTMpro.font = phaseFont;
                    PlayCard.RuleMainTextTMpro.font = phaseFont;
                    PlayCard.RuleTitleTMpro.text = rule.GetRuleName(lang);
                    PlayCard.RuleMainTextTMpro.text = rule.GetMainText(lang);
                    PlayCard.RuleGroup.gameObject.SetActive(true);

                    // ルール画面表示時にスクロールを一番上に戻す
                    if (PlayCard.RuleMainTextScroll != null)
                        PlayCard.RuleMainTextScroll.verticalNormalizedPosition = 1f;
                });

        await fadeInTw.AsyncWaitForCompletion().AsUniTask();
    }

    public async UniTask HideRule()
    {
        if (PlayCard.RuleGroup.Alpha <= 0.0f ||
            !PlayCard.RuleGroup.gameObject.activeSelf)
            return;
        AudioManager.Instance.PlaySE(SeType.PlayCardRuleHide);
        Tween fadeOutTw = DOTween.To(
                () => PlayCard.RuleGroup.Alpha,
                x => PlayCard.RuleGroup.Alpha = x,
                0.0f, PlayCardUI.RULE_DISPLAY_DURATION)
                .OnComplete(() =>
                {
                    PlayCard.RuleGroup.gameObject.SetActive(false);
                });

        await fadeOutTw.AsyncWaitForCompletion().AsUniTask();
    }

    public async UniTask ShowEndNext()
    {
        AudioManager.Instance.PlaySE(SeType.PlayCardEndNextShow);
        var nextTrans = PlayCard.SharedUI.NextGamePanel.transform;
        nextTrans.localPosition = 
            new Vector2(3.5f, nextTrans.localPosition.y);
        var endTrans = PlayCard.SharedUI.EndGamePanel.transform;
        endTrans.localPosition =
            new Vector2(-3.5f, endTrans.localPosition.y);

        PlayCard.SharedUI.EndNextParent.Alpha = 0.0f;
        PlayCard.SharedUI.NextGamePanel.gameObject.SetActive(true);
        PlayCard.SharedUI.EndGamePanel.gameObject.SetActive(true);
        PlayCard.SharedUI.EndNextParent.gameObject.SetActive(true);

        await UniTask.WaitUntil(() => PlayCard.SharedUI.EndNextParent.gameObject.activeSelf == true);

        Tween fadeInTw = DOTween.To(
            () => PlayCard.SharedUI.EndNextParent.Alpha,
            x => PlayCard.SharedUI.EndNextParent.Alpha = x,
            1.0f,
            PlayCardUI.SharedGameUI.EndNextDisplayDuration
            );

        await fadeInTw.AsyncWaitForCompletion().AsUniTask();
    }

    public async UniTask HideEndNext()
    {
        if (PlayCard.SharedUI.EndNextParent.Alpha <= 0.0f ||
            !PlayCard.SharedUI.EndNextParent.gameObject.activeSelf)
            return;
        AudioManager.Instance.PlaySE(SeType.PlayCardEndNextHide);
        Tween fadeOutTw = DOTween.To(
            () => PlayCard.SharedUI.EndNextParent.Alpha,
            x => PlayCard.SharedUI.EndNextParent.Alpha = x,
            0.0f,
            PlayCardUI.SharedGameUI.EndNextDisplayDuration
            )
            .OnComplete(() =>
            {
                PlayCard.SharedUI.EndNextParent.gameObject.SetActive(false);
            });

        await fadeOutTw.AsyncWaitForCompletion().AsUniTask();
    }

    public async UniTask ShowNumInput()
    {
        Tween fadeOutTw = DOTween.To(
            () => PlayCard.SharedUI.InputNumGroup.Alpha,
            x => PlayCard.SharedUI.InputNumGroup.Alpha = x,
            1.0f, PlayCardUI.RULE_DISPLAY_DURATION)
            .OnStart(() =>
            {
                PlayCard.SharedUI.InputNumGroup.Alpha = 0.0f;
                PlayCard.SharedUI.InputNumGroup.gameObject.SetActive(true);
                if (PlayCard.SharedUI.InputNumParent != null)
                    PlayCard.SharedUI.InputNumParent.gameObject.SetActive(true);
            });

        await fadeOutTw.AsyncWaitForCompletion().AsUniTask();
    }

    public async UniTask HideNumInput()
    {
        if (PlayCard.SharedUI.InputNumGroup.Alpha <= 0.0f ||
            !PlayCard.SharedUI.InputNumGroup.gameObject.activeSelf)
            return;

        Tween fadeOutTw = DOTween.To(
            () => PlayCard.SharedUI.InputNumGroup.Alpha,
            x => PlayCard.SharedUI.InputNumGroup.Alpha = x,
            0.0f, PlayCardUI.RULE_DISPLAY_DURATION)
            .OnComplete(() =>
            {
                PlayCard.SharedUI.InputNumGroup.gameObject.SetActive(false);
                if (PlayCard.SharedUI.InputNumParent != null)
                    PlayCard.SharedUI.InputNumParent.gameObject.SetActive(false);
            });

        await fadeOutTw.AsyncWaitForCompletion().AsUniTask();
    }

    public async UniTask ShowBettingRoundAnimation(Transform[] transforms)
    {
        var targetPos = new Vector3[transforms.Length];
        var targetScale = new Vector3[transforms.Length];
        Sequence seq = DOTween.Sequence();

        for (int i = 0; i < transforms.Length; i++)
        {
            targetPos[i] = transforms[i].localPosition;
            targetScale[i] = transforms[i].localScale;

            transforms[i].localPosition = targetPos[i] + Vector3.right * PlayCard.PokerGroup.PopupStartOffsetX;
            transforms[i].localScale = Vector3.zero;
            transforms[i].gameObject.SetActive(true);

            float startTime = i * 0.15f;

            _ = seq.Insert(startTime, transforms[i].DOLocalMoveX(targetPos[i].x, ModelUICameraCtrl.SlotUI.POPUP_DURATION).SetEase(Ease.OutBack));
            _ = seq.Insert(startTime, transforms[i].DOScale(targetScale[i], ModelUICameraCtrl.SlotUI.POPUP_DURATION).SetEase(Ease.OutBack));
        }

        await seq.AsyncWaitForCompletion().AsUniTask();
    }

    public async UniTask ShowGroup(RendererGroupAlpha group, float? specifiedDuration = null, float? targetAlpha = 1.0f)
    {
        group.Alpha = 0.0f;
        group.gameObject.SetActive(true);

        Tween fadeInTw = DOTween.To(
            () => group.Alpha,
            x => group.Alpha = x,
            targetAlpha.Value,
            specifiedDuration.HasValue ? specifiedDuration.Value : PlayCardUI.DISPLAY_DURATION);
        await fadeInTw.AsyncWaitForCompletion().AsUniTask();
    }

    public async UniTask HideGroup(RendererGroupAlpha group, Boolean offCheck = true, float? specifiedDuration = null)
    {
        if (!offCheck)
        {
            if (group.Alpha <= 0.0f ||
            !group.gameObject.activeSelf)
                return;
        }

        Tween fadeOutTw = DOTween.To(
            () => group.Alpha,
            x => group.Alpha = x,
            0.0f, 
            specifiedDuration.HasValue ? specifiedDuration.Value : PlayCardUI.DISPLAY_DURATION);

        await fadeOutTw.AsyncWaitForCompletion().AsUniTask();

        group.gameObject.SetActive(false);
    }

    /*
    public async UniTask ShowCancelPanel(UnityEvent evt)
    {
        EventTrigger.Entry entry = new EventTrigger.Entry();
        entry.eventID = EventTriggerType.PointerClick;
        entry.callback.AddListener((data) => { evt.Invoke(); });

        Fixed.CancelPanel.MeshR.gameObject.SetActive(true);
        await UniTask.WaitUntil(() => Fixed.CancelPanel.MeshR.gameObject.activeSelf);

        Sequence seq = DOTween.Sequence();
        seq.Join(Fixed.CancelPanel.MeshR.materials[0].DOFade(Fixed.InnerAlpha, FixedUI.DISPLAY_DURA).From(0.0f));
        seq.Join(Fixed.CancelPanel.MeshR.materials[1].DOFade(Fixed.FlameAlpha, FixedUI.DISPLAY_DURA).From(0.0f));
        seq.Join(Fixed.CancelPanel.TMP.DOFade(Fixed.InnerAlpha, FixedUI.DISPLAY_DURA).From(0.0f));
        seq.Join(Fixed.CancelPanel.TMP.DOFade(Fixed.FlameAlpha, FixedUI.DISPLAY_DURA).From(0.0f));

        await seq.AsyncWaitForCompletion().AsUniTask();

        Fixed.CancelTrigger.triggers.Add(entry);
    }

    public async UniTask HideCancelPanel()
    {
        Fixed.CancelTrigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerClick);

        Sequence seq = DOTween.Sequence();
        seq.Join(Fixed.CancelPanel.MeshR.materials[0].DOFade(0.0f, FixedUI.DISPLAY_DURA));
        seq.Join(Fixed.CancelPanel.MeshR.materials[1].DOFade(0.0f, FixedUI.DISPLAY_DURA));
        seq.Join(Fixed.CancelPanel.TMP.DOFade(0.0f, FixedUI.DISPLAY_DURA));
        seq.Join(Fixed.CancelPanel.TMP.DOFade(0.0f, FixedUI.DISPLAY_DURA));

        await seq.AsyncWaitForCompletion().AsUniTask();

        Fixed.CancelPanel.MeshR.gameObject.SetActive(false);
    }
    */

    [Serializable]
    public class FixedUI
    {
        [Header("所持チップ")]
        [Tooltip("TMP...タイトル TMP_1...値")]
        public PanelSet ChipsHeldPanel;
        public RendererGroupAlpha ChipsHeldGroup;
        [Header("ポットチップ")]
        [Tooltip("TMP...タイトル TMP_1...値")]
        public PanelSet PotPanel;
        public RendererGroupAlpha PotGroup;
        public float BothPosX;
        public float SinglePosX;
        public Material FlameMaterial;
        public Material InnerMaterial;
        [ReadOnly] public float FlameAlpha;
        [ReadOnly] public float InnerAlpha;

        [Header("戻る系")]
        public PanelSet BackHomePanel;

        public const float DISPLAY_DURA = 0.2f;
    }

    [Serializable]
    public class SlotUI
    {
        public Transform SlotRoot;
        public Transform StopReelKeyUIParent;
        public PanelSet[] BetButtons;
        public RendererGroupAlpha BetButtonGroup;
        public float PopupStartOffsetY;
        [ReadOnly] public int CurrentBetPercentageIndex = 0;
        public static readonly float[] BetPercentages = { 0.1f, 0.3f, 0.5f, 0.8f, 1.0f };

        public const float POPUP_DURATION = 0.2f;

        [Serializable]
        public class PanelSet
        {
            public MeshRenderer MeshR;
            public EventTrigger Et;
            public TextMeshPro TMP;
        }
    }

    [Serializable]
    public class PlayCardUI
    {
        public RendererGroupAlpha RuleGroup;
        // public PanelSet RulePanel;
        public TextMeshPro RuleTitleTMpro;
        public ScrollRect RuleMainTextScroll;
        public TextMeshProUGUI RuleMainTextTMpro;
        // public TextMeshPro NPCCountTitleText;
        // public MeshRenderer NPCCountField;
        public TextMeshPro NPCCountFieldText;
        // public MeshRenderer NPCCountAdd;
        // public MeshRenderer NPCCountRemove;
        public GameObject RuleDecision;
        public TMP_Text RuleDecisionLabel;
        // public TextMeshPro RuleDecisionTMpro;
        [ReadOnly] public int NPCCount = 1;

        public PlayingCard_FirstMenu PlayingCard_FirstMenuGroup;
        public ShowDownUI ShowDown;
        public SharedGameUI SharedUI;
        public Porker PokerGroup;
        public Baccarat BaccaratGroup;
        public Blackjack BlackjackGroup;

        public const float DISPLAY_DURATION = 0.15f;
        public const float RULE_DISPLAY_DURATION = 0.1f;

        [Serializable]
        public class PlayingCard_FirstMenu
        {
            public RendererGroupAlpha FirstMenuGroup;
            public GameObject PorkerPanelSet;
            public GameObject BaccaratPanelSet;
            public GameObject BlackjackPanelSet;
        }

        [Serializable]
        public class Porker
        {
            [Header("ゲーム全体の親")]
            public Transform PokerParent;

            // [Header("NPCの最大数")]
            public const int MAX_NPC_COUNT = 4;

            [Header("ターン毎の操作")]
            public RendererGroupAlpha BettingRoundGroup;
            public GameObject FoldPanel;
            public GameObject CheckPanel;
            public GameObject BetPanel;
            public GameObject CallPanel;
            public GameObject RaisePanel;

            public float PopupStartOffsetX;
            public const float POPUP_DURATION = 0.2f;

            // [Header("決定したかどうか")]
            // public bool OnDecision;
        }

        [Serializable]
        public class Baccarat
        {
            public Transform BaccaratParent;

            [Header("ベッティングエリア選択")]
            public RendererGroupAlpha BettingAreaParentGroup;
            public GameObject BettingPlayer;
            public GameObject BettingBanker;
            public GameObject BettingTie;

            [Header("ペアベット")]
            public GameObject PlayerPair;
            public GameObject BakerPair;

            [Header("複数ベットエリア用")]
            public GameObject BetConfirmObj;
            public PanelSet BetConfirmButton;
            public PanelSet PlayerOverlay;
            public PanelSet BankerOverlay;
            public PanelSet TieOverlay;
            public PanelSet PlayerPairOverlay;
            public PanelSet BankerPairOverlay;

            public const int MAX_NPC_COUNT = 4;
        }

        [Serializable]
        public class SharedGameUI
        {
            // public Transform SharedUIParent;

            [Header("番号入力")]
            public RendererGroupAlpha InputNumGroup;
            public Transform InputNumParent;
            public PanelSet NumFieldPanel;
            // public GameObject[] InputNumButtons;
            // public GameObject DeleteButton;
            public GameObject DecisionButton;
            public GameObject BetCancelButton;

            [Header("ゲーム終了")]
            public RendererGroupAlpha EndNextParent;
            public GameObject NextGamePanel;
            public GameObject EndGamePanel;

            public const float EndNextDisplayDuration = 0.1f;
        }

        [Serializable]
        public class Blackjack
        {
            [Header("ゲーム全体の親")]
            public Transform BlackjackParent;

            [Header("ハンドの価値表示")]
            public RendererGroupAlpha PlayerHandValueGroup;
            public PanelSet PlayerHandValuePanel;
            public RendererGroupAlpha DealerHandValueGroup;
            public PanelSet DealerHandValuePanel;

            [Header("プレイヤーのアクション")]
            public RendererGroupAlpha ActionButtonGroup;
            public GameObject HitPanel;
            public GameObject StandPanel;
            public GameObject DoublePanel;
            public GameObject SplitPanel;
            public GameObject SurrenderPanel;

            [Header("インシュランス")]
            public RendererGroupAlpha InsuranceGroup;
            public Transform InsuranceYes;
            public Transform InsuranceNo;
            // public PanelSet InsuranceYesPanel;
            // public PanelSet InsuranceNoPanel;

            [Header("スプリット用追加ハンド")]
            public RendererGroupAlpha SecondHandValueGroup;
            public PanelSet SecondHandValuePanel;
            // public Transform FirstHandCardParent;
            // public Transform SecondHandCardParent;
        }

        [Serializable]
        public class ShowDownUI
        {
            public RendererGroupAlpha ShowDownGroup;
            //public Transform ShowDownParent;
            public WinnerTextGroup UpTo2People;
            public WinnerTextGroup From3People;
            // public TextMeshPro WinnerTMP; // 勝ったプレイヤーの名前とそのプレイヤーの名前を表示する
            public TextMeshPro isWinTMP; // 自身が勝ったかどうか
            // リザルトVFXを合成するクアッド（ShowDownGroupの子として、カードやテキストより奥に置く）
            public SpaceCasino.Casino.Result.ModelSpaceResultVfxSurface ResultVfxSurface;
        }
    }

    [Serializable]
    public class RouletteUI
    {
        public GameObject RouletteGroup;
        public RendererGroupAlpha Bet;
        public EventTrigger BetET;
        public RendererGroupAlpha Ready;
        public EventTrigger ReadyET;
        public RendererGroupAlpha StartRoulette;
        public EventTrigger StartRouletteET;
        public TextMeshProUGUI GamepadHintText;
    }

    [Serializable]
    public class PanelSet
    {
        public MeshRenderer MeshR;
        public TextMeshPro TMP;
        public TextMeshPro TMP_1;
    }
}
