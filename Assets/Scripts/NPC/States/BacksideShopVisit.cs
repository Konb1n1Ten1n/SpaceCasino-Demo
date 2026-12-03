using SpaceCasino.Network;
using UnityEngine;

namespace SpaceCasino.NPC
{
    internal sealed class BacksideShopVisit
    {
        private const float StopSearchRadius = 1.5f;
        private const float MaxStopError = 0.85f;
        private const float MinStopSpacing = 1.1f;
        private const float ShopSearchRadius = 18f;
        private const float FacingSpeed = 8f;
        private readonly NPCBrain _brain;
        private BacksideShopVisitSite _site;
        private UIcanvasCtrl _ui;
        private int _stop;
        private bool _arrived;
        private bool _failed;
        private float _observeUntil;
        private Vector3 _destination;
        private Vector3 _sitePosition;
        private Quaternion _siteRotation;
        private Vector3 _firstDestination;

        private SphericalMovement Movement => _brain.Movement;

        internal BacksideShopVisit(NPCBrain brain) => _brain = brain;

        internal bool TryStart()
        {
            SaveManager save = SaveManager.Instance;
            if (!_brain.IsHomeShopVisitor || MultiplayerSession.IsGuest ||
                save == null || save.StoryStageIndex != 4 || Movement.Planet == null ||
                Movement.Planet != save.GetPlanetCtrl() || !Movement.Planet.IsReady || Movement.IsEscapingWater)
                return false;

            _ui = Object.FindAnyObjectByType<UIcanvasCtrl>();
            if (!IsHomeActive()) return false;

            int count = 0;
            foreach (BacksideShopVisitSite site in BacksideShopVisitSite.ActiveSites)
            {
                if ((site.transform.position - _brain.transform.position).sqrMagnitude > ShopSearchRadius * ShopSearchRadius ||
                    !site.IsAvailable(Movement.Planet) ||
                    !TryGetFirstStop(site, out Vector3 first))
                    continue;
                if (Random.Range(0, ++count) != 0) continue;
                _site = site;
                _firstDestination = first;
            }

            if (_site == null) return false;
            _site.Reserve(_brain);
            _sitePosition = _site.transform.position;
            _siteRotation = _site.transform.rotation;
            Movement.OnDestinationReached += OnArrived;
            Movement.OnMoveFailed += OnFailed;
            _stop = 0;
            _destination = _firstDestination;
            Movement.MoveTo(_destination);
            return true;
        }

        internal bool Tick()
        {
            if (_site == null || _failed || !IsHomeActive() || MultiplayerSession.IsGuest ||
                SaveManager.Instance == null || SaveManager.Instance.StoryStageIndex != 4 ||
                Movement.IsEscapingWater ||
                !_site.IsRegistered(Movement.Planet) ||
                _site.transform.position != _sitePosition || _site.transform.rotation != _siteRotation ||
                (!_arrived && _observeUntil == 0f && !Movement.HasPendingDestination))
            {
                Stop();
                return false;
            }

            if (_arrived)
            {
                _arrived = false;
                Vector3 error = Vector3.ProjectOnPlane(_destination - _brain.transform.position,
                    Movement.GetSurfaceNormal());
                if (error.sqrMagnitude > MaxStopError * MaxStopError)
                {
                    Stop();
                    return false;
                }

                Transform focus = _site.GetFocus(_stop);
                Movement.SetFacingTarget(focus, FacingSpeed);
                _brain.ShopLookTarget = focus;
                _site.ShowVisit(_stop);
                _observeUntil = Time.time + BacksideShopVisitSite.ObservationSeconds;
            }

            if (_observeUntil == 0f || Time.time < _observeUntil) return true;
            if (++_stop < 2)
            {
                MoveToStop();
                return true;
            }

            Stop();
            return false;
        }

        internal void Stop()
        {
            if (ReferenceEquals(_site, null)) return;

            Movement.OnDestinationReached -= OnArrived;
            Movement.OnMoveFailed -= OnFailed;
            _brain.ShopLookTarget = null;
            Movement.ClearFacingTarget();
            Movement.StopMove();
            if (_site != null) _site.Release(_brain);
            _site = null;
            _arrived = false;
            _failed = false;
            _observeUntil = 0f;
        }

        private bool IsHomeActive() =>
            _ui != null && _ui.IsAtHomePlanet && !_ui.IsMovingToPlanet && !UIcanvasCtrl.IsTitleScreenActive;

        private bool TryGetFirstStop(BacksideShopVisitSite site, out Vector3 first)
        {
            if (!TryGetDestination(site, 0, null, out first)) return false;
            if (TryGetDestination(site, 1, first, out _)) return true;

            // 最近傍の組が重なる場合は、次に近い入口側の停止点を試す。
            return TryGetDestination(site, 0, first, out first, 0.1f) &&
                TryGetDestination(site, 1, first, out _);
        }

        private bool TryGetDestination(BacksideShopVisitSite site, int stop, Vector3? priorStop,
            out Vector3 destination, float minSpacing = MinStopSpacing)
        {
            destination = default;
            Vector3 desired = Movement.ProjectToPlanetSurface(site.GetStop(stop));
            return Movement.Pathfinder != null && Movement.IsActivityDestinationAllowed(desired) &&
                Movement.Pathfinder.TryResolveVisitStop(desired, _brain.transform.position,
                    Movement.ActivityBounds, StopSearchRadius, priorStop, minSpacing, out destination) &&
                !Movement.IsBuildObjectDestinationBlocked(destination, 0.55f);
        }

        private void MoveToStop()
        {
            _observeUntil = 0f;
            _brain.ShopLookTarget = null;
            Movement.ClearFacingTarget();
            if (!TryGetDestination(_site, _stop, _firstDestination, out _destination))
            {
                _failed = true;
                return;
            }

            Movement.MoveTo(_destination);
        }

        private void OnArrived() => _arrived = true;
        private void OnFailed() => _failed = true;
    }
}
