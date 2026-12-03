using System;
using System.Collections.Generic;
using SpaceCasino.PlanetQuests;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class PlanetQuestJournalView : MonoBehaviour
{
    public TMP_Text Title;
    public TMP_Text Empty;
    public TMP_Text RowTemplate;
    public RectTransform Rows;
    public ScrollRect Scroll;
    public Button BackButton;
    public TextDataSO TitleData;
    public TextDataSO EmptyData;
    public TextDataSO BackData;
    public event Action BackRequested;
    readonly List<TMP_Text> m_Rows = new();
    PlanetQuestJournal m_Journal;
    LocalizationLanguage m_Language;
    TMP_FontAsset m_Font;

    void Awake()
    {
        if (BackButton != null) BackButton.onClick.AddListener(OnBack);
    }

    void OnEnable()
    {
        if (m_Journal != null) m_Journal.Changed += Refresh;
        Refresh();
    }

    void OnDisable()
    {
        if (m_Journal != null) m_Journal.Changed -= Refresh;
    }

    void OnDestroy()
    {
        if (m_Journal != null) m_Journal.Changed -= Refresh;
        if (BackButton != null) BackButton.onClick.RemoveListener(OnBack);
        BackRequested = null;
    }

    public void Bind(PlanetQuestJournal journal, LocalizationLanguage language, TMP_FontAsset font)
    {
        if (m_Journal != journal)
        {
            if (m_Journal != null) m_Journal.Changed -= Refresh;
            m_Journal = journal;
            if (isActiveAndEnabled && m_Journal != null) m_Journal.Changed += Refresh;
        }
        m_Language = language;
        m_Font = font;
        if (isActiveAndEnabled) Refresh();
    }

    void OnBack() => BackRequested?.Invoke();

    public static string FormatEntry(PlanetQuestEntry entry) =>
        entry.PlanetName + "\n" + entry.Issuer + "  /  " + entry.Status + "\n" + entry.NextAction;

    public static TMP_Text FindButtonLabel(Button button)
    {
        if (button != null)
            foreach (var text in button.GetComponentsInChildren<TMP_Text>(true))
                if (text.name == "Label") return text;
        return null;
    }

    public static void SetQuestMenuCaption(Button button, string caption)
    {
        if (button == null) return;
        foreach (var text in button.GetComponentsInChildren<TMP_Text>(true))
        {
            if (text.name == "Label") text.text = caption;
            else if (text.name == "Index") text.text = "04";
            else if (text.name == "SubLabel") text.enabled = false;
        }
    }

    public void Refresh()
    {
        if (Title != null && TitleData != null) Title.text = TitleData.GetText(m_Language);
        if (Empty != null && EmptyData != null) Empty.text = EmptyData.GetText(m_Language);
        if (BackButton != null && BackData != null)
        {
            var label = FindButtonLabel(BackButton);
            if (label != null) label.text = BackData.GetText(m_Language);
        }
        foreach (var row in m_Rows)
            if (row != null) { row.gameObject.SetActive(false); Destroy(row.gameObject); }
        m_Rows.Clear();
        var entries = m_Journal?.Read(m_Language) ?? new List<PlanetQuestEntry>();
        if (Empty != null) Empty.gameObject.SetActive(entries.Count == 0);
        if (RowTemplate != null && Rows != null)
        {
            RowTemplate.gameObject.SetActive(false);
            foreach (var entry in entries)
            {
                var row = Instantiate(RowTemplate, Rows);
                row.name = "Quest_" + entry.PlanetId + "_" + entry.QuestId;
                row.text = FormatEntry(entry);
                row.richText = false;
                row.textWrappingMode = TextWrappingModes.Normal;
                row.overflowMode = TextOverflowModes.Overflow;
                if (m_Font != null) row.font = m_Font;
                row.gameObject.SetActive(true);
                m_Rows.Add(row);
            }
        }
        if (m_Font != null)
            foreach (var text in GetComponentsInChildren<TMP_Text>(true)) text.font = m_Font;
        if (Rows != null) LayoutRebuilder.ForceRebuildLayoutImmediate(Rows);
    }
}
