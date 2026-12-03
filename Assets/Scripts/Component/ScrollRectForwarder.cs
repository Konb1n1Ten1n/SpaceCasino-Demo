using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 子オブジェクトのスクロールイベントを親のScrollRectに転送する。
/// RaycastTarget = true のままスクロールを可能にする。
/// </summary>
[RequireComponent(typeof(EventTrigger))]
public class ScrollRectForwarder : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
{
    ScrollRect m_ParentScrollRect;

    void Awake()
    {
        // 親階層から最初のScrollRectを探す
        m_ParentScrollRect = GetComponentInParent<ScrollRect>();
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        m_ParentScrollRect?.OnBeginDrag(eventData);
    }

    public void OnDrag(PointerEventData eventData)
    {
        m_ParentScrollRect?.OnDrag(eventData);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        m_ParentScrollRect?.OnEndDrag(eventData);
    }

    public void OnScroll(PointerEventData eventData)
    {
        m_ParentScrollRect?.OnScroll(eventData);
    }
}