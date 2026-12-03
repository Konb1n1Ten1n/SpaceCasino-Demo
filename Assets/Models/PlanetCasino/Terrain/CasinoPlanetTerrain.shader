// カジノ惑星の地形専用トゥーンシェーダー。
// 地形FBXにはUV0が存在しないため、模様は全てオブジェクト空間座標から
// プロシージャルに生成する（切り出しブロック目地・ノミ跡ノイズ・地層縞）。
// 発光は「流れる光（ランニングライト）＋呼吸」を _Time 駆動でアニメーションさせる。
Shader "Custom/SpaceCasino/CasinoPlanetTerrain"
{
    Properties
    {
        [Header(Base)]
        [MainColor] _BaseColor("Base Color", Color)      = (0.18, 0.28, 0.16, 1)
        _ShadowColor("Shadow Color", Color)              = (0.063, 0.098, 0.056, 1)
        _MidColor("Mid Color", Color)                    = (0.117, 0.182, 0.104, 1)
        _AmbientFloor("暗部の最低明度", Range(0,1))       = 0.50
        _ProjectedShadowStrength("落ち影の濃さ", Range(0,1)) = 0.60

        [Space(10)][Header(Toon Bands)]
        _ShadeThreshold("Shade Threshold", Range(0,1))   = 0.35
        _MidThreshold("Mid Threshold", Range(0,1))       = 0.65
        _ShadeSoftness("Shade Softness", Range(0.001,0.5)) = 0.05

        [Space(10)][Header(Specular)]
        // 球面では巨大なハイライトキャップになって白飛びするため、既定で無効（黒）にしている
        [HDR] _SpecColor("Spec Color", Color)            = (0, 0, 0, 1)
        _SpecThreshold("Spec Threshold", Range(0,1))     = 0.985
        _SpecSmoothness("Spec Smoothness", Range(0.001,0.5)) = 0.01

        [Space(10)][Header(Rim)]
        [HDR] _RimColor("Rim Color", Color)              = (0.82, 0.08, 0.06, 1)
        _RimPower("Rim Power", Range(0.5,8))             = 2.5
        _RimIntensity("Rim Intensity", Range(0,4))       = 0.15

        [Space(10)][Header(Carved Blocks)]
        // 切り出しブロックの目地。_BlockStrength = 0 で完全に無効
        _BlockStrength("Block Strength", Range(0,1))     = 0.0
        _BlockScale("Block Scale", Range(0.05,10))       = 1.2
        _BlockAspect("Block Aspect", Range(0.25,4))      = 2.0
        _BlockGroutWidth("Block Grout Width", Range(0.001,0.3)) = 0.045
        _BlockGroutDarken("Block Grout Darken", Range(0,1))     = 0.55
        _BlockValueJitter("Block Value Jitter", Range(0,1))     = 0.18

        [Space(10)][Header(Chisel Noise)]
        // ノミ跡。_ChiselStrength = 0 で完全に無効
        _ChiselStrength("Chisel Strength", Range(0,1))   = 0.0
        _ChiselScale("Chisel Scale", Range(0.5,60))      = 18.0

        [Space(10)][Header(Strata)]
        // |posOS| 方向の地層縞。崖のように半径が変化する面にだけ現れる。0 で完全に無効
        _StrataStrength("Strata Strength", Range(0,1))   = 0.0
        _StrataScale("Strata Scale", Range(0.05,10))     = 1.5
        _StrataSharpness("Strata Sharpness", Range(0.5,8)) = 2.0

        [Space(10)][Header(Emission)]
        [HDR] _EmissionColor("Emission Color", Color)    = (0, 0, 0, 1)
        _EmissionIntensity("Emission Intensity", Range(0,10)) = 0.0

        [Space(10)][Header(Running Light)]
        // 流れる光。_FlowIntensity = 0 で完全に無効
        _FlowIntensity("Flow Intensity", Range(0,8))     = 0.0
        _FlowSpeed("Flow Speed", Range(0,3))             = 0.35
        // 経度が 0→1 で一周するため、継ぎ目を出さないよう整数を設定すること
        _FlowTiling("Flow Tiling", Range(1,32))          = 8.0
        _FlowWidth("Flow Width", Range(0.01,1))          = 0.25
        _FlowFalloff("Flow Falloff", Range(0.5,8))       = 2.0
        // 0 = 経度方向に流れる / 1 = 緯度方向に流れる
        _FlowLatitudeMix("Flow Latitude Mix", Range(0,1)) = 0.0

        [Space(10)][Header(Breathing)]
        _BreathSpeed("Breath Speed", Range(0,8))         = 1.2
        _BreathAmount("Breath Amount", Range(0,1))       = 0.0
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
        // 保持する旧 _FORWARD_PLUS variant の非推奨警告だけを抑制する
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
            half  _AmbientFloor;
            half  _ProjectedShadowStrength;
            half  _ShadeThreshold;
            half  _MidThreshold;
            half  _ShadeSoftness;
            half4 _SpecColor;
            half  _SpecThreshold;
            half  _SpecSmoothness;
            half4 _RimColor;
            half  _RimPower;
            half  _RimIntensity;
            half  _BlockStrength;
            half  _BlockScale;
            half  _BlockAspect;
            half  _BlockGroutWidth;
            half  _BlockGroutDarken;
            half  _BlockValueJitter;
            half  _ChiselStrength;
            half  _ChiselScale;
            half  _StrataStrength;
            half  _StrataScale;
            half  _StrataSharpness;
            half4 _EmissionColor;
            half  _EmissionIntensity;
            half  _FlowIntensity;
            half  _FlowSpeed;
            half  _FlowTiling;
            half  _FlowWidth;
            half  _FlowFalloff;
            half  _FlowLatitudeMix;
            half  _BreathSpeed;
            half  _BreathAmount;
        CBUFFER_END

        #define CASINO_TERRAIN_TAU 6.2831853

        // ── プロシージャル模様のためのハッシュ／ノイズ ─────────────

        float CasinoHash21(float2 p)
        {
            p = frac(p * float2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return frac(p.x * p.y);
        }

        float CasinoHash31(float3 p)
        {
            p = frac(p * 0.1031);
            p += dot(p, p.yzx + 33.33);
            return frac((p.x + p.y) * p.z);
        }

        // 3Dバリューノイズ（8隅ハッシュのトライリニア補間）
        float CasinoValueNoise3(float3 p)
        {
            float3 i = floor(p);
            float3 f = frac(p);
            f = f * f * (3.0 - 2.0 * f);

            float n000 = CasinoHash31(i + float3(0, 0, 0));
            float n100 = CasinoHash31(i + float3(1, 0, 0));
            float n010 = CasinoHash31(i + float3(0, 1, 0));
            float n110 = CasinoHash31(i + float3(1, 1, 0));
            float n001 = CasinoHash31(i + float3(0, 0, 1));
            float n101 = CasinoHash31(i + float3(1, 0, 1));
            float n011 = CasinoHash31(i + float3(0, 1, 1));
            float n111 = CasinoHash31(i + float3(1, 1, 1));

            float nx00 = lerp(n000, n100, f.x);
            float nx10 = lerp(n010, n110, f.x);
            float nx01 = lerp(n001, n101, f.x);
            float nx11 = lerp(n011, n111, f.x);
            float nxy0 = lerp(nx00, nx10, f.y);
            float nxy1 = lerp(nx01, nx11, f.y);
            return lerp(nxy0, nxy1, f.z);
        }

        // ── 切り出しブロック目地 ──────────────────────────────

        // 1平面ぶんのブロック模様。戻り値はアルベドに掛ける明度係数
        float CasinoBlockPlane(float2 uv)
        {
            // アスペクト比のぶんだけ横長のブロックにする
            float2 p = float2(
                uv.x * _BlockScale / max(_BlockAspect, 0.0001),
                uv.y * _BlockScale);

            // レンガ積み（段ごとに半分ずらす）
            float row = floor(p.y);
            p.x += frac(row * 0.5);

            float2 cell = floor(p);
            float2 f = frac(p);

            // セル境界までの距離（0〜0.5）。境界付近を暗くして目地にする
            float2 d = min(f, 1.0 - f);
            float edge = min(d.x, d.y);
            float grout = smoothstep(0.0, max(_BlockGroutWidth, 0.0001), edge);

            // ブロックごとに明度をばらつかせ、切り出した石材のむらを出す
            float jitter = (CasinoHash21(cell) - 0.5) * 2.0 * _BlockValueJitter;

            return (1.0 - _BlockGroutDarken * (1.0 - grout)) * (1.0 + jitter);
        }

        // オブジェクト空間法線で3面をブレンドするトライプラナー版
        float CasinoBlockTriplanar(float3 positionOS, float3 normalOS)
        {
            float3 blend = pow(abs(normalOS), 4.0);
            blend /= max(blend.x + blend.y + blend.z, 0.0001);

            float vx = CasinoBlockPlane(positionOS.zy);
            float vy = CasinoBlockPlane(positionOS.xz);
            float vz = CasinoBlockPlane(positionOS.xy);

            return vx * blend.x + vy * blend.y + vz * blend.z;
        }

        // ── 地層縞 ────────────────────────────────────────────

        // オブジェクト原点からの距離で縞を作る。
        // 平坦な地面は半径がほぼ一定なので縞が出ず、崖の切り立った面にだけ地層が現れる
        float CasinoStrata(float3 positionOS)
        {
            float radius = length(positionOS);
            float wave = sin(radius * _StrataScale * CASINO_TERRAIN_TAU);
            float band = pow(saturate(abs(wave)), _StrataSharpness);

            // 縞をノイズで少し崩して自然な地層にする
            band *= 0.75 + 0.25 * CasinoValueNoise3(positionOS * 0.15);

            return 1.0 - _StrataStrength * band * 0.5;
        }

        // ── 流れる光 ──────────────────────────────────────────

        // 惑星上の走査座標（0〜1）。経度と緯度を _FlowLatitudeMix で混ぜる
        float CasinoFlowCoord(float3 positionOS)
        {
            float3 dir = SafeNormalize(positionOS);
            float longitude = atan2(dir.z, dir.x) * (1.0 / CASINO_TERRAIN_TAU) + 0.5;
            float latitude = asin(clamp(dir.y, -1.0, 1.0)) * (1.0 / PI) + 0.5;
            return lerp(longitude, latitude, _FlowLatitudeMix);
        }

        // 先頭が明るく後ろに尾を引く走査帯を返す（0〜1）
        float CasinoRunningLight(float3 positionOS)
        {
            float coord = CasinoFlowCoord(positionOS);
            float wave = frac(coord * _FlowTiling - _Time.y * _FlowSpeed);
            float head = saturate(1.0 - wave / max(_FlowWidth, 0.0001));
            return pow(head, _FlowFalloff);
        }

        // ── まとめ ────────────────────────────────────────────

        // アルベドに掛ける模様係数。各強度が0なら厳密に1.0を返す。
        // 強度はマテリアル単位で一様なので、uniform 分岐で無効な機能の計算ごと飛ばす
        // （波面内で分岐が完全にコヒーレントになるため分岐コストは実質ゼロ）
        float CasinoSurfacePattern(float3 positionOS, float3 normalOS)
        {
            float pattern = 1.0;

            if (_BlockStrength > 0.0)
            {
                pattern = lerp(
                    1.0,
                    CasinoBlockTriplanar(positionOS, normalOS),
                    _BlockStrength);
            }

            if (_StrataStrength > 0.0)
            {
                pattern *= CasinoStrata(positionOS);
            }

            if (_ChiselStrength > 0.0)
            {
                float chisel = CasinoValueNoise3(positionOS * _ChiselScale);
                pattern *= 1.0 + (chisel - 0.5) * _ChiselStrength;
            }

            return max(pattern, 0.0);
        }

        half3 EvaluateToonBand(
            half ndotl,
            half3 shadowColor,
            half3 midColor,
            half3 baseColor)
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
            #pragma target 4.5

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile_fog
            // 地面デカール（NPCの疑似接地影など）を受け取るための DBuffer サンプリング。
            // PC_Renderer の Decal 機能は technique=Automatic で、PC では DBuffer 方式に解決される。
            // 受け側であるこのシェーダーが DBuffer を読まない限り、デカールは一切画面に出ない。
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS     : SV_POSITION;
                float3 positionWS     : TEXCOORD0;
                half3  normalWS       : TEXCOORD1;
                half3  vertexLighting : TEXCOORD2;
                half   fogFactor      : TEXCOORD3;
                float3 positionOS     : TEXCOORD4;
                float3 normalOS       : TEXCOORD5;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInputs = GetVertexNormalInputs(input.normalOS);

                output.positionCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.normalWS = normalInputs.normalWS;
                output.vertexLighting = VertexLighting(positionInputs.positionWS, normalInputs.normalWS);
                output.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);

                // 模様生成はオブジェクト空間で行う。惑星の配置を動かしても模様がずれない
                output.positionOS = input.positionOS.xyz;
                output.normalOS = input.normalOS;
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
                half3 viewDirectionWS,
                half3 shadowColor,
                half3 midColor,
                half3 baseColor)
            {
                half ndotl = saturate(dot(normalWS, light.direction));
                half shadowedNdotL = ndotl * light.shadowAttenuation;
                half3 diffuse = EvaluateToonBand(shadowedNdotL, shadowColor, midColor, baseColor)
                    * light.color
                    * light.distanceAttenuation;
                return diffuse + EvaluateSpecular(light, normalWS, viewDirectionWS);
            }

            half3 EvaluateAdditionalLight(
                Light light,
                half3 normalWS,
                half3 viewDirectionWS,
                half3 shadowColor,
                half3 midColor,
                half3 baseColor)
            {
                half ndotl = saturate(dot(normalWS, light.direction));
                half3 litBand = EvaluateToonBand(ndotl, shadowColor, midColor, baseColor);

                // 追加ライトは暗部色との差分だけを加え、ライト数による暗部色の重複を防ぐ
                half3 diffuseLift = max(litBand - shadowColor, 0.0h);
                half attenuation = light.distanceAttenuation * light.shadowAttenuation;
                half3 diffuse = diffuseLift * light.color * attenuation;
                return diffuse + EvaluateSpecular(light, normalWS, viewDirectionWS);
            }

            uint GetLocalShadowSectorLayer(float3 positionOS)
            {
                float3 axis = abs(positionOS);
                uint sector;
                if (axis.x >= axis.y && axis.x >= axis.z)
                    sector = positionOS.x >= 0.0 ? 0u : 1u;
                else if (axis.y >= axis.z)
                    sector = positionOS.y >= 0.0 ? 2u : 3u;
                else
                    sector = positionOS.z >= 0.0 ? 4u : 5u;
                return 1u << (sector + 2u);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // ゼロ法線でも NaN を出さないよう SafeNormalize を使う
                half3 normalWS = SafeNormalize(input.normalWS);
                half3 viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                // プロシージャル模様を3段の色すべてに掛け、陰影バンドを保ったまま模様を出す
                float pattern = CasinoSurfacePattern(
                    input.positionOS,
                    SafeNormalize(input.normalOS));
                half3 baseColor = _BaseColor.rgb * pattern;
                half3 midColor = _MidColor.rgb * pattern;
                half3 shadowColor = _ShadowColor.rgb * pattern;

                #if defined(_DBUFFER)
                    // 地面デカールをライティング前に3段の色すべてへ合成する。
                    // このシェーダーは陰影をバンドで切り替えるため、1段だけに混ぜると
                    // バンドが変わった瞬間にデカールが消える。DBufferの取得は1回で足りる。
                    FETCH_DBUFFER(DBuffer, _DBufferTexture, int2(input.positionCS.xy));
                    DecalSurfaceData decalSurfaceData;
                    DECODE_FROM_DBUFFER(DBuffer, decalSurfaceData);

                    half decalWeight = decalSurfaceData.baseColor.w;
                    half3 decalColor = decalSurfaceData.baseColor.xyz;
                    baseColor = baseColor * decalWeight + decalColor;
                    midColor = midColor * decalWeight + decalColor;
                    shadowColor = shadowColor * decalWeight + decalColor;
                #endif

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
                uint localShadowSectorLayer = GetLocalShadowSectorLayer(input.positionOS);
                half3 mainContribution = IsMatchingLightLayer(mainLight.layerMask, meshRenderingLayers)
                    ? EvaluateMainLight(mainLight, normalWS, viewDirectionWS,
                        shadowColor, midColor, baseColor)
                    : 0.0h;
                half3 color = mainContribution;
                half sectorShadow = 1.0h;

                // Forward+ では _ADDITIONAL_LIGHTS が無効でもクラスタ内に局所光が入る。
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
                        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers)
                            && ((light.layerMask & 0xFCu) == 0u
                                || (light.layerMask & localShadowSectorLayer) != 0u))
                            color += EvaluateAdditionalLight(
                                light, normalWS, viewDirectionWS, shadowColor, midColor, baseColor);
                    }
                    #endif

                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        Light light = GetAdditionalLight(
                            lightIndex,
                            inputData.positionWS,
                            inputData.shadowMask);
                        if ((light.layerMask & localShadowSectorLayer) != 0u
                            && light.distanceAttenuation > 0.0h)
                            sectorShadow = min(sectorShadow, light.shadowAttenuation);
                        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers)
                            && ((light.layerMask & 0xFCu) == 0u
                                || (light.layerMask & localShadowSectorLayer) != 0u))
                            color += EvaluateAdditionalLight(
                                light, normalWS, viewDirectionWS, shadowColor, midColor, baseColor);
                    LIGHT_LOOP_END
                #endif

                // 固定セクタの影を主光源の明部にも重ねる。スポットライトの加算光だけを
                // 遮ると、街灯や主光源の明るさに埋もれて地形の輪郭影が見えなくなる。
                if (sectorShadow < 1.0h && IsMatchingLightLayer(mainLight.layerMask, meshRenderingLayers))
                {
                    mainLight.shadowAttenuation *= sectorShadow;
                    color += EvaluateMainLight(mainLight, normalWS, viewDirectionWS,
                        shadowColor, midColor, baseColor) - mainContribution;
                }

                #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                    color += inputData.vertexLighting * baseColor;
                #endif

                // 球面の夜側や建築物の影でも、舗装と地形の色を読める明度に保つ。
                color = max(color, baseColor * _AmbientFloor);
                // 最低明度は非投影部に残し、物体の輪郭影だけを明確に暗くする。
                color *= lerp(1.0h, sectorShadow, _ProjectedShadowStrength);

                half rim = pow(
                    1.0h - saturate(dot(normalWS, viewDirectionWS)),
                    _RimPower);
                color += _RimColor.rgb * rim * _RimIntensity;

                // 発光しないマテリアルでは走査座標（atan2 / asin）ごと計算を飛ばす。
                // Breath Amount が 0 なら係数は常に 1、Flow Intensity が 0 なら走査加算は 0 になる
                if (_EmissionIntensity > 0.0h)
                {
                    half breath = 1.0h + sin(_Time.y * _BreathSpeed) * _BreathAmount;
                    half running = _FlowIntensity > 0.0h
                        ? (half)CasinoRunningLight(input.positionOS)
                        : 0.0h;
                    color += _EmissionColor.rgb
                        * _EmissionIntensity
                        * max(breath, 0.0h)
                        * (1.0h + running * _FlowIntensity);
                }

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
            };

            DepthVaryings DepthVert(DepthAttributes input)
            {
                DepthVaryings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 DepthFrag(DepthVaryings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        // ─────────────────────────────────────────────────────────
        // DepthNormals（深度＋法線プリパス）
        // DBuffer デカールはこのプリパスの出力を前提にするため、パスが無いと
        // 地形が法線テクスチャに描かれず、デカールの受け側として認識されない。
        // SSAO（Source=DepthNormals）もこの出力を使う。
        // ─────────────────────────────────────────────────────────
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On

            HLSLPROGRAM
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            // デカールレイヤーが有効なとき、URP はこのプリパスにレンダリングレイヤーの
            // 書き出しも要求する。書かないと地形のレイヤーが 0 として読まれ、
            // デカール側の ClipDecalRenderingLayer でデカールが丸ごと捨てられる。
            #pragma multi_compile_fragment _ _WRITE_RENDERING_LAYERS

            struct DepthNormalsAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct DepthNormalsVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
            };

            DepthNormalsVaryings DepthNormalsVert(DepthNormalsAttributes input)
            {
                DepthNormalsVaryings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            void DepthNormalsFrag(
                DepthNormalsVaryings input
                , out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                outNormalWS = half4(NormalizeNormalPerPixel(input.normalWS), 0.0);

            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = EncodeMeshRenderingLayer();
            #endif
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
