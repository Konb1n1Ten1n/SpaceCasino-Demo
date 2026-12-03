Shader "Custom/sha_ItemSliderSlotBG"
{
    Properties
    {
        [MainColor] _FillBaseColor("Fill Base Color", Color) = (0.03, 0.07, 0.16, 0.85)
        [MainTexture] _MainTex("Main Texture", 2D) = "white" {}
        _RectSize("Rect Size (px)", Vector) = (110, 110, 0, 0)
        _Radius("Corner Radius (px)", Float) = 10
        _Feather("Feather (px)", Float) = 1.5

        [Header(Rarity Tint)]
        _FillRarityBlend("Fill Rarity Blend", Range(0, 1)) = 0.10

        [Header(Border)]
        _BorderWidth("Border Width (px)", Float) = 2.5
        _BorderFeather("Border Feather (px)", Float) = 1.0
        _BorderBrightness("Border Brightness", Float) = 1.8

        [Header(Inner Glow)]
        _GlowWidth("Glow Width (px)", Float) = 10
        _GlowBrightness("Glow Brightness", Float) = 0.6
        _GlowIntensity("Glow Intensity", Range(0, 1)) = 0.30

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        ColorMask [_ColorMask]

        Pass
        {
            HLSLPROGRAM

            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv        : TEXCOORD0;
                float4 color     : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS   : SV_POSITION;
                float2 uv            : TEXCOORD0;
                float4 color         : COLOR;
                float3 worldPosition : TEXCOORD1;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4  _FillBaseColor;
                float4 _MainTex_ST;
                float4 _RectSize;
                float  _Radius;
                float  _Feather;
                float  _FillRarityBlend;
                float  _BorderWidth;
                float  _BorderFeather;
                float  _BorderBrightness;
                float  _GlowWidth;
                float  _GlowBrightness;
                float  _GlowIntensity;
                float4 _ClipRect;
            CBUFFER_END

            static float sdRoundRect(float2 p, float2 halfSize, float r)
            {
                float2 d = abs(p) - (halfSize - r);
                return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0) - r;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS   = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv            = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.color         = IN.color;
                OUT.worldPosition = IN.positionOS.xyz;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 insideClip = step(_ClipRect.xy, IN.worldPosition.xy)
                                  * step(IN.worldPosition.xy, _ClipRect.zw);
                float clipAlpha = insideClip.x * insideClip.y;

                float2 rectSize = max(_RectSize.xy, float2(1.0, 1.0));
                float2 pPx      = IN.uv * rectSize - rectSize * 0.5;
                float2 halfSize = rectSize * 0.5;
                float  radius   = max(0.0, _Radius);
                float  feather  = max(0.0001, _Feather);

                float dist       = sdRoundRect(pPx, halfSize, radius);
                float shapeAlpha = saturate(1.0 - smoothstep(-feather, feather, dist));
                half3 rarityRGB  = IN.color.rgb;

                half3 fillRGB = _FillBaseColor.rgb + rarityRGB * _FillRarityBlend;
                half4 col = half4(fillRGB, _FillBaseColor.a * shapeAlpha);

                float borderWidth   = max(0.0, _BorderWidth);
                float borderFeather = max(0.0001, _BorderFeather);
                float borderMask = saturate(
                    smoothstep(-borderWidth - borderFeather, -borderWidth + borderFeather, dist)
                    * (1.0 - smoothstep(-feather, feather, dist))
                );
                half3 borderRGB = saturate(rarityRGB * _BorderBrightness);
                col.rgb = lerp(col.rgb, borderRGB, borderMask);
                col.a   = max(col.a, borderMask * shapeAlpha);

                float glowInner = -(borderWidth + max(0.0, _GlowWidth));
                float glowOuter = -borderWidth;
                float glowMask  = smoothstep(glowInner, glowOuter, dist)
                                * shapeAlpha
                                * (1.0 - borderMask);
                half3 glowRGB = saturate(rarityRGB * _GlowBrightness);
                col.rgb = lerp(col.rgb, glowRGB, glowMask * _GlowIntensity);
                col.a *= IN.color.a * clipAlpha;

                return col;
            }

            ENDHLSL
        }
    }
}
