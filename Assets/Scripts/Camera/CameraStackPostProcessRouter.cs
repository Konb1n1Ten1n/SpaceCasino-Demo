using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// URP のカメラスタックでは、<see cref="UniversalAdditionalCameraData.renderPostProcessing"/> が
/// 有効なカメラの数だけポストプロセスパスが走る。Base とオーバーレイの両方で有効にしていると
/// ブルームやトーンマッピングが1フレームに何度も適用され、画面全体が白飛びする。
///
/// このコンポーネントを Base カメラに付けると、毎フレームの描画直前に
/// 「グロー参加カメラのうち、スタック内で最後に描かれる有効なもの」1台だけへポストプロセスを寄せ、
/// それ以外のカメラでは必ず無効にする。参加カメラが1台も有効でないときは Base カメラで走らせる。
///
/// 注意: URP のポストプロセスは「そのカメラまでに積み上がった画面全体」に掛かるので、
/// どのカメラで走らせるかは「スタックのどこで切るか」を決めることに等しい。
/// 引き受け先より前に描かれたカメラの内容も、まとめてポストプロセスを通る。
///
/// 参加カメラを登録制にしているのは、その「切る位置」を固定するため。
/// 単純に「スタックの最後の有効カメラ」を選ぶと、ホーム惑星のゲーム中（Title UI Camera が無効なとき）に
/// UGUI の HUD を描く UI Camera が引き受け先になり、それまで掛かっていなかった HUD にブルームが乗ってしまう。
/// 登録制なら参加カメラが全滅した時点で Base へ戻るので、HUD の手前で切れる。
///
/// なおカジノ側スタックは [Casino3DUIRig, UI Camera, Front3DUI Camera] の順で、
/// 引き受け先が Front3DUI Camera のあいだは UI Camera がその前にいるため HUD もポストプロセスを通る
/// （修正前から変わらない挙動）。Front3DUI Camera を無効化すると引き受け先が Casino3DUIRig に下がり、
/// 切る位置が UI Camera より前になるので HUD のブルームが消える点に注意すること。
/// </summary>
[RequireComponent(typeof(Camera))]
[DisallowMultipleComponent]
public class CameraStackPostProcessRouter : MonoBehaviour
{
    [Header("グローを乗せたいオーバーレイカメラ")]
    [Tooltip("ここに登録したカメラが描く内容はポストプロセス（ブルーム等）を通る。\n" +
             "この Base カメラの Camera Stack に載っているカメラだけが対象。\n" +
             "登録カメラがすべて無効なときは、ポストプロセスが Base カメラへ戻る。")]
    [SerializeField] Camera[] m_GlowCameras;

    Camera m_BaseCamera;
    UniversalAdditionalCameraData m_BaseCameraData;
    bool m_BasePostProcessingEnabled;
    bool m_RoutingApplied;
    bool m_Valid;

    // 触ったカメラの元の設定。このコンポーネントが無効になったら書き戻す
    readonly List<CameraSettings> m_OriginalSettings = new List<CameraSettings>();

    // 実行時に登録された参加カメラ。インスペクタの m_GlowCameras と同じに扱う
    readonly List<Camera> m_RuntimeGlowCameras = new List<Camera>();

    /// <summary>
    /// ルーティングで書き換える前の、この Base カメラ本来のポストプロセス設定。
    /// 実行中は <see cref="UniversalAdditionalCameraData.renderPostProcessing"/> が
    /// 「今フレームどこで走らせるか」の途中結果になっているため、
    /// Base の設定を知りたい外部（撮影機能など）はこちらを読むこと。
    /// </summary>
    public bool BasePostProcessingEnabled => m_BasePostProcessingEnabled;

    /// <summary>
    /// 実際にルーティングしているか。false のあいだは各カメラの
    /// <see cref="UniversalAdditionalCameraData.renderPostProcessing"/> を一切書き換えていないので、
    /// 外部はカメラの値をそのまま信用してよい。
    /// </summary>
    public bool IsRouting => m_Valid && isActiveAndEnabled;

    void Awake()
    {
        if (!TryGetComponent(out m_BaseCamera))
        {
            Debug.LogError($"[{nameof(CameraStackPostProcessRouter)}] {name} に Camera がありません。", this);
            return;
        }

        if (!TryGetComponent(out m_BaseCameraData))
        {
            Debug.LogError($"[{nameof(CameraStackPostProcessRouter)}] {name} に UniversalAdditionalCameraData がありません。", this);
            return;
        }

        // 打ち切る経路より前に控えておく。ここを飛ばすと BasePostProcessingEnabled が
        // 既定値 false のまま公開され、これを読む撮影機能がポストプロセス無しの絵を出してしまう。
        m_BasePostProcessingEnabled = m_BaseCameraData.renderPostProcessing;

        if (m_BaseCameraData.renderType != CameraRenderType.Base)
        {
            // Base でないまま動かすと cameraStack の getter が毎フレーム警告を吐き続ける
            Debug.LogError($"[{nameof(CameraStackPostProcessRouter)}] {name} は Base カメラではありません。Base カメラに付けてください。", this);
            return;
        }

        if (!m_BasePostProcessingEnabled)
        {
            // Base がポストプロセスを持たない構成では寄せる先を決める必要がない。
            // ここで手を引かないと、正当にポストプロセスを持っているオーバーレイからも奪ってしまい、
            // 画面のポストプロセスが1回も走らなくなる。
            Debug.LogWarning($"[{nameof(CameraStackPostProcessRouter)}] {name} はポストプロセスが無効なため、ルーティングを行いません。", this);
            return;
        }

        m_Valid = true;
    }

    void OnEnable()
    {
        // Awake で打ち切った個体は購読しない。
        // enabled を外部から立て直されても Awake は再実行されないので、フラグで塞ぐ必要がある。
        if (!m_Valid)
            return;

        WarnUnstackedGlowCameras();

        // 自分が書き換える前の値を、この時点で控える。
        // UI Camera のようにスタックを共有しているカメラは、後から控えると
        // もう一方の Router が書いた値を「元の値」として焼いてしまう。
        CaptureOriginalSettings();

        RenderPipelineManager.beginContextRendering += OnBeginContextRendering;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginContextRendering -= OnBeginContextRendering;
        RestoreRoutingIfApplied();
    }

    /// <summary>
    /// URP が Base カメラのスタックを組み立てるより前に呼ばれる。
    /// ここで書き換えれば同じフレームの描画に反映される。
    /// </summary>
    void OnBeginContextRendering(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (m_BaseCamera == null || m_BaseCameraData == null)
            return;

        // このスタックが描かれないなら手を引く。
        // 別の Base カメラと共有しているオーバーレイカメラ（UI Camera など）を奪い合わないため。
        //
        // Camera コンポーネントだけを無効化された場合は OnDisable が呼ばれず復元も走らないので、
        // ここで元に戻しておかないと最後に適用した状態が固着する。
        // このチェックは cameras の絞り込みより前に置くこと。後ろに置くと、
        // 描画対象から外れた時点で復元へ到達できなくなる。
        if (!m_BaseCamera.isActiveAndEnabled)
        {
            RestoreRoutingIfApplied();
            return;
        }

        // Scene ビューや撮影用カメラの描画コンテキストでも呼ばれるので、
        // 自分の Base カメラが実際に描かれるときだけルーティングする。
        if (cameras == null || !cameras.Contains(m_BaseCamera))
            return;

        Apply();
    }

    void Apply()
    {
        List<Camera> stack = m_BaseCameraData.cameraStack;

        // 引き受け先を決める。スタック順に走査するので、最後に見つかった参加カメラが最後に描かれる
        Camera target = m_BaseCamera;
        if (stack != null)
        {
            for (int i = 0; i < stack.Count; i++)
            {
                Camera candidate = stack[i];
                if (candidate == null || !candidate.isActiveAndEnabled)
                    continue;
                if (!IsGlowCamera(candidate))
                    continue;
                // URP は Overlay でないスタック要素を描画時に読み飛ばす。
                // それを引き受け先に選ぶとポストプロセスが1回も走らなくなるので候補から外す。
                //
                // なお URP はこれ以外に「Base とレンダラー型が違う」「そのレンダラーが
                // カメラスタックに対応していない」でも読み飛ばす（RenderCameraStack）。
                // このプロジェクトは既定レンダラーと UI_Renderer がどちらも UniversalRenderer なので
                // 成立しているが、別型のレンダラーを足すときはここも見ること。
                if (!candidate.TryGetComponent(out UniversalAdditionalCameraData candidateData) ||
                    candidateData.renderType != CameraRenderType.Overlay)
                    continue;

                target = candidate;
            }
        }

        // 引き受け先以外はすべて無効にする
        ApplyTo(m_BaseCamera, target);
        if (stack != null)
        {
            for (int i = 0; i < stack.Count; i++)
                ApplyTo(stack[i], target);
        }

        m_RoutingApplied = true;
    }

    void ApplyTo(Camera camera, Camera target)
    {
        if (camera == null)
            return;
        if (!camera.TryGetComponent(out UniversalAdditionalCameraData data))
            return;

        RememberOriginalSettings(data);

        // Base 本来の設定がポストプロセス無効なら、どのカメラでも走らせない。
        // ここを見ずに引き受け先へ true を強制すると、Base の設定を無視して常に有効化してしまう。
        bool shouldRender = m_BasePostProcessingEnabled && camera == target;
        if (data.renderPostProcessing != shouldRender)
            data.renderPostProcessing = shouldRender;

        // Base カメラは Volume 条件の権威なので触らない
        if (camera == m_BaseCamera)
            return;

        // アンチエイリアスはコピーしない。URP はスタック内のオーバーレイの AA 設定を読まず、
        // 必ず Base カメラの値を使うため（UniversalRenderPipeline.InitializeStackedCameraData）。
        // 一方 Volume は UpdateVolumeFramework() がオーバーレイ自身の値で
        // VolumeManager のスタックを組み直すので、引き受け先だけは Base に揃える必要がある。
        // ただしこれが効くのは URP アセットの Volume Update Mode が Every Frame のときだけで、
        // Via Scripting にすると volumeStack が初回にキャッシュされ、以降の書き換えは反映されない。
        if (shouldRender)
        {
            // volumeTrigger が null のときは「そのカメラ自身の Transform」が使われる。
            // そのまま null をコピーすると判定位置がオーバーレイカメラ側にずれるので、
            // Base カメラの Transform を明示的に渡してローカル Volume の判定位置を揃える。
            Transform trigger = m_BaseCameraData.volumeTrigger != null
                ? m_BaseCameraData.volumeTrigger
                : m_BaseCamera.transform;
            SetVolumeSettings(data, m_BaseCameraData.volumeLayerMask, trigger);
            return;
        }

        // 引き受けから外れたカメラは Volume 設定を元へ戻す。
        // 戻さないと、そのカメラが Base の判定位置で VolumeManager を更新し続ける。
        if (TryGetOriginalSettings(data, out CameraSettings original))
            SetVolumeSettings(data, original.VolumeLayerMask, original.VolumeTrigger);
    }

    static void SetVolumeSettings(UniversalAdditionalCameraData data, LayerMask layerMask, Transform trigger)
    {
        if (data.volumeLayerMask.value != layerMask.value)
            data.volumeLayerMask = layerMask;
        if (data.volumeTrigger != trigger)
            data.volumeTrigger = trigger;
    }

    /// <summary>
    /// 実行時に生成・共有されるオーバーレイカメラ（1人称の腕など）を参加カメラとして登録する。
    /// シーンをまたいで存続するカメラはシーン側からインスペクタ参照を持てないため、この経路で受け付ける。
    /// 候補になるのはスタックに載っていて有効なあいだだけだが、そのとき最後尾の参加カメラであれば
    /// 登録した時点で切る位置が動く。どこで切りたいかを意識してスタックへの差し込み位置を決めること。
    /// </summary>
    public void RegisterGlowCamera(Camera camera)
    {
        if (camera == null || m_RuntimeGlowCameras.Contains(camera))
            return;

        m_RuntimeGlowCameras.Add(camera);
    }

    /// <summary>
    /// 実行時登録を解除し、そのカメラのポストプロセス設定を登録前へ戻す。
    /// スタックから降ろした後は <see cref="ApplyTo"/> が触らなくなるため、ここで戻さないと
    /// 引き受け先だったときの値（有効）が残ったままになる。
    ///
    /// 控えた値は、インスペクタ登録のカメラと違ってここで**捨てる**。
    /// 実行時登録のカメラは別の Base のスタックへ移っていくので、値を持ち続けると
    /// 移った先で引き受け中の値を、こちらの <see cref="RestoreOriginalSettings"/> が
    /// 「元の値」として書き戻してしまい、ポストプロセスが二重に走る。
    /// </summary>
    public void UnregisterGlowCamera(Camera camera)
    {
        if (camera == null || !m_RuntimeGlowCameras.Remove(camera))
            return;

        if (!camera.TryGetComponent(out UniversalAdditionalCameraData data))
            return;

        if (TryGetOriginalSettings(data, out CameraSettings original))
        {
            if (data.renderPostProcessing != original.RenderPostProcessing)
                data.renderPostProcessing = original.RenderPostProcessing;
            SetVolumeSettings(data, original.VolumeLayerMask, original.VolumeTrigger);
        }

        // ただし、インスペクタ登録も兼ねている／まだこのスタックに載っているカメラは対象外。
        // それらは従来どおり控えを持ち続けないと、このコンポーネントの復元が効かなくなる
        if (IsInspectorGlowCamera(camera) || IsInStack(camera))
            return;

        for (int i = m_OriginalSettings.Count - 1; i >= 0; i--)
        {
            if (m_OriginalSettings[i].Data == data)
                m_OriginalSettings.RemoveAt(i);
        }
    }

    bool IsGlowCamera(Camera camera)
    {
        return m_RuntimeGlowCameras.Contains(camera) || IsInspectorGlowCamera(camera);
    }

    bool IsInspectorGlowCamera(Camera camera)
    {
        if (m_GlowCameras == null)
            return false;

        for (int i = 0; i < m_GlowCameras.Length; i++)
        {
            if (m_GlowCameras[i] == camera)
                return true;
        }

        return false;
    }

    bool IsInStack(Camera camera)
    {
        // m_Valid を先に見る。Base でないカメラに付いているとき cameraStack の getter は
        // 呼ぶたびに警告を出すため、無効な個体では触らない
        if (!m_Valid || m_BaseCameraData == null) return false;

        List<Camera> stack = m_BaseCameraData.cameraStack;
        return stack != null && stack.Contains(camera);
    }

    void RememberOriginalSettings(UniversalAdditionalCameraData data)
    {
        for (int i = 0; i < m_OriginalSettings.Count; i++)
        {
            if (m_OriginalSettings[i].Data == data)
                return;
        }

        m_OriginalSettings.Add(new CameraSettings
        {
            Data = data,
            RenderPostProcessing = data.renderPostProcessing,
            VolumeLayerMask = data.volumeLayerMask,
            VolumeTrigger = data.volumeTrigger,
        });
    }

    bool TryGetOriginalSettings(UniversalAdditionalCameraData data, out CameraSettings settings)
    {
        for (int i = 0; i < m_OriginalSettings.Count; i++)
        {
            if (m_OriginalSettings[i].Data == data)
            {
                settings = m_OriginalSettings[i];
                return true;
            }
        }

        settings = default;
        return false;
    }

    /// <summary>
    /// 有効化された時点で、これから書き換えるカメラの元の値を控える。
    /// </summary>
    void CaptureOriginalSettings()
    {
        if (m_BaseCamera != null && m_BaseCamera.TryGetComponent(out UniversalAdditionalCameraData baseData))
            RememberOriginalSettings(baseData);

        List<Camera> stack = m_BaseCameraData.cameraStack;
        if (stack == null)
            return;

        for (int i = 0; i < stack.Count; i++)
        {
            Camera camera = stack[i];
            if (camera == null)
                continue;
            if (camera.TryGetComponent(out UniversalAdditionalCameraData data))
                RememberOriginalSettings(data);
        }
    }

    void RestoreRoutingIfApplied()
    {
        if (!m_RoutingApplied)
            return;

        RestoreOriginalSettings();
        m_RoutingApplied = false;
    }

    /// <summary>
    /// 書き換えたフィールドだけを元へ戻す。
    /// 触っていないフィールドまで書き戻すと、同じカメラを操作する他の機能
    /// （基準画像撮影の TAA 無効化など）の設定を巻き戻してしまう。
    ///
    /// 控えた値は消さない。消してしまうと次に有効化したときに、
    /// スタックを共有するもう一方の Router が書いた値を「元の値」として焼き直してしまう。
    /// </summary>
    void RestoreOriginalSettings()
    {
        for (int i = 0; i < m_OriginalSettings.Count; i++)
        {
            CameraSettings settings = m_OriginalSettings[i];
            if (settings.Data == null)
                continue;

            if (settings.Data.renderPostProcessing != settings.RenderPostProcessing)
                settings.Data.renderPostProcessing = settings.RenderPostProcessing;
            SetVolumeSettings(settings.Data, settings.VolumeLayerMask, settings.VolumeTrigger);
        }
    }

    /// <summary>
    /// スタックに載っていない参加カメラは選ばれない。設定ミスに気づけるよう有効化時に一度だけ警告する。
    /// </summary>
    void WarnUnstackedGlowCameras()
    {
        if (m_GlowCameras == null)
            return;

        List<Camera> stack = m_BaseCameraData.cameraStack;
        for (int i = 0; i < m_GlowCameras.Length; i++)
        {
            Camera glowCamera = m_GlowCameras[i];
            if (glowCamera == null)
                continue;
            if (stack != null && stack.Contains(glowCamera))
                continue;

            Debug.LogWarning(
                $"[{nameof(CameraStackPostProcessRouter)}] {name} の Camera Stack に {glowCamera.name} が載っていません。" +
                "このカメラはポストプロセスの引き受け先として選ばれません。", this);
        }
    }

    struct CameraSettings
    {
        public UniversalAdditionalCameraData Data;
        public bool RenderPostProcessing;
        public LayerMask VolumeLayerMask;
        public Transform VolumeTrigger;
    }
}
