using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using SpaceCasino.UI;

public partial class RouletteCtrl
{
    CancellationTokenSource m_TutorialRouletteCts;
    bool m_TutorialRouletteCancelled;
    int m_TutorialRouletteEpoch;
    bool m_TutorialBallHeld;
    bool m_TutorialBallWasKinematic;

    void CancelTutorialRoulette()
    {
        if (TutorialCasino.Owns(this))
        {
            m_TutorialRouletteCancelled = true;
            m_TutorialRouletteEpoch++;
            TutorialCasino.Cancel(this);
            m_LocalBetConfirmed = false;
            m_LocalConfirmedBetChips = 0;
            m_BetListUI?.ClearAllBets();
        }
        m_TutorialRouletteCts?.Cancel();
        m_TutorialRouletteCts?.Dispose();
        m_TutorialRouletteCts = null;
        RestoreTutorialBall();
    }

    void RestoreTutorialBall()
    {
        if (!m_TutorialBallHeld) return;
        if (ballRb != null) ballRb.isKinematic = m_TutorialBallWasKinematic;
        m_TutorialBallHeld = false;
    }

    async UniTask<BetArea> SpinTutorialRoulette(CancellationToken destroyToken)
    {
        m_TutorialRouletteCancelled = false;
        m_TutorialRouletteCts = CancellationTokenSource.CreateLinkedTokenSource(destroyToken);
        var token = m_TutorialRouletteCts.Token;
        var pocket = FindPocketBetArea(1);
        if (pocket == null) throw new InvalidOperationException("初回案内の赤ポケットがありません。");
        rb.AddTorque(rb.transform.up * spinForce, ForceMode.Impulse);
        m_BallDetector.StopDetector();
        await UniTask.WaitUntil(() => m_IsBallRolling, cancellationToken: token);
        await UniTask.Delay(TimeSpan.FromSeconds(2), cancellationToken: token);
        Vector3 start = rb.transform.InverseTransformPoint(ballRb.position);
        Vector3 spin = rb.angularVelocity;
        m_TutorialBallWasKinematic = ballRb.isKinematic;
        m_TutorialBallHeld = true;
        ballRb.isKinematic = true;
        float elapsed = 0;
        while (elapsed < 4f)
        {
            await UniTask.Yield(PlayerLoopTiming.FixedUpdate, token);
            elapsed += Time.fixedDeltaTime;
            float t = Mathf.SmoothStep(0, 1, elapsed / 4f);
            Vector3 target = TutorialPocketCenter(pocket);
            float a0 = Mathf.Atan2(start.z, start.x);
            float a1 = Mathf.Atan2(target.z, target.x);
            float angle = a0 + (Mathf.DeltaAngle(a0 * Mathf.Rad2Deg, a1 * Mathf.Rad2Deg) * Mathf.Deg2Rad + Mathf.PI * 4) * t;
            float radius = Mathf.Lerp(new Vector2(start.x, start.z).magnitude, new Vector2(target.x, target.z).magnitude, t);
            ballRb.position = rb.transform.TransformPoint(new Vector3(Mathf.Cos(angle) * radius, Mathf.Lerp(start.y, target.y, t), Mathf.Sin(angle) * radius));
            rb.angularVelocity = spin * (1 - t);
        }
        ballRb.position = rb.transform.TransformPoint(TutorialPocketCenter(pocket));
        return pocket;
    }

    Vector3 TutorialPocketCenter(BetArea pocket)
    {
        Vector3 center = pocket.TryGetComponent<Collider>(out var collider) ? collider.bounds.center : pocket.transform.position;
        return rb.transform.InverseTransformPoint(center + rb.transform.up * 0.01f);
    }
}
