Shader "Custom/SpeakerCone"
{
    Properties
    {
        [Header(Base Settings)]
        [MainTexture] _BaseMap("Base Map (Texture)", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color (スピーカーの色)", Color) = (0.75, 0.75, 0.8, 1.0)

        [Header(Realistic Local Lighting)]
        // ローカル基準での光が来る方向（本体のシェーダーと同じ数値にすると自然です）
        _LocalLightDir("Local Light Direction", Vector) = (-0.5, 1.0, 0.5, 0.0)
        _AmbientColor("Ambient Color (環境光/影の色)", Color) = (0.35, 0.35, 0.4, 1.0)
        
        [HDR] _HighlightColor("Highlight Color (光沢の色)", Color) = (1.0, 1.0, 1.0, 1.0)
        _Shininess("Glossiness (表面のツヤ・滑らかさ)", Range(1.0, 256.0)) = 30.0
        _SpecularIntensity("Specular Intensity (光沢の強さ)", Range(0.0, 5.0)) = 0.5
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
            Name "UnlitSpeakerCone"
            Tags { "LightMode" = "UniversalForward" } 

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalOS    : TEXCOORD1;
                float3 viewDirOS   : TEXCOORD2; // 視線ベクトル（ローカル空間）
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                
                float4 _LocalLightDir;
                half4 _AmbientColor;
                half4 _HighlightColor;
                float _Shininess;
                float _SpecularIntensity;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.normalOS = IN.normalOS;
                
                // オブジェクト(ローカル)空間のカメラ位置から、視線ベクトルを計算
                float3 cameraPosOS = TransformWorldToObject(_WorldSpaceCameraPos);
                OUT.viewDirOS = cameraPosOS - IN.positionOS.xyz;
                
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * _BaseColor;

                // 各種ベクトルの正規化
                float3 N = normalize(IN.normalOS);
                float3 L = normalize(_LocalLightDir.xyz);
                float3 V = normalize(IN.viewDirOS);
                float3 H = normalize(L + V); // ハーフベクトル

                // ----------------------------------------------------
                // 写実的な陰影計算 (Lambert Diffuse + Blinn-Phong Specular)
                // ----------------------------------------------------
                
                float NdotL = max(0.0, dot(N, L));
                
                // 拡散反射(Diffuse)
                float3 diffuse = texColor.rgb * lerp(_AmbientColor.rgb, float3(1.0, 1.0, 1.0), NdotL);

                // 鏡面反射(Specular)
                float NdotH = max(0.0, dot(N, H));
                float specularTerm = pow(NdotH, _Shininess) * _SpecularIntensity;
                
                // フレネル反射(フチがうっすら光る質感)
                float NdotV = max(0.0, dot(N, V));
                float fresnel = pow(1.0 - NdotV, 3.0) * 0.15;

                // ハイライトの加算
                float3 specular = _HighlightColor.rgb * (specularTerm + fresnel);

                // 最終合成
                float3 finalColor = diffuse + specular;


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif
                return half4(finalColor, texColor.a);
            }
            ENDHLSL
        }
    }
}
