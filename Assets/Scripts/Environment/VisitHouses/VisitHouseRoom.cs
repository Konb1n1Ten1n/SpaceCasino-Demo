using SpaceCasino.RabbitHomeworld;
using UnityEngine;

namespace SpaceCasino.VisitHouses
{
    public sealed class VisitHouseRoom : MonoBehaviour
    {
        public string HouseKey;
        public Transform Spawn;
        public Vector2 FloorSize;
        public float CeilingHeight = 3;
        public RabbitHouseInterior Exploration;
        public bool IsCurrent => UIcanvasCtrl.IsVisitHouseCurrent(HouseKey);
        public void BeginVisit() { if (Exploration != null) Exploration.ResetVisit(); }
        public void EndVisit() { if (Exploration != null) Exploration.ResetVisit(); }
    }
}
