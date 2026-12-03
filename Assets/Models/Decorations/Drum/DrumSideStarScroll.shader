Shader "Custom/DrumSideStarScroll"
{
    Properties
    {
        [MainColor] _BaseColor("Base Color", Color) = (0.2, 0.3, 0.5, 1) // ドラム側面の基本色
        
        [Header(Procedural Star Settings)]
        [HDR] _StarColor("Star Color", Color) = (1, 0.9, 0.5, 1) // 流れ星と尾の色（HDRで発光感を出す）
        _ScrollSpeed("Scroll Speed", Float) = 0.5 // スクロール速度（＋で左、－で右に流れます）
        
        _StarDensity("Star Count (U Tiling)", Range(1, 10)) = 3 // 一周する星の数
        _StarRowCount("Star Row Count (V Tiling)", Range(1, 10)) = 1 // 縦に並ぶ星の列数
        _StarVerticalOffset("Star Vertical Offset", Range(-1.0, 1.0)) = 0.0 // 星の縦位置の調整
        _StarSize("Star Size", Range(0.01, 0.3)) = 0.1 // 星の大きさ
        _TailLength("Tail Length", Range(0.1, 1.0)) = 0.6 // 尾の長さ
        _AspectCorrection("Aspect Correction", Float) = 1.0 // 星が縦横に歪む場合の比率補正
    }

    SubShader
    {
        // 不透明オブジェクトとして描画するためのタグ設定
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        LOD 100

        Pass
        {
            Name "UnlitProceduralStarScroll"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"

            struct Attributes
            {
                float4 positionOS   : POSITION;
                float2 uv           : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS   : SV_POSITION;
                float2 uv           : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _StarColor;
                float _ScrollSpeed;
                float _StarDensity;
                float _StarRowCount;
                float _StarVerticalOffset;
                float _StarSize;
                float _TailLength;
                float _AspectCorrection;
            CBUFFER_END

            // 五芒星のSDF (Signed Distance Field) 関数
            float sdStar5(float2 p, float r, float rf)
            {
                const float2 k1 = float2(0.809016994375, -0.587785252292); // pi/5
                const float2 k2 = float2(-k1.x, k1.y);
                p.x = abs(p.x);
                p -= 2.0 * max(dot(k1, p), 0.0) * k1;
                p -= 2.0 * max(dot(k2, p), 0.0) * k2;
                p.x = abs(p.x);
                p.y -= r;
                float2 ba = rf * float2(-k1.y, k1.x) - float2(0.0, 1.0);
                float h = clamp(dot(p, ba) / dot(ba, ba), 0.0, r);
                return length(p - ba * h) * sign(p.y * ba.x - p.x * ba.y);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs vertexInput = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = vertexInput.positionCS;
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 uv = IN.uv;

                // スクロールの適用
                uv.x += _Time.y * _ScrollSpeed;

                // 縦位置のオフセット適用
                uv.y += _StarVerticalOffset;
                
                // タイリング (U方向に星の数、V方向に列の数だけ分割)
                // 整数で丸めることで、円柱を一周したときのつなぎ目をシームレスにします
                float2 localUV = frac(uv * float2(round(_StarDensity), round(_StarRowCount)));

                // 進行方向に応じてUVを反転し、計算用の共通空間(右向き)に揃える
                // step(0.0, x) は x==0 のとき 1 を返すため、sign()+分岐補正と同じ結果になる
                localUV.x = lerp(localUV.x, 1.0 - localUV.x, step(0.0, _ScrollSpeed));

                // アスペクト比補正 (ドラムのUV展開によって星が歪むのを防ぐ)
                localUV.y = (localUV.y - 0.5) * _AspectCorrection + 0.5;

                // --- 1. 星本体の描画 ---
                float2 starCenter = float2(0.8, 0.5); // セル内の星の中心位置
                float2 p = localUV - starCenter;

                // SDFの星は上を向いているため、進行方向(右)に向けるために-90度回転
                float2x2 rot = float2x2(0.0, 1.0, -1.0, 0.0);
                float2 rp = mul(rot, p);

                float rf = 0.381966; // 黄金比に基づく五芒星の形状比率
                float starDist = sdStar5(rp, _StarSize, rf);
                float starMask = smoothstep(0.01, 0.0, starDist); // アンチエイリアス

                // --- 2. トレイル（尾）の描画 ---
                float tailDistX = starCenter.x - localUV.x; // 星より後方ならプラス
                float isTail = step(0.0, tailDistX); // 後方領域のみ1になるマスク
                
                // 尾の中での位置 (0.0=星側, 1.0=尾の先)
                float tailX = saturate(tailDistX / _TailLength); 
                
                // 尾の太さ (星に近いほど太く、遠いほど細く)
                float tailWidth = lerp(_StarSize * 0.4, 0.0, tailX);
                float tailDistY = abs(localUV.y - 0.5);
                
                // 尾の形状を描画し、先に行くほど透明にフェードアウトさせる
                float tailMask = smoothstep(tailWidth + 0.01, tailWidth, tailDistY);
                tailMask *= smoothstep(1.0, 0.0, tailX);
                tailMask *= isTail;

                // 星本体とトレイルを合成
                float finalMask = max(starMask, tailMask);

                // --- 3. 最終的な色の計算 ---
                // ベースカラーに、マスクで抜いた発光色を加算
                half3 finalColor = _BaseColor.rgb + (_StarColor.rgb * finalMask);


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionCS);
                #endif
                return half4(finalColor, 1.0);
            }
            ENDHLSL
        }
    }
}
