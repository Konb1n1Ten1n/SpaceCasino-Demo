using Unity.Mathematics;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>
    /// 面境界セルと、その裏で隣接する別の面のセルとの対応表。
    /// 解像度と球面補正フラグが同じなら常に同じ結果になるため静的にキャッシュする。
    /// SyncFaceBorders が侵食ラウンドごとに DirectionToFaceUv を呼び直していたのを置き換える。
    /// </summary>
    public static class CubeSphereSeamPairs
    {
        private static int _cachedResolution = -1;
        private static bool _cachedSpherified;
        private static int[] _cachedSelf;
        private static int[] _cachedOther;

        /// <summary>
        /// 境界セルの対応表を取得する。self[i] と other[i] が同期すべきセルのグローバル添字の組。
        /// 走査順は face 昇順 → edge 昇順 → cell 昇順で固定する（決定性のため）。
        /// </summary>
        public static void GetPairs(int res, bool spherified, out int[] self, out int[] other)
        {
            if (_cachedSelf != null && _cachedResolution == res && _cachedSpherified == spherified)
            {
                self = _cachedSelf;
                other = _cachedOther;
                return;
            }

            int cellsPerFace = res * res;
            int pairCount = CubeSphereGrid.FaceCount * 4 * res;
            int[] selfTable = new int[pairCount];
            int[] otherTable = new int[pairCount];
            int write = 0;

            // この走査順・オフセット量は既存の SyncFaceBorders と完全に同一でなければならない。
            // 変えると同期対象がずれて地形が変わる。
            for (int face = 0; face < CubeSphereGrid.FaceCount; face++)
            {
                for (int edge = 0; edge < 4; edge++)
                {
                    for (int cell = 0; cell < res; cell++)
                    {
                        int x = edge == 0 ? 0 : edge == 1 ? res - 1 : cell;
                        int y = edge == 2 ? 0 : edge == 3 ? res - 1 : cell;
                        float2 uv = CubeSphereGrid.GridToUv(x, y, res);
                        float outwardU = uv.x;
                        float outwardV = uv.y;
                        if (edge == 0) outwardU -= 1e-3f;
                        else if (edge == 1) outwardU += 1e-3f;
                        else if (edge == 2) outwardV -= 1e-3f;
                        else outwardV += 1e-3f;

                        float3 outward = CubeSphereGrid.UvToDirection(
                            face, outwardU, outwardV, spherified);
                        CubeSphereGrid.DirectionToFaceUv(
                            outward, spherified, out int otherFace, out float otherU, out float otherV);
                        float2 otherGrid = CubeSphereGrid.UvToGrid(otherU, otherV, res);
                        int otherX = math.clamp((int)math.round(otherGrid.x), 0, res - 1);
                        int otherY = math.clamp((int)math.round(otherGrid.y), 0, res - 1);

                        selfTable[write] = face * cellsPerFace + y * res + x;
                        otherTable[write] = otherFace * cellsPerFace + otherY * res + otherX;
                        write++;
                    }
                }
            }

            _cachedResolution = res;
            _cachedSpherified = spherified;
            _cachedSelf = selfTable;
            _cachedOther = otherTable;
            self = selfTable;
            other = otherTable;
        }
    }
}
