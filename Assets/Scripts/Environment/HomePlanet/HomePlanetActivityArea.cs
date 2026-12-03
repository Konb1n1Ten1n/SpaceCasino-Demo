using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    [DisallowMultipleComponent]
    public sealed class HomePlanetActivityArea : MonoBehaviour
    {
        [SerializeField] HomePlanetActivityProfile _profile;
        PlanetCtrl _planet;
        HomePlanetTerrainApplier _terrain;
        Vector3 _localCenter;
        bool _hasCenter;
        readonly List<PlacementJudgeWorldBox> _boxes = new();
        readonly Vector3[] _corners = new Vector3[8];
        public event Action Changed;
        public int Revision { get; private set; }
        public HomePlanetActivityProfile Profile => _profile;
        public bool IsReady => TryResolveCenter() && _terrain != null && _terrain.CurrentGrowthStage >= 0 && _planet.PlanetRadius > 0f;
        public int Stage
        {
            get
            {
                int stage = Mathf.Max(0, _terrain.CurrentGrowthStage);
                stage = DemoBuild.ClampGrowthStageIndex(stage);
                return stage;
            }
        }
        public HomePlanetActivityBounds Bounds => new(transform.position,
            transform.TransformDirection(TryResolveCenter() ? _localCenter : Vector3.up), _planet.PlanetRadius,
            _hasCenter ? _profile.GetDistance(Stage) : 0f);

        public static HomePlanetActivityArea ForPlanet(PlanetCtrl planet)
        {
            if (planet == null || !planet.TryGetComponent<HomePlanetTerrainApplier>(out _)) return null;
            if (!planet.TryGetComponent<HomePlanetActivityArea>(out var area))
                area = planet.gameObject.AddComponent<HomePlanetActivityArea>();
            return area;
        }

        void Awake()
        {
            TryGetComponent(out _planet);
            TryGetComponent(out _terrain);
            TryResolveCenter();
            if (_profile == null) _profile = Resources.Load<HomePlanetActivityProfile>("HomePlanetActivityProfile");
            if (_profile == null) _profile = ScriptableObject.CreateInstance<HomePlanetActivityProfile>();
        }
        void OnEnable() { if (_terrain != null) _terrain.OnGrowthStageChanged += OnStageChanged; }
        void OnDisable() { if (_terrain != null) _terrain.OnGrowthStageChanged -= OnStageChanged; }
        void OnStageChanged(int stage, int previous) { Revision++; Changed?.Invoke(); }

        bool TryResolveCenter()
        {
            if (_hasCenter) return true;
            var start = StartSceneManager.Instance;
            if (start == null || start.InitialPlanetPlayerPos.sqrMagnitude < 0.000001f) return false;
            _localCenter = transform.InverseTransformDirection(start.InitialPlanetPlayerPos.normalized);
            _hasCenter = true;
            return true;
        }

        public float WarningIntensity(Vector3 position)
        {
            if (!IsReady || Bounds.IsUnlimited) return 0f;
            float t = Mathf.Clamp01(1f - Bounds.DistanceToBoundary(position) / Mathf.Max(0.01f, _profile.WarningWidth));
            return t * t * (3f - 2f * t);
        }

        public bool CanPlace(GameObject candidate) => candidate != null && CanPlace(candidate, candidate.transform.position, candidate.transform.rotation);

        public bool CanPlace(GameObject candidate, Vector3 position, Quaternion rotation)
        {
            if (!IsReady || candidate == null) return false;
            var bounds = Bounds;
            if (bounds.IsUnlimited) return true;
            if (!bounds.Contains(position)) return false;
            _boxes.Clear();
            if (candidate.TryGetComponent<BuildObjectCtrl>(out var ctrl))
            {
                ctrl.GetPlacementJudgeWorldBoxes(_boxes);
                // 草とデカールも活動範囲は免除しない。
                if (_boxes.Count == 0) ctrl.GetSelectionWorldBoxes(_boxes);
            }
            Quaternion delta = rotation * Quaternion.Inverse(candidate.transform.rotation);
            Vector3 normal = (position - bounds.Origin).normalized;
            foreach (var box in _boxes)
            {
                for (int i = 0; i < 8; i++)
                {
                    Vector3 offset = new((i & 1) == 0 ? -box.HalfExtents.x : box.HalfExtents.x,
                        (i & 2) == 0 ? -box.HalfExtents.y : box.HalfExtents.y,
                        (i & 4) == 0 ? -box.HalfExtents.z : box.HalfExtents.z);
                    Vector3 world = position + delta * (box.Center + box.Rotation * offset - candidate.transform.position);
                    _corners[i] = position + Vector3.ProjectOnPlane(world - position, normal);
                    if (!bounds.Contains(_corners[i])) return false;
                }
                // 投影した凸包の辺を包含する全頂点対。高さは足元へ投影済み。
                for (int i = 0; i < 8; i++)
                    for (int j = i + 1; j < 8; j++)
                        if (!bounds.ContainsSegment(_corners[i], _corners[j])) return false;
                // 半球を超える解放範囲では、禁止領域の中心が凸包内部に隠れる場合もある。
                Vector3 forbidden = -bounds.CenterDirection;
                float facing = Vector3.Dot(forbidden, normal);
                if (facing > 0.00001f)
                {
                    Vector3 point = bounds.Origin + forbidden * Vector3.Dot(position - bounds.Origin, normal) / facing;
                    for (int a = 0; a < 6; a++)
                        for (int b = a + 1; b < 7; b++)
                            for (int c = b + 1; c < 8; c++)
                                if (TriangleContains(_corners[a], _corners[b], _corners[c], point, normal)) return false;
                }
            }
            return true;
        }

        static bool TriangleContains(Vector3 a, Vector3 b, Vector3 c, Vector3 p, Vector3 normal)
        {
            float area = Vector3.Dot(Vector3.Cross(b - a, c - a), normal);
            if (Mathf.Abs(area) < 0.00001f) return false;
            float x = Vector3.Dot(Vector3.Cross(b - a, p - a), normal) / area;
            float y = Vector3.Dot(Vector3.Cross(c - b, p - b), normal) / area;
            float z = Vector3.Dot(Vector3.Cross(a - c, p - c), normal) / area;
            return x >= 0f && y >= 0f && z >= 0f;
        }
    }
}
