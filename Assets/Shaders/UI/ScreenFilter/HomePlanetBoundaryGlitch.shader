Shader "SpaceCasino/UI/HomePlanetBoundaryGlitch"
{
    Properties { _BoundaryIntensity ("境界強度", Range(0, 1)) = 0 }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            float _BoundaryIntensity;
            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1,311.7))) * 43758.5453); }
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float strength = saturate(_BoundaryIntensity);
                float tick = floor(_Time.y * 24);
                float band = Hash(float2(floor(uv.y * 90), tick));
                uv.x += (band - .5) * .09 * strength * strength * step(.6, band);
                float split = strength * (.001 + .007 * strength);
                half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(uv));
                color.r = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(uv + float2(split,0))).r;
                color.b = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(uv - float2(split,0))).b;
                float block = Hash(floor(uv * float2(70,40)) + tick);
                float scan = .5 + .5 * sin(uv.y * _ScreenParams.y * 3.14159);
                color.rgb *= 1 - scan * strength * .3;
                color.rgb = lerp(color.rgb, block.xxx, step(.94, block) * strength * .6);
                return color;
            }
            ENDHLSL
        }
        Pass
        {
            Name "LockedArea"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragArea
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            TEXTURE2D_X_FLOAT(_ActivityDepthTexture);
            float4 _ActivityOrigin, _ActivityCenter, _ActivityAppearance;
            float4 _ActivityFog, _ActivityFogColor;
            half4 FragArea(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                float depth = SAMPLE_TEXTURE2D_X(_ActivityDepthTexture, sampler_PointClamp, uv).r;
                #if UNITY_REVERSED_Z
                    if (depth < 0.00001) return color;
                #else
                    if (depth > 0.99999) return color;
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
                #endif
                // URPが描画時に確定した行列を使う。AddRenderPasses時点の行列は未初期化。
                float3 world = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                float3 offset = world - _ActivityOrigin.xyz;
                float radius = length(offset);
                // 別惑星と空を除く。建築物の高さは球面距離の計算に影響させない。
                if (radius < _ActivityOrigin.w * .5 || radius > _ActivityOrigin.w * 2) return color;
                float angle = acos(clamp(dot(offset / max(radius, .001), _ActivityCenter.xyz), -1, 1));
                float outside = (angle - _ActivityCenter.w) * _ActivityOrigin.w;
                if (_ActivityFog.x > .5)
                    color.rgb = lerp(color.rgb, _ActivityFogColor.rgb, _ActivityFog.z * smoothstep(0, max(.01, _ActivityFog.y), outside));
                else
                    color.rgb *= 1 - _ActivityAppearance.x * smoothstep(0, _ActivityAppearance.y, outside);
                return color;
            }
            ENDHLSL
        }
    }
}
