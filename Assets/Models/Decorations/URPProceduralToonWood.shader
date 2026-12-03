Shader "Custom/URPProceduralToonWood"
{
    Properties
    {
        [Header(Wood Colors)]
        [MainColor] _BaseColor("Base Color (Light Wood)", Color) = (0.8, 0.65, 0.45, 1.0)
        _RingColor("Ring Color (Dark Grain)", Color) = (0.6, 0.4, 0.25, 1.0)
        
        [Header(Fake Lighting Settings)]
        _FakeLightDir("Fake Light Direction (Local)", Vector) = (0.5, 1.0, -0.5, 0.0)
        _ShadowThreshold("Shadow Threshold", Range(-1.0, 1.0)) = 0.0
        
        _ShadowColor("Shadow Tint Color", Color) = (0.5, 0.45, 0.4, 1.0)
        _ShadowIntensity("Shadow Intensity", Range(0.0, 1.0)) = 0.8
        
        [Header(Procedural Grain Settings)]
        // ★ 追加：木目の回転角度（-180度 〜 180度）
        _RotationAngle("Wood Rotation Angle", Range(-180.0, 180.0)) = 0.0
        
        _RingScale("Ring Scale (Density)", Range(1.0, 50.0)) = 12.0
        _WarpFreq("Warp Frequency", Range(0.0, 20.0)) = 3.0
        _WarpIntensity("Warp Intensity", Range(0.0, 0.5)) = 0.08
        _RingContrast("Ring Sharpness", Range(0.0, 1.0)) = 0.7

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
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            Name "UnlitProceduralWood"

            Blend SrcAlpha OneMinusSrcAlpha
            
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/LOD/LODCrossFadeSupport.hlsl"

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologram.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float3 normalOS    : TEXCOORD2; 
                float3 localPos     : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _RingColor;
                half4 _ShadowColor;
                half _ShadowIntensity;
                float4 _FakeLightDir;
                half _ShadowThreshold;
                
                half _RotationAngle; // ★ 追加
                half _RingScale;
                half _WarpFreq;
                half _WarpIntensity;
                half _RingContrast;
                BUILD_HOLOGRAM_UNITY_PER_MATERIAL
            CBUFFER_END

            #include "Assets/Shaders/BuildPlacementHologram/HLSL/BuildPlacementHologramFunctions.hlsl"

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.positionHCS = BuildHologramTransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.normalOS = IN.normalOS; 
                OUT.localPos = IN.positionOS.xyz;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half3 n = normalize(IN.normalOS);
                half3 l = normalize(_FakeLightDir.xyz);

                // ==========================================
                // 1. UV座標の回転計算 (UV Rotation)
                // ==========================================
                // 角度（度数法）をラジアンに変換
                float angleRad = _RotationAngle * 0.0174532925; // 0.01745... は PI / 180
                
                // サインとコサインを同時に計算する高速な組み込み関数
                float s, c;
                sincos(angleRad, s, c);
                
                // 2Dの回転行列を作成
                float2x2 rotMatrix = float2x2(c, -s, s, c);
                
                // UVの中心 (0.5, 0.5) を基準に回転させ、元の位置に戻す
                float2 rotatedUV = mul(rotMatrix, IN.uv - 0.5) + 0.5;


                // ==========================================
                // 2. プロシージャルな木目の計算
                // ==========================================
                // ★ 変更：IN.uv の代わりに rotatedUV を使用して計算する
                half warp = sin(rotatedUV.y * _WarpFreq) * _WarpIntensity;
                warp += sin(rotatedUV.y * _WarpFreq * 2.5 + rotatedUV.x * 10.0) * (_WarpIntensity * 0.3);

                float2 warpedUV = rotatedUV + float2(warp, 0.0);

                half ringPattern = abs(frac(warpedUV.x * _RingScale) * 2.0 - 1.0);
                half ringMask = smoothstep(_RingContrast, 1.0, ringPattern);

                half3 woodColor = lerp(_BaseColor.rgb, _RingColor.rgb, ringMask);


                // ==========================================
                // 3. アニメ調のフェイクライティング
                // ==========================================
                half NdotL = dot(n, l);
                
                half litMask = smoothstep(_ShadowThreshold - 0.01, _ShadowThreshold + 0.01, NdotL);

                half3 darkenedWood = woodColor * _ShadowColor.rgb;
                half3 shadowResult = lerp(woodColor, darkenedWood, _ShadowIntensity);

                half3 finalColor = lerp(shadowResult, woodColor, litMask);


                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(IN.positionHCS);
                #endif
                return ApplyBuildHologram(half4(finalColor, 1.0), IN.localPos);
            }
            ENDHLSL
        }
    }
}
