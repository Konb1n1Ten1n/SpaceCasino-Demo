#if SPACECASINO_DEBUG
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 建築オブジェクトの「右クリック選択の判定ボックス」をゲーム画面に線で重ねるデバッグ表示。
/// デバッグパネル（F12）のトグルから駆動する。シーンビュー側の同等機能は
/// <see cref="BuildSelectionGizmoVisibility"/>（Edit Mode でも出る）が担当する。
///
/// ⚠️ URP では OnPostRender / OnRenderObject が呼ばれないので、
///    RenderPipelineManager.endCameraRendering に載せて GL で描く。
/// ⚠️ SPACECASINO_DEBUG が未定義のビルドには一切含まれない。
/// </summary>
public static class BuildObjectJudgeBoxOverlay
{
    /// <summary>1フレームに描くボックスの上限。草を含めると設置物は数千個あるため、線の本数で頭打ちにする。</summary>
    const int MaxDrawBoxes = 3000;

    /// <summary>
    /// ヒット判定で候補を間引く幅（m）。
    /// ⚠️ 0（間引かない）にしてあるのは意図。右クリック本体と 1 箇所でも条件が違うと、
    ///    強調表示が「実際に選ばれる物」を説明できなくなる。手で置いた判定ボックス
    ///    （PlacementJudgeBoxes）はピボットから任意の距離に置けるので、
    ///    「ピボットは実測 8.62m 以内」という前提で間引くと落ちる箱がありうる。
    ///    走査は全設置物ぶん走るが、ボックスは BuildObjectCtrl 側でキャッシュ済みなので
    ///    10Hz のレイ判定だけが増える。
    /// </summary>
    const float HitLateralTolerance = 0f;

    static readonly Color BoxColor = new Color(0.15f, 0.85f, 1f, 1f);
    static readonly Color HitBoxColor = new Color(1f, 0.35f, 0.05f, 1f);

    static readonly List<GameObject> s_Candidates = new List<GameObject>();
    static readonly List<PlacementJudgeWorldBox> s_Boxes = new List<PlacementJudgeWorldBox>();
    static readonly Vector3[] s_Corners = new Vector3[8];

    static readonly int[] s_EdgeIndices =
    {
        0, 1, 1, 3, 3, 2, 2, 0, // 下面
        4, 5, 5, 7, 7, 6, 6, 4, // 上面
        0, 4, 1, 5, 2, 6, 3, 7, // 柱
    };

    static Material s_LineMaterial;
    static bool s_LineMaterialFailed;
    static bool s_Subscribed;
    static bool s_Enabled;
    static Camera s_Camera;
    static bool s_HasHit;
    static PlacementJudgeWorldBox s_HitBox;

    /// <summary>この距離より遠い設置物は描かない（m）。0 なら全部描く。</summary>
    public static float MaxDistance = 60f;

    /// <summary>直近の <see cref="Tick"/> で集めたボックス数。</summary>
    public static int DrawnBoxCount { get; private set; }

    /// <summary>直近の <see cref="Tick"/> で走査した設置物の総数。</summary>
    public static int TotalObjectCount { get; private set; }

    /// <summary>上限で打ち切ったかどうか。</summary>
    public static bool Truncated { get; private set; }

    public static bool Enabled
    {
        get => s_Enabled;
        set
        {
            if (s_Enabled == value) return;
            s_Enabled = value;

            if (s_Enabled) Subscribe();
            else Unsubscribe();
        }
    }

    /// <summary>
    /// ドメインリロード無効設定だと static がプレイ跨ぎで残るため、起動時に必ず落とす。
    /// 購読が残ったままだと、破棄済みカメラに対して描画を試みることになる。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnBoot()
    {
        Unsubscribe();
        s_Enabled = false;
        s_Camera = null;
        s_HasHit = false;
        s_Candidates.Clear();
        s_Boxes.Clear();
        DrawnBoxCount = 0;
        TotalObjectCount = 0;
        Truncated = false;
        s_LineMaterial = null;
        s_LineMaterialFailed = false;
    }

    /// <summary>
    /// 描画対象のボックスと「いま選ばれる物」を集め直す。パネル側から 10Hz 程度で呼ぶ。
    /// ⚠️ GetSelectionWorldBoxes は BuildObjectCtrl 側でボックスを恒久キャッシュするため、
    ///    全設置物へ毎フレーム撃たないこと（距離で間引いたうえで 10Hz に留める）。
    /// </summary>
    public static void Tick(PlanetCtrl planetCtrl, Camera camera)
    {
        s_Camera = camera;

        if (!s_Enabled || planetCtrl == null || camera == null)
        {
            s_Boxes.Clear();
            s_HasHit = false;
            DrawnBoxCount = 0;
            Truncated = false;
            return;
        }

        planetCtrl.CollectPlacedObjects(s_Candidates);
        TotalObjectCount = s_Candidates.Count;

        s_Boxes.Clear();
        Truncated = false;

        Vector3 cameraPosition = camera.transform.position;
        float maxDistanceSqr = MaxDistance > 0f ? MaxDistance * MaxDistance : float.MaxValue;

        for (int i = 0; i < s_Candidates.Count; i++)
        {
            GameObject candidate = s_Candidates[i];
            if (candidate == null) continue;

            if (maxDistanceSqr < float.MaxValue &&
                (candidate.transform.position - cameraPosition).sqrMagnitude > maxDistanceSqr) continue;

            if (!candidate.TryGetComponent<BuildObjectCtrl>(out BuildObjectCtrl buildObjectCtrl)) continue;

            buildObjectCtrl.GetSelectionWorldBoxes(s_Boxes);

            if (s_Boxes.Count >= MaxDrawBoxes)
            {
                Truncated = true;
                break;
            }
        }

        DrawnBoxCount = s_Boxes.Count;

        // ⚠️ 「いま選ばれる箱」は必ず右クリック選択の本体（UIcanvasCtrl）に決めさせること。
        //    ここでレイヤーマスクやカーソル位置を組み直すと、強調表示が実際の選択とずれる。
        UIcanvasCtrl uiCanvasCtrl = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
        BuildObjectSelection.Hit hit = default;
        s_HasHit = uiCanvasCtrl != null && uiCanvasCtrl.TryResolveBuildSelectionForDebug(HitLateralTolerance, out hit);
        s_HitBox = hit.Box;
    }

    static void Subscribe()
    {
        if (s_Subscribed) return;
        RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
        s_Subscribed = true;
    }

    static void Unsubscribe()
    {
        if (!s_Subscribed) return;
        RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
        s_Subscribed = false;
    }

    static void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        if (!s_Enabled) return;
        // 集計に使ったカメラだけに描く。全カメラに描くと同じ線を何度も重ねることになる
        if (camera == null || camera != s_Camera) return;
        if (s_Boxes.Count == 0 && !s_HasHit) return;
        if (!TryPrepareLineMaterial()) return;

        s_LineMaterial.SetPass(0);
        GL.PushMatrix();
        GL.LoadProjectionMatrix(camera.projectionMatrix);
        GL.modelview = camera.worldToCameraMatrix;
        GL.Begin(GL.LINES);

        GL.Color(BoxColor);
        for (int i = 0; i < s_Boxes.Count; i++)
            DrawBoxLines(s_Boxes[i]);

        // 実際に選ばれる箱は最後に上書きで描く（同じ線の上に重ねて色を勝たせる）
        if (s_HasHit)
        {
            GL.Color(HitBoxColor);
            DrawBoxLines(s_HitBox);
        }

        GL.End();
        GL.PopMatrix();
    }

    static void DrawBoxLines(PlacementJudgeWorldBox box)
    {
        Vector3 halfExtents = box.HalfExtents;
        for (int i = 0; i < 8; i++)
        {
            Vector3 sign = new Vector3(
                (i & 1) == 0 ? -1f : 1f,
                (i & 4) == 0 ? -1f : 1f,
                (i & 2) == 0 ? -1f : 1f);

            s_Corners[i] = box.Center + box.Rotation * Vector3.Scale(halfExtents, sign);
        }

        for (int i = 0; i < s_EdgeIndices.Length; i += 2)
        {
            GL.Vertex(s_Corners[s_EdgeIndices[i]]);
            GL.Vertex(s_Corners[s_EdgeIndices[i + 1]]);
        }
    }

    static bool TryPrepareLineMaterial()
    {
        if (s_LineMaterial != null) return true;
        if (s_LineMaterialFailed) return false;

        Shader shader = Shader.Find("Hidden/Internal-Colored");
        if (shader == null)
        {
            // ビルドに含まれていない場合はここで諦める（Editor では必ず見つかる）
            s_LineMaterialFailed = true;
            Debug.LogWarning("[BuildObjectJudgeBoxOverlay] Hidden/Internal-Colored が見つからないため線を描けません。");
            return false;
        }

        s_LineMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        s_LineMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        s_LineMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        s_LineMaterial.SetInt("_Cull", (int)CullMode.Off);
        s_LineMaterial.SetInt("_ZWrite", 0);
        // 建物の裏側にある箱も見えたほうが原因を追いやすいので、深度テストは常に通す
        s_LineMaterial.SetInt("_ZTest", (int)CompareFunction.Always);
        return true;
    }
}
#endif
