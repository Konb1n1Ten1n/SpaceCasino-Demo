using System;
using UnityEngine;

namespace SpaceCasino.Casino.Result
{
    /// <summary>筐体の姿勢と発光だけを反映する。時間と演出世代はSlotResultVfxが所有する。</summary>
    public sealed class SlotCabinetRig : MonoBehaviour
    {
        [Serializable]
        public struct Wing
        {
            public Transform Pivot;
            public float OpenAngle;
        }

        [SerializeField] Wing[] m_Wings;
        [SerializeField] Renderer[] m_GlowRenderers;
        [SerializeField] Transform m_OasOrigin;
        [SerializeField] Transform m_LeftEmitter;
        [SerializeField] Transform m_RightEmitter;

        Quaternion[] m_Rotations;
        Vector3[] m_Positions;
        Vector3[] m_Scales;
        MaterialPropertyBlock[] m_OriginalBlocks;
        MaterialPropertyBlock m_Block;
        static readonly int s_Emission = Shader.PropertyToID("_EmissionColor");
        static readonly Color s_Gold = new Color(1f, 0.706f, 0.369f, 1f);

        public float Expansion { get; private set; }
        public Vector3 OasOrigin => m_OasOrigin != null ? m_OasOrigin.position : transform.position;
        public Vector3 LeftEmitter => m_LeftEmitter != null ? m_LeftEmitter.position : transform.position;
        public Vector3 RightEmitter => m_RightEmitter != null ? m_RightEmitter.position : transform.position;

        void EnsureInitialized()
        {
            if (m_Rotations != null) return;
            int count = m_Wings != null ? m_Wings.Length : 0;
            m_Rotations = new Quaternion[count];
            m_Positions = new Vector3[count];
            m_Scales = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                Transform pivot = m_Wings[i].Pivot;
                if (pivot == null) continue;
                m_Rotations[i] = pivot.localRotation;
                m_Positions[i] = pivot.localPosition;
                m_Scales[i] = pivot.localScale;
            }
            int renderers = m_GlowRenderers != null ? m_GlowRenderers.Length : 0;
            m_OriginalBlocks = new MaterialPropertyBlock[renderers];
            m_Block = new MaterialPropertyBlock();
            for (int i = 0; i < renderers; i++)
            {
                m_OriginalBlocks[i] = new MaterialPropertyBlock();
                if (m_GlowRenderers[i] != null)
                    m_GlowRenderers[i].GetPropertyBlock(m_OriginalBlocks[i]);
            }
        }

        public void SetExpansion(float value)
        {
            EnsureInitialized();
            Expansion = Mathf.Clamp01(value);
            for (int i = 0; i < m_Rotations.Length; i++)
                if (m_Wings[i].Pivot != null)
                    m_Wings[i].Pivot.localRotation = m_Rotations[i] *
                        Quaternion.AngleAxis(m_Wings[i].OpenAngle * Expansion, Vector3.forward);
        }

        public void SetEmission(float intensity)
        {
            EnsureInitialized();
            for (int i = 0; i < m_OriginalBlocks.Length; i++)
            {
                Renderer renderer = m_GlowRenderers[i];
                if (renderer == null) continue;
                renderer.GetPropertyBlock(m_Block);
                m_Block.SetColor(s_Emission, s_Gold * Mathf.Max(0f, intensity) * 4f);
                renderer.SetPropertyBlock(m_Block);
            }
        }

        public void ResetImmediate()
        {
            if (m_Rotations == null) return;
            Expansion = 0f;
            for (int i = 0; i < m_Rotations.Length; i++)
            {
                Transform pivot = m_Wings[i].Pivot;
                if (pivot == null) continue;
                pivot.localPosition = m_Positions[i];
                pivot.localRotation = m_Rotations[i];
                pivot.localScale = m_Scales[i];
            }
            for (int i = 0; i < m_OriginalBlocks.Length; i++)
                if (m_GlowRenderers[i] != null)
                    m_GlowRenderers[i].SetPropertyBlock(m_OriginalBlocks[i]);
        }

        void OnDisable() => ResetImmediate();
        void OnDestroy() => ResetImmediate();
    }
}
