// CasinoPlanetSeaCaptureFeature が公開したグローバルを目視・実測するための検証用シェーダー。
// _DisplayMode 0 = キャプチャしたカラー / 1 = 線形視点深度をスケールしたグレースケール
//              2 = キャプチャ有効フラグ（緑＝有効・赤＝無効）
Shader "Custom/SpaceCasino/CasinoPlanetSeaCaptureDebug"
{
    Properties
    {
        [IntRange] _DisplayMode("Display Mode (0 Color / 1 Depth / 2 Valid)", Range(0,2)) = 0
        _DepthScale("Depth Scale (1/m)", Range(0.0001, 1)) = 0.01
    }

    SubShader
    {
        Tags
        {
            "RenderType"     = "Opaque"
            "Queue"          = "Overlay"
            "RenderPipeline" = "UniversalPipeline"
        }

        ZTest Always
        ZWrite Off
        Cull Off

        Pass
        {
            Name "CasinoSeaCaptureDebug"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _DisplayMode;
                float _DepthScale;
            CBUFFER_END

            TEXTURE2D_X(_CasinoSeaOpaqueColor);
            TEXTURE2D_X(_CasinoSeaOpaqueDepth);
            SAMPLER(sampler_CasinoSeaOpaqueColor);
            SAMPLER(sampler_CasinoSeaOpaqueDepth);

            float _CasinoSeaCaptureValid;

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 positionNDC : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positionInputs.positionCS;
                output.positionNDC = positionInputs.positionNDC;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 screenUV = input.positionNDC.xy / max(input.positionNDC.w, 1e-6);

                if (_DisplayMode < 0.5)
                {
                    return SAMPLE_TEXTURE2D_X(_CasinoSeaOpaqueColor, sampler_CasinoSeaOpaqueColor, screenUV);
                }

                if (_DisplayMode < 1.5)
                {
                    float eyeDepth = SAMPLE_TEXTURE2D_X(
                        _CasinoSeaOpaqueDepth, sampler_CasinoSeaOpaqueDepth, screenUV).r;
                    half gray = (half)saturate(eyeDepth * _DepthScale);
                    return half4(gray, gray, gray, 1.0h);
                }

                return _CasinoSeaCaptureValid > 0.5 ? half4(0, 1, 0, 1) : half4(1, 0, 0, 1);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
