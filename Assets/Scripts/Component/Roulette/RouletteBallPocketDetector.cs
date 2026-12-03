using System;
using UnityEngine;

/// <summary>
/// ルーレットボールにアタッチし、ポケット（BetArea）への着地を検知する。
/// FixedUpdate + Physics.OverlapSphereNonAlloc で毎フレーム監視するため Rigidbody Sleep 中でも動作する。
/// Bowl の Rigidbody.GetPointVelocity でボールとの相対速度を算出し、
/// Bowl回転の影響を排除した上でポケット収まりを高速・高精度に検知する。
/// バウンス猶予（m_GracePeriod）以内の離脱はタイマーを継続し、誤リセットを防ぐ。
/// 複数台対応のため static / シングルトンは使用しない。
/// RouletteCtrl から Initialize() で初期化し、ラウンドごとに ResetDetector() を呼ぶこと。
/// </summary>
public class RouletteBallPocketDetector : MonoBehaviour
{
    [SerializeField] float m_SettleTime          = 1f;
    [SerializeField] float m_DetectRadius        = 0.05f;
    [SerializeField] float m_GracePeriod         = 0.15f;
    [SerializeField] bool m_RequireContinuousSettle;
    /// <summary>Bowl 相対速度の二乗閾値。小さいほど「より静止に近い状態」を要求する。</summary>
    [SerializeField] float m_RelativeVelThreshold = 0.5f;
    [SerializeField, Min(0.01f), Tooltip("衝突SEが最大音量になる相対速度（m/s）")]
    float m_ImpactMaxRelativeSpeed = 4f;
    [SerializeField, Min(0f), Tooltip("これ未満の相対速度の衝突はSEを鳴らさない（m/s）")]
    float m_ImpactMinRelativeSpeed = 0.5f;

    Rigidbody   m_BallRb;
    Rigidbody   m_BowlRb;
    LayerMask   m_TargetLayer;
    bool        m_Active;
    bool        m_Triggered;

    float       m_ContactTimer;
    float       m_LastHitTime;
    Collider    m_LastHitCollider;

    readonly Collider[] m_OverlapBuffer = new Collider[8];

    /// <summary>検知半径の下限（ボール半径の何倍まで縮めてよいか）。</summary>
    const float DETECT_RADIUS_BALL_RATIO_MIN = 1.2f;

    /// <summary>ポケットに落ち着いたときに発火する。引数は着地した BetArea（取得できない場合は null）。</summary>
    public event Action<BetArea> OnPocketSettled;

    /// <summary>
    /// 衝突SEを鳴らしてよいかの判定。null なら常に鳴らす。
    /// ⚠️ マルチプレイのネットワーク卓では、ホストが離席していてもこの卓の物理は動き続ける。
    ///    そのため「鳴らしてよいか」は検知器では判断できず、RouletteCtrl から渡してもらう。
    /// </summary>
    public Func<bool> ImpactSePredicate { get; set; }

    /// <summary>
    /// 縮小した卓へ相似則で縮めたしきい値を適用する（CasinoTablePhysicsTuner から呼ぶ）。
    /// ⚠️ 検知半径は長さの次元なので s 倍、相対速度の二乗しきい値は速度²の次元なので s² 倍する。
    /// ⚠️ 検知半径を縮めないと、縮小した卓では検知球に隣のポケットまで入る。
    ///    OverlapSphere は返す順序を保証しないので、どのポケットを見ているかがフレームごとに
    ///    入れ替わり、そのたびに収束タイマーが 0 に戻って結果がなかなか出なくなる
    ///    （惑星卓の実測: 検知球にポケットが最大4個・1スピンあたり22〜35回のリセット）。
    /// ⚠️ 収束待ち時間（m_SettleTime）と猶予（m_GracePeriod）は時間の次元なので相似則で不変。
    ///    ここでは触らない。
    /// 既定では衝突SEのしきい値を維持する。scaleImpactAudio を指定した卓では、球の速度と同じ比率で変える。
    /// </summary>
    public void ApplySimilarityScale(float scale, bool scaleImpactAudio = false)
    {
        if (scale <= 0f) return;

        m_DetectRadius *= scale;
        m_RelativeVelThreshold *= scale * scale;
        if (scaleImpactAudio)
        {
            m_ImpactMinRelativeSpeed *= scale;
            m_ImpactMaxRelativeSpeed *= scale;
        }

        // ⚠️ 検知半径がボール半径を下回ると、ボールがポケットに載っていても OverlapSphere が
        //    一度もヒットせず、着地が永久に確定しない。そうなると毎スピンが時間切れに落ち、
        //    当選番号が物理ではなく強制確定のフォールバックで決まる（＝配当に直結する）。
        //    縮尺は手入力の m_PhysicsScale 由来で、卓の実寸と食い違い得る（PlayCard は2倍ずれている）。
        //    「手触りがずれる」ことは許容しても「検知できない」ことは許容しない。
        if (!TryGetComponent(out SphereCollider ballCollider)) return;

        Vector3 lossy = transform.lossyScale;
        float ballRadius = ballCollider.radius *
            Mathf.Max(Mathf.Abs(lossy.x), Mathf.Max(Mathf.Abs(lossy.y), Mathf.Abs(lossy.z)));
        float floor = ballRadius * DETECT_RADIUS_BALL_RATIO_MIN;
        if (m_DetectRadius >= floor) return;

        Debug.LogWarning(
            $"[RouletteBallPocketDetector] 縮尺 {scale:0.####} で検知半径が {m_DetectRadius:0.#####}m まで縮み、" +
            $"ボール半径 {ballRadius:0.#####}m を下回るため {floor:0.#####}m へ引き上げます。" +
            $"卓の実寸と CasinoTablePhysicsTuner.m_PhysicsScale がずれている可能性があります。", this);
        m_DetectRadius = floor;
    }

    /// <summary>RouletteCtrl から一度だけ呼び出す。</summary>
    public void Initialize(Rigidbody ballRb, Rigidbody bowlRb, LayerMask targetLayer)
    {
        m_BallRb      = ballRb;
        m_BowlRb      = bowlRb;
        m_TargetLayer = targetLayer;
    }

    /// <summary>各ラウンド開始前に RouletteCtrl から呼び出してタイマーと監視フラグをリセットする。</summary>
    public void ResetDetector()
    {
        m_ContactTimer    = 0f;
        m_LastHitTime     = -1f;
        m_LastHitCollider = null;
        m_Triggered       = false;
        m_Active          = true;
    }

    /// <summary>監視を停止する（ラウンド終了後に RouletteCtrl から呼ぶ）。</summary>
    public void StopDetector()
    {
        m_Active = false;
    }

    /// <summary>
    /// ボールがフレット/ポケット/リムへ衝突した瞬間に単発SEを鳴らす。
    /// ラウンド監視中（m_Active）のみ有効。強度は相対速度を0〜1に正規化して渡す。
    /// </summary>
    void OnCollisionEnter(Collision collision)
    {
        if (!m_Active)
            return;

        if (ImpactSePredicate != null && !ImpactSePredicate())
            return;

        float relativeSpeed = collision.relativeVelocity.magnitude;
        if (relativeSpeed < m_ImpactMinRelativeSpeed)
            return;

        float normalizedIntensity = Mathf.Clamp01(relativeSpeed / m_ImpactMaxRelativeSpeed);
        AudioManager.Instance?.PlayRouletteBallImpactSE(normalizedIntensity);
    }

    void FixedUpdate()
    {
        if (!m_Active || m_Triggered) return;

        int hitCount = Physics.OverlapSphereNonAlloc(
            transform.position, m_DetectRadius, m_OverlapBuffer, m_TargetLayer);

        if (hitCount > 0)
        {
            // ⚠️ m_OverlapBuffer[0] を採らないこと。Physics.OverlapSphereNonAlloc は返す順序を
            //    保証せず、検知球に複数のポケットが入っていると、同じ場所に静止していても
            //    どれが先頭に来るかがフレームごとに入れ替わる。入れ替わるたびに下の
            //    「ポケットが切り替わったらタイマーをリセット」が効いて収束タイマーが 0 に戻り、
            //    ボールはとっくに収まっているのに結果が出ない（実測で 1.9〜15.8 秒の待ち）。
            //    幾何的に最も近いものを選べば、静止している限り選択は安定する。
            Collider hit = m_OverlapBuffer[0];
            if (hitCount > 1)
            {
                Vector3 ballPos = transform.position;
                float nearestSqr = (hit.bounds.center - ballPos).sqrMagnitude;
                for (int i = 1; i < hitCount; i++)
                {
                    float sqr = (m_OverlapBuffer[i].bounds.center - ballPos).sqrMagnitude;
                    if (sqr >= nearestSqr) continue;

                    nearestSqr = sqr;
                    hit = m_OverlapBuffer[i];
                }
            }

            // Bowl 相対速度チェック：Bowl 回転による線速度を差し引く
            Vector3 bowlPointVel = m_BowlRb.GetPointVelocity(m_BallRb.position);
            float relSqr = (m_BallRb.linearVelocity - bowlPointVel).sqrMagnitude;
            bool settled = relSqr < m_RelativeVelThreshold;

            // ポケットが切り替わったらタイマーをリセット
            if (m_LastHitCollider != null && m_LastHitCollider != hit)
                m_ContactTimer = 0f;

            m_LastHitCollider = hit;
            m_LastHitTime     = Time.fixedTime;

            // 接触中かつ相対速度が閾値以下のフレームのみタイマーを進める
            if (settled)
                m_ContactTimer += Time.fixedDeltaTime;
            else if (m_RequireContinuousSettle)
                m_ContactTimer = 0f;

            if (m_ContactTimer >= m_SettleTime)
            {
                m_Triggered = true;
                m_Active    = false;
                hit.TryGetComponent<BetArea>(out var area);
                OnPocketSettled?.Invoke(area);
            }
        }
        else
        {
            // 猶予時間を超えた離脱のみタイマーをリセット
            if (m_LastHitTime >= 0f && Time.fixedTime - m_LastHitTime > m_GracePeriod)
            {
                m_ContactTimer    = 0f;
                m_LastHitCollider = null;
                m_LastHitTime     = -1f;
            }
        }
    }
}
