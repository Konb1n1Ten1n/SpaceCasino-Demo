Shader "URP/SpaceCasino/HologramPanel3D"
{
    Properties
    {
        [MainTexture] _MainTex ("Sprite Texture", 2D) = "white" {}
        
        [Header(Base Settings)]
        [HDR] _BaseColor ("Base Color (Dark Blue)", Color) = (0.02, 0.05, 0.2, 0.6)
        [HDR] _EdgeColor ("Edge Color (Magenta)", Color) = (1.0, 0.0, 0.5, 1.0)
        
        _EdgeThickness ("Edge Thickness (Meters)", Float) = 0.02
        _CornerCut ("Corner Cut Size (Meters)", Float) = 0.1
        
        [Header(Digital Grid)]
        _GridScale ("Grid Spacing (Meters)", Float) = 0.1
        _GridThickness ("Grid Line Thickness (Meters)", Float) = 0.005
        _GridIntensity ("Grid Intensity", Range(0.0, 1.0)) = 0.25
        
        [Header(Glitch Effect)]
        _GlitchSpeed ("Glitch Speed", Float) = 8.0
        _GlitchIntensity ("Glitch Offset (Meters)", Float) = 0.05
        _GlitchFrequency ("Glitch Frequency (0-1)", Range(0.0, 1.0)) = 0.95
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
        Blend One OneMinusSrcAlpha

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
            float _CornerCut;
            float _GridScale;
            float _GridThickness;
            float _GridIntensity;
            float _GlitchSpeed;
            float _GlitchIntensity;
            float _GlitchFrequency;

            float rand(float co)
            {
                return frac(sin(co * 12.9898) * 43758.5453);
            }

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

                // 1. グリッチ
                float timeBlock = floor(_Time.y * _GlitchSpeed);
                float glitchNoise = rand(floor(input.uv.y * 30.0) + timeBlock);
                if (glitchNoise > _GlitchFrequency)
                {
                    wUV.x += (rand(timeBlock) - 0.5) * _GlitchIntensity;
                }

                // 2. 形状マスクとアンチエイリアス
                float invSqrt2 = 0.70710678;
                float cut1 = (wUV.x + wUV.y - _CornerCut) * invSqrt2;
                float cut2 = ((W - wUV.x) + wUV.y - _CornerCut) * invSqrt2;
                float cut3 = (wUV.x + (H - wUV.y) - _CornerCut) * invSqrt2;
                float cut4 = ((W - wUV.x) + (H - wUV.y) - _CornerCut) * invSqrt2;

                float dist = min(min(cut1, cut2), min(cut3, cut4));
                dist = min(dist, min(wUV.x, W - wUV.x));
                dist = min(dist, min(wUV.y, H - wUV.y));

                float2 dDist = float2(ddx(dist), ddy(dist));
                float pixelWidth = length(dDist) * 1.5; 
                float alphaMask = smoothstep(0.0, pixelWidth, dist);

                // 3. エッジ（アウトライン）マスク
                float edgeMask = smoothstep(_EdgeThickness, _EdgeThickness - pixelWidth, dist) * alphaMask;

                // 4. グリッド計算
                float spacing = max(_GridScale, 0.001);
                float2 gridUV = fmod(abs(wUV), spacing);
                float gridDistX = min(gridUV.x, spacing - gridUV.x);
                float gridDistY = min(gridUV.y, spacing - gridUV.y);
                
                float2 dGridX = float2(ddx(gridDistX), ddy(gridDistX));
                float2 dGridY = float2(ddx(gridDistY), ddy(gridDistY));
                float pWidthX = length(dGridX) * 1.5;
                float pWidthY = length(dGridY) * 1.5;

                float gridLineX = smoothstep(_GridThickness * 0.5 + pWidthX, _GridThickness * 0.5, gridDistX);
                float gridLineY = smoothstep(_GridThickness * 0.5 + pWidthY, _GridThickness * 0.5, gridDistY);
                float gridLine = saturate(gridLineX + gridLineY) * _GridIntensity;

                // =========================================================
                // 5. カラーの合成
                // =========================================================
                half4 finalColor;

                // A. ベースレイヤー
                finalColor.rgb = _BaseColor.rgb * _BaseColor.a;
                finalColor.a = _BaseColor.a;

                // B. グリッドレイヤー（加算発光）
                // ★修正箇所: グリッドの不透明度に _EdgeColor.a を掛け算して完全に連動させました
                float gridAlpha = gridLine * (1.0 - edgeMask) * _EdgeColor.a;
                finalColor.rgb += _EdgeColor.rgb * gridAlpha;
                finalColor.a = saturate(finalColor.a + gridAlpha);

                // C. エッジレイヤー（通常ブレンドでの上書き）
                float edgeAlpha = _EdgeColor.a * edgeMask;
                half3 premultEdgeRGB = _EdgeColor.rgb * edgeAlpha;
                finalColor.rgb = premultEdgeRGB + finalColor.rgb * (1.0 - edgeAlpha);
                finalColor.a = edgeAlpha + finalColor.a * (1.0 - edgeAlpha);

                // D. 全体の形状マスクを適用
                finalColor *= alphaMask;

                return finalColor;
            }
        ENDHLSL
        }
    }
}