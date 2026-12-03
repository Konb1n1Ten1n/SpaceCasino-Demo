Shader "UI/URP/SpaceCasino/MenuSandstormNoise"
{
    // GameMenuGroup/BackgroundNoise 専用のシェーダー。
    // 背景テクスチャは使わず、手続き型ハッシュノイズで
    // 「TVの砂嵐（スノーノイズ）」をフルスクリーンに描く。
    // ノイズは _Time で駆動するため Update() もスクリプトも不要。
    // ちらつきは _NoiseFps でフレームレートを量子化し、レトロにカクカクさせる。
    // 色味は _AmberMix で モノクロ(0)〜アンバー(1) を混ぜられる。
    // 濃さ（不透明度）は _Intensity で調整する。
    Properties
    {
        // RawImage が要求するテクスチャスロット。実際の描画には使わない。
        [PerRendererData] _MainTex ("Sprite Texture (unused)", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)

        [Header(Sandstorm)]
        _AmberColor ("Amber Color", Color) = (1.0, 0.706, 0.369, 1.0)
        _AmberMix ("Amber Mix (0=Mono, 1=Amber)", Range(0.0, 1.0)) = 0.5
        _Intensity ("Intensity (Opacity)", Range(0.0, 1.0)) = 0.55
        _NoiseScale ("Noise Block Size (Pixels)", Float) = 2.5
        _NoiseFps ("Noise FPS (Quantize)", Float) = 15.0
        _Contrast ("Grain Contrast", Range(0.5, 3.0)) = 1.35

        // UI Mask / Stencil Settings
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
            Name "URP_UI_MenuSandstormNoise"

        HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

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
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;

            half4 _Color;
            half4 _AmberColor;
            float _AmberMix;
            float _Intensity;
            float _NoiseScale;
            float _NoiseFps;
            float _Contrast;

            float hash21(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.color = input.color * _Color;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                // ピクセルブロック単位のハッシュ。フレームは _NoiseFps で量子化して
                // カクカクした「本物のTV砂嵐」らしいランダムちらつきにする。
                float2 screenPx = input.positionCS.xy;
                float2 blockUV  = floor(screenPx / max(_NoiseScale, 1.0));
                float  frameId  = floor(_Time.y * max(_NoiseFps, 1.0));
                float  n        = hash21(blockUV + frameId * 17.0); // 0..1

                // コントラストを 0.5 中心に持ち上げて白黒メリハリを付ける
                float grain = saturate((n - 0.5) * _Contrast + 0.5);

                // アンバー着色：最大チャンネル基準で正規化した色相へ _AmberMix で寄せる
                float amberMax = max(max(_AmberColor.r, _AmberColor.g), max(_AmberColor.b, 1e-4));
                half3 amberNorm = _AmberColor.rgb / amberMax;
                half3 tint = lerp(half3(1.0, 1.0, 1.0), amberNorm, saturate(_AmberMix));

                // ノイズ輝度を色に載せる（明るいスペック＝tint色、暗いスペック＝黒）
                half3 rgb = tint * grain;

                // カバレッジは一定（_Intensity）。頂点カラー/Tint のアルファも尊重する。
                float a = _Intensity * input.color.a;

                return half4(rgb, a);
            }
        ENDHLSL
        }
    }

    Fallback "UI/Default"
}
