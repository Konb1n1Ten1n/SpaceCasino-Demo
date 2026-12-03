Shader "Custom/ShootingStarSpeaker"
{
    Properties
    {
        [Header(Base Settings)]
        [MainTexture] _BaseMap("Base Map (Texture)", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (0.05, 0.05, 0.05, 1.0)

        [Header(Realistic Local Lighting)]
        _LocalLightDir("Local Light Direction", Vector) = (-0.5, 1.0, 0.5, 0.0)
        _AmbientColor("Ambient Color (環境光/影の色)", Color) = (0.02, 0.02, 0.03, 1.0)
        
        [HDR] _HighlightColor("Highlight Color (光沢の色)", Color) = (1.0, 1.0, 1.0, 1.0)
        _Shininess("Glossiness (表面のツヤ・滑らかさ)", Range(1.0, 256.0)) = 80.0
        _SpecularIntensity("Specular Intensity (光沢の強さ)", Range(0.0, 5.0)) = 1.5

        [Header(Meteor Shower Design)]
        [HDR] _StardustColor("Stardust Flake (星屑のラメ色)", Color) = (0.5, 0.8, 1.0, 1.0)
        _FlakeDensity("Flake Density (ラメの細かさ)", Float) = 250.0
        _FlakeThreshold("Flake Amount (ラメの量)", Range(0.0, 1.0)) = 0.95
        
        [HDR] _ShootingStarColor("Meteor Glow (流星の光)", Color) = (1.0, 0.8, 0.2, 1.0)
        _ShootingSpeed("Meteor Speed (流れる速度)", Range(0.0, 10.0)) = 2.0
        _MeteorDensity("Meteor Density (レーンの細かさ)", Range(1.0, 50.0)) = 10.0
        _MeteorAmount("Meteor Amount (星の降る量)", Range(0.0, 1.0)) = 0.4
        _MeteorLength("Meteor Length (尾の長さ)", Range(0.1, 5.0)) = 1.5
    }

    SubShader
    {
        Tags 
        { 
            "RenderType" = "Opaque" 
            "RenderPipeline" = "UniversalPipeline" 
            "Queue" = "Geometry" 
        }
        LOD 100

        Pass
        {
            Name "UnlitMeteorShowerShading"
            Tags { "LightMode" = "UniversalForward" } 

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalOS    : TEXCOORD1;
                float3 viewDirOS   : TEXCOORD2;
                float3 localPos    : TEXCOORD3;
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                
                float4 _LocalLightDir;
                half4 _AmbientColor;
                half4 _HighlightColor;
                float _Shininess;
                float _SpecularIntensity;

                half4 _StardustColor;
                float _FlakeDensity;
                float _FlakeThreshold;

                half4 _ShootingStarColor;
                float _ShootingSpeed;
                float _MeteorDensity;
                float _MeteorAmount;
                float _MeteorLength;
            CBUFFER_END

            float random3D(float3 pos)
            {
                return frac(sin(dot(pos, float3(12.9898, 78.233, 45.164))) * 43758.5453123);
            }

            // --- 追加: 2D平面上の流星を計算する関数 ---
            float calculateMeteor(float2 planeUV, float time, float speed, float density, float amount, float trailLength)
            {
                // 斜めに降らせるための軸計算（全体にマイナスをかけて進行方向を逆にする）
                float fallAxis = -(planeUV.y + planeUV.x * 0.5);
                float sideAxis = planeUV.x - planeUV.y * 0.5;
                
                float lane = floor(sideAxis * density);
                float randOffset = frac(sin(lane * 12.9898) * 43758.5453);
                float randSpeed = frac(sin(lane * 78.233) * 43758.5453) * 0.5 + 0.5;

                // 進行方向の位置とループ回数の取得
                float movement = fallAxis * 2.0 - time * speed * randSpeed + randOffset * 10.0;
                float starPosLocal = frac(movement); // (0.0~1.0, 1.0が先端)
                float loopCount = floor(movement);   // 現在の星の周回ID
                
                // レーンと周回IDをもとに、このタイミングで星を出現させるかランダム決定
                float spawnRandom = frac(sin(lane * 12.345 + loopCount * 67.89) * 43758.5453);
                float activeStar = step(1.0 - amount, spawnRandom);
                
                // 先端からの距離 (0.0が先端、大きくなるほど尾)
                float distFromHead = (1.0 - starPosLocal) * trailLength;
                
                // レーン中心からの横方向の距離 (-0.5 ~ 0.5)
                float laneCenter = (lane + 0.5) / density;
                float distSide = (sideAxis - laneCenter) * density;
                
                // 1. 先端の強めに光る丸いコア
                // 縦横のスケール比率を合わせて真円に近づける
                float circleDist = length(float2(distSide, distFromHead * (density / 2.0)));
                float core = smoothstep(0.35, 0.1, circleDist) * 2.5;

                // 2. 尾に行くほど細くなるトレイル
                // distFromHead (縦) に応じて、許容される distSide (横の幅) を小さくする
                float trailWidth = lerp(0.3, 0.0, saturate(distFromHead)); 
                float trailShape = smoothstep(trailWidth, trailWidth * 0.1, abs(distSide));
                float trailFade = smoothstep(1.0, 0.0, distFromHead); // 尾のフェードアウト
                float trail = trailShape * trailFade;

                // 合成
                float glow = max(core, trail) * activeStar;
                
                // ループの境界線のチラつきを消す
                glow *= smoothstep(0.0, 0.05, starPosLocal) * smoothstep(1.0, 0.95, starPosLocal);

                return glow;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.normalOS = IN.normalOS;
                
                float3 cameraPosOS = TransformWorldToObject(_WorldSpaceCameraPos);
                OUT.viewDirOS = cameraPosOS - IN.positionOS.xyz;
                OUT.localPos = IN.positionOS.xyz;
                
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * _BaseColor;

                float3 N = normalize(IN.normalOS);
                float3 L = normalize(_LocalLightDir.xyz);
                float3 V = normalize(IN.viewDirOS);
                float3 H = normalize(L + V);
                
                float NdotL = max(0.0, dot(N, L));
                float3 diffuse = texColor.rgb * lerp(_AmbientColor.rgb, float3(1.0, 1.0, 1.0), NdotL);

                float NdotH = max(0.0, dot(N, H));
                float specularTerm = pow(NdotH, _Shininess) * _SpecularIntensity;
                
                float NdotV = max(0.0, dot(N, V));
                float fresnel = pow(1.0 - NdotV, 3.0) * 0.15;

                float3 specular = _HighlightColor.rgb * (specularTerm + fresnel);


                // --- 星屑 (Stardust Flakes) ---
                float3 flakeGrid = floor(IN.localPos * _FlakeDensity);
                float flake = random3D(flakeGrid);
                flake = step(_FlakeThreshold, flake);
                float3 stardust = flake * _StardustColor.rgb * (specularTerm * 2.0 + NdotL * 0.5);


                // --- 流星群 (Meteor Shower) : トライプレーナー手法 ---
                // X軸・Y軸・Z軸それぞれの面から見た流星を計算し、面の向き（法線）に合わせてブレンドする
                
                // 1. 各面を構成するUV（ローカル座標の組み合わせ）
                float2 uvX = IN.localPos.zy; // 側面 (X軸方向から見た面)
                float2 uvZ = IN.localPos.xy; // 正背面 (Z軸方向から見た面)

                // 2. 各面ごとの流星を計算
                // ※Y面(上下面)は下記でブレンドウェイトが常に0になるため、meteorYの計算は不要
                float meteorX = calculateMeteor(uvX, _Time.y, _ShootingSpeed, _MeteorDensity, _MeteorAmount, _MeteorLength);
                float meteorZ = calculateMeteor(uvZ, _Time.y, _ShootingSpeed, _MeteorDensity, _MeteorAmount, _MeteorLength);

                // 3. 面の向き（法線 N）をもとにブレンド割合を計算
                float3 blendWeights = abs(N); 
                
                // ★側面(前後左右)だけに降らせるため、上下面(Y面)のウェイトを強制的に0にする
                blendWeights.y = 0.0;
                
                blendWeights /= (blendWeights.x + blendWeights.y + blendWeights.z + 0.0001); // 足して1になるよう正規化

                // 4. 合成
                float shootingGlow = meteorX * blendWeights.x + 
                                     meteorZ * blendWeights.z;

                float3 shootingStar = shootingGlow * _ShootingStarColor.rgb;


                float3 finalColor = diffuse + specular + stardust + shootingStar;


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif
                return half4(finalColor, texColor.a);
            }
            ENDHLSL
        }
    }
}
