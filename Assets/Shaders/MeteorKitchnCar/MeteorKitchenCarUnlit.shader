Shader "SpaceCasino/MeteorKitchenCarUnlit"
{
    Properties
    {
        [Header(Base Paint Settings)]
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [HDR] _BaseColor("Base Color (HDR)", Color) = (0.5, 0.8, 0.2, 1) // ポップなグリーン

        [Space(15)]
        [Header(Pop Candy Stripes)]
        [HDR] _StripeColor("Stripe Color (HDR)", Color) = (1.0, 0.5, 0.0, 1) // オレンジのストライプ
        _StripeDensity("Stripe Density", Range(1.0, 30.0)) = 15.0
        _StripeSpeed("Stripe Speed", Range(-10.0, 10.0)) = 3.0
        _StripeWidth("Stripe Width", Range(0.1, 0.9)) = 0.7 // 数値が高いほどストライプが細くなる
        
        [Space(15)]
        [Header(Meteor Confetti (Particles))]
        [HDR] _ConfettiColor("Confetti Color (HDR)", Color) = (1.0, 0.9, 0.1, 1) // 弾けるイエロー
        _ConfettiScale("Confetti Scale (Density)", Range(5.0, 100.0)) = 40.0
        _ConfettiSpeed("Confetti Fall Speed", Range(0.0, 20.0)) = 8.0
        _ConfettiAmount("Confetti Amount", Range(0.9, 1.0)) = 0.98

        [Space(15)]
        [Header(Spicy Underglow)]
        [HDR] _GlowColor("Underglow Color (HDR)", Color) = (1.0, 0.1, 0.2, 1) // 激辛レッド
        _GlowHeight("Glow Max Height (Y)", Range(-5.0, 5.0)) = -0.2
        _GlowSoftness("Glow Softness", Range(0.1, 5.0)) = 1.0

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
            #include "Assets/Shaders/PlanetObjectLighting.hlsl"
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
                float4 positionHCS    : SV_POSITION;
                float2 uv             : TEXCOORD0;
                float3 positionOS_var : TEXCOORD1; // オブジェクト座標
                float3 normalWS       : TEXCOORD2;
                float3 positionWS     : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                
                half4 _StripeColor;
                float _StripeDensity;
                float _StripeSpeed;
                float _StripeWidth;

                half4 _ConfettiColor;
                float _ConfettiScale;
                float _ConfettiSpeed;
                float _ConfettiAmount;

                half4 _GlowColor;
                float _GlowHeight;
                float _GlowSoftness;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            // 3D空間用のランダムハッシュ関数
            float hash(float3 p) {
                return frac(sin(dot(p, float3(12.9898, 78.233, 45.164))) * 43758.5453);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionHCS = BuildHologramTransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                
                // オブジェクトのローカル座標をフラグメントシェーダーに渡す
                output.positionOS_var = input.positionOS.xyz;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 posOS = input.positionOS_var;
                float time = _Time.y;

                // 1. ベースカラー
                half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 basePaint = texColor.rgb * _BaseColor.rgb;

                // --- UV非依存（オブジェクト座標）のエフェクト ---

                // 2. ポップ・キャンディストライプ（斜めの動くしま模様）
                // X, Y, Zを足し合わせることで、どの角度から見ても斜めになるように計算
                float stripeWave = sin((posOS.x + posOS.y - posOS.z) * _StripeDensity - time * _StripeSpeed);
                // smoothstepでエッジを少しだけ滑らかにしつつ、くっきりとしたラインを作る
                float stripeMask = smoothstep(_StripeWidth - 0.05, _StripeWidth, stripeWave);
                half3 stripes = stripeMask * _StripeColor.rgb;

                // 3. メテオ・コンフェッティ（降り注ぐデジタル紙吹雪）
                // 時間経過で座標をズラすことで、粒子が降っているように見せる
                float3 movingPos = posOS;
                movingPos.y += time * _ConfettiSpeed;       // 下に向かって降る
                movingPos.z += time * _ConfettiSpeed * 0.5; // 少し斜めに降る
                // 空間をグリッド（ボクセル）状に分割
                float3 voxelPos = floor(movingPos * _ConfettiScale);
                float noiseVal = hash(voxelPos);
                // 一定の閾値を超えたブロックだけを発光させる
                float confettiMask = step(_ConfettiAmount, noiseVal);
                half3 confetti = confettiMask * _ConfettiColor.rgb;

                // 4. 激辛アンダーグロウ（車体下部のネオン照り返し）
                // 車の底（ローカルY座標が低い部分）ほど強く発光するグラデーション
                float glowMask = saturate((_GlowHeight - posOS.y) / _GlowSoftness);
                glowMask = pow(saturate(glowMask), 2.0); // 警告回避のためsaturateで保護
                half3 underglow = glowMask * _GlowColor.rgb;

                // ------------------------------------------------

                // すべての要素を加算・合成
                // ストライプはベースカラーの上にペイントされているように見せる
                half3 finalColor = ApplyPlanetObjectLighting(basePaint + stripes,
                    input.positionWS, normalize(input.normalWS), input.positionHCS)
                    + confetti + underglow;


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(input.positionHCS);
                #endif
                return ApplyBuildHologram(half4(finalColor, texColor.a * _BaseColor.a), input.positionOS_var);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"
            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologram.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;

                half4 _StripeColor;
                float _StripeDensity;
                float _StripeSpeed;
                float _StripeWidth;

                half4 _ConfettiColor;
                float _ConfettiScale;
                float _ConfettiSpeed;
                float _ConfettiAmount;

                half4 _GlowColor;
                float _GlowHeight;
                float _GlowSoftness;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            ShadowVaryings ShadowVert(ShadowAttributes input)
            {
                ShadowVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                output.positionCS = TransformWorldToHClip(
                    ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    output.positionCS.z = min(output.positionCS.z, output.positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #else
                    output.positionCS.z = max(output.positionCS.z, output.positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #endif
                return output;
            }

            half4 ShadowFrag(ShadowVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(input.positionCS);
                #endif
                return 0;
            }
            ENDHLSL
        }
    }
}
