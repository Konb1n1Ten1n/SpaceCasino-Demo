using System.Collections.Generic;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using UnityEngine;

public partial class Home_CameraMoveCtrl
{
    HomePlanetActivityArea _activityArea;
    Transform _activityTarget;
    readonly List<Vector3> _activityHistory = new();
    float _activityRetreatRemaining;
    bool _activityBoundaryLatched;
    float _activityGlitch;
    List<Vector3> _activityRestoreCandidates;
    int _activityRestoreIndex;
    float _activityRestoreLimit = -1f;
    float _activityRestoreRadius = -1f;
    bool _activityRestoreExhausted;

    Quaternion ActivityRotation(Vector3 direction)
    {
        Vector3 up = Vector3.ProjectOnPlane(m_CurrentRotation * Vector3.up, direction).normalized;
        if (up.sqrMagnitude < 0.001f) up = Vector3.Cross(direction, m_CurrentRotation * Vector3.right).normalized;
        return Quaternion.LookRotation(direction, up);
    }

    bool TickActivityArea()
    {
        if (_activityTarget != m_Target || (_activityArea == null && m_Target != null))
        {
            _activityTarget = m_Target;
            _activityArea = m_Target != null && m_Target.TryGetComponent<PlanetCtrl>(out var planet)
                ? HomePlanetActivityArea.ForPlanet(planet) : null;
            _activityHistory.Clear();
            _activityRestoreCandidates = null;
            _activityRestoreExhausted = false;
            _activityRetreatRemaining = 0f;
            _activityBoundaryLatched = false;
        }
        bool active = _activityArea != null && !IsInsideHouse && !IsAtCasinoPlanet
            && !UIcanvasCtrl.IsTitleScreenActive && !m_IsLandingDescent
            && m_UIcanvasCtrl != null && !m_UIcanvasCtrl.IsCinematicInputBlocked
            && !m_UIcanvasCtrl.IsCameraControlBlockedByUi && !m_UIcanvasCtrl.onOverviewMode;
        // 俯瞰中も未解放範囲を読めるようにする。画面全体のグリッチとは別の状態で渡す。
        bool showArea = _activityArea != null && !IsInsideHouse && !IsAtCasinoPlanet
            && !UIcanvasCtrl.IsTitleScreenActive && !m_IsLandingDescent
            && m_UIcanvasCtrl != null && !m_UIcanvasCtrl.IsCinematicInputBlocked;
        SpaceCasino.Rendering.HomePlanetBoundaryGlitch.SetArea(MainCamera, showArea ? _activityArea : null);
        if (!active || (_activityArea.IsReady && _activityArea.Bounds.IsUnlimited))
        {
            _activityGlitch = 0f;
            _activityRetreatRemaining = 0f;
            SpaceCasino.Rendering.HomePlanetBoundaryGlitch.SetState(MainCamera, 0f);
            return true;
        }
        if (!_activityArea.IsReady)
        {
            SpaceCasino.Rendering.HomePlanetBoundaryGlitch.SetState(MainCamera, 0f);
            return true;
        }
        var bounds = _activityArea.Bounds;
        Vector3 position = bounds.Origin + (m_CurrentRotation * Vector3.forward) * bounds.Radius;
        if (!bounds.Contains(position))
        {
            // 復帰時だけプレイヤーを補正する。建築物とセーブの配置データには触れない。
            if (!TryRestoreActivityPosition(bounds))
            {
                // 探索待ちでも視線・ズーム・UIは止めない。移動だけ別のゲートで制限する。
                SpaceCasino.Rendering.HomePlanetBoundaryGlitch.SetState(MainCamera, 0f);
                return true;
            }
            _activityHistory.Clear();
            position = bounds.Origin + (m_CurrentRotation * Vector3.forward) * bounds.Radius;
        }
        if (_activityRetreatRemaining > 0f)
        {
            float step = _activityArea.Profile.PushbackDistance / Mathf.Max(0.01f, _activityArea.Profile.PushbackDuration)
                * Mathf.Min(Time.deltaTime, 0.05f);
            while (step > 0f && _activityHistory.Count > 0)
            {
                int index = _activityHistory.Count - 1;
                Vector3 current = m_CurrentRotation * Vector3.forward;
                Vector3 previous = _activityHistory[index];
                float distance = Vector3.Angle(current, previous) * Mathf.Deg2Rad * bounds.Radius;
                float travel = Mathf.Min(step, Mathf.Min(distance, _activityRetreatRemaining));
                Vector3 direction = Vector3.Slerp(current, previous, distance > 0.00001f ? travel / distance : 1f);
                Quaternion candidate = ActivityRotation(direction);
                if (IsFootprintBlocked(candidate)) { _activityRetreatRemaining = 0f; break; }
                m_CurrentRotation = candidate;
                step -= travel;
                _activityRetreatRemaining -= travel;
                if (distance <= travel + 0.0001f) _activityHistory.RemoveAt(index);
                if (_activityRetreatRemaining <= 0f) break;
            }
            if (_activityHistory.Count == 0) _activityRetreatRemaining = 0f;
            UpdateCameraPositionWithTerrainClearance();
        }
        float target = _activityArea.WarningIntensity(position);
        _activityGlitch = Mathf.Lerp(_activityGlitch, target,
            1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, _activityArea.Profile.EffectResponse)));
        if (target == 0f && _activityGlitch < 0.001f) _activityGlitch = 0f;
        SpaceCasino.Rendering.HomePlanetBoundaryGlitch.SetState(MainCamera, _activityGlitch);
        return true;
    }

    bool TryRestoreActivityPosition(HomePlanetActivityBounds bounds)
    {
        Vector3 initial = m_CurrentRotation * Vector3.forward;
        if (_activityRestoreLimit != bounds.Distance || Mathf.Abs(_activityRestoreRadius - m_Distance) > 0.1f)
        {
            _activityRestoreCandidates = null;
            _activityRestoreExhausted = false;
        }
        if (_activityRestoreExhausted) return false;
        if (_activityRestoreCandidates == null)
        {
            _activityRestoreLimit = bounds.Distance;
            _activityRestoreRadius = m_Distance;
            _activityRestoreIndex = 0;
            _activityRestoreCandidates = new List<Vector3>(2050) { bounds.ClampDirection(initial, 0.05f), bounds.CenterDirection };
            Quaternion rotation = Quaternion.FromToRotation(Vector3.up, bounds.CenterDirection);
            float cosineLimit = Mathf.Cos(Mathf.Max(0f, bounds.Distance - 0.05f) / bounds.Radius);
            for (int i = 0; i < 2048; i++)
            {
                float y = Mathf.Lerp(1f, cosineLimit, (i + 0.5f) / 2048f);
                float radius = Mathf.Sqrt(1f - y * y);
                float angle = i * 2.39996323f;
                _activityRestoreCandidates.Add(rotation * new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius));
            }
            _activityRestoreCandidates.Sort((a, b) => Vector3.Dot(b, initial).CompareTo(Vector3.Dot(a, initial)));
        }
        // 最寄り候補から探索する。1フレームの物理クエリ数には上限を設ける。
        int end = Mathf.Min(_activityRestoreIndex + 64, _activityRestoreCandidates.Count);
        while (_activityRestoreIndex < end)
        {
            Quaternion candidate = ActivityRotation(_activityRestoreCandidates[_activityRestoreIndex++]);
            if (IsFootprintBlocked(candidate)) continue;
            m_CurrentRotation = candidate;
            m_CurrentVelocity = Vector2.zero;
            _activityRestoreCandidates = null;
            UpdateCameraPositionWithTerrainClearance();
            return true;
        }
        if (_activityRestoreIndex == _activityRestoreCandidates.Count)
        {
            _activityRestoreExhausted = true;
            Debug.LogWarning("[活動範囲] 復帰地点が障害物で塞がれています。ズームを変更すると再探索します。");
        }
        return false;
    }

    bool ConstrainActivityStep(Quaternion before, ref Quaternion candidate)
    {
        if (_activityRetreatRemaining > 0f) return false;
        if (_activityArea == null || IsInsideHouse || IsAtCasinoPlanet) return true;
        if (!_activityArea.IsReady) return false;
        var bounds = _activityArea.Bounds;
        if (bounds.IsUnlimited) return true;
        Vector3 previous = before * Vector3.forward;
        Vector3 next = candidate * Vector3.forward;
        float oldDistance = bounds.SurfaceDistance(bounds.Origin + previous);
        float newDistance = bounds.SurfaceDistance(bounds.Origin + next);
        if (oldDistance > bounds.Distance + 0.0001f)
            return _activityRestoreExhausted && newDistance < oldDistance;
        if (newDistance < oldDistance - 0.0001f) _activityBoundaryLatched = false;
        if (bounds.ContainsSegment(bounds.Origin + previous, bounds.Origin + next)) return true;
        if (!_activityBoundaryLatched)
        {
            _activityBoundaryLatched = true;
            _activityRetreatRemaining = _activityArea.Profile.PushbackDistance;
        }
        next = bounds.ClampDirection(next, 0.001f);
        candidate = ActivityRotation(next);
        return _activityRetreatRemaining <= 0f && Vector3.Angle(previous, next) > 0.00001f;
    }

    void RememberActivityStep(Quaternion before)
    {
        if (_activityArea == null || _activityArea.Bounds.IsUnlimited) return;
        _activityHistory.Add(before * Vector3.forward);
        if (_activityHistory.Count > 256) _activityHistory.RemoveAt(0);
    }
}
