// カジノ惑星の海（FFT版）専用のキャプチャシェーダー。
// URP 標準の _CameraOpaqueTexture / _CameraDepthTexture がこのプロジェクトのシェーダーに
// 届かないため、CasinoPlanetSeaCaptureFeature が自前でコピーするときに使う。
// Pass 0 : 不透明＋スカイボックス描画後のカラーをそのままコピーする
// Pass 1 : 深度テクスチャの raw 値を線形視点深度[m]へ変換して R32_SFloat へ書く
Shader "Hidden/SpaceCasino/CasinoPlanetSeaCapture"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        ZTest Always
        ZWrite Off
        Cull Off

        Pass
        {
            Name "CasinoSeaCaptureColor"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragCaptureColor
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            half4 FragCaptureColor(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, input.texcoord, 0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "CasinoSeaCaptureDepth"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragCaptureDepth
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            // raw 深度 → 線形視点深度[m]。遠クリップに張り付いた画素（＝空）は
            // そのまま巨大値になるので、利用側は _ProjectionParams.z との比較で空を判別できる
            float FragCaptureDepth(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float rawDepth = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, input.texcoord, 0).r;
                return LinearEyeDepth(rawDepth, _ZBufferParams);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
