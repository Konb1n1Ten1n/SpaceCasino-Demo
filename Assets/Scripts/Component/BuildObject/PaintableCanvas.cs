using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.Network;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// お絵描き可能なキャンバス建築オブジェクト。
/// 面（Plane子）のマテリアルに動的 Texture2D を割り当て、ブラシで直接ペイントする。
/// セーブは PNG バイト列として PlacedObjectSaveData に埋め込み、
/// マルチプレイでは PaintCanvasNetworkSync がストロークを同期する。
/// </summary>
[RequireComponent(typeof(PlacedObjectMarker))]
public class PaintableCanvas : MonoBehaviour, ICasinoInteractable
{
    [Header("描画面")]
    [Tooltip("カメラ計算（中心・法線・上方向）の基準となる板（Plane）の Renderer。描画テクスチャの表示先ではない")]
    [SerializeField] private Renderer m_SurfaceRenderer;
    [Tooltip("レイキャスト（UV取得）先の MeshCollider。前面クォードの MeshCollider を割り当てる。非Convex")]
    [SerializeField] private MeshCollider m_SurfaceCollider;
    [Tooltip("描画テクスチャの表示先 Renderer（前面クォード）。未設定時は m_SurfaceRenderer にフォールバック")]
    [SerializeField] private Renderer m_PaintRenderer;
    [Tooltip("描画モードのカメラ上方向の基準（キャンバスの縦）。カメラ位置は描画面の法線から自動算出するため位置は使わない")]
    [SerializeField] private Transform m_PaintCameraAnchor;
    [Tooltip("描画面の法線が裏を向く場合にオンにする（描画モードでカメラがキャンバスの裏側に回ってしまう時）")]
    [SerializeField] private bool m_FlipSurfaceNormal;

    [Header("キャンバス設定")]
    [SerializeField] private int m_TextureSize = 512;
    [SerializeField] private Color m_BackgroundColor = Color.white;
    [SerializeField] private Color m_DefaultBrushColor = Color.black;
    [SerializeField] private int m_DefaultBrushRadiusPx = 6;
    [Tooltip("URP Lit/Unlit のベースマップ名。Unlit系なら _BaseMap")]
    [SerializeField] private string m_BaseMapProperty = "_BaseMap";

    [Header("描画モードのカメラフレーミング")]
    [Tooltip("キャンバスの周囲に残す余白。1.0で画面ぴったり、大きいほど引いて写る")]
    [SerializeField, Min(1f)] private float m_PaintViewMargin = 1.3f;
    [Tooltip("カメラをキャンバスの上方向へ寄せる量。画面の見える高さの半分に対する割合で指定する。"
           + "距離基準にすると画角が狭い環境（ウルトラワイド等）で余白より寄せ量が勝ってキャンバス上端が切れる")]
    [SerializeField] private float m_PaintViewUpShiftRatio = 0.1f;

    [Header("インタラクト")]
    [SerializeField] private string m_InteractionPrompt = "絵を描く";

    // ---- ICasinoInteractable ----
    public GameObject Owner => gameObject;
    public string InteractionPrompt { get => m_InteractionPrompt; set => m_InteractionPrompt = value; }
    public UnityEvent InteractEvent { get; set; } = new UnityEvent();
    public UnityEvent ReleaseEvent { get; set; } = new UnityEvent();

    // ---- UniqueId → インスタンスの静的レジストリ（ネットワーク層が参照） ----
    private static readonly Dictionary<string, PaintableCanvas> s_Registry = new();
    public static bool TryResolve(string uniqueId, out PaintableCanvas canvas)
        => s_Registry.TryGetValue(uniqueId, out canvas);
    public static IReadOnlyDictionary<string, PaintableCanvas> Registry => s_Registry;

    private PlacedObjectMarker m_Marker;
    private Texture2D m_Tex;
    private Color32[] m_Pixels;
    private Material m_MatInstance;
    private byte[] m_UndoSnapshot; // 直前ストローク前の RGBA32 生バイト列（1段Undo）

    private bool m_Painting;
    private bool m_Dirty; // テクスチャApplyが必要か

    // ExportPngBytes のキャッシュ。EncodeToPNG は実測で1枚あたり約7msかかり、
    // セーブのたびに全キャンバスぶん払うと設置確定のヒッチになるため、
    // テクスチャが変わったときだけ作り直す。
    // ⚠️ m_Tex の内容を変える箇所を増やしたら、必ず変更の「前」に null を代入すること。
    //    現在の変更点は PushToTexture / ApplyUndo / ImportPngBytes の3箇所。
    //    BuildTexture は m_Tex を作り直すが、末尾で PushToTexture を通るので間接的に消える
    //    （PushToTexture の呼び出しを外すとキャッシュが前のテクスチャのまま残るので注意）。
    private byte[] m_CachedPng;

    // ローカルの送信用ブラシ設定（UIから設定し、StrokeBegin 送信時に読む）。
    // 適用（Apply*）側の状態とは分離する（リモートの描画がローカル設定を上書きしないように）。
    private Color32 m_BrushColor;
    private int m_BrushRadiusPx;
    private bool m_Eraser;

    // 描画者（ネットワーク接続）ごとの適用中ストローク状態。
    // マルチプレイで複数人が同じキャンバスに同時に描いても線が混ざらないよう、
    // 直前点・色・太さ・消しゴムを描画者単位で保持する。
    private sealed class PainterStroke
    {
        public Color32 Color;
        public int RadiusPx;
        public bool Eraser;
        public Vector2 LastUv;
        public bool HasLast;
    }
    private readonly Dictionary<int, PainterStroke> m_Strokes = new();
    // オフライン（未接続ソロ）で適用するときの固定描画者ID
    private const int LocalPainterId = -1;

    private Vector3 m_CachedCamLocalPos;
    private Quaternion m_CachedCamLocalRot;
    private Transform m_PaintPositionRig;
    private Vector3 m_CachedRigPos;
    private Home_CameraMoveCtrl m_HomeCameraCtrl;
    private Casino_CameraMoveCtrl m_CasinoCameraCtrl;
    private Camera m_PaintCamera;

    public string UniqueId => m_Marker != null ? m_Marker.UniqueId : null;
    public bool IsPainting => m_Painting;
    public int TextureSize => m_TextureSize;

    /// <summary>キャンバスの下地色。消しゴムはこの色で塗るため、UI のカーソル表示にも使う。</summary>
    public Color BackgroundColor => m_BackgroundColor;

    // 描画モード中のキャンバス（同時に1つだけ）。bool と実体を二重管理すると
    // 破棄経路で片方だけ残るため、IsAnyPainting はここから導出する。
    private static PaintableCanvas s_ActivePainter;

    /// <summary>いずれかのキャンバスが描画モード中か（ホーム側インタラクト検出のゲートに使う）。</summary>
    public static bool IsAnyPainting => s_ActivePainter != null;

    /// <summary>
    /// 描画モード中のキャンバスがあれば強制的に閉じる。
    /// タイトル復帰のように ExitPaintMode を通らずに画面が切り替わる経路から呼ぶ。
    /// これを呼ばないと、カメラ操作の凍結・パレットの残留・レティクルの非表示が残り続ける。
    /// </summary>
    /// <param name="restoreCameraControl">
    /// 遷移側がカメラとカーソルを管理する経路では false を渡す（<see cref="ExitPaintMode"/> 参照）。
    /// </param>
    public static void ExitActivePaintMode(bool restoreCameraControl = true)
    {
        // C# の ?. は破棄済み UnityEngine.Object（fake-null）を短絡しないため、Unity の == で判定する。
        // DisableDomainReload 環境では static がPlay跨ぎで残るので、ここは実際に踏みうる。
        if (s_ActivePainter != null) s_ActivePainter.ExitPaintMode(restoreCameraControl);
    }

    private void Awake()
    {
        TryGetComponent(out m_Marker);
        m_BrushColor = m_DefaultBrushColor;
        m_BrushRadiusPx = Mathf.Max(1, m_DefaultBrushRadiusPx);
        BuildTexture();
        InteractEvent.AddListener(EnterPaintMode);
    }

    private void Start()
    {
        // RestorePlacedObjects / ApplyRemotePlacedObject が UniqueId を確定させた後に登録する
        RegisterSelf();
        EnsureSurfaceCollider();
        // 遅参加ゲストが先に受信していたPNGがあれば適用する
        PaintCanvasNetworkSync.Instance?.TryApplyPendingSnapshot(this);
    }

    private void OnDestroy()
    {
        // 描画中に破棄されると ExitPaintMode を通らず、カメラ操作の凍結・パレットの残留・
        // レティクルの非表示がそのまま残る。マルチプレイで他プレイヤーに
        // キャンバスを回収されたときや、惑星の配置物が再構築されたときに実際に踏む経路。
        if (m_Painting) ExitPaintMode();
        if (!string.IsNullOrEmpty(UniqueId)
            && s_Registry.TryGetValue(UniqueId, out var c) && c == this)
        {
            s_Registry.Remove(UniqueId);
        }
        InteractEvent.RemoveListener(EnterPaintMode);
        if (m_Tex != null) Destroy(m_Tex);
        if (m_MatInstance != null) Destroy(m_MatInstance);
    }

    // ------------------------------------------------------------------
    // 初期化
    // ------------------------------------------------------------------

    private void BuildTexture()
    {
        m_Tex = new Texture2D(m_TextureSize, m_TextureSize, TextureFormat.RGBA32, false)
        {
            name = "PaintCanvasTex",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        m_Pixels = new Color32[m_TextureSize * m_TextureSize];
        FillBackground();
        PushToTexture();

        // 描画テクスチャの表示先は前面クォード（m_PaintRenderer）。未設定なら従来どおり板にフォールバック。
        Renderer paintTarget = m_PaintRenderer != null ? m_PaintRenderer : m_SurfaceRenderer;
        if (paintTarget != null)
        {
            // .material でインスタンス化されるため共有アセットは汚さない
            m_MatInstance = paintTarget.material;
            if (m_MatInstance.HasProperty(m_BaseMapProperty))
                m_MatInstance.SetTexture(m_BaseMapProperty, m_Tex);
            else
                m_MatInstance.mainTexture = m_Tex;
        }
    }

    private void FillBackground()
    {
        Color32 bg = m_BackgroundColor;
        for (int i = 0; i < m_Pixels.Length; i++) m_Pixels[i] = bg;
    }

    private void EnsureSurfaceCollider()
    {
        if (m_SurfaceCollider != null) return;
        if (m_SurfaceRenderer != null
            && m_SurfaceRenderer.TryGetComponent<MeshCollider>(out var mc))
        {
            m_SurfaceCollider = mc;
        }
    }

    public void RegisterSelf()
    {
        if (m_Marker == null) return;
        string id = m_Marker.UniqueId; // getter が未設定なら生成する
        if (string.IsNullOrEmpty(id)) return;
        s_Registry[id] = this;
    }

    // ------------------------------------------------------------------
    // 描画モード（カメラ/カーソル/入力）
    // ------------------------------------------------------------------

    public void EnterPaintMode()
    {
        if (m_Painting) return;
        m_Painting = true;
        s_ActivePainter = this;

        m_HomeCameraCtrl = FindFirstObjectByType<Home_CameraMoveCtrl>();
        m_CasinoCameraCtrl = CameraManager.Instance != null ? CameraManager.Instance.Casino_MainCameraCtrl : null;
        m_PaintCamera = m_HomeCameraCtrl != null ? m_HomeCameraCtrl.MainCamera : m_CasinoCameraCtrl?.MainCamera;

        if (m_PaintCamera != null)
        {
            // 歩行/視点操作を止めてカーソルを表示する（既存の相互作用固定カメラ機構を流用）
            if (m_HomeCameraCtrl != null)
                m_HomeCameraCtrl.DisableCameraControlForGameplayUi(true);
            else
                m_CasinoCameraCtrl?.DisableCameraControl(true);

            var camT = m_PaintCamera.transform;
            m_CachedCamLocalPos = camT.localPosition;
            m_CachedCamLocalRot = camT.localRotation;

            // 描画面（Plane）の法線・中心からカメラ姿勢を算出する。
            // 設置位置・角度に依らず、常に面の正面・一定距離・一定フレーミングで固定する。
            Vector3 surfaceCenter = GetSurfaceCenter();
            Vector3 frontNormal = GetSurfaceFrontNormal();
            Vector3 viewDir = -frontNormal;

            // カメラの上方向は「キャンバス自身の縦」に合わせる（傾いて設置されても絵がまっすぐ・正立になる）。
            // 面ローカル forward の反転がキャンバスの視覚的な上に相当する（実機で確認済み）。
            Transform st = m_SurfaceRenderer != null ? m_SurfaceRenderer.transform
                         : (m_SurfaceCollider != null ? m_SurfaceCollider.transform : transform);
            Vector3 up = -st.forward;
            // 退化ガード（通常 up は法線と直交するため発生しない）
            if (Mathf.Abs(Vector3.Dot(viewDir, up)) > 0.99f)
                up = Vector3.up;

            // 描画面の実寸と画角からフレーミングを決める。固定距離だとキャンバスの大きさを変えたときに
            // 遠すぎ／近すぎになるため、面が常に同じ割合で画面を占めるように毎回算出する。
            Quaternion camRot = Quaternion.LookRotation(viewDir, up);
            float viewDistance = ComputePaintViewDistance(m_PaintCamera, camRot * Vector3.right, camRot * Vector3.up);
            // 上寄せは「その距離で見える高さの半分」を基準にする。距離基準にすると画角に追従せず、
            // 余白（m_PaintViewMargin）が生む上下のゆとりを寄せ量が超えて上端が切れることがある。
            float visibleHalfHeight = viewDistance * Mathf.Tan(Mathf.Deg2Rad * m_PaintCamera.fieldOfView * 0.5f);
            Vector3 camPos = surfaceCenter + frontNormal * viewDistance
                           + up * (visibleHalfHeight * m_PaintViewUpShiftRatio);

            // 位置は「リグ（Main Camera Parent）」を動かす。子カメラの localPosition は
            // Home_CameraMoveCtrl の浮遊アニメが管理するため、子カメラを DOMove しても効かない。
            // 回転は子カメラのワールド回転で設定する（リグ回転は変更しない）。
            m_PaintPositionRig = m_HomeCameraCtrl != null ? m_HomeCameraCtrl.transform : camT;
            m_CachedRigPos = m_PaintPositionRig.position;
            if (m_PaintPositionRig != camT)
                camT.localPosition = Vector3.zero; // 浮遊オフセットを消して正確な位置にする

            m_PaintPositionRig.DOMove(camPos, 0.35f)
                .SetEase(Ease.OutCubic)
                .SetLink(gameObject);
            camT.DORotateQuaternion(camRot, 0.35f)
                .SetEase(Ease.OutCubic)
                .SetLink(gameObject);
        }

        // 描画中は画面中央を狙う操作が無く、レティクルが絵に重なって邪魔になるため隠す
        SetCrosshairSuppressed(true);

        PaintCanvasUI.Instance?.Show(this);
        PaintLoopAsync().Forget();
    }

    /// <param name="restoreCameraControl">
    /// 歩行/視点操作を復帰させるか。復帰は <see cref="Cursor.lockState"/> を Locked に、
    /// <see cref="Cursor.visible"/> を false にするため、タイトル復帰のように
    /// 遷移側がカーソルとカメラを管理する経路では false を渡す。
    /// UIcanvasCtrl の HideGameMenu(restoreCameraControl:false) と同じ考え方。
    /// </param>
    public void ExitPaintMode(bool restoreCameraControl = true)
    {
        if (!m_Painting) return;
        m_Painting = false;
        if (s_ActivePainter == this) s_ActivePainter = null;

        PaintCanvasUI.Instance?.Hide();
        SetCrosshairSuppressed(false);

        if (m_PaintCamera != null)
        {
            var camT = m_PaintCamera.transform;
            camT.DOKill();
            camT.localPosition = m_CachedCamLocalPos;
            camT.localRotation = m_CachedCamLocalRot;

            // 位置移動に使ったリグを元に戻す
            if (m_PaintPositionRig != null && m_PaintPositionRig != camT)
            {
                m_PaintPositionRig.DOKill();
                m_PaintPositionRig.position = m_CachedRigPos;
            }
            m_PaintPositionRig = null;

            if (restoreCameraControl)
            {
                if (m_HomeCameraCtrl != null)
                    m_HomeCameraCtrl.EnableCameraControlForGameplay();
                else
                    m_CasinoCameraCtrl?.EnableCameraControl();
            }
        }

        m_HomeCameraCtrl = null;
        m_CasinoCameraCtrl = null;
        m_PaintCamera = null;

        // ホスト（＝セーブ権限を持つ側）は描画結果をダーティ化して自動保存対象にする
        if (!SpaceCasino.Network.MultiplayerSession.IsGuest)
            SaveManager.Instance?.MarkDirty();

        // PNGを先に焼いてキャッシュを温めておく。約7msかかる処理なので、
        // 次のセーブ（建築物の設置確定など）のフレームに持ち込ませない。
        // ここはカメラ復帰tweenの最中でヒッチが目立たない
        ExportPngBytes();

        ReleaseEvent?.Invoke();
    }

    private async UniTaskVoid PaintLoopAsync()
    {
        var token = this.GetCancellationTokenOnDestroy();
        bool strokeActive = false;
        var pointBuffer = new List<Vector2>(16);

        // インタラクトの左クリック／カメラ寄せtweenが「点」や位置ズレ描画に化けるのを防ぐ:
        //  (1) カメラ寄せtween(0.35s)が終わるまで描画を無効化する
        //  (2) その後、左ボタンが一度離れるまで最初の一筆を許可しない（入室クリックの押しっぱなしを無視）
        const float SETTLE_SECONDS = 0.35f;
        float settleTimer = 0f;
        bool armed = false;

        while (m_Painting && !token.IsCancellationRequested)
        {
            var mouse = Mouse.current;

            // ESCメニュー・設定等のモーダルUI表示中は描画入力を保留する
            // （メニュー操作の右クリックで脱出したり、閉じ際のクリックが線になるのを防ぐ）
            var ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
            if (ui != null && ui.IsCameraControlBlockedByUi)
            {
                armed = false; // 閉じたあと左ボタンが一度離れるまで描画を再開しない
                await UniTask.Yield(PlayerLoopTiming.Update, token);
                continue;
            }

            // UIの「完了」ボタンに依存しない脱出手段（右クリック）
            if (mouse != null && mouse.rightButton.wasPressedThisFrame)
            {
                ExitPaintMode();
                break;
            }

            settleTimer += Time.deltaTime;
            if (mouse == null || !mouse.leftButton.isPressed)
                armed = true; // 左ボタンが一度離れたら以降の描画を許可する

            bool canPaint = armed && settleTimer >= SETTLE_SECONDS;
            bool pressed = canPaint && mouse != null && mouse.leftButton.isPressed && !IsPointerOverUI();

            if (pressed && TryRaycastUv(mouse.position.ReadValue(), out Vector2 uv))
            {
                if (!strokeActive)
                {
                    strokeActive = true;
                    SubmitStrokeBegin();
                    pointBuffer.Clear();
                }
                pointBuffer.Add(uv);
                if (pointBuffer.Count >= 16)
                {
                    SubmitStrokePoints(pointBuffer.ToArray());
                    pointBuffer.Clear();
                }
            }
            else if (strokeActive && (mouse == null || !mouse.leftButton.isPressed))
            {
                if (pointBuffer.Count > 0)
                {
                    SubmitStrokePoints(pointBuffer.ToArray());
                    pointBuffer.Clear();
                }
                strokeActive = false;
            }

            await UniTask.Yield(PlayerLoopTiming.Update, token);
        }

        if (strokeActive && pointBuffer.Count > 0)
            SubmitStrokePoints(pointBuffer.ToArray());
    }

    private static bool IsPointerOverUI()
        => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

    /// <summary>
    /// レティクルの一時非表示を切り替える。
    /// C# の ?. は破棄済み UnityEngine.Object を短絡しないため、このファイルの他の箇所
    /// （PaintLoopAsync の UI 参照）と同じく Unity の == で辿る。
    /// </summary>
    private static void SetCrosshairSuppressed(bool suppressed)
    {
        CameraManager cameraManager = CameraManager.Instance;
        if (cameraManager == null) return;

        UIcanvasCtrl ui = cameraManager.UICanvasCtrl;
        if (ui == null) return;

        ui.SetCrosshairSuppressed(suppressed);
    }

    private bool TryRaycastUv(Vector2 screenPos, out Vector2 uv)
    {
        uv = default;
        if (m_PaintCamera == null || m_SurfaceCollider == null) return false;

        Ray ray = m_PaintCamera.ScreenPointToRay(screenPos);
        if (Physics.Raycast(ray, out RaycastHit hit, 100f, ~0, QueryTriggerInteraction.Ignore)
            && hit.collider == m_SurfaceCollider)
        {
            uv = hit.textureCoord; // 非ConvexなMeshColliderでのみ有効
            return true;
        }
        return false;
    }

    /// <summary>描画面（Plane）の中心ワールド座標を返す。カメラの注視点に使う。</summary>
    private Vector3 GetSurfaceCenter()
    {
        if (m_SurfaceRenderer != null)
            return m_SurfaceRenderer.bounds.center;
        if (m_SurfaceCollider != null)
            return m_SurfaceCollider.bounds.center;
        return transform.position;
    }

    /// <summary>描画面（Plane）の正面法線（ワールド・描かれている面側）を返す。</summary>
    private Vector3 GetSurfaceFrontNormal()
    {
        Transform st = m_SurfaceRenderer != null ? m_SurfaceRenderer.transform
                     : (m_SurfaceCollider != null ? m_SurfaceCollider.transform : transform);

        Vector3 n = st.up; // フォールバック（メッシュ法線が取れない場合）
        Mesh mesh = null;
        // 描画用Colliderは前面クォードへ分離されるため、カメラ基準の法線は板のMeshを優先する。
        if (m_SurfaceRenderer != null
            && m_SurfaceRenderer.TryGetComponent<MeshFilter>(out var surfaceMeshFilter))
        {
            mesh = surfaceMeshFilter.sharedMesh;
        }
        if (mesh == null && m_SurfaceCollider != null)
            mesh = m_SurfaceCollider.sharedMesh;
        // Read/Write 無効なメッシュは normals へアクセスすると例外になるため、
        // isReadable のときだけメッシュ法線を使い、それ以外は st.up（＝この板の前面法線）にフォールバックする。
        if (mesh != null && mesh.isReadable)
        {
            var normals = mesh.normals;
            if (normals != null && normals.Length > 0)
                n = st.TransformDirection(normals[0]); // メッシュ法線＝描画（表）面の向き
        }

        n = n.normalized;
        if (m_FlipSurfaceNormal) n = -n;
        return n;
    }

    /// <summary>
    /// キャンバスが適度な余白で画面に収まるカメラ距離を、描画面の実寸・画角・アスペクト比から算出する。
    /// ワールドAABB（<see cref="Renderer.bounds"/>）は傾けて設置された面では実寸より大きく膨らむため、
    /// メッシュのローカル寸法×lossyScale で求めた各辺をカメラの右／上へ射影して縦横を測る。
    /// </summary>
    /// <param name="camRight">描画モードのカメラの右方向（ワールド・正規化済み）</param>
    /// <param name="camUp">描画モードのカメラの上方向（ワールド・正規化済み）</param>
    private float ComputePaintViewDistance(Camera cam, Vector3 camRight, Vector3 camUp)
    {
        // 描画テクスチャの表示先を基準にする（前面クォードが無い場合だけ板にフォールバック）
        Renderer target = m_PaintRenderer != null ? m_PaintRenderer : m_SurfaceRenderer;
        if (cam == null || target == null) return 5f; // 従来の固定距離をフォールバックにする

        Transform t = target.transform;
        Vector3 localSize = target.localBounds.size;
        Vector3 scale = t.lossyScale;
        Vector3 edgeX = t.right * (localSize.x * scale.x);
        Vector3 edgeY = t.up * (localSize.y * scale.y);
        Vector3 edgeZ = t.forward * (localSize.z * scale.z);

        float halfWidth = 0.5f * (Mathf.Abs(Vector3.Dot(edgeX, camRight))
                                + Mathf.Abs(Vector3.Dot(edgeY, camRight))
                                + Mathf.Abs(Vector3.Dot(edgeZ, camRight)));
        float halfHeight = 0.5f * (Mathf.Abs(Vector3.Dot(edgeX, camUp))
                                 + Mathf.Abs(Vector3.Dot(edgeY, camUp))
                                 + Mathf.Abs(Vector3.Dot(edgeZ, camUp)));

        // cam.fieldOfView は HorizontalFOVFitter が毎FixedUpdateで書き込む垂直画角
        float tanHalfV = Mathf.Max(0.0001f, Mathf.Tan(Mathf.Deg2Rad * cam.fieldOfView * 0.5f));
        float tanHalfH = tanHalfV * Mathf.Max(0.0001f, cam.aspect);

        float distance = Mathf.Max(halfHeight / tanHalfV, halfWidth / tanHalfH);
        return Mathf.Max(0.05f, distance * Mathf.Max(1f, m_PaintViewMargin));
    }

    /// <summary>
    /// UIのブラシカーソル表示用に、スクリーン座標が描画面上にあるかを返す。
    /// 面上なら、現在のブラシが画面上で覆う半径を横・縦それぞれの画面ピクセルで返す。
    ///
    /// 横縦を別々に返すのは、描画面が正方形とは限らないため。正方テクスチャの真円ブラシは
    /// 縦横比の違う面に貼られると画面上では楕円になる（Muse は 1.45m×1.59m で約9%の差）。
    /// UV の u/v はメッシュのローカル X/Y に対応するので、その2辺の画面上の長さから換算する。
    /// </summary>
    public bool TryGetBrushCursorRadius(Vector2 screenPos, out Vector2 screenRadiusPx)
    {
        screenRadiusPx = Vector2.zero;
        if (!m_Painting || m_PaintCamera == null) return false;
        if (!TryRaycastUv(screenPos, out _)) return false;

        Renderer target = m_PaintRenderer != null ? m_PaintRenderer : m_SurfaceRenderer;
        if (target == null || m_TextureSize <= 0) return false;

        Transform t = target.transform;
        Bounds local = target.localBounds;
        Vector3 scale = t.lossyScale;
        Vector3 center = t.TransformPoint(local.center);
        Vector3 halfU = t.right * (local.size.x * scale.x * 0.5f); // UV の u 方向の半辺
        Vector3 halfV = t.up * (local.size.y * scale.y * 0.5f);    // UV の v 方向の半辺

        // カメラ背面に回ると WorldToScreenPoint が鏡像座標を返して距離が無意味になるため z で弾く
        Vector3 sc = m_PaintCamera.WorldToScreenPoint(center);
        Vector3 su = m_PaintCamera.WorldToScreenPoint(center + halfU);
        Vector3 sv = m_PaintCamera.WorldToScreenPoint(center + halfV);
        if (sc.z <= 0f || su.z <= 0f || sv.z <= 0f) return false;

        // 半辺の画面長 ×2 が面の全長＝テクスチャ m_TextureSize ピクセル分に対応する
        float texelToPixelU = Vector2.Distance(su, sc) * 2f / m_TextureSize;
        float texelToPixelV = Vector2.Distance(sv, sc) * 2f / m_TextureSize;
        if (texelToPixelU <= 0f && texelToPixelV <= 0f) return false;

        screenRadiusPx = new Vector2(m_BrushRadiusPx * texelToPixelU, m_BrushRadiusPx * texelToPixelV);
        return true;
    }

    // ------------------------------------------------------------------
    // ブラシ状態（ローカル操作）／即時オペレーション
    // ------------------------------------------------------------------

    public void SetBrushColor(Color color) => m_BrushColor = color;
    public void SetBrushRadius(int radiusPx) => m_BrushRadiusPx = Mathf.Clamp(radiusPx, 1, 64);
    public void SetEraser(bool eraser) => m_Eraser = eraser;

    /// <summary>UIの「全消し」から呼ぶ。</summary>
    public void RequestClear()
    {
        if (PaintCanvasNetworkSync.Active)
            PaintCanvasNetworkSync.Instance.SubmitClear(UniqueId);
        else
            ApplyClear();
    }

    /// <summary>UIの「1段Undo」から呼ぶ。</summary>
    public void RequestUndo()
    {
        if (PaintCanvasNetworkSync.Active)
            PaintCanvasNetworkSync.Instance.SubmitUndo(UniqueId);
        else
            ApplyUndo();
    }

    private void SubmitStrokeBegin()
    {
        if (PaintCanvasNetworkSync.Active)
            PaintCanvasNetworkSync.Instance.SubmitStrokeBegin(UniqueId, m_BrushColor, m_BrushRadiusPx, m_Eraser);
        else
            ApplyStrokeBegin(LocalPainterId, m_BrushColor, m_BrushRadiusPx, m_Eraser);
    }

    private void SubmitStrokePoints(Vector2[] uvs)
    {
        if (PaintCanvasNetworkSync.Active)
            PaintCanvasNetworkSync.Instance.SubmitStrokePoints(UniqueId, uvs);
        else
            ApplyStrokePoints(LocalPainterId, uvs);
    }

    // ------------------------------------------------------------------
    // 適用（オフライン直呼び／ネットワークRpc から呼ばれる唯一の描画実体）
    // 全クライアントで同一入力→同一結果になるよう決定論的に処理する
    // ------------------------------------------------------------------

    public void ApplyStrokeBegin(int painterId, Color32 color, int radiusPx, bool eraser)
    {
        SnapshotForUndo();
        PainterStroke ps = GetOrCreateStroke(painterId);
        ps.Color = color;
        ps.RadiusPx = Mathf.Clamp(radiusPx, 1, 64);
        ps.Eraser = eraser;
        ps.HasLast = false; // 新しいストロークは直前のストロークと連結しない
    }

    public void ApplyStrokePoints(int painterId, Vector2[] uvs)
    {
        if (uvs == null) return;
        // StrokeBegin を取りこぼした場合の保険として、現在の既定ブラシで生成する
        PainterStroke ps = GetOrCreateStroke(painterId);
        for (int i = 0; i < uvs.Length; i++)
            PaintTo(ps, uvs[i]);
        PushToTexture();
    }

    public void ApplyClear()
    {
        SnapshotForUndo();
        FillBackground();
        ResetAllStrokeContinuity();
        PushToTexture();
    }

    public void ApplyUndo()
    {
        if (m_UndoSnapshot == null) return;
        m_CachedPng = null; // 書き換えの前に捨てる（PushToTexture のコメント参照）
        m_Tex.LoadRawTextureData(m_UndoSnapshot);
        m_Tex.Apply(false);
        m_Tex.GetRawTextureData<Color32>().CopyTo(m_Pixels);
        m_UndoSnapshot = null;
        ResetAllStrokeContinuity();
    }

    /// <summary>描画者IDのストローク状態を取得（無ければ現在の既定ブラシで生成）する。</summary>
    private PainterStroke GetOrCreateStroke(int painterId)
    {
        if (!m_Strokes.TryGetValue(painterId, out var ps))
        {
            ps = new PainterStroke
            {
                Color = m_BrushColor,
                RadiusPx = m_BrushRadiusPx,
                Eraser = m_Eraser,
                HasLast = false,
            };
            m_Strokes[painterId] = ps;
        }
        return ps;
    }

    /// <summary>全描画者の「直前点」連結をリセットする（Undo/全消し/PNG読込後に呼ぶ）。</summary>
    private void ResetAllStrokeContinuity()
    {
        foreach (var ps in m_Strokes.Values) ps.HasLast = false;
    }

    private void SnapshotForUndo()
    {
        // RGBA32 の生バイト列をコピー（1段のみ保持）
        var raw = m_Tex.GetRawTextureData<byte>();
        m_UndoSnapshot = raw.ToArray();
    }

    /// <summary>指定描画者のブラシでUV点へ塗る。直前点があれば線分を補間して連結する。</summary>
    private void PaintTo(PainterStroke ps, Vector2 uv)
    {
        if (ps.HasLast)
        {
            float distPx = Vector2.Distance(ps.LastUv, uv) * m_TextureSize;
            int steps = Mathf.Max(1, Mathf.CeilToInt(distPx / Mathf.Max(1, ps.RadiusPx * 0.5f)));
            for (int s = 1; s <= steps; s++)
            {
                Vector2 p = Vector2.Lerp(ps.LastUv, uv, (float)s / steps);
                StampCircle(p, ps);
            }
        }
        else
        {
            StampCircle(uv, ps);
        }
        ps.LastUv = uv;
        ps.HasLast = true;
    }

    /// <summary>UV中心に指定描画者のブラシでハード円を塗る（決定論的・ピクセル整数）。</summary>
    private void StampCircle(Vector2 uv, PainterStroke ps)
    {
        int cx = Mathf.Clamp(Mathf.RoundToInt(uv.x * (m_TextureSize - 1)), 0, m_TextureSize - 1);
        int cy = Mathf.Clamp(Mathf.RoundToInt(uv.y * (m_TextureSize - 1)), 0, m_TextureSize - 1);
        int r = ps.RadiusPx;
        int r2 = r * r;
        Color32 col = ps.Eraser ? (Color32)m_BackgroundColor : ps.Color;

        int xMin = Mathf.Max(0, cx - r);
        int xMax = Mathf.Min(m_TextureSize - 1, cx + r);
        int yMin = Mathf.Max(0, cy - r);
        int yMax = Mathf.Min(m_TextureSize - 1, cy + r);

        for (int y = yMin; y <= yMax; y++)
        {
            int dy = y - cy;
            int rowBase = y * m_TextureSize;
            for (int x = xMin; x <= xMax; x++)
            {
                int dx = x - cx;
                if (dx * dx + dy * dy <= r2)
                    m_Pixels[rowBase + x] = col;
            }
        }
        m_Dirty = true;
    }

    private void PushToTexture()
    {
        // ⚠️ 書き換えの前に捨てること。SetPixels32 が例外を投げたときに
        //    古いPNGが残ると、以後ずっと描く前の絵が保存され続ける
        m_CachedPng = null;
        m_Tex.SetPixels32(m_Pixels);
        m_Tex.Apply(false);
        m_Dirty = false;
    }

    // ------------------------------------------------------------------
    // PNG入出力（セーブ／遅参加スナップショット）
    // ------------------------------------------------------------------

    /// <summary>
    /// 現在の描画内容をPNGバイト列で返す（テクスチャが変わっていなければ前回の結果を使い回す）。
    /// ⚠️ 返す配列は内部キャッシュそのもの。呼び出し側で書き換えないこと
    /// （セーブデータとネットワークスナップショットが同じ実体を参照する）。
    /// </summary>
    public byte[] ExportPngBytes()
    {
        if (m_Tex == null) return null;
        if (m_CachedPng != null) return m_CachedPng;

        m_CachedPng = m_Tex.EncodeToPNG();
        return m_CachedPng;
    }

    /// <summary>PNGバイト列を描画面へ読み込む。</summary>
    public void ImportPngBytes(byte[] png)
    {
        if (png == null || png.Length == 0) return;
        if (m_Tex == null) BuildTexture();

        // ⚠️ LoadImage の成否に関わらず先に捨てる。失敗して途中まで書き換わっていた場合に
        //    古いPNGが残ると、以後ずっと読み込み前の絵が保存され続ける
        m_CachedPng = null;

        if (!m_Tex.LoadImage(png, false)) return; // LoadImage はサイズも再設定する

        // Undo/差分同期のため内部ピクセルバッファを同期する
        if (m_Tex.width != m_TextureSize || m_Tex.height != m_TextureSize)
            m_TextureSize = m_Tex.width; // 想定外サイズでも整合を取る
        m_Pixels = m_Tex.GetPixels32();
        ResetAllStrokeContinuity();
        m_UndoSnapshot = null;
    }
}
