Shader "SpaceCasino/Slot/PolishedGoldTrim"
{
    Properties
    {
        [MainColor] _BaseColor("金の地色", Color) = (0.76, 0.48, 0.14, 1)
        _Metallic("金属度", Range(0, 1)) = 0.88
        _Smoothness("磨きの滑らかさ", Range(0, 1)) = 0.78
        _BrushStrength("細かな磨き目", Range(0, 0.1)) = 0.025
        _AmbientGold("暗部に残る金色", Range(0, 0.3)) = 0.1

        [Header(Subtle Sheen)]
        _SheenColor("流れる艶の色", Color) = (1, 0.79, 0.4, 1)
        _SheenStrength("艶の強さ", Range(0, 0.25)) = 0.1
        _FlowPeriod("艶が一巡する秒数", Range(4, 20)) = 8
        _FlowScale("艶の空間スケール", Range(0.1, 1)) = 0.38

        [Header(Presentation Compatibility)]
        [HDR] _RimColor("演出の発光色", Color) = (1, 0.706, 0.369, 1)
        _RimPower("演出の縁の鋭さ", Range(0.1, 10)) = 3
        _RimIntensity("演出の発光強度", Range(0, 5)) = 0.12
        _Color("従来のフェード互換（アルファのみ）", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        // 従来の枠と同じ描画順・フェードを維持する。
        Tags { "RenderType"="Transparent" "Queue"="Transparent-1" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite On
        Cull Back

        Pass
        {
            Name "GoldForward"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            #define _SURFACE_TYPE_TRANSPARENT 1
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _SheenColor;
                half4 _RimColor;
                half4 _Color;
                half _Metallic;
                half _Smoothness;
                half _BrushStrength;
                half _AmbientGold;
                half _SheenStrength;
                float _FlowPeriod;
                float _FlowScale;
                half _RimPower;
                half _RimIntensity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                half fogFactor : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.positionOS = input.positionOS.xyz;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.fogFactor = ComputeFogFactor(position.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                InputData lighting = (InputData)0;
                lighting.positionWS = input.positionWS;
                lighting.positionCS = input.positionCS;
                lighting.normalWS = NormalizeNormalPerPixel(input.normalWS);
                lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                lighting.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                lighting.bakedGI = SampleSH(lighting.normalWS);
                lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                lighting.shadowMask = half4(1, 1, 1, 1);

                // 遠景では磨き目を平均化し、細い枠が画素単位でちらつくのを抑える。
                float brushPhase = input.positionOS.y * 90.0 + input.positionOS.x * 2.0;
                half brushVisibility = 1.0 - smoothstep(0.2, 0.7, fwidth(brushPhase));
                half brush = sin(brushPhase * TWO_PI) * brushVisibility;

                // ローカル座標の連続した光沢帯。形状は動かさず、点滅やノイズスクロールは使わない。
                float flow = dot(input.positionOS.xy, float2(0.2, 1.0)) * _FlowScale - _Time.y / max(_FlowPeriod, 4.0);
                half sheen = pow(0.5 + 0.5 * cos(flow * TWO_PI), 12.0);
                half fresnel = pow(1.0 - saturate(dot(lighting.normalWS, lighting.viewDirectionWS)), max(_RimPower, 0.1));

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = _BaseColor.rgb;
                surface.metallic = _Metallic;
                surface.smoothness = saturate(_Smoothness + brush * _BrushStrength);
                surface.normalTS = half3(0, 0, 1);
                surface.occlusion = 1;
                surface.alpha = saturate(_Color.a * _BaseColor.a);
                surface.emission = _BaseColor.rgb * _AmbientGold
                    + _SheenColor.rgb * sheen * _SheenStrength
                    + _RimColor.rgb * fresnel * max(0, _RimIntensity);

                half4 color = UniversalFragmentPBR(lighting, surface);
                color.rgb = MixFog(color.rgb, input.fogFactor);
                color.a = surface.alpha;
                return color;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
