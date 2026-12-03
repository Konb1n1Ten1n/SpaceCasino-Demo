using UnityEngine;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// NPC の会話ステート。
    /// 移動・ランダムアニメーションを停止し、プレイヤー方向へ体を横向きに回転させる。
    /// 頭の注視は NpcLookAtRigController（Animation Rigging）が担当する。
    /// </summary>
    public class TalkState : IState
    {
        private readonly NPCBrain _brain;

        private Transform _lookTarget;

        private const float BodyRotateSpeed = 5f;

        public Transform LookTarget => _lookTarget;

        public TalkState(NPCBrain brain)
        {
            _brain = brain;
        }

        public void SetTarget(Transform target)
        {
            _lookTarget = target;
        }

        // ── IState ──────────────────────────────────────

        public void Enter()
        {
            _brain.Movement.StopMove();
            // 会話中に水場判定でNPCが歩き去らないようにする
            _brain.Movement.SetWaterEscapeSuspended(true);
            _brain.Movement.SetFacingTarget(_lookTarget, BodyRotateSpeed);
            _brain.SetWalkAnimation(false);
        }

        public void Tick() { }

        public void FixedTick() { }

        public void Exit()
        {
            _brain.Movement.ClearFacingTarget();
            _brain.Movement.SetWaterEscapeSuspended(false);
        }
    }
}
