#ifndef SPACE_CASINO_PLANET_OBJECT_LIGHTING_INCLUDED
#define SPACE_CASINO_PLANET_OBJECT_LIGHTING_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Shaders/Common/ScreenEffectsRim.hlsl"

half3 PlanetObjectLightContribution(Light light, half3 albedo, half3 normalWS)
{
    half ndotl = saturate(dot(normalWS, light.direction));
    return albedo * light.color * ndotl
        * light.distanceAttenuation * light.shadowAttenuation;
}

// Planet 以外のマテリアル使用箇所は従来の Unlit 表示を維持する。
half3 ApplyPlanetObjectLighting(half3 albedo, float3 positionWS,
    half3 normalWS, float4 positionCS)
{
    uint meshLayers = GetMeshRenderingLayer();
    if ((meshLayers & 2u) == 0u) return albedo;

    half3 color = albedo * 0.48h;
    Light mainLight = GetMainLight(TransformWorldToShadowCoord(positionWS));
    if (IsMatchingLightLayer(mainLight.layerMask, meshLayers))
        color += PlanetObjectLightContribution(mainLight, albedo, normalWS) * 0.52h;

    // Forward+ では _ADDITIONAL_LIGHTS が無効でもクラスタ内に局所光が入る。
    #if defined(_ADDITIONAL_LIGHTS) || USE_CLUSTER_LIGHT_LOOP
        InputData inputData = (InputData)0;
        inputData.positionWS = positionWS;
        inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(positionCS);
        uint pixelLightCount = GetAdditionalLightsCount();

        #if USE_CLUSTER_LIGHT_LOOP
        [loop]
        for (uint lightIndex = 0u;
             lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS);
             ++lightIndex)
        {
            CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
            Light light = GetAdditionalLight(lightIndex, positionWS);
            if (IsMatchingLightLayer(light.layerMask, meshLayers))
                color += PlanetObjectLightContribution(light, albedo, normalWS) * 0.52h;
        }
        #endif

        LIGHT_LOOP_BEGIN(pixelLightCount)
            Light light = GetAdditionalLight(lightIndex, positionWS);
            if (IsMatchingLightLayer(light.layerMask, meshLayers))
                color += PlanetObjectLightContribution(light, albedo, normalWS) * 0.52h;
        LIGHT_LOOP_END
    #endif

    #if defined(SCREEN_EFFECTS_HAS_EXISTING_RIM)
        return color;
    #else
        return color + ScreenEffectsRim(positionWS, normalWS, albedo);
    #endif
}

#endif
