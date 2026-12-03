using UnityEngine;

namespace SpaceCasino.UI.Minimap
{
    /// <summary>盤面へ落とすときの距離の取り方</summary>
    public enum MinimapProjectionMode
    {
        /// <summary>
        /// 正射投影。惑星を真上から見たままの絵になる（中心からの距離が sinθ）。
        /// 手前は広く取れるが、地平線ぎわで間隔が潰れて遠くの目標が外周に団子になる。
        /// </summary>
        Orthographic = 0,

        /// <summary>
        /// 等距離方位図法。中心からの距離を視点からの角度に比例させる。
        /// 半球ぜんぶが均等に広がるので、離れた卓や施設も潰れずに読める（既定）。
        /// </summary>
        Equidistant = 1,

        /// <summary>惑星に固定した全体メルカトル図。極の発散を避けて緯度約85度まで表示する。</summary>
        GlobalMercator = 2,
    }

    /// <summary>
    /// 球面上の位置を自機中心の地図へ写す基底。周辺表示では球面距離をメートルで扱う。
    /// 盤面の上方向は移動に沿って引き継ぎ、視点操作では回さない。
    /// </summary>
    public readonly struct MinimapBasis
    {
        /// <summary>惑星の中心（ワールド）</summary>
        public readonly Vector3 Center;

        /// <summary>視点の真上（惑星中心 → 視点の単位ベクトル）</summary>
        public readonly Vector3 Up;

        /// <summary>盤面の +Y にあたるワールド方向（接平面上の北）</summary>
        public readonly Vector3 North;

        /// <summary>盤面の +X にあたるワールド方向（北を上にしたときの右＝東）</summary>
        public readonly Vector3 East;

        /// <summary>盤面へ落とすときの距離の取り方</summary>
        public readonly MinimapProjectionMode Mode;

        /// <summary>周辺表示の半幅（m）。0 のときだけ旧半球投影を使う。</summary>
        public readonly float HalfRangeMeters;
        public readonly float PlanetRadius;

        /// <summary>全体地図の中心XYと半幅Z。メルカトル座標をπで割った単位。</summary>
        public readonly Vector3 GlobalWindow;

        public MinimapBasis(Vector3 center, Vector3 up, Vector3 north, MinimapProjectionMode mode)
        {
            Center = center;
            Up = up;
            North = north;
            Mode = mode;
            HalfRangeMeters = 0f;
            PlanetRadius = 1f;
            GlobalWindow = new Vector3(0f, 0f, 1f);

            // 北を上にした地図で右が東になる向き。Unity では Cross(up, forward) が right に一致する
            East = Vector3.Cross(up, north);
        }

        public MinimapBasis(Vector3 center, Vector3 up, Vector3 north, Vector3 globalWindow)
            : this(center, up, north, MinimapProjectionMode.GlobalMercator)
        {
            GlobalWindow = new Vector3(globalWindow.x, globalWindow.y, Mathf.Max(.01f, globalWindow.z));
        }

        public MinimapBasis(Vector3 center, Vector3 up, Vector3 north, float radius, float halfRange)
            : this(center, up, north, MinimapProjectionMode.Equidistant)
        {
            PlanetRadius = Mathf.Max(0.01f, radius);
            HalfRangeMeters = Mathf.Max(0.01f, halfRange);
        }

        /// <summary>周辺地図の点を球面方向へ戻す。水域と活動範囲もこの逆投影に揃える。</summary>
        public Vector3 UnprojectDirection(Vector2 point)
        {
            if (Mode == MinimapProjectionMode.GlobalMercator)
            {
                point = point * GlobalWindow.z + new Vector2(GlobalWindow.x, GlobalWindow.y);
                float longitude = point.x * Mathf.PI;
                float latitude = 2f * Mathf.Atan(Mathf.Exp(point.y * Mathf.PI)) - Mathf.PI * .5f;
                return North * Mathf.Sin(latitude) +
                    (East * Mathf.Sin(longitude) + Up * Mathf.Cos(longitude)) * Mathf.Cos(latitude);
            }
            float length = point.magnitude;
            float theta = length * HalfRangeMeters / PlanetRadius;
            return length < 1e-6f ? Up :
                Up * Mathf.Cos(theta) + (East * point.x + North * point.y) * (Mathf.Sin(theta) / length);
        }

        /// <summary>
        /// ワールド座標を盤面座標（各成分 -1〜1、原点が盤面中心）へ落とす。
        /// 戻り値が false のときは惑星の裏側、または惑星中心そのもので、盤面に出してはいけない。
        /// 周辺表示では各軸の ±1 が設定した半幅にあたる。範囲外の点は呼び出し元で除外する。
        /// </summary>
        public bool TryProject(Vector3 worldPosition, out Vector2 disc)
        {
            Vector3 direction = worldPosition - Center;
            float sqrMagnitude = direction.sqrMagnitude;

            // 惑星中心に置かれた入れ物（座標が中心のまま親だけ動かす構成）は方向が決まらないので除外する
            if (sqrMagnitude < 1e-6f)
            {
                disc = Vector2.zero;
                return false;
            }

            direction /= Mathf.Sqrt(sqrMagnitude);

            if (Mode == MinimapProjectionMode.GlobalMercator)
            {
                float latitude = Mathf.Asin(Mathf.Clamp(Vector3.Dot(direction, North), -1f, 1f));
                float limit = 2f * Mathf.Atan(Mathf.Exp(Mathf.PI)) - Mathf.PI * .5f;
                if (Mathf.Abs(latitude) > limit)
                {
                    disc = Vector2.zero;
                    return false;
                }
                disc = new Vector2(Mathf.Atan2(Vector3.Dot(direction, East), Vector3.Dot(direction, Up)),
                    Mathf.Log(Mathf.Tan(Mathf.PI * .25f + latitude * .5f))) / Mathf.PI;
                disc = (disc - new Vector2(GlobalWindow.x, GlobalWindow.y)) / GlobalWindow.z;
                return true;
            }

            float front = Vector3.Dot(direction, Up);
            if (front < 0f)
            {
                disc = Vector2.zero;
                return false;
            }

            // 接平面へ落とした成分。長さはそのまま sinθ（θ は視点からの角度）になる
            Vector2 plane = new Vector2(Vector3.Dot(direction, East), Vector3.Dot(direction, North));

            if (Mode == MinimapProjectionMode.Orthographic)
            {
                disc = plane;
                return true;
            }

            float planeLength = plane.magnitude;
            if (planeLength < 1e-5f)
            {
                // 視点の真下。角度 0 なので盤面の中心
                disc = Vector2.zero;
                return true;
            }

            float theta = Mathf.Atan2(planeLength, front);
            float scale = HalfRangeMeters > 0f ? PlanetRadius / HalfRangeMeters : 2f / Mathf.PI;
            disc = plane * (theta * scale / planeLength);
            return true;
        }
    }

    /// <summary>
    /// 投影の基底を組み立てるための計算。状態は持たない。
    /// </summary>
    public static class MinimapProjection
    {
        /// <summary>角丸矩形の外周までの符号付き距離。負が内側。シェーダーと同じ式。</summary>
        public static float RoundedEdgeDistance(Vector2 point, float cornerRadius = 0.12f)
        {
            Vector2 q = new Vector2(Mathf.Abs(point.x), Mathf.Abs(point.y)) - Vector2.one * (1f - cornerRadius);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude
                + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - cornerRadius;
        }

        /// <summary>地表法線の変化だけを最小回転で運び、地図を北へ回し直さない。</summary>
        public static Vector3 TransportNorth(Vector3 previousUp, Vector3 up, Vector3 north)
        {
            Quaternion rotation = Vector3.Dot(previousUp, up) < -0.99999f
                ? Quaternion.AngleAxis(180f, north)
                : Quaternion.FromToRotation(previousUp, up);
            return TryProjectOnTangentPlane(up, rotation * north, out Vector3 result)
                ? result : AnyTangent(up);
        }

        /// <summary>
        /// 極付近で「北」が定まらないと判断する閾値（接平面へ落とした北の長さ＝視点と極軸のなす角の sin）。
        /// 0.09 は極からおよそ 5 度以内にあたる。
        /// </summary>
        public const float PoleSinThreshold = 0.09f;

        /// <summary>
        /// 惑星の極軸を接平面へ落として「盤面の北」を求める。
        /// 視点が極の真上にあると北が定まらないので、そのときは false を返す
        /// （呼び出し側は直前の北を保持し続けること。ここで作り直すと極を跨ぐたびに地図が飛ぶ）。
        /// </summary>
        public static bool TryComputeNorthTangent(Vector3 up, Vector3 poleAxis, out Vector3 northTangent)
        {
            Vector3 tangent = poleAxis - up * Vector3.Dot(poleAxis, up);
            float magnitude = tangent.magnitude;

            if (magnitude < PoleSinThreshold)
            {
                northTangent = Vector3.zero;
                return false;
            }

            northTangent = tangent / magnitude;
            return true;
        }

        /// <summary>
        /// 任意のベクトルを接平面へ落として正規化する。落とした結果が消えるときは false。
        /// </summary>
        public static bool TryProjectOnTangentPlane(Vector3 up, Vector3 vector, out Vector3 result)
        {
            Vector3 tangent = vector - up * Vector3.Dot(vector, up);
            float magnitude = tangent.magnitude;

            if (magnitude < 1e-4f)
            {
                result = Vector3.zero;
                return false;
            }

            result = tangent / magnitude;
            return true;
        }

        /// <summary>
        /// 接平面上の適当な単位ベクトル。北も直前の北も使えなくなったときの最終手段。
        /// </summary>
        public static Vector3 AnyTangent(Vector3 up)
        {
            Vector3 seed = Mathf.Abs(Vector3.Dot(up, Vector3.up)) > 0.9f ? Vector3.forward : Vector3.up;
            return TryProjectOnTangentPlane(up, seed, out Vector3 tangent) ? tangent : Vector3.forward;
        }

        /// <summary>
        /// 盤面上での向き（度）。0 が北で、東回り（時計回り）に増える。
        /// UI の矢印へは Z 回転 -heading を入れると北固定の地図と向きが一致する。
        /// </summary>
        public static float ComputeHeadingDegrees(in MinimapBasis basis, Vector3 forward, Vector3 fallbackForward)
        {
            if (!TryProjectOnTangentPlane(basis.Up, forward, out Vector3 tangent))
            {
                // 真下（または真上）を向いていて前方が接平面に落ちない。カメラの上方向で代用する
                if (!TryProjectOnTangentPlane(basis.Up, fallbackForward, out tangent))
                    return 0f;
            }

            return Mathf.Atan2(Vector3.Dot(tangent, basis.East), Vector3.Dot(tangent, basis.North)) * Mathf.Rad2Deg;
        }

        /// <summary>全体地図では矢印の所在地の経線を使う。カメラの高度は向きに影響させない。</summary>
        public static float ComputeHeadingAtPosition(in MinimapBasis basis, Vector3 position,
            Vector3 forward, Vector3 fallbackForward)
        {
            if (basis.Mode != MinimapProjectionMode.GlobalMercator)
                return ComputeHeadingDegrees(basis, forward, fallbackForward);
            Vector3 up = (position - basis.Center).normalized;
            if (!TryProjectOnTangentPlane(up, basis.North, out Vector3 north)) return 0f;
            var local = new MinimapBasis(basis.Center, up, north, MinimapProjectionMode.Equidistant);
            return ComputeHeadingDegrees(local, forward, fallbackForward);
        }
    }
}
