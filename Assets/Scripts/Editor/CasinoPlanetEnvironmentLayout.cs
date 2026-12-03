#if UNITY_EDITOR

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// カジノ惑星の環境装飾レイアウト定義。エリア単位で「どこに何を置くか」を記述する。
/// 配置の計算そのものは CasinoPlanetEnvironmentBuilder が持つ。
///
/// 座標はすべて Unity シーンでの実測値に基づく。
/// Docs/CasinoPlanet_Terrain_Spec.md §6 の経度は地形が南北軸で鏡像になる前の値なので使わない。
/// </summary>
public static class CasinoPlanetEnvironmentLayout
{
    // ── 実測した設置半径（惑星中心 = PlanetCasino_Terrain の位置からの距離）──
    private const float RadiusCurbTop = 100.40f;   // EdgeCurb 天端。外周柵はここに載せる
    private const float RadiusPavement = 100.20f;  // MainPath / CentralHub の舗装上面

    // ── Main Path の実測寸法 ──
    // 連続した環状路は内周(弧長30m)と外周(弧長88m)の2本だけ。いずれも幅9m。
    // 放射連絡路は各エリアの階段までの短いスタブで、外周まで貫通しているのは南(経度-90°)のみ。
    private const float InnerLoopArc = 30f;
    private const float OuterLoopArc = 88f;

    /// <summary>各エリアが内周ループから分岐する経度（実測値）。</summary>
    private static readonly float[] AreaBearings = { 0f, 90f, 180f, -90f, 135f };

    /// <summary>
    /// 外周柵の run を分割する折れ角のしきい値。
    /// 下げすぎると run が短く分割されすぎて端数の丸めが効かなくなり、継ぎ目が
    /// 55cm 重なったり 81cm 空いたりする（12° で実測。間隔を伸縮させていた頃の値で、
    /// 現在は代わりに部材の伸縮率が上がって継ぎ目に段差が出る）。20° が実測での最良値。
    /// </summary>
    private const float CornerAngleThreshold = 20f;

    /// <summary>
    /// この曲率（度/m）を超える run では 4m ではなく 2m の柵部材を使う。
    /// 4m だと隣接モジュール間の向きの差が最大37.5°になり、縁石からもはみ出すため。
    /// </summary>
    private const float CurvatureShortModuleThreshold = 2.5f;

    // ─────────────────────────────────────────────────────────
    // エリア: Main Path / 外周柵
    // ─────────────────────────────────────────────────────────

    [MenuItem("Tools/SpaceCasino/Casino Planet Environment/Build Area/1. MainPath")]
    private static void BuildMainPath()
    {
        const string areaName = "MainPath";
        CasinoPlanetEnvironmentBuilder.ClearArea(areaName);
        Transform areaRoot = CasinoPlanetEnvironmentBuilder.GetAreaRoot(areaName);

        int railingCount = BuildOuterRailing(areaRoot);
        // 街灯は舗装の外の素地に立てる。地形を実測して縁を求めるため専用モジュールに委ねる。
        CasinoPlanetLampLayout.Report lampReport =
            CasinoPlanetLampLayout.Rebuild(CasinoPlanetLampLayout.Settings.Default);
        int signCount = BuildJunctionSigns(areaRoot);

        Debug.Log(
            $"[CasinoPlanetEnvironmentLayout] MainPath を生成しました: "
            + $"外周柵 {railingCount} / 方向標識 {signCount}");
        Debug.Log($"[CasinoPlanetEnvironmentLayout] 街灯: {lampReport}");
    }

    /// <summary>
    /// EdgeCurb の天端に沿って外周柵を一周させる。
    /// 実在する角（南の Portal 張り出し部など）で run を分割し、4m の直線部材が
    /// 角を斜めに横切って縁石から外れるのを防ぐ。
    /// </summary>
    private static int BuildOuterRailing(Transform areaRoot)
    {
        List<Vector3> outline = CasinoPlanetEnvironmentBuilder.ExtractEdgeCurbOutline();
        if (outline.Count < 3)
        {
            Debug.LogError("[CasinoPlanetEnvironmentLayout] 外周の経路を抽出できませんでした。");
            return 0;
        }

        List<int> cornerIndices = DetectCorners(outline, CornerAngleThreshold);
        int total = 0;
        int shortRunCount = 0;

        if (cornerIndices.Count < 2)
        {
            // 角が無ければ閉ループとして一周させる
            var loop = new List<Vector3>(outline) { outline[0] };
            total = CasinoPlanetEnvironmentBuilder.PlaceModules(
                areaRoot,
                PlanRailingRun(MeasureArcLength(loop, RadiusCurbTop), false),
                outline,
                RadiusCurbTop,
                true).Count;
            Debug.Log($"[CasinoPlanetEnvironmentLayout] 外周柵: 閉ループ {total} 個");
            return total;
        }

        // 角と角の間を1本の run として、それぞれ独立に敷き詰める
        for (int i = 0; i < cornerIndices.Count; i++)
        {
            List<Vector3> run = SliceLoop(
                outline, cornerIndices[i], cornerIndices[(i + 1) % cornerIndices.Count]);
            if (run.Count < 2) continue;

            float runLength = MeasureArcLength(run, RadiusCurbTop);
            if (runLength < 2f) continue;

            // 曲率の高い run では 4m の直線部材が曲がりを追いきれず、
            // 隣との向きの差が最大37.5°になり縁石からもはみ出す（南の Portal 張り出し部）。
            // ずれは部材長の2乗に比例するので、そこだけ 2m 部材に落として追従させる。
            float turnPerMeter = MeasureTotalTurn(run) / runLength;
            bool useShortModule = turnPerMeter > CurvatureShortModuleThreshold;
            if (useShortModule) shortRunCount++;

            total += CasinoPlanetEnvironmentBuilder.PlaceModules(
                areaRoot,
                PlanRailingRun(runLength, useShortModule),
                run,
                RadiusCurbTop,
                false).Count;
        }

        Debug.Log(
            $"[CasinoPlanetEnvironmentLayout] 外周柵: 経路点 {outline.Count} / "
            + $"角 {cornerIndices.Count} 箇所で分割 / 曲率で2m部材にした run {shortRunCount} / 部材 {total} 個");
        return total;
    }

    /// <summary>経路の総折れ角（度）。曲率の目安に使う。</summary>
    private static float MeasureTotalTurn(IReadOnlyList<Vector3> path)
    {
        float total = 0f;
        for (int i = 1; i < path.Count - 1; i++)
        {
            Vector3 current = path[i].normalized;
            Vector3 incoming = Vector3.ProjectOnPlane(current - path[i - 1].normalized, current).normalized;
            Vector3 outgoing = Vector3.ProjectOnPlane(path[i + 1].normalized - current, current).normalized;
            total += Vector3.Angle(incoming, outgoing);
        }
        return total;
    }

    /// <summary>
    /// 内周ループから各エリアへ分岐する5箇所に方向標識を立て、矢印を2枚ずつ取り付ける。
    /// 外周ループ側には置かない（経度0°/180° は外周とエリアの間に舗装が無く、
    /// 案内標識を立てても行き先が無いため）。
    /// </summary>
    private static int BuildJunctionSigns(Transform areaRoot)
    {
        const float signArc = InnerLoopArc + 2.5f;   // 内周路面(25.5〜34.5)の内側に収める
        const float lateralOffset = 7f;              // 放射路の中心から横に外して分岐点の脇に置く
        int count = 0;

        foreach (float bearing in AreaBearings)
        {
            Vector3 normal = OffsetLateral(signArc, bearing, lateralOffset);
            Vector3 outward = AwayFromPole(normal);
            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(normal, outward);
            float groundRadius = SurfaceRadius(normal, RadiusPavement);
            GameObject post = CasinoPlanetEnvironmentBuilder.Place(
                areaRoot, "SM_Sign_Direction_A", normal, groundRadius, yaw);
            if (post == null) continue;
            count++;

            // 矢印はローカル -X 方向へ伸びる。取付ノッチ高さ 1.50 / 1.25 に1枚ずつ。
            // 上段はエリア方向（極から遠ざかる向き）、下段は中央ハブ方向。
            // 支柱と同じ接地半径を基準にしないと、支柱だけ沈んで矢印が浮く。
            count += PlaceArrow(areaRoot, normal, outward, groundRadius + 1.50f);
            count += PlaceArrow(areaRoot, normal, TowardPole(normal), groundRadius + 1.25f);
        }

        return count;
    }

    /// <summary>方向標識の矢印を1枚取り付ける。radius は支柱の接地半径＋取付高。</summary>
    private static int PlaceArrow(
        Transform areaRoot, Vector3 postNormal, Vector3 pointDirection, float radius)
    {
        float yaw = CasinoPlanetEnvironmentBuilder.YawForModuleDirection(postNormal, pointDirection);
        GameObject arrow = CasinoPlanetEnvironmentBuilder.Place(
            areaRoot, "SM_Sign_Direction_Arrow", postNormal, radius, yaw);
        return arrow != null ? 1 : 0;
    }

    // ─────────────────────────────────────────────────────────
    // エリア: Central Hub
    // ─────────────────────────────────────────────────────────

    /// <summary>中央の設置パッド（Ø10m）の実測半径。</summary>
    private const float RadiusCentralPad = 100.35f;

    /// <summary>各エリアの方位と、中央ハブに置く案内ホログラムの対応。</summary>
    private static readonly (float Bearing, string Hologram, string Label)[] HubDirections =
    {
        (0f,    "SM_Hologram_Card",     "Card Deck（東）"),
        (90f,   "SM_Hologram_Entrance", "Gate Plaza（北）"),
        (180f,  "SM_Hologram_Roulette", "Roulette Ring（西）"),
        (-90f,  "SM_Hologram_Dice",     "Chinchiro Corner（南）"),
        (135f,  "SM_Hologram_Eye",      "Eye Tower（北西）"),
    };

    [MenuItem("Tools/SpaceCasino/Casino Planet Environment/Build Area/2. CentralHub")]
    private static void BuildCentralHub()
    {
        const string areaName = "CentralHub";
        CasinoPlanetEnvironmentBuilder.ClearArea(areaName);
        Transform areaRoot = CasinoPlanetEnvironmentBuilder.GetAreaRoot(areaName);

        int fountain = BuildHubFountain(areaRoot);
        int plinths = BuildHubHologramPlinths(areaRoot);
        int lamps = BuildHubLamps(areaRoot);
        int neon = BuildHubNeon(areaRoot);

        Debug.Log(
            $"[CasinoPlanetEnvironmentLayout] CentralHub を生成しました: "
            + $"噴水 {fountain} / 案内ホログラム台 {plinths} / 街灯B {lamps} / ネオン {neon}");
    }

    /// <summary>
    /// 極（中央ハブの中心）の Ø10m 設置パッドに噴水を据える。
    /// 水面は別メッシュだが局所座標に水位を含んでいるので、本体と同じ半径に置く。
    /// </summary>
    private static int BuildHubFountain(Transform areaRoot)
    {
        Vector3 normal = CasinoPlanetEnvironmentBuilder.LatLonToNormal(90f, 0f);
        float radius = SurfaceRadius(normal, RadiusCentralPad);
        int count = 0;

        // 噴水の正面はどこから見ても同じ（八角の回転対称）なので Yaw は 0 でよい
        if (CasinoPlanetEnvironmentBuilder.Place(
                areaRoot, "SM_Fountain_CentralHub", normal, radius, 0f) != null) count++;

        // 水面メッシュは本体に対して低すぎ、中央柱の水膜が天板(y=1.5941)より 19.4mm 下に
        // 埋まって一切描画されない。30mm 持ち上げて水膜を露出させる。
        // 外周壁の天端は y=0.7045 なので、外側の池(y=0.446→0.476)が溢れることはない。
        // なお中段リングの水は本体デッキ(y=0.5565)より 110mm 下にあり、一律オフセットでは
        // 救えない（Fountain.fbx 側の段差不整合。Blender 側で直す必要がある）。
        if (CasinoPlanetEnvironmentBuilder.Place(
                areaRoot, "SM_Fountain_CentralHub_Water", normal, radius + 0.030f, 0f) != null) count++;

        // 中央柱の天端（本体 bounds の max.y = 1.594）にオブジェを載せる
        if (CasinoPlanetEnvironmentBuilder.Place(
                areaRoot, "SM_Fountain_Ornament_Dice", normal, radius + 1.594f, 0f) != null) count++;

        return count;
    }

    /// <summary>
    /// 各エリアの方位に台座＋エミッタ＋ホログラムを1組ずつ置く。
    /// 中央ハブに立つと、行き先ごとの記号が中心を向いて並ぶ。
    /// </summary>
    private static int BuildHubHologramPlinths(Transform areaRoot)
    {
        const float plinthArc = 9f;          // パッド外周(弧長5m)と街灯B(16m)の間
        // ⚠️ bounds.max.y(0.3557) は金縁リングの天端で、物を置く平坦な天板は y=0.2948。
        // bounds を使うと r≤0.33 のエミッタがリングに届かず 61mm 浮く。
        const float pedestalTop = 0.2948f;
        const float emitterMount = 0.35f;    // SM_Hologram_Emitter_Base の FX_Hologram_Emitter の高さ
        int count = 0;

        foreach (var dir in HubDirections)
        {
            Vector3 normal = CasinoPlanetEnvironmentBuilder.NormalFromArc(plinthArc, dir.Bearing);
            float ground = SurfaceRadius(normal, RadiusPavement);
            // 記号は中央（極）を向かせる
            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(normal, TowardPole(normal));

            if (CasinoPlanetEnvironmentBuilder.Place(
                    areaRoot, "SM_Pedestal_Round_2m", normal, ground, yaw) != null) count++;
            if (CasinoPlanetEnvironmentBuilder.Place(
                    areaRoot, "SM_Hologram_Emitter_Base", normal, ground + pedestalTop, yaw) != null) count++;
            if (CasinoPlanetEnvironmentBuilder.Place(
                    areaRoot, dir.Hologram, normal,
                    ground + pedestalTop + emitterMount, yaw) != null) count++;
        }

        return count;
    }

    /// <summary>広場用の街灯B（全周4灯）を弧長16mの円に並べる。</summary>
    private static int BuildHubLamps(Transform areaRoot)
    {
        const float lampArc = 16f;
        const int lampCount = 8;
        const float bearingOffset = 22.5f;   // ネオン台座（方位90）と重ならないようずらす
        int count = 0;

        for (int i = 0; i < lampCount; i++)
        {
            float bearing = bearingOffset + 360f * i / lampCount;
            Vector3 normal = CasinoPlanetEnvironmentBuilder.NormalFromArc(lampArc, bearing);
            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(normal, TowardPole(normal));
            GameObject lamp = CasinoPlanetEnvironmentBuilder.Place(
                areaRoot, "SM_Lamp_Casino_B", normal,
                SurfaceRadius(normal, RadiusPavement), yaw);
            if (lamp == null) continue;
            count++;

            CasinoPlanetLampBeam.AttachBeams(lamp);

            // 街灯A と同じ理由で実光源を付ける。広場用なので範囲を広めに取る。
            Transform mount = lamp.transform.Find("FX_Light_Casino_B");
            if (mount != null && !mount.TryGetComponent<Light>(out _))
            {
                Light light = mount.gameObject.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1.000f, 0.710f, 0.353f);
                light.intensity = 3.0f;
                light.range = 14f;
                light.shadows = LightShadows.None;
            }
        }

        return count;
    }

    /// <summary>Gate Plaza 方向（方位90）に台座＋ネオンサインを置き、中央を向かせる。</summary>
    private static int BuildHubNeon(Transform areaRoot)
    {
        const float neonArc = 17f;           // 広場は弧長20mまで。台座半径2.08m が収まる位置
        // ⚠️ bounds.max.y(0.4413) は金縁リングの天端。平坦な天板は y=0.3796。
        // bounds を使うと脚幅 r≤1.32 のネオンがリング(r≥1.95)に届かず 61mm 浮く。
        const float pedestalTop = 0.3796f;
        Vector3 normal = CasinoPlanetEnvironmentBuilder.NormalFromArc(neonArc, 90f);
        float ground = SurfaceRadius(normal, RadiusPavement);
        float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(normal, TowardPole(normal));
        int count = 0;

        if (CasinoPlanetEnvironmentBuilder.Place(
                areaRoot, "SM_Pedestal_Round_4m", normal, ground, yaw) != null) count++;
        if (CasinoPlanetEnvironmentBuilder.Place(
                areaRoot, "SM_Neon_CentralHub", normal, ground + pedestalTop, yaw) != null) count++;

        return count;
    }

    // ─────────────────────────────────────────────────────────
    // エリア: Gate Plaza（北・経度90）
    // ─────────────────────────────────────────────────────────

    /// <summary>Gate Plaza の床の実測半径。</summary>
    private const float RadiusGatePlaza = 104.00f;

    // プラザ床の実測範囲: 経度 66〜114 / 弧長 53〜83.5（外周の先は素地まで約4mの落差）
    private const int PlazaLonMin = 66;
    private const int PlazaLonMax = 114;
    // 大階段の開口。実測は経度85〜95（弧長46で幅7.7m）なので、少し広く取って柵を切る
    private const float StairOpeningLonMin = 84f;
    private const float StairOpeningLonMax = 96f;

    [MenuItem("Tools/SpaceCasino/Casino Planet Environment/Build Area/3. GatePlaza")]
    private static void BuildGatePlaza()
    {
        const string areaName = "GatePlaza";
        CasinoPlanetEnvironmentBuilder.ClearArea(areaName);
        Transform areaRoot = CasinoPlanetEnvironmentBuilder.GetAreaRoot(areaName);

        int monument = BuildGateMonumentPedestals(areaRoot);
        int sign = BuildGateAreaSign(areaRoot);
        int railing = BuildPlazaEdgeRailing(areaRoot);
        int handrail = BuildGateStairHandrails(areaRoot);
        int lamps = BuildPlazaLamps(areaRoot);

        Debug.Log(
            $"[CasinoPlanetEnvironmentLayout] GatePlaza を生成しました: "
            + $"台座＋クリスタル {monument} / エリア看板 {sign} / 縁の柵 {railing} / "
            + $"階段手すり {handrail} / 街灯B {lamps}");
    }

    /// <summary>
    /// 大階段を上りきった正面の左右に、発光オブジェクト用台座＋クリスタルを対で置く。
    /// 仕様書 §5.14 のとおり `SM_Pedestal_Gate_4m` は完全な回転対称なので左右で反転不要。
    /// </summary>
    private static int BuildGateMonumentPedestals(Transform areaRoot)
    {
        const float pedestalArc = 58f;
        const float lateral = 9.5f;       // 階段の最狭部（±3.45m）から十分外側
        const float pedestalTop = 0.6866f;  // 円形天端の実測高さ（bounds.max.y と一致）
        int count = 0;

        foreach (float side in new[] { -1f, 1f })
        {
            Vector3 normal = OffsetLateral(pedestalArc, 90f, side * lateral);
            float ground = SurfaceRadius(normal, RadiusGatePlaza);
            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(normal, TowardPole(normal));

            if (CasinoPlanetEnvironmentBuilder.Place(
                    areaRoot, "SM_Pedestal_Gate_4m", normal, ground, yaw) != null) count++;

            // 台座は「Gate 前の発光オブジェクト用」なのでクリスタルを載せる
            GameObject crystal = CasinoPlanetEnvironmentBuilder.Place(
                areaRoot, "SM_Crystal_L", normal, ground + pedestalTop, yaw);
            if (crystal != null)
            {
                count++;
                // 仕様書 §5.14「黒・金・赤で Gate と統一」に合わせ、発光部を血赤にする。
                // ⚠️ mat_Regime_BloodGlow はモニュメント用（強度3.0・金スペキュラ）で、
                //    面の多いクリスタルに載せると淡いサーモンに白飛びする。EyeTower と同じく
                //    散布クリスタルと同じ調律の赤を使い、クリスタルのマテリアルを統一する。
                RecolorEmissive(
                    crystal,
                    "Assets/Models/PlanetCasino/Materials/Scatter/mat_Scatter_Crystal_Red.mat");
            }
        }

        return count;
    }

    /// <summary>
    /// インスタンスの発光サブメッシュ（最後のスロット）を別マテリアルへ差し替える。
    /// 仕様書 §5.7 の想定どおり、発光色は Unity 側のマテリアル派生で切り替える。
    /// </summary>
    /// <remarks>
    /// ⚠️ 以前は「名前が mat_Env_Emissive で始まるスロットだけ」を探していたが、
    /// クリスタルが屈折シェーダーへ移行してサブメッシュ1 が結晶マテリアルになった時点で
    /// 一致するスロットが無くなり、エラーも出さずに何も置換しなくなっていた。
    /// CasinoPlanetEnvironmentAreas.ApplyEmissiveOverride と同じく最後のスロットを見る。
    /// 参照先は Scatter フォルダも取れるようプロジェクト相対の完全パスで受け取る。
    /// </remarks>
    private static void RecolorEmissive(GameObject instance, string materialPath)
    {
        var replacement = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (replacement == null)
        {
            Debug.LogError($"[CasinoPlanetEnvironmentLayout] マテリアルが見つかりません: {materialPath}");
            return;
        }

        if (!instance.TryGetComponent(out MeshRenderer renderer))
        {
            Debug.LogWarning(
                $"[CasinoPlanetEnvironmentLayout] MeshRenderer が無い: {instance.name}");
            return;
        }

        Material[] materials = renderer.sharedMaterials;
        if (materials.Length == 0)
        {
            return;
        }

        materials[materials.Length - 1] = replacement;
        renderer.sharedMaterials = materials;
    }

    /// <summary>階段を上がった脇にエリア案内看板を立て、板面を階段口へ向ける。</summary>
    private static int BuildGateAreaSign(Transform areaRoot)
    {
        // 縁の柵とぶつからないよう内側へ寄せる（16m だと柵まで 5.9cm しかなかった）
        Vector3 normal = OffsetLateral(57f, 90f, -12.5f);
        float ground = SurfaceRadius(normal, RadiusGatePlaza);

        // 板面はローカル +Z。極方向ではなく「階段口」へ向ける
        // （看板は経度90から西に寄っているので、極方向と階段口では72.7°ずれる）
        Vector3 stairMouth = CasinoPlanetEnvironmentBuilder.NormalFromArc(53.5f, 90f);
        float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(normal, TangentToward(normal, stairMouth));
        return CasinoPlanetEnvironmentBuilder.Place(
            areaRoot, "SM_Sign_Area_L", normal, ground, yaw) != null ? 1 : 0;
    }

    /// <summary>
    /// プラザ床の縁に柵を敷く（外側は素地まで約4mの落差があるため転落防止が要る）。
    /// 大階段の開口は空けておく。
    /// </summary>
    private static int BuildPlazaEdgeRailing(Transform areaRoot)
    {
        // 床の縁は「経度方向に走る辺（内側・外側）」と「弧長方向に走る辺（左右の側面）」の
        // 両方があるので、片方の走査だけでは追えない。
        // 側面を固定経度の直線で近似すると、角が膨らんでいるぶん最大2.55m内側に入ってしまう。
        var inner = new Dictionary<int, float>();     // 経度 -> 内側の縁の弧長
        var outer = new Dictionary<int, float>();     // 経度 -> 外側の縁の弧長
        for (int lon = PlazaLonMin; lon <= PlazaLonMax; lon++)
        {
            float mn = -1f, mx = -1f;
            for (float arc = 48f; arc <= 90f; arc += 0.2f)
            {
                if (SurfaceName(CasinoPlanetEnvironmentBuilder.NormalFromArc(arc, lon)) != "GatePlaza") continue;
                if (mn < 0f) mn = arc;
                mx = arc;
            }
            if (mn < 0f) continue;
            inner[lon] = mn;
            outer[lon] = mx;
        }

        if (inner.Count < 4)
        {
            Debug.LogError("[CasinoPlanetEnvironmentLayout] GatePlaza 床の外形を抽出できませんでした。");
            return 0;
        }

        int lonLow = int.MaxValue, lonHigh = int.MinValue;
        foreach (int lon in inner.Keys) { if (lon < lonLow) lonLow = lon; if (lon > lonHigh) lonHigh = lon; }

        // 弧長を固定して経度方向に走査し、その緯度での床の左右端を求める（側面の縁）
        System.Func<float, bool, float> SideLon = (arc, west) =>
        {
            float found = float.NaN;
            if (west)
            {
                for (float lon = PlazaLonMin - 6f; lon <= 90f; lon += 0.2f)
                    if (SurfaceName(CasinoPlanetEnvironmentBuilder.NormalFromArc(arc, lon)) == "GatePlaza")
                    { found = lon; break; }
            }
            else
            {
                for (float lon = PlazaLonMax + 6f; lon >= 90f; lon -= 0.2f)
                    if (SurfaceName(CasinoPlanetEnvironmentBuilder.NormalFromArc(arc, lon)) == "GatePlaza")
                    { found = lon; break; }
            }
            return found;
        };

        var path = new List<Vector3>();
        // ① 内側の縁: 階段の開口の西端 → 経度最小
        for (int lon = (int)StairOpeningLonMin; lon >= lonLow; lon--)
            if (inner.TryGetValue(lon, out float a))
                path.Add(CasinoPlanetEnvironmentBuilder.NormalFromArc(a, lon));
        // ② 西の側面: 内側の弧長 → 外側の弧長（各弧長での実際の西端を辿る）
        if (inner.TryGetValue(lonLow, out float wi) && outer.TryGetValue(lonLow, out float wo))
            for (float a = wi + 0.8f; a <= wo; a += 0.8f)
            {
                float lon = SideLon(a, true);
                if (!float.IsNaN(lon)) path.Add(CasinoPlanetEnvironmentBuilder.NormalFromArc(a, lon));
            }
        // ③ 外側の縁: 経度最小 → 最大
        for (int lon = lonLow; lon <= lonHigh; lon++)
            if (outer.TryGetValue(lon, out float a))
                path.Add(CasinoPlanetEnvironmentBuilder.NormalFromArc(a, lon));
        // ④ 東の側面: 外側の弧長 → 内側の弧長
        if (inner.TryGetValue(lonHigh, out float ei) && outer.TryGetValue(lonHigh, out float eo))
            for (float a = eo - 0.8f; a >= ei; a -= 0.8f)
            {
                float lon = SideLon(a, false);
                if (!float.IsNaN(lon)) path.Add(CasinoPlanetEnvironmentBuilder.NormalFromArc(a, lon));
            }
        // ⑤ 内側の縁: 経度最大 → 階段の開口の東端
        for (int lon = lonHigh; lon >= (int)StairOpeningLonMax; lon--)
            if (inner.TryGetValue(lon, out float a))
                path.Add(CasinoPlanetEnvironmentBuilder.NormalFromArc(a, lon));

        int total = PlaceRailingAlong(
            areaRoot, path, RadiusGatePlaza, false, out int shortRuns, out int endPosts);
        Debug.Log(
            $"[CasinoPlanetEnvironmentLayout] プラザ縁の柵: 経路点 {path.Count} / "
            + $"曲率で2m部材にした run {shortRuns} / 部材 {total} 個 / 終端支柱 {endPosts} 本");
        return total + endPosts;
    }

    /// <summary>
    /// 大階段の左右に手すりを付ける。斜面なのでバーは Place のあと姿勢を直接上書きする
    /// （Place の yaw は法線まわりの回転しか与えられず、勾配に傾けられない）。
    /// </summary>
    private static int BuildGateStairHandrails(Transform areaRoot)
    {
        // 階段の実測: 踏面 0.350m / 蹴上 0.1732m / 21段（弧長 45.76〜52.76）。
        // 支柱ピッチを踏面の整数倍に揃えないと、支柱ごとの段数が 4段/5段 と揺れて
        // 手すりの勾配がそこで折れる（実測で下端だけ 4.8° 折れていた）。
        const float arcFirstTreadCenter = 46.275f;  // 最初の完全な踏面の中央
        const float postPitch = 1.40f;              // 4踏面ぶん = 一様に蹴上4段
        const float lateral = 3.2f;                 // 階段の最狭部 ±3.45m の内側
        const float postHeight = 1.0f;              // SM_Handrail_Post の高さ
        const int postCount = 5;
        Vector3 center = CasinoPlanetEnvironmentBuilder.GetPlanetCenter();
        int count = 0;

        foreach (float side in new[] { -1f, 1f })
        {
            var normals = new Vector3[postCount];
            var tops = new Vector3[postCount];

            for (int i = 0; i < postCount; i++)
            {
                float arc = arcFirstTreadCenter + postPitch * i;
                // 支柱の基礎は 0.14m 角、階段の踏面は 0.30m。段鼻を跨ぐと片側が蹴上1段ぶん
                // （約172mm）浮くので、踏面の平坦なところへ寄せる。
                arc = FindFlatArcOnStairs(arc, side * lateral);

                Vector3 n = OffsetLateral(arc, 90f, side * lateral);
                float ground = SurfaceRadiusRaw(n);
                if (float.IsNaN(ground)) ground = RadiusPavement;
                normals[i] = n;
                tops[i] = center + n * (ground + postHeight);

                float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(n, TowardPole(n));
                if (CasinoPlanetEnvironmentBuilder.Place(
                        areaRoot, "SM_Handrail_Post", n, ground - 0.005f, yaw) != null) count++;
            }

            // 支柱の天端どうしを笠木バーで繋ぐ
            for (int i = 0; i < postCount - 1; i++)
                if (PlaceOrientedBar(areaRoot, "SM_Handrail_Bar_2m", tops[i], tops[i + 1], normals[i], 2f)) count++;

            // 両端の巻き込み。下端は下り方向、上端は上り方向へ伸ばす
            Vector3 downDir = (tops[0] - tops[1]).normalized;
            Vector3 upDir = (tops[postCount - 1] - tops[postCount - 2]).normalized;
            if (PlaceOrientedBar(areaRoot, "SM_Handrail_EndCurl",
                    tops[0], tops[0] + downDir * 0.43f, normals[0], 0.43f)) count++;
            if (PlaceOrientedBar(areaRoot, "SM_Handrail_EndCurl",
                    tops[postCount - 1], tops[postCount - 1] + upDir * 0.43f,
                    normals[postCount - 1], 0.43f)) count++;
        }

        return count;
    }

    /// <summary>
    /// 階段の上で、支柱の基礎（0.14m角）が段鼻を跨がない弧長を探す。
    /// 目標弧長の周り ±0.15m（踏面の半分）を 0.02m 刻みで見て、
    /// 基礎の前後端で地形の高さ差が最も小さくなる位置を返す。
    /// </summary>
    private static float FindFlatArcOnStairs(float targetArc, float lateral)
    {
        const float footHalf = 0.075f;   // 基礎 0.14m 角の半分（少し余裕を持たせる）
        float bestArc = targetArc;
        float bestStep = float.MaxValue;

        for (float offset = -0.15f; offset <= 0.1501f; offset += 0.02f)
        {
            float arc = targetArc + offset;
            float front = SurfaceRadiusRaw(OffsetLateral(arc - footHalf, 90f, lateral));
            float back = SurfaceRadiusRaw(OffsetLateral(arc + footHalf, 90f, lateral));
            if (float.IsNaN(front) || float.IsNaN(back)) continue;

            float step = Mathf.Abs(front - back);
            if (step < bestStep) { bestStep = step; bestArc = arc; }
        }
        return bestArc;
    }

    /// <summary>
    /// ローカル −X 方向へ伸びる部材を from → to に架ける。長さは X スケールで合わせる。
    /// </summary>
    private static bool PlaceOrientedBar(
        Transform areaRoot, string prefabName, Vector3 from, Vector3 to, Vector3 up, float meshLength)
    {
        Vector3 center = CasinoPlanetEnvironmentBuilder.GetPlanetCenter();
        Vector3 placeNormal = (from - center).normalized;
        GameObject bar = CasinoPlanetEnvironmentBuilder.Place(
            areaRoot, prefabName, placeNormal, (from - center).magnitude, 0f);
        if (bar == null) return false;

        Vector3 dir = (to - from).normalized;
        // ローカル −X を dir に向けたいので、ローカル +X は −dir。
        Vector3 right = -dir;
        Vector3 u = (up - Vector3.Dot(up, right) * right).normalized;
        Vector3 forward = Vector3.Cross(right, u);

        bar.transform.position = from;
        bar.transform.rotation = Quaternion.LookRotation(forward, u);
        float length = Vector3.Distance(from, to);
        bar.transform.localScale = new Vector3(length / meshLength, 1f, 1f);
        return true;
    }

    /// <summary>プラザに街灯Bを4基置く。</summary>
    private static int BuildPlazaLamps(Transform areaRoot)
    {
        int count = 0;
        foreach (float arc in new[] { 63f, 76f })
        foreach (float lateral in new[] { -14f, 14f })
        {
            Vector3 normal = OffsetLateral(arc, 90f, lateral);
            float yaw = CasinoPlanetEnvironmentBuilder.YawForForward(normal, TowardPole(normal));
            GameObject lamp = CasinoPlanetEnvironmentBuilder.Place(
                areaRoot, "SM_Lamp_Casino_B", normal,
                SurfaceRadius(normal, RadiusGatePlaza), yaw);
            if (lamp == null) continue;
            count++;

            CasinoPlanetLampBeam.AttachBeams(lamp);

            Transform mount = lamp.transform.Find("FX_Light_Casino_B");
            if (mount != null && !mount.TryGetComponent<Light>(out _))
            {
                Light light = mount.gameObject.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1.000f, 0.710f, 0.353f);
                light.intensity = 3.0f;
                light.range = 14f;
                light.shadows = LightShadows.None;
            }
        }
        return count;
    }

    // ─────────────────────────────────────────────────────────
    // 球面上の補助計算
    // ─────────────────────────────────────────────────────────

    /// <summary>
    /// その法線方向の実際の地形表面までの半径を返す。
    ///
    /// 舗装は理想球ではなく多角形メッシュなので、面の内側は理想半径より最大4.4cm下に垂れる。
    /// 定数（100.20 など）でそのまま置くとスカートの無いアセット（街灯・標識・発光ライン）が
    /// 地面から浮いて隙間が見える。実測してその半径に載せる。
    /// 地形が拾えなかった場合は fallbackRadius を返す。
    /// </summary>
    private static float SurfaceRadius(Vector3 normal, float fallbackRadius)
    {
        float best = SurfaceRadiusRaw(normal);
        if (float.IsNaN(best)) return fallbackRadius;

        // 理想半径から極端に離れた値は別の面を拾っているので使わない
        if (Mathf.Abs(best - fallbackRadius) > 0.5f) return fallbackRadius;

        // ごく僅かに沈めて、浮きではなく確実な接地側の誤差に倒す
        return best - 0.005f;
    }

    /// <summary>
    /// その法線方向の最も外側の地形表面までの半径。見つからなければ NaN。
    /// 階段のように高さが大きく変化する面を測るときは、こちらを直接使う
    /// （<see cref="SurfaceRadius"/> の「理想半径から0.5m以内」ガードに弾かれるため）。
    /// </summary>
    private static float SurfaceRadiusRaw(Vector3 normal)
    {
        Transform environmentRoot = FindEnvironmentRoot();
        Vector3 center = CasinoPlanetEnvironmentBuilder.GetPlanetCenter();
        Vector3 n = normal.normalized;

        RaycastHit[] hits = Physics.RaycastAll(new Ray(center + n * 130f, -n), 50f);
        float best = -1f;
        for (int i = 0; i < hits.Length; i++)
        {
            // 先に置いた装飾に当たらないよう Environment 配下は除外する
            if (environmentRoot != null && hits[i].collider.transform.IsChildOf(environmentRoot)) continue;
            float radius = (hits[i].point - center).magnitude;
            if (radius > best) best = radius;
        }
        return best < 0f ? float.NaN : best;
    }

    /// <summary>その法線方向の地形表面の名前。見つからなければ空文字。</summary>
    private static string SurfaceName(Vector3 normal)
    {
        Transform environmentRoot = FindEnvironmentRoot();
        Vector3 center = CasinoPlanetEnvironmentBuilder.GetPlanetCenter();
        Vector3 n = normal.normalized;

        RaycastHit[] hits = Physics.RaycastAll(new Ray(center + n * 130f, -n), 50f);
        float best = -1f;
        string who = string.Empty;
        for (int i = 0; i < hits.Length; i++)
        {
            if (environmentRoot != null && hits[i].collider.transform.IsChildOf(environmentRoot)) continue;
            float radius = (hits[i].point - center).magnitude;
            if (radius > best) { best = radius; who = hits[i].collider.gameObject.name; }
        }
        return who;
    }

    /// <summary>
    /// 経路に沿って柵を敷く。折れ角が大きい点で run を分割し、曲率の高い run は 2m 部材に落とす。
    /// 外周柵とプラザ縁で共通に使う。
    /// </summary>
    private static int PlaceRailingAlong(
        Transform areaRoot, List<Vector3> path, float radius, bool closed,
        out int shortRunCount, out int endPostCount)
    {
        shortRunCount = 0;
        endPostCount = 0;
        int total = 0;
        if (path == null || path.Count < 2) return 0;

        List<int> corners = closed
            ? DetectCorners(path, CornerAngleThreshold)
            : DetectCornersOpen(path, CornerAngleThreshold);

        // 分割点で区切った区間のリストを作る
        var runs = new List<List<Vector3>>();
        if (closed && corners.Count >= 2)
        {
            for (int i = 0; i < corners.Count; i++)
                runs.Add(SliceLoop(path, corners[i], corners[(i + 1) % corners.Count]));
        }
        else if (!closed && corners.Count > 0)
        {
            int start = 0;
            foreach (int c in corners)
            {
                if (c <= start) continue;
                runs.Add(path.GetRange(start, c - start + 1));
                start = c;
            }
            if (start < path.Count - 1) runs.Add(path.GetRange(start, path.Count - start));
        }
        else if (closed)
        {
            var loop = new List<Vector3>(path) { path[0] };
            total = CasinoPlanetEnvironmentBuilder.PlaceModules(
                areaRoot,
                PlanRailingRun(MeasureArcLength(loop, radius), false),
                path,
                radius,
                true).Count;
            return total;
        }
        else
        {
            runs.Add(path);
        }

        List<Vector3> lastPlacedRun = null;
        float lastPlacedRadius = radius;

        foreach (var run in runs)
        {
            if (run.Count < 2) continue;

            // 床は多角形メッシュなので面の内側が理想半径より下に垂れる（Gate Plaza で最大132mm）。
            // run 全体の最低面に合わせて置き、浮き（隙間が見える）ではなく沈み側へ倒す。
            // 部材ごとにスナップしないのは、柵は支柱の足元しか接地しておらず、
            // メッシュの最低頂点を接地点と見なすと横棒の裏面を拾って過剰に沈むため。
            float placeRadius = MinTerrainRadiusAlong(run, radius);

            // ⚠️ 弧長は必ず「実際に配置する半径」で測る。理想半径で測って組んだ並びを
            // 別の半径で敷くと、部材の総長と run 長が食い違って末端に穴が空く。
            float runLength = MeasureArcLength(run, placeRadius);
            if (runLength < 1.5f) continue;

            float turnPerMeter = MeasureTotalTurn(run) / runLength;
            bool useShort = turnPerMeter > CurvatureShortModuleThreshold;
            if (useShort) shortRunCount++;

            int placed = CasinoPlanetEnvironmentBuilder.PlaceModules(
                areaRoot,
                PlanRailingRun(runLength, useShort),
                run,
                placeRadius,
                false).Count;
            total += placed;
            if (placed > 0)
            {
                lastPlacedRun = run;
                lastPlacedRadius = placeRadius;
            }
        }

        // 開いた経路の終端は支柱で仕舞う。始点側は最初の部材が pivot から 0.06m の位置に
        // 支柱を内蔵しているので何も足さない（足すと 0.06m 差で二重になる）。
        if (!closed)
        {
            endPostCount = PlaceRunEndPost(areaRoot, lastPlacedRun, lastPlacedRadius);
        }

        return total;
    }

    /// <summary>
    /// 開いた経路の終端に支柱を1本立てる。柵の部材は始端にしか支柱を持たないので、
    /// これが無いと横棒が宙で切れたままになる（GatePlaza の階段側で実測）。
    /// 接地半径は部材と同じ値を使う。ここだけ地形を実測し直すと、
    /// run の最低面に合わせた部材との間に最大 132mm の段差ができる。
    /// </summary>
    private static int PlaceRunEndPost(
        Transform areaRoot, IReadOnlyList<Vector3> run, float placeRadius)
    {
        if (run == null || run.Count < 2) return 0;

        Vector3 endNormal = run[run.Count - 1].normalized;
        Vector3 previous = run[run.Count - 2].normalized;

        // 支柱の断面は八角形なので、最後の部材と同じ向きに合わせて面を揃える
        Vector3 chord = Vector3.ProjectOnPlane(endNormal - previous, endNormal);
        float yaw = chord.sqrMagnitude < 1e-10f
            ? 0f
            : CasinoPlanetEnvironmentBuilder.YawForModuleDirection(endNormal, chord);

        return CasinoPlanetEnvironmentBuilder.Place(
            areaRoot, "SM_Railing_Post", endNormal, placeRadius, yaw) != null ? 1 : 0;
    }

    /// <summary>
    /// 柵の run を埋める部材の並びを作る。曲率の高い run は 2m 部材だけで敷く。
    /// 継ぎ目は部材の寸法そのもので決め、run 長との端数は run 全体の部材を同率で
    /// 伸縮させて吸収する（間隔側で調整すると継ぎ目で支柱が食い込む／間延びする）。
    /// </summary>
    private static List<CasinoPlanetEnvironmentBuilder.ModulePlacement> PlanRailingRun(
        float runLength, bool useShortModule)
    {
        return useShortModule
            ? CasinoPlanetEnvironmentBuilder.PlanModuleRun(
                runLength, "SM_Railing_Straight_2m", 2f)
            : CasinoPlanetEnvironmentBuilder.PlanModuleRun(
                runLength, "SM_Railing_Straight_2m", 2f, "SM_Railing_Straight_4m", 4f);
    }

    /// <summary>経路上を細かく測り、地形表面の最低半径を返す（想定面から離れた値は無視する）。</summary>
    private static float MinTerrainRadiusAlong(IReadOnlyList<Vector3> path, float expectedRadius)
    {
        float lowest = float.MaxValue;
        for (int i = 0; i < path.Count; i++)
        {
            float r = SurfaceRadiusRaw(path[i]);
            if (float.IsNaN(r)) continue;
            if (Mathf.Abs(r - expectedRadius) > 0.5f) continue;   // 縁の外の素地などは無視
            if (r < lowest) lowest = r;
        }
        return lowest == float.MaxValue ? expectedRadius : lowest - 0.005f;
    }

    /// <summary>開いた経路で折れ角がしきい値を超える点の添字を返す（両端は含めない）。</summary>
    private static List<int> DetectCornersOpen(IReadOnlyList<Vector3> path, float thresholdDeg)
    {
        var corners = new List<int>();
        for (int i = 1; i < path.Count - 1; i++)
        {
            Vector3 current = path[i].normalized;
            Vector3 incoming = Vector3.ProjectOnPlane(current - path[i - 1].normalized, current).normalized;
            Vector3 outgoing = Vector3.ProjectOnPlane(path[i + 1].normalized - current, current).normalized;
            if (Vector3.Angle(incoming, outgoing) > thresholdDeg) corners.Add(i);
        }
        return corners;
    }

    private static Transform FindEnvironmentRoot()
    {
        GameObject planetRoot = HomeSceneHierarchy.FindActive("/PlanetCasino_Terrain");
        return planetRoot == null ? null : planetRoot.transform.Find("Environment");
    }

    /// <summary>弧長 arc・方位 bearing の地点から、経路に直交する向きへ lateral m ずらした法線。</summary>
    private static Vector3 OffsetLateral(float arc, float bearing, float lateral)
    {
        // 弧長 arc の小円の半径は R*sin(arc/R)。そこを lateral m 動くのに要る経度差を求める
        float ringRadius = CasinoPlanetEnvironmentBuilder.PlanetRadius
                         * Mathf.Sin(arc / CasinoPlanetEnvironmentBuilder.PlanetRadius);
        if (ringRadius < 0.001f)
        {
            return CasinoPlanetEnvironmentBuilder.NormalFromArc(arc, bearing);
        }
        float deltaLon = lateral / ringRadius * Mathf.Rad2Deg;
        return CasinoPlanetEnvironmentBuilder.NormalFromArc(arc, bearing + deltaLon);
    }

    /// <summary>その地点で極（Central Hub）へ向かう接線方向。</summary>
    private static Vector3 TowardPole(Vector3 normal)
    {
        Vector3 tangent = Vector3.ProjectOnPlane(Vector3.up, normal.normalized);
        return tangent.sqrMagnitude < 1e-8f ? Vector3.forward : tangent.normalized;
    }

    /// <summary>その地点で極から遠ざかる接線方向。</summary>
    private static Vector3 AwayFromPole(Vector3 normal)
    {
        return -TowardPole(normal);
    }

    /// <summary>法線 from の地点で、法線 to の地点へ向かう接線方向。</summary>
    private static Vector3 TangentToward(Vector3 from, Vector3 to)
    {
        Vector3 n = from.normalized;
        Vector3 tangent = Vector3.ProjectOnPlane(to.normalized - n, n);
        return tangent.sqrMagnitude < 1e-8f ? TowardPole(n) : tangent.normalized;
    }

    /// <summary>法線の並びが張る経路の弧長を、指定半径で測る。</summary>
    private static float MeasureArcLength(IReadOnlyList<Vector3> path, float radius)
    {
        float total = 0f;
        for (int i = 0; i < path.Count - 1; i++)
        {
            float angle = Mathf.Acos(
                Mathf.Clamp(Vector3.Dot(path[i].normalized, path[i + 1].normalized), -1f, 1f));
            total += radius * angle;
        }
        return total;
    }

    /// <summary>閉ループ上で、折れ角がしきい値を超える点（＝実在する角）の添字を返す。</summary>
    private static List<int> DetectCorners(IReadOnlyList<Vector3> loop, float thresholdDeg)
    {
        var corners = new List<int>();
        int count = loop.Count;
        for (int i = 0; i < count; i++)
        {
            Vector3 previous = loop[(i - 1 + count) % count].normalized;
            Vector3 current = loop[i].normalized;
            Vector3 next = loop[(i + 1) % count].normalized;
            Vector3 incoming = Vector3.ProjectOnPlane(current - previous, current).normalized;
            Vector3 outgoing = Vector3.ProjectOnPlane(next - current, current).normalized;
            if (Vector3.Angle(incoming, outgoing) > thresholdDeg)
            {
                corners.Add(i);
            }
        }
        return corners;
    }

    /// <summary>閉ループから start → end の区間を切り出す（end を含む）。</summary>
    private static List<Vector3> SliceLoop(IReadOnlyList<Vector3> loop, int start, int end)
    {
        var slice = new List<Vector3> { loop[start] };
        int count = loop.Count;
        int index = start;
        while (index != end)
        {
            index = (index + 1) % count;
            slice.Add(loop[index]);
        }
        return slice;
    }
}

#endif
