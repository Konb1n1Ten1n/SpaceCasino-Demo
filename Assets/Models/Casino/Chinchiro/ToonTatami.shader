Shader "Custom/Tatami_SmoothShadow"
{
    Properties
    {
        [Header(Tatami Wara Settings)]
        _BaseColor ("Tatami Base Color", Color) = (0.55, 0.65, 0.40, 1) // わら（い草）の基本色
        _WeaveColor ("Weave Line Color", Color) = (0.45, 0.55, 0.30, 1) // 畳目の線の色
        _WeaveScale ("Weave Scale (Density)", Float) = 150.0            // 畳目の細かさ
        
        // い草の溝（シマシマ）の線の太さを調整（模様の調整）
        _WeaveThickness ("Weave Line Offset", Range(-1.0, 1.0)) = 0.0 
        
        [Header(Border Settings)]
        _BorderColor ("Border Color", Color) = (0.1, 0.1, 0.1, 1)       // 縁（ヘリ）の色
        _BorderWidth ("Border Width", Range(0, 0.5)) = 0.08             // 縁の太さ

        [Header(Lighting Settings)]
        // トゥーンの境界調整は削除し、影の色（環境光的な役割）を調整できるように残します。
        _ShadowColor ("Shadow Color", Color) = (0.3, 0.4, 0.2, 1)       // 滑らかな影の色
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
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            // URPのシャドウ用マルチコンパイル（普通の影には必須）
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float3 normalWS : NORMAL;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _WeaveColor;
                half4 _ShadowColor;
                half4 _BorderColor;
                float _WeaveScale;
                float _WeaveThickness;
                float _BorderWidth;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.uv = IN.uv;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // --- 1. 畳（わらと縁）のプロシージャル生成（模様） ---
                // UVのY方向に対してサイン波を作り、step関数でパキッとした2値の横縞を作る
                // _WeaveThickness で線の太さを調整（模様）
                float weavePattern = sin(IN.uv.y * _WeaveScale) + _WeaveThickness;
                weavePattern = step(0.0, weavePattern); 
                
                // 畳（わら）のベース色と線の色を合成
                half3 tatamiAlbedo = lerp(_WeaveColor.rgb, _BaseColor.rgb, weavePattern);

                // UVのX方向の両端を縁として判定する（模様）
                float isBorder = step(IN.uv.x, _BorderWidth) + step(1.0 - _BorderWidth, IN.uv.x);
                isBorder = saturate(isBorder); // 値を0〜1にクランプ
                
                // 畳（わら）の面と縁の色を合成して最終的なアルベド（ベースカラー）を決定
                half3 albedo = lerp(tatamiAlbedo, _BorderColor.rgb, isBorder);

                // --- 2. 滑らかなライティング（普通の影） ---
                // 影の座標を計算してメインライトを取得
                #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                    float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                #else
                    float4 shadowCoord = float4(0, 0, 0, 0);
                #endif
                
                Light mainLight = GetMainLight(shadowCoord);
                
                // 光の向きと法線の内積 (NdotL) を計算。saturate(0〜1)することで滑らかなグラデーションを得る。
                // これが滑らかな拡散反射（Diffuse）ライティングとなる（Lambertライティングに近い）
                half NdotL = saturate(dot(normalize(IN.normalWS), mainLight.direction));
                
                // NdotL に シャドウマップの影(shadowAttenuation) を掛け合わせる。
                // これにより、光が当たっている部分にも滑らかな影が落ち、境界も滑らかになる。
                half lightIntensity = NdotL * mainLight.shadowAttenuation;
                
                // 日向の色（アルベド * ライト色）と日陰の色（アルベド * _ShadowColor）の計算
                // _ShadowColor を影の色（環境光の色）として扱い、滑らかに混ぜる。
                half3 litColor = albedo * mainLight.color;
                half3 shadowColor = albedo * _ShadowColor.rgb;
                
                // 滑らかなライティング値 (lightIntensity) を使って、日向と日陰を合成
                half3 finalColor = lerp(shadowColor, litColor, lightIntensity);

                return half4(finalColor, 1.0);
            }
            ENDHLSL
        }

        // --- ShadowCaster パス（他のオブジェクトに影を落とすために必要。滑らかな影でも重要） ---
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_shadowcaster

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
}