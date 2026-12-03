Shader "UI/RoundedOutlineSDF_NoScript"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        _Radius ("Radius (Screen Pixels)", Float) = 20
        _BorderWidth ("Border Width (Screen Pixels)", Float) = 5
        _BorderColor ("Border Color", Color) = (0,0,0,1)

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_CLIP_RECT)] _UseUIClipRect ("Use UI Clip Rect", Float) = 0
        
        // RectMask2DのSoftness用プロパティ (UIシステムから自動的に値が注入されます)
        [HideInInspector] _UIMaskSoftnessX ("UI Mask Softness X", Float) = 0
        [HideInInspector] _UIMaskSoftnessY ("UI Mask Softness Y", Float) = 0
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

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local_fragment UNITY_UI_CLIP_RECT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex        : SV_POSITION;
                half4 color          : COLOR;
                float2 texcoord      : TEXCOORD0;
                float4 worldPosition : TEXCOORD1; 
            };

            sampler2D _MainTex;
            float4 _Color;

            float _Radius;
            float _BorderWidth;
            float4 _BorderColor;

            // RectMask2D用の矩形情報とSoftnessパラメータ
            float4 _ClipRect;
            float _UIMaskSoftnessX;
            float _UIMaskSoftnessY;

            // ★ 境界のフェード(Softness)を考慮したカスタムクリッピング関数
            inline float UnityGet2DClippingSoft (in float2 position, in float4 clipRect)
            {
                // ゼロ除算を防ぐために最小値(1e-5)を設定
                float2 softness = max(float2(_UIMaskSoftnessX, _UIMaskSoftnessY), 1e-5);
                
                // 矩形の各辺からの距離を計算し、Softnessの幅で 0.0〜1.0 にフェードさせる
                float2 minFade = saturate((position - clipRect.xy) / softness);
                float2 maxFade = saturate((clipRect.zw - position) / softness);
                
                return minFade.x * minFade.y * maxFade.x * maxFade.y;
            }

            v2f vert(appdata_t v)
            {
                v2f OUT;
                OUT.vertex = TransformObjectToHClip(v.vertex.xyz);
                OUT.texcoord = v.texcoord;
                OUT.color = v.color * _Color;
                OUT.worldPosition = v.vertex; 
                return OUT;
            }

            float sdRoundedBox(float2 p, float2 b, float r)
            {
                float2 q = abs(p) - b + float2(r, r);
                return min(max(q.x, q.y), 0.0) + length(max(q, 0.0)) - r;
            }

            half4 frag(v2f IN) : SV_Target
            {
                float dux = ddx(IN.texcoord.x);
                float duy = ddy(IN.texcoord.x);
                float dvx = ddx(IN.texcoord.y);
                float dvy = ddy(IN.texcoord.y);

                float width = 1.0 / max(length(float2(dux, duy)), 1e-5);
                float height = 1.0 / max(length(float2(dvx, dvy)), 1e-5);
                float2 size = float2(width, height);

                float2 halfSize = size * 0.5;
                float2 p = (IN.texcoord - 0.5) * size;

                float maxRadius = min(halfSize.x, halfSize.y);
                float r = min(_Radius, maxRadius);

                float dist = sdRoundedBox(p, halfSize, r);
                float outerMask = smoothstep(0.5, -0.5, dist);
                
                float innerDist = dist + _BorderWidth;
                float innerMask = smoothstep(0.5, -0.5, innerDist);

                float isBorder = outerMask - innerMask;

                half4 texColor = tex2D(_MainTex, IN.texcoord) * IN.color;
                half4 finalColor = lerp(texColor, _BorderColor, isBorder);
                
                finalColor.a *= outerMask;

                #ifdef UNITY_UI_CLIP_RECT
                // 新しく作成したソフトクリッピング関数を適用
                finalColor.a *= UnityGet2DClippingSoft(IN.worldPosition.xy, _ClipRect);
                #endif

                clip(finalColor.a - 0.001);

                return finalColor;
            }
            ENDHLSL
        }
    }
}