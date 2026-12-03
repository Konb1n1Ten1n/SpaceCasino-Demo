Shader "Custom/ArchitectureGlobe"
{
    Properties
    {
        [Header(Base Settings)]
        [HDR] _BaseColor("Base Color", Color) = (0, 0.5, 1, 1)
        [HDR] _FresnelColor("Fresnel Color", Color) = (0.5, 0.5, 0.5, 1) 
        _FresnelPower("Fresnel Power", Range(0.1, 10)) = 2.0
        
        [Header(Architecture Mode)]
        _ArchitectureMode("Architecture Mode (0-1)", Range(0, 1)) = 0
        [HDR] _LineColor("Line Color", Color) = (0, 1, 1, 1)
        
        [Header(Wireframe Settings)]
        _GridWidth("Wireframe Edge Width", Range(0.001, 0.1)) = 0.015
        
        [Header(Cyber Animation)]
        _AnimSpeed("Animation Speed", Range(0.0, 10.0)) = 2.0
        _EffectTiling("Effect Tiling (Density)", Range(0.1, 20.0)) = 5.0
        _PulseIntensity("Pulse Intensity", Range(0.0, 3.0)) = 1.0
        _LaserTail("Laser Tail Length", Range(0.01, 1.0)) = 0.15
        _EmissionBoost("Emission Boost (HDR)", Range(0.0, 10.0)) = 2.5

        [Header(Decal Shadow)]
        _DecalShadowStrength("Decal Shadow Strength", Range(0.0, 1.0)) = 0.85
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #pragma multi_compile _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile _ _DECAL_LAYERS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float2 uv2 : TEXCOORD2;  // UV2 (Barycentric座標) を TEXCOORD2 から読み込む
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewDirWS : TEXCOORD2;
                float4 positionSS : TEXCOORD3;
                float3 positionOS : TEXCOORD4;
                float3 barycentric : TEXCOORD5;  // Barycentric座標
                float3 positionWS : TEXCOORD6;   // 影サンプリング用ワールド座標
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _FresnelColor;
            float _FresnelPower;
            float _ArchitectureMode;
            half4 _LineColor;
            float _GridWidth;
            float _AnimSpeed;
            float _EffectTiling;
            float _PulseIntensity;
            float _LaserTail;
            float _EmissionBoost;
            float _DecalShadowStrength;
            CBUFFER_END

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(positionWS);
                output.positionSS = ComputeScreenPos(output.positionCS);
                output.positionOS = input.positionOS.xyz;
                output.positionWS = positionWS;
                
                // UV2 から Barycentric座標を復元（Z成分を計算）
                output.barycentric = float3(input.uv2.x, input.uv2.y, 1.0 - input.uv2.x - input.uv2.y);
                
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                
                float fresnel = pow(1.0 - saturate(dot(normalize(input.viewDirWS), normalize(input.normalWS))), _FresnelPower);

                // ==========================================================
                // ★ Barycentric座標による完璧なワイヤーフレーム描画
                // ==========================================================
                
                // Barycentric座標（各頂点からの距離を表す 0〜1 の値）
                float3 bary = input.barycentric;
                
                // 各辺からの最短距離を計算（0に近いほど辺に近い）
                float edgeFactor = min(min(bary.x, bary.y), bary.z);
                
                // アンチエイリアス（ピクセル間の微分を使って滑らかに）
                float fw = fwidth(edgeFactor);
                float halfWidth = _GridWidth * 0.5;
                
                // smoothstep で滑らかに線を描画（1 = 線上、0 = それ以外）
                float wireframeLine = 1.0 - smoothstep(halfWidth - fw, halfWidth + fw, edgeFactor);
                
                // ==========================================================
                // ★ サイバーパンク・エナジーパルス + シューティング・レーザー
                // ==========================================================
                
                // タイムベースのアニメーション座標
                float timeOffset = _Time.y * _AnimSpeed;
                float animCoord = frac(input.uv.x * _EffectTiling + timeOffset);
                
                // 【パルス】ネオン管のような滑らかな明滅（sin波による脈動）
                float pulse = sin(animCoord * 6.28318530718) * 0.5 + 0.5; // 0〜1
                pulse = pow(pulse, 2.0 - _PulseIntensity); // 強度調整（値が大きいほど鋭く光る）
                float pulseGlow = pulse * _PulseIntensity;
                
                // 【レーザー】鋭い光の弾が駆け抜ける（指数関数的な尾を引く光）
                float laserPeak = 1.0 - animCoord; // 進行方向を逆転（1→0）
                float laserDecay = exp(-laserPeak / _LaserTail); // 指数関数的減衰
                float laserShot = laserDecay * smoothstep(0.95, 1.0, laserPeak); // 先端を鋭くする
                
                // パルスとレーザーを加算合成（HDRブースト）
                float cyberEffect = (pulseGlow + laserShot * 2.0) * _EmissionBoost;
                
                // ワイヤーフレーム線にエフェクトを乗算
                float finalWireframe = wireframeLine * (1.0 + cyberEffect);
                
                // ==========================================================

                float3 baseOutput = lerp(_BaseColor.rgb, _FresnelColor.rgb, fresnel);
                float luminance = dot(_BaseColor.rgb, float3(0.2126, 0.7152, 0.0722));
                
                // アーキテクチャモード時の発光出力
                float3 archOutput = (luminance * 0.2) + (finalWireframe * _LineColor.rgb);
                float3 finalRGB = lerp(baseOutput, archOutput, _ArchitectureMode);

                #if defined(_DBUFFER_MRT1) || defined(_DBUFFER_MRT2) || defined(_DBUFFER_MRT3)
                    // DBuffer から地面デカールを取得する
                    // （baseColor.w = 1 - デカール被覆率。rgb は被覆率で事前乗算済み）
                    FETCH_DBUFFER(DBuffer, _DBufferTexture, int2(input.positionCS.xy));
                    DecalSurfaceData decalSurfaceData;
                    DECODE_FROM_DBUFFER(DBuffer, decalSurfaceData);

                    // デカール被覆部分にのみメインライトのリアルタイム影を適用する
                    // （上に置かれた建築オブジェクトの影が地面デカールに落ちる。惑星本来の見た目は不変）
                    half decalShadow = 1.0;
                    #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE) || defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                        float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                        decalShadow = lerp(1.0, MainLightRealtimeShadow(shadowCoord), _DecalShadowStrength);
                    #endif

                    finalRGB = finalRGB * decalSurfaceData.baseColor.w + decalSurfaceData.baseColor.xyz * decalShadow;
                #endif

                return float4(finalRGB, 1.0);
            }
            ENDHLSL
        }

        // --- DepthNormals Pass ---
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            ColorMask RG

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _WRITE_RENDERING_LAYERS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings DepthNormalsVertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS   = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            void DepthNormalsFragment(
                Varyings input
                , out float4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 normalWS = normalize(input.normalWS);
                float3 normalVS = normalize(TransformWorldToViewDir(normalWS));
                outNormalWS = float4(normalVS.xy * 0.5 + 0.5, 0.0, 0.0);

            #ifdef _WRITE_RENDERING_LAYERS
                // デカールレイヤー用にレンダリングレイヤーを書き込む
                // （惑星をデカール受け面として識別するために必要）
                outRenderingLayers = EncodeMeshRenderingLayer();
            #endif
            }
            ENDHLSL
        }

        // --- DepthOnly Pass ---
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings DepthOnlyVertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 DepthOnlyFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return 0;
            }
            ENDHLSL
        }
    }

    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
