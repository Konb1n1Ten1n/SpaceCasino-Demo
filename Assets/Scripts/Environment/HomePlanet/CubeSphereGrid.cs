using Unity.Burst;
using Unity.Mathematics;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>
    /// キューブスフィア（立方体を膨らませた球）の座標変換ユーティリティ。
    /// 面インデックスは 0:+X, 1:-X, 2:+Y, 3:-Y, 4:+Z, 5:-Z の順に固定する。
    /// </summary>
    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public static class CubeSphereGrid
    {
        public const int FaceCount = 6;

        public static void GetFaceAxes(int face, out float3 normal, out float3 axisU, out float3 axisV)
        {
            switch (face)
            {
                case 0: normal = new float3(1, 0, 0); axisU = new float3(0, 0, -1); axisV = new float3(0, 1, 0); break;
                case 1: normal = new float3(-1, 0, 0); axisU = new float3(0, 0, 1); axisV = new float3(0, 1, 0); break;
                case 2: normal = new float3(0, 1, 0); axisU = new float3(1, 0, 0); axisV = new float3(0, 0, -1); break;
                case 3: normal = new float3(0, -1, 0); axisU = new float3(1, 0, 0); axisV = new float3(0, 0, 1); break;
                case 4: normal = new float3(0, 0, 1); axisU = new float3(1, 0, 0); axisV = new float3(0, 1, 0); break;
                default: normal = new float3(0, 0, -1); axisU = new float3(-1, 0, 0); axisV = new float3(0, 1, 0); break;
            }
        }

        public static float3 UvToDirection(int face, float u, float v, bool spherified)
        {
            GetFaceAxes(face, out float3 n, out float3 au, out float3 av);
            float3 p = n + au * u + av * v;
            if (!spherified) return math.normalize(p);

            float x = p.x, y = p.y, z = p.z;
            float x2 = x * x, y2 = y * y, z2 = z * z;
            float3 s = new float3(
                x * math.sqrt(math.max(0f, 1f - y2 * 0.5f - z2 * 0.5f + y2 * z2 / 3f)),
                y * math.sqrt(math.max(0f, 1f - z2 * 0.5f - x2 * 0.5f + z2 * x2 / 3f)),
                z * math.sqrt(math.max(0f, 1f - x2 * 0.5f - y2 * 0.5f + x2 * y2 / 3f)));
            return math.normalize(s);
        }

        public static void DirectionToFaceUv(float3 dir, bool spherified, out int face, out float u, out float v)
        {
            float3 d = math.normalize(dir);
            float ax = math.abs(d.x), ay = math.abs(d.y), az = math.abs(d.z);
            if (ax >= ay && ax >= az) face = d.x >= 0f ? 0 : 1;
            else if (ay >= az) face = d.y >= 0f ? 2 : 3;
            else face = d.z >= 0f ? 4 : 5;

            GetFaceAxes(face, out float3 n, out float3 au, out float3 av);
            float denom = math.dot(d, n);
            float3 onCube = d / math.max(1e-6f, denom);
            u = math.dot(onCube, au);
            v = math.dot(onCube, av);
            if (!spherified) return;

            for (int i = 0; i < 4; i++)
            {
                float3 approx = UvToDirection(face, u, v, true);
                float3 err = approx - d;
                const float h = 1e-3f;
                float3 du = (UvToDirection(face, u + h, v, true) - approx) / h;
                float3 dv = (UvToDirection(face, u, v + h, true) - approx) / h;
                float duu = math.dot(du, du), dvv = math.dot(dv, dv);
                if (duu > 1e-12f) u -= math.dot(err, du) / duu;
                if (dvv > 1e-12f) v -= math.dot(err, dv) / dvv;
                u = math.clamp(u, -1f, 1f);
                v = math.clamp(v, -1f, 1f);
            }
        }

        public static float2 UvToGrid(float u, float v, int res)
        {
            float half = (res - 1) * 0.5f;
            return new float2((u + 1f) * half, (v + 1f) * half);
        }

        public static float2 GridToUv(float gx, float gy, int res)
        {
            float half = (res - 1) * 0.5f;
            return new float2(gx / half - 1f, gy / half - 1f);
        }
    }
}
