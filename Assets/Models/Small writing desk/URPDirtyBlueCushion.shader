Shader "Custom/URPDirtyBlueCushion"
{
    Properties
    {
        [Header(Cushion Base Settings)]
        [MainColor] _BaseColor("Cushion Color (Blue)", Color) = (0.25, 0.45, 0.65, 1.0)
        _ShadowColor("Global Shadow Color", Color) = (0.15, 0.25, 0.4, 1.0)
        
        [Header(Seat Ambient Occlusion)]
        _SeatShadowColor("Seat Shadow Color", Color) = (0.1, 0.15, 0.25, 1.0)
        _SeatCenter("Seat Center (UV)", Vector) = (0.5, 0.5, 0.0, 0.0)
        _SeatShadowScale("Seat Shadow Scale (XY)", Vector) = (1.0, 1.0, 0.0, 0.0)
        _SeatShadowSize("Seat Shadow Size", Range(0.0, 1.5)) = 0.4
        _SeatShadowSoftness("Seat Shadow Softness", Range(0.01, 1.0)) = 0.3
        _SeatShadowIntensity("Seat Shadow Intensity", Range(0.0, 1.0)) = 0.7

        [Header(Fabric Fuzz Settings)]
        _FuzzColor("Fabric Fuzz Color (Light Blue)", Color) = (0.6, 0.75, 0.9, 1.0)
        _FuzzPower("Fuzz Fresnel Power", Range(0.5, 10.0)) = 3.0
        _FuzzIntensity("Fuzz Intensity", Range(0.0, 2.0)) = 0.8

        [Header(Dirt and Grunge Settings)]
        _DirtColor("Dirt Color (Brown/Mud)", Color) = (0.25, 0.22, 0.18, 1.0)
        _DirtScale("Dirt Noise Scale", Range(1.0, 50.0)) = 15.0
        _DirtThreshold("Dirt Threshold", Range(0.0, 1.0)) = 0.55
        
        // ★新規追加：汚れの境界をどれくらいぼかすか
        _DirtSoftness("Dirt Softness (Blur)", Range(0.001, 1.0)) = 0.1
        
        _DirtIntensity("Dirt Opacity", Range(0.0, 1.0)) = 0.85

        [Header(Fake Lighting Settings)]
        _FakeLightDir("Fake Light Direction (Local)", Vector) = (0.3, 1.0, -0.6, 0.0)
        _ShadowThreshold("Shadow Threshold", Range(-1.0, 1.0)) = 0.1
        _ShadowSoftness("Shadow Softness", Range(0.01, 1.0)) = 0.5
    }
    
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            Name "UnlitDirtyCushion"
            
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float3 normalOS    : TEXCOORD2;
                float3 viewDirWS   : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _ShadowColor;
                
                half4 _SeatShadowColor;
                float4 _SeatCenter;
                float4 _SeatShadowScale;
                half _SeatShadowSize;
                half _SeatShadowSoftness;
                half _SeatShadowIntensity;
                
                half4 _FuzzColor;
                half _FuzzPower;
                half _FuzzIntensity;

                half4 _DirtColor;
                half _DirtScale;
                half _DirtThreshold;
                half _DirtSoftness; // ★ 追加
                half _DirtIntensity;

                float4 _FakeLightDir;
                half _ShadowThreshold;
                half _ShadowSoftness;
            CBUFFER_END

            float hash(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            float valueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f); 
                return lerp(
                    lerp(hash(i + float2(0.0, 0.0)), hash(i + float2(1.0, 0.0)), f.x),
                    lerp(hash(i + float2(0.0, 1.0)), hash(i + float2(1.0, 1.0)), f.x), f.y);
            }

            float fbm(float2 p)
            {
                float v = 0.0;
                float a = 0.5;
                for (int i = 0; i < 3; i++)
                {
                    v += a * valueNoise(p);
                    p *= 2.0;
                    a *= 0.5;
                }
                return v;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                
                OUT.normalOS = IN.normalOS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(positionWS);
                
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half3 nWS = normalize(IN.normalWS);
                half3 nOS = normalize(IN.normalOS);
                half3 vWS = normalize(IN.viewDirWS);
                half3 lOS = normalize(_FakeLightDir.xyz);

                // ==========================================
                // 1. 汚れ（Dirt/Grunge）の計算
                // ==========================================
                float noiseVal = fbm(IN.uv * _DirtScale);
                
                // ★ 変更箇所：固定値だった 0.1 を _DirtSoftness に置き換えました
                float dirtMask = smoothstep(_DirtThreshold, _DirtThreshold - _DirtSoftness, noiseVal);
                
                half3 albedo = lerp(_BaseColor.rgb, _DirtColor.rgb, dirtMask * _DirtIntensity);

                // ==========================================
                // 2. 座面の凹み影 (Seat Ambient Occlusion)
                // ==========================================
                float2 centeredUV = (IN.uv - _SeatCenter.xy) * _SeatShadowScale.xy;
                float distToCenter = length(centeredUV);
                
                float seatMask = 1.0 - smoothstep(_SeatShadowSize - _SeatShadowSoftness, _SeatShadowSize, distToCenter);
                
                half3 darkenedSeat = albedo * _SeatShadowColor.rgb;
                albedo = lerp(albedo, darkenedSeat, seatMask * _SeatShadowIntensity);

                // ==========================================
                // 3. 柔らかい影の計算（布地表現）
                // ==========================================
                half NdotL = dot(nOS, lOS);
                half shadowMask = smoothstep(_ShadowThreshold - _ShadowSoftness, _ShadowThreshold + _ShadowSoftness, NdotL);
                
                half3 darkenedAlbedo = albedo * _ShadowColor.rgb;
                half3 litColor = lerp(darkenedAlbedo, albedo, shadowMask);

                // ==========================================
                // 4. 布の毛羽立ち（Fabric Fuzz / Fresnel）
                // ==========================================
                half fresnel = 1.0 - saturate(dot(nWS, vWS));
                fresnel = pow(fresnel, _FuzzPower);
                
                half3 fuzzEffect = _FuzzColor.rgb * fresnel * _FuzzIntensity * (shadowMask * 0.5 + 0.5);

                // ==========================================
                // 5. 最終合成
                // ==========================================
                half3 finalColor = litColor + fuzzEffect;


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif
                return half4(finalColor, 1.0);
            }
            ENDHLSL
        }
    }
}
