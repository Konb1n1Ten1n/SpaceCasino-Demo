Shader "Hidden/SpaceCasino/ScreenEffectsComposite"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            TEXTURE2D_X_FLOAT(_ScreenEffectsDepth);
            float4 _ScreenLens;
            float EyeDepth(float2 uv)
            {
                return LinearEyeDepth(SAMPLE_TEXTURE2D_X_LOD(_ScreenEffectsDepth, sampler_PointClamp, uv, 0).r, _ZBufferParams);
            }
            half3 Scene(float2 uv) { return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture,sampler_LinearClamp,saturate(uv),0).rgb; }
            half3 LensScene(float2 uv)
            {
                half3 color = Scene(uv);
                float depth = EyeDepth(uv);
                if (_ScreenLens.y > 0)
                {
                    float blur = smoothstep(_ScreenLens.z, _ScreenLens.z+max(.1,_ScreenLens.w),depth);
                    float2 stepUv = _BlitTexture_TexelSize.xy * _ScreenLens.y;
                    half3 sum=color; float weight=1;
                    for(int y=-2;y<=2;y++) for(int x=-2;x<=2;x++)
                    {
                        if(x==0 && y==0) continue;
                        float2 q=saturate(uv+float2(x,y)*stepUv);
                        float w=smoothstep(_ScreenLens.z,_ScreenLens.z+max(.1,_ScreenLens.w),EyeDepth(q));
                        sum+=Scene(q)*w; weight+=w;
                    }
                    color=lerp(color,sum/weight,blur);
                }
                return color;
            }
            half4 Frag(Varyings i):SV_Target
            {
                float2 uv=i.texcoord;
                half3 color=LensScene(uv);
                float2 radial=uv-.5;
                float2 offset=radial*dot(radial,radial)*4*_ScreenLens.x*_BlitTexture_TexelSize.xy;
                if (_ScreenLens.x>0)
                {
                    color.r=LensScene(uv+offset).r;
                    color.b=LensScene(uv-offset).b;
                }
                return half4(color,1);
            }
            ENDHLSL
        }
    }
}
