using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class UIcanvasCtrl
{
    [SerializeField, Tooltip("OasGameHud prefabに保存した惑星移動ボタン")]
    Button m_PlanetTravelHudButton;
    [SerializeField] TMP_Text m_PlanetTravelHudLabel;
    bool m_PlanetTravelHudReferenceWarned;
    CancellationTokenSource m_PlanetTravelHudLifetime;

    bool CanUsePlanetTravelHud => isActiveAndEnabled &&
        m_GameToolbelt == null &&
        SaveManager.Instance != null && SaveManager.Instance.IsPlaySessionActive &&
        !IsTitleScreenActive && !StartScene.IsAnimation && !onOverviewMode &&
        m_ContextHudControlsExpanded &&
        !IsCinematicInputBlocked && !m_IsMovingToPlanet && !IsCasinoPlaying &&
        !m_IsGlobalUiHidden && !onBuildMode && !m_TerrainActive && !m_IsNpcTalking &&
        !IsSideHudPanelOpen && !IsBuildInventoryHudVisible &&
        !IsInsideHouse && !PaintableCanvas.IsAnyPainting && !IsCameraControlBlockedByUi &&
        (m_JoinConfirmDialogue == null || !m_JoinConfirmDialogue.gameObject.activeInHierarchy) &&
        !m_IsSaveSlotSelectOpen && !m_IsLeavingSessionAsGuest && !m_IsRadialMenuVisible &&
        (!SpaceCasino.Network.MultiplayerSession.IsActive ||
            (m_UseSingleScenePlanetTravel && m_CasinoPlanetCtrl != null));

    void StartPlanetTravelHudLifetime()
    {
        StopPlanetTravelHudLifetime();
        m_PlanetTravelHudLifetime = new CancellationTokenSource();
        WatchPlanetTravelHudAsync(m_PlanetTravelHudLifetime.Token).Forget();
    }

    void StopPlanetTravelHudLifetime()
    {
        m_PlanetTravelHudLifetime?.Cancel();
        m_PlanetTravelHudLifetime?.Dispose();
        m_PlanetTravelHudLifetime = null;
        if (m_PlanetTravelHudButton != null) m_PlanetTravelHudButton.gameObject.SetActive(false);
    }

    async UniTaskVoid WatchPlanetTravelHudAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                bool visible = CanUsePlanetTravelHud;
                var planetId = m_CurrentPlanetId;
                var language = m_CurrentLanguage;
                if (visible) EnsurePlanetTravelHud();
                if (m_PlanetTravelHudButton != null)
                {
                    m_PlanetTravelHudButton.gameObject.SetActive(visible);
                    if (visible)
                    {
                        m_PlanetTravelHudLabel.text = RabbitText("destinations");
                        var font = m_FontSettings?.GetFont(language);
                        if (font != null) m_PlanetTravelHudLabel.font = font;
                        EnsureMockBHudTheme();
                        m_OasHudThemeRuntime?.ApplyBody(m_PlanetTravelHudLabel);
                    }
                }
                await UniTask.WaitUntil(() => CanUsePlanetTravelHud != visible ||
                    m_CurrentPlanetId != planetId || m_CurrentLanguage != language, cancellationToken: token);
            }
        }
        catch (OperationCanceledException) { }
    }

    void EnsurePlanetTravelHud()
    {
        if (m_PlanetTravelHudButton != null)
        {
            if (Application.isPlaying)
            {
                m_PlanetTravelHudButton.onClick.RemoveListener(OnPlanetTravelHudClicked);
                m_PlanetTravelHudButton.onClick.AddListener(OnPlanetTravelHudClicked);
            }
            return;
        }
        if (HomeSceneParent == null) return;

        if (Application.isPlaying)
        {
            if (!m_PlanetTravelHudReferenceWarned)
            {
                m_PlanetTravelHudReferenceWarned = true;
                Debug.LogError("[OAS HUD] 保存済み惑星移動HUDが未割当です。OasGameHudAuthoringを実行してください。", this);
            }
            return;
        }

#if UNITY_EDITOR
        BuildPlanetTravelHudForEditor();
#endif
    }

#if UNITY_EDITOR
    public void EditorBuildSavedPlanetTravelHud()
    {
        if (Application.isPlaying)
            throw new InvalidOperationException("Play中は惑星移動HUDを構築できません。");
        if (m_PlanetTravelHudButton == null) BuildPlanetTravelHudForEditor();
        if (m_PlanetTravelHudButton == null) return;
        RectTransform rect = m_PlanetTravelHudButton.transform as RectTransform;
        rect.anchorMin = rect.anchorMax = Vector2.one;
        rect.pivot = Vector2.one;
        rect.anchoredPosition = new Vector2(-36f, -91f);
        rect.sizeDelta = new Vector2(154f, 38f);
        rect.localScale = Vector3.one;
        OasRoundedGraphic surface = OasHudTheme.AddSurface(m_PlanetTravelHudButton.gameObject, OasHudTheme.Card, 6f, 1f);
        m_PlanetTravelHudButton.targetGraphic = surface;
        m_PlanetTravelHudButton.onClick.RemoveAllListeners();
    }

    void BuildPlanetTravelHudForEditor()
    {
        m_PlanetTravelHudButton = RetroUiFactory.CreateButton(HomeSceneParent,
            "PlanetTravelHud", string.Empty, 23f, m_FontSettings?.GetFont(m_CurrentLanguage), OnPlanetTravelHudClicked);
        var rect = (RectTransform)m_PlanetTravelHudButton.transform;
        rect.anchorMin = rect.anchorMax = Vector2.one;
        rect.pivot = Vector2.one;
        rect.anchoredPosition = new Vector2(-160f, -154f);
        rect.sizeDelta = new Vector2(270f, 58f);
        m_PlanetTravelHudLabel = m_PlanetTravelHudButton.GetComponentInChildren<TMP_Text>();
        m_PlanetTravelHudLabel.enableAutoSizing = true;
        m_PlanetTravelHudLabel.fontSizeMin = 17f;
        m_PlanetTravelHudLabel.fontSizeMax = 23f;
        m_PlanetTravelHudLabel.margin = new Vector4(12f, 4f, 12f, 4f);
        RetroUiFactory.ApplyLayerRecursively(rect, HomeSceneParent.gameObject.layer);
    }
#endif

    void OnPlanetTravelHudClicked()
    {
        // 表示後に状態が変わったフレームでも、モーダルや演出を飛び越えて移動させない。
        if (!CanUsePlanetTravelHud) return;
        DismissStartupStory();
        m_PlanetTravelHudButton.gameObject.SetActive(false);
        OpenPlanetDestinationSelector();
    }
}
