Shader "Skybox/Space Nebula Extended"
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
        
        [Header(Milky Way)]
        _MilkyWayColor ("Milky Way Color", Color) = (0.6, 0.3, 0.9, 1.0)
        _MilkyWayIntensity ("Milky Way Intensity", Range(0, 5)) = 1.2
        _MilkyWayWidth ("Milky Way Width", Range(0.1, 10)) = 3.5
        _MilkyWayAngle ("Milky Way Angle", Range(-3.14159, 3.14159)) = 0.5
        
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

        [Header(BGM Reactive)]
        _BgmSkyReactStrength ("BGM React Strength", Range(0, 3)) = 0.8

        // ── 遠方銀河 ─────────────────────────────────────────────────────────────
        // 常設の焼き込み。実ジオメトリの大型天体（SkyCelestialBodies）より更に遠い「奥行き」を担当する。
        // Params は (見かけの大きさ, 傾き 0=真横 1=正面, 渦の巻き数, 腕のコントラスト)。
        [Header(Distant Galaxies)]
        _Galaxy0Dir ("Galaxy 0 Direction", Vector) = (-0.62, 0.28, 0.73, 0)
        _Galaxy0Params ("Galaxy 0 Params", Vector) = (0.135, 0.55, 2.6, 0.8)
        _Galaxy0Color ("Galaxy 0 Color", Color) = (0.72, 0.62, 1.0, 1)
        _Galaxy0Intensity ("Galaxy 0 Intensity", Range(0, 5)) = 1.5

        _Galaxy1Dir ("Galaxy 1 Direction", Vector) = (0.36, -0.12, -0.92, 0)
        _Galaxy1Params ("Galaxy 1 Params", Vector) = (0.032, 0.85, 0.0, 0.0)
        _Galaxy1Color ("Galaxy 1 Color", Color) = (1.0, 0.86, 0.62, 1)
        _Galaxy1Intensity ("Galaxy 1 Intensity", Range(0, 5)) = 0.9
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
            
            float4 _MilkyWayColor;
            float _MilkyWayIntensity;
            float _MilkyWayWidth;
            float _MilkyWayAngle;
            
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

            // BGMリアクティブ。_CasinoBgmLevel/_CasinoBgmBeat は Shader.SetGlobalFloat で駆動するグローバル値。
            // _BgmSkyReactStrength はマテリアル側の反応強度。
            float _CasinoBgmLevel;
            float _CasinoBgmBeat;
            float _BgmSkyReactStrength;

            // ── 遠方銀河（マテリアル側の常設値）──
            float4 _Galaxy0Dir;
            float4 _Galaxy0Params;
            float4 _Galaxy0Color;
            float  _Galaxy0Intensity;
            float4 _Galaxy1Dir;
            float4 _Galaxy1Params;
            float4 _Galaxy1Color;
            float  _Galaxy1Intensity;

            // ── 稀な天体イベント（SkyEventDirector が Shader.SetGlobal* で駆動する）──
            // ⚠️ どれも既定値 0 で「出ていない」を意味する。マテリアルには載せていないので
            //    インスペクタから探しても無い。ディレクターを止めれば 0 に戻って消える。
            //
            // 滞在中の惑星から見た「上」。オーロラの地平線帯をどちらに敷くかに使う。
            // 惑星の上を歩き回るのでワールドの Y 軸では代用できない（裏側では足元に出てしまう）。
            float4 _SkyLocalUp;

            // xyz = 彗星の方向 / w = 強度
            float4 _SkyCometHead;
            // xyz = 尾の伸びる方向（頭の位置での接線）/ w = 尾の長さ(rad)
            float4 _SkyCometTail;
            float4 _SkyCometColor;

            // xyz = 超新星の方向 / w = 強度
            float4 _SkySupernova;
            float4 _SkySupernovaColor;
            // x = 殻の半径(rad) / y = 殻の太さ(rad)
            float4 _SkySupernovaParams;

            // x = 強度 / y = 帯の下端（ローカル上方向との内積）/ z = 帯の高さ / w = 揺れの速さ
            float4 _SkyAurora;
            float4 _SkyAuroraColorA;
            float4 _SkyAuroraColorB;

            float hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }
            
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
            
            float fbm(float3 p)
            {
                float f = 0.0;
                f += 0.5000 * noise(p); p *= 2.01;
                f += 0.2500 * noise(p); p *= 2.02;
                f += 0.1250 * noise(p); p *= 2.03;
                f += 0.0625 * noise(p);
                return f;
            }
            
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
                
                float h = hash(closestId);
                float colorSeed = hash(closestId * 1.7);
                
                // ■ 恒星の色温度とスケールの連動
                // colorSeed(0.0 = 低温/赤色矮星 -> 1.0 = 高温/青色巨星)
                // 高温の星ほど巨大で明るくなるように乗数を計算
                float tempScaleMultiplier = lerp(0.6, 2.0, colorSeed);
                float starSize = lerp(_StarSizeMin, _StarSizeMax, h) * tempScaleMultiplier;
                
                float rareStar = hash(closestId * 2.5);
                bool isRareStar = rareStar > (1.0 - _RareStarProbability);
                if (isRareStar)
                {
                    starSize *= _RareStarMultiplier;
                }
                
                float twinkle = sin(_Time.y * _StarTwinkleSpeed + h * 6.28) * 0.5 + 0.5;
                twinkle = lerp(0.7, 1.2, twinkle);
                
                float blurFactor = saturate(starSize / (_StarSizeMax * 2.0));
                float softness = lerp(1.0, 3.0, blurFactor);
                
                float coreEdge = starSize * softness;
                float starCore = smoothstep(coreEdge, 0.0, minDist);
                float corePower = lerp(0.5, 0.8, blurFactor);
                starCore = pow(starCore, corePower) * lerp(3.0, 2.0, blurFactor);
                
                float glowSpread = lerp(1.0, 2.0, blurFactor);
                float glow1 = smoothstep(starSize * 4.0 * glowSpread, 0.0, minDist) * lerp(1.2, 1.5, blurFactor);
                float glow2 = smoothstep(starSize * 8.0 * glowSpread, 0.0, minDist) * lerp(0.8, 1.2, blurFactor);
                float glow3 = smoothstep(starSize * 15.0 * glowSpread, 0.0, minDist) * lerp(0.4, 0.8, blurFactor);
                
                float2 spikeDir = f.xy - 0.5;
                float spikeSharpness = lerp(20.0, 10.0, blurFactor);
                float crossSpike = max(
                    exp(-abs(spikeDir.x) * spikeSharpness),
                    exp(-abs(spikeDir.y) * spikeSharpness)
                ) * smoothstep(starSize * 12.0 * glowSpread, 0.0, minDist) * lerp(0.6, 0.9, blurFactor);
                
                float spike = 0.0;
                if (isRareStar)
                {
                    float angle = atan2(spikeDir.y, spikeDir.x);
                    float spikePattern = pow(abs(sin(angle * 2.0)), lerp(0.3, 0.5, blurFactor));
                    spike = spikePattern * smoothstep(starSize * 20.0 * glowSpread, 0.0, minDist) * lerp(0.8, 1.2, blurFactor);
                }
                
                // ■ 恒星の色彩グラデーション
                float3 colorRedDwarf = float3(1.2, 0.4, 0.2); // 赤色矮星
                float3 colorSun = float3(1.0, 0.95, 0.85);    // 太陽型
                float3 colorBlueGiant = float3(0.5, 0.8, 1.8); // 青色巨星
                
                float3 starColor;
                if (colorSeed < 0.5)
                {
                    // 赤から白・黄色へのグラデーション
                    starColor = lerp(colorRedDwarf, colorSun, colorSeed * 2.0);
                }
                else
                {
                    // 白から青へのグラデーション
                    starColor = lerp(colorSun, colorBlueGiant, (colorSeed - 0.5) * 2.0);
                }
                
                intensity = (starCore + glow1 + glow2 + glow3 + crossSpike + spike) * twinkle;
                return starColor * intensity;
            }
            
            /// 指定方向まわりの局所2軸を作る。真上／真下を向いていても破綻しないようにする。
            void BuildBasis(float3 axis, out float3 tx, out float3 ty)
            {
                float3 up = abs(axis.y) > 0.95 ? float3(1, 0, 0) : float3(0, 1, 0);
                tx = normalize(cross(up, axis));
                ty = cross(axis, tx);
            }

            /// 中心方向まわりの接平面へ視線を射影する（gnomonic）。cosA が 0 に近いと発散するので、
            /// 呼ぶ側で「裏側は描かない」を必ず先に判定すること。
            float2 ProjectToTangent(float3 dir, float3 center, float cosA, float3 tx, float3 ty)
            {
                float3 p = dir / max(cosA, 1e-4);
                return float2(dot(p, tx), dot(p, ty));
            }

            /// 遠方の渦巻き銀河。params = (見かけの大きさ, 傾き, 渦の巻き数, 腕のコントラスト)。
            /// 腕のコントラストを 0 にすると腕が消えて球状星団のような塊になる。
            float3 galaxyContribution(float3 dir, float3 center, float4 params, float3 color, float intensity)
            {
                if (intensity <= 0.0001) return float3(0, 0, 0);
                if (dot(center, center) < 1e-6) return float3(0, 0, 0);

                center = normalize(center);
                float cosA = dot(dir, center);
                // 反対側の半天には描かない。落ち込みは exp で効くので境界に段差は出ない
                if (cosA <= 0.15) return float3(0, 0, 0);

                float3 tx, ty;
                BuildBasis(center, tx, ty);
                float2 uv = ProjectToTangent(dir, center, cosA, tx, ty);

                float scale = max(params.x, 1e-3);
                float incl = max(params.y, 0.08);
                uv.y /= incl;
                uv /= scale;

                float r = length(uv);
                // ⚠️ ここで打ち切ること。打ち切らないと、この関数の残り（atan2・log・ノイズ）を
                //    空の半分の画素で走らせることになる。実装中に「打ち切り無し＋粒立ちを
                //    fbm(4オクターブ)」で計測したときは銀河2つで 18.1→22.2ms（+4.07ms/フレーム）
                //    かかっており、この打ち切りと下のノイズ 1 オクターブ化で計測差 -1.0ms
                //    （誤差範囲）まで落ちた。どちらの版もコミットしていないので、
                //    履歴からは検証できない数値であることに注意。
                //    exp(-6*1.6) は 6.7e-5 で、この先は加算しても絵に出ない。
                if (r > 6.0) return float3(0, 0, 0);

                float disk = exp(-r * 1.6);
                float core = exp(-r * r * 9.0);

                // 腕を切ってある天体（球状星団など）では対数螺旋の計算ごと飛ばす
                float arms = 1.0;
                if (params.w > 0.001)
                {
                    float theta = atan2(uv.y, uv.x);
                    float spiral = cos(2.0 * (theta - log(r + 0.25) * params.z)) * 0.5 + 0.5;
                    arms = lerp(1.0, spiral, saturate(params.w));
                }

                float density = disk * arms + core * 2.2;
                if (density < 0.002) return float3(0, 0, 0);

                // 星の粒立ち。のっぺりした楕円にしないための下地。
                // fbm() は 4 オクターブでハッシュを 32 回引くので、ここは noise() 1 回で足りる。
                density *= 0.72 + 0.55 * noise(dir * 90.0);

                return color * density * intensity;
            }

            /// 長期滞在する彗星。頭のコアとグロー、尾は頭から tail 方向へ広がりながら薄れる。
            float3 cometContribution(float3 dir)
            {
                float intensity = _SkyCometHead.w;
                if (intensity <= 0.0001) return float3(0, 0, 0);
                if (dot(_SkyCometHead.xyz, _SkyCometHead.xyz) < 1e-6) return float3(0, 0, 0);

                float3 c = normalize(_SkyCometHead.xyz);
                float cosA = dot(dir, c);
                if (cosA <= 0.0) return float3(0, 0, 0);

                float ang = acos(clamp(cosA, -1.0, 1.0));
                // ⚠️ 打ち切りを入れないと、尾の fbm を空の 1/4 の画素で走らせることになる。
                //    頭のグローは exp(-ang/0.0065) なので 0.1rad より外は完全に消えている。
                float tailReach = max(_SkyCometTail.w, 0.0) + 0.12;
                if (ang > tailReach) return float3(0, 0, 0);

                float core = exp(-ang * ang / 2.0e-5);
                float glow = exp(-ang / 0.0065);

                // 尾。中心からの角度ベクトルを尾方向とその直交方向へ分解する
                float3 t = _SkyCometTail.xyz;
                float tailShape = 0.0;
                if (dot(t, t) > 1e-6)
                {
                    t = normalize(t - c * dot(t, c));
                    float3 perp = dir - c * cosA;
                    float alongT = dot(perp, t);
                    if (alongT > 0.0)
                    {
                        float tailLen = max(_SkyCometTail.w, 1e-4);
                        float across = length(perp - t * alongT);
                        float s = saturate(alongT / tailLen);
                        // 根元は細く、先へ行くほど広がりながら薄れる
                        float widen = lerp(0.0035, 0.030, s);
                        float fall = (1.0 - s) * (1.0 - s);
                        tailShape = exp(-(across * across) / (widen * widen)) * fall;
                        // 尾のむら。形が出ていない画素では fbm を引かない
                        if (tailShape > 0.002)
                            tailShape *= 0.65 + 0.6 * fbm(dir * 40.0 + _Time.y * 0.05);
                    }
                }

                return _SkyCometColor.rgb * (core * 3.0 + glow * 1.2 + tailShape * 1.7) * intensity;
            }

            /// 超新星。点光源＋十字のスパイク＋外へ広がる殻。
            float3 supernovaContribution(float3 dir)
            {
                float intensity = _SkySupernova.w;
                if (intensity <= 0.0001) return float3(0, 0, 0);
                if (dot(_SkySupernova.xyz, _SkySupernova.xyz) < 1e-6) return float3(0, 0, 0);

                float3 c = normalize(_SkySupernova.xyz);
                float cosA = dot(dir, c);
                if (cosA <= 0.0) return float3(0, 0, 0);

                float ang = acos(clamp(cosA, -1.0, 1.0));

                // ⚠️ 打ち切り必須。殻の fbm(dir*320) を空の半分で走らせると数 ms 単位で効く。
                //    いちばん遠くまで届くのは殻（半径 + 太さ）とスパイク（exp(-ang/0.05)）。
                float reach = max(_SkySupernovaParams.x + _SkySupernovaParams.y * 3.0, 0.30);
                if (ang > reach) return float3(0, 0, 0);

                float core = exp(-ang * ang / 8.0e-6) * 4.0;
                float glow = exp(-ang / 0.011) * 1.5;
                // コアと殻のあいだが空くと的（レティクル）に見えるので、薄い霞で埋める
                float haze = exp(-ang / 0.032) * 0.30;

                float3 tx, ty;
                BuildBasis(c, tx, ty);
                float3 perp = dir - c * cosA;
                float2 uv = float2(dot(perp, tx), dot(perp, ty));
                float spike = max(exp(-abs(uv.x) * 260.0), exp(-abs(uv.y) * 260.0))
                              * exp(-ang / 0.05) * 0.9;

                float shellRadius = _SkySupernovaParams.x;
                float shellWidth = max(_SkySupernovaParams.y, 1e-4);
                float shell = 0.0;
                // 殻の帯からじゅうぶん外れている画素ではノイズを引かない
                if (shellRadius > 0.0001 && abs(ang - shellRadius) < shellWidth * 3.0)
                {
                    float d = (ang - shellRadius) / shellWidth;
                    // ⚠️ きれいな真円のままだと UI のレティクルに見える。ノイズで縁を崩す。
                    //    殻の太さは 0.01rad 程度しかないので、ノイズの周波数もそれに見合う細かさが要る。
                    //    dir*26 のような低い周波数では殻の内側でほとんど値が変わらず、崩れない。
                    shell = exp(-d * d) * 0.42;
                    shell *= 0.20 + 1.25 * fbm(dir * 320.0);
                }

                return _SkySupernovaColor.rgb * (core + glow + haze + spike + shell) * intensity;
            }

            /// オーロラ帯。滞在中の惑星のローカル上方向を基準に、地平線寄りへカーテンを敷く。
            float3 auroraContribution(float3 dir)
            {
                float intensity = _SkyAurora.x;
                if (intensity <= 0.0001) return float3(0, 0, 0);

                float3 localUp = _SkyLocalUp.xyz;
                // ディレクターが未設定でもワールド上方向で成立させる
                if (dot(localUp, localUp) < 1e-6) localUp = float3(0, 1, 0);
                localUp = normalize(localUp);

                float upDot = dot(dir, localUp);
                // 足元側には出さない
                if (upDot < -0.08) return float3(0, 0, 0);

                float bandBottom = _SkyAurora.y;
                float bandHeight = max(_SkyAurora.z, 1e-3);
                float h = (upDot - bandBottom) / bandHeight;
                // 余裕をみて外側でも計算を続ける（上端をノイズで崩すため）
                if (h < -0.4 || h > 1.4) return float3(0, 0, 0);

                // 地平線まわりの方位。カーテンは方位方向に速く、高さ方向にゆっくり変化させる
                float3 tx, ty;
                BuildBasis(localUp, tx, ty);
                float2 hp = float2(dot(dir, tx), dot(dir, ty));
                // 真上／真下を向くと水平成分が消えて方位が決まらない
                if (dot(hp, hp) < 1e-8) return float3(0, 0, 0);
                float2 hpn = normalize(hp);

                float t = _Time.y * _SkyAurora.w;

                // ⚠️ 方位角(atan2)でノイズを引いてはいけない。±π の継ぎ目でノイズが不連続になり、
                //    空に 1 本の垂直な切れ目が入る。単位円上の座標をそのまま 3D ノイズへ渡せば
                //    一周して必ず元へ戻るので継ぎ目が出ない。半径がそのまま周方向の周波数になる。
                //
                // 帯を一様に塗ると「2 本目の天の川」にしか見えないので、
                // 方位ごとに出ている／出ていないを作り、上端を崩して初めてカーテンに見える。
                float body = fbm(float3(hpn * 6.0, t * 0.15 + upDot * 2.0));
                float presence = smoothstep(0.38, 0.68, body);
                if (presence <= 0.0) return float3(0, 0, 0);

                float topJitter = (fbm(float3(hpn * 11.0, 3.1 + t * 0.2)) - 0.5) * 0.55;
                float hh = h + topJitter;
                if (hh < 0.0 || hh > 1.0) return float3(0, 0, 0);

                // 下端は地面に接するので締め、上端は長く引いて裾にする
                float vertical = smoothstep(0.0, 0.22, hh) * smoothstep(1.0, 0.30, hh);

                // 縦の筋。周方向にだけ細かくして、光の柱が立って見えるようにする
                float rays = fbm(float3(hpn * 20.0, t * 0.5 + upDot * 1.2));
                float curtain = presence * (0.30 + 0.95 * pow(saturate(rays), 1.6));

                float3 col = lerp(_SkyAuroraColorA.rgb, _SkyAuroraColorB.rgb, saturate(hh * 1.25));
                return col * curtain * vertical * intensity;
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
                
                float verticalGradient = pow(saturate(dir.y * 0.5 + 0.5), _GradientPower);
                float3 baseColor = lerp(_HorizonColor.rgb, _ZenithColor.rgb, verticalGradient);
                
                // ■ 天の川 (Milky Way) の生成
                float mwSin, mwCos;
                sincos(_MilkyWayAngle, mwSin, mwCos);
                // 角度をつけて帯を回転
                float3 mwDir = float3(
                    dir.x * mwCos - dir.y * mwSin,
                    dir.x * mwSin + dir.y * mwCos,
                    dir.z
                );
                
                // Y軸ベースの帯を作成し、エッジをシャープに
                float band = 1.0 - saturate(abs(mwDir.y) * _MilkyWayWidth);
                band = pow(band, 2.5);
                
                // ノイズを重ねてガスや暗黒星雲のムラを表現
                float mwNoise1 = fbm(dir * 10.0 + _Time.y * 0.005);
                float mwNoise2 = fbm(dir * 25.0 - _Time.y * 0.01);
                float mwDensity = (mwNoise1 * 0.7 + mwNoise2 * 0.3);
                
                // 暗黒星雲（光を遮る黒い部分）
                float darkNebula = smoothstep(0.4, 0.7, fbm(dir * 15.0));
                
                float3 milkyWayColor = _MilkyWayColor.rgb * band * mwDensity * (1.0 - darkNebula * 0.6) * _MilkyWayIntensity;
                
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
                
                // 星の生成
                float starIntensity1, starIntensity2;
                float3 starField = starsWithColor(dir, _StarDensity, starIntensity1);
                starField *= _StarBrightness;
                
                float3 brightStars = starsWithColor(dir, _StarDensity * 0.1, starIntensity2);
                brightStars *= _StarBrightness * 2.5;

                // BGMビートに応じて星・星雲・天の川の輝度を持ち上げる（滞在外は _CasinoBgm* が0で不変）
                float bgmSkyBoost = 1.0 + saturate(_CasinoBgmLevel + _CasinoBgmBeat) * _BgmSkyReactStrength;
                
                // 遠方銀河（常設）
                float3 galaxies =
                    galaxyContribution(dir, _Galaxy0Dir.xyz, _Galaxy0Params, _Galaxy0Color.rgb, _Galaxy0Intensity) +
                    galaxyContribution(dir, _Galaxy1Dir.xyz, _Galaxy1Params, _Galaxy1Color.rgb, _Galaxy1Intensity);

                // 稀な天体イベント（出ていないときは全部 0 を返す）
                float3 events = cometContribution(dir) + supernovaContribution(dir) + auroraContribution(dir);

                // 合成
                float3 finalColor = baseColor;
                finalColor += milkyWayColor * bgmSkyBoost; // 天の川を加算
                finalColor += nebulaColor * bgmSkyBoost;
                finalColor += dustColor;
                finalColor += galaxies * bgmSkyBoost;
                finalColor += starField * bgmSkyBoost;
                finalColor += brightStars * bgmSkyBoost;
                // イベントは BGM で明滅させない。演出の輝度がビートに乗ると別物に見える
                finalColor += events;

                finalColor = max(finalColor, 0.0);
                
                return fixed4(finalColor, 1.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
