using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;

namespace SpaceCasino.PlanetEnvironment
{
    /// <summary>天体の形。</summary>
    public enum SkyBodyShape
    {
        /// <summary>球。ガス惑星・月。</summary>
        Sphere,
        /// <summary>惑星をぐるりと囲む岩の帯。1 枚のメッシュに全部の岩を焼いて出す。</summary>
        DebrisBelt,
    }

    /// <summary>天体の公転のしかた。</summary>
    public enum SkyBodyOrbitMode
    {
        /// <summary>動かない。空の定点に居座る。</summary>
        Fixed,
        /// <summary>ワールド原点（＝ホーム惑星の中心）のまわりを回る。</summary>
        AroundWorldOrigin,
        /// <summary><see cref="SkyBodyDef.ParentIndex"/> の天体のまわりを回る。</summary>
        AroundParent,
    }

    /// <summary>公転軸の決め方。</summary>
    public enum SkyBodyOrbitAxisMode
    {
        /// <summary><see cref="SkyBodyDef.OrbitAxis"/> をそのまま使う。</summary>
        Explicit,

        /// <summary>
        /// 太陽方向と親天体方向の外積を軸にする。軌道面が太陽方向を含むので、
        /// <b>この天体は必ず周期的に親天体と太陽のあいだへ入る</b>＝食が起きる。
        /// 親のまわりを回る月に使う。
        /// </summary>
        PerpendicularToSunAndParent,

        /// <summary>
        /// 基準方向とワールド上方向の外積を軸にする。軌道面が基準方向を含むので、
        /// <b>基準方向に居る天体の手前を必ず横切る</b>＝通過（トランジット）が起きる。
        /// 原点のまわりを回る月に使う。
        /// </summary>
        PerpendicularToBaseDirAndUp,
    }

    /// <summary>
    /// 空に浮かべる大型天体 1 個ぶんの定義。
    ///
    /// ⚠️ 値の権威はこの C# の初期化子。ScriptableObject アセットは作っていない。
    ///    シーンのインスタンスで上書きするとそちらが勝つので、既定値を変えたいときは
    ///    コンポーネントを付け直すか、シーン側の値も一緒に直すこと。
    /// </summary>
    [Serializable]
    public class SkyBodyDef
    {
        [Tooltip("ヒエラルキーに出す名前。デバッグ用で見た目には影響しない。")]
        public string Name = "SkyBody";

        public SkyBodyShape Shape = SkyBodyShape.Sphere;

        [Header("基準の位置")]
        [Tooltip("基準方向の方位角（度）。+Z を 0 として +X 向きに増える。")]
        public float AzimuthDeg = 40f;

        [Tooltip("基準方向の仰角（度）。0 が地平線、90 が真上。")]
        [Range(-89f, 89f)] public float ElevationDeg = 28f;

        [Tooltip("ワールド原点からの距離(m)。メインカメラの far は 5000 なので、それ未満にすること。")]
        public float Distance = 1500f;

        [Tooltip("天体の半径(m)。見かけの大きさは 2*atan(半径/距離) で決まる。")]
        public float Radius = 180f;

        [Header("公転")]
        public SkyBodyOrbitMode OrbitMode = SkyBodyOrbitMode.Fixed;

        [Tooltip("AroundParent のときの親天体のインデックス。自分より前の要素を指すこと。")]
        public int ParentIndex = -1;

        [Tooltip("AroundParent のときの公転半径(m)。AroundWorldOrigin では Distance を使う。")]
        public float OrbitRadius = 430f;

        [Tooltip("公転周期(秒)。0 以下で公転しない。")]
        public float OrbitPeriodSec = 900f;

        [Tooltip("公転の初期位相(度)。")]
        public float OrbitPhaseDeg = 0f;

        public SkyBodyOrbitAxisMode OrbitAxisMode = SkyBodyOrbitAxisMode.Explicit;

        [Tooltip("Explicit のときの公転軸。正規化される。")]
        public Vector3 OrbitAxis = Vector3.up;

        [Header("自転")]
        public Vector3 SpinAxis = new Vector3(0.15f, 1f, 0.05f);

        [Tooltip("自転周期(秒)。0 以下で自転しない。")]
        public float SpinPeriodSec = 240f;

        [Header("見た目")]
        public Color BaseColor = new Color(0.72f, 0.55f, 0.38f);
        public Color NightColor = new Color(0.04f, 0.05f, 0.10f);
        [Range(0.01f, 1f)] public float Terminator = 0.35f;
        public Color BandColor = new Color(0.42f, 0.28f, 0.20f);
        [Range(0f, 40f)] public float BandCount = 9f;
        [Range(0f, 1f)] public float BandStrength = 0.6f;
        [Range(0f, 1f)] public float BandWarp = 0.35f;
        public Color NoiseColor = new Color(0.85f, 0.70f, 0.52f);
        [Range(0f, 1f)] public float NoiseStrength = 0.25f;
        [Range(0.5f, 24f)] public float NoiseScale = 5f;
        [Range(0f, 1f)] public float CraterStrength = 0f;
        [Range(1f, 40f)] public float CraterScale = 12f;
        public Color RimColor = new Color(0.45f, 0.62f, 1f);
        [Range(0.5f, 12f)] public float RimPower = 3.5f;
        [Range(0f, 4f)] public float RimStrength = 0.9f;
        [Range(0f, 4f)] public float Brightness = 1f;

        [Header("食")]
        [Tooltip("他の天体の影を受けるか。")]
        public bool ReceivesEclipse = true;

        [Tooltip("他の天体へ影を落とすか。")]
        public bool CastsEclipse = true;

        [Tooltip("影の濃さ。1 で真っ暗。")]
        [Range(0f, 1f)] public float EclipseDarkness = 0.92f;

        [Header("リング")]
        public bool HasRing = false;
        [Tooltip("リング内周（天体半径に対する倍率）。")]
        public float RingInnerScale = 1.45f;
        [Tooltip("リング外周（天体半径に対する倍率）。")]
        public float RingOuterScale = 2.35f;
        [Tooltip("リング面の傾き(度)。自転軸ではなく天体のローカル XZ 平面を傾ける。")]
        public float RingTiltDeg = 18f;
        public float RingYawDeg = 25f;
        public Color RingInnerColor = new Color(0.62f, 0.52f, 0.42f);
        public Color RingOuterColor = new Color(0.82f, 0.76f, 0.66f);
        [Range(0f, 1f)] public float RingOpacity = 0.72f;
        [Tooltip("リングの半径方向の濃淡の細かさ。隙間の本数ではない。")]
        [Range(1f, 40f)] public float RingGapCount = 7f;
        [Range(0f, 1f)] public float RingGapContrast = 0.85f;
        [Range(0f, 4f)] public float RingBrightness = 1f;

        [Header("破片帯（Shape = DebrisBelt のときだけ使う）")]
        [Tooltip("帯の主半径(m)。ワールド原点を中心にした輪になる。")]
        public float BeltMajorRadius = 2200f;

        [Tooltip("帯の太さ(m)。この範囲に岩をばらまく。")]
        public float BeltThickness = 150f;

        [Tooltip("岩の数。1 メッシュに焼くのでドローコールは 1 のまま。")]
        public int BeltRockCount = 380;

        public float BeltRockSizeMin = 9f;
        public float BeltRockSizeMax = 30f;

        [Tooltip("帯の傾き(度)。0 だと真横に一直線に見えて不自然なので少し倒す。")]
        public float BeltTiltDeg = 24f;
        public float BeltYawDeg = -35f;
        public int BeltSeed = 20260818;
    }

    /// <summary>
    /// 空に大型天体（リング付きガス惑星・月 2 つ・破片帯）を実ジオメトリで置き、
    /// 自転・公転させるコンポーネント。
    ///
    /// 「空に何もない」の正体は、点（星）と線（流れ星）しか無く<b>面積を持つものが一つも無い</b>ことなので、
    /// ここが足すのは面積のある常設物だけ。稀に起きる出来事は <see cref="SkyEventDirector"/> が担当する。
    ///
    /// ■ 置き場所と当たり判定の約束（守らないと別の機能が壊れる）
    ///
    /// - <b>このオブジェクトは惑星ルートの子にしない。</b><see cref="PlanetDistantView"/> が遠景モード中に
    ///   惑星ルート配下の Behaviour とコライダーを一括で止めるため、子にすると惑星間移動のたびに
    ///   空から天体が消える。シーン直下に置くこと。
    /// - <b>生成する天体にコライダーを一切付けない。</b>
    ///   <c>UIcanvasCtrl.BuildMode</c> の配置レイは距離無限で飛ぶので、空の天体に当たると
    ///   その座標が建築物のスナップ先として採用され、セーブに誤った配置が書き込まれる。
    ///   描画だけならコライダーは要らない。
    /// - レイヤーは Default(0) のまま。メインカメラのカリングマスクに含まれている数少ないレイヤーで、
    ///   新規レイヤーを足すと ProjectSettings とカメラ側のマスク両方を触ることになる。
    ///
    /// ■ 描画
    ///
    /// 球は 1 個のアイコスフィアを全天体で使い回し、大きさは Transform のスケールで付ける。
    /// 色や模様は <see cref="MaterialPropertyBlock"/> で差し替えるので、マテリアルは全天体で 2 枚
    /// （本体用・リング用）しか使わない。マテリアル側の値を直接書き換えると全天体に効いてしまう。
    ///
    /// 影は落とさず受けもしない（<see cref="ShadowCastingMode.Off"/>）。太陽との位置関係による
    /// 昼夜と食はシェーダーが自前で計算するので、Unity のライティングには一切依存しない。
    ///
    /// ⚠️ <c>allowOcclusionWhenDynamic = false</c> を必ず立てる。このプロジェクトのオクルージョン
    ///    ベイクは手続き地形と噛み合わず、視点によって物が消える事故を過去に起こしている。
    /// </summary>
    public class SkyCelestialBodies : MonoBehaviour
    {
        /// <summary>太陽へ向かう単位ベクトル。本体シェーダーとリングシェーダーが共有する。</summary>
        static readonly int k_SkySunDir = Shader.PropertyToID("_SkySunDir");

        static readonly int k_BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int k_NightColor = Shader.PropertyToID("_NightColor");
        static readonly int k_Terminator = Shader.PropertyToID("_Terminator");
        static readonly int k_BandColor = Shader.PropertyToID("_BandColor");
        static readonly int k_BandCount = Shader.PropertyToID("_BandCount");
        static readonly int k_BandStrength = Shader.PropertyToID("_BandStrength");
        static readonly int k_BandWarp = Shader.PropertyToID("_BandWarp");
        static readonly int k_NoiseColor = Shader.PropertyToID("_NoiseColor");
        static readonly int k_NoiseStrength = Shader.PropertyToID("_NoiseStrength");
        static readonly int k_NoiseScale = Shader.PropertyToID("_NoiseScale");
        static readonly int k_CraterStrength = Shader.PropertyToID("_CraterStrength");
        static readonly int k_CraterScale = Shader.PropertyToID("_CraterScale");
        static readonly int k_RimColor = Shader.PropertyToID("_RimColor");
        static readonly int k_RimPower = Shader.PropertyToID("_RimPower");
        static readonly int k_RimStrength = Shader.PropertyToID("_RimStrength");
        static readonly int k_Brightness = Shader.PropertyToID("_Brightness");
        static readonly int k_UseVertexColor = Shader.PropertyToID("_UseVertexColor");
        static readonly int k_EclipseCaster0 = Shader.PropertyToID("_EclipseCaster0");
        static readonly int k_EclipseCaster1 = Shader.PropertyToID("_EclipseCaster1");
        static readonly int k_EclipseDarkness = Shader.PropertyToID("_EclipseDarkness");

        static readonly int k_InnerColor = Shader.PropertyToID("_InnerColor");
        static readonly int k_OuterColor = Shader.PropertyToID("_OuterColor");
        static readonly int k_Opacity = Shader.PropertyToID("_Opacity");
        static readonly int k_GapCount = Shader.PropertyToID("_GapCount");
        static readonly int k_GapContrast = Shader.PropertyToID("_GapContrast");
        static readonly int k_GapSeed = Shader.PropertyToID("_GapSeed");

        /// <summary>_SkySunDir を止めるときに戻す値。0 ベクトルにすると normalize が NaN になる。</summary>
        static readonly Vector4 k_DefaultSunDir = new Vector4(0f, 1f, 0f, 0f);

        [Header("参照")]
        [Tooltip("天体本体のマテリアル。SkyCelestialBody.shader を割り当てる。全天体で共有する。")]
        [SerializeField] Material m_BodyMaterial;

        [Tooltip("リングのマテリアル。SkyPlanetRing.shader を割り当てる。")]
        [SerializeField] Material m_RingMaterial;

        [Tooltip("太陽役のディレクショナルライト。未設定ならシーンから最初の有効なものを拾う。")]
        [SerializeField] Light m_SunLight;

        [Header("メッシュ品質")]
        [Tooltip("球の分割回数。4 で 2562 頂点。大きく映るので 3 未満だと輪郭のカクつきが見える。")]
        [Range(1, 5)] [SerializeField] int m_SphereSubdivisions = 4;

        [Tooltip("リングの周方向の分割数。")]
        [Range(32, 512)] [SerializeField] int m_RingSegments = 192;

        [Header("天体")]
        [SerializeField]
        List<SkyBodyDef> m_Bodies = new List<SkyBodyDef>
        {
            // ── リング付きガス惑星。空の主役。見かけの直径は 2*atan(180/1500) ≒ 13.7 度 ──
            new SkyBodyDef
            {
                Name = "GasGiant",
                Shape = SkyBodyShape.Sphere,
                AzimuthDeg = 40f, ElevationDeg = 28f, Distance = 1500f, Radius = 180f,
                OrbitMode = SkyBodyOrbitMode.Fixed,
                SpinAxis = new Vector3(0.12f, 1f, 0.05f), SpinPeriodSec = 620f,
                BaseColor = new Color(0.76f, 0.55f, 0.34f),
                NightColor = new Color(0.05f, 0.04f, 0.09f),
                Terminator = 0.30f,
                BandColor = new Color(0.44f, 0.25f, 0.19f),
                BandCount = 11f, BandStrength = 0.62f, BandWarp = 0.42f,
                NoiseColor = new Color(0.92f, 0.78f, 0.58f),
                NoiseStrength = 0.28f, NoiseScale = 4.5f,
                CraterStrength = 0f,
                RimColor = new Color(0.52f, 0.66f, 1f), RimPower = 3.2f, RimStrength = 1.1f,
                Brightness = 1f,
                ReceivesEclipse = true, CastsEclipse = true,
                HasRing = true,
                RingInnerScale = 1.45f, RingOuterScale = 2.4f,
                RingTiltDeg = 17f, RingYawDeg = 28f,
                RingInnerColor = new Color(0.55f, 0.45f, 0.36f),
                RingOuterColor = new Color(0.86f, 0.80f, 0.70f),
                RingOpacity = 0.72f, RingGapCount = 7f, RingGapContrast = 0.85f,
                RingBrightness = 1f,
            },

            // ── 大きい方の月。ワールド原点を回り、ガス惑星の手前を定期的に横切る ──
            // 軌道面がガス惑星の方向を含むよう軸を導出するので、必ず通過が起きる。
            new SkyBodyDef
            {
                Name = "MoonLarge",
                Shape = SkyBodyShape.Sphere,
                AzimuthDeg = 40f, ElevationDeg = 28f, Distance = 900f, Radius = 42f,
                OrbitMode = SkyBodyOrbitMode.AroundWorldOrigin,
                OrbitPeriodSec = 900f, OrbitPhaseDeg = 118f,
                OrbitAxisMode = SkyBodyOrbitAxisMode.PerpendicularToBaseDirAndUp,
                SpinAxis = new Vector3(0f, 1f, 0.2f), SpinPeriodSec = 900f,
                BaseColor = new Color(0.66f, 0.64f, 0.62f),
                NightColor = new Color(0.03f, 0.035f, 0.06f),
                Terminator = 0.12f,
                BandStrength = 0f, BandCount = 0f,
                NoiseColor = new Color(0.78f, 0.75f, 0.72f),
                NoiseStrength = 0.30f, NoiseScale = 7f,
                CraterStrength = 0.85f, CraterScale = 11f,
                RimColor = new Color(0.40f, 0.50f, 0.72f), RimPower = 5f, RimStrength = 0.45f,
                Brightness = 1f,
                ReceivesEclipse = true, CastsEclipse = true,
                HasRing = false,
            },

            // ── ガス惑星を回る小さい月。軌道面が太陽方向を含むので、惑星面に影の円盤が走る（＝食） ──
            new SkyBodyDef
            {
                Name = "MoonSmall",
                Shape = SkyBodyShape.Sphere,
                AzimuthDeg = 40f, ElevationDeg = 28f, Distance = 1500f, Radius = 26f,
                OrbitMode = SkyBodyOrbitMode.AroundParent, ParentIndex = 0,
                // ⚠️ この半径は上下から挟まれている。66 時間ぶんの走査による実測値:
                //      430 … リング外周(180×2.4＝432)とほぼ同じで、周回のたびに月がリング面を突き抜ける
                //      480 … 月同士のギャップ 52.1m / リング面から 145.3m（月半径 26 に対して両方とも余裕あり）
                //      560 … リングは避けられるが、今度は MoonLarge と 27.7m めり込む
                //    リングだけ見て広げると月同士がぶつかる。動かすときは必ず両方を測ること。
                OrbitRadius = 480f, OrbitPeriodSec = 262f, OrbitPhaseDeg = 35f,
                OrbitAxisMode = SkyBodyOrbitAxisMode.PerpendicularToSunAndParent,
                SpinAxis = new Vector3(0.3f, 1f, 0f), SpinPeriodSec = 262f,
                BaseColor = new Color(0.58f, 0.55f, 0.58f),
                NightColor = new Color(0.03f, 0.03f, 0.05f),
                Terminator = 0.10f,
                BandStrength = 0f, BandCount = 0f,
                NoiseColor = new Color(0.72f, 0.68f, 0.70f),
                NoiseStrength = 0.26f, NoiseScale = 9f,
                CraterStrength = 0.7f, CraterScale = 16f,
                RimColor = new Color(0.45f, 0.52f, 0.70f), RimPower = 5f, RimStrength = 0.35f,
                Brightness = 1f,
                ReceivesEclipse = true, CastsEclipse = true,
                HasRing = false,
            },

            // ── 惑星をぐるりと囲む破片帯。地平線から地平線へ弧を描いて空を横切る ──
            new SkyBodyDef
            {
                Name = "DebrisBelt",
                Shape = SkyBodyShape.DebrisBelt,
                Distance = 0f, Radius = 1f,
                OrbitMode = SkyBodyOrbitMode.Fixed,
                SpinAxis = Vector3.up, SpinPeriodSec = 5400f,
                BaseColor = new Color(0.60f, 0.56f, 0.52f),
                // 岩は小さいので真っ黒だと帯が「切れて」見える。夜側にも下限の明るさを持たせる
                NightColor = new Color(0.07f, 0.07f, 0.10f),
                Terminator = 0.45f,
                BandStrength = 0f, BandCount = 0f,
                NoiseStrength = 0f,
                CraterStrength = 0f,
                RimColor = new Color(0.40f, 0.50f, 0.70f), RimPower = 4f, RimStrength = 0.4f,
                Brightness = 1.15f,
                // 帯の岩まで食の対象にすると計算だけ増えて絵に出ないので切る
                ReceivesEclipse = false, CastsEclipse = false,
                HasRing = false,
                BeltMajorRadius = 2200f, BeltThickness = 150f, BeltRockCount = 380,
                BeltRockSizeMin = 9f, BeltRockSizeMax = 30f,
                BeltTiltDeg = 24f, BeltYawDeg = -35f, BeltSeed = 20260818,
            },
        };

        /// <summary>生成した天体のランタイム状態。<see cref="m_Bodies"/> と同じ並び。</summary>
        class BodyRuntime
        {
            public SkyBodyDef Def;

            /// <summary>位置と大きさだけを持つ入れ物。<b>自転させない。</b></summary>
            public Transform Root;

            /// <summary>
            /// 自転する本体メッシュ。
            /// ⚠️ リングを Root ではなくこちらの子にすると、自転軸とリング面が一致していないぶん
            ///    リングの傾きが自転周期で揺れる。リングは必ず Root 直下に置くこと。
            /// </summary>
            public Transform Spin;

            public Renderer BodyRenderer;
            public MaterialPropertyBlock BodyBlock;
            public Renderer RingRenderer;
            public MaterialPropertyBlock RingBlock;
            public Vector3 BaseDir;
            public Vector3 OrbitAxis;
            /// <summary>公転の基準となる方向（軸まわりに回す元のベクトル）。</summary>
            public Vector3 OrbitStartDir;
            public Vector3 WorldPosition;
            public float WorldRadius;
        }

        readonly List<BodyRuntime> m_Runtime = new List<BodyRuntime>();
        readonly List<Mesh> m_OwnedMeshes = new List<Mesh>();

        Mesh m_SphereMesh;
        CancellationTokenSource m_Cts;
        float m_Elapsed;
        bool m_Built;

        /// <summary>太陽へ向かう単位ベクトル。ライトが無ければ真上を返す。</summary>
        public Vector3 SunDirection
        {
            get
            {
                if (m_SunLight != null) return -m_SunLight.transform.forward;
                return Vector3.up;
            }
        }

        /// <summary>生成済みの天体の数。</summary>
        public int BodyCount => m_Runtime.Count;

        /// <summary>指定した天体の現在のワールド座標を返す。範囲外なら原点。</summary>
        public Vector3 GetBodyWorldPosition(int index)
        {
            if (index < 0 || index >= m_Runtime.Count) return Vector3.zero;
            return m_Runtime[index].WorldPosition;
        }

        /// <summary>指定した天体のワールド半径を返す。範囲外なら 0。</summary>
        public float GetBodyWorldRadius(int index)
        {
            if (index < 0 || index >= m_Runtime.Count) return 0f;
            return m_Runtime[index].WorldRadius;
        }

        void OnEnable()
        {
            ResolveSunLight();
            // ⚠️ 何より先にグローバルを入れておく。0 のままだとシェーダーの normalize が NaN を出す。
            Shader.SetGlobalVector(k_SkySunDir, SunDirection);

            // ⚠️ 成功したときだけ立てる。失敗しても立てると、マテリアルを差し直して
            //    無効化→有効化しても二度と組み直されず、天体が永久に出ないままになる
            if (!m_Built)
                m_Built = Build();

            SetChildrenActive(true);

            m_Cts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
            RunAnimationLoopAsync(m_Cts.Token).Forget();
        }

        void OnDisable()
        {
            m_Cts?.Cancel();
            m_Cts?.Dispose();
            m_Cts = null;

            SetChildrenActive(false);

            // ⚠️ グローバルは戻す。Editor はドメインリロードを切ってあるので、
            //    残したままだと次の Play に前回の値が持ち越される。
            Shader.SetGlobalVector(k_SkySunDir, k_DefaultSunDir);
        }

        void OnDestroy()
        {
            foreach (Mesh mesh in m_OwnedMeshes)
            {
                if (mesh == null) continue;
                if (Application.isPlaying) Destroy(mesh);
                else DestroyImmediate(mesh);
            }
            m_OwnedMeshes.Clear();
            m_SphereMesh = null;
        }

        void SetChildrenActive(bool active)
        {
            foreach (BodyRuntime rt in m_Runtime)
            {
                if (rt.Root != null) rt.Root.gameObject.SetActive(active);
            }
        }

        void ResolveSunLight()
        {
            if (m_SunLight != null && m_SunLight.isActiveAndEnabled) return;

            if (RenderSettings.sun != null && RenderSettings.sun.isActiveAndEnabled)
            {
                m_SunLight = RenderSettings.sun;
                return;
            }

            foreach (Light light in FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (light.type != LightType.Directional) continue;
                m_SunLight = light;
                return;
            }

            Debug.LogWarning("[SkyCelestialBodies] 太陽役のディレクショナルライトが見つかりません。真上から照らします。");
        }

        // ---- 生成 ----

        /// <summary>天体を生成する。生成できたら true。</summary>
        bool Build()
        {
            if (m_BodyMaterial == null)
            {
                Debug.LogError("[SkyCelestialBodies] 本体マテリアルが未設定です。天体を生成しません。");
                return false;
            }

            m_SphereMesh = BuildIcoSphere(m_SphereSubdivisions);
            m_SphereMesh.name = "SkyBody_IcoSphere";
            m_OwnedMeshes.Add(m_SphereMesh);

            for (int i = 0; i < m_Bodies.Count; i++)
            {
                SkyBodyDef def = m_Bodies[i];
                if (def == null) continue;

                var rt = new BodyRuntime { Def = def };

                var root = new GameObject(string.IsNullOrEmpty(def.Name) ? $"SkyBody{i}" : def.Name);
                root.transform.SetParent(transform, false);
                root.layer = gameObject.layer;
                rt.Root = root.transform;

                Mesh mesh;
                if (def.Shape == SkyBodyShape.DebrisBelt)
                {
                    mesh = BuildDebrisBelt(def);
                    mesh.name = $"SkyBody_{def.Name}_Belt";
                    m_OwnedMeshes.Add(mesh);
                    // 帯は生成時点でワールド寸法を持っているのでスケールしない
                    root.transform.localScale = Vector3.one;
                }
                else
                {
                    mesh = m_SphereMesh;
                    root.transform.localScale = Vector3.one * Mathf.Max(0.01f, def.Radius);
                }

                // 自転はこの子だけに掛ける。リングは Root 直下なので巻き添えにならない
                var spin = new GameObject("Mesh");
                spin.transform.SetParent(root.transform, false);
                spin.layer = root.layer;
                rt.Spin = spin.transform;

                var filter = spin.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;

                var renderer = spin.AddComponent<MeshRenderer>();
                ConfigureRenderer(renderer);
                renderer.sharedMaterial = m_BodyMaterial;
                rt.BodyRenderer = renderer;

                rt.BodyBlock = new MaterialPropertyBlock();
                ApplyBodyAppearance(rt);

                rt.BaseDir = DirectionFromAngles(def.AzimuthDeg, def.ElevationDeg);
                rt.WorldRadius = def.Shape == SkyBodyShape.DebrisBelt ? 0f : Mathf.Max(0.01f, def.Radius);

                if (def.HasRing && def.Shape == SkyBodyShape.Sphere)
                    BuildRing(rt, def, root.transform);

                m_Runtime.Add(rt);
            }

            // 公転軸は太陽方向・親天体の位置に依存するので、全天体を作ってから決める
            ResolveOrbits();
            UpdateBodies(0f);
            return true;
        }

        void ConfigureRenderer(Renderer renderer)
        {
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            // ⚠️ 古いオクルージョンベイクで視点によって消えるのを避ける（手続き地形と噛み合っていない）
            renderer.allowOcclusionWhenDynamic = false;
        }

        void ApplyBodyAppearance(BodyRuntime rt)
        {
            SkyBodyDef def = rt.Def;
            MaterialPropertyBlock block = rt.BodyBlock;

            block.SetColor(k_BaseColor, def.BaseColor);
            block.SetColor(k_NightColor, def.NightColor);
            block.SetFloat(k_Terminator, def.Terminator);
            block.SetColor(k_BandColor, def.BandColor);
            block.SetFloat(k_BandCount, def.BandCount);
            block.SetFloat(k_BandStrength, def.BandStrength);
            block.SetFloat(k_BandWarp, def.BandWarp);
            block.SetColor(k_NoiseColor, def.NoiseColor);
            block.SetFloat(k_NoiseStrength, def.NoiseStrength);
            block.SetFloat(k_NoiseScale, def.NoiseScale);
            block.SetFloat(k_CraterStrength, def.CraterStrength);
            block.SetFloat(k_CraterScale, def.CraterScale);
            block.SetColor(k_RimColor, def.RimColor);
            block.SetFloat(k_RimPower, def.RimPower);
            block.SetFloat(k_RimStrength, def.RimStrength);
            block.SetFloat(k_Brightness, def.Brightness);
            block.SetFloat(k_UseVertexColor, def.Shape == SkyBodyShape.DebrisBelt ? 1f : 0f);
            // ⚠️ ここを抜かすとこの値だけマテリアル既定値に依存し、天体ごとに変えられない
            //    ＝「値の権威は C# の初期化子」という他のプロパティとの約束が崩れる
            block.SetFloat(k_EclipseDarkness, def.EclipseDarkness);
            block.SetVector(k_EclipseCaster0, Vector4.zero);
            block.SetVector(k_EclipseCaster1, Vector4.zero);

            rt.BodyRenderer.SetPropertyBlock(block);
        }

        void BuildRing(BodyRuntime rt, SkyBodyDef def, Transform parent)
        {
            if (m_RingMaterial == null)
            {
                Debug.LogWarning($"[SkyCelestialBodies] リングマテリアルが未設定のため {def.Name} のリングを省略します。");
                return;
            }

            float inner = Mathf.Max(1.01f, def.RingInnerScale);
            float outer = Mathf.Max(inner + 0.05f, def.RingOuterScale);

            Mesh mesh = BuildAnnulus(inner, outer, m_RingSegments, 6);
            mesh.name = $"SkyBody_{def.Name}_Ring";
            m_OwnedMeshes.Add(mesh);

            var ringObj = new GameObject($"{def.Name}_Ring");
            // ⚠️ 親（本体）は半径ぶんスケールされているので、リングは localScale 1 のままで
            //    「本体半径の inner〜outer 倍」になる。ここでスケールを掛け直すと二重に効く。
            ringObj.transform.SetParent(parent, false);
            ringObj.layer = parent.gameObject.layer;
            ringObj.transform.localRotation = Quaternion.Euler(def.RingTiltDeg, def.RingYawDeg, 0f);

            var filter = ringObj.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            var renderer = ringObj.AddComponent<MeshRenderer>();
            ConfigureRenderer(renderer);
            renderer.sharedMaterial = m_RingMaterial;
            rt.RingRenderer = renderer;

            rt.RingBlock = new MaterialPropertyBlock();
            rt.RingBlock.SetColor(k_InnerColor, def.RingInnerColor);
            rt.RingBlock.SetColor(k_OuterColor, def.RingOuterColor);
            rt.RingBlock.SetFloat(k_Opacity, def.RingOpacity);
            rt.RingBlock.SetFloat(k_GapCount, def.RingGapCount);
            rt.RingBlock.SetFloat(k_GapContrast, def.RingGapContrast);
            rt.RingBlock.SetFloat(k_GapSeed, 3.7f);
            rt.RingBlock.SetFloat(k_Brightness, def.RingBrightness);
            rt.RingBlock.SetVector(k_EclipseCaster0, Vector4.zero);
            renderer.SetPropertyBlock(rt.RingBlock);
        }

        /// <summary>
        /// 公転軸と公転の基準方向を決める。
        /// 軸の導出モードは太陽方向・親天体の方向に依存するので、全天体の生成後に一度だけ呼ぶ。
        /// </summary>
        void ResolveOrbits()
        {
            Vector3 sunDir = SunDirection.normalized;

            for (int i = 0; i < m_Runtime.Count; i++)
            {
                BodyRuntime rt = m_Runtime[i];
                SkyBodyDef def = rt.Def;

                Vector3 axis;
                switch (def.OrbitAxisMode)
                {
                    case SkyBodyOrbitAxisMode.PerpendicularToSunAndParent:
                    {
                        Vector3 parentDir = ResolveParentDirection(i);
                        axis = Vector3.Cross(sunDir, parentDir);
                        break;
                    }
                    case SkyBodyOrbitAxisMode.PerpendicularToBaseDirAndUp:
                        axis = Vector3.Cross(rt.BaseDir, Vector3.up);
                        break;
                    default:
                        axis = def.OrbitAxis;
                        break;
                }

                if (axis.sqrMagnitude < 1e-6f)
                {
                    // 平行で外積が潰れた場合の保険。無音で軸が 0 になると公転が止まって原因が分からない
                    Debug.LogWarning($"[SkyCelestialBodies] {def.Name} の公転軸が退化したため Vector3.up で代用します。");
                    axis = Vector3.up;
                }
                rt.OrbitAxis = axis.normalized;

                // 公転の基準方向は軸に直交させておく。基準方向が軸から傾いていると円錐運動になり、
                // 「必ず親天体の前を通る」という軌道面の保証が崩れる。
                Vector3 start = Vector3.ProjectOnPlane(rt.BaseDir, rt.OrbitAxis);
                if (start.sqrMagnitude < 1e-6f)
                    start = Vector3.ProjectOnPlane(Vector3.forward, rt.OrbitAxis);
                if (start.sqrMagnitude < 1e-6f)
                    start = Vector3.ProjectOnPlane(Vector3.right, rt.OrbitAxis);
                rt.OrbitStartDir = start.normalized;
            }
        }

        /// <summary>公転軸の導出に使う「親天体の方向」。親が無ければ自分の基準方向。</summary>
        Vector3 ResolveParentDirection(int index)
        {
            BodyRuntime rt = m_Runtime[index];
            int parent = rt.Def.ParentIndex;
            if (parent >= 0 && parent < m_Runtime.Count && parent != index)
                return m_Runtime[parent].BaseDir;
            return rt.BaseDir;
        }

        // ---- 毎フレームの更新 ----

        async UniTaskVoid RunAnimationLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    // 描画直前に位置を確定させたいので LateUpdate 相当のタイミングで回す
                    await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, token);
                    m_Elapsed += Time.deltaTime;
                    UpdateBodies(m_Elapsed);
                }
            }
            catch (OperationCanceledException)
            {
                // 破棄・無効化時の正常終了
            }
        }

        void UpdateBodies(float elapsed)
        {
            if (m_Runtime.Count == 0) return;

            Vector3 sunDir = SunDirection.normalized;
            Shader.SetGlobalVector(k_SkySunDir, sunDir);

            // 1) 位置と姿勢。親を参照する天体があるので、配列の順に確定させる
            for (int i = 0; i < m_Runtime.Count; i++)
            {
                BodyRuntime rt = m_Runtime[i];
                SkyBodyDef def = rt.Def;
                if (rt.Root == null) continue;

                Vector3 position;
                switch (def.OrbitMode)
                {
                    case SkyBodyOrbitMode.AroundWorldOrigin:
                    {
                        Vector3 dir = OrbitDirection(rt, elapsed);
                        position = dir * def.Distance;
                        break;
                    }
                    case SkyBodyOrbitMode.AroundParent:
                    {
                        Vector3 center = Vector3.zero;
                        if (def.ParentIndex >= 0 && def.ParentIndex < m_Runtime.Count && def.ParentIndex != i)
                            center = m_Runtime[def.ParentIndex].WorldPosition;
                        Vector3 dir = OrbitDirection(rt, elapsed);
                        position = center + dir * def.OrbitRadius;
                        break;
                    }
                    default:
                        position = rt.BaseDir * def.Distance;
                        break;
                }

                rt.WorldPosition = position;
                rt.Root.position = position;

                if (def.SpinPeriodSec > 0.0001f && rt.Spin != null)
                {
                    float spinDeg = elapsed * 360f / def.SpinPeriodSec;
                    Vector3 axis = def.SpinAxis.sqrMagnitude < 1e-6f ? Vector3.up : def.SpinAxis.normalized;
                    rt.Spin.localRotation = Quaternion.AngleAxis(spinDeg, axis);
                }
            }

            // 2) 食。位置が全部確定してから解く
            for (int i = 0; i < m_Runtime.Count; i++)
            {
                BodyRuntime rt = m_Runtime[i];
                if (rt.BodyRenderer == null) continue;

                if (rt.Def.ReceivesEclipse)
                {
                    FindEclipseCasters(i, sunDir, out Vector4 caster0, out Vector4 caster1);
                    rt.BodyBlock.SetVector(k_EclipseCaster0, caster0);
                    rt.BodyBlock.SetVector(k_EclipseCaster1, caster1);
                    rt.BodyRenderer.SetPropertyBlock(rt.BodyBlock);
                }

                // リングは所有者本体の影を受ける。これが無いとリングが平坦に見える
                if (rt.RingRenderer != null && rt.RingBlock != null)
                {
                    rt.RingBlock.SetVector(k_EclipseCaster0,
                        new Vector4(rt.WorldPosition.x, rt.WorldPosition.y, rt.WorldPosition.z, rt.WorldRadius));
                    rt.RingRenderer.SetPropertyBlock(rt.RingBlock);
                }
            }
        }

        Vector3 OrbitDirection(BodyRuntime rt, float elapsed)
        {
            SkyBodyDef def = rt.Def;
            float angle = def.OrbitPhaseDeg;
            if (def.OrbitPeriodSec > 0.0001f)
                angle += elapsed * 360f / def.OrbitPeriodSec;
            return Quaternion.AngleAxis(angle, rt.OrbitAxis) * rt.OrbitStartDir;
        }

        /// <summary>
        /// <paramref name="index"/> の天体に影を落としている天体を、効きの強い順に最大 2 つ返す。
        /// 判定は「太陽方向へ伸ばした円柱に入っているか」で、シェーダー側と同じ考え方。
        /// </summary>
        void FindEclipseCasters(int index, Vector3 sunDir, out Vector4 caster0, out Vector4 caster1)
        {
            caster0 = Vector4.zero;
            caster1 = Vector4.zero;

            BodyRuntime receiver = m_Runtime[index];
            float bestScore0 = float.MaxValue;
            float bestScore1 = float.MaxValue;

            for (int i = 0; i < m_Runtime.Count; i++)
            {
                if (i == index) continue;

                BodyRuntime other = m_Runtime[i];
                if (!other.Def.CastsEclipse) continue;
                if (other.WorldRadius <= 0.0001f) continue;

                Vector3 toCaster = other.WorldPosition - receiver.WorldPosition;
                float along = Vector3.Dot(toCaster, sunDir);
                // 太陽と反対側に居るなら影は落ちない
                if (along <= 0f) continue;

                Vector3 perp = toCaster - sunDir * along;
                float d = perp.magnitude;
                // 受け側の球に一切掛からないなら候補から外す
                if (d > other.WorldRadius * 1.25f + receiver.WorldRadius) continue;

                var value = new Vector4(other.WorldPosition.x, other.WorldPosition.y, other.WorldPosition.z,
                    other.WorldRadius);

                // 中心に近いほど濃い影
                if (d < bestScore0)
                {
                    bestScore1 = bestScore0;
                    caster1 = caster0;
                    bestScore0 = d;
                    caster0 = value;
                }
                else if (d < bestScore1)
                {
                    bestScore1 = d;
                    caster1 = value;
                }
            }
        }

        // ---- メッシュ生成 ----

        static Vector3 DirectionFromAngles(float azimuthDeg, float elevationDeg)
        {
            float az = azimuthDeg * Mathf.Deg2Rad;
            float el = elevationDeg * Mathf.Deg2Rad;
            float cosEl = Mathf.Cos(el);
            return new Vector3(cosEl * Mathf.Sin(az), Mathf.Sin(el), cosEl * Mathf.Cos(az)).normalized;
        }

        /// <summary>半径 1 のアイコスフィアを作る。分割 4 で 2562 頂点 / 5120 三角形。</summary>
        static Mesh BuildIcoSphere(int subdivisions)
        {
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;

            var verts = new List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            for (int i = 0; i < verts.Count; i++) verts[i] = verts[i].normalized;

            var tris = new List<int>
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
                1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
                4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };

            var midpointCache = new Dictionary<long, int>();

            int GetMidpoint(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (midpointCache.TryGetValue(key, out int cached)) return cached;

                Vector3 mid = ((verts[a] + verts[b]) * 0.5f).normalized;
                verts.Add(mid);
                int newIndex = verts.Count - 1;
                midpointCache[key] = newIndex;
                return newIndex;
            }

            for (int s = 0; s < subdivisions; s++)
            {
                var next = new List<int>(tris.Count * 4);
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    int ab = GetMidpoint(a, b);
                    int bc = GetMidpoint(b, c);
                    int ca = GetMidpoint(c, a);

                    next.Add(a); next.Add(ab); next.Add(ca);
                    next.Add(b); next.Add(bc); next.Add(ab);
                    next.Add(c); next.Add(ca); next.Add(bc);
                    next.Add(ab); next.Add(bc); next.Add(ca);
                }
                tris = next;
            }

            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            // 単位球なので法線は位置そのもの
            mesh.SetNormals(new List<Vector3>(verts));
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// XZ 平面の円環メッシュ。uv.x = 内周 0 → 外周 1、uv.y = 周方向。
        /// 両面から見るのでシェーダー側は Cull Off にしてある。
        /// </summary>
        static Mesh BuildAnnulus(float innerRadius, float outerRadius, int segments, int radialSteps)
        {
            segments = Mathf.Max(8, segments);
            radialSteps = Mathf.Max(1, radialSteps);

            int ringCount = radialSteps + 1;
            var verts = new Vector3[(segments + 1) * ringCount];
            var normals = new Vector3[verts.Length];
            var uvs = new Vector2[verts.Length];

            for (int r = 0; r < ringCount; r++)
            {
                float tr = (float)r / radialSteps;
                float radius = Mathf.Lerp(innerRadius, outerRadius, tr);
                for (int s = 0; s <= segments; s++)
                {
                    float ts = (float)s / segments;
                    float angle = ts * Mathf.PI * 2f;
                    int idx = r * (segments + 1) + s;
                    verts[idx] = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                    normals[idx] = Vector3.up;
                    uvs[idx] = new Vector2(tr, ts);
                }
            }

            var tris = new int[segments * radialSteps * 6];
            int ti = 0;
            for (int r = 0; r < radialSteps; r++)
            {
                for (int s = 0; s < segments; s++)
                {
                    int i0 = r * (segments + 1) + s;
                    int i1 = i0 + 1;
                    int i2 = i0 + (segments + 1);
                    int i3 = i2 + 1;

                    tris[ti++] = i0; tris[ti++] = i2; tris[ti++] = i1;
                    tris[ti++] = i1; tris[ti++] = i2; tris[ti++] = i3;
                }
            }

            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 破片帯。ワールド原点を中心にした輪の上に岩をばらまき、<b>1 枚のメッシュに焼く</b>。
        /// 岩ごとに GameObject を作るとドローコールが岩の数だけ増えるので、まとめてしまう。
        /// 色のゆらぎは頂点カラーに入れ、シェーダー側の _UseVertexColor で掛ける。
        /// </summary>
        static Mesh BuildDebrisBelt(SkyBodyDef def)
        {
            int rockCount = Mathf.Clamp(def.BeltRockCount, 1, 4000);
            Vector3[] unit = IcosahedronVertices();
            int[] unitTris = IcosahedronTriangles();

            var verts = new List<Vector3>(rockCount * unit.Length);
            var normals = new List<Vector3>(rockCount * unit.Length);
            var colors = new List<Color>(rockCount * unit.Length);
            var tris = new List<int>(rockCount * unitTris.Length);

            // ⚠️ Random.InitState でグローバル状態を触るので、必ず元の状態へ戻す。
            //    戻さないと他所のランダムが毎回同じ列になる。
            Random.State savedState = Random.state;
            Random.InitState(def.BeltSeed);

            Quaternion beltRotation = Quaternion.Euler(def.BeltTiltDeg, def.BeltYawDeg, 0f);

            for (int i = 0; i < rockCount; i++)
            {
                // ⚠️ 周方向を等間隔に置くと「数珠つなぎ」にしか見えない。隣を追い越すくらい
                //    大きく散らして、密なところと空いたところを作る。
                float angle = (i + Random.Range(-1.8f, 1.8f)) / rockCount * Mathf.PI * 2f;

                // 帯の内側ほど密になるよう、一様乱数を 2 つ足して三角分布にする
                float radialT = Random.value + Random.value - 1f;
                float radius = def.BeltMajorRadius + radialT * def.BeltThickness;
                float height = (Random.value + Random.value - 1f) * def.BeltThickness * 0.6f;

                Vector3 local = new Vector3(Mathf.Cos(angle) * radius, height, Mathf.Sin(angle) * radius);
                Vector3 center = beltRotation * local;

                float size = Random.Range(def.BeltRockSizeMin, def.BeltRockSizeMax);
                Quaternion rockRotation = Random.rotationUniform;
                // 岩を球にしないための軸ごとの潰し
                var stretch = new Vector3(
                    Random.Range(0.62f, 1.35f),
                    Random.Range(0.62f, 1.35f),
                    Random.Range(0.62f, 1.35f));

                float tint = Random.Range(0.55f, 1.25f);
                var color = new Color(tint, tint * Random.Range(0.94f, 1.02f), tint * Random.Range(0.88f, 1.02f), 1f);

                int baseIndex = verts.Count;
                for (int v = 0; v < unit.Length; v++)
                {
                    // 頂点ごとに少し揺らして岩肌にする
                    Vector3 jittered = unit[v] * Random.Range(0.72f, 1.15f);
                    Vector3 scaled = Vector3.Scale(jittered, stretch) * size;
                    Vector3 world = center + rockRotation * scaled;
                    verts.Add(world);
                    // ⚠️ 法線に stretch をそのまま掛けてはいけない。非一様スケールの法線変換は
                    //    逆転置＝各軸で割るほう。掛けると潰した方向の陰影が逆に出る。
                    var normal = new Vector3(
                        unit[v].x / stretch.x,
                        unit[v].y / stretch.y,
                        unit[v].z / stretch.z);
                    normals.Add((rockRotation * normal).normalized);
                    colors.Add(color);
                }

                for (int t = 0; t < unitTris.Length; t++)
                    tris.Add(baseIndex + unitTris[t]);
            }

            Random.state = savedState;

            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Vector3[] IcosahedronVertices()
        {
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            var v = new[]
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            for (int i = 0; i < v.Length; i++) v[i] = v[i].normalized;
            return v;
        }

        static int[] IcosahedronTriangles()
        {
            return new[]
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
                1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
                4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };
        }
    }
}
