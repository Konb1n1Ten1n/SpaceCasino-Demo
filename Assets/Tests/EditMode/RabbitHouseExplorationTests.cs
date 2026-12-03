using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using MessagePack;
using NUnit.Framework;
using SpaceCasino.RabbitHomeworld;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class RabbitHouseExplorationTests
{
    const string World = "Assets/Prefabs/RabbitHomeworld/RabbitHomeworld.prefab";

    [Test]
    public void SnagonRewardIsIndependentOfRabbitRewardAndCannotBeClaimedTwice()
    {
        int house = RabbitHouseRules.HouseCount;
        var data = new SaveData { StarChip = 100 };
        Assert.That(RabbitHouseRules.TryApply(data, 0, RabbitHouseProgressAction.CollectNormal, out _), Is.True);
        Assert.That(RabbitHouseRules.TryApply(data, house, RabbitHouseProgressAction.CollectSecret, out _), Is.False);
        Assert.That(RabbitHouseRules.TryApply(data, house, RabbitHouseProgressAction.RevealSecret, out _), Is.True);
        Assert.That(RabbitHouseRules.TryApply(data, house, RabbitHouseProgressAction.CollectSecret, out _), Is.True);
        var restored = MessagePackSerializer.Deserialize<SaveData>(MessagePackSerializer.Serialize(data));
        Assert.That(RabbitHouseRules.TryApply(restored, house, RabbitHouseProgressAction.CollectSecret, out _), Is.False);
        Assert.That(restored.StarChip, Is.EqualTo(130));
        Assert.That(restored.RabbitHouseClaimedRewards, Is.EquivalentTo(new[] { "rabbit-village-0/chips", "snagon-shelter-0/secret" }));
    }

    [Test]
    public void AllNineRewardsTotal120AndCannotBeClaimedAgainAfterSerialization()
    {
        var data = new SaveData { StarChip = 40 };
        for (int house = 0; house < 6; house++)
        {
            Assert.That(RabbitHouseRules.TryApply(data, house, RabbitHouseProgressAction.CollectNormal, out _), Is.True);
            if (!RabbitHouseRules.HasSecret(house)) continue;
            Assert.That(RabbitHouseRules.TryApply(data, house, RabbitHouseProgressAction.CollectSecret, out _), Is.False);
            Assert.That(RabbitHouseRules.TryApply(data, house, RabbitHouseProgressAction.RevealSecret, out _), Is.True);
            Assert.That(RabbitHouseRules.TryApply(data, house, RabbitHouseProgressAction.CollectSecret, out _), Is.True);
        }
        Assert.That(data.StarChip, Is.EqualTo(160));
        var restored = MessagePackSerializer.Deserialize<SaveData>(MessagePackSerializer.Serialize(data));
        for (int house = 0; house < 6; house++)
        {
            Assert.That(RabbitHouseRules.TryApply(restored, house, RabbitHouseProgressAction.CollectNormal, out _), Is.False);
            Assert.That(RabbitHouseRules.TryApply(restored, house, RabbitHouseProgressAction.CollectSecret, out _), Is.False);
        }
        Assert.That(restored.RabbitHouseClaimedRewards.Count, Is.EqualTo(9));
        Assert.That(restored.StarChip, Is.EqualTo(160));
        Assert.That(new SaveData().RabbitHouseClaimedRewards, Is.Null);
    }

    [Test]
    public void MissingOldFieldsAndSeparateSlotsRemainIndependent()
    {
        var old = MessagePackSerializer.Deserialize<SaveData>(new byte[] { 0x91, 6 });
        Assert.That(old.RabbitHouseClaimedRewards, Is.Null);
        var other = new SaveData();
        Assert.That(RabbitHouseRules.TryApply(old, 1, RabbitHouseProgressAction.ReadDiary, out _), Is.True);
        Assert.That(RabbitHouseRules.TryApply(old, 1, RabbitHouseProgressAction.RevealSecret, out _), Is.True);
        Assert.That(RabbitHouseRules.TryApply(old, 1, RabbitHouseProgressAction.CollectSecret, out _), Is.True);
        Assert.That(other.RabbitHouseReadDiaries, Is.Null);
        Assert.That(other.RabbitHouseRevealedSecrets, Is.Null);
        Assert.That(other.StarChip, Is.Zero);
        Assert.That(RabbitHouseRules.TryApply(other, -1, RabbitHouseProgressAction.CollectNormal, out _), Is.False);
        Assert.That(RabbitHouseRules.TryApply(other, 6, RabbitHouseProgressAction.CollectNormal, out _), Is.False);
        Assert.That(RabbitHouseRules.TryApply(other, 0, (RabbitHouseProgressAction)99, out _), Is.False);
    }

    [Test]
    public void OverflowDoesNotConsumeTheReward()
    {
        var data = new SaveData { StarChip = int.MaxValue - 5 };
        Assert.That(RabbitHouseRules.TryApply(data, 0, RabbitHouseProgressAction.CollectNormal, out _), Is.False);
        Assert.That(data.StarChip, Is.EqualTo(int.MaxValue - 5));
        Assert.That(data.RabbitHouseClaimedRewards, Is.Empty);
    }

    [Test]
    public void EighteenFloorsHaveCorrectScaleAndSixCompleteInteriors()
    {
        var world = AssetDatabase.LoadAssetAtPath<GameObject>(World);
        var floors = world.GetComponentsInChildren<RabbitHouseFloor>(true);
        Assert.That(floors.Length, Is.EqualTo(36));
        foreach (var floor in floors)
        {
            Assert.That(floor.Surface, Is.Not.Null);
            Assert.That(floor.Surface.isTrigger, Is.False);
            Assert.That(floor.TryGetComponent<MeshFilter>(out var mesh), Is.True);
            var box = new Bounds(floor.transform.TransformPoint(mesh.sharedMesh.vertices[0]), Vector3.zero);
            foreach (var vertex in mesh.sharedMesh.vertices) box.Encapsulate(floor.transform.TransformPoint(vertex));
            Assert.That(Mathf.Max(box.size.x, box.size.y, box.size.z), Is.LessThan(6));
            Assert.That(floor.Surface.name.Contains("Floor") || floor.Surface.name.Contains("Ramp"), Is.True);
        }
        var houses = Explorations();
        Assert.That(houses.Select(h => h.HouseId), Is.EquivalentTo(Enumerable.Range(0, 6)));
        foreach (var house in houses)
        {
            Assert.That(house.Content.Houses[house.HouseId].DiaryPages.Length, Is.EqualTo(3));
            Assert.That(house.NormalChips, Is.Not.Null);
            var targets = house.GetComponentsInChildren<RabbitHouseInteractable>(true);
            Assert.That(targets.Any(t => t.Kind == RabbitHouseInteractionKind.Diary), Is.True);
            Assert.That(targets.All(t => t.House == house), Is.True);
            Assert.That(targets.All(t => t.TryGetComponent<Collider>(out var collider) && collider.isTrigger), Is.True);
            var glow = house.Lamp.transform.parent.GetComponentsInChildren<Renderer>(true)
                .SelectMany(r => r.sharedMaterials).Single(m => m.name == "RHI_Glow");
            Assert.That(glow.IsKeywordEnabled("_EMISSION"), Is.True);
            if (house.HouseId == 5)
            {
                Assert.That(house.SecretDrawer, Is.Not.Null);
                Assert.That(house.SecretLid, Is.Null);
                Assert.That(targets.Count(t => t.Kind == RabbitHouseInteractionKind.Drawer), Is.EqualTo(3));
            }
        }
    }

    [Test]
    public void FloorAndRampSupportRadialRaysAcrossAllEighteenEntrances()
    {
        var root = PrefabUtility.LoadPrefabContents(World);
        try
        {
            Physics.SyncTransforms();
            var additions = root.GetComponentsInChildren<RabbitHouseFloor>(true).Select(f => f.transform.parent.parent).Distinct().ToArray();
            Assert.That(additions.Length, Is.EqualTo(18));
            foreach (var addition in additions)
            {
                var floors = addition.GetComponentsInChildren<RabbitHouseFloor>(true);
                foreach (float z in new[] { -2.8f, -2.2f, -1.6f, 0f, 1.4f })
                {
                    var p = addition.TransformPoint(new Vector3(0, 0, z));
                    var radial = (p - root.transform.position).normalized;
                    Assert.That(floors.Any(f => f.Surface.Raycast(new Ray(p + radial * 3, -radial), out _, 5)), Is.True, AnimationUtility.CalculateTransformPath(addition, root.transform) + " z=" + z);
                }
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void TransactionOnlyAwardsAfterSuccessfulStorageWrite(bool fail, bool guest)
    {
        var role = typeof(SpaceCasino.Network.MultiplayerSession).GetProperty("Role");
        var previousRole = role.GetValue(null);
        var storageField = typeof(SaveFileManager).GetField("_storage", BindingFlags.Static | BindingFlags.NonPublic);
        var previous = (ISaveStorage)storageField.GetValue(null);
        var root = new GameObject("RabbitHouseSaveTest"); root.SetActive(false);
        var chara = ScriptableObject.CreateInstance<CharaSO>(); chara.StarChip = 50;
        try
        {
            role.SetValue(null, guest ? SpaceCasino.Network.MultiplayerRole.Guest : SpaceCasino.Network.MultiplayerRole.None);
            var manager = root.AddComponent<SaveManager>();
            var data = new SaveData { StarChip = 50 };
            typeof(SaveManager).GetField("_currentSaveData", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(manager, data);
            typeof(SaveManager).GetField("_characterData", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(manager, chara);
            typeof(SaveManager).GetProperty("IsLoadCompleted").SetValue(manager, true);
            var storage = new MemoryStorage { Fail = fail }; SaveFileManager.SetStorage(storage);
            if (fail) LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(".*"));
            var result = typeof(SaveManager).GetMethod("CommitRabbitHouseProgressAsync").Invoke(manager,
                new object[] { 0, RabbitHouseProgressAction.CollectNormal });
            var awaiter = result.GetType().GetMethod("GetAwaiter").Invoke(result, null);
            Assert.That((bool)awaiter.GetType().GetProperty("IsCompleted").GetValue(awaiter), Is.True);
            bool success = (bool)awaiter.GetType().GetMethod("GetResult").Invoke(awaiter, null);
            Assert.That(success, Is.EqualTo(!fail));
            Assert.That(chara.StarChip, Is.EqualTo(fail ? 50 : 60));
            Assert.That(manager.HasRabbitHouseReward(0, false), Is.EqualTo(!fail));
            if (fail)
            {
                storage.Fail = false;
                Assert.That(Complete(manager, 0, RabbitHouseProgressAction.CollectNormal), Is.True);
                Assert.That(chara.StarChip, Is.EqualTo(60));
            }
            if (!fail)
            {
                var saved = MessagePackSerializer.Deserialize<SaveData>(SaveEncryption.VerifyDecryptDecompress(storage.Bytes));
                Assert.That(saved.StarChip, Is.EqualTo(60));
                Assert.That(saved.RabbitHouseClaimedRewards.Count, Is.EqualTo(1));
                Assert.That(Complete(manager, 0, RabbitHouseProgressAction.CollectNormal), Is.False);
                Assert.That(chara.StarChip, Is.EqualTo(60));
            }
        }
        finally { role.SetValue(null, previousRole); SaveFileManager.SetStorage(previous); Object.DestroyImmediate(root); Object.DestroyImmediate(chara); }
    }

    static bool Complete(SaveManager manager, int house, RabbitHouseProgressAction action)
    {
        var result = typeof(SaveManager).GetMethod("CommitRabbitHouseProgressAsync").Invoke(manager, new object[] { house, action });
        var awaiter = result.GetType().GetMethod("GetAwaiter").Invoke(result, null);
        Assert.That((bool)awaiter.GetType().GetProperty("IsCompleted").GetValue(awaiter), Is.True);
        return (bool)awaiter.GetType().GetMethod("GetResult").Invoke(awaiter, null);
    }

    [TestCase("IsSlotWriteBlocked")]
    [TestCase("IsTitleShowcaseSession")]
    [TestCase("IsCurrentSlotDeleted")]
    public void SuppressedSlotsCannotClaimOrWrite(string property)
    {
        var storageField = typeof(SaveFileManager).GetField("_storage", BindingFlags.Static | BindingFlags.NonPublic);
        var previous = (ISaveStorage)storageField.GetValue(null);
        var root = new GameObject("RabbitHouseBlockedSaveTest"); root.SetActive(false);
        var chara = ScriptableObject.CreateInstance<CharaSO>(); chara.StarChip = 50;
        try
        {
            var manager = root.AddComponent<SaveManager>();
            typeof(SaveManager).GetField("_currentSaveData", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(manager, new SaveData());
            typeof(SaveManager).GetField("_characterData", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(manager, chara);
            typeof(SaveManager).GetProperty("IsLoadCompleted").SetValue(manager, true);
            typeof(SaveManager).GetProperty(property).SetValue(manager, true);
            var storage = new MemoryStorage(); SaveFileManager.SetStorage(storage);
            Assert.That(Complete(manager, 0, RabbitHouseProgressAction.CollectNormal), Is.False);
            Assert.That(chara.StarChip, Is.EqualTo(50));
            Assert.That(manager.HasRabbitHouseReward(0, false), Is.False);
            Assert.That(storage.Bytes, Is.Null);
        }
        finally { SaveFileManager.SetStorage(previous); Object.DestroyImmediate(root); Object.DestroyImmediate(chara); }
    }

    [Test]
    public void TerrainAndAddedFloorsLeaveAllEighteenDoorwaysPassable()
    {
        var root = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(World));
        root.transform.position = Vector3.one * 10000;
        try
        {
            Physics.SyncTransforms();
            var terrain = root.GetComponentsInChildren<MeshCollider>(true).First(c => c.sharedMesh != null && c.sharedMesh.name.StartsWith("RH22"));
            var houses = root.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null && f.sharedMesh.name == "RH15_VillageHouse_COL").ToArray();
            Assert.That(houses.Length, Is.EqualTo(18));
            foreach (var house in houses)
            {
                var floors = house.transform.parent.GetComponentsInChildren<RabbitHouseFloor>(true);
                bool pathFits = false;
                for (int offset = -50; offset <= 50 && !pathFits; offset++)
                {
                    bool fits = true;
                    for (int step = -30; step <= 10 && fits; step++)
                    {
                        var p = house.transform.TransformPoint(new Vector3(offset * .01f, 0, step * .1f));
                        var normal = (p - root.transform.position).normalized;
                        var ray = new Ray(p + normal * 3, -normal);
                        Assert.That(terrain.Raycast(ray, out var hit, 6), Is.True);
                        float radius = (hit.point - root.transform.position).magnitude;
                        foreach (var floor in floors)
                            if (floor.Surface.Raycast(ray, out hit, 6)) radius = Mathf.Max(radius, (hit.point - root.transform.position).magnitude);
                        var body = root.transform.position + normal * (radius + 1.05f);
                        fits = !Physics.OverlapCapsule(body - normal * .6f, body + normal * .6f, .4f, 1 << 16,
                            QueryTriggerInteraction.Ignore).Any(c => c.name == "RH15_Wall_COL" && c.transform.IsChildOf(house.transform));
                    }
                    pathFits = fits;
                }
                Assert.That(pathFits, Is.True, AnimationUtility.CalculateTransformPath(house.transform, root.transform));
            }
        }
        finally { Object.DestroyImmediate(root); Physics.SyncTransforms(); }
    }

    [Test]
    public void LocalAtomicReplaceFailureKeepsThePreviousFile()
    {
        string directory = Path.Combine(Application.temporaryCachePath, "RabbitHouseAtomic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "slot.dat");
        byte[] original = { 1, 2, 3, 4 };
        try
        {
            File.WriteAllBytes(path, original);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            Assert.Catch(() => new LocalFileStorage().WriteAtomically(path, new byte[] { 9, 8, 7 }));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
            Assert.That(Directory.GetFiles(directory).Length, Is.EqualTo(1));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path); Directory.Delete(directory);
        }
    }

    [Test]
    public void DrawerSequenceOpensTheSupportedDrawerAndCollectsOnlyOnce()
    {
        var storageField = typeof(SaveFileManager).GetField("_storage", BindingFlags.Static | BindingFlags.NonPublic);
        var previous = (ISaveStorage)storageField.GetValue(null);
        var root = new GameObject("RabbitDrawerIntegrationTest"); root.SetActive(false);
        var chara = ScriptableObject.CreateInstance<CharaSO>(); chara.StarChip = 50;
        GameObject interior = null;
        try
        {
            var manager = root.AddComponent<SaveManager>();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(SaveManager).GetField("_currentSaveData", flags).SetValue(manager, new SaveData { StarChip = 50 });
            typeof(SaveManager).GetField("_characterData", flags).SetValue(manager, chara);
            typeof(SaveManager).GetProperty("IsLoadCompleted").SetValue(manager, true);
            var ui = root.AddComponent<UIcanvasCtrl>();
            typeof(UIcanvasCtrl).GetField("m_CurrentPlanetId", flags).SetValue(ui, GamePlanetId.RabbitHomeworld);
            var source = Explorations().Single(h => h.HouseId == 5);
            interior = Object.Instantiate(source.gameObject);
            interior.TryGetComponent<RabbitHouseInterior>(out var house);
            typeof(RabbitHouseInterior).GetField("m_Save", flags).SetValue(house, manager);
            typeof(RabbitHouseInterior).GetField("m_Ui", flags).SetValue(house, ui);
            var storage = new MemoryStorage(); SaveFileManager.SetStorage(storage);
            var targets = house.GetComponentsInChildren<RabbitHouseInteractable>(true);
            foreach (int index in new[] { 1, 0, 2 })
                Assert.That(CompleteInteraction(house, targets.Single(t => t.Kind == RabbitHouseInteractionKind.Drawer && t.Index == index)), Is.True);
            Assert.That(manager.HasRabbitHouseSecret(5), Is.False);
            foreach (int index in new[] { 0, 1, 2 })
                Assert.That(CompleteInteraction(house, targets.Single(t => t.Kind == RabbitHouseInteractionKind.Drawer && t.Index == index)), Is.True);
            Assert.That(manager.HasRabbitHouseSecret(5), Is.True);
            Assert.That(house.SecretDrawer.localPosition.z, Is.EqualTo(1.16f).Within(.001));
            var reward = targets.Single(t => t.Kind == RabbitHouseInteractionKind.SecretChips);
            Assert.That(reward.gameObject.activeSelf, Is.True);
            Assert.That(CompleteInteraction(house, reward), Is.True);
            Assert.That(CompleteInteraction(house, reward), Is.False);
            Assert.That(chara.StarChip, Is.EqualTo(70));
        }
        finally { SaveFileManager.SetStorage(previous); if (interior != null) Object.DestroyImmediate(interior); Object.DestroyImmediate(root); Object.DestroyImmediate(chara); }
    }

    static bool CompleteInteraction(RabbitHouseInterior house, RabbitHouseInteractable target)
    {
        var result = typeof(RabbitHouseInterior).GetMethod("InteractAsync").Invoke(house, new object[] { target });
        var awaiter = result.GetType().GetMethod("GetAwaiter").Invoke(result, null);
        Assert.That((bool)awaiter.GetType().GetProperty("IsCompleted").GetValue(awaiter), Is.True);
        return (bool)awaiter.GetType().GetMethod("GetResult").Invoke(awaiter, null);
    }

    [Test]
    public void OpenLidsClearShelvesAndTheCookingPotDoesNotOverlapTheDiaryOrReward()
    {
        var world = new GameObject("DedicatedHouseGeometryTests");
        try
        {
            foreach (var source in Explorations()) Object.Instantiate(source.gameObject, world.transform);
            var houses = world.GetComponentsInChildren<RabbitHouseInterior>(true);
            foreach (var house in houses.Where(h => h.SecretLid != null))
            {
                house.SecretLid.localRotation = Quaternion.Euler(25, 0, 0);
                float shelfBottom = house.transform.Find("Furniture").localPosition.y + .45f;
                Assert.That(VisualBounds(house, house.SecretLid.gameObject).max.y, Is.LessThan(shelfBottom));
            }
            var cook = houses.Single(h => h.HouseId == 4);
            cook.PotLid.localRotation = Quaternion.Euler(65, 0, 0);
            var potBounds = VisualBounds(cook, cook.PotLid.parent.gameObject);
            var diary = cook.GetComponentsInChildren<RabbitHouseInteractable>(true).Single(t => t.Kind == RabbitHouseInteractionKind.Diary);
            Assert.That(potBounds.Intersects(VisualBounds(cook, diary.gameObject)), Is.False);
            Assert.That(potBounds.Intersects(VisualBounds(cook, cook.NormalChips)), Is.False);
        }
        finally { Object.DestroyImmediate(world); }
    }

    static RabbitHouseInterior[] Explorations() => SpaceCasino.VisitHouses.VisitHouseCatalog.Load().Houses
        .Where(h => h.ExplorationId >= 0).Select(h => h.InteriorPrefab.GetComponentInChildren<RabbitHouseInterior>(true)).ToArray();

    static Bounds VisualBounds(RabbitHouseInterior house, GameObject item)
    {
        bool started = false; var bounds = new Bounds();
        foreach (var filter in item.GetComponentsInChildren<MeshFilter>(true))
            foreach (var vertex in filter.sharedMesh.vertices)
            {
                var p = house.transform.InverseTransformPoint(filter.transform.TransformPoint(vertex));
                if (!started) { bounds = new Bounds(p, Vector3.zero); started = true; }
                else bounds.Encapsulate(p);
            }
        Assert.That(started, Is.True); return bounds;
    }

    [UnityTest]
    public IEnumerator DestroyedRoomDoesNotBreakAPendingPersonalReward()
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var storageField = typeof(SaveFileManager).GetField("_storage", BindingFlags.Static | BindingFlags.NonPublic);
        var previousStorage = (ISaveStorage)storageField.GetValue(null);
        var root = new GameObject("RabbitHouseDestroyedPendingTest"); root.SetActive(false);
        var chara = ScriptableObject.CreateInstance<CharaSO>(); chara.StarChip = 50;
        GameObject interior = null;
        try
        {
            var manager = root.AddComponent<SaveManager>();
            typeof(SaveManager).GetField("_currentSaveData", flags).SetValue(manager, new SaveData { StarChip = 50 });
            typeof(SaveManager).GetField("_characterData", flags).SetValue(manager, chara);
            typeof(SaveManager).GetProperty("IsLoadCompleted").SetValue(manager, true);
            var ui = root.AddComponent<UIcanvasCtrl>();
            typeof(UIcanvasCtrl).GetField("m_CurrentPlanetId", flags).SetValue(ui, GamePlanetId.RabbitHomeworld);
            interior = Object.Instantiate(Explorations().Single(h => h.HouseId == 0).gameObject);
            interior.TryGetComponent<RabbitHouseInterior>(out var house);
            typeof(RabbitHouseInterior).GetField("m_Save", flags).SetValue(house, manager);
            typeof(RabbitHouseInterior).GetField("m_Ui", flags).SetValue(house, ui);
            var storage = new MemoryStorage(); SaveFileManager.SetStorage(storage);
            var tailField = typeof(SaveManager).GetField("_slotWriteTail", flags);
            var tail = Activator.CreateInstance(tailField.FieldType); tailField.SetValue(manager, tail);
            var target = house.GetComponentsInChildren<RabbitHouseInteractable>(true).Single(t => t.Kind == RabbitHouseInteractionKind.Chips);
            var result = typeof(RabbitHouseInterior).GetMethod("InteractAsync").Invoke(house, new object[] { target });
            var awaiter = result.GetType().GetMethod("GetAwaiter").Invoke(result, null);
            var completed = awaiter.GetType().GetProperty("IsCompleted");
            Assert.That(completed.GetValue(awaiter), Is.False);
            Object.DestroyImmediate(interior); interior = null;
            tailField.SetValue(manager, null); tail.GetType().GetMethod("TrySetResult", Type.EmptyTypes).Invoke(tail, null);
            for (int frame = 0; frame < 20 && !(bool)completed.GetValue(awaiter); frame++) yield return null;
            Assert.That(completed.GetValue(awaiter), Is.True);
            Assert.That(awaiter.GetType().GetMethod("GetResult").Invoke(awaiter, null), Is.True);
            Assert.That(chara.StarChip, Is.EqualTo(60));
            Assert.That(manager.HasRabbitHouseReward(0, false), Is.True);
            Assert.That(storage.Bytes, Is.Not.Null);
        }
        finally
        {
            SaveFileManager.SetStorage(previousStorage);
            if (interior != null) Object.DestroyImmediate(interior);
            Object.DestroyImmediate(root); Object.DestroyImmediate(chara);
        }
    }

    [UnityTest]
    public IEnumerator PendingWriteCannotTransferARewardToAnotherLoadedDataOrGuestRole()
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var role = typeof(SpaceCasino.Network.MultiplayerSession).GetProperty("Role");
        var previousRole = role.GetValue(null);
        var storageField = typeof(SaveFileManager).GetField("_storage", BindingFlags.Static | BindingFlags.NonPublic);
        var previousStorage = (ISaveStorage)storageField.GetValue(null);
        foreach (bool changeRole in new[] { false, true })
        {
            var root = new GameObject("RabbitHousePendingSaveTest"); root.SetActive(false);
            var chara = ScriptableObject.CreateInstance<CharaSO>(); chara.StarChip = 50;
            try
            {
                role.SetValue(null, SpaceCasino.Network.MultiplayerRole.None);
                var manager = root.AddComponent<SaveManager>();
                var dataField = typeof(SaveManager).GetField("_currentSaveData", flags);
                var original = new SaveData { StarChip = 50 };
                dataField.SetValue(manager, original);
                typeof(SaveManager).GetField("_characterData", flags).SetValue(manager, chara);
                typeof(SaveManager).GetProperty("IsLoadCompleted").SetValue(manager, true);
                var storage = new MemoryStorage(); SaveFileManager.SetStorage(storage);
                var tailField = typeof(SaveManager).GetField("_slotWriteTail", flags);
                var tail = Activator.CreateInstance(tailField.FieldType);
                tailField.SetValue(manager, tail);
                var result = typeof(SaveManager).GetMethod("CommitRabbitHouseProgressAsync").Invoke(manager,
                    new object[] { 0, RabbitHouseProgressAction.CollectNormal });
                var awaiter = result.GetType().GetMethod("GetAwaiter").Invoke(result, null);
                var completed = awaiter.GetType().GetProperty("IsCompleted");
                Assert.That(completed.GetValue(awaiter), Is.False);
                if (changeRole) role.SetValue(null, SpaceCasino.Network.MultiplayerRole.Guest);
                else dataField.SetValue(manager, new SaveData { StarChip = 900 });
                tailField.SetValue(manager, null);
                tail.GetType().GetMethod("TrySetResult", Type.EmptyTypes).Invoke(tail, null);
                for (int frame = 0; frame < 20 && !(bool)completed.GetValue(awaiter); frame++) yield return null;
                Assert.That(completed.GetValue(awaiter), Is.True);
                Assert.That(awaiter.GetType().GetMethod("GetResult").Invoke(awaiter, null), Is.False);
                Assert.That(chara.StarChip, Is.EqualTo(50));
                Assert.That(original.RabbitHouseClaimedRewards, Is.Null);
                Assert.That(storage.Bytes, Is.Null);
            }
            finally
            {
                role.SetValue(null, previousRole); SaveFileManager.SetStorage(previousStorage);
                Object.DestroyImmediate(root); Object.DestroyImmediate(chara);
            }
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void VisibleWoodFloorSurfacesStayAboveTerrainThroughoutAllRooms(bool renderedTerrain)
    {
        var root = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(World));
        try
        {
            var terrain = root.GetComponentsInChildren<MeshCollider>(true).First(c => c.sharedMesh != null && c.sharedMesh.name.StartsWith("RH22"));
            if (renderedTerrain)
            {
                var visibleTerrain = root.GetComponentsInChildren<MeshFilter>(true).Single(f => f.sharedMesh != null && f.sharedMesh.name == "RH22_Terrain_LOD0");
                var proxy = new GameObject("RenderedTerrainProbe"); proxy.transform.SetParent(visibleTerrain.transform, false);
                terrain = proxy.AddComponent<MeshCollider>(); terrain.sharedMesh = visibleTerrain.sharedMesh;
            }
            foreach (var house in root.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null && f.sharedMesh.name == "RH15_VillageHouse_COL"))
            {
                var floor = house.transform.parent.GetComponentsInChildren<RabbitHouseFloor>(true).Single(f => f.name == "Floor");
                floor.TryGetComponent<MeshFilter>(out var filter);
                var probe = new GameObject("WoodSurfaceProbe"); probe.transform.SetParent(floor.transform, false);
                var surface = probe.AddComponent<MeshCollider>(); surface.sharedMesh = filter.sharedMesh;
                Physics.SyncTransforms(); int hits = 0;
                for (int x = -14; x <= 14; x++)
                for (int z = -14; z <= 14; z++)
                {
                    var p = house.transform.TransformPoint(new Vector3(x * .1f, 0, z * .1f));
                    var normal = (p - root.transform.position).normalized;
                    var ray = new Ray(p + normal * 3, -normal);
                    Assert.That(terrain.Raycast(ray, out var groundHit, 6), Is.True);
                    if (!surface.Raycast(ray, out var woodHit, 6)) continue;
                    hits++;
                    float margin = (woodHit.point - root.transform.position).magnitude - (groundHit.point - root.transform.position).magnitude;
                    Assert.That(margin, Is.GreaterThanOrEqualTo(.005f), AnimationUtility.CalculateTransformPath(house.transform, root.transform) + " x=" + x + " z=" + z);
                }
                Assert.That(hits, Is.EqualTo(841));
            }
        }
        finally { Object.DestroyImmediate(root); }
    }

    sealed class MemoryStorage : ISaveStorage, IAtomicSaveStorage
    {
        public bool Fail; public byte[] Bytes;
        public void WriteAtomically(string path, byte[] data) => Write(path, data);
        public void Write(string path, byte[] data) { if (Fail) throw new IOException("Injected"); Bytes = data; }
        public Task WriteAsync(string path, byte[] data) { Write(path, data); return Task.CompletedTask; }
        public byte[] Read(string path) => Bytes;
        public Task<byte[]> ReadAsync(string path) => Task.FromResult(Bytes);
        public bool Exists(string path) => false;
        public void Delete(string path) { }
        public void Move(string a, string b) { }
        public string[] GetFiles(string a, string b) => Array.Empty<string>();
        public string[] GetDirectories(string path) => Array.Empty<string>();
        public void CreateDirectory(string path) { }
        public bool DirectoryExists(string path) => true;
        public void DeleteDirectory(string path, bool recursive) { }
    }
}
