using Cysharp.Threading.Tasks;
using SpaceCasino.PlanetQuests;
using SpaceCasino.RabbitHomeworld;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public partial class UIcanvasCtrl
{
    [SerializeField] Button m_QuestMenuButton;
    [SerializeField] PlanetQuestJournalView m_QuestJournalView;
    PlanetQuestJournal m_QuestJournal;
    RabbitQuestJournalProvider m_RabbitQuestProvider;
    RabbitQuestJournalProvider m_SnagonQuestProvider;
    int m_QuestJournalClosedFrame = -1;
    RabbitHomeworldPanel m_RabbitQuestResultPanel;
    string m_RabbitQuestResultKey;
    int m_RabbitQuestResultId;
    RabbitQuestState m_RabbitQuestResultMinimum;

    void RefreshQuestJournal()
    {
        if (m_QuestJournal == null)
        {
            m_QuestJournal = new PlanetQuestJournal();
            this.GetCancellationTokenOnDestroy().Register(() =>
            {
                m_RabbitQuestProvider?.Dispose();
                m_SnagonQuestProvider?.Dispose();
                m_QuestJournal?.Dispose();
            });
        }
        if (m_RabbitQuestProvider == null && m_RabbitWorld != null)
        {
            m_RabbitQuestProvider = new RabbitQuestJournalProvider(m_RabbitWorld);
            m_QuestJournal.Add(m_RabbitQuestProvider);
        }
        if (m_SnagonQuestProvider == null && RabbitHomeworldController.Snagon != null)
        {
            m_SnagonQuestProvider = new RabbitQuestJournalProvider(RabbitHomeworldController.Snagon);
            m_QuestJournal.Add(m_SnagonQuestProvider);
        }
        if (m_QuestMenuButton != null)
        {
            m_QuestMenuButton.onClick.RemoveListener(OnQuestMenuButton);
            m_QuestMenuButton.onClick.AddListener(OnQuestMenuButton);
            var label = PlanetQuestJournalView.FindButtonLabel(m_QuestMenuButton);
            if (label != null && m_QuestJournalView != null && m_QuestJournalView.TitleData != null)
            {
                PlanetQuestJournalView.SetQuestMenuCaption(m_QuestMenuButton,
                    m_QuestJournalView.TitleData.GetText(m_CurrentLanguage));
                var font = m_FontSettings?.GetFont(m_CurrentLanguage);
                if (font != null) label.font = font;
            }
        }
        if (m_QuestJournalView == null) return;
        m_QuestJournalView.BackRequested -= OnQuestJournalBack;
        m_QuestJournalView.BackRequested += OnQuestJournalBack;
        m_QuestJournalView.Bind(m_QuestJournal, m_CurrentLanguage, m_FontSettings?.GetFont(m_CurrentLanguage));
    }

    void OnQuestMenuButton()
    {
        if (!IsGameplayMenuHomeVisible || m_QuestJournalView == null) return;
        RefreshQuestJournal();
        SetGameMenuHomeVisible(false);
        m_QuestJournalView.gameObject.SetActive(true);
        if (m_QuestJournalView.Scroll != null)
            m_QuestJournalView.Scroll.verticalNormalizedPosition = 1f;
        m_GameMenu.ChannelNoise?.Play();
        InvalidateNavigationTargetCache();
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
    }

    void OnQuestJournalBack() => HideQuestJournal(true);

    void HideQuestJournal(bool returnHome)
    {
        if (m_QuestJournalView == null || !m_QuestJournalView.gameObject.activeSelf) return;
        m_QuestJournalView.gameObject.SetActive(false);
        InvalidateNavigationTargetCache();
        if (returnHome)
        {
            m_QuestJournalClosedFrame = Time.frameCount;
            ShowGameMenuHomeAfterPageClosed();
        }
    }

    bool TryCloseQuestJournal()
    {
        if (m_QuestJournalClosedFrame == Time.frameCount) return true;
        if (!m_IsGameMenuVisible || m_QuestJournalView == null || !m_QuestJournalView.gameObject.activeInHierarchy)
            return false;
        HideQuestJournal(true);
        return true;
    }

    void ScrollDialogueAndQuestDetails()
    {
        ScrollRect scroll = null;
        if (m_QuestJournalView != null && m_QuestJournalView.gameObject.activeInHierarchy)
            scroll = m_QuestJournalView.Scroll;
        else if (m_RabbitModal != null && m_RabbitModal.gameObject.activeInHierarchy)
            scroll = m_RabbitModal.DialogueLayout?.BodyScroll;
        else if (m_IsNpcTalking && m_NpcDialogueGroup?.Layout != null &&
            m_NpcDialogueGroup.Layout.gameObject.activeInHierarchy)
            scroll = m_NpcDialogueGroup.Layout.BodyScroll;
        ScrollSideHudRect(scroll);
    }

    void RefreshRabbitQuestResultGuidance()
    {
        if (m_RabbitQuestResultPanel == null || m_RabbitQuestResultPanel != m_RabbitModal) return;
        string body = NativeText(CurrentNativeWorld, m_RabbitQuestResultKey);
        string guidance = RabbitQuestGuidance(m_RabbitQuestResultId, m_RabbitQuestResultMinimum);
        if (!string.IsNullOrEmpty(guidance)) body += "\n\n" + guidance;
        if (m_RabbitQuestResultPanel.Body.text == body) return;
        m_RabbitQuestResultPanel.Body.text = body;
        m_RabbitQuestResultPanel.DialogueLayout?.Refresh();
    }

    string RabbitQuestGuidance(int questId, RabbitQuestState minimumState = RabbitQuestState.Accepted)
    {
        RefreshQuestJournal();
        var provider = IsAtSnagonPlanet ? m_SnagonQuestProvider : m_RabbitQuestProvider;
        if (provider == null || !provider.TryGetEntry(questId, m_CurrentLanguage, out var entry, minimumState))
            return string.Empty;
        return entry.NextAction + "\n\n" + RabbitText("quest_menu_hint");
    }
}
