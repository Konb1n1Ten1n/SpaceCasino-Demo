// 空に浮かべる大型天体（ガス惑星・月・破片帯）の本体シェーダー。
//
// ⚠️ 昼夜境界に使う太陽方向はグローバル値 _SkySunDir（太陽へ向かう単位ベクトル）から来る。
//    SkyCelestialBodies が Shader.SetGlobalVector で駆動し、無効化時に既定値へ戻す。
//    マテリアル側には持たせていないので、インスペクタで探しても無い。
//
// ⚠️ 色・帯・クレーターの強さは全部 MaterialPropertyBlock で天体ごとに差し替える前提。
//    マテリアル 1 枚を全天体で共有しているので、マテリアルの値を直接書き換えると全天体に効く。
//
// 模様は「オブジェクト空間の単位方向」で引く。天体を自転させると模様も一緒に回るのが正しく、
// ワールド座標で引くと自転しても模様が空間に貼り付いたままになる。
Shader "SpaceCasino/Sky Celestial Body"
{
    Properties
    {
        [Header(Base)]
        _BaseColor ("Base Color", Color) = (0.72, 0.55, 0.38, 1)
        _NightColor ("Night Color", Color) = (0.04, 0.05, 0.10, 1)
        _Terminator ("Terminator Softness", Range(0.01, 1)) = 0.35

        [Header(Bands)]
        _BandColor ("Band Color", Color) = (0.42, 0.28, 0.20, 1)
        _BandCount ("Band Count", Range(0, 40)) = 9
        _BandStrength ("Band Strength", Range(0, 1)) = 0.6
        _BandWarp ("Band Warp", Range(0, 1)) = 0.35

        [Header(Surface Noise)]
        _NoiseColor ("Noise Color", Color) = (0.85, 0.70, 0.52, 1)
        _NoiseStrength ("Noise Strength", Range(0, 1)) = 0.25
        _NoiseScale ("Noise Scale", Range(0.5, 24)) = 5

        [Header(Craters)]
        _CraterStrength ("Crater Strength", Range(0, 1)) = 0
        _CraterScale ("Crater Scale", Range(1, 40)) = 12

        [Header(Rim)]
        _RimColor ("Rim Color", Color) = (0.45, 0.62, 1.0, 1)
        _RimPower ("Rim Power", Range(0.5, 12)) = 3.5
        _RimStrength ("Rim Strength", Range(0, 4)) = 0.9

        [Header(Misc)]
        _Brightness ("Brightness", Range(0, 4)) = 1
        // 破片帯だけ 1 にする。頂点カラーを色ゆらぎとして掛け、帯・クレーターは切る想定。
        _UseVertexColor ("Use Vertex Color", Range(0, 1)) = 0

        [Header(Eclipse)]
        // xyz = 遮蔽天体のワールド座標 / w = その半径。w <= 0 で無効。
        _EclipseCaster0 ("Eclipse Caster 0", Vector) = (0, 0, 0, 0)
        _EclipseCaster1 ("Eclipse Caster 1", Vector) = (0, 0, 0, 0)
        _EclipseDarkness ("Eclipse Darkness", Range(0, 1)) = 0.92
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "SkyCelestialBody"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 dirOS      : TEXCOORD2;
                float4 color      : COLOR;
            };

            // グローバル。太陽へ向かう単位ベクトル。
            float4 _SkySunDir;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _NightColor;
                float  _Terminator;
                float4 _BandColor;
                float  _BandCount;
                float  _BandStrength;
                float  _BandWarp;
                float4 _NoiseColor;
                float  _NoiseStrength;
                float  _NoiseScale;
                float  _CraterStrength;
                float  _CraterScale;
                float4 _RimColor;
                float  _RimPower;
                float  _RimStrength;
                float  _Brightness;
                float  _UseVertexColor;
                float4 _EclipseCaster0;
                float4 _EclipseCaster1;
                float  _EclipseDarkness;
            CBUFFER_END

            float hash13(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float vnoise(float3 x)
            {
                float3 p = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                float n000 = hash13(p + float3(0, 0, 0));
                float n100 = hash13(p + float3(1, 0, 0));
                float n010 = hash13(p + float3(0, 1, 0));
                float n110 = hash13(p + float3(1, 1, 0));
                float n001 = hash13(p + float3(0, 0, 1));
                float n101 = hash13(p + float3(1, 0, 1));
                float n011 = hash13(p + float3(0, 1, 1));
                float n111 = hash13(p + float3(1, 1, 1));
                return lerp(
                    lerp(lerp(n000, n100, f.x), lerp(n010, n110, f.x), f.y),
                    lerp(lerp(n001, n101, f.x), lerp(n011, n111, f.x), f.y),
                    f.z);
            }

            float fbm3(float3 p)
            {
                float f = 0.0;
                f += 0.5000 * vnoise(p); p *= 2.03;
                f += 0.2500 * vnoise(p); p *= 2.01;
                f += 0.1250 * vnoise(p); p *= 2.02;
                f += 0.0625 * vnoise(p);
                return f;
            }

            /// 1 個の遮蔽天体が落とす影。太陽方向へ伸ばした円柱に入っているかで判定する。
            /// 半影を持たせるため、円柱の縁は smoothstep でぼかす。
            float EclipseShadow(float3 positionWS, float3 sunDir, float4 caster)
            {
                if (caster.w <= 0.0001) return 0.0;

                float3 toCaster = caster.xyz - positionWS;
                float along = dot(toCaster, sunDir);
                // 遮蔽天体が太陽と反対側にあるなら影は落ちない
                if (along <= 0.0) return 0.0;

                float3 perp = toCaster - sunDir * along;
                float d = length(perp);
                return 1.0 - smoothstep(caster.w * 0.55, caster.w * 1.25, d);
            }

            Varyings vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs nrm = GetVertexNormalInputs(input.normalOS);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                o.normalWS = nrm.normalWS;
                // 球はオブジェクト原点中心なので、頂点位置の正規化がそのまま模様用の方向になる
                o.dirOS = normalize(input.positionOS.xyz + float3(0.0001, 0.0001, 0.0001));
                o.color = input.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 sunDir = normalize(_SkySunDir.xyz);
                float3 viewDir = normalize(GetCameraPositionWS() - i.positionWS);

                // ---- 表面模様 ----
                float3 albedo = _BaseColor.rgb;

                // 帯（緯度方向の縞）。warp で境界をうねらせてガス惑星らしくする
                if (_BandStrength > 0.0001 && _BandCount > 0.0001)
                {
                    float warp = (fbm3(i.dirOS * 3.1) - 0.5) * _BandWarp;
                    float lat = clamp(i.dirOS.y + warp, -1.0, 1.0);
                    float band = sin(lat * _BandCount * 3.14159265);
                    band = band * 0.5 + 0.5;
                    band = smoothstep(0.25, 0.75, band);
                    albedo = lerp(albedo, _BandColor.rgb, band * _BandStrength);
                }

                // 細かいムラ
                if (_NoiseStrength > 0.0001)
                {
                    float mottle = fbm3(i.dirOS * _NoiseScale);
                    albedo = lerp(albedo, _NoiseColor.rgb, saturate(mottle) * _NoiseStrength);
                }

                // クレーター。谷を暗く、縁を明るくして凹みに見せる
                if (_CraterStrength > 0.0001)
                {
                    float c = fbm3(i.dirOS * _CraterScale);
                    float pit = smoothstep(0.62, 0.38, c);
                    float rimEdge = smoothstep(0.52, 0.62, c) * smoothstep(0.72, 0.62, c);
                    albedo *= lerp(1.0, 0.62, pit * _CraterStrength);
                    albedo += albedo * rimEdge * 0.35 * _CraterStrength;
                }

                if (_UseVertexColor > 0.5)
                    albedo *= i.color.rgb;

                // ---- 昼夜 ----
                float ndl = dot(n, sunDir);
                // _Terminator が大きいほど境界が緩い
                float lit = smoothstep(-_Terminator, _Terminator, ndl);

                // ---- 食（他天体の影）----
                float shadow = max(
                    EclipseShadow(i.positionWS, sunDir, _EclipseCaster0),
                    EclipseShadow(i.positionWS, sunDir, _EclipseCaster1));
                lit *= 1.0 - shadow * _EclipseDarkness;

                float3 color = lerp(_NightColor.rgb, albedo, lit);

                // ---- リム ----
                float rim = pow(saturate(1.0 - saturate(dot(n, viewDir))), _RimPower);
                // 逆光側のリムを強めに出すと大気の縁が立つ
                float rimSun = saturate(ndl * 0.5 + 0.75);
                color += _RimColor.rgb * rim * _RimStrength * rimSun;

                color *= _Brightness;
                return half4(max(color, 0.0), 1.0);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
