Shader "SpaceCasino/AluminumFenceUnlit"
{
    Properties
    {
        [Header(Base Settings)]
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [HDR] _BaseColor("Base Color (HDR)", Color) = (0.62, 0.65, 0.70, 1)

        [Space(15)]
        [Header(Metal Surface Settings)]
        _StreakIntensity("Metallic Streak Intensity", Range(0.0, 2.0)) = 0.55
        _StreakScale("Streak Scale (Anisotropy)", Range(1.0, 30.0)) = 10.0
        _ScratchStrength("Surface Scratch Strength", Range(0.0, 1.0)) = 0.18
        _ScratchScale("Scratch Scale", Range(1.0, 40.0)) = 12.0

        [Space(15)]
        [Header(Fresnel Edge Glow Settings)]
        [HDR] _FresnelColor("Edge Glow Color (HDR)", Color) = (0.35, 0.65, 1.0, 1)
        _FresnelPower("Edge Sharpness", Range(0.5, 15.0)) = 4.5
        _FresnelIntensity("Edge Glow Intensity", Range(0.0, 5.0)) = 1.2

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

            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE


            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #define SCREEN_EFFECTS_HAS_EXISTING_RIM
            #include "Assets/Shaders/PlanetObjectLighting.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"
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
                float3 normalWS    : NORMAL;
                float3 viewDirWS   : TEXCOORD1;
                float3 positionOS  : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _StreakIntensity;
                float _StreakScale;
                float _ScratchStrength;
                float _ScratchScale;
                half4 _FresnelColor;
                float _FresnelPower;
                float _FresnelIntensity;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            float SpaceCasinoHash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionWS = BuildHologramTransformObjectToWorld(input.positionOS.xyz);
                output.positionHCS = TransformWorldToHClip(positionWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(positionWS);
                output.positionOS = input.positionOS.xyz;

                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 normalWS = normalize(input.normalWS);
                float3 viewDirWS = normalize(input.viewDirWS);

                half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 baseColor = texColor.rgb * _BaseColor.rgb;

                float2 streakPos = float2(
                    floor(input.positionOS.x * _StreakScale),
                    floor(input.positionOS.y * _StreakScale * 0.1)
                );
                float streak = SpaceCasinoHash(streakPos);
                streak = saturate(streak * streak) * _StreakIntensity;

                float3 scratchPos = input.positionOS * _ScratchScale;
                float scratchYZ = SpaceCasinoHash(floor(scratchPos.yz) + float2(19.19, 47.17));
                float scratchXZ = SpaceCasinoHash(floor(scratchPos.xz) + float2(19.19, 47.17));
                float scratch = lerp(scratchYZ, scratchXZ, 0.5);
                float scratchDark = scratch * _ScratchStrength * 0.4;
                baseColor *= 1.0 - scratchDark;

                float fresnelTerm = pow(saturate(1.0 - dot(normalWS, viewDirWS)), _FresnelPower);
                half3 fresnelGlow = fresnelTerm * _FresnelColor.rgb * _FresnelIntensity;

                half3 finalColor = ApplyPlanetObjectLighting(baseColor + streak,
                    TransformObjectToWorld(input.positionOS), normalize(input.normalWS),
                    input.positionHCS) + fresnelGlow;


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(input.positionHCS);
                #endif
                return ApplyBuildHologram(half4(finalColor, texColor.a * _BaseColor.a), input.positionOS);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
}
