Shader "Custom/UnlitMetallicConstant"
{
    Properties
    {
        [MainColor] _BaseColor("Base Color", Color) = (0.7, 0.75, 0.8, 1) // 金属の基本色（シルバー系の初期値）
        
        [Header(Environment Reflection)]
        _EnvTopColor("Environment Top Color", Color) = (0.9, 0.95, 1.0, 1) // 空の反射色（明るい）
        _EnvBottomColor("Environment Bottom Color", Color) = (0.1, 0.1, 0.1, 1) // 地面の反射色（暗い）
        _EnvIntensity("Environment Intensity", Range(0, 3)) = 1.0 // 環境反射の強さ
        
        [Header(Constant Highlight)]
        _LightDirection("Light Direction (X,Y,Z)", Vector) = (0.5, 1.0, -0.5, 0) // 固定の光の方向
        _HighlightColor("Highlight Color", Color) = (1, 1, 1, 1) // ハイライトの色
        _Shininess("Shininess (Metallic)", Range(1, 256)) = 128 // ハイライトの鋭さ（値が大きいほど鋭く、金属らしい）
        _HighlightIntensity("Highlight Intensity", Range(0, 5)) = 1.5 // ハイライトの強さ
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        LOD 100

        Pass
        {
            Name "UnlitMetallic"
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
                float3 lightDirWS   : TEXCOORD2;
                float3 positionWS   : TEXCOORD3;
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                
                float4 _EnvTopColor;
                float4 _EnvBottomColor;
                float _EnvIntensity;

                float4 _LightDirection;
                float4 _HighlightColor;
                float _Shininess;
                float _HighlightIntensity;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;

                VertexPositionInputs vertexInput = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normalInput = GetVertexNormalInputs(IN.normalOS, float4(0,0,0,0));

                OUT.positionCS = vertexInput.positionCS;
                OUT.normalWS = normalInput.normalWS;
                OUT.positionWS = vertexInput.positionWS;
                
                // ワールド空間での視線ベクトル
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS);

                // _LightDirection はマテリアル定数のため、頂点シェーダーで1回だけ正規化する
                OUT.lightDirWS = normalize(_LightDirection.xyz);

                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 normalWS = normalize(IN.normalWS);
                float3 viewDirWS = normalize(IN.viewDirWS);

                // ==========================================
                // 1. 光沢の粗さに合わせて周囲の景色を反射する
                // ==========================================
                // 視線が表面で反射したベクトルを計算
                float3 reflectionWS = reflect(-viewDirWS, normalWS);
                
                half roughness = saturate(sqrt(2.0 / (_Shininess + 2.0)));
                half3 envColor = GlossyEnvironmentReflection(reflectionWS, IN.positionWS,
                    roughness, 1.0, GetNormalizedScreenSpaceUV(IN.positionCS)) * _EnvIntensity;
                
                // ベースカラーに環境反射を掛け合わせて、金属的な地の色を生成
                half3 metallicAlbedo = _BaseColor.rgb * envColor;


                // ==========================================
                // 2. 一定方向からのハイライト
                // ==========================================
                float3 lightDirWS = IN.lightDirWS; // 頂点シェーダーで正規化済み
                
                // ハーフベクトル (視線とライトの中間)
                float3 halfDirWS = normalize(lightDirWS + viewDirWS);
                
                // 法線とハーフベクトルの内積でハイライトを計算 (Blinn-Phong)
                float NdotH = saturate(dot(normalWS, halfDirWS));
                float specular = pow(NdotH, _Shininess);
                
                half3 highlight = _HighlightColor.rgb * specular * _HighlightIntensity;


                // ==========================================
                // 3. 最終合成
                // ==========================================
                half3 finalColor = metallicAlbedo + highlight
                    + ScreenEffectsRim(IN.positionWS, normalWS, _BaseColor.rgb);


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionCS);
                #endif
                return half4(finalColor, 1.0);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
}
