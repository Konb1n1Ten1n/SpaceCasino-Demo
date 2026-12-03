using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using MessagePack;
using NUnit.Framework;
using SpaceCasino.NPC;
using SpaceCasino.Network;
using SpaceCasino.RabbitHomeworld;
using UnityEditor;
using UnityEngine;

public sealed class RabbitHomeworldTests
{
    [Test]
    public void SnagonProductsStayInTheMasterAndOutOfTheRegularShop()
    {
        var content = AssetDatabase.LoadAssetAtPath<RabbitHomeworldContent>("Assets/SOdata/SnagonHomeworld/Activities.asset");
        var master = AssetDatabase.LoadAssetAtPath<BuildObjectInventory>("Assets/SOdata/BuildObjectDataBase.asset");
        Assert.That(content, Is.Not.Null);
        Assert.That(content.Rabbit.NpcId, Is.EqualTo("npcid_snagon"));
        Assert.That(content.Products.Length, Is.EqualTo(9));
        foreach (var product in content.Products)
        {
            Assert.That(product.ExcludeFromShop, Is.True);
            Assert.That(master.BuildObjList.FindAll(item => item != null && item.DataIndex == product.DataIndex),
                Is.EqualTo(new[] { product }));
            Assert.That(product.BuildObjPrefab.TryGetComponent<BuildObjectCtrl>(out _), Is.True);
            Assert.That(product.BuildObjIcon, Is.Not.Null);
        }
    }

    [TestCase(2, false, false)]
    [TestCase(3, false, true)]
    [TestCase(4, false, true)]
    [TestCase(3, true, false)]
    [TestCase(4, true, false)]
    public void VisitUsesHighestStageAndProductEdition(int highest, bool demo, bool expected) =>
        Assert.That(RabbitHomeworldRules.CanVisit(highest, demo), Is.EqualTo(expected));

    [Test]
    public void OnlyReportUnlocksTheThirdProductAndEachShopIsIndependent()
    {
        var states = new[] { 2, 3, 1 };
        Assert.That(RabbitHomeworldRules.IsProductUnlocked(2, states), Is.False);
        Assert.That(RabbitHomeworldRules.IsProductUnlocked(5, states), Is.True);
        Assert.That(RabbitHomeworldRules.IsProductUnlocked(8, states), Is.False);
        foreach (int id in new[] { 0, 1, 3, 4, 6, 7 }) Assert.That(RabbitHomeworldRules.IsProductUnlocked(id, null), Is.True);
        foreach (int id in new[] { -1, 9, int.MaxValue }) Assert.That(RabbitHomeworldRules.IsProductUnlocked(id, states), Is.False);
    }
    [Test]
    public void RequestsCannotSkipObjectivesRepeatReportsOrUndoProgress()
    {
        for (int current = 0; current < 4; current++)
            for (int next = -1; next <= 4; next++)
                Assert.That(RabbitHomeworldRules.CanAdvance((RabbitQuestState)current, (RabbitQuestState)next),
                    Is.EqualTo(current < 3 && next == current + 1));
    }
    [Test]
    public void MissingAndMalformedOldQuestListsStayUnaccepted()
    {
        Assert.That(RabbitHomeworldRules.GetState(null, 0), Is.EqualTo(RabbitQuestState.NotAccepted));
        Assert.That(RabbitHomeworldRules.GetState(new[] { 3 }, 2), Is.EqualTo(RabbitQuestState.NotAccepted));
        Assert.That(RabbitHomeworldRules.GetState(new[] { -1, 4, int.MaxValue }, 1), Is.EqualTo(RabbitQuestState.NotAccepted));
    }
    [Test]
    public void TravelerIsAbsentBeforeUtcDeadlineAndReturnsAtTheDeadline()
    {
        const long now = 1790000000;
        long deadline = RabbitHomeworldRules.NextRespawnUnix(now);
        Assert.That(deadline - now, Is.EqualTo(3600));
        Assert.That(RabbitHomeworldRules.CanRespawn(deadline, deadline - 1), Is.False);
        Assert.That(RabbitHomeworldRules.CanRespawn(deadline, deadline), Is.True);
        Assert.That(RabbitHomeworldRules.CanRespawn(0, now), Is.True);
    }
    [Test]
    public void CatalogRejectsNegativeOutOfRangeAndWrongShopProductIds()
    {
        var content = ScriptableObject.CreateInstance<RabbitHomeworldContent>();
        var data = ScriptableObject.CreateInstance<BuildObjectData>();
        try
        {
            content.Products[0] = data;
            Assert.That(content.GetProduct(0, 0), Is.SameAs(data));
            Assert.That(content.GetProduct(1, 0), Is.Null);
            Assert.That(content.GetProduct(-1, -1), Is.Null);
            Assert.That(content.GetProduct(3, 9), Is.Null);
        }
        finally { UnityEngine.Object.DestroyImmediate(content); UnityEngine.Object.DestroyImmediate(data); }
    }
    [Test]
    public void ExistingNetworkLocationValuesStayCompatible()
    {
        Assert.That((byte)PlayerLocation.HomePlanet, Is.EqualTo(0));
        Assert.That((byte)PlayerLocation.CasinoPlanet, Is.EqualTo(1));
        Assert.That((byte)PlayerLocation.HouseInterior, Is.EqualTo(2));
        Assert.That((byte)PlayerLocation.RabbitHomeworld, Is.EqualTo(3));
    }
    [Test]
    public void RecruitmentAddsStaffWithoutChangingTheHomeSpawnCooldown()
    {
        var root = new GameObject("故郷勧誘の検証");
        try
        {
            var registry = root.AddComponent<NpcDataRegistry>();
            var data = registry.GetOrCreate("故郷勧誘の検証種族");
            data.CaptureTimestampUtc = 123456;
            data.CaptureCount = 2;
            registry.RegisterCapture(data.NpcId, updateNaturalSpawnCooldown: false);
            Assert.That(data.CaptureTimestampUtc, Is.EqualTo(123456));
            Assert.That(data.CaptureCount, Is.EqualTo(3));
            Assert.That(data.IsTired, Is.True);
            Assert.That(data.StaffRegistrationNumber, Is.GreaterThan(0));
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    [Test]
    public void SnagonRecruitmentKeepsAnExistingStaffShift()
    {
        var registryObject = new GameObject("スネーゴンの在籍検証");
        var worldObject = new GameObject("スネーゴンの勧誘検証");
        worldObject.SetActive(false);
        const System.Reflection.BindingFlags staticFields = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var registryField = typeof(NpcDataRegistry).GetField("_instance", staticFields);
        var originalRegistry = registryField.GetValue(null);
        try
        {
            var registry = registryObject.AddComponent<NpcDataRegistry>();
            registryField.SetValue(null, registry);
            var world = worldObject.AddComponent<RabbitHomeworldController>();
            world.WorldId = GamePlanetId.SnagonHomeworld;
            world.Content = AssetDatabase.LoadAssetAtPath<RabbitHomeworldContent>("Assets/SOdata/SnagonHomeworld/Activities.asset");
            Assert.That(world.CanRecruit, Is.True);
            var staff = registry.GetOrCreate("npcid_snagon");
            staff.CaptureCount = 1;
            staff.MiningStartTimestampUtc = 1234;
            staff.TotalWorkedSec = 300;
            staff.LifespanSec = 600;
            Assert.That(world.CanRecruit, Is.False);
            Assert.That(staff.MiningStartTimestampUtc, Is.EqualTo(1234));
            Assert.That(staff.TotalWorkedSec, Is.EqualTo(300));
            staff.TotalWorkedSec = 600;
            Assert.That(world.CanRecruit, Is.True);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(worldObject);
            UnityEngine.Object.DestroyImmediate(registryObject);
            registryField.SetValue(null, originalRegistry);
        }
    }
    [Test]
    public void NewSaveFieldsRoundTripWithoutChangingTheVersionOrKeys()
    {
        var save = new SaveData { RabbitHomeworldQuestStates = new List<int> { 1, 2, 3 },
            RabbitHomeworldTraveler0RespawnUnix = 1790003600, RabbitHomeworldTraveler1RespawnUnix = 1790007200,
            SnagonHomeworldQuestStates = new List<int> { 3, 0, 2 },
            SnagonHomeworldTravelerRespawnUnix = new long[] { 1790010800, 0 } };
        byte[] bytes = MessagePackSerializer.Serialize(save);
        var restored = MessagePackSerializer.Deserialize<SaveData>(bytes);
        Assert.That(restored.RabbitHomeworldQuestStates, Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(restored.RabbitHomeworldTraveler0RespawnUnix, Is.EqualTo(1790003600));
        Assert.That(restored.RabbitHomeworldTraveler1RespawnUnix, Is.EqualTo(1790007200));
        Assert.That(restored.SnagonHomeworldQuestStates, Is.EqualTo(new[] { 3, 0, 2 }));
        Assert.That(restored.SnagonHomeworldTravelerRespawnUnix, Is.EqualTo(new long[] { 1790010800, 0 }));
        Assert.That(SaveSystemConfig.SAVE_VERSION, Is.EqualTo(6));
        int[] keys = typeof(SaveData).GetMembers().Select(x => x.GetCustomAttributes(typeof(KeyAttribute), false)
            .Cast<KeyAttribute>().FirstOrDefault()?.IntKey).Where(x => x.HasValue).Select(x => x.Value).OrderBy(x => x).ToArray();
        // 20・21は既存の予約番号であり、故郷の追加でも埋めない。
        Assert.That(keys, Is.EqualTo(Enumerable.Range(0, 39).Where(key => key != 20 && key != 21)));
    }
    [Test]
    public void ThirtyOneFieldVersionSixSaveLoadsWithNoNativeProgress()
    {
        byte[] full = MessagePackSerializer.Serialize(new SaveData());
        var reader = new MessagePackReader(full);
        Assert.That(reader.ReadArrayHeader(), Is.EqualTo(39));
        var output = new ArrayBufferWriter<byte>(); var writer = new MessagePackWriter(output);
        writer.WriteArrayHeader(31);
        for (int i = 0; i < 31; i++) writer.WriteRaw(reader.ReadRaw());
        writer.Flush();
        var restored = MessagePackSerializer.Deserialize<SaveData>(output.WrittenMemory);
        for (int i = 0; i < 3; i++) Assert.That(RabbitHomeworldRules.GetState(restored.RabbitHomeworldQuestStates, i), Is.EqualTo(RabbitQuestState.NotAccepted));
        Assert.That(restored.RabbitHomeworldTraveler0RespawnUnix, Is.Zero);
        Assert.That(restored.RabbitHomeworldTraveler1RespawnUnix, Is.Zero);
        Assert.That(restored.SnagonHomeworldQuestStates, Is.Null);
        Assert.That(restored.SnagonHomeworldTravelerRespawnUnix, Is.Null);
    }
}
