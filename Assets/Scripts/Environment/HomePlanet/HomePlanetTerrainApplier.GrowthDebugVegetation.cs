using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    public sealed partial class HomePlanetTerrainApplier
    {
        partial void RefreshDebugVegetation(HomePlanetGrowthState state);
        partial void RefreshDebugGrassVisibility();
        partial void ClearDebugVegetation();

        sealed class DebugGrassDisplay
        {
            public PlacedObjectMarker Marker;
            public BuildObjectBrgRenderer Brg;
            public bool WasManaged;
            public Renderer[] Renderers;
            public bool[] ForceRenderingOff;
        }

        readonly Dictionary<GameObject, DebugGrassDisplay> _debugHiddenGrass =
            new Dictionary<GameObject, DebugGrassDisplay>();
        EnvScatterRenderer _debugVegetationRenderer;
        EnvScatterFieldSO _debugVegetationField;
        int _debugVegetationCount = -1;
        int _debugVegetationTerrainRevision = -1;

        /// <summary>保存・配置登録を持たない描画だけを、指定段階の植生へ差し替える。</summary>
        partial void RefreshDebugVegetation(HomePlanetGrowthState state)
        {
            if (!state.IsDebugOverride)
            {
                ClearDebugVegetation();
                return;
            }

            RefreshDebugGrassVisibility();
            int count = Mathf.RoundToInt(_profile.VegetationInstanceCount * state.VegetationMultiplier);
            if (_debugVegetationRenderer != null && _debugVegetationCount == count &&
                _debugVegetationTerrainRevision == TerrainRevision) return;

            HomePlanetTerrainProfileSO profile = Instantiate(_profile);
            profile.hideFlags = HideFlags.DontSave;
            profile.SetRuntimeVegetationInstanceCount(count);
            List<EnvScatterFieldSO.Group> groups;
            try
            {
                var materials = new Material[_grassMeshes.Length][];
                for (int i = 0; i < materials.Length; i++) materials[i] = _grassMaterials;
                groups = HomePlanetVegetationScatter.Build(_terrainSeed, _terrainResult.Mesh,
                    _terrainResult.MaxSubmergedVertices, profile, _grassMeshes, materials, transform.position);
            }
            finally { Destroy(profile); }

            if (_debugVegetationField == null)
            {
                _debugVegetationField = ScriptableObject.CreateInstance<EnvScatterFieldSO>();
                _debugVegetationField.hideFlags = HideFlags.DontSave;
            }
            _debugVegetationField.RuntimeSetContent(transform.position,
                _profile.BaseRadius + _profile.ElevationScale + 10f, groups);

            if (_debugVegetationRenderer == null)
            {
                var root = new GameObject("DebugGrowthVegetation");
                root.hideFlags = HideFlags.DontSave;
                root.transform.SetParent(transform, false);
                _debugVegetationRenderer = root.AddComponent<EnvScatterRenderer>();
                _debugVegetationRenderer.enabled = false;
                VegetationFieldInfo.SetValue(_debugVegetationRenderer, _debugVegetationField);
                _debugVegetationRenderer.enabled = true;
            }
            else _debugVegetationRenderer.Rebuild();
            _debugVegetationCount = count;
            _debugVegetationTerrainRevision = TerrainRevision;
        }

        partial void RefreshDebugGrassVisibility()
        {
            if (!_hasAppliedGrowthState || !_appliedGrowthState.IsDebugOverride) return;
            TryGetComponent<BuildObjectBrgRenderer>(out var brg);
            foreach (var marker in GetComponentsInChildren<PlacedObjectMarker>(true))
            {
                if (marker.DataIndex != GrassBuildObjectDataIndex) continue;
                var obj = marker.gameObject;
                if (!_debugHiddenGrass.TryGetValue(obj, out var display))
                {
                    var renderers = obj.GetComponentsInChildren<Renderer>(true);
                    display = new DebugGrassDisplay
                    {
                        Marker = marker,
                        Brg = brg,
                        Renderers = renderers,
                        ForceRenderingOff = new bool[renderers.Length]
                    };
                    for (int i = 0; i < renderers.Length; i++)
                        display.ForceRenderingOff[i] = renderers[i].forceRenderingOff;
                    _debugHiddenGrass.Add(obj, display);
                }
                // 配置イベントの直後にBRGへ登録される草も、次の通常更新で描画管理から外す。
                if (display.Brg != null && display.Brg.IsManaged(obj))
                {
                    display.WasManaged = true;
                    display.Brg.Remove(obj);
                }
                foreach (var renderer in display.Renderers)
                    if (renderer != null) renderer.forceRenderingOff = true;
            }
        }

        partial void ClearDebugVegetation()
        {
            if (_debugVegetationRenderer != null)
            {
                _debugVegetationRenderer.enabled = false;
                Destroy(_debugVegetationRenderer.gameObject);
            }
            if (_debugVegetationField != null) Destroy(_debugVegetationField);
            _debugVegetationRenderer = null;
            _debugVegetationField = null;
            _debugVegetationCount = -1;
            _debugVegetationTerrainRevision = -1;

            foreach (var display in _debugHiddenGrass.Values)
            {
                if (display.Marker == null) continue;
                for (int i = 0; i < display.Renderers.Length; i++)
                    if (display.Renderers[i] != null)
                        display.Renderers[i].forceRenderingOff = display.ForceRenderingOff[i];
                if (display.WasManaged && display.Brg != null)
                    display.Brg.Add(display.Marker.gameObject, display.Marker.DataIndex);
            }
            _debugHiddenGrass.Clear();
        }
    }
}
