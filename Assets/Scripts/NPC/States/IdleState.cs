using UnityEngine;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// NPC待機ステート。
    /// ランダムな時間その場に立ち止まり、確率で Happy アニメーションを再生する。
    /// 待機時間が満了したら <see cref="WanderState"/> へ遷移する。
    /// </summary>
    public class IdleState : IState
    {
        private readonly NPCBrain _brain;

        private float _idleTimer;
        private float _idleDuration;
        private float _happyCheckTimer;

        public IdleState(NPCBrain brain)
        {
            _brain = brain;
        }

        public void Enter()
        {
            // 待機時間をランダムに決定
            _idleDuration  = Random.Range(_brain.IdleTimeMin, _brain.IdleTimeMax);
            _idleTimer     = 0f;
            _happyCheckTimer = 0f;

            _brain.Movement.StopMove();
            _brain.SetWalkAnimation(false);
        }

        public void Tick()
        {
            _idleTimer      += Time.deltaTime;
            _happyCheckTimer += Time.deltaTime;

            // Happyアニメーションのランダム発火
            if (_happyCheckTimer >= _brain.HappyCheckInterval)
            {
                _happyCheckTimer = 0f;
                if (Random.value <= _brain.HappyChance)
                    _brain.TriggerHappyAnimation();
            }

            // 待機時間満了 → WanderState へ
            if (_idleTimer >= _idleDuration)
                _brain.GoToWander();
        }

        public void FixedTick() { }

        public void Exit() { }
    }
}
