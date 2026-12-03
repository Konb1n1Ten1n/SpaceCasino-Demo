Shader "UI/SciFi_Dialog_Harmony_GridFade"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        [HideInInspector] _Size ("Size", Vector) = (100, 100, 0, 0)
        
        [Header(Harmonic Colors)]
        [HDR] _BaseColor ("Panel Background", Color) = (0.03, 0.08, 0.12, 0.85)
        [HDR] _FrameColor ("Primary Neon", Color) = (0.0, 0.8, 1.0, 1.0)
        
        [Header(Corner Cuts (Pixels))]
        _CutTR ("Top Right", Range(0.0, 150.0)) = 40.0
        _CutBR ("Bottom Right", Range(0.0, 150.0)) = 0.0
        _CutBL ("Bottom Left", Range(0.0, 150.0)) = 0.0
        _CutTL ("Top Left", Range(0.0, 150.0)) = 0.0
        
        [Header(Clean Geometry)]
        _OuterFrameThickness ("Outer Frame Thickness", Range(0.5, 10.0)) = 1.5
        _InnerFrameThickness ("Inner Frame Thickness", Range(0.5, 10.0)) = 1.0
        _InnerPadding ("Inner Padding (Gap Distance)", Range(0.0, 30.0)) = 8.0
        
        [Header(Digital Grid Scan)]
        _GridScale ("Grid Size (Pixels)", Range(10.0, 100.0)) = 30.0
        _GridThickness ("Grid Line Thickness", Range(0.1, 5.0)) = 1.0
        _GridBaseOpacity ("Grid Base Opacity", Range(0.0, 0.5)) = 0.05
        _GridSweepSpeed ("Grid Scan Speed", Range(0.0, 5.0)) = 2.0
        _GridFadeMargin ("Grid Edge Fade (Pixels)", Range(0.0, 200.0)) = 50.0 // ★追加：エッジからのフェード距離
        
        [Header(Elegant Animation)]
        _PulseSpeed ("Breathing Speed", Range(0.0, 5.0)) = 2.0

        // UI Required
        [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
        [HideInInspector] _Stencil ("Stencil", Float) = 0
        [HideInInspector] _StencilOp ("Stencil Operation", Float) = 0
        [HideInInspector] _StencilWriteMask ("Stencil Write Mask", Float) = 255
        [HideInInspector] _StencilReadMask ("Stencil Read Mask", Float) = 255
        [HideInInspector] _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };

            float4 _Size, _BaseColor, _FrameColor;
            float _CutTR, _CutBR, _CutBL, _CutTL;
            float _OuterFrameThickness, _InnerFrameThickness, _InnerPadding;
            float _PulseSpeed;
            float _GridScale, _GridThickness, _GridBaseOpacity, _GridSweepSpeed, _GridFadeMargin;

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            float sdChamferBoxOmni(float2 p, float2 b, float4 cuts)
            {
                float2 d = abs(p) - b;
                float box = length(max(d, 0.0)) + min(max(d.x, d.y), 0.0);

                float cutTR = (( p.x + p.y) - (b.x + b.y - cuts.x)) * 0.707106;
                float cutBR = (( p.x - p.y) - (b.x + b.y - cuts.y)) * 0.707106;
                float cutBL = ((-p.x - p.y) - (b.x + b.y - cuts.z)) * 0.707106;
                float cutTL = ((-p.x + p.y) - (b.x + b.y - cuts.w)) * 0.707106;

                float allCuts = max(max(cutTR, cutBR), max(cutBL, cutTL));
                return max(box, allCuts);
            }

            float4 frag(Varyings input) : SV_Target
            {
                float2 dynamicSize = _Size.xy;
                if (dynamicSize.x <= 0.01) dynamicSize = float2(100, 100);

                float2 pixelUV = input.uv * dynamicSize;
                float2 center = dynamicSize * 0.5;
                float2 p = pixelUV - center;
                
                float4 cuts = float4(_CutTR, _CutBR, _CutBL, _CutTL);
                
                // --- 1. ベースパネル ---
                float dist = sdChamferBoxOmni(p, center, cuts);
                float insideMask = 1.0 - smoothstep(0.0, 1.0, dist);
                if (dist > 2.0) discard; 

                float vignette = 1.0 - length(input.uv - 0.5) * 0.8;
                float4 panelColor = _BaseColor * vignette;

                // --- 2. デジタル罫線（グリッド）とフェード ---
                float distX = min(abs(fmod(p.x, _GridScale)), _GridScale - abs(fmod(p.x, _GridScale)));
                float distY = min(abs(fmod(p.y, _GridScale)), _GridScale - abs(fmod(p.y, _GridScale)));
                
                float gridLine = 1.0 - smoothstep(0.0, 1.0, min(distX, distY) - _GridThickness * 0.5);
                float gridNode = (1.0 - smoothstep(0.0, 1.0, distX - _GridThickness * 1.5)) * (1.0 - smoothstep(0.0, 1.0, distY - _GridThickness * 1.5));

                float sweepPhase = input.uv.y * 3.0 + _Time.y * _GridSweepSpeed;
                float scanPulse = pow(sin(sweepPhase) * 0.5 + 0.5, 8.0);

                // ★ エッジからの距離でフェードアウト用マスクを生成
                // dist はパネル内側に入るとマイナスの値になります。
                // -dist を計算することで「縁から何ピクセル内側か」が分かります。
                float edgeFadeMask = smoothstep(0.0, _GridFadeMargin, -dist);

                // フェードマスクを掛け合わせて罫線の透明度を制御
                float gridGlow = (_GridBaseOpacity + (scanPulse * 1.2) + (gridNode * scanPulse * 2.0)) * edgeFadeMask;

                // --- 3. アウターフレーム ---
                float outerFrame = 1.0 - smoothstep(0.0, 1.0, abs(dist) - _OuterFrameThickness * 0.5);

                // --- 4. インナーフレーム ---
                float4 innerCuts = max(0.0, cuts - _InnerPadding * 0.5858);
                float innerDist = sdChamferBoxOmni(p, center - float2(_InnerPadding, _InnerPadding), innerCuts);
                float innerFrame = 1.0 - smoothstep(0.0, 1.0, abs(innerDist) - _InnerFrameThickness * 0.5);
                float cleanDash = step(0.1, sin((p.x - p.y) * 0.02)); 
                innerFrame *= cleanDash * 0.4;

                // --- 5. フレームのブリージングアニメーション ---
                float breath = (sin(_Time.y * _PulseSpeed) * 0.5 + 0.5);
                float pulseMultiplier = lerp(0.6, 1.0, breath);

                // --- 6. 最終合成 ---
                float3 baseAndGrid = panelColor.rgb + (_FrameColor.rgb * gridLine * gridGlow);
                baseAndGrid *= insideMask; 

                float combinedFrames = max(outerFrame, innerFrame);
                float3 frameColor = _FrameColor.rgb * pulseMultiplier;

                float3 finalRGB = lerp(baseAndGrid, frameColor, combinedFrames);
                float finalAlpha = max(insideMask * _BaseColor.a, combinedFrames) * input.color.a;

                return float4(finalRGB, finalAlpha);
            }
            ENDHLSL
        }
    }
}