// ホーム惑星の荒野地形シェーダー。
// 手続き生成メッシュには UV0 が無いため、質感はすべてオブジェクト空間座標から生成する。
// 配色は HomePlanetPalette がシードから決めた4色をランタイムに流し込む。
//
// ⚠️ ライティング方針: 固定した仮想光源の陰影に、近距離だけ地表セクタの落ち影を重ねる。
// 球面惑星では太陽と反対側の半球が必ず暗くなり、プレイヤーが惑星を1周すると明るさが激変するため、
// 惑星に固定した仮想ライトで陰影を作る。
// 視点を回すだけでは陰影と落ち影の方向は変わらない。
Shader "SpaceCasino/HomePlanetTerrain"
{
    Properties
    {
        [Header(Palette)]
        _LowColor  ("低地の色（乾いた土）", Color)   = (0.32, 0.24, 0.17, 1)
        _MidColor  ("中腹の色（礫）", Color)         = (0.45, 0.36, 0.27, 1)
        _HighColor ("高地の色（淡色岩）", Color)     = (0.62, 0.57, 0.50, 1)
        _CliffColor("急斜面の色（露岩）", Color)     = (0.28, 0.24, 0.21, 1)

        [Header(Blend)]
        _BaseRadius    ("惑星半径", Float)               = 50
        _ElevationScale("標高差", Float)                 = 6
        _LowMidHeight  ("低地→中腹の境界", Range(0,1))   = 0.30
        _MidHighHeight ("中腹→高地の境界", Range(0,1))   = 0.68
        _HeightBlendSoftness("高度ブレンドの緩さ", Range(0.01,0.5)) = 0.18
        _CliffSlope    ("露岩になる傾斜", Range(0,1))    = 0.35
        _CliffSoftness ("露岩ブレンドの緩さ", Range(0.01,0.5)) = 0.12

        [Header(Growth)]
        _Greenness ("緑み", Range(0,1)) = 0
        _GrassColor("草の色", Color)    = (0.30, 0.42, 0.20, 1)
        _GrowthPulse("成長の発光", Range(0,3)) = 0

        [Header(Detail)]
        _GrainScale    ("粒状ノイズの細かさ", Range(1,200)) = 45
        _GrainStrength ("粒状ノイズの強さ", Range(0,0.5))   = 0.10
        _MacroScale    ("大きなムラの細かさ", Range(0.2,20))= 3.5
        _MacroStrength ("大きなムラの強さ", Range(0,0.5))   = 0.22
        _StrataScale   ("地層縞の細かさ", Range(0.5,40))    = 9
        _StrataStrength("地層縞の強さ（急斜面のみ）", Range(0,0.6)) = 0.22

        [Header(Procedural Detail)]
        _RockScale     ("岩肌ノイズの細かさ", Range(0.5,60))    = 14
        _RockStrength  ("岩肌ノイズの強さ", Range(0,1))         = 0.35
        _WarpScale     ("ドメインワープの細かさ", Range(0.1,20))= 4
        _WarpStrength  ("ドメインワープの強さ", Range(0,2))     = 0.65
        _BumpStrength  ("疑似法線の強さ", Range(0,3))           = 1.2
        _DetailFadeStart("ディテールが消え始める距離", Float)   = 25
        _DetailFadeEnd  ("ディテールが消えきる距離", Float)     = 110

        [Header(Vein)]
        _VeinScale     ("鉱脈の細かさ", Range(0.2,20))   = 2.6
        _VeinThreshold ("鉱脈が出る閾値", Range(0,1))    = 0.56
        _VeinStrength  ("鉱脈の強さ", Range(0,1))        = 0.45

        [Header(Virtual Light)]
        // 編集時のプレビュー用。Play 中は地表位置基準の方向を使用する。
        _VirtualLightDir  ("プレビュー用ライトの向き（ビュー空間）", Vector) = (-0.40, 0.60, 0.70, 0)
        _VirtualLightColor("仮想ライトの色", Color)      = (1, 0.97, 0.92, 1)
        _AmbientStrength  ("陰の底上げ（1で完全に平坦）", Range(0,1)) = 0.55
        _ProjectedShadowStrength("落ち影の濃さ", Range(0,1)) = 0.60
        _Smoothness       ("なめらかさ", Range(0,1))     = 0.08
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "ForwardTerrain"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_LAYERS
            // SSAO は PC_Renderer で既に有効。これを受け取って接地影の代わりにする。
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            // 道系建築オブジェクト（URP デカール）を受け取るための DBuffer サンプリング。
            // PC_Renderer の Decal 機能は technique=Automatic で、PC では DBuffer 方式に解決される。
            // 受け側であるこのシェーダーが DBuffer を読まない限り、デカールは一切画面に出ない。
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _LowColor; float4 _MidColor; float4 _HighColor; float4 _CliffColor;
                float _BaseRadius; float _ElevationScale;
                float _LowMidHeight; float _MidHighHeight; float _HeightBlendSoftness;
                float _CliffSlope; float _CliffSoftness;
                float _Greenness; float4 _GrassColor; float _GrowthPulse;
                float _GrainScale; float _GrainStrength;
                float _MacroScale; float _MacroStrength;
                float _StrataScale; float _StrataStrength;
                float _RockScale; float _RockStrength;
                float _WarpScale; float _WarpStrength;
                float _BumpStrength;
                float _DetailFadeStart; float _DetailFadeEnd;
                float _VeinScale; float _VeinThreshold; float _VeinStrength;
                float4 _VirtualLightDir; float4 _VirtualLightColor;
                float _AmbientStrength; float _ProjectedShadowStrength; float _Smoothness;
            CBUFFER_END

            // ── 緑化カットシーンの波紋（HomePlanetGrowthCutsceneDirector が毎フレーム設定する）
            // マテリアル固有ではなくグローバルなので、UnityPerMaterial の外に置くこと。
            float4 _HomeGrowthPlanetCenter;   // xyz: 惑星中心のワールド座標
            float4 _HomeGrowthWaveOrigin;     // xyz: 惑星中心から波紋の起点への単位ベクトル
            float4 _HomeGrowthWaveParams;     // x: 波面の角度[rad] / y: 帯の幅[rad] / z: 強度
            float  _HomeGrowthPrevGreenness;  // 波面がまだ届いていない側に残す、直前の緑み
            float4 _HomePlanetLightDirectionWS;

            float3 GetVirtualLightDirWS()
            {
                if (_HomePlanetLightDirectionWS.w > 0.5)
                    return SafeNormalize(_HomePlanetLightDirectionWS.xyz);
                float3 dirVS = SafeNormalize(_VirtualLightDir.xyz);
                return SafeNormalize(mul((float3x3)UNITY_MATRIX_I_V, dirVS));
            }

            uint GetLocalShadowSectorLayer(float3 radialOS)
            {
                float3 axis = abs(radialOS);
                uint sector;
                if (axis.x >= axis.y && axis.x >= axis.z)
                    sector = radialOS.x >= 0.0 ? 0u : 1u;
                else if (axis.y >= axis.z)
                    sector = radialOS.y >= 0.0 ? 2u : 3u;
                else
                    sector = radialOS.z >= 0.0 ? 4u : 5u;
                return 1u << (sector + 2u);
            }

            // 波紋の評価。
            // 戻り値 x: 通過済みの度合い（0=未通過 / 1=通過済み）
            // 戻り値 y: 波面の帯の強さ（0〜強度。帯の中央で最大になる）
            // 強度が 0 のときは「波紋なし」なので全面を通過済みとして返す。
            float2 EvaluateGrowthWave(float3 positionWS)
            {
                float strength = _HomeGrowthWaveParams.z;
                if (strength <= 0.0)
                {
                    return float2(1.0, 0.0);
                }

                float3 dir = SafeNormalize(positionWS - _HomeGrowthPlanetCenter.xyz);
                float3 origin = SafeNormalize(_HomeGrowthWaveOrigin.xyz);
                float angle = acos(clamp(dot(dir, origin), -1.0, 1.0));

                float front = _HomeGrowthWaveParams.x;
                float width = max(_HomeGrowthWaveParams.y, 1e-4);
                // t=0 が波面ちょうど、t=1 で帯を抜けきって完全に緑化した状態。
                float t = saturate((front - angle) / width);

                return float2(smoothstep(0.0, 1.0, t), 4.0 * t * (1.0 - t) * strength);
            }

            // 3次元ハッシュノイズ（値ノイズ）。テクスチャ不要。
            float Hash31(float3 p)
            {
                p = frac(p * 0.3183099 + float3(0.1, 0.2, 0.3));
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float ValueNoise(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float n000 = Hash31(i + float3(0,0,0)); float n100 = Hash31(i + float3(1,0,0));
                float n010 = Hash31(i + float3(0,1,0)); float n110 = Hash31(i + float3(1,1,0));
                float n001 = Hash31(i + float3(0,0,1)); float n101 = Hash31(i + float3(1,0,1));
                float n011 = Hash31(i + float3(0,1,1)); float n111 = Hash31(i + float3(1,1,1));
                float nx00 = lerp(n000, n100, f.x); float nx10 = lerp(n010, n110, f.x);
                float nx01 = lerp(n001, n101, f.x); float nx11 = lerp(n011, n111, f.x);
                return lerp(lerp(nx00, nx10, f.y), lerp(nx01, nx11, f.y), f.z);
            }

            // 4オクターブの fBm。値ノイズ1層では近づいたときに「のっぺり」するため、
            // 周波数を倍々にして重ねることで岩肌の粗さを作る。
            // ⚠️ ラクナリティを 2.0 ちょうどにすると各オクターブの格子が揃って縞が見えるので 2.03 にする。
            float Fbm4(float3 p)
            {
                float sum = 0.0;
                float amp = 0.5;
                float norm = 0.0;
                [unroll]
                for (int i = 0; i < 4; i++)
                {
                    sum += ValueNoise(p) * amp;
                    norm += amp;
                    p *= 2.03;
                    amp *= 0.5;
                }
                return sum / max(norm, 1e-5);
            }

            // 高さ場から法線を摂動する（サーフェスグラディエント法）。
            // ノイズを追加でサンプルせず、画面空間微分だけで凹凸を出せるのが利点。
            // ⚠️ det が 0 に潰れると normalize が NaN を返すのでガードする。
            float3 PerturbNormalByHeight(float3 n, float3 positionWS, float height, float strength)
            {
                float3 dpdx = ddx(positionWS);
                float3 dpdy = ddy(positionWS);
                float dhdx = ddx(height);
                float dhdy = ddy(height);
                float3 r1 = cross(dpdy, n);
                float3 r2 = cross(n, dpdx);
                float det = dot(dpdx, r1);
                float absDet = max(abs(det), 1e-8);
                float3 grad = (det < 0.0 ? -1.0 : 1.0) * (dhdx * r1 + dhdy * r2);
                return SafeNormalize(absDet * n - strength * grad);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionOS = IN.positionOS.xyz;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS   = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 n = normalize(IN.normalWS);
                float radius = length(IN.positionOS);
                float3 radialOS = normalize(IN.positionOS);
                float3 radialWS = normalize(TransformObjectToWorldNormal(radialOS));

                // 高度 0..1
                float h = saturate((radius - _BaseRadius) / max(0.0001, _ElevationScale));
                // 傾斜 0..1（0が平坦、1が絶壁）
                float slope = 1.0 - saturate(dot(n, radialWS));

                // 細かいディテールはカメラから離れると見えないので、距離で計算ごと切る。
                // 宇宙から惑星全体を見るときのフラグメントコストを抑えるのが主目的。
                float viewDist = distance(_WorldSpaceCameraPos.xyz, IN.positionWS);
                float detailFade = 1.0 - saturate((viewDist - _DetailFadeStart)
                    / max(0.001, _DetailFadeEnd - _DetailFadeStart));

                // ── 岩肌: ドメインワープした fBm。
                // ワープを掛けると等方的なノイズが引き延ばされ、堆積や風化の流れに見える。
                float rock = 0.5;
                UNITY_BRANCH
                if (detailFade > 0.001)
                {
                    float invRadius = 1.0 / max(1.0, _BaseRadius);
                    float3 warpP = IN.positionOS * (_WarpScale * invRadius);
                    float3 warp = float3(
                        ValueNoise(warpP),
                        ValueNoise(warpP + 19.7),
                        ValueNoise(warpP + 43.3)) - 0.5;
                    float3 rockP = IN.positionOS * (_RockScale * invRadius) + warp * _WarpStrength;
                    rock = Fbm4(rockP);
                }
                float rockDetail = (rock - 0.5) * _RockStrength * detailFade;

                // ── 大きなムラ。fBm 化して高度境界を不規則に揺らし、等高線状の帯を防ぐ
                float macro = Fbm4(IN.positionOS * (_MacroScale / max(1.0, _BaseRadius)) * 10.0);
                float hJitter = h + (macro - 0.5) * _MacroStrength + rockDetail * 0.25;

                float lowMid  = smoothstep(_LowMidHeight - _HeightBlendSoftness,
                                           _LowMidHeight + _HeightBlendSoftness, hJitter);
                float midHigh = smoothstep(_MidHighHeight - _HeightBlendSoftness,
                                           _MidHighHeight + _HeightBlendSoftness, hJitter);

                float3 albedo = lerp(_LowColor.rgb, _MidColor.rgb, lowMid);
                albedo = lerp(albedo, _HighColor.rgb, midHigh);

                // ── 鉱脈: 高度と無関係な低周波ノイズで淡色岩を露頭させる。
                // 高度ブレンドだけだと標高の帯が横縞に見えるが、これが帯を横断して断ち切る。
                float vein = Fbm4(radialOS * _VeinScale + 7.31);
                float veinMask = smoothstep(_VeinThreshold, _VeinThreshold + 0.15, vein)
                    * _VeinStrength * (1.0 - slope);
                albedo = lerp(albedo, _HighColor.rgb, saturate(veinMask));

                // 急斜面は露岩へ
                float cliff = smoothstep(_CliffSlope - _CliffSoftness, _CliffSlope + _CliffSoftness, slope);
                // 地層縞は急斜面にだけ出す（半径方向の縞）
                float strata = ValueNoise(float3(radius * _StrataScale, 0.0, 0.0));
                float3 cliffCol = _CliffColor.rgb * (1.0 + (strata - 0.5) * _StrataStrength * 2.0);
                albedo = lerp(albedo, cliffCol, cliff);

                // ── 緑化カットシーン中は、波面が通過した側だけ新しい緑みへ切り替える。
                // 波紋が無いとき EvaluateGrowthWave は (1, 0) を返すので、通常時は _Greenness そのまま。
                float2 growthWave = EvaluateGrowthWave(IN.positionWS);
                float effectiveGreenness = lerp(_HomeGrowthPrevGreenness, _Greenness, growthWave.x);

                // 成長による緑み。平坦なところほど強く緑を帯びる（急斜面は岩のまま）。
                // 高地は乾いたままにして、低地から緑が広がるように見せる。
                float greenMask = (1.0 - cliff) * saturate(1.0 - h * 0.8) * effectiveGreenness;
                albedo = lerp(albedo, _GrassColor.rgb, saturate(greenMask));

                // 段階上昇時の発光アクセント。緑が乗る場所ほど強く光らせる。
                if (_GrowthPulse > 0.0)
                {
                    albedo += _GrassColor.rgb * greenMask * _GrowthPulse * 0.6;
                }

                // 波面の帯そのものを光らせる。急斜面でも光らせて、輪が途切れないようにする。
                albedo += _GrassColor.rgb * growthWave.y * 0.9;

                // 岩肌の明暗をアルベドにも乗せる
                albedo *= 1.0 + rockDetail;

                // 粒状ノイズ
                float grain = ValueNoise(IN.positionOS * _GrainScale);
                albedo *= 1.0 + (grain - 0.5) * _GrainStrength * 2.0 * detailFade;

                // ── 地面デカール（道・広場）をライティング前のアルベドへ合成する。
                // ここで混ぜることで、道もこの下のハーフランバートと SSAO をそのまま受け、
                // 夜側では地形と同じだけ暗くなる。上書き合成にすると道だけ常時フル輝度で浮く。
                #if defined(_DBUFFER)
                    half3 decalAlbedo = albedo;
                    ApplyDecalToBaseColor(IN.positionCS, decalAlbedo);
                    albedo = decalAlbedo;
                #endif

                // ── 疑似法線。均一ライティングで失われる立体感をここで取り戻す。
                float bumpHeight = rock * detailFade;
                n = PerturbNormalByHeight(n, IN.positionWS, bumpHeight, _BumpStrength);

                // ── 固定仮想光源の陰影に、現在の地表セクタの影だけを適用する。
                float3 lightDirWS = GetVirtualLightDirWS();
                // ハーフランバートで 0.5..1.0 に収め、さらに _AmbientStrength で陰を底上げする。
                // 結果として最暗部でも lerp(_AmbientStrength, 1, 0.5) の明るさが保証される。
                float ndl = saturate(dot(n, lightDirWS)) * 0.5 + 0.5;

                float shadow = 1.0;
                #if defined(_ADDITIONAL_LIGHTS) || USE_CLUSTER_LIGHT_LOOP
                    InputData inputData = (InputData)0;
                    inputData.positionWS = IN.positionWS;
                    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                    inputData.shadowMask = half4(1.0, 1.0, 1.0, 1.0);
                    uint sectorLayer = GetLocalShadowSectorLayer(radialOS);
                    uint pixelLightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        Light sectorLight = GetAdditionalLight(
                            lightIndex, inputData.positionWS, inputData.shadowMask);
                        if ((sectorLight.layerMask & sectorLayer) != 0u
                            && sectorLight.distanceAttenuation > 0.0h)
                            shadow = min(shadow, sectorLight.shadowAttenuation);
                    LIGHT_LOOP_END
                #endif

                // SSAO も残し、近距離の接地感を補う。
                float ao = 1.0;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    AmbientOcclusionFactor aoFactor = GetScreenSpaceAmbientOcclusion(
                        GetNormalizedScreenSpaceUV(IN.positionCS));
                    ao = aoFactor.indirectAmbientOcclusion;
                #endif

                float direct = lerp(_AmbientStrength, 1.0, ndl) - _AmbientStrength;
                float3 lit = albedo * (_AmbientStrength + direct * shadow)
                    * _VirtualLightColor.rgb * ao;

                // ごく弱いスペキュラ（濡れた低地の質感）
                float3 viewDir = SafeNormalize(_WorldSpaceCameraPos.xyz - IN.positionWS);
                float3 halfDir = normalize(lightDirWS + viewDir);
                float spec = pow(saturate(dot(n, halfDir)), lerp(4.0, 64.0, _Smoothness))
                    * _Smoothness * 0.35;
                lit += spec * shadow * _VirtualLightColor.rgb;

                // 地形全体の明るさは保ち、投影された場所だけ環境光を含めて暗くする。
                lit *= lerp(1.0, shadow, _ProjectedShadowStrength);

                return half4(lit, 1.0);
            }
            ENDHLSL
        }

        // 影を落とすためのシャドウキャスタ。
        // 地形自体は影を落とさないため現状では呼ばれない。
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct SAttr { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct SVary { float4 positionCS : SV_POSITION; };

            SVary ShadowVert(SAttr IN)
            {
                SVary OUT;
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 nrmWS = TransformObjectToWorldNormal(IN.normalOS);
                float3 lightDirectionWS = _LightDirection;
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    lightDirectionWS = normalize(_LightPosition - posWS);
                #endif
                OUT.positionCS = TransformWorldToHClip(
                    ApplyShadowBias(posWS, nrmWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    OUT.positionCS.z = min(OUT.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    OUT.positionCS.z = max(OUT.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return OUT;
            }

            half4 ShadowFrag(SVary IN) : SV_Target { return 0; }
            ENDHLSL
        }

        // 深度プリパス。SSAO は深度と法線を必要とするため、これが無いと接地影が出ない。
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct DAttr { float4 positionOS : POSITION; };
            struct DVary { float4 positionCS : SV_POSITION; };

            DVary DepthVert(DAttr IN)
            {
                DVary OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half4 DepthFrag(DVary IN) : SV_Target { return 0; }
            ENDHLSL
        }

        // 深度＋法線プリパス。SSAO の AOMethod が法線を要求する構成のときに使われる。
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
            // デカール側の ClipDecalRenderingLayer で道系デカールが丸ごと捨てられる。
            #pragma multi_compile_fragment _ _WRITE_RENDERING_LAYERS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct DNAttr { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct DNVary { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };

            DNVary DepthNormalsVert(DNAttr IN)
            {
                DNVary OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            void DepthNormalsFrag(
                DNVary IN
                , out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                outNormalWS = half4(NormalizeNormalPerPixel(IN.normalWS), 0.0);

            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = EncodeMeshRenderingLayer();
            #endif
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
