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

public partial class UIcanvasCtrl : MonoBehaviour
{
    bool CanOperateInActivityArea(GameObject target)
    {
        if (target == null || ActivePlanetTransform == null) return false;
        if (!ActivePlanetTransform.TryGetComponent<PlanetCtrl>(out var planet)) return false;
        var area = SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetActivityArea.ForPlanet(planet);
        return area == null || area.CanPlace(target);
    }
    // 実行中のカウントアップが向かっている到達値。同じ値で再度呼ばれたときに
    // アニメーションを切らずに済ませるための判定に使う（Tween が無いときの値は意味を持たない）。
    int m_ChipsCountUpTargetValue;

    /// <summary>
    /// 自前の所持チップを反映
    /// </summary>
    [ContextMenu("追加チップアニメーション")]
    public void ApplyChipsHeldUI()
    {
        if (m_ChipsHeldTMP == null) return;
        int currentChips = m_PlayerData.StarChip;

        if (m_IsFirstApply)
        {
            if (m_ChipsHeldTMP != null)
                m_ChipsHeldTMP.text = currentChips.ToString("N0");
            ApplyShopChipsHeldText(currentChips);
            m_PreviousChipCount = currentChips;
            m_ChipsCountUpTargetValue = currentChips;
            m_IsFirstApply = false;
            return;
        }

        // 既に同じ値へ向かってカウントアップ中なら何もしない。
        // 同じ残高で二度呼ばれる経路（デバッグの設定、ダイアログの開閉など）があり、
        // ここで止めないと下の Kill が演出を最終値へ飛ばしてしまう。
        if (DOTween.IsTweening(m_ChipsHeldTMP) && m_ChipsCountUpTargetValue == currentChips)
            return;

        // 差分を数える前に、実行中のカウントアップを確定させる。
        // カジノではチップが 0.2 秒間隔で動くのに対しカウントアップは 0.5 秒あるため、
        // 途中値のまま差分を取ると増減ポップアップが「まだ画面に出ていない分」を含んだ額になる。
        DOTween.Kill(m_ChipsHeldTMP);

        int delta = currentChips - m_PreviousChipCount;

        if (delta != 0)
        {
            NotifyContextHudChipChanged();
            int targetChips = currentChips;
            m_ChipsCountUpTargetValue = targetChips;

            // SetTarget は必須。付けないと DOTween.Kill / KillSceneScopedUiTweens の対象にならず、
            // 古いカウントアップが生き残って数値が前後する
            // （破棄済みの TMP を参照したままになる経路も残る）。
            DOTween.To(() => m_PreviousChipCount, x =>
            {
                m_PreviousChipCount = x;
                m_ChipsHeldTMP.text = x.ToString("N0");
                // ショップの所持チップ表示は HUD と同じカウントアップで動かす（別 Tween を持たせない）
                ApplyShopChipsHeldText(x);
            }, currentChips, m_ChipsCountUpDuration)
                .SetEase(Ease.OutQuad)
                .SetTarget(m_ChipsHeldTMP)
                .OnKill(() =>
                {
                    // 途中で止められても表示と基準値を到達値へ揃える。
                    // シーン遷移の中断などで中間値のまま取り残されるのを防ぐ。
                    m_PreviousChipCount = targetChips;
                    if (m_ChipsHeldTMP != null)
                        m_ChipsHeldTMP.text = targetChips.ToString("N0");
                    ApplyShopChipsHeldText(targetChips);
                });

            ShowChipsDelta(delta);
            PlayChipsCounterFlash(delta > 0);
        }
        else
        {
            m_ChipsCountUpTargetValue = currentChips;
            ApplyShopChipsHeldText(currentChips);
        }
    }

    void ShowChipsDelta(int delta)
    {
        if (m_ChipsDeltaPrefab == null || m_ChipsDeltaParent == null) return;

        TextMeshProUGUI deltaText = Instantiate(m_ChipsDeltaPrefab, m_ChipsDeltaParent);
        deltaText.text = delta > 0 ? $"+{delta:N0}" : delta.ToString("N0");
        deltaText.color = delta > 0 ? m_ChipsDeltaIncreaseColor : m_ChipsDeltaDecreaseColor;

        RectTransform deltaRect = deltaText.GetComponent<RectTransform>();
        CanvasGroup canvasGroup = deltaText.GetComponent<CanvasGroup>();
        if (canvasGroup == null)
            canvasGroup = deltaText.gameObject.AddComponent<CanvasGroup>();

        Vector2 startPos = deltaRect.anchoredPosition;
        Vector2 endPos = startPos + new Vector2(0f, m_ChipsDeltaMoveDistance);

        Sequence sequence = DOTween.Sequence();
        sequence.Append(deltaRect.DOAnchorPos(endPos, m_ChipsDeltaMoveDuration).SetEase(Ease.OutQuad));
        sequence.Join(canvasGroup.DOFade(0f, m_ChipsDeltaMoveDuration).SetEase(Ease.InQuad));
        sequence.OnComplete(() =>
        {
            if (deltaText != null)
                Destroy(deltaText.gameObject);
        });
    }

    /// <summary>
    /// チップ増減時に計器（窓・数字）を一瞬発光させる。
    /// 各グラフィックの元の色を保存してから発光色へ跳ね、元の色へ戻す。
    /// カウントアップ補間や連続発火に備え、毎回 Kill してから再生する。
    /// </summary>
    void PlayChipsCounterFlash(bool increase)
    {
        Color flashColor = increase ? m_ChipsFlashIncreaseColor : m_ChipsFlashDecreaseColor;

        if (m_ChipsFlashGraphics != null)
        {
            foreach (Graphic g in m_ChipsFlashGraphics)
            {
                if (g == null) continue;

                DOTween.Kill(g);
                // 直前の発光が残っている可能性を考慮し、元色は「発光開始前の色」を都度キャプチャする。
                // ただし発光中に再発火すると発光色を元色と誤認するため、辞書で最初の元色を保持する。
                if (!m_ChipsFlashBaseColors.TryGetValue(g, out Color baseColor))
                {
                    baseColor = g.color;
                    m_ChipsFlashBaseColors[g] = baseColor;
                }

                g.color = flashColor;
                DOTween.To(() => g.color, c => g.color = c, baseColor, m_ChipsFlashDuration)
                    .SetEase(Ease.OutQuad)
                    .OnComplete(() =>
                    {
                        if (g != null) g.color = baseColor;
                        m_ChipsFlashBaseColors.Remove(g);
                    });
            }
        }

        if (m_ChipsPunchTarget != null && m_ChipsPunchScale > 0f)
        {
            DOTween.Kill(m_ChipsPunchTarget);
            m_ChipsPunchTarget.localScale = Vector3.one;
            m_ChipsPunchTarget.DOPunchScale(Vector3.one * m_ChipsPunchScale, m_ChipsFlashDuration, 1, 0.5f)
                .OnComplete(() =>
                {
                    if (m_ChipsPunchTarget != null) m_ChipsPunchTarget.localScale = Vector3.one;
                });
        }
    }

    // 発光開始前の元色を保持する（発光中の再発火で発光色を元色と誤認しないため）
    readonly Dictionary<Graphic, Color> m_ChipsFlashBaseColors = new Dictionary<Graphic, Color>();

    /// <summary>
    /// 建築モードへ入れない状況かどうか。
    /// 建築はホーム惑星の設置物を編集する機能なので、カジノ惑星滞在中は
    /// インベントリに建築オブジェクトがあっても入れない。
    /// 惑星間移動中も含めるのは、到着フラグ（m_IsAtCasinoPlanet）が確定するのは
    /// CompletePlanetArrival なのに対し、カメラ操作はワープ演出の末尾で先に戻るため、
    /// 着地直後に一瞬だけ入れてしまう隙間があるため。
    /// </summary>
    /// ゲストが家の屋内にいるあいだも入れない。屋内に家具を置けるのは家の主だけで、
    /// ゲストは見るだけという仕様のため（1930 行目の建築コンテキストメニューも同じ判定で閉じる）。
    public bool IsBuildModeBlocked =>
        !(ResolvePlanetDestination(m_CurrentPlanetId)?.AllowsBuilding ?? IsAtHomePlanet) ||
        m_IsMovingToPlanet || IsIndoorBuildBlockedForGuest;

    /// <summary>ゲストとして家の屋内にいるか。屋内の建築を丸ごと止める条件。</summary>
    bool IsIndoorBuildBlockedForGuest =>
        IsInsideHouse && SpaceCasino.Network.MultiplayerSession.IsGuest;

    public void ToggleBuildMode()
    {
        onBuildMode = !onBuildMode;
    }

    /// <summary>
    /// 建築モードのウィンドウを開くときの関数
    /// </summary>
    public void EnterBuildDialogue_Event()
    {
        EnterBuildDialogue().Forget();
    }

    public async UniTaskVoid EnterBuildDialogue()
    {
        CancelSideHudHover();
        EnsureTerrainMenuButton();
        if (m_TerrainMenuButton != null) m_TerrainMenuButton.interactable = !IsInsideHouse && !SpaceCasino.Network.MultiplayerSession.IsGuest;
        if (StartScene.IsAnimation) return;
        // オブジェクト移動中は開かない
        if (onBuildMode) return;
        // カジノ惑星では建築モードへ入れないので、建築ダイアログ自体を開かない。
        // ラジアルメニューの Inventory はカジノ惑星でも押せる（m_CasinoPlanetHideTargets に
        // ラジアルメニューは含まれていない）ため、ここで止めないと「開くが設置ボタンだけ
        // 効かない」死にボタン状態になる。
        if (IsBuildModeBlocked) return;

        // 他のダイアログを閉じる
        ForceHideMiningDialogue();
        ForceHideShopDialogue();

        if (m_IsShowBuildDialogue)
        {
            ShowBuildInventoryHud();
            OnGameplayMenuUiOpened(m_BuildGroup.BuildModeRoot);
            return;
        }

        m_BuildDialogueCts?.Cancel();
        m_BuildDialogueCts?.Dispose();
        m_BuildDialogueCts = new CancellationTokenSource();

        if (m_BuildGroup.BuildDialogueParent != null)
        {
            m_BuildGroup.BuildDialogueParent.anchoredPosition = m_BuildGroup.BuildDialogueStartPosition;
        }

        // 閉じアニメ完了時に無効化したRectMask2Dを再有効化する
        SetDialogueRectMasksEnabled(m_BuildGroup.BuildDialogueParent, true);

        try
        {
            float elapsedTime = 0.0f;
            while (elapsedTime < m_BuildGroup.BuildDialogueOpenHoverTime)
            {
                elapsedTime += Time.deltaTime;
                await UniTask.Yield(m_BuildDialogueCts.Token);
            }

            // 待機中に惑星移動や屋内への移動が始まった場合は、禁止先で一覧を開かない。
            if (IsBuildModeBlocked) return;

            m_BuildGroup.BuildDialogueParent.DOKill();
            _ = m_BuildGroup.BuildDialogueParent
                .DOAnchorPos(m_BuildGroup.BuildDialogueTargetPosition, m_BuildGroup.BuildDialogueOpenDelay)
                .SetEase(Ease.OutQuad);

            SE_InGameDialogueEnter();
            m_ItemSliderCtrl?.SlideTo(
                m_BuildGroup.BuildDialogueTargetPosition - m_BuildGroup.BuildDialogueStartPosition,
                m_BuildGroup.BuildDialogueOpenDelay);
            SlideInteractionPromptTo(
                m_BuildGroup.BuildDialogueTargetPosition - m_BuildGroup.BuildDialogueStartPosition,
                m_BuildGroup.BuildDialogueOpenDelay);
            m_IsShowBuildDialogue = true;
            ShowOasCataloguePage(false, false);
            ShowBuildInventoryHud();
            InvalidateNavigationTargetCache();
            OnGameplayMenuUiOpened(m_BuildGroup.BuildModeRoot);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (m_BuildDialogueCts != null && !m_BuildDialogueCts.IsCancellationRequested)
            {
                m_BuildDialogueCts.Dispose();
                m_BuildDialogueCts = null;
            }
        }
    }

    public void HideBuildDialogue()
    {
        if (!m_IsShowBuildDialogue) return;

        // 新一覧は画面内クリックを自身で処理する。旧ダイアログの外側クリック判定へ流さない。
        if (IsBuildInventoryHudVisible)
            return;

        if (WasCancelPressedThisFrame())
        {
            CloseBuildDialogue();
            TryRestoreHomeCameraAfterSlideUiEscAsync().Forget();
            return;
        }

        if (WasPointerInteractPressedThisFrame())
        {
            if (WasPointerPressedOutsideDialogue(m_BuildGroup.BuildDialogueParent))
                CloseBuildDialogue();
        }
    }

    void DetectObjectUnderCursor()
    {
        if (!onBuildMode) return;
        if (m_MainCamera == null) return;

        // マウスの右クリック中だけ、配置追従を止めてカメラを回転する。
        // ゲームパッドは常に画面中央レイで追従させ、右スティックでカメラを操作する。
        bool isPointerBuildPlacement = m_LastUiInputUsesPointer && !IsGamepadActive;
        bool rightHeld = isPointerBuildPlacement && IsBuildCameraRotatePressed();
        if (rightHeld)
        {
            if (!m_IsBuildRightClickRotating)
            {
                m_IsBuildRightClickRotating = true;
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            Vector2 delta = ReadBuildCameraLookInput();
            if (delta.sqrMagnitude > 0.001f)
                m_Home_CameraMoveCtrl?.ApplyBuildModeMouseRotation(delta);
            return;
        }
        else if (m_IsBuildRightClickRotating)
        {
            m_IsBuildRightClickRotating = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        // ESCキーで建築キャンセル
        if (WasCancelPressedThisFrame())
        {
            CancelBuildPlacement();
            return;
        }

        // E/Qキーで回転（プレビューまたは移動中オブジェクト）
        if (WasBuildRotateClockwisePressedThisFrame())
            m_BuildPreviewRotationAngle += BUILD_ROTATE_STEP;
        if (WasBuildRotateCounterClockwisePressedThisFrame())
            m_BuildPreviewRotationAngle -= BUILD_ROTATE_STEP;

        // 回転キー（E/Q）などのキーボード入力で m_LastUiInputUsesPointer が false になっても、
        // KBM 操作中は配置レイをカーソル位置から動かさない
        // （オブジェクトが一瞬レティクル位置へ移動してから戻る不具合の対策）。
        // ゲームパッド操作中のみ画面中央（レティクル）からレイを飛ばす。
        Vector2 mousePosition = IsGamepadActive ? GetScreenCenter() : ReadUiScreenPosition();
        Ray ray = m_MainCamera.ScreenPointToRay(mousePosition);

        if (TryHandleBuildSnapAnchorClick(ray, mousePosition))
            return;

        if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, ActiveBuildTargetLayer))
        {
            Vector3 hitPosition = hit.point;
            BuildAnchorSnapResult anchorSnap = new BuildAnchorSnapResult();
            bool useAnchorSnap = TryGetBuildAnchorSnap(
                m_IsMovingExistingObject ? m_MovingPlacedObject : m_BuildPreviewObject,
                hitPosition,
                hit.normal,
                out anchorSnap);

            // ★ メッシュスナップ処理を追加
            PlanetCtrl planetCtrl = null;
            if (ActivePlanetTransform != null)
                ActivePlanetTransform.TryGetComponent(out planetCtrl);
            if (useAnchorSnap)
            {
                hitPosition = anchorSnap.Position;
            }
            else if (planetCtrl != null)
            {
                Vector3 nearestVertex = planetCtrl.GetNearestMeshVertex(hitPosition);
                Vector3 nearestEdgeMid = planetCtrl.GetNearestMeshEdgeMidpoint(hitPosition);

                // カーソル位置から最も近いほうを選択
                float distToVertexSqr = (hitPosition - nearestVertex).sqrMagnitude;
                float distToEdgeSqr = (hitPosition - nearestEdgeMid).sqrMagnitude;
                hitPosition = distToVertexSqr < distToEdgeSqr ? nearestVertex : nearestEdgeMid;
            }

            GameObject targetObject = m_IsMovingExistingObject ? m_MovingPlacedObject : m_BuildPreviewObject;

            // プレビュー/移動オブジェクトを移動
            if (targetObject != null)
            {
                targetObject.transform.position = hitPosition;
                targetObject.transform.rotation = useAnchorSnap
                    ? anchorSnap.Rotation
                    : GetBuildPlacementRotation(targetObject, hitPosition, hit.normal);

                int dataIndex = m_IsMovingExistingObject
                    ? m_MovingPlacedObjectDataIndex
                    : m_SelectedBuildObject != null ? m_SelectedBuildObject.DataIndex : -1;
                if (planetCtrl != null && planetCtrl.TryGroundGrassBuildObject(targetObject, dataIndex))
                    hitPosition = targetObject.transform.position;
            }

            UpdateBuildPlacementPreviewVisual(targetObject, planetCtrl);
            if (useAnchorSnap)
                UpdateBuildSnapGuide(hitPosition);
            else
                HideBuildSnapGuide();

            // 配置開始に使ったクリック/決定入力では確定しない。
            if (Time.frameCount > m_BuildPlacementStartedFrame && WasInteractPressedThisFrame())
            {
                var pointerData = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
                    { position = mousePosition };
                var results = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
                UnityEngine.EventSystems.EventSystem.current.RaycastAll(pointerData, results);
                if (results.Count == 0)
                {
                    Quaternion placementRot = targetObject != null ? targetObject.transform.rotation : Quaternion.identity;
                    if (!IsCurrentBuildPlacementValid(targetObject, planetCtrl))
                    {
                        return;
                    }

                    // ⚠️ 確定が拒否されたときは設置音を鳴らさないこと。拒否側は失敗音と
                    //    通知を出しているので、鳴らすと失敗音の直後に成功音が重なる。
                    if (m_IsMovingExistingObject)
                    {
                        if (!ConfirmMovePlacedObject(hitPosition, placementRot)) return;
                    }
                    else
                    {
                        PlaceBuildObject(hitPosition, placementRot).Forget();
                    }

                    AudioManager.Instance.PlaySE(SeType.SetBuildObject);
                }
            }
        }
        else
        {
            GameObject targetObject = m_IsMovingExistingObject ? m_MovingPlacedObject : m_BuildPreviewObject;
            if (targetObject != null)
                targetObject.transform.position = new Vector3(0f, -9999f, 0f);
            SetBuildPlacementHudReason(BuildPlacementHudReason.SurfaceNotFound);
            HideBuildSnapGuide();
        }
    }

    bool TryHandleBuildSnapAnchorClick(Ray ray, Vector2 mousePosition)
    {
        if (!CanSelectBuildSnapAnchor())
            return false;
        if (!WasInteractPressedThisFrame())
            return false;

        if (IsPointerOverUi(mousePosition))
            return true;

        if (TryFindPlacedBuildObjectUnderRay(ray, out GameObject anchorObject))
            SetBuildSnapAnchor(anchorObject);
        else
            ClearBuildSnapAnchor(true);

        return true;
    }

    bool CanSelectBuildSnapAnchor()
    {
        // 新規配置中、または既存オブジェクトの移動中であれば許可する
        bool hasTargetObject = m_SelectedBuildObject != null || m_IsMovingExistingObject;
        return onBuildMode
               && hasTargetObject
               && IsBuildAnchorSnapPressed();
    }

    bool IsPointerOverUi(Vector2 mousePosition)
    {
        if (EventSystem.current == null)
            return false;

        m_UiRaycastResults.Clear();
        var pointerData = new PointerEventData(EventSystem.current) { position = mousePosition };
        EventSystem.current.RaycastAll(pointerData, m_UiRaycastResults);
        return m_UiRaycastResults.Count > 0;
    }

    bool TryFindPlacedBuildObjectUnderRay(Ray ray, out GameObject placedObject)
    {
        // 右クリック選択と同じ判定に揃える。
        // 旧実装はレイヤー16のトリガーコライダーに当てていたため、
        // 惑星を貫通した裏側の設置物や、NPC接近トリガーの範囲内にある別の設置物を掴んでいた。
        return TryFindBuildObjectUnderRayByJudgeBox(ray, out placedObject, out _);
    }

    void SetBuildSnapAnchor(GameObject anchorObject)
    {
        if (anchorObject == null)
        {
            ClearBuildSnapAnchor(true);
            return;
        }

        m_SnapAnchorObject = anchorObject;

        // ★追加：アンカーを設定した瞬間に、現在操作中のオブジェクトの回転（向き）をアンカー基準にリセットする
        m_BuildPreviewRotationAngle = 0f;

        Debug.Log($"[BuildSnap] Anchor set: {anchorObject.name}");
    }

    void ClearBuildSnapAnchor(bool showLog)
    {
        bool hadAnchor = m_SnapAnchorObject != null;
        m_SnapAnchorObject = null;
        HideBuildSnapGuide();

        if (showLog)
            Debug.Log(hadAnchor ? "[BuildSnap] Anchor cleared." : "[BuildSnap] Anchor is not set.");
    }

    bool TryGetBuildAnchorSnap(GameObject targetObject, Vector3 cursorSurfacePosition, Vector3 fallbackNormal, out BuildAnchorSnapResult result)
    {
        result = new BuildAnchorSnapResult();
        if (m_SnapAnchorObject == null)
            return false;

        if (!TryGetBuildAnchorTangentAxes(out Vector3 anchorDir, out Vector3 anchorForward, out Vector3 anchorRight))
            return false;

        Vector3 center = GetBuildSnapPlanetCenter();
        Vector3 cursorVector = cursorSurfacePosition - center;
        if (!TryNormalize(cursorVector, out Vector3 cursorDir))
            cursorDir = GetBuildPlacementSurfaceUp(cursorSurfacePosition, fallbackNormal);

        float radius = cursorVector.magnitude;
        if (radius <= 0.0001f)
            radius = (m_SnapAnchorObject.transform.position - center).magnitude;
        if (radius <= 0.0001f)
            return false;

        bool useRightAxis;
        Vector3 snappedDir;
        Vector3 snappedTangent;
        if (!TryGetBuildAnchorAdjacentMagnetSnap(anchorDir, anchorForward, anchorRight, cursorDir, radius, out snappedDir, out snappedTangent, out useRightAxis))
        {
            bool hasForwardSnap = TryGetGreatCircleSnap(anchorDir, anchorForward, cursorDir, out Vector3 forwardSnapDir, out Vector3 forwardTangent, out float forwardScore);
            bool hasRightSnap = TryGetGreatCircleSnap(anchorDir, anchorRight, cursorDir, out Vector3 rightSnapDir, out Vector3 rightTangent, out float rightScore);
            if (!hasForwardSnap && !hasRightSnap)
                return false;

            useRightAxis = hasRightSnap && (!hasForwardSnap || rightScore > forwardScore);
            snappedDir = useRightAxis ? rightSnapDir : forwardSnapDir;
            snappedTangent = useRightAxis ? rightTangent : forwardTangent;

            Vector3 selectedAnchorAxis = useRightAxis ? anchorRight : anchorForward;
            if (TryApplyBuildAnchorStepSnap(anchorDir, selectedAnchorAxis, snappedDir, radius, out Vector3 steppedDir, out Vector3 steppedTangent))
            {
                snappedDir = steppedDir;
                snappedTangent = steppedTangent;
            }
        }

        Vector3 snappedPosition = center + snappedDir * radius;
        Vector3 surfaceUp = GetBuildPlacementSurfaceUp(snappedPosition, fallbackNormal);
        Vector3 forward = useRightAxis
            ? Vector3.Cross(snappedTangent, surfaceUp)
            : snappedTangent;

        forward = Vector3.ProjectOnPlane(forward, surfaceUp);
        if (!TryNormalize(forward, out forward))
            forward = GetBuildPlacementForward(snappedPosition, surfaceUp);

        Quaternion baseRotation = Quaternion.LookRotation(forward, surfaceUp);
        Quaternion yawRotation = Quaternion.AngleAxis(m_BuildPreviewRotationAngle, surfaceUp);

        result.Position = snappedPosition;
        result.Rotation = yawRotation * baseRotation * GetBuildPlacementRotationOffset(targetObject);
        return true;
    }

    bool TryGetBuildAnchorTangentAxes(out Vector3 anchorDir, out Vector3 anchorForward, out Vector3 anchorRight)
    {
        anchorDir = Vector3.zero;
        anchorForward = Vector3.zero;
        anchorRight = Vector3.zero;

        if (m_SnapAnchorObject == null)
            return false;

        Vector3 center = GetBuildSnapPlanetCenter();
        if (!TryNormalize(m_SnapAnchorObject.transform.position - center, out anchorDir))
            return false;

        Quaternion anchorRotation = GetBuildPlacementSurfaceAlignedRotation(m_SnapAnchorObject, m_SnapAnchorObject.transform.rotation);

        if (!TryProjectDirectionOnSurface(anchorRotation * Vector3.forward, anchorDir, out anchorForward))
            anchorForward = GetBuildPlacementForward(m_SnapAnchorObject.transform.position, anchorDir);

        if (!TryProjectDirectionOnSurface(anchorRotation * Vector3.right, anchorDir, out anchorRight))
            anchorRight = Vector3.Cross(anchorDir, anchorForward);

        anchorForward = Vector3.ProjectOnPlane(anchorForward, anchorDir);
        anchorRight = Vector3.ProjectOnPlane(anchorRight, anchorDir);

        if (!TryNormalize(anchorForward, out anchorForward))
            anchorForward = Vector3.Cross(anchorRight, anchorDir);
        if (!TryNormalize(anchorRight, out anchorRight))
            anchorRight = Vector3.Cross(anchorDir, anchorForward);

        return TryNormalize(anchorForward, out anchorForward)
            && TryNormalize(anchorRight, out anchorRight);
    }

    bool TryGetGreatCircleSnap(Vector3 anchorDir, Vector3 anchorAxis, Vector3 cursorDir, out Vector3 snappedDir, out Vector3 tangent, out float score)
    {
        snappedDir = Vector3.zero;
        tangent = Vector3.zero;
        score = -1f;

        if (!TryGetBuildAnchorGreatCirclePlaneNormal(anchorDir, anchorAxis, out Vector3 planeNormal))
            return false;

        Vector3 projected = Vector3.ProjectOnPlane(cursorDir, planeNormal);
        if (!TryNormalize(projected, out snappedDir))
            return false;

        tangent = Vector3.Cross(planeNormal, snappedDir);
        if (!TryNormalize(tangent, out tangent))
            return false;

        score = Vector3.Dot(snappedDir, cursorDir);
        return true;
    }

    bool TryGetBuildAnchorAdjacentMagnetSnap(
        Vector3 anchorDir,
        Vector3 anchorForward,
        Vector3 anchorRight,
        Vector3 cursorDir,
        float radius,
        out Vector3 snappedDir,
        out Vector3 snappedTangent,
        out bool useRightAxis)
    {
        snappedDir = Vector3.zero;
        snappedTangent = Vector3.zero;
        useRightAxis = false;

        if (m_BuildSnapStep <= 0f || radius <= 0.0001f)
            return false;

        float cursorAngle = Vector3.Angle(anchorDir, cursorDir) * Mathf.Deg2Rad;
        float cursorArcLength = cursorAngle * radius;
        if (cursorArcLength > m_BuildSnapStep * 1.2f)
            return false;

        Vector3 cursorTangent = Vector3.ProjectOnPlane(cursorDir, anchorDir);
        if (!TryNormalize(cursorTangent, out cursorTangent))
            cursorTangent = anchorForward;

        Vector3 bestAxis = anchorForward;
        float bestScore = Vector3.Dot(cursorTangent, anchorForward);
        useRightAxis = false;

        float backScore = Vector3.Dot(cursorTangent, -anchorForward);
        if (backScore > bestScore)
        {
            bestScore = backScore;
            bestAxis = -anchorForward;
            useRightAxis = false;
        }

        float rightScore = Vector3.Dot(cursorTangent, anchorRight);
        if (rightScore > bestScore)
        {
            bestScore = rightScore;
            bestAxis = anchorRight;
            useRightAxis = true;
        }

        float leftScore = Vector3.Dot(cursorTangent, -anchorRight);
        if (leftScore > bestScore)
        {
            bestAxis = -anchorRight;
            useRightAxis = true;
        }

        if (!TryGetBuildAnchorGreatCirclePlaneNormal(anchorDir, bestAxis, out Vector3 planeNormal))
            return false;

        float snappedAngleDegrees = (m_BuildSnapStep / radius) * Mathf.Rad2Deg;
        snappedDir = Quaternion.AngleAxis(snappedAngleDegrees, planeNormal) * anchorDir;
        if (!TryNormalize(snappedDir, out snappedDir))
            return false;

        return TryGetBuildAnchorGreatCircleTangent(planeNormal, snappedDir, out snappedTangent);
    }

    bool TryApplyBuildAnchorStepSnap(Vector3 anchorDir, Vector3 anchorAxis, Vector3 snappedDir, float radius, out Vector3 steppedDir, out Vector3 steppedTangent)
    {
        steppedDir = snappedDir;
        steppedTangent = Vector3.zero;

        if (!TryGetBuildAnchorGreatCirclePlaneNormal(anchorDir, anchorAxis, out Vector3 planeNormal))
            return false;

        if (m_BuildSnapStep <= 0f)
            return TryGetBuildAnchorGreatCircleTangent(planeNormal, steppedDir, out steppedTangent);

        if (radius <= 0.0001f)
            return false;

        Vector3 tangentAtAnchor = Vector3.Cross(planeNormal, anchorDir);
        if (!TryNormalize(tangentAtAnchor, out tangentAtAnchor))
            return false;

        float signedSin = Vector3.Dot(snappedDir, tangentAtAnchor);
        float cos = Mathf.Clamp(Vector3.Dot(snappedDir, anchorDir), -1f, 1f);
        float signedAngle = Mathf.Atan2(signedSin, cos);
        float signedArcLength = signedAngle * radius;
        float snappedArcLength = Mathf.Round(signedArcLength / m_BuildSnapStep) * m_BuildSnapStep;

        if (Mathf.Abs(snappedArcLength) <= 0.0001f)
        {
            float sign = signedArcLength < 0f ? -1f : 1f;
            if (Mathf.Abs(signedArcLength) <= 0.0001f)
                sign = signedSin < 0f ? -1f : 1f;

            snappedArcLength = m_BuildSnapStep * sign;
        }

        float snappedAngleDegrees = (snappedArcLength / radius) * Mathf.Rad2Deg;
        steppedDir = Quaternion.AngleAxis(snappedAngleDegrees, planeNormal) * anchorDir;
        if (!TryNormalize(steppedDir, out steppedDir))
            return false;

        return TryGetBuildAnchorGreatCircleTangent(planeNormal, steppedDir, out steppedTangent);
    }

    bool TryGetBuildAnchorGreatCirclePlaneNormal(Vector3 anchorDir, Vector3 anchorAxis, out Vector3 planeNormal)
    {
        planeNormal = Vector3.Cross(anchorDir, anchorAxis);
        if (!TryNormalize(planeNormal, out planeNormal))
            return false;

        Vector3 tangentAtAnchor = Vector3.Cross(planeNormal, anchorDir);
        if (!TryNormalize(tangentAtAnchor, out tangentAtAnchor))
            return false;

        if (Vector3.Dot(tangentAtAnchor, anchorAxis) < 0f)
            planeNormal = -planeNormal;

        return true;
    }

    bool TryGetBuildAnchorGreatCircleTangent(Vector3 planeNormal, Vector3 surfaceDir, out Vector3 tangent)
    {
        tangent = Vector3.Cross(planeNormal, surfaceDir);
        return TryNormalize(tangent, out tangent);
    }

    Vector3 GetBuildSnapPlanetCenter()
    {
        return ActivePlanetTransform != null ? ActivePlanetTransform.position : Vector3.zero;
    }

    bool TryNormalize(Vector3 vector, out Vector3 normalized)
    {
        if (vector.sqrMagnitude <= 0.000001f)
        {
            normalized = Vector3.zero;
            return false;
        }

        normalized = vector.normalized;
        return true;
    }

    void UpdateBuildSnapGuide(Vector3 snappedPosition)
    {
        if (m_SnapAnchorObject == null)
        {
            HideBuildSnapGuide();
            return;
        }

        if (!EnsureBuildSnapGuideLine())
            return;

        Vector3 center = GetBuildSnapPlanetCenter();
        Vector3 startVector = m_SnapAnchorObject.transform.position - center;
        Vector3 endVector = snappedPosition - center;
        if (!TryNormalize(startVector, out Vector3 startDir) || !TryNormalize(endVector, out Vector3 endDir))
        {
            HideBuildSnapGuide();
            return;
        }

        int segmentCount = Mathf.Clamp(m_BuildSnapGuideResolution, 2, 128);
        int pointCount = segmentCount + 1;
        float radius = Mathf.Max(startVector.magnitude, endVector.magnitude) + Mathf.Max(0f, m_BuildSnapGuideHeightOffset);

        m_BuildSnapGuideLine.enabled = true;
        m_BuildSnapGuideLine.positionCount = pointCount;
        for (int i = 0; i < pointCount; i++)
        {
            float t = segmentCount == 0 ? 0f : (float)i / segmentCount;
            Vector3 direction = GetBuildSnapGuideDirection(startDir, endDir, t);
            m_BuildSnapGuideLine.SetPosition(i, center + direction * radius);
        }
    }

    Vector3 GetBuildSnapGuideDirection(Vector3 startDir, Vector3 endDir, float t)
    {
        float dot = Mathf.Clamp(Vector3.Dot(startDir, endDir), -1f, 1f);
        Vector3 direction;

        if (dot <= -0.999f)
        {
            Vector3 tangent = m_SnapAnchorObject != null
                ? Vector3.ProjectOnPlane(m_SnapAnchorObject.transform.forward, startDir)
                : Vector3.ProjectOnPlane(Vector3.forward, startDir);

            if (!TryNormalize(tangent, out tangent))
                tangent = Vector3.Cross(startDir, Vector3.up);
            if (!TryNormalize(tangent, out tangent))
                tangent = Vector3.Cross(startDir, Vector3.right);

            Vector3 rotationAxis = Vector3.Cross(startDir, tangent);
            if (TryNormalize(rotationAxis, out rotationAxis))
                direction = Quaternion.AngleAxis(180f * t, rotationAxis) * startDir;
            else
                direction = Vector3.Lerp(startDir, endDir, t);
        }
        else
        {
            direction = Vector3.Slerp(startDir, endDir, t);
        }

        if (!TryNormalize(direction, out direction))
        {
            direction = Vector3.Lerp(startDir, endDir, t);
            if (!TryNormalize(direction, out direction))
                direction = startDir;
        }

        return direction;
    }

    bool EnsureBuildSnapGuideLine()
    {
        if (m_BuildSnapGuideLine == null)
        {
            GameObject guideObject = new GameObject("Build Snap Guide");
            if (ActivePlanetTransform != null)
                guideObject.transform.SetParent(ActivePlanetTransform, true);

            m_BuildSnapGuideLine = guideObject.AddComponent<LineRenderer>();
            m_BuildSnapGuideLine.useWorldSpace = true;
            m_BuildSnapGuideLine.loop = false;
            m_BuildSnapGuideLine.textureMode = LineTextureMode.Stretch;
            m_BuildSnapGuideLine.numCornerVertices = 2;
            m_BuildSnapGuideLine.numCapVertices = 2;
            m_BuildSnapGuideLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_BuildSnapGuideLine.receiveShadows = false;
        }

        m_BuildSnapGuideLine.widthMultiplier = Mathf.Max(0.001f, m_BuildSnapGuideWidth);
        m_BuildSnapGuideLine.startColor = m_BuildSnapGuideColor;
        m_BuildSnapGuideLine.endColor = m_BuildSnapGuideColor;

        Material guideMaterial = m_BuildSnapGuideMaterial != null
            ? m_BuildSnapGuideMaterial
            : GetOrCreateBuildSnapGuideRuntimeMaterial();
        if (guideMaterial != null)
            m_BuildSnapGuideLine.sharedMaterial = guideMaterial;

        return true;
    }

    Material GetOrCreateBuildSnapGuideRuntimeMaterial()
    {
        if (m_BuildSnapGuideRuntimeMaterial != null)
            return m_BuildSnapGuideRuntimeMaterial;

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            return null;

        m_BuildSnapGuideRuntimeMaterial = new Material(shader)
        {
            name = "Build Snap Guide Runtime Material"
        };
        return m_BuildSnapGuideRuntimeMaterial;
    }

    void HideBuildSnapGuide()
    {
        if (m_BuildSnapGuideLine == null)
            return;

        m_BuildSnapGuideLine.positionCount = 0;
        m_BuildSnapGuideLine.enabled = false;
    }

    Quaternion GetBuildPlacementRotation(GameObject targetObject, Vector3 surfacePosition, Vector3 fallbackNormal)
    {
        Vector3 surfaceUp = GetBuildPlacementSurfaceUp(surfacePosition, fallbackNormal);
        Quaternion baseRotation = GetBuildPlacementBaseRotation(surfacePosition, surfaceUp);
        Quaternion yawRotation = Quaternion.AngleAxis(m_BuildPreviewRotationAngle, surfaceUp);
        return yawRotation * baseRotation * GetBuildPlacementRotationOffset(targetObject);
    }

    Vector3 GetBuildPlacementSurfaceUp(Vector3 surfacePosition, Vector3 fallbackNormal)
    {
        Vector3 surfaceUp = Vector3.zero;
        if (ActivePlanetTransform != null)
        {
            surfaceUp = surfacePosition - ActivePlanetTransform.position;
        }

        if (surfaceUp.sqrMagnitude <= 0.0001f)
        {
            surfaceUp = fallbackNormal;
        }

        if (surfaceUp.sqrMagnitude <= 0.0001f)
        {
            surfaceUp = Vector3.up;
        }

        return surfaceUp.normalized;
    }

    Quaternion GetBuildPlacementBaseRotation(Vector3 surfacePosition, Vector3 surfaceUp)
    {
        Vector3 forward = GetBuildPlacementForward(surfacePosition, surfaceUp);
        return Quaternion.LookRotation(forward, surfaceUp);
    }

    Vector3 GetBuildPlacementForward(Vector3 surfacePosition, Vector3 surfaceUp)
    {
        Vector3 baseForward = Vector3.forward;

        if (m_MainCamera != null)
        {
            if (TryProjectDirectionOnSurface(m_MainCamera.transform.up, surfaceUp, out Vector3 cameraUpForward))
                baseForward = cameraUpForward;
            else if (TryProjectDirectionOnSurface(m_MainCamera.transform.forward, surfaceUp, out Vector3 cameraForward))
                baseForward = cameraForward;
            else if (TryProjectDirectionOnSurface(m_MainCamera.transform.right, surfaceUp, out Vector3 cameraRight))
                baseForward = cameraRight;
        }
        else if (TryProjectDirectionOnSurface(Vector3.forward, surfaceUp, out Vector3 worldForward))
        {
            baseForward = worldForward;
        }
        else if (TryProjectDirectionOnSurface(Vector3.right, surfaceUp, out Vector3 worldRight))
        {
            baseForward = worldRight;
        }
        else
        {
            baseForward = Vector3.Cross(surfaceUp, Vector3.up).sqrMagnitude > 0.0001f
                ? Vector3.Cross(surfaceUp, Vector3.up).normalized
                : Vector3.forward;
        }

        // 惑星のメッシュ（ICO球）の「辺」を取得し、平行または垂直にスナップする
        if (ActivePlanetTransform != null)
        {
            CachePlanetMesh();
            if (_cachedPlanetVertices != null && _cachedPlanetTriangles != null)
            {
                Vector3 localPos = ActivePlanetTransform.InverseTransformPoint(surfacePosition);
                float minDistSq = float.MaxValue;
                _candidateEdges.Clear();

                // 近い辺をすべてリストアップ（頂点上なら複数の辺が抽出される）
                for (int i = 0; i < _cachedPlanetTriangles.Length; i += 3)
                {
                    Vector3 v0 = _cachedPlanetVertices[_cachedPlanetTriangles[i]];
                    Vector3 v1 = _cachedPlanetVertices[_cachedPlanetTriangles[i + 1]];
                    Vector3 v2 = _cachedPlanetVertices[_cachedPlanetTriangles[i + 2]];

                    CheckAndAddEdge(localPos, v0, v1, ref minDistSq);
                    CheckAndAddEdge(localPos, v1, v2, ref minDistSq);
                    CheckAndAddEdge(localPos, v2, v0, ref minDistSq);
                }

                Vector3 bestEdgeOnPlane = Vector3.forward;
                float maxAlignment = -1f;

                // 抽出した辺の中から、カメラの正面（baseForward）に最も近い「平行」または「垂直」の向きを選ぶ
                foreach (var edgeLocal in _candidateEdges)
                {
                    Vector3 edgeWorld = ActivePlanetTransform.TransformDirection(edgeLocal).normalized;
                    Vector3 edgeOnPlane = Vector3.ProjectOnPlane(edgeWorld, surfaceUp).normalized;
                    if (edgeOnPlane.sqrMagnitude < 0.0001f) continue;

                    Vector3 perpOnPlane = Vector3.Cross(surfaceUp, edgeOnPlane).normalized;

                    float dotEdge = Vector3.Dot(baseForward, edgeOnPlane);
                    float dotPerp = Vector3.Dot(baseForward, perpOnPlane);

                    if (Mathf.Abs(dotEdge) > maxAlignment)
                    {
                        maxAlignment = Mathf.Abs(dotEdge);
                        bestEdgeOnPlane = dotEdge > 0 ? edgeOnPlane : -edgeOnPlane;
                    }
                    if (Mathf.Abs(dotPerp) > maxAlignment)
                    {
                        maxAlignment = Mathf.Abs(dotPerp);
                        bestEdgeOnPlane = dotPerp > 0 ? perpOnPlane : -perpOnPlane;
                    }
                }

                if (maxAlignment > -1f)
                {
                    return bestEdgeOnPlane;
                }
            }
        }

        return baseForward;
    }

    /// <summary>
    /// 辺スナップ用に惑星メッシュを控える。
    ///
    /// ⚠️ 控えた相手（<see cref="_cachedPlanetMeshOwner"/>）も一緒に覚えること。
    ///    屋内へ入ると <see cref="ActivePlanetTransform"/> が別の惑星へ変わるため、
    ///    「一度でも控えたら二度と作り直さない」作りだと、屋内で屋外のメッシュの辺へ
    ///    向きがスナップする。
    /// </summary>
    private void CachePlanetMesh()
    {
        Transform planet = ActivePlanetTransform;
        if (planet == null) return;
        if (_cachedPlanetMeshOwner == planet) return;

        _cachedPlanetMeshOwner = planet;
        _cachedPlanetVertices = null;
        _cachedPlanetTriangles = null;

        MeshFilter mf = planet.GetComponent<MeshFilter>();
        if (mf != null && mf.sharedMesh != null)
        {
            _cachedPlanetVertices = mf.sharedMesh.vertices;
            _cachedPlanetTriangles = mf.sharedMesh.triangles;
        }
    }

    /// <summary>いま <see cref="_cachedPlanetVertices"/> に控えているメッシュの持ち主。</summary>
    Transform _cachedPlanetMeshOwner;

    private void CheckAndAddEdge(Vector3 p, Vector3 a, Vector3 b, ref float minDistSq)
    {
        Vector3 ab = b - a;
        float sqrMag = ab.sqrMagnitude;
        if (sqrMag < 0.0001f) return;

        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / sqrMag);
        Vector3 closest = a + t * ab;
        float distSq = (p - closest).sqrMagnitude;

        if (distSq < minDistSq - 0.0001f)
        {
            minDistSq = distSq;
            _candidateEdges.Clear();
            _candidateEdges.Add(ab);
        }
        else if (distSq <= minDistSq + 0.0001f)
        {
            _candidateEdges.Add(ab);
        }
    }

    bool TryProjectDirectionOnSurface(Vector3 direction, Vector3 surfaceUp, out Vector3 projected)
    {
        projected = Vector3.ProjectOnPlane(direction, surfaceUp);
        if (projected.sqrMagnitude <= 0.0001f)
        {
            projected = Vector3.zero;
            return false;
        }

        projected.Normalize();
        return true;
    }

    Quaternion GetBuildPlacementRotationOffset(GameObject targetObject)
    {
        if (targetObject != null && targetObject.TryGetComponent<BuildObjectCtrl>(out var buildObjectCtrl))
        {
            return buildObjectCtrl.PlacementRotationOffset;
        }

        return Quaternion.identity;
    }

    Quaternion GetBuildPlacementSurfaceAlignedRotation(GameObject targetObject, Quaternion objectRotation)
    {
        return objectRotation * Quaternion.Inverse(GetBuildPlacementRotationOffset(targetObject));
    }

    float GetBuildPlacementYawOffset(GameObject targetObject, Quaternion objectRotation, Vector3 surfacePosition)
    {
        Vector3 surfaceUp = GetBuildPlacementSurfaceUp(surfacePosition, Vector3.zero);
        Vector3 baseForward = GetBuildPlacementBaseRotation(surfacePosition, surfaceUp) * Vector3.forward;
        Vector3 objectForward = GetBuildPlacementSurfaceAlignedRotation(targetObject, objectRotation) * Vector3.forward;

        baseForward = Vector3.ProjectOnPlane(baseForward, surfaceUp);
        objectForward = Vector3.ProjectOnPlane(objectForward, surfaceUp);
        if (baseForward.sqrMagnitude <= 0.0001f || objectForward.sqrMagnitude <= 0.0001f)
        {
            return 0f;
        }

        return Vector3.SignedAngle(baseForward.normalized, objectForward.normalized, surfaceUp);
    }

    /// <summary>建築可否キャッシュを有効とみなす位置の許容差（m）。</summary>
    const float BUILD_PLACEMENT_VALIDITY_POSITION_EPSILON = 0.01f;

    /// <summary>建築可否キャッシュを有効とみなす回転の許容差（度）。</summary>
    const float BUILD_PLACEMENT_VALIDITY_ANGLE_EPSILON = 0.1f;

    /// <summary>
    /// 建築可否を判定する。位置・回転が前回判定時から変わっていなければキャッシュを返す。
    /// CanPlaceBuildObject は内部で OverlapBoxNonAlloc を回すため、毎フレーム複数回叩かないこと。
    /// </summary>
    int _activityPlacementRevision = -1;
    PlanetCtrl _activityPlacementPlanet;
    bool EvaluateBuildPlacementValidity(GameObject targetObject, PlanetCtrl planetCtrl, out string reason)
    {
        if (targetObject == null || planetCtrl == null)
        {
            reason = null;
            return true;
        }

        Transform targetTransform = targetObject.transform;
        Vector3 position = targetTransform.position;
        Quaternion rotation = targetTransform.rotation;
        var activityArea = SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetActivityArea.ForPlanet(planetCtrl);
        int revision = activityArea != null ? activityArea.Revision * 2 + (activityArea.IsReady ? 1 : 0) : -1;

        if (m_BuildPlacementValidityCached &&
            _activityPlacementPlanet == planetCtrl && _activityPlacementRevision == revision &&
            m_BuildPlacementValidityTarget == targetObject &&
            (m_BuildPlacementValidityPosition - position).sqrMagnitude
                <= BUILD_PLACEMENT_VALIDITY_POSITION_EPSILON * BUILD_PLACEMENT_VALIDITY_POSITION_EPSILON &&
            Quaternion.Angle(m_BuildPlacementValidityRotation, rotation) <= BUILD_PLACEMENT_VALIDITY_ANGLE_EPSILON)
        {
            reason = m_BuildPlacementValidityReason;
            return m_BuildPlacementValidityResult;
        }

        bool valid = planetCtrl.CanPlaceBuildObject(targetObject, targetObject, out reason);

        m_BuildPlacementValidityCached = true;
        _activityPlacementPlanet = planetCtrl;
        _activityPlacementRevision = revision;
        m_BuildPlacementValidityTarget = targetObject;
        m_BuildPlacementValidityPosition = position;
        m_BuildPlacementValidityRotation = rotation;
        m_BuildPlacementValidityResult = valid;
        m_BuildPlacementValidityReason = reason;
        return valid;
    }

    /// <summary>建築可否キャッシュを破棄する（選択の開始・終了時に呼ぶ）。</summary>
    void InvalidateBuildPlacementValidityCache()
    {
        m_BuildPlacementValidityCached = false;
        m_BuildPlacementValidityTarget = null;
        m_BuildPlacementValidityReason = null;
    }

    bool IsCurrentBuildPlacementValid(GameObject targetObject, PlanetCtrl planetCtrl)
    {
        if (planetCtrl == null || targetObject == null) return true;

        if (EvaluateBuildPlacementValidity(targetObject, planetCtrl, out string reason))
        {
            return true;
        }

        Debug.LogWarning($"[UIcanvasCtrl] 建築物を配置できません: {reason}");
        return false;
    }

    /// <summary>
    /// 掴んでいる建築オブジェクト（新規プレビュー／移動中の既存物）の見た目を更新する。
    /// 建築不可の位置では _BuildHologramInvalid が 1 になり赤く表示される。
    /// </summary>
    void UpdateBuildPlacementPreviewVisual(GameObject targetObject, PlanetCtrl planetCtrl)
    {
        if (targetObject == null)
        {
            SetBuildPlacementHudReason(BuildPlacementHudReason.TargetMissing);
            return;
        }

        bool invalidPlacement = !EvaluateBuildPlacementValidity(targetObject, planetCtrl, out string reason);
        SetBuildPlacementHudReason(invalidPlacement
            ? BuildInventoryHudCopy.ResolvePlacementReason(reason)
            : BuildPlacementHudReason.None);
        BuildPlacementHologramController.SetState(targetObject, true, invalidPlacement);
    }

    async UniTaskVoid PlaceBuildObject(Vector3 position, Quaternion rotation)
    {
        if (!CanOperateInActivityArea(m_BuildPreviewObject)) return;
        // マルチプレイ: ゲストはホスト権威で配置する（自分ではInstantiateしない）
        if (SpaceCasino.Network.MultiplayerSession.IsGuest)
        {
            GuestRequestPlaceBuildObject(position, rotation).Forget();
            return;
        }

        GameObject prefabToInstantiate = m_SelectedBuildObject != null && m_SelectedBuildObject.BuildObjPrefab != null
            ? m_SelectedBuildObject.BuildObjPrefab
            : m_SampleBuildObject;

        // プレビューのアウトラインを非表示
        if (m_BuildPreviewObject != null)
        {
            HideBuildOutline(m_BuildPreviewObject);
            Destroy(m_BuildPreviewObject);
            m_BuildPreviewObject = null;
        }

        GameObject[] results = await InstantiateAsync(prefabToInstantiate, ActivePlanetTransform, position, rotation);

        GameObject placedObject = results[0];
        if (!CanOperateInActivityArea(placedObject))
        {
            Destroy(placedObject);
            ExitBuildPlacementMode();
            RefreshInventory();
            return;
        }

        int tutorialGreenBefore = SaveManager.Instance != null ? SaveManager.Instance.CalculateSelfBuiltGreenPointsImmediate() : 0;
        PlanetCtrl planetCtrl = null;
        if (ActivePlanetTransform != null)
            ActivePlanetTransform.TryGetComponent(out planetCtrl);
        if (planetCtrl != null && m_SelectedBuildObject != null)
        {
            planetCtrl.RegisterPlacedObject(placedObject, m_SelectedBuildObject.DataIndex);
        }

        // チュートリアルの「建築する」判定。
        // ⚠️ PlanetCtrl.OnPlacedObjectAdded では拾わないこと。新規セーブの初期植生の一括登録でも
        //    発火するため、プレイヤーが自分で置く前に達成済みになってしまう。
        int tutorialGreenAfter = SaveManager.Instance != null ? SaveManager.Instance.CalculateSelfBuiltGreenPointsImmediate() : 0;
        SpaceCasino.UI.TutorialFlow.Placed(tutorialGreenAfter - tutorialGreenBefore, m_SelectedBuildObject);

        if (placedObject.TryGetComponent<BuildObjectCtrl>(out var targetCtrl))
            targetCtrl.ActiveBuildEffect().Forget();

        // 設置直後の「ホログラム→下から実体化」演出。BRG 描画から一時的に外して見せる。
        if (planetCtrl != null && m_SelectedBuildObject != null)
            PlayBuildPlacementRevealAsync(placedObject, 1.0f).Forget();

        NpcSpawnManager.Instance?.RespawnNpcsOverlappingBuildObject(placedObject);

        // インベントリのスロットをnullにする（データを破棄せず空にする）
        if (m_SelectedGlobalIndex >= 0 && BOInventory != null &&
            m_SelectedGlobalIndex < BOInventory.BuildObjList.Count)
        {
            BOInventory.BuildObjList[m_SelectedGlobalIndex] = null;
        }

        // アイコン選択状態を解除
        if (m_BuildIcons != null)
        {
            int slotIndex = m_SelectedGlobalIndex % ITEMS_PER_PAGE;
            if (slotIndex >= 0 && slotIndex < m_BuildIcons.Length)
                m_BuildIcons[slotIndex].SetSelected(false);
        }

        BuildObjectData placedData = m_SelectedBuildObject;
        m_SelectedBuildObject = null;
        m_SelectedGlobalIndex = -1;

        ExitBuildPlacementMode();
        RefreshInventory();

        // ⚠️ MarkDirty を先に立てること。即時セーブはディスクへ届くまで数フレームかかるので、
        //    その前に終了されるとこの設置が丸ごと消える（ConfirmMovePlacedObject と同じ理由）
        SaveManager.Instance?.MarkDirty();
        SaveManager.Instance?.SaveImmediateAsync().Forget();
        NpcSpawnManager.Instance?.EvaluateAllNpcs();
        OnBuildObjectPlaced?.Invoke(placedData);
    }

    /// <summary>
    /// ゲストの建築確定。ホストへ配置要求を送り、拒否されたときだけ手持ちへ戻す。
    /// 実体はホストの RegisterPlacedObject → RpcAddPlacedObject 経由でゲストにも再現される。
    /// </summary>
    async UniTaskVoid GuestRequestPlaceBuildObject(Vector3 position, Quaternion rotation)
    {
        if (!CanOperateInActivityArea(m_BuildPreviewObject)) return;
        // プレビューを破棄（実体は生成しない）
        if (m_BuildPreviewObject != null)
        {
            HideBuildOutline(m_BuildPreviewObject);
            Destroy(m_BuildPreviewObject);
            m_BuildPreviewObject = null;
        }

        BuildObjectData placedData = m_SelectedBuildObject;
        int placedGlobalIndex = m_SelectedGlobalIndex;
        if (placedData == null || ActivePlanetTransform == null)
        {
            ExitBuildPlacementMode();
            return;
        }

        // 惑星ローカル座標へ変換（ホストは惑星配下にローカル座標で生成する）
        Vector3 localPos = ActivePlanetTransform.InverseTransformPoint(position);
        Quaternion localRot = Quaternion.Inverse(ActivePlanetTransform.rotation) * rotation;

        // ⚠️ 応答を待つ前に建築モードを畳むこと（移動要求の GuestRequestMovePlacedObject と同じ）。
        //    プレビューは既に破棄してあるので、ここで抜けないと「掴む物が何も無い建築モード」に
        //    ホストの応答が返るまで閉じ込められる。選択中のアイテムは消さないので、
        //    ホストに拒否されたときはそのまま置き直せる。
        ExitBuildPlacementMode();

        // ⚠️ 減らす対象のインベントリはここで退避する。退出処理（FinalizeGuestSessionInventory）が
        //    await をまたいで BOInventory を自分の惑星の枠へ差し替えるため、後で読み直すと
        //    ホスト惑星へ置いた物が自分の手持ちから減る（回収要求が hostFrame を控えるのと同じ理由）。
        BuildObjectInventory placedFrame = BOInventory;

        // ⚠️ 送れないときは、まだ何も送っていない。手持ちを減らす前に抜けること。
        //    インスタンスの有無だけでは足りない（CanSendGuestRequest の注意書きを読むこと）。
        //    Mirror の Command は未接続だと黙って消えるので、減らしてから送ると1個消える。
        var sync = SpaceCasino.Network.PlanetNetworkSync.FindInScene(IsInsideHouse);
        if (sync == null || !sync.CanSendGuestRequest)
        {
            AudioManager.Instance.PlaySE(SeType.GetFailure);
            Debug.LogWarning("[UIcanvasCtrl] ホストへ送れない状態のため設置要求を取りやめました。");
            return;
        }

        // ⚠️ 手持ちは要求を送る前に減らすこと。応答を待つ間に切断・退出が起きると、ホストが
        //    実行したかどうかは分からなくなる。そのとき手元に残していると「ホストの惑星には
        //    建っているのに手持ちも減っていない」＝複製になり、同じ物を無限に増やせる。
        //    先に減らしておけば、最悪でも1個消えるだけで済む。複製は無限増殖に繋がり消失は
        //    1個で済むので、曖昧なときは消失側を選ぶ（回収要求が枠を先に押さえるのと同じ基準）。
        RemoveOneFromInventory(placedFrame, placedGlobalIndex, placedData);

        // 手元から消えたので選択も畳む（この時点ではまだ await をまたいでいない）
        if (m_SelectedBuildObject == placedData)
        {
            m_SelectedBuildObject = null;
            m_SelectedGlobalIndex = -1;
        }

        // ⚠️ 空けた枠は「拒否されたら戻す場所」として押さえておくこと。数えずにいると、
        //    応答を待つ間の回収・ショップ購入がその枠を埋めてしまい、拒否が返っても
        //    戻す先が無くなる（TryReserveInventorySlot と GetShopPurchasableMax が
        //    この件数だけ空きを残す）。
        // ⚠️ 加算した直後から try に入ること。UI 更新やイベント購読先が例外を投げると、
        //    間に置いた処理の分だけカウンタが減らずに残り、以後の回収と購入が
        //    「いっぱいです」で断られ続ける。
        m_PendingPlaceRestoreCount++;

        SpaceCasino.Network.GuestRequestResult result;
        try
        {
            RefreshInventory();
            OnInventoryChanged?.Invoke();

            result = await sync.RequestGuestPlaceAsync(placedData.DataIndex, localPos, localRot);
        }
        finally
        {
            m_PendingPlaceRestoreCount--;
        }

        // 応答を待つ間にシーンごと畳まれている場合がある（惑星からの退出・切断）
        if (this == null) return;

        if (result == SpaceCasino.Network.GuestRequestResult.Approved)
        {
            OnBuildObjectPlaced?.Invoke(placedData);
            return;
        }

        if (result == SpaceCasino.Network.GuestRequestResult.Rejected)
        {
            // ホストが明示的に拒否した＝ホスト側では何も起きていないので、確実に手元へ戻せる
            RestoreRejectedPlaceItem(placedFrame, placedGlobalIndex, placedData);
            RefreshInventory();
            OnInventoryChanged?.Invoke();
            AudioManager.Instance.PlaySE(SeType.GetFailure);
            return;
        }

        // ⚠️ 結果不明のときは戻さないこと。ホストが実行済みかもしれず、戻すと複製になる。
        //    上で手持ちを先に減らしてあるのは、この分岐で何もしないで済ませるためである。
        Debug.LogWarning(
            $"[UIcanvasCtrl] 設置要求の結果が分からないまま終わりました（{placedData.name}）。" +
            "複製を避けるため手持ちには戻しません。");
        AudioManager.Instance.PlaySE(SeType.GetFailure);
    }

    /// <summary>
    /// ホストに拒否された設置要求のアイテムを手持ちへ戻す。
    /// 減らしたときの枠を優先し、そこが埋まっていれば空いている枠へ入れる。
    /// ⚠️ 呼ぶのは「拒否」が返ったときだけ。結果不明で呼ぶと、ホストが実行済みだった場合に
    ///    惑星の実体と手持ちの両方が残る＝複製になる。
    /// </summary>
    void RestoreRejectedPlaceItem(BuildObjectInventory inventory, int preferredSlotIndex, BuildObjectData data)
    {
        if (inventory == null || inventory.BuildObjList == null || data == null) return;

        List<BuildObjectData> slots = inventory.BuildObjList;
        if (preferredSlotIndex >= 0 && preferredSlotIndex < slots.Count && slots[preferredSlotIndex] == null)
        {
            slots[preferredSlotIndex] = data;
            inventory.InvalidateLookup();
            return;
        }

        // 元の枠が埋まっているのは、応答を待つ間に回収などで入れられた場合。空いている枠を探す。
        if (inventory.TryAdd(data)) return;

        // ⚠️ 上限を超えて末尾へ足してはいけない。ホスト惑星専用枠の保存・復元は
        //    SaveManager.GUEST_HOST_FRAME_SIZE（40）件で固定なので、41件目は保存はされても
        //    次の参加で読まれず、そのまま上書きで消える。その場では戻ったように見えて
        //    後から黙って失われるぶん、ここで諦めるより悪い。
        // ⚠️ ここへ来る条件は m_PendingPlaceRestoreCount でほぼ塞いである（回収もショップ購入も
        //    戻す枠を残して断られる）。残っているのは、この2つを通らずに
        //    BuildObjectInventory.TryAdd を直に呼ぶ経路で埋まった場合だけ。
        Debug.LogWarning(
            $"[UIcanvasCtrl] 拒否された設置アイテムを戻す空きがありませんでした（{data.name}）。" +
            "応答を待つ間に手持ちが上限まで埋まったため1個失われます。");
    }

    /// <summary>
    /// 指定インベントリの指定スロットに、いま <paramref name="data"/> が入っているか。
    /// 「選択番号が指す枠に、選択しているデータが本当に残っているか」を確かめるために使う。
    /// </summary>
    static bool IsInventorySlotHolding(BuildObjectInventory inventory, int globalIndex, BuildObjectData data)
    {
        // ⚠️ data が null のときは必ず false。空スロットとの比較が null == null で真になり、
        //    「空の枠に入っている」という嘘を返す。
        if (data == null) return false;
        if (inventory == null || inventory.BuildObjList == null) return false;
        if (globalIndex < 0 || globalIndex >= inventory.BuildObjList.Count) return false;
        return inventory.BuildObjList[globalIndex] == data;
    }

    /// <summary>
    /// 指定の配置物を、このプレイヤーが今まさに掴んで移動中かどうか。
    /// マルチプレイのホストが、掴んでいる物へのゲストの移動要求を拒否するために使う。
    /// </summary>
    public bool IsMovingPlacedObject(GameObject obj)
    {
        return obj != null && m_IsMovingExistingObject && m_MovingPlacedObject == obj;
    }

    // ---- 掴み中の除外（物理・配置判定ボックス・経路探索・セーブ） ----

    /// <summary>その配置物を、いま自分以外の誰かが掴んで移動中か。</summary>
    bool IsPlacedObjectGrabbedByOtherPlayer(GameObject target)
    {
        if (target == null) return false;
        if (!target.TryGetComponent<PlacedObjectMarker>(out PlacedObjectMarker marker)) return false;
        if (string.IsNullOrEmpty(marker.UniqueId)) return false;

        // 自分が掴んでいる（掴み直し・掴み替え）ものは対象外
        if (marker.UniqueId == m_GrabExclusionUniqueId) return false;

        // 掴み主の SteamID で判定する。手元の PlanetCtrl は掴み主を持たないため、
        // そちらで見ると自分が離した直後（解除がホストを往復する間）も弾いてしまう。
        return SpaceCasino.Network.PlanetNetworkSync.IsPlacedObjectGrabbedByOtherPlayer(
            marker.UniqueId, IsInsideHouse);
    }

    /// <summary>他プレイヤーが移動中で掴めなかったことを知らせる。</summary>
    void ShowTableSeatOccupiedNotice_BuildObjectBusy()
    {
        AudioManager.Instance?.PlaySE(SeType.GetFailure);
        ShowSessionNotice(ResolveTableText(
            m_CasinoTextTable?.MpBuildObjectBusyText, "他のプレイヤーが移動中です"));
    }

    /// <summary>
    /// 掴んだ配置物を物理・配置判定・経路探索・セーブから外す。
    /// マルチプレイ中はホスト権威で全員の画面に反映され、ソロならその場で適用される。
    /// ⚠️ 実体を動かし始める前に呼ぶこと。PlanetCtrl 側がこの時点の姿勢を
    ///    「掴む前の姿勢」として控え、セーブと途中参加ゲストへの配布に使う。
    /// </summary>
    void BeginPlacedObjectGrabExclusion(GameObject target)
    {
        // 掴み替え（別の物を続けて掴む）に備えて、前の除外は必ず解いておく
        EndPlacedObjectGrabExclusion();

        if (target == null) return;
        if (!target.TryGetComponent<PlacedObjectMarker>(out PlacedObjectMarker marker)) return;
        if (string.IsNullOrEmpty(marker.UniqueId)) return;

        m_GrabExclusionUniqueId = marker.UniqueId;
        m_GrabExclusionWasHouseInterior = IsInsideHouse;
        SpaceCasino.Network.PlanetNetworkSync.RequestPlacedObjectGrab(
            m_GrabExclusionUniqueId, true, m_GrabExclusionWasHouseInterior);
    }

    /// <summary>
    /// 掴み中の除外を解除する。掴んでいなければ何もしない。
    /// ⚠️ 移動を畳む経路（確定・キャンセル・掴み替え・実体消失）すべてから呼ぶこと。
    ///    呼び漏らすと、その建築物はコライダーが切られたまま・セーブは旧位置のまま残る。
    /// </summary>
    void EndPlacedObjectGrabExclusion()
    {
        if (string.IsNullOrEmpty(m_GrabExclusionUniqueId)) return;

        string uniqueId = m_GrabExclusionUniqueId;
        bool wasHouseInterior = m_GrabExclusionWasHouseInterior;
        m_GrabExclusionUniqueId = null;
        m_GrabExclusionWasHouseInterior = false;
        SpaceCasino.Network.PlanetNetworkSync.RequestPlacedObjectGrab(uniqueId, false, wasHouseInterior);
    }

    /// <summary>
    /// 既存配置オブジェクトの移動を確定する
    /// </summary>
    /// <returns>
    /// 確定処理へ進んだら true。中に人がいる家だったために拒否したときだけ false。
    /// ⚠️ false は「設置音を鳴らすな」の意味で使う。既存の早期 return（実体消失・配置不可・
    ///    ゲストの要求送信）は今までどおり true を返し、呼び出し側の挙動を変えない。
    /// </returns>
    bool ConfirmMovePlacedObject(Vector3 position, Quaternion rotation)
    {
        if (m_MovingPlacedObject == null)
        {
            // ⚠️ 掴んでいた実体が他プレイヤーの回収・破壊で消えた場合もここへ来る。
            //    フラグを落とさないと m_IsMovingExistingObject が真のまま残り、
            //    以後 HandleBuildPlacement が新規プレビューを無視して
            //    「二度と何も建てられない」状態になる（復帰手段が無い）。
            m_MovingPlacedObjectDataIndex = -1;
            m_IsMovingExistingObject = false;
            EndPlacedObjectGrabExclusion();
            ExitBuildPlacementMode();
            return true;
        }

        // ⚠️ 掴んでいる最中に誰かが家へ入った場合をここで拾うこと。コンテキストメニューを
        //    押した瞬間の判定だけでは、ドラッグ中の入室を取り逃す（ゲストの移動要求は
        //    CmdGuestMoveObject が確定の直前に見ているのに、ホストの直接移動だけが素通りしていた）。
        if (IsOccupiedHouse(m_MovingPlacedObject))
        {
            CancelBuildPlacement();
            ShowHouseOccupiedNotice();
            return false;
        }

        m_MovingPlacedObject.transform.position = position;
        m_MovingPlacedObject.transform.rotation = rotation;
        PlanetCtrl planetCtrl = null;
        if (ActivePlanetTransform != null)
            ActivePlanetTransform.TryGetComponent(out planetCtrl);
        if (!IsCurrentBuildPlacementValid(m_MovingPlacedObject, planetCtrl))
        {
            UpdateBuildPlacementPreviewVisual(m_MovingPlacedObject, planetCtrl);
            return true;
        }

        // マルチプレイ: ゲストはホスト権威で動かす（自分では確定させない）
        if (SpaceCasino.Network.MultiplayerSession.IsGuest)
        {
            GuestRequestMovePlacedObject().Forget();
            return true;
        }

        HideBuildOutline(m_MovingPlacedObject);

        // ⚠️ 以降の配信・NPC再配置・経路探索の更新より前に解除すること。
        //    解除でコライダーが戻るまで、RespawnNpcsOverlappingBuildObject は
        //    無効なコライダーを飛ばして空振りし（建築物の中にNPCが埋まる）、
        //    経路探索の外接球も「位置＋半径1.5m」の代用値に落ちる。
        EndPlacedObjectGrabExclusion();

        if (m_MovingPlacedObject.TryGetComponent<BuildObjectCtrl>(out var targetCtrl))
            targetCtrl.ActiveBuildEffect().Forget();

        // マルチプレイ: 移動確定をゲストへ通知する（m_MovingPlacedObjectをnull化する前に呼ぶこと）
        // ⚠️ NPC の再配置・経路探索の更新より先に配信すること。判断基準は「途中で例外が出たとき、
        //    どちらの半端な状態がましか」。この時点で実体は既に新位置へ動いているので、
        //    配信が後ろだとホストだけ新位置・ゲストは旧位置という食い違いが残る。
        //    先に配信しておけば、少なくとも全員の画面は一致する。
        planetCtrl?.NotifyPlacedObjectMoved(m_MovingPlacedObject);

        NpcSpawnManager.Instance?.RespawnNpcsOverlappingBuildObject(m_MovingPlacedObject);

        // 経路探索は旧位置と新位置の周辺だけを複数フレームに分散して更新する。
        // ⚠️ 全ノード再評価（RefreshPathfinderObstacles）は実測で約650msかかり、
        //    設置を確定した瞬間に画面が固まる。旧位置も更新するのは MoveRemotePlacedObject と
        //    同じ理由（新位置だけだと旧位置のノードが塞がれたまま残る）。
        //    マルチプレイ側（MoveRemotePlacedObject）も同じ分散APIを使う。
        Vector3 previousAreaCenter = m_MovingPlacedObjectOriginalAreaRadius > 0f
            ? m_MovingPlacedObjectOriginalAreaCenter
            : m_MovingPlacedObjectOriginalPosition;
        planetCtrl?.RefreshPathfinderObstaclesForMove(
            m_MovingPlacedObject, previousAreaCenter, m_MovingPlacedObjectOriginalAreaRadius);

        m_MovingPlacedObject = null;
        m_MovingPlacedObjectDataIndex = -1;
        m_IsMovingExistingObject = false;

        ExitBuildPlacementMode();

        // ⚠️ MarkDirty を先に立てること。即時セーブはディスクへ届くまで数フレームかかるので、
        //    その前に終了されるとこの移動が丸ごと消える。ダーティなら OnApplicationQuit の
        //    同期セーブが拾ってくれる（即時セーブが完了すれば SaveAsync がフラグを落とす）
        SaveManager.Instance?.MarkDirty();
        SaveManager.Instance?.SaveImmediateAsync().Forget();
        return true;
    }

    /// <summary>
    /// ゲストの移動確定。見た目は先に確定させ、ホストが拒否したときだけ元の位置へ戻す。
    /// 呼ぶ前に配置可否判定を通しておくこと（ConfirmMovePlacedObject から呼ばれる）。
    /// </summary>
    async UniTaskVoid GuestRequestMovePlacedObject()
    {
        GameObject target = m_MovingPlacedObject;
        Vector3 originalPosition = m_MovingPlacedObjectOriginalPosition;
        Quaternion originalRotation = m_MovingPlacedObjectOriginalRotation;

        // 移動状態はここで畳む（応答待ちの数十msの間、掴んだままにしない）
        // ⚠️ 掴みの解除もここで送ること。Mirror は同じ接続からの Command の順序を保つので、
        //    「解除 → 移動要求」の順にホストへ届き、ホスト側では旧位置で障害物を戻してから
        //    移動が適用される（最終状態は同じ）。
        HideBuildOutline(target);
        EndPlacedObjectGrabExclusion();
        m_MovingPlacedObject = null;
        m_MovingPlacedObjectDataIndex = -1;
        m_IsMovingExistingObject = false;
        ExitBuildPlacementMode();

        if (target == null || !target.TryGetComponent<PlacedObjectMarker>(out var marker)) return;

        string uniqueId = marker.UniqueId;
        Vector3 localPosition = target.transform.localPosition;
        Quaternion localRotation = target.transform.localRotation;

        var sync = SpaceCasino.Network.PlanetNetworkSync.FindInScene(IsInsideHouse);
        SpaceCasino.Network.GuestRequestResult result = sync != null
            ? await sync.RequestGuestMoveAsync(uniqueId, localPosition, localRotation)
            : SpaceCasino.Network.GuestRequestResult.Rejected;

        // 応答を待つ間にホストが撤去していれば、こちらの実体も RpcRemovePlacedObject で消えている。
        // 自分（UIcanvasCtrl）ごと消えている場合もあるので合わせて見る。
        if (this == null || target == null) return;

        if (result == SpaceCasino.Network.GuestRequestResult.Approved)
        {
            // ⚠️ ここで煙を出さないこと。ホストは承認と同時に RpcMovePlacedObject を全員へ
            //    配っており、要求元のこの画面にもそれが届く。両方で出すと二重に発火する。
            //    煙は PlanetNetworkSync 側の受け口に一本化してある。
            return;
        }

        // ⚠️ 応答を待つ間に同じ物を掴み直された／メニューで選択中になった場合は触らない。
        //    ここで巻き戻すと、掴んでいる最中の実体を BRG へ返してしまい、
        //    カーソルに追従しないまま旧位置に固定描画される（以後は復帰できない）。
        if (m_MovingPlacedObject == target || m_ContextMenuHighlightedObject == target) return;

        // 拒否・結果不明のどちらでも元の位置へ戻す。
        // ⚠️ 結果不明でも戻してよい。ここは見た目だけの話で、ホストが実行済みだったなら
        //    RpcMovePlacedObject が新位置へ上書きし、切断していればこの画面ごと作り直される。
        //    設置・回収と違って手持ちは動かないので、消失にも複製にもならない。
        // ⚠️ BRG に焼かれた行列は Transform を触っても変わらない。
        //    一度 ShowBuildOutline で BRG から外し、位置を戻してから焼き直すこと。
        AudioManager.Instance.PlaySE(SeType.GetFailure);
        ShowBuildOutline(target);
        target.transform.position = originalPosition;
        target.transform.rotation = originalRotation;
        HideBuildOutline(target);
    }

    void CancelBuildPlacement()
    {
        if (m_IsMovingExistingObject)
        {
            if (m_MovingPlacedObject != null)
            {
                // 元の位置に戻す（移動をキャンセル）
                // ⚠️ HideBuildOutline は BRG へ描画を返し、その時点の行列を焼く。
                //    必ず Transform を元に戻してから呼ぶこと。
                m_MovingPlacedObject.transform.position = m_MovingPlacedObjectOriginalPosition;
                m_MovingPlacedObject.transform.rotation = m_MovingPlacedObjectOriginalRotation;
                HideBuildOutline(m_MovingPlacedObject);
            }

            // ⚠️ 掴んでいた実体が他プレイヤーの回収・破壊で消えていてもフラグは必ず落とす。
            //    残すと以後の新規配置が全て無視される。
            EndPlacedObjectGrabExclusion();
            m_MovingPlacedObject = null;
            m_MovingPlacedObjectDataIndex = -1;
            m_IsMovingExistingObject = false;
        }

        if (m_BuildPreviewObject != null)
        {
            HideBuildOutline(m_BuildPreviewObject);
            Destroy(m_BuildPreviewObject);
            m_BuildPreviewObject = null;
        }

        // アイコン選択状態を解除
        if (m_SelectedGlobalIndex >= 0 && m_BuildIcons != null)
        {
            int slotIndex = m_SelectedGlobalIndex % ITEMS_PER_PAGE;
            if (slotIndex >= 0 && slotIndex < m_BuildIcons.Length)
                m_BuildIcons[slotIndex].SetSelected(false);
        }
        m_SelectedBuildObject = null;
        m_SelectedGlobalIndex = -1;

        ExitBuildPlacementMode();
        OnBuildCancelled?.Invoke();
    }

    void ExitBuildPlacementMode()
    {
        onBuildMode = false;
        SetBuildPlacementHudReason(BuildPlacementHudReason.None);
        m_BuildPlacementStartedFrame = -1;
        m_BuildPreviewRotationAngle = 0f;
        ClearBuildSnapAnchor(false);

        if (m_IsBuildRightClickRotating)
        {
            m_IsBuildRightClickRotating = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        if (m_Home_CameraMoveCtrl != null)
        {
            m_Home_CameraMoveCtrl.BuildModeActive = false;
            m_Home_CameraMoveCtrl.EndExistingObjectMovePlacement();
        }

        AnimatePlanetArchitectureMode(0f);
        HideCancelPanel().Forget();
    }

    /// <summary>惑星の PlanetCtrl を取得する。無ければ null。</summary>
    PlanetCtrl ResolvePlanetCtrl()
    {
        if (ActivePlanetTransform == null) return null;
        return ActivePlanetTransform.TryGetComponent(out PlanetCtrl planetCtrl) ? planetCtrl : null;
    }

    /// <summary>
    /// 選択中の建築オブジェクトを BRG 描画から一時的に外し、MeshRenderer を復帰させる。
    /// BRG は MeshRenderer を無効化して描画を引き取るため、これを先に呼ばないと
    /// ホログラムへのマテリアル差し替えが画面に一切反映されない。
    /// </summary>
    void DetachFromBrgForSelection(GameObject target)
    {
        if (target == null) return;
        if (m_BrgDetachedForSelection.ContainsKey(target)) return;

        PlanetCtrl planetCtrl = ResolvePlanetCtrl();
        if (planetCtrl == null) return;

        if (!planetCtrl.DetachPlacedObjectFromBrgForSelection(target)) return;

        int dataIndex = -1;
        if (target.TryGetComponent<PlacedObjectMarker>(out var marker))
        {
            dataIndex = marker.DataIndex;
        }

        m_BrgDetachedForSelection[target] = dataIndex;
    }

    /// <summary>
    /// 選択解除時に BRG 描画へ戻す。移動を確定・キャンセルして
    /// Transform を最終位置に settle させたあとに呼ぶこと（その位置で行列が焼かれる）。
    /// </summary>
    void ReattachToBrgAfterSelection(GameObject target)
    {
        if (target == null) return;
        if (!m_BrgDetachedForSelection.TryGetValue(target, out int dataIndex)) return;

        m_BrgDetachedForSelection.Remove(target);
        ResolvePlanetCtrl()?.AttachPlacedObjectToBrgAfterSelection(target, dataIndex);
    }

    /// <summary>選択中に BRG から外したまま残っているオブジェクトを全て戻す（フェイルセーフ）。</summary>
    void ReattachAllBrgDetachedObjects()
    {
        if (m_BrgDetachedForSelection.Count == 0) return;

        PlanetCtrl planetCtrl = ResolvePlanetCtrl();
        foreach (KeyValuePair<GameObject, int> pair in m_BrgDetachedForSelection)
        {
            if (pair.Key == null) continue;
            planetCtrl?.AttachPlacedObjectToBrgAfterSelection(pair.Key, pair.Value);
        }

        m_BrgDetachedForSelection.Clear();
    }

    /// <summary>
    /// 設置直後の建築オブジェクトを「ホログラム→下から実体化」で見せる。
    /// ⚠️ 建築オブジェクトは BRG 描画で MeshRenderer が無効化されているので、見せる間だけ BRG から
    ///    外して MeshRenderer を復帰させ、終わったら必ず戻す。
    /// ⚠️ BRG の付け外しは選択系と同じ台帳（m_BrgDetachedForSelection）で一元管理すること。
    ///    独自に planetCtrl.Detach/Attach を直呼びすると、演出中に同じ物を掴まれたとき二重管理になり、
    ///    ドラッグ中の古い行列で BRG に焼き直されて位置が固着する（レビューで判明した退行）。
    ///    そのため ShowBuildOutline/HideBuildOutline を経由する。移動割り込み時は BRG を選択系へ委ねて打ち切る。
    /// </summary>
    async UniTaskVoid PlayBuildPlacementRevealAsync(GameObject target, float duration)
    {
        if (target == null || duration <= 0f) return;

        // 掴んで移動中のものは対象外（選択ホログラムと競合するため）。
        if (IsMovingPlacedObject(target)) return;

        int targetId = target.GetInstanceID();

        // 選択系と同じ経路で BRG から外し MeshRenderer を復帰＋ホログラム化する（台帳に登録される）。
        ShowBuildOutline(target);
        BuildPlacementHologramController.SetReveal(target, 0f);

        var token = this.GetCancellationTokenOnDestroy();
        bool handedToSelection = false;
        try
        {
            float t = 0f;
            while (t < duration)
            {
                if (target == null) return;
                // 演出中にプレイヤーがこの物を掴んだら、BRG と材質の後始末を選択系へ委ねて即打ち切る
                // （選択系が同じ台帳エントリを使ってドラッグ確定時に最終位置で BRG へ戻す）。
                if (IsMovingPlacedObject(target))
                {
                    handedToSelection = true;
                    BuildPlacementHologramController.SetReveal(target, -1f); // 通常のホログラム表示へ戻す
                    return;
                }
                // ポーズ（timeScale=0）でも進むよう非スケール時間で測る。
                t += Time.unscaledDeltaTime;
                BuildPlacementHologramController.SetReveal(target, Mathf.SmoothStep(0f, 1f, t / duration));
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }
        catch (OperationCanceledException)
        {
            // シーン破棄など。下の finally で必ず実体マテリアル／BRG へ戻す。
        }
        finally
        {
            if (target != null)
            {
                BuildPlacementHologramController.SetReveal(target, -1f);
                // 移動に横取りされていなければ実体へ戻して BRG に返す（選択系と同じ経路＝台帳から reattach）。
                // 横取りされているときは選択系が後始末するので触らない。
                if (!handedToSelection && !IsMovingPlacedObject(target))
                {
                    HideBuildOutline(target);
                }
            }
            else
            {
                // 対象が破棄済み: HideBuildOutline は null を弾くので、材質だけは instanceID で回収する。
                BuildPlacementHologramController.ClearByInstanceId(targetId);
            }
        }
    }

    /// <summary>
    /// 建築オブジェクトを選択状態（建築モード用ホログラム）にする
    /// </summary>
    void ShowBuildOutline(GameObject target)
    {
        if (target == null) return;

        // ⚠️ 順序厳守：BRG から外して MeshRenderer を復帰させてからでないと差し替えが見えない
        DetachFromBrgForSelection(target);
        InvalidateBuildPlacementValidityCache();
        BuildPlacementHologramController.SetState(target, true, false);

        if (target.TryGetComponent<BuildObjectCtrl>(out var BOCtrl))
        {
            BOCtrl.SetOutline();
        }
    }

    /// <summary>
    /// 建築オブジェクトの選択状態を解除して元のマテリアル・BRG 描画に戻す
    /// </summary>
    void HideBuildOutline(GameObject target)
    {
        if (target == null) return;

        // ⚠️ 順序厳守：先に元マテリアルへ戻してから BRG に返す（BRG は戻した直後に MeshRenderer を無効化する）
        BuildPlacementHologramController.Clear(target);
        ReattachToBrgAfterSelection(target);
        InvalidateBuildPlacementValidityCache();

        if (target.TryGetComponent<BuildObjectCtrl>(out var BOCtrl))
        {
            BOCtrl.UnSetOutline();
        }
    }

    /// <summary>
    /// 惑星の _ArchitectureMode を 0→1 にアニメーション
    /// </summary>
    void AnimatePlanetArchitectureMode(float targetValue)
    {
        // ⚠️ ここだけは屋内へ切り替えないこと。演出の対象はホーム惑星のシェーダーで、
        //    m_PlanetRenderer は一度しか解決しない。屋内で解決してしまうと、
        //    屋外へ戻ったあとも屋内の床の Renderer を掴んだままになる。
        if (IsInsideHouse) return;
        if (m_PlanetTransform == null) return;

        if (m_PlanetRenderer == null)
            m_PlanetRenderer = m_PlanetTransform.GetComponent<Renderer>();
        if (m_PlanetRenderer == null) return;

        if (m_PlanetMPB == null)
            m_PlanetMPB = new MaterialPropertyBlock();

        m_PlanetRenderer.GetPropertyBlock(m_PlanetMPB);
        float current = m_PlanetMPB.GetFloat("_ArchitectureMode");

        m_ArchitectureModeTween?.Kill();
        m_ArchitectureModeTween = DOTween.To(
            () => current,
            x =>
            {
                current = x;
                m_PlanetMPB.SetFloat("_ArchitectureMode", x);
                m_PlanetRenderer.SetPropertyBlock(m_PlanetMPB);
            },
            targetValue,
            m_ArchitectureModeAnimDuration
        ).SetEase(Ease.InOutSine);
    }

    /// <summary>
    /// スペースキーカーソルで既存の配置オブジェクトを選択して移動モードへ
    /// </summary>
    public void SelectExistingPlacedObject(GameObject placedObject, int dataIndex)
    {
        if (!CanOperateInActivityArea(placedObject)) return;
        // マルチプレイ: ゲストも掴んでよい（移動確定だけホストへ依頼する。ConfirmMovePlacedObject 参照）。
        // カジノ惑星では建築モードへ入れない。
        // 走査対象の ActivePlanetTransform は屋外ではホーム惑星なので、カジノ惑星から空へ向けた
        // レイでもホーム惑星の設置物を拾いうる（地形に当たらないと距離クランプが効かない）。
        if (IsBuildModeBlocked) return;

        if (placedObject == null) return;

        // ⚠️ 他プレイヤーが掴んでいる最中の物は掴ませない。割り込むと、掴み権を取れないまま
        //    実体だけドラッグできてしまい、確定した位置と、先に掴んでいた側がキャンセルで
        //    戻す位置が食い違ったまま誰にも訂正されない。
        if (IsPlacedObjectGrabbedByOtherPlayer(placedObject))
        {
            ShowTableSeatOccupiedNotice_BuildObjectBusy();
            return;
        }

        ClearBuildSnapAnchor(false);

        // 新規配置モード中なら一旦キャンセル
        if (m_BuildPreviewObject != null)
        {
            HideBuildOutline(m_BuildPreviewObject);
            Destroy(m_BuildPreviewObject);
            m_BuildPreviewObject = null;
        }

        if (m_SelectedGlobalIndex >= 0 && m_BuildIcons != null)
        {
            int slotIndex = m_SelectedGlobalIndex % ITEMS_PER_PAGE;
            if (slotIndex >= 0 && slotIndex < m_BuildIcons.Length)
                m_BuildIcons[slotIndex].SetSelected(false);
        }
        m_SelectedBuildObject = null;
        m_SelectedGlobalIndex = -1;

        m_MovingPlacedObject = placedObject;
        m_MovingPlacedObjectDataIndex = dataIndex;
        m_MovingPlacedObjectOriginalPosition = placedObject.transform.position;
        m_MovingPlacedObjectOriginalRotation = placedObject.transform.rotation;

        // ⚠️ 移動前の影響範囲はここでしか取れない。確定時に新位置から逆算すると、
        //    外接ボックスはワールド軸平行なので回転した分だけ中心と半径がずれる
        m_MovingPlacedObjectOriginalAreaRadius = 0f;
        if (ActivePlanetTransform != null &&
            ActivePlanetTransform.TryGetComponent<PlanetCtrl>(out var grabPlanetCtrl) &&
            grabPlanetCtrl.TryGetPathfinderObstacleArea(
                placedObject, out Vector3 grabAreaCenter, out float grabAreaRadius))
        {
            m_MovingPlacedObjectOriginalAreaCenter = grabAreaCenter;
            m_MovingPlacedObjectOriginalAreaRadius = grabAreaRadius;
        }

        m_IsMovingExistingObject = true;

        // ⚠️ 影響範囲の控えより後、かつ実体を動かし始めるより前に呼ぶこと。
        //    ここでコライダーを切るため、先に呼ぶと上の TryGetPathfinderObstacleArea が
        //    「位置＋半径1.5m」の代用値になる。
        BeginPlacedObjectGrabExclusion(placedObject);

        m_BuildPreviewRotationAngle = GetBuildPlacementYawOffset(placedObject, placedObject.transform.rotation, placedObject.transform.position);

        ShowBuildOutline(placedObject);
        AudioManager.Instance.PlaySE(SeType.MoveBuildObject);

        m_BuildPlacementStartedFrame = Time.frameCount;
        onBuildMode = true;
        if (m_Home_CameraMoveCtrl != null)
        {
            m_Home_CameraMoveCtrl.BuildModeActive = true;
            bool useGamepadPlacement = IsGamepadActive || !m_LastUiInputUsesPointer;
            m_Home_CameraMoveCtrl.BeginExistingObjectMovePlacement(useGamepadPlacement);
        }

        AnimatePlanetArchitectureMode(1f);

        UnityEvent cancelEvent = new UnityEvent();
        cancelEvent.AddListener(CancelBuildPlacement);
        ShowCancelPanel(cancelEvent).Forget();
    }

    // ---- コンテキストメニュー ----

    /// <summary>
    /// メニュー表示中に左クリック・ESCで非表示にする
    /// </summary>
    void HandleContextMenuDismiss()
    {
        if (!IsContextMenuVisible) return;

        // ESCキーで非表示
        if (WasCancelPressedThisFrame())
        {
            HideContextMenuAnimated();
            return;
        }

        // 左クリックでメニュー外をクリックした場合に非表示
        if (WasPointerInteractPressedThisFrame())
        {
            Vector2 mousePos = ReadUiScreenPosition();
            var pointerData = new PointerEventData(EventSystem.current) { position = mousePos };
            var results = new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(pointerData, results);

            bool clickedOnMenu = false;
            foreach (var result in results)
            {
                if (result.gameObject.transform == m_BuildContextMenu ||
                    result.gameObject.transform.IsChildOf(m_BuildContextMenu))
                {
                    clickedOnMenu = true;
                    break;
                }
            }

            if (!clickedOnMenu)
                HideContextMenuAnimated();
        }
    }

    /// <summary>
    /// カーソル下の設置物を決める。
    /// 判定そのものは <see cref="BuildObjectSelection"/> に一本化してある（デバッグ表示・可視化と同じ答えを返すため）。
    /// 右クリック時のみの処理なので、軸から外れた候補の間引き（lateralTolerance）は使わず全件走査する。
    /// </summary>
    bool TryFindBuildObjectUnderRayByJudgeBox(Ray ray, out GameObject placedObject, out PlacedObjectMarker marker)
    {
        placedObject = null;
        marker = null;

        PlanetCtrl planetCtrl = ResolvePlanetCtrl();
        if (planetCtrl == null) return false;

        Transform previewRoot = m_BuildPreviewObject != null ? m_BuildPreviewObject.transform : null;
        Transform movingRoot = m_MovingPlacedObject != null ? m_MovingPlacedObject.transform : null;

        if (!BuildObjectSelection.TryResolve(planetCtrl, ray, ActiveBuildTargetLayer, previewRoot, movingRoot,
                lateralTolerance: 0f, out BuildObjectSelection.Hit hit))
            return false;

        placedObject = hit.Object;
        placedObject.TryGetComponent<PlacedObjectMarker>(out marker);
        return true;
    }

#if UNITY_EDITOR || SPACECASINO_DEBUG
    /// <summary>
    /// デバッグ可視化用。右クリック選択と<b>まったく同じ条件</b>でカーソル下の設置物を解決する。
    /// ⚠️ 可視化側で条件（レイヤーマスク・カーソル位置の決め方）を組み直してはいけない。
    ///    ひとつでもずれると「強調表示された箱」と「実際に選ばれる物」が食い違い、
    ///    可視化が判定を説明できなくなる。
    /// </summary>
    /// ⚠️ ここが見ているのは「レイの下に何があるか」だけで、メニューを出してよい状況かどうか
    ///    （<see cref="ShouldBlockBuildContextMenuInput"/> や建築モード中かどうか）は見ていない。
    ///    建築モード中こそ判定を目で確かめたいので、意図的に外してある。
    /// <param name="lateralTolerance">
    /// レイの軸から外れた候補の間引き幅（m）。0 なら間引かない。
    /// 手で置いた判定ボックスはピボットから任意の距離に置けるので、可視化用途では 0 を渡すこと。
    /// </param>
    public bool TryResolveBuildSelectionForDebug(float lateralTolerance, out BuildObjectSelection.Hit hit)
    {
        hit = default;
        if (m_MainCamera == null) return false;

        PlanetCtrl planetCtrl = ResolvePlanetCtrl();
        if (planetCtrl == null) return false;

        bool useCursorPosition = Cursor.visible && m_LastUiInputUsesPointer;
        Vector2 screenPos = useCursorPosition ? ReadUiScreenPosition() : GetScreenCenter();
        if (useCursorPosition && IsPointerOverUi(screenPos)) return false;

        Transform previewRoot = m_BuildPreviewObject != null ? m_BuildPreviewObject.transform : null;
        Transform movingRoot = m_MovingPlacedObject != null ? m_MovingPlacedObject.transform : null;

        return BuildObjectSelection.TryResolve(planetCtrl, m_MainCamera.ScreenPointToRay(screenPos),
            ActiveBuildTargetLayer, previewRoot, movingRoot, lateralTolerance, out hit);
    }
#endif

    /// <summary>
    /// BuildObjectレイヤーのオブジェクト上で右クリックを検出してメニューを表示する
    /// </summary>
    void DetectRightClickOnPlacedObject()
    {
        if (!m_IsContextMenuEnabled) return;
        if (onBuildMode) return;
        if (ShouldBlockBuildContextMenuInput())
        {
            if (IsContextMenuVisible)
                HideContextMenuAnimated();

            return;
        }
        if (m_MainCamera == null) return;
        if (!WasContextMenuPressedThisFrame()) return;

        bool useCursorPosition = Cursor.visible && m_LastUiInputUsesPointer;
        Vector2 screenPos = useCursorPosition
            ? ReadUiScreenPosition()
            : GetScreenCenter();

        // UIの上では無視
        if (useCursorPosition && IsPointerOverUi(screenPos))
            return;

        Ray ray = m_MainCamera.ScreenPointToRay(screenPos);
        if (TryFindBuildObjectUnderRayByJudgeBox(ray, out GameObject hitObject, out PlacedObjectMarker marker))
        {
            if (marker == null) return;

            // 既に表示中なら閉じる
            if (IsContextMenuVisible)
                HideContextMenu();

            m_ContextMenuTargetObject = marker.gameObject;
            m_ContextMenuTargetDataIndex = marker.DataIndex;
            if (!useCursorPosition)
                m_Home_CameraMoveCtrl?.DisableCameraControlForContextMenu();

            ShowContextMenu(screenPos);
        }
        else
        {
            if (IsContextMenuVisible)
                HideContextMenuAnimated();
        }
    }

    /// <summary>
    /// 建築オブジェクトの右クリックメニューを出してはいけない状況かどうか。
    /// ⚠️ 1シーン運用ではホーム惑星の設置物が常に PlanetCtrl に登録されたまま残るので、
    ///    カジノ惑星・タイトル画面・俯瞰モードからでも判定ボックスにレイが当たる。
    ///    ここで止めないとメニューが出てしまい、「移動」からそのまま建築モードへ入れる。
    /// </summary>
    bool ShouldBlockBuildContextMenuInput()
    {
        return IsGameplayMenuUiActive
            || IsBuildModeBlocked      // カジノ惑星滞在中・惑星間移動中
            || IsTitleScreenActive     // タイトル画面（惑星を周回して眺めているだけの状態）
            || onOverviewMode;         // 俯瞰モード
    }

    /// <summary>
    /// コンテキストメニューを指定スクリーン座標に表示する
    /// </summary>
    void ShowContextMenu(Vector2 screenPos)
    {
        if (m_BuildContextMenu == null) return;
        AudioManager.Instance.PlaySE(SeType.DisplayBuildContextMenu);
        ApplyContextMenuHighlight(m_ContextMenuTargetObject);

        // CanvasGroupの取得または追加
        if (m_ContextMenuCanvasGroup == null)
        {
            m_ContextMenuCanvasGroup = m_BuildContextMenu.GetComponent<CanvasGroup>();
            if (m_ContextMenuCanvasGroup == null)
                m_ContextMenuCanvasGroup = m_BuildContextMenu.gameObject.AddComponent<CanvasGroup>();
        }

        // ボタンリスナー登録（重複防止）
        if (m_ContextMoveButton != null)
        {
            m_ContextMoveButton.onClick.RemoveAllListeners();
            m_ContextMoveButton.onClick.AddListener(OnContextMove);
        }
        if (m_ContextCollectButton != null)
        {
            m_ContextCollectButton.onClick.RemoveAllListeners();
            m_ContextCollectButton.onClick.AddListener(OnContextCollect);
        }
        if (m_ContextDeleteButton != null)
        {
            m_ContextDeleteButton.onClick.RemoveAllListeners();
            m_ContextDeleteButton.onClick.AddListener(OnContextDelete);
        }

        // ゲームパッドのフォーカス候補は interactable を見て決まるので、
        // このあとの FocusContextMenuDefaultTarget() より前に活殺を決めておくこと
        ApplyContextMenuButtonPermissions();

        m_BuildContextMenu.gameObject.SetActive(true);
        InvalidateNavigationTargetCache();
        Canvas canvas = m_BuildContextMenu.GetComponentInParent<Canvas>();
        Camera uiCam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? m_UICamera : null;

        // メニューサイズ
        float menuW = m_BuildContextMenu.rect.width;
        float menuH = m_BuildContextMenu.rect.height;

        // デフォルト：カーソルの右側・上端をカーソルの高さに合わせる
        float x = screenPos.x + m_ContextMenuOffset.x;
        float y = screenPos.y + m_ContextMenuOffset.y;

        // 右端クランプ
        if (x + menuW > Screen.width)
            x = screenPos.x - menuW;

        // 下端クランプ（メニュー上端 = カーソルy）→ メニューが画面下にはみ出すなら下端を合わせる
        if (y - menuH < 0f)
            y = menuH;
        if (y > Screen.height)
            y = Screen.height;

        // スクリーン座標→UIローカル座標
        RectTransform parentRect = m_BuildContextMenu.parent as RectTransform;
        if (parentRect != null &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, new Vector2(x, y), uiCam, out Vector2 localPoint))
        {
            m_BuildContextMenu.anchoredPosition = localPoint;
        }

        // アニメーション：小さく透明な状態から通常サイズ・不透明へ
        m_ContextMenuSequence?.Kill();
        m_BuildContextMenu.localScale = Vector3.one * 0.5f;
        m_ContextMenuCanvasGroup.alpha = 0f;

        m_ContextMenuSequence = DOTween.Sequence();
        m_ContextMenuSequence
            .Join(m_BuildContextMenu.DOScale(Vector3.one, m_ContextMenuAnimDuration).SetEase(Ease.OutBack))
            .Join(DOTween.To(() => m_ContextMenuCanvasGroup.alpha, v => m_ContextMenuCanvasGroup.alpha = v, 1f, m_ContextMenuAnimDuration));

        IsContextMenuVisible = true;
        InvalidateNavigationTargetCache();
        FocusContextMenuDefaultTarget();
    }

    /// <summary>
    /// コンテキストメニューの項目ごとの活殺を決める。
    /// ゲストは 移動＝全部可 ／ 回収＝自分が置いた物のみ ／ 破壊＝不可。
    /// ⚠️ ソロやホストへ戻ったときに false が残らないよう、必ず両方向へ代入すること。
    /// </summary>
    void ApplyContextMenuButtonPermissions()
    {
        bool isGuest = SpaceCasino.Network.MultiplayerSession.IsGuest;

        // 中に人がいる家は、誰であっても動かす・回収する・壊すのすべてができない
        bool occupiedHouse = IsOccupiedHouse(m_ContextMenuTargetObject);

        bool canCollect = (!isGuest || IsPlacedObjectOwnedByLocalPlayer(m_ContextMenuTargetObject))
                          && !occupiedHouse;

        SetContextMenuButtonEnabled(m_ContextMoveButton, !occupiedHouse);
        SetContextMenuButtonEnabled(m_ContextCollectButton, canCollect);
        SetContextMenuButtonEnabled(m_ContextDeleteButton, !isGuest && !occupiedHouse);
    }

    /// <summary>
    /// 押せないコンテキストメニュー項目の不透明度。
    /// Play Mode で実測して決めた値。0.35 だと背景まで透けてラベルが惑星に埋もれるので 0.50。
    /// </summary>
    const float CONTEXT_MENU_DISABLED_ALPHA = 0.5f;

    /// <summary>
    /// コンテキストメニュー1項目の活殺を設定する。
    /// ⚠️ Button の ColorTint は targetGraphic 1枚しか着色しない。
    ///    このメニューの targetGraphic はほぼ黒の背景 Image（0.083, 0.063, 0.040）なので、
    ///    無効色を掛けてもほとんど変化せず、枠と文字は子オブジェクトなので満輝度のまま残る。
    ///    つまり interactable だけでは「押せないのに押せそうに見える」。CanvasGroup で子ごと落とす。
    /// </summary>
    void SetContextMenuButtonEnabled(Button button, bool isEnabled)
    {
        if (button == null) return;

        button.interactable = isEnabled;

        if (!button.TryGetComponent<CanvasGroup>(out CanvasGroup canvasGroup))
            canvasGroup = button.gameObject.AddComponent<CanvasGroup>();

        canvasGroup.alpha = isEnabled ? 1f : CONTEXT_MENU_DISABLED_ALPHA;
    }

    /// <summary>
    /// その配置物をローカルプレイヤー自身が置いたか。
    /// 所有者はホストのメモリ上にしか無いので、ホストがゲームを終えると全てホストの物に戻る。
    /// </summary>
    bool IsPlacedObjectOwnedByLocalPlayer(GameObject placedObject)
    {
        if (placedObject == null) return false;
        if (!placedObject.TryGetComponent<PlacedObjectMarker>(out var marker)) return false;

        var sync = SpaceCasino.Network.PlanetNetworkSync.FindInScene(IsInsideHouse);
        return sync != null && sync.IsPlacedObjectOwnedByLocalPlayer(marker.UniqueId);
    }

    /// <summary>
    /// コンテキストメニューを即時非表示にする
    /// </summary>
    void HideContextMenu()
    {
        if (m_BuildContextMenu == null) return;
        ClearContextMenuNavigationSelection();
        RestoreContextMenuHighlight();
        m_ContextMenuSequence?.Kill();
        m_BuildContextMenu.gameObject.SetActive(false);
        m_BuildContextMenu.localScale = Vector3.one;
        if (m_ContextMenuCanvasGroup != null)
            m_ContextMenuCanvasGroup.alpha = 0f;
        IsContextMenuVisible = false;
        InvalidateNavigationTargetCache();
        m_ContextMenuTargetObject = null;
        m_ContextMenuTargetDataIndex = -1;
        RestoreGameplayCameraControlAfterModalUiClosed();
    }

    /// <summary>
    /// コンテキストメニューをアニメーションで非表示にする（表示の逆再生）
    /// </summary>
    void HideContextMenuAnimated()
    {
        if (m_BuildContextMenu == null) return;
        if (!IsContextMenuVisible) return;
        AudioManager.Instance.PlaySE(SeType.NonBuildContextMenu);
        ClearContextMenuNavigationSelection();
        RestoreContextMenuHighlight();
        IsContextMenuVisible = false;
        InvalidateNavigationTargetCache();
        m_ContextMenuTargetObject = null;
        m_ContextMenuTargetDataIndex = -1;
        RestoreGameplayCameraControlAfterModalUiClosed();

        m_ContextMenuSequence?.Kill();
        m_ContextMenuSequence = DOTween.Sequence();
        m_ContextMenuSequence
            .Join(m_BuildContextMenu.DOScale(Vector3.one * 0.5f, m_ContextMenuAnimDuration).SetEase(Ease.InBack))
            .Join(DOTween.To(() => m_ContextMenuCanvasGroup.alpha, v => m_ContextMenuCanvasGroup.alpha = v, 0f, m_ContextMenuAnimDuration))
            .OnComplete(() =>
            {
                if (m_BuildContextMenu != null)
                {
                    m_BuildContextMenu.gameObject.SetActive(false);
                    m_BuildContextMenu.localScale = Vector3.one;
                    InvalidateNavigationTargetCache();
                }
            });
    }

    /// <summary>
    /// 右クリックで選択中の建築オブジェクトを建築モード用ホログラムに差し替える
    /// </summary>
    void ApplyContextMenuHighlight(GameObject target)
    {
        RestoreContextMenuHighlight();
        if (target == null) return;

        m_ContextMenuHighlightedObject = target;

        // 選択中は必ず建築モード用ホログラムへ差し替える（BRG から外さないと画面に出ない）
        ShowBuildOutline(target);
    }

    /// <summary>
    /// 選択状態を解除し、元のマテリアルと BRG 描画に戻す
    /// </summary>
    void RestoreContextMenuHighlight()
    {
        if (m_ContextMenuHighlightedObject == null)
        {
            return;
        }

        HideBuildOutline(m_ContextMenuHighlightedObject);
        m_ContextMenuHighlightedObject = null;
    }

    void OnContextMove()
    {
        if (!CanOperateInActivityArea(m_ContextMenuTargetObject)) { HideContextMenu(); return; }
        // 開いたまま状況が変わった場合の保険。ボタンのクリックは Update を通らないため、
        // 表示側のガードだけでは「メニューを開いたまま出発」した先で押せてしまう
        if (ShouldBlockBuildContextMenuInput())
        {
            HideContextMenu();
            return;
        }

        // ⚠️ 中に人がいる家は動かせない。表示側でも伏せているが、メニューを開いたまま
        //    誰かが家へ入った場合に備えてここでも見る（確定の直前でも ConfirmMovePlacedObject が見る）。
        if (IsOccupiedHouse(m_ContextMenuTargetObject))
        {
            HideContextMenu();
            ShowHouseOccupiedNotice();
            return;
        }

        GameObject target = m_ContextMenuTargetObject;
        int dataIndex = m_ContextMenuTargetDataIndex;
        HideContextMenu();
        if (target == null) return;
        SelectExistingPlacedObject(target, dataIndex);
    }

    /// <summary>
    /// コンテキストメニュー「回収」：インベントリの最初の空スロットに戻す
    /// </summary>
    void OnContextCollect()
    {
        if (!CanOperateInActivityArea(m_ContextMenuTargetObject)) { HideContextMenu(); return; }
        // 開いたまま状況が変わった場合の保険（OnContextMove と同じ理由）
        if (ShouldBlockBuildContextMenuInput())
        {
            HideContextMenu();
            return;
        }

        // ⚠️ 中に人がいる家は回収できない。表示側でも伏せているが、メニューを開いたまま
        //    誰かが家へ入った場合に備えてここでも見る。
        if (IsOccupiedHouse(m_ContextMenuTargetObject))
        {
            HideContextMenu();
            ShowHouseOccupiedNotice();
            return;
        }

        GameObject target = m_ContextMenuTargetObject;
        int dataIndex = m_ContextMenuTargetDataIndex;
        HideContextMenu();
        if (target == null) return;

        // 回収先のインベントリデータを取得
        BuildObjectData buildData = SaveManager.Instance?.GetBuildDataByDataIndex(dataIndex);

        // インベントリが満杯（上限40）の場合は回収不可。配置物はそのまま惑星に残す
        if (BOInventory == null || buildData == null || !BOInventory.HasFreeSpace)
        {
            AudioManager.Instance.PlaySE(SeType.GetFailure);
            Debug.Log("インベントリがいっぱいで回収できません");
            return;
        }

        // マルチプレイ: ゲストはホスト権威で回収する（自分が置いた物だけホストが通す）
        if (SpaceCasino.Network.MultiplayerSession.IsGuest)
        {
            GuestRequestCollectPlacedObject(target, buildData).Forget();
            return;
        }

        // PlanetCtrlから登録解除
        PlanetCtrl planetCtrl = ActivePlanetTransform != null ? ActivePlanetTransform.GetComponent<PlanetCtrl>() : null;
        planetCtrl?.UnregisterPlacedObject(target);

        // インベントリの空きスロットにデータを戻す（上限を尊重）
        BOInventory.TryAdd(buildData);
        RefreshInventory();
        OnInventoryChanged?.Invoke();

        AudioManager.Instance.PlaySE(SeType.CollectionBuildObj);
        Destroy(target);
        // ⚠️ MarkDirty を先に立てること（ConfirmMovePlacedObject と同じ理由）
        SaveManager.Instance?.MarkDirty();
        SaveManager.Instance?.SaveImmediateAsync().Forget();
        NpcSpawnManager.Instance?.EvaluateAllNpcs();
    }

    /// <summary>
    /// ゲストの回収確定。実体の破棄はホストの RpcRemovePlacedObject 経由で全員に届くので、
    /// ここではホスト惑星専用枠へ戻す処理だけを行う。
    /// 専用枠の保存は退出時の FinalizeGuestSessionInventory が担当する（ゲストはフルセーブしない）。
    /// </summary>
    async UniTaskVoid GuestRequestCollectPlacedObject(GameObject target, BuildObjectData buildData)
    {
        if (target == null || !target.TryGetComponent<PlacedObjectMarker>(out var marker)) return;

        // ⚠️ 枠の確保は要求を出す前に済ませること。応答を待つ間にショップ購入や
        //    別オブジェクトの回収で埋まると、惑星から消えたのに手元にも残らない。
        // ⚠️ 併せて BOInventory の参照をここで退避する。退出処理（FinalizeGuestSessionInventory）が
        //    await をまたいで自分の惑星の枠へ差し替えるため、後で読み直すと
        //    ホスト惑星の物が自分のインベントリに増える（複製）。
        BuildObjectInventory hostFrame = BOInventory;
        int reservedSlot = TryReserveInventorySlot(hostFrame, buildData);
        if (reservedSlot < 0)
        {
            AudioManager.Instance.PlaySE(SeType.GetFailure);
            Debug.Log("インベントリがいっぱいで回収できません");
            return;
        }

        RefreshInventory();
        OnInventoryChanged?.Invoke();

        var sync = SpaceCasino.Network.PlanetNetworkSync.FindInScene(IsInsideHouse);
        SpaceCasino.Network.GuestRequestResult result = sync != null
            ? await sync.RequestGuestCollectAsync(marker.UniqueId)
            : SpaceCasino.Network.GuestRequestResult.Rejected;

        if (result == SpaceCasino.Network.GuestRequestResult.Approved)
        {
            CommitInventoryReservation(hostFrame, reservedSlot, buildData);
            if (this == null) return;

            AudioManager.Instance.PlaySE(SeType.CollectionBuildObj);
            return;
        }

        // 拒否・結果不明のどちらでも確保を取り消す。
        // ⚠️ 結果不明は「ホストが回収し終えたのに応答だけ届かなかった」可能性を含むが、
        //    その曖昧さで手元に残すと、惑星にも実体が残ったままの複製になりうる。
        //    複製は無限増殖に繋がり消失は1個で済むので、曖昧なときは消失側を選ぶ。
        ReleaseInventorySlot(hostFrame, reservedSlot, buildData);
        if (this == null) return;

        RefreshInventory();
        OnInventoryChanged?.Invoke();
        AudioManager.Instance.PlaySE(SeType.GetFailure);
    }

    // ---- 回収の応答待ち中に確保しているインベントリスロット ----

    /// <summary>回収の応答を待っている間だけ押さえているスロット1件。</summary>
    readonly struct PendingCollectReservation
    {
        public readonly BuildObjectInventory Inventory;
        public readonly BuildObjectData Data;
        public readonly int SlotIndex;

        public PendingCollectReservation(BuildObjectInventory inventory, BuildObjectData data, int slotIndex)
        {
            Inventory = inventory;
            Data = data;
            SlotIndex = slotIndex;
        }
    }

    readonly List<PendingCollectReservation> m_PendingCollectReservations = new List<PendingCollectReservation>();

    /// <summary>
    /// ホストの応答を待っている設置要求の件数。
    /// ⚠️ 設置は要求を送る前に手持ちを1個減らす。拒否されたら戻すので、その戻し先を
    ///    この件数だけ空けておく必要がある。数えずにいると、応答を待つ間の回収が
    ///    空いた枠を埋めてしまい、拒否が返ってもプレイヤーの持ち物を返せない。
    /// </summary>
    int m_PendingPlaceRestoreCount;

    /// <summary>
    /// 空きスロットを1つ確保してアイテムを入れ、そのスロット番号を返す（確保できなければ -1）。
    /// <see cref="BuildObjectInventory.TryAdd"/> と同じ規則で埋めるが、
    /// 後から取り消せるように位置を控えて返す点だけが違う。
    /// </summary>
    int TryReserveInventorySlot(BuildObjectInventory inventory, BuildObjectData data)
    {
        if (inventory == null || data == null) return -1;

        // ⚠️ 応答待ちの設置要求がある間は、その件数ぶんの空きを残すこと。ここで最後の空きまで
        //    取ってしまうと、ホストが設置を拒否したときに戻す先が無くなり、プレイヤーが
        //    確かに持っていた物が消える。回収を1件断る方がはるかに軽い（断り方は既存の
        //    「インベントリがいっぱいで回収できません」がそのまま使われる）。
        //    m_PendingPlaceRestoreCount が 0 のときは、これまでどおり HasFreeSpace と同じ判定になる。
        if (inventory.FreeSlotCount <= m_PendingPlaceRestoreCount) return -1;

        int slotIndex = -1;
        for (int i = 0; i < inventory.BuildObjList.Count; i++)
        {
            if (inventory.BuildObjList[i] != null) continue;

            inventory.BuildObjList[i] = data;
            slotIndex = i;
            break;
        }

        if (slotIndex < 0)
        {
            inventory.BuildObjList.Add(data);
            slotIndex = inventory.BuildObjList.Count - 1;
        }

        inventory.InvalidateLookup();
        m_PendingCollectReservations.Add(new PendingCollectReservation(inventory, data, slotIndex));
        return slotIndex;
    }

    /// <summary>確保を取り消し、入れたアイテムを1個取り除く。既に解放済みなら何もしない。</summary>
    void ReleaseInventorySlot(BuildObjectInventory inventory, int slotIndex, BuildObjectData data)
    {
        if (!TryConsumeReservation(inventory, slotIndex, data)) return;
        RemoveOneFromInventory(inventory, slotIndex, data);
    }

    /// <summary>確保を確定させる（中身はそのまま残す）。</summary>
    void CommitInventoryReservation(BuildObjectInventory inventory, int slotIndex, BuildObjectData data)
    {
        TryConsumeReservation(inventory, slotIndex, data);
    }

    /// <summary>控えていた確保を1件取り出す。既に無ければ false。</summary>
    bool TryConsumeReservation(BuildObjectInventory inventory, int slotIndex, BuildObjectData data)
    {
        for (int i = 0; i < m_PendingCollectReservations.Count; i++)
        {
            PendingCollectReservation reservation = m_PendingCollectReservations[i];
            if (reservation.Inventory != inventory ||
                reservation.SlotIndex != slotIndex ||
                reservation.Data != data)
            {
                continue;
            }

            m_PendingCollectReservations.RemoveAt(i);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 応答待ちのまま残っている確保を全て取り消す。
    /// ⚠️ ホスト惑星専用枠を保存する前に必ず呼ぶこと。確保したまま保存すると、
    ///    ホストの惑星に実体が残っているのに手元にもアイテムが残る（複製）。
    ///    応答が返らないまま退出した場合は消失側に倒す、という判断基準に合わせてある。
    /// ⚠️ セッション中に外から呼ぶとアイテムが無言で消えるので public にしないこと
    ///    （呼び出し元は同じ partial class の FinalizeGuestSessionInventory だけ）。
    /// </summary>
    void ReleaseAllPendingCollectReservations()
    {
        for (int i = 0; i < m_PendingCollectReservations.Count; i++)
        {
            PendingCollectReservation reservation = m_PendingCollectReservations[i];
            RemoveOneFromInventory(reservation.Inventory, reservation.SlotIndex, reservation.Data);
        }

        m_PendingCollectReservations.Clear();
    }

    /// <summary>
    /// インベントリから指定アイテムを1個だけ取り除く。
    /// <paramref name="preferredSlotIndex"/> を優先し、そこが入れ替わっていれば同じアイテムを探す
    /// （応答待ちの間にプレイヤーがスロットを並べ替えられるため）。
    /// BuildObjectData は共有 ScriptableObject なので、同型はどれを消しても結果は同じになる。
    /// </summary>
    void RemoveOneFromInventory(BuildObjectInventory inventory, int preferredSlotIndex, BuildObjectData data)
    {
        if (inventory == null || data == null) return;

        List<BuildObjectData> slots = inventory.BuildObjList;
        if (preferredSlotIndex >= 0 && preferredSlotIndex < slots.Count && slots[preferredSlotIndex] == data)
        {
            slots[preferredSlotIndex] = null;
            inventory.InvalidateLookup();
            return;
        }

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i] != data) continue;

            slots[i] = null;
            inventory.InvalidateLookup();
            return;
        }
    }

    /// <summary>
    /// コンテキストメニュー「破壊」：オブジェクトを削除
    /// </summary>
    void OnContextDelete()
    {
        if (!CanOperateInActivityArea(m_ContextMenuTargetObject)) { HideContextMenu(); return; }
        // 開いたまま状況が変わった場合の保険（OnContextMove と同じ理由）
        if (ShouldBlockBuildContextMenuInput())
        {
            HideContextMenu();
            return;
        }

        // ⚠️ 中に人がいる家は壊せない。表示側でも伏せているが、メニューを開いたまま
        //    誰かが家へ入った場合に備えてここでも見る。
        if (IsOccupiedHouse(m_ContextMenuTargetObject))
        {
            HideContextMenu();
            ShowHouseOccupiedNotice();
            return;
        }

        // マルチプレイ: ゲストはホストの配置物を破壊できない
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return;

        GameObject target = m_ContextMenuTargetObject;
        HideContextMenu();
        if (target == null) return;

        PlanetCtrl planetCtrl = ActivePlanetTransform != null ? ActivePlanetTransform.GetComponent<PlanetCtrl>() : null;
        planetCtrl?.UnregisterPlacedObject(target);

        AudioManager.Instance.PlaySE(SeType.DeleteBuildObj);
        Destroy(target);
        // ⚠️ MarkDirty を先に立てること（ConfirmMovePlacedObject と同じ理由）
        SaveManager.Instance?.MarkDirty();
        SaveManager.Instance?.SaveImmediateAsync().Forget();
        NpcSpawnManager.Instance?.EvaluateAllNpcs();
    }

    // ---- コンテキストメニューここまで ----

    void InitBuildInventory()
    {
        if (m_BuildGroup.BackIconParent == null || m_BuildGroup.BackIconPrefab == null || m_BuildGroup.ObjectIconPrefab == null)
            return;

        if (BOInventory == null || BOInventory.BuildObjList == null)
            return;

        ClearInventory();

        int totalItems = BOInventory.BuildObjList.Count;
        m_TotalPages = Mathf.CeilToInt((float)totalItems / ITEMS_PER_PAGE);
        if (m_TotalPages == 0) m_TotalPages = 1;
        m_CurrentPage = 0;

        m_BackIconSlots = new RectTransform[ITEMS_PER_PAGE];
        m_BuildIcons = new BuildIconCtrl[ITEMS_PER_PAGE];

        for (int i = 0; i < ITEMS_PER_PAGE; i++)
        {
            RectTransform backIcon = Instantiate(m_BuildGroup.BackIconPrefab, m_BuildGroup.BackIconParent);
            backIcon.name = $"{backIcon.name} ({i})";
            backIcon.gameObject.SetActive(true);
            m_BackIconSlots[i] = backIcon;

            BuildIconCtrl objectIcon = Instantiate(m_BuildGroup.ObjectIconPrefab, backIcon);
            objectIcon.name = $"{objectIcon.name} ({i})";
            objectIcon.gameObject.SetActive(true);
            objectIcon.SlotIndex = i;
            objectIcon.ParentSlot = backIcon;
            objectIcon.UICanvas = this;
            Material objectMat = objectIcon.IconImg.material;
            objectIcon.IconImg.material = Instantiate(objectMat);
            m_BuildIcons[i] = objectIcon;
        }

        if (m_BuildGroup.UpButton != null)
        {
            m_BuildGroup.UpButton.onClick.RemoveAllListeners();
            m_BuildGroup.UpButton.onClick.AddListener(() => ChangePage(-1).Forget());
            m_OriginalUpButtonColor = m_BuildGroup.UpButton.TryGetComponent<Image>(out var upImg)
                ? upImg.color : Color.white;
        }

        if (m_BuildGroup.DownButton != null)
        {
            m_BuildGroup.DownButton.onClick.RemoveAllListeners();
            m_BuildGroup.DownButton.onClick.AddListener(() => ChangePage(1).Forget());
            m_OriginalDownButtonColor = m_BuildGroup.DownButton.TryGetComponent<Image>(out var downImg)
                ? downImg.color : Color.white;
        }

        if (m_BuildGroup.DetailPlaceButton != null)
        {
            m_BuildGroup.DetailPlaceButton.onClick.RemoveAllListeners();
            m_BuildGroup.DetailPlaceButton.onClick.AddListener(BeginBuildPlacementFromSelection);
        }

        // 開いた時点では未選択（説明ペインはプレースホルダから始める）
        ShowBuildDetailPlaceholder();

        if (m_BuildGroup.InventorySortButton != null)
        {
            m_BuildGroup.InventorySortButton.onClick.RemoveAllListeners();
            m_BuildGroup.InventorySortButton.onClick.AddListener(OnSortInventory);
        }

        if (m_BuildGroup.CursorTrackingIcon != null)
        {
            m_BuildGroup.CursorTrackingIcon.gameObject.SetActive(false);
        }

        RefreshInventory();
    }

    void ClearInventory()
    {
        if (m_BackIconSlots != null)
        {
            foreach (var slot in m_BackIconSlots)
            {
                if (slot != null)
                    Destroy(slot.gameObject);
            }
        }
        m_BackIconSlots = null;
        m_BuildIcons = null;
    }

    public void RefreshInventory()
    {
        if (m_BuildIcons == null || BOInventory == null) return;

        int startIndex = m_CurrentPage * ITEMS_PER_PAGE;

        for (int i = 0; i < ITEMS_PER_PAGE; i++)
        {
            int globalIndex = startIndex + i;

            BuildObjectData slotData = globalIndex < BOInventory.BuildObjList.Count
                ? BOInventory.BuildObjList[globalIndex]
                : null;
            m_BuildIcons[i].SetBuildObjectData(slotData);

            // グローバルインデックスベースで選択状態を判定
            if (m_SelectedGlobalIndex >= 0 && globalIndex == m_SelectedGlobalIndex)
            {
                m_BuildIcons[i].SetSelected(true);
            }
            else
            {
                m_BuildIcons[i].SetSelected(false);
            }

            // 透明度設定（ドラッグ中のアイコンは半透明を維持、その他は不透明）。
            // 屋内では、屋内に置けないものを薄く見せて押しても置けないことを伝える。
            // ⚠️ 表示から外して詰めてはいけない。スロット番号（globalIndex）は
            //    並べ替え・ドラッグ・セーブの索引そのもので、詰めると全部ずれる。
            if (m_BuildIcons[i].IconImg != null)
            {
                Color iconColor = m_BuildIcons[i].IconImg.color;
                if (globalIndex == m_DraggingFromGlobalIndex)
                    iconColor.a = m_IconDragAlpha;  // 半透明を維持
                else if (slotData != null && !IsBuildObjectPlaceableHere(slotData))
                    iconColor.a = m_IconIndoorBlockedAlpha;
                else
                    iconColor.a = 1f;
                m_BuildIcons[i].IconImg.color = iconColor;
            }
        }

        UpdatePageDisplay();
    }

    public void ChangePage_Event(int direction)
    {
        ChangePage(direction).Forget();
    }

    public async UniTaskVoid ChangePage(int direction)
    {
        if (m_IsPageSwitching || m_BuildGroup.BackIconParent == null) return;

        int newPage = m_CurrentPage + direction;
        if (newPage < 0 || newPage >= m_TotalPages) return;

        m_IsPageSwitching = true;

        float moveDistance = m_BuildGroup.BackIconParent.rect.height;
        Vector2 startPos = m_BuildGroup.BackIconParent.anchoredPosition;
        Vector2 targetPos = startPos + new Vector2(0, moveDistance * direction);  // 符号を反転

        await m_BuildGroup.BackIconParent.DOAnchorPos(targetPos, m_PageSwitchDuration)
            .SetEase(m_PageSwitchEase)
            .ToUniTask();

        m_CurrentPage = newPage;
        RefreshInventory();

        m_BuildGroup.BackIconParent.anchoredPosition = startPos + new Vector2(0, -moveDistance * direction);  // 符号を反転

        await m_BuildGroup.BackIconParent.DOAnchorPos(startPos, m_PageSwitchDuration)
            .SetEase(m_PageSwitchEase)
            .ToUniTask();

        m_IsPageSwitching = false;
    }

    void UpdatePageDisplay()
    {
        if (m_BuildGroup.PageCountTMP != null)
        {
            m_BuildGroup.PageCountTMP.text = $"{m_CurrentPage + 1}/{m_TotalPages}";
        }

        if (m_BuildGroup.UpButton != null)
        {
            if (m_BuildGroup.UpButton.TryGetComponent<Image>(out var upButtonImg))
                upButtonImg.color = m_CurrentPage > 0 ? m_OriginalUpButtonColor : m_DisabledButtonColor;
            m_BuildGroup.UpButton.interactable = m_CurrentPage > 0;
        }

        if (m_BuildGroup.DownButton != null)
        {
            if (m_BuildGroup.DownButton.TryGetComponent<Image>(out var downButtonImg))
                downButtonImg.color = m_CurrentPage < m_TotalPages - 1 ? m_OriginalDownButtonColor : m_DisabledButtonColor;
            m_BuildGroup.DownButton.interactable = m_CurrentPage < m_TotalPages - 1;
        }
    }

    public void OnSortInventory()
    {
        if (BOInventory == null || BOInventory.BuildObjList == null) return;

        // ソート前に選択されたアイテムを保存
        BuildObjectData selectedData = m_SelectedBuildObject;

        BOInventory.BuildObjList.Sort((a, b) =>
        {
            if (a == null && b == null) return 0;   // 両方nullなら同じ扱い
            if (a == null) return 1;                // aがnullなら最後に
            if (b == null) return -1;               // bがnullなら最後に
            return a.DataIndex.CompareTo(b.DataIndex);
        });

        // ソート後、選択されたアイテムの新しいインデックスを検索
        if (selectedData != null)
        {
            m_SelectedGlobalIndex = -1;
            for (int i = 0; i < BOInventory.BuildObjList.Count; i++)
            {
                if (BOInventory.BuildObjList[i] == selectedData)
                {
                    m_SelectedGlobalIndex = i;
                    break;
                }
            }
        }

        RefreshInventory();

        if (SaveManager.Instance != null)
        {
            SaveManager.Instance.MarkDirty();
        }
    }

    public void OnIconSelected(BuildIconCtrl icon)
    {
        if (icon == null) return;

        BuildObjectData data = icon.GetBuildObjectData();
        if (data != null)
        {
            ClearBuildSnapAnchor(false);

            // 移動中の既存オブジェクトがある場合はキャンセルして新規配置を優先
            if (m_IsMovingExistingObject)
            {
                if (m_MovingPlacedObject != null)
                {
                    // ⚠️ HideBuildOutline は BRG へ描画を返し、その時点の行列を焼く。
                    //    必ず Transform を元に戻してから呼ぶこと。
                    m_MovingPlacedObject.transform.position = m_MovingPlacedObjectOriginalPosition;
                    m_MovingPlacedObject.transform.rotation = m_MovingPlacedObjectOriginalRotation;
                    HideBuildOutline(m_MovingPlacedObject);
                }

                // ⚠️ 実体が他プレイヤーの回収・破壊で消えていてもフラグは必ず落とす。
                //    残すと以後の新規配置が全て無視される（CancelBuildPlacement と同じ理由）。
                EndPlacedObjectGrabExclusion();
                m_MovingPlacedObject = null;
                m_MovingPlacedObjectDataIndex = -1;
                m_IsMovingExistingObject = false;
            }

            // 古い選択を解除
            if (m_SelectedGlobalIndex >= 0)
            {
                int oldPage = m_SelectedGlobalIndex / ITEMS_PER_PAGE;
                int oldSlotIndex = m_SelectedGlobalIndex % ITEMS_PER_PAGE;

                if (oldPage == m_CurrentPage && m_BuildIcons != null && oldSlotIndex < m_BuildIcons.Length)
                {
                    m_BuildIcons[oldSlotIndex].SetSelected(false);
                }
            }

            // 新しい選択を設定
            m_SelectedBuildObject = data;
            m_SelectedGlobalIndex = m_CurrentPage * ITEMS_PER_PAGE + icon.SlotIndex;
            icon.SetSelected(true);

            AudioManager.Instance.PlaySE(SeType.ButtonClick);
            ApplyBuildDetailPane(data);
        }
        else
        {
            // 選択解除
            ClearBuildSnapAnchor(false);
            m_SelectedBuildObject = null;
            m_SelectedGlobalIndex = -1;
            ShowBuildDetailPlaceholder();
        }
    }

    public void BeginBuildPlacementFromSelection()
    {
        // カジノ惑星では建築モードへ入れない
        if (IsBuildModeBlocked) return;

        BuildObjectData data = m_SelectedBuildObject;
        if (data == null) return;

        // ⚠️ 選択番号の指す枠に、その物がまだ入っているかを必ず確かめること。
        //    並べ替え・入れ替え・マルチプレイの設置確定で番号だけがずれる経路があり、
        //    アイコンの選択表示は番号だけで決まるので見た目では気づけない。
        //    死んだ選択のまま設置を始めると、手持ちが減らないまま同じ物を何個でも建てられる。
        if (!IsInventorySlotHolding(BOInventory, m_SelectedGlobalIndex, data))
        {
            ClearBuildSnapAnchor(false);
            m_SelectedBuildObject = null;
            m_SelectedGlobalIndex = -1;
            RefreshInventory();
            ShowBuildDetailPlaceholder();
            return;
        }

        // 屋内では屋内向きのものしか置けない
        if (!IsBuildObjectPlaceableHere(data))
        {
            ShowNotPlaceableHereNotice();
            return;
        }

        // 既存プレビューを破棄
        if (m_BuildPreviewObject != null)
        {
            HideBuildOutline(m_BuildPreviewObject);
            Destroy(m_BuildPreviewObject);
            m_BuildPreviewObject = null;
        }

        // プレビューオブジェクトを生成（非表示位置に）
        GameObject prefab = data.BuildObjPrefab != null ? data.BuildObjPrefab : m_SampleBuildObject;
        if (prefab != null)
        {
            m_BuildPreviewObject = Instantiate(prefab, new Vector3(0f, -9999f, 0f), Quaternion.identity, ActivePlanetTransform);
            ShowBuildOutline(m_BuildPreviewObject);
            AudioManager.Instance.PlaySE(SeType.MoveBuildObject);
            // プレビューがダートデカールを含む場合に即時反映させる
            ProceduralDirtDecalRegistry.MarkStructureDirty();
        }

        m_BuildPreviewRotationAngle = 0f;

        // 建築モード開始
        m_BuildPlacementStartedFrame = Time.frameCount;
        onBuildMode = true;
        if (m_Home_CameraMoveCtrl != null)
            m_Home_CameraMoveCtrl.BuildModeActive = true;

        AnimatePlanetArchitectureMode(1f);

        // キャンセルパネルを表示
        UnityEvent cancelEvent = new UnityEvent();
        cancelEvent.AddListener(CancelBuildPlacement);
        ShowCancelPanel(cancelEvent).Forget();

        CloseBuildDialogue();
    }

    void ApplyBuildDetailPane(BuildObjectData data)
    {
        if (data == null)
        {
            ShowBuildDetailPlaceholder();
            return;
        }

        var font = m_FontSettings?.GetFont(m_CurrentLanguage);
        if (m_BuildGroup.DetailNameTMP != null)
        {
            m_BuildGroup.DetailNameTMP.text = data.BuildObjNameText != null
                ? data.BuildObjNameText.GetText(m_CurrentLanguage) : string.Empty;
            if (font != null) m_BuildGroup.DetailNameTMP.font = font;
        }

        if (m_BuildGroup.DetailDescriptionTMP != null)
        {
            TextMeshProUGUI description = m_BuildGroup.DetailDescriptionTMP;
            if (font != null) description.font = font;
            string rawDescription = data.BuildObjDescriptionText != null
                ? data.BuildObjDescriptionText.GetText(m_CurrentLanguage) : string.Empty;
            float availableWidth = description.rectTransform.rect.width - description.margin.x - description.margin.z;
            description.text = NpcDialogueLineBreaker.BalanceTwoLines(
                rawDescription,
                availableWidth,
                value => description.GetPreferredValues(value, Mathf.Infinity, Mathf.Infinity).x);
        }

        int haveCount = CountOwnedBuildObjects(data);
        if (m_BuildGroup.DetailCountTMP != null)
            m_BuildGroup.DetailCountTMP.text = haveCount.ToString();

        if (m_BuildGroup.DetailPlaceButton != null)
            m_BuildGroup.DetailPlaceButton.interactable = haveCount > 0;
    }

    int CountOwnedBuildObjects(BuildObjectData data)
    {
        if (data == null || BOInventory?.BuildObjList == null) return 0;

        int count = 0;
        var list = BOInventory.BuildObjList;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] != null && list[i].DataIndex == data.DataIndex)
                count++;
        }

        return count;
    }

    void ShowBuildDetailPlaceholder()
    {
        if (m_BuildGroup.DetailNameTMP != null)
            m_BuildGroup.DetailNameTMP.text = string.Empty;

        if (m_BuildGroup.DetailDescriptionTMP != null)
            m_BuildGroup.DetailDescriptionTMP.text = GetLocalizedCasinoText(m_BuildSelectPromptText, "建築物を選択してください");

        if (m_BuildGroup.DetailCountTMP != null)
            m_BuildGroup.DetailCountTMP.text = string.Empty;

        if (m_BuildGroup.DetailPlaceButton != null)
            m_BuildGroup.DetailPlaceButton.interactable = false;
    }

    public void SelectInventoryItemByGlobalIndex(int globalIndex)
    {
        if (BOInventory == null || BOInventory.BuildObjList == null || m_BuildIcons == null) return;
        if (globalIndex < 0 || globalIndex >= BOInventory.BuildObjList.Count) return;
        if (BOInventory.BuildObjList[globalIndex] == null) return;

        int targetPage = globalIndex / ITEMS_PER_PAGE;
        int slotIndex = globalIndex % ITEMS_PER_PAGE;

        if (targetPage != m_CurrentPage)
        {
            m_CurrentPage = Mathf.Clamp(targetPage, 0, m_TotalPages - 1);
            RefreshInventory();
        }

        if (slotIndex >= 0 && slotIndex < m_BuildIcons.Length && m_BuildIcons[slotIndex] != null)
            OnIconSelected(m_BuildIcons[slotIndex]);
    }

    public void StartBuildModeWithData(BuildObjectData data)
    {
        // カジノ惑星では建築モードへ入れない
        if (IsBuildModeBlocked) return;
        if (data == null || BOInventory == null || BOInventory.BuildObjList == null) return;

        int globalIndex = -1;
        for (int i = 0; i < BOInventory.BuildObjList.Count; i++)
        {
            if (BOInventory.BuildObjList[i] != null &&
                BOInventory.BuildObjList[i].DataIndex == data.DataIndex)
            {
                globalIndex = i;
                break;
            }
        }
        if (globalIndex < 0) return;

        BuildObjectData selectedData = BOInventory.BuildObjList[globalIndex];

        // 屋内では屋内向きのものしか置けない
        if (!IsBuildObjectPlaceableHere(selectedData))
        {
            ShowNotPlaceableHereNotice();
            return;
        }

        ClearBuildSnapAnchor(false);

        if (m_IsMovingExistingObject)
        {
            if (m_MovingPlacedObject != null)
            {
                // ⚠️ HideBuildOutline は BRG へ描画を返し、その時点の行列を焼く。
                //    必ず Transform を元に戻してから呼ぶこと。
                m_MovingPlacedObject.transform.position = m_MovingPlacedObjectOriginalPosition;
                m_MovingPlacedObject.transform.rotation = m_MovingPlacedObjectOriginalRotation;
                HideBuildOutline(m_MovingPlacedObject);
            }

            // ⚠️ 実体が他プレイヤーの回収・破壊で消えていてもフラグは必ず落とす。
            //    残すと以後の新規配置が全て無視される（CancelBuildPlacement と同じ理由）。
            EndPlacedObjectGrabExclusion();
            m_MovingPlacedObject = null;
            m_MovingPlacedObjectDataIndex = -1;
            m_IsMovingExistingObject = false;
        }

        if (m_SelectedGlobalIndex >= 0)
        {
            int oldPage = m_SelectedGlobalIndex / ITEMS_PER_PAGE;
            int oldSlotIndex = m_SelectedGlobalIndex % ITEMS_PER_PAGE;

            if (oldPage == m_CurrentPage && m_BuildIcons != null && oldSlotIndex < m_BuildIcons.Length)
                m_BuildIcons[oldSlotIndex].SetSelected(false);
        }

        if (m_BuildPreviewObject != null)
        {
            HideBuildOutline(m_BuildPreviewObject);
            Destroy(m_BuildPreviewObject);
            m_BuildPreviewObject = null;
        }

        m_SelectedBuildObject = selectedData;
        m_SelectedGlobalIndex = globalIndex;

        int targetPage = globalIndex / ITEMS_PER_PAGE;
        int slotIndex = globalIndex % ITEMS_PER_PAGE;
        if (targetPage != m_CurrentPage)
        {
            m_CurrentPage = Mathf.Clamp(targetPage, 0, m_TotalPages - 1);
            RefreshInventory();
        }

        if (m_BuildIcons != null && slotIndex >= 0 && slotIndex < m_BuildIcons.Length && m_BuildIcons[slotIndex] != null)
            m_BuildIcons[slotIndex].SetSelected(true);

        GameObject prefab = selectedData.BuildObjPrefab != null ? selectedData.BuildObjPrefab : m_SampleBuildObject;
        if (prefab != null)
        {
            m_BuildPreviewObject = Instantiate(prefab, new Vector3(0f, -9999f, 0f), Quaternion.identity, ActivePlanetTransform);
            ShowBuildOutline(m_BuildPreviewObject);
            AudioManager.Instance.PlaySE(SeType.MoveBuildObject);
            // プレビューがダートデカールを含む場合に即時反映させる
            ProceduralDirtDecalRegistry.MarkStructureDirty();
        }

        m_BuildPreviewRotationAngle = 0f;
        m_BuildPlacementStartedFrame = Time.frameCount;
        m_Home_CameraMoveCtrl?.DisableCameraControlForGameplayUi(!IsGamepadActive);
        onBuildMode = true;
        if (m_Home_CameraMoveCtrl != null)
            m_Home_CameraMoveCtrl.BuildModeActive = true;

        AnimatePlanetArchitectureMode(1f);

        UnityEvent cancelEvent = new UnityEvent();
        cancelEvent.AddListener(CancelBuildPlacement);
        ShowCancelPanel(cancelEvent).Forget();
    }

    public void SwapInventoryItems(int fromGlobalIndex, int toGlobalIndex)
    {
        if (BOInventory == null || m_BuildIcons == null) return;
        if (fromGlobalIndex < 0 || toGlobalIndex < 0) return;

        if (fromGlobalIndex >= BOInventory.BuildObjList.Count && 
            toGlobalIndex >= BOInventory.BuildObjList.Count)
            return;

        if (fromGlobalIndex < BOInventory.BuildObjList.Count && 
            toGlobalIndex < BOInventory.BuildObjList.Count)
        {
            BuildObjectData temp = BOInventory.BuildObjList[fromGlobalIndex];
            BOInventory.BuildObjList[fromGlobalIndex] = BOInventory.BuildObjList[toGlobalIndex];
            BOInventory.BuildObjList[toGlobalIndex] = temp;

            // 選択インデックスを更新
            if (m_SelectedGlobalIndex == fromGlobalIndex)
            {
                m_SelectedGlobalIndex = toGlobalIndex;
            }
            else if (m_SelectedGlobalIndex == toGlobalIndex)
            {
                m_SelectedGlobalIndex = fromGlobalIndex;
            }
        }
        else if (fromGlobalIndex < BOInventory.BuildObjList.Count)
        {
            BuildObjectData item = BOInventory.BuildObjList[fromGlobalIndex];
            BOInventory.BuildObjList.RemoveAt(fromGlobalIndex);

            while (BOInventory.BuildObjList.Count < toGlobalIndex)
            {
                BOInventory.BuildObjList.Add(null);
            }

            if (toGlobalIndex < BOInventory.BuildObjList.Count)
                BOInventory.BuildObjList[toGlobalIndex] = item;
            else
                BOInventory.BuildObjList.Add(item);

            // 選択インデックスを更新
            // ⚠️ 上の RemoveAt は移動元より後ろのスロットを1つずつ前へ詰める。選択番号が
            //    移動元より後ろにあるなら一緒に詰めること。詰め忘れると選択番号だけが1つずれ、
            //    m_SelectedBuildObject が指すアイテムと表示上の枠が食い違ったまま残る。
            //    そのまま設置すると、手持ちが減らないまま同じ物を建てられる。
            if (m_SelectedGlobalIndex == fromGlobalIndex)
            {
                m_SelectedGlobalIndex = toGlobalIndex;
            }
            else if (m_SelectedGlobalIndex > fromGlobalIndex)
            {
                m_SelectedGlobalIndex--;
            }
        }

        RefreshInventory();

        if (SaveManager.Instance != null)
        {
            SaveManager.Instance.MarkDirty();
        }
    }

    public float IconClickScaleMultiplier => m_IconClickScaleMultiplier;

    public float IconDragAlpha => m_IconDragAlpha;

    public float PageEdgeHoverThreshold => m_PageEdgeHoverThreshold;

    public float PageEdgeHoverTime => m_PageEdgeHoverTime;

    public Vector2 CursorIconOffset => m_CursorIconOffset;

    public RectTransform BackIconParent => m_BuildGroup.BackIconParent;

    public Image CursorTrackingIcon => m_BuildGroup.CursorTrackingIcon;

    public int CurrentPage => m_CurrentPage;

    public void SetDraggingState(int globalIndex)
    {
        m_DraggingFromGlobalIndex = globalIndex;
    }

    public void ClearDraggingState()
    {
        m_DraggingFromGlobalIndex = -1;
    }
}
