Shader "UI/URP/SpaceCasino/HologramPanel"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        
        [Header(Base Settings)]
        _BaseColor ("Base Color (Dark Blue)", Color) = (0.02, 0.05, 0.2, 0.6)
        _EdgeColor ("Edge Color (Magenta)", Color) = (1.0, 0.0, 0.5, 1.0)
        
        _EdgeThickness ("Edge Thickness (Pixels)", Float) = 4.0
        _CornerCut ("Corner Cut Size (Pixels)", Float) = 30.0
        
        [Header(Digital Grid)]
        _GridScale ("Grid Spacing (Pixels)", Float) = 30.0
        _GridThickness ("Grid Line Thickness (Pixels)", Float) = 2.0
        _GridIntensity ("Grid Intensity", Range(0.0, 1.0)) = 0.25
        
        [Header(Glitch Effect)]
        _GlitchSpeed ("Glitch Speed", Float) = 8.0
        _GlitchIntensity ("Glitch Offset (Pixels)", Float) = 15.0
        _GlitchFrequency ("Glitch Frequency (0-1)", Range(0.0, 1.0)) = 0.95

        // UI Mask / Stencil Settings
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "RenderPipeline"="UniversalPipeline"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [ZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "URP_UI_Default"
            
        HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #pragma shader_feature_local _ _USEUIALPHACLIP_ON

            struct Attributes
            {
                float4 positionOS   : POSITION;
                float4 color        : COLOR;
                float2 uv           : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS   : SV_POSITION;
                half4 color         : COLOR;
                float2 uv           : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
            };

            sampler2D _MainTex;
            float4 _ClipRect;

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
                output.color = input.color;
                output.worldPosition = input.positionOS;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                // UIサイズの自動計算（ピクセル化）
                float W = length(float2(ddx(input.worldPosition.x), ddy(input.worldPosition.x))) / (length(float2(ddx(input.uv.x), ddy(input.uv.x))) + 1e-6);
                float H = length(float2(ddx(input.worldPosition.y), ddy(input.worldPosition.y))) / (length(float2(ddx(input.uv.y), ddy(input.uv.y))) + 1e-6);
                
                float2 pixelUV = input.uv * float2(W, H);

                // 1. グリッチエフェクト
                float timeBlock = floor(_Time.y * _GlitchSpeed);
                float glitchNoise = rand(floor(input.uv.y * 30.0) + timeBlock);
                
                if (glitchNoise > _GlitchFrequency)
                {
                    pixelUV.x += (rand(timeBlock) - 0.5) * _GlitchIntensity;
                }

                // 2. 多角形マスク
                float invSqrt2 = 0.70710678;
                float cut1 = (pixelUV.x + pixelUV.y - _CornerCut) * invSqrt2;
                float cut2 = ((W - pixelUV.x) + pixelUV.y - _CornerCut) * invSqrt2;
                float cut3 = (pixelUV.x + (H - pixelUV.y) - _CornerCut) * invSqrt2;
                float cut4 = ((W - pixelUV.x) + (H - pixelUV.y) - _CornerCut) * invSqrt2;

                float dist = min(min(cut1, cut2), min(cut3, cut4));
                dist = min(dist, min(pixelUV.x, W - pixelUV.x));
                dist = min(dist, min(pixelUV.y, H - pixelUV.y));

                float alphaMask = smoothstep(0.0, 1.5, dist);

                // 3. 縁取り（アウトライン）
                float edgeMask = smoothstep(_EdgeThickness, _EdgeThickness - 1.5, dist) * alphaMask;

                // 4. デジタルグリッド
                float spacing = max(_GridScale, 1.0);
                float2 gridUV = fmod(abs(pixelUV), spacing);
                float gridDistX = min(gridUV.x, spacing - gridUV.x);
                float gridDistY = min(gridUV.y, spacing - gridUV.y);
                
                float gridLine = step(gridDistX, _GridThickness * 0.5) + step(gridDistY, _GridThickness * 0.5);
                gridLine = saturate(gridLine) * _GridIntensity;

                // ---------------------------------------------------------
                // 5. カラーの合成（★ここを修正しました）
                // ---------------------------------------------------------
                half4 finalColor = _BaseColor;
                
                // グリッド線を追加（ベースが完全に透明でもグリッドだけは見えるようにAlphaも確保）
                finalColor.rgb += gridLine * _EdgeColor.rgb * (1.0 - edgeMask);
                finalColor.a = max(finalColor.a, gridLine); 

                // 縁取り（エッジ）の色と不透明度を上書き
                finalColor.rgb = lerp(finalColor.rgb, _EdgeColor.rgb, edgeMask);
                finalColor.a = lerp(finalColor.a, _EdgeColor.a, edgeMask);

                // 全体の形状マスクとImageコンポーネント自体のAlphaを適用
                finalColor.a *= alphaMask * input.color.a;

                // ※問題の「finalColor.rgb *= finalColor.a;」を削除しました。

                #ifdef UNITY_UI_ALPHACLIP
                clip(finalColor.a - 0.001);
                #endif

                // 6. URP UIマスク対応
                float2 clipInside = step(_ClipRect.xy, input.worldPosition.xy) * step(input.worldPosition.xy, _ClipRect.zw);
                finalColor.a *= clipInside.x * clipInside.y;

                return finalColor;
            }
        ENDHLSL
        }
    }
}