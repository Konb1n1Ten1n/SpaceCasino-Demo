// プレイヤードローン機体用リッチシェーダー。
// URPのPBRライティングに Fresnelリム／イリデッセンス／HDRエミッション（脈動・フリッカー）を加算する。
// SkinnedMeshRenderer で使用（特別な対応は不要）。Bloomポストプロセスとの併用でネオン感が増す。
Shader "Custom/SpaceCasino/PlayerDroneRich"
{
    Properties
    {
        // ─────────────────────────────────────────────────────────
        // ベース（PBR）
        // ─────────────────────────────────────────────────────────
        [Header(Base)]
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (0.85, 0.87, 0.95, 1)
        _Metallic("Metallic", Range(0, 1)) = 0.8
        _Smoothness("Smoothness", Range(0, 1)) = 0.75

        // ─────────────────────────────────────────────────────────
        // Fresnelリムライト（輪郭のネオン発光）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Rim Light)]
        [HDR] _RimColor("Rim Color", Color) = (0.2, 0.8, 1.6, 1)
        _RimPower("Rim Power", Range(0.5, 8)) = 3.0
        _RimIntensity("Rim Intensity", Range(0, 4)) = 1.2

        // ─────────────────────────────────────────────────────────
        // イリデッセンス（視線角で色相が回る玉虫色）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Iridescence)]
        _IridescenceStrength("Iridescence Strength", Range(0, 2)) = 0.35
        _IridescenceScale("Iridescence Hue Scale", Range(0, 3)) = 1.0
        _IridescenceShift("Iridescence Hue Shift", Range(0, 1)) = 0.0

        // ─────────────────────────────────────────────────────────
        // エミッション（脈動）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Emission)]
        [HDR] _EmissionColor("Emission Color", Color) = (0, 0, 0, 1)
        _EmissionPulseSpeed("Pulse Speed", Range(0, 10)) = 2.0
        _EmissionPulseAmount("Pulse Amount", Range(0, 1)) = 0.15

        // ─────────────────────────────────────────────────────────
        // フリッカー（スラスター炎用の明滅。通常マテリアルは 0 のまま）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Flame Flicker)]
        _FlickerSpeed("Flicker Speed", Range(0, 30)) = 0
        _FlickerAmount("Flicker Amount", Range(0, 1)) = 0

        // ─────────────────────────────────────────────────────────
        // カメラ近傍ディゾルブ（1人称ビューの「手元だけ表示」用）
        // 距離0で完全に無効。1人称ビューが MaterialPropertyBlock で距離を上書きする
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Near Dissolve)]
        _NearDissolveDistance("Near Dissolve Distance", Range(0, 3)) = 0
        _NearDissolveEdgeWidth("Near Dissolve Edge Width", Range(0.01, 0.5)) = 0.12
        [HDR] _NearDissolveEdgeColor("Near Dissolve Edge Color", Color) = (0.3, 1.2, 2.2, 1)
        _NearDissolveNoiseScale("Near Dissolve Noise Scale", Range(0, 60)) = 14
        _NearDissolveNoiseAmount("Near Dissolve Noise Amount", Range(0, 1)) = 0.35
        [HideInInspector] _FirstPersonWorldOffset("First Person World Offset", Vector) = (0, 0, 0, 0)
        [HideInInspector] _FirstPersonBrightnessScale("First Person Brightness Scale", Float) = 1
        [HideInInspector] _FirstPersonEdgeScale("First Person Edge Scale", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderType"     = "Opaque"
            "Queue"          = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // SRP Batcher 互換のため全パスで同一の UnityPerMaterial CBUFFER を共有する
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4  _BaseColor;
            half   _Metallic;
            half   _Smoothness;
            half4  _RimColor;
            half   _RimPower;
            half   _RimIntensity;
            half   _IridescenceStrength;
            half   _IridescenceScale;
            half   _IridescenceShift;
            half4  _EmissionColor;
            half   _EmissionPulseSpeed;
            half   _EmissionPulseAmount;
            half   _FlickerSpeed;
            half   _FlickerAmount;
            float  _NearDissolveDistance;
            half   _NearDissolveEdgeWidth;
            half4  _NearDissolveEdgeColor;
            half   _NearDissolveNoiseScale;
            half   _NearDissolveNoiseAmount;
            float4 _FirstPersonWorldOffset;
            float4x4 _FirstPersonWorldToView;
            half _FirstPersonBrightnessScale;
            half _FirstPersonEdgeScale;
        CBUFFER_END

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        // 手元モデルは原点付近で計算し、投影の際に大きなワールド座標を経由しない。
        // w=0の通常モデル・リモートアバターは従来の投影をそのまま使う。
        float4 DronePositionHClip(float3 positionWS)
        {
            if (_FirstPersonWorldOffset.w > 0.5)
                return mul(UNITY_MATRIX_P, mul(_FirstPersonWorldToView, float4(positionWS, 1.0)));
            return TransformWorldToHClip(positionWS);
        }

        float3 DroneLightingPositionWS(float3 positionWS)
        {
            return positionWS + _FirstPersonWorldOffset.xyz;
        }

        // カメラ近傍ディゾルブのカット閾値（ワールド座標のsinノイズで境界を不規則に溶かす）。
        // _NearDissolveDistance=0 のとき閾値0となり一切カットされない（乗算ノイズのため）。
        float NearDissolveThreshold(float3 positionWS)
        {
            float s = _NearDissolveNoiseScale;
            float n = 0.5 + 0.5 * sin(positionWS.x * s) * sin(positionWS.y * s * 1.31) * sin(positionWS.z * s * 1.73);
            return _NearDissolveDistance * (1.0 + (n - 0.5) * _NearDissolveNoiseAmount);
        }
        ENDHLSL

        // ─────────────────────────────────────────────────────────
        // ForwardLit
        // ─────────────────────────────────────────────────────────
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                float3 positionRelativeWS : TEXCOORD4;
            };

            // 色相(0-1)からRGBへ（イリデッセンス用の簡易変換）
            half3 HueToRgb(half h)
            {
                half r = abs(h * 6.0 - 3.0) - 1.0;
                half g = 2.0 - abs(h * 6.0 - 2.0);
                half b = 2.0 - abs(h * 6.0 - 4.0);
                return saturate(half3(r, g, b));
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS);

                output.positionCS = DronePositionHClip(posInputs.positionWS);
                output.positionWS = DroneLightingPositionWS(posInputs.positionWS);
                output.positionRelativeWS = posInputs.positionWS;
                output.normalWS   = normInputs.normalWS;
                output.uv         = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fogFactor  = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                // ── カメラ近傍ディゾルブ（1人称の「手元だけ表示」。距離0なら常に不発） ──
                float distToCam = _FirstPersonWorldOffset.w > 0.5
                    ? length(input.positionRelativeWS) : distance(input.positionWS, GetCameraPositionWS());
                float cutThreshold = NearDissolveThreshold(input.positionWS);
                clip(distToCam - cutThreshold);

                float3 normalWS  = normalize(input.normalWS);
                float3 viewDirWS = _FirstPersonWorldOffset.w > 0.5
                    ? normalize(-input.positionRelativeWS) : GetWorldSpaceNormalizeViewDir(input.positionWS);

                // ── サーフェス ──
                half4 baseTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo     = baseTex.rgb * _BaseColor.rgb;
                surfaceData.metallic   = _Metallic;
                surfaceData.smoothness = _Smoothness;
                surfaceData.occlusion  = 1.0;
                surfaceData.alpha      = 1.0;

                // ── エミッション合成（リム＋イリデッセンス＋脈動・フリッカー） ──
                half ndv     = saturate(dot(normalWS, viewDirWS));
                half fresnel = pow(1.0 - ndv, _RimPower);

                half3 rim = _RimColor.rgb * fresnel * _RimIntensity * _FirstPersonEdgeScale;

                // 視線角に応じて色相を回し、エッジほど強く乗せる
                half3 irid = HueToRgb(frac(_IridescenceShift + (1.0 - ndv) * _IridescenceScale))
                             * fresnel * _IridescenceStrength * _FirstPersonEdgeScale;

                // ゆっくり脈動（Lens想定）＋高速フリッカー（Flame想定）
                half pulse   = 1.0 + sin(_Time.y * _EmissionPulseSpeed) * _EmissionPulseAmount;
                half flicker = 1.0 + (sin(_Time.y * _FlickerSpeed)
                                      + sin(_Time.y * _FlickerSpeed * 1.73 + 1.3)) * 0.5 * _FlickerAmount;

                surfaceData.emission = _EmissionColor.rgb * pulse * flicker + rim + irid;

                // カット境界のネオン発光エッジ（ディゾルブ有効時のみ。step で距離0時の誤発光を防ぐ）
                half dissolveEdge = (1.0 - saturate((distToCam - cutThreshold) / _NearDissolveEdgeWidth))
                                    * step(0.0001, _NearDissolveDistance);
                surfaceData.emission += _NearDissolveEdgeColor.rgb * dissolveEdge * _FirstPersonEdgeScale;

                // ── ライティング入力 ──
                InputData inputData = (InputData)0;
                inputData.positionWS   = input.positionWS;
                inputData.normalWS     = normalWS;
                inputData.viewDirectionWS = viewDirWS;
                inputData.shadowCoord  = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord     = input.fogFactor;
                inputData.bakedGI      = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask   = half4(1, 1, 1, 1);

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb *= _FirstPersonBrightnessScale;
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return color;
            }
            ENDHLSL
        }

        // ─────────────────────────────────────────────────────────
        // ShadowCaster（影を落とす）
        // ─────────────────────────────────────────────────────────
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
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
            };

            ShadowVaryings ShadowVert(ShadowAttributes input)
            {
                ShadowVaryings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS   = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                output.positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    output.positionCS.z = min(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    output.positionCS.z = max(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return output;
            }

            half4 ShadowFrag(ShadowVaryings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        // ─────────────────────────────────────────────────────────
        // DepthOnly（深度プリパス用）
        // ─────────────────────────────────────────────────────────
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 positionRelativeWS : TEXCOORD1;
            };

            DepthVaryings DepthVert(DepthAttributes input)
            {
                DepthVaryings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionWS = DroneLightingPositionWS(positionWS);
                output.positionRelativeWS = positionWS;
                output.positionCS = DronePositionHClip(positionWS);
                return output;
            }

            half4 DepthFrag(DepthVaryings input) : SV_Target
            {
                // ForwardLit と同じカットを深度にも適用する（プリパス深度との不一致による黒抜け防止）
                float distToCam = _FirstPersonWorldOffset.w > 0.5
                    ? length(input.positionRelativeWS) : distance(input.positionWS, GetCameraPositionWS());
                clip(distToCam - NearDissolveThreshold(input.positionWS));
                return 0;
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
