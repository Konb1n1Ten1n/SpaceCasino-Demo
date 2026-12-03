using System;
using UnityEngine;

/// <summary>
/// プレイヤードローンの演出トリガーを疎結合に伝える静的シグナルハブ。
/// 発火側（カジノ卓インタラクト・NPC会話開始・NPC捕獲開始・惑星間ワープ・カメラ移動処理）は
/// 購読者の有無を気にせず呼んでよい。
/// 受け手は PlayerDroneAnimatorCtrl（1人称ビューとローカルのネットワークアバター）と
/// PlayerDroneFirstPersonView（傾き・揺れの演出スケール）。
/// </summary>
public static class PlayerDroneSignals
{
    /// <summary>アームアクション（インタラクト・会話・捕獲開始時）の発火イベント。</summary>
    public static event Action ArmActionRequested;

    /// <summary>スラスター演出のON/OFF切替イベント（惑星間ワープ中など）。</summary>
    public static event Action<bool> ThrusterChanged;

    /// <summary>現在のスラスター状態（後から購読する側の初期同期用）。</summary>
    public static bool IsThrusterActive { get; private set; }

    static float s_MoveIntensity;
    static int s_MoveIntensityFrame = int.MinValue;

    /// <summary>
    /// 直近2フレーム以内に発行されたWASD移動強度（0〜1、スプリント時は1超）。
    /// 発行が途絶えている間（マウス回転のみ・UI操作中・カメラ制御無効時など）は0を返すため、
    /// 発行側は停止時のリセット呼び出しを気にしなくてよい。
    /// </summary>
    public static float CurrentMoveIntensity =>
        Time.frameCount - s_MoveIntensityFrame <= 2 ? s_MoveIntensity : 0f;

    /// <summary>アームアクションを1回発火する。</summary>
    public static void RaiseArmAction()
    {
        ArmActionRequested?.Invoke();
    }

    /// <summary>スラスター状態を切り替える（同値なら何もしない）。</summary>
    public static void SetThruster(bool active)
    {
        if (IsThrusterActive == active) return;
        IsThrusterActive = active;
        ThrusterChanged?.Invoke(active);
    }

    /// <summary>
    /// WASD移動の強度を発行する（カメラ制御の移動処理から毎フレーム呼ぶ）。
    /// マウスによる視点回転では呼ばないこと — 呼ばれない間は自動的に0扱いになる。
    /// </summary>
    public static void SetMoveIntensity(float intensity)
    {
        s_MoveIntensity = intensity;
        s_MoveIntensityFrame = Time.frameCount;
    }
}
