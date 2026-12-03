Shader "SpaceCasino/UI/Interaction Prompt Guide Sprite"
{
    Properties
    {
        _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        _OutlineColor ("Outline Color", Color) = (0,0,0,0.9)
        _OutlineWidth ("Outline Width (screen px)", Range(0,3)) = 1
        _HaloColor ("Halo Color", Color) = (0,0,0,0.45)
        _HaloWidth ("Halo Width (screen px)", Range(0,4)) = 1.75
        _HaloSoftness ("Halo Softness (screen px)", Range(0,2)) = 0.25
        _EffectPadding ("Atlas Effect Padding (px)", Range(1,16)) = 10

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255

        _CullMode ("Cull Mode", Float) = 0
        _ColorMask ("Color Mask", Float) = 15
        _ClipRect ("Clip Rect", vector) = (-32767, -32767, 32767, 32767)

        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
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

        Cull [_CullMode]
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            #pragma multi_compile __ UNITY_UI_CLIP_RECT
            #pragma multi_compile __ UNITY_UI_ALPHACLIP

            struct appdata_t
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
                float4 mask : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            fixed4 _Color;
            fixed4 _TextureSampleAdd;
            float4 _MainTex_ST;
            float4 _MainTex_TexelSize;
            fixed4 _OutlineColor;
            float _OutlineWidth;
            fixed4 _HaloColor;
            float _HaloWidth;
            float _HaloSoftness;
            float _EffectPadding;
            float4 _ClipRect;
            float _UIMaskSoftnessX;
            float _UIMaskSoftnessY;
            int _UIVertexColorAlwaysGammaSpace;

            v2f vert(appdata_t input)
            {
                v2f output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float4 clipPosition = UnityObjectToClipPos(input.vertex);
                output.vertex = clipPosition;
                output.worldPosition = input.vertex;
                output.texcoord = TRANSFORM_TEX(input.texcoord, _MainTex);

                float2 pixelSize = clipPosition.w;
                pixelSize /= abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy));
                float4 clampedRect = clamp(_ClipRect, -2e10, 2e10);
                output.mask = half4(
                    input.vertex.xy * 2 - clampedRect.xy - clampedRect.zw,
                    0.25 / (0.25 * half2(_UIMaskSoftnessX, _UIMaskSoftnessY) + abs(pixelSize.xy)));

                if (_UIVertexColorAlwaysGammaSpace && !IsGammaSpace())
                    input.color.rgb = UIGammaToLinear(input.color.rgb);

                output.color = input.color * _Color;
                return output;
            }

            fixed SampleAlpha(float2 uv)
            {
                return saturate(tex2D(_MainTex, uv).a + _TextureSampleAdd.a);
            }

            fixed DilatedAlpha(float2 uv, float2 stepUv)
            {
                float2 diagonal = stepUv * 0.70710678;
                fixed alpha = SampleAlpha(uv + float2(stepUv.x, 0));
                alpha = max(alpha, SampleAlpha(uv - float2(stepUv.x, 0)));
                alpha = max(alpha, SampleAlpha(uv + float2(0, stepUv.y)));
                alpha = max(alpha, SampleAlpha(uv - float2(0, stepUv.y)));
                alpha = max(alpha, SampleAlpha(uv + diagonal));
                alpha = max(alpha, SampleAlpha(uv - diagonal));
                alpha = max(alpha, SampleAlpha(uv + float2(diagonal.x, -diagonal.y)));
                alpha = max(alpha, SampleAlpha(uv + float2(-diagonal.x, diagonal.y)));
                return alpha;
            }

            fixed4 frag(v2f input) : SV_Target
            {
                fixed4 sprite = tex2D(_MainTex, input.texcoord) + _TextureSampleAdd;
                fixed centerAlpha = saturate(sprite.a);

                // サンプル半径を生成時の透明余白内に制限し、隣のグリフを拾わない。
                float2 screenPixelUv = float2(
                    length(float2(ddx(input.texcoord.x), ddy(input.texcoord.x))),
                    length(float2(ddx(input.texcoord.y), ddy(input.texcoord.y))));
                float2 safeUv = _MainTex_TexelSize.xy * max(0, _EffectPadding - 1);
                float2 outlineStep = min(screenPixelUv * _OutlineWidth, safeUv);
                float2 haloCoreStep = min(
                    screenPixelUv * (_OutlineWidth + _HaloWidth * 0.5), safeUv);
                float2 haloEdgeStep = min(
                    screenPixelUv * (_OutlineWidth + _HaloWidth), safeUv);
                float2 haloSoftStep = min(
                    screenPixelUv * (_OutlineWidth + _HaloWidth + _HaloSoftness), safeUv);

                fixed outlineCoverage = max(centerAlpha, DilatedAlpha(input.texcoord, outlineStep));
                fixed haloCore = DilatedAlpha(input.texcoord, haloCoreStep);
                fixed haloEdge = DilatedAlpha(input.texcoord, haloEdgeStep);
                fixed haloSoft = DilatedAlpha(input.texcoord, haloSoftStep);
                fixed haloCoverage = max(haloCore * 0.8, max(haloEdge * 0.55, haloSoft * 0.25));

                fixed mainAlpha = centerAlpha;
                fixed outlineAlpha = outlineCoverage * _OutlineColor.a;
                fixed haloAlpha = haloCoverage * _HaloColor.a;

                fixed mainRemain = 1 - mainAlpha;
                fixed outlineVisible = outlineAlpha * mainRemain;
                fixed haloVisible = haloAlpha * mainRemain * (1 - outlineAlpha);
                fixed layerAlpha = mainAlpha + outlineVisible + haloVisible;

                fixed3 mainRgb = sprite.rgb * input.color.rgb;
                fixed3 premultipliedRgb =
                    mainRgb * mainAlpha +
                    _OutlineColor.rgb * outlineVisible +
                    _HaloColor.rgb * haloVisible;
                fixed3 outputRgb = layerAlpha > 0.0001
                    ? premultipliedRgb / layerAlpha
                    : fixed3(0, 0, 0);
                fixed4 color = fixed4(outputRgb, layerAlpha * input.color.a);

                #if UNITY_UI_CLIP_RECT
                half2 clipMask = saturate((_ClipRect.zw - _ClipRect.xy - abs(input.mask.xy)) * input.mask.zw);
                color *= clipMask.x * clipMask.y;
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001);
                #endif

                return color;
            }
            ENDCG
        }
    }
}
