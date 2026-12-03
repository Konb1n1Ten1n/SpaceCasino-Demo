Shader "Custom/NaturalBowl"
{
    Properties
    {
        [Header(Base Settings)]
        _BaseColor ("Base Color", Color) = (0.8, 0.1, 0.1, 1)
        _ShadowColor ("Ambient Shadow Color", Color) = (0.2, 0.0, 0.0, 1)

        [Header(Specular Settings)]
        _SpecularColor ("Specular Color", Color) = (1, 1, 1, 1)
        _Glossiness ("Glossiness Smoothness", Range(10, 500)) = 150.0
        _SpecularIntensity ("Specular Intensity", Range(0, 5)) = 1.0

        [Header(Fresnel Settings)]
        _FresnelColor ("Fresnel Color", Color) = (0.5, 0.5, 0.5, 1)
        _FresnelPower ("Fresnel Power", Range(0.1, 10.0)) = 4.0
    }

    SubShader
    {
        Tags 
        { 
            "RenderType" = "Opaque" 
            "RenderPipeline" = "UniversalPipeline" 
            "Queue" = "Transparent+1"
        }
        LOD 100

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : NORMAL;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _ShadowColor;
                half4 _SpecularColor;
                half4 _FresnelColor;
                float _Glossiness;
                float _SpecularIntensity;
                float _FresnelPower;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half3 normalWS = normalize(IN.normalWS);
                half3 viewDir = GetWorldSpaceNormalizeViewDir(IN.positionWS);

                #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                    float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                #else
                    float4 shadowCoord = float4(0, 0, 0, 0);
                #endif
                
                Light mainLight = GetMainLight(shadowCoord);

                // --- 1. 自然なライティング（Diffuse） ---
                half NdotL = saturate(dot(normalWS, mainLight.direction));
                half shadowAttenuation = mainLight.shadowAttenuation;
                
                half lightIntensity = NdotL * shadowAttenuation;
                
                half3 litColor = _BaseColor.rgb * mainLight.color;
                half3 shadowColor = _ShadowColor.rgb;
                
                half3 baseLighting = lerp(shadowColor, litColor, lightIntensity);

                // --- 2. 自然なスペキュラ（Highlight） ---
                half3 halfVector = normalize(mainLight.direction + viewDir);
                half NdotH = saturate(dot(normalWS, halfVector));
                
                half specularModifier = pow(NdotH, _Glossiness) * shadowAttenuation;
                half3 specular = _SpecularColor.rgb * specularModifier * _SpecularIntensity * mainLight.color;

                // --- 3. 自然なフレネル反射（縁の環境反射） ---
                half NdotV = saturate(dot(normalWS, viewDir));
                half fresnel = pow(1.0 - NdotV, _FresnelPower);
                half3 fresnelColor = _FresnelColor.rgb * fresnel;

                // --- 最終合成 ---
                half3 finalColor = baseLighting + specular + fresnelColor;

                return half4(finalColor, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_shadowcaster

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}