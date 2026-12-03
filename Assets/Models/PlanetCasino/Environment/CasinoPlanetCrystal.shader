// カジノ惑星のクリスタル用シェーダー。
// 自前キャプチャ (_CasinoSeaOpaqueColor) を屈折 UV で読み、背景が歪んで透ける表現を作る。
// 内部構造はオブジェクト空間のレイマーチで手続き的に生成し、テクスチャは一切使わない。
//
// ★描画方式: アルファ合成はしない。海 (CasinoPlanetSeaFFT) と同じく
//   「Transparent キュー帯に置くが ZWrite On / Blend Off で不透明として描く」。
//   キャプチャは AfterRenderingSkybox (renderPassEvent 400) なので、
//   Transparent 帯で描けば同一フレームの正しいキャプチャを読める。
//   ソート破綻とオーバードローが原理的に発生しないため、散布インスタンスでも安全。
Shader "Custom/SpaceCasino/CasinoPlanetCrystal"
{
    Properties
    {
        [Header(Base)]
        [MainColor] _BaseColor("Base Color (表面の色味)", Color)   = (0.18, 0.33, 0.62, 1)
        _InteriorColor("Interior Color (吸収して残る色)", Color)   = (0.05, 0.12, 0.30, 1)
        [HDR] _CoreColor("Core Emission Color", Color)             = (0.25, 0.55, 1.0, 1)

        [Space(10)][Header(Refraction)]
        _RefractionStrength("Refraction Strength", Range(0, 2))    = 0.55
        _Ior("Index Of Refraction", Range(1.0, 2.5))               = 1.55
        _Dispersion("Dispersion (色収差)", Range(0, 0.2))          = 0.045
        _MaxScreenOffset("Max Screen Offset", Range(0, 0.5))       = 0.12

        [Space(10)][Header(Thickness and Absorption)]
        // 厚みは ndotv に比例させる。メッシュのサイズにも原点位置にも依存しない
        _AbsorptionDensity("Absorption Density", Range(0, 8))      = 0.45
        _MaxThickness("Max Thickness (WS)", Range(0.01, 20))       = 2.0

        [Space(10)][Header(Interior)]
        _InteriorSteps("Interior Steps", Range(2, 24))             = 8
        _NoiseScale("Noise Scale", Range(0.1, 20))                 = 3.5
        _LayerScale("Layer Scale", Range(0, 40))                   = 9.0
        _LayerSharpness("Layer Sharpness", Range(0.5, 8))          = 2.5
        _InclusionAmount("Inclusion Amount", Range(0, 2))          = 0.8
        _CoreEmissionIntensity("Core Emission Intensity", Range(0, 10)) = 1.2
        _CoreFalloff("Core Falloff", Range(0.5, 8))                = 2.5

        [Space(10)][Header(Surface)]
        _SurfaceSmoothness("Surface Smoothness (環境反射の滑らかさ)", Range(0,1)) = 0.9
        _FresnelPower("Fresnel Power", Range(0.5, 8))              = 3.0
        _FresnelIntensity("Fresnel Intensity", Range(0, 2))        = 0.65
        [HDR] _SpecColor("Spec Color", Color)                      = (1, 1, 1, 1)
        _SpecThreshold("Spec Threshold", Range(0,1))               = 0.90
        _SpecSmoothness("Spec Smoothness", Range(0.001,0.5))       = 0.03
        [HDR] _RimColor("Rim Color", Color)                        = (0.82, 0.08, 0.06, 1)
        _RimPower("Rim Power", Range(0.5,8))                       = 2.5
        _RimIntensity("Rim Intensity", Range(0,4))                 = 0.05

        [Space(10)][Header(Pulse)]
        _PulseSpeed("Pulse Speed", Range(0,8))                     = 1.5
        _PulseAmount("Pulse Amount", Range(0,1))                   = 0.15
        // CasinoPlanetBgmReactor が Shader.SetGlobalFloat で流す値への反応強度。0 で完全無効
        _BgmReactStrength("BGM React Strength", Range(0,8))        = 0.0

        // 実光源に依存しない自己完結型のキラキラ。太陽・街灯・反射プローブは一切参照しない。
        // ビュー空間に固定した仮想ライト方向だけを使うため、惑星上のどこに置いても、
        // 昼側でも夜側でも日陰でも、まったく同じようにキラキラする
        [Space(10)][Header(Sparkle)]
        [HDR] _SparkleColor("Sparkle Color", Color)                 = (1.0, 0.96, 0.90, 1)
        // 面法線ベースの「宝石のカット面」ハイライト。
        // ノイズによる微細グリントは「ざらつき」に見えるため撤去済み。
        // キラキラはこのファセット反射だけで作る
        _FacetSparkleIntensity("Facet Sparkle Intensity", Range(0,4))   = 1.1
        _FacetSparkleSharpness("Facet Sparkle Sharpness", Range(1,64))  = 24
        // ファセット反射の明滅速度
        _SparkleSpeed("Sparkle Speed", Range(0,8))                  = 2.2
        // Bloom の暴走防止。1.0 まで下げれば HDR のにじみが実質無効になる
        _SparkleHdrCap("Sparkle HDR Cap", Range(0.5,8))             = 2.2

        [Space(10)][Header(Quality Falloff)]
        // この距離より遠いインスタンスはレイマーチ段数と色収差を落として負荷を下げる
        _DetailNearDistance("Detail Near Distance", Range(1, 200)) = 25
        _DetailFarDistance("Detail Far Distance", Range(2, 400))   = 70
    }

    SubShader
    {
        Tags
        {
            // 中身は不透明だが、自前キャプチャ (AfterRenderingSkybox) より後に描く必要があるため
            // Transparent 帯に置く。海 (Queue = Transparent = 3000) より前に来るよう -100 する
            "RenderType"     = "Opaque"
            "Queue"          = "Transparent-100"
            "RenderPipeline" = "UniversalPipeline"
        }

        HLSLINCLUDE
        // URP 17.4 の現行 Forward+ キーワードへ接続しつつ、
        // 旧 _FORWARD_PLUS variant の非推奨警告だけを抑制する
        #if defined(_FORWARD_PLUS) && !defined(_CLUSTER_LIGHT_LOOP)
            #define _CLUSTER_LIGHT_LOOP 1
        #endif
        #define UNIVERSAL_FORWARD_PLUS_KEYWORD_DEPRECATED_INCLUDED
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // SRP Batcher 互換のため、全パスで同じ UnityPerMaterial CBUFFER を共有する
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _InteriorColor;
            half4 _CoreColor;
            half  _RefractionStrength;
            half  _Ior;
            half  _Dispersion;
            half  _MaxScreenOffset;
            half  _AbsorptionDensity;
            half  _MaxThickness;
            half  _InteriorSteps;
            half  _NoiseScale;
            half  _LayerScale;
            half  _LayerSharpness;
            half  _InclusionAmount;
            half  _CoreEmissionIntensity;
            half  _CoreFalloff;
            half  _FresnelPower;
            half  _FresnelIntensity;
            half4 _SpecColor;
            half  _SpecThreshold;
            half  _SpecSmoothness;
            half  _SurfaceSmoothness;
            half4 _RimColor;
            half  _RimPower;
            half  _RimIntensity;
            half  _PulseSpeed;
            half  _PulseAmount;
            half  _BgmReactStrength;
            half4 _SparkleColor;
            half  _FacetSparkleIntensity;
            half  _FacetSparkleSharpness;
            half  _SparkleSpeed;
            half  _SparkleHdrCap;
            half  _DetailNearDistance;
            half  _DetailFarDistance;
        CBUFFER_END

        // CasinoPlanetBgmReactor が Shader.SetGlobalFloat で駆動するグローバル値。
        // マテリアル単位の値ではないため UnityPerMaterial CBUFFER の外に置く
        float _CasinoBgmLevel;
        float _CasinoBgmBeat;
        ENDHLSL

        // ─────────────────────────────────────────────────────────
        // ForwardLit
        // ─────────────────────────────────────────────────────────
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            // ★不透明として描く。半透明合成は使わない
            ZWrite On
            ZTest LEqual
            Blend Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            // DOTS インスタンシングは D3D11 で SM4.5 以上が必須
            #pragma target 4.5

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog

            // 環境装飾の散布を Graphics.RenderMeshInstanced で描くために必要
            #pragma multi_compile_instancing

            // 散布物を BatchRendererGroup で描くために必要。
            // これが無いと「does not define a DOTS_INSTANCING_ON variant」で描画が拒否される。
            #pragma multi_compile _ DOTS_INSTANCING_ON

            // 間引きの出入りをディザで滑らかにする。
            // ⚠️ multi_compile_fragment ではドローコマンド単位のキーワード切り替えが届かない。
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #if defined(LOD_FADE_CROSSFADE)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

            // ── 自前キャプチャ（CasinoPlanetSeaCaptureFeature が配布） ──
            TEXTURE2D_X(_CasinoSeaOpaqueColor);
            SAMPLER(sampler_CasinoSeaOpaqueColor);
            TEXTURE2D_X(_CasinoSeaOpaqueDepth);
            SAMPLER(sampler_CasinoSeaOpaqueDepth);
            float  _CasinoSeaCaptureValid;
            float  _PlanetReflectionCapture;
            TEXTURECUBE(_PlanetLocalProbe);
            SAMPLER(sampler_PlanetLocalProbe);
            float _PlanetLocalProbeValid;
            float4 _PlanetLocalProbePosition;
            float4 _PlanetLocalProbeBoxMin;
            float4 _PlanetLocalProbeBoxMax;
            float4 _PlanetLocalProbeHDR;
            float4 _CasinoSeaCaptureParams; // (width, height, 1/width, 1/height)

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
                float3 positionOS : TEXCOORD1;
                half3  normalWS   : TEXCOORD2;
                float4 positionNDC : TEXCOORD3;
                half   fogFactor  : TEXCOORD4;
                // ⚠️ LODクロスフェードに必須。フェード値は UNITY_SETUP_INSTANCE_ID が
                // static 変数へ書くだけなので、頂点で設定してもフラグメントには渡らない。
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInputs = GetVertexNormalInputs(input.normalOS);

                output.positionCS  = positionInputs.positionCS;
                output.positionWS  = positionInputs.positionWS;
                output.positionOS  = input.positionOS.xyz;
                output.positionNDC = positionInputs.positionNDC;
                output.normalWS    = normalInputs.normalWS;
                output.fogFactor   = ComputeFogFactor(positionInputs.positionCS.z);
                return output;
            }

            // ── 手続きノイズ（テクスチャ不要） ──
            float Hash31(float3 p)
            {
                p = frac(p * 0.3183099 + float3(0.71, 0.113, 0.419));
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float ValueNoise3D(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);

                float n000 = Hash31(i + float3(0, 0, 0));
                float n100 = Hash31(i + float3(1, 0, 0));
                float n010 = Hash31(i + float3(0, 1, 0));
                float n110 = Hash31(i + float3(1, 1, 0));
                float n001 = Hash31(i + float3(0, 0, 1));
                float n101 = Hash31(i + float3(1, 0, 1));
                float n011 = Hash31(i + float3(0, 1, 1));
                float n111 = Hash31(i + float3(1, 1, 1));

                float nx00 = lerp(n000, n100, f.x);
                float nx10 = lerp(n010, n110, f.x);
                float nx01 = lerp(n001, n101, f.x);
                float nx11 = lerp(n011, n111, f.x);
                float nxy0 = lerp(nx00, nx10, f.y);
                float nxy1 = lerp(nx01, nx11, f.y);
                return lerp(nxy0, nxy1, f.z);
            }

            // ── 自律キラキラ用のヘルパー ──────────────────────────
            // ビュー空間に固定した仮想ライト1灯ぶんのハイライト。
            // ★実光源は使わない。ビュー空間固定なので、惑星上の位置にも
            //   太陽の向きにも影にも一切影響されず、どこでも同じように光る。
            //   ワールド空間に固定してしまうと球面の惑星では片側だけが光る
            //   ことになり、「場所によってキラキラしない」問題が再発するので不可。
            half FacetLobe(
                half3 facetNormalVS,
                float3 viewDirectionVS,
                float3 virtualLightVS,
                half sharpness,
                half phase,
                half speed)
            {
                float3 halfDirVS = normalize(virtualLightVS + viewDirectionVS);
                half ndoth = saturate(dot(facetNormalVS, (half3)halfDirVS));
                // 面ごとに位相をずらし、隣接する面が同時に光らないようにする
                half twinkle = 0.5h + 0.5h * sin(_Time.y * speed + phase * 6.2831853h);
                return pow(ndoth, sharpness) * twinkle;
            }

            float3 SampleCapturedColor(float2 screenUV)
            {
                return SAMPLE_TEXTURE2D_X_LOD(
                    _CasinoSeaOpaqueColor, sampler_CasinoSeaOpaqueColor, screenUV, 0).rgb;
            }

            float SampleCapturedEyeDepth(float2 screenUV)
            {
                return SAMPLE_TEXTURE2D_X_LOD(
                    _CasinoSeaOpaqueDepth, sampler_CasinoSeaOpaqueDepth, screenUV, 0).r;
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
                half ndotv = saturate(dot(normalWS, viewDirectionWS));

                float viewDistance = max(input.positionNDC.w, 1e-4);
                float2 screenUV = input.positionNDC.xy / viewDistance;

                // ── 距離による品質フォールオフ ───────────────────
                // 遠いインスタンスはレイマーチ段数と色収差を落とす。
                // 散布クリスタルが密集しても負荷が跳ねないようにするための安全弁
                half detail = 1.0h - saturate(
                    (half)(viewDistance - _DetailNearDistance)
                    / max(_DetailFarDistance - _DetailNearDistance, 0.001h));

                // ── 光路長の推定 ────────────────────────────────
                // 塊状の物体は「面の中心を正面から見たときが最も厚く、輪郭に近づくほど薄い」。
                // これは ndotv にそのまま比例する。
                //
                // ★境界球との交差方式は使ってはいけない。クリスタルのメッシュは
                //   オブジェクト原点が形状の中心ではなく足元にあり、しかもマテリアルが
                //   サイズの違う複数メッシュで共有されるため、正しい半径を渡せない。
                //   ndotv 方式ならメッシュのサイズにも原点位置にも一切依存しない
                float3 dirOS = normalize(TransformWorldToObjectDir(-viewDirectionWS, false));
                float3 entryOS = input.positionOS;

                half thicknessFactor = saturate(ndotv);
                float thicknessWS = (float)_MaxThickness * (float)thicknessFactor;

                // OS の長さを WS へ換算する（インスタンスのスケールを反映）
                float osToWs = max(length(mul((float3x3)UNITY_MATRIX_M, dirOS)), 1e-4);
                // レイマーチはオブジェクト空間で進むので、WS の厚みを OS 単位へ戻す
                float exitT = thicknessWS / osToWs;

                // ── 内部のレイマーチ ────────────────────────────
                int stepCount = (int)max(2.0h, lerp(2.0h, _InteriorSteps, detail));
                float stepLenOS = exitT / max((float)stepCount, 1.0);
                float stepLenWS = stepLenOS * osToWs;
                const float3 layerAxis = normalize(float3(0.37, 1.0, 0.21));

                float opticalDepth = 0.0;
                float3 coreAccum = (float3)0.0;

                UNITY_LOOP
                for (int i = 0; i < stepCount; i++)
                {
                    float t01 = ((float)i + 0.5) / max((float)stepCount, 1.0);
                    float3 p = entryOS + dirOS * (stepLenOS * ((float)i + 0.5));

                    float n = ValueNoise3D(p * (float)_NoiseScale);

                    // 地層状の縞と、その境界に溜まる内包物
                    float bands = abs(sin(dot(p, layerAxis) * (float)_LayerScale + n * 3.0));
                    float inclusion = pow(bands, (float)_LayerSharpness) * (float)_InclusionAmount;

                    // 経路の中央でもっとも強く光るコア。
                    // オブジェクト原点に依存しないので、どのメッシュでも塊の芯が光る
                    float core = pow(saturate(sin(t01 * 3.14159265)), (float)_CoreFalloff);

                    opticalDepth += (1.0 + inclusion) * stepLenWS;
                    // ★コアは経路長で割って平均密度にする。メートル単位で積算すると
                    //   同じマテリアルを共有する S/M/L のクリスタルで発光量が3倍以上ばらつく
                    coreAccum += core / max((float)stepCount, 1.0);
                }

                // ビール・ランベルト吸収。厚いところほど _InteriorColor に寄る
                float3 sigma = (float)_AbsorptionDensity
                    * max((float3)1.0 - (float3)_InteriorColor.rgb, (float3)0.0);
                float3 transmittance = exp(-sigma * opticalDepth);

                // ── 屈折 UV（分散つき） ─────────────────────────
                half3 background;
                UNITY_BRANCH
                if (_CasinoSeaCaptureValid > 0.5 && _PlanetReflectionCapture < 0.5)
                {
                    float3 incidentWS = -viewDirectionWS;
                    float etaG = 1.0 / max((float)_Ior, 1.0);
                    // 距離が遠いほど色収差を弱める（遠景では 1 サンプルに縮退させるため）
                    float dispersion = (float)_Dispersion * (float)detail;
                    float etaR = 1.0 / max((float)_Ior * (1.0 - dispersion), 1.0);
                    float etaB = 1.0 / max((float)_Ior * (1.0 + dispersion), 1.0);

                    float3 incidentVS = TransformWorldToViewDir(incidentWS, true);

                    // 全反射のときは refract が 0 を返すので入射方向へフォールバックする
                    #define REFRACT_OFFSET(eta, outUV)                                      \
                        {                                                                   \
                            float3 rWS = refract(incidentWS, (float3)normalWS, eta);        \
                            rWS = (dot(rWS, rWS) < 1e-6) ? incidentWS : normalize(rWS);     \
                            float3 rVS = TransformWorldToViewDir(rWS, true);                \
                            float2 off = (rVS.xy - incidentVS.xy)                           \
                                * (float)_RefractionStrength * (float)thicknessFactor;      \
                            /* 画面のアスペクトを補正して縦横の歪み量を揃える */             \
                            off.x *= _CasinoSeaCaptureParams.y                               \
                                * max(_CasinoSeaCaptureParams.z, 1e-6);                     \
                            float offLen = length(off);                                     \
                            off = (offLen > (float)_MaxScreenOffset)                        \
                                ? off * ((float)_MaxScreenOffset / max(offLen, 1e-6))       \
                                : off;                                                      \
                            outUV = screenUV + off;                                         \
                        }

                    float2 uvG;
                    REFRACT_OFFSET(etaG, uvG)

                    // ずらした先がクリスタルより手前なら、ずらさない位置へ戻す（定番の破綻対策）
                    float refractedDepth = SampleCapturedEyeDepth(saturate(uvG));
                    float2 safeUV = (refractedDepth < viewDistance) ? screenUV : saturate(uvG);

                    UNITY_BRANCH
                    if (dispersion > 1e-4)
                    {
                        float2 uvR;
                        float2 uvB;
                        REFRACT_OFFSET(etaR, uvR)
                        REFRACT_OFFSET(etaB, uvB)
                        uvR = (refractedDepth < viewDistance) ? screenUV : saturate(uvR);
                        uvB = (refractedDepth < viewDistance) ? screenUV : saturate(uvB);

                        background = half3(
                            SampleCapturedColor(uvR).r,
                            SampleCapturedColor(safeUV).g,
                            SampleCapturedColor(uvB).b);
                    }
                    else
                    {
                        background = (half3)SampleCapturedColor(safeUV);
                    }

                    #undef REFRACT_OFFSET
                }
                else
                {
                    // キャプチャが無い構成では背景を内部色で代用する。
                    // 真っ黒にすると「穴が開いた」ように見えるので必ず色を入れること
                    background = (half3)_InteriorColor.rgb;
                }

                // 吸収を通した透過光
                half3 color = background * (half3)transmittance;

                // ── 表面の反射・ハイライト ──────────────────────
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half3 lightColor = (half3)mainLight.color
                    * mainLight.shadowAttenuation
                    * mainLight.distanceAttenuation;

                half3 halfDirection = SafeNormalize((half3)mainLight.direction + viewDirectionWS);
                half ndoth = saturate(dot(normalWS, halfDirection));
                half specularBand = smoothstep(
                    _SpecThreshold - _SpecSmoothness,
                    _SpecThreshold + _SpecSmoothness,
                    ndoth);

                // 正面でも周囲の形が残る反射量を確保し、斜めの面では従来どおり強める。
                half fresnel = lerp(0.12h, 1.0h, pow(1.0h - ndotv, _FresnelPower)) * _FresnelIntensity;

                // フレネルの強い縁ほど周囲の景色が映る。粗さはプローブのぼかし段階へ渡す。
                half mip = PerceptualRoughnessToMipmapLevel(1.0h - saturate(_SurfaceSmoothness));
                half4 skyEncoded = SAMPLE_TEXTURECUBE_LOD(_GlossyEnvironmentCubeMap,
                    sampler_GlossyEnvironmentCubeMap, reflect(-viewDirectionWS, normalWS), mip);
                half3 skyReflection = DecodeHDREnvironment(skyEncoded, _GlossyEnvironmentCubeMap_HDR);
                // 訪問先の完成済みプローブを読む。範囲外の遠景と撮影中は通常の空反射へ戻す。
                if (_PlanetLocalProbeValid > 0.5 && _PlanetReflectionCapture < 0.5
                    && all(input.positionWS >= _PlanetLocalProbeBoxMin.xyz)
                    && all(input.positionWS <= _PlanetLocalProbeBoxMax.xyz))
                {
                    half3 reflectionWS = BoxProjectedCubemapDirection(reflect(-viewDirectionWS, normalWS),
                        input.positionWS, _PlanetLocalProbePosition, _PlanetLocalProbeBoxMin, _PlanetLocalProbeBoxMax);
                    half4 encoded = SAMPLE_TEXTURECUBE_LOD(_PlanetLocalProbe, sampler_PlanetLocalProbe, reflectionWS, mip);
                    skyReflection = DecodeHDREnvironment(encoded, _PlanetLocalProbeHDR);
                }
                half3 surface = _BaseColor.rgb * lightColor + skyReflection * 0.5h;
                color = lerp(color, surface, saturate(fresnel));
                color += _SpecColor.rgb * specularBand * lightColor;

                half rim = pow(1.0h - ndotv, _RimPower);
                color += _RimColor.rgb * rim * _RimIntensity;

                // ── 内部コアの発光 ──────────────────────────────
                // Pulse Amount が 0 の場合は係数が常に 1 になり、脈動を完全に無効化できる
                half pulse = 1.0h + sin(_Time.y * _PulseSpeed) * _PulseAmount;
                // BGM React Strength が 0 の場合は係数が常に 1 になり、BGM連動を完全に無効化できる
                half bgmBoost = 1.0h + saturate(_CasinoBgmLevel + _CasinoBgmBeat) * _BgmReactStrength;
                color += _CoreColor.rgb
                    * (half3)coreAccum
                    * _CoreEmissionIntensity
                    * max(pulse, 0.0h)
                    * bgmBoost;

                // ── 自律キラキラ（宝石のファセット反射） ──
                // ★mainLight.color / shadowAttenuation / distanceAttenuation は
                //   意図的に一切掛けない。掛けると夜側や日陰で消えてしまい、
                //   「場所によってキラキラしたりしなかったり」になるため。
                {
                    // 面法線。低ポリのカット面ごとに一定になるので、面単位で反射が
                    // 切り替わり「宝石のカット面が順番に閃く」動きになる
                    // 大きいワールド座標の差分は桁落ちで面内に粒を作るため、原点近傍で求める。
                    float3 dpdx = ddx(input.positionOS);
                    float3 dpdy = ddy(input.positionOS);
                    float3 facetNormalOS = cross(dpdy, dpdx);
                    // 縮退三角形などで長さ0になった場合は頂点法線へフォールバックする
                    float3 facetNormalWS = (dot(facetNormalOS, facetNormalOS) < 1e-12)
                        ? (float3)normalWS
                        : TransformObjectToWorldNormal(normalize(facetNormalOS));
                    // 表裏どちらを向くかは環境依存なので、必ず視線側へ揃える
                    facetNormalWS *= (dot(facetNormalWS, (float3)viewDirectionWS) < 0.0) ? -1.0 : 1.0;

                    half3  facetNormalVS   = (half3)TransformWorldToViewDir(facetNormalWS, true);
                    float3 viewDirectionVS = TransformWorldToViewDir((float3)viewDirectionWS, true);

                    // 位相もローカル面法線から求め、配置の回転で量子化境界へ近づくのを避ける。
                    float3 seedNormalOS = TransformWorldToObjectNormal(facetNormalWS);
                    half facetSeed = (half)Hash31(round(seedNormalOS * 24.0) + 0.5);

                    // ビュー空間固定の仮想ライト3灯。z が正＝カメラ側にある
                    const float3 kVirtualLightA = normalize(float3( 0.55,  0.62, 0.56));
                    const float3 kVirtualLightB = normalize(float3(-0.68,  0.30, 0.67));
                    const float3 kVirtualLightC = normalize(float3( 0.12, -0.72, 0.68));

                    half facetSpeed = _SparkleSpeed * 0.6h;
                    half facetSparkle =
                          FacetLobe(facetNormalVS, viewDirectionVS, kVirtualLightA,
                                    _FacetSparkleSharpness, facetSeed, facetSpeed)
                        + FacetLobe(facetNormalVS, viewDirectionVS, kVirtualLightB,
                                    _FacetSparkleSharpness, facetSeed + 0.37h, facetSpeed)
                        + FacetLobe(facetNormalVS, viewDirectionVS, kVirtualLightC,
                                    _FacetSparkleSharpness, facetSeed + 0.71h, facetSpeed);

                    // 遠景では完全に切る（detail を直接掛ける）。
                    // 1個が数ピクセルになったときのちらつき対策
                    half3 sparkle = _SparkleColor.rgb
                        * (facetSparkle * _FacetSparkleIntensity * detail);

                    // Bloom が暴走しないように上限を掛ける
                    color += min(sparkle, (half3)_SparkleHdrCap);
                }

                color = MixFog(color, input.fogFactor);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }

        // ─────────────────────────────────────────────────────────
        // ShadowCaster（影を落とす）
        // RenderMeshInstanced は影とデプスも通るので、このパスを省くと
        // 散布クリスタルの影が壊れる。必ず multi_compile_instancing を入れること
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
            #pragma target 4.5
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing

            // BatchRendererGroup 経路用（影も BRG で描かれる）
            #pragma multi_compile _ DOTS_INSTANCING_ON

            // 色パスと同じディザで抜かないと、消えた部分の影だけが残る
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
        // DepthOnly
        // Transparent 帯にいる間は URP の深度プリパスから呼ばれないが、
        // 将来キューを戻したときのために残しておく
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
            #pragma target 4.5
            #pragma multi_compile_instancing

            // BatchRendererGroup 経路用（深度プリパスも BRG で描かれる）
            #pragma multi_compile _ DOTS_INSTANCING_ON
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
                // ⚠️ LODクロスフェードに必須（理由は ForwardLit の Varyings を参照）
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            DepthVaryings DepthVert(DepthAttributes input)
            {
                DepthVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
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
    }

    FallBack "Universal Render Pipeline/Lit"
}
