using UnityEngine;

/// <summary>
/// 家の屋内の床とドームをコードで作る。
///
/// 床は「巨大半径の球面の北極付近を切り取った円板」で、屋内の惑星（<see cref="PlanetCtrl"/>）の
/// ローカル +Y を中心に張る。半径が大きいので見た目はほぼ平らだが、建築・移動・接地は
/// 屋外とまったく同じ球面の処理がそのまま使える。
///
/// ⚠️ 床の <see cref="MeshFilter"/> はこの惑星の GameObject 自身に付けること。
///    <c>PlanetCtrl.BuildMeshSnapCache</c> はメッシュ頂点を「惑星の Transform」で
///    ワールドへ変換するため、子（＝別の Transform）に置くとスナップ点がずれる。
/// ⚠️ ドームにはコライダーを付けないこと。カメラの地形プローブは天井より外から
///    内向きにレイを撃つので、当たると天井の高さを地面と誤認してカメラが跳ね上がる。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MeshFilter))]
[RequireComponent(typeof(MeshRenderer))]
public class HouseInteriorGeometry : MonoBehaviour
{
    [Header("床")]
    [Tooltip("床の半径（m）。惑星の球面に沿った弧の長さで指定する")]
    [SerializeField, Min(1f)] private float m_FloorRadius = 14f;

    [Tooltip("床メッシュの同心リング数。建築スナップの半径方向の間隔＝床半径÷この値")]
    [SerializeField, Range(4, 64)] private int m_FloorRings = 20;

    [Tooltip("床メッシュの分割数（円周方向）")]
    [SerializeField, Range(8, 128)] private int m_FloorSegments = 64;

    [Tooltip("床の当たり判定。建築の配置レイと接地プローブがこれに当たる")]
    [SerializeField] private MeshCollider m_FloorCollider;

    [Header("ドーム")]
    [Tooltip("ドームを描く MeshFilter。床とは別の子に置く（この子にコライダーは付けない）")]
    [SerializeField] private MeshFilter m_DomeMeshFilter;

    [Tooltip("ドームの半径（m）。床の半径と揃えるとちょうど床の縁から立ち上がる")]
    [SerializeField, Min(1f)] private float m_DomeRadius = 14f;

    [Tooltip("ドームの高さ（m）。カメラのズーム上限より高くすること")]
    [SerializeField, Min(1f)] private float m_DomeHeight = 15f;

    [Tooltip("ドームの縦の分割数")]
    [SerializeField, Range(2, 64)] private int m_DomeRings = 16;

    [Tooltip("ドームの横の分割数")]
    [SerializeField, Range(8, 128)] private int m_DomeSegments = 64;

    [Tooltip("ドームの裾を床より下へ伸ばす長さ（m）。\n" +
             "⚠️ 0 にしないこと。床は球面なので縁が接平面より下がり（半径300・床半径14で約0.33m）、" +
             "ドームの根元をちょうど接平面に置くと床の縁との間に隙間ができて外の宇宙が見える。")]
    [SerializeField, Min(0f)] private float m_DomeSkirt = 1.5f;

    [Header("惑星")]
    [Tooltip("床を張る惑星。半径をここから取る。未設定なら同じ GameObject の PlanetCtrl を使う")]
    [SerializeField] private PlanetCtrl m_Planet;

    private MeshFilter m_FloorMeshFilter;

    private void Awake()
    {
        // 通常は Editor で作ってアセット化したメッシュがそのまま入っている。
        // 失われている場合だけ作り直す。
        //
        // ⚠️ 作り直すなら Awake で行うこと。PlanetCtrl.Start がこのメッシュから
        //    建築スナップのキャッシュを組み立てるので、Start では間に合わない。
        // ⚠️ 毎回無条件に作り直してはいけない。アセット化したメッシュを実行のたびに
        //    生成メッシュへ差し替えると、Play を抜けたときシーンの参照が切れる。
        if (m_FloorMeshFilter == null) TryGetComponent(out m_FloorMeshFilter);

        bool floorMissing = m_FloorMeshFilter == null || m_FloorMeshFilter.sharedMesh == null;
        bool colliderMissing = m_FloorCollider != null && m_FloorCollider.sharedMesh == null;
        bool domeMissing = m_DomeMeshFilter != null && m_DomeMeshFilter.sharedMesh == null;

        if (floorMissing || colliderMissing || domeMissing) Rebuild();
    }

    [ContextMenu("床とドームを作り直す")]
    public void Rebuild()
    {
        if (m_Planet == null) TryGetComponent(out m_Planet);
        if (m_FloorMeshFilter == null) TryGetComponent(out m_FloorMeshFilter);

        float planetRadius = ResolvePlanetRadius();
        if (planetRadius <= 0f)
        {
            Debug.LogWarning("[HouseInteriorGeometry] 惑星の半径が取れないため床を作れません。", this);
            return;
        }

        Mesh floor = BuildFloorMesh(planetRadius);
        if (m_FloorMeshFilter != null) m_FloorMeshFilter.sharedMesh = floor;
        if (m_FloorCollider != null) m_FloorCollider.sharedMesh = floor;

        if (m_DomeMeshFilter != null) m_DomeMeshFilter.sharedMesh = BuildDomeMesh(planetRadius);
    }

    /// <summary>
    /// 惑星半径を求める。<see cref="PlanetCtrl.PlanetRadius"/> は SphereCollider が
    /// 未解決だと 0 を返すので、そのときは自分でコライダーを探す。
    /// </summary>
    private float ResolvePlanetRadius()
    {
        if (m_Planet != null)
        {
            float radius = m_Planet.PlanetRadius;
            if (radius > 0f) return radius;
        }

        if (TryGetComponent(out SphereCollider sphere))
        {
            float scale = Mathf.Max(
                Mathf.Abs(transform.lossyScale.x),
                Mathf.Abs(transform.lossyScale.y),
                Mathf.Abs(transform.lossyScale.z));
            return sphere.radius * scale;
        }

        return 0f;
    }

    /// <summary>
    /// 球面の北極を中心とした円板（極座標メッシュ）を作る。
    /// 頂点は惑星ローカル座標で、中心が (0, R, 0)。
    /// </summary>
    private Mesh BuildFloorMesh(float planetRadius)
    {
        int rings = Mathf.Max(1, m_FloorRings);
        int segments = Mathf.Max(3, m_FloorSegments);

        // 弧の長さ（m）を極角（rad）へ直す。床半径が惑星半径を超えることは無い前提だが、
        // 設定ミスで半球を越えないよう安全側に丸める。
        float maxPolar = Mathf.Min(Mathf.PI * 0.5f, m_FloorRadius / planetRadius);

        var vertices = new Vector3[1 + rings * segments];
        var normals = new Vector3[vertices.Length];
        var uvs = new Vector2[vertices.Length];

        vertices[0] = new Vector3(0f, planetRadius, 0f);
        normals[0] = Vector3.up;
        uvs[0] = new Vector2(0.5f, 0.5f);

        for (int r = 1; r <= rings; r++)
        {
            float polar = maxPolar * r / rings;
            float sin = Mathf.Sin(polar);
            float cos = Mathf.Cos(polar);

            for (int s = 0; s < segments; s++)
            {
                float theta = Mathf.PI * 2f * s / segments;
                Vector3 direction = new Vector3(sin * Mathf.Cos(theta), cos, sin * Mathf.Sin(theta));

                int index = 1 + (r - 1) * segments + s;
                vertices[index] = direction * planetRadius;
                normals[index] = direction;

                float uvScale = (float)r / rings * 0.5f;
                uvs[index] = new Vector2(0.5f + uvScale * Mathf.Cos(theta), 0.5f + uvScale * Mathf.Sin(theta));
            }
        }

        var triangles = new int[segments * 3 + (rings - 1) * segments * 6];
        int t = 0;

        // 中心のファン
        for (int s = 0; s < segments; s++)
        {
            int a = 1 + s;
            int b = 1 + (s + 1) % segments;
            triangles[t++] = 0;
            triangles[t++] = b;
            triangles[t++] = a;
        }

        // リング同士
        for (int r = 1; r < rings; r++)
        {
            int innerStart = 1 + (r - 1) * segments;
            int outerStart = 1 + r * segments;

            for (int s = 0; s < segments; s++)
            {
                int next = (s + 1) % segments;
                int i0 = innerStart + s;
                int i1 = innerStart + next;
                int o0 = outerStart + s;
                int o1 = outerStart + next;

                triangles[t++] = i0;
                triangles[t++] = i1;
                triangles[t++] = o0;

                triangles[t++] = i1;
                triangles[t++] = o1;
                triangles[t++] = o0;
            }
        }

        var mesh = new Mesh { name = "HouseInteriorFloor" };
        mesh.indexFormat = vertices.Length > 65000
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// 床の中心に立てるドーム（内側から見る半楕円体の殻）を作る。
    /// 頂点は惑星ローカル座標で、床の中心 (0, R, 0) を原点とする。
    /// </summary>
    private Mesh BuildDomeMesh(float planetRadius)
    {
        int rings = Mathf.Max(2, m_DomeRings);
        int segments = Mathf.Max(3, m_DomeSegments);
        Vector3 center = new Vector3(0f, planetRadius, 0f);

        var vertices = new Vector3[(rings + 1) * (segments + 1)];
        var normals = new Vector3[vertices.Length];
        var uvs = new Vector2[vertices.Length];

        // ⚠️ 一番下のリング（r=0）は床より下に置く。理由は m_DomeSkirt の説明を読むこと。
        for (int r = 0; r <= rings; r++)
        {
            // r=0 が裾（床より下）、r=1 が床の高さ、r=rings が天頂
            float v = (float)Mathf.Max(0, r - 1) / (rings - 1);
            float polar = Mathf.PI * 0.5f * v;
            float ringRadius = Mathf.Cos(polar) * m_DomeRadius;
            float height = r == 0 ? -m_DomeSkirt : Mathf.Sin(polar) * m_DomeHeight;

            for (int s = 0; s <= segments; s++)
            {
                float theta = Mathf.PI * 2f * s / segments;
                float x = ringRadius * Mathf.Cos(theta);
                float z = ringRadius * Mathf.Sin(theta);

                int index = r * (segments + 1) + s;
                vertices[index] = center + new Vector3(x, height, z);

                // 内側から見るので法線は内向き
                Vector3 outward = new Vector3(
                    m_DomeRadius > 0f ? x / m_DomeRadius : 0f,
                    m_DomeHeight > 0f ? height / m_DomeHeight : 0f,
                    m_DomeRadius > 0f ? z / m_DomeRadius : 0f);
                normals[index] = outward.sqrMagnitude > 1e-6f ? -outward.normalized : Vector3.down;

                uvs[index] = new Vector2((float)s / segments, v);
            }
        }

        var triangles = new int[rings * segments * 6];
        int t = 0;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < segments; s++)
            {
                int i0 = r * (segments + 1) + s;
                int i1 = i0 + 1;
                int i2 = (r + 1) * (segments + 1) + s;
                int i3 = i2 + 1;

                // 内側を向くように巻く（外から見ると裏面になる）。
                // ⚠️ 実測で決めた並びである。逆にするとドームが「視野には入っているのに
                //    一切描かれない」状態になり、原因が分かりにくい（2026-08-29 に一度踏んだ）。
                triangles[t++] = i2;
                triangles[t++] = i0;
                triangles[t++] = i1;

                triangles[t++] = i2;
                triangles[t++] = i1;
                triangles[t++] = i3;
            }
        }

        var mesh = new Mesh { name = "HouseInteriorDome" };
        mesh.indexFormat = vertices.Length > 65000
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }
}
