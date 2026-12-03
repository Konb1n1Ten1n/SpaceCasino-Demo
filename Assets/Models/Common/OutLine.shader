Shader "Custom/OutLine"
{
    Properties
    {
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        [MainTexture] _BaseMap("Base Map", 2D) = "white"{}
        
        _OutlineColor("Outline Color", Color) = (0, 0, 0, 1)
        _OutlineWidth("Outline Width", Range(0, 0.1)) = 0.01
        [Toggle] _EnableOutline("Enable Outline", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }

        // アウトラインパス
        Pass
        {
            Name "Outline"
            Cull Front
            
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature _ENABLEOUTLINE_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _BaseMap_ST;
                half4 _OutlineColor;
                float _OutlineWidth;
                float _EnableOutline;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                
                #ifdef _ENABLEOUTLINE_ON
                    // 頂点カラーからスムーズ法線を取得（0～1 → -1～1）
                    float3 smoothNormalTS = IN.color.xyz * 2.0 - 1.0;
                    
                    // タンジェント空間からオブジェクト空間に変換
                    float3 normalOS = normalize(IN.normalOS);
                    float3 tangentOS = normalize(IN.tangentOS.xyz);
                    float3 bitangentOS = cross(normalOS, tangentOS) * IN.tangentOS.w;
                    
                    float3x3 TBN = float3x3(tangentOS, bitangentOS, normalOS);
                    float3 smoothNormalOS = mul(smoothNormalTS, TBN);
                    
                    // スムーズ法線方向に頂点を膨張
                    float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                    float3 smoothNormalWS = TransformObjectToWorldNormal(smoothNormalOS);
                    positionWS += normalize(smoothNormalWS) * _OutlineWidth;
                    
                    OUT.positionHCS = TransformWorldToHClip(positionWS);
                #else
                    // アウトライン無効時は描画しない（画面外に配置）
                    OUT.positionHCS = float4(0, 0, 0, -1);
                #endif
                
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                #ifdef _ENABLEOUTLINE_ON
                    return _OutlineColor;
                #else
                    discard;
                    return half4(0, 0, 0, 0);
                #endif
            }
            ENDHLSL
        }

        // 通常描画パス
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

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
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _BaseMap_ST;
                half4 _OutlineColor;
                float _OutlineWidth;
                float _EnableOutline;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 baseColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * _BaseColor;
                
                // シンプルなライティング
                Light mainLight = GetMainLight();
                float3 normalWS = normalize(IN.normalWS);
                float ndotl = saturate(dot(normalWS, mainLight.direction));
                float3 lighting = mainLight.color * ndotl + float3(0.3, 0.3, 0.3);
                
                return half4(baseColor.rgb * lighting, baseColor.a);
            }
            ENDHLSL
        }
    }
}
