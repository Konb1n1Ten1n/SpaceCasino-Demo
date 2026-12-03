#if UNITY_EDITOR

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 環状路（MainPath）に並べる街灯Aの配置を決める。
///
/// 舗装の上ではなく「舗装の外の素地」に立てる。舗装の幅は分岐部や Portal の
/// 張り出しで変わるので、固定オフセットではなく地形を実測して縁を求める。
/// 通路の左右へ交互に並べ、片側に素地が無い区間は反対側へ退避させる。
///
/// 数値は「Tools/SpaceCasino/Casino Planet Environment/街灯位置調整」ウィンドウから
/// 書き戻される。手で編集してもよい。
/// </summary>
public static class CasinoPlanetLampLayout
{
    public const string AreaName = "MainPath";
    public const string LampPrefabName = "SM_Lamp_Casino_A";

    /// <summary>配置した街灯インスタンスの名前（プレハブ資産名と同じになる）。</summary>
    public const string LampInstanceName = "pfb_" + LampPrefabName;

    /// <summary>街灯の取付点。FBX の空 GameObject。</summary>
    private const string LightMountName = "FX_Light_Casino_A";

    /// <summary>環状路の中心線の弧長（実測）。内周30m・外周88m、いずれも幅9m。</summary>
    private const float InnerLoopArc = 30f;
    private const float OuterLoopArc = 88f;

    /// <summary>
    /// 街灯を立ててよい地形面の名前。ここに無い面はすべて「舗装または縁石」として扱う。
    /// EdgeCurb / Outer_Surface を含めてはならない（惑星の外殻に街灯が刺さる）。
    /// </summary>
    private static readonly HashSet<string> BareSurfaceNames =
        new HashSet<string> { "Planet_Base", "PlantingBeds" };

    // <LampTuning>
    // このブロックは街灯位置調整ウィンドウが自動で書き換える。マーカー行は消さないこと。
    private const bool DefaultBuildInnerLoop = true;
    private const bool DefaultBuildOuterLoop = true;
    private const int DefaultSide = 0;
    private const int DefaultFacing = 0;
    private const float DefaultSpacing = 11f;
    private const float DefaultEdgeMargin = 1f;
    private const float DefaultClearRun = 1.6f;
    private const float DefaultSearchLimit = 8f;
    private const float DefaultBearingNudgeStep = 1.5f;
    private const int DefaultBearingNudgeMaxSteps = 8;
    private const float DefaultSink = 0.005f;
    // </LampTuning>

    /// <summary>通路のどちら側に立てるか。</summary>
    public enum SideMode
    {
        /// <summary>1本ごとに外側・内側を入れ替える。</summary>
        Alternate = 0,
        /// <summary>外周方向の素地だけに立てる。</summary>
        OuterOnly = 1,
        /// <summary>中央ハブ方向の素地だけに立てる。</summary>
        InnerOnly = 2,
    }

    /// <summary>灯体（ローカル +Z）をどちらへ向けるか。</summary>
    public enum FacingMode
    {
        /// <summary>通路の中心側（外側の街灯は極方向、内側の街灯は極と反対方向）。</summary>
        TowardPath = 0,
        /// <summary>通路と反対側。</summary>
        AwayFromPath = 1,
        /// <summary>常に極（中央ハブ）方向。</summary>
        TowardPole = 2,
    }

    /// <summary>街灯配置の調整値。</summary>
    public struct Settings
    {
        public bool BuildInnerLoop;
        public bool BuildOuterLoop;
        public SideMode Side;
        public FacingMode Facing;

        /// <summary>路心で測った街灯の間隔（m）。</summary>
        public float Spacing;

        /// <summary>舗装の縁から素地側へ離す距離（m）。</summary>
        public float EdgeMargin;

        /// <summary>「舗装を抜けた」と判定するために素地が連続して続くべき長さ（m）。</summary>
        public float ClearRun;

        /// <summary>路心から素地を探しに行く上限（m）。これを超えたら方位をずらして探し直す。</summary>
        public float SearchLimit;

        /// <summary>素地が見つからないときに方位をずらす刻み（度）。</summary>
        public float BearingNudgeStep;

        /// <summary>方位ずらしの最大回数。</summary>
        public int BearingNudgeMaxSteps;

        /// <summary>地表からどれだけ沈めるか（m）。浮きではなく接地側の誤差に倒すための値。</summary>
        public float Sink;

        /// <summary>ソースコードの定数から作った既定値。</summary>
        public static Settings Default => new Settings
        {
            BuildInnerLoop = DefaultBuildInnerLoop,
            BuildOuterLoop = DefaultBuildOuterLoop,
            Side = (SideMode)DefaultSide,
            Facing = (FacingMode)DefaultFacing,
            Spacing = DefaultSpacing,
            EdgeMargin = DefaultEdgeMargin,
            ClearRun = DefaultClearRun,
            SearchLimit = DefaultSearchLimit,
            BearingNudgeStep = DefaultBearingNudgeStep,
            BearingNudgeMaxSteps = DefaultBearingNudgeMaxSteps,
            Sink = DefaultSink,
        };
    }

    /// <summary>配置結果の内訳。ウィンドウの実測表示とログに使う。</summary>
    public struct Report
    {
        public int Placed;
        public int Outer;
        public int Inner;
        public int FellBack;
        public int Nudged;
        public int Failed;
        public float MaxOffsetFromPathCenter;
        public float NearestDecorationDistance;

        public override string ToString()
        {
            return $"配置 {Placed} 基（外側 {Outer} / 内側 {Inner}）/ "
                 + $"反対側へ退避 {FellBack} / 方位ずらし {Nudged} / 失敗 {Failed} / "
                 + $"路心からの最大ずれ {MaxOffsetFromPathCenter:F1}m / "
                 + $"最近接の既存装飾 {NearestDecorationDistance:F2}m";
        }
    }

    // ── 地形サンプリングで除外するルート（配置済みの装飾と散布物）──
    private static Transform s_environmentRoot;
    private static Transform s_scatterRoot;
    private static Vector3 s_planetCenter;

    /// <summary>
    /// MainPath の街灯Aをすべて作り直す。既存の街灯だけを消し、他の装飾には触れない。
    /// </summary>
    public static Report Rebuild(Settings settings)
    {
        var report = new Report { NearestDecorationDistance = float.PositiveInfinity };
        if (!TryPrepare()) return report;

        Transform areaRoot = CasinoPlanetEnvironmentBuilder.GetAreaRoot(AreaName);
        ClearLamps(areaRoot);

        var placed = new List<Transform>();
        if (settings.BuildInnerLoop) PlaceLoop(areaRoot, InnerLoopArc, settings, ref report, placed);
        if (settings.BuildOuterLoop) PlaceLoop(areaRoot, OuterLoopArc, settings, ref report, placed);

        report.NearestDecorationDistance = MeasureNearestDecoration(areaRoot, placed);
        return report;
    }

    /// <summary>MainPath 配下の街灯Aだけを削除する。</summary>
    public static void ClearLamps(Transform areaRoot)
    {
        if (areaRoot == null) return;
        for (int i = areaRoot.childCount - 1; i >= 0; i--)
        {
            Transform child = areaRoot.GetChild(i);
            if (!child.name.StartsWith(LampInstanceName)) continue;
            Undo.DestroyObjectImmediate(child.gameObject);
        }
    }

    /// <summary>惑星ルートと除外ルートを掴む。エディット中は SyncTransforms が要る。</summary>
    private static bool TryPrepare()
    {
        GameObject planetRoot = HomeSceneHierarchy.FindActive("/PlanetCasino_Terrain");
        if (planetRoot == null)
        {
            Debug.LogError("[CasinoPlanetLampLayout] PlanetCasino_Terrain が見つかりません。");
            return false;
        }

        s_planetCenter = planetRoot.transform.position;
        s_environmentRoot = planetRoot.transform.Find("Environment");
        s_scatterRoot = planetRoot.transform.Find("EnvScatter");

        // エディットモードでは Transform の変更が物理側へ自動反映されない。
        Physics.SyncTransforms();
        return true;
    }

    /// <summary>1本のループに街灯を並べる。</summary>
    private static void PlaceLoop(
        Transform areaRoot, float centerArc, Settings settings,
        ref Report report, List<Transform> placed)
    {
        float ringRadius = CasinoPlanetEnvironmentBuilder.PlanetRadius
                         * Mathf.Sin(centerArc / CasinoPlanetEnvironmentBuilder.PlanetRadius);
        float spacing = Mathf.Max(1f, settings.Spacing);
        int lampCount = Mathf.Max(1, Mathf.RoundToInt(2f * Mathf.PI * ringRadius / spacing));

        for (int i = 0; i < lampCount; i++)
        {
            float baseBearing = 360f * i / lampCount;
            int preferredSide = ResolvePreferredSide(settings.Side, i);

            if (!TryResolvePosition(
                    centerArc, baseBearing, preferredSide, settings,
                    out float bearing, out float lampArc, out int usedSide,
                    out bool fellBack, out bool nudged))
            {
                report.Failed++;
                continue;
            }

            Vector3 normal = CasinoPlanetEnvironmentBuilder.NormalFromArc(lampArc, bearing);
            if (!TrySampleGround(normal, out float groundRadius, out string _))
            {
                report.Failed++;
                continue;
            }

            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(
                normal, ResolveFacing(normal, usedSide, settings.Facing));

            GameObject lamp = CasinoPlanetEnvironmentBuilder.Place(
                areaRoot, LampPrefabName, normal, groundRadius - settings.Sink, yaw);
            if (lamp == null)
            {
                report.Failed++;
                continue;
            }

            AttachLampLight(lamp);
            placed.Add(lamp.transform);

            report.Placed++;
            if (usedSide > 0) report.Outer++; else report.Inner++;
            if (fellBack) report.FellBack++;
            if (nudged) report.Nudged++;
            report.MaxOffsetFromPathCenter =
                Mathf.Max(report.MaxOffsetFromPathCenter, Mathf.Abs(lampArc - centerArc));
        }
    }

    /// <summary>i 番目の街灯を本来どちら側へ置きたいか。+1 = 外周方向 / -1 = 極方向。</summary>
    private static int ResolvePreferredSide(SideMode mode, int index)
    {
        switch (mode)
        {
            case SideMode.OuterOnly: return +1;
            case SideMode.InnerOnly: return -1;
            default: return index % 2 == 0 ? +1 : -1;
        }
    }

    /// <summary>
    /// 街灯を立てられる位置を決める。
    /// ①希望する側 → ②反対側 → ③方位を左右にずらして①②を再試行、の順に探す。
    /// </summary>
    private static bool TryResolvePosition(
        float centerArc, float baseBearing, int preferredSide, Settings settings,
        out float bearing, out float lampArc, out int usedSide,
        out bool fellBack, out bool nudged)
    {
        int maxSteps = Mathf.Max(0, settings.BearingNudgeMaxSteps);
        for (int step = 0; step <= maxSteps; step++)
        {
            // step 0 は方位ずらし無し。以降は +step, -step の順に試す。
            for (int direction = 0; direction < 2; direction++)
            {
                if (step == 0 && direction == 1) continue;

                float candidateBearing =
                    baseBearing + (direction == 0 ? 1f : -1f) * step * settings.BearingNudgeStep;

                for (int attempt = 0; attempt < 2; attempt++)
                {
                    int side = attempt == 0 ? preferredSide : -preferredSide;
                    float edge = FindBareEdge(centerArc, candidateBearing, side, settings);
                    if (float.IsNaN(edge)) continue;

                    float arc = edge + side * settings.EdgeMargin;
                    if (!IsBare(CasinoPlanetEnvironmentBuilder.NormalFromArc(arc, candidateBearing)))
                    {
                        continue;
                    }

                    bearing = candidateBearing;
                    lampArc = arc;
                    usedSide = side;
                    fellBack = attempt == 1;
                    nudged = step > 0;
                    return true;
                }
            }
        }

        bearing = baseBearing;
        lampArc = centerArc;
        usedSide = preferredSide;
        fellBack = false;
        nudged = false;
        return false;
    }

    /// <summary>
    /// 路心から side 方向へ進み、素地が ClearRun m 続く最初の弧長を返す。見つからなければ NaN。
    ///
    /// 素地が1点だけ現れる場所（メッシュの継ぎ目や舗装の穴）で止まらないよう、
    /// 連続して素地であることを確かめてから縁と認める。
    /// </summary>
    private static float FindBareEdge(float centerArc, float bearing, int side, Settings settings)
    {
        const float sampleStep = 0.1f;
        float limit = Mathf.Max(sampleStep, settings.SearchLimit);
        float clearRun = Mathf.Max(0f, settings.ClearRun);

        for (float distance = sampleStep * 2f; distance <= limit; distance += sampleStep)
        {
            float arc = centerArc + side * distance;
            if (arc < 2f || arc > 99f) break;
            if (!IsBare(CasinoPlanetEnvironmentBuilder.NormalFromArc(arc, bearing))) continue;

            bool continuous = true;
            for (float ahead = sampleStep; ahead <= clearRun; ahead += sampleStep)
            {
                float probeArc = arc + side * ahead;
                if (probeArc < 2f || probeArc > 99f) { continuous = false; break; }
                if (IsBare(CasinoPlanetEnvironmentBuilder.NormalFromArc(probeArc, bearing))) continue;
                continuous = false;
                break;
            }

            if (continuous) return arc;
        }

        return float.NaN;
    }

    /// <summary>その方向の地形表面が素地かどうか。</summary>
    private static bool IsBare(Vector3 normal)
    {
        return TrySampleGround(normal, out float _, out string surface)
            && BareSurfaceNames.Contains(surface);
    }

    /// <summary>
    /// その方向の最も外側の地形表面の半径と名前を取る。
    ///
    /// 配置済みの装飾（Environment）と緑化の散布コライダー（EnvScatter / Greening）は
    /// 除外する。除外しないと、先に置いた柵や草の上に街灯が乗る。
    /// </summary>
    private static bool TrySampleGround(Vector3 normal, out float radius, out string surfaceName)
    {
        radius = 0f;
        surfaceName = string.Empty;

        Vector3 n = normal.normalized;
        RaycastHit[] hits = Physics.RaycastAll(new Ray(s_planetCenter + n * 130f, -n), 50f);
        float best = -1f;

        for (int i = 0; i < hits.Length; i++)
        {
            Transform hitTransform = hits[i].collider.transform;
            if (s_environmentRoot != null && hitTransform.IsChildOf(s_environmentRoot)) continue;
            if (s_scatterRoot != null && hitTransform.IsChildOf(s_scatterRoot)) continue;

            float hitRadius = (hits[i].point - s_planetCenter).magnitude;
            if (hitRadius <= best) continue;

            best = hitRadius;
            surfaceName = hits[i].collider.gameObject.name;
        }

        if (best < 0f) return false;
        radius = best;
        return true;
    }

    /// <summary>灯体を向ける先の接線方向。</summary>
    private static Vector3 ResolveFacing(Vector3 normal, int usedSide, FacingMode mode)
    {
        Vector3 towardPole = TowardPole(normal);
        switch (mode)
        {
            case FacingMode.TowardPole:
                return towardPole;
            case FacingMode.AwayFromPath:
                // 通路は外側の街灯から見て極方向にある。その逆を向く。
                return usedSide > 0 ? -towardPole : towardPole;
            default:
                return usedSide > 0 ? towardPole : -towardPole;
        }
    }

    /// <summary>その地点で極（Central Hub）へ向かう接線方向。</summary>
    private static Vector3 TowardPole(Vector3 normal)
    {
        Vector3 tangent = Vector3.ProjectOnPlane(Vector3.up, normal.normalized);
        return tangent.sqrMagnitude < 1e-8f ? Vector3.forward : tangent.normalized;
    }

    /// <summary>
    /// 街灯の取付点 FX_Light_Casino_A に実際の Light を付ける。
    /// FBX の FX_ Empty は取付位置を示すだけの空 GameObject なので、
    /// これを付けないと灯体は光って見えても周囲を一切照らさない。
    ///
    /// 本プロジェクトは GPU バウンドなので、影を切り範囲を絞って負荷を抑える
    /// （URP は Forward+ なので多数のローカルライトはクラスタ処理される）。
    /// </summary>
    private static void AttachLampLight(GameObject lamp)
    {
        // 可視ビームは実光源とは別物なので、Light の有無にかかわらず必ず付ける。
        CasinoPlanetLampBeam.AttachBeams(lamp);

        Transform mount = lamp.transform.Find(LightMountName);
        if (mount == null) return;
        if (mount.TryGetComponent<Light>(out _)) return;

        Light light = mount.gameObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1.000f, 0.710f, 0.353f);   // 灯体と同じ暖色 #FFB55A
        light.intensity = 2.2f;
        light.range = 9f;
        light.shadows = LightShadows.None;                 // GPU 負荷を抑えるため影は落とさない
        light.renderMode = LightRenderMode.Auto;
    }

    /// <summary>
    /// 置いた街灯から最も近い既存装飾までの距離。柵や標識に食い込んでいないかの確認に使う。
    /// レンダラーの境界で測る（原点同士だと4m部材の実距離が読めない）。
    /// </summary>
    private static float MeasureNearestDecoration(Transform areaRoot, List<Transform> placed)
    {
        if (placed.Count == 0 || s_environmentRoot == null) return float.PositiveInfinity;

        var bounds = new List<Bounds>();
        foreach (Transform area in s_environmentRoot)
        {
            foreach (Transform child in area)
            {
                if (child.parent == areaRoot && child.name.StartsWith(LampInstanceName)) continue;
                if (!child.TryGetComponent(out Renderer renderer)) continue;
                bounds.Add(renderer.bounds);
            }
        }

        float nearest = float.PositiveInfinity;
        for (int i = 0; i < placed.Count; i++)
        {
            Vector3 position = placed[i].position;
            for (int j = 0; j < bounds.Count; j++)
            {
                float distance = Vector3.Distance(position, bounds[j].ClosestPoint(position));
                if (distance < nearest) nearest = distance;
            }
        }

        return nearest;
    }
}

#endif
