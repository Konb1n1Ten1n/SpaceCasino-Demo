using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.VFX;

namespace SpaceCasino.Casino.Result
{
    public readonly struct SlotWinPresentationContext
    {
        public SlotWinPresentationContext(
            ReelIconData primaryIcon,
            IReadOnlyList<IReadOnlyList<Vector3>> winningLines,
            IReadOnlyList<Transform> winningIcons,
            float totalMultiplier)
        {
            PrimaryIcon = primaryIcon;
            WinningLines = winningLines;
            WinningIcons = winningIcons;
            TotalMultiplier = totalMultiplier;
        }

        public ReelIconData PrimaryIcon { get; }
        public IReadOnlyList<IReadOnlyList<Vector3>> WinningLines { get; }
        public IReadOnlyList<Transform> WinningIcons { get; }
        public float TotalMultiplier { get; }
    }

    /// <summary>
    /// スロットの回転開始から当選終了までを、入力を止めずに制御する。
    /// 配当や抽選には関与せず、既存判定から渡された座標と絵柄だけを表示へ変換する。
    /// </summary>
    public sealed class SlotResultVfx : MonoBehaviour
    {
        const int MAX_PAYLINE_COUNT = 5;
        const float SPIN_SCAN_DURATION = 0.22f;
        const float STOP_INPUT_FLASH_DURATION = 0.12f;
        const float WIN_ANTICIPATION_DURATION = 0.07f;
        const float REACH_MISS_DURATION = 0.22f;

        static readonly Color s_OasGold = new Color(1f, 0.706f, 0.369f, 1f);
        static readonly Color s_OasBlack = new Color(0f, 0f, 0f, 1f);
        static readonly Color s_OasBloodRed = new Color(0.667f, 0.106f, 0.129f, 1f);

        [Header("Profile")]
        [SerializeField] SlotPresentationProfileSO m_Profile;
        [SerializeField] SlotCabinetRig m_CabinetRig;

        [Header("VFX")]
        [SerializeField, Tooltip("共通ペイラインVFX。先頭から最大5本を使用する")]
        VisualEffect[] m_PaylineBeams;
        [SerializeField, Tooltip("絵柄別アセットを差し替えて使う主演出VFX")]
        VisualEffect m_MainPresentationEffect;
        [SerializeField, Tooltip("左・中央・右の実停止フラッシュ")]
        VisualEffect[] m_ReelStopEffects;
        [SerializeField, Tooltip("回転開始時に筐体上を左から右へ走査する光帯")]
        VisualEffect m_SpinScanEffect;
        [SerializeField, Tooltip("筐体のネオントリム")]
        Renderer[] m_FrameTrimRenderers;

        [Header("OAS")]
        [SerializeField, Tooltip("当選中だけ点灯する筐体上部の固定表記")]
        TMP_Text m_OasMonogram;

        [Header("VFX Graph Exposed Property 名")]
        [SerializeField] string m_BeamStartProperty = "BeamStart";
        [SerializeField] string m_BeamEndProperty = "BeamEnd";
        [SerializeField] string m_BeamVelocityProperty = "BeamVelocity";
        [SerializeField] string m_IntensityProperty = "Intensity";
        [SerializeField] string m_PrimaryColorProperty = "PrimaryColor";
        [SerializeField] string m_AccentColorProperty = "AccentColor";
        [SerializeField] string m_BackgroundColorProperty = "BackgroundColor";

        [Header("強度")]
        [SerializeField, Min(1f)] float m_IntensityReferenceMultiplier = 20f;
        [SerializeField, Range(0f, 1f)] float m_MinIntensity = 0.25f;
        [SerializeField, Range(0f, 1f)] float m_ReachIntensity = 0.32f;
        [SerializeField, Min(0f)] float m_WinningIconScaleAmount = 0.08f;

        [Header("筐体トリム")]
        [SerializeField] string m_TrimEmissionProperty = "_RimColor";
        [SerializeField] string m_TrimIntensityProperty = "_RimIntensity";
        [SerializeField, Min(0f)] float m_TrimMaxEmission = 6f;

        [Header("停止ボタン")]
        [SerializeField] string m_StopButtonColorProperty = "_Color";

        [Header("フォールバック尺")]
        [SerializeField, Min(0.05f)] float m_DefaultWinDuration = 0.9f;

        readonly Dictionary<Renderer, MaterialPropertyBlock> m_OriginalTrimBlocks =
            new Dictionary<Renderer, MaterialPropertyBlock>();
        readonly Dictionary<Renderer, MaterialPropertyBlock> m_StopButtonOriginalBlocks =
            new Dictionary<Renderer, MaterialPropertyBlock>();
        readonly Dictionary<Transform, Vector3> m_OriginalIconScales =
            new Dictionary<Transform, Vector3>();
        readonly List<Tween> m_ActiveTweens = new List<Tween>();

        MaterialPropertyBlock m_WorkingPropertyBlock;
        int m_TrimEmissionPropertyId;
        int m_TrimIntensityPropertyId;
        int m_StopButtonColorPropertyId;
        int m_PlaybackGeneration;
        bool m_IsReachActive;
        bool m_HasBaseHorizontalFov;
        float m_BaseHorizontalFov;
        Tween m_ReachPulseTween;
        Tween m_CabinetTween;
        Tween m_SpinTween;
        CancellationTokenSource m_WinCancellation;

        void Awake()
        {
            m_WorkingPropertyBlock = new MaterialPropertyBlock();
            m_TrimEmissionPropertyId = Shader.PropertyToID(m_TrimEmissionProperty);
            m_TrimIntensityPropertyId = Shader.PropertyToID(m_TrimIntensityProperty);
            m_StopButtonColorPropertyId = Shader.PropertyToID(m_StopButtonColorProperty);
            CacheOriginalTrimBlocks();
            ResetVisualStateImmediate();
        }

        void OnDisable()
        {
            ResetImmediate();
        }

        void OnDestroy()
        {
            ResetImmediate();
        }

        /// <summary>着席時の水平FOVを演出終了時の復元先として保存する。</summary>
        public void BeginSession(float baseHorizontalFov)
        {
            ResetImmediate();
            m_BaseHorizontalFov = baseHorizontalFov;
            m_HasBaseHorizontalFov = true;
        }

        /// <summary>前回の演出を破棄し、左から右へ筐体トリムを走査する。</summary>
        public void BeginSpin()
        {
            ResetImmediate();
            int generation = m_PlaybackGeneration;

            PlaySpinScanEffect(generation);

            if (m_FrameTrimRenderers == null || m_FrameTrimRenderers.Length == 0)
                return;

            m_SpinTween = DOTween.To(
                    () => 0f,
                    progress => ApplyTrimEmission(Mathf.Sin(progress * Mathf.PI) * 0.8f),
                    1f,
                    SPIN_SCAN_DURATION)
                .SetEase(Ease.Linear)
                .SetUpdate(true)
                .SetLink(gameObject)
                .OnComplete(() =>
                {
                    if (generation == m_PlaybackGeneration)
                    {
                        RestoreFrameTrim();
                        m_CabinetRig?.ResetImmediate();
                    }
                });
            TrackTween(m_SpinTween);
        }

        /// <summary>停止入力が受理されたボタンを0.12秒だけ黄金色に発光させる。</summary>
        public void PlayStopInput(int reelIndex)
        {
            if (!TryFindStopButtonRenderer(reelIndex, out Renderer renderer))
                return;

            if (!m_StopButtonOriginalBlocks.ContainsKey(renderer))
            {
                var originalBlock = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(originalBlock);
                m_StopButtonOriginalBlocks.Add(renderer, originalBlock);
            }

            int generation = m_PlaybackGeneration;
            Color baseColor = GetRendererColor(renderer, m_StopButtonColorPropertyId, Color.white);
            Tween flashTween = DOTween.To(
                    () => 0f,
                    intensity => ApplyStopButtonColor(renderer, Color.Lerp(baseColor, s_OasGold, intensity)),
                    1f,
                    STOP_INPUT_FLASH_DURATION * 0.5f)
                .SetLoops(2, LoopType.Yoyo)
                .SetEase(Ease.OutQuad)
                .SetUpdate(true)
                .SetLink(gameObject)
                .OnComplete(() =>
                {
                    if (generation == m_PlaybackGeneration)
                        RestoreStopButton(renderer);
                });
            TrackTween(flashTween);
        }

        /// <summary>実際に停止した縦列の短いフラッシュを再生する。</summary>
        public void PlayReelStop(int reelIndex)
        {
            if (m_ReelStopEffects == null || reelIndex < 0 || reelIndex >= m_ReelStopEffects.Length)
                return;

            VisualEffect effect = m_ReelStopEffects[reelIndex];
            if (effect == null)
                return;

            ActivateEffect(effect);
            SetEffectPalette(effect, s_OasGold, s_OasBloodRed, s_OasBlack);
            if (effect.HasFloat(m_IntensityProperty))
                effect.SetFloat(m_IntensityProperty, 1f);
            effect.Reinit();
            effect.Play();
            StopReelEffectAfterDelayAsync(effect, m_PlaybackGeneration, this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>停止済み2リールに実在する一致候補がある場合だけリーチを開始する。</summary>
        public void BeginReach(
            ReelIconData primaryIcon,
            IReadOnlyList<IReadOnlyList<Vector3>> candidateLines,
            int remainingReelIndex)
        {
            if (candidateLines == null || candidateLines.Count == 0 ||
                remainingReelIndex < 0 || remainingReelIndex > 2)
                return;

            StopCabinetMotion();
            StopPaylineEffects();
            m_IsReachActive = true;

            Color symbolAccent = Color.white;
            if (m_Profile != null && m_Profile.TryGetEntry(primaryIcon, out SlotPresentationProfileSO.Entry entry))
                symbolAccent = entry.PrimaryColor;

            PlayLines(candidateLines, m_ReachIntensity, s_OasGold, symbolAccent, remainingReelIndex);
            if (m_CabinetRig != null)
            {
                m_CabinetTween = DOTween.To(() => m_CabinetRig.Expansion,
                    m_CabinetRig.SetExpansion, 0.15f, 0.18f)
                    .SetEase(Ease.OutSine).SetUpdate(true).SetLink(gameObject);
                TrackTween(m_CabinetTween);
            }
            m_ReachPulseTween = DOTween.To(() => 0f, phase =>
                {
                    float strength = m_ReachIntensity * (0.75f + 0.25f * Mathf.Cos(phase * Mathf.PI * 2f));
                    SetActivePaylineIntensity(strength);
                    ApplyTrimEmission(strength);
                }, 1f, 1f / 1.5f)
                .SetEase(Ease.Linear).SetLoops(-1).SetUpdate(true).SetLink(gameObject);
            TrackTween(m_ReachPulseTween);
            AudioManager audioManager = AudioManager.Instance;
            if (audioManager != null)
                audioManager.StartSlotReachSE();
        }

        /// <summary>実リーチから外れた場合だけ光と音を0.22秒で収束させる。</summary>
        public void ResolveReachMiss()
        {
            if (!m_IsReachActive)
                return;

            m_IsReachActive = false;
            StopCabinetMotion();
            AudioManager audioManager = AudioManager.Instance;
            if (audioManager != null)
                audioManager.StopSlotReachSE();

            int generation = m_PlaybackGeneration;
            float initialExpansion = m_CabinetRig != null ? m_CabinetRig.Expansion : 0f;
            Tween missTween = DOTween.To(
                    () => 1f,
                    remaining =>
                    {
                        SetActivePaylineIntensity(m_ReachIntensity * remaining);
                        ApplyTrimEmission(m_ReachIntensity * remaining);
                        m_CabinetRig?.SetExpansion(initialExpansion * remaining);
                    }, 0f,
                    REACH_MISS_DURATION)
                .SetEase(Ease.InQuad)
                .SetUpdate(true)
                .SetLink(gameObject)
                .OnComplete(() =>
                {
                    if (generation == m_PlaybackGeneration)
                    {
                        StopPaylineEffects();
                        RestoreFrameTrim();
                        m_CabinetRig?.ResetImmediate();
                    }
                });
            TrackTween(missTween);
        }

        /// <summary>成立した全ラインと最高倍率の絵柄による非モーダル当選演出を再生する。</summary>
        public async UniTask PlayWinAsync(SlotWinPresentationContext context, CancellationToken token)
        {
            if (context.WinningLines == null || context.WinningLines.Count == 0 ||
                context.PrimaryIcon == null || context.TotalMultiplier <= 0f)
            {
                ResolveReachMiss();
                return;
            }

            int generation = m_PlaybackGeneration;
            m_IsReachActive = false;
            StopCabinetMotion();

            using var playback = CancellationTokenSource.CreateLinkedTokenSource(
                token, this.GetCancellationTokenOnDestroy());
            m_WinCancellation = playback;
            CancellationToken playbackToken = playback.Token;

            AudioManager audioManager = AudioManager.Instance;
            if (audioManager != null)
                audioManager.StopSlotReachSE(true);
            StopPaylineEffects();

            try
            {
                await UniTask.Delay(
                    TimeSpan.FromSeconds(WIN_ANTICIPATION_DURATION),
                    ignoreTimeScale: true,
                    cancellationToken: playbackToken);

                if (generation != m_PlaybackGeneration)
                    return;

                float intensity = CalculateWinIntensity(context.TotalMultiplier);
                PlayLines(context.WinningLines, intensity, s_OasGold, s_OasBloodRed);
                ApplyTrimEmission(intensity);
                BeginWinningIconPulse(context.WinningIcons);

                SlotPresentationProfileSO.Entry entry = null;
                if (m_Profile != null)
                    m_Profile.TryGetEntry(context.PrimaryIcon, out entry);

                bool isSeven = context.PrimaryIcon.IconID == ReelIconID.Seven;
                float duration = entry != null ? entry.Duration : (isSeven ? 3.2f : m_DefaultWinDuration);
                PlayCabinetWin(entry != null ? entry.CabinetOpen01 : 0.35f, duration, intensity, isSeven);
                if (entry != null)
                {
                    PlayMainPresentation(entry, intensity);
                    if (!isSeven)
                        PlayFovPunch(entry.FovPunch, duration);
                    if (audioManager != null)
                        audioManager.PlaySlotPresentationSE(entry.WinSe, isSeven ? null : entry.AccentSe);
                }

                SetOasMonogramVisible(true);
                if (isSeven)
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(0.30f), ignoreTimeScale: true,
                        cancellationToken: playbackToken);
                    if (generation != m_PlaybackGeneration) return;
                    // SevenのFOVは短いパンチに限定し、3.2秒間保持しない。
                    if (entry != null) PlayFovPunch(entry.FovPunch, 0.34f);
                    await UniTask.Delay(TimeSpan.FromSeconds(1.20f), ignoreTimeScale: true,
                        cancellationToken: playbackToken);
                    if (generation != m_PlaybackGeneration) return;
                    if (entry != null && audioManager != null)
                        audioManager.PlaySlotPresentationAccentSE(entry.AccentSe);
                    duration = Mathf.Max(0f, duration - 1.50f);
                }
                await UniTask.Delay(
                    TimeSpan.FromSeconds(duration),
                    ignoreTimeScale: true,
                    cancellationToken: playbackToken);
            }
            catch (OperationCanceledException)
            {
                // 離席・破棄・再スピンによる通常のキャンセルは演出終了として扱う。
            }
            finally
            {
                if (generation == m_PlaybackGeneration)
                {
                    m_WinCancellation = null;
                    ResetVisualStateImmediate();
                }
            }
        }

        /// <summary>現在の演出世代を破棄し、すべてを即時復元する。</summary>
        public void ResetImmediate()
        {
            m_PlaybackGeneration++;
            CancellationTokenSource previous = m_WinCancellation;
            m_WinCancellation = null;
            previous?.Cancel();
            ResetVisualStateImmediate();
        }

        /// <summary>離席時に演出を破棄し、保存したFOVもセッション外へ持ち越さない。</summary>
        public void EndSession()
        {
            ResetImmediate();
            m_HasBaseHorizontalFov = false;
        }

        async UniTaskVoid StopReelEffectAfterDelayAsync(
            VisualEffect effect,
            int generation,
            CancellationToken token)
        {
            try
            {
                await UniTask.Delay(
                    TimeSpan.FromSeconds(STOP_INPUT_FLASH_DURATION),
                    ignoreTimeScale: true,
                    cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (generation == m_PlaybackGeneration)
                StopEffect(effect);
        }

        void PlaySpinScanEffect(int generation)
        {
            if (m_SpinScanEffect == null)
                return;

            ActivateEffect(m_SpinScanEffect);
            m_SpinScanEffect.Reinit();
            m_SpinScanEffect.Play();
            StopSpinScanEffectAfterDelayAsync(
                generation,
                this.GetCancellationTokenOnDestroy()).Forget();
        }

        async UniTaskVoid StopSpinScanEffectAfterDelayAsync(int generation, CancellationToken token)
        {
            try
            {
                await UniTask.Delay(
                    TimeSpan.FromSeconds(SPIN_SCAN_DURATION),
                    ignoreTimeScale: true,
                    cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (generation == m_PlaybackGeneration)
                StopEffect(m_SpinScanEffect);
        }

        void PlayMainPresentation(SlotPresentationProfileSO.Entry entry, float intensity)
        {
            if (m_MainPresentationEffect == null || entry.VfxAsset == null)
                return;

            ActivateEffect(m_MainPresentationEffect);
            m_MainPresentationEffect.visualEffectAsset = entry.VfxAsset;
            SetEffectPalette(
                m_MainPresentationEffect,
                entry.PrimaryColor,
                entry.AccentColor,
                s_OasBlack);
            if (m_MainPresentationEffect.HasFloat(m_IntensityProperty))
                m_MainPresentationEffect.SetFloat(m_IntensityProperty, intensity);
            if (m_MainPresentationEffect.HasFloat("Fade"))
                m_MainPresentationEffect.SetFloat("Fade", 1f);
            if (m_CabinetRig != null)
            {
                SetEffectPoint(m_MainPresentationEffect, "LeftEmitter", m_CabinetRig.LeftEmitter);
                SetEffectPoint(m_MainPresentationEffect, "RightEmitter", m_CabinetRig.RightEmitter);
            }
            m_MainPresentationEffect.Reinit();
            m_MainPresentationEffect.Play();
        }

        void PlayLines(
            IReadOnlyList<IReadOnlyList<Vector3>> lines,
            float intensity,
            Color primaryColor,
            Color accentColor,
            int remainingReelIndex = -1)
        {
            if (m_PaylineBeams == null || lines == null)
                return;

            int count = Mathf.Min(Mathf.Min(lines.Count, m_PaylineBeams.Length), MAX_PAYLINE_COUNT);
            for (int i = 0; i < count; i++)
            {
                VisualEffect beam = m_PaylineBeams[i];
                IReadOnlyList<Vector3> points = lines[i];
                if (beam == null || points == null || points.Count < 2)
                    continue;

                ActivateEffect(beam);
                // ペイラインVFXはLocalシミュレーションなので、判定側のワールド座標を表示側で変換する。
                Vector3 beamStart = beam.transform.InverseTransformPoint(points[0]);
                Vector3 beamEnd = beam.transform.InverseTransformPoint(points[points.Count - 1]);
                bool reach = remainingReelIndex >= 0 && points.Count == 3;
                Vector3 flowStart = reach && remainingReelIndex == 0 ? beamEnd : beamStart;
                Vector3 target = reach
                    ? beam.transform.InverseTransformPoint(points[remainingReelIndex]) : beamEnd;
                if (beam.HasVector3(m_BeamStartProperty))
                    beam.SetVector3(m_BeamStartProperty, beamStart);
                if (beam.HasVector3(m_BeamEndProperty))
                    beam.SetVector3(m_BeamEndProperty, beamEnd);
                if (beam.HasVector3(m_BeamVelocityProperty))
                {
                    Vector3 delta = target - flowStart;
                    Vector3 velocity = delta.sqrMagnitude > Mathf.Epsilon
                        ? delta / 0.28f
                        : Vector3.zero;
                    beam.SetVector3(m_BeamVelocityProperty, velocity);
                }
                SetEffectVector(beam, "FlowStart", flowStart);
                SetEffectVector(beam, "SecondStart", beamEnd);
                SetEffectVector(beam, "SecondVelocity", (target - beamEnd) / 0.28f);
                if (beam.HasFloat("SecondFlow"))
                    beam.SetFloat("SecondFlow", reach && remainingReelIndex == 1 ? 1f : 0f);
                if (beam.HasFloat("WinMode")) beam.SetFloat("WinMode", reach ? 0f : 1f);
                Vector3 oasWorld = m_CabinetRig != null ? m_CabinetRig.OasOrigin :
                    (m_OasMonogram != null ? m_OasMonogram.transform.position : transform.position);
                Vector3 oasLocal = beam.transform.InverseTransformPoint(oasWorld);
                SetEffectVector(beam, "OasOrigin", oasLocal);
                SetEffectVector(beam, "FeedVelocity", ((beamStart + beamEnd) * 0.5f - oasLocal) / 0.3f);
                if (beam.HasFloat(m_IntensityProperty))
                    beam.SetFloat(m_IntensityProperty, intensity);
                SetEffectPalette(beam, primaryColor, accentColor, s_OasBlack);
                beam.Reinit();
                beam.Play();
            }
        }

        void SetEffectPalette(VisualEffect effect, Color primary, Color accent, Color background)
        {
            SetEffectColor(effect, m_PrimaryColorProperty, primary);
            SetEffectColor(effect, m_AccentColorProperty, accent);
            SetEffectColor(effect, m_BackgroundColorProperty, background);
        }

        static void SetEffectVector(VisualEffect effect, string property, Vector3 value)
        {
            if (effect.HasVector3(property)) effect.SetVector3(property, value);
        }

        static void SetEffectPoint(VisualEffect effect, string property, Vector3 world)
        {
            SetEffectVector(effect, property, effect.transform.InverseTransformPoint(world));
        }

        void StopCabinetMotion()
        {
            m_SpinTween?.Kill();
            m_ReachPulseTween?.Kill();
            m_CabinetTween?.Kill();
            StopEffect(m_SpinScanEffect);
        }

        void PlayCabinetWin(float expansion, float duration, float intensity, bool isSeven)
        {
            float startExpansion = m_CabinetRig != null ? m_CabinetRig.Expansion : 0f;
            float openTime = isSeven ? 0.3f : duration * 0.2f;
            float closeTime = isSeven ? 2.4f : duration * 0.8f;
            m_CabinetTween = DOTween.To(() => 0f, elapsed =>
                {
                    float open = Mathf.SmoothStep(0f, 1f, elapsed / openTime);
                    float fade = 1f - Mathf.SmoothStep(0f, 1f,
                        Mathf.InverseLerp(closeTime, duration, elapsed));
                    m_CabinetRig?.SetExpansion(Mathf.Lerp(startExpansion, expansion, open) * fade);
                    ApplyTrimEmission(intensity * fade);
                    SetActivePaylineIntensity(intensity * fade);
                    if (m_MainPresentationEffect != null && m_MainPresentationEffect.HasFloat("Fade"))
                        m_MainPresentationEffect.SetFloat("Fade", fade);
                }, duration, duration)
                .SetEase(Ease.Linear).SetUpdate(true).SetLink(gameObject);
            TrackTween(m_CabinetTween);
        }

        static void SetEffectColor(VisualEffect effect, string propertyName, Color color)
        {
            if (effect.HasVector4(propertyName))
            {
                effect.SetVector4(propertyName, color);
            }
            else if (effect.HasVector3(propertyName))
            {
                effect.SetVector3(propertyName, new Vector3(color.r, color.g, color.b));
            }
        }

        void SetActivePaylineIntensity(float intensity)
        {
            if (m_PaylineBeams == null)
                return;

            for (int i = 0; i < m_PaylineBeams.Length; i++)
            {
                VisualEffect beam = m_PaylineBeams[i];
                if (beam != null && beam.gameObject.activeSelf && beam.HasFloat(m_IntensityProperty))
                    beam.SetFloat(m_IntensityProperty, intensity);
            }
        }

        void BeginWinningIconPulse(IReadOnlyList<Transform> winningIcons)
        {
            if (winningIcons == null)
                return;

            for (int i = 0; i < winningIcons.Count; i++)
            {
                Transform icon = winningIcons[i];
                if (icon == null || m_OriginalIconScales.ContainsKey(icon))
                    continue;

                Vector3 originalScale = icon.localScale;
                m_OriginalIconScales.Add(icon, originalScale);
                float amount = 1f + m_WinningIconScaleAmount;
                Tween scaleTween = icon.DOScale(originalScale * amount, 1f / 3f)
                    .SetLoops(-1, LoopType.Yoyo)
                    .SetEase(Ease.InOutSine)
                    .SetUpdate(true)
                    .SetLink(icon.gameObject);
                TrackTween(scaleTween);
            }
        }

        void PlayFovPunch(float fovPunch, float duration)
        {
            if (!m_HasBaseHorizontalFov || Mathf.Approximately(fovPunch, 0f))
                return;

            CameraManager cameraManager = CameraManager.Instance;
            if (cameraManager == null || cameraManager.FOVFitter == null)
                return;

            float returnDuration = Mathf.Min(0.18f, duration * 0.25f);
            float attackDuration = Mathf.Min(0.16f, duration * 0.25f);
            float holdDuration = Mathf.Max(0f, duration - attackDuration - returnDuration);
            Sequence sequence = DOTween.Sequence()
                .Append(DOTween.To(
                    () => cameraManager.FOVFitter.fieldOfViewDegree,
                    value => cameraManager.FOVFitter.fieldOfViewDegree = value,
                    m_BaseHorizontalFov + fovPunch,
                    attackDuration).SetEase(Ease.OutQuad))
                .AppendInterval(holdDuration)
                .Append(DOTween.To(
                    () => cameraManager.FOVFitter.fieldOfViewDegree,
                    value => cameraManager.FOVFitter.fieldOfViewDegree = value,
                    m_BaseHorizontalFov,
                    returnDuration).SetEase(Ease.InOutQuad))
                .SetUpdate(true)
                .SetLink(gameObject);
            TrackTween(sequence);
        }

        void ApplyTrimEmission(float intensity)
        {
            m_CabinetRig?.SetEmission(intensity);
            if (m_FrameTrimRenderers == null)
                return;

            for (int i = 0; i < m_FrameTrimRenderers.Length; i++)
                ApplyRendererEmission(m_FrameTrimRenderers[i], s_OasGold, intensity * m_TrimMaxEmission);
        }

        void ApplyRendererEmission(Renderer renderer, Color color, float intensity)
        {
            if (renderer == null)
                return;

            renderer.GetPropertyBlock(m_WorkingPropertyBlock);
            m_WorkingPropertyBlock.SetColor(m_TrimEmissionPropertyId, color * Mathf.Max(0f, intensity));
            m_WorkingPropertyBlock.SetFloat(m_TrimIntensityPropertyId, Mathf.Max(0f, intensity));
            renderer.SetPropertyBlock(m_WorkingPropertyBlock);
        }

        void ApplyStopButtonColor(Renderer renderer, Color color)
        {
            if (renderer == null)
                return;

            renderer.GetPropertyBlock(m_WorkingPropertyBlock);
            m_WorkingPropertyBlock.SetColor(m_StopButtonColorPropertyId, color);
            renderer.SetPropertyBlock(m_WorkingPropertyBlock);
        }

        static Color GetRendererColor(Renderer renderer, int propertyId, Color fallback)
        {
            Material material = renderer != null ? renderer.sharedMaterial : null;
            return material != null && material.HasProperty(propertyId)
                ? material.GetColor(propertyId)
                : fallback;
        }

        void CacheOriginalTrimBlocks()
        {
            if (m_FrameTrimRenderers == null)
                return;

            for (int i = 0; i < m_FrameTrimRenderers.Length; i++)
            {
                Renderer renderer = m_FrameTrimRenderers[i];
                if (renderer == null || m_OriginalTrimBlocks.ContainsKey(renderer))
                    continue;

                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block);
                m_OriginalTrimBlocks.Add(renderer, block);
            }
        }

        bool TryFindStopButtonRenderer(int reelIndex, out Renderer renderer)
        {
            renderer = null;
            CameraManager cameraManager = CameraManager.Instance;
            if (cameraManager == null || cameraManager.ModelUICameraCtrl == null ||
                cameraManager.ModelUICameraCtrl.Slot == null)
                return false;

            Transform parent = cameraManager.ModelUICameraCtrl.Slot.StopReelKeyUIParent;
            if (parent == null || reelIndex < 0 || reelIndex >= parent.childCount)
                return false;

            return TryFindRendererInChildren(parent.GetChild(reelIndex), out renderer);
        }

        static bool TryFindRendererInChildren(Transform current, out Renderer renderer)
        {
            if (current.TryGetComponent(out renderer))
                return true;

            for (int i = 0; i < current.childCount; i++)
            {
                if (TryFindRendererInChildren(current.GetChild(i), out renderer))
                    return true;
            }

            renderer = null;
            return false;
        }

        float CalculateWinIntensity(float totalMultiplier)
        {
            return Mathf.Lerp(
                m_MinIntensity,
                1f,
                Mathf.Clamp01(totalMultiplier / m_IntensityReferenceMultiplier));
        }

        void SetOasMonogramVisible(bool visible)
        {
            if (m_OasMonogram == null)
                return;

            m_OasMonogram.text = "OAS";
            m_OasMonogram.color = s_OasGold;
            m_OasMonogram.enabled = visible;
        }

        void TrackTween(Tween tween)
        {
            if (tween != null)
                m_ActiveTweens.Add(tween);
        }

        void ResetVisualStateImmediate()
        {
            for (int i = 0; i < m_ActiveTweens.Count; i++)
                m_ActiveTweens[i]?.Kill();
            m_ActiveTweens.Clear();
            m_SpinTween = null;
            m_CabinetTween = null;
            m_ReachPulseTween = null;
            m_CabinetRig?.ResetImmediate();

            StopPaylineEffects();
            StopEffect(m_MainPresentationEffect);
            StopReelEffects();
            StopEffect(m_SpinScanEffect);
            SetOasMonogramVisible(false);
            RestoreFrameTrim();
            RestoreStopButtons();
            RestoreWinningIconScales();
            RestoreFov();

            m_IsReachActive = false;
            AudioManager audioManager = AudioManager.Instance;
            if (audioManager != null)
            {
                audioManager.StopSlotReachSE(true);
                audioManager.StopSlotPresentationSE();
            }
        }

        void StopPaylineEffects()
        {
            if (m_PaylineBeams == null)
                return;

            for (int i = 0; i < m_PaylineBeams.Length; i++)
                StopEffect(m_PaylineBeams[i]);
        }

        void StopReelEffects()
        {
            if (m_ReelStopEffects == null)
                return;

            for (int i = 0; i < m_ReelStopEffects.Length; i++)
                StopEffect(m_ReelStopEffects[i]);
        }

        void RestoreFrameTrim()
        {
            foreach (KeyValuePair<Renderer, MaterialPropertyBlock> pair in m_OriginalTrimBlocks)
            {
                if (pair.Key != null)
                    pair.Key.SetPropertyBlock(pair.Value);
            }
        }

        void RestoreStopButtons()
        {
            foreach (KeyValuePair<Renderer, MaterialPropertyBlock> pair in m_StopButtonOriginalBlocks)
            {
                if (pair.Key != null)
                    pair.Key.SetPropertyBlock(pair.Value);
            }
            m_StopButtonOriginalBlocks.Clear();
        }

        void RestoreStopButton(Renderer renderer)
        {
            if (renderer != null && m_StopButtonOriginalBlocks.TryGetValue(renderer, out MaterialPropertyBlock block))
                renderer.SetPropertyBlock(block);
        }

        void RestoreWinningIconScales()
        {
            foreach (KeyValuePair<Transform, Vector3> pair in m_OriginalIconScales)
            {
                if (pair.Key != null)
                    pair.Key.localScale = pair.Value;
            }
            m_OriginalIconScales.Clear();
        }

        void RestoreFov()
        {
            if (!m_HasBaseHorizontalFov)
                return;

            CameraManager cameraManager = CameraManager.Instance;
            if (cameraManager != null && cameraManager.FOVFitter != null)
                cameraManager.FOVFitter.fieldOfViewDegree = m_BaseHorizontalFov;
        }

        static void ActivateEffect(VisualEffect effect)
        {
            if (effect != null && !effect.gameObject.activeSelf)
                effect.gameObject.SetActive(true);
        }

        void StopEffect(VisualEffect effect)
        {
            if (effect == null)
                return;

            effect.Stop();
            if (effect.gameObject != gameObject && effect.gameObject.activeSelf)
                effect.gameObject.SetActive(false);
        }
    }
}
