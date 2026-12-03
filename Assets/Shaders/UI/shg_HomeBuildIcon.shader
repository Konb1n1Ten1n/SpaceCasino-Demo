Shader "Custom/shg_BackIcon"
{
    Properties
    {
        [PerRendererData] _MainTex("Sprite Texture", 2D) = "white" {}
        [Toggle] _OnSelect("On Select", Float) = 0
        _OutlineColor("Outline Color", Color) = (1, 1, 0, 1)
        _OutlineWidth("Outline Width", Range(0, 10)) = 2
        _OutlineBlur("Outline Blur", Range(0, 15)) = 3
        
        // Unity UI システム用
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        _ClipRect ("Clip Rect", Vector) = (-32767, -32767, 32767, 32767)
    }

    SubShader
    {
        Tags 
        { 
            "RenderType" = "Transparent" 
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderPipeline" = "UniversalPipeline"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        ColorMask [_ColorMask]
        Cull Off

        Pass
        {
            HLSLPROGRAM

            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float2 worldPosition : TEXCOORD1;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _MainTex_TexelSize;
                half4 _OutlineColor;
                half _OnSelect;
                half _OutlineWidth;
                half _OutlineBlur;
                float4 _ClipRect;
            CBUFFER_END

                        Varyings vert(Attributes IN)
            {
                Varyings OUT;

                float3 positionOS = IN.positionOS.xyz;
                float2 uv = IN.uv;

                // 常にUV座標を拡張（アウトライン有無に関わらず同じサイズを維持）
                float totalWidth = _OutlineWidth + _OutlineBlur;
                float2 texSize = _MainTex_TexelSize.zw;
                float2 expandRatio = 1.0 + (totalWidth * 2.0) / texSize;
                
                // UV座標を中心(0.5, 0.5)から拡張
                float2 centeredUV = uv - 0.5;
                uv = centeredUV * expandRatio + 0.5;

                OUT.worldPosition = IN.positionOS.xy;
                OUT.positionHCS = TransformObjectToHClip(positionOS);
                OUT.uv = TRANSFORM_TEX(uv, _MainTex);
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // RectMask2D クリッピング
                if (_ClipRect.x > IN.worldPosition.x || IN.worldPosition.x > _ClipRect.z ||
                    _ClipRect.y > IN.worldPosition.y || IN.worldPosition.y > _ClipRect.w)
                    discard;

                half4 baseColor = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                baseColor *= IN.color;
                
                // アウトラインが無効な場合は元の色を返す
                if (_OnSelect < 0.5)
                {
                    return baseColor;
                }

                // アウトライン検出用のサンプリング
                float2 texelSize = _MainTex_TexelSize.xy;
                const int samples = 16;
                const float PI2 = 6.28318530718;
                
                // 現在のピクセルがスプライトの外側かチェック
                float isOutside = 1.0 - step(0.01, baseColor.a);
                
                if (isOutside < 0.5)
                {
                    // スプライトの内側にいる場合は通常描画
                    return baseColor;
                }
                
                // アウトライン領域の計算（効率化版）
                float outlineAlpha = 0.0;
                float minDistance = 9999.0;
                
                float totalWidth = _OutlineWidth + _OutlineBlur;
                
                // 固定サンプル数で複数距離をサンプリング
                [unroll(16)]
                for (int i = 0; i < samples; i++)
                {
                    float angle = (float(i) / float(samples)) * PI2;
                    float2 direction = float2(cos(angle), sin(angle));
                    
                    // この方向で最も近いスプライトエッジまでの距離を探す
                    float currentDist = 0.0;
                    
                    [unroll(5)]
                    for (int step = 0; step < 5; step++)
                    {
                        float dist = totalWidth * (float(step) + 0.5) / 5.0;
                        float2 offset = direction * dist * texelSize;
                        half sampleAlpha = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv + offset).a;
                        
                        if (sampleAlpha > 0.01)
                        {
                            currentDist = dist;
                            break;
                        }
                    }
                    
                    // 距離が見つかった場合、フェードアウトを計算
                    if (currentDist > 0.0)
                    {
                        minDistance = min(minDistance, currentDist);
                        
                        // 距離に応じたフェードアウト
                        float fadeStart = _OutlineWidth;
                        float fadeEnd = _OutlineWidth + _OutlineBlur;
                        float fadeFactor = 1.0 - smoothstep(fadeStart, fadeEnd, currentDist);
                        
                        outlineAlpha = max(outlineAlpha, fadeFactor);
                    }
                }
                
                // アウトライン色の適用
                half4 outlineColor = _OutlineColor;
                outlineColor.a *= outlineAlpha;
                
                // ベース色とアウトラインを合成
                half4 finalColor = lerp(outlineColor, baseColor, baseColor.a);
                finalColor.a = max(baseColor.a, outlineColor.a);
                
                return finalColor;
            }
            ENDHLSL
        }
    }
}