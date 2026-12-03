Shader "URP/SpaceCasino/BJDialogBracketCut3D"
{
    Properties
    {
        [MainTexture] _MainTex ("Sprite Texture", 2D) = "white" {}
        
        [Header(Base Settings)]
        [HDR] _BaseColor ("Base Color (Dark Smoke)", Color) = (0.01, 0.02, 0.05, 0.4)
        [HDR] _EdgeColor ("Bracket Color (Neon)", Color) = (0.0, 1.0, 0.8, 1.0)
        
        _EdgeThickness ("Line Thickness (Meters)", Float) = 0.005
        _BracketLength ("Bracket Length (Meters)", Float) = 0.04
        
        [Header(Corner Cut)]
        _CornerCut ("Corner Cut Size (Meters)", Float) = 0.015 // 追加：コーナーカット量
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "RenderPipeline"="UniversalPipeline"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        Blend One OneMinusSrcAlpha // プレマルチプライド・アルファ

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            
        HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS   : POSITION;
                float2 uv           : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS   : SV_POSITION;
                float2 uv           : TEXCOORD0;
                float2 worldSize    : TEXCOORD1;
            };

            sampler2D _MainTex;
            half4 _BaseColor;
            half4 _EdgeColor;
            float _EdgeThickness;
            float _BracketLength;
            float _CornerCut;

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                
                float3 scaleX = float3(UNITY_MATRIX_M[0][0], UNITY_MATRIX_M[1][0], UNITY_MATRIX_M[2][0]);
                float3 scaleY = float3(UNITY_MATRIX_M[0][1], UNITY_MATRIX_M[1][1], UNITY_MATRIX_M[2][1]);
                output.worldSize = float2(length(scaleX), length(scaleY));
                
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 wUV = input.uv * input.worldSize;
                float W = input.worldSize.x;
                float H = input.worldSize.y;

                // 1. 直線エッジからの距離
                float distX = min(wUV.x, W - wUV.x);
                float distY = min(wUV.y, H - wUV.y);

                // 2. コーナーカット（45度斜め）からの距離計算
                float invSqrt2 = 0.70710678;
                float cutBL = (wUV.x + wUV.y - _CornerCut) * invSqrt2;
                float cutTR = ((W - wUV.x) + (H - wUV.y) - _CornerCut) * invSqrt2;
                float cutBR = ((W - wUV.x) + wUV.y - _CornerCut) * invSqrt2;
                float cutTL = (wUV.x + (H - wUV.y) - _CornerCut) * invSqrt2;
                
                float distCut = min(min(cutBL, cutTR), min(cutBR, cutTL));

                // 3. 最終的なパネル形状の境界からの距離
                // （通常の四角形と、4つの斜めカットのうち、最も内側にある線を境界とする）
                float distShape = min(min(distX, distY), distCut);

                // アンチエイリアス用のピクセル幅計算
                float2 dDistShape = float2(ddx(distShape), ddy(distShape));
                float pixelWidth = max(length(dDistShape), 0.001) * 1.5;

                // 4. 背景のアルファマスク（コーナーがカットされた形状）
                float alphaMask = smoothstep(0.0, pixelWidth, distShape);

                // 5. 形状に沿った連続するアウトライン（内側に向けて太さを取る）
                float continuousOutline = smoothstep(_EdgeThickness, _EdgeThickness - pixelWidth, distShape) * alphaMask;

                // 6. ブラケットゾーン（四隅の領域だけをくり抜くマスク）
                // X端からもY端からも _BracketLength 以内にある領域（＝四隅の四角い領域）
                float bracketZone = smoothstep(_BracketLength, _BracketLength - 0.002, distX) 
                                  * smoothstep(_BracketLength, _BracketLength - 0.002, distY);

                // 連続アウトラインを四隅の領域だけで切り取る
                float edgeMask = continuousOutline * bracketZone;

                // =========================================================
                // 7. カラー合成 (プレマルチプライドアルファ)
                // =========================================================
                half4 finalColor;

                // A. ベース（スモークガラス）
                finalColor.rgb = _BaseColor.rgb * _BaseColor.a;
                finalColor.a = _BaseColor.a;

                // B. ブラケット（発光ライン）の上書きブレンド
                float edgeAlpha = _EdgeColor.a * edgeMask;
                half3 premultEdgeRGB = _EdgeColor.rgb * edgeAlpha;
                
                finalColor.rgb = premultEdgeRGB + finalColor.rgb * (1.0 - edgeAlpha);
                finalColor.a = edgeAlpha + finalColor.a * (1.0 - edgeAlpha);

                // C. 全体にカット形状のマスクを適用
                finalColor *= alphaMask;

                return finalColor;
            }
        ENDHLSL
        }
    }
}