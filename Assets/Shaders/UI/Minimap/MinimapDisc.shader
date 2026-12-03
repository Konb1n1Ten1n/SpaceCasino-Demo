// 自機周辺の角丸地図。アイコンと同じ球面距離の逆投影で水域・活動範囲を描く。
Shader "SpaceCasino/UI/MinimapDisc"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        _FillColor ("盤面の色", Color) = (0.086, 0.063, 0.027, 0.96)
        _RingColor ("外枠の色", Color) = (1, 0.706, 0.369, 0.5)
        _RingWidth ("外枠の太さ", Range(0, 0.5)) = 0.04
        _AxisColor ("十字線の色", Color) = (1, 0.706, 0.369, 0.15)
        _AxisWidth ("十字線の太さ", Range(0, 0.05)) = 0.004
        _ScanColor ("走査線の色", Color) = (1, 1, 1, 0.08)
        _ScanLines ("走査線の本数", Range(0, 200)) = 30
        _EdgeSoftness ("縁の柔らかさ", Range(0.5, 4)) = 1.2
        _DiscRadius ("盤面の半径（矩形に対する比）", Range(0.3, 1)) = 0.92
        _WaterMask ("水域マスク（惑星ローカルの経緯度）", 2D) = "black" {}
        _WaterColor ("水域の色", Color) = (0.3,0.72,0.9,1)
        [HideInInspector] _WaterEnabled ("水域あり", Float) = 0
        [HideInInspector] _MapAngle ("表示半幅の角距離", Float) = 0.67
        [HideInInspector] _GlobalMercator ("全体メルカトル図", Float) = 0
        [HideInInspector] _GlobalWindow ("全体地図の中心と半幅", Vector) = (0,0,1,0)
        [HideInInspector] _MapUp ("表示中心", Vector) = (0,1,0,0)
        [HideInInspector] _MapNorth ("表示上方向", Vector) = (0,0,1,0)
        [HideInInspector] _MapEast ("表示右方向", Vector) = (1,0,0,0)
        [HideInInspector] _MaskOnly ("切り抜き専用", Float) = 0

        _Barrel ("樽状のふくらみ", Range(-1, 1)) = 0
        _WaveAmount ("波の振幅", Range(0, 0.3)) = 0
        _WaveFrequency ("波の細かさ", Range(0.5, 30)) = 6
        _ScanShift ("走査線の横ずれ", Range(0, 0.2)) = 0
        _ScanShiftLines ("横ずれの行数", Range(2, 120)) = 26
        _WarpTime ("ゆがみの時刻", Float) = 0
        [HideInInspector] _ActivityEnabled ("活動範囲の表示", Float) = 0
        [HideInInspector] _ActivityCenter ("活動中心と角距離", Vector) = (0,0,1,0)
        [HideInInspector] _ActivityEquidistant ("等距離投影", Float) = 1

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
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

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"
        CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex   : SV_POSITION;
                fixed4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            fixed4 _TextureSampleAdd;
            float4 _ClipRect;

            fixed4 _FillColor;
            fixed4 _RingColor;
            float _RingWidth;
            fixed4 _AxisColor;
            float _AxisWidth;
            fixed4 _ScanColor;
            float _ScanLines;
            float _EdgeSoftness;
            float _DiscRadius;

            float _Barrel;
            float _WaveAmount;
            float _WaveFrequency;
            float _ScanShift;
            float _ScanShiftLines;
            float _WarpTime;
            float _ActivityEnabled, _ActivityEquidistant;
            float4 _ActivityCenter;
            sampler2D _WaterMask;
            fixed4 _WaterColor;
            float _WaterEnabled, _MapAngle, _MaskOnly, _GlobalMercator;
            float3 _MapUp, _MapNorth, _MapEast;
            float3 _GlobalWindow;

            v2f vert(appdata_t v)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.worldPosition = v.vertex;
                OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);
                OUT.texcoord = v.texcoord;
                OUT.color = v.color * _Color;
                return OUT;
            }

            // UiDistortion.Displace() と同じ式。桁を跳ね上げる計算を避け、C# 側と結果を揃える
            float2 MinimapDisplace(float2 p)
            {
                float sqrRadius = dot(p, p);

                // 縁（|p| = 1）で 0 になる樽ゆがみ。ここを p * k * |p|^2 にすると
                // 円が矩形の外へ膨らみ、四隅まで塗られて四角く見える
                float2 displacement = p * (_Barrel * (sqrRadius - 1.0));

                displacement.x += _WaveAmount * sin(p.y * _WaveFrequency + _WarpTime * 1.7);
                displacement.y += _WaveAmount * sin(p.x * _WaveFrequency * 0.8 + _WarpTime * 1.3);

                // ⚠️ line は HLSL の予約語なので変数名に使わないこと
                if (_ScanShift != 0 && _ScanShiftLines > 0)
                {
                    float scanRow = floor((p.y * 0.5 + 0.5) * _ScanShiftLines);
                    displacement.x += _ScanShift * sin(scanRow * 2.7 + _WarpTime * 9.0);
                }

                return displacement;
            }

            // straight alpha の重ね合わせ（top を bottom の上に乗せる）
            fixed4 OverBlend(fixed4 top, fixed4 bottom)
            {
                float outAlpha = top.a + bottom.a * (1.0 - top.a);
                if (outAlpha <= 0.0001) return fixed4(0, 0, 0, 0);

                float3 rgb = (top.rgb * top.a + bottom.rgb * bottom.a * (1.0 - top.a)) / outAlpha;
                return fixed4(rgb, outAlpha);
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                // 盤面座標（中心が原点、盤面の縁が半径 1）。
                // 矩形いっぱいに描かず _DiscRadius ぶん内側に収めることで、
                // 波や走査線のずれで縁が動いても矩形に切られない余白を作る
                float2 q = (IN.texcoord - 0.5) * 2.0 / max(_DiscRadius, 0.01);

                // 地図の位置を読み取れるよう、盤面への波・樽型変形は適用しない。
                float2 p = q;

                float radius = length(p);
                // C# の RoundedEdgeDistance と同じ角丸矩形（角の半径は半幅の12%）。
                float2 rounded = abs(p) - .88;
                float edge = length(max(rounded, 0)) + min(max(rounded.x, rounded.y), 0) - .12;
                float aa = max(fwidth(edge) * _EdgeSoftness, 0.0005);

                float inside = 1.0 - smoothstep(-aa, aa, edge);
                float ring = smoothstep(-_RingWidth - aa, -_RingWidth + aa, edge) * inside;
                if (_MaskOnly > .5)
                {
                    clip(-edge);
                    return fixed4(1,1,1,1);
                }
                float theta = radius * _MapAngle;
                float3 direction = float3(p / max(radius, .0001) * sin(theta), cos(theta));
                if (_GlobalMercator > .5)
                {
                    // MinimapBasis.UnprojectDirection と同じ逆投影で水域を固定する。
                    float2 mapPoint = p * _GlobalWindow.z + _GlobalWindow.xy;
                    float longitude = mapPoint.x * UNITY_PI;
                    float latitude = 2 * atan(exp(mapPoint.y * UNITY_PI)) - UNITY_PI * .5;
                    direction = float3(sin(longitude) * cos(latitude), sin(latitude), cos(longitude) * cos(latitude));
                }

                float axisX = 1.0 - smoothstep(_AxisWidth, _AxisWidth + aa, abs(p.x));
                float axisY = 1.0 - smoothstep(_AxisWidth, _AxisWidth + aa, abs(p.y));
                float axis = saturate(axisX + axisY) * inside * (1.0 - ring);

                float scan = _ScanLines > 0
                    ? step(frac((p.y * 0.5 + 0.5) * _ScanLines), 0.5) * inside * (1.0 - ring)
                    : 0.0;

                fixed4 color = fixed4(_FillColor.rgb, _FillColor.a * inside);
                if (_WaterEnabled > .5)
                {
                    float3 localDirection = normalize(_MapEast * direction.x + _MapNorth * direction.y + _MapUp * direction.z);
                    float2 waterUv = float2(atan2(localDirection.x, localDirection.z) / (2 * UNITY_PI) + .5,
                        asin(clamp(localDirection.y, -1, 1)) / UNITY_PI + .5);
                    float water = tex2D(_WaterMask, waterUv).r;
                    color.rgb = lerp(color.rgb, _WaterColor.rgb, water);
                }
                color = OverBlend(fixed4(_ScanColor.rgb, _ScanColor.a * scan), color);
                color = OverBlend(fixed4(_AxisColor.rgb, _AxisColor.a * axis), color);
                if (_ActivityEnabled > .5)
                {
                    float angle = acos(clamp(dot(direction, _ActivityCenter.xyz), -1, 1));
                    float difference = angle - _ActivityCenter.w;
                    float edgeAA = max(fwidth(difference), .001);
                    float locked = smoothstep(0, edgeAA, difference);
                    color.rgb *= lerp(1, .18, locked);
                    // 暗い盤面でも未解放範囲を識別できる斜線と、実際の境界を示す輪郭。
                    float hatch = step(.83, frac((p.x + p.y) * 16)) * locked * inside * (1 - ring);
                    color = OverBlend(fixed4(_RingColor.rgb, hatch * .16), color);
                    float border = 1 - smoothstep(edgeAA, edgeAA * 2.5, abs(difference));
                    color = OverBlend(fixed4(_RingColor.rgb, border * inside * .9), color);
                }
                color = OverBlend(fixed4(_RingColor.rgb, _RingColor.a * ring), color);

                color *= IN.color;

                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001);
                #endif

                return color;
            }
        ENDCG
        }
    }
}
