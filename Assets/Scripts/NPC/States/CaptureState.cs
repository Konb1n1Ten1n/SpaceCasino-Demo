using UnityEngine;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// NPC捕獲ステート。
    /// Enter 時に SphericalMovement・Rigidbody を停止し、
    /// NPCCaptureEffect に演出を委譲する。
    /// 演出完了後は NpcDataRegistry に捕獲を記録して GameObject を破棄する。
    /// </summary>
    public class CaptureState : IState
    {
        private readonly NPCBrain _brain;

        public CaptureState(NPCBrain brain)
        {
            _brain = brain;
        }

        public void Enter()
        {
            // 移動停止
            _brain.Movement.StopMove();
            _brain.Movement.enabled = false;

            // Rigidbody を Kinematic に切り替え（物理との競合防止）
            if (_brain.TryGetComponent<Rigidbody>(out var rb))
            {
                // 故郷の住民は停止済みなので、Kinematicには速度を書き込まない。
                if (!rb.isKinematic)
                {
                    rb.linearVelocity  = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic     = true;
            }

            // 捕獲アニメーション発火
            _brain.TriggerCaptureAnimation();

            // 演出コンポーネントに処理を委譲
            if (_brain.TryGetComponent<NPCCaptureEffect>(out var effect))
            {
                string npcId = _brain.RuntimeData?.NpcId;
                effect.PlayCaptureEffect(npcId, OnCaptureEffectComplete);
            }
            else
            {
                // NPCCaptureEffect がない場合はすぐに完了処理
                OnCaptureEffectComplete(_brain.RuntimeData?.NpcId);
            }
        }

        public void Tick() { }
        public void FixedTick() { }
        public void Exit() => _brain.CompleteStoryCapture();

        private void OnCaptureEffectComplete(string npcId)
        {
            try
            {
                FinishCapture(npcId);
            }
            finally
            {
                _brain.CompleteStoryCapture();
            }
        }

        private void FinishCapture(string npcId)
        {
            // 捕獲をレジストリに記録（個体値確定・疲労フラグON・セーブ発火）
            if (_brain.TryGetComponent<SpaceCasino.RabbitHomeworld.RabbitHomeworldResident>(out var resident))
            {
                if (!resident.CompleteRecruitment()) { resident.World?.AbortRecruitment(resident); return; }
            }
            else if (!string.IsNullOrEmpty(npcId) && NpcDataRegistry.Instance != null)
                NpcDataRegistry.Instance.RegisterCapture(npcId, _brain.NpcDataSO, _brain.CrimeTextData);

            // 物語の吹き出し（捕獲）。捕獲だけはクールダウンを無視して必ず出す。
            // ⚠️ ここは UI を知らない層なので、static の受け口だけを叩くこと。
            //    UIcanvasCtrl を FindAnyObjectByType で探しに行ってはいけない。
            SpaceCasino.Story.StoryDirector.Notify(SpaceCasino.Story.StoryTriggerId.NpcCaptured);

            Object.Destroy(_brain.gameObject);
        }
    }
}
