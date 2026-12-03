using System;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using TextImport;
using UnityEngine;

namespace SpaceCasino.RabbitHomeworld
{
    public sealed class RabbitHouseInterior : MonoBehaviour
    {
        public const float RadioVolumeScale = .6f;

        public int HouseId;
        public RabbitHouseContent Content;
        public Light Lamp;
        public GameObject LampGlow;
        public GameObject HiddenMark;
        public GameObject NormalChips;
        public GameObject SecretChips;
        public Transform SecretLid;
        public Transform SecretDrawer;
        public Transform PotLid;
        public AudioSource Radio;
        public AudioClip[] RadioChannels;
        public bool LampOn { get; private set; } = true;
        public int RadioStation { get; private set; } = -1;
        int m_DrawerStep;
        bool m_LidOpen;
        SaveManager m_Save;
        UIcanvasCtrl m_Ui;
        bool m_Busy;
        bool m_WatchingRadio;
        AudioManager m_RadioAudioManager;
        bool m_RadioDucking;
        MaterialPropertyBlock m_LampProperties;
        public GamePlanetId WorldId => RabbitHouseRules.IsSnagonHouse(HouseId)
            ? GamePlanetId.SnagonHomeworld : GamePlanetId.RabbitHomeworld;
        public RabbitHouseDefinition Definition => Content.Houses[RabbitHouseRules.IsSnagonHouse(HouseId)
            ? HouseId - RabbitHouseRules.HouseCount : HouseId];
        public string Text(string key, LocalizationLanguage language) => Content.Text(key, language);

        void Start() => InitializeAsync().Forget();
        async UniTask InitializeAsync()
        {
            try
            {
                var ct = this.GetCancellationTokenOnDestroy();
                await UniTask.WaitUntil(() => SaveManager.Instance != null && SaveManager.Instance.IsLoadCompleted &&
                    (m_Ui = FindFirstObjectByType<UIcanvasCtrl>()) != null, cancellationToken: ct);
                m_Save = SaveManager.Instance;
                m_Save.RabbitHouseProgressChanged += RefreshSavedState;
                m_Save.OnRabbitHomeworldLoaded += ResetVisit;
                ResetVisit();
                WatchRoomVisitsAsync().Forget();
                if (Radio != null) ObserveRadioVolumeAsync().Forget();
                while (true)
                {
                    await UniTask.WaitUntilValueChanged(m_Ui, ui => ui.CurrentPlanetId, cancellationToken: ct);
                    ResetVisit();
                }
            }
            catch (OperationCanceledException) { }
        }

        public void ResetVisit()
        {
            LampOn = true; RadioStation = -1; m_DrawerStep = 0; m_LidOpen = false;
            if (Radio != null) Radio.Stop();
            SetRadioDucking(false);
            if (PotLid != null) { PotLid.DOKill(); PotLid.localRotation = Quaternion.identity; }
            RefreshSavedState();
        }

        public void RefreshSavedState()
        {
            var save = m_Save != null ? m_Save : SaveManager.Instance;
            bool secret = save != null && save.HasRabbitHouseSecret(HouseId);
            if (NormalChips != null) NormalChips.SetActive(save == null || !save.HasRabbitHouseReward(HouseId, false));
            if (SecretChips != null) SecretChips.SetActive(secret && !save.HasRabbitHouseReward(HouseId, true));
            if (HiddenMark != null) HiddenMark.SetActive(!LampOn);
            if (Lamp != null) Lamp.enabled = LampOn;
            if (LampGlow != null) LampGlow.SetActive(LampOn);
            if (Lamp != null)
            {
                m_LampProperties ??= new MaterialPropertyBlock();
                m_LampProperties.SetColor("_EmissionColor", LampOn ? new Color(2, 1.26f, .44f) : Color.black);
                foreach (var renderer in Lamp.transform.parent.GetComponentsInChildren<Renderer>(true))
                    for (int i = 0; i < renderer.sharedMaterials.Length; i++)
                        if (renderer.sharedMaterials[i] != null && renderer.sharedMaterials[i].name == "RHI_Glow")
                            renderer.SetPropertyBlock(m_LampProperties, i);
            }
            if (SecretLid != null)
            {
                SecretLid.DOKill();
                SecretLid.localRotation = Quaternion.Euler(secret ? 25 : 0, 0, 0);
            }
            if (SecretDrawer != null) SecretDrawer.localPosition = new Vector3(.87f, .08f, secret ? 1.16f : 1.35f);
            foreach (var target in GetComponentsInChildren<RabbitHouseInteractable>(true))
                if (target.Kind == RabbitHouseInteractionKind.SecretBox && target.TryGetComponent<Collider>(out var collider))
                    collider.enabled = !secret;
        }

        public string Prompt(RabbitHouseInteractable target, LocalizationLanguage language)
        {
            if (target.Kind == RabbitHouseInteractionKind.Radio)
                return Text("radio", language) + ": " + Text("station_" + RadioStation, language) +
                    "\n<size=80%>" + Text("radio_credit", language) + "</size>";
            if (target.Kind == RabbitHouseInteractionKind.Drawer) return Text("drawer_" + target.Index, language);
            return Text(target.Kind.ToString(), language);
        }

        public async UniTask<bool> InteractAsync(RabbitHouseInteractable target)
        {
            if (m_Busy || m_Save == null || m_Ui == null || m_Ui.CurrentPlanetId != WorldId ||
                target == null || target.House != this) return false;
            m_Busy = true;
            try
            {
                switch (target.Kind)
                {
                    case RabbitHouseInteractionKind.Chips:
                        return await m_Save.CommitRabbitHouseProgressAsync(HouseId, RabbitHouseProgressAction.CollectNormal);
                    case RabbitHouseInteractionKind.SecretChips:
                        return await m_Save.CommitRabbitHouseProgressAsync(HouseId, RabbitHouseProgressAction.CollectSecret);
                    case RabbitHouseInteractionKind.Lamp:
                        LampOn = !LampOn; RefreshSavedState(); return true;
                    case RabbitHouseInteractionKind.Radio:
                        // 文字でも選局を確かめられる。最後の局の次は電源を切る。
                        RadioStation = RadioStation == 2 ? -1 : RadioStation + 1;
                        if (Radio != null)
                        {
                            Radio.Stop();
                            if (RadioStation >= 0 && RadioChannels != null && RadioStation < RadioChannels.Length)
                            { Radio.clip = RadioChannels[RadioStation]; Radio.Play(); }
                        }
                        SetRadioDucking(Radio != null && Radio.isPlaying);
                        if (RadioStation >= 0 && !m_WatchingRadio) WatchRadioExitAsync().Forget();
                        if (HouseId == 3 && RadioStation == 2 && !m_Save.HasRabbitHouseSecret(HouseId))
                            return await m_Save.CommitRabbitHouseProgressAsync(HouseId, RabbitHouseProgressAction.RevealSecret);
                        return true;
                    case RabbitHouseInteractionKind.Lid:
                        m_LidOpen = !m_LidOpen;
                        if (PotLid != null)
                        {
                            PotLid.DOKill();
                            PotLid.DOLocalRotate(new Vector3(m_LidOpen ? 65 : 0, 0, 0), .25f).SetEase(Ease.OutQuad).SetLink(gameObject);
                        }
                        return true;
                    case RabbitHouseInteractionKind.Drawer:
                        if (m_Save.HasRabbitHouseSecret(HouseId)) return true;
                        if (target.Index != m_DrawerStep) { m_DrawerStep = 0; return true; }
                        if (++m_DrawerStep < 3) return true;
                        m_DrawerStep = 0;
                        return await m_Save.CommitRabbitHouseProgressAsync(HouseId, RabbitHouseProgressAction.RevealSecret);
                    case RabbitHouseInteractionKind.SecretBox:
                        if (m_Save.HasRabbitHouseSecret(HouseId)) return true;
                        if (WorldId == GamePlanetId.SnagonHomeworld || HouseId == 1 && !LampOn || HouseId == 3 && RadioStation == 2)
                            return await m_Save.CommitRabbitHouseProgressAsync(HouseId, RabbitHouseProgressAction.RevealSecret);
                        return false;
                    default: return false;
                }
            }
            finally { m_Busy = false; if (this != null) RefreshSavedState(); }
        }

        async UniTaskVoid WatchRadioExitAsync()
        {
            m_WatchingRadio = true;
            try
            {
                await UniTask.WaitUntil(() =>
                {
                    if (RadioStation < 0 || m_Ui == null || m_Ui.CurrentPlanetId != GamePlanetId.RabbitHomeworld) return true;
                    var camera = Camera.main;
                    if (camera == null) return true;
                    return !IsInsideRoom();
                }, cancellationToken: this.GetCancellationTokenOnDestroy());
                RadioStation = -1;
                if (Radio != null) Radio.Stop();
                SetRadioDucking(false);
            }
            catch (OperationCanceledException) { }
            finally { m_WatchingRadio = false; }
        }

        void SetRadioDucking(bool active)
        {
            if (active == m_RadioDucking) return;
            if (active)
            {
                if (!IsInsideRoom()) return;
                m_RadioAudioManager = AudioManager.Instance;
                if (m_RadioAudioManager == null) return;
            }
            if (m_RadioAudioManager != null) m_RadioAudioManager.SetVisitHouseRadioActive(GetInstanceID(), active);
            m_RadioDucking = active;
        }

        async UniTaskVoid ObserveRadioVolumeAsync()
        {
            try
            {
                var ct = this.GetCancellationTokenOnDestroy();
                await UniTask.WaitUntil(() => AudioManager.Instance != null, cancellationToken: ct);
                var audio = AudioManager.Instance;
                while (true)
                {
                    if (Radio != null) Radio.volume = RadioVolumeScale * audio.MasterVolume * audio.SeVolume;
                    await UniTask.WaitUntilValueChanged(audio, value => (value.MasterVolume, value.SeVolume), cancellationToken: ct);
                }
            }
            catch (OperationCanceledException) { }
        }

        async UniTaskVoid WatchRoomVisitsAsync()
        {
            try
            {
                var ct = this.GetCancellationTokenOnDestroy();
                while (true)
                {
                    await UniTask.WaitUntil(IsInsideRoom, cancellationToken: ct);
                    await UniTask.WaitUntil(() => !IsInsideRoom(), cancellationToken: ct);
                    ResetVisit();
                }
            }
            catch (OperationCanceledException) { }
        }

        bool IsInsideRoom()
        {
            if (TryGetComponent<SpaceCasino.VisitHouses.VisitHouseRoom>(out var room)) return room.IsCurrent;
            if (m_Ui == null || m_Ui.CurrentPlanetId != GamePlanetId.RabbitHomeworld || Camera.main == null) return false;
            Vector3 point = transform.InverseTransformPoint(Camera.main.transform.position);
            return Mathf.Abs(point.x) <= 1.7f && Mathf.Abs(point.z) <= 1.7f;
        }

        void OnDisable()
        {
            if (Radio != null) Radio.Stop();
            SetRadioDucking(false);
            if (PotLid != null) PotLid.DOKill();
            if (SecretLid != null) SecretLid.DOKill();
        }
        void OnDestroy()
        {
            SetRadioDucking(false);
            if (m_Save == null) return;
            m_Save.RabbitHouseProgressChanged -= RefreshSavedState;
            m_Save.OnRabbitHomeworldLoaded -= ResetVisit;
        }
    }
}
