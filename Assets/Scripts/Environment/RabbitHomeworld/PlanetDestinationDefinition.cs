using System;
using UnityEngine;

namespace SpaceCasino.RabbitHomeworld
{
    public enum PlanetHudMode { Home, Casino, RabbitHomeworld, Exploration }

    /// <summary>同一シーンの惑星の行き先。シーン参照はPrefab/SOへ埋め込まずUIの定義で持つ。</summary>
    [Serializable]
    public sealed class PlanetDestinationDefinition
    {
        public GamePlanetId Id;
        public PlanetCtrl Root;
        public Transform ArrivalPoint;
        public Transform ArrivalLookAt;
        public BgmType Bgm;
        public MonoBehaviour Spawner;
        public PlanetHudMode Hud;
        public bool AllowsBuilding;
    }
}
