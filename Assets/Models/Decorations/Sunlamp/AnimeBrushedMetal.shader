Shader "Custom/URPRealisticBrushedMetal"
{
    Properties
    {
        [Header(Color Settings)]
        [MainColor] _BaseColor("Base Color (Metal Dark)", Color) = (0.2, 0.2, 0.25, 1.0)
        [HDR] _HighlightColor("Specular Highlight Color", Color) = (1.2, 1.2, 1.2, 1.0)

        [Header(Lighting Settings)]
        _FakeLightDir("Fake Light Direction", Vector) = (0.3, 1.0, -0.6, 0.0)
        
        [Header(Metal Properties)]
        _Anisotropy("Brushed Stretch (Y-Axis Squish)", Range(0.01, 1.0)) = 0.15
        _Glossiness("Glossiness (Sharpness)", Range(1.0, 500.0)) = 80.0
        
        _EnvStrength("Environment Reflection", Range(0.0, 1.0)) = 0.6
        _FresnelPower("Fresnel Edge Power", Range(0.5, 10.0)) = 4.0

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
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            Name "UnlitRealisticMetal"

            Blend SrcAlpha OneMinusSrcAlpha
            
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologram.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS    : TEXCOORD0;
                float3 viewDirWS   : TEXCOORD1;
                float3 positionOS   : TEXCOORD2;
                float3 positionWS   : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _HighlightColor;
                float4 _FakeLightDir;
                half _Anisotropy;
                half _Glossiness;
                half _EnvStrength;
                half _FresnelPower;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 positionWS = BuildHologramTransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionHCS = TransformWorldToHClip(positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(positionWS);
                OUT.positionOS = IN.positionOS.xyz;
                OUT.positionWS = positionWS;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half3 n = normalize(IN.normalWS);
                half3 v = normalize(IN.viewDirWS);
                half3 l = normalize(_FakeLightDir.xyz);

                // 1. 金属の粗さに合わせて周囲の景色を反射する
                half3 refl = reflect(-v, n);
                half roughness = saturate(sqrt(2.0 / (_Glossiness + 2.0)));
                half3 metalBase = _BaseColor.rgb * _EnvStrength * GlossyEnvironmentReflection(refl,
                    IN.positionWS, roughness, 1.0, GetNormalizedScreenSpaceUV(IN.positionHCS));

                // 2. 異方性ハイライト (Anisotropic Specular)
                half3 anisoN = normalize(half3(n.x, n.y * _Anisotropy, n.z));
                half3 h = normalize(l + v);
                
                half NdotH = saturate(dot(anisoN, h));
                half specular = pow(NdotH, _Glossiness);

                // 3. フレネル反射 (Fresnel Edge Lighting)
                half fresnel = 1.0 - saturate(dot(n, v));
                fresnel = pow(fresnel, _FresnelPower);

                // 4. 合成
                half3 finalColor = metalBase + (specular * _HighlightColor.rgb) + (fresnel * _HighlightColor.rgb * 0.5);


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif
                return ApplyBuildHologram(half4(finalColor, 1.0), IN.positionOS);
            }
            ENDHLSL
        }
    }
}
