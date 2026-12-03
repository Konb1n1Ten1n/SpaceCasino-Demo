Shader "SpaceCasino/Decal/Procedural Dirt"
{
    Properties
    {
        _DirtBaseColor ("Dirt Base Color", Color) = (0.55, 0.29, 0.11, 1)
        _DirtDarkColor ("Dirt Dark Color", Color) = (0.31, 0.16, 0.07, 1)
        _DirtLightColor ("Dirt Light Color", Color) = (0.86, 0.52, 0.24, 1)
        _PebbleColor ("Pebble Color", Color) = (0.47, 0.41, 0.31, 1)
        _WorldTiling ("World Tiling", Float) = 0.72
        _NoiseScale ("Noise Scale", Float) = 1.15
        _GrainDensity ("Grain Density", Float) = 18
        _PebbleDensity ("Pebble Density", Float) = 3.25
        _Radius ("Radius", Range(0.1, 1)) = 0.92
        _EdgeWidth ("Edge Width", Range(0.001, 0.25)) = 0.055
        _EdgeWobble ("Edge Wobble", Range(0, 0.25)) = 0.115
        _EdgeFrequency ("Edge Frequency", Float) = 7.5
        _EdgeSeed ("Edge Seed", Float) = 19.37
        _UnionSmoothness ("Metaball Smoothness", Range(0, 8)) = 2.5
        _BridgeRange ("Bridge Draw Range", Range(0, 6)) = 2.5
        _RectSuppression ("Rect Suppression", Range(0, 1)) = 1
        _RectSuppressionFade ("Rect Suppression Fade (m)", Float) = 0.5
        _Alpha ("Alpha", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry+50"
            "IgnoreProjector" = "True"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        #ifdef _DECAL_LAYERS
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareRenderingLayerTexture.hlsl"
        #endif

        CBUFFER_START(UnityPerMaterial)
            half4 _DirtBaseColor;
            half4 _DirtDarkColor;
            half4 _DirtLightColor;
            half4 _PebbleColor;
            float _WorldTiling;
            float _NoiseScale;
            float _GrainDensity;
            float _PebbleDensity;
            float _Radius;
            float _EdgeWidth;
            float _EdgeWobble;
            float _EdgeFrequency;
            float _EdgeSeed;
            float _UnionSmoothness;
            float _BridgeRange;
            float _RectSuppression;
            float _RectSuppressionFade;
            float _Alpha;
        CBUFFER_END

        #define PROCEDURAL_DIRT_DECAL_MAX 64

        int _ProceduralDirtDecalCount;
        float4 _ProceduralDirtDecalCenterRadius[PROCEDURAL_DIRT_DECAL_MAX];
        float4 _ProceduralDirtDecalAxisX[PROCEDURAL_DIRT_DECAL_MAX];
        float4 _ProceduralDirtDecalAxisY[PROCEDURAL_DIRT_DECAL_MAX];
        int _StraightDecalCount;
        float4 _StraightDecalCenterRadius[PROCEDURAL_DIRT_DECAL_MAX];
        float4 _StraightDecalAxisX[PROCEDURAL_DIRT_DECAL_MAX];
        float4 _StraightDecalAxisY[PROCEDURAL_DIRT_DECAL_MAX];

        // URP のデカール描画システムから渡されるインスタンスデータ
        // （_DecalLayerMaskFromDecal は DecalProjector の Rendering Layer Mask）
        UNITY_INSTANCING_BUFFER_START(Decal)
            UNITY_DEFINE_INSTANCED_PROP(half4x4, _NormalToWorld)
            UNITY_DEFINE_INSTANCED_PROP(float, _DecalLayerMaskFromDecal)
        UNITY_INSTANCING_BUFFER_END(Decal)

        #ifdef _DECAL_LAYERS
        // レンダリングレイヤーが一致しないサーフェス（惑星以外）への投影を破棄する
        void ClipDecalRenderingLayer(uint surfaceRenderingLayer)
        {
            uint projectorRenderingLayer = asuint(UNITY_ACCESS_INSTANCED_PROP(Decal, _DecalLayerMaskFromDecal));
            clip((surfaceRenderingLayer & projectorRenderingLayer) - 0.1);
        }
        #endif

        struct Attributes
        {
            float3 positionOS : POSITION;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings Vert(Attributes input)
        {
            Varyings output = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

            float3 positionOS = input.positionOS;
            float bridgeExpansion = max(_BridgeRange, 0.0) * 0.5;
            positionOS.x += sign(positionOS.x) * bridgeExpansion;
            positionOS.z += sign(positionOS.z) * bridgeExpansion;

            output.positionCS = TransformObjectToHClip(positionOS);
            return output;
        }

        float Hash12(float2 p)
        {
            float3 p3 = frac(float3(p.xyx) * 0.1031);
            p3 += dot(p3, p3.yzx + 33.33);
            return frac((p3.x + p3.y) * p3.z);
        }

        float2 Hash22(float2 p)
        {
            float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
            p3 += dot(p3, p3.yzx + 33.33);
            return frac((p3.xx + p3.yz) * p3.zy);
        }

        float ValueNoise(float2 p)
        {
            float2 i = floor(p);
            float2 f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);

            float a = Hash12(i);
            float b = Hash12(i + float2(1.0, 0.0));
            float c = Hash12(i + float2(0.0, 1.0));
            float d = Hash12(i + 1.0);

            return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
        }

        float FBM(float2 p)
        {
            float v = 0.0;
            float a = 0.5;
            [unroll]
            for (int i = 0; i < 5; i++)
            {
                v += ValueNoise(p) * a;
                p = p * 2.03 + 17.19;
                a *= 0.5;
            }
            return v;
        }

        float EdgeLineNoise(float along, float seed)
        {
            float2 p = float2(along * _EdgeFrequency + seed * 3.17, seed * 11.31 + 0.41);
            float n = ValueNoise(p);
            n += ValueNoise(p * 2.07 + 9.4) * 0.5;
            n += ValueNoise(p * 4.11 + 2.8) * 0.25;
            return n / 1.75;
        }

        float WavyRadius(float angle, float seed)
        {
            float wobble = (EdgeLineNoise(angle, seed) - 0.5) * 2.0 * _EdgeWobble;
            return saturate(_Radius + wobble);
        }

        float CircleSdf(float2 p, float seed)
        {
            float angle = frac(atan2(p.y, p.x) * 0.15915494 + 0.5);
            return length(p) - WavyRadius(angle, seed);
        }

        float WorldCircleSdf(float2 p, float radius, float seed)
        {
            float angle = frac(atan2(p.y, p.x) * 0.15915494 + 0.5);
            return length(p) - radius * WavyRadius(angle, seed);
        }

        // オブジェクトのワールド行列から求まるXZスケール。ドローコール中は不変のため、
        // 呼び出し元で1回だけ計算してパラメータで渡す（重複計算の排除）。
        float2 GetProjectorObjectScaleXZ()
        {
            float scaleX = length(float3(UNITY_MATRIX_M[0][0], UNITY_MATRIX_M[1][0], UNITY_MATRIX_M[2][0]));
            float scaleZ = length(float3(UNITY_MATRIX_M[0][2], UNITY_MATRIX_M[1][2], UNITY_MATRIX_M[2][2]));
            return float2(scaleX, scaleZ);
        }

        float CurrentProjectorSdf(float2 projectorUV, float2 scaleXZ)
        {
            float2 p = projectorUV * 2.0 - 1.0;
            p *= scaleXZ / max(min(scaleXZ.x, scaleXZ.y), 0.0001);

            return CircleSdf(p, _EdgeSeed);
        }

        float2 ProjectorDirtUV(float2 projectorUV, float2 scaleXZ)
        {
            float2 p = projectorUV * 2.0 - 1.0;
            return p * scaleXZ * (0.5 * _WorldTiling);
        }

        float SmoothMin(float a, float b, float k)
        {
            if (k <= 0.0001)
                return min(a, b);

            float h = saturate(0.5 + 0.5 * (b - a) / k);
            return lerp(b, a, h) - k * h * (1.0 - h);
        }

        float SdfMetaballContribution(float sdf, float influenceRange)
        {
            return max(1.0 - sdf / influenceRange, 0.0);
        }

        float BoxSdf(float2 p, float2 halfExtents)
        {
            float2 d = abs(p) - halfExtents;
            return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0);
        }

        float RegisteredMetaballField(float3 positionWS, float2 projectorUV, float2 scaleXZ)
        {
            int count = min(_ProceduralDirtDecalCount, PROCEDURAL_DIRT_DECAL_MAX);
            if (count <= 0)
                return SdfMetaballContribution(CurrentProjectorSdf(projectorUV, scaleXZ), max(_EdgeWidth, 0.0001));

            float field = 0.0;
            float smoothSdf = 100000.0;
            float influenceRange = max(_UnionSmoothness, 0.0001);

            [loop]
            for (int i = 0; i < PROCEDURAL_DIRT_DECAL_MAX; i++)
            {
                if (i >= count)
                    break;

                if (_ProceduralDirtDecalAxisX[i].w < 0.0)
                    continue;

                float4 centerRadius = _ProceduralDirtDecalCenterRadius[i];
                float3 delta = positionWS - centerRadius.xyz;
                float2 localP = float2(dot(delta, _ProceduralDirtDecalAxisX[i].xyz), dot(delta, _ProceduralDirtDecalAxisY[i].xyz));
                float decalSdf = WorldCircleSdf(localP, centerRadius.w, _ProceduralDirtDecalAxisX[i].w);
                smoothSdf = i == 0 ? decalSdf : SmoothMin(smoothSdf, decalSdf, influenceRange);
                field += SdfMetaballContribution(decalSdf, influenceRange);
            }

            field = max(field, SdfMetaballContribution(smoothSdf, max(_EdgeWidth, 0.0001)));
            return field;
        }

        float WavyEdgeAlpha(float3 positionWS, float2 projectorUV, float2 scaleXZ)
        {
            float field = RegisteredMetaballField(positionWS, projectorUV, scaleXZ);
            float edge = max(_EdgeWidth, 0.0001);
            return smoothstep(1.0 - edge, 1.0, field);
        }

        float ComputeRectSuppressionFactor(float3 positionWS)
        {
            int rectCount = min(_StraightDecalCount, PROCEDURAL_DIRT_DECAL_MAX);
            if (rectCount <= 0 || _RectSuppression < 0.0001)
                return 1.0;

            float minRectSdf = 1e6;

            [loop]
            for (int i = 0; i < PROCEDURAL_DIRT_DECAL_MAX; i++)
            {
                if (i >= rectCount)
                    break;

                float4 centerRadius = _StraightDecalCenterRadius[i];
                float3 delta = positionWS - centerRadius.xyz;
                float2 localP = float2(
                    dot(delta, _StraightDecalAxisX[i].xyz),
                    dot(delta, _StraightDecalAxisY[i].xyz));
                float rectSdf = BoxSdf(localP, float2(centerRadius.w, centerRadius.w));
                minRectSdf = min(minRectSdf, rectSdf);
            }

            float fade = _RectSuppressionFade;
            float t = fade <= 0.0001 ? step(0.0, minRectSdf) : saturate((minRectSdf + fade) / fade);
            return lerp(1.0 - _RectSuppression, 1.0, t);
        }

        float3 ProceduralDirt(float2 projectorUV, float2 scaleXZ)
        {
            float2 uv = ProjectorDirtUV(projectorUV, scaleXZ);
            float baseNoise = FBM(uv * _NoiseScale);
            float warmNoise = ValueNoise(uv * (_NoiseScale * 0.42) + 4.7);
            float3 color = lerp(_DirtDarkColor.rgb, _DirtLightColor.rgb, saturate(baseNoise * 1.15));
            color = lerp(color, _DirtBaseColor.rgb, 0.48 + warmNoise * 0.22);

            float2 grainP = uv * max(_GrainDensity, 1.0);
            float2 grainCell = floor(grainP);
            float2 grainLocal = frac(grainP);
            float grainHash = Hash12(grainCell);
            float grainDist = length((grainLocal - Hash22(grainCell)) * float2(1.0, 0.85));
            float grain = smoothstep(0.055, 0.0, grainDist) * step(0.57, grainHash);
            float grainTone = Hash12(grainCell + 41.7);
            color = lerp(color, lerp(_DirtDarkColor.rgb, _DirtLightColor.rgb, grainTone), grain * 0.24);

            float2 pebbleP = uv * max(_PebbleDensity, 0.1);
            float2 pebbleCell = floor(pebbleP);
            float2 pebbleLocal = frac(pebbleP);
            float pebbleHash = Hash12(pebbleCell + 8.13);
            float2 pebbleCenter = Hash22(pebbleCell + 2.41) * 0.74 + 0.13;
            float2 pebbleShape = (pebbleLocal - pebbleCenter) * float2(1.38, 0.82);
            float pebble = smoothstep(0.105, 0.045, length(pebbleShape)) * step(0.88, pebbleHash);
            color = lerp(color, _PebbleColor.rgb, pebble * 0.28);

            float brush = sin((uv.x + FBM(uv * 0.7) * 0.65) * 6.2831) * sin((uv.y - FBM(uv * 0.9) * 0.5) * 6.2831);
            color += brush * 0.012;
            return saturate(color);
        }

        float3 ResolveProjector(Varyings input, float depth, out float2 projectorUV)
        {
            float2 screenUV = input.positionCS.xy * _ScreenSize.zw;
            float3 positionWS = ComputeWorldSpacePosition(screenUV, depth, UNITY_MATRIX_I_VP);
            float3 positionDS = TransformWorldToObject(positionWS) * float3(1.0, -1.0, 1.0);
            float planeClip = 0.5 + max(_BridgeRange, 0.0) * 0.5;
            clip(planeClip - max(abs(positionDS.x), abs(positionDS.z)));
            clip(0.5 - abs(positionDS.y));
            projectorUV = positionDS.xz + 0.5;
            return positionWS;
        }

        half4 BuildDirtColor(float3 positionWS, float2 projectorUV)
        {
            float2 scaleXZ = GetProjectorObjectScaleXZ();
            float suppression = ComputeRectSuppressionFactor(positionWS);
            half alpha = (half)(WavyEdgeAlpha(positionWS, projectorUV, scaleXZ) * _Alpha * suppression);
            clip(alpha - 0.001);
            return half4((half3)ProceduralDirt(projectorUV, scaleXZ), alpha);
        }
        ENDHLSL

        Pass
        {
            Name "DecalGBufferProjector"
            Tags { "LightMode" = "DecalGBufferProjector" }

            Blend 0 SrcAlpha OneMinusSrcAlpha
            Blend 1 SrcAlpha OneMinusSrcAlpha
            Blend 2 SrcAlpha OneMinusSrcAlpha
            Blend 3 SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            ColorMask 0 1
            ColorMask 0 2
            ColorMask 0 3
            Cull Front
            ZTest Greater
            ZWrite Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma exclude_renderers gles3 glcore
            #pragma vertex Vert
            #pragma fragment FragGBuffer
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_fragment _ _RENDER_PASS_ENABLED
            #pragma multi_compile_fragment _ _DECAL_LAYERS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutput.hlsl"

            GBufferFragOutput FragGBuffer(Varyings input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 gBuffer0;
                half4 gBuffer1;
                half4 gBuffer2;
                float depth;
                uint renderingLayers;
                half4 shadowMask;
                LoadGBuffers((uint2)input.positionCS.xy, gBuffer0, gBuffer1, gBuffer2, depth, renderingLayers, shadowMask);

                #if defined(_DECAL_LAYERS)
                    #if defined(_RENDER_PASS_ENABLED)
                    // ネイティブレンダーパス時は GBuffer 由来のレイヤー値を使用する
                    ClipDecalRenderingLayer(renderingLayers);
                    #else
                    ClipDecalRenderingLayer(LoadSceneRenderingLayer((uint2)input.positionCS.xy));
                    #endif
                #endif

                #if !UNITY_REVERSED_Z
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif

                float2 projectorUV;
                float3 positionWS = ResolveProjector(input, depth, projectorUV);
                half4 dirt = BuildDirtColor(positionWS, projectorUV);

                GBufferFragOutput output = (GBufferFragOutput)0;
                output.gBuffer0 = dirt;
                output.gBuffer1 = 0;
                output.gBuffer2 = half4(PackGBufferNormal(half3(0.0, 1.0, 0.0)), 0.0);
                output.color = half4(0.0, 0.0, 0.0, dirt.a);

                #if defined(GBUFFER_FEATURE_DEPTH)
                output.depth = input.positionCS.z;
                #endif
                #if defined(GBUFFER_FEATURE_SHADOWMASK)
                output.shadowMask = shadowMask;
                #endif
                #if defined(GBUFFER_FEATURE_RENDERING_LAYERS)
                output.meshRenderingLayers = renderingLayers;
                #endif

                return output;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DBufferProjector"
            Tags { "LightMode" = "DBufferProjector" }

            Blend 0 SrcAlpha OneMinusSrcAlpha, Zero OneMinusSrcAlpha
            Blend 1 SrcAlpha OneMinusSrcAlpha, Zero OneMinusSrcAlpha
            Blend 2 SrcAlpha OneMinusSrcAlpha, Zero OneMinusSrcAlpha
            ColorMask RGBA
            ColorMask 0 1
            ColorMask 0 2
            Cull Front
            ZTest Greater
            ZWrite Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma exclude_renderers gles3 glcore
            #pragma vertex Vert
            #pragma fragment FragDBuffer
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile_fragment _ _DECAL_LAYERS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"

            void FragDBuffer(Varyings input, OUTPUT_DBUFFER(outDBuffer))
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                #ifdef _DECAL_LAYERS
                ClipDecalRenderingLayer(LoadSceneRenderingLayer((uint2)input.positionCS.xy));
                #endif

                float depth = LoadSceneDepth((uint2)input.positionCS.xy);
                #if !UNITY_REVERSED_Z
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif

                float2 projectorUV;
                float3 positionWS = ResolveProjector(input, depth, projectorUV);
                half4 dirt = BuildDirtColor(positionWS, projectorUV);

                DecalSurfaceData surfaceData = (DecalSurfaceData)0;
                surfaceData.baseColor = dirt;
                surfaceData.normalWS = half4(0.0, 0.0, 1.0, 1.0);
                surfaceData.MAOSAlpha = 1.0;
                ENCODE_INTO_DBUFFER(surfaceData, outDBuffer);
            }
            ENDHLSL
        }
    }
}
