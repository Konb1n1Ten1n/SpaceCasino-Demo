Shader "SpaceCasino/GalaxyLightning"
{
    Properties
    {
        [Header(Base Settings)]
        [MainTexture] _BaseMap("Base Map (Texture)", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (0.05, 0.05, 0.15, 0.8)

        [Space(15)]
        [Header(Lightning Effects)]
        [HDR] _LightningColor("Lightning Color (HDR)", Color) = (0.0, 1.0, 1.0, 1.0)
        
        _Complexity("Arc Complexity (Noise Scale)", Range(1.0, 15.0)) = 4.0
        _LightningWidth("Width Variation", Range(0.1, 5.0)) = 1.2
        _Distortion("Distortion", Range(0.0, 2.0)) = 0.5
        
        _FlowSpeed("Vertical Flow Speed", Range(-5.0, 5.0)) = 1.0
        _FlickerSpeed("Flicker Speed", Range(0.0, 20.0)) = 8.0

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

            // ベースは半透明合成
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On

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
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 localPos : TEXCOORD1; // 3Dノイズ用にローカル座標を取得
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                
                half4 _LightningColor;
                float _Complexity;
                float _LightningWidth;
                float _Distortion;
                float _FlowSpeed;
                float _FlickerSpeed;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            // --- 3D Noise Functions ---
            // 擬似乱数ハッシュ
            float hash(float3 p) 
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            // 3Dバリューノイズ
            float noise(float3 x) 
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);

                return lerp(
                    lerp(lerp(hash(i + float3(0,0,0)), hash(i + float3(1,0,0)), f.x),
                         lerp(hash(i + float3(0,1,0)), hash(i + float3(1,1,0)), f.x), f.y),
                    lerp(lerp(hash(i + float3(0,0,1)), hash(i + float3(1,0,1)), f.x),
                         lerp(hash(i + float3(0,1,1)), hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }

            // FBM (Fractal Brownian Motion) - ノイズを重ねてフラクタルな複雑さを作る
            float fbm(float3 p) 
            {
                float f = 0.0;
                float amp = 0.5;
                for (int i = 0; i < 3; i++) {
                    f += amp * noise(p);
                    p *= 2.0;
                    amp *= 0.5;
                }
                return f;
            }
            // --------------------------

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionHCS = BuildHologramTransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                
                // オブジェクト空間の座標をフラグメントへ渡す
                output.localPos = input.positionOS.xyz;
                
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(input.positionHCS);
                #endif

                // 1. ベースカラーのサンプリング
                half4 baseTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 baseColor = baseTex.rgb * _BaseColor.rgb;
                half baseAlpha = baseTex.a * _BaseColor.a;

                // 2. 電撃の座標計算
                float time = _Time.y;
                float3 p = input.localPos * _Complexity;
                
                // Y軸方向にスクロールさせる（下から上に昇るような動き）
                p.y -= time * _FlowSpeed;

                // ノイズを使って空間を歪ませる（枝分かれのランダムさ）
                float3 distortedPos = p + (noise(p + time * 2.0) - 0.5) * _Distortion;

                // 3. 稲妻のコア（芯）の生成
                // FBMで生成した0〜1の値を0.5を中心に折り返し、その逆数を取ることで鋭い光の線を生成
                float n = fbm(distortedPos);
                float dist = abs(n - 0.5);
                
                // 0除算を防ぎつつ、_LightningWidthで太さを調整
                float lightningIntensity = (0.01 * _LightningWidth) / (dist + 0.005);
                
                // 4. 点滅（フリッカー）エフェクト
                // ノイズを使ったランダムな明滅で、放電しているようなパルスを作る
                float flicker = noise(float3(time * _FlickerSpeed, 0, 0));
                float pulse = lerp(0.2, 1.5, flicker); // 0.2〜1.5の範囲で明滅
                lightningIntensity *= pulse;

                // 不要に広がりすぎる光をカット（コントラスト調整）
                lightningIntensity = pow(saturate(lightningIntensity), 1.5);

                // 5. 最終カラー合成
                // ベースカラーの上に電撃（HDR）を加算
                half3 finalColor = baseColor + (lightningIntensity * _LightningColor.rgb);
                
                // 電撃が走っている部分はアルファ値を上げて不透明（発光）に近づける
                half finalAlpha = saturate(baseAlpha + lightningIntensity);

                return ApplyBuildHologram(half4(finalColor, finalAlpha), input.localPos);
            }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
