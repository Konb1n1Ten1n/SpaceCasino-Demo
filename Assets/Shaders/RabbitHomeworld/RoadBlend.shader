Shader "SpaceCasino/RabbitHomeworld/RoadBlend"
{
    Properties
    {
        _BaseMap("砂の色", 2D) = "white" {}
        _BumpMap("砂の法線", 2D) = "bump" {}
        _MetallicGlossMap("砂の材質", 2D) = "white" {}
        _GroundMap("地表の色", 2D) = "white" {}
        _GroundNormal("地表の法線", 2D) = "bump" {}
        _GroundMask("地表の材質", 2D) = "white" {}
        _SandUvRect("砂の範囲", Vector) = (0.50875, 0.25875, 0.2325, 0.2325)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap); SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_GroundMap); SAMPLER(sampler_GroundMap);
            TEXTURE2D(_GroundNormal); SAMPLER(sampler_GroundNormal);
            TEXTURE2D(_GroundMask); SAMPLER(sampler_GroundMask);
            float4 _SandUvRect;
            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                float2 groundUv : TEXCOORD2;
                float4 groundTangent : TEXCOORD3;
                float3 groundNormal : TEXCOORD4;
                float4 color : COLOR;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 tangentWS : TEXCOORD2;
                float4 uv : TEXCOORD3;
                half4 groundTangentWS : TEXCOORD4;
                half3 groundNormalWS : TEXCOORD5;
                half2 blendFog : TEXCOORD6;
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.tangentWS = half4(TransformObjectToWorldDir(v.tangentOS.xyz), v.tangentOS.w * GetOddNegativeScale());
                o.groundNormalWS = TransformObjectToWorldNormal(v.groundNormal);
                o.groundTangentWS = half4(TransformObjectToWorldDir(v.groundTangent.xyz), v.groundTangent.w * GetOddNegativeScale());
                o.uv = float4(v.uv, v.groundUv);
                o.blendFog = half2(v.color.a, ComputeFogFactor(p.positionCS.z));
                return o;
            }
            half3 MappedNormal(half3 normalTS, half3 n, half4 t)
            {
                n = normalize(n);
                half3 tangent = normalize(t.xyz - n * dot(n, t.xyz));
                return normalize(mul(normalTS, half3x3(tangent, cross(n, tangent) * t.w, n)));
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half weight = saturate(i.blendFog.x);
                float2 sandUv = _SandUvRect.xy + frac(i.uv.xy) * _SandUvRect.zw;
                float2 groundUv = float2(frac(i.uv.z), saturate(i.uv.w));
                float2 sandDx = ddx(i.uv.xy) * _SandUvRect.zw;
                float2 sandDy = ddy(i.uv.xy) * _SandUvRect.zw;
                float2 groundDx = ddx(i.uv.zw);
                float2 groundDy = ddy(i.uv.zw);
                half3 sand = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, sandUv, sandDx, sandDy).rgb;
                half3 ground = SAMPLE_TEXTURE2D_GRAD(_GroundMap, sampler_GroundMap, groundUv, groundDx, groundDy).rgb;
                half4 sandMask = SAMPLE_TEXTURE2D_GRAD(_MetallicGlossMap, sampler_MetallicGlossMap, sandUv, sandDx, sandDy);
                half4 groundMask = SAMPLE_TEXTURE2D_GRAD(_GroundMask, sampler_GroundMask, groundUv, groundDx, groundDy);
                half3 sn = normalize(i.normalWS);
                half3 gn = MappedNormal(UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_GroundNormal, sampler_GroundNormal, groundUv, groundDx, groundDy)), i.groundNormalWS, i.groundTangentWS);
                SurfaceData s = (SurfaceData)0;
                s.albedo = lerp(ground, sand, weight);
                s.metallic = lerp(groundMask.r, sandMask.r, weight);
                s.smoothness = lerp(groundMask.a, sandMask.a, weight);
                s.occlusion = lerp(groundMask.g, sandMask.g, weight);
                s.alpha = 1;
                InputData d = (InputData)0;
                d.positionWS = i.positionWS;
                d.normalWS = normalize(lerp(gn, sn, weight));
                d.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                d.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                d.bakedGI = SampleSH(d.normalWS);
                d.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                d.shadowMask = half4(1, 1, 1, 1);
                d.vertexLighting = VertexLighting(i.positionWS, d.normalWS);
                half4 color = UniversalFragmentPBR(d, s);
                color.rgb = MixFog(color.rgb, i.blendFog.y);
                return color;
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
