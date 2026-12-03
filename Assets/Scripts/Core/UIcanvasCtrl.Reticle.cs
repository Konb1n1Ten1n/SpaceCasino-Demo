using UnityEngine;
using UnityEngine.UI;

public partial class UIcanvasCtrl
{
    [Header("操作対象の照準")]
    [SerializeField] Sprite m_ReticleDot;
    [SerializeField] Sprite m_ReticleTalk;
    [SerializeField] Sprite m_ReticleUse;
    [SerializeField] Sprite m_ReticleDoor;

    Image m_ReticleImage;

    // 操作案内と同じ判定結果を使い、照準用のレイキャストは増やさない。
    void SetInteractionReticle(InteractPromptKind? kind)
    {
        if (m_CrosshairCanvasGroup == null) return;
        if (m_ReticleImage == null &&
            !m_CrosshairCanvasGroup.TryGetComponent(out m_ReticleImage)) return;

        Sprite sprite = kind switch
        {
            InteractPromptKind.Npc => m_ReticleTalk,
            InteractPromptKind.CasinoGame or InteractPromptKind.TableSeat or InteractPromptKind.Collect => m_ReticleUse,
            InteractPromptKind.DoorEnter or InteractPromptKind.DoorExit => m_ReticleDoor,
            _ => m_ReticleDot
        };
        if (sprite == null) sprite = m_ReticleDot;
        bool hasTarget = sprite != null && sprite != m_ReticleDot;
        Color color = hasTarget
            ? new Color32(255, 180, 94, 255)
            : new Color32(255, 241, 216, 255);
        Vector2 size = Vector2.one * (hasTarget ? 28f : 8f);

        // 同じ対象を見続ける間は、Canvas の再構築を発生させない。
        if (m_ReticleImage.sprite == sprite && m_ReticleImage.color == color &&
            m_ReticleImage.rectTransform.sizeDelta == size) return;

        m_ReticleImage.material = null;
        m_ReticleImage.type = Image.Type.Simple;
        m_ReticleImage.preserveAspect = true;
        m_ReticleImage.raycastTarget = false;
        m_ReticleImage.sprite = sprite;
        m_ReticleImage.color = color;
        m_ReticleImage.rectTransform.sizeDelta = size;
        // 非表示の所有者（描画モードや F11）は維持し、ここでは形だけを更新する。
    }
}
