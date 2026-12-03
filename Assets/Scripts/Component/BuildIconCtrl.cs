using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using DG.Tweening;

public class BuildIconCtrl : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerDownHandler, IPointerUpHandler
{
    public Image IconImg;
    [SerializeField, ReadOnly] BuildObjectData m_BOData;

    [ReadOnly] public int SlotIndex;
    [HideInInspector] public RectTransform ParentSlot;
    [HideInInspector] public UIcanvasCtrl UICanvas;

    // 背景タイル（BackIconPrefab のルートに付いた Image）。レア度色を載せる先で、
    // 空きスロットではプレハブ既定の無彩色へ戻す。中抜きのアンバー枠は子の Frame が別に描く。
    // ⚠️ BackIconPrefab に子を足すと OnEndDrag の GetChild(1) がアイコンを取り違えるので、子の並びは変えないこと
    Image m_SlotBackground;
    Color m_SlotBackgroundEmptyColor = Color.clear;
    bool m_SlotBackgroundResolved;

    Vector3 m_OriginalScale;
    Vector3 m_OriginalPosition;
    int m_OriginalSiblingIndex;
    Transform m_OriginalParent;
    CanvasGroup m_CanvasGroup;
    bool m_IsDragging;
    [SerializeField, ReadOnly] float m_PageEdgeTimer;
    bool m_IsScaling;
    int m_DragStartGlobalIndex;
    const float DOUBLE_CLICK_THRESHOLD = 0.3f;
    float m_LastClickTime = -1f;

    void Awake()
    {
        if (!this.TryGetComponent<CanvasGroup>(out m_CanvasGroup))
        {
            m_CanvasGroup = gameObject.AddComponent<CanvasGroup>();
        }
    }

    public void SetBuildObjectData(BuildObjectData data)
    {
        m_BOData = data;
        if (data != null && IconImg != null)
        {
            IconImg.sprite = data.BuildObjIcon;
            IconImg.enabled = true;
        }
        else if (IconImg != null)
        {
            IconImg.enabled = false;
        }

        ApplySlotBackgroundColor(data);
    }

    /// <summary>
    /// スロットの背景タイル（<see cref="ParentSlot"/> のルートに付いた Image）を一度だけ解決し、
    /// プレハブに焼かれた色を「空きスロットの色」として控えます。
    ///
    /// ⚠️ 控えるより先に色を書き換えると、以後どのスロットが空になってもレア度色が残り続けます。
    /// <see cref="ParentSlot"/> は InitBuildInventory が RefreshInventory より前に代入するので、
    /// 通常は最初の呼び出しで解決できます。まだ未代入なら解決済みにせず次の機会へ持ち越します。
    /// </summary>
    void ResolveSlotBackground()
    {
        if (m_SlotBackgroundResolved || ParentSlot == null) return;

        m_SlotBackgroundResolved = true;

        if (!ParentSlot.TryGetComponent(out m_SlotBackground)) return;

        m_SlotBackgroundEmptyColor = m_SlotBackground.color;
    }

    /// <summary>
    /// 背景タイルの色をレア度に合わせて塗り替えます。アイテムスライダーと同じ
    /// <see cref="UIcanvasCtrl.GetShopIconCenterColor"/> を使うので、両者の色は必ず一致します。
    ///
    /// アイテムの無いスロットはプレハブ既定の無彩色へ戻します（枠のアウトラインは出したまま）。
    /// 不透明度はプレハブ側で決めた値をそのまま使い、色相だけを入れ替えます。
    /// </summary>
    void ApplySlotBackgroundColor(BuildObjectData data)
    {
        ResolveSlotBackground();
        if (m_SlotBackground == null) return;

        if (data == null || UICanvas == null)
        {
            m_SlotBackground.color = m_SlotBackgroundEmptyColor;
            return;
        }

        Color color = UICanvas.GetShopIconCenterColor(data.Rarity);
        color.a = m_SlotBackgroundEmptyColor.a;
        m_SlotBackground.color = color;
    }

    public BuildObjectData GetBuildObjectData()
    {
        return m_BOData;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (m_BOData == null || UICanvas == null) return;

        m_OriginalScale = transform.localScale;
        if (!m_IsDragging && !m_IsScaling)
        {
            m_IsScaling = true;
            transform.DOScale(m_OriginalScale * UICanvas.IconClickScaleMultiplier, 0.1f)
                .SetEase(Ease.OutQuad)
                .OnComplete(() => m_IsScaling = false);
        }
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (!m_IsDragging && m_BOData != null)
        {
            DOTween.Kill(transform);
            transform.DOScale(m_OriginalScale, 0.1f).SetEase(Ease.OutQuad);

            if (UICanvas == null)
                return;

            bool isDoubleClick = m_LastClickTime > 0f &&
                                 Time.unscaledTime - m_LastClickTime <= DOUBLE_CLICK_THRESHOLD;
            m_LastClickTime = Time.unscaledTime;

            UICanvas.OnIconSelected(this);

            if (isDoubleClick)
            {
                m_LastClickTime = -1f;
                UICanvas.BeginBuildPlacementFromSelection();
            }
        }
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (m_BOData == null || UICanvas == null) return;

        m_IsDragging = true;
        m_OriginalPosition = transform.position;
        m_OriginalParent = transform.parent;
        m_OriginalSiblingIndex = transform.GetSiblingIndex();

        // グローバルインデックスを計算・保存
        m_DragStartGlobalIndex = UICanvas.CurrentPage * 20 + SlotIndex;
        UICanvas.SetDraggingState(m_DragStartGlobalIndex);

        DOTween.Kill(transform);
        transform.localScale = m_OriginalScale;

        // レイキャストをブロックしないようにする
        if (m_CanvasGroup != null)
        {
            m_CanvasGroup.blocksRaycasts = false;
        }

        Color iconColor = IconImg.color;
        iconColor.a = UICanvas.IconDragAlpha;
        IconImg.color = iconColor;

        if (UICanvas.CursorTrackingIcon != null)
        {
            UICanvas.CursorTrackingIcon.sprite = m_BOData.BuildObjIcon;
            UICanvas.CursorTrackingIcon.gameObject.SetActive(true);
            Color cursorColor = UICanvas.CursorTrackingIcon.color;
            cursorColor.a = UICanvas.IconDragAlpha;
            UICanvas.CursorTrackingIcon.color = cursorColor;
        }

        m_PageEdgeTimer = 0f;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (!m_IsDragging || UICanvas == null) return;

        if (UICanvas.CursorTrackingIcon != null)
        {
            Vector2 localPoint;
            RectTransform canvasRect = UICanvas.CursorTrackingIcon.canvas.GetComponent<RectTransform>();
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect, 
                eventData.position, 
                eventData.pressEventCamera, 
                out localPoint
            );
            UICanvas.CursorTrackingIcon.rectTransform.localPosition = localPoint + UICanvas.CursorIconOffset;
        }

        CheckPageEdgeHover(eventData);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (!m_IsDragging) return;
        m_IsDragging = false;

        // レイキャストを元に戻す
        if (m_CanvasGroup != null)
        {
            m_CanvasGroup.blocksRaycasts = true;
        }

        Color iconColor = IconImg.color;
        iconColor.a = 1f;
        IconImg.color = iconColor;

        if (UICanvas != null && UICanvas.CursorTrackingIcon != null)
        {
            UICanvas.CursorTrackingIcon.gameObject.SetActive(false);
        }

        GameObject dropTarget = eventData.pointerCurrentRaycast.gameObject;
        BuildIconCtrl targetIcon = null;

        if (dropTarget != null)
        {
            if (!dropTarget.TryGetComponent<BuildIconCtrl>(out targetIcon))
                if (!dropTarget.transform.GetChild(1).TryGetComponent<BuildIconCtrl>(out targetIcon))
                    Debug.LogError("BuildIconCtrl が存在していません。");
        }

        // ドラッグ状態をクリア（SwapInventoryItems より前に実行）
        if (UICanvas != null)
        {
            UICanvas.ClearDraggingState();
        }

        if (targetIcon != null && targetIcon != this && UICanvas != null)
        {
            int toGlobalIndex = UICanvas.CurrentPage * 20 + targetIcon.SlotIndex;
            UICanvas.SwapInventoryItems(m_DragStartGlobalIndex, toGlobalIndex);
        }

        m_PageEdgeTimer = 0f;
    }

    void CheckPageEdgeHover(PointerEventData eventData)
    {
        if (UICanvas == null || UICanvas.BackIconParent == null) return;

        RectTransform parentRect = UICanvas.BackIconParent;
        Vector2 localPoint;

        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
            parentRect, eventData.position, eventData.pressEventCamera, out localPoint))
        {
            float normalizedY = (localPoint.y + parentRect.rect.height / 2f) / parentRect.rect.height;

            if (normalizedY > (1f - UICanvas.PageEdgeHoverThreshold))
            {
                m_PageEdgeTimer += Time.deltaTime;
                if (m_PageEdgeTimer >= UICanvas.PageEdgeHoverTime)
                {
                    UICanvas.ChangePage(-1);
                    m_PageEdgeTimer = 0f;
                }
            }
            else if (normalizedY < UICanvas.PageEdgeHoverThreshold)
            {
                m_PageEdgeTimer += Time.deltaTime;
                if (m_PageEdgeTimer >= UICanvas.PageEdgeHoverTime)
                {
                    UICanvas.ChangePage(1);
                    m_PageEdgeTimer = 0f;
                }
            }
            else
            {
                m_PageEdgeTimer = 0f;
            }
        }
    }

    public void SetSelected(bool selected)
    {
        if (IconImg != null && IconImg.material != null)
        {
            IconImg.material.SetFloat("_OnSelect", selected ? 1 : 0);
        }
    }
}
