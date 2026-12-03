// 物語の吹き出し（StoryBubblePanel）専用の UI シェーダー。
//
// 角丸矩形と三角のしっぽを SDF で合成し、その外周に一定幅の枠線を引く。
// 画像アセットを持たないので、どの解像度でも角丸としっぽの輪郭が潰れない。
//
// ⚠️ 長さの単位は「キャンバス参照単位」（CanvasScaler 1920x1080 基準）であって
//    スクリーンピクセルではない。矩形の寸法は ddx から推定せず、C# 側
//    （StoryBubbleFrame）が _RectSize へ実測値を渡す。ddx から採ると値がスクリーン
//    ピクセルになり、ウィンドウを小さくしたときだけ角丸としっぽが相対的に太る。
Shader "UI/StoryBubbleSDF"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}

        _Color ("Fill Color", Color) = (0.85,0.85,0.84,1)
        _BorderColor ("Border Color", Color) = (0,0,0,1)
        _BorderWidth ("Border Width (Reference px)", Float) = 4

        _Radius ("Corner Radius (Reference px)", Float) = 20

        // C# が毎回上書きする。インスペクタの値は Edit Mode のプレビュー用でしかない
        _RectSize ("Rect Size (Reference px)", Vector) = (720, 140, 0, 0)

        _TailWidth ("Tail Width (Reference px)", Float) = 36
        _TailHeight ("Tail Height (Reference px)", Float) = 24
        _TailCenter ("Tail Center (0=左端 1=右端)", Range(0,1)) = 0.22
        _TailSkew ("Tail Skew (Reference px)", Float) = 0
        [Toggle] _TailAtTop ("Tail At Top", Float) = 0

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_CLIP_RECT)] _UseUIClipRect ("Use UI Clip Rect", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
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
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local_fragment UNITY_UI_CLIP_RECT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex        : SV_POSITION;
                half4 color          : COLOR;
                float2 texcoord      : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
            };

            float4 _Color;
            float4 _BorderColor;
            float _BorderWidth;
            float _Radius;
            float4 _RectSize;
            float _TailWidth;
            float _TailHeight;
            float _TailCenter;
            float _TailSkew;
            float _TailAtTop;

            float4 _ClipRect;

            // ⚠️ URP の Core.hlsl には UnityGet2DClipping が無い（あれは組み込みパイプラインの
            //    UnityUI.cginc 側）。RectMask2D の下に置かれたときのために自前で持つ
            inline float StoryBubbleGet2DClipping(float2 position, float4 clipRect)
            {
                float2 inside = step(clipRect.xy, position) * step(position, clipRect.zw);
                return inside.x * inside.y;
            }

            v2f vert(appdata_t v)
            {
                v2f OUT;
                OUT.vertex = TransformObjectToHClip(v.vertex.xyz);
                OUT.texcoord = v.texcoord;

                // ⚠️ ここで _Color を掛けないこと。掛けると枠線側に CanvasGroup の
                //    alpha を渡す手段が無くなり、フェード中に枠だけ濃く残る
                OUT.color = v.color;
                OUT.worldPosition = v.vertex;
                return OUT;
            }

            // 角丸矩形の符号付き距離（iq）
            float sdRoundedBox(float2 p, float2 b, float r)
            {
                float2 q = abs(p) - b + float2(r, r);
                return min(max(q.x, q.y), 0.0) + length(max(q, 0.0)) - r;
            }

            // 三角形の符号付き距離（iq）。枠線幅を正しく出すため厳密距離を使う
            float sdTriangle(float2 p, float2 p0, float2 p1, float2 p2)
            {
                float2 e0 = p1 - p0, e1 = p2 - p1, e2 = p0 - p2;
                float2 v0 = p - p0,  v1 = p - p1,  v2 = p - p2;

                float2 pq0 = v0 - e0 * clamp(dot(v0, e0) / max(dot(e0, e0), 1e-8), 0.0, 1.0);
                float2 pq1 = v1 - e1 * clamp(dot(v1, e1) / max(dot(e1, e1), 1e-8), 0.0, 1.0);
                float2 pq2 = v2 - e2 * clamp(dot(v2, e2) / max(dot(e2, e2), 1e-8), 0.0, 1.0);

                float s = sign(e0.x * e2.y - e0.y * e2.x);

                float2 d = min(min(float2(dot(pq0, pq0), s * (v0.x * e0.y - v0.y * e0.x)),
                                   float2(dot(pq1, pq1), s * (v1.x * e1.y - v1.y * e1.x))),
                                   float2(dot(pq2, pq2), s * (v2.x * e2.y - v2.y * e2.x)));

                return -sqrt(d.x) * sign(d.y);
            }

            half4 frag(v2f IN) : SV_Target
            {
                float2 size = max(_RectSize.xy, float2(1.0, 1.0));
                float2 p = (IN.texcoord - 0.5) * size;

                // しっぽを常に「下辺」に置いた座標系へ写す。上向きのときだけ y を反転する
                float flip = _TailAtTop > 0.5 ? -1.0 : 1.0;
                float2 q = float2(p.x, p.y * flip);

                float tail = max(_TailHeight, 0.0);
                float border = max(_BorderWidth, 0.0);

                // 本体（しっぽの高さぶんだけ短くした角丸矩形）
                float2 boxHalf = float2(size.x * 0.5, max((size.y - tail) * 0.5, 0.5));
                float r = min(max(_Radius, 0.0), min(boxHalf.x, boxHalf.y));
                float dist = sdRoundedBox(float2(q.x, q.y - tail * 0.5), boxHalf, r);

                // ⚠️ しきい値を 0 付近まで下げないこと。三角形が潰れる（3 頂点がほぼ一直線）と
                //    sdTriangle の sign() が桁落ちで 0 を返し、距離が全点 0 になる。
                //    そうなると min() で本体の外側判定まで消え、角丸のないベタ矩形になる。
                //    1 参照単位あれば潰れないので、そこを下限にする
                if (tail > 1.0 && _TailWidth > 1.0)
                {
                    // ⚠️ 底辺を本体へ食い込ませる。食い込ませないと合流部に枠線が横切って
                    //    「しっぽが別の図形として貼ってある」ように見える。
                    //    食い込み量は枠線幅より大きくすること
                    float overlap = border * 2.0 + 2.0;
                    float baseY = -size.y * 0.5 + tail + overlap;
                    float cx = (_TailCenter - 0.5) * size.x;

                    float dTail = sdTriangle(
                        q,
                        float2(cx - _TailWidth * 0.5, baseY),
                        float2(cx + _TailWidth * 0.5, baseY),
                        float2(cx + _TailSkew, -size.y * 0.5));

                    dist = min(dist, dTail);
                }

                // アンチエイリアス幅は距離場の勾配から採る。参照単位のまま固定値にすると
                // 解像度によって輪郭のぼけ方が変わる
                float aa = max(fwidth(dist), 1e-5);
                float outerMask = saturate(0.5 - dist / aa);
                float innerMask = saturate(0.5 - (dist + border) / aa);
                float isBorder = saturate(outerMask - innerMask);

                half4 fillColor = _Color * IN.color;

                half4 borderColor = _BorderColor;
                borderColor.a *= IN.color.a;

                half4 finalColor = lerp(fillColor, borderColor, isBorder);
                finalColor.a *= outerMask;

                #ifdef UNITY_UI_CLIP_RECT
                finalColor.a *= StoryBubbleGet2DClipping(IN.worldPosition.xy, _ClipRect);
                #endif

                clip(finalColor.a - 0.001);

                return finalColor;
            }
            ENDHLSL
        }
    }

    Fallback "UI/Default"
}
