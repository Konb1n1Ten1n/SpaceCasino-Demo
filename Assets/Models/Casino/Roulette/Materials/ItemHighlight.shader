Shader "Custom/ItemHighlight"
{
    Properties
    {
        [MainColor] _BaseColor("Fill Color", Color) = (0.02, 0.22, 0.32, 0.24)
        [HDR] _GridColor("Grid Glow", Color) = (0.0, 2.2, 3.4, 1.0)
        [HDR] _BorderColor("Border Glow", Color) = (1.0, 0.72, 0.24, 1.0)

        _HologramAlpha("Overall Alpha", Range(0.0, 1.0)) = 0.95
        _EdgeFade("Edge Softness", Range(0.001, 0.2)) = 0.035

        _GridTiling("Grid Tiling", Float) = 6.0
        _LineThickness("Grid Line Thickness", Range(0.005, 0.2)) = 0.035
        _BorderThickness("Border Thickness", Range(0.005, 0.25)) = 0.08

        _ScanSpeed("Scanline Speed", Range(-10.0, 10.0)) = 1.8
        _PulseSpeed("Pulse Speed", Range(0.0, 20.0)) = 4.0
        _PulseStrength("Pulse Strength", Range(0.0, 1.0)) = 0.35
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+50"
            "IgnoreProjector" = "True"
        }

        LOD 100
        Blend SrcAlpha One
        ZWrite Off
        ZTest LEqual
        Cull Back

        Pass
        {
            Name "ItemHighlight"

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
                half4 _GridColor;
                half4 _BorderColor;
                float _HologramAlpha;
                float _EdgeFade;
                float _GridTiling;
                float _LineThickness;
                float _BorderThickness;
                float _ScanSpeed;
                float _PulseSpeed;
                float _PulseStrength;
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
                
                // オブジェクトのスケールを自動取得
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
                float border = 1.0 - smoothstep(_BorderThickness, _BorderThickness + _EdgeFade, edgeDistance);
                float fill = smoothstep(0.0, _EdgeFade, edgeDistance);

                float2 scaledUv = designUv * max(_GridTiling, 0.001);
                float2 cellDistance = abs(frac(scaledUv) - 0.5);
                float gridEdge = max(cellDistance.x, cellDistance.y);
                float grid = smoothstep(0.5 - _LineThickness - 0.012, 0.5 - _LineThickness, gridEdge);

                float scanCenter = abs(frac(uv.y * 2.5 - _Time.y * _ScanSpeed) - 0.5);
                float scan = 1.0 - smoothstep(0.0, 0.08, scanCenter);

                float pulse = 1.0 + (sin(_Time.y * _PulseSpeed) * 0.5 + 0.5) * _PulseStrength;
                half3 color =
                    _BaseColor.rgb * fill +
                    _GridColor.rgb * (grid * 0.45 + scan * 0.18) +
                    _BorderColor.rgb * border;

                half alpha =
                    _BaseColor.a * fill +
                    grid * 0.22 +
                    scan * 0.12 +
                    border * 0.75;

                alpha = saturate(alpha * _HologramAlpha * pulse);
                return half4(color * pulse, alpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
