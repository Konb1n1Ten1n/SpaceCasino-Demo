using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// TalkState中にNPCの頭をプレイヤー（カメラ）へ向けるAnimation Rigging制御。
    /// MultiAimConstraintの注視ターゲットをカメラ位置へ追従させ、
    /// Rigのweightを0↔1で滑らかにフェードさせる。
    /// NPCルート（NPCBrainと同じGameObject）にアタッチして使用する。
    /// </summary>
    public class NpcLookAtRigController : MonoBehaviour
    {
        [Header("注視リグ設定")]
        [Tooltip("頭のMulti-Aim Constraintを含むRig")]
        [SerializeField] private Rig _lookAtRig;

        [Tooltip("Multi-Aim Constraintのソースに設定した注視ターゲットTransform")]
        [SerializeField] private Transform _lookTarget;

        [Tooltip("Rig weightのフェード速度（1/秒）。会話開始・終了時の首の切り替わりを滑らかにする")]
        [SerializeField] private float _weightFadeSpeed = 3f;

        private NPCBrain _brain;

        private void Awake()
        {
            // 装飾モブなどNPCBrain未設定のプレハブでは注視制御を行わない（エラーではない）
            if (!TryGetComponent(out _brain))
            {
                enabled = false;
                return;
            }

            // 初期状態では注視を無効にしておく
            if (_lookAtRig != null) _lookAtRig.weight = 0f;
        }

        /// <summary>
        /// リグ評価はAnimatorの更新中に行われるため、その前段のUpdateで
        /// ターゲット位置とweightを反映する（LateUpdateだと1フレーム遅れる）。
        /// </summary>
        private void Update()
        {
            if (_lookAtRig == null || _lookTarget == null) return;

            Transform target = _brain.IsTalking ? _brain.TalkLookTarget : _brain.ShopLookTarget;
            bool isLooking = target != null;

            // 会話終了後はターゲットを最後の位置に残したままweightだけフェードアウトする
            if (isLooking)
            {
                _lookTarget.position = target.position;
            }

            float targetWeight = isLooking ? 1f : 0f;
            if (!Mathf.Approximately(_lookAtRig.weight, targetWeight))
            {
                _lookAtRig.weight = Mathf.MoveTowards(
                    _lookAtRig.weight, targetWeight, Time.deltaTime * _weightFadeSpeed);
            }
        }
    }
}
