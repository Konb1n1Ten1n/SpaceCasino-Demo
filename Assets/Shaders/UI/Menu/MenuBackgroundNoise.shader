Shader "UI/URP/SpaceCasino/MenuBackgroundNoise"
{
    // メニュー背景（GameMenuGroup/BlurBack）用のシェーダー。
    // 用意した背景スプライト（_MainTex）をそのまま表示しつつ、
    // TVスタティック風の砂嵐グレインをオーバーレイ合成で重ねて
    // 「電子的なノイズが乗ったモニタ」の雰囲気を作る。
    // グレインは _Time で駆動するため Update() は不要。
    // 色味は _GrainColor（既定=UIアンバー #FFB45E）で着色でき、
    // アルファで「モノクロ寄り〜アンバー寄り」を調整できる。
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)

        [Header(Blur)]
        _BlurRadius ("Blur Radius (Texels)", Range(0.0, 40.0)) = 8.0

        [Header(Grain)]
        _GrainColor ("Grain Color (a = Amber Tint Mix)", Color) = (1.0, 0.706, 0.369, 0.85)
        _GrainIntensity ("Grain Intensity", Range(0.0, 1.0)) = 0.22
        _GrainSize ("Grain Size (Pixels)", Float) = 2.0
        _GrainFps ("Grain FPS", Float) = 18.0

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
            Name "URP_UI_MenuBackgroundNoise"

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
            float4 _MainTex_TexelSize;

            half4 _Color;
            float _BlurRadius;
            half4 _GrainColor;
            float _GrainIntensity;
            float _GrainSize;
            float _GrainFps;

            float hash21(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            // オーバーレイ合成（Photoshop の Overlay と同式）。
            // L = 0.5 で base 不変、L の上下でコントラストを保ったまま明暗する。
            half3 OverlayBlend(half3 base, half3 layer)
            {
                half3 lo = 2.0 * base * layer;
                half3 hi = 1.0 - 2.0 * (1.0 - base) * (1.0 - layer);
                return lerp(lo, hi, step(0.5, base));
            }

            // 背景スプライトをリング状ガウスでぼかしてサンプルする。
            // 中心 + 内リング6 + 外リング6 の 13 タップ。少タップで中程度の
            // ぼかしを滑らかに出せ、_BlurRadius を上げるとすりガラス風まで広がる。
            // _BlurRadius=0 のときはぼかし無効（元のシャープ表示）。
            half4 SampleBlurred(float2 uv)
            {
                half4 result = tex2D(_MainTex, uv);

                if (_BlurRadius >= 0.01)
                {
                    // ソース解像度基準（テクセル）でオフセット量を決める
                    float2 s  = _MainTex_TexelSize.xy * _BlurRadius; // 外リング用
                    float2 si = s * 0.55;                            // 内リング用

                    // 中心 0.20 + 内リング 6*0.10 + 外リング 6*0.033… = 1.0
                    half4 sum = result * 0.20;

                    // 内リング（半径 0.55, 60度刻み）
                    sum += tex2D(_MainTex, uv + float2( 1.0,        0.0)       * si) * 0.10;
                    sum += tex2D(_MainTex, uv + float2( 0.5,        0.8660254) * si) * 0.10;
                    sum += tex2D(_MainTex, uv + float2(-0.5,        0.8660254) * si) * 0.10;
                    sum += tex2D(_MainTex, uv + float2(-1.0,        0.0)       * si) * 0.10;
                    sum += tex2D(_MainTex, uv + float2(-0.5,       -0.8660254) * si) * 0.10;
                    sum += tex2D(_MainTex, uv + float2( 0.5,       -0.8660254) * si) * 0.10;

                    // 外リング（半径 1.0, 30度オフセットして角度カバレッジを稼ぐ）
                    sum += tex2D(_MainTex, uv + float2( 0.8660254,  0.5)       * s) * 0.03333333;
                    sum += tex2D(_MainTex, uv + float2( 0.0,        1.0)       * s) * 0.03333333;
                    sum += tex2D(_MainTex, uv + float2(-0.8660254,  0.5)       * s) * 0.03333333;
                    sum += tex2D(_MainTex, uv + float2(-0.8660254, -0.5)       * s) * 0.03333333;
                    sum += tex2D(_MainTex, uv + float2( 0.0,       -1.0)       * s) * 0.03333333;
                    sum += tex2D(_MainTex, uv + float2( 0.8660254, -0.5)       * s) * 0.03333333;

                    result = sum;
                }

                return result;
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
                // 背景スプライト（ぼかし済み・頂点カラー・Tint 込み）
                half4 tex = SampleBlurred(input.uv);
                half4 baseCol = tex * input.color;

                // 砂嵐グレイン：フレームレートを量子化し、ピクセルブロック単位でハッシュ
                float2 screenPx = input.positionCS.xy;
                float2 grainUV = floor(screenPx / max(_GrainSize, 1.0));
                float grainTime = floor(_Time.y * max(_GrainFps, 1.0));
                float n = hash21(grainUV + grainTime * 17.0);      // 0..1
                float grainSigned = n * 2.0 - 1.0;                  // -1..1

                // アンバー着色：色を最大チャンネル基準に正規化し、alpha で
                // モノクロ(gray)⇔アンバーの寄せ具合を混ぜる
                float amberMax = max(max(_GrainColor.r, _GrainColor.g), max(_GrainColor.b, 1e-4));
                half3 amberNorm = _GrainColor.rgb / amberMax;
                half3 tint = lerp(half3(1.0, 1.0, 1.0), amberNorm, saturate(_GrainColor.a));

                // オーバーレイ用レイヤー色（0.5 中心からグレイン分だけ着色して振らす）
                half3 layer = 0.5 + grainSigned * 0.5 * _GrainIntensity * tint;
                half3 outRgb = OverlayBlend(baseCol.rgb, saturate(layer));

                // アルファは背景スプライトのまま（透明部にはノイズを出さない）
                return half4(outRgb, baseCol.a);
            }
        ENDHLSL
        }
    }

    Fallback "UI/Default"
}
