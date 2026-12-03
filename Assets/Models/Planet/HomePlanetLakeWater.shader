Shader "SpaceCasino/HomePlanetLakeWater"
{
    Properties
    {
        _ShallowColor ("浅瀬の色", Color) = (0.35, 0.72, 0.78, 1)
        _DeepColor    ("深部の色", Color) = (0.05, 0.20, 0.38, 1)
        _RippleSpeed  ("さざ波の速さ", Range(0, 4)) = 0.6
        _RippleScale  ("さざ波の細かさ", Range(0.1, 20)) = 6.0
        _RippleStrength ("さざ波の強さ", Range(0, 1)) = 0.35
        _FresnelPower ("縁の明るさ", Range(0.5, 8)) = 3.0
        _SurfaceSmoothness ("水面の滑らかさ", Range(0, 1)) = 0.85
        _FadeIn("出現フェード", Range(0,1)) = 1
        // 段階アップ時に水面を「下から上げる」ための放射スケール。
        // 湖メッシュはオブジェクト空間の原点＝惑星中心を基準に組まれているので、
        // 頂点を原点方向へ縮めると水面が惑星中心側（＝低い水位）へ下がる。
        // _RiseT を 0→1 に動かすと _RiseFrom 倍から等倍へ戻り、水位が上がって見える。
        _RiseT("水位上昇の進捗", Range(0,1)) = 1
        _RiseFrom("上昇開始時の放射スケール", Range(0.5,1)) = 1

        [Header(Virtual Light)]
        // 編集時のプレビュー用。Play 中は地表位置基準の方向を使用する。
        _VirtualLightDir ("プレビュー用ライトの向き（ビュー空間）", Vector) = (-0.40, 0.60, 0.70, 0)

    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "ForwardLakeWater"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 color      : COLOR;
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _ShallowColor;
                float4 _DeepColor;
                float _RippleSpeed;
                float _RippleScale;
                float _RippleStrength;
                float _FresnelPower;
                float _SurfaceSmoothness;
                float _FadeIn;
                float _RiseT;
                float _RiseFrom;
                float4 _VirtualLightDir;
            CBUFFER_END

            // Play 中は地形と同じ地表位置基準の方向、編集時は従来のビュー空間方向。
            float4 _HomePlanetLightDirectionWS;

            float3 GetVirtualLightDirWS()
            {
                if (_HomePlanetLightDirectionWS.w > 0.5)
                    return SafeNormalize(_HomePlanetLightDirectionWS.xyz);
                float3 dirVS = SafeNormalize(_VirtualLightDir.xyz);
                return SafeNormalize(mul((float3x3)UNITY_MATRIX_I_V, dirVS));
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                // 惑星中心（オブジェクト原点）を基準に放射スケールして水位を上げ下げする。
                // _RiseT=1 のときは lerp が等倍を返すので通常描画と一致する。
                float riseScale = lerp(_RiseFrom, 1.0, saturate(_RiseT));
                float3 risenOS = IN.positionOS.xyz * riseScale;
                float3 posWS = TransformObjectToWorld(risenOS);
                OUT.positionWS = posWS;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float depth01 = saturate(IN.color.a);
                float3 baseCol = lerp(_ShallowColor.rgb, _DeepColor.rgb, depth01);

                float t = _Time.y * _RippleSpeed;
                float3 p = IN.positionWS * _RippleScale;
                float w = sin(p.x + t) * sin(p.z + t * 1.3) + sin(p.y * 1.7 - t * 0.8);
                float3 n = normalize(IN.normalWS + float3(w, 0, w) * _RippleStrength * 0.15);

                float3 lightDirWS = GetVirtualLightDirWS();
                float ndl = saturate(dot(n, lightDirWS)) * 0.5 + 0.5;
                float3 viewDir = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float fresnel = pow(1.0 - saturate(dot(n, viewDir)), _FresnelPower);
                half3 reflection = GlossyEnvironmentReflection(reflect(-viewDir, n), IN.positionWS,
                    1.0h - saturate(_SurfaceSmoothness), 1.0h, GetNormalizedScreenSpaceUV(IN.positionCS));
                float reflectance = 0.02 + 0.98 * fresnel;
                float3 lit = lerp(baseCol * ndl, reflection, saturate(reflectance));
                // 浅いほど透明にして岸辺を馴染ませる
                float alpha = lerp(0.30, 0.92, depth01);
                // 成長で水位が上がったとき、新しい水面を透明から出現させる
                alpha *= saturate(_FadeIn);
                return half4(lit, alpha);
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Unlit"
}
