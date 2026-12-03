Shader "Custom/HomeButtonBackGround"
{
    Properties
    {
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        [MainTexture] _MainTex("Main Texture", 2D) = "white" {}

        [Header(Gradient Settings)]
        _GradientStart("Gradient Start", Range(0, 1)) = 0.0
        _GradientEnd("Gradient End", Range(0, 1)) = 1.0
        [Toggle] _InvertGradient("Invert Gradient", Float) = 0

        [Header(Noise Settings)]
        _NoiseScale("Noise Scale", Range(0.1, 10)) = 2.0
        _NoiseStrength("Noise Strength", Range(0, 1)) = 0.2
        _NoiseSpeed("Noise Speed", Range(0, 5)) = 1.0
    }

    SubShader
    {
        Tags 
        { 
            "RenderType" = "Transparent" 
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline" 
        }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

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

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _MainTex_ST;
                float _GradientStart;
                float _GradientEnd;
                float _InvertGradient;
                float _NoiseScale;
                float _NoiseStrength;
                float _NoiseSpeed;
            CBUFFER_END

            float2 hash(float2 p)
            {
                p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
                return -1.0 + 2.0 * frac(sin(p) * 43758.5453123);
            }

            float noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);

                return lerp(lerp(dot(hash(i + float2(0.0, 0.0)), f - float2(0.0, 0.0)),
                                 dot(hash(i + float2(1.0, 0.0)), f - float2(1.0, 0.0)), u.x),
                            lerp(dot(hash(i + float2(0.0, 1.0)), f - float2(0.0, 1.0)),
                                 dot(hash(i + float2(1.0, 1.0)), f - float2(1.0, 1.0)), u.x), u.y);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 noiseUV = IN.uv * _NoiseScale + float2(_Time.y * _NoiseSpeed, 0);
                float noiseValue = noise(noiseUV) * _NoiseStrength;

                float gradient = IN.uv.x + noiseValue;

                if (_InvertGradient > 0.5)
                {
                    gradient = 1.0 - gradient;
                }

                gradient = (gradient - _GradientStart) / (_GradientEnd - _GradientStart);
                gradient = saturate(gradient);

                float alpha = smoothstep(0.0, 1.0, gradient);

                half4 color = _BaseColor;
                color.a *= alpha;

                return color;
            }
            ENDHLSL
        }
    }
}
