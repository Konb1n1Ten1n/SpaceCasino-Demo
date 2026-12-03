using System;
using System.Collections.Generic;
using NUnit.Framework;
using SpaceCasino.Network;
using SpaceCasino.PlanetQuests;
using SpaceCasino.RabbitHomeworld;
using TextImport;
using UnityEditor;
using UnityEngine;

public sealed class PlanetQuestJournalTests
{
    sealed class Provider : IPlanetQuestJournalProvider
    {
        public event Action Changed;
        public string Planet;
        public int Count;
        public void AppendEntries(List<PlanetQuestEntry> entries, LocalizationLanguage language)
        {
            for (int i = 0; i < Count; i++) entries.Add(new PlanetQuestEntry(Planet, i, Planet,
                "Issuer", language.ToString(), "Active", PlanetQuestProgress.Active));
        }
        public void Change(int count) { Count = count; Changed?.Invoke(); }
    }

    [Test]
    public void JournalCombinesPlanetsRefreshesFromSourceAndUnsubscribesOnDispose()
    {
        using var journal = new PlanetQuestJournal();
        var first = new Provider { Planet = "first", Count = 2 };
        var second = new Provider { Planet = "second", Count = 1 };
        journal.Add(first);
        journal.Add(first);
        journal.Add(second);
        Assert.That(journal.Read(LocalizationLanguage.JP).Count, Is.EqualTo(3));
        int changes = 0;
        journal.Changed += () => changes++;
        first.Change(0);
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(journal.Read(LocalizationLanguage.EN)[0].NextAction, Is.EqualTo("EN"));
        journal.Dispose();
        second.Change(3);
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(journal.Read(LocalizationLanguage.EN), Is.Empty);
    }

    [TestCase(RabbitQuestState.NotAccepted, false)]
    [TestCase(RabbitQuestState.Accepted, true)]
    [TestCase(RabbitQuestState.ObjectiveComplete, true)]
    [TestCase(RabbitQuestState.Reported, false)]
    public void RabbitShowsOnlyCurrentTasksAndSuppliesActionAndIssuerInEveryLanguage(RabbitQuestState state, bool visible)
    {
        var content = AssetDatabase.LoadAssetAtPath<RabbitHomeworldContent>("Assets/SOdata/RabbitHomeworld/RabbitHomeworldContent.asset");
        foreach (LocalizationLanguage language in Enum.GetValues(typeof(LocalizationLanguage)))
            for (int i = 0; i < RabbitHomeworldRules.QuestCount; i++)
            {
                Assert.That(RabbitQuestJournalProvider.TryDescribe(content, i, state, language, out var entry), Is.EqualTo(visible));
                if (!visible) continue;
                Assert.That(entry.PlanetName, Is.Not.Empty);
                Assert.That(entry.Issuer, Is.EqualTo(content.GetText("shop" + i, language)));
                Assert.That(entry.NextAction, Is.Not.Empty);
                Assert.That(entry.Status, Is.Not.Empty);
                Assert.That(entry.Progress, Is.EqualTo(state == RabbitQuestState.ObjectiveComplete ?
                    PlanetQuestProgress.ReadyToReport : PlanetQuestProgress.Active));
                if (state == RabbitQuestState.ObjectiveComplete)
                    Assert.That(entry.NextAction, Is.EqualTo(content.GetText("quest_report" + i, language)));
                Assert.That(PlanetQuestJournalView.FormatEntry(entry), Does.Contain(entry.NextAction));
            }
    }

    [Test]
    public void GuestJournalUsesHostSnapshotsAndIgnoresStaleRevisions()
    {
        Assert.That(MultiplayerSession.Role, Is.EqualTo(MultiplayerRole.None));
        var root = new GameObject("GuestQuestJournalTest");
        root.SetActive(false);
        try
        {
            var world = root.AddComponent<RabbitHomeworldController>();
            world.Content = AssetDatabase.LoadAssetAtPath<RabbitHomeworldContent>(
                "Assets/SOdata/RabbitHomeworld/RabbitHomeworldContent.asset");
            using var provider = new RabbitQuestJournalProvider(world);
            using var journal = new PlanetQuestJournal();
            journal.Add(provider);
            int changes = 0;
            journal.Changed += () => changes++;
            MultiplayerSession.BeginGuest(7);
            world.ApplyHostSnapshot(1, 3, new[] { 1, 2, 3 }, 0, 0, new string[5]);
            var entries = journal.Read(LocalizationLanguage.EN);
            Assert.That(entries.Count, Is.EqualTo(2));
            Assert.That(entries[0].Progress, Is.EqualTo(PlanetQuestProgress.Active));
            Assert.That(entries[1].Progress, Is.EqualTo(PlanetQuestProgress.ReadyToReport));
            Assert.That(entries[1].NextAction, Is.EqualTo(world.Content.GetText("quest_report1", LocalizationLanguage.EN)));
            Assert.That(changes, Is.EqualTo(1));
            world.ApplyHostSnapshot(1, 3, new[] { 3, 3, 3 }, 0, 0, new string[5]);
            Assert.That(journal.Read(LocalizationLanguage.EN).Count, Is.EqualTo(2));
            Assert.That(changes, Is.EqualTo(1));
            world.ApplyHostSnapshot(2, 3, new[] { 3, 3, 3 }, 0, 0, new string[5]);
            Assert.That(journal.Read(LocalizationLanguage.EN), Is.Empty);
            Assert.That(changes, Is.EqualTo(2));
            Assert.That(world.TryAct(RabbitWorldAction.AcceptQuest, 0), Is.False);
        }
        finally
        {
            MultiplayerSession.End();
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void DelayedGuestSnapshotPublishesGuidanceOnlyAfterTheSuccessfulActionState()
    {
        Assert.That(MultiplayerSession.Role, Is.EqualTo(MultiplayerRole.None));
        var root = new GameObject("DelayedGuestGuidanceTest");
        root.SetActive(false);
        try
        {
            var world = root.AddComponent<RabbitHomeworldController>();
            world.Content = AssetDatabase.LoadAssetAtPath<RabbitHomeworldContent>(
                "Assets/SOdata/RabbitHomeworld/RabbitHomeworldContent.asset");
            using var provider = new RabbitQuestJournalProvider(world);
            MultiplayerSession.BeginGuest(7);
            world.ApplyHostSnapshot(1, 3, new[] { 0, 0, 0 }, 0, 0, new string[5]);
            RabbitQuestState expected = RabbitQuestState.Accepted;
            string guidance = string.Empty;
            void Refresh() => guidance = provider.TryGetEntry(0, LocalizationLanguage.EN, out var entry, expected)
                ? entry.NextAction : string.Empty;
            provider.Changed += Refresh;
            Refresh();
            Assert.That(guidance, Is.Empty);
            world.ApplyHostSnapshot(2, 3, new[] { 1, 0, 0 }, 0, 0, new string[5]);
            Assert.That(guidance, Is.EqualTo(world.Content.GetText("quest_next_seeds", LocalizationLanguage.EN)));
            expected = RabbitQuestState.ObjectiveComplete;
            Refresh();
            Assert.That(guidance, Is.Empty);
            world.ApplyHostSnapshot(3, 3, new[] { 2, 0, 0 }, 0, 0, new string[5]);
            Assert.That(guidance, Is.EqualTo(world.Content.GetText("quest_report0", LocalizationLanguage.EN)));
            world.ApplyHostSnapshot(4, 3, new[] { 3, 0, 0 }, 0, 0, new string[5]);
            Assert.That(guidance, Is.Empty);
        }
        finally
        {
            MultiplayerSession.End();
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    [TestCase(-1)]
    [TestCase(3)]
    public void InvalidQuestIdsAreNotInvented(int id)
    {
        var content = AssetDatabase.LoadAssetAtPath<RabbitHomeworldContent>("Assets/SOdata/RabbitHomeworld/RabbitHomeworldContent.asset");
        Assert.That(RabbitQuestJournalProvider.TryDescribe(content, id, RabbitQuestState.Accepted,
            LocalizationLanguage.JP, out _), Is.False);
    }
}
