Shader "Custom/URPStarTube"
{
    Properties
    {
        [Header(Tube Base Settings)]
        _TubeColor("Tube Base Color", Color) = (0.05, 0.1, 0.2, 0.3)
        // 管の輪郭をうっすら光らせる強さ
        _FresnelPower("Tube Edge Visibility", Range(0.1, 5.0)) = 2.0

        [Header(Shooting Star Settings)]
        [HDR] _StarColor("Star Glow Color", Color) = (2.0, 5.0, 10.0, 1.0)
        _StarSpeed("Base Speed", Range(0.1, 20.0)) = 5.0
        // 星の密度（管をいくつに区切って星を発生させるか）
        _StarDensity("Star Density", Range(1.0, 20.0)) = 6.0
        // 星の尾の短さ（値が大きいほど尾が短く、鋭い点になる）
        _StarTailLength("Tail Sharpness", Range(1.0, 50.0)) = 15.0
        _StarIntensity("Overall Star Brightness", Range(1.0, 10.0)) = 2.0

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
        // 星の光を加算しつつ、管の地の色も残すための半透明設定
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back

        Pass
        {
            Name "UnlitStarTube"
            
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
                float2 uv         : TEXCOORD0;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float3 viewDirWS   : TEXCOORD2;
                float3 positionOS   : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _TubeColor;
                half _FresnelPower;
                half4 _StarColor;
                half _StarSpeed;
                half _StarDensity;
                half _StarTailLength;
                half _StarIntensity;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            // ==========================================
            // 乱数生成関数（シード値から0〜1のランダムな値を返す）
            // ==========================================
            float hash(float n)
            {
                return frac(sin(n) * 43758.5453123);
            }

            // ==========================================
            // 彗星（流れ星）を計算する関数
            // ==========================================
            half ComputeShootingStar(float vCoord, float time, float speed, float density, float tailLength, float seed)
            {
                // V座標と時間を使ってスクロール座標を作る
                float scroll = vCoord * density - time * speed + seed;
                
                // 空間をセル（区画）ごとに分割する
                float localV = frac(scroll); // 0〜1を繰り返す（星の形を作る用）
                float cellID = floor(scroll); // 1, 2, 3...と増える（乱数のシード用）
                
                // セルごとのランダム値（星が発生するかどうか、明るさのバラつき）
                float rand = hash(cellID * 12.345 + seed);
                
                // randが0.5以上のセルにだけ星を発生させる（間引く）
                float presence = step(0.5, rand);
                
                // 彗星のような形状（尾を引く）
                // localVが1.0に近いほど先端、0に近いほど尾になる
                float starShape = pow(localV, tailLength);
                
                // 先端のコア（一番明るい部分）をさらに強調
                float core = step(0.95, localV) * 2.0;
                
                // 星の形 × 出現確率 × ランダムな明るさ
                return (starShape + core) * presence * rand;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 positionWS = BuildHologramTransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionHCS = TransformWorldToHClip(positionWS);
                OUT.uv = IN.uv;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(positionWS);
                OUT.positionOS = IN.positionOS.xyz;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(IN.positionHCS);
                #endif

                half3 n = normalize(IN.normalWS);
                half3 v = normalize(IN.viewDirWS);

                // 1. 管自体のベース描画
                // フレネルを使って、管の縁だけがうっすら見えるようにする（ガラス管の表現）
                half fresnel = 1.0 - saturate(dot(n, v));
                fresnel = pow(fresnel, _FresnelPower);
                half4 tubeBase = half4(_TubeColor.rgb * fresnel, _TubeColor.a * fresnel);

                // 2. 星の計算（3つのレイヤーを重ねて、複雑でランダムな流れを作る）
                float vCoord = IN.uv.y; // 縦方向のUV座標
                
                // レイヤー1: 標準的な星
                half star1 = ComputeShootingStar(vCoord, _Time.y, _StarSpeed, _StarDensity, _StarTailLength, 0.0);
                // レイヤー2: 少し速くて密度の低い星
                half star2 = ComputeShootingStar(vCoord, _Time.y, _StarSpeed * 1.5, _StarDensity * 0.6, _StarTailLength * 0.8, 15.2);
                // レイヤー3: 少し遅くて密度の高い星
                half star3 = ComputeShootingStar(vCoord, _Time.y, _StarSpeed * 0.7, _StarDensity * 1.3, _StarTailLength * 1.2, 42.8);

                half totalStars = (star1 + star2 + star3) * _StarIntensity;

                // 3. 合成（ベースの管 ＋ 発光する星）
                half3 finalColor = tubeBase.rgb + (_StarColor.rgb * totalStars);
                
                // 星が走っている部分は不透明度(Alpha)を上げる
                half finalAlpha = saturate(tubeBase.a + totalStars);

                return ApplyBuildHologram(half4(finalColor, finalAlpha), IN.positionOS);
            }
            ENDHLSL
        }
    }
}
