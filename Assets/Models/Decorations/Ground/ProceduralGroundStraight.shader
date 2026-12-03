Shader "SpaceCasino/Decal/Procedural Ground Straight"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.25, 0.25, 0.25, 1)
        _DarkColor ("Dark Color", Color) = (0.12, 0.12, 0.12, 1)
        _LightColor ("Light Color", Color) = (0.45, 0.45, 0.45, 1)
        _AccentColor ("Accent Color", Color) = (0.35, 0.35, 0.35, 1)
        _WorldTiling ("World Tiling", Float) = 0.72
        _NoiseScale ("Noise Scale", Float) = 1.15
        _GrainDensity ("Grain Density", Float) = 18
        _PatternDensity ("Pattern Density", Float) = 3.25
        _PatternAspect ("Pattern Aspect", Range(0.1, 10)) = 1
        _PatternWidth ("Pattern Line Width", Range(0, 0.15)) = 0.04
        _Radius ("Fill Ratio", Range(0.1, 1)) = 0.98
        _EdgeWidth ("Edge Softness", Range(0.001, 0.1)) = 0.02
        _ConnectionDist ("Connection Distance", Float) = 1.5
        [HideInInspector] _DecalGroupId ("Decal Group Id", Float) = 0
        _BridgeRange ("Bridge Draw Range", Range(0, 6)) = 2.5
        _Alpha ("Alpha", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry+100"
            "IgnoreProjector" = "True"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        #ifdef _DECAL_LAYERS
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareRenderingLayerTexture.hlsl"
        #endif

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _DarkColor;
            half4 _LightColor;
            half4 _AccentColor;
            float _WorldTiling;
            float _NoiseScale;
            float _GrainDensity;
            float _PatternDensity;
            float _PatternAspect;
            float _PatternWidth;
            float _Radius;
            float _EdgeWidth;
            float _ConnectionDist;
            float _DecalGroupId;
            float _BridgeRange;
            float _Alpha;
        CBUFFER_END

        #define PROCEDURAL_DIRT_DECAL_MAX 64

        int _ProceduralDirtDecalCount;
        float4 _ProceduralDirtDecalCenterRadius[PROCEDURAL_DIRT_DECAL_MAX];
        float4 _ProceduralDirtDecalAxisX[PROCEDURAL_DIRT_DECAL_MAX];
        float4 _ProceduralDirtDecalAxisY[PROCEDURAL_DIRT_DECAL_MAX];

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

        float BoxSdf(float2 p, float2 halfExtents)
        {
            float2 d = abs(p) - halfExtents;
            return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0);
        }

        // オブジェクトのワールド行列から求まるXZスケール。ドローコール中は不変のため、
        // 呼び出し元で1回だけ計算してパラメータで渡す（重複計算の排除）。
        float2 GetProjectorObjectScaleXZ()
        {
            float scaleX = length(float3(UNITY_MATRIX_M[0][0], UNITY_MATRIX_M[1][0], UNITY_MATRIX_M[2][0]));
            float scaleZ = length(float3(UNITY_MATRIX_M[0][2], UNITY_MATRIX_M[1][2], UNITY_MATRIX_M[2][2]));
            return float2(scaleX, scaleZ);
        }

        float CurrentProjectorBoxSdf(float2 projectorUV, float2 scaleXZ)
        {
            float2 p = projectorUV * 2.0 - 1.0;
            p *= scaleXZ;
            float2 halfSize = scaleXZ * _Radius;
            return BoxSdf(p, halfSize);
        }

        float WorldBoxSdf(float2 localP, float radius)
        {
            float2 halfSize = float2(radius, radius) * _Radius;
            return BoxSdf(localP, halfSize);
        }

        float2 ProjectorGroundUV(float2 projectorUV, float2 scaleXZ)
        {
            float2 p = projectorUV * 2.0 - 1.0;
            return p * scaleXZ * (0.5 * _WorldTiling);
        }

        // 陷茨ｽｨ騾具ｽｻ鬪ｭ・ｲ郢昴・縺咲ｹ晢ｽｼ郢晢ｽｫ邵ｺ・ｸ邵ｺ・ｮ隴崢陝・ｼｯDF繝ｻ閧ｲ豢ｸ陟厄ｽ｢郢晄じﾎ懃ｹ昴・縺夐恷・ｼ邵ｺ・ｿ繝ｻ蟲ｨ・帝恆譁絶・
        float StraightGroundMinSdf(float3 positionWS, float2 projectorUV, float2 scaleXZ)
        {
            int count = min(_ProceduralDirtDecalCount, PROCEDURAL_DIRT_DECAL_MAX);

            if (count <= 0)
                return CurrentProjectorBoxSdf(projectorUV, scaleXZ);

            float minSdf = 1e6;

            [loop]
            for (int i = 0; i < PROCEDURAL_DIRT_DECAL_MAX; i++)
            {
                if (i >= count) break;

                float4 crI = _ProceduralDirtDecalCenterRadius[i];
                float groupI = _ProceduralDirtDecalAxisX[i].w;
                if (abs(groupI - _DecalGroupId) > 0.5)
                    continue;

                float3 deltaI = positionWS - crI.xyz;
                float2 localI = float2(
                    dot(deltaI, _ProceduralDirtDecalAxisX[i].xyz),
                    dot(deltaI, _ProceduralDirtDecalAxisY[i].xyz));
                float halfRI = crI.w * _Radius;
                float boxI = BoxSdf(localI, float2(halfRI, halfRI));
                float connI = _ProceduralDirtDecalAxisY[i].w;
                float trimAcc = -1e6;

                if (connI > 0.0)
                {
                    [loop]
                    for (int j = 0; j < PROCEDURAL_DIRT_DECAL_MAX; j++)
                    {
                        if (j >= count) break;
                        if (j == i) continue;

                    float groupJ = _ProceduralDirtDecalAxisX[j].w;
                    if (abs(groupI - groupJ) > 0.5)
                        continue;

                    float4 crJ = _ProceduralDirtDecalCenterRadius[j];
                    float connJ = _ProceduralDirtDecalAxisY[j].w;
                    float effectiveConn = max(connI, connJ);

                    float3 vecIJ = crJ.xyz - crI.xyz;
                    float distIJ = length(vecIJ);
                    if (distIJ < 0.0001) continue;

                    float halfRJ = crJ.w * _Radius;
                    // 邵ｺ・ｵ邵ｺ貅倪命邵ｺ・ｮ郢晄㈱繝｣郢ｧ・ｯ郢ｧ・ｹ陞滄摩謐蛾ｫ｢阮吶・鬮ｫ蜥惹ｿ｣
                    float gap = distIJ - halfRI - halfRJ;
                    if (gap >= effectiveConn) continue;

                    // 鬮ｫ蜥惹ｿ｣郢ｧ雋樊ｲらｹｧ竏夲ｽ矩￥・ｩ陟厄ｽ｢郢晄じﾎ懃ｹ昴・縺夂ｸｺ・ｮSDF
                    float3 bridgeDir = vecIJ / distIJ;
                    float bridgeHalfWidth = min(halfRI, halfRJ);

                    if (j > i)
                    {
                        float3 bridgeCenter = (crI.xyz + crJ.xyz) * 0.5;
                        float3 deltaB = positionWS - bridgeCenter;
                        float along = dot(deltaB, bridgeDir);
                        float3 perpVecB = deltaB - bridgeDir * along;
                        float perp = length(perpVecB);

                        float bridgeHalfLen = distIJ * 0.5;
                        float2 bd = float2(abs(along) - bridgeHalfLen, perp - bridgeHalfWidth);
                        float bridgeSdf = length(max(bd, 0.0)) + min(max(bd.x, bd.y), 0.0);
                        minSdf = min(minSdf, bridgeSdf);
                    }

                    float3 deltaIW = positionWS - crI.xyz;
                    float alongI = dot(deltaIW, bridgeDir);
                    float3 perpVecI = deltaIW - bridgeDir * alongI;
                    float perpI = length(perpVecI);
                    float trimSdfJ = min(alongI, perpI - bridgeHalfWidth);
                    trimAcc = max(trimAcc, trimSdfJ);
                    }
                }

                float trimmedBoxI = trimAcc > -1e5 ? max(boxI, trimAcc) : boxI;
                minSdf = min(minSdf, trimmedBoxI);
            }

            return minSdf;
        }

        float StraightEdgeAlpha(float3 positionWS, float2 projectorUV, float2 scaleXZ)
        {
            float sdf  = StraightGroundMinSdf(positionWS, projectorUV, scaleXZ);
            float edge = max(_EdgeWidth, 0.0001);
            // sdf=edge 邵ｺ・ｧ鬨ｾ荵励・邵ｲ縲嚇f=0 邵ｺ・ｧ闕ｳ蝓ｼﾂ荵励・邵ｺ・ｫ邵ｺ・ｪ郢ｧ迢怜ｳｩ驍ｱ螢ｹ縺顔ｹ昴・縺・
            return smoothstep(edge, 0.0, sdf);
        }

        float GridPattern(float2 uv, float density, float lineWidth)
        {
            float2 p = frac(uv * density);
            float2 d = min(p, 1.0 - p);
            return smoothstep(lineWidth, lineWidth + 0.005, min(d.x, d.y));
        }

        float BrickPattern(float2 uv, float density, float lineWidth)
        {
            uv *= density;
            float row = floor(uv.y);
            float offset = frac(row * 0.5) * 0.5;
            float2 p = frac(float2(uv.x + offset, uv.y * 0.5));
            float2 d = min(p, 1.0 - p);
            return smoothstep(lineWidth, lineWidth + 0.005, min(d.x * 2.0, d.y));
        }

        float PlankPattern(float2 uv, float density, float lineWidth, float aspect)
        {
            uv.x *= aspect;
            uv *= density;
            float row = floor(uv.y);
            float offset = Hash12(float2(row, 0.0)) * 0.5;
            float2 p = frac(float2(uv.x + offset, uv.y));
            float hLine = smoothstep(lineWidth * 0.4, lineWidth * 0.4 + 0.003, min(frac(uv.y), 1.0 - frac(uv.y)));
            float vLine = smoothstep(lineWidth, lineWidth + 0.005, min(p.x, 1.0 - p.x));
            return min(hLine, vLine);
        }

        float ResolvePattern(float2 uv)
        {
            float density = max(_PatternDensity, 0.0);
            if (density <= 0.0001)
                return 1.0;

            float lineWidth = max(_PatternWidth, 0.0);
            #if defined(_PATTERN_PLANK)
                return PlankPattern(uv, density, lineWidth, max(_PatternAspect, 0.01));
            #elif defined(_PATTERN_BRICK)
                return BrickPattern(uv, density, lineWidth);
            #elif defined(_PATTERN_GRID)
                return GridPattern(uv, density, lineWidth);
            #else
                return 1.0;
            #endif
        }

        float3 ProceduralGroundStraight(float2 projectorUV, float2 scaleXZ)
        {
            float2 uv = ProjectorGroundUV(projectorUV, scaleXZ);
            float baseNoise = FBM(uv * _NoiseScale);
            float broadNoise = ValueNoise(uv * (_NoiseScale * 0.35) + 5.2);
            float3 color = lerp(_DarkColor.rgb, _LightColor.rgb, saturate(baseNoise * 1.12));
            color = lerp(color, _BaseColor.rgb, 0.52 + broadNoise * 0.18);

            float2 grainP = uv * max(_GrainDensity, 1.0);
            float2 grainCell = floor(grainP);
            float2 grainLocal = frac(grainP);
            float grainHash = Hash12(grainCell);
            float grainDist = length((grainLocal - Hash22(grainCell)) * float2(1.0, 0.85));
            float grain = smoothstep(0.055, 0.0, grainDist) * step(0.58, grainHash);
            float grainTone = Hash12(grainCell + 41.7);
            color = lerp(color, lerp(_DarkColor.rgb, _LightColor.rgb, grainTone), grain * 0.2);

            float seam = 1.0 - ResolvePattern(uv);
            color = lerp(color, _AccentColor.rgb, seam * 0.78);

            float fiber = sin((uv.x + FBM(uv * 0.55) * 0.45) * 6.2831) * sin((uv.y + broadNoise * 0.25) * 6.2831);
            color += fiber * 0.01;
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

        half4 BuildGroundColor(float3 positionWS, float2 projectorUV)
        {
            float2 scaleXZ = GetProjectorObjectScaleXZ();
            half alpha = (half)(StraightEdgeAlpha(positionWS, projectorUV, scaleXZ) * _Alpha);
            clip(alpha - 0.001);
            return half4((half3)ProceduralGroundStraight(projectorUV, scaleXZ), alpha);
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
            #pragma shader_feature_local _PATTERN_NONE _PATTERN_PLANK _PATTERN_BRICK _PATTERN_GRID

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
                half4 ground = BuildGroundColor(positionWS, projectorUV);

                GBufferFragOutput output = (GBufferFragOutput)0;
                output.gBuffer0 = ground;
                output.gBuffer1 = 0;
                output.gBuffer2 = half4(PackGBufferNormal(half3(0.0, 1.0, 0.0)), 0.0);
                output.color = half4(0.0, 0.0, 0.0, ground.a);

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
            #pragma shader_feature_local _PATTERN_NONE _PATTERN_PLANK _PATTERN_BRICK _PATTERN_GRID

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
                half4 ground = BuildGroundColor(positionWS, projectorUV);

                DecalSurfaceData surfaceData = (DecalSurfaceData)0;
                surfaceData.baseColor = ground;
                surfaceData.normalWS = half4(0.0, 0.0, 1.0, 1.0);
                surfaceData.MAOSAlpha = 1.0;
                ENCODE_INTO_DBUFFER(surfaceData, outDBuffer);
            }
            ENDHLSL
        }
    }
}
