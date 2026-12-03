using System;
using System.Collections.Generic;
using TextImport;

namespace SpaceCasino.PlanetQuests
{
    public enum PlanetQuestProgress { Active, ReadyToReport }

    public readonly struct PlanetQuestEntry
    {
        public readonly string PlanetId;
        public readonly int QuestId;
        public readonly string PlanetName;
        public readonly string Issuer;
        public readonly string NextAction;
        public readonly string Status;
        public readonly PlanetQuestProgress Progress;

        public PlanetQuestEntry(string planetId, int questId, string planetName, string issuer,
            string nextAction, string status, PlanetQuestProgress progress)
        {
            PlanetId = planetId;
            QuestId = questId;
            PlanetName = planetName;
            Issuer = issuer;
            NextAction = nextAction;
            Status = status;
            Progress = progress;
        }
    }

    public interface IPlanetQuestJournalProvider
    {
        event Action Changed;
        void AppendEntries(List<PlanetQuestEntry> entries, LocalizationLanguage language);
    }

    public sealed class PlanetQuestJournal : IDisposable
    {
        readonly List<IPlanetQuestJournalProvider> m_Providers = new();
        public event Action Changed;

        public void Add(IPlanetQuestJournalProvider provider)
        {
            if (provider == null || m_Providers.Contains(provider)) return;
            m_Providers.Add(provider);
            provider.Changed += NotifyChanged;
            NotifyChanged();
        }

        public List<PlanetQuestEntry> Read(LocalizationLanguage language)
        {
            var entries = new List<PlanetQuestEntry>();
            foreach (var provider in m_Providers) provider.AppendEntries(entries, language);
            return entries;
        }

        void NotifyChanged() => Changed?.Invoke();

        public void Dispose()
        {
            foreach (var provider in m_Providers) provider.Changed -= NotifyChanged;
            m_Providers.Clear();
            Changed = null;
        }
    }
}
