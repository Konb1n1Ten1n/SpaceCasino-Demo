Shader "SpaceCasino/FirTreeUnlit"
{
    Properties
    {
        [Header(BaseColorSettings)]
        [MainTexture] _BaseMap("ベースマップ", 2D) = "white" {}
        [HDR] _BaseColor("根元カラー (HDR)", Color) = (0.3, 0.7, 0.3, 1)
        [HDR] _TipColor("先端カラー (HDR)", Color) = (0.7, 0.9, 0.5, 1)

        [Space(15)]
        [Header(RimLightSettings)]
        [HDR] _RimColor("リムカラー (HDR)", Color) = (1.0, 0.6, 0.8, 1)
        _RimPower("リムの鋭さ", Range(1.0, 8.0)) = 3.0
        _RimIntensity("リムの強さ", Range(0.0, 3.0)) = 1.2

        [Space(15)]
        [Header(SparkleSettings)]
        [HDR] _SparkleColor("スパークルカラー (HDR)", Color) = (1.0, 1.0, 0.9, 1)
        _SparkleScale("スパークル密度", Range(20.0, 300.0)) = 100.0
        _SparkleSpeed("スパークル速度", Range(0.5, 10.0)) = 3.0
        _SparkleDensity("スパークル出現率", Range(0.9, 1.0)) = 0.97

        [Space(15)]
        [Header(SwayAnimationSettings)]
        _SwaySpeed("揺れ速度", Range(0.0, 5.0)) = 1.0
        _SwayStrength("揺れ強さ", Range(0.0, 0.3)) = 0.05
        _SwayFrequency("揺れ周波数", Range(0.5, 5.0)) = 2.0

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
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "Universal Forward"
            Tags { "LightMode" = "UniversalForward" }

            // フォリッジは両面描画が基本
            Blend SrcAlpha OneMinusSrcAlpha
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
                float4 positionHCS  : SV_POSITION;
                float2 uv           : TEXCOORD0;
                float3 normalWS     : TEXCOORD1;
                float3 viewDirWS    : TEXCOORD2;
                float3 positionOS   : TEXCOORD3;
                float  heightFactor : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                half4  _TipColor;

                half4  _RimColor;
                float  _RimPower;
                float  _RimIntensity;

                half4  _SparkleColor;
                float  _SparkleScale;
                float  _SparkleSpeed;
                float  _SparkleDensity;

                float  _SwaySpeed;
                float  _SwayStrength;
                float  _SwayFrequency;

                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            // スパークル用セルハッシュ
            float hash2(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                // UV.yを高さグラデーションの係数に使用（根元0→先端1）
                output.heightFactor = input.uv.y;

                // 風による揺れ: ローカルY座標が正の部分（上部）ほど大きく揺れる
                float swayMask = saturate(input.positionOS.y);
                float time = _Time.y * _SwaySpeed;
                float swayX = sin(time * _SwayFrequency + input.positionOS.z * 2.0)
                              * _SwayStrength * swayMask;
                float swayZ = cos(time * _SwayFrequency * 0.7 + input.positionOS.x * 1.5)
                              * _SwayStrength * 0.5 * swayMask;

                float3 swayedPos = input.positionOS.xyz + float3(swayX, 0.0, swayZ);

                float3 positionWS = BuildHologramTransformObjectToWorld(swayedPos);
                output.positionHCS = TransformWorldToHClip(positionWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                // 法線はスウェイ後に再計算（近似）
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(positionWS);
                output.positionOS = input.positionOS.xyz;

                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                float3 normalWS  = normalize(input.normalWS);
                float3 viewDirWS = normalize(input.viewDirWS);

                // ベーステクスチャ
                half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);

                // 根元→先端へのカラーグラデーション（パステル）
                half3 gradientColor = lerp(_BaseColor.rgb, _TipColor.rgb, input.heightFactor);
                half3 baseColor = texColor.rgb * gradientColor;

                // リムライト（ふんわりしたピンクの縁取り）
                float rim = pow(saturate(1.0 - dot(normalWS, viewDirWS)), _RimPower);
                half3 rimGlow = rim * _RimColor.rgb * _RimIntensity;

                // スパークル（きらきら輝くグリッター）
                float2 sparkleCell = floor(input.uv * _SparkleScale);
                float  sparkleRand = hash2(sparkleCell + floor(_Time.y * _SparkleSpeed));
                float  sparkle     = step(_SparkleDensity, sparkleRand);
                // 個々のセルをバラバラの位相でフリッカーさせる
                float  sparkleBlink = sin(_Time.y * _SparkleSpeed * 5.0
                                     + hash2(sparkleCell) * 6.283) * 0.5 + 0.5;
                half3 sparkleGlow = sparkle * sparkleBlink * _SparkleColor.rgb * 2.5;

                // 最終カラー合成
                half3 finalColor = ApplyPlanetObjectLighting(baseColor,
                    TransformObjectToWorld(input.positionOS), normalize(input.normalWS),
                    input.positionHCS) + rimGlow + sparkleGlow;

                return ApplyBuildHologram(
                    half4(finalColor, texColor.a * _BaseColor.a),
                    input.positionOS
                );
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
