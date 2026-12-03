using SpaceCasino.PlanetEnvironment.HomePlanet;
using SpaceCasino.RabbitHomeworld;
using UnityEngine;

namespace SpaceCasino.NPC
{
    public partial class SphericalMovement
    {
        HomePlanetActivityArea _activityArea;
        RabbitHomeworldAmbientResident _ambientActivityResident;
        string _activityNpcId;
        Vector3 _activitySafePosition;
        RabbitHopLocomotion _rabbitHop;
        float _rabbitHopMovementScale = 1f;
        public bool KeepRabbitWalkAnimation => _rabbitHop != null && _isMoving && _rabbitHop.IsAnticipating;

        internal void ConfigureRabbitHop(NpcDataSO data)
        {
            if (TryGetComponent(out _rabbitHop)) _rabbitHop.Initialize(data);
        }

        internal void ResetRabbitHop()
        {
            _rabbitHop?.SetIntent(false);
            _rabbitHopMovementScale = 1f;
        }

        bool RabbitHolding => _rabbitHop != null && _rabbitHop.HasIntent && _rabbitHopMovementScale <= 0f;

        void PrepareRabbitHopStep()
        {
            if (_rabbitHop == null || !_rabbitHop.isActiveAndEnabled || !_rabbitHop.IsConfigured)
            {
                _rabbitHopMovementScale = 1f;
                return;
            }
            bool blocked = _isMoving && _moveDirection.sqrMagnitude > .0001f &&
                IsImmediateMovementBlocked(_moveDirection, out _);
            _rabbitHop.SetIntent(_isMoving && _planet != null && _planet.isActiveAndEnabled &&
                !_terrainEditSuspended && !blocked);
            _rabbitHopMovementScale = _rabbitHop.HasIntent ? _rabbitHop.MovementScale(Time.fixedDeltaTime) : 1f;
        }
        public bool HasInitialActivityConstraint => _activityArea != null;
        public HomePlanetActivityBounds? ActivityBounds
        {
            get
            {
                if (_ambientActivityResident != null) return _ambientActivityResident.ActivityBounds;
                if (_activityArea == null) return null;
                var data = NpcDataRegistry.Instance != null ? NpcDataRegistry.Instance.GetOrCreate(_activityNpcId) : null;
                if (data != null && data.CaptureCount > 0)
                {
                    _activityArea = null;
                    return null;
                }
                return _activityArea.IsReady ? _activityArea.Bounds : null;
            }
        }

        internal void BindAmbientActivity(RabbitHomeworldAmbientResident resident)
        {
            _ambientActivityResident = resident;
            _activitySafePosition = transform.position;
        }

        public void SetInitialActivityArea(HomePlanetActivityArea area, string npcId)
        {
            _activityArea = area;
            _activityNpcId = npcId;
            _activitySafePosition = transform.position;
        }

        public bool IsActivityDestinationAllowed(Vector3 position) => !ActivityBounds.HasValue || ActivityBounds.Value.Contains(position);

        void FixedUpdate()
        {
            EnforceActivityArea();
            StepPhysics();
            EnforceActivityArea();
        }

        void EnforceActivityArea()
        {
            var bounds = ActivityBounds;
            if (!bounds.HasValue || _rb == null) return;
            Vector3 current = _rb.position;
            if (!bounds.Value.ContainsSegment(_activitySafePosition, current))
            {
                _rb.position = _activitySafePosition;
                transform.position = _activitySafePosition;
                _rb.linearVelocity = Vector3.zero;
                StopMove();
                return;
            }
            _activitySafePosition = current;
            Vector3 predicted = current + _rb.linearVelocity * Time.fixedDeltaTime;
            if (!bounds.Value.ContainsSegment(current, predicted))
            {
                Vector3 radial = (current - bounds.Value.Origin).normalized;
                _rb.linearVelocity = Vector3.Project(_rb.linearVelocity, radial);
            }
        }
    }
}
