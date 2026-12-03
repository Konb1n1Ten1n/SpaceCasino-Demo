Shader "UI/SciFi_Crosshair_OuterOutline"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        
        [Header(Main Colors)]
        [HDR] _Color ("Main Color", Color) = (0.0, 1.0, 1.0, 1.0)
        [HDR] _OutlineColor ("Outline Color", Color) = (0.0, 0.0, 0.0, 1.0)

        [Header(Outline Settings)]
        _OutlineWidth ("Outline Width", Range(0.0, 0.05)) = 0.01
        _Softness ("Softness / Blur", Range(0.001, 0.05)) = 0.005

        [Header(Center Dot)]
        _DotSize ("Dot Size", Range(0.0, 0.1)) = 0.01
        
        [Header(Rotating Ring)]
        _RingRadius ("Ring Radius", Range(0.0, 0.5)) = 0.2
        _RingThickness ("Ring Thickness", Range(0.0, 0.05)) = 0.01
        _RingSegments ("Ring Segments", Float) = 4
        _RotationSpeed ("Rotation Speed", Float) = 2.0

        [Header(Tracking Brackets)]
        _BracketSize ("Bracket Size", Range(0.1, 0.5)) = 0.4
        _BracketThickness ("Bracket Thickness", Range(0.0, 0.05)) = 0.008
        _BracketLength ("Bracket Length", Range(0.0, 0.5)) = 0.1
        _BracketPulse ("Pulse Intensity", Range(0.0, 0.1)) = 0.01

        // UI Required
        [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
        [HideInInspector] _Stencil ("Stencil ID", Float) = 0
        [HideInInspector] _StencilOp ("Stencil Operation", Float) = 0
        [HideInInspector] _StencilWriteMask ("Stencil Write Mask", Float) = 255
        [HideInInspector] _StencilReadMask ("Stencil Read Mask", Float) = 255
        [HideInInspector] _ColorMask ("Color Mask", Float) = 15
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

        Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct Varyings {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            sampler2D _MainTex;
            float4 _Color, _OutlineColor;
            float _OutlineWidth, _Softness;
            float _DotSize, _RingRadius, _RingThickness, _RingSegments, _RotationSpeed;
            float _BracketSize, _BracketThickness, _BracketLength, _BracketPulse;

            Varyings vert(Attributes input) {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            float sdDot(float2 uv, float radius) {
                return length(uv) - radius;
            }

            float sdRing(float2 uv, float radius, float thickness, float segments, float speed) {
                float d = abs(length(uv) - radius) - thickness;
                float angle = atan2(uv.y, uv.x);
                float s = sin(segments * (angle + _Time.y * speed));
                return max(d, s);
            }

            float sdBrackets(float2 uv, float size, float thickness, float length_val) {
                float2 d = abs(uv) - size;
                float box = max(d.x, d.y);
                float line_d = abs(box) - thickness;
                float clip = min(abs(uv.x), abs(uv.y)) - (size - length_val);
                return max(line_d, clip);
            }

            float4 frag(Varyings input) : SV_Target {
                float2 uv = input.uv * 2.0 - 1.0;
                
                // 1. 各形状のSDF計算
                float d_dot = sdDot(uv, _DotSize);
                float d_ring = sdRing(uv, _RingRadius, _RingThickness, _RingSegments, _RotationSpeed);
                
                float p = (sin(_Time.y * 5.0) * 0.5 + 0.5) * _BracketPulse;
                float d_bracket = sdBrackets(uv, _BracketSize + p, _BracketThickness, _BracketLength);

                // 全形状の結合
                float dist = min(d_dot, min(d_ring, d_bracket));

                // --- 【修正】外側アウトラインの計算アルゴリズム ---
                // メイン形状（dist <= 0 で1.0、外側に向けて_Softness分だけ滑らかに減衰）
                float mainAlpha = 1.0 - smoothstep(0.0, _Softness, dist);
                
                // アウトラインを含めた全領域（外側の _OutlineWidth + _Softness まで拡張）
                float outlineFull = 1.0 - smoothstep(_OutlineWidth, _OutlineWidth + _Softness, dist);
                
                // 全領域からメイン形状を引くことで、完全に「外側のみ」のアウトラインを抽出
                float outlineOnly = saturate(outlineFull - mainAlpha);

                // 2. カラーとアルファの合成
                float4 tex = tex2D(_MainTex, input.uv);
                
                // メイン領域はMainColor、外側アウトライン領域はOutlineColorで塗り分け
                float4 finalRGB = lerp(_OutlineColor, _Color * input.color, mainAlpha);
                
                // 最終的な不透明度の決定
                float finalAlpha = saturate(mainAlpha + outlineOnly) * input.color.a * tex.a;

                return float4(finalRGB.rgb, finalAlpha);
            }
            ENDHLSL
        }
    }
}