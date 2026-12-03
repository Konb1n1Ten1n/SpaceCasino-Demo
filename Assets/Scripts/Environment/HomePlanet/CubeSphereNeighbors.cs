using Unity.Mathematics;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>
    /// キューブスフィアのセルに対する 8 近傍テーブル。面の継ぎ目を自動的にまたぐ。
    /// 解像度と球面補正フラグが同じなら結果は常に同一なので、静的にキャッシュして使い回す。
    /// </summary>
    public static class CubeSphereNeighbors
    {
        /// <summary>1セルあたりの近傍数（8近傍）。</summary>
        public const int NeighborCount = 8;

        private static int _cachedResolution = -1;
        private static bool _cachedSpherified;
        private static int[] _cachedTable;

        /// <summary>
        /// 近傍テーブルを取得する。長さは 6 * res * res * 8。
        /// table[cellIndex * 8 + k] が k 番目の近傍のグローバル添字。
        /// 自分自身を指す場合は近傍なしとして扱う。
        /// </summary>
        public static int[] GetTable(int res, bool spherified)
        {
            if (_cachedTable != null && _cachedResolution == res && _cachedSpherified == spherified)
            {
                return _cachedTable;
            }

            int cellsPerFace = res * res;
            int cellCount = CubeSphereGrid.FaceCount * cellsPerFace;
            int[] table = new int[cellCount * NeighborCount];

            // 8近傍のオフセット。順序は決定性のため固定する。
            int2[] offsets =
            {
                new int2(-1, -1), new int2(0, -1), new int2(1, -1),
                new int2(-1,  0),                  new int2(1,  0),
                new int2(-1,  1), new int2(0,  1), new int2(1,  1),
            };

            for (int face = 0; face < CubeSphereGrid.FaceCount; face++)
            {
                for (int y = 0; y < res; y++)
                {
                    for (int x = 0; x < res; x++)
                    {
                        int cell = face * cellsPerFace + y * res + x;
                        for (int k = 0; k < NeighborCount; k++)
                        {
                            int nx = x + offsets[k].x;
                            int ny = y + offsets[k].y;

                            if (nx >= 0 && nx < res && ny >= 0 && ny < res)
                            {
                                table[cell * NeighborCount + k] = face * cellsPerFace + ny * res + nx;
                                continue;
                            }

                            float2 uv = CubeSphereGrid.GridToUv(nx, ny, res);
                            float3 dir = CubeSphereGrid.UvToDirection(face, uv.x, uv.y, spherified);
                            CubeSphereGrid.DirectionToFaceUv(
                                dir, spherified, out int otherFace, out float otherU, out float otherV);
                            float2 otherGrid = CubeSphereGrid.UvToGrid(otherU, otherV, res);
                            int otherX = math.clamp((int)math.round(otherGrid.x), 0, res - 1);
                            int otherY = math.clamp((int)math.round(otherGrid.y), 0, res - 1);
                            table[cell * NeighborCount + k] =
                                otherFace * cellsPerFace + otherY * res + otherX;
                        }
                    }
                }
            }

            _cachedResolution = res;
            _cachedSpherified = spherified;
            _cachedTable = table;
            return table;
        }

        /// <summary>
        /// Burst Job へ渡すための NativeArray 版。中身は GetTable と同一。
        /// 呼び出し側が Dispose する責任を持つ（Allocator.TempJob を想定）。
        /// </summary>
        public static Unity.Collections.NativeArray<int> CreateNativeTable(
            int res, bool spherified, Unity.Collections.Allocator allocator)
        {
            int[] managed = GetTable(res, spherified);
            return new Unity.Collections.NativeArray<int>(managed, allocator);
        }
    }
}
