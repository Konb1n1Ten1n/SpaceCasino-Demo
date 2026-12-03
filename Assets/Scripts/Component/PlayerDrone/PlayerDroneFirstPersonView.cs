using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// プレイヤードローンの1人称ビュー。
/// Camera.main の少し前下に機体（機首・アーム）を追従表示する。
/// シーンをまたいで存続するシングルトン（HomeScene / CasinoScene の両方に配置してよい。重複は自壊する）。
/// 非表示はレンダラー無効化で行い、Animator は動かし続ける。
/// 描画は設定FOVに追従するメインカメラではなく、画角を固定した専用のオーバーレイカメラで行う
/// （設定FOVを変えても腕の見え方が変わらないようにするため）。
/// </summary>
/// <remarks>
/// Home/Casino_CameraMoveCtrl は LateUpdate でカメラを移動させるため、
/// 追従はそれより後に実行しないと移動中に1フレーム分モデルが遅れて腕が画面外へずれる。
/// DefaultExecutionOrder で両カメラ制御（既定順=0）より後に回している。
/// </remarks>
[DefaultExecutionOrder(100)]
public class PlayerDroneFirstPersonView : MonoBehaviour
{
    [Header("追従設定")]
    [Tooltip("追従させるモデルのルート（子の PlayerDrone モデル）")]
    [SerializeField] Transform m_ViewRoot;

    [Tooltip("カメラローカル空間での位置オフセット（前下に機首が見える位置に調整する）")]
    [SerializeField] Vector3 m_LocalOffsetPosition = new Vector3(0f, -0.4f, 0.6f);

    [Tooltip("カメラローカル空間での回転オフセット（オイラー角）")]
    [SerializeField] Vector3 m_LocalOffsetEuler = Vector3.zero;

    [Header("表示ゲート")]
    [Tooltip("タイトル・惑星概観モード（onOverviewMode）中は機体を隠す。" +
             "通常のインゲーム操作（UI操作・会話・建築）では隠さず常時表示する")]
    [SerializeField] bool m_HideWhileOverviewMode = true;

    [Tooltip("カジノプレイ中（IsCasinoPlaying）は機体を隠す")]
    [SerializeField] bool m_HideWhileCasinoPlaying = true;

    [Tooltip("家の筐体でミニゲームを遊んでいる間は機体を隠す")]
    [SerializeField] bool m_HideWhileHouseMiniGame = true;

    [Header("ボディカット（手元だけ表示）")]
    [Tooltip("カメラからこの距離内のピクセルをディゾルブでカットする（0で無効）。" +
             "MaterialPropertyBlockで1人称ビューのみに適用され、リモートアバターには影響しない")]
    [SerializeField, Range(0f, 3f)] float m_BodyCutDistance = 0.5f;

    [Header("移動時の腕の見え方")]
    [Tooltip("全速移動時に機体傾き（Move前傾）を残す割合。1で減衰なし、0.2なら全速時に傾きの20%だけ反映。" +
             "移動強度が上がるほどこの値へ近づき、停止中（Hover）はアニメーションに一切干渉しない。" +
             "0.3以上にすると全速時にクローが画面外へ沈むので注意")]
    [SerializeField, Range(0f, 1f)] float m_BodyTiltWeight = 0.2f;

    [Tooltip("傾き減衰を適用するBodyボーン（子モデルの PlayerDrone_Rig/Root/Body）")]
    [SerializeField] Transform m_BodyBone;

    [Tooltip("全速移動時の上下の揺れ幅（カメラローカル・メートル）。移動強度に比例してスケールする。0で無効")]
    [SerializeField] float m_BobAmplitude = 0.03f;

    [Tooltip("揺れの周波数（Hz）")]
    [SerializeField] float m_BobFrequency = 2.5f;

    [Tooltip("演出スケールが取る移動強度の上限（1=全速まで、1.5ならスプリント時に1.5倍まで強調）")]
    [SerializeField] float m_MaxEffectIntensity = 1.5f;

    [Tooltip("移動強度の平滑化速度（1/秒）。演出の立ち上がり・収まりの滑らかさ")]
    [SerializeField] float m_EffectSmoothing = 3f;

    [Header("画角固定描画")]
    [Tooltip("腕だけを描く専用カメラ（RenderType=Overlay / Clear Depth=オフ / このプレハブの子）。" +
             "未設定またはレイヤーが無い場合は従来どおりメインカメラが腕を描く（設定FOVで見え方が変わる）")]
    [SerializeField] Camera m_ViewCamera;

    [Tooltip("腕の見え方を揃える基準の水平画角（度）。設定FOVをこの値にしたときの見え方で固定される。" +
             "小さくするほど腕は大きく見え、位置オフセット・着地演出・移動時の揺れも同じ比率で拡大される")]
    [SerializeField, Range(30f, 170f)] float m_ReferenceHorizontalFov = 90f;

    [Tooltip("腕を描画する専用レイヤー名。メインカメラのカリングマスクから外れている必要がある")]
    [SerializeField] string m_ViewModelLayerName = "FirstPersonView";

    [Header("着地演出での登場")]
    [Tooltip("着地演出で手を画面外へ沈める距離（カメラローカル・メートル）。せり上がりの振れ幅になる")]
    [SerializeField] float m_LandingEntryDrop = 0.9f;

    [Header("故郷の惑星での手元表示")]
    [SerializeField, Range(0f, 1f)] float m_NativeBrightnessScale = 0.62f;
    [SerializeField, Range(0f, 1f)] float m_NativeEdgeScale = 0.32f;
    [SerializeField] Vector3 m_NativeOffset = new Vector3(0f, -0.1f, 0f);

    static readonly int NearDissolveDistanceId = Shader.PropertyToID("_NearDissolveDistance");
    static readonly int FirstPersonWorldOffsetId = Shader.PropertyToID("_FirstPersonWorldOffset");
    static readonly int FirstPersonWorldToViewId = Shader.PropertyToID("_FirstPersonWorldToView");
    static readonly int FirstPersonBrightnessScaleId = Shader.PropertyToID("_FirstPersonBrightnessScale");
    static readonly int FirstPersonEdgeScaleId = Shader.PropertyToID("_FirstPersonEdgeScale");

    static PlayerDroneFirstPersonView _instance;
    public static PlayerDroneFirstPersonView Instance => _instance;

    Camera m_Camera;
    Renderer[] m_Renderers;
    bool m_RenderersVisible = true;
    MaterialPropertyBlock m_PropertyBlock;
    float m_AppliedCutDistance = float.NaN;
    Quaternion m_BodyNeutralLocalRotation = Quaternion.identity;
    float m_MoveIntensitySmoothed;
    float m_LandingEntryProgress = 1f;
    UniversalAdditionalCameraData m_ViewCameraData;
    bool m_ViewCameraReady;
    Camera m_StackedBaseCamera;
    UniversalAdditionalCameraData m_StackedBaseData;
    CameraStackPostProcessRouter m_StackedBaseRouter;
    bool m_StackWarningLogged;
    bool m_RouterWarningLogged;
    bool m_CameraRelativeRendering;
    Vector3 m_LastWorldOffset;
    readonly Dictionary<Renderer, Vector2> m_NativeOriginalScales = new();
    bool m_NativeAppearance;
    Vector3 m_LastNativeOffset;
    float m_AppliedNativeBrightness = float.NaN;
    float m_AppliedNativeEdge = float.NaN;

    void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
        DontDestroyOnLoad(gameObject);

        m_Renderers = m_ViewRoot != null
            ? m_ViewRoot.GetComponentsInChildren<Renderer>(true)
            : new Renderer[0];

        // バインドポーズのBody回転を傾き減衰の基準として記録する
        if (m_BodyBone != null) m_BodyNeutralLocalRotation = m_BodyBone.localRotation;

        SetupViewCamera();
    }

    void OnDisable()
    {
        RestoreNativeAppearance();
        DetachViewCamera();
        ResetCameraRelativeRendering();
    }

    void OnDestroy()
    {
        RestoreNativeAppearance();
        DetachViewCamera();
        ResetCameraRelativeRendering();
        if (_instance == this) _instance = null;
    }

    // カメラ移動の完了後にポーズを合わせる必要があるため、規約の例外として LateUpdate を使用する
    void LateUpdate()
    {
        if (m_ViewRoot == null) return;

        if (m_Camera == null || !m_Camera.isActiveAndEnabled)
            m_Camera = Camera.main;
        if (m_Camera == null)
        {
            RestoreNativeAppearance();
            SetRenderersVisible(false);
            DetachViewCamera();
            ResetCameraRelativeRendering();
            return;
        }

        UpdateMoveIntensity();
        UpdateNativeAppearance();

        Transform camT = m_Camera.transform;
        bool visible = EvaluateVisible();
        SetRenderersVisible(visible);
        SyncViewCamera(camT, visible);

        // 専用カメラが使える間だけ原点付近でスキニングする。
        // 屋内の遠いワールド座標では、ボーンとカメラの差分にミリ単位の丸めが入る。
        bool cameraRelative = m_StackedBaseCamera != null;
        if (!cameraRelative) ResetCameraRelativeRendering();
        // 着地演出中は下へ沈めておき、進捗に応じてせり上げる
        float entryDrop = m_LandingEntryDrop * (1f - m_LandingEntryProgress);
        Vector3 localOffset = m_LocalOffsetPosition + Vector3.up * (CalcBobOffset() - entryDrop);
        if (m_NativeAppearance) localOffset += m_NativeOffset;
        m_ViewRoot.SetPositionAndRotation(
            cameraRelative ? camT.rotation * localOffset : camT.TransformPoint(localOffset),
            camT.rotation * Quaternion.Euler(m_LocalOffsetEuler));
        m_LastNativeOffset = m_NativeAppearance ? camT.rotation * m_NativeOffset : Vector3.zero;

        ApplyBodyTiltAttenuation();
        ApplyBodyCutIfChanged();

        if (cameraRelative) ApplyCameraRelativeRendering(camT);
    }

    void UpdateNativeAppearance()
    {
        var ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
        bool native = ui != null && (ui.CurrentPlanetId == SpaceCasino.RabbitHomeworld.GamePlanetId.RabbitHomeworld ||
            ui.CurrentPlanetId == SpaceCasino.RabbitHomeworld.GamePlanetId.SnagonHomeworld);
        if (!native) { RestoreNativeAppearance(); return; }
        if (m_NativeAppearance && Mathf.Approximately(m_AppliedNativeBrightness, m_NativeBrightnessScale) &&
            Mathf.Approximately(m_AppliedNativeEdge, m_NativeEdgeScale)) return;

        m_PropertyBlock ??= new MaterialPropertyBlock();
        foreach (var renderer in m_Renderers)
        {
            if (renderer == null) continue;
            renderer.GetPropertyBlock(m_PropertyBlock);
            if (!m_NativeOriginalScales.ContainsKey(renderer))
                m_NativeOriginalScales.Add(renderer, new Vector2(
                    m_PropertyBlock.HasFloat(FirstPersonBrightnessScaleId) ? m_PropertyBlock.GetFloat(FirstPersonBrightnessScaleId) : 1f,
                    m_PropertyBlock.HasFloat(FirstPersonEdgeScaleId) ? m_PropertyBlock.GetFloat(FirstPersonEdgeScaleId) : 1f));
            // 材質ごとの色を置換せず、既存のボディカット・投影設定も残したまま倍率だけを加える。
            Vector2 original = m_NativeOriginalScales[renderer];
            m_PropertyBlock.SetFloat(FirstPersonBrightnessScaleId, original.x * m_NativeBrightnessScale);
            m_PropertyBlock.SetFloat(FirstPersonEdgeScaleId, original.y * m_NativeEdgeScale);
            renderer.SetPropertyBlock(m_PropertyBlock);
        }
        m_NativeAppearance = true;
        m_AppliedNativeBrightness = m_NativeBrightnessScale;
        m_AppliedNativeEdge = m_NativeEdgeScale;
    }

    void RestoreNativeAppearance()
    {
        if (m_NativeAppearance && m_ViewRoot != null) m_ViewRoot.position -= m_LastNativeOffset;
        m_LastNativeOffset = Vector3.zero;
        foreach (var item in m_NativeOriginalScales)
        {
            if (item.Key == null) continue;
            item.Key.GetPropertyBlock(m_PropertyBlock);
            m_PropertyBlock.SetFloat(FirstPersonBrightnessScaleId, item.Value.x);
            m_PropertyBlock.SetFloat(FirstPersonEdgeScaleId, item.Value.y);
            item.Key.SetPropertyBlock(m_PropertyBlock);
        }
        m_NativeOriginalScales.Clear();
        m_NativeAppearance = false;
    }

    /// <summary>投影だけをカメラ相対空間で行い、照明・カリングには実際のワールド位置を渡す。</summary>
    void ApplyCameraRelativeRendering(Transform camT)
    {
        m_CameraRelativeRendering = true;
        m_LastWorldOffset = camT.position;
        Matrix4x4 worldToView = Matrix4x4.Scale(new Vector3(1f, 1f, -1f))
            * Matrix4x4.Rotate(Quaternion.Inverse(camT.rotation));
        Vector4 worldOffset = new Vector4(m_LastWorldOffset.x, m_LastWorldOffset.y, m_LastWorldOffset.z, 1f);
        m_PropertyBlock ??= new MaterialPropertyBlock();
        foreach (Renderer renderer in m_Renderers)
        {
            if (renderer == null) continue;
            renderer.GetPropertyBlock(m_PropertyBlock);
            m_PropertyBlock.SetVector(FirstPersonWorldOffsetId, worldOffset);
            m_PropertyBlock.SetMatrix(FirstPersonWorldToViewId, worldToView);
            renderer.SetPropertyBlock(m_PropertyBlock);

            // カスタムboundsはTransformに追従しないため、ローカルboundsから毎回作り直す。
            Bounds localBounds = renderer.localBounds;
            // スキンのlocalBoundsはルートボーン空間で、Rendererの空間とは異なる。
            Matrix4x4 matrix = renderer is SkinnedMeshRenderer skin && skin.rootBone != null
                ? skin.rootBone.localToWorldMatrix : renderer.localToWorldMatrix;
            Vector3 x = matrix.MultiplyVector(new Vector3(localBounds.extents.x, 0f, 0f));
            Vector3 y = matrix.MultiplyVector(new Vector3(0f, localBounds.extents.y, 0f));
            Vector3 z = matrix.MultiplyVector(new Vector3(0f, 0f, localBounds.extents.z));
            Vector3 extents = new Vector3(
                Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y),
                Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            Bounds worldBounds = new Bounds(matrix.MultiplyPoint3x4(localBounds.center) + m_LastWorldOffset,
                extents * 2f);
            worldBounds.Expand(0.1f);
            renderer.bounds = worldBounds;
        }
    }

    void ResetCameraRelativeRendering()
    {
        if (!m_CameraRelativeRendering) return;
        if (m_ViewRoot != null) m_ViewRoot.position += m_LastWorldOffset;
        foreach (Renderer renderer in m_Renderers)
        {
            if (renderer == null) continue;
            renderer.ResetBounds();
            renderer.GetPropertyBlock(m_PropertyBlock);
            m_PropertyBlock.SetVector(FirstPersonWorldOffsetId, Vector4.zero);
            m_PropertyBlock.SetMatrix(FirstPersonWorldToViewId, Matrix4x4.identity);
            renderer.SetPropertyBlock(m_PropertyBlock);
        }
        m_CameraRelativeRendering = false;
    }

    /// <summary>
    /// 着地演出で手をせり上がらせる進捗を設定する（0 = 画面外へ沈めた状態、1 = 通常位置）。
    /// 演出を使わない場面では 1 のままでよい（既定値が 1）。
    /// </summary>
    public void SetLandingEntryProgress(float progress01)
    {
        m_LandingEntryProgress = Mathf.Clamp01(progress01);
    }

    /// <summary>
    /// PlayerDroneSignalsのWASD移動強度を平滑化して保持する（傾き・揺れの共通係数）。
    /// マウスの視点回転では強度が発行されないため、カメラ操作だけでは演出が動かない。
    /// </summary>
    void UpdateMoveIntensity()
    {
        float target = Mathf.Min(PlayerDroneSignals.CurrentMoveIntensity, m_MaxEffectIntensity);
        m_MoveIntensitySmoothed = Mathf.MoveTowards(
            m_MoveIntensitySmoothed, target, Time.deltaTime * m_EffectSmoothing);
    }

    /// <summary>
    /// Animatorが書き込んだBodyボーンの傾き（Moveの前傾）を移動強度に応じて減衰させる。
    /// 停止中はweight=1（干渉なし）でHoverの揺れをそのまま活かし、
    /// 速く動くほど m_BodyTiltWeight まで減衰を強めて腕が画面内に残るようにする。
    /// 毎フレームAnimator出力から決定的に再計算するため、補間の振動は起きない。
    /// Animator更新はLateUpdateより前に完了しているのでここで上書きしてよい。
    /// </summary>
    void ApplyBodyTiltAttenuation()
    {
        if (m_BodyBone == null) return;

        float weight = Mathf.Lerp(1f, m_BodyTiltWeight, Mathf.Clamp01(m_MoveIntensitySmoothed));
        if (weight >= 0.999f) return;

        m_BodyBone.localRotation = Quaternion.Slerp(
            m_BodyNeutralLocalRotation, m_BodyBone.localRotation, weight);
    }

    /// <summary>移動強度に比例した上下の揺れ（ボブ）のオフセットを返す。停止中は0。</summary>
    float CalcBobOffset()
    {
        if (m_BobAmplitude <= 0f || m_MoveIntensitySmoothed <= 0.001f) return 0f;

        return Mathf.Sin(Time.time * m_BobFrequency * 2f * Mathf.PI)
            * m_BobAmplitude * m_MoveIntensitySmoothed;
    }

    /// <summary>
    /// ボディカット距離をMaterialPropertyBlockで全レンダラーへ反映する（値が変わったときだけ）。
    /// Inspector からの Play Mode 中の微調整にも追従する。
    /// </summary>
    void ApplyBodyCutIfChanged()
    {
        if (Mathf.Approximately(m_AppliedCutDistance, m_BodyCutDistance)) return;
        m_AppliedCutDistance = m_BodyCutDistance;

        m_PropertyBlock ??= new MaterialPropertyBlock();
        for (int i = 0; i < m_Renderers.Length; i++)
        {
            if (m_Renderers[i] == null) continue;
            m_Renderers[i].GetPropertyBlock(m_PropertyBlock);
            m_PropertyBlock.SetFloat(NearDissolveDistanceId, m_BodyCutDistance);
            m_Renderers[i].SetPropertyBlock(m_PropertyBlock);
        }
    }

    /// <summary>表示ゲートの評価。スラスター作動中（ワープ演出）は他のゲートより優先して表示する。</summary>
    bool EvaluateVisible()
    {
        if (PlayerDroneSignals.IsThrusterActive) return true;

        // ⚠️ UIcanvasCtrl より前に見ること。筐体のミニゲームはカメラが画面の目の前まで寄るので、
        //    腕が画面を横切って読めなくなる。UIcanvasCtrl が取れない経路でも隠れてほしい。
        if (m_HideWhileHouseMiniGame && SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying) return false;

        UIcanvasCtrl ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
        if (ui == null) return true;

        // タイトル画面と惑星概観はどちらも onOverviewMode（1人称視点でないため手元が浮いて見える）。
        // それ以外のインゲーム状態（UI操作・会話・建築）では隠さない
        if (m_HideWhileOverviewMode && ui.onOverviewMode) return false;

        if (m_HideWhileCasinoPlaying && ui.IsCasinoPlaying) return false;

        return true;
    }

    void SetRenderersVisible(bool visible)
    {
        if (m_RenderersVisible == visible) return;
        m_RenderersVisible = visible;
        for (int i = 0; i < m_Renderers.Length; i++)
        {
            if (m_Renderers[i] != null) m_Renderers[i].enabled = visible;
        }
    }

    /// <summary>
    /// 腕を専用レイヤーへ移し、専用カメラがそのレイヤーだけを描くようにする。
    /// メインカメラのカリングマスクは元から専用レイヤーを含まないため、
    /// レイヤーを移した時点で腕はメインカメラの描画対象から外れる。
    /// レイヤーが未定義・専用カメラ未設定のときは <see cref="FallBackToMainCameraRendering"/> で
    /// 既定レイヤーへ戻し、従来どおりメインカメラに描かせる
    /// （腕が一切描かれなくなるより、画角で見え方が変わる方がましなため）。
    /// </summary>
    void SetupViewCamera()
    {
        int layer = LayerMask.NameToLayer(m_ViewModelLayerName);

        if (m_ViewCamera == null)
        {
            Debug.LogError("[PlayerDroneFirstPersonView] 専用カメラが未設定のため、腕の画角固定描画を無効化する");
            FallBackToMainCameraRendering();
            return;
        }

        if (layer < 0)
        {
            Debug.LogError($"[PlayerDroneFirstPersonView] レイヤー「{m_ViewModelLayerName}」が未定義のため、腕の画角固定描画を無効化する");
            m_ViewCamera.gameObject.SetActive(false);
            m_ViewCamera = null;
            FallBackToMainCameraRendering();
            return;
        }

        if (!m_ViewCamera.TryGetComponent(out m_ViewCameraData))
        {
            Debug.LogError("[PlayerDroneFirstPersonView] 専用カメラに UniversalAdditionalCameraData が無いため、腕の画角固定描画を無効化する");
            m_ViewCamera.gameObject.SetActive(false);
            m_ViewCamera = null;
            FallBackToMainCameraRendering();
            return;
        }

        // Clear Depth はプレハブ側の設定を実行時に変更できないため、誤設定はここで気付けるようにする
        if (m_ViewCameraData.clearDepth)
            Debug.LogWarning("[PlayerDroneFirstPersonView] 専用カメラの Clear Depth が有効なため、腕が地形や建築物に遮蔽されなくなる");

        if (m_ViewRoot != null) ApplyLayerRecursively(m_ViewRoot, layer);

        m_ViewCameraData.renderType = CameraRenderType.Overlay;
        m_ViewCamera.cullingMask = 1 << layer;
        m_ViewCamera.enabled = false;
        m_ViewCameraReady = true;
    }

    /// <summary>
    /// 画角固定描画をあきらめ、腕を既定レイヤーへ戻してメインカメラに描かせる。
    /// プレハブ側で腕の階層に専用レイヤーが焼かれているため、ここで戻さないと
    /// メインカメラのカリングマスクから外れたまま腕が一切描かれなくなる。
    /// </summary>
    void FallBackToMainCameraRendering()
    {
        if (m_ViewRoot == null) return;

        // 専用レイヤーが未定義のときも、プレハブに焼かれた番号（名前を失ったレイヤー）に
        // 取り残されている可能性があるので、条件を付けずに既定レイヤーへ戻す
        ApplyLayerRecursively(m_ViewRoot, 0);
    }

    static void ApplyLayerRecursively(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        for (int i = 0; i < root.childCount; i++) ApplyLayerRecursively(root.GetChild(i), layer);
    }

    /// <summary>
    /// 専用カメラをメインカメラへ重ね、基準画角で腕を描かせる。
    /// 位置と近遠クリップをメインカメラへ合わせるのは、深度バッファを共有して地形・建築物による
    /// 遮蔽を成立させるため（透視投影の深度値は近遠クリップだけで決まり、画角には依存しない）。
    /// </summary>
    void SyncViewCamera(Transform baseCameraTransform, bool visible)
    {
        if (!m_ViewCameraReady) return;

        AttachViewCamera(visible ? m_Camera : null);
        if (m_StackedBaseCamera == null) return;

        // 有効化とスタックへの差し込みはアタッチ時にしか行わないため、外部に落とされたり
        // スタックを組み直されたりしたまま戻らないよう、毎フレーム状態を押し直す。
        // URPはスタックに載っていないOverlayカメラを無言で読み飛ばすので、
        // ここで見ていないと腕が消えたまま手掛かりが残らない
        if (!m_ViewCamera.enabled) m_ViewCamera.enabled = true;
        List<Camera> stack = m_StackedBaseData.cameraStack;
        if (stack != null && !stack.Contains(m_ViewCamera)) stack.Insert(0, m_ViewCamera);

        m_ViewCamera.transform.SetPositionAndRotation(
            baseCameraTransform.position, baseCameraTransform.rotation);
        m_ViewCamera.nearClipPlane = m_StackedBaseCamera.nearClipPlane;
        m_ViewCamera.farClipPlane = m_StackedBaseCamera.farClipPlane;
        m_ViewCamera.fieldOfView =
            HorizontalToVerticalFov(m_ReferenceHorizontalFov, m_StackedBaseCamera.aspect);
    }

    /// <summary>
    /// 専用カメラを指定カメラのスタックへ載せる（null なら降ろすだけ）。載せ替えが起きたときだけ操作する。
    /// </summary>
    void AttachViewCamera(Camera baseCamera)
    {
        if (m_StackedBaseCamera == baseCamera) return;

        DetachViewCamera();
        if (baseCamera == null) return;

        if (!baseCamera.TryGetComponent(out UniversalAdditionalCameraData data)
            || data.renderType != CameraRenderType.Base)
        {
            if (!m_StackWarningLogged)
            {
                m_StackWarningLogged = true;
                Debug.LogWarning($"[PlayerDroneFirstPersonView] {baseCamera.name} はベースカメラではないため腕を描けない");
            }
            return;
        }

        // cameraStack は Base 以外・スタック非対応レンダラーのとき null を返す
        List<Camera> stack = data.cameraStack;
        if (stack == null)
        {
            if (!m_StackWarningLogged)
            {
                m_StackWarningLogged = true;
                Debug.LogWarning($"[PlayerDroneFirstPersonView] {baseCamera.name} はカメラスタックを持てないため腕を描けない");
            }
            return;
        }

        // 腕はワールドより上・HUDより下に出したいので、スタックの先頭（UIカメラより前）へ差し込む
        stack.Insert(0, m_ViewCamera);
        m_StackedBaseCamera = baseCamera;
        m_StackedBaseData = data;
        m_StackWarningLogged = false;

        // URPのポストエフェクトは「スタックのどのカメラで走らせるか」で掛かる範囲が決まり、
        // そのカメラより後に描かれるものには掛からない。腕はメインカメラより後に描かれるので、
        // 参加カメラとして登録して切る位置を腕の後ろまで下げ、
        // 腕をメインカメラが描いていた頃と同じ「ワールド→腕→ポスト→HUD」の順を保つ。
        if (baseCamera.TryGetComponent(out m_StackedBaseRouter))
        {
            m_StackedBaseRouter.RegisterGlowCamera(m_ViewCamera);
        }
        else if (!m_RouterWarningLogged)
        {
            // 載せ替えのたびに出さない。表示ゲートの切り替わりで往復するとログが埋まるため
            m_RouterWarningLogged = true;
            Debug.LogWarning($"[PlayerDroneFirstPersonView] {baseCamera.name} に {nameof(CameraStackPostProcessRouter)} が無いため、腕にポストエフェクトが掛からない");
        }

        m_ViewCamera.enabled = true;
    }

    /// <summary>専用カメラをスタックから降ろし、ポストエフェクトの切る位置を元へ戻す。</summary>
    void DetachViewCamera()
    {
        if (m_ViewCamera != null) m_ViewCamera.enabled = false;

        // スタックから降ろしてから登録解除する。順序が逆だと、ルーター側が
        // 「まだこのスタックに載っている」と判断して控えを持ち続けてしまう
        if (m_StackedBaseData != null)
        {
            List<Camera> stack = m_StackedBaseData.cameraStack;
            if (stack != null) stack.Remove(m_ViewCamera);
        }
        if (m_StackedBaseRouter != null) m_StackedBaseRouter.UnregisterGlowCamera(m_ViewCamera);

        m_StackedBaseRouter = null;
        m_StackedBaseCamera = null;
        m_StackedBaseData = null;
    }

    /// <summary>水平画角を垂直画角へ変換する（<see cref="HorizontalFOVFitter"/> と同じ式）。</summary>
    static float HorizontalToVerticalFov(float horizontalFov, float aspectRatio)
    {
        if (aspectRatio <= 0f) return horizontalFov;

        return 2f * Mathf.Rad2Deg
            * Mathf.Atan(Mathf.Tan(horizontalFov * 0.5f * Mathf.Deg2Rad) / aspectRatio);
    }
}
