Shader "Custom/URPSun_Advanced"
{
    Properties
    {
        [Header(Surface Settings)]
        [MainTexture] _BaseMap("Surface Details (RGBA)", 2D) = "white" {}
        [MainColor] _DarkSurfaceColor("Dark Surface Color", Color) = (0.2, 0.05, 0.02, 1.0)
        _SurfaceScroll("Surface Scroll Speed (XY)", Vector) = (0.02, 0.01, 0.0, 0.0) // 追加: 表面の動く速度
        _PulseSpeedSurface("Surface Pulse Speed", Range(0.0, 5.0)) = 1.0
        
        [Header(Local Flare Settings)]
        [HDR] _FlareColor("Local Flare Color", Color) = (10.0, 5.0, 2.0, 1.0)
        _FlarePosition("Flare Position (UV)", Vector) = (0.7, 0.4, 0.0, 0.0)
        _FlareSize("Flare Size", Range(0.01, 0.5)) = 0.1
        _FlareIntensity("Flare Intensity", Range(1.0, 20.0)) = 10.0
        _FlareDistortion("Flare Distortion Amount", Range(0.0, 1.0)) = 0.15
        _FlareDistortionSpeed("Flare Distortion Speed", Range(0.0, 5.0)) = 1.5
        _PulseSpeedFlare("Flare Pulse Speed", Range(0.0, 10.0)) = 5.0
        
        [Header(External Corona Settings)]
        [HDR] _RimColor("Rim / External Filaments Color", Color) = (5.0, 2.0, 1.0, 1.0)
        _RimPower("Rim Power", Range(0.1, 10.0)) = 1.0
        [NoScaleOffset] _NoiseTex("External Filaments Noise (Grayscale)", 2D) = "white" {}
        _ExternalCoronaScale("External Corona Scale", Range(0.1, 10.0)) = 3.0
        _CoronaScroll("Corona Scroll Speed (XY)", Vector) = (-0.03, 0.02, 0.0, 0.0) // 追加: コロナの動く速度
        _ExternalCoronaIntensity("External Corona Intensity", Range(1.0, 20.0)) = 10.0
        
        [Header(Global Settings)]
        _OverallEmission("Overall Emission", Range(1.0, 10.0)) = 2.0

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
            Name "Unlit"

            Blend SrcAlpha OneMinusSrcAlpha
            
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologram.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float3 viewDirWS   : TEXCOORD2;
                float3 positionOS   : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                // ⚠️ _BaseMap_ST は必ず UnityPerMaterial の中に置くこと。
                //    外に出すと SRP Batcher 非対応になり、BatchRendererGroup / GPU Resident Drawer から
                //    描かれたときに「Material property is found in another cbuffer」の警告が出る。
                float4 _BaseMap_ST;

                half4 _DarkSurfaceColor;
                half4 _SurfaceScroll; // 追加
                half _PulseSpeedSurface;
                
                half4 _FlareColor;
                half4 _FlarePosition;
                half _FlareSize;
                half _FlareIntensity;
                half _FlareDistortion;
                half _FlareDistortionSpeed;
                half _PulseSpeedFlare;
                
                half4 _RimColor;
                half _RimPower;
                half _ExternalCoronaScale;
                half4 _CoronaScroll; // 追加
                half _ExternalCoronaIntensity;
                
                half _OverallEmission;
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
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(positionWS);
                OUT.positionOS = IN.positionOS.xyz;
                
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half3 normal = normalize(IN.normalWS);
                half3 viewDir = normalize(IN.viewDirWS);

                // 1. テクスチャによる表面詳細（全体アニメーション追加）
                // 時間経過でUVをスクロールさせる
                half2 scrolledSurfaceUV = IN.uv + _Time.y * _SurfaceScroll.xy;
                half4 surfaceSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, scrolledSurfaceUV);
                half3 surfaceColor = surfaceSample.rgb * _DarkSurfaceColor.rgb;

                // 2. 表面全体のパルス
                half surfacePulse = (sin(_Time.y * _PulseSpeedSurface) * 0.5 + 0.5) * 0.1 + 0.9;
                surfaceColor *= surfacePulse;

                // 3. 局所的フレア
                half2 flarePos = _FlarePosition.xy;
                half2 flareNoiseUV = IN.uv * 15.0 + _Time.y * _FlareDistortionSpeed;
                half flareNoise = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, flareNoiseUV).r;
                
                half flareDist = distance(IN.uv, flarePos);
                flareDist -= (flareNoise - 0.5) * _FlareDistortion; 

                half flareMask = 1.0 - saturate(flareDist / _FlareSize);
                flareMask = pow(flareMask, 4.0); 

                // 4. フレアの高速パルス
                half flarePulse = (sin(_Time.y * _PulseSpeedFlare) * 0.5 + 0.5) * 0.2 + 0.8;
                half3 flareColor = _FlareColor.rgb * flareMask * _FlareIntensity * flarePulse;

                // 5. 表面全体の合成
                half3 finalSurface = surfaceColor + flareColor;

                // 6. 外部コロナ（全体アニメーション追加）
                half externalFresnel = 1.0 - saturate(dot(normal, viewDir));
                externalFresnel = pow(externalFresnel, _RimPower);
                
                // コロナノイズのUVもスクロールさせる
                half2 scrolledCoronaUV = (IN.uv * _ExternalCoronaScale) + _Time.y * _CoronaScroll.xy;
                half externalNoise = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, scrolledCoronaUV).r;
                
                // コロナの低速パルス
                half externalPulse = (sin(_Time.y * _PulseSpeedSurface * 0.5) * 0.5 + 0.5) * 0.1 + 0.9;
                
                half3 externalCoronaColor = _RimColor.rgb * externalFresnel * externalNoise * _ExternalCoronaIntensity * externalPulse;

                // 7. 最終的な色と強度の合成
                half3 finalColor = finalSurface + externalCoronaColor;
                finalColor *= _OverallEmission;


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif
                return ApplyBuildHologram(half4(finalColor, 1.0), IN.positionOS);
            }
            ENDHLSL
        }
    }
}
