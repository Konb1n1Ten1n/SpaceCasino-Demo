using UnityEngine;

/// <summary>
/// カジノ惑星の「陸地（台地）の外形」を方位1°刻みの極角テーブルとして保持する ScriptableObject。
/// プレイヤー（球面カメラ）が海・崖の側へ出ないようにするための境界データ。
///
/// テーブルは Tools/SpaceCasino/Casino Planet/Bake Player Surface Bounds で地形メッシュから焼き込む。
/// 手編集は想定していない（焼き直しで上書きされる）。
///
/// 座標系の約束（既存の CasinoPlanetEnvironmentBuilder と同一にすること）:
///   緯度 lat = Asin(dir.y)、経度 lon = Atan2(dir.z, dir.x)   ※いずれも度・惑星ローカル空間
///   極角 θ  = 90 − lat（北極が θ=0）、弧距離 s = R · θ[rad]
/// </summary>
[CreateAssetMenu(
    fileName = "CasinoPlanetSurfaceBounds",
    menuName = "SpaceCasino/CasinoPlanetSurfaceBounds")]
public class CasinoPlanetSurfaceBoundsSO : ScriptableObject
{
    /// <summary>経度ビンの数（1ビン＝1°）。</summary>
    public const int BinCount = 360;

    [Tooltip("焼き込み時の惑星半径（m）。弧距離とマージンの換算に使う")]
    [SerializeField] float m_PlanetRadius = 100f;

    [Tooltip("方位別の境界極角（度）。index 0 が経度 -180°〜-179°、ビン中心は index + 0.5 - 180")]
    [SerializeField] float[] m_BoundaryPolarAngleDeg = new float[BinCount];

    [Tooltip("焼き込み元の情報（メッシュ名・日付など。デバッグ用）")]
    [SerializeField, TextArea] string m_BakeInfo;

    public float PlanetRadius => m_PlanetRadius;

    /// <summary>テーブルが焼き込み済みで使用可能かどうか。</summary>
    public bool IsValid =>
        m_BoundaryPolarAngleDeg != null
        && m_BoundaryPolarAngleDeg.Length == BinCount
        && m_PlanetRadius > 0f;

    /// <summary>エディタの焼き込みツールから書き込む。ランタイムからは呼ばない。</summary>
    public void SetBakedData(float planetRadius, float[] boundaryPolarAngleDeg, string bakeInfo)
    {
        m_PlanetRadius = planetRadius;
        m_BoundaryPolarAngleDeg = boundaryPolarAngleDeg;
        m_BakeInfo = bakeInfo;
    }

    /// <summary>単位方向ベクトル（惑星ローカル）を緯度経度[度]へ変換する。</summary>
    public static void DirectionToLatLon(Vector3 direction, out float latDeg, out float lonDeg)
    {
        Vector3 normalized = direction.normalized;
        latDeg = Mathf.Asin(Mathf.Clamp(normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
        lonDeg = Mathf.Atan2(normalized.z, normalized.x) * Mathf.Rad2Deg;
    }

    /// <summary>緯度経度[度]を単位方向ベクトル（惑星ローカル）へ変換する。</summary>
    public static Vector3 LatLonToDirection(float latDeg, float lonDeg)
    {
        float lat = latDeg * Mathf.Deg2Rad;
        float lon = lonDeg * Mathf.Deg2Rad;
        return new Vector3(
            Mathf.Cos(lat) * Mathf.Cos(lon),
            Mathf.Sin(lat),
            Mathf.Cos(lat) * Mathf.Sin(lon)).normalized;
    }

    /// <summary>
    /// 指定経度における境界の極角（度）を返す。隣接ビンと円環補間する。
    /// </summary>
    public float GetBoundaryPolarAngleDeg(float lonDeg)
    {
        if (!IsValid) return 180f;

        // ビン中心が index + 0.5 なので、0.5 引いた連続位置で線形補間する
        float position = (Mathf.Repeat(lonDeg + 180f, 360f) / 360f) * BinCount - 0.5f;
        int lower = Mathf.FloorToInt(position);
        float t = position - lower;
        int i0 = ((lower % BinCount) + BinCount) % BinCount;
        int i1 = (i0 + 1) % BinCount;
        return Mathf.Lerp(m_BoundaryPolarAngleDeg[i0], m_BoundaryPolarAngleDeg[i1], t);
    }

    /// <summary>
    /// 惑星ローカルの方向ベクトルを陸地の内側へクランプする。
    /// 経度は変えずに極角だけ戻すので、境界に押し当てると縁に沿ってスライドする。
    /// </summary>
    /// <param name="localDirection">判定する方向（惑星ローカル・正規化不要）</param>
    /// <param name="marginMeters">境界より内側に確保する余白（弧長 m）</param>
    /// <param name="clampedDirection">クランプ後の方向（範囲内ならそのまま）</param>
    /// <returns>クランプが発生したら true</returns>
    public bool TryClampDirection(Vector3 localDirection, float marginMeters, out Vector3 clampedDirection)
    {
        clampedDirection = localDirection.normalized;
        if (!IsValid) return false;

        DirectionToLatLon(clampedDirection, out float latDeg, out float lonDeg);
        float polarDeg = 90f - latDeg;

        float marginDeg = marginMeters / m_PlanetRadius * Mathf.Rad2Deg;
        float limitDeg = GetBoundaryPolarAngleDeg(lonDeg) - marginDeg;
        if (limitDeg < 0f) limitDeg = 0f;

        if (polarDeg <= limitDeg) return false;

        clampedDirection = LatLonToDirection(90f - limitDeg, lonDeg);
        return true;
    }
}
