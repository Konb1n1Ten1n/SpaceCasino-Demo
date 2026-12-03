Shader "SpaceCasino/Tree/OakFoliage"
{
    Properties
    {
        _GlassColor("Glass Base Color", Color) = (0.50, 0.85, 1.0, 0.18)
        _InnerGlowColor("Inner Glow Color", Color) = (0.30, 0.70, 1.0, 1.0)
        _InnerGlowIntensity("Inner Glow Intensity", Range(0, 0.5)) = 0.12
        _FresnelColor("Fresnel Edge Color", Color) = (0.90, 0.98, 1.0, 1.0)
        _FresnelPower("Fresnel Power", Range(1, 8)) = 2.5
        _FresnelIntensity("Fresnel Intensity", Range(0, 3)) = 1.6
        _ReflectionIntensity("Reflection Intensity", Range(0, 3)) = 1.8
        _Roughness("Reflection Roughness", Range(0, 1)) = 0.05
        _IridescentStrength("Iridescent Strength", Range(0, 1)) = 0.40
        _IridescentOffset("Iridescent Offset", Range(0, 1)) = 0.0
        _IridescentSpeed("Iridescent Speed", Range(0, 1)) = 0.05
        _SpecularPower("Specular Power", Range(1, 512)) = 120
        _SpecularIntensity("Specular Intensity", Range(0, 2)) = 1.2
        _RefractionStrength("Refraction Strength", Range(0, 0.05)) = 0.02
        _CausticColor("Caustic Color", Color) = (0.8, 0.95, 1.0, 1.0)
        _CausticIntensity("Caustic Intensity", Range(0, 2)) = 0.55
        _CausticScale("Caustic Scale", Range(1, 20)) = 5
        _CausticSpeed("Caustic Speed", Range(0, 3)) = 0.35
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
            "RenderType"     = "Transparent"
            "Queue"          = "Transparent"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Blend  Off
            ZWrite Off
            ZTest  LEqual
            Cull   Back

            HLSLPROGRAM
            #pragma vertex   Vert
            #pragma fragment Frag
            #pragma shader_feature_local _VEGETATION_VAT
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile _ _REFLECTION_PROBE_BOX_PROJECTION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #if defined(LOD_FADE_CROSSFADE)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

            CBUFFER_START(UnityPerMaterial)
                float4 _GlassColor;
                float4 _InnerGlowColor;
                float  _InnerGlowIntensity;
                float4 _FresnelColor;
                float  _FresnelPower;
                float  _FresnelIntensity;
                float  _ReflectionIntensity;
                float  _Roughness;
                float  _IridescentStrength;
                float  _IridescentOffset;
                float  _IridescentSpeed;
                float  _SpecularPower;
                float  _SpecularIntensity;
                float  _RefractionStrength;
                float4 _CausticColor;
                float  _CausticIntensity;
                float  _CausticScale;
                float  _CausticSpeed;
                float _VegetationVatEnabled;
                float _VegetationVatDuration;
                float _VegetationVatFrameCount;
                float _VegetationVatMaxDisplacement;
            CBUFFER_END

            #include "Assets/Shaders/Common/BuildVegetationVat.hlsl"

            // シーンカラーコピー無効化フラグ（0=屈折あり / 1=フォールバック）
            // GraphicsQualityApplier が SetGlobalFloat で制御する。CBUFFER 外（グローバル）に置くこと
            float _GlobalSceneColorDisabled;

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
                float4 positionNDC : TEXCOORD2;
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

            float CausticPattern(float2 uv, float time)
            {
                float minD1 = 1.0;
                float minD2 = 1.0;
                float2 id1 = floor(uv);
                float2 fr1 = frac(uv);
                float2 uv2 = uv * 1.27 + 0.5;
                float2 id2 = floor(uv2);
                float2 fr2 = frac(uv2);

                [unroll]
                for (int y = -1; y <= 1; y++)
                {
                    [unroll]
                    for (int x = -1; x <= 1; x++)
                    {
                        float2 nb = float2(x, y);

                        float2 h1 = frac(sin(dot(id1 + nb, float2(127.1, 311.7))) * 43758.5);
                        float2 p1 = nb + h1 * 0.5 + 0.25 + sin(time * _CausticSpeed + h1 * 6.28318) * 0.25;
                        minD1 = min(minD1, length(p1 - fr1));

                        float2 h2 = frac(sin(dot(id2 + nb, float2(269.5, 183.3))) * 43758.5);
                        float2 p2 = nb + h2 * 0.5 + 0.25 + sin(time * _CausticSpeed * 0.8 + h2 * 6.28318 + 1.5708) * 0.25;
                        minD2 = min(minD2, length(p2 - fr2));
                    }
                }

                return saturate(pow(1.0 - saturate(minD1 * 2.2), 5.0)
                              + pow(1.0 - saturate(minD2 * 2.2), 5.0));
            }

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 positionOS = ApplyBuildVegetationVat(IN.positionOS.xyz, IN.vatUv);
                VertexPositionInputs posInputs = GetVertexPositionInputs(positionOS);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.positionNDC = posInputs.positionNDC;
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(IN.positionHCS);
                #endif

                float3 normalWS = normalize(IN.normalWS);
                float3 viewDir = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float NdotV = saturate(dot(normalWS, viewDir));

                const float F0 = 0.04;
                float schlick = F0 + (1.0 - F0) * pow(1.0 - NdotV, _FresnelPower);
                float fresnel = schlick * _FresnelIntensity;

                float3 reflDir = reflect(-viewDir, normalWS);
                half3 envRefl = GlossyEnvironmentReflection(half3(reflDir), IN.positionWS, half(_Roughness), 1.0h);
                float3 reflColor = float3(envRefl) * fresnel * _ReflectionIntensity;

                Light mainLight = GetMainLight();
                float3 halfDir = normalize(mainLight.direction + viewDir);
                float NdotH = max(0.0, dot(normalWS, halfDir));
                float3 specular = pow(NdotH, _SpecularPower) * _SpecularIntensity * mainLight.color;

                float hue = frac((1.0 - NdotV) + _IridescentOffset + _Time.y * _IridescentSpeed);
                float3 iridesc = HueToRGB(hue) * _IridescentStrength * fresnel;
                float3 fresnelGlow = _FresnelColor.rgb * max(0.0, fresnel - F0 * _FresnelIntensity);
                float3 innerGlow = _InnerGlowColor.rgb * _InnerGlowIntensity * (1.0 - fresnel);

                float2 screenUV = IN.positionNDC.xy / IN.positionNDC.w;
                float3 normalVS = mul((float3x3)UNITY_MATRIX_V, normalWS);
                float2 refractOffset = normalVS.xy * _RefractionStrength * (1.0 - NdotV * NdotV);
                float2 refractUV = clamp(screenUV + refractOffset, 0.001, 0.999);
                // シーンカラーコピー無効時は環境反射色でフォールバック（ガラス質の見た目は維持される）
                float3 refractBg = lerp(SampleSceneColor(refractUV).rgb, float3(envRefl), saturate(_GlobalSceneColorDisabled));

                float causticVal = CausticPattern(IN.positionWS.xz * _CausticScale, _Time.y);
                float causticHue = frac(causticVal * 0.5 + _Time.y * _IridescentSpeed * 0.5 + _IridescentOffset);
                float3 causticRGB = lerp(_CausticColor.rgb, HueToRGB(causticHue), 0.45)
                                  * causticVal * _CausticIntensity;

                float glassAlpha = saturate(_GlassColor.a + fresnel * 0.70);
                float3 glassTinted = refractBg * _GlassColor.rgb * 1.5;
                float3 glassLayer = reflColor + fresnelGlow + iridesc + specular + innerGlow + causticRGB;
                float3 finalColor = lerp(glassTinted, glassLayer, glassAlpha);

                return half4(finalColor, 1.0);
            }
            ENDHLSL
        }

        // ガラスの樹冠の見た目は維持し、影には樹冠メッシュの輪郭を使う。
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma shader_feature_local _VEGETATION_VAT
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"

            // 全パスで同じマテリアル配置を保ち、BRGでも正しく参照する。
            CBUFFER_START(UnityPerMaterial)
                float4 _GlassColor;
                float4 _InnerGlowColor;
                float  _InnerGlowIntensity;
                float4 _FresnelColor;
                float  _FresnelPower;
                float  _FresnelIntensity;
                float  _ReflectionIntensity;
                float  _Roughness;
                float  _IridescentStrength;
                float  _IridescentOffset;
                float  _IridescentSpeed;
                float  _SpecularPower;
                float  _SpecularIntensity;
                float  _RefractionStrength;
                float4 _CausticColor;
                float  _CausticIntensity;
                float  _CausticScale;
                float  _CausticSpeed;
                float _VegetationVatEnabled;
                float _VegetationVatDuration;
                float _VegetationVatFrameCount;
                float _VegetationVatMaxDisplacement;
            CBUFFER_END

            #include "Assets/Shaders/Common/BuildVegetationVat.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float2 vatUv : TEXCOORD1;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            ShadowVaryings ShadowVert(ShadowAttributes input)
            {
                ShadowVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 positionOS = ApplyBuildVegetationVat(input.positionOS.xyz, input.vatUv);
                float3 positionWS = TransformObjectToWorld(positionOS);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif
                output.positionCS = TransformWorldToHClip(
                    ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    output.positionCS.z = min(output.positionCS.z, output.positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #else
                    output.positionCS.z = max(output.positionCS.z, output.positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #endif
                return output;
            }

            half4 ShadowFrag(ShadowVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(input.positionCS);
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
                float4 _GlassColor;
                float4 _InnerGlowColor;
                float  _InnerGlowIntensity;
                float4 _FresnelColor;
                float  _FresnelPower;
                float  _FresnelIntensity;
                float  _ReflectionIntensity;
                float  _Roughness;
                float  _IridescentStrength;
                float  _IridescentOffset;
                float  _IridescentSpeed;
                float  _SpecularPower;
                float  _SpecularIntensity;
                float  _RefractionStrength;
                float4 _CausticColor;
                float  _CausticIntensity;
                float  _CausticScale;
                float  _CausticSpeed;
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

    FallBack Off
}
