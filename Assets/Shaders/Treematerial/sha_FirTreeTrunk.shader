Shader "SpaceCasino/Tree/FirTreeTrunk"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (0.72, 0.45, 0.28, 1.0)
        _HighlightColor("Highlight Color", Color) = (0.85, 0.62, 0.42, 1.0)
        _ToonSteps("Toon Steps", Range(1, 5)) = 2
        _AmbientMin("Ambient Min", Range(0, 1)) = 0.30
        _RimColor("Rim Color", Color) = (1.0, 0.85, 0.70, 1.0)
        _RimPower("Rim Power", Range(1, 8)) = 4.0
        _BarkFreq("Bark Frequency", Range(1, 30)) = 10
        _BarkIntensity("Bark Intensity", Range(0, 0.3)) = 0.07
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
                float4 _HighlightColor;
                float  _ToonSteps;
                float  _AmbientMin;
                float4 _RimColor;
                float  _RimPower;
                float  _BarkFreq;
                float  _BarkIntensity;
                float _VegetationVatEnabled;
                float _VegetationVatDuration;
                float _VegetationVatFrameCount;
                float _VegetationVatMaxDisplacement;
            CBUFFER_END

            // 樹冠に入り込んだカメラの手前を抜く近接フェード
            #include "Assets/Shaders/Common/BuildObjectProximityFade.hlsl"
            #include "Assets/Shaders/Common/BuildVegetationVat.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 vatUv : TEXCOORD1;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS    : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float2 uv          : TEXCOORD2;
                float4 shadowCoord : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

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
                OUT.uv          = IN.uv;
                OUT.shadowCoord = GetShadowCoord(posInputs);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                ApplyBuildObjectProximityFade(IN.positionWS, IN.positionHCS);

                float3 normalWS = normalize(IN.normalWS);
                float3 viewDir  = normalize(GetWorldSpaceViewDir(IN.positionWS));

                Light  mainLight = GetMainLight(IN.shadowCoord);
                float  NdotL     = dot(normalWS, mainLight.direction);

                float steps = max(1.0, _ToonSteps);
                float toon  = ceil(saturate(NdotL) * steps) / steps;
                toon        = lerp(_AmbientMin, 1.0, toon) * mainLight.shadowAttenuation;

                float  bark      = (sin(IN.uv.y * _BarkFreq * 3.14159) * 0.5 + 0.5) * _BarkIntensity;
                float3 baseColor = lerp(_BaseColor.rgb, _HighlightColor.rgb, bark);
                float3 diffuse   = baseColor * toon * mainLight.color;

                float  rim      = 1.0 - saturate(dot(viewDir, normalWS));
                float3 rimLight = _RimColor.rgb * pow(rim, _RimPower);


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif
                return half4(diffuse + rimLight, 1.0);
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
                float4 _HighlightColor;
                float  _ToonSteps;
                float  _AmbientMin;
                float4 _RimColor;
                float  _RimPower;
                float  _BarkFreq;
                float  _BarkIntensity;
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
                float4 _HighlightColor;
                float  _ToonSteps;
                float  _AmbientMin;
                float4 _RimColor;
                float  _RimPower;
                float  _BarkFreq;
                float  _BarkIntensity;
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
