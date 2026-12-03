using SpaceCasino.NPC;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>生成元のNPCデータを実体へ紐付ける軽量タグ。</summary>
    public class RemoteNpcSourceTag : MonoBehaviour
    {
        public NpcDataSO SourceData;
    }

    /// <summary>ゲスト側でホストのNPCポーズを補間表示するパペット。</summary>
    public class RemoteNpcPuppet : MonoBehaviour
    {
        const float InterpolationTime = 0.15f;

        NpcDataSO m_NpcData;
        Animator m_Animator;
        int m_WalkParameterHash = -1;
        Vector3 m_FromPosition;
        Quaternion m_FromRotation;
        Vector3 m_ToPosition;
        Quaternion m_ToRotation;
        float m_InterpolationElapsed;
        bool m_IsWalking;
        RabbitHopLocomotion m_RabbitHop;
        float m_RabbitPositionElapsed;
        bool m_RabbitMoving;

        public void Initialize(NpcDataSO npcData)
        {
            m_NpcData = npcData;
            m_Animator = GetComponentInChildren<Animator>();
            if (m_Animator != null && npcData != null && !string.IsNullOrEmpty(npcData.AnimParamIsWalk))
            {
                foreach (AnimatorControllerParameter parameter in m_Animator.parameters)
                {
                    if (parameter.type == AnimatorControllerParameterType.Bool && parameter.name == npcData.AnimParamIsWalk)
                    {
                        m_WalkParameterHash = Animator.StringToHash(parameter.name);
                        break;
                    }
                }
            }

            m_RabbitHop = null;
            m_RabbitPositionElapsed = 0f;
            m_RabbitMoving = false;
            if (TryGetComponent<RabbitHopLocomotion>(out var hop) && hop.ConfigureRemote(npcData)) m_RabbitHop = hop;
            m_FromPosition = m_ToPosition = transform.position;
            m_FromRotation = m_ToRotation = transform.rotation;
        }

        /// <summary>ホストから受信した最新ポーズを補間対象へ設定する。</summary>
        public void PushPose(Vector3 position, Quaternion rotation, bool isWalking)
        {
            // 同じ到達位置の受信で、うさぎの補間の終点を先延ばしにしない。
            if (m_RabbitHop == null || (position - m_ToPosition).sqrMagnitude > .00000001f)
            {
                m_FromPosition = transform.position;
                m_ToPosition = position;
                m_RabbitPositionElapsed = 0f;
            }
            m_FromRotation = transform.rotation;
            m_ToRotation = rotation;
            m_InterpolationElapsed = 0f;

            if (m_IsWalking == isWalking) return;
            m_IsWalking = isWalking;
            if (m_Animator != null && m_WalkParameterHash != -1)
                m_Animator.SetBool(m_WalkParameterHash, isWalking);
        }

        // 受信ポーズ間の表示補間のため、規約の例外として使用する。
        void Update()
        {
            m_InterpolationElapsed += Time.deltaTime;
            float t = Mathf.Clamp01(m_InterpolationElapsed / InterpolationTime);
            float positionT = t;
            Vector3 previous = transform.position;
            if (m_RabbitHop != null)
            {
                m_RabbitPositionElapsed += Time.deltaTime;
                positionT = Mathf.Clamp01(m_RabbitPositionElapsed / InterpolationTime);
            }
            transform.SetPositionAndRotation(
                Vector3.LerpUnclamped(m_FromPosition, m_ToPosition, positionT),
                Quaternion.SlerpUnclamped(m_FromRotation, m_ToRotation, t));
            m_RabbitMoving = (transform.position - previous).sqrMagnitude > .00000001f;
        }

        void LateUpdate()
        {
            if (m_RabbitHop != null) m_RabbitHop.ApplyRemoteMotion(m_IsWalking, m_RabbitMoving, Time.deltaTime);
        }
    }
}
