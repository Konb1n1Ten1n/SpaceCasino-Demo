using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 足元に落とす疑似接地影（丸影）デカールを、地面との距離に合わせて追従させます。
///
/// NPC のルート（＝足元が原点になっている GameObject）に付け、子の <see cref="DecalProjector"/> を
/// 参照させて使います。毎フレームではなく <see cref="m_UpdateIntervalFrames"/> フレームおきに
/// 真下へレイを撃ち、その結果で次の3つを更新します。
///
/// ・投影ボックスの位置（<see cref="DecalProjector.pivot"/> の z）を地面に合わせる
///   （上端だけは接地面のすぐ上で止める。理由は <see cref="Apply"/> のコメント）
/// ・浮いているほど丸影を小さくする（<see cref="DecalProjector.size"/>）
/// ・浮いているほど丸影を薄くする（<see cref="DecalProjector.fadeFactor"/>）
///
/// ⚠️ プロジェクターは <see cref="DecalScaleMode.ScaleInvariant"/> なので、投影ボックスの寸法と
/// pivot は Transform の縮尺を一切受け取らずワールド単位で解釈されます。NPC は卓に着席するときに
/// <see cref="CasinoNpcScale"/> で lossyScale を変えられるため、ここで自前に lossyScale を掛けて
/// 大きさを合わせています。この掛け算を外すと、縮小された NPC の丸影だけが原寸のまま残ります。
/// </summary>
[DisallowMultipleComponent]
public sealed class GroundShadowDecalCtrl : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("丸影のデカールプロジェクター。未設定なら子から自動で探します")]
    [SerializeField] DecalProjector m_Projector;

    [Header("接地判定")]
    [Tooltip("地面とみなすレイヤー。NPC 自身のレイヤー(18)は必ず外すこと。" +
             "ただし装飾モブとリモートNPCは Default(0) へ移されるため、レイヤーだけでは他人のNPCを弾けない。" +
             "他の丸影持ちを地面と誤認しないよう、実行時にも所有者を照合している")]
    [SerializeField] LayerMask m_GroundLayers = (1 << 0) | (1 << 7) | (1 << 16) | (1 << 22);

    [Tooltip("足元がルートからどれだけ上にあるか（ルートのローカル単位）。ルートの原点が足元なら 0。" +
             "リグによってはモデルがルートより大きく下にぶら下がっているので、その場合は負の値になります")]
    [SerializeField] float m_FootHeight;

    [Tooltip("足元からどれだけ上でレイを撃ち始めるか。足元より上から撃たないと地面をすり抜けます（ルートのローカル単位）")]
    [Min(0.01f)]
    [SerializeField] float m_RayStartHeight = 2f;

    [Tooltip("この高さまで浮いたら丸影を消します（ルートのローカル単位）")]
    [Min(0.01f)]
    [SerializeField] float m_MaxHeight = 3f;

    [Tooltip("レイを撃つフレーム間隔。NPC の数だけ走るので 1 にしない")]
    [Min(1)]
    [SerializeField] int m_UpdateIntervalFrames = 4;

    [Header("丸影")]
    [Tooltip("接地しているときの丸影の大きさ。ルートのローカル単位で、実際の大きさには lossyScale が掛かります")]
    [SerializeField] Vector2 m_BaseSize = new Vector2(1f, 1f);

    [Tooltip("接地しているときの濃さ。DecalProjector の fadeFactor に入ります")]
    [Range(0f, 1f)]
    [SerializeField] float m_BaseFade = 0.6f;

    [Tooltip("最大高さまで浮いたときの大きさの倍率")]
    [Range(0.05f, 1f)]
    [SerializeField] float m_MinSizeRatio = 0.35f;

    [Tooltip("投影ボックスの厚み（ルートのローカル単位）。上端は接地面のすぐ上で止めるので、ほぼ全部が地面より下に伸びます。" +
             "斜面では丸影の縁が箱から出ると欠けるので、丸影の幅 × tan(想定する最大斜度) の2倍以上にすること。" +
             "経路探索は 50° まで通すので、幅と同じくらいの厚みが要ります")]
    [Min(0.01f)]
    [SerializeField] float m_BoxDepth = 3f;

    [Tooltip("接地面より上に残す余裕（ルートのローカル単位）。斜面のぶんは接地点の法線から自動で足されるので、" +
             "ここは地面の細かい凹凸を拾うためのぶんだけでよい。大きくすると丸影が周りの物の上面へ回り込みます")]
    [Min(0f)]
    [SerializeField] float m_GroundClearance = 0.15f;

    /// <summary>lossyScale がこれ未満なら 1 とみなす（0 除算よけ）。</summary>
    const float MinScale = 1e-4f;

    /// <summary>
    /// 投影ボックスの上端を開けるときに見込む斜度の上限（度）。
    /// 壁のような面に当たったときに tan が発散して、上端の制限そのものが無意味になるのを防ぎます。
    /// </summary>
    const float MaxHeadroomSlopeDegrees = 55f;

    /// <summary>プロジェクターへ書き戻すかどうかの判定に使う許容差（メートル）。</summary>
    const float SizeEpsilon = 0.01f;

    /// <summary>濃さを書き戻すかどうかの判定に使う許容差。</summary>
    const float FadeEpsilon = 0.005f;

    /// <summary>接地レイの結果を受けるバッファの大きさ。</summary>
    const int HitBufferSize = 16;

    /// <summary>
    /// 接地レイの結果バッファ。NPC のコライダーを除いて一番近いものを選ぶ必要があるので、
    /// 単発の <see cref="Physics.Raycast"/> ではなく NonAlloc 版を使います。
    /// NPC のルートコライダーが Default レイヤーに置かれている個体がいて（pfb_mdl_aliens・
    /// pfb_mdl_Pairuca のルート、CasinoPlanetMobSpawner の装飾モブ、NpcNetworkSync のリモートNPC）、
    /// 地面と同じレイヤーなのでレイヤーマスクだけでは弾けません。
    /// </summary>
    static readonly RaycastHit[] s_HitBuffer = new RaycastHit[HitBufferSize];

    /// <summary>
    /// 丸影を持つオブジェクトのルート一覧。自分だけでなく「他のNPC」も地面から除外するために使います。
    /// 装飾モブとリモートNPCは Default レイヤーへ移されるので、これが無いと重なった相手の
    /// カプセルの上に丸影が乗ります。
    /// </summary>
    static readonly HashSet<Transform> s_ShadowOwners = new HashSet<Transform>();

    CancellationTokenSource m_Cts;

    void Reset()
    {
        m_Projector = GetComponentInChildren<DecalProjector>(true);
        CaptureAuthoredValues();
        CaptureFootHeight();
    }

#if UNITY_EDITOR
    /// <summary>
    /// コライダーの底面からおおよその足元の高さを取り込みます。
    /// バウンズは軸並行なので、回転していない状態（＝プレハブ編集中）でのみ正確です。
    /// シーン上の傾いたインスタンスで実行すると、AABB が膨らんだぶんだけ足元が下にずれます。
    /// </summary>
    [ContextMenu("足元の高さをコライダーから再計測")]
    void CaptureFootHeightFromColliders()
    {
        UnityEditor.Undo.RecordObject(this, "足元の高さを再計測");
        CaptureFootHeight();
        UnityEditor.EditorUtility.SetDirty(this);
    }
#endif

    /// <summary>
    /// コライダーの底面からおおよその足元の高さを取り込みます。
    /// </summary>
    void CaptureFootHeight()
    {
        float scale = GetRootScale();
        float lowest = float.MaxValue;

        foreach (var collider in GetComponentsInChildren<Collider>(true))
        {
            // 無効なコライダーは bounds がゼロになり、足元をとんでもない位置へ引きずり落とす
            if (collider.isTrigger || !collider.enabled) continue;
            lowest = Mathf.Min(lowest, Vector3.Dot(collider.bounds.min - transform.position, transform.up));
        }

        if (lowest < float.MaxValue)
            m_FootHeight = lowest / scale;
    }

    /// <summary>
    /// プレハブに入っている丸影の寸法・厚み・濃さを初期値として取り込みます。
    /// 寸法はワールド単位で作られているので、ルートのローカル単位へ割り戻します。
    ///
    /// ⚠️ プレハブ側の <see cref="DecalProjector"/> には「接地しているときの値」を焼いてあります。
    /// ここで取り込む値と実行時に書き戻す値が一致するようにしてあるので、Inspector の Reset を
    /// 押しても丸影の大きさは変わりません。プレハブ側の値だけを書き換えると両者がずれるので、
    /// 大きさを変えるときは m_BaseSize と DecalProjector.Size の両方を合わせてください。
    /// </summary>
    void CaptureAuthoredValues()
    {
        if (m_Projector == null) return;

        float scale = GetRootScale();
        m_BaseSize = new Vector2(m_Projector.size.x / scale, m_Projector.size.y / scale);
        m_BoxDepth = m_Projector.size.z / scale;
        m_BaseFade = m_Projector.fadeFactor;
    }

    void OnEnable()
    {
        if (m_Projector == null)
            m_Projector = GetComponentInChildren<DecalProjector>(true);

        if (m_Projector == null)
        {
            Debug.LogWarning($"[GroundShadowDecalCtrl] DecalProjector が見つからないため丸影を停止します: {name}", this);
            enabled = false;
            return;
        }

        s_ShadowOwners.Add(transform);

        // ⚠️ ここで Apply() を呼んではいけない。卓の NPC は Instantiate → CasinoNpcScale.Apply →
        // 位置決めの順で作られるので、OnEnable の時点では縮尺も座標もまだ確定していない。
        // プレハブには接地時の値を焼いてあるので、最初の tick までそのまま出しておけばよい。
        m_Cts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        RunLoopAsync(m_Cts.Token).Forget();
    }

    void OnDisable()
    {
        s_ShadowOwners.Remove(transform);

        m_Cts?.Cancel();
        m_Cts?.Dispose();
        m_Cts = null;
    }

    async UniTaskVoid RunLoopAsync(CancellationToken token)
    {
        try
        {
            // 全 NPC が同じフレームに固まらないよう位相をずらす。
            // マルチで乱数列がクライアント間でずれないよう、UnityEngine.Random は使わない
            int interval = Mathf.Max(1, m_UpdateIntervalFrames);
            int stagger = (GetInstanceID() & int.MaxValue) % interval;

            // 必ず1フレーム待ってから最初の Apply に入る。0フレームだと .Forget() が最初の await まで
            // 同期実行されるため、OnEnable の中で Apply が走り、縮尺も座標も未確定のまま焼いてしまう
            await UniTask.DelayFrame(stagger + 1, cancellationToken: token);

            while (!token.IsCancellationRequested)
            {
                try
                {
                    Apply();
                }
                catch (Exception e)
                {
                    // 1回の失敗でループごと死ぬと、その個体の丸影が永久に固まる
                    Debug.LogException(e, this);
                }

                await UniTask.DelayFrame(interval, cancellationToken: token);
            }
        }
        catch (OperationCanceledException)
        {
            // 無効化・破棄時の正常終了
        }
    }

    /// <summary>
    /// 真下へレイを撃ち、地面までの距離に合わせて投影ボックス・大きさ・濃さを更新します。
    /// </summary>
    void Apply()
    {
        if (m_Projector == null) return;

        float scale = GetRootScale();
        Vector3 up = transform.up;
        float rayStart = m_RayStartHeight * scale;
        float maxHeight = Mathf.Max(MinScale, m_MaxHeight * scale);
        float depth = Mathf.Max(MinScale, m_BoxDepth * scale);

        // 足元より上から撃つ。ルートの原点が地面に埋まっていても拾えるようにするため
        Vector3 origin = transform.position + up * (m_FootHeight * scale + rayStart);
        float rayLength = rayStart + maxHeight;

        if (!TryFindGround(origin, -up, rayLength, out RaycastHit hit))
        {
            SetProjectorEnabled(false);
            return;
        }

        // 足元から地面までの高さ。わずかに沈んでいることがあるので負にはしない
        float height = Mathf.Max(0f, hit.distance - rayStart);
        float t = Mathf.Clamp01(height / maxHeight);

        // 完全に透明な丸影を描き続けても無駄なので、消える高さまで来たら登録ごと外す
        if (t >= 1f)
        {
            SetProjectorEnabled(false);
            return;
        }

        float sizeRatio = Mathf.Lerp(1f, m_MinSizeRatio, t);
        float fade = Mathf.Lerp(m_BaseFade, 0f, t);

        Transform projectorTransform = m_Projector.transform;

        // pivot.z は投影方向に沿ったワールド距離。プロジェクターが地面より下にある場合は負になる
        float depthToGround = Vector3.Dot(hit.point - projectorTransform.position, projectorTransform.forward);

        Vector3 newSize = new Vector3(
            m_BaseSize.x * scale * sizeRatio,
            m_BaseSize.y * scale * sizeRatio,
            depth);

        // ⚠️ pivot.z を接地面そのものに置くと、投影ボックスが接地面を中心に上下 depth/2 ずつ伸びる。
        //    depth は「斜面でも丸影の縁が欠けない厚み」なので地面の 0.79m 上まで箱が張り出し、
        //    その範囲に入った物の上面（ステージの天板・その上に置いたアンプ・低い棚）に丸影が焼き付く。
        //    実測(Play Mode の同一フレーム A/B・NPC の隣にステージ＋アンプ): 17,798px・平均輝度差 19.4/255。
        //    厚みは地面側に残したいので、箱の上端だけを接地面のすぐ上までに抑える。
        //    斜面では丸影の縁が接地点より上に来る（半幅 x tan(斜度)）ので、そのぶんは接地点の法線から
        //    毎回足す。46.9°の斜面で丸影が1pxも欠けないことを実測済み。
        //    厚みが足りず余裕を確保しきれないとき（境目の斜度は半幅と厚みの比で決まる。`pfb_mdl_Snagon` の
        //    値なら約 50°）は Mathf.Max が 0 を返し、
        //    箱は接地面を中心にした従来の配置へ落ちる。丸影が消えるより欠ける方がましなので、
        //    そこは「地面を覆う」を優先する。上端が従来より上がることはないので、この経路でも退行はしない。
        float halfWidth = Mathf.Max(newSize.x, newSize.y) * 0.5f;
        float slopeDegrees = Mathf.Min(Vector3.Angle(hit.normal, -projectorTransform.forward), MaxHeadroomSlopeDegrees);
        float headroom = halfWidth * Mathf.Tan(slopeDegrees * Mathf.Deg2Rad) + m_GroundClearance * scale;

        Vector3 currentPivot = m_Projector.pivot;
        Vector3 newPivot = new Vector3(
            currentPivot.x,
            currentPivot.y,
            depthToGround + Mathf.Max(0f, depth * 0.5f - headroom));

        // setter は毎回 OnValidate を走らせてデカールの登録内容を作り直すので、変化したときだけ書く
        if (!ApproximatelyEqual(m_Projector.size, newSize))
            m_Projector.size = newSize;

        if (!ApproximatelyEqual(currentPivot, newPivot))
            m_Projector.pivot = newPivot;

        if (Mathf.Abs(m_Projector.fadeFactor - fade) > FadeEpsilon)
            m_Projector.fadeFactor = fade;

        SetProjectorEnabled(true);
    }

    /// <summary>
    /// 丸影を持つオブジェクト（自分と他のNPC）のコライダーを除いて、一番近い地面のヒットを返します。
    /// </summary>
    bool TryFindGround(Vector3 origin, Vector3 direction, float distance, out RaycastHit ground)
    {
        ground = default;

        int count = Physics.RaycastNonAlloc(origin, direction, s_HitBuffer, distance, m_GroundLayers, QueryTriggerInteraction.Ignore);
        bool found = false;
        float nearest = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            var hit = s_HitBuffer[i];
            if (hit.collider == null) continue;
            if (hit.distance >= nearest) continue;
            if (BelongsToShadowOwner(hit.collider.transform)) continue;

            nearest = hit.distance;
            ground = hit;
            found = true;
        }

        return found;
    }

    /// <summary>
    /// 当たった相手が丸影を持つオブジェクト（＝NPC）の一部かどうかを返します。
    /// </summary>
    static bool BelongsToShadowOwner(Transform hitTransform)
    {
        for (Transform current = hitTransform; current != null; current = current.parent)
        {
            if (s_ShadowOwners.Contains(current)) return true;
        }

        return false;
    }

    void SetProjectorEnabled(bool value)
    {
        if (m_Projector.enabled != value)
            m_Projector.enabled = value;
    }

    /// <summary>
    /// ルートの実効スケール。NPC は均一スケールで運用しているので y 軸だけを見ます。
    /// </summary>
    float GetRootScale()
    {
        float scale = Mathf.Abs(transform.lossyScale.y);
        return scale < MinScale ? 1f : scale;
    }

    static bool ApproximatelyEqual(Vector3 a, Vector3 b)
    {
        return Mathf.Abs(a.x - b.x) <= SizeEpsilon
            && Mathf.Abs(a.y - b.y) <= SizeEpsilon
            && Mathf.Abs(a.z - b.z) <= SizeEpsilon;
    }
}
