using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    [CreateAssetMenu(menuName = "SpaceCasino/ホーム惑星/活動範囲")]
    public sealed class HomePlanetActivityProfile : ScriptableObject
    {
        [SerializeField] float[] _stageDistances = { 35f, 50f, 65f, 80f };
        [Min(0.01f)] public float WarningWidth = 8f;
        [Min(0f)] public float PushbackDistance = 1f;
        [Min(0.01f)] public float PushbackDuration = 0.2f;
        [Min(0.01f)] public float EffectResponse = 0.15f;
        [Header("未解放範囲の表示")]
        [Range(0f, 1f), Tooltip("範囲外の映像を暗くする割合")]
        public float LockedAreaDarkness = 0.78f;
        [Min(0.01f), Tooltip("境界の外側で減光をなじませる距離（m）")]
        public float LockedAreaFeather = 1.5f;

        public float GetDistance(int stage)
        {
            if (stage >= 4) return float.PositiveInfinity;
            int index = Mathf.Clamp(stage, 0, 3);
            return _stageDistances != null && index < _stageDistances.Length
                ? Mathf.Max(0f, _stageDistances[index]) : 35f + index * 15f;
        }
    }
}
