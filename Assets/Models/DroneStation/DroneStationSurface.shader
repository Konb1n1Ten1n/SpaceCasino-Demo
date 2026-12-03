// ドローンステーション（プレイヤー拠点）外装用プロシージャルシェーダー。
// スペースエイジ万博風（クリーム白＋アンバー帯）を「廃墟一歩手前」まで経年劣化させる。
// テクスチャ不要：退色ムラ／アクセント帯の掠れ／塗装剥げ／雨だれ錆／接地部の砂汚れを
// すべてオブジェクト空間の3Dノイズで生成する（FBXの簡易UVに依存しない）。
// エミッションは静的（アニメーションなし）。窓マテリアル（DS_Glass）でのみ使用する。
Shader "Custom/SpaceCasino/DroneStationSurface"
{
    Properties
    {
        // ─────────────────────────────────────────────────────────
        // ベース（PBR）
        // ─────────────────────────────────────────────────────────
        [Header(Base)]
        [MainColor] _BaseColor("Base Color", Color) = (0.90, 0.86, 0.78, 1)
        _Metallic("Metallic", Range(0, 1)) = 0.05
        _Smoothness("Smoothness", Range(0, 1)) = 0.35

        // ─────────────────────────────────────────────────────────
        // 退色ムラ（日焼け・色あせ）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Sun Fade)]
        _FadeColor("Fade Color", Color) = (0.72, 0.66, 0.54, 1)
        _FadeStrength("Fade Strength", Range(0, 1)) = 0.6
        _FadeScale("Fade Noise Scale", Range(0.05, 4)) = 0.35

        // ─────────────────────────────────────────────────────────
        // アクセント帯（オブジェクト空間Y基準の塗装ライン。Strength=0 で無効）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Accent Band)]
        _AccentColor("Accent Color", Color) = (0.91, 0.59, 0.29, 1)
        _BandCenter("Band Center (Local Y)", Float) = 4.2
        _BandHalfWidth("Band Half Width", Range(0, 3)) = 0.45
        _BandFeather("Band Feather", Range(0.01, 1)) = 0.1
        _BandWear("Band Paint Wear", Range(0, 1)) = 0.45
        _BandStrength("Band Strength", Range(0, 1)) = 0

        // ─────────────────────────────────────────────────────────
        // 塗装剥げ（下地金属の露出）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Paint Peel)]
        _PeelColor("Peel Undercoat Color", Color) = (0.32, 0.30, 0.28, 1)
        _PeelMetallic("Peel Metallic", Range(0, 1)) = 0.75
        _PeelSmoothness("Peel Smoothness", Range(0, 1)) = 0.5
        _PeelScale("Peel Noise Scale", Range(0.1, 8)) = 1.4
        _PeelAmount("Peel Amount", Range(0, 1)) = 0.2

        // ─────────────────────────────────────────────────────────
        // 錆（垂直面の雨だれ＋塗装剥げ縁）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Rust Streaks)]
        _RustColor("Rust Color", Color) = (0.42, 0.20, 0.10, 1)
        _RustAmount("Rust Amount", Range(0, 1)) = 0.5
        _RustScale("Rust Noise Scale", Range(0.1, 8)) = 1.2

        // ─────────────────────────────────────────────────────────
        // 砂汚れ（接地部の巻き上げ＋上向き面の砂埃）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Ground Dirt)]
        _DirtColor("Dirt Color", Color) = (0.35, 0.30, 0.22, 1)
        _DirtHeight("Dirt Height (Local Y)", Float) = 0.7
        _DirtFeather("Dirt Feather", Range(0.1, 5)) = 1.6
        _DirtStrength("Dirt Strength", Range(0, 1)) = 0.85
        _DustStrength("Top Dust Strength", Range(0, 1)) = 0.4

        // ─────────────────────────────────────────────────────────
        // エミッション（静的。窓の暖色発光用。ヤニ汚れノイズで斑にできる）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Static Emission)]
        [HDR] _EmissionColor("Emission Color", Color) = (0, 0, 0, 1)
        _EmissionGrime("Emission Grime Amount", Range(0, 1)) = 0.5
        _GrimeScale("Grime Noise Scale", Range(0.1, 10)) = 2.5
    }

    SubShader
    {
        Tags
        {
            "RenderType"     = "Opaque"
            "Queue"          = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // SRP Batcher 互換のため全パスで同一の UnityPerMaterial CBUFFER を共有する
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half  _Metallic;
            half  _Smoothness;
            half4 _FadeColor;
            half  _FadeStrength;
            half  _FadeScale;
            half4 _AccentColor;
            float _BandCenter;
            half  _BandHalfWidth;
            half  _BandFeather;
            half  _BandWear;
            half  _BandStrength;
            half4 _PeelColor;
            half  _PeelMetallic;
            half  _PeelSmoothness;
            half  _PeelScale;
            half  _PeelAmount;
            half4 _RustColor;
            half  _RustAmount;
            half  _RustScale;
            half4 _DirtColor;
            float _DirtHeight;
            half  _DirtFeather;
            half  _DirtStrength;
            half  _DustStrength;
            half4 _EmissionColor;
            half  _EmissionGrime;
            half  _GrimeScale;
        CBUFFER_END

        // ── 3Dハッシュ値ノイズ（静的・テクスチャ不要） ──
        float Hash31(float3 p)
        {
            p = frac(p * 0.1031);
            p += dot(p, p.yzx + 33.33);
            return frac((p.x + p.y) * p.z);
        }

        float ValueNoise3(float3 p)
        {
            float3 i = floor(p);
            float3 f = frac(p);
            f = f * f * (3.0 - 2.0 * f);
            float n000 = Hash31(i);
            float n100 = Hash31(i + float3(1, 0, 0));
            float n010 = Hash31(i + float3(0, 1, 0));
            float n110 = Hash31(i + float3(1, 1, 0));
            float n001 = Hash31(i + float3(0, 0, 1));
            float n101 = Hash31(i + float3(1, 0, 1));
            float n011 = Hash31(i + float3(0, 1, 1));
            float n111 = Hash31(i + float3(1, 1, 1));
            float nx00 = lerp(n000, n100, f.x);
            float nx10 = lerp(n010, n110, f.x);
            float nx01 = lerp(n001, n101, f.x);
            float nx11 = lerp(n011, n111, f.x);
            return lerp(lerp(nx00, nx10, f.y), lerp(nx01, nx11, f.y), f.z);
        }

        // 3オクターブFBM。戻り値はおよそ0〜0.875なので 1.143 倍で正規化して使う
        float Fbm3(float3 p)
        {
            float v = 0.0;
            float a = 0.5;
            [unroll]
            for (int k = 0; k < 3; k++)
            {
                v += a * ValueNoise3(p);
                p = p * 2.13 + 17.7;
                a *= 0.5;
            }
            return v * 1.143;
        }
        ENDHLSL

        // ─────────────────────────────────────────────────────────
        // ForwardLit
        // ─────────────────────────────────────────────────────────
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                float3 normalOS   : TEXCOORD3;
                float  fogFactor  : TEXCOORD4;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS);

                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS   = normInputs.normalWS;
                output.positionOS = input.positionOS.xyz;
                output.normalOS   = input.normalOS;
                output.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 posOS = input.positionOS;
                float3 nOS   = normalize(input.normalOS);
                float3 normalWS  = normalize(input.normalWS);
                float3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                // ── 退色ムラ（低周波ノイズで日焼け・色あせを混ぜる） ──
                float fadeN = Fbm3(posOS * _FadeScale);
                half3 albedo = lerp(_BaseColor.rgb, _FadeColor.rgb,
                                    smoothstep(0.2, 0.8, fadeN) * _FadeStrength);

                // ── アクセント帯（Y高さ基準の塗装ライン。ノイズ閾値で塗装の掠れを表現） ──
                float bandDist = abs(posOS.y - _BandCenter);
                float band = 1.0 - smoothstep(_BandHalfWidth, _BandHalfWidth + _BandFeather, bandDist);
                float bandNoise = Fbm3(posOS * 1.8 + 31.0);
                band *= smoothstep(_BandWear - 0.18, _BandWear + 0.18, bandNoise);
                band *= _BandStrength;
                albedo = lerp(albedo, _AccentColor.rgb, band);

                // ── 塗装剥げ（閾値超えで下地金属を露出。縁は錆の呼び水にする） ──
                float peelN = Fbm3(posOS * _PeelScale + 7.3);
                float peelTh = 1.0 - _PeelAmount;
                float peel = smoothstep(peelTh, peelTh + 0.06, peelN);
                float peelEdge = smoothstep(peelTh - 0.10, peelTh, peelN) * (1.0 - peel);
                albedo = lerp(albedo, _PeelColor.rgb, peel);
                half metallic   = lerp(_Metallic, _PeelMetallic, peel);
                half smoothness = lerp(_Smoothness, _PeelSmoothness, peel);

                // ── 錆（Y方向に引き伸ばしたノイズ＝雨だれ。垂直面ほど強く乗る） ──
                float vertical = 1.0 - abs(nOS.y);
                float streakN = Fbm3(float3(posOS.x, posOS.y * 0.18, posOS.z) * _RustScale + 13.1);
                float rustTh = 1.0 - _RustAmount * 0.6;
                float rust = smoothstep(rustTh, rustTh + 0.2, streakN) * vertical
                             * saturate(_RustAmount * 4.0);
                rust = saturate(rust + peelEdge * 0.8 * saturate(_RustAmount * 4.0));
                half3 rustCol = _RustColor.rgb * (0.7 + 0.6 * ValueNoise3(posOS * 6.0));
                albedo = lerp(albedo, rustCol, rust);
                metallic  *= (1.0 - rust);
                smoothness = lerp(smoothness, 0.15, rust);

                // ── 砂汚れ（接地部の高さグラデ×ノイズ＋上向き面の砂埃） ──
                float dirtGrad = 1.0 - smoothstep(_DirtHeight, _DirtHeight + _DirtFeather, posOS.y);
                float dirtN = Fbm3(posOS * 1.1 + 51.0);
                float dirt = dirtGrad * (0.45 + 0.55 * dirtN) * _DirtStrength;
                float dust = saturate(nOS.y) * (0.25 + 0.5 * dirtN) * _DustStrength;
                dirt = saturate(dirt + dust);
                albedo = lerp(albedo, _DirtColor.rgb, dirt * 0.85);
                smoothness *= (1.0 - dirt * 0.5);

                // ── サーフェス構築 ──
                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo     = albedo;
                surfaceData.metallic   = metallic;
                surfaceData.smoothness = smoothness;
                surfaceData.occlusion  = 1.0 - dirtGrad * 0.25;
                surfaceData.alpha      = 1.0;

                // ── 静的エミッション（窓用。ヤニ汚れノイズで発光を斑に減衰） ──
                float grime = Fbm3(posOS * _GrimeScale + 91.0);
                surfaceData.emission = _EmissionColor.rgb
                                       * (1.0 - smoothstep(0.35, 0.9, grime) * _EmissionGrime);

                // ── ライティング入力 ──
                InputData inputData = (InputData)0;
                inputData.positionWS      = input.positionWS;
                inputData.normalWS        = normalWS;
                inputData.viewDirectionWS = viewDirWS;
                inputData.shadowCoord     = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord        = input.fogFactor;
                inputData.bakedGI         = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask      = half4(1, 1, 1, 1);

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return color;
            }
            ENDHLSL
        }

        // ─────────────────────────────────────────────────────────
        // ShadowCaster（影を落とす）
        // ─────────────────────────────────────────────────────────
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
            };

            ShadowVaryings ShadowVert(ShadowAttributes input)
            {
                ShadowVaryings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS   = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                output.positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    output.positionCS.z = min(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    output.positionCS.z = max(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return output;
            }

            half4 ShadowFrag(ShadowVaryings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        // ─────────────────────────────────────────────────────────
        // DepthOnly（深度プリパス用）
        // ─────────────────────────────────────────────────────────
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
            };

            DepthVaryings DepthVert(DepthAttributes input)
            {
                DepthVaryings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 DepthFrag(DepthVaryings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
