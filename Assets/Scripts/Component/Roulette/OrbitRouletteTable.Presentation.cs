using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
namespace SpaceCasino.Casino
{
    public sealed partial class OrbitRouletteTable
    {
        [SerializeField] Transform m_BetCamera;
        [SerializeField] Transform m_SpinCamera;
        [SerializeField] Renderer m_Leg;
        [SerializeField] int m_LegMaterialSlot;
        [SerializeField] Renderer m_Trim;
        [SerializeField] Renderer m_Spindle;
        [SerializeField] Transform m_MeterFill;
        [SerializeField] Light m_LaunchSweep;
        [SerializeField] Vector3[] m_LaunchPath;

        static readonly int s_EmissionColor = Shader.PropertyToID("_EmissionColor");
        const string EmissionKeyword = "_EMISSION";
        static readonly Color s_Orange = new(1f, .31f, .075f);
        const float BonusDuration = 1.5f;
        const float TableFov = 58f;

        Tween m_CameraTween;
        Tween m_LightTween;
        Tween m_WinTween;
        MaterialPropertyBlock m_Light;
        Material[] m_EmissiveMaterials;
        bool m_SkipBonus;
        bool m_FramingMat;
        float m_MatAspect;

        async UniTaskVoid RunSpinAsync(CancellationToken token)
        {
            try
            {
                ShowSpinPresentation();
                m_Wheel.Launch(UnityEngine.Random.Range(0f, 360f));
                bool Done() => m_Staked == 0 || Time.realtimeSinceStartupAsDouble >= m_SpinDeadline;
                await UniTask.WaitUntil(Done, cancellationToken: token);
                token.ThrowIfCancellationRequested();

                if (m_WinningPocket < 0) m_Wheel.Freeze();
                await ShowRoundResultAsync(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                EndSeat();
            }
        }

        void ShowSpinPresentation()
        {
            m_View.ShowSpin(m_BonusPocket);
            MoveCamera(m_SpinCamera);
            LightLaunch();
            AudioManager.Instance?.PlaySE(SeType.RouletteWheelSpin);
        }

        async UniTask ShowRoundResultAsync(CancellationToken token)
        {
            ClearLights();
            m_Wheel.ClearPocketStrips();
            m_Wheel.MarkPocket(m_WinningPocket);
            m_Staked = 0;
            if (m_WinningPocket >= 0)
            {
                AudioManager.Instance?.PlaySE(SeType.RouletteResultReveal);
                if (m_Payout > 0)
                {
                    m_Wheel.ShowWinningPocket(m_WinningPocket);
                    PulseWinLight(2.4f);
                    if (m_Bonus == 0) AudioManager.Instance?.PlaySE(SeType.SlotWinPayout);
                }
                if (m_Bonus > 0) await PlayBonusAsync(token);
            }

            token.ThrowIfCancellationRequested();
            m_Spinning = false;
            int paid = Math.Min(m_Payout, m_Credited);
            m_View.ShowResult(m_WinningPocket, paid, m_Credited - paid, m_Credited - m_Stake,
                m_PlayerData.StarChip, m_Credited < m_Payout + m_Bonus, m_Payout > 0,
                m_IsNetworkSeat ? CanAdvanceOrbitResult : null);
        }

        async UniTask PlayBonusAsync(CancellationToken token)
        {
            m_View.ShowBonus(m_WinningPocket);
            SetLight(m_Spindle, 0, 1.35f);
            Vector3 scale = m_MeterFill.localScale;
            m_MeterFill.localScale = new Vector3(.001f, scale.y, scale.z);
            m_MeterFill.gameObject.SetActive(true);
            float start = Time.unscaledTime;
            float target = (float)m_Bonus / (3 * m_Stake);
            do
            {
                float progress = Mathf.Clamp01((Time.unscaledTime - start) / BonusDuration);
                float fill = Mathf.Max(.001f, DOVirtual.EasedValue(0, target, progress, Ease.OutCubic));
                m_MeterFill.localScale = new Vector3(fill, scale.y, scale.z);
                m_View.SetMeter(fill);
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
            while (!m_SkipBonus && Time.unscaledTime - start < BonusDuration);
            token.ThrowIfCancellationRequested();
            m_MeterFill.localScale = new Vector3(Mathf.Max(.001f, target), scale.y, scale.z);
            m_View.SetMeter(target);
            SetLight(m_Spindle, 0, .65f);
            if (m_Highest) SetLight(m_Trim, 0, 1.65f);
            PulseWinLight(m_Highest ? 3.6f : 2.6f);
            AudioManager.Instance?.PlaySE(SeType.SlotWinPayout);
        }

        void PulseWinLight(float intensity)
        {
            m_WinTween?.Kill();
            m_Wheel.SetWinLight(intensity);
            m_WinTween = DOVirtual.Float(intensity, 1f, .6f, m_Wheel.SetWinLight)
                .SetEase(Ease.OutCubic).SetUpdate(true).SetLink(gameObject);
        }

        void SetMatFocus(bool focused)
        {
            if (!m_Betting) return;
            if (!focused)
            {
                StopMatFraming();
                MoveCamera(m_BetCamera);
                return;
            }

            m_FramingMat = true;
            m_MatAspect = 0f;
            m_Camera.SetFloatingAnimationOverride(0f, 0f, immediate: true);
            Canvas.willRenderCanvases += UpdateMatFraming;
        }

        void StopMatFraming()
        {
            if (!m_FramingMat) return;
            Canvas.willRenderCanvases -= UpdateMatFraming;
            m_FramingMat = false;
            if (m_Camera != null) m_Camera.ClearFloatingAnimationOverride(immediate: true);
        }

        void UpdateMatFraming()
        {
            if (m_Camera == null) return;
            Camera camera = m_Camera.MainCamera;
            if (camera == null || Mathf.Approximately(m_MatAspect, camera.aspect)) return;
            m_MatAspect = camera.aspect;
            RectTransform mat = m_View.Mat;
            float width = mat.TransformVector(Vector3.right * mat.rect.width).magnitude;
            float height = mat.TransformVector(Vector3.up * mat.rect.height).magnitude;
            float distance = Mathf.Max(width / .88f, height * m_MatAspect / .65f) * .5f /
                Mathf.Tan(TableFov * .5f * Mathf.Deg2Rad);
            Vector3 center = mat.position - mat.up * (height * .11f);
            Quaternion rotation = mat.rotation;

            // 視点リグから描画カメラまでのずれを差し引き、マットを正面から映す。
            Transform rig = m_Camera.transform;
            Quaternion worldToRig = Quaternion.Inverse(rig.rotation);
            Quaternion rigRotation = rotation * Quaternion.Inverse(worldToRig * camera.transform.rotation);
            Vector3 cameraOffset = worldToRig * (camera.transform.position - rig.position);
            MoveCamera(center - mat.forward * distance - rigRotation * cameraOffset, rigRotation);
        }

        void MoveCamera(Transform anchor) => MoveCamera(anchor.position, anchor.rotation);

        void MoveCamera(Vector3 position, Quaternion rotation)
        {
            m_CameraTween?.Kill();
            Transform rig = m_Camera.transform;
            var fitter = CameraManager.Instance.FOVFitter;
            float ReadFov() => fitter.fieldOfViewDegree;
            void SetFov(float fov) => fitter.fieldOfViewDegree = fov;
            m_CameraTween = DOTween.Sequence()
                .Join(rig.DOMove(position, .32f).SetEase(Ease.OutCubic))
                .Join(rig.DORotateQuaternion(rotation, .32f).SetEase(Ease.OutCubic))
                .Join(DOTween.To(ReadFov, SetFov, TableFov, .32f).SetEase(Ease.OutCubic))
                .SetUpdate(true).SetLink(gameObject);
        }

        void LightLaunch()
        {
            m_LightTween?.Kill();
            m_LaunchSweep.enabled = true;
            m_LightTween = DOVirtual.Float(0f, 1f, .6f, LaunchLightAt)
                .SetEase(Ease.Linear).SetUpdate(true).SetLink(gameObject)
                .OnKill(() => m_LaunchSweep.enabled = false);
        }

        void LaunchLightAt(float progress)
        {
            SetLight(m_Leg, m_LegMaterialSlot, .85f + 3f * Mathf.Sin(progress * Mathf.PI));
            SetLight(m_Trim, 0, 1.3f * Mathf.Sin(progress * progress * Mathf.PI));
            float distance = progress * (m_LaunchPath.Length - 1);
            int segment = Mathf.Min((int)distance, m_LaunchPath.Length - 2);
            m_LaunchSweep.transform.localPosition = Vector3.Lerp(
                m_LaunchPath[segment], m_LaunchPath[segment + 1], distance - segment);
            m_LaunchSweep.intensity = 2.3f * Mathf.Sin(progress * Mathf.PI);
        }

        void SetLight(Renderer renderer, int slot, float intensity)
        {
            m_Light ??= new MaterialPropertyBlock();
            renderer.GetPropertyBlock(m_Light, slot);
            m_Light.SetColor(s_EmissionColor, s_Orange * intensity);
            renderer.SetPropertyBlock(m_Light, slot);
        }

        void PrepareLights()
        {
            m_LaunchSweep.range *= Mathf.Abs(transform.lossyScale.x);
            m_EmissiveMaterials = new[]
            {
                UseEmissionMaterial(m_Leg, m_LegMaterialSlot),
                UseEmissionMaterial(m_Trim, 0),
                UseEmissionMaterial(m_Spindle, 0)
            };
        }

        static Material UseEmissionMaterial(Renderer renderer, int slot)
        {
            var materials = renderer.sharedMaterials;
            var local = new Material(materials[slot]);
            var keyword = local.shader.keywordSpace.FindKeyword(EmissionKeyword);
            local.SetKeyword(keyword, true);
            materials[slot] = local;
            renderer.sharedMaterials = materials;
            return local;
        }

        void DisposeLights()
        {
            if (m_EmissiveMaterials == null) return;
            foreach (Material material in m_EmissiveMaterials)
                Destroy(material);
        }

        void ClearLights()
        {
            m_LightTween?.Kill();
            m_WinTween?.Kill();
            SetLight(m_Leg, m_LegMaterialSlot, .85f);
            SetLight(m_Trim, 0, 0f);
            SetLight(m_Spindle, 0, 0f);
            m_MeterFill.gameObject.SetActive(false);
        }

        void SkipBonus() => m_SkipBonus = true;
    }
}
