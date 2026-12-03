Shader "Custom/Rack"
{
    Properties
    {
        [MainColor] _BaseColor("Base Color", Color) = (0.1, 0.1, 0.1, 1.0)

        [Header(Fresnel Settings)]
        [HDR] _FresnelColor("Fresnel Color", Color) = (0.0, 0.8, 1.0, 1.0)
        _FresnelPower("Fresnel Power", Range(0.1, 10.0)) = 3.0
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
            Name "UnlitFresnel"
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
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS    : TEXCOORD0;
                float3 viewDirWS   : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _FresnelColor;
                float _FresnelPower;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                
                // オブジェクト空間の頂点座標をクリップ空間に変換
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);

                // フレスネル計算を正確に行うため、法線をワールド空間に変換
                VertexNormalInputs normalInput = GetVertexNormalInputs(IN.normalOS);
                OUT.normalWS = normalInput.normalWS;

                // 視線ベクトル（カメラから頂点への向き）をワールド空間で取得
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(positionWS);

                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                // 法線と視線ベクトルを正規化
                float3 N = normalize(IN.normalWS);
                float3 V = normalize(IN.viewDirWS);

                // 内積（ドット積）を計算し、0.0 ～ 1.0 の範囲に収める（saturate）
                // 正面から見ている面ほど 1.0 に近づき、側面ほど 0.0 に近づく
                float NdotV = saturate(dot(N, V));

                // フレスネル効果の計算
                // (1.0 - NdotV) により、側面ほど値が大きくなるように反転させ、累乗でフチの細さを調整
                float fresnelTerm = pow(1.0 - NdotV, _FresnelPower);

                // アンリットなベースカラーに、フレスネルの発光カラーを加算する
                float3 finalColor = _BaseColor.rgb + (fresnelTerm * _FresnelColor.rgb);


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif
                return half4(finalColor, _BaseColor.a);
            }
            ENDHLSL
        }
    }
}
