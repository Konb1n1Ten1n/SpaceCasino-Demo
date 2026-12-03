using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>
    /// ホーム惑星の手続き地形生成パラメータ。
    /// 第0段階では Editor プレビューウィンドウから編集し、第1段階でランタイムがこの値を読む。
    /// </summary>
    [CreateAssetMenu(
        fileName = "HomePlanetTerrainProfile",
        menuName = "SpaceCasino/Environment/Home Planet Terrain Profile")]
    public sealed class HomePlanetTerrainProfileSO : ScriptableObject
    {
        [Header("惑星の基本形状")]
        [Tooltip("海抜0mに相当する惑星半径（メートル）")]
        [SerializeField, Min(1f)] private float _baseRadius = 50f;

        [Tooltip("最低地点から最高地点までの標高差（メートル）")]
        [SerializeField, Min(0f)] private float _elevationScale = 6f;

        [Tooltip("キューブスフィア化に球面補正式を使う。false だと単純正規化になり、面の中央が粗く角が密になる")]
        [SerializeField] private bool _useSpherifiedCube = true;

        [Header("解像度")]
        [Tooltip("侵食を回すハイトマップの1面あたり解像度。高いほど谷が細かく枝分かれするが生成時間が二乗で増える")]
        [SerializeField, Range(32, 512)] private int _erosionResolution = 256;

        [Tooltip("出力メッシュの1面あたり頂点解像度。描画用")]
        [SerializeField, Range(8, 256)] private int _meshResolution = 64;

        [Tooltip("建築スナップ用メッシュの1面あたり解像度。描画メッシュとは別に低解像度で生成する。" +
                 "⚠️ この値は建築の吸着点であると同時に NPC の経路探索ノードの密度も決める" +
                 "（PlanetCtrl がこのメッシュの頂点と辺中点を両方へ供給しているため）。" +
                 "実測: 18 でナビ点6,994・平均辺長5.13m、31 でナビ点約21,780・平均辺長約2.91m。" +
                 "2026-08-06 に NPC が細い隙間を通れるようにするため 18→31 へ上げた。" +
                 "上げるとロード時の RefreshObstacles（物理クエリがノード数に比例）と" +
                 "PlanetCtrl の線形走査が同じ倍率で重くなる。地形の形状には影響しない")]
        [SerializeField, Range(8, 64)] private int _buildSnapResolution = 18;

        [Header("ノイズ（基礎うねり fBm）")]
        [Tooltip("基礎ノイズの周波数。小さいほど大陸が大きくなる")]
        [SerializeField, Min(0.01f)] private float _baseFrequency = 1.4f;

        [SerializeField, Range(1, 10)] private int _baseOctaves = 6;
        [SerializeField, Range(1.2f, 4f)] private float _baseLacunarity = 2.0f;
        [SerializeField, Range(0.1f, 0.9f)] private float _baseGain = 0.5f;

        [Header("ノイズ（尾根 リッジド）")]
        [Tooltip("リッジドノイズの混合率。0で山脈なし、1で尾根だらけ")]
        [SerializeField, Range(0f, 1f)] private float _ridgeWeight = 0.45f;

        [SerializeField, Min(0.01f)] private float _ridgeFrequency = 2.2f;
        [SerializeField, Range(1, 8)] private int _ridgeOctaves = 5;

        [Header("ノイズ（ドメインワープ）")]
        [Tooltip("ノイズ座標をずらす強さ。地層の褶曲のような有機的な歪みが出る。強すぎると溶けた見た目になる")]
        [SerializeField, Range(0f, 1.5f)] private float _warpAmount = 0.35f;

        [SerializeField, Min(0.01f)] private float _warpFrequency = 0.9f;

        [Header("ノイズ（標高カーブ）")]
        [Tooltip("高さに掛けるべき乗。1で線形、1より大きいと低地が広がり平坦地が増える")]
        [SerializeField, Range(0.3f, 3f)] private float _heightPower = 1.35f;

        [Header("水力侵食")]
        [SerializeField] private bool _enableErosion = true;

        [Tooltip("侵食のラウンド数。各ラウンドの終わりに面境界の高さを同期する")]
        [SerializeField, Range(1, 32)] private int _erosionRounds = 8;

        [Tooltip("1ラウンド・1面あたりに落とす雨粒の数")]
        [SerializeField, Min(0)] private int _dropletsPerRoundPerFace = 12000;

        [Tooltip("雨粒1個が動ける最大ステップ数")]
        [SerializeField, Range(4, 128)] private int _dropletLifetime = 30;

        [Tooltip("侵食ブラシの半径（セル）。大きいほど滑らかに削れる")]
        [SerializeField, Range(1, 8)] private int _erosionBrushRadius = 3;

        [Tooltip("進行方向の慣性。0で常に最急降下、1で直進し続ける")]
        [SerializeField, Range(0f, 1f)] private float _inertia = 0.05f;

        [Tooltip("運搬可能な土砂量の係数")]
        [SerializeField, Min(0.01f)] private float _sedimentCapacityFactor = 4f;

        [Tooltip("運搬可能量の下限。0にすると緩斜面で侵食が完全に止まる")]
        [SerializeField, Min(0f)] private float _minSedimentCapacity = 0.01f;

        [SerializeField, Range(0f, 1f)] private float _erodeSpeed = 0.3f;
        [SerializeField, Range(0f, 1f)] private float _depositSpeed = 0.3f;
        [SerializeField, Range(0f, 1f)] private float _evaporateSpeed = 0.01f;

        [SerializeField, Min(0f)] private float _gravity = 4f;
        [SerializeField, Min(0f)] private float _initialWaterVolume = 1f;
        [SerializeField, Min(0f)] private float _initialSpeed = 1f;

        [Header("継ぎ目")]
        [Tooltip("面境界から内側へ何セル分をブレンドして侵食量の差をならすか")]
        [SerializeField, Range(0, 8)] private int _seamBlendRings = 3;

        // ---------------- 水系（川・湖） ----------------

        [Header("水系")]
        [SerializeField] private bool _enableWaterSystem = true;

        [Tooltip("侵食の前に低周波ノイズで広い窪地を彫る強さ。0だと侵食が窪地を埋めてしまい湖がほぼできない")]
        [SerializeField, Range(0f, 1f)] private float _depressionWeight = 0.25f;

        [Tooltip("窪地ノイズの周波数。小さいほど窪地が大きく少なくなる")]
        [SerializeField, Min(0.01f)] private float _depressionFrequency = 1.8f;

        [Header("水系 / 川")]
        [Tooltip("全セル数に対する上流セル数の比。これを超えたセルを川とみなす。小さいほど川が増える。" +
                 "実測: 0.004 だと惑星の18%が川になり破綻する。0.03 で約2.6%、0.05 で約1.5%")]
        [SerializeField, Range(0.0001f, 0.05f)] private float _riverFlowThreshold = 0.03f;

        [Tooltip("河床を彫る深さ（正規化高さ 0..1 の単位）。流量が多いほど深く彫る")]
        [SerializeField, Range(0f, 0.05f)] private float _riverCarveDepth = 0.012f;

        [Header("水系 / 湖")]
        [Tooltip("これ未満のセル数しかない窪地は湖として扱わない。小さくすると水たまりだらけになる。" +
                 "実測: 24 だと湖48個の水たまりだらけ。1500 で約10個、3000 で約3個")]
        [SerializeField, Min(1)] private int _lakeMinCellCount = 1500;

        [Tooltip("湖の充填率。0で空の盆地、1で溢れ出す寸前まで満水。第4段階の成長でこれを上げる。" +
                 "実測: 0.6 だと水面が惑星の13%を覆い半乾燥に見えない。0.3 で約2%")]
        [SerializeField, Range(0f, 1f)] private float _lakeFillRatio = 0.3f;

        [Tooltip("検出した湖底を追加で掘り下げる量（正規化高さの単位）。浅すぎる湖を見栄えするようにする")]
        [SerializeField, Range(0f, 0.05f)] private float _lakeBedDeepen = 0.006f;

        [Tooltip("水面メッシュを地形からどれだけ持ち上げるか（メートル）。Zファイティング防止")]
        [SerializeField, Range(0f, 0.5f)] private float _waterSurfaceOffset = 0.02f;

        [Tooltip("水面メッシュの1面あたり解像度。地形メッシュとは独立に決められる。" +
                 "水面は惑星のごく一部しか覆わないため、高くしても頂点数はほとんど増えない。" +
                 "既定256で水際の精度は約0.3m")]
        [SerializeField, Range(16, 512)] private int _waterSurfaceResolution = 256;

        [Tooltip("等高線を水位より何メートル高い位置に置くか。水面がわずかに岸へ食い込み、" +
                 "はみ出した分は地形に遮蔽されるため、浮動小数誤差による髪の毛ほどの隙間が消える。" +
                 "大きくしすぎると水面が岸に乗り上げて見える")]
        [SerializeField, Range(0f, 0.5f)] private float _shorelineBias = 0.05f;

        // ---------------- 植生 ----------------

        [Header("植生（雑草）")]
        [SerializeField] private bool _enableVegetation = true;

        [Tooltip("散布する草の本数。カジノ惑星(半径100)は約24,600本。半径50は面積が1/4なので6,000前後が同等の密度")]
        [SerializeField, Min(0)] private int _vegetationInstanceCount = 7000;

        [Tooltip("これより急な斜面には生やさない（度）")]
        [SerializeField, Range(0f, 89f)] private float _vegetationMaxSlopeDegrees = 28f;

        [Tooltip("草地のまだらを作る低周波ノイズの周波数。小さいほど群落が大きくなる")]
        [SerializeField, Min(0.01f)] private float _vegetationPatchFrequency = 2.6f;

        [Tooltip("群落マスクの閾値。上げると草地が減って荒野が強まる。0で一様散布（芝生のようになるので非推奨）")]
        [SerializeField, Range(0f, 1f)] private float _vegetationPatchThreshold = 0.45f;

        [Tooltip("頂点からずらす最大距離（メートル）。頂点間隔1.2mに対して0.5m程度が自然")]
        [SerializeField, Range(0f, 2f)] private float _vegetationJitterRadius = 0.5f;

        [SerializeField, Range(0.1f, 3f)] private float _vegetationMinScale = 0.6f;
        [SerializeField, Range(0.1f, 3f)] private float _vegetationMaxScale = 1.15f;

        // ---------------- ランドマーク ----------------

        [Header("ランドマーク")]
        [SerializeField] private bool _enableLandmarks = true;

        [Header("ランドマーク / クレーター")]
        [SerializeField, Range(0, 6)] private int _craterCountMin = 1;
        [SerializeField, Range(0, 6)] private int _craterCountMax = 3;

        [Tooltip("クレーターの角半径（度）。惑星半径50mでは1度が約0.87m")]
        [SerializeField, Range(1f, 40f)] private float _craterRadiusMinDeg = 8f;
        [SerializeField, Range(1f, 40f)] private float _craterRadiusMaxDeg = 16f;

        [Tooltip("掘り下げる深さ（正規化高さ 0..1 の単位）")]
        [SerializeField, Range(0f, 0.5f)] private float _craterDepth = 0.16f;

        [Tooltip("外輪の隆起の高さ（正規化高さの単位）")]
        [SerializeField, Range(0f, 0.3f)] private float _craterRimHeight = 0.06f;

        [Header("ランドマーク / メサ")]
        [SerializeField, Range(0, 6)] private int _mesaCountMin = 1;
        [SerializeField, Range(0, 6)] private int _mesaCountMax = 3;
        [SerializeField, Range(1f, 40f)] private float _mesaRadiusMinDeg = 6f;
        [SerializeField, Range(1f, 40f)] private float _mesaRadiusMaxDeg = 12f;

        [Tooltip("台地の高さ（正規化高さの単位）")]
        [SerializeField, Range(0f, 0.5f)] private float _mesaHeight = 0.18f;

        [Tooltip("崖の急峻さ。大きいほど垂直に近い崖になる")]
        [SerializeField, Range(1f, 16f)] private float _mesaEdgeSharpness = 6f;

        [Header("ランドマーク / 地溝")]
        [SerializeField, Range(0, 4)] private int _riftCountMin = 0;
        [SerializeField, Range(0, 4)] private int _riftCountMax = 2;

        [Tooltip("地溝の幅（角度・度）")]
        [SerializeField, Range(0.5f, 12f)] private float _riftWidthDeg = 3f;

        [Tooltip("地溝の長さ（角度・度）")]
        [SerializeField, Range(10f, 180f)] private float _riftLengthDeg = 70f;

        [SerializeField, Range(0f, 0.5f)] private float _riftDepth = 0.14f;

        [Header("ランドマーク / 結晶の露頭")]
        [SerializeField, Range(0, 20)] private int _crystalSiteCountMin = 3;
        [SerializeField, Range(0, 20)] private int _crystalSiteCountMax = 8;

        [Tooltip("1箇所あたりの結晶の本数")]
        [SerializeField, Range(1, 30)] private int _crystalsPerSiteMin = 4;
        [SerializeField, Range(1, 30)] private int _crystalsPerSiteMax = 12;

        [Tooltip("1箇所の広がり（メートル）")]
        [SerializeField, Range(0.5f, 20f)] private float _crystalSiteRadius = 4f;

        [Tooltip("これより急な斜面には結晶を置かない（度）")]
        [SerializeField, Range(0f, 89f)] private float _crystalMaxSlopeDegrees = 32f;

        [SerializeField, Range(0.2f, 6f)] private float _crystalMinScale = 0.8f;
        [SerializeField, Range(0.2f, 6f)] private float _crystalMaxScale = 2.2f;

        // ---------------- 成長 ----------------

        [Header("成長（緑化ポイント連動）")]
        [SerializeField] private bool _enableGrowth = true;

        [Tooltip("各成長段階へ到達する緑化ポイントのしきい値。要素数がそのまま段階数になる。昇順で並べること")]
        // 「自分で建てた分」の緑化ポイント。初期配置分は SaveManager 側で差し引かれる。
        // 比率 1 : 4 : 12 : 30。序盤を強く前倒しし、最終段階を長期目標にしている。
        // ⚠️ 権威は Assets/SOdata/Environment/HomePlanetTerrainProfile.asset 側。
        //    ここの初期化子を書き換えても既存アセットには反映されないので、両方を必ず揃えること。
        // 体験版（DemoConfigSO.MaxGrowthStageIndex = 2）は段階2が上限なので、
        // 段階2の 800 が「体験版の全行程」になる。通算プレイ4時間で到達する想定で、
        // ショップ4〜6ラインナップ分の買い物（実効およそ10チップ/pt・約8,000チップ）を基準に置いた。
        [SerializeField] private int[] _growthThresholds = { 0, 200, 800, 2400, 6000 };

        [Tooltip("段階ごとの湖の充填率。_growthThresholds と同じ要素数にすること")]
        [SerializeField] private float[] _growthLakeFillRatios = { 0.30f, 0.45f, 0.60f, 0.78f, 1.00f };

        [Tooltip("段階ごとの雑草の本数倍率。_growthThresholds と同じ要素数にすること")]
        [SerializeField] private float[] _growthVegetationMultipliers = { 1.0f, 1.5f, 2.2f, 3.0f, 4.0f };

        [Tooltip("段階ごとの地表の緑み。0で岩と土だけ、1で草に覆われた色")]
        [SerializeField] private float[] _growthGreenness = { 0.0f, 0.15f, 0.35f, 0.60f, 1.00f };

        [Tooltip("段階間を線形補間する。false だと段階が上がった瞬間に階段状に変わる")]
        [SerializeField] private bool _growthInterpolate = true;

        [Tooltip("成長の変化をアニメーションさせる秒数。0で即座に反映")]
        [SerializeField, Range(0f, 10f)] private float _growthTransitionSeconds = 2.5f;

        [Tooltip("地表が緑を帯びるときの色")]
        [SerializeField] private Color _growthGrassColor = new Color(0.30f, 0.42f, 0.20f, 1f);

        [Header("成長 / リアルタイム反映")]
        [Tooltip("建築物の設置・撤去を検知して成長段階を再評価する")]
        [SerializeField] private bool _growthRefreshOnBuild = true;

        [Tooltip("建築イベントを受けてから再評価するまでの待ち時間（秒）。" +
                 "連続設置を1回にまとめてカクつきを防ぐ")]
        [SerializeField, Range(0f, 3f)] private float _growthRefreshDebounceSeconds = 0.4f;

        [Header("成長 / 段階上昇の演出")]
        [Tooltip("段階が上がったときに地表を発光させる強さ。0で無効")]
        [SerializeField, Range(0f, 3f)] private float _growthPulseStrength = 1.0f;

        [Tooltip("発光アクセントの持続時間（秒）")]
        [SerializeField, Range(0f, 6f)] private float _growthPulseSeconds = 1.8f;

        [Tooltip("新しい水面が透明から現れるまでの時間（秒）")]
        [SerializeField, Range(0f, 6f)] private float _growthWaterFadeSeconds = 1.5f;

        public float BaseRadius => _baseRadius;
        public float ElevationScale => _elevationScale;
        public bool UseSpherifiedCube => _useSpherifiedCube;
        public int ErosionResolution => _erosionResolution;
        public int MeshResolution => _meshResolution;
        public int BuildSnapResolution => _buildSnapResolution;
        public float BaseFrequency => _baseFrequency;
        public int BaseOctaves => _baseOctaves;
        public float BaseLacunarity => _baseLacunarity;
        public float BaseGain => _baseGain;
        public float RidgeWeight => _ridgeWeight;
        public float RidgeFrequency => _ridgeFrequency;
        public int RidgeOctaves => _ridgeOctaves;
        public float WarpAmount => _warpAmount;
        public float WarpFrequency => _warpFrequency;
        public float HeightPower => _heightPower;
        public bool EnableErosion => _enableErosion;
        public int ErosionRounds => _erosionRounds;
        public int DropletsPerRoundPerFace => _dropletsPerRoundPerFace;
        public int DropletLifetime => _dropletLifetime;
        public int ErosionBrushRadius => _erosionBrushRadius;
        public float Inertia => _inertia;
        public float SedimentCapacityFactor => _sedimentCapacityFactor;
        public float MinSedimentCapacity => _minSedimentCapacity;
        public float ErodeSpeed => _erodeSpeed;
        public float DepositSpeed => _depositSpeed;
        public float EvaporateSpeed => _evaporateSpeed;
        public float Gravity => _gravity;
        public float InitialWaterVolume => _initialWaterVolume;
        public float InitialSpeed => _initialSpeed;
        public int SeamBlendRings => _seamBlendRings;
        public bool EnableWaterSystem => _enableWaterSystem;
        public float DepressionWeight => _depressionWeight;
        public float DepressionFrequency => _depressionFrequency;
        public float RiverFlowThreshold => _riverFlowThreshold;
        public float RiverCarveDepth => _riverCarveDepth;
        public int LakeMinCellCount => _lakeMinCellCount;
        public float LakeFillRatio => _lakeFillRatio;
        public float LakeBedDeepen => _lakeBedDeepen;
        public float WaterSurfaceOffset => _waterSurfaceOffset;
        public int WaterSurfaceResolution => _waterSurfaceResolution;
        public float ShorelineBias => _shorelineBias;
        public bool EnableVegetation => _enableVegetation;
        public int VegetationInstanceCount => _vegetationInstanceCount;
        public float VegetationMaxSlopeDegrees => _vegetationMaxSlopeDegrees;
        public float VegetationPatchFrequency => _vegetationPatchFrequency;
        public float VegetationPatchThreshold => _vegetationPatchThreshold;
        public float VegetationJitterRadius => _vegetationJitterRadius;
        public float VegetationMinScale => _vegetationMinScale;
        public float VegetationMaxScale => _vegetationMaxScale;
        public bool EnableLandmarks => _enableLandmarks;
        public int CraterCountMin => _craterCountMin;
        public int CraterCountMax => _craterCountMax;
        public float CraterRadiusMinDeg => _craterRadiusMinDeg;
        public float CraterRadiusMaxDeg => _craterRadiusMaxDeg;
        public float CraterDepth => _craterDepth;
        public float CraterRimHeight => _craterRimHeight;
        public int MesaCountMin => _mesaCountMin;
        public int MesaCountMax => _mesaCountMax;
        public float MesaRadiusMinDeg => _mesaRadiusMinDeg;
        public float MesaRadiusMaxDeg => _mesaRadiusMaxDeg;
        public float MesaHeight => _mesaHeight;
        public float MesaEdgeSharpness => _mesaEdgeSharpness;
        public int RiftCountMin => _riftCountMin;
        public int RiftCountMax => _riftCountMax;
        public float RiftWidthDeg => _riftWidthDeg;
        public float RiftLengthDeg => _riftLengthDeg;
        public float RiftDepth => _riftDepth;
        public int CrystalSiteCountMin => _crystalSiteCountMin;
        public int CrystalSiteCountMax => _crystalSiteCountMax;
        public int CrystalsPerSiteMin => _crystalsPerSiteMin;
        public int CrystalsPerSiteMax => _crystalsPerSiteMax;
        public float CrystalSiteRadius => _crystalSiteRadius;
        public float CrystalMaxSlopeDegrees => _crystalMaxSlopeDegrees;
        public float CrystalMinScale => _crystalMinScale;
        public float CrystalMaxScale => _crystalMaxScale;
        public bool EnableGrowth => _enableGrowth;
        public IReadOnlyList<int> GrowthThresholds => _growthThresholds;
        public IReadOnlyList<float> GrowthLakeFillRatios => _growthLakeFillRatios;
        public IReadOnlyList<float> GrowthVegetationMultipliers => _growthVegetationMultipliers;
        public IReadOnlyList<float> GrowthGreenness => _growthGreenness;
        public bool GrowthInterpolate => _growthInterpolate;
        public float GrowthTransitionSeconds => _growthTransitionSeconds;
        public Color GrowthGrassColor => _growthGrassColor;
        public bool GrowthRefreshOnBuild => _growthRefreshOnBuild;
        public float GrowthRefreshDebounceSeconds => _growthRefreshDebounceSeconds;
        public float GrowthPulseStrength => _growthPulseStrength;
        public float GrowthPulseSeconds => _growthPulseSeconds;
        public float GrowthWaterFadeSeconds => _growthWaterFadeSeconds;

        /// <summary>ランタイム用の一時コピーにだけ雑草の本数を設定する。</summary>
        internal void SetRuntimeVegetationInstanceCount(int instanceCount)
        {
            _vegetationInstanceCount = Mathf.Max(0, instanceCount);
        }
    }
}
