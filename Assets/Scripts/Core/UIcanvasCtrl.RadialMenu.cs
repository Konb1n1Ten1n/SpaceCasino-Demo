using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Threading;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Sequence = DG.Tweening.Sequence;

public partial class UIcanvasCtrl : MonoBehaviour
{
    public int GetRadialMenuItemCount()
    {
        if (m_RadialMenuItems == null)
            return 0;

        int count = 0;
        for (int i = 0; i < m_RadialMenuItems.Count; i++)
        {
            if (IsRadialMenuItemVisible(m_RadialMenuItems[i]))
                count++;
        }
        return count;
    }

    public int GetRadialMenuSliceCount(int fallbackSliceCount)
    {
        EnsureRadialMenuReferences(fallbackSliceCount, false);
        int itemCount = GetRadialMenuItemCount();
        return itemCount > 0 ? itemCount : Mathf.Max(2, fallbackSliceCount);
    }

    public bool BeginRadialMenu(int fallbackSliceCount)
    {
        if (!CanOpenRadialMenu()) return false;

        EnsureRadialMenuReferences(fallbackSliceCount, true);
        int sliceCount = GetRadialMenuSliceCount(fallbackSliceCount);
        ApplyRadialMenuItemData();
        ApplyRadialMenuLayout(sliceCount);
        ResetRadialMenuHighlights(true);
        BuildGameRadialView();

        m_IsRadialMenuVisible = true;
        m_RadialMenuSelectedIndex = -1;

        if (m_RadialMenuRoot != null)
        {
            m_RadialMenuRoot.gameObject.SetActive(true);
            m_RadialMenuRoot.SetAsLastSibling();
            m_RadialMenuRoot.localScale = Vector3.one;
            RestoreGlobalUiSnapshotsFor(m_RadialMenuRoot);
        }

        if (m_RadialMenuCanvasGroup != null)
        {
            m_RadialMenuCanvasGroup.gameObject.SetActive(true);
            m_RadialMenuCanvasGroup.interactable = false;
            m_RadialMenuCanvasGroup.blocksRaycasts = false;

            m_RadialMenuFadeTween?.Kill();
            m_RadialMenuCanvasGroup.alpha = 0f;
            m_RadialMenuFadeTween = m_RadialMenuCanvasGroup
                .DOFade(1f, m_RadialMenuFadeDuration)
                .SetEase(m_RadialMenuShowEase);
        }

        return true;
    }

    public void UpdateRadialMenuSelection(int selectedSliceIndex, int sliceCount)
    {
        if (!m_IsRadialMenuVisible)
            return;

        int itemCount = GetRadialMenuItemCount();
        int nextIndex = NormalizeRadialMenuSelection(selectedSliceIndex, sliceCount, itemCount);
        if (nextIndex == m_RadialMenuSelectedIndex)
            return;

        ApplyRadialMenuItemHighlight(m_RadialMenuSelectedIndex, false, false);
        m_RadialMenuSelectedIndex = nextIndex;
        ApplyRadialMenuItemHighlight(m_RadialMenuSelectedIndex, true, false);
        UpdateGameRadialSelection(m_RadialMenuSelectedIndex);
    }

    public void EndRadialMenu(bool executeSelection)
    {
        int selectedIndex = m_RadialMenuSelectedIndex;
        RadialMenuItem selectedItem = IsValidRadialMenuItemIndex(selectedIndex)
            ? m_RadialMenuItems[selectedIndex]
            : null;

        HideRadialMenu();

        if (executeSelection && IsRadialMenuItemEnabled(selectedItem) && selectedItem.OnSelected != null)
        {
            DismissStartupStory();
            selectedItem.OnSelected.Invoke();
        }
    }

    void HideRadialMenu()
    {
        m_IsRadialMenuVisible = false;
        m_RadialMenuSelectedIndex = -1;
        ResetRadialMenuHighlights(false);

        if (m_RadialMenuCanvasGroup != null)
        {
            m_RadialMenuCanvasGroup.interactable = false;
            m_RadialMenuCanvasGroup.blocksRaycasts = false;

            m_RadialMenuFadeTween?.Kill();
            m_RadialMenuFadeTween = m_RadialMenuCanvasGroup
                .DOFade(0f, m_RadialMenuFadeDuration)
                .SetEase(Ease.InQuad)
                .OnComplete(() =>
                {
                    if (!m_IsRadialMenuVisible && m_RadialMenuRoot != null)
                        m_RadialMenuRoot.gameObject.SetActive(false);
                });
        }
        else if (m_RadialMenuRoot != null)
        {
            m_RadialMenuRoot.gameObject.SetActive(false);
        }
    }

    void EnsureRadialMenuCanvasGroup()
    {
        if (m_RadialMenuCanvasGroup != null || m_RadialMenuRoot == null)
            return;

        if (!m_RadialMenuRoot.TryGetComponent(out m_RadialMenuCanvasGroup))
            m_RadialMenuCanvasGroup = m_RadialMenuRoot.gameObject.AddComponent<CanvasGroup>();
    }

    void EnsureRadialMenuReferences(int fallbackSliceCount, bool createFallbackItems)
    {
        if (m_RadialMenuRoot == null && m_RadialMenuCanvasGroup != null)
            m_RadialMenuRoot = m_RadialMenuCanvasGroup.transform as RectTransform;

        if (m_RadialMenuRoot == null)
            m_RadialMenuRoot = FindSettingChildRect(transform, RADIAL_MENU_ROOT_NAME);

        if (m_RadialMenuRoot == null && createFallbackItems)
            m_RadialMenuRoot = CreateRuntimeRadialMenuRoot();

        EnsureRadialMenuCanvasGroup();

        if (m_RadialMenuItems == null)
            m_RadialMenuItems = new List<RadialMenuItem>();

        if (GetRadialMenuItemCount() <= 0)
            PopulateRadialMenuItemsFromRootChildren();

        if (createFallbackItems && GetRadialMenuItemCount() <= 0)
            CreateFallbackRadialMenuItems(Mathf.Max(2, fallbackSliceCount));
    }

    RectTransform CreateRuntimeRadialMenuRoot()
    {
        GameObject rootObject = new GameObject(RADIAL_MENU_ROOT_NAME, typeof(RectTransform), typeof(CanvasGroup));
        RectTransform root = rootObject.transform as RectTransform;
        root.SetParent(transform, false);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.anchoredPosition = Vector2.zero;
        root.sizeDelta = Vector2.zero;
        root.pivot = new Vector2(0.5f, 0.5f);
        root.localScale = Vector3.one;
        rootObject.SetActive(false);

        m_RadialMenuCanvasGroup = rootObject.GetComponent<CanvasGroup>();
        m_RadialMenuCanvasGroup.alpha = 0f;
        m_RadialMenuCanvasGroup.interactable = false;
        m_RadialMenuCanvasGroup.blocksRaycasts = false;
        return root;
    }

    void PopulateRadialMenuItemsFromRootChildren()
    {
        if (m_RadialMenuRoot == null)
            return;

        m_RadialMenuItems.Clear();
        for (int i = 0; i < m_RadialMenuRoot.childCount; i++)
        {
            RectTransform child = m_RadialMenuRoot.GetChild(i) as RectTransform;
            if (child == null)
                continue;

            Image icon = child.GetComponentInChildren<Image>(true);
            TextMeshProUGUI label = child.GetComponentInChildren<TextMeshProUGUI>(true);
            Color normalColor = icon != null ? icon.color : Color.white;
            Color highlightColor = normalColor;
            highlightColor.r = Mathf.Min(1f, highlightColor.r + 0.15f);
            highlightColor.g = Mathf.Min(1f, highlightColor.g + 0.1f);

            m_RadialMenuItems.Add(new RadialMenuItem
            {
                Label = label != null ? label.text : child.name,
                Root = child,
                IconImage = icon,
                LabelText = label,
                NormalColor = GetVisibleRadialMenuColor(normalColor, false),
                HighlightColor = GetVisibleRadialMenuColor(highlightColor, true),
                NormalScale = 1f,
                HighlightScale = m_RadialMenuDefaultHighlightScale
            });
        }
    }

    void CreateFallbackRadialMenuItems(int itemCount)
    {
        if (m_RadialMenuRoot == null)
            return;

        itemCount = Mathf.Clamp(itemCount, 2, 16);
        m_RadialMenuItems.Clear();

        for (int i = 0; i < itemCount; i++)
        {
            GameObject itemObject = new GameObject($"{RADIAL_MENU_RUNTIME_ITEM_PREFIX}_{i + 1}", typeof(RectTransform), typeof(Image));
            RectTransform itemRoot = itemObject.transform as RectTransform;
            itemRoot.SetParent(m_RadialMenuRoot, false);
            itemRoot.anchorMin = new Vector2(0.5f, 0.5f);
            itemRoot.anchorMax = new Vector2(0.5f, 0.5f);
            itemRoot.pivot = new Vector2(0.5f, 0.5f);
            itemRoot.sizeDelta = new Vector2(96f, 96f);
            itemRoot.localScale = Vector3.one;

            Image image = itemObject.GetComponent<Image>();
            image.raycastTarget = false;
            image.color = new Color(1f, 0.82f, 0.55f, 0.88f);

            GameObject labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            RectTransform labelRoot = labelObject.transform as RectTransform;
            labelRoot.SetParent(itemRoot, false);
            labelRoot.anchorMin = Vector2.zero;
            labelRoot.anchorMax = Vector2.one;
            labelRoot.offsetMin = Vector2.zero;
            labelRoot.offsetMax = Vector2.zero;

            TextMeshProUGUI label = labelObject.GetComponent<TextMeshProUGUI>();
            label.raycastTarget = false;
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = 22f;
            label.text = (i + 1).ToString();
            label.color = Color.white;

            m_RadialMenuItems.Add(new RadialMenuItem
            {
                Label = label.text,
                Root = itemRoot,
                IconImage = image,
                LabelText = label,
                NormalColor = new Color(1f, 0.82f, 0.55f, 0.88f),
                HighlightColor = new Color(1f, 0.58f, 0f, 1f),
                NormalScale = 1f,
                HighlightScale = m_RadialMenuDefaultHighlightScale
            });
        }
    }

    int NormalizeRadialMenuSelection(int selectedSliceIndex, int sliceCount, int itemCount)
    {
        if (selectedSliceIndex < 0 || itemCount <= 0)
            return -1;

        int normalizedSliceCount = Mathf.Max(1, sliceCount);
        float itemRatio = selectedSliceIndex / (float)normalizedSliceCount;
        int visibleIndex = Mathf.Clamp(Mathf.FloorToInt(itemRatio * itemCount), 0, itemCount - 1);
        return GetRadialMenuListIndexByVisibleIndex(visibleIndex);
    }

    bool IsValidRadialMenuItemIndex(int index)
    {
        return m_RadialMenuItems != null &&
               index >= 0 &&
               index < m_RadialMenuItems.Count &&
               IsRadialMenuItemVisible(m_RadialMenuItems[index]);
    }

    int GetRadialMenuListIndexByVisibleIndex(int visibleIndex)
    {
        if (m_RadialMenuItems == null || visibleIndex < 0)
            return -1;

        int currentVisibleIndex = 0;
        for (int i = 0; i < m_RadialMenuItems.Count; i++)
        {
            if (!IsRadialMenuItemVisible(m_RadialMenuItems[i]))
                continue;

            if (currentVisibleIndex == visibleIndex)
                return i;

            currentVisibleIndex++;
        }

        return -1;
    }

    void ApplyRadialMenuItemData()
    {
        if (m_RadialMenuItems == null)
            return;

        for (int i = 0; i < m_RadialMenuItems.Count; i++)
        {
            RadialMenuItem item = m_RadialMenuItems[i];
            if (item == null)
                continue;

            bool visible = IsRadialMenuItemVisible(item);
            if (item.Root != null) item.Root.gameObject.SetActive(visible);
            if (!visible) continue;

            if (item.IconImage != null && item.IconSprite != null)
                item.IconImage.sprite = item.IconSprite;

            string label = GetRadialMenuDisplayLabel(item);
            if (item.LabelText != null && !string.IsNullOrEmpty(label))
            {
                item.LabelText.text = label;
                ApplyLocalizedFont(item.LabelText);
            }
        }
    }

    string GetRadialMenuDisplayLabel(RadialMenuItem item)
    {
        if (item == null)
            return string.Empty;

        if (IsSwitchCameraRadialMenuItem(item))
            return onOverviewMode ? m_RadialMenuPlanetCameraLabel : m_RadialMenuOverviewCameraLabel;

        if (item.LocalizedLabel != null)
        {
            string localized = item.LocalizedLabel.GetText(m_CurrentLanguage);
            if (!string.IsNullOrEmpty(localized)) return localized;
        }

        return item.Label;
    }

    bool IsSwitchCameraRadialMenuItem(RadialMenuItem item)
    {
        if (item == null)
            return false;

        if (item.OnSelected != null)
        {
            int persistentEventCount = item.OnSelected.GetPersistentEventCount();
            for (int i = 0; i < persistentEventCount; i++)
            {
                if (item.OnSelected.GetPersistentMethodName(i) == nameof(SwitchToCamera))
                    return true;
            }
        }

        return string.Equals(item.Label, "Switch Camera Modes", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(item.Label, "Switch Camera", StringComparison.OrdinalIgnoreCase);
    }

    Color GetVisibleRadialMenuColor(Color color, bool highlighted)
    {
        if (color.a <= 0.001f)
            color.a = highlighted ? 1f : 0.88f;

        return color;
    }

    void ApplyRadialMenuLayout(int sliceCount)
    {
        if (!m_RadialMenuAutoLayout || m_RadialMenuItems == null)
            return;

        int itemCount = GetRadialMenuItemCount();
        if (itemCount <= 0)
            return;

        float angleStep = 360f / Mathf.Max(1, itemCount);
        int visibleIndex = 0;
        for (int i = 0; i < m_RadialMenuItems.Count; i++)
        {
            RadialMenuItem item = m_RadialMenuItems[i];
            if (!IsRadialMenuItemVisible(item))
            {
                if (item?.Root != null) item.Root.gameObject.SetActive(false);
                continue;
            }

            float angle = visibleIndex * angleStep;
            float rad = angle * Mathf.Deg2Rad;
            item.Root.anchoredPosition = new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * m_RadialMenuItemRadius;
            item.Root.gameObject.SetActive(true);
            visibleIndex++;
        }
    }

    void ResetRadialMenuHighlights(bool immediate)
    {
        if (m_RadialMenuItems == null)
            return;

        for (int i = 0; i < m_RadialMenuItems.Count; i++)
            ApplyRadialMenuItemHighlight(i, false, immediate);
    }

    void ApplyRadialMenuItemHighlight(int index, bool highlighted, bool immediate)
    {
        if (!IsValidRadialMenuItemIndex(index))
            return;

        RadialMenuItem item = m_RadialMenuItems[index];
        bool enabled = IsRadialMenuItemEnabled(item);
        highlighted &= enabled;
        float normalScale = item.NormalScale > 0f ? item.NormalScale : 1f;
        float highlightScale = item.HighlightScale > 0f ? item.HighlightScale : m_RadialMenuDefaultHighlightScale;
        float targetScale = highlighted ? highlightScale : normalScale;
        Color targetColor = GetVisibleRadialMenuColor(highlighted ? item.HighlightColor : item.NormalColor, highlighted);
        if (!enabled)
        {
            targetColor = Color.Lerp(targetColor, new Color(0.24f, 0.24f, 0.24f, targetColor.a), 0.72f);
            targetColor.a = Mathf.Min(targetColor.a, 0.48f);
        }

        if (item.Root != null)
        {
            DOTween.Kill(item.Root);
            if (immediate)
                item.Root.localScale = Vector3.one * targetScale;
            else
                item.Root.DOScale(Vector3.one * targetScale, m_RadialMenuHighlightDuration)
                    .SetEase(highlighted ? m_RadialMenuHighlightEase : Ease.OutQuad);
        }

        if (item.IconImage != null)
        {
            DOTween.Kill(item.IconImage);
            if (immediate)
                item.IconImage.color = targetColor;
            else
                item.IconImage.DOColor(targetColor, m_RadialMenuHighlightDuration).SetEase(Ease.OutQuad);
        }

        if (item.LabelText != null)
        {
            DOTween.Kill(item.LabelText);
            if (immediate)
            {
                item.LabelText.color = targetColor;
            }
            else
            {
                DOTween.To(
                        () => item.LabelText.color,
                        value => item.LabelText.color = value,
                        targetColor,
                        m_RadialMenuHighlightDuration)
                    .SetEase(Ease.OutQuad)
                    .SetTarget(item.LabelText);
            }
        }
    }

    void KillRadialMenuTweens()
    {
        m_RadialMenuFadeTween?.Kill();
        m_RadialMenuFadeTween = null;

        if (m_RadialMenuItems == null)
            return;

        for (int i = 0; i < m_RadialMenuItems.Count; i++)
        {
            RadialMenuItem item = m_RadialMenuItems[i];
            if (item == null)
                continue;

            if (item.Root != null) DOTween.Kill(item.Root);
            if (item.IconImage != null) DOTween.Kill(item.IconImage);
            if (item.LabelText != null) DOTween.Kill(item.LabelText);
        }
    }

    bool CanOpenRadialMenu()
    {
        if (!isActiveAndEnabled) return false;
        // ホスト／ソロは従来どおりカメラ側のゲートだけを使う。ゲストは新しい
        // マルチプレイ項目しか操作できないため、その項目を開けない状態ではリング自体を出さない。
        return !SpaceCasino.Network.MultiplayerSession.IsGuest || CanUseMultiplayerHudTab();
    }

    bool IsRadialMenuItemVisible(RadialMenuItem item)
    {
        if (item?.Root == null) return false;
        return !item.MultiplayerOnly || SpaceCasino.Network.MultiplayerSession.IsActive;
    }

    bool IsRadialMenuItemEnabled(RadialMenuItem item)
    {
        if (!IsRadialMenuItemVisible(item)) return false;
        if (item.MultiplayerOnly) return CanUseMultiplayerHudTab();
        string key = item.Root.name;
        if (key.IndexOf("Shop", StringComparison.OrdinalIgnoreCase) >= 0)
            return !SpaceCasino.Network.MultiplayerSession.IsGuest && CanUseSideHudTab(false);
        if (m_IsAtCasinoPlanet || IsAtSnagonPlanet || m_IsMovingToPlanet)
        {
            if (IsSwitchCameraRadialMenuItem(item) || key.IndexOf("Mining", StringComparison.OrdinalIgnoreCase) >= 0 ||
                key.IndexOf("Inventory", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
        }
        return !SpaceCasino.Network.MultiplayerSession.IsGuest;
    }
}
