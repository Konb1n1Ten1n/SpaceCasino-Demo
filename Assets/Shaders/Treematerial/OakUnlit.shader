Shader "SpaceCasino/OakUnlit"
{
    Properties
    {
        [Header(GlassBaseSettings)]
        [MainTexture] _BaseMap("ベースマップ", 2D) = "white" {}
        [HDR] _GlassColor("ガラスカラー (HDR)", Color) = (0.5, 0.85, 0.9, 0.65)
        _GlassOpacity("ガラス不透明度", Range(0.0, 1.0)) = 0.65

        [Space(15)]
        [Header(FresnelSettings)]
        [HDR] _FresnelColor("エッジグロー (HDR)", Color) = (0.9, 0.97, 1.0, 1)
        _FresnelPower("エッジ鋭さ", Range(1.0, 8.0)) = 2.5
        _FresnelIntensity("エッジ強さ", Range(0.0, 5.0)) = 2.0

        [Space(15)]
        [Header(IridescenceSettings)]
        [HDR] _IridColor1("虹色1 (HDR)", Color) = (0.7, 0.3, 1.0, 1)
        [HDR] _IridColor2("虹色2 (HDR)", Color) = (0.0, 0.9, 0.8, 1)
        [HDR] _IridColor3("虹色3 (HDR)", Color) = (1.0, 0.7, 0.2, 1)
        _IridPower("イリデッセンス強さ", Range(0.0, 3.0)) = 1.0
        _IridScale("イリデッセンス周期", Range(0.5, 10.0)) = 3.0

        [Space(15)]
        [Header(AuroraWaveSettings)]
        [HDR] _AuroraColor1("オーロラカラー1 (HDR)", Color) = (0.0, 0.9, 0.6, 1)
        [HDR] _AuroraColor2("オーロラカラー2 (HDR)", Color) = (0.4, 0.1, 0.9, 1)
        _AuroraSpeed("オーロラ速度", Range(0.1, 3.0)) = 0.5
        _AuroraScale("オーロラスケール", Range(1.0, 20.0)) = 5.0
        _AuroraIntensity("オーロラ強さ", Range(0.0, 2.0)) = 0.8

        [Space(15)]
        [Header(InnerGlowSettings)]
        [HDR] _InnerGlowColor("内側グロー (HDR)", Color) = (0.3, 0.7, 1.0, 1)
        _InnerGlowPulseSpeed("内側グローパルス速度", Range(0.0, 5.0)) = 1.5
        _InnerGlowIntensity("内側グロー強さ", Range(0.0, 2.0)) = 0.5

        [HideInInspector] _BuildHologramMode("Build Hologram Mode", Float) = 0
        [HideInInspector] _BuildHologramInvalid("Build Hologram Invalid", Float) = 0
        [HideInInspector] [HDR] _BuildHologramColor("Build Hologram Color", Color) = (0.0, 1.4, 2.2, 1)
        [HideInInspector] [HDR] _BuildHologramInvalidColor("Build Hologram Invalid Color", Color) = (2.5, 0.15, 0.1, 1)
        [HideInInspector] _BuildHologramAlpha("Build Hologram Alpha", Range(0.05, 1.0)) = 0.42
        [HideInInspector] _BuildHologramNoiseScale("Build Hologram Noise Scale", Range(0.1, 20.0)) = 7.5
        [HideInInspector] _BuildHologramNoiseSpeed("Build Hologram Noise Speed", Range(0.1, 10.0)) = 2.0
        [HideInInspector] _BuildHologramGlitchStrength("Build Hologram Glitch Strength", Range(0.0, 0.25)) = 0.045
        [HideInInspector] _BuildHologramScanLineDensity("Build Hologram Scan Line Density", Range(1.0, 80.0)) = 32.0
        [HideInInspector] _BuildHologramScanLineIntensity("Build Hologram Scan Line Intensity", Range(0.0, 2.0)) = 0.7
        [HideInInspector] _BuildHologramScanLineOpacity("Build Hologram Scan Line Opacity", Range(0.0, 1.0)) = 0.85
        [HideInInspector] _BuildHologramScanLineSharpness("Build Hologram Scan Line Sharpness", Range(0.02, 0.5)) = 0.18
        [HideInInspector] _BuildHologramSurfaceBlend("Build Hologram Surface Blend", Range(0.0, 1.0)) = 0.55
        [HideInInspector] _BuildHologramBlockNoiseAmount("Build Hologram Block Noise Amount", Range(0.0, 1.0)) = 0.35
        [HideInInspector] _BuildHologramPreviewTime("Build Hologram Preview Time", Float) = -1.0
        [HideInInspector] _BuildHologramReveal("Build Hologram Reveal", Float) = -1.0
        [HideInInspector] _BuildHologramRevealMinY("Build Hologram Reveal MinY", Float) = 0.0
        [HideInInspector] _BuildHologramRevealMaxY("Build Hologram Reveal MaxY", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
        }

        Pass
        {
            Name "Universal Forward"
            Tags { "LightMode" = "UniversalForward" }

            // ガラス半透明合成。ZWrite Onで前後ソートを安定化
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #define SCREEN_EFFECTS_HAS_EXISTING_RIM
            #include "Assets/Shaders/PlanetObjectLighting.hlsl"
            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologram.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float3 viewDirWS   : TEXCOORD2;
                float3 positionOS  : TEXCOORD3;
                float3 positionWS  : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _GlassColor;
                float  _GlassOpacity;

                half4  _FresnelColor;
                float  _FresnelPower;
                float  _FresnelIntensity;

                half4  _IridColor1;
                half4  _IridColor2;
                half4  _IridColor3;
                float  _IridPower;
                float  _IridScale;

                half4  _AuroraColor1;
                half4  _AuroraColor2;
                float  _AuroraSpeed;
                float  _AuroraScale;
                float  _AuroraIntensity;

                half4  _InnerGlowColor;
                float  _InnerGlowPulseSpeed;
                float  _InnerGlowIntensity;

                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            // FBMノイズ用ハッシュ
            float oakHash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            // スムーズバリューノイズ
            float oakNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = oakHash(i);
                float b = oakHash(i + float2(1.0, 0.0));
                float c = oakHash(i + float2(0.0, 1.0));
                float d = oakHash(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // オーロラの揺らめき用FBM（4オクターブ）
            float oakFbm(float2 p)
            {
                float f   = 0.0;
                float amp = 0.5;
                for (int i = 0; i < 4; i++)
                {
                    f   += amp * oakNoise(p);
                    p   *= 2.1;
                    amp *= 0.5;
                }
                return f;
            }

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = BuildHologramTransformObjectToWorld(input.positionOS.xyz);
                output.positionHCS = TransformWorldToHClip(positionWS);
                output.uv          = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalWS    = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS   = GetWorldSpaceViewDir(positionWS);
                output.positionOS  = input.positionOS.xyz;
                output.positionWS  = positionWS;

                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                float3 normalWS  = normalize(input.normalWS);
                float3 viewDirWS = normalize(input.viewDirWS);

                // ベーステクスチャ
                half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);

                // ガラスのベースカラー
                half3 glassBase = texColor.rgb * _GlassColor.rgb;

                // ─── フレネル（ガラスエッジの輝き） ───
                float NdotV    = saturate(dot(normalWS, viewDirWS));
                float fresnel  = pow(1.0 - NdotV, _FresnelPower);
                half3 fresnelGlow = fresnel * _FresnelColor.rgb * _FresnelIntensity;

                // ─── イリデッセンス（プリズム・石鹸膜の虹色） ───
                // 視点角度に応じてHSV的にカラーをサイクルさせる
                float iridAngle = NdotV * _IridScale * 3.14159265;
                float irid1 = sin(iridAngle)              * 0.5 + 0.5;
                float irid2 = sin(iridAngle + 2.0943951)  * 0.5 + 0.5; // 120°ずらし
                float irid3 = sin(iridAngle + 4.1887902)  * 0.5 + 0.5; // 240°ずらし
                half3 iridColor = _IridColor1.rgb * irid1
                                + _IridColor2.rgb * irid2
                                + _IridColor3.rgb * irid3;
                // エッジほど虹色が強く出るようにフレネルでマスク
                iridColor *= fresnel * _IridPower;

                // ─── オーロラ波（世界座標ベースのFBMアニメーション） ───
                float time = _Time.y * _AuroraSpeed;
                float2 auroraUV = input.positionWS.xz * (1.0 / max(0.01, _AuroraScale))
                                + float2(time * 0.3, time * 0.1);
                float auroraA = oakFbm(auroraUV);
                float2 auroraUV2 = input.positionWS.xz * (1.0 / max(0.01, _AuroraScale))
                                 + float2(-time * 0.2, time * 0.15) + float2(3.7, 1.3);
                float auroraB = oakFbm(auroraUV2);

                // 2つのFBMをsin波でブレンドして揺らめく流れを生成
                float auroraBlend = sin(auroraA * 6.2831853 + time) * 0.5 + 0.5;
                half3 auroraColor = lerp(_AuroraColor1.rgb, _AuroraColor2.rgb, auroraBlend)
                                  * auroraB * _AuroraIntensity;

                // ─── 内側グロー（ガラス内部から滲み出る発光） ───
                // 中央面（NdotVが高い部分）を中心に息をするように光る
                float pulse     = sin(_Time.y * _InnerGlowPulseSpeed) * 0.5 + 0.5;
                half3 innerGlow = _InnerGlowColor.rgb * pulse * _InnerGlowIntensity
                                * (1.0 - fresnel * 0.6); // フレネルと逆相関

                // ─── 最終合成 ───
                half3 finalColor = ApplyPlanetObjectLighting(glassBase,
                    input.positionWS, normalize(input.normalWS), input.positionHCS)
                    + fresnelGlow + iridColor + auroraColor + innerGlow;

                // 透明度: 中央は薄く、エッジ（フレネル）は不透明に近づく
                float finalAlpha = saturate(lerp(_GlassOpacity, 1.0, fresnel))
                                 * texColor.a * _GlassColor.a;

                return ApplyBuildHologram(half4(finalColor, finalAlpha), input.positionOS);
            }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
