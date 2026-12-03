using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>雨粒法による水力侵食。面内の雨粒は逐次処理する。</summary>
    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public struct HydraulicErosionJob : IJobParallelFor
    {
        public int Resolution;
        public int DropletCount;
        public int Lifetime;
        public int BrushRadius;
        public float Inertia;
        public float SedimentCapacityFactor;
        public float MinSedimentCapacity;
        public float ErodeSpeed;
        public float DepositSpeed;
        public float EvaporateSpeed;
        public float Gravity;
        public float InitialWaterVolume;
        public float InitialSpeed;
        public uint RoundSeed;

        [Unity.Collections.ReadOnly] public NativeArray<int2> BrushOffsets;
        [Unity.Collections.ReadOnly] public NativeArray<float> BrushWeights;
        [NativeDisableParallelForRestriction] public NativeArray<float> Heights;

        public void Execute(int face)
        {
            int res = Resolution;
            int faceOffset = face * res * res;
            uint s = RoundSeed * 747796405u + (uint)face * 2891336453u + 0x9E3779B9u;
            if (s == 0u) s = 0x9E3779B9u;
            Random rng = new Random(s);

            for (int i = 0; i < DropletCount; i++)
            {
                float posX = rng.NextFloat(0f, res - 1.001f);
                float posY = rng.NextFloat(0f, res - 1.001f);
                float dirX = 0f, dirY = 0f;
                float speed = InitialSpeed;
                float water = InitialWaterVolume;
                float sediment = 0f;

                for (int life = 0; life < Lifetime; life++)
                {
                    int nodeX = (int)posX;
                    int nodeY = (int)posY;
                    float cellX = posX - nodeX;
                    float cellY = posY - nodeY;
                    SampleHeightAndGradient(faceOffset, res, posX, posY,
                        out float height, out float gradX, out float gradY);

                    dirX = dirX * Inertia - gradX * (1f - Inertia);
                    dirY = dirY * Inertia - gradY * (1f - Inertia);
                    float len = math.sqrt(dirX * dirX + dirY * dirY);
                    if (len <= 1e-6f) break;
                    dirX /= len;
                    dirY /= len;
                    posX += dirX;
                    posY += dirY;
                    if (posX < 0f || posX >= res - 1f || posY < 0f || posY >= res - 1f) break;

                    SampleHeightAndGradient(faceOffset, res, posX, posY,
                        out float newHeight, out _, out _);
                    float deltaHeight = newHeight - height;
                    float capacity = math.max(
                        -deltaHeight * speed * water * SedimentCapacityFactor,
                        MinSedimentCapacity);

                    if (sediment > capacity || deltaHeight > 0f)
                    {
                        float amount = deltaHeight > 0f
                            ? math.min(deltaHeight, sediment)
                            : (sediment - capacity) * DepositSpeed;
                        sediment -= amount;
                        DepositBilinear(faceOffset, res, nodeX, nodeY, cellX, cellY, amount);
                    }
                    else
                    {
                        float amount = math.min((capacity - sediment) * ErodeSpeed, -deltaHeight);
                        sediment += ErodeWithBrush(faceOffset, res, nodeX, nodeY, amount);
                    }

                    speed = math.sqrt(math.max(0f, speed * speed + deltaHeight * Gravity));
                    water *= 1f - EvaporateSpeed;
                    if (water <= 1e-5f) break;
                }
            }
        }

        private void SampleHeightAndGradient(int faceOffset, int res, float posX, float posY,
            out float height, out float gradX, out float gradY)
        {
            int x = math.clamp((int)posX, 0, res - 2);
            int y = math.clamp((int)posY, 0, res - 2);
            float u = posX - x;
            float v = posY - y;
            float h00 = Heights[faceOffset + y * res + x];
            float h10 = Heights[faceOffset + y * res + x + 1];
            float h01 = Heights[faceOffset + (y + 1) * res + x];
            float h11 = Heights[faceOffset + (y + 1) * res + x + 1];
            gradX = (h10 - h00) * (1f - v) + (h11 - h01) * v;
            gradY = (h01 - h00) * (1f - u) + (h11 - h10) * u;
            height = h00 * (1f - u) * (1f - v) + h10 * u * (1f - v)
                + h01 * (1f - u) * v + h11 * u * v;
        }

        private void DepositBilinear(int faceOffset, int res, int nodeX, int nodeY,
            float cellX, float cellY, float amount)
        {
            if (amount <= 0f) return;
            int x = math.clamp(nodeX, 0, res - 2);
            int y = math.clamp(nodeY, 0, res - 2);
            int i00 = faceOffset + y * res + x;
            Heights[i00] += amount * (1f - cellX) * (1f - cellY);
            Heights[i00 + 1] += amount * cellX * (1f - cellY);
            Heights[i00 + res] += amount * (1f - cellX) * cellY;
            Heights[i00 + res + 1] += amount * cellX * cellY;
        }

        private float ErodeWithBrush(int faceOffset, int res, int nodeX, int nodeY, float amount)
        {
            if (amount <= 0f) return 0f;
            float weightSum = 0f;
            for (int b = 0; b < BrushOffsets.Length; b++)
            {
                int bx = nodeX + BrushOffsets[b].x;
                int by = nodeY + BrushOffsets[b].y;
                if (bx < 0 || bx >= res || by < 0 || by >= res) continue;
                weightSum += BrushWeights[b];
            }
            if (weightSum <= 1e-6f) return 0f;

            float removed = 0f;
            for (int b = 0; b < BrushOffsets.Length; b++)
            {
                int bx = nodeX + BrushOffsets[b].x;
                int by = nodeY + BrushOffsets[b].y;
                if (bx < 0 || bx >= res || by < 0 || by >= res) continue;
                int idx = faceOffset + by * res + bx;
                float delta = math.min(Heights[idx], amount * (BrushWeights[b] / weightSum));
                Heights[idx] -= delta;
                removed += delta;
            }
            return removed;
        }
    }
}
