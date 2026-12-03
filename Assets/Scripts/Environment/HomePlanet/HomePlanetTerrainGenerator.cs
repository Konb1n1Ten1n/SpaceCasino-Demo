using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Cysharp.Threading.Tasks;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    public enum HomePlanetDebugColorMode
    {
        高度,
        傾斜,
        侵食量,
        水系,
        単色,
    }

    public struct HomePlanetTerrainStats
    {
        public int VertexCount;
        public int TriangleCount;
        public float AverageVertexSpacing;
        public float MinElevation;
        public float MaxElevation;
        public float FlatAreaRatio;
        public double NoiseMilliseconds;
        public double LandmarkMilliseconds;
        public double ErosionMilliseconds;
        public double MeshMilliseconds;
        public double WaterMilliseconds;
        public double TotalMilliseconds;
        public int RiverCellCount;
        public int LakeCount;
        public float WaterAreaRatio;
        public float LargestLakeDiameter;
    }

    public sealed class HomePlanetTerrainResult
    {
        public Mesh Mesh;

        /// <summary>
        /// 建築スナップ用の低解像度メッシュ。プロファイルの BuildSnapResolution から作る。
        /// PlanetCtrl はこのメッシュの頂点と辺中点を建築のスナップ点として使う。
        /// 描画には使わない。
        /// </summary>
        public Mesh BuildSnapMesh;

        public Color[] ColorsByElevation;
        public Color[] ColorsBySlope;
        public Color[] ColorsByErosion;
        public Color[] ColorsByWater;
        public HomePlanetTerrainStats Stats;
        public Mesh LakeSurfaceMesh;

        /// <summary>
        /// <see cref="LakeSurfaceMesh"/> を作った充填率。成長適用がこれと同じ充填率なら湖水面を作り直さない。
        /// 起動時は到達済みの緑化段階の水位で最初から作るため、プロファイルの値とは限らない。
        /// </summary>
        public float LakeSurfaceFillRatio;

        /// <summary>
        /// 湖水面メッシュを充填率だけ変えて作り直すために必要なデータ。
        /// 成長演出（第4段階）が使う。地形そのものは一切変わらない。
        /// </summary>
        public HomePlanetWaterResult Water;

        /// <summary>地形メッシュ頂点の惑星中心からの距離。水面メッシュの再生成に使う。</summary>
        public float[] TerrainVertexRadii;

        /// <summary>地形メッシュ頂点の正規化高さ。水面の頂点アルファ（水深）に使う。</summary>
        public float[] TerrainVertexHeights;

        /// <summary>
        /// 地形メッシュの頂点ごとの水没フラグ。植生の散布で「水中に生やさない」判定に使う。
        /// 水系が無効な場合は全要素 false。
        /// ⚠️ これは「生成時点の充填率」での水没であり、地形メッシュの頂点カラーにも使う。
        ///    湖が育ったあとの水没まで避けたい用途には MaxSubmergedVertices を使うこと。
        /// </summary>
        public bool[] SubmergedVertices;

        /// <summary>
        /// 充填率 1.00（＝湖が最大まで育った状態）での水没フラグ。
        /// 湖は緑化段階で 0.30 → 1.00 まで水位が上がるため、生成時点の水位で草木を配置すると
        /// あとから水没する。草の散布と木の位置修復はこちらで判定する。
        /// </summary>
        public bool[] MaxSubmergedVertices;

        /// <summary>抽選されたランドマークの一覧。結晶の露頭生成に使用する。</summary>
        public List<HomePlanetLandmark> Landmarks;
    }

    /// <summary>ホーム惑星の地形をシードから決定論的に生成する。</summary>
    public static class HomePlanetTerrainGenerator
    {
        /// <summary>
        /// 地形メッシュの頂点位置・正規化高さ・侵食差分を並列に計算する。
        /// 頂点ごとに完全独立なので並列化しても結果は決定的になる。
        /// </summary>
        [Unity.Burst.BurstCompile(
            FloatMode = Unity.Burst.FloatMode.Strict,
            FloatPrecision = Unity.Burst.FloatPrecision.High)]
        private struct HomePlanetMeshVertexJob : IJobParallelFor
        {
            public int Resolution;
            public int MeshResolution;
            public bool Spherified;
            public float BaseRadius;
            public float ElevationScale;
            public float OriginalMin;
            public float OriginalRange;

            [Unity.Collections.ReadOnly] public NativeArray<float> Heights;
            [Unity.Collections.ReadOnly] public NativeArray<float> NoiseBefore;

            [Unity.Collections.WriteOnly] public NativeArray<float3> Vertices;
            [Unity.Collections.WriteOnly] public NativeArray<float> NormalizedHeights;
            [Unity.Collections.WriteOnly] public NativeArray<float> ErosionDelta;

            public void Execute(int index)
            {
                int verticesPerFace = MeshResolution * MeshResolution;
                int face = index / verticesPerFace;
                int remainder = index - face * verticesPerFace;
                int y = remainder / MeshResolution;
                int x = remainder - y * MeshResolution;
                float2 uv = CubeSphereGrid.GridToUv(x, y, MeshResolution);
                float3 direction = CubeSphereGrid.UvToDirection(
                    face, uv.x, uv.y, Spherified);
                float height = SampleHeightSameFace(
                    Heights, Resolution, face, uv.x, uv.y);
                float before = SampleHeightSameFace(
                    NoiseBefore, Resolution, face, uv.x, uv.y);
                float normalizedBefore = OriginalRange > 1e-8f
                    ? (before - OriginalMin) / OriginalRange
                    : 0f;

                NormalizedHeights[index] = height;
                ErosionDelta[index] = height - normalizedBefore;
                Vertices[index] = direction * (BaseRadius + height * ElevationScale);
            }
        }

        /// <summary>
        /// 生成の工程。進捗表示の見出しに使う。
        /// ⚠️ 並び順は実行順と一致させること（進捗率の重み配列と対応している）。
        /// </summary>
        public enum HomePlanetTerrainStage
        {
            ノイズ,
            ランドマーク,
            侵食,
            正規化,
            水系,
            メッシュ化,
        }

        /// <summary>
        /// 工程ごとの進捗の重み。合計 1.0。
        /// 実測（Editor・シード 0xABCD1234・合計3.35秒）に合わせてある:
        /// ノイズ150ms / 侵食1973ms / 水系901ms / メッシュ化198ms。
        /// </summary>
        private static readonly float[] StageWeights = { 0.05f, 0.03f, 0.59f, 0.02f, 0.25f, 0.06f };

        /// <summary>工程の開始時点までに終わっている割合。</summary>
        private static float StageStartRatio(HomePlanetTerrainStage stage)
        {
            float sum = 0f;
            for (int i = 0; i < (int)stage && i < StageWeights.Length; i++) sum += StageWeights[i];
            return sum;
        }

        /// <summary>工程内の進み具合（0〜1）を、生成全体での割合（0〜1）へ変換する。</summary>
        private static float ToOverallRatio(HomePlanetTerrainStage stage, float stageRatio)
        {
            float weight = (int)stage < StageWeights.Length ? StageWeights[(int)stage] : 0f;
            return math.saturate(StageStartRatio(stage) + weight * math.saturate(stageRatio));
        }

        /// <summary>
        /// 生成の途中経過。ローディング表示が購読する。
        /// </summary>
        /// <param name="stage">いま走っている工程</param>
        /// <param name="overallRatio">生成全体での進み具合（0〜1）</param>
        public delegate void TerrainProgressHandler(HomePlanetTerrainStage stage, float overallRatio);

        /// <summary>
        /// 生成の途中状態。工程メソッドはこれを介してデータを受け渡す。
        /// ⚠️ 同期版・非同期版で同じ工程メソッドを使うための入れ物。
        ///    工程の順序と内容を片方だけ変えないこと。
        /// </summary>
        private sealed class GenerationContext : System.IDisposable
        {
            public uint Seed;
            public HomePlanetTerrainProfileSO Profile;
            public int Resolution;
            public int MeshResolution;
            /// <summary>確保に使うアロケータ。同期版は TempJob、非同期版は Persistent。</summary>
            public Allocator AllocatorLabel;

            public NativeArray<float> Heights;
            public NativeArray<float> NoiseBefore;
            public NativeArray<int2> BrushOffsets;
            public NativeArray<float> BrushWeights;

            /// <summary>
            /// 走行中のジョブ。⚠️ これを控えておかないと、キャンセルで待機を抜けたときに
            /// 「ジョブが書き込み中の NativeArray を解放する」状態になる
            /// （エディタでは例外、プレイヤービルドではヒープ破壊）。
            /// </summary>
            public JobHandle Pending;

            public List<HomePlanetLandmark> Landmarks;
            public HomePlanetWaterResult Water;
            public float MinHeight;
            public float HeightRange;

            public double NoiseMilliseconds;
            public double LandmarkMilliseconds;
            public double ErosionMilliseconds;
            public double WaterMilliseconds;

            public readonly Stopwatch StageWatch = new Stopwatch();

            public void Dispose()
            {
                // ⚠️ 解放より先に必ずジョブを終わらせる。キャンセルで待機を抜けた場合、
                //    ワーカースレッドはまだ Heights / ブラシ配列へ書いている。
                Pending.Complete();
                Pending = default;

                if (BrushWeights.IsCreated) BrushWeights.Dispose();
                if (BrushOffsets.IsCreated) BrushOffsets.Dispose();
                if (NoiseBefore.IsCreated) NoiseBefore.Dispose();
                if (Heights.IsCreated) Heights.Dispose();
            }
        }

        /// <summary>
        /// シードから地形を生成する（同期版）。主スレッドを数秒占有する。
        /// ブート時のように「まだ何も表示していない」場面で使う。
        /// 画面を見せながら生成する場合は <see cref="GenerateAsync"/> を使うこと。
        /// </summary>
        public static HomePlanetTerrainResult Generate(uint seed, HomePlanetTerrainProfileSO profile)
        {
            return Generate(seed, profile, profile != null ? profile.LakeFillRatio : 0f);
        }

        /// <summary>
        /// シードから地形を生成する（同期版）。湖水面メッシュだけを指定の充填率で作る。
        /// ⚠️ 充填率は湖水面メッシュにしか効かない。水系（水没頂点・湖の範囲）はプロファイルの値で計算する。
        ///    水系まで変えると同じシードで地形が変わり、既存セーブの配置物が湖に沈む。
        /// </summary>
        /// <param name="lakeSurfaceFillRatio">湖水面メッシュの充填率（0〜1）。成長で到達済みの水位を最初から出すために使う</param>
        public static HomePlanetTerrainResult Generate(
            uint seed, HomePlanetTerrainProfileSO profile, float lakeSurfaceFillRatio)
        {
            if (!TryCreateContext(seed, profile, Allocator.TempJob, out GenerationContext context))
            {
                return null;
            }

            Stopwatch totalWatch = Stopwatch.StartNew();
            try
            {
                ScheduleNoise(context).Complete();
                FinishNoise(context);

                RunLandmarkStage(context);

                PrepareErosion(context);
                if (IsErosionEnabled(context))
                {
                    for (int round = 0; round < context.Profile.ErosionRounds; round++)
                    {
                        ScheduleErosionRound(context, round).Complete();
                        FinishErosionRound(context);
                    }
                }
                FinishErosion(context);

                RunNormalizeStage(context);
                RunWaterStage(context);

                HomePlanetTerrainResult result = BuildResult(context, lakeSurfaceFillRatio);
                totalWatch.Stop();
                result.Stats.TotalMilliseconds = totalWatch.Elapsed.TotalMilliseconds;
                return result;
            }
            finally
            {
                context.Dispose();
            }
        }

        /// <summary>
        /// シードから地形を生成する（非同期版）。工程ごとにフレームを跨ぐ。
        /// 一番重い侵食（実測で全体の約6割）はジョブの完了待ちなので、そのあいだ主スレッドは空く。
        ///
        /// ⚠️ 完全にフリーズが消えるわけではない。ランドマーク・正規化・水系の各小工程・
        ///    メッシュ化は主スレッドで走るため、実測で最大 200ms 級の引っ掛かりが残る
        ///    （分割前の一括生成は約3.3秒の停止だった）。
        ///
        /// ⚠️ NativeArray は Allocator.Persistent を使うこと。
        ///    TempJob は4フレームを超えて保持すると警告を出す。
        /// </summary>
        /// <param name="onProgress">工程と全体進捗（0〜1）の通知。null 可</param>
        public static async UniTask<HomePlanetTerrainResult> GenerateAsync(
            uint seed, HomePlanetTerrainProfileSO profile,
            TerrainProgressHandler onProgress,
            CancellationToken cancellationToken)
        {
            if (!TryCreateContext(seed, profile, Allocator.Persistent, out GenerationContext context))
            {
                return null;
            }

            Stopwatch totalWatch = Stopwatch.StartNew();
            try
            {
                onProgress?.Invoke(HomePlanetTerrainStage.ノイズ, 0f);
                await CompleteJobAsync(context, ScheduleNoise(context), cancellationToken);
                FinishNoise(context);

                onProgress?.Invoke(HomePlanetTerrainStage.ランドマーク, ToOverallRatio(HomePlanetTerrainStage.ランドマーク, 0f));
                await UniTask.Yield(cancellationToken);
                RunLandmarkStage(context);

                PrepareErosion(context);
                if (IsErosionEnabled(context))
                {
                    int rounds = math.max(1, context.Profile.ErosionRounds);
                    for (int round = 0; round < context.Profile.ErosionRounds; round++)
                    {
                        onProgress?.Invoke(
                            HomePlanetTerrainStage.侵食,
                            ToOverallRatio(HomePlanetTerrainStage.侵食, round / (float)rounds));

                        await CompleteJobAsync(context, ScheduleErosionRound(context, round), cancellationToken);
                        FinishErosionRound(context);
                    }
                }
                FinishErosion(context);

                onProgress?.Invoke(HomePlanetTerrainStage.正規化, ToOverallRatio(HomePlanetTerrainStage.正規化, 0f));
                await UniTask.Yield(cancellationToken);
                RunNormalizeStage(context);

                onProgress?.Invoke(HomePlanetTerrainStage.水系, ToOverallRatio(HomePlanetTerrainStage.水系, 0f));
                await UniTask.Yield(cancellationToken);
                await RunWaterStageAsync(context, onProgress, cancellationToken);

                onProgress?.Invoke(HomePlanetTerrainStage.メッシュ化, ToOverallRatio(HomePlanetTerrainStage.メッシュ化, 0f));
                await UniTask.Yield(cancellationToken);
                HomePlanetTerrainResult result = BuildResult(context, context.Profile.LakeFillRatio);

                totalWatch.Stop();
                result.Stats.TotalMilliseconds = totalWatch.Elapsed.TotalMilliseconds;
                onProgress?.Invoke(HomePlanetTerrainStage.メッシュ化, 1f);
                return result;
            }
            finally
            {
                context.Dispose();
            }
        }

        /// <summary>
        /// ジョブの完了をフレームを跨いで待つ。
        /// ⚠️ Schedule しただけではワーカーが走り出さないことがあるため、
        ///    ScheduleBatchedJobs で明示的に発火させてからポーリングすること。
        /// ⚠️ どんな抜け方をしても Complete() を通すこと。通さずに NativeArray を解放すると、
        ///    ワーカースレッドが解放済みメモリへ書き込む。
        /// </summary>
        private static async UniTask CompleteJobAsync(
            GenerationContext context, JobHandle handle, CancellationToken cancellationToken)
        {
            context.Pending = handle;
            JobHandle.ScheduleBatchedJobs();

            try
            {
                // ワーカースレッドが1つも無い環境では、ジョブは Complete() の中でしか走らない。
                // その場合 IsCompleted は永久に false なので、期限を切って同期実行へ落とす。
                float deadline = Time.realtimeSinceStartup + JOB_POLL_TIMEOUT_SECONDS;
                while (!handle.IsCompleted)
                {
                    if (Time.realtimeSinceStartup >= deadline) break;
                    await UniTask.Yield(cancellationToken);
                }
            }
            finally
            {
                // IsCompleted が true でも Complete() は必須（安全システムの後始末が入る）。
                handle.Complete();
                context.Pending = default;
            }
        }

        /// <summary>
        /// ジョブ完了のポーリングを打ち切って同期待ちへ落とすまでの秒数。
        /// ワーカースレッドが無い環境（1コア・job-worker-count 0）で止まらないための保険。
        /// </summary>
        private const float JOB_POLL_TIMEOUT_SECONDS = 20f;

        private static bool TryCreateContext(
            uint seed, HomePlanetTerrainProfileSO profile, Allocator allocator,
            out GenerationContext context)
        {
            context = null;
            if (profile == null)
            {
                Debug.LogError("ホーム惑星の地形生成プロファイルが設定されていません。");
                return false;
            }

            int res = math.max(2, profile.ErosionResolution);
            int meshRes = math.min(profile.MeshResolution, res);
            if (profile.MeshResolution > profile.ErosionResolution)
            {
                Debug.LogWarning("メッシュ解像度が侵食解像度を超えているため、侵食解像度に合わせました。");
            }

            int heightCount = CubeSphereGrid.FaceCount * res * res;
            context = new GenerationContext
            {
                Seed = seed,
                Profile = profile,
                Resolution = res,
                MeshResolution = meshRes,
                AllocatorLabel = allocator,
            };

            // ⚠️ 確保は生成後に行うこと。オブジェクト初期化子の中で2本目が失敗すると、
            //    1本目が誰の手にも渡らないまま漏れる（Persistent なので恒久リーク）。
            try
            {
                context.Heights = new NativeArray<float>(heightCount, allocator);
                context.NoiseBefore = new NativeArray<float>(heightCount, allocator);
            }
            catch
            {
                context.Dispose();
                context = null;
                throw;
            }

            return true;
        }

        private static JobHandle ScheduleNoise(GenerationContext context)
        {
            HomePlanetTerrainProfileSO profile = context.Profile;
            HomePlanetNoise.BuildSeedOffsets(context.Seed, out float3 baseOffset, out float3 warpOffset);
            HomePlanetNoiseParams noiseParams = new HomePlanetNoiseParams
            {
                SeedOffset = baseOffset,
                WarpSeedOffset = warpOffset,
                BaseFrequency = profile.BaseFrequency,
                BaseOctaves = profile.BaseOctaves,
                BaseLacunarity = profile.BaseLacunarity,
                BaseGain = profile.BaseGain,
                RidgeWeight = profile.RidgeWeight,
                RidgeFrequency = profile.RidgeFrequency,
                RidgeOctaves = profile.RidgeOctaves,
                WarpAmount = profile.WarpAmount,
                WarpFrequency = profile.WarpFrequency,
                HeightPower = profile.HeightPower,
            };

            context.StageWatch.Restart();
            return new HomePlanetHeightJob
            {
                Resolution = context.Resolution,
                Spherified = profile.UseSpherifiedCube,
                Noise = noiseParams,
                Heights = context.Heights,
            }.Schedule(context.Heights.Length, 64);
        }

        private static void FinishNoise(GenerationContext context)
        {
            NativeArray<float>.Copy(context.Heights, context.NoiseBefore);
            context.NoiseMilliseconds = context.StageWatch.Elapsed.TotalMilliseconds;
        }

        private static void RunLandmarkStage(GenerationContext context)
        {
            HomePlanetTerrainProfileSO profile = context.Profile;

            // 侵食前に彫り、クレーターや地溝の縁を自然に風化させる。
            context.StageWatch.Restart();
            if (profile.EnableLandmarks)
            {
                context.Landmarks = HomePlanetLandmarks.Pick(context.Seed, profile);
                HomePlanetLandmarks.Stamp(
                    context.Heights, context.Resolution, profile.UseSpherifiedCube,
                    context.Landmarks, profile);
            }
            context.LandmarkMilliseconds = context.StageWatch.Elapsed.TotalMilliseconds;

            // 水力侵食は窪地を埋める方向に働くため、侵食の前に窪地を彫っておく
            if (profile.EnableWaterSystem)
            {
                HomePlanetWaterSystem.CarveDepressions(
                    context.Heights, context.Resolution, profile.UseSpherifiedCube,
                    context.Seed, profile.DepressionWeight, profile.DepressionFrequency);
            }
        }

        private static bool IsErosionEnabled(GenerationContext context)
        {
            return context.Profile.EnableErosion && context.Profile.DropletsPerRoundPerFace > 0;
        }

        private static void PrepareErosion(GenerationContext context)
        {
            BuildErosionBrush(
                context.Profile.ErosionBrushRadius, context.AllocatorLabel,
                out NativeArray<int2> offsets, out NativeArray<float> weights);
            context.BrushOffsets = offsets;
            context.BrushWeights = weights;
            context.StageWatch.Restart();
        }

        private static JobHandle ScheduleErosionRound(GenerationContext context, int round)
        {
            HomePlanetTerrainProfileSO profile = context.Profile;
            return new HydraulicErosionJob
            {
                Resolution = context.Resolution,
                DropletCount = profile.DropletsPerRoundPerFace,
                Lifetime = profile.DropletLifetime,
                BrushRadius = profile.ErosionBrushRadius,
                Inertia = profile.Inertia,
                SedimentCapacityFactor = profile.SedimentCapacityFactor,
                MinSedimentCapacity = profile.MinSedimentCapacity,
                ErodeSpeed = profile.ErodeSpeed,
                DepositSpeed = profile.DepositSpeed,
                EvaporateSpeed = profile.EvaporateSpeed,
                Gravity = profile.Gravity,
                InitialWaterVolume = profile.InitialWaterVolume,
                InitialSpeed = profile.InitialSpeed,
                RoundSeed = context.Seed + (uint)round * 0x85EBCA6Bu,
                BrushOffsets = context.BrushOffsets,
                BrushWeights = context.BrushWeights,
                Heights = context.Heights,
            }.Schedule(CubeSphereGrid.FaceCount, 1);
        }

        private static void FinishErosionRound(GenerationContext context)
        {
            SyncFaceBorders(context.Heights, context.Resolution, context.Profile.UseSpherifiedCube);
        }

        private static void FinishErosion(GenerationContext context)
        {
            if (IsErosionEnabled(context))
            {
                BlendFaceBorders(
                    context.Heights, context.Resolution,
                    context.Profile.UseSpherifiedCube, context.Profile.SeamBlendRings);
            }

            context.ErosionMilliseconds = context.StageWatch.Elapsed.TotalMilliseconds;
        }

        private static void RunNormalizeStage(GenerationContext context)
        {
            GetMinMax(context.Heights, out float minHeight, out float maxHeight);
            context.MinHeight = minHeight;
            context.HeightRange = maxHeight - minHeight;

            if (context.HeightRange > 1e-8f)
            {
                for (int i = 0; i < context.Heights.Length; i++)
                {
                    context.Heights[i] = (context.Heights[i] - minHeight) / context.HeightRange;
                }
            }
            else
            {
                for (int i = 0; i < context.Heights.Length; i++) context.Heights[i] = 0f;
            }
        }

        private static void RunWaterStage(GenerationContext context)
        {
            HomePlanetTerrainProfileSO profile = context.Profile;

            // 水系（川・湖）。河床を彫ってから湖を検出する。
            context.StageWatch.Restart();
            if (profile.EnableWaterSystem)
            {
                float[] flow = WaterStep1ComputeFlow(context);
                int riverCells = WaterStep2CarveRivers(context, flow);
                float[] filled = WaterStep3FillDepressions(context);
                WaterStep4BuildLakes(context, flow, filled, riverCells);
            }
            context.WaterMilliseconds = context.StageWatch.Elapsed.TotalMilliseconds;
        }

        /// <summary>
        /// 水系工程をフレームを跨いで実行する。
        /// ⚠️ 4つの小工程はどれも主スレッドで走る。実測で水系だけで約0.9秒あるため、
        ///    まとめて実行するとローディング演出が1回大きく固まる。
        /// </summary>
        private static async UniTask RunWaterStageAsync(
            GenerationContext context, TerrainProgressHandler onProgress,
            CancellationToken cancellationToken)
        {
            HomePlanetTerrainProfileSO profile = context.Profile;

            context.StageWatch.Restart();
            if (!profile.EnableWaterSystem)
            {
                context.WaterMilliseconds = context.StageWatch.Elapsed.TotalMilliseconds;
                return;
            }

            float[] flow = WaterStep1ComputeFlow(context);
            onProgress?.Invoke(HomePlanetTerrainStage.水系, ToOverallRatio(HomePlanetTerrainStage.水系, 0.25f));
            await UniTask.Yield(cancellationToken);

            int riverCells = WaterStep2CarveRivers(context, flow);
            onProgress?.Invoke(HomePlanetTerrainStage.水系, ToOverallRatio(HomePlanetTerrainStage.水系, 0.5f));
            await UniTask.Yield(cancellationToken);

            float[] filled = WaterStep3FillDepressions(context);
            onProgress?.Invoke(HomePlanetTerrainStage.水系, ToOverallRatio(HomePlanetTerrainStage.水系, 0.75f));
            await UniTask.Yield(cancellationToken);

            WaterStep4BuildLakes(context, flow, filled, riverCells);
            context.WaterMilliseconds = context.StageWatch.Elapsed.TotalMilliseconds;
        }

        private static float[] WaterStep1ComputeFlow(GenerationContext context)
        {
            return HomePlanetWaterSystem.ComputeFlowAccumulation(
                context.Heights, context.Resolution, context.Profile.UseSpherifiedCube);
        }

        private static int WaterStep2CarveRivers(GenerationContext context, float[] flow)
        {
            return HomePlanetWaterSystem.CarveRivers(
                context.Heights, flow, context.Profile.RiverFlowThreshold, context.Profile.RiverCarveDepth);
        }

        private static float[] WaterStep3FillDepressions(GenerationContext context)
        {
            return HomePlanetWaterSystem.FillDepressions(
                context.Heights, context.Resolution, context.Profile.UseSpherifiedCube);
        }

        private static void WaterStep4BuildLakes(
            GenerationContext context, float[] flow, float[] filled, int riverCells)
        {
            HomePlanetTerrainProfileSO profile = context.Profile;
            context.Water = HomePlanetWaterSystem.BuildLakes(
                context.Heights, filled, flow, context.Resolution, profile.UseSpherifiedCube,
                profile.LakeMinCellCount, profile.LakeFillRatio,
                profile.LakeBedDeepen, riverCells);
        }

        private static HomePlanetTerrainResult BuildResult(GenerationContext context, float lakeSurfaceFillRatio)
        {
            context.StageWatch.Restart();
            HomePlanetTerrainResult result = BuildMeshAndResult(
                context.Heights, context.NoiseBefore, context.Resolution, context.MeshResolution,
                context.Profile, context.MinHeight, context.HeightRange, context.Water,
                Mathf.Clamp01(lakeSurfaceFillRatio));
            result.Landmarks = context.Landmarks;
            result.Stats.NoiseMilliseconds = context.NoiseMilliseconds;
            result.Stats.LandmarkMilliseconds = context.LandmarkMilliseconds;
            result.Stats.ErosionMilliseconds = context.ErosionMilliseconds;
            result.Stats.WaterMilliseconds = context.WaterMilliseconds;
            result.Stats.MeshMilliseconds = context.StageWatch.Elapsed.TotalMilliseconds;
            return result;
        }

        private static void BuildErosionBrush(int radius, Allocator allocator,
            out NativeArray<int2> offsets, out NativeArray<float> weights)
        {
            List<int2> offsetList = new List<int2>();
            List<float> weightList = new List<float>();
            float sum = 0f;
            for (int y = -radius; y <= radius; y++)
            {
                for (int x = -radius; x <= radius; x++)
                {
                    float distance = math.sqrt(x * x + y * y);
                    float weight = 1f - distance / radius;
                    if (weight <= 0f) continue;
                    offsetList.Add(new int2(x, y));
                    weightList.Add(weight);
                    sum += weight;
                }
            }

            offsets = new NativeArray<int2>(offsetList.Count, allocator);
            weights = new NativeArray<float>(weightList.Count, allocator);
            for (int i = 0; i < offsetList.Count; i++)
            {
                offsets[i] = offsetList[i];
                weights[i] = weightList[i] / sum;
            }
        }

        private static HomePlanetTerrainResult BuildMeshAndResult(
            NativeArray<float> heights, NativeArray<float> noiseBefore, int res, int meshRes,
            HomePlanetTerrainProfileSO profile, float originalMin, float originalRange,
            HomePlanetWaterResult water, float lakeSurfaceFillRatio)
        {
            int verticesPerFace = meshRes * meshRes;
            int vertexCount = CubeSphereGrid.FaceCount * verticesPerFace;
            int triangleCount = CubeSphereGrid.FaceCount * (meshRes - 1) * (meshRes - 1) * 2;
            Mesh mesh = BuildTerrainMesh(
                heights, noiseBefore, res, meshRes, profile, originalMin, originalRange,
                "ホーム惑星_手続き地形", true,
                out Vector3[] vertices, out int[] triangles,
                out float[] normalizedHeights, out float[] erosionDelta);
            int[] lakeIndices = new int[vertexCount];
            bool[] submerged = new bool[vertexCount];
            bool[] maxSubmerged = new bool[vertexCount];
            float[] vertexFlow = new float[vertexCount];

            for (int face = 0; face < CubeSphereGrid.FaceCount; face++)
            {
                int faceVertexOffset = face * verticesPerFace;
                for (int y = 0; y < meshRes; y++)
                {
                    for (int x = 0; x < meshRes; x++)
                    {
                        int vertexIndex = faceVertexOffset + y * meshRes + x;
                        float2 uv = CubeSphereGrid.GridToUv(x, y, meshRes);
                        float2 cellGrid = CubeSphereGrid.UvToGrid(uv.x, uv.y, res);
                        int cellX = math.clamp((int)math.round(cellGrid.x), 0, res - 1);
                        int cellY = math.clamp((int)math.round(cellGrid.y), 0, res - 1);
                        int cellIndex = face * res * res + cellY * res + cellX;
                        int lakeIndex = water != null ? water.LakeIndexPerCell[cellIndex] : -1;
                        lakeIndices[vertexIndex] = lakeIndex;
                        vertexFlow[vertexIndex] = water != null ? water.NormalizedFlow[cellIndex] : 0f;
                        submerged[vertexIndex] = lakeIndex >= 0
                            && normalizedHeights[vertexIndex] < water.Lakes[lakeIndex].WaterLevel;

                        // 充填率 1.00 の水位は GetLakeWaterLevel(lake, 1f) と等しく、
                        // 定義上 lake.SpillHeight（あふれ出す高さ）になる。
                        // water が null のときは lakeIndex が -1 になり、既存の submerged と
                        // まったく同じく短絡評価で water を参照しないため、全要素 false のままになる。
                        maxSubmerged[vertexIndex] = lakeIndex >= 0
                            && normalizedHeights[vertexIndex] < water.Lakes[lakeIndex].SpillHeight;
                    }
                }
            }

            Color[] elevationColors = new Color[vertexCount];
            Color[] slopeColors = new Color[vertexCount];
            Color[] erosionColors = new Color[vertexCount];
            Color[] waterColors = new Color[vertexCount];
            Vector3[] normals = mesh.normals;
            Color lowColor = new Color(0.18f, 0.13f, 0.10f);
            Color highColor = new Color(0.85f, 0.82f, 0.78f);
            Color flatColor = new Color(0.2f, 0.7f, 0.3f);
            Color steepColor = new Color(0.9f, 0.2f, 0.15f);
            Color depositedColor = new Color(0.2f, 0.4f, 0.9f);
            Color unchangedColor = Color.gray;
            Color erodedColor = new Color(0.95f, 0.55f, 0.15f);
            float maxAbsDelta = 1e-6f;
            for (int i = 0; i < erosionDelta.Length; i++)
            {
                maxAbsDelta = math.max(maxAbsDelta, math.abs(erosionDelta[i]));
            }

            int flatCount = 0;
            for (int i = 0; i < vertexCount; i++)
            {
                elevationColors[i] = Color.Lerp(lowColor, highColor, normalizedHeights[i]);
                float slopeAngle = Vector3.Angle(normals[i], vertices[i].normalized);
                if (slopeAngle < 15f) flatCount++;
                slopeColors[i] = Color.Lerp(flatColor, steepColor, Mathf.Clamp01(slopeAngle / 60f));
                float delta = erosionDelta[i];
                float strength = Mathf.Clamp01(Mathf.Abs(delta) / maxAbsDelta);
                erosionColors[i] = delta < 0f
                    ? Color.Lerp(unchangedColor, erodedColor, strength)
                    : Color.Lerp(unchangedColor, depositedColor, strength);

                if (water == null)
                {
                    waterColors[i] = elevationColors[i];
                }
                else if (submerged[i])
                {
                    waterColors[i] = new Color(0.15f, 0.35f, 0.85f);
                }
                else if (vertexFlow[i] > profile.RiverFlowThreshold)
                {
                    float flowStrength = Mathf.Clamp01(
                        (vertexFlow[i] - profile.RiverFlowThreshold) /
                        (1f - profile.RiverFlowThreshold));
                    waterColors[i] = Color.Lerp(
                        new Color(0.25f, 0.80f, 0.90f),
                        new Color(0.08f, 0.42f, 0.58f), flowStrength);
                }
                else
                {
                    waterColors[i] = elevationColors[i] * 0.35f;
                    waterColors[i].a = 1f;
                }
            }
            mesh.colors = elevationColors;

            float[] terrainVertexRadii = new float[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                terrainVertexRadii[i] = vertices[i].magnitude;
            }

            Mesh lakeSurfaceMesh = BuildLakeSurfaceMesh(
                vertices, terrainVertexRadii, normalizedHeights, lakeIndices, submerged,
                meshRes, res, profile, water, lakeSurfaceFillRatio,
                out int submergedVertexCount, out float largestLakeDiameter);

            double spacingSum = 0d;
            int spacingCount = 0;
            for (int face = 0; face < CubeSphereGrid.FaceCount; face++)
            {
                int faceOffset = face * verticesPerFace;
                for (int y = 0; y < meshRes; y++)
                {
                    for (int x = 0; x < meshRes; x++)
                    {
                        int index = faceOffset + y * meshRes + x;
                        if (x + 1 < meshRes)
                        {
                            spacingSum += Vector3.Distance(vertices[index], vertices[index + 1]);
                            spacingCount++;
                        }
                        if (y + 1 < meshRes)
                        {
                            spacingSum += Vector3.Distance(vertices[index], vertices[index + meshRes]);
                            spacingCount++;
                        }
                    }
                }
            }

            return new HomePlanetTerrainResult
            {
                Mesh = mesh,
                BuildSnapMesh = BuildLowResolutionSnapMesh(
                    heights, noiseBefore, res, profile, originalMin, originalRange),
                ColorsByElevation = elevationColors,
                ColorsBySlope = slopeColors,
                ColorsByErosion = erosionColors,
                ColorsByWater = waterColors,
                LakeSurfaceMesh = lakeSurfaceMesh,
                LakeSurfaceFillRatio = lakeSurfaceFillRatio,
                Water = water,
                TerrainVertexRadii = terrainVertexRadii,
                TerrainVertexHeights = normalizedHeights,
                SubmergedVertices = submerged,
                MaxSubmergedVertices = maxSubmerged,
                Stats = new HomePlanetTerrainStats
                {
                    VertexCount = vertexCount,
                    TriangleCount = triangleCount,
                    AverageVertexSpacing = spacingCount > 0 ? (float)(spacingSum / spacingCount) : 0f,
                    MinElevation = 0f,
                    MaxElevation = profile.ElevationScale,
                    FlatAreaRatio = vertexCount > 0 ? (float)flatCount / vertexCount : 0f,
                    RiverCellCount = water != null ? water.RiverCellCount : 0,
                    LakeCount = water != null ? water.Lakes.Count : 0,
                    WaterAreaRatio = vertexCount > 0 ? (float)submergedVertexCount / vertexCount : 0f,
                    LargestLakeDiameter = largestLakeDiameter,
                },
            };
        }

        private static Mesh BuildLowResolutionSnapMesh(
            NativeArray<float> heights, NativeArray<float> noiseBefore, int res,
            HomePlanetTerrainProfileSO profile, float originalMin, float originalRange)
        {
            int snapMeshRes = math.min(profile.BuildSnapResolution, res);
            return BuildTerrainMesh(
                heights, noiseBefore, res, snapMeshRes, profile, originalMin, originalRange,
                "ホーム惑星_建築スナップ", false,
                out _, out _, out _, out _);
        }

        /// <summary>
        /// 正規化済みハイトマップから、指定解像度の頂点と三角形を同じ演算順序で構築する。
        /// 描画用では法線を生成し、建築スナップ用では頂点・三角形・境界だけを保持する。
        /// </summary>
        private static Mesh BuildTerrainMesh(
            NativeArray<float> heights, NativeArray<float> noiseBefore, int res, int meshRes,
            HomePlanetTerrainProfileSO profile, float originalMin, float originalRange,
            string meshName, bool recalculateNormals,
            out Vector3[] vertices, out int[] triangles,
            out float[] normalizedHeights, out float[] erosionDelta)
        {
            int verticesPerFace = meshRes * meshRes;
            int vertexCount = CubeSphereGrid.FaceCount * verticesPerFace;
            int triangleCount = CubeSphereGrid.FaceCount * (meshRes - 1) * (meshRes - 1) * 2;
            vertices = new Vector3[vertexCount];
            triangles = new int[triangleCount * 3];
            normalizedHeights = new float[vertexCount];
            erosionDelta = new float[vertexCount];

            NativeArray<float3> jobVertices = default;
            NativeArray<float> jobNormalizedHeights = default;
            NativeArray<float> jobErosionDelta = default;
            try
            {
                jobVertices = new NativeArray<float3>(vertexCount, Allocator.TempJob);
                jobNormalizedHeights = new NativeArray<float>(vertexCount, Allocator.TempJob);
                jobErosionDelta = new NativeArray<float>(vertexCount, Allocator.TempJob);

                new HomePlanetMeshVertexJob
                {
                    Resolution = res,
                    MeshResolution = meshRes,
                    Spherified = profile.UseSpherifiedCube,
                    BaseRadius = profile.BaseRadius,
                    ElevationScale = profile.ElevationScale,
                    OriginalMin = originalMin,
                    OriginalRange = originalRange,
                    Heights = heights,
                    NoiseBefore = noiseBefore,
                    Vertices = jobVertices,
                    NormalizedHeights = jobNormalizedHeights,
                    ErosionDelta = jobErosionDelta,
                }.Schedule(vertexCount, 64).Complete();

                for (int index = 0; index < vertexCount; index++)
                {
                    float3 vertex = jobVertices[index];
                    vertices[index] = new Vector3(vertex.x, vertex.y, vertex.z);
                    normalizedHeights[index] = jobNormalizedHeights[index];
                    erosionDelta[index] = jobErosionDelta[index];
                }
            }
            finally
            {
                if (jobErosionDelta.IsCreated) jobErosionDelta.Dispose();
                if (jobNormalizedHeights.IsCreated) jobNormalizedHeights.Dispose();
                if (jobVertices.IsCreated) jobVertices.Dispose();
            }

            int triangleIndex = 0;
            for (int face = 0; face < CubeSphereGrid.FaceCount; face++)
            {
                int faceVertexOffset = face * verticesPerFace;
                for (int y = 0; y < meshRes - 1; y++)
                {
                    for (int x = 0; x < meshRes - 1; x++)
                    {
                        int i00 = faceVertexOffset + y * meshRes + x;
                        int i10 = i00 + 1;
                        int i01 = i00 + meshRes;
                        int i11 = i01 + 1;
                        triangles[triangleIndex++] = i00;
                        triangles[triangleIndex++] = i10;
                        triangles[triangleIndex++] = i01;
                        triangles[triangleIndex++] = i10;
                        triangles[triangleIndex++] = i11;
                        triangles[triangleIndex++] = i01;
                    }
                }
            }

            Mesh mesh = new Mesh
            {
                name = meshName,
                indexFormat = UnityEngine.Rendering.IndexFormat.UInt32,
                vertices = vertices,
                triangles = triangles,
            };
            if (recalculateNormals)
            {
                mesh.RecalculateNormals();
            }
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 充填率だけを変えて湖の水面メッシュを作り直す。地形メッシュには一切触れない。
        /// 呼び出し側が古いメッシュを破棄する。
        /// </summary>
        public static Mesh RebuildLakeSurfaceMesh(
            HomePlanetTerrainResult result, HomePlanetTerrainProfileSO profile, float fillRatio)
        {
            if (result == null || profile == null || result.Water == null
                || result.Water.LakeIndexPerCell == null || result.Water.Lakes == null
                || result.TerrainVertexRadii == null || result.TerrainVertexHeights == null)
            {
                return null;
            }

            if (!TryGetFaceResolution(result.TerrainVertexRadii.Length, out int meshRes)
                || result.TerrainVertexHeights.Length != result.TerrainVertexRadii.Length
                || !TryGetFaceResolution(result.Water.LakeIndexPerCell.Length, out int res))
            {
                Debug.LogWarning("湖水面メッシュの再生成データが不正なため、再生成を中止しました。");
                return null;
            }

            return BuildLakeSurfaceMeshCore(
                result.TerrainVertexRadii, result.TerrainVertexHeights, meshRes, res,
                profile, result.Water, Mathf.Clamp01(fillRatio));
        }

        private static Mesh BuildLakeSurfaceMesh(
            Vector3[] terrainVertices, float[] terrainRadii, float[] terrainHeights,
            int[] lakeIndices, bool[] submerged, int meshRes, int res,
            HomePlanetTerrainProfileSO profile, HomePlanetWaterResult water, float fillRatio,
            out int submergedVertexCount,
            out float largestLakeDiameter)
        {
            submergedVertexCount = 0;
            largestLakeDiameter = 0f;
            if (water == null || water.Lakes.Count == 0) return null;

            Vector3[] minimums = new Vector3[water.Lakes.Count];
            Vector3[] maximums = new Vector3[water.Lakes.Count];
            for (int lake = 0; lake < water.Lakes.Count; lake++)
            {
                minimums[lake] = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                maximums[lake] = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            }

            for (int index = 0; index < terrainVertices.Length; index++)
            {
                if (!submerged[index]) continue;
                submergedVertexCount++;
                int lake = lakeIndices[index];
                float radius = profile.BaseRadius
                    + GetLakeWaterLevel(water.Lakes[lake], fillRatio) * profile.ElevationScale
                    + profile.WaterSurfaceOffset;
                Vector3 surfacePosition = terrainVertices[index].normalized * radius;
                minimums[lake] = Vector3.Min(minimums[lake], surfacePosition);
                maximums[lake] = Vector3.Max(maximums[lake], surfacePosition);
            }

            for (int lake = 0; lake < water.Lakes.Count; lake++)
            {
                if (minimums[lake].x == float.MaxValue) continue;
                largestLakeDiameter = Mathf.Max(
                    largestLakeDiameter, Vector3.Distance(minimums[lake], maximums[lake]));
            }

            return BuildLakeSurfaceMeshCore(
                terrainRadii, terrainHeights, meshRes, res, profile, water, fillRatio);
        }

        private static Mesh BuildLakeSurfaceMeshCore(
            float[] terrainRadii, float[] terrainHeights, int meshRes, int res,
            HomePlanetTerrainProfileSO profile, HomePlanetWaterResult water, float fillRatio)
        {
            if (water == null || water.Lakes.Count == 0) return null;

            List<Vector3> surfaceVertices = new List<Vector3>();
            List<Color> surfaceColors = new List<Color>();
            List<int> surfaceTriangles = new List<int>();
            Color waterColor = new Color(0.20f, 0.58f, 0.72f);

            int waterRes = Mathf.Clamp(profile.WaterSurfaceResolution, 16, 512);
            bool spherified = profile.UseSpherifiedCube;
            int meshVerticesPerFace = meshRes * meshRes;
            int erosionCellsPerFace = res * res;

            int gridPointCount = waterRes * waterRes;
            float[] signedDistance = new float[gridPointCount];
            float[] waterDepth = new float[gridPointCount];
            int[] gridLake = new int[gridPointCount];
            int[] cornerIndices = new int[4];
            float2[] cornerUvs = new float2[4];
            float[] cornerDistances = new float[4];
            float[] cornerDepths = new float[4];
            float3[] cornerDirections = new float3[4];
            float3[] polygonDirections = new float3[8];
            float[] polygonDepths = new float[8];

            for (int face = 0; face < CubeSphereGrid.FaceCount; face++)
            {
                int meshFaceOffset = face * meshVerticesPerFace;
                int erosionFaceOffset = face * erosionCellsPerFace;
                for (int y = 0; y < waterRes; y++)
                {
                    for (int x = 0; x < waterRes; x++)
                    {
                        int gridIndex = y * waterRes + x;
                        float2 uv = CubeSphereGrid.GridToUv(x, y, waterRes);

                        float2 erosionGrid = CubeSphereGrid.UvToGrid(uv.x, uv.y, res);
                        int erosionX = math.clamp((int)math.round(erosionGrid.x), 0, res - 1);
                        int erosionY = math.clamp((int)math.round(erosionGrid.y), 0, res - 1);
                        int lake = water.LakeIndexPerCell[
                            erosionFaceOffset + erosionY * res + erosionX];
                        gridLake[gridIndex] = lake;
                        if (lake < 0)
                        {
                            signedDistance[gridIndex] = 1e9f;
                            waterDepth[gridIndex] = 0f;
                            continue;
                        }

                        float2 meshGrid = CubeSphereGrid.UvToGrid(uv.x, uv.y, meshRes);
                        int meshX0 = math.clamp((int)math.floor(meshGrid.x), 0, meshRes - 1);
                        int meshY0 = math.clamp((int)math.floor(meshGrid.y), 0, meshRes - 1);
                        int meshX1 = math.min(meshX0 + 1, meshRes - 1);
                        int meshY1 = math.min(meshY0 + 1, meshRes - 1);
                        float meshT = math.saturate(meshGrid.x - meshX0);
                        float meshU = math.saturate(meshGrid.y - meshY0);

                        int meshI00 = meshFaceOffset + meshY0 * meshRes + meshX0;
                        int meshI10 = meshFaceOffset + meshY0 * meshRes + meshX1;
                        int meshI01 = meshFaceOffset + meshY1 * meshRes + meshX0;
                        int meshI11 = meshFaceOffset + meshY1 * meshRes + meshX1;
                        float terrainRadius = math.lerp(
                            math.lerp(terrainRadii[meshI00], terrainRadii[meshI10], meshT),
                            math.lerp(terrainRadii[meshI01], terrainRadii[meshI11], meshT), meshU);
                        float terrainHeightNormalized = math.lerp(
                            math.lerp(terrainHeights[meshI00], terrainHeights[meshI10], meshT),
                            math.lerp(terrainHeights[meshI01], terrainHeights[meshI11], meshT), meshU);

                        float level = GetLakeWaterLevel(water.Lakes[lake], fillRatio);
                        float waterRadius = profile.BaseRadius + level * profile.ElevationScale;
                        signedDistance[gridIndex] =
                            terrainRadius - (waterRadius + profile.ShorelineBias);
                        waterDepth[gridIndex] = level - terrainHeightNormalized;
                    }
                }

                for (int y = 0; y < waterRes - 1; y++)
                {
                    for (int x = 0; x < waterRes - 1; x++)
                    {
                        int i00 = y * waterRes + x;
                        cornerIndices[0] = i00;
                        cornerIndices[1] = i00 + 1;
                        cornerIndices[2] = i00 + waterRes + 1;
                        cornerIndices[3] = i00 + waterRes;

                        int lake = int.MaxValue;
                        for (int corner = 0; corner < 4; corner++)
                        {
                            int cornerIndex = cornerIndices[corner];
                            if (signedDistance[cornerIndex] < 0f
                                && gridLake[cornerIndex] >= 0)
                            {
                                lake = math.min(lake, gridLake[cornerIndex]);
                            }
                        }
                        if (lake == int.MaxValue)
                        {
                            continue;
                        }

                        cornerUvs[0] = CubeSphereGrid.GridToUv(x, y, waterRes);
                        cornerUvs[1] = CubeSphereGrid.GridToUv(x + 1, y, waterRes);
                        cornerUvs[2] = CubeSphereGrid.GridToUv(x + 1, y + 1, waterRes);
                        cornerUvs[3] = CubeSphereGrid.GridToUv(x, y + 1, waterRes);
                        for (int corner = 0; corner < 4; corner++)
                        {
                            int cornerIndex = cornerIndices[corner];
                            cornerDistances[corner] = gridLake[cornerIndex] == lake
                                ? signedDistance[cornerIndex]
                                : 1e9f;
                            cornerDepths[corner] = waterDepth[cornerIndex];
                            float2 uv = cornerUvs[corner];
                            cornerDirections[corner] = CubeSphereGrid.UvToDirection(
                                face, uv.x, uv.y, spherified);
                        }

                        int polygonVertexCount = 0;
                        for (int corner = 0; corner < 4; corner++)
                        {
                            int nextCorner = (corner + 1) & 3;
                            float currentDistance = cornerDistances[corner];
                            float nextDistance = cornerDistances[nextCorner];
                            bool currentSubmerged = currentDistance < 0f;
                            bool nextSubmerged = nextDistance < 0f;

                            if (currentSubmerged)
                            {
                                polygonDirections[polygonVertexCount] = cornerDirections[corner];
                                polygonDepths[polygonVertexCount] = cornerDepths[corner];
                                polygonVertexCount++;
                            }

                            if (currentSubmerged != nextSubmerged)
                            {
                                float intersectionT = currentDistance
                                    / (currentDistance - nextDistance);
                                polygonDirections[polygonVertexCount] = math.normalize(math.lerp(
                                    cornerDirections[corner], cornerDirections[nextCorner], intersectionT));
                                polygonDepths[polygonVertexCount] = math.lerp(
                                    cornerDepths[corner], cornerDepths[nextCorner], intersectionT);
                                polygonVertexCount++;
                            }
                        }
                        if (polygonVertexCount < 3)
                        {
                            continue;
                        }

                        int firstVertex = surfaceVertices.Count;
                        float waterRadius = profile.BaseRadius
                            + GetLakeWaterLevel(water.Lakes[lake], fillRatio) * profile.ElevationScale;
                        float surfaceRadius = waterRadius + profile.WaterSurfaceOffset;
                        for (int vertex = 0; vertex < polygonVertexCount; vertex++)
                        {
                            float3 direction = polygonDirections[vertex];
                            surfaceVertices.Add(new Vector3(
                                direction.x, direction.y, direction.z) * surfaceRadius);
                            Color color = waterColor;
                            color.a = Mathf.Clamp01(polygonDepths[vertex] / 0.05f) * 0.85f + 0.15f;
                            surfaceColors.Add(color);
                        }

                        for (int triangle = 1; triangle + 1 < polygonVertexCount; triangle++)
                        {
                            surfaceTriangles.Add(firstVertex);
                            surfaceTriangles.Add(firstVertex + triangle);
                            surfaceTriangles.Add(firstVertex + triangle + 1);
                        }
                    }
                }
            }

            if (surfaceTriangles.Count == 0) return null;

            Mesh lakeSurfaceMesh = new Mesh
            {
                name = "ホーム惑星_湖水面",
                indexFormat = UnityEngine.Rendering.IndexFormat.UInt32,
                vertices = surfaceVertices.ToArray(),
                triangles = surfaceTriangles.ToArray(),
                colors = surfaceColors.ToArray(),
            };
            lakeSurfaceMesh.RecalculateNormals();
            lakeSurfaceMesh.RecalculateBounds();
            return lakeSurfaceMesh;
        }

        private static float GetLakeWaterLevel(HomePlanetLake lake, float fillRatio)
        {
            return lake.BottomHeight + (lake.SpillHeight - lake.BottomHeight) * fillRatio;
        }

        private static bool TryGetFaceResolution(int itemCount, out int resolution)
        {
            resolution = itemCount > 0
                ? Mathf.RoundToInt(Mathf.Sqrt(itemCount / (float)CubeSphereGrid.FaceCount))
                : 0;
            return resolution >= 2
                && CubeSphereGrid.FaceCount * resolution * resolution == itemCount;
        }

        private static int SampleCellIndexByDirection(int res, float3 direction, bool spherified)
        {
            CubeSphereGrid.DirectionToFaceUv(
                direction, spherified, out int face, out float u, out float v);
            float2 grid = CubeSphereGrid.UvToGrid(u, v, res);
            int x = math.clamp((int)math.round(grid.x), 0, res - 1);
            int y = math.clamp((int)math.round(grid.y), 0, res - 1);
            return face * res * res + y * res + x;
        }

        private static void GetMinMax(NativeArray<float> values, out float minimum, out float maximum)
        {
            minimum = float.MaxValue;
            maximum = float.MinValue;
            for (int i = 0; i < values.Length; i++)
            {
                minimum = math.min(minimum, values[i]);
                maximum = math.max(maximum, values[i]);
            }
        }

        private static void BlendFaceBorders(
            NativeArray<float> heights, int res, bool spherified, int rings)
        {
            if (rings <= 0) return;
            NativeArray<float> source = new NativeArray<float>(heights, Allocator.Temp);
            try
            {
                int cellsPerFace = res * res;
                for (int face = 0; face < CubeSphereGrid.FaceCount; face++)
                {
                    int faceOffset = face * cellsPerFace;
                    for (int ring = 1; ring <= rings && ring < res; ring++)
                    {
                        float t = (float)ring / (rings + 1);
                        for (int cell = 0; cell < res; cell++)
                        {
                            BlendCell(faceOffset + cell * res + ring,
                                faceOffset + cell * res, t, source, heights);
                            BlendCell(faceOffset + cell * res + (res - 1 - ring),
                                faceOffset + cell * res + res - 1, t, source, heights);
                            BlendCell(faceOffset + ring * res + cell,
                                faceOffset + cell, t, source, heights);
                            BlendCell(faceOffset + (res - 1 - ring) * res + cell,
                                faceOffset + (res - 1) * res + cell, t, source, heights);
                        }
                    }
                }
            }
            finally
            {
                source.Dispose();
            }
            SyncFaceBorders(heights, res, spherified);
        }

        private static void BlendCell(int innerIndex, int borderIndex, float t,
            NativeArray<float> source, NativeArray<float> destination)
        {
            destination[innerIndex] = math.lerp(source[borderIndex], source[innerIndex], t);
        }

        private static void SyncFaceBorders(NativeArray<float> heights, int res, bool spherified)
        {
            // 対応表は解像度と球面補正フラグだけで決まるため、初回に作って以降は使い回す。
            // 侵食ラウンドごとに DirectionToFaceUv を呼び直していたのをこれで置き換える。
            CubeSphereSeamPairs.GetPairs(res, spherified, out int[] self, out int[] other);

            NativeArray<float> source = new NativeArray<float>(heights, Allocator.Temp);
            try
            {
                for (int i = 0; i < self.Length; i++)
                {
                    int index = self[i];
                    int otherIndex = other[i];
                    float average = (source[index] + source[otherIndex]) * 0.5f;
                    heights[index] = average;
                    heights[otherIndex] = average;
                }
            }
            finally
            {
                source.Dispose();
            }
        }

        /// <summary>
        /// 面と面内 UV が既に分かっている場合の高さサンプル。
        /// DirectionToFaceUv による逆引きを回避するための高速版。
        /// </summary>
        private static float SampleHeightSameFace(
            NativeArray<float> heights, int res, int face, float u, float v)
        {
            float2 grid = CubeSphereGrid.UvToGrid(u, v, res);
            float gx = math.clamp(grid.x, 0f, res - 1f);
            float gy = math.clamp(grid.y, 0f, res - 1f);
            int x0 = math.min((int)math.floor(gx), res - 2);
            int y0 = math.min((int)math.floor(gy), res - 2);
            float tx = gx - x0;
            float ty = gy - y0;
            int offset = face * res * res + y0 * res + x0;
            float h00 = heights[offset];
            float h10 = heights[offset + 1];
            float h01 = heights[offset + res];
            float h11 = heights[offset + res + 1];
            return math.lerp(math.lerp(h00, h10, tx), math.lerp(h01, h11, tx), ty);
        }

        private static float SampleHeightByDirection(
            NativeArray<float> heights, int res, float3 dir, bool spherified)
        {
            CubeSphereGrid.DirectionToFaceUv(dir, spherified, out int face, out float u, out float v);
            float2 grid = CubeSphereGrid.UvToGrid(u, v, res);
            float gx = math.clamp(grid.x, 0f, res - 1f);
            float gy = math.clamp(grid.y, 0f, res - 1f);
            int x0 = math.min((int)math.floor(gx), res - 2);
            int y0 = math.min((int)math.floor(gy), res - 2);
            float tx = gx - x0;
            float ty = gy - y0;
            int offset = face * res * res + y0 * res + x0;
            float h00 = heights[offset];
            float h10 = heights[offset + 1];
            float h01 = heights[offset + res];
            float h11 = heights[offset + res + 1];
            return math.lerp(math.lerp(h00, h10, tx), math.lerp(h01, h11, tx), ty);
        }
    }
}
