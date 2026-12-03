#ifndef SPACE_CASINO_BUILD_PLACEMENT_HOLOGRAM_FUNCTIONS_INCLUDED
#define SPACE_CASINO_BUILD_PLACEMENT_HOLOGRAM_FUNCTIONS_INCLUDED

float BuildHologramHash(float2 p)
{
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123);
}

float BuildHologramNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);

    float a = BuildHologramHash(i);
    float b = BuildHologramHash(i + float2(1.0, 0.0));
    float c = BuildHologramHash(i + float2(0.0, 1.0));
    float d = BuildHologramHash(i + float2(1.0, 1.0));

    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

float BuildHologramTime()
{
    return _BuildHologramPreviewTime >= 0.0 ? _BuildHologramPreviewTime : _Time.y;
}

float BuildHologramScanBand(float coord, float sharpness)
{
    float scanFrac = frac(coord);
    float leadingLine = 1.0 - smoothstep(0.02, sharpness, scanFrac);
    float trailingGlow = smoothstep(0.78, 1.0, scanFrac) * 0.25;
    return saturate(leadingLine + trailingGlow);
}

float3 ApplyBuildHologramVertexOffset(float3 positionOS, float3 positionWS)
{
    // _BuildHologramMode <= 0 のとき、以下の全計算は最終的に *mode で0倍されるため、
    // 結果は必ず positionWS と一致する。配置プレビュー中以外は無条件でスキップする。
    if (_BuildHologramMode <= 0.0)
        return positionWS;

    float mode = saturate(_BuildHologramMode);
    float time = BuildHologramTime();
    float timeSlice = floor(time * 18.0 * max(0.01, _BuildHologramNoiseSpeed));
    float slice = floor((positionOS.y + positionOS.x * 0.21) * max(1.0, _BuildHologramScanLineDensity));
    float randomValue = BuildHologramHash(float2(slice, timeSlice));
    float activeSlice = step(0.74, randomValue);
    float offsetAmount = (randomValue - 0.5) * _BuildHologramGlitchStrength * activeSlice * mode;

    float verticalJitter = sin((time * 9.0 * _BuildHologramNoiseSpeed) + positionOS.y * 8.0) * offsetAmount * 0.25;
    return positionWS + float3(offsetAmount, verticalJitter, -offsetAmount * 0.35);
}

float3 BuildHologramTransformObjectToWorld(float3 positionOS)
{
    float3 positionWS = TransformObjectToWorld(positionOS);
    return ApplyBuildHologramVertexOffset(positionOS, positionWS);
}

float4 BuildHologramTransformObjectToHClip(float3 positionOS)
{
    return TransformWorldToHClip(BuildHologramTransformObjectToWorld(positionOS));
}

half4 ApplyBuildHologram(half4 sourceColor, float3 positionOS)
{
    // _BuildHologramMode <= 0 のとき、finalColor/finalAlpha は lerp(x, y, 0) により
    // 必ず sourceColor と一致する。配置プレビュー中以外は無条件でスキップする。
    if (_BuildHologramMode <= 0.0)
        return sourceColor;

    float mode = saturate(_BuildHologramMode);
    float invalid = saturate(_BuildHologramInvalid);
    float speed = max(0.01, _BuildHologramNoiseSpeed);
    float density = max(1.0, _BuildHologramScanLineDensity);
    float time = BuildHologramTime();
    float sharpness = clamp(_BuildHologramScanLineSharpness, 0.02, 0.5);
    float scanOpacity = saturate(_BuildHologramScanLineOpacity);
    float surfaceBlend = saturate(_BuildHologramSurfaceBlend);

    float scanTime = time * speed * 4.0;
    float3 scanCoord = positionOS * density + scanTime;
    float scanLineX = BuildHologramScanBand(scanCoord.x, sharpness);
    float scanLineY = BuildHologramScanBand(scanCoord.y, sharpness);
    float scanLineZ = BuildHologramScanBand(scanCoord.z, sharpness);
    float axisScanLine = max(max(scanLineX, scanLineY), scanLineZ);
    float radialScanLine = BuildHologramScanBand(length(positionOS) * density + scanTime, sharpness);
    float scanLine = lerp(scanLineY, max(axisScanLine, radialScanLine), surfaceBlend) * scanOpacity;

    float2 noiseUv = positionOS.xz * max(0.01, _BuildHologramNoiseScale);
    noiseUv += float2(time * speed * 1.7, -time * speed * 1.1);
    float noiseValue = BuildHologramNoise(noiseUv);
    float blockNoise = step(0.82, BuildHologramNoise(floor(noiseUv * 0.45) + floor(time * speed * 10.0)));

    half3 hologramColor = lerp(_BuildHologramColor.rgb, _BuildHologramInvalidColor.rgb, invalid);
    half3 sourceTint = lerp(sourceColor.rgb, hologramColor, 0.72);
    half3 glow = hologramColor * ((scanLine * _BuildHologramScanLineIntensity) + noiseValue * 0.28 + blockNoise * _BuildHologramBlockNoiseAmount);
    half3 finalColor = lerp(sourceColor.rgb, sourceTint + glow, mode);

    float flicker = lerp(0.72, 1.0, noiseValue) - blockNoise * 0.12;
    float hologramAlpha = saturate(_BuildHologramAlpha * flicker + scanLine * 0.08 * scanOpacity);
    float finalAlpha = lerp(sourceColor.a, hologramAlpha, mode);

    // ---- 下からの実体化（設置直後のリビール）----
    // _BuildHologramReveal < 0 のときは無効（従来のプレビュー表示のまま）。
    // 0→1 に上げると、オブジェクトの下端（_BuildHologramRevealMinY）から上端
    // （_BuildHologramRevealMaxY）へ「実体化のライン」が上がり、ラインより下は元マテリアル、
    // 上はホログラムのまま。境目には明るい帯を出して「物質化している」感じを足す。
    if (_BuildHologramReveal >= 0.0)
    {
        float span = max(1e-4, _BuildHologramRevealMaxY - _BuildHologramRevealMinY);
        float revealLine = lerp(_BuildHologramRevealMinY, _BuildHologramRevealMaxY, saturate(_BuildHologramReveal));
        float materialized = step(positionOS.y, revealLine); // 1 = ラインより下 = 実体化済み
        float band = 1.0 - saturate(abs(positionOS.y - revealLine) / (span * 0.05));

        finalColor = lerp(finalColor, sourceColor.rgb, materialized) + hologramColor * band * 0.6;
        finalAlpha = lerp(finalAlpha, sourceColor.a, materialized);
        finalAlpha = max(finalAlpha, band * 0.5);
    }

    return half4(finalColor, finalAlpha);
}

#endif
