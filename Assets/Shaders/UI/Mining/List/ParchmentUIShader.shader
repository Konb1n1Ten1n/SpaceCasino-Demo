Shader "Custom/ParchmentUIShader"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint Color", Color) = (1,1,1,1)
        
        [Header(Parchment Settings)]
        _BaseYellowish ("Base Yellowish", Range(0, 1)) = 0.6
        _GrainIntensity ("Grain Noise", Range(0, 1)) = 0.3
        _BurnWidth ("Edge Burn Width", Float) = 25.0
        _Distortion ("Edge Distortion", Range(0, 50)) = 15.0
        _AlphaClip ("Alpha Clip", Range(0, 1)) = 0.1

        [Header(Hologram And Chromatic Aberration)]
        _AberrationStrength ("Aberration Strength", Range(0, 10)) = 3.0
        _AberrationSpeed ("Aberration Speed", Range(0, 20)) = 10.0

        [Header(Space Glitch Settings)]
        _GlitchInterval ("Glitch Interval (バグる間隔 秒)", Range(0.1, 10)) = 3.0
        _GlitchAmount ("Glitch Amount (ズレ幅 px)", Range(0, 50)) = 15.0
        _GlitchBands ("Glitch Bands (分割の細かさ)", Float) = 25.0

        [Header(UI System Required)]
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_CLIP_RECT)] _UseUIClipRect ("Use UI Clip Rect", Float) = 0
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
            #pragma target 3.0

            #pragma shader_feature_local_fragment UNITY_UI_CLIP_RECT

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
                float4 color        : COLOR;
                float2 uv           : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
            };

            sampler2D _MainTex;
            float4 _Color;
            float _BaseYellowish;
            float _GrainIntensity;
            float _BurnWidth;
            float _Distortion;
            float _AlphaClip;
            
            float _AberrationStrength;
            float _AberrationSpeed;

            // 追加したプロパティ
            float _GlitchInterval;
            float _GlitchAmount;
            float _GlitchBands;

            float4 _ClipRect;

            inline float UnityGet2DClipping (in float2 position, in float4 clipRect)
            {
                float2 inside = step(clipRect.xy, position) * step(position, clipRect.zw);
                return inside.x * inside.y;
            }

            float hash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123);
            }

            float noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(hash(i + float2(0.0,0.0)), hash(i + float2(1.0,0.0)), u.x),
                            lerp(hash(i + float2(0.0,1.0)), hash(i + float2(1.0,1.0)), u.x), u.y);
            }

            float fbm(float2 p)
            {
                float v = 0.0;
                float a = 0.5;
                float2 shift = float2(100.0, 100.0);
                float2x2 rot = float2x2(0.80, 0.60, -0.60, 0.80);
                for (int i = 0; i < 4; ++i) {
                    v += a * noise(p);
                    p = mul(rot, p) * 2.0 + shift;
                    a *= 0.5;
                }
                return v;
            }

            float4 CalculateParchmentColor(float2 uv, float2 uiPixelSize, float colorShiftOffset)
            {
                float2 pixelPos = (uv + colorShiftOffset / uiPixelSize) * uiPixelSize;

                float bgNoise = fbm(pixelPos * 0.008);
                float3 basePaperColor = lerp(float3(0.96, 0.89, 0.76), float3(0.80, 0.68, 0.50), bgNoise * _BaseYellowish);
                float grainNoise = fbm(pixelPos * 0.25);
                basePaperColor -= grainNoise * _GrainIntensity * 0.18;

                float edgeNoise = fbm(pixelPos * 0.04) * _Distortion;
                float2 edgeDist = min(uv, 1.0 - uv) * uiPixelSize;
                float minEdgeDist = min(edgeDist.x, edgeDist.y) - edgeNoise;
                
                float burnFactor = smoothstep(_BurnWidth, 0.0, minEdgeDist);
                float3 burnColor = float3(0.16, 0.10, 0.06); 
                
                float3 finalColor = lerp(basePaperColor, burnColor, burnFactor * 0.95);
                float alphaFactor = smoothstep(0.0, max(1.0, _BurnWidth * 0.4), minEdgeDist + edgeNoise * 0.3);
                
                return float4(finalColor, alphaFactor);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.color = input.color * _Color;
                output.worldPosition = input.positionOS;
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                // UIサイズの計算 (ddx/ddyを使用するため、UVを操作する前に計算する)
                float lenUvX = length(float2(ddx(input.uv.x), ddy(input.uv.x)));
                float lenUvY = length(float2(ddx(input.uv.y), ddy(input.uv.y)));
                float lenPosX = length(float2(ddx(input.worldPosition.x), ddy(input.worldPosition.x)));
                float lenPosY = length(float2(ddx(input.worldPosition.y), ddy(input.worldPosition.y)));
                
                float2 uiPixelSize = float2(
                    lenUvX > 1e-5 ? (lenPosX / lenUvX) : 100.0,
                    lenUvY > 1e-5 ? (lenPosY / lenUvY) : 100.0
                );

                // ==========================================
                // 【追加】空間の断続的なグリッチ（座標ズレ）
                // ==========================================
                // 一定間隔ごとに一瞬だけバグるタイミングを作る
                float glitchCycle = frac(_Time.y / max(_GlitchInterval, 0.001));
                float timeSeed = floor(_Time.y / max(_GlitchInterval, 0.001)); 
                
                // 周期の最初のわずかな時間（約5%）だけ 1 になるトリガー
                float isGlitching = step(glitchCycle, 0.05);

                // Y座標を細かい帯（バンド）に分割してハッシュ値を取る
                float bandId = floor(input.uv.y * _GlitchBands);
                float bandHash = hash(float2(bandId, timeSeed));
                
                // すべての帯がズレるのではなく、一部の帯だけズラす（例えばハッシュ値が0.6以上の帯だけ）
                float applyBandGlitch = step(0.6, bandHash) * isGlitching;
                
                // ズレの方向と強さをランダムに決定 (-1.0 ～ 1.0)
                float shiftDir = hash(float2(bandId, timeSeed + 1.0)) * 2.0 - 1.0;
                
                // X座標に対してピクセル単位でズレを適用する
                float uvShiftX = shiftDir * _GlitchAmount * applyBandGlitch / max(uiPixelSize.x, 1.0);
                input.uv.x += uvShiftX;
                // ==========================================

                // --- 色収差（RGBズレ）の計算 ---
                float timeNoise = noise(float2(_Time.y * _AberrationSpeed, 0.0));
                
                float edgeNoiseForShift = fbm(input.uv * uiPixelSize * 0.04) * _Distortion;
                float minEdgeDistForShift = min(min(input.uv.x, 1.0 - input.uv.x), min(input.uv.y, 1.0 - input.uv.y)) * min(uiPixelSize.x, uiPixelSize.y) - edgeNoiseForShift;
                float edgeIntensity = smoothstep(50.0, 0.0, minEdgeDistForShift);
                
                float shiftAmount = _AberrationStrength * timeNoise * (0.2 + 0.8 * edgeIntensity);
                
                // ズレた後のUVを使ってRGBをそれぞれ計算
                float4 rChannel = CalculateParchmentColor(input.uv, uiPixelSize, float2(shiftAmount, 0));
                float4 gChannel = CalculateParchmentColor(input.uv, uiPixelSize, float2(0, 0));
                float4 bChannel = CalculateParchmentColor(input.uv, uiPixelSize, float2(-shiftAmount, 0));

                float3 finalColor = float3(rChannel.r, gChannel.g, bChannel.b);
                float finalAlpha = (rChannel.a + gChannel.a + bChannel.a) / 3.0;
                finalAlpha *= input.color.a;

                float4 texColor = tex2D(_MainTex, input.uv);
                finalColor *= texColor.rgb * input.color.rgb;
                finalAlpha *= texColor.a;

                clip(finalAlpha - _AlphaClip);

                // RectMask2D 用の切り抜き処理 (世界座標を使うので、グリッチで枠外にはみ出ても綺麗にマスクされるわ)
                #ifdef UNITY_UI_CLIP_RECT
                finalAlpha *= UnityGet2DClipping(input.worldPosition.xy, _ClipRect);
                #endif

                return float4(finalColor, finalAlpha);
            }
            ENDHLSL
        }
    }
    FallBack "UI/Default"
}