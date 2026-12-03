using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.UI.Minimap;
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
    void ToggleGlobalUiVisibility()
    {
        // ⚠️ ここで筐体ミニゲームの持ち主フラグを降ろすこと。F11 を押した時点で
        //    HUD の表示状態はプレイヤーのものになる。降ろさないと
        //    「筐体を開く → F11 を偶数回押す → 閉じる」で、プレイヤーが F11 で隠したはずの
        //    HUD を筐体側の復元が勝手に戻してしまう（自分が隠したと誤認するため）。
        m_HouseMiniGameHidGlobalUi = false;

        if (m_IsGlobalUiHidden)
            RestoreGlobalUiVisibility();
        else
            HideGlobalUiVisibility();
    }

    /// <summary>
    /// 常設HUDを一括で退避・非表示にする。
    /// keepVisible に渡した CanvasGroup だけは退避も非表示もせず、そのまま画面に残す
    /// （カジノ卓のプレイ中に所持チップHUDだけ残すための除外口。F11 からは null で呼ぶ）。
    /// </summary>
    void HideGlobalUiVisibility(CanvasGroup keepVisible = null)
    {
        CloseSideHudImmediately();
        // ⚠️ 退避（スナップショット取得）より前に、物語の吹き出しを畳んでおくこと。
        //    フェード途中の alpha を控えられると、もう一度 F11 を押したときに
        //    中途半端な alpha で戻る。先に 0 にしておけば控えも復元も 0 になる。
        HideStoryBubbleForUiToggle();

        m_GlobalUiSnapshots.Clear();

        CanvasGroup[] targets = GetGlobalUiToggleTargets();
        if (targets != null)
        {
            foreach (CanvasGroup group in targets)
                HideGlobalUiGroup(group, keepVisible);
        }

        // SlideUIGroup（m_SlideUIParent）配下も F11 非表示対象に含める。
        // Inspector 配列（m_GlobalUiToggleTargets）とは別系統のため、ここで常に合流させる。
        if (m_SlideUIParent != null)
        {
            m_SlideUIParent.GetComponentsInChildren<CanvasGroup>(true, m_SlideUiCanvasGroupBuffer);
            for (int i = 0; i < m_SlideUiCanvasGroupBuffer.Count; i++)
                HideGlobalUiGroup(m_SlideUiCanvasGroupBuffer[i], keepVisible);
            m_SlideUiCanvasGroupBuffer.Clear();
        }

        m_IsGlobalUiHidden = m_GlobalUiSnapshots.Count > 0;
        if (m_IsGlobalUiHidden) SetMockBHudImmediateVisibility(false);
    }

    /// <summary>
    /// 1つの CanvasGroup を退避（スナップショット取得）して非表示にする。
    /// 既に退避済みのグループは二重退避しない（元 alpha を壊さない）。
    /// keepVisible と同一のグループは退避もしない（復元対象に入れないことで表示を維持する）。
    /// </summary>
    void HideGlobalUiGroup(CanvasGroup group, CanvasGroup keepVisible = null)
    {
        if (group == null || (keepVisible != null && group == keepVisible) || HasGlobalUiSnapshot(group))
            return;

        m_GlobalUiSnapshots.Add(new CanvasGroupSnapshot(group));
        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;
    }

    void RestoreGlobalUiVisibility()
    {
        for (int i = 0; i < m_GlobalUiSnapshots.Count; i++)
        {
            CanvasGroupSnapshot snapshot = m_GlobalUiSnapshots[i];
            if (snapshot.Group == null)
                continue;

            snapshot.Group.alpha = snapshot.Alpha;
            snapshot.Group.interactable = snapshot.Interactable;
            snapshot.Group.blocksRaycasts = snapshot.BlocksRaycasts;
        }

        m_GlobalUiSnapshots.Clear();
        m_IsGlobalUiHidden = false;
        SetMockBHudImmediateVisibility(true);
        StartSideHudLifetime();
    }

    /// <summary>
    /// カジノゲーム開始時に常設HUDを強制的に非表示にする。
    /// 既に手動（F11）で非表示のときは二重退避してスナップショット（元の alpha）を壊さないよう、
    /// 未退避のときだけ HideGlobalUiVisibility を呼ぶ。
    ///
    /// 所持チップHUD（m_ChipsHudCanvasGroup）だけは非表示にしない。
    /// 卓の3DUIから所持チップ表示を廃止したため、ここまで隠すと着席中に手持ちが確認できなくなる。
    /// </summary>
    void HideGlobalUiForCasinoPlay()
    {
        if (!m_IsGlobalUiHidden)
            HideGlobalUiVisibility(m_ChipsHudCanvasGroup);
    }

    /// <summary>
    /// カジノゲーム終了時に常設HUDを復元する。
    /// ゲーム中は F11 トグルを無効化しているため、スナップショットは常に元の値を保持しており、
    /// ここで元の表示状態へ確実に戻せる。
    /// </summary>
    void RestoreGlobalUiForCasinoPlay()
    {
        if (m_IsGlobalUiHidden)
            RestoreGlobalUiVisibility();
    }

    /// <summary>
    /// 筐体のミニゲーム中だけ隠したかどうか。自分で隠したときだけ戻すために持つ。
    /// </summary>
    bool m_HouseMiniGameHidGlobalUi;

    /// <summary>
    /// 家の筐体でミニゲームを遊んでいる間、常設HUDを隠す／元に戻す。
    ///
    /// ⚠️ 全画面UIだった頃は、暗幕と sortingOrder が HUD ごと覆っていた。ゲーム画面を
    ///    筐体のディスプレイ（World Space Canvas）へ移したことで覆えなくなり、
    ///    ミニマップ・所持チップ・ホットバー・チュートリアルが画面の上に残る。ここで明示的に隠す。
    ///
    /// ⚠️ F11 の全体非表示と退避先（<see cref="m_GlobalUiSnapshots"/>）を共有している。
    ///    既に隠れているときは触らず、<b>自分が隠したときだけ戻す</b>こと。
    ///    無条件に戻すと「F11 で消す → 筐体で遊ぶ → 閉じる」で HUD が勝手に復活する。
    /// </summary>
    public void SetGlobalUiHiddenForHouseMiniGame(bool hidden)
    {
        if (hidden)
        {
            if (m_IsGlobalUiHidden) return;   // F11 などで既に隠れている
            HideGlobalUiVisibility();
            m_HouseMiniGameHidGlobalUi = true;
            return;
        }

        if (!m_HouseMiniGameHidGlobalUi) return;
        m_HouseMiniGameHidGlobalUi = false;
        RestoreGlobalUiVisibility();
    }

    /// <summary>
    /// レティクル（照準）だけを一時的に隠す／元に戻す。お絵描きモードの出入りから呼ぶ。
    /// 画面中央を狙う操作が無い場面で、レティクルがキャンバスの絵に重なるのを防ぐ。
    ///
    /// ⚠️ ここで CanvasGroup.alpha を触ってはいけない。レティクルの CanvasGroup は
    /// m_GlobalUiToggleTargets にも入っており、F11 の全体非表示が同じ alpha を退避・復元する。
    /// 両方が「現在の alpha」を退避する設計だと互いの退避値を上書きし合い、
    /// 「描画モード → F11 → 脱出 → F11」の順で照準が恒久的に消えて復旧手段が無くなる。
    /// そのため F11 は alpha、描画モードは GameObject のアクティブ状態、と操作対象を分ける。
    /// こうすると両者は独立に効き、どの順序で出入りしても最終状態が壊れない。
    /// </summary>
    public void SetCrosshairSuppressed(bool suppressed)
    {
        if (m_CrosshairCanvasGroup == null)
            return;

        GameObject crosshair = m_CrosshairCanvasGroup.gameObject;

        if (suppressed)
        {
            if (m_IsCrosshairSuppressed)
                return;

            m_CrosshairActiveBeforeSuppress = crosshair.activeSelf;
            crosshair.SetActive(false);
            m_IsCrosshairSuppressed = true;
            return;
        }

        if (!m_IsCrosshairSuppressed)
            return;

        crosshair.SetActive(m_CrosshairActiveBeforeSuppress);
        m_IsCrosshairSuppressed = false;
    }

    /// <summary>
    /// いまミニマップを隠すべき UI（全画面メニュー・インゲーム設定画面）が出ているかどうか。
    /// ミニマップ側が有効になり直したときに現在の状態を取り直すためにも読まれる。
    ///
    /// タイトル側の設定／言語ダイアログ（StartScene.SettingDialogue / LanguageDialogue）は
    /// ここに含めない。タイトル表示中は HomeSceneParent ごと非アクティブでミニマップも
    /// 止まっており、両者が同時に出ることはないため。含めると通知すべき箇所だけが増え、
    /// 呼び忘れの口が広がる。
    /// </summary>
    public bool IsMinimapHiddenByUi =>
        m_IsGameMenuVisible ||
        (Fixed.SettingSet?.MenuParentGroup != null &&
         Fixed.SettingSet.MenuParentGroup.gameObject.activeInHierarchy);

    /// <summary>
    /// 現在の UI 状態をミニマップへ通知する。
    /// 呼ぶ場所は <see cref="IsMinimapHiddenByUi"/> の入力が変わる 3 箇所だけ
    /// （ShowGameMenu / HideGameMenu / SetInGameSettingMenuVisible）。
    ///
    /// ⚠️ 設定画面ぶんの判定は GameObject のアクティブ状態を見るので、
    /// SetActive を書き換えた「後」に呼ぶこと。前に呼ぶと 1 手ぶん古い状態を通知してしまう。
    /// </summary>
    void UpdateMinimapUiSuppression()
    {
        MinimapHud.SetSuppressedByUi(IsMinimapHiddenByUi);
    }

    /// <summary>
    /// カジノ惑星到着時に、ホーム惑星のHUD（m_CasinoPlanetHideTargets）を非表示にする。
    /// 移動ボタン・卓インタラクト表示はリストに含めない前提。
    /// 対象が空のときは何もしない（全UIを消さないため、GetGlobalUiToggleTargets のようなフォールバックはしない）。
    /// </summary>
    void HideHomeUiForCasinoPlanet()
    {
        if (m_IsCasinoPlanetHomeUiHidden)
            return;
        if (m_CasinoPlanetHideTargets == null || m_CasinoPlanetHideTargets.Length == 0)
            return;

        m_CasinoPlanetUiSnapshots.Clear();
        foreach (CanvasGroup group in m_CasinoPlanetHideTargets)
        {
            if (group == null)
                continue;

            m_CasinoPlanetUiSnapshots.Add(new CanvasGroupSnapshot(group));
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;
        }

        m_IsCasinoPlanetHomeUiHidden = m_CasinoPlanetUiSnapshots.Count > 0;
    }

    /// <summary>
    /// ホーム惑星へ帰還したときに、退避したホームHUDを元の表示状態へ復元する。
    /// </summary>
    void RestoreHomeUiForCasinoPlanet()
    {
        if (!m_IsCasinoPlanetHomeUiHidden)
            return;

        for (int i = 0; i < m_CasinoPlanetUiSnapshots.Count; i++)
        {
            CanvasGroupSnapshot snapshot = m_CasinoPlanetUiSnapshots[i];
            if (snapshot.Group == null)
                continue;

            snapshot.Group.alpha = snapshot.Alpha;
            snapshot.Group.interactable = snapshot.Interactable;
            snapshot.Group.blocksRaycasts = snapshot.BlocksRaycasts;
        }

        m_CasinoPlanetUiSnapshots.Clear();
        m_IsCasinoPlanetHomeUiHidden = false;
        StartSideHudLifetime();
    }

    bool HasGlobalUiSnapshot(CanvasGroup group)
    {
        for (int i = 0; i < m_GlobalUiSnapshots.Count; i++)
        {
            if (m_GlobalUiSnapshots[i].Group == group)
                return true;
        }

        return false;
    }

    CanvasGroup[] GetGlobalUiToggleTargets()
    {
        if (m_GlobalUiToggleTargets != null && m_GlobalUiToggleTargets.Length > 0)
            return m_GlobalUiToggleTargets;

        return GetComponentsInChildren<CanvasGroup>(true);
    }

    void CaptureGameScreenshot()
    {
        string folderName = string.IsNullOrWhiteSpace(m_ScreenshotFolderName)
            ? "Screenshots"
            : m_ScreenshotFolderName;
        string folderPath = System.IO.Path.Combine(Application.dataPath, folderName);
        System.IO.Directory.CreateDirectory(folderPath);

        string fileName = $"SpaceCasino_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        string filePath = System.IO.Path.Combine(folderPath, fileName);
        ScreenCapture.CaptureScreenshot(filePath);
        Debug.Log($"[Screenshot] Saved: {filePath}");
    }

    public void TestManualSave()
    {
        _ = SaveManager.Instance.SaveAsync();
    }

    static void KillTweenTarget(UnityEngine.Object target)
    {
        if (target != null)
            DOTween.Kill(target, false);
    }

    static void KillTween(ref Sequence sequence)
    {
        if (sequence != null && sequence.IsActive())
            sequence.Kill(false);

        sequence = null;
    }

    static void KillTween(ref Tween tween)
    {
        Tween target = tween;
        tween = null;

        if (target != null && target.IsActive())
            target.Kill(false);
    }

    public void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    void SE_InGameDialogueEnter()
    {
        AudioManager.Instance.PlaySE(SeType.DialogueEnter);
    }

    void InitHoldItems()
    {
        if (m_HoldIndicatorParent == null) return;
        Canvas c = m_HoldIndicatorParent.GetComponentInParent<Canvas>();
        int count = m_HoldIndicatorParent.childCount;
        m_HoldItemRects = new RectTransform[count];
        m_HoldItemGroups = new CanvasGroup[count];
        for (int i = 0; i < count; i++)
        {
            m_HoldItemRects[i] = m_HoldIndicatorParent.GetChild(i) as RectTransform;
            if (m_HoldItemRects[i] == null) continue;
            m_HoldItemGroups[i] = m_HoldItemRects[i].GetComponent<CanvasGroup>();
            if (m_HoldItemGroups[i] == null)
                m_HoldItemGroups[i] = m_HoldItemRects[i].gameObject.AddComponent<CanvasGroup>();
            m_HoldItemRects[i].anchoredPosition = Vector2.zero;
            m_HoldItemGroups[i].alpha = 0f;
            m_HoldItemGroups[i].interactable = false;
            m_HoldItemGroups[i].blocksRaycasts = false;
        }
        m_HoldIndicatorParent.gameObject.SetActive(false);
    }

    void InitFixedTrigger()
    {
        RemoveFixedTrigger();

        EventTrigger.Entry entryEnter = new EventTrigger.Entry();
        entryEnter.eventID = EventTriggerType.PointerEnter;
        entryEnter.callback.AddListener((data) => { Fixed.CancelSet.Frame.gameObject.SetActive(true); });
        EventTrigger.Entry entryExit = new EventTrigger.Entry();
        entryExit.eventID = EventTriggerType.PointerExit;
        entryExit.callback.AddListener((data) => { Fixed.CancelSet.Frame.gameObject.SetActive(false); });

        Fixed.CancelSet.Trigger.triggers.Add(entryEnter);
        Fixed.CancelSet.Trigger.triggers.Add(entryExit);
    }

    void RemoveFixedTrigger()
    {
        Fixed.CancelSet.Trigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerEnter);
        Fixed.CancelSet.Trigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerExit);
    }

    public void ShowButtonTooltip(string text, GameObject source = null)
    {
        if (!IsCasinoPlaying) return;
        if (Fixed.TooltipTMP == null || Fixed.TooltipDialog == null) return;
        Fixed.TooltipTMP.text = text;
        m_TooltipSourceObject = source;
        m_IsTooltipVisible = true;
        Fixed.TooltipDialog.gameObject.SetActive(true);
    }

    public void HideButtonTooltip()
    {
        if (Fixed.TooltipDialog == null) return;
        m_TooltipSourceObject = null;
        m_IsTooltipVisible = false;
        Fixed.TooltipDialog.gameObject.SetActive(false);
    }

    void UpdateTooltipPosition()
    {
        if (!m_IsTooltipVisible) return;
        if (Fixed.TooltipDialog == null) return;

        // ソースボタンが非表示になったら自動で隠す
        if (m_TooltipSourceObject != null && !m_TooltipSourceObject.activeInHierarchy)
        {
            HideButtonTooltip();
            return;
        }

        Canvas canvas = Fixed.TooltipDialog.GetComponentInParent<Canvas>();
        Camera uiCam = (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay) ? m_UICamera : null;

        RectTransform parentRect = Fixed.TooltipDialog.parent as RectTransform;
        if (parentRect == null) return;

        Vector2 screenPoint;
        bool useSourceAnchor = !m_LastUiInputUsesPointer && m_TooltipSourceObject != null;
        if (useSourceAnchor)
        {
            if (!TryGetTooltipSourceScreenPoint(m_TooltipSourceObject, out screenPoint))
                screenPoint = GetNavigationTargetScreenPosition(m_TooltipSourceObject);
        }
        else
        {
            if (!TryReadPointerScreenPosition(out screenPoint)) return;
        }

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, screenPoint, uiCam, out Vector2 localPoint)) return;

        Vector2 desired = useSourceAnchor ? localPoint : localPoint + m_TooltipCursorOffset;

        // 画面外クランプ：ダイアログが parentRect の範囲内に収まるよう調整
        Vector2 dialogSize = Fixed.TooltipDialog.rect.size;
        Vector2 parentSize = parentRect.rect.size;
        Vector2 parentPivotOffset = new Vector2(
            -parentRect.pivot.x * parentSize.x,
            -parentRect.pivot.y * parentSize.y);
        float minX = parentPivotOffset.x + dialogSize.x * Fixed.TooltipDialog.pivot.x;
        float maxX = parentPivotOffset.x + parentSize.x - dialogSize.x * (1f - Fixed.TooltipDialog.pivot.x);
        float minY = parentPivotOffset.y + dialogSize.y * Fixed.TooltipDialog.pivot.y;
        float maxY = parentPivotOffset.y + parentSize.y - dialogSize.y * (1f - Fixed.TooltipDialog.pivot.y);
        desired.x = Mathf.Clamp(desired.x, minX, maxX);
        desired.y = Mathf.Clamp(desired.y, minY, maxY);

        Fixed.TooltipDialog.anchoredPosition = desired;
    }

    bool TryGetTooltipSourceScreenPoint(GameObject source, out Vector2 screenPoint)
    {
        screenPoint = Vector2.zero;
        if (source == null)
            return false;

        if (IsPlayCardBlackjackActionTarget(source) && TryGetBlackjackActionGroupScreenRect(out Rect actionGroupRect))
        {
            const float margin = 12f;
            screenPoint = new Vector2(actionGroupRect.center.x, actionGroupRect.yMax + margin);
            return true;
        }

        if (TryGetScreenRectForObject(source, out Rect screenRect))
        {
            const float margin = 12f;
            bool placeLeft = IsPlayCardPokerBettingActionTarget(source) ||
                             screenRect.xMax > Screen.width * 0.68f;
            screenPoint = new Vector2(
                placeLeft ? screenRect.xMin - margin : screenRect.xMax + margin,
                screenRect.center.y);
            return true;
        }

        screenPoint = GetNavigationTargetScreenPosition(source);
        if (IsPlayCardPokerBettingActionTarget(source))
            screenPoint.x -= 160f;
        return true;
    }

    bool TryGetScreenRectForObject(GameObject source, out Rect screenRect)
    {
        screenRect = default;
        if (source == null)
            return false;

        RectTransform rect = source.transform as RectTransform;
        if (rect != null)
            return TryGetScreenRectForRectTransform(rect, out screenRect);

        if (TryGetRendererOrColliderBounds(source, out Bounds bounds))
            return TryGetScreenRectForBounds(bounds, out screenRect);

        return false;
    }

    bool TryGetRendererOrColliderBounds(GameObject source, out Bounds bounds)
    {
        bounds = default;
        bool hasBounds = false;

        Renderer[] renderers = source.GetComponentsInChildren<Renderer>(false);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || !renderer.enabled)
                continue;

            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        Collider[] colliders = source.GetComponentsInChildren<Collider>(false);
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider collider = colliders[i];
            if (collider == null || !collider.enabled)
                continue;

            if (!hasBounds)
            {
                bounds = collider.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(collider.bounds);
            }
        }

        return hasBounds;
    }

    bool TryGetScreenRectForRectTransform(RectTransform rect, out Rect screenRect)
    {
        screenRect = default;
        if (rect == null)
            return false;

        Canvas canvas = rect.GetComponentInParent<Canvas>();
        Camera cam = canvas != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : m_UICamera;
        Vector3[] corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        return TryBuildScreenRect(corners, cam, out screenRect);
    }

    bool TryGetScreenRectForBounds(Bounds bounds, out Rect screenRect)
    {
        Camera cam = m_MainCamera != null ? m_MainCamera : Camera.main;
        if (cam == null)
        {
            screenRect = default;
            return false;
        }

        Vector3 min = bounds.min;
        Vector3 max = bounds.max;
        Vector3[] corners =
        {
            new Vector3(min.x, min.y, min.z),
            new Vector3(min.x, min.y, max.z),
            new Vector3(min.x, max.y, min.z),
            new Vector3(min.x, max.y, max.z),
            new Vector3(max.x, min.y, min.z),
            new Vector3(max.x, min.y, max.z),
            new Vector3(max.x, max.y, min.z),
            new Vector3(max.x, max.y, max.z)
        };

        return TryBuildScreenRect(corners, cam, out screenRect);
    }

    bool TryBuildScreenRect(Vector3[] worldPoints, Camera cam, out Rect screenRect)
    {
        screenRect = default;
        if (worldPoints == null || worldPoints.Length == 0)
            return false;

        bool hasPoint = false;
        float minX = float.MaxValue;
        float minY = float.MaxValue;
        float maxX = float.MinValue;
        float maxY = float.MinValue;

        for (int i = 0; i < worldPoints.Length; i++)
        {
            Vector3 screen = cam != null ? cam.WorldToScreenPoint(worldPoints[i]) : worldPoints[i];
            if (screen.z < 0f)
                continue;

            hasPoint = true;
            minX = Mathf.Min(minX, screen.x);
            minY = Mathf.Min(minY, screen.y);
            maxX = Mathf.Max(maxX, screen.x);
            maxY = Mathf.Max(maxY, screen.y);
        }

        if (!hasPoint)
            return false;

        screenRect = Rect.MinMaxRect(minX, minY, maxX, maxY);
        return true;
    }
}
