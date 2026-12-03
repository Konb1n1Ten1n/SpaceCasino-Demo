using System;
using Mirror;
using UnityEngine;

namespace SpaceCasino.VisitHouses
{
    // 表示用の住民。NPCBrainや保存個体のレジストリには登録しない。
    public sealed class VisitHouseResident : MonoBehaviour
    {
        public string IndividualId;
        public Vector3 Home;
        public Vector3 Offset = new Vector3(.3f, 0, .4f);
        public float Phase;
        public float FacingYaw;
        public Animator Animator;
        public NpcDataSO Data;
        public int IdleStateHash, WalkStateHash;
        public float IdleDuration = 1, WalkDuration = 1;
        int m_WalkHash;
        bool m_HasWalk;
        void OnEnable()
        {
            m_HasWalk = Data != null && TryGetAnimatorParameter(Data.AnimParamIsWalk, out m_WalkHash);
            if (Animator != null) Animator.speed = 0;
        }
        bool TryGetAnimatorParameter(string name, out int hash)
        {
            hash = UnityEngine.Animator.StringToHash(name ?? string.Empty);
            if (Animator == null) return false;
            foreach (var parameter in Animator.parameters)
                if (parameter.name == name && parameter.type == AnimatorControllerParameterType.Bool) return true;
            return false;
        }
        void LateUpdate()
        {
            double clock = NetworkClient.active ? NetworkTime.time : Time.timeAsDouble;
            float t = (float)((clock + Phase) % 22); if (t < 0) t += 22;
            float amount = t < 7 ? 0 : t < 10 ? Mathf.SmoothStep(0, 1, (t - 7) / 3) :
                t < 17 ? 1 : t < 20 ? 1 - Mathf.SmoothStep(0, 1, (t - 17) / 3) : 0;
            Vector3 point = Home + Offset * amount;
            bool walking = t > 7 && t < 10 || t > 17 && t < 20;
            if (m_HasWalk) Animator.SetBool(m_WalkHash, walking);
            if (Animator != null && IdleStateHash != 0 && WalkStateHash != 0)
            {
                float duration = Mathf.Max(.01f, walking ? WalkDuration : IdleDuration);
                float phase = (float)(((clock + Phase) % duration + duration) % duration / duration);
                Animator.Play(walking ? WalkStateHash : IdleStateHash, 0, phase);
                Animator.Update(0);
            }
            transform.localRotation = Quaternion.Euler(0, CalculateFacingYaw(clock, t), 0);
            transform.localPosition = point;
        }

        float CalculateFacingYaw(double clock, float cycle)
        {
            float idle = FacingYaw + Mathf.Sin((float)(clock + Phase) * .22f) * 12;
            if (Offset.x * Offset.x + Offset.z * Offset.z < .000001f) return idle;
            bool outward = cycle >= 6 && cycle <= 11;
            bool returning = cycle >= 16 && cycle <= 21;
            if (!outward && !returning) return idle;
            float start = outward ? 7 : 17;
            float stop = outward ? 10 : 20;
            float weight = cycle < start ? Mathf.SmoothStep(0, 1, cycle - start + 1) :
                cycle > stop ? 1 - Mathf.SmoothStep(0, 1, cycle - stop) : 1;
            float direction = outward ? 1 : -1;
            float walking = Mathf.Atan2(Offset.x * direction, Offset.z * direction) * Mathf.Rad2Deg;
            return Mathf.LerpAngle(idle, walking, weight);
        }
    }
}
