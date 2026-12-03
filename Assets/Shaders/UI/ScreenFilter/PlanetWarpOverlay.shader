// 惑星間ワープ演出用のフルスクリーンオーバーレイシェーダー。
// _Intensity: 星流しストリークと外周減光の強度（0〜1）
// _Flash:     テレポート瞬間のホワイトアウト強度（0〜1）
Shader "UI/SpaceCasino/PlanetWarpOverlay"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Intensity ("Warp Streak Intensity", Range(0, 1)) = 0
        _Flash ("Flash", Range(0, 1)) = 0
        _StreakColor ("Streak Color", Color) = (0.55, 0.82, 1.0, 1.0)
        _FlashColor ("Flash Color", Color) = (0.88, 0.96, 1.0, 1.0)
        _StreakCount ("Streak Count", Float) = 90
        _StreakSpeed ("Streak Speed", Float) = 2.6
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            static const float TWO_PI = 6.28318530718;

            struct appdata_t
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            float _Intensity;
            float _Flash;
            float4 _StreakColor;
            float4 _FlashColor;
            float _StreakCount;
            float _StreakSpeed;

            v2f vert(appdata_t v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float hash(float n)
            {
                return frac(sin(n) * 43758.5453);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // 画面中心を原点とし、アスペクト比を補正した座標
                float2 p = i.uv - 0.5;
                p.x *= _ScreenParams.x / _ScreenParams.y;

                float r = length(p);
                float angle01 = atan2(p.y, p.x) / TWO_PI + 0.5; // 0..1

                // 角度をストリーク本数で分割し、各ストリークへ乱数を割り当てる
                float seg = floor(angle01 * _StreakCount);
                float rnd = hash(seg);
                float rnd2 = hash(seg + 101.7);

                // ストリークの進行（中心→外周へ流れる）
                float speed = _StreakSpeed * (0.6 + 0.8 * rnd2);
                float t = frac(_Time.y * speed + rnd);
                float len = 0.30 + 0.45 * rnd;
                float head = t * (1.1 + len);

                // 半径方向の線分（head の後方 len の範囲を光らせる）
                float body = smoothstep(head - len, head, r) * (1.0 - smoothstep(head, head + 0.02, r));

                // 角度方向の細さ
                float lane = frac(angle01 * _StreakCount) - 0.5;
                float thin = 1.0 - smoothstep(0.0, 0.45, abs(lane));

                // 中心付近（トンネルの奥）はストリークを弱める
                float streak = body * thin * smoothstep(0.06, 0.35, r);

                // 中心の淡い発光と外周減光（トンネル没入感）
                float glow = (1.0 - smoothstep(0.0, 0.55, r)) * 0.22;
                float vignette = smoothstep(0.55, 1.05, r) * 0.55;

                // 立ち上がりを非線形に強調
                float intensity = _Intensity * _Intensity;

                float3 col = _StreakColor.rgb * (streak * 1.7 + glow) * intensity;
                float alpha = saturate(streak * 1.4 + glow + vignette) * intensity;

                // フラッシュ（テレポート瞬間のホワイトアウト）
                col = lerp(col, _FlashColor.rgb, _Flash);
                alpha = saturate(alpha + _Flash);

                return fixed4(col, alpha);
            }
            ENDCG
        }
    }

    Fallback Off
}
