Shader "UI/GlobalBlurApplier"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }

        Cull Off
        Lighting Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct appdata_t
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float4 color : COLOR;
                float4 screenPos : TEXCOORD0;
            };

            float4 _Color;
            TEXTURE2D(_GlobalUIBlurTexture);
            SAMPLER(sampler_GlobalUIBlurTexture);

            v2f vert(appdata_t v)
            {
                v2f o;
                o.vertex = TransformObjectToHClip(v.vertex.xyz);
                // 画面上のピクセル位置を計算して取得
                o.screenPos = ComputeScreenPos(o.vertex);
                o.color = v.color * _Color;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                // w除算を行い、正しいスクリーンUV座標を取得
                float2 screenUV = i.screenPos.xy / i.screenPos.w;
                
                // ブラーテクスチャをサンプリング
                half4 blurColor = SAMPLE_TEXTURE2D(_GlobalUIBlurTexture, sampler_GlobalUIBlurTexture, screenUV);
                
                // Imageコンポーネントのカラー（アルファ値含む）と掛け合わせて出力
                return half4(blurColor.rgb * i.color.rgb, i.color.a);
            }
            ENDHLSL
        }
    }
}