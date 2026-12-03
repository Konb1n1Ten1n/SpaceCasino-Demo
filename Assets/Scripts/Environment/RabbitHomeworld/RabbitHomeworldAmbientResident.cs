using System;
using SpaceCasino.NPC;
using TextImport;
using UnityEngine;
using SpaceCasino.PlanetEnvironment.HomePlanet;

namespace SpaceCasino.RabbitHomeworld
{
    // 一般住民は勧誘枠・保存個体・ネットワーク個体へ登録しない。
    public sealed class RabbitHomeworldAmbientResident : MonoBehaviour
    {
        NPCBrain m_Brain;
        Rigidbody m_Body;
        Collider[] m_Colliders;
        bool[] m_ColliderEnabled;
        Animator[] m_Animators;
        bool[] m_AnimatorEnabled;
        AudioSource[] m_Audio;
        bool[] m_AudioEnabled;
        bool m_WasKinematic, m_DetectCollisions;
        bool m_BrainEnabled, m_MovementEnabled;
        bool m_Initialized, m_Suspended;
        RabbitHomeworldExpansionData.Resident m_Data;

        public RabbitHomeworldController World { get; private set; }
        public string IndividualId => m_Data?.Id;
        public bool IsTalking { get; private set; }
        public bool IsSuspended => m_Suspended;
        public NPCBrain Brain => m_Brain;
        public HomePlanetActivityBounds? ActivityBounds { get; private set; }

        public void Initialize(RabbitHomeworldController world, RabbitHomeworldExpansionData.Resident data, NPCBrain brain)
        {
            if (m_Initialized || world == null || data == null || brain == null)
                throw new InvalidOperationException("一般住民の初期化条件が不正です。");
            World = world; m_Data = data; m_Brain = brain;
            TryGetComponent(out m_Body);
            if (m_Body == null || brain.Movement == null)
                throw new InvalidOperationException("一般住民の移動部品がありません。");
            m_WasKinematic = m_Body.isKinematic; m_DetectCollisions = m_Body.detectCollisions;
            m_BrainEnabled = brain.enabled; m_MovementEnabled = brain.Movement.enabled;
            m_Colliders = GetComponentsInChildren<Collider>(true);
            m_ColliderEnabled = Array.ConvertAll(m_Colliders, c => c.enabled);
            m_Animators = GetComponentsInChildren<Animator>(true);
            m_AnimatorEnabled = Array.ConvertAll(m_Animators, a => a.enabled);
            m_Audio = GetComponentsInChildren<AudioSource>(true);
            m_AudioEnabled = Array.ConvertAll(m_Audio, a => a.enabled);
            ActivityBounds = new HomePlanetActivityBounds(world.Planet.transform.position,
                world.Planet.transform.TransformDirection(data.LocalPosition), world.Planet.PlanetRadius,
                data.Area == RabbitHomeworldExpansionData.ResidentArea.Forest ? 8 : 6);
            brain.Movement.BindAmbientActivity(this);
            m_Initialized = true;
        }

        public string GetDialogue(LocalizationLanguage language) => m_Data?.Dialogue != null
            ? m_Data.Dialogue.GetText(language) : string.Empty;

        public bool BeginTalk(Transform lookTarget)
        {
            if (!m_Initialized || m_Suspended || IsTalking || !m_Brain.isActiveAndEnabled) return false;
            m_Brain.GoToTalk(lookTarget);
            IsTalking = true;
            return true;
        }

        public void EndTalk()
        {
            if (!IsTalking) return;
            IsTalking = false;
            if (m_Brain != null && m_Brain.isActiveAndEnabled && !m_Suspended) m_Brain.ExitTalk();
        }

        public void SetSuspended(bool suspended)
        {
            if (!m_Initialized || m_Brain == null || m_Body == null) return;
            if (suspended)
            {
                EndTalk();
                m_Brain.Movement.StopMove();
                m_Brain.SetWalkAnimation(false);
                m_Brain.enabled = false;
                m_Brain.Movement.enabled = false;
                if (!m_Body.isKinematic)
                {
                    m_Body.linearVelocity = Vector3.zero;
                    m_Body.angularVelocity = Vector3.zero;
                }
                m_Body.isKinematic = true;
                m_Body.detectCollisions = false;
                foreach (var audio in m_Audio) { audio.Stop(); audio.enabled = false; }
            }
            else
            {
                m_Body.isKinematic = m_WasKinematic;
                m_Body.detectCollisions = m_DetectCollisions;
                m_Brain.Movement.enabled = m_MovementEnabled;
                m_Brain.enabled = m_BrainEnabled;
                for (int i = 0; i < m_Audio.Length; i++) m_Audio[i].enabled = m_AudioEnabled[i];
                if (m_Suspended && m_BrainEnabled) m_Brain.GoToIdle();
            }
            for (int i = 0; i < m_Colliders.Length; i++) m_Colliders[i].enabled = !suspended && m_ColliderEnabled[i];
            for (int i = 0; i < m_Animators.Length; i++) m_Animators[i].enabled = !suspended && m_AnimatorEnabled[i];
            m_Suspended = suspended;
        }

        void OnDisable() { if (m_Initialized) SetSuspended(true); }
    }
}
