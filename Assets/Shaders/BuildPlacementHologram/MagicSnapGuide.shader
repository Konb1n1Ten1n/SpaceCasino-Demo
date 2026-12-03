Shader "Custom/MagicSnapGuide"
{
    Properties
    {
        [HDR] _BaseColor("Base Color (発光色)", Color) = (1.0, 1.0, 1.0, 1.0)
        _Speed("Magic Flow Speed (流れる速度)", Range(-10.0, 10.0)) = 3.0
        _PulseFrequency("Pulse Frequency (波の細かさ)", Range(1.0, 50.0)) = 15.0
        _EdgeFade("Edge Softness (フチのぼかし具合)", Range(0.1, 5.0)) = 2.0
        _CoreBrightness("Core Brightness (芯の明るさ)", Range(1.0, 5.0)) = 2.0
    }
    SubShader
    {
        // UIやエフェクト用途の半透明設定
        Tags 
        { 
            "RenderType"="Transparent" 
            "RenderPipeline"="UniversalPipeline" 
            "Queue"="Transparent" 
        }
        LOD 100

        // 魔法らしい光り方にするためのアルファブレンド（加算寄り）
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "UnlitMagicLine"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS   : POSITION;
                float2 uv           : TEXCOORD0;
                float4 color        : COLOR; // LineRendererからの頂点カラーを取得
            };

            struct Varyings
            {
                float4 positionHCS  : SV_POSITION;
                float2 uv           : TEXCOORD0;
                float4 color        : COLOR;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _Speed;
                float _PulseFrequency;
                float _EdgeFade;
                float _CoreBrightness;
            CBUFFER_END

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionHCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                o.color = v.color; // 頂点カラーをフラグメントへ渡す
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // 1. フチの透過処理 (Glow Effect)
                // UVのY軸(太さ方向)を使って、線の中心(0.5)を基準にフチへ向かってグラデーションさせる
                float edge = 1.0 - abs(i.uv.y - 0.5) * 2.0;
                edge = pow(max(0, edge), _EdgeFade); // 指数関数で芯を強調

                // 2. 魔法のエネルギーパルス (Flowing Pulse)
                // UVのX軸(長さ方向)と時間(_Time.y)を使って、流れる波を2種類作って合成する
                float time = _Time.y * _Speed;
                float wave1 = sin(i.uv.x * _PulseFrequency - time) * 0.5 + 0.5;
                float wave2 = sin(i.uv.x * (_PulseFrequency * 0.6) - time * 1.3) * 0.5 + 0.5;
                
                // 波を掛け合わせて、複雑でエネルギーっぽいチラつきにする
                float magicPattern = lerp(0.3, 1.0, wave1 * wave2);

                // 3. カラーの合成
                // [BaseColorプロパティ] × [LineRendererの色]
                half4 finalColor = _BaseColor * i.color;
                
                // アルファに波のパターンとフチのフェードを適用
                finalColor.a *= edge * magicPattern;
                
                // RGBの色自体にも波の強さを掛けて、芯の部分を光らせる
                finalColor.rgb *= edge * magicPattern * _CoreBrightness;

                return finalColor;
            }
            ENDHLSL
        }
    }
}