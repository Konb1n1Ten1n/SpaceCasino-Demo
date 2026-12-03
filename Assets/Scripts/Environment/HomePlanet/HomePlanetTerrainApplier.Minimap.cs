using Unity.Mathematics;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    public sealed partial class HomePlanetTerrainApplier
    {
        /// <summary>生成し直し・整地・水位変更を区別する読み取り専用の水域世代。</summary>
        public (int Mesh, int Revision, float Fill) MinimapWaterVersion =>
            (_generatedTerrainMesh != null ? _generatedTerrainMesh.GetInstanceID() : 0,
                TerrainRevision, _appliedLakeFillRatio);

        public bool IsMinimapWaterReady => IsApplied && IsGrowthVisualSettled &&
            !IsTerrainEditingBusy && _terrainResult != null && _profile != null &&
            _terrainResult.TerrainVertexRadii != null && !float.IsNaN(_appliedLakeFillRatio);

        /// <summary>最大水位ではなく現在の湖と地形から水域を読む。生成途中は false。</summary>
        public bool TrySampleCurrentWater(Vector3 worldDirection, out bool water)
        {
            water = false;
            if (!IsMinimapWaterReady || worldDirection.sqrMagnitude < 1e-8f) return false;
            var result = _terrainResult;
            if (result.Water?.LakeIndexPerCell == null || result.Water.Lakes == null) return true;

            CubeSphereGrid.DirectionToFaceUv(ToLocalDirection(worldDirection), _profile.UseSpherifiedCube,
                out int face, out float u, out float v);
            int resolution = Mathf.RoundToInt(Mathf.Sqrt(result.Water.LakeIndexPerCell.Length / 6f));
            if (resolution < 2) return false;
            float2 cell = CubeSphereGrid.UvToGrid(u, v, resolution);
            int x = Mathf.Clamp(Mathf.RoundToInt(cell.x), 0, resolution - 1);
            int y = Mathf.Clamp(Mathf.RoundToInt(cell.y), 0, resolution - 1);
            int lakeIndex = result.Water.LakeIndexPerCell[face * resolution * resolution + y * resolution + x];
            if (lakeIndex < 0 || lakeIndex >= result.Water.Lakes.Count) return true;

            // 水面メッシュ生成と同じ格子・補間・岸のバイアスで判定する。
            int meshResolution = Mathf.RoundToInt(Mathf.Sqrt(result.TerrainVertexRadii.Length / 6f));
            if (meshResolution < 2) return false;
            float2 grid = CubeSphereGrid.UvToGrid(u, v, meshResolution);
            int x0 = Mathf.Clamp(Mathf.FloorToInt(grid.x), 0, meshResolution - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(grid.y), 0, meshResolution - 1);
            int x1 = Mathf.Min(x0 + 1, meshResolution - 1), y1 = Mathf.Min(y0 + 1, meshResolution - 1);
            int offset = face * meshResolution * meshResolution;
            float tx = Mathf.Clamp01(grid.x - x0), ty = Mathf.Clamp01(grid.y - y0);
            float[] radii = result.TerrainVertexRadii;
            float radius = Mathf.Lerp(
                Mathf.Lerp(radii[offset + y0 * meshResolution + x0], radii[offset + y0 * meshResolution + x1], tx),
                Mathf.Lerp(radii[offset + y1 * meshResolution + x0], radii[offset + y1 * meshResolution + x1], tx), ty);
            var lake = result.Water.Lakes[lakeIndex];
            float level = Mathf.Lerp(lake.BottomHeight, lake.SpillHeight, Mathf.Clamp01(_appliedLakeFillRatio));
            // 岸の隙間を隠す余白は地中まで伸びるため、実際に見える水面の高さでも切る。
            float visibleOffset = Mathf.Min(_profile.ShorelineBias, _profile.WaterSurfaceOffset);
            water = radius < _profile.BaseRadius + level * _profile.ElevationScale + visibleOffset;
            return true;
        }
    }
}
