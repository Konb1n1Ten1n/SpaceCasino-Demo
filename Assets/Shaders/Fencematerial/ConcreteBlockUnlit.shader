Shader "SpaceCasino/ConcreteBlockUnlit"
{
    Properties
    {
        [Header(Base Settings)]
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [HDR] _BaseColor("Base Color (HDR)", Color) = (0.42, 0.42, 0.40, 1)

        [Space(15)]
        [Header(Block Pattern Settings)]
        _BlockColor("Block Color", Color) = (0.38, 0.37, 0.35, 1)
        _MortarColor("Mortar Color", Color) = (0.52, 0.51, 0.49, 1)
        _BlockScale("Block Tiling Scale", Range(0.5, 10.0)) = 3.0
        _MortarWidth("Mortar Line Width", Range(0.01, 0.25)) = 0.06
        _BlockVariation("Per-Block Color Variation", Range(0.0, 0.3)) = 0.08

        [Space(15)]
        [Header(Surface Detail Settings)]
        _GrainStrength("Surface Grain Strength", Range(0.0, 1.0)) = 0.30
        _GrainScale("Surface Grain Scale", Range(1.0, 50.0)) = 22.0

        [Space(15)]
        [Header(Fresnel Settings)]
        [HDR] _FresnelColor("Fresnel Color (HDR)", Color) = (0.5, 0.6, 0.75, 1)
        _FresnelPower("Fresnel Power", Range(2.0, 20.0)) = 14.0
        _FresnelIntensity("Fresnel Intensity", Range(0.0, 0.5)) = 0.06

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
                half4 _BlockColor;
                half4 _MortarColor;
                float _BlockScale;
                float _MortarWidth;
                float _BlockVariation;
                float _GrainStrength;
                float _GrainScale;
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

            float GetMortarMask(float2 p, float mortarWidth)
            {
                float2 f = frac(p);
                // fwidth でピクセルあたりの変化量を取得し、遠距離でエッジを滑らかにフェードさせる
                float2 fw = fwidth(p);
                float mx = smoothstep(1.0 - mortarWidth - fw.x, 1.0 - mortarWidth + fw.x, f.x);
                float my = smoothstep(1.0 - mortarWidth - fw.y, 1.0 - mortarWidth + fw.y, f.y);
                return saturate(mx + my);
            }

            float GetBlockVariation(float2 blockID, float variationStrength)
            {
                float h = SpaceCasinoHash(blockID);
                return (h * 2.0 - 1.0) * variationStrength;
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

                float3 blend = abs(normalWS);
                blend = pow(blend, 4.0);
                blend /= blend.x + blend.y + blend.z + 1e-5;

                float3 localPos = input.positionOS * _BlockScale;
                float mortarYZ = GetMortarMask(localPos.yz, _MortarWidth);
                float mortarXZ = GetMortarMask(localPos.xz, _MortarWidth);
                float mortarXY = GetMortarMask(localPos.xy, _MortarWidth);
                float mortarMask = mortarYZ * blend.x + mortarXZ * blend.y + mortarXY * blend.z;

                float varYZ = GetBlockVariation(floor(localPos.yz), _BlockVariation);
                float varXZ = GetBlockVariation(floor(localPos.xz), _BlockVariation);
                float varXY = GetBlockVariation(floor(localPos.xy), _BlockVariation);
                float variation = varYZ * blend.x + varXZ * blend.y + varXY * blend.z;

                half3 blockColor = _BlockColor.rgb + variation;
                half3 patternColor = lerp(blockColor, _MortarColor.rgb, mortarMask);
                half3 surfaceColor = baseColor * patternColor;

                float3 grainPos = input.positionOS * _GrainScale;
                float grainYZ = SpaceCasinoHash(floor(grainPos.yz));
                float grainXZ = SpaceCasinoHash(floor(grainPos.xz));
                float grainXY = SpaceCasinoHash(floor(grainPos.xy));
                float grain = grainYZ * blend.x + grainXZ * blend.y + grainXY * blend.z;
                // 遠距離でグレイン1セルが複数ピクセルにまたがるとエイリアスが出るため、
                // fwidth でピクセル密度を測り、解像度が不足する距離では自動的に減衰させる
                float3 grainFw = fwidth(grainPos);
                float grainVis = saturate(1.0 - max(grainFw.x, max(grainFw.y, grainFw.z)));
                grain = (grain - 0.5) * _GrainStrength * grainVis;

                float fresnelTerm = pow(saturate(1.0 - dot(normalWS, viewDirWS)), _FresnelPower);
                half3 fresnelGlow = fresnelTerm * _FresnelColor.rgb * _FresnelIntensity;

                half3 finalColor = ApplyPlanetObjectLighting(surfaceColor + grain,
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
