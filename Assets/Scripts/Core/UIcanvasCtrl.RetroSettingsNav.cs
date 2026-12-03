using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public partial class UIcanvasCtrl : MonoBehaviour
{
    /// <summary>
    /// レトロ設定レイアウトのナビゲーション補助。
    /// 旧 SettingNavigationContext（3領域方式）の後継で、汎用空間ナビにスコープ収集と
    /// スライダー値調整・ドロップダウン展開対応だけを追加する。
    /// </summary>

    /// <summary>表示中の設定画面ルートを返す（インゲーム優先）。未表示なら null。</summary>
    Transform GetActiveRetroSettingsRoot()
    {
        if (Fixed.SettingSet?.MenuParentGroup != null &&
            Fixed.SettingSet.MenuParentGroup.gameObject.activeInHierarchy)
            return Fixed.SettingSet.MenuParentGroup.transform;

        if (StartScene.SettingDialogue != null &&
            StartScene.SettingDialogue.gameObject.activeInHierarchy)
            return StartScene.SettingDialogue.transform;

        return null;
    }

    /// <summary>
    /// 設定画面のナビゲーション対象を収集する。
    /// ドロップダウン展開中は展開リストの項目だけを対象にし、背後の項目へ移動できないようにする。
    /// </summary>
    void AddRetroSettingsNavigationTargets(List<GameObject> targets)
    {
        Transform root = GetActiveRetroSettingsRoot();
        if (root == null)
            return;

        if (TryGetExpandedRetroDropdownList(root, out Transform dropdownList))
        {
            AddSelectableTargets(dropdownList, targets);
            return;
        }

        AddSelectableTargets(root, targets);
    }

    /// <summary>展開中の TMP_Dropdown のリスト（"Dropdown List"）を探す。</summary>
    bool TryGetExpandedRetroDropdownList(Transform root, out Transform listRoot)
    {
        listRoot = null;

        foreach (TMP_Dropdown dropdown in root.GetComponentsInChildren<TMP_Dropdown>(false))
        {
            Transform list = dropdown.transform.Find("Dropdown List");
            if (list != null && list.gameObject.activeInHierarchy)
            {
                listRoot = list;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 選択中の項目がスライダーなら値を1段階調整して true を返す。
    /// 段階は wholeNumbers なら 1、それ以外はレンジの 5% とする。
    /// </summary>
    bool TryAdjustRetroSettingsSlider(EventSystem eventSystem, float directionX)
    {
        GameObject selected = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
        if (selected == null)
            return false;

        if (!selected.TryGetComponent<Slider>(out Slider slider))
            return false;

        if (!slider.interactable || !slider.gameObject.activeInHierarchy)
            return false;

        float step = slider.wholeNumbers
            ? 1f
            : (slider.maxValue - slider.minValue) * 0.05f;

        slider.value = Mathf.Clamp(
            slider.value + Mathf.Sign(directionX) * step,
            slider.minValue,
            slider.maxValue);

        return true;
    }

    /// <summary>
    /// レトロUIを開いた直後は「どこも選択していない」状態から始める。
    /// 自動選択すると、触っていない項目がホバー風に光って見えるため。
    /// 選択の記憶（m_LastSelectedByScope）は残すので、最初のナビゲーション入力で前回位置へ復帰する。
    /// </summary>
    void ClearNavigationSelectionForFreshOpen(EventSystem eventSystem)
    {
        if (eventSystem != null)
            eventSystem.SetSelectedGameObject(null);

        ClearNavigationHover();
        InvalidateNavigationTargetCache();
    }
}
