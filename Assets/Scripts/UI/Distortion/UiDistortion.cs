using UnityEngine;

namespace SpaceCasino.UI.Distortion
{
    /// <summary>
    /// UI に掛ける「ゆがみ」の変位を求める共通の式。
    ///
    /// ⚠️ ここの式は `Assets/Shaders/UI/Minimap/MinimapDisc.shader` の `MinimapDisplace()` と
    ///    同じものを書いてある。**片方だけ直すとミニマップの盤面とアイコンがずれる。**
    ///    ハッシュ関数のような桁を跳ね上げる計算を使っていないのは、C# と HLSL で
    ///    結果を一致させるため（sin の引数を小さく保てば両者の差は目に見えない）。
    ///
    /// 盤面側（シェーダー）は「描く点を q - D(q) から拾う」ことで内容を +D 方向へずらし、
    /// アイコン側（C#）は「p + D(p) に置く」。1次近似だが、この程度のゆがみでは一致して見える。
    /// </summary>
    public static class UiDistortion
    {
        /// <summary>ゆがみの形を決めるパラメータ一式</summary>
        public struct Params
        {
            /// <summary>樽状のふくらみ（外周ほど外へ押し出す）</summary>
            public float Barrel;

            /// <summary>波打ちの振幅</summary>
            public float WaveAmount;

            /// <summary>波打ちの細かさ</summary>
            public float WaveFrequency;

            /// <summary>走査線ごとの横ずれ量</summary>
            public float ScanShift;

            /// <summary>走査線の本数</summary>
            public float ScanLines;

            /// <summary>アニメーション時刻（秒）</summary>
            public float Time;
        }

        /// <summary>
        /// 正規化座標 p（円の中心が原点、盤面の縁が半径 1）に対する変位を返す。
        /// </summary>
        public static Vector2 Displace(Vector2 p, in Params parameters)
        {
            float sqrRadius = p.x * p.x + p.y * p.y;

            // 樽状のふくらみ（ブラウン管風）。
            // ⚠️ 縁（|p| = 1）で 0 になる式にしてある。単純な p * k * |p|^2 にすると
            //    円が自分の矩形の外まで膨らみ、四隅まで塗り潰されて「四角い盤面」になる。
            Vector2 displacement = p * (parameters.Barrel * (sqrRadius - 1f));

            // 波打ち。縦横で周波数と速さをずらして、格子模様に見えないようにする
            displacement.x += parameters.WaveAmount
                * Mathf.Sin(p.y * parameters.WaveFrequency + parameters.Time * 1.7f);
            displacement.y += parameters.WaveAmount
                * Mathf.Sin(p.x * parameters.WaveFrequency * 0.8f + parameters.Time * 1.3f);

            // 走査線ごとの横ずれ。行番号を整数に落としてから揺らすので、線単位でガタつく
            if (parameters.ScanShift != 0f && parameters.ScanLines > 0f)
            {
                float scanRow = Mathf.Floor((p.y * 0.5f + 0.5f) * parameters.ScanLines);
                displacement.x += parameters.ScanShift * Mathf.Sin(scanRow * 2.7f + parameters.Time * 9f);
            }

            return displacement;
        }
    }
}
