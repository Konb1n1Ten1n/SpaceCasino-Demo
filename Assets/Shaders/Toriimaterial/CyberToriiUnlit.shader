Shader "SpaceCasino/CyberTorii_LEDMatrix"
{
    Properties
    {
        [Header(LED Matrix Settings)]
        [HDR] _LEDColor1 ("LED Color 1 (HDR)", Color) = (1.0, 0.0, 0.2, 1.0) // ネオンレッド
        [HDR] _LEDColor2 ("LED Color 2 (HDR)", Color) = (1.0, 0.8, 0.0, 1.0) // カジノゴールド
        
        _GridDensity ("Grid Density", Range(1.0, 150.0)) = 50.0
        _DotSize ("LED Dot Size", Range(0.1, 0.5)) = 0.35
        _HousingColor ("Housing Color", Color) = (0.012, 0.016, 0.025, 1.0)
        _LEDIntensity ("LED Intensity", Range(0.0, 1.0)) = 1.0
        
        [Space(15)]
        [Header(Animation Settings)]
        _ScanSpeed ("Scan Speed", Range(0.0, 20.0)) = 10.0
        _ScanBandWidth ("Scan Band Width", Range(0.1, 0.9)) = 0.8 // 1に近いほど帯が細く鋭くなる
        _BlinkRate ("Blink Rate", Range(0.0, 30.0)) = 15.0
        _BlinkThreshold ("Blink Density", Range(0.0, 1.0)) = 0.95

        [HideInInspector] _BuildHologramMode("Build Hologram Mode", Float) = 0
        [HideInInspector] _BuildHologramInvalid("Build Hologram Invalid", Float) = 0
        [HideInInspector] [HDR] _BuildHologramColor("Build Hologram Color", Color) = (0.0, 1.4, 2.2, 1)
        [HideInInspector] [HDR] _BuildHologramInvalidColor("Build Hologram Invalid Color", Color) = (2.5, 0.15, 0.1, 1)
        [HideInInspector] _BuildHologramAlpha("Build Hologram Alpha", Range(0.05, 1.0)) = 0.42
        [HideInInspector] _BuildHologramNoiseScale("Build Hologram Noise Scale", Range(0.1, 20.0)) = 7.5
        [HideInInspector] _BuildHologramNoiseSpeed("Build Hologram Noise Speed", Range(0.1, 10.0)) = 2.0
        [HideInInspector] _BuildHologramGlitchStrength("Build Hologram Glitch Strength", Range(0.0, 0.25)) = 0.045
        [HideInInspector] _BuildHologramScanLineDensity("Build Hologram Scan Line Density", Range(1.0, 80.0)) = 32.0
        [HideInInspector] _BuildHologramScanLineIntensity("Build Hologram Scan Line Intensity", Range(0.0, 2.0)) = 0.7
        [HideInInspector] _BuildHologramScanLineOpacity("Build Hologram Scan Line Opacity", Range(0.0, 1.0)) = 0.85
        [HideInInspector] _BuildHologramScanLineSharpness("Build Hologram Scan Line Sharpness", Range(0.02, 0.5)) = 0.18
        [HideInInspector] _BuildHologramSurfaceBlend("Build Hologram Surface Blend", Range(0.0, 1.0)) = 0.55
        [HideInInspector] _BuildHologramBlockNoiseAmount("Build Hologram Block Noise Amount", Range(0.0, 1.0)) = 0.35
        [HideInInspector] _BuildHologramPreviewTime("Build Hologram Preview Time", Float) = -1.0
        [HideInInspector] _BuildHologramReveal("Build Hologram Reveal", Float) = -1.0
        [HideInInspector] _BuildHologramRevealMinY("Build Hologram Reveal MinY", Float) = 0.0
        [HideInInspector] _BuildHologramRevealMaxY("Build Hologram Reveal MaxY", Float) = 1.0
    }

    SubShader
    {
        // 建築ホログラム表示でも両面を維持する。
        Tags 
        { 
            "RenderType" = "AlphaTest" 
            "RenderPipeline" = "UniversalPipeline" 
            "Queue" = "AlphaTest" 
        }

        Pass
        {
            Name "Universal Forward"
            Tags { "LightMode" = "UniversalForward" }

            Cull Off
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"


            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologram.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS    : SV_POSITION;
                float3 localPos       : TEXCOORD0; 
                float3 localNormal    : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _LEDColor1;
                half4 _LEDColor2;
                float _GridDensity;
                float _DotSize;
                half4 _HousingColor;
                float _LEDIntensity;
                float _ScanSpeed;
                float _ScanBandWidth;
                float _BlinkRate;
                float _BlinkThreshold;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            // 3D空間のブロック(ボクセル)ごとに固有のランダム値(0.0〜1.0)を返すハッシュ関数
            float hash31(float3 p) 
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionHCS = BuildHologramTransformObjectToHClip(input.positionOS.xyz);
                output.localPos = input.positionOS.xyz;
                output.localNormal = input.normalOS;
                
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                
                // 1. オブジェクト空間でLEDと走査のグリッドを定める。
                float3 gridPos = input.localPos * _GridDensity;
                
                // voxelID: どのブロックに属しているか（整数）
                float3 voxelID = floor(gridPos);
                
                // 面に沿うLEDを描き、隙間は筐体として残す。3D球の切断位置で面が消えるのを防ぐ。
                float3 normalWeight = abs(input.localNormal);
                float2 gridUV = normalWeight.x > normalWeight.y && normalWeight.x > normalWeight.z
                    ? gridPos.yz : (normalWeight.y > normalWeight.z ? gridPos.xz : gridPos.xy);
                float distToCenter = length(frac(gridUV) - 0.5);
                float edgeWidth = max(fwidth(distToCenter), 0.0001);
                float dotCoverage = saturate((_DotSize - distToCenter) / edgeWidth + 0.5);
                // 1画素に複数のLEDが入る距離では、ランダム色と点滅も含めた平均へ連続的に移す。
                float pixelFootprint = max(length(ddx(gridUV)), length(ddy(gridUV)));
                float unresolved = smoothstep(0.35, 1.0, pixelFootprint);

                float time = _Time.y;

                // 3. 発光色の決定（0か1かでパキッと分ける）
                // ブロックの座標をシードにして、Color1にするかColor2にするかをランダム(かつ固定)で決める
                float colorNoise = hash31(float3(floor(gridUV), 0.0) * 1.5);
                half3 ledColor = lerp(_LEDColor1.rgb, _LEDColor2.rgb, step(0.5, colorNoise));

                // 4. 発光パターンの生成（step関数でグラデーションを完全排除）
                
                // パターンA: 下から上へ走るスキャンライン
                // sin波をstepでぶった斬り、0か1にする
                float wave = sin(voxelID.y * 0.2 - time * _ScanSpeed);
                float scan = step(_ScanBandWidth, wave);

                // パターンB: ランダムな点滅（データ通信のようなチカチカ）
                // 時間もfloor(切り捨て)を使うことで、フワッとした変化ではなくカチカチと変化させる
                float blinkNoise = hash31(voxelID + floor(time * _BlinkRate));
                float blink = step(_BlinkThreshold, blinkNoise);

                // どちらかの条件を満たせば「ON」
                float activeLED = max(scan, blink);

                // 5. 最終カラーの出力
                // OFFの時はうっすらと色を残し（0.1倍）、ONの時は強烈に光らせる
                // 近距離は個別の点灯を描き、遠距離は平均色で細部のノイズを抑える。
                half3 detailedLED = lerp(ledColor * 0.1, ledColor, activeLED) * dotCoverage;
                float scanDuty = acos(clamp(_ScanBandWidth, -1.0, 1.0)) / 3.14159265;
                float blinkDuty = 1.0 - saturate(_BlinkThreshold);
                float activeDuty = scanDuty + (1.0 - scanDuty) * blinkDuty;
                float averageCoverage = saturate(3.14159265 * _DotSize * _DotSize);
                half3 averageLED = (_LEDColor1.rgb + _LEDColor2.rgb) * 0.5
                    * (0.1 + 0.9 * activeDuty) * averageCoverage;
                half3 finalColor = _HousingColor.rgb + _LEDIntensity * lerp(detailedLED, averageLED, unresolved);


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(input.positionHCS);
                #endif
                return ApplyBuildHologram(half4(finalColor, 1.0), input.localPos);
            }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
