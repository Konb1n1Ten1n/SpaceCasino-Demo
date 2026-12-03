Shader "Skybox/Space Nebula"
{
    Properties
    {
        [Header(Stars)]
        _StarDensity ("Star Density", Range(0, 1000)) = 500
        _StarBrightness ("Star Brightness", Range(0, 5)) = 2.0
        _StarTwinkleSpeed ("Twinkle Speed", Range(0, 10)) = 1.5
        _StarSizeMin ("Star Size Min", Range(0.001, 0.1)) = 0.02
        _StarSizeMax ("Star Size Max", Range(0.001, 0.2)) = 0.08
        _RareStarMultiplier ("Rare Star Size Multiplier", Range(1, 5)) = 2.0
        _RareStarProbability ("Rare Star Probability", Range(0, 1)) = 0.05
        
        [Header(Nebula)]
        _NebulaColor1 ("Nebula Color 1", Color) = (0.3, 0.1, 0.5, 1)
        _NebulaColor2 ("Nebula Color 2", Color) = (0.1, 0.3, 0.6, 1)
        _NebulaColor3 ("Nebula Color 3", Color) = (0.6, 0.2, 0.4, 1)
        _NebulaIntensity ("Nebula Intensity", Range(0, 2)) = 0.8
        _NebulaScale ("Nebula Scale", Range(0.1, 10)) = 2.0
        _NebulaSpeed ("Nebula Animation Speed", Range(0, 1)) = 0.1
        
        [Header(Space Gradient)]
        _HorizonColor ("Horizon Color", Color) = (0.05, 0.05, 0.15, 1)
        _ZenithColor ("Zenith Color", Color) = (0.01, 0.01, 0.05, 1)
        _GradientPower ("Gradient Power", Range(0.1, 5)) = 1.5
        
        [Header(Dust)]
        _DustColor ("Dust Color", Color) = (0.3, 0.3, 0.4, 0.3)
        _DustIntensity ("Dust Intensity", Range(0, 1)) = 0.3
    }
    
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off
        
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            
            struct appdata
            {
                float4 vertex : POSITION;
                float3 texcoord : TEXCOORD0;
            };
            
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
            };
            
            float _StarDensity;
            float _StarBrightness;
            float _StarTwinkleSpeed;
            float _StarSizeMin;
            float _StarSizeMax;
            float _RareStarMultiplier;
            float _RareStarProbability;
            
            float4 _NebulaColor1;
            float4 _NebulaColor2;
            float4 _NebulaColor3;
            float _NebulaIntensity;
            float _NebulaScale;
            float _NebulaSpeed;
            
            float4 _HorizonColor;
            float4 _ZenithColor;
            float _GradientPower;
            
            float4 _DustColor;
            float _DustIntensity;
            
            // ハッシュ関数
            float hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }
            
            // 3Dノイズ関数
            float noise(float3 x)
            {
                float3 p = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                
                float n = p.x + p.y * 157.0 + 113.0 * p.z;
                
                return lerp(
                    lerp(
                        lerp(hash(float3(n + 0.0, 0, 0)), hash(float3(n + 1.0, 0, 0)), f.x),
                        lerp(hash(float3(n + 157.0, 0, 0)), hash(float3(n + 158.0, 0, 0)), f.x),
                        f.y),
                    lerp(
                        lerp(hash(float3(n + 113.0, 0, 0)), hash(float3(n + 114.0, 0, 0)), f.x),
                        lerp(hash(float3(n + 270.0, 0, 0)), hash(float3(n + 271.0, 0, 0)), f.x),
                        f.y),
                    f.z);
            }
            
            // フラクタルブラウニアンモーション
            float fbm(float3 p)
            {
                float f = 0.0;
                f += 0.5000 * noise(p); p *= 2.01;
                f += 0.2500 * noise(p); p *= 2.02;
                f += 0.1250 * noise(p); p *= 2.03;
                f += 0.0625 * noise(p);
                return f;
            }
            
            // 星の生成（輝きエフェクト付き）
            float3 starsWithColor(float3 direction, float density, out float intensity)
            {
                float3 p = direction * density;
                float3 id = floor(p);
                float3 f = frac(p);
                
                float minDist = 1.0;
                float3 closestId = float3(0, 0, 0);
                
                for (int z = -1; z <= 1; z++)
                {
                    for (int y = -1; y <= 1; y++)
                    {
                        for (int x = -1; x <= 1; x++)
                        {
                            float3 neighbor = float3(x, y, z);
                            float3 starPoint = neighbor + hash(id + neighbor);
                            float3 diff = starPoint - f;
                            float dist = length(diff);
                            if (dist < minDist)
                            {
                                minDist = dist;
                                closestId = id + neighbor;
                            }
                        }
                    }
                }
                
                // 各星ごとにランダムなサイズを生成
                float h = hash(closestId);
                float starSize = lerp(_StarSizeMin, _StarSizeMax, h);
                
                // 一部の星をさらに大きく（レア）
                float rareStar = hash(closestId * 2.5);
                bool isRareStar = rareStar > (1.0 - _RareStarProbability);
                if (isRareStar)
                {
                    starSize *= _RareStarMultiplier;
                }
                
                // 明滅効果
                float twinkle = sin(_Time.y * _StarTwinkleSpeed + h * 6.28) * 0.5 + 0.5;
                twinkle = lerp(0.7, 1.2, twinkle);
                
                // 星のサイズに基づくぼかし係数（大きいほどぼける）
                float blurFactor = saturate(starSize / _StarSizeMax);
                float softness = lerp(1.0, 3.0, blurFactor);
                
                // 星のコア（中心部）- サイズが大きいほどソフトに
                float coreEdge = starSize * softness;
                float starCore = smoothstep(coreEdge, 0.0, minDist);
                float corePower = lerp(0.5, 0.8, blurFactor);
                starCore = pow(starCore, corePower) * lerp(3.0, 2.0, blurFactor);
                
                // 強力なグロー効果（大きい星ほど拡散）
                float glowSpread = lerp(1.0, 2.0, blurFactor);
                float glow1 = smoothstep(starSize * 4.0 * glowSpread, 0.0, minDist) * lerp(1.2, 1.5, blurFactor);
                float glow2 = smoothstep(starSize * 8.0 * glowSpread, 0.0, minDist) * lerp(0.8, 1.2, blurFactor);
                float glow3 = smoothstep(starSize * 15.0 * glowSpread, 0.0, minDist) * lerp(0.4, 0.8, blurFactor);
                
                // 十字の輝き（スパイク）効果 - 大きい星ほどソフトに
                float2 spikeDir = f.xy - 0.5;
                float spikeSharpness = lerp(20.0, 10.0, blurFactor);
                float crossSpike = max(
                    exp(-abs(spikeDir.x) * spikeSharpness),
                    exp(-abs(spikeDir.y) * spikeSharpness)
                ) * smoothstep(starSize * 12.0 * glowSpread, 0.0, minDist) * lerp(0.6, 0.9, blurFactor);
                
                // レアな星には4方向の光条（大きいのでよりぼかす）
                float spike = 0.0;
                if (isRareStar)
                {
                    float angle = atan2(spikeDir.y, spikeDir.x);
                    float spikePattern = pow(abs(sin(angle * 2.0)), lerp(0.3, 0.5, blurFactor));
                    spike = spikePattern * smoothstep(starSize * 20.0 * glowSpread, 0.0, minDist) * lerp(0.8, 1.2, blurFactor);
                }
                
                // 星の色（温度による色の違い）
                float colorSeed = hash(closestId * 1.7);
                float3 starColor;
                if (colorSeed > 0.85)
                {
                    starColor = float3(0.8, 0.9, 1.2);
                }
                else if (colorSeed > 0.4)
                {
                    starColor = float3(1.0, 0.95, 0.85);
                }
                else if (colorSeed > 0.15)
                {
                    starColor = float3(1.1, 0.9, 0.7);
                }
                else
                {
                    starColor = float3(1.2, 0.7, 0.5);
                }
                
                // 全ての効果を合成
                intensity = (starCore + glow1 + glow2 + glow3 + crossSpike + spike) * twinkle;
                
                return starColor * intensity;
            }
            
            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = v.texcoord;
                return o;
            }
            
            fixed4 frag(v2f i) : SV_Target
            {
                float3 dir = normalize(i.worldPos);
                
                // 基本グラデーション
                float verticalGradient = pow(saturate(dir.y * 0.5 + 0.5), _GradientPower);
                float3 baseColor = lerp(_HorizonColor.rgb, _ZenithColor.rgb, verticalGradient);
                
                // 星雲エフェクト
                float3 nebulaPos = dir * _NebulaScale + _Time.y * _NebulaSpeed * 0.1;
                float nebula1 = fbm(nebulaPos);
                float nebula2 = fbm(nebulaPos * 1.5 + float3(10.0, 5.0, 3.0));
                float nebula3 = fbm(nebulaPos * 2.0 - float3(5.0, 10.0, 8.0));
                
                float3 nebulaColor = _NebulaColor1.rgb * nebula1 +
                                     _NebulaColor2.rgb * nebula2 * 0.7 +
                                     _NebulaColor3.rgb * nebula3 * 0.5;
                
                nebulaColor *= _NebulaIntensity;
                
                // ダストエフェクト
                float dust = fbm(dir * 15.0 + _Time.y * 0.02);
                dust = pow(dust, 2.0);
                float3 dustColor = _DustColor.rgb * dust * _DustIntensity;
                
                // 星の生成（色付き）
                float starIntensity1, starIntensity2;
                float3 starField = starsWithColor(dir, _StarDensity, starIntensity1);
                starField *= _StarBrightness;
                
                // 大きな明るい星
                float3 brightStars = starsWithColor(dir, _StarDensity * 0.1, starIntensity2);
                brightStars *= _StarBrightness * 2.5;
                
                // 色の合成
                float3 finalColor = baseColor;
                finalColor += nebulaColor;
                finalColor += dustColor;
                finalColor += starField;
                finalColor += brightStars;
                
                // HDR対応のため、saturateを外して明るい部分を保持
                finalColor = max(finalColor, 0.0);
                
                return fixed4(finalColor, 1.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
