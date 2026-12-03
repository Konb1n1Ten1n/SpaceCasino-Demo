// カジノ惑星 Outer_Sea 用のフォトリアル海面シェーダー（FFT版）。
// ・波は CasinoPlanetSeaFFTSimulation が Compute Shader で回している Tessendorf FFT 海洋
// ・平面のFFTタイルは「下極中心の方位等距展開」で球面キャップへ写像する（atan2 を使わないので継ぎ目が無い）
// ・屈折・水中吸収・SSR は CasinoPlanetSeaCaptureFeature が公開する自前のカラー／深度を読む
//   （このプロジェクトでは URP 標準の _CameraOpaqueTexture / _CameraDepthTexture が届かない）
// ・現行のトゥーン版 CasinoPlanetSea.shader とは別物。あちらは変更していない
Shader "Custom/SpaceCasino/CasinoPlanetSeaFFT"
{
    Properties
    {
        [Header(Water Body)]
        // 水中で散乱して戻ってくる光の色。浅い海の「明るい青緑」はほぼこれで決まる
        [HDR] _ScatterColor("Scatter Color", Color) = (0.043, 0.235, 0.243, 1)
        // 各チャンネルの消散係数[1/m]。赤が最も早く消えるので R を大きくする
        _ExtinctionColor("Extinction (per channel)", Color) = (0.45, 0.09, 0.055, 1)
        _ExtinctionScale("Extinction Scale", Range(0.01, 4)) = 1
        _MaxPathLength("Max Path Length (m)", Range(0.5, 40)) = 12

        [Space(10)][Header(Refraction)]
        _RefractionStrength("Refraction Strength", Range(0, 0.2)) = 0.045

        [Space(10)][Header(Waves)]
        _DisplacementScale("Displacement Scale", Range(0, 3)) = 1
        _DetailNormalStrength("Detail Normal Strength", Range(0, 3)) = 1
        _DetailFadeDistance("Detail Fade Distance (m)", Range(2, 200)) = 45
        // 汀線からこの距離までで振幅を 0 へ落とす（陸の突き抜け防止）
        _FadeShoreDistance("Fade Shore Distance (m)", Range(0.1, 30)) = 3
        _FadeDepth("Fade Depth (m)", Range(0.1, 6)) = 1

        [Space(10)][Header(Specular)]
        _RoughnessNear("Roughness Near", Range(0.002, 0.5)) = 0.035
        _RoughnessFar("Roughness Far", Range(0.002, 0.6)) = 0.22
        _RoughnessDistance("Roughness Distance (m)", Range(2, 200)) = 40
        _SpecularStrength("Specular Strength", Range(0, 8)) = 2.2

        [Space(10)][Header(Reflection)]
        _ReflectionStrength("Reflection Strength", Range(0, 1)) = 1
        _SkyReflectionMip("Sky Reflection Mip", Range(0, 6)) = 0.5
        _SsrMaxDistance("SSR Max Distance (m)", Range(4, 200)) = 60
        _SsrStepCount("SSR Step Count", Range(4, 48)) = 20
        _SsrThickness("SSR Thickness (m)", Range(0.05, 4)) = 0.6
        _SsrEdgeFade("SSR Edge Fade", Range(0.01, 0.4)) = 0.12

        [Space(10)][Header(Subsurface)]
        [HDR] _SubsurfaceColor("Subsurface Color", Color) = (0.106, 0.427, 0.373, 1)
        _SubsurfaceStrength("Subsurface Strength", Range(0, 4)) = 1.2
        _SubsurfacePower("Subsurface Power", Range(1, 16)) = 4
        _SubsurfaceHeightBias("Subsurface Height Bias", Range(0, 3)) = 1

        [Space(10)][Header(Foam)]
        _FoamColor("Foam Color", Color) = (0.925, 0.957, 0.965, 1)
        _FoamStrength("Foam Strength", Range(0, 3)) = 1
        _ShoreFoamWidth("Shore Foam Width (m)", Range(0.1, 20)) = 3
        _ShoreFoamSoftness("Shore Foam Softness", Range(0.001, 1)) = 0.35

        [Space(10)][Header(Ambient)]
        _AmbientStrength("Ambient Strength", Range(0, 2)) = 0.5
    }

    SubShader
    {
        Tags
        {
            "RenderType"     = "Opaque"
            "Queue"          = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        HLSLINCLUDE
        #if defined(_FORWARD_PLUS) && !defined(_CLUSTER_LIGHT_LOOP)
            #define _CLUSTER_LIGHT_LOOP 1
        #endif
        #define UNIVERSAL_FORWARD_PLUS_KEYWORD_DEPRECATED_INCLUDED
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // SRP Batcher 互換のため、全パスで同じ UnityPerMaterial CBUFFER を共有する
        CBUFFER_START(UnityPerMaterial)
            half4 _ScatterColor;
            half4 _ExtinctionColor;
            half  _ExtinctionScale;
            half  _MaxPathLength;
            half  _RefractionStrength;
            half  _DisplacementScale;
            half  _DetailNormalStrength;
            half  _DetailFadeDistance;
            half  _FadeShoreDistance;
            half  _FadeDepth;
            half  _RoughnessNear;
            half  _RoughnessFar;
            half  _RoughnessDistance;
            half  _SpecularStrength;
            half  _ReflectionStrength;
            half  _SkyReflectionMip;
            half  _SsrMaxDistance;
            half  _SsrStepCount;
            half  _SsrThickness;
            half  _SsrEdgeFade;
            half4 _SubsurfaceColor;
            half  _SubsurfaceStrength;
            half  _SubsurfacePower;
            half  _SubsurfaceHeightBias;
            half4 _FoamColor;
            half  _FoamStrength;
            half  _ShoreFoamWidth;
            half  _ShoreFoamSoftness;
            half  _AmbientStrength;
        CBUFFER_END

        // ── 第2段階が公開するシミュレーション結果 ────────────────
        TEXTURE2D_ARRAY(_CasinoSeaDisplacement);
        SAMPLER(sampler_CasinoSeaDisplacement);
        TEXTURE2D_ARRAY(_CasinoSeaDerivatives);
        SAMPLER(sampler_CasinoSeaDerivatives);
        TEXTURE2D_ARRAY(_CasinoSeaTurbulence);
        SAMPLER(sampler_CasinoSeaTurbulence);

        float4 _CasinoSeaLengthScales;   // x=カスケード0, y=カスケード1 のタイル長[m]
        float  _CasinoSeaSimValid;

        // ── 第1段階が公開するキャプチャ ──────────────────────────
        TEXTURE2D_X(_CasinoSeaOpaqueColor);
        SAMPLER(sampler_CasinoSeaOpaqueColor);
        TEXTURE2D_X(_CasinoSeaOpaqueDepth);
        SAMPLER(sampler_CasinoSeaOpaqueDepth);
        float  _CasinoSeaCaptureValid;
        float  _PlanetReflectionCapture;

        // ─────────────────────────────────────────────────────────
        // 球面 ⇄ 平面（下極中心の方位等距展開）
        // ─────────────────────────────────────────────────────────
        struct CasinoSeaFrame
        {
            float3 radialOS;         // 惑星中心から外向きの単位ベクトル
            float3 meridianOS;       // θ が増える向き（＝岸へ向かう向き）の単位接ベクトル
            float3 azimuthOS;        // 方位方向の単位接ベクトル
            float2 planeUV;          // 方位等距展開した平面座標[m]
            float2 azimuthDir;       // 平面上での「極から外向き」の単位方向
            float  metricAzimuth;    // sinθ/θ。平面→球面の方位方向スケール
        };

        CasinoSeaFrame GetCasinoSeaFrame(float3 positionOS)
        {
            CasinoSeaFrame frame;

            float radius = max(length(positionOS), 1e-4);
            frame.radialOS = positionOS / radius;

            // 下極（−Y）からの極角
            float cosTheta = clamp(-frame.radialOS.y, -1.0, 1.0);
            float sinTheta = sqrt(saturate(1.0 - cosTheta * cosTheta));
            float theta = acos(cosTheta);
            float arcLength = radius * theta;

            // 経度は単位ベクトルだけで扱う（atan2 を使わないので継ぎ目も極の特異点も出ない）
            float2 horizontal = float2(positionOS.x, positionOS.z);
            float horizontalLength = length(horizontal);
            frame.azimuthDir = (horizontalLength > 1e-5)
                ? (horizontal / horizontalLength)
                : float2(1.0, 0.0);

            frame.planeUV = arcLength * frame.azimuthDir;

            frame.meridianOS = float3(
                frame.azimuthDir.x * cosTheta,
                sinTheta,
                frame.azimuthDir.y * cosTheta);
            frame.azimuthOS = float3(-frame.azimuthDir.y, 0.0, frame.azimuthDir.x);

            // θ→0 で 1 に収束する。sinc の形なので極でも連続
            frame.metricAzimuth = (theta > 1e-4) ? (sinTheta / theta) : 1.0;
            return frame;
        }

        // 平面上のベクトルを球面の接ベクトルへ写す（方位成分に metricAzimuth を掛ける）
        float3 CasinoSeaPlaneVectorToSurface(CasinoSeaFrame frame, float2 planeVector)
        {
            float radialPart = dot(planeVector, frame.azimuthDir);
            float tangentPart = dot(planeVector, float2(-frame.azimuthDir.y, frame.azimuthDir.x));
            return frame.meridianOS * radialPart
                 + frame.azimuthOS * (tangentPart * frame.metricAzimuth);
        }

        // 平面上の勾配を球面の接ベクトルへ写す（方位成分は metricAzimuth で割る）
        float3 CasinoSeaPlaneGradientToSurface(CasinoSeaFrame frame, float2 planeGradient)
        {
            float radialPart = dot(planeGradient, frame.azimuthDir);
            float tangentPart = dot(planeGradient, float2(-frame.azimuthDir.y, frame.azimuthDir.x));
            return frame.meridianOS * radialPart
                 + frame.azimuthOS * (tangentPart / max(frame.metricAzimuth, 1e-3));
        }

        // 汀線と浅瀬で波を寝かせる係数。両方 Blender が UV0 に焼き込んだ実寸[m]
        float CasinoSeaWaveFade(float waterDepth, float shoreDistance)
        {
            float byShore = smoothstep(0.0, max(_FadeShoreDistance, 1e-3), shoreDistance);
            float byDepth = saturate(waterDepth / max(_FadeDepth, 1e-3));
            return byShore * byDepth;
        }

        // 変位を適用する。3パスすべてがこの関数だけを呼ぶ
        float3 ApplyCasinoSeaDisplacement(float3 positionOS, float waterDepth, float shoreDistance, out float fade)
        {
            fade = CasinoSeaWaveFade(waterDepth, shoreDistance);

            if (_CasinoSeaSimValid < 0.5 || fade <= 0.0)
            {
                return positionOS;
            }

            CasinoSeaFrame frame = GetCasinoSeaFrame(positionOS);

            // カスケード0（大うねり）だけを頂点変位に使う。
            // メッシュの頂点間隔は約1.82mなので、カスケード1の短波長は変位にできない
            float2 uv = frame.planeUV / max(_CasinoSeaLengthScales.x, 1e-3);
            float4 displacement = SAMPLE_TEXTURE2D_ARRAY_LOD(
                _CasinoSeaDisplacement, sampler_CasinoSeaDisplacement, uv, 0, 0);

            float amount = _DisplacementScale * fade;
            float3 horizontalOS = CasinoSeaPlaneVectorToSurface(frame, displacement.xz);
            return positionOS + frame.radialOS * (displacement.y * amount) + horizontalOS * amount;
        }
        ENDHLSL

        // ─────────────────────────────────────────────────────────
        // ForwardLit
        // ─────────────────────────────────────────────────────────
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            ZTest LEqual
            Cull Back
            Blend Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                // Blender が焼き込んだ実寸。uv.x = 水深[m] / uv.y = 汀線までの距離[m]
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float4 positionNDC : TEXCOORD1;
                float3 positionOS  : TEXCOORD2;   // 変位後。フレーム再構築に使う
                half4  waveData    : TEXCOORD3;   // x=水深 y=汀線距離 z=fade w=未使用
                half   fogFactor   : TEXCOORD4;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;

                float fade;
                float3 displacedOS = ApplyCasinoSeaDisplacement(
                    input.positionOS.xyz, input.uv.x, input.uv.y, fade);

                VertexPositionInputs positionInputs = GetVertexPositionInputs(displacedOS);
                output.positionCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.positionNDC = positionInputs.positionNDC;
                output.positionOS = displacedOS;
                output.waveData = half4((half)input.uv.x, (half)input.uv.y, (half)fade, 0.0h);
                output.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);
                return output;
            }

            // 変位後の面法線を微分マップから組み立てる
            half3 GetCasinoSeaNormalWS(
                CasinoSeaFrame frame,
                float fade,
                float viewDistance,
                out half foamFromWaves)
            {
                foamFromWaves = 0.0h;

                if (_CasinoSeaSimValid < 0.5)
                {
                    return (half3)SafeNormalize(TransformObjectToWorldNormal(frame.radialOS));
                }

                float2 uv0 = frame.planeUV / max(_CasinoSeaLengthScales.x, 1e-3);
                float2 uv1 = frame.planeUV / max(_CasinoSeaLengthScales.y, 1e-3);

                float4 derivatives0 = SAMPLE_TEXTURE2D_ARRAY(
                    _CasinoSeaDerivatives, sampler_CasinoSeaDerivatives, uv0, 0);
                float4 derivatives1 = SAMPLE_TEXTURE2D_ARRAY(
                    _CasinoSeaDerivatives, sampler_CasinoSeaDerivatives, uv1, 1);

                // choppiness で水平方向が潰れている分を補正する（高さ場のままでは正しくない）
                float2 slope0 = derivatives0.xy / (1.0 + abs(derivatives0.zw));
                float2 slope1 = derivatives1.xy / (1.0 + abs(derivatives1.zw));

                // 細かい方は遠距離でエイリアスするのでフェードさせる
                float detailWeight = _DetailNormalStrength
                    * saturate(1.0 - viewDistance / max(_DetailFadeDistance, 1e-3));

                float2 planeGradient = (slope0 + slope1 * detailWeight) * fade;
                float3 gradientOS = CasinoSeaPlaneGradientToSurface(frame, planeGradient);
                float3 normalOS = SafeNormalize(frame.radialOS - gradientOS);

                float turbulence0 = SAMPLE_TEXTURE2D_ARRAY(
                    _CasinoSeaTurbulence, sampler_CasinoSeaTurbulence, uv0, 0).r;
                float turbulence1 = SAMPLE_TEXTURE2D_ARRAY(
                    _CasinoSeaTurbulence, sampler_CasinoSeaTurbulence, uv1, 1).r;
                // 泡には detailWeight（法線用の距離フェード）を掛けない。
                // 掛けると遠景で泡だけが消えて、海が一様な板に見えてしまう
                foamFromWaves = (half)saturate(max(turbulence0, turbulence1) * _FoamStrength * fade);

                return (half3)SafeNormalize(TransformObjectToWorldNormal(normalOS));
            }

            // 自前キャプチャから線形視点深度[m]を読む。
            // SSR のレイマーチから呼ばれるため、暗黙の LOD（偏微分）を使ってはいけない
            // （反復数が可変のループ内では偏微分が未定義になる）。キャプチャはミップ無しの
            // 等倍スクリーンテクスチャなので LOD 0 固定が正しい
            float SampleCapturedEyeDepth(float2 screenUV)
            {
                return SAMPLE_TEXTURE2D_X_LOD(
                    _CasinoSeaOpaqueDepth, sampler_CasinoSeaOpaqueDepth, screenUV, 0).r;
            }

            half3 SampleCapturedColor(float2 screenUV)
            {
                return SAMPLE_TEXTURE2D_X_LOD(
                    _CasinoSeaOpaqueColor, sampler_CasinoSeaOpaqueColor, screenUV, 0).rgb;
            }

            // スクリーン空間レイマーチ。当たれば色を返し、confidence に信頼度を入れる
            half3 TraceScreenSpaceReflection(
                float3 positionWS,
                half3 reflectDirectionWS,
                float surfaceEyeDepth,
                out half confidence)
            {
                confidence = 0.0h;

                if (_CasinoSeaCaptureValid < 0.5 || _PlanetReflectionCapture > 0.5)
                {
                    return (half3)0.0h;
                }

                int stepCount = (int)max(_SsrStepCount, 4.0h);
                float stepLength = _SsrMaxDistance / stepCount;
                float previousDistance = 0.0;
                float4 originCS = TransformWorldToHClip(positionWS);
                float2 originUV = originCS.xy / originCS.w * 0.5 + 0.5;
                #if UNITY_UV_STARTS_AT_TOP
                    originUV.y = 1.0 - originUV.y;
                #endif
                float previousDifference = surfaceEyeDepth - SampleCapturedEyeDepth(originUV);

                UNITY_LOOP
                for (int i = 1; i <= stepCount; i++)
                {
                    float3 samplePositionWS = positionWS + reflectDirectionWS * (stepLength * i);
                    float4 samplePositionCS = TransformWorldToHClip(samplePositionWS);

                    if (samplePositionCS.w <= 1e-4)
                    {
                        break;
                    }

                    float2 sampleUV = samplePositionCS.xy / samplePositionCS.w * 0.5 + 0.5;
                    #if UNITY_UV_STARTS_AT_TOP
                        sampleUV.y = 1.0 - sampleUV.y;
                    #endif

                    if (any(sampleUV < 0.0) || any(sampleUV > 1.0))
                    {
                        break;
                    }

                    float rayEyeDepth = samplePositionCS.w;
                    float sceneEyeDepth = SampleCapturedEyeDepth(sampleUV);
                    float difference = rayEyeDepth - sceneEyeDepth;
                    float lowerDistance = previousDistance;
                    float lowerDifference = previousDifference;
                    // 棄却した候補も直前サンプルとして残し、探索区間を広げない。
                    previousDistance = stepLength * i;
                    previousDifference = difference;

                    // 大きな歩幅で表面を通り越した場合も、元の表面位置まで戻す。
                    if (difference > 0.0 && difference < _SsrThickness + stepLength)
                    {
                        float lower = lowerDistance;
                        float upper = stepLength * i;
                        // 前後の深度差が境界を挟むときだけ二分探索する。
                        if (lowerDifference <= 0.0)
                        {
                            [unroll]
                            for (int refinement = 0; refinement < 6; refinement++)
                            {
                                float middle = (lower + upper) * 0.5;
                                float4 refinedCS = TransformWorldToHClip(positionWS + reflectDirectionWS * middle);
                                float2 refinedUV = refinedCS.xy / refinedCS.w * 0.5 + 0.5;
                                #if UNITY_UV_STARTS_AT_TOP
                                    refinedUV.y = 1.0 - refinedUV.y;
                                #endif
                                float refinedDepth = SampleCapturedEyeDepth(refinedUV);
                                if (refinedCS.w > refinedDepth) upper = middle;
                                else lower = middle;
                            }
                            float4 hitCS = TransformWorldToHClip(positionWS + reflectDirectionWS * upper);
                            sampleUV = hitCS.xy / hitCS.w * 0.5 + 0.5;
                            #if UNITY_UV_STARTS_AT_TOP
                                sampleUV.y = 1.0 - sampleUV.y;
                            #endif
                            sceneEyeDepth = SampleCapturedEyeDepth(sampleUV);
                            difference = hitCS.w - sceneEyeDepth;
                        }
                        if (difference > _SsrThickness) continue;
                        // 反射元より手前のものには当てない（自己反射の破綻を防ぐ）
                        if (sceneEyeDepth > surfaceEyeDepth * 0.98)
                        {
                            float2 edge = min(sampleUV, 1.0 - sampleUV);
                            half edgeFade = (half)saturate(min(edge.x, edge.y) / max(_SsrEdgeFade, 1e-3));
                            confidence = edgeFade;
                            return SampleCapturedColor(sampleUV);
                        }
                    }
                }

                return (half3)0.0h;
            }

            // GGX スペキュラ（主光源のみ）
            half3 SpecularGGX(half3 normalWS, half3 viewDirectionWS, half3 lightDirectionWS, half roughness, half3 f0)
            {
                half3 halfDirection = SafeNormalize(lightDirectionWS + viewDirectionWS);
                half ndoth = saturate(dot(normalWS, halfDirection));
                half ndotl = saturate(dot(normalWS, lightDirectionWS));
                half ndotv = saturate(dot(normalWS, viewDirectionWS));
                half vdoth = saturate(dot(viewDirectionWS, halfDirection));

                half alpha = max(roughness * roughness, 1e-4h);
                half alpha2 = alpha * alpha;

                half denominator = ndoth * ndoth * (alpha2 - 1.0h) + 1.0h;
                half distribution = alpha2 / max(PI * denominator * denominator, 1e-6h);

                half k = alpha * 0.5h;
                half visibility = 1.0h / max((ndotl * (1.0h - k) + k) * (ndotv * (1.0h - k) + k), 1e-4h);

                half3 fresnel = f0 + (1.0h - f0) * pow(1.0h - vdoth, 5.0h);
                return distribution * visibility * 0.25h * fresnel * ndotl;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float waterDepthBaked = max((float)input.waveData.x, 0.0);
                float shoreDistance   = max((float)input.waveData.y, 0.0);
                float fade            = saturate((float)input.waveData.z);

                float viewDistance = max(input.positionNDC.w, 1e-4);
                float2 screenUV = input.positionNDC.xy / viewDistance;

                CasinoSeaFrame frame = GetCasinoSeaFrame(input.positionOS);

                half foamFromWaves;
                half3 normalWS = GetCasinoSeaNormalWS(frame, fade, viewDistance, foamFromWaves);
                half3 viewDirectionWS = (half3)GetWorldSpaceNormalizeViewDir(input.positionWS);
                half ndotv = saturate(dot(normalWS, viewDirectionWS));

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half3 lightDirectionWS = (half3)mainLight.direction;
                half3 lightColor = (half3)(mainLight.color * mainLight.shadowAttenuation);

                // ── 水中を通ってきた光 ────────────────────────────
                // 自前キャプチャがあれば実際の水柱長を使う。無ければ焼き込み水深で近似する
                float pathLength;
                if (_CasinoSeaCaptureValid > 0.5 && _PlanetReflectionCapture < 0.5)
                {
                    float sceneEyeDepth = SampleCapturedEyeDepth(screenUV);
                    pathLength = max(sceneEyeDepth - viewDistance, 0.0);
                }
                else
                {
                    pathLength = waterDepthBaked / max(ndotv, 0.2h);
                }
                pathLength = min(pathLength, (float)_MaxPathLength);

                // 屈折。水柱が長いほど大きくずらす
                half3 refractedColor;
                if (_CasinoSeaCaptureValid > 0.5 && _PlanetReflectionCapture < 0.5)
                {
                    float2 offset = (float2)(normalWS.xz - frame.radialOS.xz)
                        * _RefractionStrength * saturate(pathLength * 0.35);
                    float2 refractedUV = saturate(screenUV + offset);

                    // ずらした先が水面より手前なら、ずらさない位置へ戻す（定番の破綻対策）
                    float refractedSceneDepth = SampleCapturedEyeDepth(refractedUV);
                    refractedUV = (refractedSceneDepth < viewDistance) ? screenUV : refractedUV;
                    refractedColor = SampleCapturedColor(refractedUV);
                }
                else
                {
                    refractedColor = (half3)_ScatterColor.rgb;
                }

                // ビア＝ランベルトの吸収と、水中で散乱して戻る光
                half3 extinction = (half3)_ExtinctionColor.rgb * _ExtinctionScale;
                half3 transmittance = exp(-extinction * (half)pathLength);
                half3 waterColor = refractedColor * transmittance
                    + (half3)_ScatterColor.rgb * (1.0h - transmittance) * (lightColor + _AmbientStrength);

                // ── サブサーフェス散乱（波の背面が光る） ──────────
                half backLight = pow(saturate(dot(viewDirectionWS, -lightDirectionWS)), _SubsurfacePower);
                half subsurfaceMask = saturate(_SubsurfaceHeightBias * foamFromWaves + backLight);
                waterColor += (half3)_SubsurfaceColor.rgb * (backLight * subsurfaceMask * _SubsurfaceStrength) * lightColor;

                // ── 反射 ───────────────────────────────────────────
                half distanceRoughness = (half)saturate(viewDistance / max(_RoughnessDistance, 1e-3h));
                half roughness = lerp(_RoughnessNear, _RoughnessFar, distanceRoughness);

                half3 reflectDirectionWS = reflect(-viewDirectionWS, normalWS);
                half3 skyColor = GlossyEnvironmentReflection(reflectDirectionWS, input.positionWS,
                    saturate(max(roughness, _SkyReflectionMip / 6.0h)), 1.0h,
                    GetNormalizedScreenSpaceUV(input.positionCS));

                half ssrConfidence;
                half3 ssrColor = TraceScreenSpaceReflection(
                    input.positionWS, reflectDirectionWS, viewDistance, ssrConfidence);
                half3 reflection = lerp(skyColor, ssrColor, ssrConfidence);

                // 水のフレネル（F0 = 0.02）
                half3 f0 = (half3)0.02h;
                half fresnel = 0.02h + 0.98h * pow(1.0h - ndotv, 5.0h);
                half3 color = lerp(waterColor, reflection, saturate(fresnel * _ReflectionStrength));

                // ── 太陽のスペキュラ ──────────────────────────────
                color += SpecularGGX(normalWS, viewDirectionWS, lightDirectionWS, roughness, f0)
                    * lightColor * _SpecularStrength;

                // ── 泡 ─────────────────────────────────────────────
                half shoreFoam = (half)smoothstep(
                    0.0, 1.0, 1.0 - saturate(shoreDistance / max(_ShoreFoamWidth, 1e-3)));
                shoreFoam = (half)smoothstep(1.0h - _ShoreFoamSoftness, 1.0h, shoreFoam + foamFromWaves * 0.35h);
                half foam = saturate(max(foamFromWaves, shoreFoam));

                // 環境光の扱いは水面（lightColor + _AmbientStrength）と揃える。
                // ここだけ SampleSH×_AmbientStrength にすると暗いシーンで泡が水面より暗くなり、
                // 白い泡としてまったく読めなくなる
                half3 foamLit = (half3)_FoamColor.rgb
                    * (lightColor * saturate(dot(normalWS, lightDirectionWS)) + _AmbientStrength);
                color = lerp(color, foamLit, foam);

                color = MixFog(color, input.fogFactor);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }

        // ─────────────────────────────────────────────────────────
        // ShadowCaster（同じ頂点変位を複製しないと影だけ波打たない）
        // ─────────────────────────────────────────────────────────
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma target 4.5
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
            };

            ShadowVaryings ShadowVert(ShadowAttributes input)
            {
                ShadowVaryings output;

                float fade;
                float3 displacedOS = ApplyCasinoSeaDisplacement(
                    input.positionOS.xyz, input.uv.x, input.uv.y, fade);

                float3 positionWS = TransformObjectToWorld(displacedOS);
                float3 normalWS = TransformObjectToWorldNormal(SafeNormalize(displacedOS));

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                output.positionCS = TransformWorldToHClip(
                    ApplyShadowBias(positionWS, normalWS, lightDirectionWS));

                #if UNITY_REVERSED_Z
                    output.positionCS.z = min(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    output.positionCS.z = max(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                return output;
            }

            half4 ShadowFrag(ShadowVaryings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        // ─────────────────────────────────────────────────────────
        // DepthOnly（互換のため用意する。Transparent キューなので通常は呼ばれない）
        // ─────────────────────────────────────────────────────────
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma target 4.5

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
            };

            DepthVaryings DepthVert(DepthAttributes input)
            {
                DepthVaryings output;

                float fade;
                float3 displacedOS = ApplyCasinoSeaDisplacement(
                    input.positionOS.xyz, input.uv.x, input.uv.y, fade);

                output.positionCS = TransformObjectToHClip(displacedOS);
                return output;
            }

            half4 DepthFrag(DepthVaryings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }

    FallBack Off
}
