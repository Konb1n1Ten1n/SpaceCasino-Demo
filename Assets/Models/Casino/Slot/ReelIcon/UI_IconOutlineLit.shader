Shader "Custom/UI_IconOutlineLit"
{
    Properties
    {
        [Header(Base Settings)]
        _MainTex ("Icon Texture", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _IconScale ("Icon Scale", Range(0.1, 3.0)) = 1.0 // ★追加：アイコンの拡大縮小

        [Space(10)]
        [Header(Border Settings)]
        [Enum(None, 0, Solid, 1, Gradient, 2)] _BorderType("Border Type", Float) = 0
        _BorderWidth ("Border Width", Range(0.0, 0.1)) = 0.02

        [Space(10)]
        [Header(Solid Border Settings)]
        [HDR] _SolidBorderColor ("Solid Border Color", Color) = (1, 1, 1, 1)

        [Space(10)]
        [Header(Gradient Border Settings (Clockwise))]
        [HDR] _ColorTopLeft ("Top Left Color", Color) = (1, 0, 0, 1)
        [HDR] _ColorTopRight ("Top Right Color", Color) = (0, 1, 0, 1)
        [HDR] _ColorBottomRight ("Bottom Right Color", Color) = (0, 0, 1, 1)
        [HDR] _ColorBottomLeft ("Bottom Left Color", Color) = (1, 1, 0, 1)
        _RotationSpeed ("Rotation Speed", Float) = 2.0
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
            Name "Unlit"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS   : POSITION;
                float2 uv           : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS  : SV_POSITION;
                float2 uv           : TEXCOORD0;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _BaseColor;
                float _IconScale; // ★追加
                float _BorderWidth;
                float _BorderType;
                float4 _SolidBorderColor;
                float4 _ColorTopLeft;
                float4 _ColorTopRight;
                float4 _ColorBottomRight;
                float4 _ColorBottomLeft;
                float _RotationSpeed;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                float2 baseUV = TRANSFORM_TEX(IN.uv, _MainTex);
                
                // ★追加：中心(0.5, 0.5)を基準にUVをスケーリングする
                OUT.uv = ((baseUV - 0.5) / _IconScale) + 0.5;
                
                return OUT;
            }

            float4 frag(Varyings IN) : SV_Target
            {
                float2 uv = IN.uv;

                // ★追加：UVが0〜1の範囲外ならマスクする（縮小時に画像端のピクセルが引き伸ばされるのを防ぐ）
                float uvMask = step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);

                // --- 1. ベーステクスチャのサンプリング ---
                float4 baseTexColor = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);
                float4 baseColor = baseTexColor * _BaseColor * uvMask; // ★マスクを適用
                float baseAlpha = baseColor.a;

                float maxAlpha = baseAlpha;
                float outlineMask = 0.0;
                float3 emissionColor = float3(0, 0, 0);
                float emissionAlpha = 0.0;

                // --- 2. 縁の判定（8方向サンプリング） ---
                if (_BorderType >= 1.0)
                {
                    float2 offsets[8] = {
                        float2(1, 0), float2(-1, 0), float2(0, 1), float2(0, -1),
                        float2(0.707, 0.707), float2(-0.707, 0.707), float2(0.707, -0.707), float2(-0.707, -0.707)
                    };

                    for (int i = 0; i < 8; i++)
                    {
                        float2 offsetUV = uv + offsets[i] * _BorderWidth;
                        // ★追加：オフセットしたUVも範囲外ならマスクしてサンプリング
                        float offsetMask = step(0.0, offsetUV.x) * step(offsetUV.x, 1.0) * step(0.0, offsetUV.y) * step(offsetUV.y, 1.0);
                        float sampledAlpha = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, offsetUV).a * offsetMask;
                        maxAlpha = max(maxAlpha, sampledAlpha);
                    }

                    outlineMask = saturate(maxAlpha - baseAlpha * 3.0);
                }

                // --- 3. 縁の色計算（Emission） ---
                if (_BorderType == 1.0)
                {
                    emissionColor = _SolidBorderColor.rgb;
                    emissionAlpha = _SolidBorderColor.a;
                }
                else if (_BorderType == 2.0)
                {
                    float s, c;
                    sincos(_Time.y * _RotationSpeed, s, c);
                    float2x2 rotMatrix = float2x2(c, -s, s, c);
                    float2 centeredUV = uv - 0.5;
                    float2 rotUV = mul(rotMatrix, centeredUV) + 0.5;

                    rotUV = saturate(rotUV);

                    float4 topColor = lerp(_ColorTopLeft, _ColorTopRight, rotUV.x);
                    float4 bottomColor = lerp(_ColorBottomLeft, _ColorBottomRight, rotUV.x);
                    float4 finalGradColor = lerp(topColor, bottomColor, rotUV.y);

                    emissionColor = finalGradColor.rgb;
                    emissionAlpha = finalGradColor.a;
                }

                // --- 4. 画像本体の色（ライティングの影響を完全に無視） ---
                float3 finalBaseRGB = baseColor.rgb;

                // --- 5. 最終合成 ---
                float3 finalRGB = lerp(finalBaseRGB, emissionColor, outlineMask);
                float finalAlpha = max(baseAlpha, outlineMask * emissionAlpha);

                return float4(finalRGB, finalAlpha);
            }
            ENDHLSL
        }
    }
    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}