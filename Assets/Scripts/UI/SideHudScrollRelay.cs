using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>行のEventTriggerで止まるスクロール入力だけを所属一覧へ渡す。</summary>
public sealed class SideHudScrollRelay : MonoBehaviour, IScrollHandler, IInitializePotentialDragHandler,
    IBeginDragHandler, IDragHandler, IEndDragHandler
{
    SideHudPanelLayout m_Owner;
    ScrollRect m_Scroll;
    bool CanForward => m_Owner != null && m_Owner.IsSide && m_Scroll != null && m_Scroll.isActiveAndEnabled;

    public void Bind(SideHudPanelLayout owner, ScrollRect scroll) { m_Owner = owner; m_Scroll = scroll; }
    public void OnScroll(PointerEventData e) { if (CanForward) m_Scroll.OnScroll(e); }
    public void OnInitializePotentialDrag(PointerEventData e) { if (CanForward) m_Scroll.OnInitializePotentialDrag(e); }
    public void OnBeginDrag(PointerEventData e) { if (CanForward) m_Scroll.OnBeginDrag(e); }
    public void OnDrag(PointerEventData e)
    {
        if (!CanForward) return;
        e.eligibleForClick = false;
        m_Scroll.OnDrag(e);
    }
    public void OnEndDrag(PointerEventData e) { if (CanForward) m_Scroll.OnEndDrag(e); }
}
