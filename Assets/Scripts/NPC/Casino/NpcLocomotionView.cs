using DG.Tweening;
using UnityEngine;

namespace SpaceCasino.NPC
{
    public sealed class NpcLocomotionView : MonoBehaviour
    {
        private enum LocomotionStyle
        {
            BipedalWalk,
            Hop
        }

        [SerializeField] private Transform _visualRoot;
        [SerializeField] private Animator _animator;
        [SerializeField] private LocomotionStyle _style;
        [SerializeField, Min(0.01f)] private float _referenceMoveSpeed = 2f;
        [SerializeField, Min(0.01f)] private float _walkAnimatorSpeed = 1f;

        [Header("Bipedal Walk")]
        [SerializeField, Min(0f)] private float _bipedBobHeight = 0.05f;
        [SerializeField, Min(0f)] private float _bipedSwayAngle = 3f;
        [SerializeField, Min(0.05f)] private float _bipedCycleSeconds = 1f;

        [Header("Hop")]
        [SerializeField, Min(0f)] private float _hopHeight = 0.4f;
        [SerializeField, Min(0f)] private float _hopForwardTilt = 10f;
        [SerializeField, Min(0.05f)] private float _hopCycleSeconds = 0.6f;
        [SerializeField, Min(0f)] private float _hopLandSeconds = 0.08f;

        [SerializeField, Min(0f)] private float _returnSeconds = 0.12f;

        private Vector3 _baseLocalPosition;
        private Quaternion _baseLocalRotation;
        private float _baseAnimatorSpeed;
        private Sequence _locomotionSequence;
        private Sequence _returnSequence;
        private bool _isInitialized;
        private bool _isMoving;

        private void Awake()
        {
            Initialize();
        }

        public void SetMoving(bool isMoving, float moveSpeed)
        {
            Initialize();
            if (!_isInitialized || _isMoving == isMoving)
                return;

            _isMoving = isMoving;
            if (_animator != null)
                _animator.speed = isMoving ? _baseAnimatorSpeed * _walkAnimatorSpeed : _baseAnimatorSpeed;

            if (isMoving)
                PlayLocomotion(moveSpeed);
            else
                ReturnToBasePose();
        }

        private void OnDisable()
        {
            StopAndRestore();
        }

        private void OnDestroy()
        {
            StopAndRestore();
        }

        private void Initialize()
        {
            if (_isInitialized)
                return;

            _animator ??= GetComponent<Animator>();
            if (_visualRoot == null)
                return;

            _baseLocalPosition = _visualRoot.localPosition;
            _baseLocalRotation = _visualRoot.localRotation;
            _baseAnimatorSpeed = _animator != null ? _animator.speed : 1f;
            _isInitialized = true;
        }

        private void PlayLocomotion(float moveSpeed)
        {
            KillSequence(ref _returnSequence);
            KillSequence(ref _locomotionSequence);

            float speedScale = Mathf.Max(0.25f, moveSpeed / _referenceMoveSpeed);
            _locomotionSequence = _style == LocomotionStyle.Hop
                ? CreateHopSequence(speedScale)
                : CreateBipedSequence(speedScale);
        }

        private Sequence CreateBipedSequence(float speedScale)
        {
            float halfCycle = _bipedCycleSeconds / speedScale * 0.5f;
            Quaternion leftStep = _baseLocalRotation * Quaternion.Euler(0f, 0f, _bipedSwayAngle);
            Quaternion rightStep = _baseLocalRotation * Quaternion.Euler(0f, 0f, -_bipedSwayAngle);

            return DOTween.Sequence()
                .Append(_visualRoot.DOLocalMoveY(_baseLocalPosition.y + _bipedBobHeight, halfCycle).SetEase(Ease.InOutSine))
                .Join(_visualRoot.DOLocalRotateQuaternion(leftStep, halfCycle).SetEase(Ease.InOutSine))
                .Append(_visualRoot.DOLocalMoveY(_baseLocalPosition.y, halfCycle).SetEase(Ease.InOutSine))
                .Join(_visualRoot.DOLocalRotateQuaternion(rightStep, halfCycle).SetEase(Ease.InOutSine))
                .SetLoops(-1, LoopType.Yoyo);
        }

        private Sequence CreateHopSequence(float speedScale)
        {
            float cycleSeconds = _hopCycleSeconds / speedScale;
            float landingSeconds = Mathf.Min(_hopLandSeconds, cycleSeconds * 0.25f);
            float ascentSeconds = (cycleSeconds - landingSeconds) * 0.38f;
            float descentSeconds = cycleSeconds - landingSeconds - ascentSeconds;
            Quaternion airborneRotation = _baseLocalRotation * Quaternion.Euler(-_hopForwardTilt, 0f, 0f);

            return DOTween.Sequence()
                .Append(_visualRoot.DOLocalMoveY(_baseLocalPosition.y + _hopHeight, ascentSeconds).SetEase(Ease.OutQuad))
                .Join(_visualRoot.DOLocalRotateQuaternion(airborneRotation, ascentSeconds).SetEase(Ease.OutQuad))
                .Append(_visualRoot.DOLocalMoveY(_baseLocalPosition.y, descentSeconds).SetEase(Ease.InQuad))
                .Join(_visualRoot.DOLocalRotateQuaternion(_baseLocalRotation, descentSeconds).SetEase(Ease.InQuad))
                .AppendInterval(landingSeconds)
                .SetLoops(-1, LoopType.Restart);
        }

        private void ReturnToBasePose()
        {
            KillSequence(ref _locomotionSequence);
            KillSequence(ref _returnSequence);

            _returnSequence = DOTween.Sequence()
                .Join(_visualRoot.DOLocalMove(_baseLocalPosition, _returnSeconds).SetEase(Ease.OutSine))
                .Join(_visualRoot.DOLocalRotateQuaternion(_baseLocalRotation, _returnSeconds).SetEase(Ease.OutSine));
        }

        private void StopAndRestore()
        {
            KillSequence(ref _locomotionSequence);
            KillSequence(ref _returnSequence);

            if (_animator != null)
                _animator.speed = _baseAnimatorSpeed;

            if (_visualRoot != null && _isInitialized)
            {
                _visualRoot.localPosition = _baseLocalPosition;
                _visualRoot.localRotation = _baseLocalRotation;
            }

            _isMoving = false;
        }

        private static void KillSequence(ref Sequence sequence)
        {
            if (sequence == null)
                return;

            sequence.Kill();
            sequence = null;
        }
    }
}
