using UnityEngine;

namespace SpaceCasino.NPC.Navigation
{
    /// <summary>装飾NPCと地形が同じレイヤーでも、静止した床・壁だけを検出する。</summary>
    internal static class NpcGroundQuery
    {
        private static RaycastHit[] _hits = new RaycastHit[32];

        internal static bool IsGround(Collider collider)
        {
            // 装飾NPCはDefaultレイヤーへ移される。レイヤーだけでは自分や隣人の体を床と誤認する。
            return collider != null && !collider.isTrigger && collider.attachedRigidbody == null;
        }

        internal static bool Raycast(Vector3 origin, Vector3 direction, float distance, int layers,
            out RaycastHit hit)
        {
            int count;
            while ((count = Physics.RaycastNonAlloc(origin, direction, _hits, distance, layers,
                       QueryTriggerInteraction.Ignore)) == _hits.Length)
                System.Array.Resize(ref _hits, _hits.Length * 2);
            return Nearest(count, out hit);
        }

        internal static bool SphereCast(Vector3 origin, float radius, Vector3 direction, float distance,
            int layers, out RaycastHit hit)
        {
            int count;
            while ((count = Physics.SphereCastNonAlloc(origin, radius, direction, _hits, distance, layers,
                       QueryTriggerInteraction.Ignore)) == _hits.Length)
                System.Array.Resize(ref _hits, _hits.Length * 2);
            return Nearest(count, out hit);
        }

        private static bool Nearest(int count, out RaycastHit nearest)
        {
            nearest = default;
            float distance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                if (!IsGround(_hits[i].collider) || _hits[i].distance >= distance) continue;
                nearest = _hits[i];
                distance = nearest.distance;
            }
            return nearest.collider != null;
        }
    }
}
