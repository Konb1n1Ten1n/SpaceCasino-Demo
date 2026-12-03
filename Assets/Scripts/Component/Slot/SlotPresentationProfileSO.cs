using System;
using UnityEngine;
using UnityEngine.VFX;

namespace SpaceCasino.Casino.Result
{
    [CreateAssetMenu(fileName = "SlotPresentationProfile", menuName = "SpaceCasino/Slot/Presentation Profile")]
    public sealed class SlotPresentationProfileSO : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            [SerializeField] ReelIconData m_Icon;
            [SerializeField] VisualEffectAsset m_VfxAsset;
            [SerializeField, ColorUsage(true, true)] Color m_PrimaryColor = Color.white;
            [SerializeField, ColorUsage(true, true)] Color m_AccentColor = Color.white;
            [SerializeField, Min(0.05f)] float m_Duration = 1f;
            [SerializeField] AudioClip m_WinSe;
            [SerializeField] AudioClip m_AccentSe;
            [SerializeField, Range(-10f, 0f)] float m_FovPunch;
            [SerializeField, Range(0f, 1f)] float m_CabinetOpen01;

            public ReelIconData Icon => m_Icon;
            public VisualEffectAsset VfxAsset => m_VfxAsset;
            public Color PrimaryColor => m_PrimaryColor;
            public Color AccentColor => m_AccentColor;
            public float Duration => m_Duration;
            public AudioClip WinSe => m_WinSe;
            public AudioClip AccentSe => m_AccentSe;
            public float FovPunch => m_FovPunch;
            public float CabinetOpen01 => m_CabinetOpen01;
        }

        [SerializeField] Entry[] m_Entries;

        public bool TryGetEntry(ReelIconData icon, out Entry entry)
        {
            entry = null;
            if (icon == null || m_Entries == null)
                return false;

            Entry iconIdFallback = null;
            for (int i = 0; i < m_Entries.Length; i++)
            {
                Entry candidate = m_Entries[i];
                if (candidate == null || candidate.Icon == null)
                    continue;

                if (candidate.Icon == icon)
                {
                    entry = candidate;
                    return true;
                }

                if (iconIdFallback == null && candidate.Icon.IconID == icon.IconID)
                    iconIdFallback = candidate;
            }

            entry = iconIdFallback;
            return entry != null;
        }
    }
}
