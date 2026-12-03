Shader "Custom/shd_Slot_Enclosur"
{
    Properties
    {
        [Header(Main)]
        _Color("Color (Alpha Only)", Color) = (1, 1, 1, 1)

        [Header(Gradient)]
        [HDR] _GradientBottomColor("Gradient Bottom Color", Color) = (1, 1, 1, 1)
        [HDR] _GradientTopColor("Gradient Top Color", Color) = (1, 1, 1, 1)
        _GradientHeight("Gradient Height", Float) = 1.0
        _GradientOffset("Gradient Offset", Float) = 0.0
        _GradientPower("Gradient Power", Range(0.1, 5.0)) = 1.0
        
        [Header(Lighting)]
        _ShadingIntensity("Shading Intensity", Range(0, 1)) = 0.5
        _AmbientStrength("Ambient Strength", Range(0, 1)) = 0.3
        
        [Header(Fresnel Rim Light)]
        [HDR] _RimColor("Rim Color", Color) = (0, 2, 2, 1)
        _RimPower("Rim Power", Range(0.1, 10.0)) = 3.0
        _RimIntensity("Rim Intensity", Range(0, 5)) = 1.0
        
        [Header(Scrolling Noise)]
        _NoiseTexture("Noise Texture", 2D) = "white" {}
        _ScrollSpeed("Scroll Speed (XY)", Vector) = (0, 0.5, 0, 0)
        _NoiseIntensity("Noise Intensity", Range(0, 1)) = 0.3
        _NoiseTiling("Noise Tiling", Float) = 1.0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-1" "RenderPipeline" = "UniversalPipeline" }

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite On

        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            
            HLSLPROGRAM

            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
            };

            TEXTURE2D(_NoiseTexture);
            SAMPLER(sampler_NoiseTexture);

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _GradientBottomColor;
                half4 _GradientTopColor;
                float _GradientHeight;
                float _GradientOffset;
                float _GradientPower;
                float _ShadingIntensity;
                float _AmbientStrength;
                
                half4 _RimColor;
                float _RimPower;
                float _RimIntensity;
                
                float4 _NoiseTexture_ST;
                float4 _ScrollSpeed;
                float _NoiseIntensity;
                float _NoiseTiling;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.positionOS = IN.positionOS.xyz;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // �O���f�[�V�����v�Z
                float gradientFactor = saturate((IN.positionOS.y - _GradientOffset) / _GradientHeight);
                gradientFactor = pow(gradientFactor, _GradientPower);
                
                half4 gradientColor = lerp(_GradientBottomColor, _GradientTopColor, gradientFactor);
                
                // ���C�e�B���O�v�Z
                Light mainLight = GetMainLight();
                float3 normalWS = normalize(IN.normalWS);
                float3 lightDir = normalize(mainLight.direction);
                
                // �����o�[�g�g�U����
                float ndotl = saturate(dot(normalWS, lightDir));
                
                // ���� + �g�U����
                float3 lighting = _AmbientStrength + (1.0 - _AmbientStrength) * ndotl;
                
                // �A�e�̋��x�𒲐�
                lighting = lerp(float3(1, 1, 1), lighting, _ShadingIntensity);
                
                // �O���f�[�V�����Ƀ��C�e�B���O��K�p
                half4 finalColor = gradientColor * half4(lighting * mainLight.color, 1.0);
                
                // �X�N���[���m�C�Y����
                float2 scrollUV = IN.positionWS.xz * _NoiseTiling + _ScrollSpeed.xy * _Time.y;
                
                // �v���V�[�W�����m�C�Y�i�V���v���ȃp�[�����m�C�Y���j
                float noise = frac(sin(dot(scrollUV, float2(12.9898, 78.233))) * 43758.5453);
                noise += frac(sin(dot(scrollUV * 2.0, float2(12.9898, 78.233))) * 43758.5453) * 0.5;
                noise += frac(sin(dot(scrollUV * 4.0, float2(12.9898, 78.233))) * 43758.5453) * 0.25;
                noise /= 1.75;
                
                // �m�C�Y��K�p�i���邳��ϓ�������j
                float3 noiseEffect = lerp(float3(1, 1, 1), float3(noise, noise, noise), _NoiseIntensity);
                finalColor.rgb *= noiseEffect;
                
                // �t���l�����ʁi�������C�g�j
                float3 viewDirWS = normalize(_WorldSpaceCameraPos - IN.positionWS);
                float fresnel = pow(1.0 - saturate(dot(normalWS, viewDirWS)), _RimPower);
                float3 rimLight = _RimColor.rgb * fresnel * _RimIntensity;
                
                // �������C�g�����Z
                finalColor.rgb += rimLight;

                // �A���t�@�l��K�p�iDOTween��DOFade�p�j
                finalColor.a = _Color.a;

                return finalColor;
            }
            ENDHLSL
        }
    }
}
