using System;
using System.Collections.Generic;
using SpaceCasino.PlanetQuests;
using TextImport;

namespace SpaceCasino.RabbitHomeworld
{
    public sealed class RabbitQuestJournalProvider : IPlanetQuestJournalProvider, IDisposable
    {
        readonly RabbitHomeworldController m_World;
        public event Action Changed;

        public RabbitQuestJournalProvider(RabbitHomeworldController world)
        {
            m_World = world;
            if (m_World != null) m_World.StateChanged += NotifyChanged;
        }

        public void AppendEntries(List<PlanetQuestEntry> entries, LocalizationLanguage language)
        {
            if (m_World == null || m_World.Content == null) return;
            for (int i = 0; i < RabbitHomeworldRules.QuestCount; i++)
                if (TryGetEntry(i, language, out var entry)) entries.Add(entry);
        }

        public bool TryGetEntry(int questId, LocalizationLanguage language, out PlanetQuestEntry entry,
            RabbitQuestState minimumState = RabbitQuestState.Accepted)
        {
            entry = default;
            return m_World != null && m_World.GetQuestState(questId) >= minimumState &&
                TryDescribe(m_World.Content, questId, m_World.GetQuestState(questId), language, out entry, m_World.IsSnagon);
        }

        public static bool TryDescribe(RabbitHomeworldContent content, int questId, RabbitQuestState state,
            LocalizationLanguage language, out PlanetQuestEntry entry, bool snagon = false)
        {
            entry = default;
            if (content == null || questId < 0 || questId >= RabbitHomeworldRules.QuestCount ||
                state != RabbitQuestState.Accepted && state != RabbitQuestState.ObjectiveComplete) return false;
            bool report = state == RabbitQuestState.ObjectiveComplete;
            string key = report ? "quest_report" + questId : questId switch
            {
                0 => "quest_next_seeds",
                1 => "quest_next_part",
                _ => "quest_next_waymark"
            };
            entry = new PlanetQuestEntry(snagon ? "snagon" : "rabbit", questId, content.GetText("rabbit", language),
                content.GetText("shop" + questId, language), content.GetText(key, language),
                content.GetText(report ? "quest_state_report" : "quest_state_active", language),
                report ? PlanetQuestProgress.ReadyToReport : PlanetQuestProgress.Active);
            return true;
        }

        void NotifyChanged() => Changed?.Invoke();

        public void Dispose()
        {
            if (m_World != null) m_World.StateChanged -= NotifyChanged;
            Changed = null;
        }
    }
}
