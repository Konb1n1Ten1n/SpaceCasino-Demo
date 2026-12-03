using System;
using System.Collections.Concurrent;
using Unity.Collections;
using UnityEngine;

/// <summary>小さな球とダイスの低速反発を、ワールドの反発閾値を変えずに補う。</summary>
public sealed class CasinoContactBounce : IDisposable
{
    readonly Collider m_Collider;
    readonly int m_Id;
    readonly bool m_PreviousModifiable;
    static readonly ConcurrentDictionary<int, Threshold> s_Thresholds = new();

    readonly struct Threshold
    {
        public readonly float Local, World, Step;
        public Threshold(float scale, float world) { Local = world * scale; World = world; Step = Time.fixedDeltaTime; }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        Physics.ContactModifyEvent -= Modify;
        Physics.ContactModifyEventCCD -= ModifyCcd;
        s_Thresholds.Clear();
        Physics.ContactModifyEvent += Modify;
        Physics.ContactModifyEventCCD += ModifyCcd;
    }

    public CasinoContactBounce(Collider collider, float scale)
    {
        // EditModeの手動シミュレーションにも同じ処理を接続する。
        Physics.ContactModifyEvent -= Modify;
        Physics.ContactModifyEvent += Modify;
        Physics.ContactModifyEventCCD -= ModifyCcd;
        Physics.ContactModifyEventCCD += ModifyCcd;
        m_Collider = collider;
        m_Id = collider.GetInstanceID();
        m_PreviousModifiable = collider.hasModifiableContacts;
        s_Thresholds[m_Id] = new Threshold(Mathf.Clamp(scale, 0.001f, 1f), Physics.bounceThreshold);
        collider.hasModifiableContacts = true;
    }

    public void Dispose()
    {
        s_Thresholds.TryRemove(m_Id, out _);
        if (m_Collider != null) m_Collider.hasModifiableContacts = m_PreviousModifiable;
    }

    static void Modify(PhysicsScene scene, NativeArray<ModifiableContactPair> pairs) => Modify(pairs, false);
    static void ModifyCcd(PhysicsScene scene, NativeArray<ModifiableContactPair> pairs) => Modify(pairs, true);

    static void Modify(NativeArray<ModifiableContactPair> pairs, bool ccd)
    {
        // 物理スレッドではUnityオブジェクトへアクセスしない。
        foreach (var pair in pairs)
        {
            bool first = s_Thresholds.TryGetValue(pair.colliderInstanceID, out var a);
            bool second = s_Thresholds.TryGetValue(pair.otherColliderInstanceID, out var b);
            if (!first && !second) continue;
            var threshold = first ? a : b;
            if (first && second && b.Local > threshold.Local) threshold = b;
            for (int i = 0; i < pair.contactCount; i++)
            {
                Vector3 normal = pair.GetNormal(i);
                Vector3 point = pair.GetPoint(i);
                Vector3 relative = pair.bodyVelocity + Vector3.Cross(pair.bodyAngularVelocity, point - pair.position)
                    - pair.otherBodyVelocity - Vector3.Cross(pair.otherBodyAngularVelocity, point - pair.otherPosition);
                float closing = -Vector3.Dot(relative, ccd ? -normal : normal);
                if (closing < threshold.Local || closing >= threshold.World) continue;
                float restitution = pair.GetBounciness(i);
                if (restitution <= 0f) continue;
                if (pair.GetSeparation(i) > closing * threshold.Step) continue;
                Vector3 target = pair.GetTargetVelocity(i);
                // 接線方向の指定は保ち、通常なら閾値で抑制される反発だけを接触ソルバーへ渡す。
                pair.SetTargetVelocity(i, target + normal * (closing * restitution - Vector3.Dot(target, normal)));
                pair.SetSeparation(i, Mathf.Min(0f, pair.GetSeparation(i)));
            }
        }
    }
}
