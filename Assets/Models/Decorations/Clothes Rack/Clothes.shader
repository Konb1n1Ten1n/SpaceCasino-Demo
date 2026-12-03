Shader "Custom/Clothes"
{
    Properties
    {
        [Header(Base Fabric)]
        [MainTexture] _BaseMap("Base Texture (模様・ロゴなど)", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color (布の基本色)", Color) = (0.1, 0.05, 0.2, 1.0)
        
        [Header(Lighting)]
        _LightDir("Custom Light Direction", Vector) = (-0.5, 1.0, 0.5, 0.0)
        _AmbientColor("Ambient Color (影の色)", Color) = (0.05, 0.05, 0.08, 1.0)

        [Header(Holographic Silk)]
        _IridescentIntensity("Hologram Intensity (偏光の強さ)", Range(0.0, 2.0)) = 1.0
        _IridescentSpeed("Color Shift Speed (色が変化する速度)", Range(0.0, 5.0)) = 0.5
        
        [Header(Cosmic Sequins)]
        [HDR] _GlitterColor("Glitter Color (ラメの色)", Color) = (2.0, 1.8, 0.8, 1.0)
        _GlitterDensity("Glitter Density (ラメの細かさ)", Range(10.0, 500.0)) = 250.0
        _GlitterThreshold("Glitter Threshold (ラメの少なさ)", Range(0.9, 1.0)) = 0.98

        [Header(Neon Rim)]
        [HDR] _RimColor("Neon Rim Color (フチの発光色)", Color) = (0.2, 1.5, 2.0, 1.0)
        _RimPower("Rim Power (フチの発光の細さ)", Range(0.5, 8.0)) = 3.0
    }

    SubShader
    {
        Tags 
        { 
            "RenderType" = "Opaque" 
            "RenderPipeline" = "UniversalPipeline" 
            "Queue" = "Geometry" 
        }
        LOD 100

        Pass
        {
            Name "UnlitSpaceCasinoCloth"
            Tags { "LightMode" = "UniversalForward" } 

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
                float3 normalOS    : TEXCOORD1;
                float3 viewDirOS   : TEXCOORD2;
                float3 localPos    : TEXCOORD3;
                float3 lightDirOS   : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                
                float4 _LightDir;
                half4 _AmbientColor;
                
                float _IridescentIntensity;
                float _IridescentSpeed;
                
                half4 _GlitterColor;
                float _GlitterDensity;
                float _GlitterThreshold;
                
                half4 _RimColor;
                float _RimPower;
            CBUFFER_END

            // --- 疑似乱数 (星屑ラメ用) ---
            float hash(float3 p)
            {
                return frac(sin(dot(p, float3(12.9898, 78.233, 45.164))) * 43758.5453123);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.normalOS = IN.normalOS;
                
                float3 cameraPosOS = TransformWorldToObject(_WorldSpaceCameraPos);
                OUT.viewDirOS = cameraPosOS - IN.positionOS.xyz;
                OUT.localPos = IN.positionOS.xyz;
                // _LightDir はマテリアル定数のため、頂点シェーダーで1回だけ正規化する
                OUT.lightDirOS = normalize(_LightDir.xyz);
                
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                // テクスチャとベースカラー
                half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                float3 baseDiffuse = texColor.rgb * _BaseColor.rgb;

                // 法線、ライト、視線ベクトルの計算
                float3 N = normalize(IN.normalOS);
                float3 L = IN.lightDirOS; // 頂点シェーダーで正規化済み
                float3 V = normalize(IN.viewDirOS);
                
                float NdotL = max(0.0, dot(N, L));
                float NdotV = max(0.0, dot(N, V));

                // ----------------------------------------------------
                // 1. Basic Shading (布の基本の陰影)
                // ----------------------------------------------------
                float3 diffuse = baseDiffuse * lerp(_AmbientColor.rgb, float3(1.0, 1.0, 1.0), NdotL);

                // ----------------------------------------------------
                // 2. Holographic Silk (偏光シルク)
                // ----------------------------------------------------
                float iridescencePhase = NdotV * 5.0 + _Time.y * _IridescentSpeed;
                float3 hologramColor = cos(iridescencePhase + float3(0.0, 2.0, 4.0)) * 0.5 + 0.5;
                
                float silkMask = pow(1.0 - NdotV, 1.5);
                float3 holographicSilk = hologramColor * baseDiffuse * silkMask * _IridescentIntensity;

                // ----------------------------------------------------
                // 3. Cosmic Sequins (星屑のラメ)
                // ----------------------------------------------------
                float3 grid = floor(IN.localPos * _GlitterDensity);
                float glitterNoise = hash(grid);
                
                float glitterMask = step(_GlitterThreshold, glitterNoise);
                
                float twinkle = sin(_Time.y * 10.0 + glitterNoise * 100.0 + NdotV * 20.0) * 0.5 + 0.5;
                float3 sequins = glitterMask * twinkle * _GlitterColor.rgb * (NdotL * 0.5 + 0.5);

                // ----------------------------------------------------
                // 4. Neon Rim (ネオン風のリムライト)
                // ----------------------------------------------------
                float rim = pow(1.0 - NdotV, _RimPower);
                float3 neonRim = rim * _RimColor.rgb;

                // ----------------------------------------------------
                // 5. 最終合成
                // ----------------------------------------------------
                float3 finalColor = diffuse + holographicSilk + sequins + neonRim;


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif
                return half4(finalColor, texColor.a);
            }
            ENDHLSL
        }
    }
}
