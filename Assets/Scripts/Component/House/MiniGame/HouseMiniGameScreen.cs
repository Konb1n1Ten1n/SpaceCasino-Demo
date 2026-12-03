using TMPro;
using UnityEngine;

namespace SpaceCasino.House
{
    /// <summary>
    /// 筐体のディスプレイ面。ゲーム画面はこの面の 4 隅をメインカメラで投影した矩形に
    /// 合わせて描かれる（<see cref="GalaxyPioneer.GalaxyPioneerUI"/> が毎フレーム合わせる）。
    /// 筐体プレハブの <c>ScreenAnchor</c> に 1 つだけ付ける。
    ///
    /// ⚠️ <b>ゲーム画面を World Space Canvas としてこの面に直接貼ってはいけない。</b>
    ///    家の屋内はワールド座標 z = −20000 にあり、float の最小刻みが約 2mm になる。
    ///    画面から 40cm の距離ではそれが 5〜6 px の段差になり、枠線と文字が手描きのように
    ///    波打つ（2026-09-03 に Play Mode で実測。AA・ポストプロセスを切っても残り、
    ///    屋内を z = −1000 へ動かした瞬間に直った）。UI は原点近くにある UI Camera の
    ///    ScreenSpaceCamera キャンバスに描き、この面はあくまで「どこに映すか」の型紙にする。
    ///
    /// ⚠️ <b>この Transform の localScale は「画面の実寸（メートル）」そのものである。</b>
    ///    ローカル座標系の 1×1 の正方形が、そのまま画面いっぱいに一致するよう置いてある。
    ///    <see cref="GetWorldCorners"/> はその 4 隅をワールドへ写す。
    ///    **Inspector で「Reset」したり、均一スケールのハンドルで触ったりすると壊れる。**
    ///    値は筐体の FBX の画面ポリゴンから実測して入れたもので、目分量ではない。
    ///
    /// ⚠️ 位置はガラス面から<b>法線方向へ 2mm 手前</b>に出してある。カメラの寄せ先は
    ///    ここを基準に決めるので、ガラスにめり込まないための余裕である。
    ///
    /// ⚠️ 縦横比は画面の基準解像度 1920×1080 と一致していなければならない。ずれると
    ///    見た目が歪む（実効スケールが縦横で変わる）。<see cref="OnValidate"/> が見張る。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HouseMiniGameScreen : MonoBehaviour
    {
        /// <summary>Canvas の基準解像度。<see cref="RetroUiFactory"/> の全画面版と揃えてある。</summary>
        public const float REFERENCE_WIDTH = 1920f;
        public const float REFERENCE_HEIGHT = 1080f;

        [Header("カメラの寄せ")]
        [Tooltip("画面が視界に占める余白。1.0 で画面の四辺がちょうどビューに接し、"
               + "大きくするほど引いて筐体のベゼルが見えるようになる")]
        [SerializeField, Range(1f, 2f)] private float m_ViewMargin = 1.15f;

        [Tooltip("カメラが寄り切るまでの秒数。この間は画面の操作を受け付けない")]
        [SerializeField, Range(0.05f, 1.5f)] private float m_ApproachSeconds = 0.35f;

        [Header("ブラウン管の演出")]
        [Tooltip("走査線の濃さ。0 で消える")]
        [SerializeField, Range(0f, 0.5f)] private float m_ScanlineAlpha = 0.10f;

        [Tooltip("走査線の周期（Canvas のピクセル）。1 本の暗い行 ＋ 残りの透明な行")]
        [SerializeField, Range(2, 16)] private int m_ScanlinePeriod = 4;

        [Header("文字")]
        [Tooltip("画面に使うドット風フォント。未設定なら言語ごとの既定フォントを使う。\n"
               + "⚠️ DotGothic16 はキリル文字・ハングル・簡体字を持たないため、"
               + "CN・RU・KO では自動で既定フォントへ落とす（当てると画面じゅうが豆腐になる）")]
        [SerializeField] private TMP_FontAsset m_RetroFont;

        public float ViewMargin => m_ViewMargin;
        public float ApproachSeconds => m_ApproachSeconds;
        public float ScanlineAlpha => m_ScanlineAlpha;
        public int ScanlinePeriod => m_ScanlinePeriod;

        /// <summary>ドット風フォント。未設定なら呼び出し側が言語ごとの既定を使う。</summary>
        public TMP_FontAsset RetroFont => m_RetroFont;

        /// <summary>画面の中心（ワールド）。</summary>
        public Vector3 Center => transform.position;

        /// <summary>画面が向いている向き（ワールド・正規化済み）。カメラはこの正面に立つ。</summary>
        public Vector3 Normal => transform.forward;

        /// <summary>画面の上方向（ワールド・正規化済み）。傾いて置かれても絵が正立する。</summary>
        public Vector3 Up => transform.up;

        /// <summary>
        /// 画面の実寸（メートル）。
        /// ⚠️ <c>localScale</c> ではなく <c>lossyScale</c> を見ること。筐体プレハブが
        ///    親でスケールされて置かれる可能性があり、そのとき画面も一緒に伸びる。
        /// </summary>
        public Vector2 SizeMeters
        {
            get
            {
                Vector3 s = transform.lossyScale;
                return new Vector2(Mathf.Abs(s.x), Mathf.Abs(s.y));
            }
        }

        /// <summary>
        /// 画面の 4 隅をワールド座標で返す。並びは左下・左上・右上・右下
        /// （<c>RectTransform.GetWorldCorners</c> と同じ）。
        /// ⚠️ 配列は 4 要素以上を渡すこと。毎回確保しないよう呼び出し側で使い回す。
        /// </summary>
        public void GetWorldCorners(Vector3[] corners)
        {
            if (corners == null || corners.Length < 4) return;
            Transform t = transform;
            corners[0] = t.TransformPoint(new Vector3(-0.5f, -0.5f, 0f));
            corners[1] = t.TransformPoint(new Vector3(-0.5f, 0.5f, 0f));
            corners[2] = t.TransformPoint(new Vector3(0.5f, 0.5f, 0f));
            corners[3] = t.TransformPoint(new Vector3(0.5f, -0.5f, 0f));
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            Vector2 size = SizeMeters;
            if (size.x <= 0f || size.y <= 0f)
            {
                Debug.LogWarning(
                    $"[HouseMiniGameScreen] {name} のスケールに 0 が入っています。"
                    + "この Transform の scale は画面の実寸（m）なので、0 にすると画面が消えます。", this);
                return;
            }

            float want = REFERENCE_WIDTH / REFERENCE_HEIGHT;
            float have = size.x / size.y;
            if (Mathf.Abs(have - want) > want * 0.01f)
            {
                Debug.LogWarning(
                    $"[HouseMiniGameScreen] {name} の縦横比が {have:F4} です（{want:F4} を期待）。"
                    + "この Transform の scale は画面の実寸（m）で、Canvas の 1920×1080 と"
                    + "比が合っていないと画面が歪みます。Reset や均一スケールで触っていませんか。", this);
            }
        }
#endif
    }
}
