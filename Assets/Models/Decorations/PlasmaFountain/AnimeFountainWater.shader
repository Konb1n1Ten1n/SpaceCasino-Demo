Shader "Custom/AnimeFountainWater_Fade"
{
    Properties
    {
        [MainColor] _BaseColor("Water Color", Color) = (0.4, 0.8, 1.0, 0.8)
        
        [Header(Noise Settings)]
        _NoiseTex("Noise Texture", 2D) = "white" {}
        _ScrollSpeed1("Scroll Speed 1 (X, Y)", Vector) = (0, -1.5, 0, 0)
        
        _NoiseScale2("Noise 2 Scale", Float) = 1.5
        _ScrollSpeed2("Scroll Speed 2 (X, Y)", Vector) = (0.2, -2.0, 0, 0)
        
        [Header(Stylized Settings)]
        _Threshold("Water Threshold", Range(0.01, 1)) = 0.5
        _EdgeSoftness("Edge Softness", Range(0.001, 0.5)) = 0.05

        [Header(Fade Settings)]
        _BottomFade("Bottom Fade Width", Range(0.0, 5.0)) = 0.3
        _TopFade("Top Fade Width", Range(0.0, 1.0)) = 0.1
        [Toggle] _InvertV("Invert V (UV Direction)", Float) = 0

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
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        LOD 100
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off 

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologram.hlsl"
            #if defined(LOD_FADE_CROSSFADE)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionOS   : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _NoiseTex_ST;
                float2 _ScrollSpeed1;
                float _NoiseScale2;
                float2 _ScrollSpeed2;
                float _Threshold;
                float _EdgeSoftness;
                float _BottomFade;
                float _TopFade;
                float _InvertV;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionHCS = BuildHologramTransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _NoiseTex);
                output.positionOS = input.positionOS.xyz;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(input.positionHCS);
                #endif

                // 1層目と2層目のノイズサンプリング
                float2 scrolledUV1 = input.uv + _ScrollSpeed1 * _Time.y;
                half noise1 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, scrolledUV1).r;

                float2 scrolledUV2 = (input.uv * _NoiseScale2) + _ScrollSpeed2 * _Time.y;
                half noise2 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, scrolledUV2).r;

                half combinedNoise = noise1 * noise2 * 2.0;

                // --- ここからフェード処理の追加 ---
                
                // UVのV座標（縦方向）を取得
                float v = input.uv.y;
                // BlenderのUV展開によっては上下が逆転している場合があるため、トグルで反転できるようにする
                v = _InvertV > 0.5 ? 1.0 - v : v;

                // 下端（0.0）と上端（1.0）に向かって0になるグラデーションマスクを作成
                // smoothstep(0, Fade幅, v) は、端からFade幅にかけて 0 -> 1 になる
                float bottomFadeMask = smoothstep(0.0, _BottomFade, v);
                float topFadeMask = smoothstep(1.0, 1.0 - _TopFade, v);
                
                // ノイズの値自体を減衰させる（ここが重要）
                combinedNoise *= (bottomFadeMask * topFadeMask);

                // -----------------------------------

                // アニメ調のパキッとした輪郭を抽出
                half mask = smoothstep(_Threshold - _EdgeSoftness, _Threshold + _EdgeSoftness, combinedNoise);

                half4 finalColor = _BaseColor;
                finalColor.a *= mask;

                return ApplyBuildHologram(finalColor, input.positionOS);
            }
            ENDHLSL
        }
    }
}
