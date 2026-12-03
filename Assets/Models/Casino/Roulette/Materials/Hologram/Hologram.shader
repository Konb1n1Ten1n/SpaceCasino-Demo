Shader "Custom/Hologram"
{
    Properties
    {
        // ─────────────────────────────────────────────────────────
        // ベースカラー・透明度
        // ─────────────────────────────────────────────────────────
        [Header(Base)]
        [MainColor] _BaseColor("Base Color", Color) = (0, 0.8, 1, 0.5)
        // Bloomポストプロセスと組み合わせるとネオン感が増す
        _EmissionIntensity("Emission Intensity", Range(0, 5)) = 1.5

        // ─────────────────────────────────────────────────────────
        // スキャンライン（横方向に流れる走査線）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Scanline)]
        [Toggle] _UseScanlines("Use Scanlines", Float) = 1
        _ScanlineFrequency("  Frequency", Range(10, 200)) = 50
        _ScanlineSpeed("  Speed", Range(0, 10)) = 2
        _ScanlineIntensity("  Intensity", Range(0, 1)) = 0.3

        // ─────────────────────────────────────────────────────────
        // ちらつき（複数のsin波を掛け合わせたランダム感）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Flicker)]
        [Toggle] _UseFlicker("Use Flicker", Float) = 1
        _FlickerSpeed("  Speed", Range(0, 20)) = 8
        _FlickerIntensity("  Intensity", Range(0, 0.5)) = 0.15

        // ─────────────────────────────────────────────────────────
        // ノイズ歪み（明度変化＋スキャンライン歪みで平面メッシュでも視認できる）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Noise Distortion)]
        [Toggle] _UseNoise("Use Noise", Float) = 1
        _NoiseScale("  Scale", Range(1, 100)) = 30
        _NoiseSpeed("  Speed", Range(0, 10)) = 1.5
        _NoiseIntensity("  Intensity", Range(0, 1)) = 0.2

        // ─────────────────────────────────────────────────────────
        // クロマティックアベレーション（色収差）
        // UVシフト方式をY座標に応用して R・G・B を個別にずらす
        // スキャンラインと組み合わせると最も効果的
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Chromatic Aberration)]
        [Toggle] _UseChroma("Use Chromatic Aberration", Float) = 0
        _ChromaOffset("  Offset (_ColorGap)", Range(0, 0.05)) = 0.015
        _ChromaSpeed("  Noise Speed", Range(0, 10)) = 1.5
        _ChromaIntensity("  Intensity", Range(0, 1)) = 0.5

        // ─────────────────────────────────────────────────────────
        // フレネル（視線に垂直なエッジを光らせて輪郭を強調）
        // ─────────────────────────────────────────────────────────
        [Space(10)]
        [Header(Fresnel)]
        [Toggle] _UseFresnel("Use Fresnel", Float) = 1
        _FresnelPower("  Power", Range(0.1, 5)) = 2.0
        _FresnelColor("  Color", Color) = (0, 0.5, 1, 1)
        _FresnelIntensity("  Intensity", Range(0, 3)) = 1.5
    }

    SubShader
    {
        Tags
        {
            "RenderType"            = "Transparent"
            "Queue"                 = "Transparent"
            "RenderPipeline"        = "UniversalPipeline"
            "UniversalMaterialType" = "Unlit"
        }

        Pass
        {
            // 半透明ブレンド：背景と合成
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // ─── 頂点シェーダーの入力 ──────────────────────────
            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;    // フレネル計算用
                float2 uv         : TEXCOORD0;
            };

            // ─── フラグメントシェーダーへの受け渡し ────────────
            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalWS    : TEXCOORD1; // ワールド空間の法線（フレネル用）
                float3 viewDirWS   : TEXCOORD2; // ワールド空間の視線方向（フレネル用）
                float  localY      : TEXCOORD3; // ローカルY座標（スキャンライン用）
            };

            // ─── マテリアルプロパティ バッファ ──────────────────
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _EmissionIntensity;

                float _UseScanlines;
                float _ScanlineFrequency;
                float _ScanlineSpeed;
                float _ScanlineIntensity;

                float _UseFlicker;
                float _FlickerSpeed;
                float _FlickerIntensity;

                float _UseNoise;
                float _NoiseScale;
                float _NoiseSpeed;
                float _NoiseIntensity;

                float _UseChroma;
                float _ChromaOffset;
                float _ChromaSpeed;
                float _ChromaIntensity;

                float _UseFresnel;
                float _FresnelPower;
                half4 _FresnelColor;
                float _FresnelIntensity;
            CBUFFER_END

            // ─── ノイズ関数 ──────────────────────────────────────
            // 2D座標から疑似ランダム値 (0〜1) を返すハッシュ関数
            float Hash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            // Hermite補間を使ったスムーズノイズ（バイリニア補間）
            float SmoothNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f); // スムーズステップ

                return lerp(
                    lerp(Hash(i),                Hash(i + float2(1, 0)), u.x),
                    lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x),
                    u.y
                );
            }

            // ─── 頂点シェーダー ──────────────────────────────────
            Varyings vert(Attributes IN)
            {
                Varyings OUT;

                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionHCS   = TransformWorldToHClip(positionWS);
                OUT.uv            = IN.uv;

                // フレネル計算用にワールド法線・視線方向を算出
                OUT.normalWS  = TransformObjectToWorldNormal(IN.normalOS);
                OUT.viewDirWS = GetWorldSpaceViewDir(positionWS);
                OUT.localY    = IN.positionOS.y; // メッシュの傾きに依存しないY軸

                return OUT;
            }

            // ─── Y位置からスキャンラインの明度を返す関数 ─────────
            // tex2D(_MainTex, uv) の代替：指定Y位置での「明度パターン」を返す
            float ScanPattern(float y, float freq, float speed, float t)
            {
                return sin(y * freq - t * speed) * 0.5 + 0.5;
            }

            // ─── フラグメントシェーダー ──────────────────────────
            half4 frag(Varyings IN) : SV_Target
            {
                float time = _Time.y;

                // ── ベースカラー（SF青・シアン系） ──────────────
                half4 color = _BaseColor;

                // ── ノイズ歪み ──────────────────────────────────
                // ① スムーズノイズで明度を変調（テクスチャなし平面でも視認できる）
                // ② 帯ノイズでスキャンラインをY方向にずらしグリッチ感を演出
                float noiseShift = 0.0; // スキャンライン歪み量
                [branch]
                if (_UseNoise > 0.5)
                {
                    // 全体的な揺らぎ：明度変調
                    float smoothN = SmoothNoise(float2(IN.localY * _NoiseScale, time * _NoiseSpeed));
                    color.rgb *= lerp(1.0 - _NoiseIntensity * 0.5, 1.0, smoothN);

                    // 粗い帯ノイズ：スキャンラインをグリッチさせる
                    float bandN = Hash(float2(floor(IN.localY * _NoiseScale * 5.0),
                                             floor(time * _NoiseSpeed)));
                    noiseShift = (bandN - 0.5) * _NoiseIntensity * 0.05;
                }

                // ── スキャンライン ──────────────────────────────
                // sin波で明暗のラインを生成し、時間経過でスクロール
                [branch]
                if (_UseScanlines > 0.5)
                {
                    float scanLine = ScanPattern(IN.localY + noiseShift, _ScanlineFrequency, _ScanlineSpeed, time);
                    color.rgb *= 1.0 - _ScanlineIntensity * (1.0 - scanLine);
                }

                // ── クロマティックアベレーション（色収差） ───────
                // 参考コードのUVシフト方式をY座標ベースに応用：
                //   R: tex2D(_MainTex, uv + _ColorGap * perlinNoise).r に相当
                //   G: tex2D(_MainTex, uv).g に相当（変化なし）
                //   B: tex2D(_MainTex, uv - _ColorGap * perlinNoise).b に相当
                [branch]
                if (_UseChroma > 0.5)
                {
                    // _ColorGap * perlinNoise(_Time.z) 相当：ノイズで動的にオフセット量を変化
                    float noiseMod = SmoothNoise(float2(time * _ChromaSpeed, 0.3));
                    float gap      = _ChromaOffset * noiseMod;

                    // R: +gap 位置のパターンで再計算
                    float r = _BaseColor.r * ScanPattern(IN.localY + noiseShift + gap, _ScanlineFrequency, _ScanlineSpeed, time);
                    // G: 元位置のまま変化なし（現在の color.g をそのまま使用）
                    float g = color.g;
                    // B: -gap 位置のパターンで再計算
                    float b = _BaseColor.b * ScanPattern(IN.localY + noiseShift - gap, _ScanlineFrequency, _ScanlineSpeed, time);

                    // fixed4(r, ga.x, b, ga.y) 相当：RGBを再構成
                    color.rgb = lerp(color.rgb, half3(r, g, b), _ChromaIntensity);
                }

                // ── ちらつき ────────────────────────────────────
                // 異なる周波数のsin波を掛け合わせてランダムなちらつきを演出
                [branch]
                if (_UseFlicker > 0.5)
                {
                    float flicker = sin(time * _FlickerSpeed)
                                  * sin(time * _FlickerSpeed * 3.7)
                                  * sin(time * _FlickerSpeed * 0.5);
                    color.rgb += flicker * _FlickerIntensity;
                }

                // ── ネオン発光 ──────────────────────────────────
                // 明るさを底上げしてBloomと組み合わせたときの輝きを強化
                color.rgb *= _EmissionIntensity;

                // ── フレネル ────────────────────────────────────
                // 視線に対して垂直なエッジほど強く光らせてホログラムの輪郭を強調
                [branch]
                if (_UseFresnel > 0.5)
                {
                    float3 N = normalize(IN.normalWS);
                    float3 V = normalize(IN.viewDirWS);
                    float  fresnel = pow(1.0 - saturate(dot(N, V)), _FresnelPower);
                    color.rgb += _FresnelColor.rgb * fresnel * _FresnelIntensity;
                }

                // ── 透明度 ──────────────────────────────────────
                color.a = _BaseColor.a;

                return color;
            }
            ENDHLSL
        }
    }
}