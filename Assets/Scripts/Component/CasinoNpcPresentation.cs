using System.Collections.Generic;
using UnityEngine;

/// <summary>最新NPCを卓でも原寸・直立で配置し、低い目線だけ補助台で持ち上げる。</summary>
public sealed class CasinoNpcPresentation : MonoBehaviour
{
    [SerializeField, Min(0.01f)] float _worldScale = 1f;
    [SerializeField] Transform _eyeAnchor;
    [SerializeField] GameObject _supportPrefab;
    [SerializeField, Min(0f)] float _eyeClearance = 0.18f;
    [SerializeField, Min(0.01f)] float _supportRadius = 0.5f;
    GameObject _support;

    public float WorldScale => _worldScale;

    public void PlaceAtTable(Transform table, Transform tableCenter)
    {
        if (table == null || _eyeAnchor == null) return;
        if (_support != null)
        {
            _support.SetActive(false);
            Destroy(_support);
            _support = null;
        }
        Vector3 up = table.up;
        Vector3 forward = Vector3.ProjectOnPlane(transform.forward, up);
        if (forward.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.LookRotation(forward, up);

        // 卓自身の天板を測る。NPC・周囲の床・トリガーは拾わない。
        Vector3 center = tableCenter != null ? tableCenter.position : table.position;
        float surface = float.NegativeInfinity;
        foreach (RaycastHit hit in Physics.RaycastAll(center + up * 5f, -up, 10f,
                     Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (!hit.transform.IsChildOf(table) || hit.transform.IsChildOf(transform)) continue;
            bool isNpc = false;
            for (Transform parent = hit.transform; parent != null; parent = parent.parent)
                if (parent.TryGetComponent<CasinoNpcPresentation>(out _) || parent.TryGetComponent<NPCCtrl>(out _))
                { isNpc = true; break; }
            if (isNpc) continue;
            surface = Mathf.Max(surface, Vector3.Dot(hit.point, up));
        }
        if (float.IsNegativeInfinity(surface)) return;
        float lift = Mathf.Max(0f, surface + _eyeClearance - Vector3.Dot(_eyeAnchor.position, up));
        if (_supportPrefab == null || lift <= 0.01f) lift = 0f;
        transform.position += up * lift;
        // 生成直後の親縮尺変更をColliderへ反映してから寸法を比較する。
        Physics.SyncTransforms();
        // 天板に体が食い込む分だけ水平に退く。高さと直立姿勢は保つ。
        ClearTableEdge(table, center, up);
        if (lift <= 0f) return;
        Vector3 floor = transform.position - up * lift;
        _support = Instantiate(_supportPrefab, transform);
        _support.name = "TableNpcSupport";
        // 原型は半径0.5・高さ1。親の縮尺を相殺し、足元から元の床までつなぐ。
        _support.transform.SetPositionAndRotation(floor + up * (lift * 0.5f), transform.rotation);
        Vector3 parentScale = transform.lossyScale;
        _support.transform.localScale = new Vector3(
            _supportRadius * 2f / Mathf.Abs(parentScale.x),
            lift / Mathf.Abs(parentScale.y),
            _supportRadius * 2f / Mathf.Abs(parentScale.z));
    }

    void ClearTableEdge(Transform table, Vector3 center, Vector3 up)
    {
        if (!TryGetComponent<Collider>(out var body)) return;
        Vector3 outward = Vector3.ProjectOnPlane(transform.position - center, up).normalized;
        if (outward.sqrMagnitude < 0.0001f) outward = -transform.forward;
        Collider[] obstacles = table.GetComponentsInChildren<Collider>();
        for (int step = 0; step < 80; step++)
        {
            bool intersects = false;
            foreach (Collider obstacle in obstacles)
            {
                if (!obstacle.enabled || obstacle.isTrigger || obstacle.transform.IsChildOf(transform)) continue;
                bool isNpc = false;
                for (Transform parent = obstacle.transform; parent != null && parent != table; parent = parent.parent)
                    if (parent.TryGetComponent<CasinoNpcPresentation>(out _) || parent.TryGetComponent<NPCCtrl>(out _))
                    { isNpc = true; break; }
                if (isNpc) continue;
                if (Physics.ComputePenetration(body, transform.position, transform.rotation,
                    obstacle, obstacle.transform.position, obstacle.transform.rotation, out _, out float depth)
                    && depth > 0.001f) { intersects = true; break; }
            }
            if (!intersects) return;
            transform.position += outward * 0.025f;
        }
        Debug.LogWarning("[CasinoNpc] 卓の外側へ2m補正しても配置を確保できませんでした。", this);
    }

    // 旧モデルを含め、後から置く客が既にいる参加者・観客を避ける。
    public static void ClearSeatedNeighbours(GameObject guest, Transform table, Transform tableCenter,
        IReadOnlyList<GameObject> seated)
    {
        if (guest == null || table == null || seated == null || !guest.TryGetComponent<Collider>(out var body)) return;
        Transform target = guest.transform;
        Vector3 center = tableCenter != null ? tableCenter.position : table.position;
        Vector3 outward = Vector3.ProjectOnPlane(target.position - center, table.up).normalized;
        if (outward.sqrMagnitude < 0.0001f) outward = -target.forward;
        Physics.SyncTransforms();
        for (int step = 0; step < 80; step++)
        {
            bool intersects = false;
            foreach (GameObject neighbour in seated)
            {
                if (neighbour == null || neighbour == guest || !neighbour.activeInHierarchy
                    || !neighbour.TryGetComponent<Collider>(out var other)) continue;
                if (Physics.ComputePenetration(body, target.position, target.rotation,
                    other, other.transform.position, other.transform.rotation, out _, out float depth)
                    && depth > 0.001f) { intersects = true; break; }
            }
            if (!intersects) return;
            target.position += outward * 0.025f;
        }
        Debug.LogWarning("[CasinoNpc] 卓客の間隔を2m補正しても配置を確保できませんでした。", guest);
    }
}
