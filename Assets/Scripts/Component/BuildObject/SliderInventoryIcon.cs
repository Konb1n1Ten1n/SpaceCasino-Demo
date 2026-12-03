using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>保存済みの各スライダー枠からクリックとホイール操作を親へ渡す。</summary>
[DisallowMultipleComponent]
public sealed class SliderInventoryIcon : MonoBehaviour, IPointerClickHandler, IScrollHandler
{
    [SerializeField] ItemSliderCtrl m_Owner;
    [SerializeField] int m_PhysicalSlot;

    public void Bind(ItemSliderCtrl owner, int physicalSlot)
    {
        m_Owner = owner;
        m_PhysicalSlot = physicalSlot;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left)
            m_Owner?.SelectSlotFromPointer(m_PhysicalSlot);
    }

    public void OnScroll(PointerEventData eventData)
    {
        m_Owner?.ScrollFromPointer(eventData.scrollDelta.y);
    }
}
