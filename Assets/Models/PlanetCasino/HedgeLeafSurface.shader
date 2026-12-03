// 角の生け垣専用。既存のトゥーン照明と描画パスを保ち、葉の輪郭を表面に加える。
// 3段のバンド陰影、硬い金属反射、血の赤いリム、発光脈動をまとめて制御する。
Shader "Custom/SpaceCasino/HedgeLeafSurface"
{
    Properties
    {
        [Header(Base)]
        [MainColor] _BaseColor("Base Color", Color)      = (0.020, 0.020, 0.025, 1)
        _ShadowColor("Shadow Color", Color)              = (0.005, 0.005, 0.008, 1)
        _MidColor("Mid Color", Color)                    = (0.012, 0.012, 0.016, 1)

        _LeafScale("葉模様の密度", Range(1,24)) = 22
        _LeafContrast("葉模様の明度差", Range(0,0.5)) = 0.20

        [Space(10)][Header(Toon Bands)]
        _ShadeThreshold("Shade Threshold", Range(0,1))   = 0.35
        _MidThreshold("Mid Threshold", Range(0,1))       = 0.65
        _ShadeSoftness("Shade Softness", Range(0.001,0.5)) = 0.05

        [Space(10)][Header(Specular)]
        [HDR] _SpecColor("Spec Color", Color)            = (1, 0.85, 0.5, 1)
        _SpecThreshold("Spec Threshold", Range(0,1))     = 0.85
        _SpecSmoothness("Spec Smoothness", Range(0.001,0.5)) = 0.02

        [Space(10)][Header(Rim)]
        [HDR] _RimColor("Rim Color", Color)              = (0.82, 0.08, 0.06, 1)
        _RimPower("Rim Power", Range(0.5,8))             = 2.5
        _RimIntensity("Rim Intensity", Range(0,4))       = 0.6

        [Space(10)][Header(Emission)]
        [HDR] _EmissionColor("Emission Color", Color)    = (0, 0, 0, 1)
        _EmissionIntensity("Emission Intensity", Range(0,10)) = 1.0

        [Space(10)][Header(Pulse)]
        _PulseSpeed("Pulse Speed", Range(0,8))           = 1.5
        _PulseAmount("Pulse Amount", Range(0,1))         = 0.0

        [Space(10)][Header(BGM Reactive)]
        // CasinoPlanetBgmReactor が Shader.SetGlobalFloat で流す _CasinoBgmLevel / _CasinoBgmBeat に反応する強さ。
        // 0 のとき完全に無効（既存モニュメントの既定値）
        _BgmReactStrength("BGM React Strength", Range(0,8)) = 0.0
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
        // URP 17.4 の現行 Forward+ キーワードへ接続しつつ、
        // 指示上保持する旧 _FORWARD_PLUS variant の非推奨警告だけを抑制する
        #if defined(_FORWARD_PLUS) && !defined(_CLUSTER_LIGHT_LOOP)
            #define _CLUSTER_LIGHT_LOOP 1
        #endif
        #define UNIVERSAL_FORWARD_PLUS_KEYWORD_DEPRECATED_INCLUDED
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // SRP Batcher 互換のため、全パスで同じ UnityPerMaterial CBUFFER を共有する
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _ShadowColor;
            half4 _MidColor;
            half  _ShadeThreshold;
            half  _MidThreshold;
            half  _ShadeSoftness;
            half4 _SpecColor;
            half  _SpecThreshold;
            half  _SpecSmoothness;
            half4 _RimColor;
            half  _RimPower;
            half  _RimIntensity;
            half4 _EmissionColor;
            half  _EmissionIntensity;
            half  _PulseSpeed;
            half  _PulseAmount;
            half  _BgmReactStrength;
            half  _LeafScale;
            half  _LeafContrast;
        CBUFFER_END

        // CasinoPlanetBgmReactor が Shader.SetGlobalFloat で駆動するグローバル値。
        // マテリアル単位の値ではないため UnityPerMaterial CBUFFER の外に置く
        float _CasinoBgmLevel; // 低音の平滑エネルギー 0..1
        float _CasinoBgmBeat;  // ビート瞬間値 0..1

        // 樹冠に入り込んだカメラの手前を抜く近接フェード（詳細は include 側のコメント参照）
        #include "Assets/Shaders/Common/BuildObjectProximityFade.hlsl"

        half3 EvaluateToonBand(half ndotl)
        {
            half shadeBand = smoothstep(
                _ShadeThreshold - _ShadeSoftness,
                _ShadeThreshold + _ShadeSoftness,
                ndotl);
            half midBand = smoothstep(
                _MidThreshold - _ShadeSoftness,
                _MidThreshold + _ShadeSoftness,
                ndotl);

            half3 color = lerp(_ShadowColor.rgb, _MidColor.rgb, shadeBand);
            return lerp(color, _BaseColor.rgb, midBand);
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
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile_fog

            // 環境装飾の散布を Graphics.RenderMeshInstanced で描くために必要
            #pragma multi_compile_instancing

            // 散布物を BatchRendererGroup で描くために必要。
            // これが無いと BRG 経路で1個も描画されない。target 4.5 は
            // 頂点ステージから ByteAddressBuffer を読むために要る。
            #pragma target 4.5
            #pragma multi_compile _ DOTS_INSTANCING_ON

            // Mesh LOD の切り替えと、草の間引きの出入りをディザで滑らかにする。
            // ⚠️ multi_compile_fragment ではなく multi_compile で宣言すること。
            // fragment 限定キーワードだと BatchDrawCommandFlags.LODCrossFadeKeyword による
            // ドローコマンド単位のキーワード切り替えが届かず、クロスフェードが一切効かない
            // （URP 自身の Lit.shader も multi_compile で宣言している）。
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #if defined(LOD_FADE_CROSSFADE)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS     : SV_POSITION;
                float3 positionWS     : TEXCOORD0;
                half3  normalWS       : TEXCOORD1;
                half3  vertexLighting : TEXCOORD2;
                half   fogFactor      : TEXCOORD3;
                float3 leafPositionOS : TEXCOORD4;
                half3 leafNormalOS : TEXCOORD5;
                // ⚠️ LODクロスフェードに必須。フェード値は UNITY_SETUP_INSTANCE_ID が
                // static 変数へ書くだけなので、頂点で設定してもフラグメントには渡らない。
                // インスタンスIDを渡してフラグメント側でも SETUP し直す必要がある。
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInputs = GetVertexNormalInputs(input.normalOS);

                output.positionCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.normalWS = normalInputs.normalWS;
                output.vertexLighting = VertexLighting(positionInputs.positionWS, normalInputs.normalWS);
                output.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);
                output.leafPositionOS = input.positionOS.xyz;
                output.leafNormalOS = input.normalOS;
                return output;
            }

            half3 EvaluateSpecular(
                Light light,
                half3 normalWS,
                half3 viewDirectionWS)
            {
                half3 halfDirection = SafeNormalize(light.direction + viewDirectionWS);
                half ndoth = saturate(dot(normalWS, halfDirection));
                half specularBand = smoothstep(
                    _SpecThreshold - _SpecSmoothness,
                    _SpecThreshold + _SpecSmoothness,
                    ndoth);
                half attenuation = light.distanceAttenuation * light.shadowAttenuation;
                return _SpecColor.rgb * light.color * specularBand * attenuation;
            }

            half3 EvaluateMainLight(
                Light light,
                half3 normalWS,
                half3 viewDirectionWS)
            {
                half ndotl = saturate(dot(normalWS, light.direction));
                half shadowedNdotL = ndotl * light.shadowAttenuation;
                half3 diffuse = EvaluateToonBand(shadowedNdotL)
                    * light.color
                    * light.distanceAttenuation;
                return diffuse + EvaluateSpecular(light, normalWS, viewDirectionWS);
            }

            half3 EvaluateAdditionalLight(
                Light light,
                half3 normalWS,
                half3 viewDirectionWS)
            {
                half ndotl = saturate(dot(normalWS, light.direction));
                half3 litBand = EvaluateToonBand(ndotl);

                // 追加ライトは暗部色との差分だけを加え、ライト数による暗部色の重複を防ぐ
                half3 diffuseLift = max(litBand - _ShadowColor.rgb, 0.0h);
                half attenuation = light.distanceAttenuation * light.shadowAttenuation;
                half3 diffuse = diffuseLift * light.color * attenuation;
                return diffuse + EvaluateSpecular(light, normalWS, viewDirectionWS);
            }

            // 葉をセル中央に固定せず、向きと間隔を変える。時間に依存しない。
            float3 LeafHash(float2 cell)
            {
                float3 h = frac(float3(cell.xyx) * float3(0.1031, 0.1030, 0.0973));
                h += dot(h, h.yxz + 33.33);
                return frac((h.xxy + h.yxx) * h.zyx);
            }

            half LeafSurface(float2 uv)
            {
                float2 cell = floor(uv);
                float2 local = frac(uv);
                float coverage = 0;
                float fold = 0;
                float footprint = max(length(ddx(uv)), length(ddy(uv)));
                float aa = max(footprint * 1.5, 0.015);
                [unroll] for (int y = -1; y <= 1; ++y)
                [unroll] for (int x = -1; x <= 1; ++x)
                {
                    float2 offset = float2(x, y);
                    float3 h = LeafHash(cell + offset);
                    float2 q = local - offset - (0.22 + h.xy * 0.56);
                    float angle = h.z * 6.2831853;
                    float sn, cs; sincos(angle, sn, cs);
                    q = float2(cs*q.x - sn*q.y, sn*q.x + cs*q.y);
                    // 両端が尖った葉形。片側の控えめな明度差で葉脈方向を示す。
                    float shape = abs(q.x) / 0.52 + q.y*q.y / 0.065;
                    float leaf = 1.0 - smoothstep(1.0-aa, 1.0+aa, shape);
                    coverage = max(coverage, leaf);
                    fold = max(fold, leaf * smoothstep(-0.025, 0.025, q.y) * (0.5+h.z*0.5));
                }
                // 遠景では平均色に戻し、細模様が点滅しないようにする。
                float fade = 1.0 - smoothstep(0.12, 0.65, footprint);
                return 1.0 + _LeafContrast * (coverage * 0.7 + fold * 0.45 - 0.6) * fade;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // フラグメント側でも呼ばないと unity_LODFade が 0 のままになり、
                // クロスフェード有効時に全ピクセルが clip される。
                UNITY_SETUP_INSTANCE_ID(input);

                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(input.positionCS);
                #endif

                ApplyBuildObjectProximityFade(input.positionWS, input.positionCS);

                half3 normalWS = normalize(input.normalWS);
                half3 viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewDirectionWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = input.fogFactor;
                inputData.vertexLighting = input.vertexLighting;
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1.0h, 1.0h, 1.0h, 1.0h);

                Light mainLight = GetMainLight(inputData.shadowCoord);
                uint meshRenderingLayers = GetMeshRenderingLayer();
                half3 color = IsMatchingLightLayer(mainLight.layerMask, meshRenderingLayers)
                    ? EvaluateMainLight(mainLight, normalWS, viewDirectionWS) : 0.0h;

                #if defined(_ADDITIONAL_LIGHTS) || USE_CLUSTER_LIGHT_LOOP
                    uint pixelLightCount = GetAdditionalLightsCount();

                    // Forward+ では追加の平行光源を先に処理する
                    #if USE_CLUSTER_LIGHT_LOOP
                    [loop]
                    for (uint lightIndex = 0u;
                         lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS);
                         ++lightIndex)
                    {
                        CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                        Light light = GetAdditionalLight(
                            lightIndex,
                            inputData.positionWS,
                            inputData.shadowMask);
                        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
                            color += EvaluateAdditionalLight(light, normalWS, viewDirectionWS);
                    }
                    #endif

                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        Light light = GetAdditionalLight(
                            lightIndex,
                            inputData.positionWS,
                            inputData.shadowMask);
                        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
                            color += EvaluateAdditionalLight(light, normalWS, viewDirectionWS);
                    LIGHT_LOOP_END
                #endif

                #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                    color += inputData.vertexLighting * _BaseColor.rgb;
                #endif

                half rim = pow(
                    1.0h - saturate(dot(normalWS, viewDirectionWS)),
                    _RimPower);
                color += _RimColor.rgb * rim * _RimIntensity;

                // Pulse Amount が 0 の場合は係数が常に 1 になり、脈動を完全に無効化できる
                half pulse = 1.0h + sin(_Time.y * _PulseSpeed) * _PulseAmount;
                // BGM React Strength が 0 の場合は係数が常に 1 になり、BGM連動を完全に無効化できる
                half bgmBoost = 1.0h + saturate(_CasinoBgmLevel + _CasinoBgmBeat) * _BgmReactStrength;
                color += _EmissionColor.rgb
                    * _EmissionIntensity
                    * max(pulse, 0.0h)
                    * bgmBoost;

                // オブジェクト空間の三方向投影。惑星の位置・回転に追従する。
                float3 weights = pow(abs(input.leafNormalOS), 4.0);
                weights /= max(dot(weights, float3(1,1,1)), 1e-5);
                float3 p = input.leafPositionOS * _LeafScale;
                half surface = LeafSurface(p.yz) * weights.x
                    + LeafSurface(p.xz) * weights.y + LeafSurface(p.xy) * weights.z;
                color *= surface;
                color = MixFog(color, inputData.fogCoord);
                return half4(color, 1.0h);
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
            #pragma multi_compile_instancing

            // BatchRendererGroup 経路用（影も BRG で描かれる）
            #pragma target 4.5
            #pragma multi_compile _ DOTS_INSTANCING_ON

            // 色パスと同じディザで抜かないと、消えた部分の影だけが残る。
            // ⚠️ multi_compile_fragment では BRG のドローコマンド単位の切り替えが届かない。
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #if defined(LOD_FADE_CROSSFADE)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                // ⚠️ LODクロスフェードに必須（理由は ForwardLit の Varyings を参照）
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
                    output.positionCS.z = min(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    output.positionCS.z = max(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                return output;
            }

            half4 ShadowFrag(ShadowVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(input.positionCS);
                #endif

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
            #pragma multi_compile_instancing

            // BatchRendererGroup 経路用（深度プリパスも BRG で描かれる）
            #pragma target 4.5
            #pragma multi_compile _ DOTS_INSTANCING_ON

            // 色パスと同じディザで抜かないと、深度だけ残って SSAO 等が破綻する。
            // ⚠️ multi_compile_fragment では BRG のドローコマンド単位の切り替えが届かない。
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #if defined(LOD_FADE_CROSSFADE)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                // 近接ディザを色パスと同じ式で計算するために必要
                float3 positionWS : TEXCOORD0;
                // ⚠️ LODクロスフェードに必須（理由は ForwardLit の Varyings を参照）
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            DepthVaryings DepthVert(DepthAttributes input)
            {
                DepthVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                return output;
            }

            half4 DepthFrag(DepthVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(input.positionCS);
                #endif

                ApplyBuildObjectProximityFade(input.positionWS, input.positionCS);

                return 0;
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
