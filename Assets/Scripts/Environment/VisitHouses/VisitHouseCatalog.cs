using System;
using System.Linq;
using SpaceCasino.RabbitHomeworld;
using UnityEngine;

namespace SpaceCasino.VisitHouses
{
    [Serializable]
    public sealed class VisitHouseDefinition
    {
        public string Key;
        public GamePlanetId Planet;
        public string ExteriorAnchorName;
        public Vector3 EntranceLocalPosition;
        public Vector3 ReturnLocalOffset = new Vector3(0, -.15f, -1.6f);
        public int ExplorationId = -1;
        public GameObject InteriorPrefab;
        public Vector3 Slot;
        public Vector2 FloorSize;
    }

    public sealed class VisitHouseCatalog : ScriptableObject
    {
        public VisitHouseDefinition[] Houses = Array.Empty<VisitHouseDefinition>();
        public VisitHouseDefinition Find(string key) => Houses.FirstOrDefault(h => h.Key == key);
        public static VisitHouseCatalog Load() => Resources.Load<VisitHouseCatalog>("VisitHouses/Definitions");
    }
}
