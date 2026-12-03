using SpaceCasino.RabbitHomeworld;
using SpaceCasino.UI.Minimap;
using TextImport;
using UnityEngine;

namespace SpaceCasino.SnagonHomeworld
{
    /// <summary>スネーゴンの惑星を旅行とミニマップに接続する。</summary>
    public sealed class SnagonHomeworldController : MonoBehaviour
    {
        public static SnagonHomeworldController Instance { get; private set; }
        [SerializeField] PlanetCtrl m_Planet;
        [SerializeField] Transform m_ArrivalPoint;
        [SerializeField] Transform m_Terrain;
        public RabbitHomeworldController Activities;
        MinimapHud m_Minimap;
        PlanetDestinationDefinition m_Destination;
        public PlanetCtrl Planet => m_Planet;
        public Transform Terrain => m_Terrain;
        public bool IsReady => m_Planet != null && m_Planet.IsReady && m_ArrivalPoint != null;
        // 既存の惑星旅行の解放条件とホスト側到達段階を再利用する。
        public bool IsUnlocked => IsReady && RabbitHomeworldController.Instance != null &&
            RabbitHomeworldController.Instance.IsUnlocked;
        public PlanetDestinationDefinition Destination => m_Destination ??= new PlanetDestinationDefinition
        {
            Id = GamePlanetId.SnagonHomeworld, Root = m_Planet, ArrivalPoint = m_ArrivalPoint,
            Bgm = BgmType.MainGame, Hud = PlanetHudMode.Exploration, AllowsBuilding = false
        };

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }
        internal void DetachActivities()
        {
            if (Activities != null) Activities.transform.SetParent(null, true);
        }
        void OnEnable()
        {
            if (!Application.isPlaying || m_Planet == null) return;
            m_Minimap = FindFirstObjectByType<MinimapHud>(FindObjectsInactive.Include);
            if (m_Minimap == null || !m_Minimap.RegisterRuntimePlanet(m_Planet, 25))
                Debug.LogError("[SnagonHomeworld] ミニマップの実行時割り当てを追加できませんでした。");
        }
        void OnDisable() => ReleaseMinimap();
        void OnDestroy()
        {
            ReleaseMinimap();
            if (Activities != null) Destroy(Activities.gameObject);
            if (Instance == this) Instance = null;
        }
        void ReleaseMinimap()
        {
            if (m_Minimap != null) m_Minimap.UnregisterRuntimePlanet(m_Planet);
            m_Minimap = null;
        }

        public static string DestinationLabel(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.JP => "スネーゴンの惑星",
            LocalizationLanguage.CN => "Snagon 星球",
            LocalizationLanguage.RU => "Планета Snagon",
            LocalizationLanguage.KO => "Snagon 행성",
            _ => "Snagon planet"
        };
    }
}
