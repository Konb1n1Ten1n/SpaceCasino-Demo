Shader "URP/PlanetWithWater"
{
    Properties
    {
        [Header(Base Surface)]
        _BaseMap("Base Map", 2D) = "white" {}
        _BaseColor("Base Color", Color) = (0.5, 0.4, 0.3, 1)
        _Smoothness("Smoothness", Range(0, 1)) = 0.5
        _Metallic("Metallic", Range(0, 1)) = 0.0
        
        [Header(Water Patch Position)]
        _WaterCenterLat("Water Center Latitude", Range(-90, 90)) = 0.0
        _WaterCenterLon("Water Center Longitude", Range(-180, 180)) = 0.0
        _WaterWidthLat("Water Width Latitude", Range(0, 180)) = 40.0
        _WaterWidthLon("Water Width Longitude", Range(0, 180)) = 60.0
        _WaterEdgeSoftness("Water Edge Softness", Range(0, 20)) = 5.0
        
        [Header(Water Properties)]
        _WaterColor("Water Color", Color) = (0.1, 0.3, 0.5, 1)
        _WaterDeepColor("Water Deep Color", Color) = (0.05, 0.15, 0.3, 1)
        _WaterSmoothness("Water Smoothness", Range(0, 1)) = 0.95
        _WaterMetallic("Water Metallic", Range(0, 1)) = 0.05
        
        [Header(Wave Settings)]
        _WaveSpeed("Wave Speed", Float) = 1.0
        _WaveScale("Wave Scale", Float) = 10.0
        _WaveHeight("Wave Height", Range(0, 0.05)) = 0.01
        _WaveFrequency("Wave Frequency", Float) = 1.0
    }
    
    SubShader
    {
        Tags 
        { 
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
        }
        
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _SHADOWS_SOFT
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            
            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };
            
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float3 localPos : TEXCOORD3;
                float waterMask : TEXCOORD4;
            };
            
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float _Smoothness;
                float _Metallic;
                
                float _WaterCenterLat;
                float _WaterCenterLon;
                float _WaterWidthLat;
                float _WaterWidthLon;
                float _WaterEdgeSoftness;
                
                float4 _WaterColor;
                float4 _WaterDeepColor;
                float _WaterSmoothness;
                float _WaterMetallic;
                
                float _WaveSpeed;
                float _WaveScale;
                float _WaveHeight;
                float _WaveFrequency;
                
                float4 _FoamColor;
                float _FoamWidth;
                float _FoamIntensity;
                float _FoamSpeed;
                float _FoamCutoff;
                float _WaveFoamStrength;
            CBUFFER_END
            
            // Simple hash function
            float hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }
            
            // Simple noise
            float noise(float3 x)
            {
                float3 p = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                
                float n = p.x + p.y * 157.0 + 113.0 * p.z;
                return lerp(
                    lerp(
                        lerp(hash(p + float3(0,0,0)), hash(p + float3(1,0,0)), f.x),
                        lerp(hash(p + float3(0,1,0)), hash(p + float3(1,1,0)), f.x), f.y),
                    lerp(
                        lerp(hash(p + float3(0,0,1)), hash(p + float3(1,0,1)), f.x),
                        lerp(hash(p + float3(0,1,1)), hash(p + float3(1,1,1)), f.x), f.y),
                    f.z);
            }
            
            // Calculate latitude and longitude from local position
            void CartesianToSpherical(float3 localPos, out float latitude, out float longitude)
            {
                float3 normalized = normalize(localPos);
                latitude = asin(clamp(normalized.y, -1.0, 1.0)) * 180.0 / PI;
                longitude = atan2(normalized.z, normalized.x) * 180.0 / PI;
            }
            
            // Calculate water mask
            float CalculateWaterMask(float3 localPos)
            {
                float lat, lon;
                CartesianToSpherical(localPos, lat, lon);
                
                float latDist = abs(lat - _WaterCenterLat);
                float lonDist = abs(lon - _WaterCenterLon);
                
                if (lonDist > 180.0)
                    lonDist = 360.0 - lonDist;
                
                float halfWidthLat = _WaterWidthLat * 0.5;
                float halfWidthLon = _WaterWidthLon * 0.5;
                
                float maskLat = smoothstep(halfWidthLat + _WaterEdgeSoftness, halfWidthLat, latDist);
                float maskLon = smoothstep(halfWidthLon + _WaterEdgeSoftness, halfWidthLon, lonDist);
                
                return maskLat * maskLon;
            }
            
            // Get wave height
            float GetWaveHeight(float3 worldPos, float time)
            {
                float3 wavePos = worldPos * _WaveScale;
                float wave = sin(wavePos.x * _WaveFrequency + time) * 
                            cos(wavePos.z * _WaveFrequency + time * 0.7);
                float noiseWave = noise(wavePos + time * 0.5) * 2.0 - 1.0;
                return (wave + noiseWave * 0.3) * _WaveHeight;
            }
            
            Varyings vert(Attributes input)
            {
                Varyings output;
                
                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS);
                
                output.localPos = input.positionOS.xyz;
                output.waterMask = CalculateWaterMask(output.localPos);
                
                // Apply wave offset
                float3 positionWS = vertexInput.positionWS;
                if (output.waterMask > 0.01)
                {
                    float time = _Time.y * _WaveSpeed;
                    float waveOffset = GetWaveHeight(positionWS, time);
                    positionWS += normalInput.normalWS * waveOffset * output.waterMask;
                }
                
                output.positionCS = TransformWorldToHClip(positionWS);
                output.positionWS = positionWS;
                output.normalWS = normalInput.normalWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                
                return output;
            }
            
            half4 frag(Varyings input) : SV_Target
            {
                // Water mask
                float waterMask = input.waterMask;
                
                // Discard non-water pixels
                clip(waterMask - 0.01);
                
                // Calculate water depth effect
                float lat, lon;
                CartesianToSpherical(input.localPos, lat, lon);
                float centerDist = length(float2(lat - _WaterCenterLat, lon - _WaterCenterLon)) / 
                                  max(_WaterWidthLat, _WaterWidthLon);
                float depth = 1.0 - saturate(centerDist);
                
                half3 waterColor = lerp(_WaterColor.rgb, _WaterDeepColor.rgb, depth * 0.5);
                
                // === Foam Effect ===
                // Edge foam (boundary of water)
                float edgeDist = 1.0 - waterMask;
                float foamNoise = noise(input.positionWS * 20.0 + _Time.y * _FoamSpeed);
                float edgeFoam = smoothstep(0.0, _FoamWidth, edgeDist) * 
                                step(_FoamCutoff, foamNoise);
                
                // Wave crest foam
                float time = _Time.y * _WaveSpeed;
                float waveHeight = GetWaveHeight(input.positionWS, time);
                float waveNormalized = (waveHeight / _WaveHeight) * 0.5 + 0.5;
                float waveFoamNoise = noise(input.positionWS * 15.0 + time);
                float waveFoam = step(0.8, waveNormalized) * 
                                step(0.4, waveFoamNoise) * 
                                _WaveFoamStrength;
                
                // Combine foams
                float totalFoam = saturate((edgeFoam + waveFoam) * _FoamIntensity);
                
                // Blend water color with foam
                half3 finalColor = lerp(waterColor, _FoamColor.rgb, totalFoam);
                half smoothness = lerp(_WaterSmoothness, 0.3, totalFoam); // Foam is less smooth
                half metallic = _WaterMetallic;
                
                // Simple lighting
                Light mainLight = GetMainLight();
                half3 normalWS = normalize(input.normalWS);
                half NdotL = saturate(dot(normalWS, mainLight.direction));
                
                half3 ambient = SampleSH(normalWS);
                half3 lighting = mainLight.color * NdotL + ambient;
                
                finalColor *= lighting;
                
                // Add specular
                half3 viewDirWS = normalize(GetWorldSpaceViewDir(input.positionWS));
                half3 halfDir = normalize(mainLight.direction + viewDirWS);
                half NdotH = saturate(dot(normalWS, halfDir));
                half specular = pow(NdotH, (1.0 - smoothness) * 128.0) * smoothness * metallic;
                finalColor += mainLight.color * specular;
                
                // Alpha based on water mask for smooth edges
                half alpha = saturate(waterMask);
                
                return half4(finalColor, alpha);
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
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            
            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };
            
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };
            
            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(vertexInput.positionWS);
                return output;
            }
            
            half4 frag(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
    
    FallBack "Universal Render Pipeline/Lit"
}
