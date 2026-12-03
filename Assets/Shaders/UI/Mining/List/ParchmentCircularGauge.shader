Shader "Custom/ParchmentCircularGauge"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint Color", Color) = (1,1,1,1)
        
        [Header(Gauge Settings)]
        // 1=空、0=満タン
        _FillAmount ("Gauge Fill (1=Empty, 0=Full)", Range(0, 1)) = 0.0
        
        [Header(Anime Cel Settings)]
        [HDR] _FillColor ("Base Color (中間色)", Color) = (0.8, 0.2, 0.2, 1.0)
        [HDR] _HighlightColor ("Highlight Color (ハイライト)", Color) = (1.0, 0.8, 0.8, 1.0)
        _CloudDensity ("Cloud Density (モヤの広がり)", Range(0, 2)) = 0.7
        _HighlightThreshold ("Highlight Threshold (ハイライトの狭さ)", Range(0.01, 1.0)) = 0.3
        // ★追加：中の液体の模様の細かさだけを独立して調整
        _FluidNoiseScale ("Fluid Noise Scale (液体の模様の細かさ)", Float) = 20.0 
        
        [Header(Style Settings)]
        _StoneColor ("Stone Base Color (石の色)", Color) = (0.25, 0.25, 0.25, 1.0)
        _ParchmentColor ("Parchment Color (羊皮紙の色)", Color) = (0.9, 0.82, 0.65, 1.0)
        // 名称変更：石や背景のノイズ
        _BaseNoiseScale ("Base Noise Scale (石・背景のノイズ)", Float) = 15.0 
        _RingThickness ("Ring Thickness (石枠の太さ)", Range(0.01, 0.3)) = 0.1
        _EdgeErosion ("Edge Erosion (風化・ヒビの強さ)", Range(0, 1)) = 0.5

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
            
            float _FillAmount;
            float4 _FillColor;
            float4 _HighlightColor;
            
            float _CloudDensity;
            float _HighlightThreshold;
            float _FluidNoiseScale; // 追加
            
            float4 _StoneColor;
            float4 _ParchmentColor;
            float _BaseNoiseScale; // 変更
            float _RingThickness;
            float _EdgeErosion;
            
            float4 _ClipRect;

            inline float UnityGet2DClipping (in float2 position, in float4 clipRect)
            {
                float2 inside = step(clipRect.xy, position) * step(position, clipRect.zw);
                return inside.x * inside.y;
            }

            float hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123); }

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
                float2x2 rot = float2x2(0.80, 0.60, -0.60, 0.80);
                for (int i = 0; i < 4; ++i) {
                    v += a * noise(p);
                    p = mul(rot, p) * 2.0 + float2(100.0, 100.0);
                    a *= 0.5;
                }
                return v;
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
                float2 centeredUv = input.uv - 0.5;
                float dist = length(centeredUv);

                // 石・背景用のノイズ
                float2 baseNoiseUV = input.uv * _BaseNoiseScale;
                float baseNoise = fbm(baseNoiseUV);

                // 液体用のノイズ
                float2 fluidNoiseUV = input.uv * _FluidNoiseScale;

                // --- 形状と枠の計算 ---
                float outerRadius = 0.48;
                float innerRadius = outerRadius - _RingThickness;
                
                float erosion = (baseNoise - 0.5) * _EdgeErosion * 0.1;
                dist += erosion;

                float aa = 0.01;
                float isOuterRing = smoothstep(outerRadius, outerRadius - aa, dist) * smoothstep(innerRadius - aa, innerRadius, dist);
                float isInnerCircle = smoothstep(innerRadius, innerRadius - aa, dist);

                // --- 質感（色）の計算 ---
                float3 stoneColor = _StoneColor.rgb * lerp(0.6, 1.2, fbm(baseNoiseUV * 2.0));
                float3 parchmentColor = _ParchmentColor.rgb * lerp(0.85, 1.1, fbm(baseNoiseUV * 0.5));

                // --- ゲージ充填の計算 ---
                float angle = atan2(centeredUv.x, centeredUv.y);
                if (angle < 0.0) angle += 6.2831853; 
                float normAngle = angle / 6.2831853;
                
                float targetFill = 1.0 - _FillAmount;
                
                float fillEdge = (fbm(fluidNoiseUV * 0.5 + _Time.y * 2.0) - 0.5) * 0.1;
                float isFilled = smoothstep(targetFill + 0.01, targetFill - 0.01, normAngle + fillEdge);
                
                isFilled = max(isFilled, step(_FillAmount, 0.001)); 
                isFilled *= step(_FillAmount, 0.999); 

                // --- アニメ調のモヤモヤ（独立した Fluid Noise Scale を使用） ---
                float flowNoise = fbm(fluidNoiseUV - float2(0.0, _Time.y * 2.0));
                float cloudNoise = fbm(fluidNoiseUV * 1.5 + float2(sin(_Time.y), cos(_Time.y)) * 0.5);
                float fluidPattern = lerp(flowNoise, cloudNoise, 0.4);

                float centerGradient = smoothstep(innerRadius, 0.0, dist);
                float cloudShape = fluidPattern * centerGradient * 2.0;

                float isMidTone = step(_CloudDensity, cloudShape);
                float isHighlight = step(_CloudDensity + _HighlightThreshold, cloudShape);

                float3 shadowColor = _FillColor.rgb * 0.35; 
                float3 midColor = _FillColor.rgb;           
                float3 highColor = _HighlightColor.rgb;     

                float3 fluidColor = lerp(shadowColor, midColor, isMidTone);
                fluidColor = lerp(fluidColor, highColor, isHighlight);

                // --- 最終合成 ---
                float3 finalColor = parchmentColor;
                finalColor = lerp(finalColor, fluidColor, isFilled * isInnerCircle * 0.95);
                finalColor = lerp(finalColor, stoneColor, isOuterRing);

                float finalAlpha = (isOuterRing + isInnerCircle);
                
                float4 texColor = tex2D(_MainTex, input.uv);
                finalColor *= input.color.rgb;
                finalAlpha *= input.color.a * texColor.a;

                clip(finalAlpha - 0.01);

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