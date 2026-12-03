using System.Collections.Generic;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>入力処理とは独立した、実行時とEditor共用のラジアル表示。</summary>
    public sealed class OasRadialMenuView : MonoBehaviour
    {
        OasRadialGraphic m_Wheel;
        TMP_Text m_Title;
        TMP_Text m_Description;
        TMP_Text m_Hints;
        readonly List<Image> m_Icons = new List<Image>();
        readonly List<TMP_Text> m_Labels = new List<TMP_Text>();
        string[] m_Names;
        string[] m_Descriptions;
        LocalizationLanguage m_Language;

        public void Build(string[] names, string[] descriptions, string[] icons, TMP_FontAsset font, string hints,
            LocalizationLanguage language = LocalizationLanguage.JP)
        {
            m_Names = names; m_Descriptions = descriptions;
            m_Language = language;
            RectTransform shade = OasGameUiStyle.Rect(transform, "OasRadialShade");
            OasGameUiStyle.Stretch(shade);
            if (!shade.TryGetComponent(out Image dim)) dim = shade.gameObject.AddComponent<Image>();
            dim.color = new Color(.02f, .03f, .05f, .65f); dim.raycastTarget = false;
            shade.SetAsFirstSibling();
            RectTransform wheel = OasGameUiStyle.Rect(transform, "OasRadialWheel");
            OasGameUiStyle.Place(wheel, new Vector2(.5f, .5f), Vector2.zero, new Vector2(660f, 660f));
            if (!wheel.TryGetComponent(out m_Wheel)) m_Wheel = wheel.gameObject.AddComponent<OasRadialGraphic>();
            m_Wheel.raycastTarget = false;
            m_Icons.Clear(); m_Labels.Clear();
            for (int i = 0; i < names.Length; i++)
            {
                float angle = i * Mathf.PI * 2f / names.Length;
                Vector2 point = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * 244f;
                RectTransform entry = OasGameUiStyle.Rect(wheel, "Entry" + i);
                OasGameUiStyle.Place(entry, new Vector2(.5f, .5f), point, new Vector2(162f, 102f));
                // Placeはanchorをpivotにも使うため、輪の中では必ず中央へ揃える。
                entry.pivot = new Vector2(.5f, .5f);
                OasGameUiStyle.ReplaceIcon(entry, icons[i], new Vector2(0f, 24f), 38f);
                Transform iconRoot = entry.Find("OasIcon");
                m_Icons.Add(iconRoot != null && iconRoot.TryGetComponent(out Image image) ? image : null);
                TMP_Text label = OasGameUiStyle.Text(entry, "Label", names[i], 23f, font);
                OasGameUiStyle.Place(label.rectTransform, new Vector2(.5f, .5f), new Vector2(0f, -27f), new Vector2(166f, 48f));
                label.alignment = TextAlignmentOptions.Center;
                label.enableAutoSizing = true; label.fontSizeMin = 17f; label.fontSizeMax = 23f;
                m_Labels.Add(label);
            }
            // 項目数が減った場合、前回のマルチプレイ項目を残さない。
            for (int i = 0; i < wheel.childCount; i++)
            {
                Transform child = wheel.GetChild(i);
                if (child.name.StartsWith("Entry") && int.TryParse(child.name.Substring(5), out int index))
                    child.gameObject.SetActive(index < names.Length);
            }
            m_Title = OasGameUiStyle.Text(wheel, "Selection", string.Empty, 32f, font);
            OasGameUiStyle.Place(m_Title.rectTransform, new Vector2(.5f, .5f), new Vector2(0f, 36f), new Vector2(286f, 56f));
            m_Title.alignment = TextAlignmentOptions.Center;
            m_Description = OasGameUiStyle.Text(wheel, "Purpose", string.Empty, 21f, font);
            OasGameUiStyle.Place(m_Description.rectTransform, new Vector2(.5f, .5f), new Vector2(0f, -36f), new Vector2(280f, 100f));
            m_Description.alignment = TextAlignmentOptions.Center;
            m_Hints = OasGameUiStyle.Text(transform, "OasRadialHints", hints, 23f, font);
            OasGameUiStyle.Place(m_Hints.rectTransform, new Vector2(.5f, 1f), new Vector2(0f, -92f), new Vector2(1100f, 48f));
            m_Hints.alignment = TextAlignmentOptions.Center;
            Select(-1, true);
        }

        public void Select(int index, bool available, string unavailableReason = null)
        {
            m_Wheel?.SetState(m_Labels.Count, available ? index : -1);
            for (int i = 0; i < m_Labels.Count; i++)
            {
                Color tint = i == index && available ? OasHudTheme.SelectedText : OasHudTheme.Body;
                m_Labels[i].color = tint;
                if (m_Icons[i] != null) m_Icons[i].color = tint;
            }
            if (index < 0 || m_Names == null || index >= m_Names.Length)
            {
                if (m_Title != null) m_Title.text = string.Empty;
                if (m_Description != null) m_Description.text = string.Empty;
                return;
            }
            m_Title.text = m_Names[index];
            m_Description.text = available ? m_Descriptions[index] : unavailableReason ?? OasGameUiText.HostOnly(m_Language);
        }
    }
}
