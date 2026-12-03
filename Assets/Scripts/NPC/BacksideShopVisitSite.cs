using System;
using System.Collections.Generic;
using Mirror;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using UnityEngine;

namespace SpaceCasino.NPC
{
    public struct BacksideShopVisitFrame
    {
        public int Stop;
        public double StartedAt;
    }

    public sealed class BacksideShopVisitSite : MonoBehaviour
    {
        internal const float ObservationSeconds = 3f;
        private static readonly Quaternion PropFrontRotation = Quaternion.Euler(0f, 180f, 0f);
        internal static readonly HashSet<BacksideShopVisitSite> ActiveSites = new();
        internal static event Action<PlanetCtrl, string, BacksideShopVisitFrame?> VisitChanged;

        [SerializeField] private GameObject _propPrefab;
        [SerializeField] private AnimationClip _propAnimation;
        [SerializeField] private Vector3 _propPosition;
        [SerializeField] private Vector3 _firstStop;
        [SerializeField] private Vector3 _secondStop;
        [SerializeField] private Vector3 _secondFocus;

        private NPCBrain _visitor;
        private PlanetCtrl _planet;
        private string _placementId;
        private GameObject _prop;
        private Transform _focus;
        private BacksideShopVisitFrame? _frame;
        private bool _useNetworkClock;

        private void OnEnable() => ActiveSites.Add(this);

        private void OnDisable()
        {
            ActiveSites.Remove(this);
            EndVisit();
        }

        internal bool IsRegistered(PlanetCtrl planet) =>
            planet != null && isActiveAndEnabled && transform.parent == planet.transform &&
            TryGetComponent(out PlacedObjectMarker marker) &&
            planet.TryGetRegisteredPlacement(marker.UniqueId, out GameObject placed) &&
            placed == gameObject && !planet.IsPlacedObjectGrabbed(marker.UniqueId);

        internal bool IsAvailable(PlanetCtrl planet) => _visitor == null && IsRegistered(planet);

        internal bool TryGetLocalVisit(PlanetCtrl planet, out string placementId, out BacksideShopVisitFrame frame)
        {
            placementId = _placementId;
            frame = _frame.GetValueOrDefault();
            if (_planet != planet || _visitor == null || !_frame.HasValue) return false;
            frame.StartedAt = NetworkTime.time - (Time.timeAsDouble - frame.StartedAt);
            return true;
        }

        internal Vector3 GetStop(int stop) => transform.TransformPoint(stop == 0 ? _firstStop : _secondStop);

        internal void Reserve(NPCBrain visitor)
        {
            _visitor = visitor;
            _planet = visitor.Movement.Planet;
            if (TryGetComponent(out PlacedObjectMarker marker)) _placementId = marker.UniqueId;
        }

        internal Transform GetFocus(int stop)
        {
            if (_focus == null)
            {
                _focus = new GameObject("ShopVisitFocus").transform;
                _focus.SetParent(transform, false);
            }
            _focus.localPosition = stop == 0 ? _propPosition : _secondFocus;
            return _focus;
        }

        internal void ShowVisit(int stop)
        {
            var frame = new BacksideShopVisitFrame { Stop = stop, StartedAt = Time.timeAsDouble };
            ApplyVisual(frame);
            if (TryGetLocalVisit(_planet, out string id, out BacksideShopVisitFrame networkFrame))
                VisitChanged?.Invoke(_planet, id, networkFrame);
        }

        internal void Release(NPCBrain visitor)
        {
            if (_visitor == visitor) EndVisit();
        }

        private void EndVisit()
        {
            if (!string.IsNullOrEmpty(_placementId))
                VisitChanged?.Invoke(_planet, _placementId, null);
            _visitor = null;
            _planet = null;
            _placementId = null;
            if (_focus != null) Destroy(_focus.gameObject);
            _focus = null;
            ApplyVisual(null);
        }

        internal void ApplyVisual(BacksideShopVisitFrame? frame, bool useNetworkClock = false)
        {
            _frame = frame;
            _useNetworkClock = useNetworkClock;
            if (frame == null)
            {
                if (_prop != null)
                {
                    _prop.SetActive(false);
                    Destroy(_prop);
                }
                _prop = null;
                return;
            }

            if (_propPrefab == null || _propAnimation == null) return;
            if (_prop == null)
            {
                // 配置物の描画・当たり判定に混ざらないよう、惑星の直下に置く。
                _prop = Instantiate(_propPrefab, transform.parent);
                HomePlanetUniformLight.ApplyRenderingLayer(_prop);
            }
            SampleProp();
        }

        private void LateUpdate()
        {
            if (_prop != null && _frame.HasValue) SampleProp();
        }

        private void SampleProp()
        {
            BacksideShopVisitFrame frame = _frame.Value;
            double now = _useNetworkClock ? NetworkTime.time : Time.timeAsDouble;
            float elapsed = Mathf.Clamp((float)(now - frame.StartedAt), 0f, ObservationSeconds);
            float fraction = (frame.Stop + elapsed / ObservationSeconds) * 0.5f;
            _propAnimation.SampleAnimation(_prop, fraction * _propAnimation.length);
            // FBXのルートにもカーブがあるため、サンプル後に店先の姿勢へ戻す。
            _prop.transform.SetPositionAndRotation(transform.TransformPoint(_propPosition),
                transform.rotation * PropFrontRotation * _propPrefab.transform.localRotation);
            _prop.transform.localScale = _propPrefab.transform.localScale;
        }
    }
}
