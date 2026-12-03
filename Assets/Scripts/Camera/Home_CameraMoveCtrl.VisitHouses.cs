using SpaceCasino.VisitHouses;
using SpaceCasino.RabbitHomeworld;
using UnityEngine;

public partial class Home_CameraMoveCtrl
{
    bool IsVisitHouseEntranceObstacle(Collider hit)
    {
        if (hit == null || hit.isTrigger || m_Target == null || !hit.transform.IsChildOf(m_Target)) return false;
        var door = hit.GetComponentInParent<VisitHouseDoor>();
        return door != null && !door.IsExit &&
            (IsAtRabbitPlanet && door.Planet == GamePlanetId.RabbitHomeworld ||
             IsAtSnagonPlanet && door.Planet == GamePlanetId.SnagonHomeworld);
    }

    VisitHouseRoom m_VisitHouseRoom;
    Vector3 m_VisitHouseCameraOffset;
    Quaternion m_VisitHouseCameraRotation;
    float m_VisitYaw, m_VisitPitch;

    public void EnterVisitHouse(VisitHouseRoom room)
    {
        m_VisitHouseRoom = room;
        m_VisitHouseCameraOffset = MainCamera.transform.localPosition;
        m_VisitHouseCameraRotation = MainCamera.transform.localRotation;
        MainCamera.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        transform.SetPositionAndRotation(room.Spawn.position + Vector3.up * CameraManager.Instance.VisitHouseEyeHeight, room.Spawn.rotation);
        m_VisitYaw = transform.eulerAngles.y; m_VisitPitch = 0;
        ResetZoomSmoothing();
    }

    public void ExitVisitHouse()
    {
        m_VisitHouseRoom = null;
        if (MainCamera != null) MainCamera.transform.SetLocalPositionAndRotation(m_VisitHouseCameraOffset, m_VisitHouseCameraRotation);
        ResetZoomSmoothing();
    }

    public void RestoreVisitHouseStandpoint(PlanetStandpoint standpoint)
    {
        if (!standpoint.IsValid) return;
        m_Target = standpoint.Target; m_PlanetDistanceOffset = standpoint.PlanetDistanceOffset;
        m_CurrentRotation = standpoint.Rotation; m_Pitch = standpoint.Pitch; m_Distance = standpoint.Distance;
        m_CurrentVelocity = Vector2.zero; m_TerrainClearanceBoost = 0;
        ResetZoomSmoothing(); UpdateCameraPosition();
        CameraManager.Instance?.UpdateDynamicLodBias(m_Distance - m_PlanetDistanceOffset);
    }

    void TickVisitHouseMovement()
    {
        if (m_VisitHouseRoom == null || !m_CameraControlEnabled || m_UIcanvasCtrl == null ||
            m_UIcanvasCtrl.IsCinematicInputBlocked || m_UIcanvasCtrl.IsCameraControlBlockedByUi || m_UIcanvasCtrl.IsNpcDialogueActive)
        { StopCameraControlMoveSE(); return; }
        var settings = CameraManager.Instance;
        Vector2 look = ReadLookInput() * GetLookSensitivityScale() * .1f;
        m_VisitYaw += look.x; m_VisitPitch = Mathf.Clamp(m_VisitPitch - look.y, settings.MinPitch, settings.MaxPitch);
        transform.rotation = Quaternion.Euler(m_VisitPitch, m_VisitYaw, 0);
        var move = Vector2.ClampMagnitude(ReadMoveInput(), 1);
        var heading = Quaternion.Euler(0, m_VisitYaw, 0);
        var delta = heading * new Vector3(move.x, 0, move.y) * (settings.VisitHouseMoveSpeed * Time.deltaTime);
        Vector3 next = SweepVisitHouse(transform.position, delta, settings.VisitHouseEyeHeight);
        var local = m_VisitHouseRoom.transform.InverseTransformPoint(next);
        local.x = Mathf.Clamp(local.x, -m_VisitHouseRoom.FloorSize.x / 2 + .23f, m_VisitHouseRoom.FloorSize.x / 2 - .23f);
        local.z = Mathf.Clamp(local.z, -m_VisitHouseRoom.FloorSize.y / 2 + .23f, m_VisitHouseRoom.FloorSize.y / 2 - .23f);
        local.y = settings.VisitHouseEyeHeight;
        transform.position = m_VisitHouseRoom.transform.TransformPoint(local);
        PlayerDroneSignals.SetMoveIntensity(move.magnitude);
        UpdateCameraControlSE(look, move.magnitude, 0);
    }

    Vector3 SweepVisitHouse(Vector3 position, Vector3 delta, float height)
    {
        for (int pass = 0; pass < 2 && delta.sqrMagnitude > .0000001f; pass++)
        {
            var foot = position - Vector3.up * height;
            if (!Physics.CapsuleCast(foot + Vector3.up * .23f, position - Vector3.up * .18f, .2f,
                delta.normalized, out var hit, delta.magnitude + .025f, 1 << 16, QueryTriggerInteraction.Ignore))
                return position + delta;
            var traveled = delta.normalized * Mathf.Max(0, hit.distance - .025f);
            position += traveled; delta = Vector3.ProjectOnPlane(delta - traveled, hit.normal);
        }
        return position;
    }
}
