Shader "Custom/CymbalUnlitReflection"
{
    Properties
    {
        [MainColor] _BaseColor("Base Color", Color) = (0.8, 0.7, 0.3, 1) // シンバルの基本色（真鍮色など）

        [Header(Fresnel)]
        _FresnelColor("Fresnel Color", Color) = (1, 1, 1, 1) // フレスネル光の色
        _FresnelPower("Fresnel Power", Range(0.1, 20)) = 5 // フレスネルの鋭さ（値が大きいほどエッジのみ光る）
        _FresnelStrength("Fresnel Strength", Range(0, 5)) = 1 // フレスネル光の強さ
        _Smoothness("Surface Smoothness", Range(0, 1)) = 0.92
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        LOD 100

        Pass
        {
            Name "UnlitToonReflectionFresnel"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #define SCREEN_EFFECTS_HAS_EXISTING_RIM
            #include "Assets/Shaders/PlanetObjectLighting.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"

            struct Attributes
            {
                float4 positionOS   : POSITION;
                float3 normalOS     : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS   : SV_POSITION;
                float3 normalWS     : TEXCOORD0;
                float3 viewDirWS    : TEXCOORD1;
                float3 positionWS   : TEXCOORD2;
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                
                // Fresnel
                float4 _FresnelColor;
                float _FresnelPower;
                float _FresnelStrength;
                float _Smoothness;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;

                VertexPositionInputs vertexInput = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normalInput = GetVertexNormalInputs(IN.normalOS, float4(0,0,0,0)); // タンジェントは不要なのでダミー

                OUT.positionCS = vertexInput.positionCS;
                OUT.normalWS = normalInput.normalWS;
                OUT.positionWS = vertexInput.positionWS;
                
                // ワールド空間での視線ベクトルを計算 (カメラ位置 - 頂点位置)
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS);

                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // 法線と視線ベクトルを正規化
                float3 normalWS = normalize(IN.normalWS);
                float3 viewDirWS = normalize(IN.viewDirWS);

                // --- フレスネル効果の計算 ---
                // 視線ベクトルと法線の内積を取り、1から引くことでエッジ部分を取得
                float fresnelTerm = 1.0 - saturate(dot(viewDirWS, normalWS));
                
                // 累乗して鋭さを調整し、強度を乗算
                float fresnelMask = pow(fresnelTerm, _FresnelPower);
                half3 fresnelLighting = _FresnelColor.rgb * fresnelMask * _FresnelStrength;

                // --- 最終出力の合成 ---
                // ベースカラーにフレスネル光を加算
                half4 finalColor = _BaseColor;
                // 輪郭の発光とは別に、金属面へ周囲の照明・景色を映す。
                half3 environment = GlossyEnvironmentReflection(reflect(-viewDirWS, normalWS),
                    IN.positionWS, 1.0h - saturate(_Smoothness), 1.0h,
                    GetNormalizedScreenSpaceUV(IN.positionCS));
                half3 reflectionTint = lerp(_BaseColor.rgb, half3(1, 1, 1),
                    pow(fresnelTerm, 5.0));
                finalColor.rgb = ApplyPlanetObjectLighting(_BaseColor.rgb,
                    IN.positionWS, normalWS, IN.positionCS) * 0.15h + environment * reflectionTint;
                finalColor.rgb += fresnelLighting;


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionCS);
                #endif
                return finalColor;
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
}
