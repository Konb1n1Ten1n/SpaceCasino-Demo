using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 描画品質設定（レンダースケール・影品質・エフェクト品質）を
/// URPアセットとVolumeプロファイルへ反映するユーティリティ。
/// SettingsData の値を唯一の入力とし、起動時と設定Apply時に呼ばれる。
/// </summary>
public static class GraphicsQualityApplier
{
    public const int MinRenderScalePercent = 50;
    public const int MaxRenderScalePercent = 100;

    /// <summary>
    /// SettingsData の描画品質関連の値を全て適用する
    /// </summary>
    public static void ApplyAll(SettingsData settings)
    {
        if (settings == null) return;

        ApplyRenderScale(settings.RenderScalePercent);
        ApplyShadowQuality(settings.ShadowQuality);
        ApplyEffectQuality(settings.EffectQuality);
    }

    static UniversalRenderPipelineAsset GetPipelineAsset()
    {
        // Quality Settings のオーバーライドがあればそちらを優先する
        var asset = (QualitySettings.renderPipeline ?? GraphicsSettings.defaultRenderPipeline)
            as UniversalRenderPipelineAsset;
        if (asset == null)
            Debug.LogWarning("[GraphicsQualityApplier] URPアセットが取得できません。描画品質を適用できませんでした");
        return asset;
    }

    /// <summary>レンダースケールを適用する（50〜100%）</summary>
    public static void ApplyRenderScale(int percent)
    {
        var asset = GetPipelineAsset();
        if (asset == null) return;

        asset.renderScale = Mathf.Clamp(percent, MinRenderScalePercent, MaxRenderScalePercent) / 100f;
    }

    /// <summary>影品質を適用する（0=高 / 1=中 / 2=低 / 3=オフ）</summary>
    public static void ApplyShadowQuality(int quality)
    {
        var asset = GetPipelineAsset();
        if (asset == null) return;

        switch (quality)
        {
            case 1: // 中
                asset.mainLightShadowmapResolution = 1024;
                asset.shadowCascadeCount = 2;
                asset.shadowDistance = 32f;
                break;
            case 2: // 低
                asset.mainLightShadowmapResolution = 512;
                asset.shadowCascadeCount = 1;
                asset.shadowDistance = 24f;
                break;
            case 3: // オフ（影距離0で影描画を実質無効化する）
                asset.mainLightShadowmapResolution = 512;
                asset.shadowCascadeCount = 1;
                asset.shadowDistance = 0f;
                break;
            default: // 高（PC_RPAsset の現行値と同一）
                asset.mainLightShadowmapResolution = 2048;
                asset.shadowCascadeCount = 4;
                asset.shadowDistance = 80f;
                break;
        }
    }

    /// <summary>
    /// 現在適用中のエフェクト品質（0=高 / 1=低 / 2=オフ）。
    /// BGMリアクティブ演出でGPU負荷の高い追加パーティクルの抑制判定に使う。
    /// 既定値は 0（高）で、未Apply時も安全側（フル演出）に倒れる。
    /// </summary>
    public static int CurrentEffectQuality { get; private set; }

    /// <summary>エフェクト品質を適用する（0=高 / 1=低 / 2=オフ）</summary>
    public static void ApplyEffectQuality(int quality)
    {
        CurrentEffectQuality = quality;

        var asset = GetPipelineAsset();
        VolumeProfile profile = asset != null ? asset.volumeProfile : null;
        if (profile == null || !profile.TryGet(out Bloom bloom))
        {
            Debug.LogWarning("[GraphicsQualityApplier] Bloom を含むVolumeプロファイルが取得できません。エフェクト品質を適用できませんでした");
            return;
        }

        switch (quality)
        {
            case 1: // 低（Bloom低品質。SSAOとシーンカラーコピーは無効化）
                bloom.active = true;
                bloom.highQualityFiltering.Override(false);
                bloom.maxIterations.Override(3);
                SetSsaoActive(asset, false);
                SetSceneColorCopyEnabled(asset, false);
                break;
            case 2: // オフ
                bloom.active = false;
                SetSsaoActive(asset, false);
                SetSceneColorCopyEnabled(asset, false);
                break;
            default: // 高（SampleSceneProfile の現行値と同一）
                bloom.active = true;
                bloom.highQualityFiltering.Override(true);
                bloom.maxIterations.Override(6);
                SetSsaoActive(asset, true);
                SetSceneColorCopyEnabled(asset, true);
                break;
        }
    }

    static readonly int SceneColorDisabledProperty = Shader.PropertyToID("_GlobalSceneColorDisabled");

    /// <summary>
    /// SSAO Renderer Feature の有効/無効を切り替える。
    /// ScreenSpaceAmbientOcclusionSettings は internal のため、品質値には触れず SetActive のみ行う
    /// </summary>
    static void SetSsaoActive(UniversalRenderPipelineAsset asset, bool active)
    {
        if (asset == null) return;

        foreach (ScriptableRendererData rendererData in asset.rendererDataList)
        {
            if (rendererData == null) continue;

            foreach (ScriptableRendererFeature feature in rendererData.rendererFeatures)
            {
                if (feature is ScreenSpaceAmbientOcclusion)
                {
                    feature.SetActive(active);
                }
            }
        }
    }

    /// <summary>
    /// シーンカラーコピー（_CameraOpaqueTexture）の生成を切り替える。
    /// 使用箇所はオーク樹木（sha_OakFoliage）の屈折表現のみのため、
    /// 無効時はグローバルフラグでシェーダー側をフォールバックさせる
    /// </summary>
    static void SetSceneColorCopyEnabled(UniversalRenderPipelineAsset asset, bool enabled)
    {
        if (asset != null)
        {
            asset.supportsCameraOpaqueTexture = enabled;
        }

        // 0=屈折あり（既定） / 1=フォールバック。シェーダー未設定時の既定値0で屈折側になるよう「無効フラグ」で持つ
        Shader.SetGlobalFloat(SceneColorDisabledProperty, enabled ? 0f : 1f);
    }
}
