using UnityEngine;

/// <summary>
/// 卓面に貼り付いたテキストを、着席プレイヤーから読める向きに毎フレーム補正する。
/// バカラ卓の「PLAYER / BANKER」ラベルなどに付ける。
///
/// 以前はワールド Y 軸基準でカメラへ正対させていたが、惑星上の卓は傾いており
/// ワールドの「上」が卓の「上」と一致しない。その結果、着席視点では文字が斜めに倒れたり
/// 上下逆に見えたりしていた（CasinoScene の平らな卓でだけ成立していた前提）。
///
/// ここでは向きを卓面基準で決める：
///   - 文字面の法線 = 卓の up（文字は卓に「印字」されたように寝かせる。着席カメラは卓をほぼ真上から
///     見下ろすので、この向きが最も潰れず読める。立てると縮んで線になる）
///   - 文字の上方向 = カメラの上方向を卓面へ投影したもの（画面の水平と文字の行が平行になる）
/// </summary>
public sealed class FaceCameraBillboard : MonoBehaviour
{
    [SerializeField, Tooltip("卓面の基準。未設定なら親階層の PlayCardCtrl（卓のルート）を使い、それも無ければワールドの上を使う")]
    Transform m_SurfaceReference;

    [SerializeField, Min(0f), Tooltip("卓面から浮かせる量（ワールド単位。卓の縮尺は掛からない）。卓のクロスとの Z ファイトを避けるためのごく小さな値")]
    float m_SurfaceLift = 0.01f;

    Camera m_TargetCamera;
    Vector3 m_AnchorLocalPosition;
    bool m_HasAnchor;

    void Awake()
    {
        // 配置位置はプレハブの localPosition が権威。浮かせる分は毎フレームここから足す
        m_AnchorLocalPosition = transform.localPosition;
        m_HasAnchor = true;

        if (m_SurfaceReference == null)
        {
            var table = GetComponentInParent<PlayCardCtrl>(true);
            if (table != null)
                m_SurfaceReference = table.transform;
        }
    }

    void LateUpdate()
    {
        if (m_TargetCamera == null)
        {
            m_TargetCamera = Camera.main;
            if (m_TargetCamera == null)
                return;
        }

        Vector3 surfaceUp = m_SurfaceReference != null ? m_SurfaceReference.up : Vector3.up;

        // 行の向き：カメラの上を卓面へ投影。カメラが卓面と平行に近い（投影が潰れる）ときは
        // 「カメラから遠ざかる向き」を使い、それも潰れていれば適当な接線で代用する
        Vector3 textUp = Vector3.ProjectOnPlane(m_TargetCamera.transform.up, surfaceUp);
        if (textUp.sqrMagnitude < 0.0001f)
        {
            Vector3 basePos = m_HasAnchor && transform.parent != null
                ? transform.parent.TransformPoint(m_AnchorLocalPosition)
                : transform.position;
            textUp = Vector3.ProjectOnPlane(basePos - m_TargetCamera.transform.position, surfaceUp);
        }
        if (textUp.sqrMagnitude < 0.0001f)
            textUp = Vector3.Cross(surfaceUp, Vector3.right);
        if (textUp.sqrMagnitude < 0.0001f)
            textUp = Vector3.Cross(surfaceUp, Vector3.forward);

        // TextMeshPro の文字面は +Z を向いた側から見ると鏡文字になるので、上から読む面は forward = -up
        transform.rotation = Quaternion.LookRotation(-surfaceUp, textUp.normalized);

        if (m_HasAnchor && transform.parent != null)
            transform.position = transform.parent.TransformPoint(m_AnchorLocalPosition) + surfaceUp * m_SurfaceLift;
    }
}
