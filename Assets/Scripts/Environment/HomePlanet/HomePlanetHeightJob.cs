using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>キューブスフィア6面のハイトマップをノイズで埋める Job。</summary>
    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public struct HomePlanetHeightJob : IJobParallelFor
    {
        public int Resolution;
        public bool Spherified;
        public HomePlanetNoiseParams Noise;
        [WriteOnly] public NativeArray<float> Heights;

        public void Execute(int index)
        {
            int cellsPerFace = Resolution * Resolution;
            int face = index / cellsPerFace;
            int rem = index - face * cellsPerFace;
            int y = rem / Resolution;
            int x = rem - y * Resolution;
            float2 uv = CubeSphereGrid.GridToUv(x, y, Resolution);
            float3 dir = CubeSphereGrid.UvToDirection(face, uv.x, uv.y, Spherified);
            Heights[index] = HomePlanetNoise.SampleHeight(dir, Noise);
        }
    }
}
