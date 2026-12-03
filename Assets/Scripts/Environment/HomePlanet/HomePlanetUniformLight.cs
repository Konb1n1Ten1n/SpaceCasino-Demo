using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using SpaceCasino.NPC;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Serialization;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>
    /// ホーム惑星とカジノ惑星を、惑星に固定した光源で照らす。
    ///
    /// 球面惑星ではシーンの Directional Light に照らされる半球しか明るくならず、
    /// プレイヤーが惑星を1周すると明るさが激変してしまう。そこで両惑星の Renderer を
    /// レンダリングレイヤー "Planet" へ移して太陽の照射対象から外し、代わりに
    /// 惑星に固定した平行光源と、表面を分担する影付きスポットライトを使う。
    /// プレイヤーやカメラが移動しても、静止物の落ち影は動かない。
    ///
    /// ホーム地形・散布物・湖の陰影も同じワールド空間の光源方向を使う。
    /// カジノ地形・建築物・NPC は惑星用ライトを受ける。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HomePlanetUniformLight : MonoBehaviour
    {
        /// <summary>
        /// レンダリングレイヤー "Planet"（bit1）。
        /// ProjectSettings &gt; Tags and Layers に定義済み。
        /// シーンの Directional Light は "Default"(bit0) だけを照らす設定なので、
        /// ここへ移すだけで太陽の影響から外れる。
        /// </summary>
        public const uint PlanetRenderingLayerMask = 1u << 1;
        public const int ShadowSectorCount = 6;
        public const uint ShadowSectorRenderingLayerMask = 0xFCu;
        private const uint LocalLightRenderingLayerMask = 3u;
        private const float SectorLightDistanceInRadii = 8f;
        private const float SectorLightRangeInRadii = 11f;
        private const float SectorLightTangentOffset = 0.46f;
        private static readonly int HomePlanetLightDirectionId =
            Shader.PropertyToID("_HomePlanetLightDirectionWS");

        /// <summary>シーン内で最後に有効化されたインスタンス。</summary>
        public static HomePlanetUniformLight Instance { get; private set; }

        [Header("仮想太陽")]
        [Tooltip("惑星に固定する光線の向き。x が東、y が惑星の外向き、z が北。y は負にする。")]
        [FormerlySerializedAs("_lightDirectionInCameraSpace")]
        [SerializeField] private Vector3 _lightDirectionOnSurface = new Vector3(0.40f, -0.60f, 0.70f);

        [Tooltip("仮想太陽の色。地形シェーダーの _VirtualLightColor と揃えること。")]
        [SerializeField] private Color _lightColor = new Color(1f, 0.97f, 0.92f, 1f);

        [Tooltip("仮想太陽の強さ。既存の Directional Light は 0.75。")]
        [SerializeField] private float _lightIntensity = 1.1f;

        [Tooltip("暗い側を照らす影なし補助光の強さ。")]
        [SerializeField, Min(0f)] private float _fillIntensity = 0.28f;

        [Tooltip("全周の輪郭影を作る固定スポットライトの強さ。")]
        [SerializeField, Min(0f)] private float _sectorLightIntensity = 0.65f;

        [Header("落ち影")]
        [Tooltip("この地表高度から影を薄くし始める。")]
        [SerializeField, Min(0f)] private float _shadowFadeStart = 50f;

        [Tooltip("この地表高度で影を消す。")]
        [SerializeField, Min(0f)] private float _shadowFadeEnd = 60f;

        [Header("対象")]
        [Tooltip("レンダリングレイヤーを付け替える対象のルート。未設定ならこの GameObject。")]
        [SerializeField] private Transform _planetRoot;

        private Light _virtualSun;
        private Transform _virtualSunTransform;
        private Light _fillLight;
        private Transform _fillTransform;
        private readonly Light[] _sectorLights = new Light[ShadowSectorCount];
        private readonly List<MovingNpc> _movingNpcs = new List<MovingNpc>();
        private int _lastMovingNpcFrame = -1;
        private Light _previousSun;
        private PlanetCtrl _planetCtrl;
        private PlanetCtrl _casinoPlanetCtrl;
        private PlanetCtrl _lastLightPlanet;
        private PlanetCtrl _lastLayerPlanet;
        private float _lastLightRadius;

        private sealed class MovingNpc
        {
            public Transform Root;
            public Renderer[] Renderers;
            public int Sector;
            public bool Active;
        }

        private void Awake()
        {
            Instance = this;
            if (_planetRoot == null) _planetRoot = transform;
            _planetRoot.TryGetComponent(out _planetCtrl);

            CreateVirtualSun();
            ResolveCasinoPlanet();
        }

        private void OnEnable()
        {
            Instance = this;
            _previousSun = ResolveSceneSun();
            RenderSettings.sun = _virtualSun;
            RenderPipelineManager.beginCameraRendering += HandleBeginCameraRendering;
            ApplyAsync().Forget();
        }

        private Light ResolveSceneSun()
        {
            Light current = RenderSettings.sun;
            if (current != null && current != _virtualSun
                && (current.renderingLayerMask & 1u) != 0u)
                return current;

            // 再読み込み時に RenderSettings.sun が前回の仮想太陽を保持する場合がある。
            // Default レイヤーの実太陽をシーンから取り直して屋内用に保存する。
            Light[] sceneLights = FindObjectsByType<Light>(FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            for (int i = 0; i < sceneLights.Length; i++)
            {
                Light light = sceneLights[i];
                if (light.type == LightType.Directional && light.gameObject.scene == gameObject.scene
                    && (light.renderingLayerMask & 1u) != 0u)
                    return light;
            }

            return null;
        }

        private void OnDisable()
        {
            if (_planetCtrl != null)
            {
                _planetCtrl.OnPlacedObjectAdded -= HandlePlacedObjectAdded;
                _planetCtrl = null;
            }

            if (_casinoPlanetCtrl != null)
            {
                _casinoPlanetCtrl.OnPlacedObjectAdded -= HandlePlacedObjectAdded;
            }

            RenderPipelineManager.beginCameraRendering -= HandleBeginCameraRendering;
            if (RenderSettings.sun == _virtualSun) RenderSettings.sun = _previousSun;
            Shader.SetGlobalVector(HomePlanetLightDirectionId, Vector4.zero);
            _lastLayerPlanet = null;

            if (Instance == this) Instance = null;
        }

        private void OnDestroy()
        {
            if (_virtualSun != null)
            {
                Destroy(_virtualSun.gameObject);
                _virtualSun = null;
                _virtualSunTransform = null;
            }
            if (_fillLight != null)
            {
                Destroy(_fillLight.gameObject);
                _fillLight = null;
                _fillTransform = null;
            }
            for (int i = 0; i < _sectorLights.Length; i++)
            {
                if (_sectorLights[i] != null) Destroy(_sectorLights[i].gameObject);
                _sectorLights[i] = null;
            }
        }

        /// <summary>両惑星用の主光源、補助光、固定セクタの影付き光源を生成する。</summary>
        private void CreateVirtualSun()
        {
            if (_virtualSun != null) return;

            GameObject go = new GameObject("HomePlanetVirtualSun");
            go.transform.SetParent(null);
            _virtualSunTransform = go.transform;

            _virtualSun = go.AddComponent<Light>();
            _virtualSun.type = LightType.Directional;
            _virtualSun.color = _lightColor;
            _virtualSun.intensity = _lightIntensity;
            _virtualSun.shadows = LightShadows.None;
            _virtualSun.shadowStrength = 1f;

            if (!go.TryGetComponent(out UniversalAdditionalLightData data))
                data = go.AddComponent<UniversalAdditionalLightData>();
            data.renderingLayers = PlanetRenderingLayerMask;

            GameObject fill = new GameObject("PlanetShadowlessFill");
            _fillTransform = fill.transform;
            _fillLight = fill.AddComponent<Light>();
            _fillLight.type = LightType.Directional;
            _fillLight.color = _lightColor;
            _fillLight.intensity = _fillIntensity;
            _fillLight.shadows = LightShadows.None;
            if (!fill.TryGetComponent(out UniversalAdditionalLightData fillData))
                fillData = fill.AddComponent<UniversalAdditionalLightData>();
            fillData.renderingLayers = PlanetRenderingLayerMask;

            for (int i = 0; i < ShadowSectorCount; i++)
            {
                GameObject sector = new GameObject($"PlanetFixedShadowSector_{i}");
                Light light = sector.AddComponent<Light>();
                light.type = LightType.Spot;
                light.color = _lightColor;
                light.spotAngle = 22f;
                light.shadows = LightShadows.Soft;
                light.shadowStrength = 1f;
                if (!sector.TryGetComponent(out UniversalAdditionalLightData sectorData))
                    sectorData = sector.AddComponent<UniversalAdditionalLightData>();
                sectorData.renderingLayers = GetSectorRenderingLayerMask(i);
                // 輪郭の濃さを維持しつつ、近接時の影マップの段差をならす。
                sectorData.softShadowQuality = SoftShadowQuality.High;
                _sectorLights[i] = light;
            }
        }

        public static uint GetSectorRenderingLayerMask(int sector)
        {
            return 1u << (sector + 2);
        }

        /// <summary>惑星のローカル軸で決まる、移動しても変わらない影セクタ。</summary>
        public static int GetShadowSector(Vector3 positionWS, Transform planet)
        {
            if (planet == null) return 0;
            Vector3 direction = planet.InverseTransformDirection(positionWS - planet.position);
            float x = Mathf.Abs(direction.x);
            float y = Mathf.Abs(direction.y);
            float z = Mathf.Abs(direction.z);
            if (x >= y && x >= z) return direction.x >= 0f ? 0 : 1;
            if (y >= z) return direction.y >= 0f ? 2 : 3;
            return direction.z >= 0f ? 4 : 5;
        }

        private static Vector3 GetSectorAxis(Transform planet, int sector)
        {
            switch (sector)
            {
                case 0: return planet.right;
                case 1: return -planet.right;
                case 2: return planet.up;
                case 3: return -planet.up;
                case 4: return planet.forward;
                default: return -planet.forward;
            }
        }

        private void ConfigurePlanetLights(PlanetCtrl planet)
        {
            Transform planetTransform = planet.transform;
            Vector3 up = planetTransform.up;
            Vector3 north = planetTransform.forward;
            Vector3 east = Vector3.Cross(up, north);
            Vector3 direction = east * _lightDirectionOnSurface.x
                + up * _lightDirectionOnSurface.y
                + north * _lightDirectionOnSurface.z;
            if (direction.sqrMagnitude < 0.0001f) direction = -up;
            _virtualSunTransform.rotation = Quaternion.LookRotation(direction, up);
            _fillTransform.rotation = Quaternion.LookRotation(-direction, up);

            float radius = Mathf.Max(1f, planet.PlanetRadius);
            Vector3 center = planetTransform.position;
            for (int i = 0; i < ShadowSectorCount; i++)
            {
                Vector3 axis = GetSectorAxis(planetTransform, i);
                Vector3 sectorNorth = Vector3.ProjectOnPlane(planetTransform.forward, axis);
                if (sectorNorth.sqrMagnitude < 0.01f)
                    sectorNorth = Vector3.ProjectOnPlane(planetTransform.up, axis);
                sectorNorth.Normalize();
                Vector3 sectorEast = Vector3.Cross(axis, sectorNorth);
                Vector3 tangent = -(sectorEast * _lightDirectionOnSurface.x
                    + sectorNorth * _lightDirectionOnSurface.z).normalized;
                Vector3 sunDirection = (axis + tangent * SectorLightTangentOffset).normalized;
                Light light = _sectorLights[i];
                light.transform.position = center + sunDirection * (radius * SectorLightDistanceInRadii);
                light.transform.rotation = Quaternion.LookRotation(
                    center + axis * radius - light.transform.position, axis);
                light.range = radius * SectorLightRangeInRadii;
                float distance = radius * SectorLightDistanceInRadii;
                // 遠いスポット光源で Near が既定の 0.2m のままだと、惑星付近の
                // 深度精度が失われて影が足元から離れる。惑星より十分手前で範囲を絞る。
                light.shadowNearPlane = distance * 0.5f;
                light.intensity = _sectorLightIntensity * distance * distance;
            }
            _lastLightPlanet = planet;
            _lastLightRadius = radius;
        }

        private void ResolveCasinoPlanet()
        {
            CasinoPlanetMobSpawner spawner = FindAnyObjectByType<CasinoPlanetMobSpawner>(
                FindObjectsInactive.Include);
            if (spawner != null && spawner.gameObject.scene == gameObject.scene)
                _casinoPlanetCtrl = spawner.TargetPlanet;
            if (_casinoPlanetCtrl == null)
                Debug.LogWarning("[HomePlanetUniformLight] カジノ惑星の参照が見つかりません。");
        }

        /// <summary>
        /// ホーム惑星の準備完了を待ってから、両惑星の Renderer を
        /// まとめて "Planet" レイヤーへ移す。
        /// </summary>
        private async UniTaskVoid ApplyAsync()
        {
            if (_planetRoot == null) return;

            if (_planetRoot.TryGetComponent<PlanetCtrl>(out PlanetCtrl planetCtrl))
            {
                _planetCtrl = planetCtrl;
                // 地形生成と建築物の復元が終わるまで待つ。待たないと復元分を取りこぼす。
                // ⚠️ IsReady だけでは足りない。湖の水面と結晶ランドマークは
                // HomePlanetTerrainApplier が IsReady の後に生成するため、
                // IsApplied も待たないとその42個を取りこぼす。
                _planetRoot.TryGetComponent<HomePlanetTerrainApplier>(out HomePlanetTerrainApplier terrainApplier);
                await UniTask.WaitUntil(
                    () => _planetCtrl == null
                        || (_planetCtrl.IsReady && (terrainApplier == null || terrainApplier.IsApplied)),
                    cancellationToken: this.GetCancellationTokenOnDestroy());

                if (_planetCtrl != null)
                {
                    _planetCtrl.OnPlacedObjectAdded += HandlePlacedObjectAdded;
                }
            }

            ApplyRenderingLayer(_planetRoot.gameObject);
            if (_casinoPlanetCtrl != null)
            {
                _casinoPlanetCtrl.OnPlacedObjectAdded += HandlePlacedObjectAdded;
                ApplyRenderingLayer(_casinoPlanetCtrl.gameObject);
            }
        }

        private void HandlePlacedObjectAdded(PlacedObjectMarker marker)
        {
            if (marker == null) return;
            ApplyRenderingLayer(marker.gameObject);
        }

        /// <summary>
        /// 指定 GameObject 以下のすべての Renderer を "Planet" レイヤーへ移す。
        /// 両惑星の建築物とスポーンした NPC に対して呼ぶ。
        /// </summary>
        public static void ApplyRenderingLayer(GameObject target)
        {
            if (target == null) return;

            Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
            bool movingNpc = target.TryGetComponent<NPCBrain>(out _);
            int rootSector = -1;
            if (movingNpc && Instance != null)
            {
                Transform planet = Instance.GetNearestPlanet(target.transform.position);
                rootSector = GetShadowSector(target.transform.position, planet);
            }
            for (int i = 0; i < renderers.Length; i++)
            {
                // ⚠️ Default(bit0) を残すと太陽にも照らされて二重に明るくなる。Planet だけに置き換える。
                Renderer renderer = renderers[i];
                if (IsPlanetTerrain(renderer))
                {
                    renderer.renderingLayerMask = PlanetRenderingLayerMask
                        | (Instance == null || Instance._lastLayerPlanet == null
                            || Instance.GetNearestPlanet(renderer.bounds.center)
                                == Instance._lastLayerPlanet.transform
                            ? ShadowSectorRenderingLayerMask : 0u);
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                }
                else
                {
                    Transform planet = Instance != null
                        ? Instance.GetNearestPlanet(renderer.bounds.center) : null;
                    int sector = rootSector >= 0
                        ? rootSector : GetShadowSector(renderer.bounds.center, planet);
                    renderer.renderingLayerMask = PlanetRenderingLayerMask
                        | (Instance == null || Instance._lastLayerPlanet == null
                            || planet == Instance._lastLayerPlanet.transform
                            ? GetSectorRenderingLayerMask(sector) : 0u);
                }
            }

            if (movingNpc && Instance != null)
            {
                Instance._movingNpcs.Add(new MovingNpc
                {
                    Root = target.transform,
                    Renderers = renderers,
                    Sector = rootSector,
                    Active = Instance._lastLayerPlanet == null
                        || Instance.GetNearestPlanet(target.transform.position)
                            == Instance._lastLayerPlanet.transform
                });
            }

            Light[] lights = target.GetComponentsInChildren<Light>(true);
            for (int i = 0; i < lights.Length; i++)
            {
                Light light = lights[i];
                if (light.type == LightType.Directional) continue;
                light.shadows = LightShadows.None;
                if (!light.TryGetComponent(out UniversalAdditionalLightData data))
                    data = light.gameObject.AddComponent<UniversalAdditionalLightData>();
                data.renderingLayers = LocalLightRenderingLayerMask;
            }
        }

        /// <summary>球面の自己遮蔽を避けるため恒久的に影キャストを止める地形か。</summary>
        internal static bool IsPlanetTerrain(Renderer renderer)
        {
            Material material = renderer != null ? renderer.sharedMaterial : null;
            return material != null && material.shader != null
                && (material.shader.name == "SpaceCasino/HomePlanetTerrain"
                    || material.shader.name == "Custom/SpaceCasino/CasinoPlanetTerrain");
        }

        private Transform GetNearestPlanet(Vector3 positionWS)
        {
            if (_planetCtrl == null) return _casinoPlanetCtrl != null ? _casinoPlanetCtrl.transform : null;
            if (_casinoPlanetCtrl == null) return _planetCtrl.transform;
            float home = Vector3.SqrMagnitude(positionWS - _planetCtrl.transform.position);
            float casino = Vector3.SqrMagnitude(positionWS - _casinoPlanetCtrl.transform.position);
            return home <= casino ? _planetCtrl.transform : _casinoPlanetCtrl.transform;
        }

        private void UpdatePlanetRendererSectors(PlanetCtrl planet, bool active)
        {
            if (planet == null) return;
            Renderer[] renderers = planet.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (IsPlanetTerrain(renderer))
                {
                    renderer.renderingLayerMask = PlanetRenderingLayerMask
                        | (active ? ShadowSectorRenderingLayerMask : 0u);
                }
                else
                {
                    renderer.renderingLayerMask = PlanetRenderingLayerMask
                        | (active ? GetSectorRenderingLayerMask(
                            GetShadowSector(renderer.bounds.center, planet.transform)) : 0u);
                }
            }
        }

        private void UpdateMovingNpcSectors(PlanetCtrl currentPlanet)
        {
            if (_lastMovingNpcFrame == Time.frameCount) return;
            _lastMovingNpcFrame = Time.frameCount;
            for (int i = _movingNpcs.Count - 1; i >= 0; i--)
            {
                MovingNpc npc = _movingNpcs[i];
                if (npc.Root == null)
                {
                    _movingNpcs.RemoveAt(i);
                    continue;
                }
                Transform planet = GetNearestPlanet(npc.Root.position);
                int sector = GetShadowSector(npc.Root.position, planet);
                bool active = currentPlanet != null && planet == currentPlanet.transform;
                if (sector == npc.Sector && active == npc.Active) continue;
                npc.Sector = sector;
                npc.Active = active;
                uint mask = PlanetRenderingLayerMask
                    | (active ? GetSectorRenderingLayerMask(sector) : 0u);
                for (int r = 0; r < npc.Renderers.Length; r++)
                    if (npc.Renderers[r] != null)
                        npc.Renderers[r].renderingLayerMask = mask;
            }
        }

        /// <summary>
        /// 描画直前に滞在惑星の固定光源を選び、地表高度に応じて影を弱める。
        /// カメラ制御の LateUpdate より後に実行するため描画イベントを使う。
        /// </summary>
        private void HandleBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (_virtualSunTransform == null || camera == null || camera != Camera.main) return;

            // 家の屋内は同じ HomeScene の別惑星にある。屋内では元の太陽と影を維持する。
            HouseInteriorCtrl interior = HouseInteriorCtrl.Current;
            if (interior != null && interior.InteriorPlanet != null && _previousSun != null)
            {
                Vector3 cameraPosition = camera.transform.position;
                float indoorDistance = Vector3.Distance(cameraPosition,
                    interior.InteriorPlanet.transform.position);
                float homeDistance = _planetCtrl != null
                    ? Vector3.Distance(cameraPosition, _planetCtrl.transform.position)
                    : float.MaxValue;
                float casinoDistance = _casinoPlanetCtrl != null
                    ? Vector3.Distance(cameraPosition, _casinoPlanetCtrl.transform.position)
                    : float.MaxValue;
                if (indoorDistance < Mathf.Min(homeDistance, casinoDistance))
                {
                    RenderSettings.sun = _previousSun;
                    for (int i = 0; i < _sectorLights.Length; i++)
                        _sectorLights[i].shadows = LightShadows.None;
                    return;
                }
            }

            RenderSettings.sun = _virtualSun;

            Vector3 cameraPositionWS = camera.transform.position;
            float homeAltitude = _planetCtrl != null
                ? Vector3.Distance(cameraPositionWS, _planetCtrl.transform.position) - _planetCtrl.PlanetRadius
                : float.MaxValue;
            float casinoAltitude = _casinoPlanetCtrl != null
                ? Vector3.Distance(cameraPositionWS, _casinoPlanetCtrl.transform.position) - _casinoPlanetCtrl.PlanetRadius
                : float.MaxValue;
            PlanetCtrl currentPlanet = homeAltitude <= casinoAltitude ? _planetCtrl : _casinoPlanetCtrl;
            float altitude = Mathf.Min(homeAltitude, casinoAltitude);

            if (currentPlanet != _lastLayerPlanet)
            {
                // 同じセクタビットを両惑星で共有するため、遠い惑星は固定スポット光を受けない。
                UpdatePlanetRendererSectors(_planetCtrl, currentPlanet == _planetCtrl);
                UpdatePlanetRendererSectors(_casinoPlanetCtrl, currentPlanet == _casinoPlanetCtrl);
                _lastLayerPlanet = currentPlanet;
            }
            UpdateMovingNpcSectors(currentPlanet);

            if (currentPlanet != null)
            {
                if (currentPlanet != _lastLightPlanet
                    || !Mathf.Approximately(Mathf.Max(1f, currentPlanet.PlanetRadius), _lastLightRadius))
                    ConfigurePlanetLights(currentPlanet);
                Vector3 lightDirection = -_virtualSunTransform.forward;
                Shader.SetGlobalVector(HomePlanetLightDirectionId,
                    new Vector4(lightDirection.x, lightDirection.y, lightDirection.z, 1f));
            }
            float fade = Mathf.InverseLerp(_shadowFadeStart, _shadowFadeEnd, altitude);
            float strength = 1f - Mathf.SmoothStep(0f, 1f, fade);
            Vector3 cameraSurfaceUp = currentPlanet != null
                ? (cameraPositionWS - currentPlanet.transform.position).normalized
                : Vector3.zero;
            for (int i = 0; i < _sectorLights.Length; i++)
            {
                Light light = _sectorLights[i];
                // 視点側の半球だけ影マップを作る。反対側のセクタは影距離外で、
                // ライト自体は残して遠景の明るさを変えない。
                bool visibleSector = currentPlanet != null
                    && Vector3.Dot(GetSectorAxis(currentPlanet.transform, i), cameraSurfaceUp) > 0f;
                light.shadows = strength > 0f && visibleSector
                    ? LightShadows.Soft : LightShadows.None;
                light.shadowStrength = strength;
            }
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (_virtualSun == null) return;
            _virtualSun.color = _lightColor;
            _virtualSun.intensity = _lightIntensity;
            if (_fillLight != null)
            {
                _fillLight.color = _lightColor;
                _fillLight.intensity = _fillIntensity;
            }
            if (_lastLightPlanet != null) ConfigurePlanetLights(_lastLightPlanet);
        }
#endif
    }
}
