Shader "SpaceCasino/PortfolioBeam"
{
    Properties
    {
        _BeamColor ("Beam Color", Color) = (1, 1, 1, 0.2)
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }

        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }

            Blend SrcAlpha One
            Cull Off
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BeamColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half opacity : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.opacity = input.color.a;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return half4(_BeamColor.rgb, input.opacity * _BeamColor.a);
            }
            ENDHLSL
        }
    }
}
