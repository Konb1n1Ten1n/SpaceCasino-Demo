using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>湖1つぶんの情報。</summary>
    public struct HomePlanetLake
    {
        public int CellCount;
        public float BottomHeight;
        public float SpillHeight;
        public float WaterLevel;
    }

    /// <summary>水系の計算結果。</summary>
    public sealed class HomePlanetWaterResult
    {
        /// <summary>セルごとの正規化流量（0..1）。川の判定と表示に使う。</summary>
        public float[] NormalizedFlow;
        /// <summary>セルごとの湖インデックス。湖でないセルは -1。</summary>
        public int[] LakeIndexPerCell;
        /// <summary>検出した湖の一覧。</summary>
        public List<HomePlanetLake> Lakes;
        /// <summary>川と判定されたセル数。</summary>
        public int RiverCellCount;
    }

    /// <summary>ホーム惑星の水系（川・湖）を決定論的に計算する。</summary>
    public static class HomePlanetWaterSystem
    {
        private const float DepressionThreshold = 0.35f;
        private const float LakeEpsilon = 1e-6f;

        // ⚠️ FloatMode.Fast にしてはならない。
        // Fast は演算の並べ替えと近似を許すため、Burst が CPU ごとに異なる SIMD 経路を選ぶと
        // 同じシードから違う地形が出る。プレイヤーの建築物はワールド座標で保存されるため、
        // CPU 差やマルチプレイの相手側で地形がずれると建物が地中に埋まる。
        [Unity.Burst.BurstCompile(
            FloatMode = Unity.Burst.FloatMode.Strict,
            FloatPrecision = Unity.Burst.FloatPrecision.High)]
        private struct CarveDepressionsJob : IJobParallelFor
        {
            public int Resolution;
            public bool Spherified;
            public float Weight;
            public float Frequency;
            public float3 DepressionOffset;
            public NativeArray<float> Heights;

            public void Execute(int index)
            {
                int cellsPerFace = Resolution * Resolution;
                int face = index / cellsPerFace;
                int remainder = index - face * cellsPerFace;
                int y = remainder / Resolution;
                int x = remainder - y * Resolution;
                float2 uv = CubeSphereGrid.GridToUv(x, y, Resolution);
                float3 direction = CubeSphereGrid.UvToDirection(
                    face, uv.x, uv.y, Spherified);
                float noiseValue = noise.snoise(
                    direction * Frequency + DepressionOffset) * 0.5f + 0.5f;
                float depression = math.saturate(
                    (DepressionThreshold - noiseValue) / DepressionThreshold);
                Heights[index] -= depression * depression * Weight * 0.35f;
            }
        }

        [Unity.Burst.BurstCompile(
            FloatMode = Unity.Burst.FloatMode.Strict,
            FloatPrecision = Unity.Burst.FloatPrecision.High)]
        private struct DetermineDownstreamJob : IJobParallelFor
        {
            [Unity.Collections.ReadOnly] public NativeArray<float> Heights;
            [Unity.Collections.ReadOnly] public NativeArray<int> Neighbors;
            [Unity.Collections.WriteOnly] public NativeArray<int> Downstream;
            [Unity.Collections.WriteOnly] public NativeArray<ulong> PackedSortKeys;

            public void Execute(int index)
            {
                int lowestNeighbor = -1;
                float lowestHeight = Heights[index];
                int neighborOffset = index * CubeSphereNeighbors.NeighborCount;
                for (int k = 0; k < CubeSphereNeighbors.NeighborCount; k++)
                {
                    int neighbor = Neighbors[neighborOffset + k];
                    if (neighbor == index) continue;
                    float neighborHeight = Heights[neighbor];
                    if (neighborHeight < lowestHeight)
                    {
                        lowestHeight = neighborHeight;
                        lowestNeighbor = neighbor;
                    }
                }

                Downstream[index] = lowestNeighbor;
                uint bits = math.asuint(Heights[index]);
                uint heightKey = (bits & 0x80000000u) != 0u
                    ? ~bits
                    : bits | 0x80000000u;
                uint reversedIndex = uint.MaxValue - (uint)index;
                PackedSortKeys[index] = ((ulong)heightKey << 32) | reversedIndex;
            }
        }

        [Unity.Burst.BurstCompile(
            FloatMode = Unity.Burst.FloatMode.Strict,
            FloatPrecision = Unity.Burst.FloatPrecision.High)]
        private struct AccumulateFlowJob : IJob
        {
            [Unity.Collections.ReadOnly] public NativeArray<int> Downstream;
            [Unity.Collections.ReadOnly] public NativeArray<ulong> PackedSortKeys;
            public NativeArray<float> Accumulation;

            public void Execute()
            {
                for (int index = 0; index < Accumulation.Length; index++)
                {
                    Accumulation[index] = 1f;
                }

                for (int order = 0; order < PackedSortKeys.Length; order++)
                {
                    ulong packed = PackedSortKeys[PackedSortKeys.Length - 1 - order];
                    int index = (int)(uint.MaxValue - (uint)packed);
                    int target = Downstream[index];
                    if (target >= 0)
                    {
                        Accumulation[target] += Accumulation[index];
                    }
                }

                float maximum = 0f;
                for (int index = 0; index < Accumulation.Length; index++)
                {
                    maximum = math.max(maximum, Accumulation[index]);
                }

                if (maximum <= 0f) return;
                for (int index = 0; index < Accumulation.Length; index++)
                {
                    Accumulation[index] /= maximum;
                }
            }
        }

        [Unity.Burst.BurstCompile]
        private struct SortPackedKeysJob : IJob
        {
            public NativeArray<ulong> PackedSortKeys;

            public void Execute()
            {
                int length = PackedSortKeys.Length;
                for (int root = length / 2 - 1; root >= 0; root--)
                {
                    SiftDown(root, length);
                }

                for (int end = length - 1; end > 0; end--)
                {
                    Swap(0, end);
                    SiftDown(0, end);
                }
            }

            private void SiftDown(int root, int length)
            {
                while (true)
                {
                    int left = root * 2 + 1;
                    if (left >= length) return;
                    int right = left + 1;
                    int greater = right < length
                        && PackedSortKeys[right] > PackedSortKeys[left]
                        ? right
                        : left;
                    if (PackedSortKeys[greater] <= PackedSortKeys[root]) return;
                    Swap(root, greater);
                    root = greater;
                }
            }

            private void Swap(int left, int right)
            {
                ulong value = PackedSortKeys[left];
                PackedSortKeys[left] = PackedSortKeys[right];
                PackedSortKeys[right] = value;
            }
        }

        [Unity.Burst.BurstCompile(
            FloatMode = Unity.Burst.FloatMode.Strict,
            FloatPrecision = Unity.Burst.FloatPrecision.High)]
        private struct CarveRiversJob : IJobParallelFor
        {
            public float Threshold;
            public float CarveDepth;
            [Unity.Collections.ReadOnly] public NativeArray<float> NormalizedFlow;
            public NativeArray<float> Heights;
            [Unity.Collections.WriteOnly] public NativeArray<byte> RiverFlags;

            public void Execute(int index)
            {
                float flow = NormalizedFlow[index];
                if (flow <= Threshold)
                {
                    RiverFlags[index] = 0;
                    return;
                }

                float strength = math.saturate((flow - Threshold) / (1f - Threshold));
                Heights[index] = math.max(
                    0f, Heights[index] - CarveDepth * (0.35f + 0.65f * strength));
                RiverFlags[index] = 1;
            }
        }

        [Unity.Burst.BurstCompile(
            FloatMode = Unity.Burst.FloatMode.Strict,
            FloatPrecision = Unity.Burst.FloatPrecision.High)]
        private struct FillDepressionsJob : IJob
        {
            [Unity.Collections.ReadOnly] public NativeArray<float> Heights;
            [Unity.Collections.ReadOnly] public NativeArray<int> Neighbors;
            public NativeArray<float> Filled;
            public NativeArray<byte> Visited;
            public NativeArray<int> HeapIndices;
            public NativeArray<float> HeapPriorities;

            public void Execute()
            {
                int cellCount = Heights.Length;
                for (int index = 0; index < cellCount; index++)
                {
                    Filled[index] = float.MaxValue;
                }

                int seedIndex = 0;
                for (int index = 1; index < cellCount; index++)
                {
                    if (Heights[index] < Heights[seedIndex]) seedIndex = index;
                }

                int heapCount = 0;
                Filled[seedIndex] = Heights[seedIndex];
                Visited[seedIndex] = 1;
                Push(seedIndex, Filled[seedIndex], ref heapCount);

                while (heapCount > 0)
                {
                    Pop(ref heapCount, out int currentIndex, out float currentPriority);
                    int neighborOffset = currentIndex * CubeSphereNeighbors.NeighborCount;
                    for (int k = 0; k < CubeSphereNeighbors.NeighborCount; k++)
                    {
                        int neighbor = Neighbors[neighborOffset + k];
                        if (neighbor == currentIndex || Visited[neighbor] != 0) continue;

                        float fillHeight = math.max(Heights[neighbor], currentPriority);
                        Filled[neighbor] = fillHeight;
                        Visited[neighbor] = 1;
                        Push(neighbor, fillHeight, ref heapCount);
                    }
                }
            }

            private void Push(int index, float priority, ref int heapCount)
            {
                int child = heapCount;
                heapCount++;
                HeapIndices[child] = index;
                HeapPriorities[child] = priority;
                while (child > 0)
                {
                    int parent = (child - 1) / 2;
                    if (!ComesBefore(
                            HeapIndices[child], HeapPriorities[child],
                            HeapIndices[parent], HeapPriorities[parent]))
                    {
                        break;
                    }

                    Swap(child, parent);
                    child = parent;
                }
            }

            private void Pop(ref int heapCount, out int index, out float priority)
            {
                index = HeapIndices[0];
                priority = HeapPriorities[0];
                heapCount--;
                if (heapCount == 0) return;

                HeapIndices[0] = HeapIndices[heapCount];
                HeapPriorities[0] = HeapPriorities[heapCount];
                int parent = 0;
                while (parent < heapCount)
                {
                    int left = parent * 2 + 1;
                    if (left >= heapCount) break;
                    int right = left + 1;
                    int first = right < heapCount && ComesBefore(
                        HeapIndices[right], HeapPriorities[right],
                        HeapIndices[left], HeapPriorities[left])
                        ? right
                        : left;
                    if (!ComesBefore(
                            HeapIndices[first], HeapPriorities[first],
                            HeapIndices[parent], HeapPriorities[parent]))
                    {
                        break;
                    }

                    Swap(parent, first);
                    parent = first;
                }
            }

            private static bool ComesBefore(
                int leftIndex, float leftPriority, int rightIndex, float rightPriority)
            {
                if (leftPriority < rightPriority) return true;
                if (leftPriority > rightPriority) return false;
                return leftIndex < rightIndex;
            }

            private void Swap(int left, int right)
            {
                int index = HeapIndices[left];
                HeapIndices[left] = HeapIndices[right];
                HeapIndices[right] = index;
                float priority = HeapPriorities[left];
                HeapPriorities[left] = HeapPriorities[right];
                HeapPriorities[right] = priority;
            }
        }

        [Unity.Burst.BurstCompile(
            FloatMode = Unity.Burst.FloatMode.Strict,
            FloatPrecision = Unity.Burst.FloatPrecision.High)]
        private struct BuildLakesJob : IJob
        {
            public int MinimumCells;
            public float FillRatio;
            public float BedDeepen;
            public NativeArray<float> Heights;
            [Unity.Collections.ReadOnly] public NativeArray<float> Filled;
            [Unity.Collections.ReadOnly] public NativeArray<int> Neighbors;
            public NativeArray<int> LakeIndexPerCell;
            public NativeArray<HomePlanetLake> Lakes;
            public NativeArray<int> LakeCount;
            public NativeArray<byte> Visited;
            public NativeArray<int> Queue;
            public NativeArray<int> Component;

            public void Execute()
            {
                int cellCount = Heights.Length;
                for (int index = 0; index < cellCount; index++)
                {
                    LakeIndexPerCell[index] = -1;
                }

                for (int start = 0; start < cellCount; start++)
                {
                    if (Visited[start] != 0 || Filled[start] <= Heights[start] + LakeEpsilon)
                    {
                        continue;
                    }

                    float componentFillHeight = Filled[start];
                    float bottom = Heights[start];
                    float spill = Filled[start];
                    Visited[start] = 1;
                    int queueRead = 0;
                    int queueWrite = 0;
                    int componentCount = 0;
                    Queue[queueWrite++] = start;

                    while (queueRead < queueWrite)
                    {
                        int current = Queue[queueRead++];
                        Component[componentCount++] = current;
                        bottom = math.min(bottom, Heights[current]);
                        spill = math.max(spill, Filled[current]);

                        int neighborOffset = current * CubeSphereNeighbors.NeighborCount;
                        for (int k = 0; k < CubeSphereNeighbors.NeighborCount; k++)
                        {
                            int neighbor = Neighbors[neighborOffset + k];
                            if (neighbor == current || Visited[neighbor] != 0) continue;
                            if (Filled[neighbor] <= Heights[neighbor] + LakeEpsilon) continue;
                            if (math.abs(Filled[neighbor] - componentFillHeight) > LakeEpsilon) continue;

                            Visited[neighbor] = 1;
                            Queue[queueWrite++] = neighbor;
                        }
                    }

                    if (componentCount < MinimumCells) continue;

                    int lakeIndex = LakeCount[0];
                    float deepenedBottom = float.MaxValue;
                    float depthRange = math.max(LakeEpsilon, spill - bottom);
                    for (int i = 0; i < componentCount; i++)
                    {
                        int cell = Component[i];
                        float deepenStrength = 1f - (Heights[cell] - bottom) / depthRange;
                        Heights[cell] = math.max(
                            0f, Heights[cell] - BedDeepen * deepenStrength);
                        deepenedBottom = math.min(deepenedBottom, Heights[cell]);
                        LakeIndexPerCell[cell] = lakeIndex;
                    }

                    float waterLevel = deepenedBottom + (spill - deepenedBottom) * FillRatio;
                    Lakes[lakeIndex] = new HomePlanetLake
                    {
                        CellCount = componentCount,
                        BottomHeight = deepenedBottom,
                        SpillHeight = spill,
                        WaterLevel = waterLevel,
                    };
                    LakeCount[0] = lakeIndex + 1;
                }
            }
        }

        /// <summary>侵食の前に低周波ノイズで広い窪地を彫る。</summary>
        public static void CarveDepressions(
            NativeArray<float> heights, int res, bool spherified,
            uint seed, float weight, float frequency)
        {
            if (weight <= 0f) return;

            HomePlanetNoise.BuildSeedOffsets(
                seed ^ 0xA5A5A5A5u, out float3 depressionOffset, out _);
            new CarveDepressionsJob
            {
                Resolution = res,
                Spherified = spherified,
                Weight = weight,
                Frequency = frequency,
                DepressionOffset = depressionOffset,
                Heights = heights,
            }.Schedule(heights.Length, 64).Complete();
        }

        /// <summary>D8 流量累積を計算し、0..1 に正規化して返す。</summary>
        public static float[] ComputeFlowAccumulation(
            NativeArray<float> heights, int res, bool spherified)
        {
            NativeArray<int> neighbors = default;
            NativeArray<int> downstream = default;
            NativeArray<ulong> packedSortKeys = default;
            NativeArray<float> accumulation = default;
            try
            {
                int cellCount = heights.Length;
                neighbors = CubeSphereNeighbors.CreateNativeTable(
                    res, spherified, Allocator.TempJob);
                downstream = new NativeArray<int>(cellCount, Allocator.TempJob);
                packedSortKeys = new NativeArray<ulong>(cellCount, Allocator.TempJob);
                accumulation = new NativeArray<float>(cellCount, Allocator.TempJob);

                new DetermineDownstreamJob
                {
                    Heights = heights,
                    Neighbors = neighbors,
                    Downstream = downstream,
                    PackedSortKeys = packedSortKeys,
                }.Schedule(cellCount, 64).Complete();

                new SortPackedKeysJob
                {
                    PackedSortKeys = packedSortKeys,
                }.Schedule().Complete();

                new AccumulateFlowJob
                {
                    Downstream = downstream,
                    PackedSortKeys = packedSortKeys,
                    Accumulation = accumulation,
                }.Schedule().Complete();

                return accumulation.ToArray();
            }
            finally
            {
                if (accumulation.IsCreated) accumulation.Dispose();
                if (packedSortKeys.IsCreated) packedSortKeys.Dispose();
                if (downstream.IsCreated) downstream.Dispose();
                if (neighbors.IsCreated) neighbors.Dispose();
            }
        }

        /// <summary>流量が閾値を超えたセルの高さを下げて河床を彫る。</summary>
        public static int CarveRivers(
            NativeArray<float> heights, float[] normalizedFlow, float threshold, float carveDepth)
        {
            if (carveDepth <= 0f || threshold <= 0f) return 0;

            NativeArray<float> nativeFlow = default;
            NativeArray<byte> riverFlags = default;
            try
            {
                nativeFlow = new NativeArray<float>(normalizedFlow, Allocator.TempJob);
                riverFlags = new NativeArray<byte>(heights.Length, Allocator.TempJob);
                new CarveRiversJob
                {
                    Threshold = threshold,
                    CarveDepth = carveDepth,
                    NormalizedFlow = nativeFlow,
                    Heights = heights,
                    RiverFlags = riverFlags,
                }.Schedule(heights.Length, 64).Complete();

                int riverCellCount = 0;
                for (int index = 0; index < riverFlags.Length; index++)
                {
                    riverCellCount += riverFlags[index];
                }
                return riverCellCount;
            }
            finally
            {
                if (riverFlags.IsCreated) riverFlags.Dispose();
                if (nativeFlow.IsCreated) nativeFlow.Dispose();
            }
        }

        /// <summary>priority-flood で窪地を埋めた高さを求める。</summary>
        public static float[] FillDepressions(
            NativeArray<float> heights, int res, bool spherified)
        {
            NativeArray<int> neighbors = default;
            NativeArray<float> filled = default;
            NativeArray<byte> visited = default;
            NativeArray<int> heapIndices = default;
            NativeArray<float> heapPriorities = default;
            try
            {
                int cellCount = heights.Length;
                neighbors = CubeSphereNeighbors.CreateNativeTable(
                    res, spherified, Allocator.TempJob);
                filled = new NativeArray<float>(cellCount, Allocator.TempJob);
                visited = new NativeArray<byte>(
                    cellCount, Allocator.TempJob, NativeArrayOptions.ClearMemory);
                heapIndices = new NativeArray<int>(cellCount, Allocator.TempJob);
                heapPriorities = new NativeArray<float>(cellCount, Allocator.TempJob);

                new FillDepressionsJob
                {
                    Heights = heights,
                    Neighbors = neighbors,
                    Filled = filled,
                    Visited = visited,
                    HeapIndices = heapIndices,
                    HeapPriorities = heapPriorities,
                }.Schedule().Complete();

                return filled.ToArray();
            }
            finally
            {
                if (heapPriorities.IsCreated) heapPriorities.Dispose();
                if (heapIndices.IsCreated) heapIndices.Dispose();
                if (visited.IsCreated) visited.Dispose();
                if (filled.IsCreated) filled.Dispose();
                if (neighbors.IsCreated) neighbors.Dispose();
            }
        }

        /// <summary>窪地の連結成分を湖としてまとめ、湖ごとの平らな水位を計算する。</summary>
        public static HomePlanetWaterResult BuildLakes(
            NativeArray<float> heights, float[] filled, float[] normalizedFlow,
            int res, bool spherified, int minCellCount, float fillRatio, float bedDeepen,
            int riverCellCount)
        {
            NativeArray<int> neighbors = default;
            NativeArray<float> nativeFilled = default;
            NativeArray<int> lakeIndexPerCell = default;
            NativeArray<HomePlanetLake> nativeLakes = default;
            NativeArray<int> lakeCount = default;
            NativeArray<byte> visited = default;
            NativeArray<int> queue = default;
            NativeArray<int> component = default;
            try
            {
                int cellCount = heights.Length;
                neighbors = CubeSphereNeighbors.CreateNativeTable(
                    res, spherified, Allocator.TempJob);
                nativeFilled = new NativeArray<float>(filled, Allocator.TempJob);
                lakeIndexPerCell = new NativeArray<int>(cellCount, Allocator.TempJob);
                nativeLakes = new NativeArray<HomePlanetLake>(cellCount, Allocator.TempJob);
                lakeCount = new NativeArray<int>(
                    1, Allocator.TempJob, NativeArrayOptions.ClearMemory);
                visited = new NativeArray<byte>(
                    cellCount, Allocator.TempJob, NativeArrayOptions.ClearMemory);
                queue = new NativeArray<int>(cellCount, Allocator.TempJob);
                component = new NativeArray<int>(cellCount, Allocator.TempJob);

                new BuildLakesJob
                {
                    MinimumCells = math.max(1, minCellCount),
                    FillRatio = math.saturate(fillRatio),
                    BedDeepen = bedDeepen,
                    Heights = heights,
                    Filled = nativeFilled,
                    Neighbors = neighbors,
                    LakeIndexPerCell = lakeIndexPerCell,
                    Lakes = nativeLakes,
                    LakeCount = lakeCount,
                    Visited = visited,
                    Queue = queue,
                    Component = component,
                }.Schedule().Complete();

                int resultLakeCount = lakeCount[0];
                List<HomePlanetLake> lakes = new List<HomePlanetLake>(resultLakeCount);
                for (int index = 0; index < resultLakeCount; index++)
                {
                    lakes.Add(nativeLakes[index]);
                }

                return new HomePlanetWaterResult
                {
                    NormalizedFlow = normalizedFlow,
                    LakeIndexPerCell = lakeIndexPerCell.ToArray(),
                    Lakes = lakes,
                    RiverCellCount = riverCellCount,
                };
            }
            finally
            {
                if (component.IsCreated) component.Dispose();
                if (queue.IsCreated) queue.Dispose();
                if (visited.IsCreated) visited.Dispose();
                if (lakeCount.IsCreated) lakeCount.Dispose();
                if (nativeLakes.IsCreated) nativeLakes.Dispose();
                if (lakeIndexPerCell.IsCreated) lakeIndexPerCell.Dispose();
                if (nativeFilled.IsCreated) nativeFilled.Dispose();
                if (neighbors.IsCreated) neighbors.Dispose();
            }
        }
    }
}
