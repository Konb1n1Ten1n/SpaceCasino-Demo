#ifndef SPACE_CASINO_BUILD_VEGETATION_VAT_INCLUDED
#define SPACE_CASINO_BUILD_VEGETATION_VAT_INCLUDED

#if defined(_VEGETATION_VAT)
TEXTURE2D(_VegetationVatTex);
SAMPLER(sampler_VegetationVatTex);
#endif

// Blender で焼いた局所変位を全パスで同じ時刻に再生する。
float3 ApplyBuildVegetationVat(float3 positionOS, float2 vatUv)
{
#if defined(_VEGETATION_VAT)
    // オブジェクト原点の位相なので、同じ木の幹と葉は同期する。
    float3 originWS = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
    float phase = frac(sin(dot(originWS, float3(0.1271, 0.3117, 0.7419))) * 43758.5453);
    float frameCount = max(_VegetationVatFrameCount, 1.0);
    float duration = max(_VegetationVatDuration, 0.001);
    float frame = frac(_Time.y / duration + phase) * frameCount;
    float frame0 = floor(frame);
    float frame1 = frame0 + 1.0;
    frame1 = frame1 >= frameCount ? 0.0 : frame1;

    float3 offset0 = SAMPLE_TEXTURE2D_LOD(
        _VegetationVatTex, sampler_VegetationVatTex,
        float2(vatUv.x, (frame0 + 0.5) / frameCount), 0).xyz;
    float3 offset1 = SAMPLE_TEXTURE2D_LOD(
        _VegetationVatTex, sampler_VegetationVatTex,
        float2(vatUv.x, (frame1 + 0.5) / frameCount), 0).xyz;
    return positionOS + lerp(offset0, offset1, frac(frame));
#else
    return positionOS;
#endif
}

#endif
