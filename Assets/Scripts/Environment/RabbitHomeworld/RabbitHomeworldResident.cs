using SpaceCasino.NPC;
using UnityEngine;

namespace SpaceCasino.RabbitHomeworld
{
    /// <summary>出現枠と個体を分離する。店員はスタッフ確保の対象にしない。</summary>
    public sealed class RabbitHomeworldResident : MonoBehaviour
    {
        public RabbitHomeworldController World { get; private set; }
        public int AnchorIndex { get; private set; }
        public string IndividualId { get; private set; }
        public RabbitResidentRole Role => AnchorIndex < 3 ? (RabbitResidentRole)AnchorIndex : RabbitResidentRole.Traveler;
        public void Initialize(RabbitHomeworldController world, int index, string individualId)
        { World = world; AnchorIndex = index; IndividualId = individualId; }
        public bool TryBeginRecruitment() => World != null && World.TryReserveRecruitment(this);
        public bool CompleteRecruitment() => World != null && World.CompleteRecruitment(this);
        public void SetSuspended(bool suspended)
        {
            if (TryGetComponent<NPCBrain>(out var brain)) brain.enabled = !suspended;
            if (TryGetComponent<SphericalMovement>(out var movement)) movement.enabled = !suspended;
            foreach (var collider in GetComponentsInChildren<Collider>(true)) collider.enabled = !suspended;
            foreach (var animator in GetComponentsInChildren<Animator>(true)) animator.enabled = !suspended;
        }
    }
}
