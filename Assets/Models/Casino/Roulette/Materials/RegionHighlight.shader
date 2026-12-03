Shader "Custom/RegionHighlight"
{
    Properties
    {
        [MainColor] _BaseColor("Fill Color", Color) = (0.18, 0.34, 0.42, 0.11)
        _LineColor("Line Color", Color) = (0.52, 0.78, 0.86, 0.42)
        _BorderColor("Border Color", Color) = (0.72, 0.90, 0.92, 0.62)

        _OverallAlpha("Overall Alpha", Range(0.0, 1.0)) = 0.72
        _BorderThickness("Border Thickness", Range(0.005, 0.2)) = 0.055
        _EdgeSoftness("Edge Softness", Range(0.001, 0.2)) = 0.04
        _LineTiling("Line Tiling", Float) = 3.0
        _LineThickness("Line Thickness", Range(0.002, 0.08)) = 0.012
        _BreathSpeed("Breath Speed", Range(0.0, 8.0)) = 1.2
        _BreathStrength("Breath Strength", Range(0.0, 0.5)) = 0.12
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+40"
            "IgnoreProjector" = "True"
        }

        LOD 100
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest LEqual
        Cull Off

        Pass
        {
            Name "RegionHighlight"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _LineColor;
                half4 _BorderColor;
                float _OverallAlpha;
                float _BorderThickness;
                float _EdgeSoftness;
                float _LineTiling;
                float _LineThickness;
                float _BreathSpeed;
                float _BreathStrength;
            CBUFFER_END

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionHCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 uv = saturate(input.uv);
                
                // オブジェクトのスケールを自動取得（QuadとPlaneの両方に対応）
                float scaleX = length(float3(UNITY_MATRIX_M[0][0], UNITY_MATRIX_M[1][0], UNITY_MATRIX_M[2][0]));
                float scaleY = length(float3(UNITY_MATRIX_M[0][1], UNITY_MATRIX_M[1][1], UNITY_MATRIX_M[2][1]));
                float scaleZ = length(float3(UNITY_MATRIX_M[0][2], UNITY_MATRIX_M[1][2], UNITY_MATRIX_M[2][2]));
                float2 objectScale = float2(scaleX, max(scaleY, scaleZ));
                
                // スケール基準のサイズとUVを計算
                float2 designSize = max(objectScale, 0.001);
                float2 designUv = uv * designSize;

                float edgeDistance = min(
                    min(designUv.x, designSize.x - designUv.x),
                    min(designUv.y, designSize.y - designUv.y));
                float border = 1.0 - smoothstep(_BorderThickness, _BorderThickness + _EdgeSoftness, edgeDistance);
                float fill = smoothstep(0.0, _EdgeSoftness, edgeDistance);

                float2 tiled = designUv * max(_LineTiling, 0.001);
                float2 lineDistance = abs(frac(tiled) - 0.5);
                float gridLine = 1.0 - smoothstep(_LineThickness, _LineThickness + 0.01, min(lineDistance.x, lineDistance.y));
                gridLine *= fill * 0.35;

                float breath = 1.0 + (sin(_Time.y * _BreathSpeed) * 0.5 + 0.5) * _BreathStrength;
                half3 color = _BaseColor.rgb * fill + _LineColor.rgb * gridLine + _BorderColor.rgb * border;
                half alpha = (_BaseColor.a * fill + _LineColor.a * gridLine + _BorderColor.a * border) * _OverallAlpha * breath;

                return half4(color, saturate(alpha));
            }
            ENDHLSL
        }
    }

    FallBack Off
}
