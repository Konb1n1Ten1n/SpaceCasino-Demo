Shader "Hidden/SpaceCasino/ScreenEffectsRim"
{
    Properties
    {
        _BaseMap("表面",2D)="white" {}
        _BaseColor("色",Color)=(1,1,1,1)
        _Cutoff("切り抜き",Float)=0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            ZWrite Off ZTest Equal Cull Back Blend One One
            HLSLPROGRAM
            #pragma vertex VertexMain
            #pragma fragment FragmentMain
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/Common/ScreenEffectsRim.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST, _BaseColor;
                float _Cutoff;
            CBUFFER_END
            struct Input { float3 positionOS:POSITION; float3 normalOS:NORMAL; float2 uv:TEXCOORD0; };
            struct Output { float4 positionCS:SV_POSITION; float3 positionWS:TEXCOORD0; float3 normalWS:TEXCOORD1; float2 uv:TEXCOORD2; };
            Output VertexMain(Input i)
            {
                Output o;
                o.positionWS=TransformObjectToWorld(i.positionOS); o.positionCS=TransformWorldToHClip(o.positionWS);
                o.normalWS=TransformObjectToWorldNormal(i.normalOS); o.uv=TRANSFORM_TEX(i.uv,_BaseMap); return o;
            }
            half4 FragmentMain(Output i):SV_Target
            {
                half4 baseColor=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv)*_BaseColor;
                clip(baseColor.a-_Cutoff);
                // 暗い材質でも輪郭だけは埋もれないよう、この追加パスの入力色を少し明るくする。
                half3 rimAlbedo=lerp(baseColor.rgb,half3(1,1,1),.35);
                return half4(ScreenEffectsRim(i.positionWS,i.normalWS,rimAlbedo),0);
            }
            ENDHLSL
        }
    }
}
