Shader "URP/NeonCasinoPlanet"
{
    Properties
    {
        [Header(Base Surface)]
        _ColorDeep("Base Color Deep", Color) = (0.02, 0.01, 0.07, 1)
        _ColorLight("Base Color Light", Color) = (0.10, 0.05, 0.22, 1)
        _BaseNoiseScale("Base Noise Scale", Float) = 3.0
        _ShadeStrength("Main Light Shade Strength", Range(0, 1)) = 0.35

        [Header(Neon Grid)]
        [HDR] _GridColorA("Grid Color A", Color) = (0, 0.9, 1, 1)
        [HDR] _GridColorB("Grid Color B", Color) = (1, 0.15, 0.7, 1)
        _LatLineCount("Latitude Line Count", Range(2, 32)) = 8
        _LonLineCount("Longitude Line Count", Range(2, 48)) = 14
        _LineWidth("Line Width", Range(0.002, 0.2)) = 0.035
        _GridEmission("Grid Emission Intensity", Range(0, 8)) = 1.4

        [Header(City Lights)]
        [HDR] _CityColor("City Light Color", Color) = (1, 0.8, 0.35, 1)
        _CityCellCount("City Cell Count", Range(8, 128)) = 64
        _CityDensity("City Density", Range(0, 1)) = 0.35
        _CityEmission("City Emission Intensity", Range(0, 8)) = 1.2
        _CityTwinkleSpeed("City Twinkle Speed", Range(0, 8)) = 1.5

        [Header(Atmosphere Rim)]
        [HDR] _RimColor("Rim Color", Color) = (0.55, 0.2, 1, 1)
        _RimPower("Rim Power", Range(0.5, 8)) = 2.5
        _RimIntensity("Rim Intensity", Range(0, 4)) = 1.2

        [Header(Pulse)]
        _PulseSpeed("Pulse Speed", Range(0, 8)) = 0.8
        _PulseAmount("Pulse Amount", Range(0, 1)) = 0.15

        [Header(BGM Reactive)]
        _BeatEmissionBoost("Beat Emission Boost", Range(0, 6)) = 2.0
        _BeatPulseBoost("Beat Pulse Boost", Range(0, 1)) = 0.3
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 localPos : TEXCOORD2;
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _ColorDeep;
                float4 _ColorLight;
                float _BaseNoiseScale;
                float _ShadeStrength;

                float4 _GridColorA;
                float4 _GridColorB;
                float _LatLineCount;
                float _LonLineCount;
                float _LineWidth;
                float _GridEmission;

                float4 _CityColor;
                float _CityCellCount;
                float _CityDensity;
                float _CityEmission;
                float _CityTwinkleSpeed;

                float4 _RimColor;
                float _RimPower;
                float _RimIntensity;

                float _PulseSpeed;
                float _PulseAmount;

                float _BeatEmissionBoost;
                float _BeatPulseBoost;
            CBUFFER_END

            // --- BGMリアクティブ グローバル値 ---
            // Shader.SetGlobalFloat で駆動する。SRP Batcher 対応のため UnityPerMaterial の外に置くこと。
            // カジノ惑星滞在外は CasinoPlanetBgmReactor が 0 にリセットするため、ベース見た目に戻る。
            float _CasinoBgmLevel; // 低音の平滑エネルギー 0..1
            float _CasinoBgmBeat;  // ビート瞬間値 0..1

            // ハッシュ（URP_PlanetWithWater.shader と同形式）
            float hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            // バリューノイズ
            float noise(float3 x)
            {
                float3 p = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);

                return lerp(
                    lerp(
                        lerp(hash(p + float3(0, 0, 0)), hash(p + float3(1, 0, 0)), f.x),
                        lerp(hash(p + float3(0, 1, 0)), hash(p + float3(1, 1, 0)), f.x), f.y),
                    lerp(
                        lerp(hash(p + float3(0, 0, 1)), hash(p + float3(1, 0, 1)), f.x),
                        lerp(hash(p + float3(0, 1, 1)), hash(p + float3(1, 1, 1)), f.x), f.y),
                    f.z);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS);

                output.positionCS = vertexInput.positionCS;
                output.positionWS = vertexInput.positionWS;
                output.normalWS = normalInput.normalWS;
                output.localPos = input.positionOS.xyz;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 dir = normalize(input.localPos);

                // 緯度・経度を 0..1 に正規化
                float latDeg = asin(clamp(dir.y, -1.0, 1.0)) * 180.0 / PI; // -90..90
                float lonDeg = atan2(dir.z, dir.x) * 180.0 / PI;           // -180..180
                float latT = (latDeg + 90.0) / 180.0;
                float lonT = (lonDeg + 180.0) / 360.0;

                // 極付近では経度線・都市光を減衰させる（収束による潰れ防止）
                float polarFade = saturate(cos(radians(latDeg)) * 1.2);

                // ---- ベースカラー（ノイズで2色をまだらに）----
                float baseNoise = noise(dir * _BaseNoiseScale);
                half3 baseColor = lerp(_ColorDeep.rgb, _ColorLight.rgb, baseNoise);

                // ハーフランバートを _ShadeStrength の割合で適用
                Light mainLight = GetMainLight();
                half3 normalWS = normalize(input.normalWS);
                half halfLambert = saturate(dot(normalWS, mainLight.direction)) * 0.5 + 0.5;
                half shade = lerp(1.0, halfLambert, _ShadeStrength);
                half3 litBase = baseColor * shade;

                // ---- ネオングリッド（緯線・経線）----
                // BGMビートで pulse を上乗せする（滞在外は _CasinoBgm* が0で従来挙動）
                float bgmEnergy = saturate(_CasinoBgmLevel + _CasinoBgmBeat);
                float pulse = 1.0 + _PulseAmount * sin(_Time.y * _PulseSpeed) + _CasinoBgmBeat * _BeatPulseBoost;

                // 正規化セル内距離（線上で0、セル中央で0.5）に対する smoothstep で線を生成する
                float latCell = frac(latT * _LatLineCount);
                float latLine = smoothstep(_LineWidth, _LineWidth * 0.2, min(latCell, 1.0 - latCell));

                float lonCell = frac(lonT * _LonLineCount);
                float lonLine = smoothstep(_LineWidth, _LineWidth * 0.2, min(lonCell, 1.0 - lonCell)) * polarFade;

                // 帯のインデックス偶奇で2色を切り替える
                float latBand = fmod(floor(latT * _LatLineCount), 2.0);
                float lonBand = fmod(floor(lonT * _LonLineCount), 2.0);
                half3 latColor = lerp(_GridColorA.rgb, _GridColorB.rgb, latBand);
                half3 lonColor = lerp(_GridColorB.rgb, _GridColorA.rgb, lonBand);
                half3 gridEmission = (latLine * latColor + lonLine * lonColor) * _GridEmission * pulse;

                // ---- 都市の光（セルごとのランダム点滅ドット）----
                float2 cityCoord = float2(lonT * _CityCellCount, latT * _CityCellCount * 0.5);
                float2 cellId = floor(cityCoord);
                float2 cellUv = frac(cityCoord);
                float cellHash = hash(float3(cellId, 7.0));
                float2 lightPos = float2(
                    hash(float3(cellId, 1.0)),
                    hash(float3(cellId, 2.0))) * 0.6 + 0.2;
                float distToLight = length(cellUv - lightPos);
                float twinkle = 0.75 + 0.25 * sin(_Time.y * _CityTwinkleSpeed + cellHash * 50.0);
                float cityMask = step(1.0 - _CityDensity, cellHash);
                float city = smoothstep(0.12, 0.0, distToLight) * cityMask * twinkle * polarFade;
                half3 cityEmission = city * _CityColor.rgb * _CityEmission;

                // ---- 大気リム（フレネル）----
                half3 viewDirWS = normalize(GetWorldSpaceViewDir(input.positionWS));
                half fresnel = pow(1.0 - saturate(dot(normalWS, viewDirWS)), _RimPower);
                half3 rimEmission = fresnel * _RimColor.rgb * _RimIntensity;

                // 発光全体（グリッド＋都市光＋リム）をビートエネルギーで持ち上げる
                half emissionBoost = 1.0 + bgmEnergy * _BeatEmissionBoost;
                half3 finalColor = litBase + (gridEmission + cityEmission + rimEmission) * emissionBoost;
                return half4(finalColor, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(vertexInput.positionWS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
