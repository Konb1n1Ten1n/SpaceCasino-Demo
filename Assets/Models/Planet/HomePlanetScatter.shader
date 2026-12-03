// ホーム惑星の散布物（草・岩・結晶ベース）用シェーダー。
// Custom/SpaceCasino/RegimeMonument をベースに、実光源への依存だけを取り除いたもの。
//
// ⚠️ カジノ惑星の散布物は引き続き RegimeMonument を使う。こちらはホーム惑星専用。
// ホーム惑星は太陽と反対側の半球でも同じ明るさで見えなければならないため、
// 地表位置基準の仮想ライトで陰影を作り、実光源とシャドウマップを一切参照しない。
//
// ⚠️ BatchRendererGroup（EnvScatterRenderer）から描かれるため、
// #pragma target 4.5 / DOTS_INSTANCING_ON / LOD_FADE_CROSSFADE は必須。
// LOD_FADE_CROSSFADE は multi_compile_fragment ではなく multi_compile で宣言すること
// （フラグメント限定キーワードだとドローコマンド単位の切り替えが届かずクロスフェードが効かない）。
Shader "SpaceCasino/HomePlanetScatter"
{
    Properties
    {
        [Header(Base)]
        [MainColor] _BaseColor("Base Color", Color)      = (0.35, 0.42, 0.24, 1)
        _ShadowColor("Shadow Color", Color)              = (0.18, 0.22, 0.13, 1)
        _MidColor("Mid Color", Color)                    = (0.27, 0.33, 0.19, 1)
        [Toggle] _UseHomeSoilPalette("Use Home Soil Palette", Float) = 0

        [Space(10)][Header(Toon Bands)]
        _ShadeThreshold("Shade Threshold", Range(0,1))   = 0.35
        _MidThreshold("Mid Threshold", Range(0,1))       = 0.65
        _ShadeSoftness("Shade Softness", Range(0.001,0.5)) = 0.12

        [Space(10)][Header(Specular)]
        [HDR] _SpecColor("Spec Color", Color)            = (1, 0.95, 0.85, 1)
        _SpecThreshold("Spec Threshold", Range(0,1))     = 0.90
        _SpecSmoothness("Spec Smoothness", Range(0.001,0.5)) = 0.04

        [Space(10)][Header(Rim)]
        [HDR] _RimColor("Rim Color", Color)              = (0.55, 0.60, 0.42, 1)
        _RimPower("Rim Power", Range(0.5,8))             = 2.5
        _RimIntensity("Rim Intensity", Range(0,4))       = 0.25

        [Space(10)][Header(Emission)]
        [HDR] _EmissionColor("Emission Color", Color)    = (0, 0, 0, 1)
        _EmissionIntensity("Emission Intensity", Range(0,10)) = 1.0

        [Space(10)][Header(Virtual Light)]
        // 編集時のプレビュー用。Play 中は地表位置基準の方向を使用する。
        _VirtualLightDir  ("プレビュー用ライトの向き（ビュー空間）", Vector) = (-0.40, 0.60, 0.70, 0)
        _VirtualLightColor("仮想ライトの色", Color)      = (1, 0.97, 0.92, 1)
        _AmbientStrength  ("陰の底上げ（1で完全に平坦）", Range(0,1)) = 0.55

        [Space(10)][Header(Growth Wave)]
        _GrowthSwellStrength("芽吹きの膨らみ（波面通過時）", Range(0,1.5)) = 0.35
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

        // SRP Batcher 互換のため、全パスで同じ UnityPerMaterial CBUFFER を共有する
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _ShadowColor;
            half4 _MidColor;
            half  _UseHomeSoilPalette;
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
            float4 _VirtualLightDir;
            half4 _VirtualLightColor;
            half  _AmbientStrength;
            half  _GrowthSwellStrength;
        CBUFFER_END

        // ── 緑化カットシーンの波紋（地形シェーダーと同じ値を共有する）
        // ⚠️ グローバル変数なので UnityPerMaterial の外に置くこと。中に入れると SRP Batcher が壊れる。
        float4 _HomeGrowthPlanetCenter;
        float4 _HomeGrowthWaveOrigin;
        float4 _HomeGrowthWaveParams;
        float4 _HomePlanetLightDirectionWS;

        // 小さな草むらの土だけが使う、シード由来の共通パレット。
        float4 _HomeSoilPaletteBaseColor;
        float4 _HomeSoilPaletteMidColor;
        float4 _HomeSoilPaletteShadowColor;
        float _HomeSoilPaletteValid;

        /// <summary>
        /// 波面の帯が通過している瞬間だけ 1 に近づく係数を返す。波紋が無いときは 0。
        /// 草の株ごとに評価するため、頂点位置ではなくインスタンスの原点を渡すこと。
        /// </summary>
        float EvaluateGrowthWaveBand(float3 instanceOriginWS)
        {
            float strength = _HomeGrowthWaveParams.z;
            if (strength <= 0.0)
            {
                return 0.0;
            }

            float3 dir = SafeNormalize(instanceOriginWS - _HomeGrowthPlanetCenter.xyz);
            float3 origin = SafeNormalize(_HomeGrowthWaveOrigin.xyz);
            float angle = acos(clamp(dot(dir, origin), -1.0, 1.0));

            float front = _HomeGrowthWaveParams.x;
            float width = max(_HomeGrowthWaveParams.y, 1e-4);
            float t = saturate((front - angle) / width);

            return 4.0 * t * (1.0 - t) * strength;
        }

        /// <summary>
        /// 波面が通過する瞬間に株を膨らませた、オブジェクト空間の頂点位置を返す。
        /// インスタンスの原点は UNITY_MATRIX_M の平行移動成分から取る
        /// （BRG 経由でも DOTS_INSTANCING_ON 経由でも、UNITY_SETUP_INSTANCE_ID 後なら正しく引ける）。
        /// </summary>
        float3 ApplyGrowthSwell(float3 positionOS)
        {
            float3 instanceOriginWS = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
            float swell = 1.0 + EvaluateGrowthWaveBand(instanceOriginWS) * _GrowthSwellStrength;
            return positionOS * swell;
        }

        half3 EvaluateToonBand(half ndotl, half3 shadowColor, half3 midColor, half3 baseColor)
        {
            half shadeBand = smoothstep(
                _ShadeThreshold - _ShadeSoftness,
                _ShadeThreshold + _ShadeSoftness,
                ndotl);
            half midBand = smoothstep(
                _MidThreshold - _ShadeSoftness,
                _MidThreshold + _ShadeSoftness,
                ndotl);

            half3 color = lerp(shadowColor, midColor, shadeBand);
            return lerp(color, baseColor, midBand);
        }

        float3 GetVirtualLightDirWS()
        {
            if (_HomePlanetLightDirectionWS.w > 0.5)
                return SafeNormalize(_HomePlanetLightDirectionWS.xyz);
            float3 dirVS = SafeNormalize(_VirtualLightDir.xyz);
            return SafeNormalize(mul((float3x3)UNITY_MATRIX_I_V, dirVS));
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

            // ⚠️ 影と追加ライトのキーワードは意図的に持たない（実光源を一切参照しないため）。
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog

            // 散布を Graphics.RenderMeshInstanced で描くために必要
            #pragma multi_compile_instancing

            // 散布物を BatchRendererGroup で描くために必要。
            // これが無いと BRG 経路で1個も描画されない。target 4.5 は
            // 頂点ステージから ByteAddressBuffer を読むために要る。
            #pragma target 4.5
            #pragma multi_compile _ DOTS_INSTANCING_ON

            // Mesh LOD の切り替えと、草の間引きの出入りをディザで滑らかにする。
            // ⚠️ multi_compile_fragment ではなく multi_compile で宣言すること。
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
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                half   fogFactor  : TEXCOORD2;
                // ⚠️ LODクロスフェードに必須。フェード値は UNITY_SETUP_INSTANCE_ID が
                // static 変数へ書くだけなので、頂点で設定してもフラグメントには渡らない。
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 positionOS = ApplyGrowthSwell(input.positionOS.xyz);
                VertexPositionInputs positionInputs = GetVertexPositionInputs(positionOS);
                VertexNormalInputs normalInputs = GetVertexNormalInputs(input.normalOS);

                output.positionCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.normalWS = normalInputs.normalWS;
                output.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // フラグメント側でも呼ばないと unity_LODFade が 0 のままになり、
                // クロスフェード有効時に全ピクセルが clip される。
                UNITY_SETUP_INSTANCE_ID(input);

                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(input.positionCS);
                #endif

                half3 normalWS = normalize(input.normalWS);
                half3 viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                // ── 地表位置基準の仮想ライト
                float3 lightDirWS = GetVirtualLightDirWS();
                half ndotl = saturate(dot(normalWS, lightDirWS)) * 0.5h + 0.5h;

                bool useHomeSoilPalette = _UseHomeSoilPalette > 0.5h && _HomeSoilPaletteValid > 0.5;
                half3 shadowColor = useHomeSoilPalette ? (half3)_HomeSoilPaletteShadowColor.rgb : _ShadowColor.rgb;
                half3 midColor = useHomeSoilPalette ? (half3)_HomeSoilPaletteMidColor.rgb : _MidColor.rgb;
                half3 baseColor = useHomeSoilPalette ? (half3)_HomeSoilPaletteBaseColor.rgb : _BaseColor.rgb;
                half3 color = EvaluateToonBand(ndotl, shadowColor, midColor, baseColor);
                // 陰の底上げ。惑星の夜側でも黒く沈まないようにする。
                color = lerp(shadowColor, color, lerp(_AmbientStrength, 1.0h, ndotl));
                color *= _VirtualLightColor.rgb;

                // ハイライト
                half3 halfDirection = SafeNormalize(lightDirWS + viewDirectionWS);
                half ndoth = saturate(dot(normalWS, halfDirection));
                half specularBand = smoothstep(
                    _SpecThreshold - _SpecSmoothness,
                    _SpecThreshold + _SpecSmoothness,
                    ndoth);
                color += _SpecColor.rgb * _VirtualLightColor.rgb * specularBand;

                half rim = pow(
                    1.0h - saturate(dot(normalWS, viewDirectionWS)),
                    _RimPower);
                color += _RimColor.rgb * rim * _RimIntensity;

                color += _EmissionColor.rgb * _EmissionIntensity;

                // 落ち影は出さない代わりに SSAO で接地感を作る
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    AmbientOcclusionFactor aoFactor = GetScreenSpaceAmbientOcclusion(
                        GetNormalizedScreenSpaceUV(input.positionCS));
                    color *= aoFactor.indirectAmbientOcclusion;
                #endif

                color = MixFog(color, input.fogFactor);
                return half4(color, 1.0h);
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
            #pragma target 4.5
            #pragma multi_compile _ DOTS_INSTANCING_ON
            // 色パスと同じディザで抜かないと、深度だけ残って SSAO 等が破綻する。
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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            DepthVaryings DepthVert(DepthAttributes input)
            {
                DepthVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = TransformObjectToHClip(ApplyGrowthSwell(input.positionOS.xyz));
                return output;
            }

            half4 DepthFrag(DepthVaryings input) : SV_Target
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
        // DepthNormals（SSAO 用）
        // ─────────────────────────────────────────────────────────
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On

            HLSLPROGRAM
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            #pragma multi_compile_instancing
            #pragma target 4.5
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #if defined(LOD_FADE_CROSSFADE)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

            struct DNAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DNVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            DNVaryings DepthNormalsVert(DNAttributes input)
            {
                DNVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = TransformObjectToHClip(ApplyGrowthSwell(input.positionOS.xyz));
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 DepthNormalsFrag(DNVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(input.positionCS);
                #endif

                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Unlit"
}
