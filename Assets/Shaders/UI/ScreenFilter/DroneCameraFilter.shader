Shader "UI/URP/SpaceCasino/DroneCameraFilter"
{
    // 常時画面にかけるドローンカメラ映像風フィルター用シェーダー。
    // フルスクリーンのオーバーレイUI（Image）に適用し、
    // ビネット・フィルムグレイン・走査線・信号バンド・コーナーマーカーを重ねて
    // 「ドローンのカメラ映像を見ている」雰囲気をほんのり作る。
    // 強度は各プロパティと Image の頂点カラー（アルファ）で調整できる。
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}

        [Header(Vignette)]
        _VignetteColor ("Vignette Color", Color) = (0.0, 0.01, 0.02, 1.0)
        _VignetteIntensity ("Vignette Intensity", Range(0.0, 1.0)) = 0.30
        _VignetteSmoothness ("Vignette Smoothness", Range(0.01, 1.0)) = 0.45
        _VignetteRoundness ("Vignette Roundness (High = Squarish)", Range(1.0, 8.0)) = 2.6

        [Header(Film Grain)]
        _GrainIntensity ("Grain Intensity", Range(0.0, 0.3)) = 0.05
        _GrainSize ("Grain Size (Pixels)", Float) = 2.0
        _GrainFps ("Grain FPS", Float) = 24.0

        [Header(Scanline)]
        _ScanlineIntensity ("Scanline Intensity", Range(0.0, 0.3)) = 0.035
        _ScanlineSpacing ("Scanline Spacing (Pixels)", Float) = 3.0
        _ScanlineDrift ("Scanline Drift Speed", Float) = 6.0

        [Header(Signal Band)]
        _BandIntensity ("Band Intensity", Range(0.0, 0.3)) = 0.03
        _BandWidth ("Band Width (0-1)", Range(0.01, 1.0)) = 0.16
        _BandSpeed ("Band Scroll Speed", Float) = 0.04

        [Header(Corner Marker)]
        _MarkerColor ("Marker Color", Color) = (0.55, 0.85, 1.0, 0.14)
        _MarkerInset ("Marker Inset (Pixels)", Float) = 26.0
        _MarkerLength ("Marker Length (Pixels)", Float) = 46.0
        _MarkerThickness ("Marker Thickness (Pixels)", Float) = 2.0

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
            "Queue"="Overlay"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "RenderPipeline"="UniversalPipeline"
            "PreviewType"="Plane"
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
            Name "URP_UI_DroneCameraFilter"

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

            half4 _VignetteColor;
            float _VignetteIntensity;
            float _VignetteSmoothness;
            float _VignetteRoundness;
            float _GrainIntensity;
            float _GrainSize;
            float _GrainFps;
            float _ScanlineIntensity;
            float _ScanlineSpacing;
            float _ScanlineDrift;
            float _BandIntensity;
            float _BandWidth;
            float _BandSpeed;
            half4 _MarkerColor;
            float _MarkerInset;
            float _MarkerLength;
            float _MarkerThickness;
            int _UiExclusionCount;
            float4 _UiExclusionRects[16];
            float _UiExclusionRadii[16];

            float hash21(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            // src を dst の上に通常アルファ合成で重ねる
            void BlendOver(inout half3 dstColor, inout float dstAlpha, half3 srcColor, float srcAlpha)
            {
                srcAlpha = saturate(srcAlpha);
                dstColor = lerp(dstColor, srcColor, srcAlpha);
                dstAlpha = dstAlpha + srcAlpha * (1.0 - dstAlpha);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                // フルスクリーンImage前提: UV(0-1) = 画面全体
                float2 screenPx = input.uv * _ScreenParams.xy;

                half3 col = half3(0.0, 0.0, 0.0);
                float alpha = 0.0;

                // 1. ビネット（丸みを持たせた矩形寄りの減光でレンズ枠っぽく）
                float2 v = abs(input.uv - 0.5) * 2.0;
                float vDist = pow(pow(v.x, _VignetteRoundness) + pow(v.y, _VignetteRoundness), 1.0 / _VignetteRoundness);
                float vig = smoothstep(1.0 - _VignetteSmoothness, 1.15, vDist) * _VignetteIntensity;
                BlendOver(col, alpha, _VignetteColor.rgb, vig);

                // 2. フィルムグレイン（フレームレートを落として量子化した輝度ノイズ）
                float grainTime = floor(_Time.y * max(_GrainFps, 1.0));
                float2 grainUV = floor(screenPx / max(_GrainSize, 1.0));
                float noise = hash21(grainUV + grainTime * 17.0) - 0.5;
                half3 grainColor = noise > 0.0 ? half3(1.0, 1.0, 1.0) : half3(0.0, 0.0, 0.0);
                BlendOver(col, alpha, grainColor, abs(noise) * 2.0 * _GrainIntensity);

                // 3. 走査線（うっすら流れる暗い横線）
                float scanWave = 0.5 + 0.5 * sin((screenPx.y + _Time.y * _ScanlineDrift) * 3.14159265 / max(_ScanlineSpacing, 1.0));
                BlendOver(col, alpha, half3(0.0, 0.0, 0.0), scanWave * _ScanlineIntensity);

                // 4. 信号バンド（センサー読み出し風にゆっくり流れる明るい帯）
                float bandPos = frac(input.uv.y + _Time.y * _BandSpeed);
                float bandDelta = (bandPos - 0.5) / max(_BandWidth, 0.01);
                float band = exp(-bandDelta * bandDelta) * _BandIntensity;
                BlendOver(col, alpha, half3(1.0, 1.0, 1.0), band);

                // 5. コーナーマーカー（四隅のL字ブラケット）
                float2 fromEdge = min(screenPx, _ScreenParams.xy - screenPx);
                float2 d = fromEdge - _MarkerInset;
                float armH = step(0.0, d.y) * step(d.y, _MarkerThickness) * step(0.0, d.x) * step(d.x, _MarkerLength);
                float armV = step(0.0, d.x) * step(d.x, _MarkerThickness) * step(0.0, d.y) * step(d.y, _MarkerLength);
                float marker = saturate(armH + armV) * _MarkerColor.a;
                BlendOver(col, alpha, _MarkerColor.rgb, marker);

                // Imageの頂点カラーで全体の色味・強度を調整できるようにする
                col *= input.color.rgb;
                float uiFilterVisibility = 1.0;
                [unroll]
                for (int i = 0; i < 16; i++)
                {
                    if (i >= _UiExclusionCount) break;
                    float4 exclusionRect = _UiExclusionRects[i];
                    float2 rectCenter = (exclusionRect.xy + exclusionRect.zw) * 0.5;
                    float2 rectHalfSize = max((exclusionRect.zw - exclusionRect.xy) * 0.5, 0.0);
                    float cornerRadius = clamp(_UiExclusionRadii[i], 0.0, min(rectHalfSize.x, rectHalfSize.y));
                    float2 roundedDistance = abs(screenPx - rectCenter) - (rectHalfSize - cornerRadius);
                    float signedDistance = length(max(roundedDistance, 0.0)) +
                        min(max(roundedDistance.x, roundedDistance.y), 0.0) - cornerRadius;
                    uiFilterVisibility *= smoothstep(-0.75, 0.75, signedDistance);
                }
                alpha *= input.color.a * uiFilterVisibility;

                return half4(col, alpha);
            }
        ENDHLSL
        }
    }
}
