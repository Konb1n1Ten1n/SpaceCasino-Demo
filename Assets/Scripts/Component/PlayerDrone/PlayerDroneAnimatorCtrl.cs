using UnityEngine;

/// <summary>
/// プレイヤードローンの Animator パラメータ駆動。
/// ・MoveSpeed(Float): PlayerDroneSignals の移動強度（WASD入力由来）から算出（Hover↔Move の遷移条件）。
///   カメラのマウス回転では強度が発行されないため、視点操作だけでは Hover のまま維持される。
/// ・ArmAction(Trigger) / Thruster(Bool): PlayerDroneSignals の購読で反映
/// 1人称ビューのモデルと、ローカルプレイヤーのネットワークアバターの両方で使う。
/// リモートアバターでは NetworkAnimator が同期してくるため enabled=false にされる想定。
/// </summary>
[RequireComponent(typeof(Animator))]
public class PlayerDroneAnimatorCtrl : MonoBehaviour
{
    [Header("移動速度")]
    [Tooltip("MoveSpeed の平滑化係数（大きいほど追従が速い）")]
    [SerializeField] float m_SpeedSmoothing = 8f;

    [Tooltip("移動強度（0〜1）を Animator の MoveSpeed へ変換する倍率。" +
             "Baseレイヤーの Hover↔Move ブレンドツリー（0〜1）に合わせて通常は1のまま")]
    [SerializeField] float m_IntensityToMoveSpeed = 1f;

    // Animator パラメータ（AnimatorController 側との契約。名前を変更しないこと）
    static readonly int MoveSpeedHash = Animator.StringToHash("MoveSpeed");
    static readonly int ArmActionHash = Animator.StringToHash("ArmAction");
    static readonly int ThrusterHash  = Animator.StringToHash("Thruster");

    Animator m_Animator;
    float m_SmoothedSpeed;

    void Awake()
    {
        TryGetComponent(out m_Animator);
    }

    void OnEnable()
    {
        PlayerDroneSignals.ArmActionRequested += OnArmActionRequested;
        PlayerDroneSignals.ThrusterChanged += OnThrusterChanged;

        // 途中から有効化された場合に現在のスラスター状態を初期同期する
        ApplyThruster(PlayerDroneSignals.IsThrusterActive);

        m_SmoothedSpeed = 0f;
    }

    void OnDisable()
    {
        PlayerDroneSignals.ArmActionRequested -= OnArmActionRequested;
        PlayerDroneSignals.ThrusterChanged -= OnThrusterChanged;
    }

    // 移動強度はカメラ制御の LateUpdate で発行されるため、同じ LateUpdate 段で読む
    // （実行順は不問 — 最大1フレームの遅れは平滑化に吸収される）
    void LateUpdate()
    {
        if (m_Animator == null) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        float target = PlayerDroneSignals.CurrentMoveIntensity * m_IntensityToMoveSpeed;
        m_SmoothedSpeed = Mathf.Lerp(m_SmoothedSpeed, target, dt * m_SpeedSmoothing);
        m_Animator.SetFloat(MoveSpeedHash, m_SmoothedSpeed);
    }

    void OnArmActionRequested()
    {
        if (m_Animator == null) return;
        m_Animator.SetTrigger(ArmActionHash);
    }

    void OnThrusterChanged(bool active)
    {
        ApplyThruster(active);
    }

    void ApplyThruster(bool active)
    {
        if (m_Animator == null) return;
        m_Animator.SetBool(ThrusterHash, active);
    }
}
