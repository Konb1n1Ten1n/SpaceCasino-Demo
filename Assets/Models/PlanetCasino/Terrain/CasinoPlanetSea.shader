// カジノ惑星 Outer_Sea 専用のトゥーン水面シェーダー。
// ・波は「惑星の下極を中心に外（岸）へ広がる同心リング波」。位相は下極からの弧長だけの関数で、
//   経度（atan2）を使わないため継ぎ目も極の特異点も原理的に無い
// ・頂点変位（ジェルスナー波）で本物の起伏を作り、法線は高さ場の勾配から解析的に求める
// ・水深と汀線距離は Blender がメッシュの UV0 に焼き込んである（深度テクスチャは使わない）
// ・反射はスカイボックス環境反射のみ（この URP 構成では SSR 用の深度／不透明テクスチャが取れない）
Shader "Custom/SpaceCasino/CasinoPlanetSea"
{
    Properties
    {
        [Header(Water Color)]
        [MainColor] _ShallowColor("Shallow Color", Color) = (0.243, 0.612, 0.588, 1)
        _DeepColor("Deep Color", Color)                   = (0.039, 0.149, 0.188, 1)
        _ShadowColor("Shadow Color", Color)               = (0.024, 0.102, 0.133, 1)
        // 焼き込んだ水深（UV0.x）がこの値に達したとき _DeepColor になる。実測レンジは 0〜6.5m
        _DepthFadeDistance("Depth Fade Distance", Range(0.1,10)) = 5
        _DepthBands("Depth Bands", Range(1,8))            = 3

        [Space(10)][Header(Toon Shading)]
        _ShadeThreshold("Shade Threshold", Range(0,1))    = 0.35
        _ShadeSoftness("Shade Softness", Range(0.001,0.5)) = 0.06
        _AmbientStrength("Ambient Strength", Range(0,2))  = 0.35

        [Space(10)][Header(Ring Waves)]
        // 長うねり。惑星全体を見たときにリングとして読める大きさ
        _SwellWavelength("Swell Wavelength", Range(4,80)) = 28
        _SwellAmplitude("Swell Amplitude", Range(0,4))    = 0.90
        _SwellSpeed("Swell Speed", Range(0,20))           = 4.8
        // 主波。目線+1.8m から見える海は幅24m程度しかないので、視界に2波入る波長にする
        _WaveWavelength("Wave Wavelength", Range(4,40))   = 12
        _WaveAmplitude("Wave Amplitude", Range(0,4))      = 0.55
        _WaveSpeed("Wave Speed", Range(0,20))             = 3.2
        _GerstnerQ("Gerstner Steepness", Range(0,1.5))    = 0.60

        [Space(6)][Header(Ring Modulation)]
        // 方位方向の揺らぎ。0 にすると完全な軸対称になり「ねじ山」に見えるので必ず入れる
        _RingWobble("Ring Wobble (m)", Range(0,20))       = 4.30
        _ModWavelengthA("Mod Wavelength A", Range(10,300)) = 55
        _ModWavelengthB("Mod Wavelength B", Range(10,300)) = 37
        _ModSpeedA("Mod Speed A", Range(-1,1))            = 0.11
        _ModSpeedB("Mod Speed B", Range(-1,1))            = -0.07
        _AmpModulation("Amplitude Modulation", Range(0,1)) = 0.45

        [Space(6)][Header(Shore Fade)]
        // 汀線からこの距離までで振幅を 0 へ落とす（陸の突き抜け防止）。
        // 見える海が24mしかないので詰めてある。崖は汀線から4m以内で |v|=94 まで落ちる
        _FadeShoreDistance("Fade Shore Distance", Range(0.1,30)) = 3
        _FadeDepth("Fade Depth", Range(0.1,6))            = 1

        [Space(10)][Header(Detail Normal)]
        // 頂点間隔 1.82m では変位できない短波長を法線だけで出す。値は「勾配（傾き）」
        _DetailWavelength("Detail Wavelength", Range(0.5,20)) = 6
        _DetailSlope("Detail Slope", Range(0,1))          = 0.25
        _DetailSpeed("Detail Speed", Range(0,10))         = 2.0

        [Space(10)][Header(Foam)]
        _FoamColor("Foam Color", Color)                   = (0.910, 0.969, 0.980, 1)
        _CrestFoamThreshold("Crest Foam Threshold", Range(0,1)) = 0.55
        _CrestFoamSoftness("Crest Foam Softness", Range(0.001,0.5)) = 0.12
        // 汀線からこの距離までを岸際の泡にする[m]（焼き込んだ UV0.y を使う）
        _ShoreFoamWidth("Shore Foam Width", Range(0.1,20)) = 3.5
        _ShoreFoamSoftness("Shore Foam Softness", Range(0.001,0.5)) = 0.18
        _ShoreFoamWaveInfluence("Shore Foam Wave Influence", Range(0,1)) = 0.25

        [Space(10)][Header(Reflection)]
        _ReflectionStrength("Reflection Strength", Range(0,1)) = 0.75
        _FresnelPower("Fresnel Power", Range(0.5,8))      = 4
        _FresnelMin("Fresnel Min", Range(0,1))            = 0.04
        _SkyReflectionMip("Sky Reflection Mip", Range(0,6)) = 1

        [Space(10)][Header(Sun Glint)]
        // 球面では閾値が低いと巨大なハイライトキャップになって白飛びする。高めから調整すること
        [HDR] _GlintColor("Glint Color", Color)           = (1, 0.941, 0.784, 1)
        _GlintThreshold("Glint Threshold", Range(0,1))    = 0.95
        _GlintSoftness("Glint Softness", Range(0.001,0.3)) = 0.015
    }

    SubShader
    {
        Tags
        {
            "RenderType"     = "Opaque"
            "Queue"          = "Geometry"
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
            half4 _ShallowColor;
            half4 _DeepColor;
            half4 _ShadowColor;
            half  _DepthFadeDistance;
            half  _DepthBands;
            half  _ShadeThreshold;
            half  _ShadeSoftness;
            half  _AmbientStrength;
            half  _SwellWavelength;
            half  _SwellAmplitude;
            half  _SwellSpeed;
            half  _WaveWavelength;
            half  _WaveAmplitude;
            half  _WaveSpeed;
            half  _GerstnerQ;
            half  _RingWobble;
            half  _ModWavelengthA;
            half  _ModWavelengthB;
            half  _ModSpeedA;
            half  _ModSpeedB;
            half  _AmpModulation;
            half  _FadeShoreDistance;
            half  _FadeDepth;
            half  _DetailWavelength;
            half  _DetailSlope;
            half  _DetailSpeed;
            half4 _FoamColor;
            half  _CrestFoamThreshold;
            half  _CrestFoamSoftness;
            half  _ShoreFoamWidth;
            half  _ShoreFoamSoftness;
            half  _ShoreFoamWaveInfluence;
            half  _ReflectionStrength;
            half  _FresnelPower;
            half  _FresnelMin;
            half  _SkyReflectionMip;
            half4 _GlintColor;
            half  _GlintThreshold;
            half  _GlintSoftness;
        CBUFFER_END

        // ── 波（下極からの同心リング波） ────────────────────────────
        // 位相 = k·(s + wobble·m) − ω·t 。s = 下極からの弧長[m]。
        // モジュレーション m は極軸（Y）と直交する2方向との内積で作るので、主に方位で変化する。

        #define CASINO_SEA_TWO_PI 6.28318530718

        // Blender 側 cp_sea_build.MOD_DIRS と同じ方向（Blender XY 平面 → Unity XZ 平面）
        static const float3 kSeaModDirA = float3(1.0000, 0.0, 0.0000);
        static const float3 kSeaModDirB = float3(0.3090, 0.0, -0.9511);

        // 下極からの弧長と子午線の接線。極では接線が退化するので長さ 0 を返す
        void SeaFrame(float3 positionOS, out float arcLength, out float3 radialDir, out float3 tangentDir)
        {
            float radius = max(length(positionOS), 1e-4);
            radialDir = positionOS / radius;
            // 下極（−Y）からの極角
            arcLength = radius * acos(clamp(-radialDir.y, -1.0, 1.0));
            // θ が増える向き（＝岸へ向かう向き）= +Y の接平面成分
            float3 t = float3(0.0, 1.0, 0.0) - radialDir * radialDir.y;
            float tLen = length(t);
            tangentDir = (tLen > 1e-4) ? (t / tLen) : float3(0.0, 0.0, 0.0);
        }

        // 方位方向のモジュレーション。値と（接平面へ落とす前の）勾配を返す
        void SeaModulation(float3 positionOS, out float value, out float3 gradient)
        {
            float kA = CASINO_SEA_TWO_PI / max(_ModWavelengthA, 1e-3);
            float kB = CASINO_SEA_TWO_PI / max(_ModWavelengthB, 1e-3);
            float pA = kA * dot(positionOS, kSeaModDirA) + _Time.y * _ModSpeedA;
            float pB = kB * dot(positionOS, kSeaModDirB) + _Time.y * _ModSpeedB;
            value = 0.5 * (sin(pA) + sin(pB));
            gradient = 0.5 * (cos(pA) * kA * kSeaModDirA + cos(pB) * kB * kSeaModDirB);
        }

        // 汀線と浅瀬で波を寝かせる係数。両方 Blender が UV0 に焼き込んだ実寸[m]
        float SeaWaveFade(float waterDepth, float shoreDistance)
        {
            float byShore = smoothstep(0.0, max(_FadeShoreDistance, 1e-3), shoreDistance);
            float byDepth = saturate(waterDepth / max(_FadeDepth, 1e-3));
            return byShore * byDepth;
        }

        // 波を適用する。3パスすべてがこの関数だけを呼ぶ。
        //   crest01     : −1..1 に正規化した波の高さ（泡の入力）
        //   modulation  : フラグメントの細波でも同じ揺らぎを使うため返す
        void ApplySeaDisplacement(
            float3 positionOS,
            float waterDepth,
            float shoreDistance,
            out float3 displacedPositionOS,
            out float3 displacedNormalOS,
            out float crest01,
            out float modulation,
            out float fade)
        {
            float arcLength;
            float3 radialDir, tangentDir;
            SeaFrame(positionOS, arcLength, radialDir, tangentDir);

            float m;
            float3 gradM;
            SeaModulation(positionOS, m, gradM);
            modulation = m;

            fade = SeaWaveFade(waterDepth, shoreDistance);

            float2 lambda = float2(max(_SwellWavelength, 0.5), max(_WaveWavelength, 0.5));
            float2 amp    = float2(_SwellAmplitude, _WaveAmplitude);
            float2 spd    = float2(_SwellSpeed, _WaveSpeed);
            float2 k      = CASINO_SEA_TWO_PI / lambda;

            // 位相の揺らぎは「リングが何メートルうねるか」で指定する（両成分が同じ距離だけ動く）
            float2 phase = k * (arcLength + _RingWobble * m) - k * spd * _Time.y;
            float2 sn = sin(phase);
            float2 cs = cos(phase);

            float ampScale = 1.0 + _AmpModulation * m;
            float height   = (amp.x * sn.x + amp.y * sn.y) * ampScale;          // [m]
            float lateral  = (amp.x * cs.x + amp.y * cs.y) * ampScale * _GerstnerQ;

            // 高さ場の勾配。∇φ_i = k_i·(tangent + wobble·∇m) なので係数は共通でまとめられる
            float slope = (amp.x * cs.x * k.x + amp.y * cs.y * k.y) * ampScale;
            float3 gradMTangential = gradM - radialDir * dot(gradM, radialDir);
            float3 gradient = slope * (tangentDir + _RingWobble * gradMTangential);

            displacedPositionOS = positionOS + radialDir * (height * fade) + tangentDir * (lateral * fade);
            displacedNormalOS = SafeNormalize(radialDir - gradient * fade);

            crest01 = ((amp.x * sn.x + amp.y * sn.y) / max(amp.x + amp.y, 1e-4)) * fade;
        }

        // 頂点変位できない短波長を法線だけで出す（シルエットには出ないが質感が出る）
        half3 ApplySeaDetailNormal(float3 positionOS, half3 normalWS, float modulation, float fade)
        {
            if (fade <= 0.0 || _DetailSlope <= 0.0)
            {
                return normalWS;
            }

            float arcLength;
            float3 radialDir, tangentDir;
            SeaFrame(positionOS, arcLength, radialDir, tangentDir);

            float k1 = CASINO_SEA_TWO_PI / max(_DetailWavelength, 0.2);
            float k2 = k1 * 2.0;
            float s  = arcLength + _RingWobble * modulation;
            float slope = _DetailSlope * (
                  cos(k1 * s - _Time.y * _DetailSpeed * k1)
                + cos(k2 * s - _Time.y * _DetailSpeed * k2 * 0.7) * 0.5);

            float3 tangentWS = TransformObjectToWorldDir(tangentDir);
            return SafeNormalize(normalWS - (half3)(tangentWS * (slope * fade)));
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
                float3 normalOS   : NORMAL;
                // Blender が焼き込んだ実寸。uv.x = 水深[m] / uv.y = 汀線までの距離[m]
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                half   fogFactor  : TEXCOORD2;
                half4  waveData   : TEXCOORD3;   // x=crest01 y=水深 z=汀線距離 w=fade
                float3 positionOS : TEXCOORD4;   // フラグメントの細波法線に使う
                half   modulation : TEXCOORD5;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;

                float3 displacedPositionOS;
                float3 displacedNormalOS;
                float crest01, modulation, fade;
                ApplySeaDisplacement(
                    input.positionOS.xyz,
                    input.uv.x,
                    input.uv.y,
                    displacedPositionOS,
                    displacedNormalOS,
                    crest01,
                    modulation,
                    fade);

                VertexPositionInputs positionInputs = GetVertexPositionInputs(displacedPositionOS);
                output.positionCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.normalWS = TransformObjectToWorldNormal(displacedNormalOS);
                output.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);
                output.waveData = half4((half)crest01, (half)input.uv.x, (half)input.uv.y, (half)fade);
                output.positionOS = displacedPositionOS;
                output.modulation = (half)modulation;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half crest01   = input.waveData.x;
                float depth    = max((float)input.waveData.y, 0.0);
                float shore    = max((float)input.waveData.z, 0.0);
                float fade     = saturate((float)input.waveData.w);

                half3 normalWS = SafeNormalize(input.normalWS);
                normalWS = ApplySeaDetailNormal(input.positionOS, normalWS, (float)input.modulation, fade);
                half3 viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                // 深浅をトゥーンの帯に量子化する（水深は視点に依存しない焼き込み値）
                float depth01 = saturate(depth / _DepthFadeDistance);
                float bandCount = max(_DepthBands, 1.0h);
                float bandedDepth = floor(depth01 * bandCount + 0.5) / bandCount;
                half3 waterColor = lerp(_ShallowColor.rgb, _DeepColor.rgb, bandedDepth);

                // トゥーン2段陰影
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half ndotl = saturate(dot(normalWS, mainLight.direction)) * mainLight.shadowAttenuation;
                half litBand = smoothstep(
                    _ShadeThreshold - _ShadeSoftness,
                    _ShadeThreshold + _ShadeSoftness,
                    ndotl);
                half3 color = lerp(_ShadowColor.rgb, waterColor, litBand) * mainLight.color;
                color += waterColor * SampleSH(normalWS) * _AmbientStrength;

                // 水面位置の局所プローブを使い、材質のぼかし設定を粗さへ換算する。
                half3 reflectDirectionWS = reflect(-viewDirectionWS, normalWS);
                half3 reflection = GlossyEnvironmentReflection(reflectDirectionWS, input.positionWS,
                    saturate(_SkyReflectionMip / 6.0h), 1.0h, GetNormalizedScreenSpaceUV(input.positionCS));

                half fresnel = _FresnelMin + (1.0h - _FresnelMin)
                    * pow(1.0h - saturate(dot(normalWS, viewDirectionWS)), _FresnelPower);
                color = lerp(color, reflection, saturate(fresnel * _ReflectionStrength));

                // トゥーングリント
                half3 halfDirection = SafeNormalize(mainLight.direction + viewDirectionWS);
                half ndoth = saturate(dot(normalWS, halfDirection));
                half glint = smoothstep(
                    _GlintThreshold - _GlintSoftness,
                    _GlintThreshold + _GlintSoftness,
                    ndoth);
                color += _GlintColor.rgb * glint * mainLight.shadowAttenuation;

                // 波頭の泡（リング状に出るので「寄せる波」に見える）
                half crestFoam = smoothstep(
                    _CrestFoamThreshold,
                    _CrestFoamThreshold + _CrestFoamSoftness,
                    crest01);

                // 岸際の泡。焼き込んだ汀線距離[m]で帯幅を指定できるので、崖の勾配に依存しない
                half shoreT = 1.0h - (half)saturate(shore / max(_ShoreFoamWidth, 1e-3));
                shoreT += crest01 * _ShoreFoamWaveInfluence;
                half shoreFoam = smoothstep(
                    0.55h - _ShoreFoamSoftness,
                    0.55h + _ShoreFoamSoftness,
                    shoreT);

                half foam = saturate(max(crestFoam, shoreFoam));
                color = lerp(color, _FoamColor.rgb, foam);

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
            #pragma target 3.5
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
            };

            ShadowVaryings ShadowVert(ShadowAttributes input)
            {
                ShadowVaryings output;

                // ForwardLit と同一の関数で変位させる
                float3 displacedPositionOS;
                float3 displacedNormalOS;
                float crest01, modulation, fade;
                ApplySeaDisplacement(
                    input.positionOS.xyz,
                    input.uv.x,
                    input.uv.y,
                    displacedPositionOS,
                    displacedNormalOS,
                    crest01,
                    modulation,
                    fade);

                float3 positionWS = TransformObjectToWorld(displacedPositionOS);
                float3 normalWS = TransformObjectToWorldNormal(displacedNormalOS);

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
        // DepthOnly（深度プリパス用。変位を複製しないと深度がずれる）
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
            #pragma target 3.5

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
            };

            DepthVaryings DepthVert(DepthAttributes input)
            {
                DepthVaryings output;

                float3 displacedPositionOS;
                float3 displacedNormalOS;
                float crest01, modulation, fade;
                ApplySeaDisplacement(
                    input.positionOS.xyz,
                    input.uv.x,
                    input.uv.y,
                    displacedPositionOS,
                    displacedNormalOS,
                    crest01,
                    modulation,
                    fade);

                output.positionCS = TransformObjectToHClip(displacedPositionOS);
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
