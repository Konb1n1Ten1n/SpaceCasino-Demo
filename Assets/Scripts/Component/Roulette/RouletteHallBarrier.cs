using UnityEngine;

namespace SpaceCasino.Casino
{
    internal sealed class RouletteHallBarrier : MonoBehaviour
    {
        [SerializeField] Collider m_Walls;
        [SerializeField] Collider m_Handrails;
        [SerializeField] Collider m_Foundation;

        internal bool BlocksSight(Ray ray, float tableDistance)
        {
            return isActiveAndEnabled && m_Walls != null && m_Walls.enabled &&
                   m_Walls.gameObject.activeInHierarchy && m_Walls.Raycast(ray, out _, tableDistance);
        }

        internal bool BlocksWalking(Collider hit)
        {
            return isActiveAndEnabled && (hit == m_Walls || hit == m_Handrails || hit == m_Foundation);
        }
    }
}
