using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 物語の吹き出しの「枠」を描く 1 枚の <see cref="Image"/>。
/// <see cref="StoryBubblePanel"/> の子に置き、角丸矩形としっぽを
/// <c>UI/StoryBubbleSDF</c> シェーダーで 1 メッシュに描く。
///
/// ⚠️ レイアウトからは外れている（<see cref="LayoutElement.ignoreLayout"/>）。
///    しっぽのぶんだけ親より外へはみ出す必要があり、レイアウトに参加させると
///    そのはみ出しが本文の余白として計上されてしまう。
///
/// ⚠️ 長さはすべて<b>キャンバス参照単位</b>（1920x1080 基準）で持つ。シェーダーへは
///    そのまま渡し、矩形の実寸 <c>_RectSize</c> だけをここから毎回押し込む。
///    スクリーンピクセルに直すと、ウィンドウを縮めたときだけ角丸としっぽが相対的に太る。
///
/// ⚠️ マテリアルは実行時に複製して使う。共有アセットへ直接書くと、Play Mode で
///    設定した値が <c>.mat</c> に焼き付いて git の差分に出る。
///    その代わり <b>Edit Mode ではしっぽの向きも寸法も反映されない</b>——
///    アセット側の既定値（ゲーム内＝下向き）が見えるだけである。見た目の確認は Play Mode で行う。
/// </summary>
[RequireComponent(typeof(Image))]
public class StoryBubbleFrame : MonoBehaviour
{
    [SerializeField, Tooltip("枠を描く Image。未設定ならこの GameObject から取得する")]
    Image m_Image;

    [SerializeField, Tooltip("この枠の RectTransform。未設定ならこの GameObject から取得する")]
    RectTransform m_Rect;

    [SerializeField, Tooltip("複製元のマテリアル（UI/StoryBubbleSDF）。未設定なら Image の現在のマテリアルを複製する")]
    Material m_SourceMaterial;

    [Header("見た目（参照単位）")]
    // ⚠️ 純白（1.0）にしないこと。タイトル画面だけ後処理が乗る——Title UI Camera は
    //    オーバーレイスタックで唯一 renderPostProcessing が入っており、Global Volume の
    //    Bloom（threshold 0.9 / intensity 4）と ACES トーンマップが画面全体に掛かる。
    //    塗りが 0.9 を超えると吹き出し自身がブルームし、その滲みが黒枠を内側から食って
    //    枠が灰色（実測 RGB 112）になる。0.85 なら閾値の下に収まり、枠は黒（実測 RGB 22）で残る。
    //    ゲーム内（UI Camera）は後処理が無いので、同じ値がそのまま紙のような明色になる。
    [SerializeField, Tooltip("内側の塗り。1.0 にするとタイトルでブルームして枠が灰色になる（0.85 が上限）")]
    Color m_FillColor = new Color(0.85f, 0.85f, 0.84f, 1f);

    [SerializeField, Tooltip("枠線の色")]
    Color m_BorderColor = Color.black;

    // ⚠️ これ以上細くする前に、タイトル画面で実測すること。細い黒線ほど上の Bloom に
    //    食われやすい。実測値（タイトル画面・塗り 0.85 のとき、枠の画素の RGB）:
    //    幅 7 → 22 ／ 幅 4 → 24〜40 ／ 塗りを純白 1.0 にした幅 7 → 112（灰色に潰れる）。
    //    4 でもまだ黒として読めるが、余裕は 7 のときほど無い。
    [SerializeField, Min(0f), Tooltip("枠線の太さ。細くするとタイトルのブルームに食われる（4で実測RGB24〜40）")]
    float m_BorderWidth = 4f;

    [SerializeField, Min(0f), Tooltip("角丸の半径")]
    float m_CornerRadius = 20f;

    [Header("しっぽ")]
    [SerializeField, Min(0f), Tooltip("しっぽの底辺の幅")]
    float m_TailWidth = 36f;

    [SerializeField, Min(0f), Tooltip("しっぽが本体から突き出す高さ。この分だけ親より外へ広がる")]
    float m_TailHeight = 24f;

    [SerializeField, Range(0f, 1f), Tooltip("しっぽの横位置。0=左端 1=右端")]
    float m_TailCenter = 0.22f;

    [SerializeField, Tooltip("しっぽの先端を横へずらす量。0 で真っ直ぐ")]
    float m_TailSkew = 0f;

    static readonly int k_ColorId       = Shader.PropertyToID("_Color");
    static readonly int k_BorderColorId = Shader.PropertyToID("_BorderColor");
    static readonly int k_BorderWidthId = Shader.PropertyToID("_BorderWidth");
    static readonly int k_RadiusId      = Shader.PropertyToID("_Radius");
    static readonly int k_RectSizeId    = Shader.PropertyToID("_RectSize");
    static readonly int k_TailWidthId   = Shader.PropertyToID("_TailWidth");
    static readonly int k_TailHeightId  = Shader.PropertyToID("_TailHeight");
    static readonly int k_TailCenterId  = Shader.PropertyToID("_TailCenter");
    static readonly int k_TailSkewId    = Shader.PropertyToID("_TailSkew");
    static readonly int k_TailAtTopId   = Shader.PropertyToID("_TailAtTop");

    /// <summary>実行時に複製したマテリアル。共有アセットは書き換えない。</summary>
    Material m_RuntimeMaterial;

    /// <summary>しっぽが上辺（タイトル）か下辺（ゲーム内）か。</summary>
    bool m_TailAtTop;

    /// <summary>しっぽが突き出す高さ。吹き出し本体を画面端から浮かせる量に足す。</summary>
    public float TailHeight => m_TailHeight;

    void Awake()
    {
        if (m_Image == null) TryGetComponent(out m_Image);
        if (m_Rect == null) m_Rect = transform as RectTransform;

        // ⚠️ この矩形は画面のかなりの面積を覆う。レイキャストを通すと惑星のクリックと
        //    建築の配置レイを食う。CanvasGroup 側でも落としているが二重に落とす
        if (m_Image != null) m_Image.raycastTarget = false;

        CreateRuntimeMaterial();

        // ⚠️ ApplyRect を先に通すこと。シェーダーは「矩形がしっぽの高さぶん親より外へ
        //    広げてある」ことを前提に、しっぽの先端を矩形の縁ちょうどへ置く。
        //    シーンに保存された offsetMin/offsetMax が m_TailHeight と食い違っていると、
        //    SetLayout が最初に呼ばれるまでのあいだ、しっぽの先が切れて描かれる。
        ApplyRect();
        ApplyAll();
    }

    void OnEnable() => ApplyAll();

    void OnDestroy()
    {
        if (m_RuntimeMaterial == null) return;

        Destroy(m_RuntimeMaterial);
        m_RuntimeMaterial = null;
    }

    /// <summary>
    /// 親のレイアウトが動いたときに呼ばれる。本文が伸びて高さが変わるのはここで拾う。
    /// ⚠️ Awake より先に来ることがあるので、複製前は何もしない。
    /// </summary>
    void OnRectTransformDimensionsChange() => PushRectSize();

    /// <summary>
    /// しっぽの向きを決める。<b>タイトル＝上辺／ゲーム内＝下辺</b>で、常に画面の外側を向く。
    /// <see cref="StoryBubblePanel.SetLayout"/> から表示のたびに呼ばれる。
    /// </summary>
    public void SetTailSide(bool tailAtTop)
    {
        m_TailAtTop = tailAtTop;

        // ⚠️ ApplyRect の中で offsetMin / offsetMax を書くと、その 2 回とも
        //    OnRectTransformDimensionsChange → PushRectSize が走る。そのあと ApplyAll でも
        //    もう一度押すので、_RectSize の SetVector は 1 回の呼び出しで 3 回以上走る。
        //    これは冗長だが意図的である——押し込みは冪等で、どの順で走っても最後は
        //    確定後の rect が入る。安く済ませようとして呼び出しを間引くと、
        //    「向きだけ変えて寸法は前のまま」という半端な状態を作る側に倒れる。
        ApplyRect();
        ApplyAll();
    }

    /// <summary>
    /// レイアウト確定後に寸法を押し直す。
    /// ⚠️ ContentSizeFitter による高さ更新はフレーム末のレイアウト再構築で入るので、
    ///    本文を差し替えた直後にこれを呼ばないと、最初の 1 フレームだけ前の行数の枠が出る。
    /// </summary>
    public void Refresh()
    {
        ApplyRect();
        PushRectSize();
    }

    void CreateRuntimeMaterial()
    {
        if (m_RuntimeMaterial != null || m_Image == null) return;

        Material source = m_SourceMaterial != null ? m_SourceMaterial : m_Image.material;
        if (source == null) return;

        m_RuntimeMaterial = new Material(source) { name = source.name + " (StoryBubble Instance)" };
        m_Image.material = m_RuntimeMaterial;
    }

    /// <summary>
    /// しっぽが出る側だけ親より外へ広げる。反対側は親にぴったり合わせる。
    /// </summary>
    void ApplyRect()
    {
        if (m_Rect == null) return;

        m_Rect.anchorMin = Vector2.zero;
        m_Rect.anchorMax = Vector2.one;
        m_Rect.pivot     = new Vector2(0.5f, 0.5f);

        // offsetMin.y は下辺（負で下へ広がる）、offsetMax.y は上辺（正で上へ広がる）
        m_Rect.offsetMin = new Vector2(0f, m_TailAtTop ? 0f : -m_TailHeight);
        m_Rect.offsetMax = new Vector2(0f, m_TailAtTop ? m_TailHeight : 0f);
    }

    void ApplyAll()
    {
        if (m_RuntimeMaterial == null) return;

        m_RuntimeMaterial.SetColor(k_ColorId, m_FillColor);
        m_RuntimeMaterial.SetColor(k_BorderColorId, m_BorderColor);
        m_RuntimeMaterial.SetFloat(k_BorderWidthId, m_BorderWidth);
        m_RuntimeMaterial.SetFloat(k_RadiusId, m_CornerRadius);
        m_RuntimeMaterial.SetFloat(k_TailWidthId, m_TailWidth);
        m_RuntimeMaterial.SetFloat(k_TailHeightId, m_TailHeight);
        m_RuntimeMaterial.SetFloat(k_TailCenterId, m_TailCenter);
        m_RuntimeMaterial.SetFloat(k_TailSkewId, m_TailSkew);
        m_RuntimeMaterial.SetFloat(k_TailAtTopId, m_TailAtTop ? 1f : 0f);

        PushRectSize();
    }

    void PushRectSize()
    {
        if (m_RuntimeMaterial == null || m_Rect == null) return;

        Rect r = m_Rect.rect;
        m_RuntimeMaterial.SetVector(k_RectSizeId, new Vector4(r.width, r.height, 0f, 0f));
    }
}
