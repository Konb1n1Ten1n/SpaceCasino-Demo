// ガス惑星のリング。オブジェクトの XZ 平面に置いた円環メッシュ用。
//
// メッシュ側の UV 規約: uv.x = 内周 0 → 外周 1、uv.y = 周方向 0〜1。
// 半径方向の隙間（カッシーニの間隙のような濃淡）は uv.x から手続きで作る。
//
// ⚠️ 太陽方向は本体シェーダーと同じグローバル値 _SkySunDir を使う。
// ⚠️ 本体が落とす影は _EclipseCaster0（xyz = 天体のワールド座標 / w = 半径）で受け取る。
//    リングが惑星の影に入って欠けるのがリングらしさの大半なので、これを切ると平坦に見える。
Shader "SpaceCasino/Sky Planet Ring"
{
    Properties
    {
        _InnerColor ("Inner Color", Color) = (0.62, 0.52, 0.42, 1)
        _OuterColor ("Outer Color", Color) = (0.82, 0.76, 0.66, 1)
        _Opacity ("Opacity", Range(0, 1)) = 0.75
        // 半径方向のノイズ周波数。「隙間の本数」ではなく濃淡の細かさを決める。
        _GapCount ("Gap Frequency", Range(1, 40)) = 7
        _GapContrast ("Gap Contrast", Range(0, 1)) = 0.85
        _GapSeed ("Gap Seed", Range(0, 20)) = 3.7
        // この濃度を下回ると空隙になる。低いほど「ほぼ一枚板に数本の空隙」になる。
        _GapThreshold ("Gap Threshold", Range(0, 1)) = 0.34
        _EdgeFade ("Edge Fade", Range(0.001, 0.4)) = 0.08
        // 視線がリング面に浅く入るほど光路が伸びて濃く見える。0 で無効。
        _GrazingBoost ("Grazing Boost", Range(0, 3)) = 1.2
        _Brightness ("Brightness", Range(0, 4)) = 1
        _ShadowDarkness ("Shadow Darkness", Range(0, 1)) = 0.9
        _EclipseCaster0 ("Eclipse Caster 0", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "SkyPlanetRing"
            Tags { "LightMode" = "UniversalForward" }

            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
            };

            float4 _SkySunDir;

            CBUFFER_START(UnityPerMaterial)
                float4 _InnerColor;
                float4 _OuterColor;
                float  _Opacity;
                float  _GapCount;
                float  _GapContrast;
                float  _GapSeed;
                float  _GapThreshold;
                float  _EdgeFade;
                float  _GrazingBoost;
                float  _Brightness;
                float  _ShadowDarkness;
                float4 _EclipseCaster0;
            CBUFFER_END

            float hash11(float n)
            {
                return frac(sin(n * 12.9898) * 43758.5453);
            }

            float noise11(float x)
            {
                float i = floor(x);
                float f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(hash11(i), hash11(i + 1.0), f);
            }

            /// 半径方向の濃淡に使う 1 次元 fbm。値域はおよそ 0〜0.94、平均 0.47。
            float fbm11(float x)
            {
                float v = 0.0;
                float a = 0.5;
                [unroll]
                for (int k = 0; k < 4; k++)
                {
                    v += a * noise11(x);
                    x *= 2.07;
                    a *= 0.5;
                }
                return v;
            }

            float EclipseShadow(float3 positionWS, float3 sunDir, float4 caster)
            {
                if (caster.w <= 0.0001) return 0.0;

                float3 toCaster = caster.xyz - positionWS;
                float along = dot(toCaster, sunDir);
                if (along <= 0.0) return 0.0;

                float3 perp = toCaster - sunDir * along;
                float d = length(perp);
                return 1.0 - smoothstep(caster.w * 0.6, caster.w * 1.15, d);
            }

            Varyings vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs nrm = GetVertexNormalInputs(input.normalOS);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                o.normalWS = nrm.normalWS;
                o.uv = input.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float r = saturate(i.uv.x);
                float3 sunDir = normalize(_SkySunDir.xyz);
                float3 viewDir = normalize(GetCameraPositionWS() - i.positionWS);
                float3 n = normalize(i.normalWS);

                // ---- 半径方向の濃淡（隙間）----
                // ⚠️ 等間隔の縞にすると「同心円が何本も引いてある」ようにしか見えない。
                //    実際の環は大部分が一枚板で、そこに数本の空隙が入る。それを作るために
                //    fbm をしきい値で切り、閾値を下回ったところだけを空隙にする。
                float radialNoise = fbm11(r * _GapCount + _GapSeed);
                float density = smoothstep(_GapThreshold - 0.14, _GapThreshold + 0.20, radialNoise);
                density = lerp(1.0, density, _GapContrast);

                // 空隙まで届かない細かい筋。粒状感だけを足す
                density *= 0.85 + 0.15 * noise11(r * _GapCount * 6.0 + _GapSeed * 2.3);

                // 内外の縁をなだらかに消す
                density *= smoothstep(0.0, _EdgeFade, r) * smoothstep(1.0, 1.0 - _EdgeFade, r);

                // ---- 視線角による濃さ ----
                // リング面を真上から見ると薄く、浅い角度で見ると光路が伸びて濃い
                float grazing = 1.0 - saturate(abs(dot(n, viewDir)));
                density *= 1.0 + grazing * _GrazingBoost;

                // ---- 明るさ ----
                // 面の裏表を問わないので dot の絶対値を使う。太陽に対して寝ているほど明るい
                float facing = saturate(abs(dot(n, sunDir)));
                float lightTerm = lerp(0.35, 1.0, facing);

                // 前方散乱: 太陽を透かす向きだと粒が光って明るくなる
                float forward = saturate(dot(-viewDir, sunDir));
                lightTerm += pow(forward, 6.0) * 0.6;

                // ---- 惑星本体の影 ----
                float shadow = EclipseShadow(i.positionWS, sunDir, _EclipseCaster0);
                lightTerm *= 1.0 - shadow * _ShadowDarkness;

                float3 color = lerp(_InnerColor.rgb, _OuterColor.rgb, r) * lightTerm * _Brightness;
                float alpha = saturate(density * _Opacity);

                return half4(max(color, 0.0), alpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
