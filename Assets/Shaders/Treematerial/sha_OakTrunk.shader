Shader "SpaceCasino/Tree/OakTrunk"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.04, 0.07, 0.14, 1.0)
        _CrystalColor("Crystal Color", Color) = (0.20, 0.40, 0.70, 1.0)
        _IridescentStrength("Iridescent Strength", Range(0, 0.5)) = 0.25
        _IridescentOffset("Iridescent Offset", Range(0, 1)) = 0.5
        _FresnelPower("Fresnel Power", Range(1, 8)) = 4.5
        _SpecularPower("Specular Power", Range(1, 512)) = 160
        _SpecularIntensity("Specular Intensity", Range(0, 2)) = 1.2
        _EmissionIntensity("Emission Intensity", Range(0, 0.3)) = 0.04
        [Toggle(_VEGETATION_VAT)] _VegetationVatEnabled("Vegetation VAT", Float) = 0
        [NoScaleOffset] _VegetationVatTex("Vegetation VAT", 2D) = "black" {}
        _VegetationVatDuration("VAT Duration (s)", Float) = 24
        _VegetationVatFrameCount("VAT Frame Count", Float) = 576
        _VegetationVatMaxDisplacement("VAT Max Displacement (m)", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType"     = "Opaque"
            "Queue"          = "Geometry"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex   Vert
            #pragma fragment Frag
            #pragma shader_feature_local _VEGETATION_VAT
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _CrystalColor;
                float  _IridescentStrength;
                float  _IridescentOffset;
                float  _FresnelPower;
                float  _SpecularPower;
                float  _SpecularIntensity;
                float  _EmissionIntensity;
                float _VegetationVatEnabled;
                float _VegetationVatDuration;
                float _VegetationVatFrameCount;
                float _VegetationVatMaxDisplacement;
            CBUFFER_END

            #include "Assets/Shaders/Common/BuildVegetationVat.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 vatUv : TEXCOORD1;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS    : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float4 shadowCoord : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float3 HueToRGB(float h)
            {
                h = frac(h);
                float r = saturate(abs(h * 6.0 - 3.0) - 1.0);
                float g = saturate(2.0 - abs(h * 6.0 - 2.0));
                float b = saturate(2.0 - abs(h * 6.0 - 4.0));
                return float3(r, g, b);
            }

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 positionOS = ApplyBuildVegetationVat(IN.positionOS.xyz, IN.vatUv);
                VertexPositionInputs posInputs  = GetVertexPositionInputs(positionOS);
                VertexNormalInputs   normInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS  = posInputs.positionWS;
                OUT.normalWS    = normInputs.normalWS;
                OUT.shadowCoord = GetShadowCoord(posInputs);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 normalWS = normalize(IN.normalWS);
                float3 viewDir  = normalize(GetWorldSpaceViewDir(IN.positionWS));

                float NdotV   = saturate(dot(normalWS, viewDir));
                float fresnel = pow(1.0 - NdotV, _FresnelPower);

                Light  mainLight = GetMainLight(IN.shadowCoord);
                float3 halfDir   = normalize(mainLight.direction + viewDir);
                float  NdotH     = max(0.0, dot(normalWS, halfDir));
                float3 specular  = pow(NdotH, _SpecularPower) * _SpecularIntensity * mainLight.color;

                float  hue     = frac((1.0 - NdotV) + _IridescentOffset);
                float3 iridesc = HueToRGB(hue) * _IridescentStrength * fresnel;

                float3 crystal = lerp(_CrystalColor.rgb, _BaseColor.rgb, NdotV);
                float  NdotL   = dot(normalWS, mainLight.direction);
                float  diff    = saturate(NdotL) * 0.15 * mainLight.shadowAttenuation;
                float3 emission = _CrystalColor.rgb * _EmissionIntensity;

                float3 finalColor = crystal * (0.05 + diff) + specular + iridesc + emission;
                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif
                return half4(finalColor, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest  LEqual
            ColorMask 0
            Cull  Back

            HLSLPROGRAM
            #pragma vertex   ShadowVert
            #pragma fragment ShadowFrag
            #pragma shader_feature_local _VEGETATION_VAT
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #if defined(LOD_FADE_CROSSFADE)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _CrystalColor;
                float  _IridescentStrength;
                float  _IridescentOffset;
                float  _FresnelPower;
                float  _SpecularPower;
                float  _SpecularIntensity;
                float  _EmissionIntensity;
                float _VegetationVatEnabled;
                float _VegetationVatDuration;
                float _VegetationVatFrameCount;
                float _VegetationVatMaxDisplacement;
            CBUFFER_END

            #include "Assets/Shaders/Common/BuildVegetationVat.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct AttrShadow { float4 positionOS : POSITION; float2 vatUv : TEXCOORD1; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct VaryShadow { float4 positionCS : SV_POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };

            float3 ApplyTreeShadowBias(float3 positionWS, float3 normalWS, float3 lightDirWS)
            {
                return positionWS + normalWS * 0.001 + lightDirWS * 0.001;
            }

            VaryShadow ShadowVert(AttrShadow IN)
            {
                VaryShadow OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 positionOS = ApplyBuildVegetationVat(IN.positionOS.xyz, IN.vatUv);
                float3 posWS  = TransformObjectToWorld(positionOS);
                float3 normWS = TransformObjectToWorldNormal(IN.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDir = normalize(_LightPosition - posWS);
                #else
                    float3 lightDir = _LightDirection;
                #endif
                OUT.positionCS = TransformWorldToHClip(ApplyTreeShadowBias(posWS, normWS, lightDir));
                #if UNITY_REVERSED_Z
                    OUT.positionCS.z = min(OUT.positionCS.z, OUT.positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #else
                    OUT.positionCS.z = max(OUT.positionCS.z, OUT.positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #endif
                return OUT;
            }

            half4 ShadowFrag(VaryShadow IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(IN.positionCS);
                #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma shader_feature_local _VEGETATION_VAT
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #if defined(LOD_FADE_CROSSFADE)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _CrystalColor;
                float  _IridescentStrength;
                float  _IridescentOffset;
                float  _FresnelPower;
                float  _SpecularPower;
                float  _SpecularIntensity;
                float  _EmissionIntensity;
                float _VegetationVatEnabled;
                float _VegetationVatDuration;
                float _VegetationVatFrameCount;
                float _VegetationVatMaxDisplacement;
            CBUFFER_END

            #include "Assets/Shaders/Common/BuildVegetationVat.hlsl"

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                float2 vatUv : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            DepthVaryings DepthVert(DepthAttributes input)
            {
                DepthVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 positionOS = ApplyBuildVegetationVat(input.positionOS.xyz, input.vatUv);
                output.positionCS = TransformObjectToHClip(positionOS);
                return output;
            }

            half4 DepthFrag(DepthVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(input.positionCS);
                #endif
                return 0;
            }
            ENDHLSL
        }
    }
}
