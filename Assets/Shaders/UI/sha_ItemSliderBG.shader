Shader "Custom/sha_ItemSliderBG"
{
    Properties
    {
        [MainColor] _BaseColor("Base Color", Color) = (0.02, 0.07, 0.18, 0.88)
        [MainTexture] _MainTex("Main Texture", 2D) = "white" {}
        _RectSize("Rect Size (px)", Vector) = (400, 80, 0, 0)
        _Radius("Corner Radius (px)", Float) = 10
        _Feather("Feather (px)", Float) = 2

        [Header(Border)]
        _BorderColor("Border Color", Color) = (0.15, 0.75, 1.0, 1.0)
        _BorderWidth("Border Width (px)", Float) = 2
        _BorderFeather("Border Feather (px)", Float) = 1

        [Header(Scan Lines)]
        _ScanLineColor("Scan Line Color", Color) = (0.2, 0.9, 1.0, 0.07)
        _ScanLineFrequency("Scan Line Frequency", Float) = 28
        _ScanLineSpeed("Scan Line Speed", Float) = 0.35

        [Header(Edge Glow)]
        _GlowColor("Glow Color", Color) = (0.1, 0.45, 1.0, 0.28)
        _GlowWidth("Glow Width (px)", Float) = 10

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
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
                float3 worldPosition : TEXCOORD1;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _MainTex_ST;
                float4 _RectSize;
                float _Radius;
                float _Feather;
                half4 _BorderColor;
                float _BorderWidth;
                float _BorderFeather;
                half4 _ScanLineColor;
                float _ScanLineFrequency;
                float _ScanLineSpeed;
                half4 _GlowColor;
                float _GlowWidth;
                float4 _ClipRect;
            CBUFFER_END

            static float sdRoundRect(float2 p, float2 halfSize, float r)
            {
                float2 d = abs(p) - (halfSize - r);
                float2 maxd = max(d, 0);
                float outside = length(maxd);
                float inside = min(max(d.x, d.y), 0);
                return outside + inside - r;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.color = IN.color;
                OUT.worldPosition = IN.positionOS.xyz;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 insideClip = step(_ClipRect.xy, IN.worldPosition.xy)
                                  * step(IN.worldPosition.xy, _ClipRect.zw);
                float clipAlpha = insideClip.x * insideClip.y;

                float2 rectSize = max(_RectSize.xy, float2(1.0, 1.0));
                float2 pPx = IN.uv * rectSize - rectSize * 0.5;
                float2 halfSize = rectSize * 0.5;
                float radius = max(0.0, _Radius);
                float feather = max(0.0001, _Feather);

                float dist = sdRoundRect(pPx, halfSize, radius);
                float shapeAlpha = saturate(1.0 - smoothstep(-feather, feather, dist));

                half4 baseCol = _BaseColor;
                baseCol.a *= shapeAlpha;

                float borderWidth = max(0.0, _BorderWidth);
                float borderFeather = max(0.0001, _BorderFeather);
                float borderMask = saturate(
                    smoothstep(-borderWidth - borderFeather, -borderWidth + borderFeather, dist)
                    * (1.0 - smoothstep(-feather, feather, dist))
                );
                half4 borderCol = _BorderColor;
                borderCol.a *= borderMask * shapeAlpha;

                float scanUV = IN.uv.y + _Time.y * _ScanLineSpeed;
                float scanLine = abs(frac(scanUV * _ScanLineFrequency) - 0.5);
                float scanAlpha = smoothstep(0.42, 0.5, scanLine) * shapeAlpha;
                half4 scanCol = _ScanLineColor;
                scanCol.a *= scanAlpha;

                float glowWidth = max(0.0, _GlowWidth);
                float glowMask = saturate(smoothstep(-glowWidth, 0.0, dist)) * shapeAlpha;
                half4 glowCol = _GlowColor;
                glowCol.a *= glowMask;

                half4 outCol = baseCol;
                outCol.rgb = lerp(outCol.rgb, glowCol.rgb, glowCol.a);
                outCol.a = max(outCol.a, glowCol.a * shapeAlpha);
                outCol.rgb += scanCol.rgb * scanCol.a;
                outCol.rgb = lerp(outCol.rgb, borderCol.rgb, borderCol.a);
                outCol.a = max(outCol.a, borderCol.a);
                outCol.a *= IN.color.a * clipAlpha;

                return outCol;
            }

            ENDHLSL
        }
    }
}
