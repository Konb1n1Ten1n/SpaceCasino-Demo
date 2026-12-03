using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.NPC
{
    [DisallowMultipleComponent]
    public sealed class RabbitHopLocomotion : MonoBehaviour
    {
        [SerializeField] Animator _animator;
        [SerializeField] AnimatorOverrideController _controller;
        [SerializeField] AnimationClip _walkClip;
        [SerializeField] string _walkStateFullPath;
        [SerializeField] AnimationCurve _footLift = new AnimationCurve();
        [SerializeField] Vector2[] _airborneWindows = System.Array.Empty<Vector2>();
        [SerializeField, Min(0f)] float _contactMargin = .04f;
        readonly List<AnimatorClipInfo> _clips = new List<AnimatorClipInfo>(4);
        bool _intent;
        int _walkHash;
        bool _hasWalkHash;
        int _tiredWalkHash;
        bool _hasTiredWalkHash;
        AnimatorUpdateMode _previousUpdateMode;
        bool _usingFixedClock;
        bool _remoteControlled;
        bool _remoteMoving;
        int _remoteWindowIndex;
        float _remoteCycle;
        float _remotePhase;
        int _remoteStateHash;
        float _remoteMotionSeconds;
        bool _remoteUnrestricted;

        public bool HasIntent => _intent && isActiveAndEnabled;
        public bool IsConfigured => _animator != null && _controller != null && _walkClip != null &&
            _footLift.length > 2 && _airborneWindows.Length > 0 && _contactMargin >= 0;
        public bool IsAnticipating => HasIntent && MovementScale(Time.fixedDeltaTime) <= 0f;

        public void Initialize(NpcDataSO data)
        {
            _remoteControlled = false;
            if (_animator == null) TryGetComponent(out _animator);
            _hasWalkHash = TryGetAnimatorParameter(data != null ? data.AnimParamIsWalk : null, out _walkHash);
            _hasTiredWalkHash = TryGetAnimatorParameter(data != null ? data.AnimParamIsTiredWalk : null, out _tiredWalkHash);
            if (IsConfigured && _animator.runtimeAnimatorController != _controller)
                _animator.runtimeAnimatorController = _controller;
            UseFixedClock();
            if (IsConfigured && TryGetComponent<NpcLocomotionView>(out var view)) view.enabled = false;
            SetIntent(false);
        }

        public bool ConfigureRemote(NpcDataSO data)
        {
            if (!isActiveAndEnabled) return false;
            Initialize(data);
            if (!IsConfigured || string.IsNullOrWhiteSpace(_walkStateFullPath)) return false;
            ReleaseFixedClock();
            _remoteControlled = true;
            _remoteStateHash = Animator.StringToHash(_walkStateFullPath);
            ResetRemotePhase();
            return true;
        }

        public void ApplyRemoteMotion(bool intent, bool moving, float deltaTime)
        {
            if (!_remoteControlled || !IsConfigured || !isActiveAndEnabled) return;
            bool walking = intent || moving;
            SetIntent(walking);
            if (_hasWalkHash) _animator.SetBool(_walkHash, walking);
            if (!walking) { ResetRemotePhase(); return; }
            _remoteMotionSeconds = moving ? _remoteMotionSeconds + Mathf.Max(0f, deltaTime) : 0f;
            if (moving && _remoteMotionSeconds > _walkClip.length / _airborneWindows.Length)
            {
                // 連続移動する旧ホストでは、既存の歩行周期を止めない。
                _remoteUnrestricted = true;
                _remoteMoving = true;
                return;
            }
            if (_remoteUnrestricted)
            {
                _remotePhase = Mathf.Repeat(_animator.GetCurrentAnimatorStateInfo(0).normalizedTime, 1f);
                _remoteCycle = 0;
                _remoteWindowIndex = 0;
                while (_remoteWindowIndex < _airborneWindows.Length && _airborneWindows[_remoteWindowIndex].x <= _remotePhase)
                    _remoteWindowIndex++;
                if (_remoteWindowIndex == _airborneWindows.Length) { _remoteWindowIndex = 0; _remoteCycle = 1; }
                _remoteMoving = false;
                _remoteUnrestricted = false;
            }
            Vector2 window = _airborneWindows[_remoteWindowIndex];
            float margin = Mathf.Min(.01f, (window.y - window.x) * .2f);
            float step = Mathf.Max(0f, deltaTime) / _walkClip.length;
            if (moving)
            {
                float start = _remoteCycle + window.x + margin;
                float end = _remoteCycle + window.y - margin;
                _remotePhase = _remoteMoving ? Mathf.Min(_remotePhase + step, end) : start;
            }
            else
            {
                if (_remoteMoving)
                {
                    _remoteWindowIndex++;
                    if (_remoteWindowIndex == _airborneWindows.Length) { _remoteWindowIndex = 0; _remoteCycle++; }
                    window = _airborneWindows[_remoteWindowIndex];
                }
                _remotePhase = Mathf.Min(_remotePhase + step, _remoteCycle + window.x - margin);
            }
            // 途中参加でも、補間中の前進を接地姿勢で描画しない。
            _animator.Play(_remoteStateHash, 0, Mathf.Repeat(_remotePhase, 1f));
            _animator.Update(0f);
            _remoteMoving = moving;
        }

        void ResetRemotePhase()
        {
            _remoteMoving = false;
            _remoteWindowIndex = 0;
            _remoteCycle = 0;
            _remotePhase = 0;
            _remoteMotionSeconds = 0;
            _remoteUnrestricted = false;
        }

        public void SetIntent(bool value)
        {
            _intent = value && isActiveAndEnabled && IsConfigured;
            if (!_intent && _animator != null && _hasWalkHash)
                _animator.SetBool(_walkHash, false);
            if (!_intent && _animator != null && _hasTiredWalkHash)
                _animator.SetBool(_tiredWalkHash, false);
        }

        bool TryGetAnimatorParameter(string name, out int hash)
        {
            hash = 0;
            if (_animator == null || string.IsNullOrWhiteSpace(name)) return false;
            foreach (var parameter in _animator.parameters)
                if (parameter.type == AnimatorControllerParameterType.Bool && parameter.name == name)
                { hash = parameter.nameHash; return true; }
            return false;
        }

        public float MovementScale(float deltaTime)
        {
            if (!HasIntent || !IsConfigured) return 0f;
            _clips.Clear();
            _animator.GetCurrentAnimatorClipInfo(0, _clips);
            bool walking = false;
            foreach (var clip in _clips)
                if (clip.clip == _walkClip && clip.weight > .5f) { walking = true; break; }
            if (!walking) return 0f;
            var state = _animator.GetCurrentAnimatorStateInfo(0);
            float phase = Mathf.Repeat(state.normalizedTime, 1f);
            float margin = Mathf.Max(0f, deltaTime) * Mathf.Abs(_animator.speed * state.speed * state.speedMultiplier) / _walkClip.length;
            float fraction = 0f;
            bool canAdvance = false;
            foreach (Vector2 window in _airborneWindows)
            {
                float start = window.x + margin, end = window.y - margin;
                fraction += Mathf.Max(0f, end - start);
                if (phase > start && phase < end) canAdvance = true;
            }
            return canAdvance && fraction > .05f ? 1f / fraction : 0f;
        }

        public static Vector2[] FlightWindows(AnimationCurve lift, float contactMargin)
        {
            if (lift == null || lift.length < 3) return System.Array.Empty<Vector2>();
            const int samples = 4096;
            var windows = new List<Vector2>();
            bool airborne = lift.Evaluate(0) > contactMargin;
            float start = 0;
            for (int i = 1; i <= samples; i++)
            {
                bool next = lift.Evaluate(i / (float)samples) > contactMargin;
                if (next && !airborne) start = (i - .5f) / samples;
                if (!next && airborne) windows.Add(new Vector2(start, (i - .5f) / samples));
                airborne = next;
            }
            if (airborne) windows.Add(new Vector2(start, 1));
            return windows.ToArray();
        }

        public static float AirborneFraction(AnimationCurve lift, float contactMargin, float phaseMargin)
        {
            if (lift == null || lift.length < 3) return 0f;
            const int samples = 2048;
            int airborne = 0;
            for (int i = 0; i < samples; i++)
            {
                float phase = (i + .5f) / samples;
                if (lift.Evaluate(phase) > contactMargin &&
                    lift.Evaluate(Mathf.Repeat(phase - phaseMargin, 1f)) > contactMargin &&
                    lift.Evaluate(Mathf.Repeat(phase + phaseMargin, 1f)) > contactMargin)
                    airborne++;
            }
            return airborne / (float)samples;
        }

        void UseFixedClock()
        {
            if (!Application.isPlaying || !IsConfigured || _usingFixedClock || _remoteControlled) return;
            _previousUpdateMode = _animator.updateMode;
            _animator.updateMode = AnimatorUpdateMode.Fixed;
            _usingFixedClock = true;
        }

        void ReleaseFixedClock()
        {
            SetIntent(false);
            if (_usingFixedClock && _animator != null && _animator.updateMode == AnimatorUpdateMode.Fixed)
                _animator.updateMode = _previousUpdateMode;
            _usingFixedClock = false;
        }

        void OnEnable() => UseFixedClock();
        void OnDisable() => ReleaseFixedClock();
        void OnDestroy() => ReleaseFixedClock();
    }
}
