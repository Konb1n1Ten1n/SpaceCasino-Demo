using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.Network;
using SpaceCasino.RabbitHomeworld;
using SpaceCasino.VisitHouses;
using UnityEngine;
using UnityEngine.SceneManagement;

public partial class UIcanvasCtrl
{
    public VisitHouseRoom ActiveVisitHouse { get; private set; }
    public string CurrentVisitHouseKey => ActiveVisitHouse != null ? ActiveVisitHouse.HouseKey : string.Empty;
    public bool IsInsideVisitHouse => ActiveVisitHouse != null;
    public bool IsVisitHouseTransitioning { get; private set; }
    Home_CameraMoveCtrl.PlanetStandpoint m_VisitHouseReturn;
    Scene m_VisitHouseScene;
    int m_VisitHouseGeneration;
    int m_VisitHouseInputGeneration;
    bool m_HasVisitHouseState;
    CancellationTokenSource m_VisitHouseCancellation;
    VisitHouseDoor m_VisitHouseEntrance;

    public static bool IsVisitHouseCurrent(string key) => !string.IsNullOrEmpty(key) &&
        CameraManager.Instance != null && CameraManager.Instance.UICanvasCtrl != null &&
        CameraManager.Instance.UICanvasCtrl.CurrentVisitHouseKey == key;

    bool TryDetectVisitHouseDoor(RaycastHit hit)
    {
        var door = hit.collider.GetComponentInParent<VisitHouseDoor>();
        if (door == null) return false;
        if (IsVisitHouseTransitioning || hit.distance > 4 || door.Planet != m_CurrentPlanetId ||
            door.IsExit != IsInsideVisitHouse || door.IsExit && door.HouseKey != CurrentVisitHouseKey)
        { HideInteractionPrompt(); return true; }
        string prompt = GetLocalizedCasinoText(door.IsExit ? m_HouseExitPromptText : m_HouseEnterPromptText, "");
        DisplayInteractionPrompt(prompt, door.IsExit ? InteractPromptKind.DoorExit : InteractPromptKind.DoorEnter, door.gameObject);
        if (WasInteractPressedThisFrame() && !IsPointerOverNativeUi())
        {
            if (door.IsExit) ExitVisitHouseAsync().Forget();
            else EnterVisitHouseAsync(door).Forget();
        }
        return true;
    }

    void DetectVisitHouseInteriorInteraction()
    {
        if (m_IsNpcTalking || IsCameraControlBlockedByUi || IsVisitHouseTransitioning || m_RabbitActionPending || m_MainCamera == null) return;
        var ray = m_MainCamera.ScreenPointToRay(ReadWorldInteractionScreenPosition());
        if (!Physics.Raycast(ray, out var hit, 4, ~0, QueryTriggerInteraction.Collide))
        { HideInteractionPrompt(); return; }
        if (TryDetectVisitHouseDoor(hit) || TryDetectRabbitHouseInteraction(hit)) return;
        HideInteractionPrompt();
    }

    public async UniTask EnterVisitHouseAsync(VisitHouseDoor entrance)
    {
        if (entrance == null || entrance.IsExit || entrance.Planet != m_CurrentPlanetId || m_HasVisitHouseState ||
            IsVisitHouseTransitioning || IsTitleScreenActive || m_IsMovingToPlanet || m_IsNpcTalking ||
            IsCameraControlBlockedByUi || IsCinematicInputBlocked || m_Home_CameraMoveCtrl == null || m_MainCamera == null ||
            Vector3.Distance(m_MainCamera.transform.position, entrance.transform.position) > 5) return;
        var definition = VisitHouseCatalog.Load()?.Find(entrance.HouseKey);
        if (definition == null || definition.Planet != entrance.Planet || definition.InteriorPrefab == null) return;
        int generation = ++m_VisitHouseGeneration;
        IsVisitHouseTransitioning = true;
        m_VisitHouseReturn = m_Home_CameraMoveCtrl.CaptureStandpoint();
        m_HasVisitHouseState = true;
        m_VisitHouseEntrance = entrance;
        var save = SaveManager.Instance;
        int slotGeneration = save != null ? save.SlotStateGeneration : -1;
        var role = MultiplayerSession.Role;
        GameObject roomObject = null;
        BeginCinematicInputBlock();
        m_VisitHouseInputGeneration = generation;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        m_VisitHouseCancellation = cancellation;
        try
        {
            if (!m_VisitHouseScene.IsValid()) m_VisitHouseScene = SceneManager.CreateScene("VisitHouseInteriors");
            roomObject = Instantiate(definition.InteriorPrefab, definition.Slot, Quaternion.identity);
            SceneManager.MoveGameObjectToScene(roomObject, m_VisitHouseScene);
            roomObject.SetActive(false);
            if (!roomObject.TryGetComponent<VisitHouseRoom>(out var room) || room.Spawn == null || room.HouseKey != definition.Key)
                throw new InvalidOperationException("\u4f4f\u5b85\u306e\u5ba4\u5185\u5b9a\u7fa9\u304c\u4e00\u81f4\u3057\u307e\u305b\u3093\u3002");
            WatchVisitHouseLifetimeAsync(generation, slotGeneration, role, definition.Planet).Forget();
            await entrance.AnimateAsync(true, cancellation.Token);
            await PlayVisitHouseFadeAsync(generation, cancellation.Token, () =>
            {
                if (!CanCompleteVisitHouseTransition(generation, slotGeneration, role, definition.Planet)) return;
                ActiveVisitHouse = room;
                roomObject.SetActive(true);
                m_Home_CameraMoveCtrl.EnterVisitHouse(room);
                room.BeginVisit();
                entrance.SetOpenImmediate(false);
                NetworkPlayerAvatar.PushLocalLocation();
                RefreshRabbitVisitHud(); RefreshMockBHudPresentation();
            });
            if (ActiveVisitHouse != room && roomObject != null) Destroy(roomObject);
        }
        catch (OperationCanceledException) { if (roomObject != null && ActiveVisitHouse == null) Destroy(roomObject); }
        catch (Exception exception)
        {
            Debug.LogError($"[\u8a2a\u554f\u5148\u4f4f\u5b85] \u5165\u5ba4\u3067\u304d\u307e\u305b\u3093\u3067\u3057\u305f: {exception}");
            ForceExitVisitHouse();
            if (roomObject != null && ActiveVisitHouse == null) Destroy(roomObject);
        }
        finally
        {
            if (generation == m_VisitHouseGeneration && entrance != null) entrance.SetOpenImmediate(false);
            if (generation == m_VisitHouseGeneration) IsVisitHouseTransitioning = false;
            EndVisitHouseInputBlock(generation);
            if (m_VisitHouseCancellation == cancellation) m_VisitHouseCancellation = null;
            cancellation.Dispose();
        }
    }

    bool CanCompleteVisitHouseTransition(int generation, int slotGeneration, MultiplayerRole role, GamePlanetId planet) =>
        generation == m_VisitHouseGeneration && !IsTitleScreenActive && !m_IsMovingToPlanet &&
        m_CurrentPlanetId == planet &&
        MultiplayerSession.Role == role && SaveManager.Instance != null && SaveManager.Instance.IsLoadCompleted &&
        SaveManager.Instance.SlotStateGeneration == slotGeneration;

    async UniTaskVoid WatchVisitHouseLifetimeAsync(int generation, int slotGeneration, MultiplayerRole role, GamePlanetId planet)
    {
        try
        {
            await UniTask.WaitUntil(() => !CanCompleteVisitHouseTransition(generation, slotGeneration, role, planet) ||
                !IsInsideVisitHouse && !IsVisitHouseTransitioning,
                cancellationToken: this.GetCancellationTokenOnDestroy());
            if (generation == m_VisitHouseGeneration) ForceExitVisitHouse();
        }
        catch (OperationCanceledException) { }
    }

    public async UniTask ExitVisitHouseAsync()
    {
        if (!IsInsideVisitHouse || IsVisitHouseTransitioning || m_IsNpcTalking || m_RabbitActionPending) return;
        int generation = ++m_VisitHouseGeneration;
        IsVisitHouseTransitioning = true;
        BeginCinematicInputBlock();
        m_VisitHouseInputGeneration = generation;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        m_VisitHouseCancellation = cancellation;
        try
        {
            WatchVisitHouseLifetimeAsync(generation, SaveManager.Instance != null ? SaveManager.Instance.SlotStateGeneration : -1,
                MultiplayerSession.Role, m_CurrentPlanetId).Forget();
            var exit = ActiveVisitHouse.GetComponentInChildren<VisitHouseDoor>(true);
            if (exit != null) await exit.AnimateAsync(true, cancellation.Token);
            var entrance = m_VisitHouseEntrance;
            await PlayVisitHouseFadeAsync(generation, cancellation.Token, () =>
            {
                if (generation != m_VisitHouseGeneration) return;
                if (entrance != null) entrance.SetOpenImmediate(true);
                ReleaseVisitHouse(true, false);
            });
            if (entrance != null) await entrance.AnimateAsync(false, cancellation.Token);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (generation == m_VisitHouseGeneration)
            {
                if (m_VisitHouseEntrance != null) m_VisitHouseEntrance.SetOpenImmediate(false);
                if (!m_HasVisitHouseState) m_VisitHouseEntrance = null;
            }
            if (generation == m_VisitHouseGeneration) IsVisitHouseTransitioning = false;
            EndVisitHouseInputBlock(generation);
            if (m_VisitHouseCancellation == cancellation) m_VisitHouseCancellation = null;
            cancellation.Dispose();
        }
    }

    void EndVisitHouseInputBlock(int generation)
    {
        if (m_VisitHouseInputGeneration != generation || generation == 0) return;
        m_VisitHouseInputGeneration = 0;
        EndCinematicInputBlock();
    }

    async UniTask PlayVisitHouseFadeAsync(int generation, CancellationToken ct, Action midTransition)
    {
        var group = EnsureHouseFadeGroup();
        try
        {
            group.gameObject.SetActive(true); group.blocksRaycasts = true; group.alpha = 0;
            await group.DOFade(1, .25f).SetEase(Ease.OutQuad).ToUniTask(TweenCancelBehaviour.KillAndCancelAwait, cancellationToken: ct);
            ct.ThrowIfCancellationRequested(); midTransition();
            await group.DOFade(0, .25f).SetEase(Ease.OutQuad).ToUniTask(TweenCancelBehaviour.KillAndCancelAwait, cancellationToken: ct);
        }
        finally
        {
            if (group != null && generation == m_VisitHouseGeneration)
            { group.alpha = 0; group.blocksRaycasts = false; group.gameObject.SetActive(false); }
        }
    }

    public void ForceExitVisitHouse()
    {
        if (m_VisitHouseEntrance != null) m_VisitHouseEntrance.SetOpenImmediate(false);
        if (!m_HasVisitHouseState && !IsVisitHouseTransitioning) return;
        ++m_VisitHouseGeneration;
        IsVisitHouseTransitioning = false;
        m_VisitHouseCancellation?.Cancel();
        EndVisitHouseInputBlock(m_VisitHouseInputGeneration);
        ReleaseVisitHouse(true);
        if (m_HouseFadeGroup != null)
        {
            m_HouseFadeGroup.DOKill(); m_HouseFadeGroup.alpha = 0;
            m_HouseFadeGroup.blocksRaycasts = false; m_HouseFadeGroup.gameObject.SetActive(false);
        }
    }

    void DisposeVisitHouseScene()
    {
        if (m_VisitHouseScene.IsValid() && m_VisitHouseScene.isLoaded) SceneManager.UnloadSceneAsync(m_VisitHouseScene);
    }

    void ReleaseVisitHouse(bool restore, bool closeEntrance = true)
    {
        if (closeEntrance)
        {
            if (m_VisitHouseEntrance != null) m_VisitHouseEntrance.SetOpenImmediate(false);
            m_VisitHouseEntrance = null;
        }
        if (!m_HasVisitHouseState) return;
        var room = ActiveVisitHouse;
        m_HasVisitHouseState = false;
        CloseRabbitModal();
        if (room != null) room.EndVisit();
        ActiveVisitHouse = null;
        if (m_Home_CameraMoveCtrl != null)
        {
            m_Home_CameraMoveCtrl.ExitVisitHouse();
            if (restore && m_VisitHouseReturn.IsValid) m_Home_CameraMoveCtrl.RestoreVisitHouseStandpoint(m_VisitHouseReturn);
        }
        if (room != null) { room.gameObject.SetActive(false); Destroy(room.gameObject); }
        NetworkPlayerAvatar.PushLocalLocation();
        RefreshRabbitVisitHud(); RefreshMockBHudPresentation();
    }
}
