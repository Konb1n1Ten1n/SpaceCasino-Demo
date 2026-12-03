Shader "Custom/AcousticGuitarWood"
{
    Properties
    {
        [Header(Front Face Settings)]
        [MainColor] _FrontCenterColor("Front Center (中心の明るい色)", Color) = (0.9, 0.5, 0.1, 1.0)
        _FrontMidColor("Front Mid (中間の赤茶色)", Color) = (0.6, 0.2, 0.05, 1.0)
        _FrontEdgeColor("Front Edge (フチの濃い色)", Color) = (0.1, 0.05, 0.02, 1.0)
        _FrontMidRadius("Front Mid Radius", Range(0.0, 5.0)) = 0.2
        _FrontEdgeRadius("Front Edge Radius", Range(0.0, 5.0)) = 0.4
        _FrontGradientSmoothness("Front Smoothness", Range(0.01, 2.0)) = 0.25
        _FrontGradientScaleY("Front Y Scale (縦潰し)", Range(0.1, 2.0)) = 0.5
        _FrontGradientOffset("Front Offset XY", Vector) = (0, 0, 0, 0)
        _FrontWoodBlend("Front Wood Blend (木目の透け具合)", Range(0.0, 1.0)) = 0.1

        [Header(Back Face Settings)]
        _BackCenterColor("Back Center (中心の明るい色)", Color) = (0.45, 0.25, 0.1, 1.0)
        _BackMidColor("Back Mid (中間の赤茶色)", Color) = (0.3, 0.15, 0.05, 1.0)
        _BackEdgeColor("Back Edge (フチの濃い色)", Color) = (0.1, 0.05, 0.02, 1.0)
        _BackMidRadius("Back Mid Radius", Range(0.0, 5.0)) = 0.2
        _BackEdgeRadius("Back Edge Radius", Range(0.0, 5.0)) = 0.4
        _BackGradientSmoothness("Back Smoothness", Range(0.01, 2.0)) = 0.25
        _BackGradientScaleY("Back Y Scale (縦潰し)", Range(0.1, 2.0)) = 0.5
        _BackGradientOffset("Back Offset XY", Vector) = (0, 0, 0, 0)
        _BackWoodBlend("Back Wood Blend (木目の透け具合)", Range(0.0, 1.0)) = 1.0

        [Header(Side Wood Colors)]
        _BaseColor("Side Base Color (側面の明るい色)", Color) = (0.8, 0.65, 0.45, 1.0)
        _RingColor("Side Ring Color (側面の濃い木目)", Color) = (0.6, 0.4, 0.25, 1.0)
        
        [Header(Fake Lighting Settings)]
        _FakeLightDir("Fake Light Direction (Local)", Vector) = (0.5, 1.0, -0.5, 0.0)
        _ShadowThreshold("Shadow Threshold", Range(-1.0, 1.0)) = 0.0
        _ShadowColor("Shadow Tint Color", Color) = (0.5, 0.45, 0.4, 1.0)
        _ShadowIntensity("Shadow Intensity", Range(0.0, 1.0)) = 0.8
        
        [Header(Procedural Grain Settings)]
        _RotationAngle("Wood Rotation Angle", Range(-180.0, 180.0)) = 0.0
        _RingScale("Ring Scale (Density)", Range(1.0, 50.0)) = 12.0
        _WarpFreq("Warp Frequency", Range(0.0, 20.0)) = 3.0
        _WarpIntensity("Warp Intensity", Range(0.0, 0.5)) = 0.08
        _RingContrast("Ring Sharpness", Range(0.0, 1.0)) = 0.7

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
            Name "UnlitProceduralWood"

            Blend SrcAlpha OneMinusSrcAlpha
            
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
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
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 localPos    : TEXCOORD0; 
                float3 normalWS    : TEXCOORD1;
                float3 normalOS    : TEXCOORD2; 
                float3 lightDirOS   : TEXCOORD3;
                float4 rotPacked    : TEXCOORD4; // マテリアル定数の回転行列を詰めて渡す
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _FrontCenterColor;
                half4 _FrontMidColor;
                half4 _FrontEdgeColor;
                half _FrontMidRadius;
                half _FrontEdgeRadius;
                half _FrontGradientSmoothness;
                half _FrontGradientScaleY;
                half4 _FrontGradientOffset;
                half _FrontWoodBlend;

                half4 _BackCenterColor;
                half4 _BackMidColor;
                half4 _BackEdgeColor;
                half _BackMidRadius;
                half _BackEdgeRadius;
                half _BackGradientSmoothness;
                half _BackGradientScaleY;
                half4 _BackGradientOffset;
                half _BackWoodBlend;

                half4 _BaseColor;
                half4 _RingColor;
                half4 _ShadowColor;
                half _ShadowIntensity;
                float4 _FakeLightDir;
                half _ShadowThreshold;
                
                half _RotationAngle;
                half _RingScale;
                half _WarpFreq;
                half _WarpIntensity;
                half _RingContrast;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            // 木目模様を計算する関数
            half3 GetWoodColor(float2 pos, float2x2 rotMatrix)
            {
                float2 rotatedPos = mul(rotMatrix, pos);

                half warp = sin(rotatedPos.y * _WarpFreq) * _WarpIntensity;
                warp += sin(rotatedPos.y * _WarpFreq * 2.5 + rotatedPos.x * 10.0) * (_WarpIntensity * 0.3);
                float2 warpedPos = rotatedPos + float2(warp, 0.0);

                half ringPattern = abs(frac(warpedPos.x * _RingScale) * 2.0 - 1.0);
                half ringMask = smoothstep(_RingContrast, 1.0, ringPattern);

                return lerp(_BaseColor.rgb, _RingColor.rgb, ringMask);
            }

            // サンバースト（グラデーション）を計算する関数
            half3 GetSunburst(float2 pos, half4 centerCol, half4 midCol, half4 edgeCol, half midRad, half edgeRad, half smoothVal, half scaleY, float2 offset)
            {
                float dist = length(float2(pos.x - offset.x, (pos.y - offset.y) * scaleY));
                half midFactor = smoothstep(midRad - smoothVal, midRad + smoothVal, dist);
                half edgeFactor = smoothstep(edgeRad - smoothVal, edgeRad + smoothVal, dist);

                half3 col = lerp(centerCol.rgb, midCol.rgb, midFactor);
                col = lerp(col, edgeCol.rgb, edgeFactor);
                return col;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.positionHCS = BuildHologramTransformObjectToHClip(IN.positionOS.xyz);
                OUT.localPos = IN.positionOS.xyz; 
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.normalOS = IN.normalOS; 

                // _FakeLightDir はマテリアル定数のため、頂点シェーダーで1回だけ正規化する
                OUT.lightDirOS = normalize(_FakeLightDir.xyz);

                // _RotationAngle もマテリアル定数のため、頂点シェーダーで1回だけ回転行列を構築する
                float angleRad = _RotationAngle * 0.0174532925;
                float s, c;
                sincos(angleRad, s, c);
                OUT.rotPacked = float4(c, -s, s, c);

                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half3 n = normalize(IN.normalOS);
                half3 l = IN.lightDirOS; // 頂点シェーダーで正規化済み
                float2x2 rotMatrix = float2x2(IN.rotPacked.x, IN.rotPacked.y, IN.rotPacked.z, IN.rotPacked.w);

                // 面の向き（法線）によるブレンド計算
                float3 blend = abs(n);
                blend = pow(blend, 4.0);
                blend /= (blend.x + blend.y + blend.z);

                // 側面と上下面の木目
                half3 woodX = GetWoodColor(IN.localPos.zy, rotMatrix);
                half3 woodY = GetWoodColor(IN.localPos.zx, rotMatrix);
                half3 woodZ = GetWoodColor(IN.localPos.xy, rotMatrix); // Z面用の木目ベース

                // 正面のサンバースト
                half3 frontSunburst = GetSunburst(IN.localPos.xy, _FrontCenterColor, _FrontMidColor, _FrontEdgeColor, _FrontMidRadius, _FrontEdgeRadius, _FrontGradientSmoothness, _FrontGradientScaleY, _FrontGradientOffset.xy);
                
                // 背面のサンバースト
                half3 backSunburst = GetSunburst(IN.localPos.xy, _BackCenterColor, _BackMidColor, _BackEdgeColor, _BackMidRadius, _BackEdgeRadius, _BackGradientSmoothness, _BackGradientScaleY, _BackGradientOffset.xy);

                // 木目とサンバーストをブレンド（WoodBlendが1なら完全な木目、0なら完全なサンバースト）
                half3 frontColor = lerp(frontSunburst, woodZ, _FrontWoodBlend);
                half3 backColor  = lerp(backSunburst, woodZ, _BackWoodBlend);

                // 法線のZ方向（前か後ろか）で正面用と背面用を切り替える
                // n.z >= 0 なら正面(1), n.z < 0 なら背面(0)
                half isFront = step(0.0, n.z);
                half3 colorZ = lerp(backColor, frontColor, isFront);

                // 3方向の質感を合成
                half3 combinedColor = woodX * blend.x + woodY * blend.y + colorZ * blend.z;

                // フェイクライティング（カスタム影）
                half NdotL = dot(n, l);
                half litMask = smoothstep(_ShadowThreshold - 0.01, _ShadowThreshold + 0.01, NdotL);

                half3 darkenedColor = combinedColor * _ShadowColor.rgb;
                half3 shadowResult = lerp(combinedColor, darkenedColor, _ShadowIntensity);

                half3 finalColor = lerp(shadowResult, combinedColor, litMask);


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif
                return ApplyBuildHologram(half4(finalColor, 1.0), IN.localPos);
            }
            ENDHLSL
        }
    }
}
