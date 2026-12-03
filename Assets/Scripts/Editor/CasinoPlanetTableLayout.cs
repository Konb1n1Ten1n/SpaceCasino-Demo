#if UNITY_EDITOR

using UnityEngine;

/// <summary>カジノ惑星に配置するゲーム卓の種別</summary>
public enum CasinoTableKind
{
    Chinchiro,
    Roulette,
    PlayCard,
    Slot,
}

/// <summary>卓1台ぶんの配置定義（緯度経度は度・惑星中心基準）</summary>
public readonly struct CasinoTableEntry
{
    /// <summary>生成される GameObject 名</summary>
    public readonly string Name;
    public readonly CasinoTableKind Kind;
    /// <summary>緯度（度）。90 = 北極</summary>
    public readonly float Latitude;
    /// <summary>経度（度）</summary>
    public readonly float Longitude;
    /// <summary>接線面内の回転（度）。0 = ローカル +Z が北極方向</summary>
    public readonly float Yaw;
    /// <summary>接地判定に使う地形メッシュの GameObject 名</summary>
    public readonly string FloorName;
    /// <summary>その床の上面の |v|（惑星中心からの距離）</summary>
    public readonly float FloorRadius;

    public CasinoTableEntry(
        string name, CasinoTableKind kind, float latitude, float longitude,
        float yaw, string floorName, float floorRadius)
    {
        Name = name;
        Kind = kind;
        Latitude = latitude;
        Longitude = longitude;
        Yaw = yaw;
        FloorName = floorName;
        FloorRadius = floorRadius;
    }
}

/// <summary>卓ローカルライトの設定（値はすべてワールド単位）</summary>
public readonly struct CasinoTableLightSetting
{
    /// <summary>卓の接地面からのワールド高さ</summary>
    public readonly float WorldHeight;
    /// <summary>ワールド単位のレンジ</summary>
    public readonly float WorldRange;
    public readonly float IdleIntensity;
    public readonly float PlayIntensity;

    public CasinoTableLightSetting(
        float worldHeight, float worldRange, float idleIntensity, float playIntensity)
    {
        WorldHeight = worldHeight;
        WorldRange = worldRange;
        IdleIntensity = idleIntensity;
        PlayIntensity = playIntensity;
    }
}

/// <summary>
/// カジノ惑星のゲーム卓レイアウト定義。
/// 座標は Unity 上で干渉チェック済みの実測値。
/// 詳細は Docs/CasinoPlanetTablePlacement_Instruction.md を参照。
/// </summary>
public static class CasinoPlanetTableLayout
{
    /// <summary>惑星ルート（この GameObject の下に卓を作る）</summary>
    public const string PlanetRootName = "PlanetCasino_Terrain";

    /// <summary>卓をぶら下げるコンテナ名（既存・空）</summary>
    public const string TablesRootName = "CasinoTables";

    /// <summary>惑星中心（ワールド）</summary>
    public static readonly Vector3 PlanetCenter = new Vector3(250f, 0f, 0f);

    /// <summary>床レイキャストの開始半径（惑星中心から）</summary>
    public const float ProbeStartRadius = 130f;

    /// <summary>床レイキャストの最大距離</summary>
    public const float ProbeDistance = 45f;

    /// <summary>床の上面と判定する |v| の許容誤差。側面・裾を拾わないための値</summary>
    public const float FloorRadiusTolerance = 0.15f;

    /// <summary>卓ライトの色（暖色）</summary>
    public static readonly Color TableLightColor = new Color(1f, 0.85f, 0.65f);

    /// <summary>卓ライトの子 GameObject 名</summary>
    public const string TableLightObjectName = "TableLight";

    public static string GetPrefabPath(CasinoTableKind kind)
    {
        // カジノ惑星専用の実寸バリアントを使う。スケールと物理設定はバリアント側に焼き込んである。
        // 元プレハブは CasinoScene と共有しているため変更しない。
        const string dir = "Assets/Prefabs/CasinoTable/PlanetVariants/";
        switch (kind)
        {
            case CasinoTableKind.Chinchiro: return dir + "pfb_Chinchiro_Planet.prefab";
            case CasinoTableKind.Roulette:  return dir + "pfb_Roulette_Planet.prefab";
            case CasinoTableKind.PlayCard:  return dir + "pfb_PlayCard_Planet.prefab";
            case CasinoTableKind.Slot:      return dir + "pfb_Slot_Planet.prefab";
            default: return null;
        }
    }

    /// <summary>
    /// 種別ごとのフットプリント（X = ローカル幅 / Y = ローカル奥行、単位 m）。検証にのみ使う。
    /// 実寸バリアントのワールド実寸に約5cmの余裕を足した値。
    /// </summary>
    public static Vector2 GetFootprint(CasinoTableKind kind)
    {
        // 実寸バリアントの実測値に約5cmの余裕を足したもの
        switch (kind)
        {
            case CasinoTableKind.Chinchiro: return new Vector2(1.85f, 0.90f);
            case CasinoTableKind.Roulette:  return new Vector2(2.95f, 1.55f);
            // PlayCard はシーンのインスタンス側に localScale 0.1301 の override が乗っており、
            // プレハブ資産の 0.1084 より 1.2 倍大きい。実測 1.44 × 2.88 に約5cmの余裕を足す。
            case CasinoTableKind.PlayCard:  return new Vector2(1.49f, 2.93f);
            case CasinoTableKind.Slot:      return new Vector2(1.30f, 1.10f);
            default: return Vector2.one;
        }
    }

    public static CasinoTableLightSetting GetLightSetting(CasinoTableKind kind)
    {
        // 高さ・レンジはワールド単位。実寸の卓（高さ 0.16〜1.90m）の頭上 1m 前後に置く
        switch (kind)
        {
            case CasinoTableKind.Chinchiro: return new CasinoTableLightSetting(1.2f, 3.0f, 0.75f, 3.0f);
            case CasinoTableKind.Roulette:  return new CasinoTableLightSetting(2.4f, 3.5f, 0.75f, 3.0f);
            case CasinoTableKind.PlayCard:  return new CasinoTableLightSetting(2.3f, 3.5f, 0.75f, 3.0f);
            case CasinoTableKind.Slot:      return new CasinoTableLightSetting(2.7f, 3.0f, 0.75f, 3.0f);
            default: return new CasinoTableLightSetting(2.0f, 3.0f, 0.75f, 3.0f);
        }
    }

    /// <summary>一括生成する卓の配置定義</summary>
    public static readonly CasinoTableEntry[] Entries =
    {
        // --- Chinchiro Corner（南・沈下エリア / 床 |v| = 99.00） ---
        // 中央に主卓1台、その外周の円に6台（方位 ±30 / ±90 / ±150）の計7台。
        // 方位は 0 = 北極方向・+ = 東。方位 0 は中央ハブからの通路なので卓を置かない。
        //
        // 円の中心は床の中心ではなく、発光リング pfb_SM_Line_Ring_8m の中心
        // （緯度 57.91436 / 経度 -90）に取ってある。床の中心はここから 0.91m 北にあり、
        // 床基準で並べると南側だけ卓がリングへ食い込む。
        // 円の大きさは中心角 0.0556rad ＝ 半径99m 換算で 5.50m。リング半径 4.075m の
        // すぐ外側 0.50m に外周卓の内縁が来る（Card Deck と同じ間合い）。
        //
        // ⚠ 中央にあった pfb_SM_Pedestal_Round_4m と pfb_SM_Neon_Chinchiro は主卓と重なるため、
        //    西（方位 -90・リング中心から 11.0m）へ移設し、面をエリア中心へ向けた。
        //    ルーレットと同じ「南端へ置く」はできない。このエリアは北の
        //    COL_Nav_Ramp_Chinchiro_In と南の COL_Nav_Ramp_Chinchiro_Out で通り抜けになっていて、
        //    南に置くと出口ランプの正面を半径 2.08m の台座で塞ぐ。斜め（方位 ±135 付近）も
        //    既存の pfb_SM_Pedestal_Round_2m と重なる。東西だけが端まで 22m あって空いている。
        // ⚠ 装飾を置く権威は Assets/Scripts/Editor/CasinoPlanetEnvironmentAreas.cs で、
        //    そちらにも同じ位置を入れてある（SunkenAreaConfig の NeonBearing = 270 / NeonArc = 11.1111）。
        //    「Tools/SpaceCasino/Casino Planet Environment」のエリア再生成は ClearArea で
        //    エリアごと作り直すが、回しても台座とネオンはこの位置に出る（実測で位置差 0.00000m）。
        //    動かすときは必ず両方を直すこと。片方だけだと再生成で巻き戻る。
        // ⚠ ただし ChinchiroCorner の再生成そのものは無害ではない。シーンの子は 67 個に対して
        //    生成スクリプトの出力は 66 個で、街灯 pfb_SM_Lamp_Casino_A が実物6・生成4、
        //    境界ポール pfb_SM_BoundaryPole_Plain が実物37・生成38 とずれている（今回より前からの差）。
        //    回すと街灯が2本消えてポールが1本増える。RouletteRing は 95 個で完全に一致している。
        // ⚠ 「配置を検証」の合格窓は R = 4.70〜6.90（外側は西へ移した台座、内側は卓どうしで割れる）。
        //    5.50 での実測は装飾クリアランス 2.49m・卓どうし 3.55m。基準（0.70m / 1.80m）の
        //    1.5倍（1.05m / 2.70m）を目標にしており、どちらもそれを上回っている。
        //
        // 卓の前面（ディーラー側）は局所 +X。ToRotation の定義から「前面の方位 = yaw + 90」。
        //
        // ⚠ yaw = 方位 - 90 にしてはいけない。球面では「中心から見た出発方位」と
        //    「卓の位置から見た外向き方位」が緯線の収束ぶんずれる（実測で最大 5.06°＝E/W）。
        //    下の yaw は卓ごとに実測した外向き方位から求めた値。
        //    中央卓だけは外向きが定義できないので、北の通路から入ってきたプレイヤーが
        //    手前に立つよう前面を南へ向けている（yaw = 90）。
        // ⚠ 既存の C / W / E を先頭に固定し、増設分は末尾へ足すこと（Card Deck と同じ規約）。
        //    シーンの階層順もこの Entries 順に揃える。
        new CasinoTableEntry("Chinchiro_C",  CasinoTableKind.Chinchiro, 57.91436f, -90.00000f,  90.0000f, "ChinchiroCorner_Floor",  99.00f),
        new CasinoTableEntry("Chinchiro_W",  CasinoTableKind.Chinchiro, 57.77365f, -95.97684f, 174.9387f, "ChinchiroCorner_Floor",  99.00f),
        new CasinoTableEntry("Chinchiro_E",  CasinoTableKind.Chinchiro, 57.77365f, -84.02317f,   5.0613f, "ChinchiroCorner_Floor",  99.00f),
        new CasinoTableEntry("Chinchiro_NE", CasinoTableKind.Chinchiro, 60.63243f, -86.75460f, -57.2092f, "ChinchiroCorner_Floor",  99.00f),
        new CasinoTableEntry("Chinchiro_SE", CasinoTableKind.Chinchiro, 55.12530f, -87.21686f,  62.3222f, "ChinchiroCorner_Floor",  99.00f),
        new CasinoTableEntry("Chinchiro_SW", CasinoTableKind.Chinchiro, 55.12530f, -92.78315f, 117.6778f, "ChinchiroCorner_Floor",  99.00f),
        new CasinoTableEntry("Chinchiro_NW", CasinoTableKind.Chinchiro, 60.63243f, -93.24541f,-122.7908f, "ChinchiroCorner_Floor",  99.00f),

        // --- Card Deck（東 / 床 |v| = 101.60） ---
        // 中央に主卓1台、内側の円に6台（方位 ±30 / ±90 / ±150）、外側の弧に4台（方位 ±60 / ±120）の計11台。
        // エリア中心は緯度 58.49 / 経度 0。方位は 0 = 北極方向・+ = 東。
        // 以下は内側の円についての説明で、外側の弧は該当エントリの直前に別途書いてある。
        // 円の大きさはエリア中心からの中心角 0.0513rad = 半径100m 換算で 5.13m。
        // 床は |v| ≒ 101.6 にあるので、床の上を歩いて測った実弧長は約 5.21m になる。
        // 外周卓の中心はエリア中心から実測 5.211m、内縁は 4.47m（どちらもワールドの実距離）。
        // 床の発光リング（半径 4.00m）のすぐ外側 0.47m に来る。
        //
        // ⚠ この半径は広げられない。ReportValidation の2つの基準
        //    「装飾クリアランス 0.70m 以上」「卓どうし 1.80m 以上」を同時に満たすのは
        //    R = 5.01〜5.28 の窓だけで、5.13 はその中央。広げると鉢植え・案内板・街灯へ、
        //    縮めると卓どうしが基準を割る。装飾を動かせば広げられるが、それは別作業。
        // ⚠ 余裕は薄い。卓どうしの基準を割る臨界は R ≒ 5.004 で、選んだ 5.13 との差は 0.13 しかない。
        //    GetFootprint の PlayCard の余白を数cm広げるだけでも基準割れに転ぶ。
        //    しかも ReportValidation は基準割れでも警告ログを出すだけで処理は止めないので、
        //    このあたりを触ったら「配置を検証」を必ず回してログを目で読むこと。
        //
        // 卓の前面（ディーラー側）は局所 +X。ToRotation の定義から
        // 「前面の方位 = yaw + 90」になる（方位は卓の位置の接平面で測る）。
        //
        // ⚠ yaw = 方位 - 90 にしてはいけない。球面では「エリア中心から見た出発方位」と
        //    「卓の位置から見た外向き方位」が緯線の収束ぶんずれる。ずれ幅は中心から遠いほど大きく、
        //    実測で内側の円が最大 4.78°（E/W）、外側の弧が最大 11.57°（ENE/WNW）。
        //    素朴に引くとその角度だけ放射方向から傾き、円形に並んで見えなくなる。
        //    下の yaw は卓ごとに実測した外向き方位から求めた値。小数点4桁に丸めているので
        //    残差はちょうど 0 ではないが 0.0001° 未満で、実用上は完全に外向きになる。
        //    中央卓だけは外向きが定義できないので、北の通路から入ってきたプレイヤーが
        //    手前に座るよう前面を南へ向けている（yaw = 90）。
        //
        // ⚠ Mirror の CasinoTableSession は AttachBridgeFor の GetComponentsInChildren 順、
        //    つまり「シーンの階層順」に割り当てられる。卓を一括生成すればこの Entries 順に
        //    生成されるので両者は一致するが、手で足すときは階層順も Entries と揃えること。
        //    どちらの順でも、既存の C / W / E を先頭に固定し増設分は末尾へ足す。
        new CasinoTableEntry("PlayCard_C",   CasinoTableKind.PlayCard, 58.49001f,  0.00000f,   90.0000f, "CardDeck_Floor", 101.60f),
        new CasinoTableEntry("PlayCard_W",   CasinoTableKind.PlayCard, 58.36727f, -5.61075f,  175.2187f, "CardDeck_Floor", 101.60f),
        new CasinoTableEntry("PlayCard_E",   CasinoTableKind.PlayCard, 58.36727f,  5.61075f,    4.7813f, "CardDeck_Floor", 101.60f),
        new CasinoTableEntry("PlayCard_NE",  CasinoTableKind.PlayCard, 61.00204f,  3.03165f,  -57.3806f, "CardDeck_Floor", 101.60f),
        new CasinoTableEntry("PlayCard_SE",  CasinoTableKind.PlayCard, 55.91611f,  2.62222f,   62.2048f, "CardDeck_Floor", 101.60f),
        new CasinoTableEntry("PlayCard_SW",  CasinoTableKind.PlayCard, 55.91611f, -2.62222f,  117.7952f, "CardDeck_Floor", 101.60f),
        new CasinoTableEntry("PlayCard_NW",  CasinoTableKind.PlayCard, 61.00204f, -3.03165f, -122.6194f, "CardDeck_Floor", 101.60f),

        // 二重目の弧。内側6台の隙間（方位 ±60 / ±120）へ差し込む4台で、中心角 0.1275rad
        // ＝半径100m 換算で 12.75m（床の上の実弧長は約 12.95m）。向きは内側と同じく外向き。
        //
        // ⚠ 南北軸には置けない。北（方位0）は中央ハブからの通路そのもので、
        //    南（方位180）はホログラム台座（弧長9.5m・円近似の半径2.08m）を外へ避けると
        //    今度は床の南端（弧長13.1m）から卓の隅がはみ出す。挟まって解が無い。
        //    このため「南北軸上に1台＋左右対称の1対」という3台組は作れず、4台になっている。
        // ⚠ 合格窓は 12.5〜13.0 と狭い（12.25 は装飾 0.64m、13.25 は 0.60m で基準割れ）。
        //    12.75 での「配置を検証」の実測は、外側4台の装飾クリアランスが 0.94〜2.09m、
        //    隅の床外れ 0、外側4台が絡む卓間の最小が 6.31m。
        //    エリア全体の最小値（装飾 0.83m / 卓間 1.93m）はどちらも内側の円の側にあり、
        //    外側の弧を足しても動いていない。
        new CasinoTableEntry("PlayCard_ENE", CasinoTableKind.PlayCard, 61.50484f, 13.34519f,  -18.4260f, "CardDeck_Floor", 101.60f),
        new CasinoTableEntry("PlayCard_ESE", CasinoTableKind.PlayCard, 54.33111f, 10.88576f,   39.0824f, "CardDeck_Floor", 101.60f),
        new CasinoTableEntry("PlayCard_WSW", CasinoTableKind.PlayCard, 54.33111f,-10.88576f,  140.9176f, "CardDeck_Floor", 101.60f),
        new CasinoTableEntry("PlayCard_WNW", CasinoTableKind.PlayCard, 61.50484f,-13.34519f, -161.5740f, "CardDeck_Floor", 101.60f),

        // --- Central Hub（北極の環状広場 / 床 |v| = 100.20・極からの弧長 12.6m） ---
        // 放射路（経度 0/90/135/180/-90・幅9m）を避けた3つの扇形へ2台ずつ
        new CasinoTableEntry("Slot_0",       CasinoTableKind.Slot,    82.7807f,  30.0f, 0f, "CentralHub",            100.20f),
        new CasinoTableEntry("Slot_1",       CasinoTableKind.Slot,    82.7807f,  60.0f, 0f, "CentralHub",            100.20f),
        new CasinoTableEntry("Slot_2",       CasinoTableKind.Slot,    82.7807f, -30.0f, 0f, "CentralHub",            100.20f),
        new CasinoTableEntry("Slot_3",       CasinoTableKind.Slot,    82.7807f, -60.0f, 0f, "CentralHub",            100.20f),
        new CasinoTableEntry("Slot_4",       CasinoTableKind.Slot,    82.7807f,-120.0f, 0f, "CentralHub",            100.20f),
        new CasinoTableEntry("Slot_5",       CasinoTableKind.Slot,    82.7807f,-150.0f, 0f, "CentralHub",            100.20f),
    };

    /// <summary>緯度経度から惑星中心基準の単位方向ベクトルを作る</summary>
    public static Vector3 ToDirection(float latitudeDeg, float longitudeDeg)
    {
        float lat = latitudeDeg * Mathf.Deg2Rad;
        float lon = longitudeDeg * Mathf.Deg2Rad;
        return new Vector3(
            Mathf.Cos(lat) * Mathf.Cos(lon),
            Mathf.Sin(lat),
            Mathf.Cos(lat) * Mathf.Sin(lon));
    }

    /// <summary>接地点と yaw から卓の回転を作る。yaw=0 でローカル +Z が北極方向を向く</summary>
    public static Quaternion ToRotation(Vector3 groundPoint, float yawDeg)
    {
        Vector3 up = (groundPoint - PlanetCenter).normalized;
        Vector3 forward = Vector3.ProjectOnPlane(Vector3.up, up).normalized;
        if (forward.sqrMagnitude < 1e-6f)
            forward = Vector3.ProjectOnPlane(Vector3.forward, up).normalized;
        return Quaternion.AngleAxis(yawDeg, up) * Quaternion.LookRotation(forward, up);
    }
}

#endif
