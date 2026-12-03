using Unity.Burst;
using Unity.Mathematics;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    public struct HomePlanetNoiseParams
    {
        public float3 SeedOffset;
        public float3 WarpSeedOffset;
        public float BaseFrequency;
        public int BaseOctaves;
        public float BaseLacunarity;
        public float BaseGain;
        public float RidgeWeight;
        public float RidgeFrequency;
        public int RidgeOctaves;
        public float WarpAmount;
        public float WarpFrequency;
        public float HeightPower;
    }

    /// <summary>ホーム惑星の高さ場を決定論的に評価するノイズ群。</summary>
    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public static class HomePlanetNoise
    {
        public static float Fbm(float3 p, int octaves, float lacunarity, float gain)
        {
            float sum = 0f;
            float amp = 1f;
            float norm = 0f;
            float3 q = p;
            for (int i = 0; i < octaves; i++)
            {
                sum += noise.snoise(q) * amp;
                norm += amp;
                q *= lacunarity;
                amp *= gain;
            }
            return norm > 0f ? sum / norm : 0f;
        }

        public static float Ridged(float3 p, int octaves, float lacunarity, float gain)
        {
            float sum = 0f;
            float amp = 1f;
            float norm = 0f;
            float3 q = p;
            for (int i = 0; i < octaves; i++)
            {
                float n = 1f - math.abs(noise.snoise(q));
                n *= n;
                sum += n * amp;
                norm += amp;
                q *= lacunarity;
                amp *= gain;
            }
            return norm > 0f ? sum / norm : 0f;
        }

        public static float SampleHeight(float3 dir, in HomePlanetNoiseParams np)
        {
            float3 wp = dir * np.WarpFrequency + np.WarpSeedOffset;
            float3 warp = new float3(
                noise.snoise(wp),
                noise.snoise(wp + new float3(31.7f, 11.3f, 47.1f)),
                noise.snoise(wp + new float3(-17.9f, 63.2f, 5.5f)));
            float3 p = dir + warp * np.WarpAmount;
            float baseN = Fbm(p * np.BaseFrequency + np.SeedOffset,
                np.BaseOctaves, np.BaseLacunarity, np.BaseGain);
            float baseH = baseN * 0.5f + 0.5f;
            float ridgeH = Ridged(p * np.RidgeFrequency + np.SeedOffset,
                np.RidgeOctaves, np.BaseLacunarity, np.BaseGain);
            float h = math.lerp(baseH, baseH * ridgeH, np.RidgeWeight);
            return math.pow(math.saturate(h), np.HeightPower);
        }

        public static void BuildSeedOffsets(uint seed, out float3 baseOffset, out float3 warpOffset)
        {
            Random rng = new Random(seed == 0u ? 0x9E3779B9u : seed);
            baseOffset = rng.NextFloat3(-512f, 512f);
            warpOffset = rng.NextFloat3(-512f, 512f);
        }
    }
}
