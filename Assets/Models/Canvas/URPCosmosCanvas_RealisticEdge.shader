Shader "Custom/URPCosmosCanvas_RealisticEdge"
{
    Properties
    {
        [Header(Canvas Settings)]
        [MainColor] _CanvasColor("Canvas Base Color", Color) = (0.85, 0.83, 0.8, 1.0)
        _ShadowColor("Canvas Shadow Color", Color) = (0.65, 0.6, 0.55, 1.0)
        
        [Header(Face Detection)]
        [Enum(Z_Plus, 0, Z_Minus, 1, Y_Plus, 2, Y_Minus, 3, X_Plus, 4, X_Minus, 5, All_Faces, 6)] _TargetFace("Apply Cosmos To", Float) = 0
        _FaceTolerance("Face Angle Tolerance", Range(-1.0, 1.0)) = 0.5
        
        [Header(Realistic Frame Settings)]
        [Toggle] _EnableFrame("Enable Canvas Frame", Float) = 1
        _FrameWidth("Frame Width", Range(0.0, 0.5)) = 0.1
        _FrameSoftness("Frame Softness", Range(0.01, 0.5)) = 0.05
        _CornerRadius("Illustration Corner Radius", Range(0.0, 1.0)) = 0.2
        
        _FrameNoiseScale("Edge Roughness Scale", Range(1.0, 150.0)) = 60.0
        _FrameNoiseIntensity("Edge Noise Intensity", Range(0.0, 0.3)) = 0.08

        [Header(Cosmos Settings)]
        _SpaceDark("Space Dark Color", Color) = (0.05, 0.0, 0.15, 1.0)
        _SpaceLight("Space Nebula Color", Color) = (0.3, 0.1, 0.4, 1.0)
        [HDR] _StarColor("Star Color", Color) = (2.0, 2.5, 3.0, 1.0)
        _CosmosSpeed("Cosmos Animation Speed", Range(0.0, 5.0)) = 1.0
        _StarDensity("Star Density", Range(10.0, 100.0)) = 40.0

        [Header(Custom Shadow Settings)]
        // ローカル空間基準になったため、オブジェクトにとっての「相対的な光の方向」になります
        _FakeLightDir("Fake Light Direction (Local)", Vector) = (0.5, 1.0, -0.7, 0.0)
        _ShadowThreshold("Shadow Threshold", Range(-1.0, 1.0)) = 0.0

        [Header(Debug)]
        [Toggle] _DebugNormals("Debug Mode Show Normals", Float) = 0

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
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            Name "UnlitCosmosCanvas"

            // 配置プレビューのホログラムがアルファを持つため、木部シェーダーと同じ合成に揃える。
            // 通常描画時は ApplyBuildHologram がアルファ1のまま返すので見た目は変わらない。
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            // このシェーダーを使う fbx_CanvasEasel_Casmic は PaintableCanvas を持たないため
            // BatchRendererGroup（建築オブジェクトの一括描画）に載る。DOTS インスタンシングに
            // 対応していないと BRG から描画されず、キャンバス面だけが消える。
            // （お絵描き可能な fbx_CanvasEasel_Muse は BuildObjectBrgCatalog が BRG から除外するので
            //   通常の MeshRenderer 描画。この対応は Muse 側には効かない）
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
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
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float3 normalOS    : TEXCOORD2;
                half3 targetAxis   : TEXCOORD3; // マテリアル定数のため頂点シェーダーで選択して渡す
                float3 localPos    : TEXCOORD4; // 配置プレビューのホログラム計算に使う
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _CanvasColor;
                half4 _ShadowColor;
                
                float _TargetFace;
                half _FaceTolerance;
                
                float _EnableFrame;
                half _FrameWidth;
                half _FrameSoftness;
                half _CornerRadius;
                half _FrameNoiseScale;
                half _FrameNoiseIntensity;
                
                half4 _SpaceDark;
                half4 _SpaceLight;
                half4 _StarColor;
                half _CosmosSpeed;
                half _StarDensity;
                
                float4 _FakeLightDir;
                half _ShadowThreshold;
                
                float _DebugNormals;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            float hash(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            float valueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f); 
                
                float res = lerp(
                    lerp(hash(i + float2(0.0, 0.0)), hash(i + float2(1.0, 0.0)), f.x),
                    lerp(hash(i + float2(0.0, 1.0)), hash(i + float2(1.0, 1.0)), f.x), f.y);
                return res;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.positionHCS = BuildHologramTransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.normalOS = IN.normalOS;
                OUT.localPos = IN.positionOS.xyz;

                half3 targetAxis = half3(0, 0, 1);
                int faceMode = (int)_TargetFace;
                if (faceMode == 1) targetAxis = half3(0, 0, -1);
                else if (faceMode == 2) targetAxis = half3(0, 1, 0);
                else if (faceMode == 3) targetAxis = half3(0, -1, 0);
                else if (faceMode == 4) targetAxis = half3(1, 0, 0);
                else if (faceMode == 5) targetAxis = half3(-1, 0, 0);
                OUT.targetAxis = targetAxis;

                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif


                if (_DebugNormals > 0.5)
                {
                    half3 debugColor = normalize(IN.normalOS) * 0.5 + 0.5;
                    return half4(debugColor, 1.0);
                }

                half3 targetAxis = IN.targetAxis; // 頂点シェーダーで選択済み
                int faceMode = (int)_TargetFace;

                half isFrontFace = step(_FaceTolerance, dot(normalize(IN.normalOS), targetAxis));
                if (faceMode == 6) isFrontFace = 1.0;

                half frameMask = 0.0;
                if (_EnableFrame > 0.5)
                {
                    float2 distFromCenter = abs(IN.uv - 0.5) * 2.0;
                    float maxDist = max(distFromCenter.x, distFromCenter.y);
                    
                    if (_CornerRadius > 0.0)
                    {
                        float inner = 1.0 - _CornerRadius;
                        if (distFromCenter.x > inner && distFromCenter.y > inner)
                        {
                            maxDist = length(distFromCenter - inner) + inner;
                        }
                    }

                    float noiseDistortion = (valueNoise(IN.uv * _FrameNoiseScale) - 0.5) * _FrameNoiseIntensity;
                    maxDist += noiseDistortion;
                    
                    frameMask = smoothstep(1.0 - _FrameWidth - _FrameSoftness, 1.0 - _FrameWidth, maxDist);
                }

                float time = _Time.y * _CosmosSpeed;
                float nebula = sin(IN.uv.x * 8.0 + time) * 0.5 + 0.5;
                nebula *= cos(IN.uv.y * 10.0 - time * 0.8) * 0.5 + 0.5;
                nebula += sin((IN.uv.x + IN.uv.y) * 4.0 + time * 0.5) * 0.3;
                nebula = saturate(nebula);
                
                half3 cosmosColor = lerp(_SpaceDark.rgb, _SpaceLight.rgb, nebula);

                float2 starGrid = floor(IN.uv * _StarDensity - time * 0.2);
                float starRand = hash(starGrid);
                float starPresence = step(0.98, starRand);
                float twinkle = sin(time * 5.0 + starRand * 10.0) * 0.5 + 0.5;
                cosmosColor += _StarColor.rgb * starPresence * twinkle;

                half3 frontColor = lerp(cosmosColor, _CanvasColor.rgb, frameMask);

                // ==========================================
                // 5. 影の計算 (★修正箇所：ローカル法線を使用)
                // ==========================================
                // IN.normalWS から IN.normalOS に変更しました。
                // これにより、オブジェクトが回転しても影の落ちる位置が固定されます。
                half3 nOS = normalize(IN.normalOS);
                half3 l = normalize(_FakeLightDir.xyz);
                half NdotL = dot(nOS, l);
                half shadowMask = smoothstep(_ShadowThreshold - 0.05, _ShadowThreshold + 0.05, NdotL);

                half3 baseColor = lerp(_CanvasColor.rgb, frontColor, isFrontFace);
                half3 finalColor = lerp(_ShadowColor.rgb, baseColor, shadowMask);

                return ApplyBuildHologram(half4(finalColor, 1.0), IN.localPos);
            }
            ENDHLSL
        }
    }
}
