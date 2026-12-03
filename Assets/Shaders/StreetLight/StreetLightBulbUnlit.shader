Shader "SpaceCasino/StreetLightBulbUnlit"
{
    Properties
    {
        [Header(Mode Switch)]
        [Toggle] _IsElectric("Electric Wave Mode (ON) / Calm Mode (OFF)", Float) = 1.0

        [Space(15)]
        [Header(Calm Mode Settings)]
        [HDR] _CalmColor("Calm Color (HDR)", Color) = (1.0, 0.8, 0.2, 1) // 温かみのあるオレンジ
        _CalmSpeed("Calm Pulse Speed", Range(0.1, 5.0)) = 1.0

        [Space(15)]
        [Header(Electric Wave Mode Settings)]
        [HDR] _ElectricBase("Base Core Color (HDR)", Color) = (0.05, 0.0, 0.1, 1) // 暗い背景色
        [HDR] _ElectricColor1("Wave Color 1 (HDR)", Color) = (0.0, 1.0, 1.0, 1) // シアンの電流
        [HDR] _ElectricColor2("Wave Color 2 (HDR)", Color) = (1.0, 0.0, 1.0, 1) // マゼンタの電流
        _ElectricScale("Wave Scale", Range(0.5, 20.0)) = 3.0
        _ElectricSpeed("Wave Speed", Range(0.1, 10.0)) = 4.0
        _ElectricSharpness("Line Sharpness", Range(1.0, 50.0)) = 20.0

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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS    : SV_POSITION;
                float2 uv             : TEXCOORD0;
                float3 positionOS_var : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                float _IsElectric;
                
                half4 _CalmColor;
                float _CalmSpeed;

                half4 _ElectricBase;
                half4 _ElectricColor1;
                half4 _ElectricColor2;
                float _ElectricScale;
                float _ElectricSpeed;
                float _ElectricSharpness;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            // 3D空間上でうねる「波」を作るための関数
            float plasmaWave(float3 p, float t) {
                float v = 0.0;
                v += sin(p.x * 10.0 + t);
                v += sin(p.y * 10.0 - t * 1.2);
                v += sin(p.z * 10.0 + t * 0.8);
                v += sin((p.x + p.y) * 15.0 - t);
                return v * 0.25; // 概ね -1.0 ~ 1.0 の範囲に収める
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionHCS = BuildHologramTransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.positionOS_var = input.positionOS.xyz; // オブジェクト座標を渡す
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float time = _Time.y;
                float3 posOS = input.positionOS_var;

                // --- 1. Calm Mode (落ち着いた発光) ---
                // ゆっくりと明滅するサイン波
                float calmPulse = sin(time * _CalmSpeed) * 0.2 + 0.8; 
                half3 calmEffect = _CalmColor.rgb * calmPulse;

                // --- 2. Electric Wave Mode (電気の波) ---
                float3 scaledPos = posOS * _ElectricScale;
                
                // 異なるベクトルと速度で2つの波を生成し、交差させる
                float w1 = plasmaWave(scaledPos, time * _ElectricSpeed);
                float w2 = plasmaWave(scaledPos * 1.5 + float3(1.1, 2.2, 3.3), -time * _ElectricSpeed * 1.3);

                // abs() で波を反転させてマイナスを無くし、1.0から引くことで「鋭い線（フィラメント）」にする
                // さらに pow() で線を細く引き締める（saturateで警告回避）
                float line1 = pow(saturate(1.0 - abs(w1)), _ElectricSharpness);
                float line2 = pow(saturate(1.0 - abs(w2)), _ElectricSharpness);

                // ベースカラーと2色の電流を合成（発光を強調するために電流は2倍にしています）
                half3 electricEffect = _ElectricBase.rgb 
                                     + (line1 * _ElectricColor1.rgb * 2.0) 
                                     + (line2 * _ElectricColor2.rgb * 2.0);

                // --- 3. モードの切り替え ---
                // _IsElectricが0.5以上なら電気モード、それ未満なら落ち着いたモード
                half3 finalColor = lerp(calmEffect, electricEffect, step(0.5, _IsElectric));


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(input.positionHCS);
                #endif
                return ApplyBuildHologram(half4(finalColor, 1.0), input.positionOS_var);
            }
            ENDHLSL
        }
    }
}
