Shader "UI/URP/SpaceCasino/SettingHighlight"
{
    // 設定画面のフォーカスハイライト（SettingRegionHighlight / SettingItemHighlight）用シェーダー。
    // ゲームパッド/キーボード操作時の選択位置を示すインジケータのため、
    // 半透明フィル＋ネオン縁＋内側グロー＋呼吸パルス＋横方向スイープで構成する。
    // ドロップダウン内では RectMask2D の子に複製されるため、_ClipRect 対応が必須。
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}

        [Header(Base Settings)]
        _BaseColor ("Fill Color", Color) = (0.10, 0.22, 0.45, 0.22)
        _EdgeColor ("Edge Color (Neon Blue)", Color) = (0.35, 0.75, 1.0, 0.9)
        _EdgeThickness ("Edge Thickness (Pixels)", Float) = 2.0
        _CornerCut ("Corner Cut Size (Pixels)", Float) = 8.0

        [Header(Inner Glow)]
        _GlowWidth ("Inner Glow Width (Pixels)", Float) = 14.0
        _GlowIntensity ("Inner Glow Intensity", Range(0.0, 1.0)) = 0.35

        [Header(Left Accent Bar)]
        _LeftAccentWidth ("Left Accent Width (Pixels, 0 = Off)", Float) = 0.0

        [Header(Pulse)]
        _PulseSpeed ("Pulse Speed", Float) = 2.2
        _PulseAmount ("Pulse Amount", Range(0.0, 1.0)) = 0.18

        [Header(Light Sweep)]
        _SweepInterval ("Sweep Interval (Seconds)", Float) = 3.5
        _SweepWidth ("Sweep Width (0-1)", Range(0.01, 1.0)) = 0.25
        _SweepIntensity ("Sweep Intensity", Range(0.0, 1.0)) = 0.10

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
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "URP_UI_SettingHighlight"

        HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #pragma shader_feature_local _ UNITY_UI_ALPHACLIP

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
            float _GlowWidth;
            float _GlowIntensity;
            float _LeftAccentWidth;
            float _PulseSpeed;
            float _PulseAmount;
            float _SweepInterval;
            float _SweepWidth;
            float _SweepIntensity;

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
                // UIサイズの自動計算（ピクセル化）。DOTweenでサイズが変わっても縁の太さを一定に保つ
                float W = length(float2(ddx(input.worldPosition.x), ddy(input.worldPosition.x))) / (length(float2(ddx(input.uv.x), ddy(input.uv.x))) + 1e-6);
                float H = length(float2(ddx(input.worldPosition.y), ddy(input.worldPosition.y))) / (length(float2(ddx(input.uv.y), ddy(input.uv.y))) + 1e-6);

                float2 pixelUV = input.uv * float2(W, H);

                // 1. 多角形マスク（45°コーナーカット）
                float invSqrt2 = 0.70710678;
                float cut1 = (pixelUV.x + pixelUV.y - _CornerCut) * invSqrt2;
                float cut2 = ((W - pixelUV.x) + pixelUV.y - _CornerCut) * invSqrt2;
                float cut3 = (pixelUV.x + (H - pixelUV.y) - _CornerCut) * invSqrt2;
                float cut4 = ((W - pixelUV.x) + (H - pixelUV.y) - _CornerCut) * invSqrt2;

                float dist = min(min(cut1, cut2), min(cut3, cut4));
                dist = min(dist, min(pixelUV.x, W - pixelUV.x));
                dist = min(dist, min(pixelUV.y, H - pixelUV.y));

                float alphaMask = smoothstep(0.0, 1.5, dist);

                // 2. 縁取り（アウトライン）
                float edgeMask = smoothstep(_EdgeThickness, _EdgeThickness - 1.5, dist) * alphaMask;

                // 3. 内側グロー（縁から内側へ減衰する光）
                float glow = saturate(1.0 - dist / max(_GlowWidth, 1.0)) * _GlowIntensity;

                // 4. 左アクセントバー（0で無効）
                float accent = _LeftAccentWidth > 0.0 ? step(pixelUV.x, _LeftAccentWidth) : 0.0;

                // 5. 呼吸パルス
                float pulse = 1.0 - _PulseAmount * 0.5 + _PulseAmount * 0.5 * sin(_Time.y * _PulseSpeed);

                // 6. 横方向ライトスイープ
                float sx = pixelUV.x / max(W, 1.0);
                float sweepT = frac(_Time.y / max(_SweepInterval, 0.1)) * 1.6 - 0.3;
                float sweepDelta = (sx - sweepT) / max(_SweepWidth, 0.01);
                float sweep = exp(-sweepDelta * sweepDelta) * _SweepIntensity;

                // 7. カラーの合成
                half4 finalColor = _BaseColor;
                finalColor.rgb += _EdgeColor.rgb * (glow + sweep) * pulse;
                finalColor.a = saturate(finalColor.a + (glow * 0.5 + sweep * 0.4) * pulse);

                // 縁と左アクセントの色・不透明度を上書き
                float edgeOrAccent = max(edgeMask, accent * alphaMask);
                finalColor.rgb = lerp(finalColor.rgb, _EdgeColor.rgb * pulse, edgeOrAccent);
                finalColor.a = lerp(finalColor.a, _EdgeColor.a * pulse, edgeOrAccent);

                // Imageコンポーネントの頂点カラーを反映し、形状マスクを適用
                finalColor.rgb *= input.color.rgb;
                finalColor.a *= alphaMask * input.color.a;

                #ifdef UNITY_UI_ALPHACLIP
                clip(finalColor.a - 0.001);
                #endif

                // URP UIマスク対応（RectMask2D。ドロップダウン内複製で必須）
                float2 clipInside = step(_ClipRect.xy, input.worldPosition.xy) * step(input.worldPosition.xy, _ClipRect.zw);
                finalColor.a *= clipInside.x * clipInside.y;

                return finalColor;
            }
        ENDHLSL
        }
    }
}
