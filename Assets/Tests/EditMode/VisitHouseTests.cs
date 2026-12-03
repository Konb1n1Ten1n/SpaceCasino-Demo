using System;
using System.Linq;
using NUnit.Framework;
using SpaceCasino.Network;
using SpaceCasino.RabbitHomeworld;
using SpaceCasino.VisitHouses;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class VisitHouseTests
{
    [Test]
    public void SnagonRoomsHaveSeparateExplorationAndWorkingDoorPivots()
    {
        var world = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/SnagonHomeworld/SnagonHomeworld.prefab");
        Assert.That(world, Is.Not.Null);
        var doors = world.GetComponentsInChildren<VisitHouseDoor>(true).ToDictionary(door => door.HouseKey);
        var rooms = VisitHouseCatalog.Load().Houses.Where(house => house.Planet == GamePlanetId.SnagonHomeworld).ToArray();
        Assert.That(rooms.Length, Is.EqualTo(6));
        Assert.That(rooms.Select(definition => definition.InteriorPrefab.GetComponentsInChildren<RabbitHouseInterior>(true).Single().HouseId),
            Is.EquivalentTo(Enumerable.Range(RabbitHouseRules.HouseCount, RabbitHouseRules.HouseCount)));
        foreach (var definition in rooms)
        {
            Assert.That(doors[definition.Key].Leaf, Is.Not.Null);
            Assert.That(definition.InteriorPrefab.TryGetComponent<VisitHouseRoom>(out var room), Is.True);
            Assert.That(room.GetComponentsInChildren<VisitHouseDoor>(true).Single().Leaf, Is.Not.Null);
            Assert.That(room.Exploration.WorldId, Is.EqualTo(GamePlanetId.SnagonHomeworld));
            Assert.That(room.Exploration.Definition.DiaryPages.All(page => page.translations.Count == 5), Is.True);
            Assert.That(room.Exploration.SecretChips != null, Is.EqualTo(RabbitHouseRules.HasSecret(room.Exploration.HouseId)));
        }
    }

    [Test]
    public void RadioTeardownPreservesOtherRadioAndCinematicBgmAttenuation()
    {
        var root = new GameObject("VisitRadioMixTest"); root.SetActive(false);
        try
        {
            var audio = root.AddComponent<AudioManager>();
            var source = root.AddComponent<AudioSource>();
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            typeof(AudioManager).GetField("m_BgmSource", flags).SetValue(audio, source);
            typeof(AudioManager).GetField("m_MasterVolume", flags).SetValue(audio, .4f);
            typeof(AudioManager).GetField("m_BgmVolume", flags).SetValue(audio, .3f);
            audio.DuckBgm(.5f, 0);
            audio.SetVisitHouseRadioActive(101, true);
            audio.SetVisitHouseRadioActive(102, true);
            audio.SetVisitHouseRadioActive(101, false);
            Assert.That(source.volume, Is.EqualTo(.009f).Within(.00001f));
            audio.DuckBgm(.25f, 0);
            audio.SetVisitHouseRadioActive(102, false);
            Assert.That(source.volume, Is.EqualTo(.03f).Within(.00001f));
            audio.SetVisitHouseRadioActive(102, false);
            Assert.That(source.volume, Is.EqualTo(.03f).Within(.00001f));
            Assert.That(audio.BgmVolume, Is.EqualTo(.3f));
            Assert.That(audio.MasterVolume, Is.EqualTo(.4f));
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void DestroyedOccupiedRoomStillRestoresTheOutdoorCameraAndClearsVisitState()
    {
        var root = new GameObject("DestroyedVisitTest"); root.SetActive(false);
        var target = new GameObject("DestroyedVisitReturn");
        var roomRoot = new GameObject("DestroyedVisitRoom"); roomRoot.SetActive(false);
        float oldLod = QualitySettings.lodBias;
        try
        {
            var ui = root.AddComponent<UIcanvasCtrl>();
            var camera = root.AddComponent<Home_CameraMoveCtrl>();
            var room = roomRoot.AddComponent<VisitHouseRoom>();
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var saved = new Home_CameraMoveCtrl.PlanetStandpoint(target.transform, Quaternion.identity, -30, 43.8f, 0);
            typeof(UIcanvasCtrl).GetProperty(nameof(UIcanvasCtrl.ActiveVisitHouse)).SetValue(ui, room);
            typeof(UIcanvasCtrl).GetField("m_HasVisitHouseState", flags).SetValue(ui, true);
            typeof(UIcanvasCtrl).GetField("m_VisitHouseReturn", flags).SetValue(ui, saved);
            typeof(UIcanvasCtrl).GetField("m_Home_CameraMoveCtrl", flags).SetValue(ui, camera);
            var entrance = target.AddComponent<VisitHouseDoor>();
            entrance.Leaf = new GameObject("DoorLeaf").transform;
            entrance.Leaf.SetParent(target.transform, false);
            entrance.SetOpenImmediate(true);
            typeof(UIcanvasCtrl).GetField("m_VisitHouseEntrance", flags).SetValue(ui, entrance);
            typeof(Home_CameraMoveCtrl).GetField("m_VisitHouseRoom", flags).SetValue(camera, room);
            root.transform.position = new Vector3(24, -1022, 0);
            Object.DestroyImmediate(roomRoot);
            ui.ForceExitVisitHouse();
            Assert.That(ReferenceEquals(ui.ActiveVisitHouse, null), Is.True);
            Assert.That(ReferenceEquals(typeof(Home_CameraMoveCtrl).GetField("m_VisitHouseRoom", flags).GetValue(camera), null), Is.True);
            Assert.That(Vector3.Distance(camera.transform.position, target.transform.position), Is.EqualTo(43.8f).Within(.0001f));
            Assert.That(ui.IsVisitHouseTransitioning, Is.False);
            Assert.That(Quaternion.Angle(entrance.Leaf.localRotation, Quaternion.identity), Is.LessThan(.01f));
            Assert.DoesNotThrow(ui.ForceExitVisitHouse);
        }
        finally
        {
            QualitySettings.lodBias = oldLod;
            if (roomRoot != null) Object.DestroyImmediate(roomRoot);
            Object.DestroyImmediate(root); Object.DestroyImmediate(target);
        }
    }

    [Test]
    public void SettingsChangesKeepTheOccupiedVisitCameraPositionAndOrientation()
    {
        var root = new GameObject("VisitSettingsTest"); root.SetActive(false);
        var settings = ScriptableObject.CreateInstance<CameraSetting>();
        settings.MinDistance = 55; settings.MaxDistance = 75;
        try
        {
            var manager = root.AddComponent<CameraManager>(); manager.HomeCameraSettings = settings;
            var camera = root.AddComponent<Home_CameraMoveCtrl>();
            var room = root.AddComponent<VisitHouseRoom>();
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            typeof(Home_CameraMoveCtrl).GetField("m_VisitHouseRoom", flags).SetValue(camera, room);
            typeof(Home_CameraMoveCtrl).GetField("m_DistanceInitialized", flags).SetValue(camera, true);
            typeof(Home_CameraMoveCtrl).GetField("m_Distance", flags).SetValue(camera, 43.8f);
            root.transform.SetPositionAndRotation(new Vector3(24, -1022.2f, -1.5f), Quaternion.Euler(15, 27, 0));
            Vector3 position = root.transform.position; Quaternion rotation = root.transform.rotation;
            manager.MouseSensitivity = 3.25f; manager.GamepadLookSensitivity = 1.75f;
            typeof(Home_CameraMoveCtrl).GetMethod("ApplySettings", flags).Invoke(camera, new object[] { manager });
            Assert.That(camera.transform.position, Is.EqualTo(position));
            Assert.That(Quaternion.Angle(camera.transform.rotation, rotation), Is.LessThan(.001f));
            Assert.That(camera.CaptureStandpoint().Distance, Is.EqualTo(43.8f));
        }
        finally { Object.DestroyImmediate(root); Object.DestroyImmediate(settings); }
    }

    [Test]
    public void VisitingPlanetReturnPreservesRadiusBelowTheHomeZoomLimit()
    {
        var root = new GameObject("VisitReturnTest"); root.SetActive(false);
        var target = new GameObject("VisitReturnPlanet");
        float oldLod = QualitySettings.lodBias;
        try
        {
            var camera = root.AddComponent<Home_CameraMoveCtrl>();
            target.transform.position = new Vector3(-190, 110, 0);
            var saved = new Home_CameraMoveCtrl.PlanetStandpoint(target.transform, Quaternion.identity, -30, 43.8f, 0);
            camera.RestoreVisitHouseStandpoint(saved);
            Assert.That(camera.CaptureStandpoint().Distance, Is.EqualTo(43.8f));
            Assert.That(Vector3.Distance(camera.transform.position, target.transform.position), Is.EqualTo(43.8f).Within(.0001f));
            Assert.That(camera.CaptureStandpoint().Target, Is.SameAs(target.transform));
            Assert.That(camera.CaptureStandpoint().Pitch, Is.EqualTo(-30));
        }
        finally { QualitySettings.lodBias = oldLod; Object.DestroyImmediate(root); Object.DestroyImmediate(target); }
    }

    [Test]
    public void CatalogBindsTwentyFourUniqueRoomsAndPreservesExplorationIds()
    {
        var catalog = VisitHouseCatalog.Load();
        Assert.That(catalog, Is.Not.Null);
        Assert.That(catalog.Houses.Length, Is.EqualTo(24));
        Assert.That(catalog.Houses.Select(h => h.Key).Distinct().Count(), Is.EqualTo(24));
        Assert.That(catalog.Houses.Count(h => h.Planet == GamePlanetId.RabbitHomeworld), Is.EqualTo(18));
        Assert.That(catalog.Houses.Count(h => h.Planet == GamePlanetId.SnagonHomeworld), Is.EqualTo(6));
        Assert.That(catalog.Houses.Where(h => h.ExplorationId >= 0).Select(h => h.ExplorationId), Is.EquivalentTo(Enumerable.Range(0, 6)));
        foreach (var definition in catalog.Houses)
        {
            Assert.That(definition.Slot.magnitude, Is.LessThan(2000));
            Assert.That(definition.InteriorPrefab.TryGetComponent<VisitHouseRoom>(out var room), Is.True);
            Assert.That(room.HouseKey, Is.EqualTo(definition.Key));
            Assert.That(room.Spawn, Is.Not.Null);
            Assert.That(room.FloorSize, Is.EqualTo(definition.FloorSize));
            Assert.That(room.GetComponentsInChildren<VisitHouseDoor>(true).Single().HouseKey, Is.EqualTo(definition.Key));
            Assert.That(room.GetComponentsInChildren<VisitHouseDoor>(true).Single().IsExit, Is.True);
            foreach (var other in catalog.Houses.Where(h => h.Key != definition.Key))
                Assert.That(Vector3.Distance(definition.Slot, other.Slot), Is.GreaterThan(12));
        }
        Assert.That((int)PlayerLocation.HouseInterior, Is.EqualTo(2));
        Assert.That((int)PlayerLocation.SnagonHomeworld, Is.EqualTo(4));
        Assert.That((int)PlayerLocation.VisitHouseInterior, Is.EqualTo(5));
    }

    [Test]
    public void OnlyEightRabbitHouseholdsHaveFourteenPresentationResidents()
    {
        var houses = VisitHouseCatalog.Load().Houses;
        Assert.That(houses.Count(h => h.InteriorPrefab.GetComponentsInChildren<VisitHouseResident>(true).Length > 0), Is.EqualTo(8));
        var residents = houses.SelectMany(h => h.InteriorPrefab.GetComponentsInChildren<VisitHouseResident>(true)).ToArray();
        Assert.That(residents.Length, Is.EqualTo(14));
        Assert.That(residents.Select(r => r.IndividualId).Distinct().Count(), Is.EqualTo(14));
        Assert.That(houses.Where(h => h.Planet == GamePlanetId.SnagonHomeworld).All(h => h.InteriorPrefab.GetComponentsInChildren<VisitHouseResident>(true).Length == 0), Is.True);
        foreach (var resident in residents)
        {
            Assert.That(resident.GetComponentsInChildren<SpaceCasino.NPC.NPCBrain>(true), Is.Empty);
            Assert.That(resident.GetComponentsInChildren<SpaceCasino.NPC.SphericalMovement>(true), Is.Empty);
            Assert.That(resident.Animator, Is.Not.Null);
            Assert.That(resident.Data, Is.Not.Null);
            Assert.That(resident.Animator.runtimeAnimatorController, Is.Not.Null);
        }
    }

    [Test]
    public void ResidentFacingRemainsContinuousAtEveryMovementBoundary()
    {
        var go = new GameObject("FacingFixture");
        try
        {
            var resident = go.AddComponent<VisitHouseResident>();
            resident.FacingYaw = 170; resident.Offset = new Vector3(.25f, 0, .2f);
            var method = typeof(VisitHouseResident).GetMethod("CalculateFacingYaw", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            foreach (float boundary in new[] { 0f, 6f, 7f, 10f, 11f, 16f, 17f, 20f, 21f, 22f })
            {
                float before = (float)method.Invoke(resident, new object[] { (double)boundary - .001, boundary - .001f });
                float after = (float)method.Invoke(resident, new object[] { (double)boundary + .001, boundary + .001f });
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(before, after)), Is.LessThan(1), boundary.ToString());
            }
        }
        finally { Object.DestroyImmediate(go); }
    }

    [Test]
    public void ChildGeometryStaysNearItsOriginalSkeletonAndHasVisibleFaceParts()
    {
        var child = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/VisitHouses/ResidentChild.prefab");
        var adult = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/VisitHouses/ResidentAdult.prefab");
        foreach (var renderer in child.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var reference = adult.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(r => r.name == renderer.name);
            Assert.That(renderer.sharedMesh.bounds.center.magnitude, Is.LessThan(3), renderer.name);
            Assert.That(renderer.sharedMesh.bounds.size.magnitude, Is.InRange(.03f, 3f), renderer.name);
            var vertices = renderer.sharedMesh.vertices;
            var actual = new Bounds(vertices[0], Vector3.zero);
            foreach (var vertex in vertices) actual.Encapsulate(vertex);
            Assert.That(actual.center.magnitude, Is.LessThan(3), renderer.name);
            Assert.That(Vector3.Distance(actual.center, renderer.sharedMesh.bounds.center), Is.LessThan(.001f), renderer.name);
            Assert.That(renderer.bones.Select(b => b.name), Is.EqualTo(reference.bones.Select(b => b.name)));
            Assert.That(renderer.sharedMesh.bindposes, Is.EqualTo(reference.sharedMesh.bindposes));
        }
        var instance = Object.Instantiate(child, new Vector3(500, -1024, 500), Quaternion.Euler(0, 170, 0));
        try
        {
            instance.transform.localScale = Vector3.one * .65f;
            var animator = instance.GetComponentInChildren<Animator>(true);
            var resident = VisitHouseCatalog.Load().Houses.First(h => h.ExplorationId == 4)
                .InteriorPrefab.GetComponentsInChildren<VisitHouseResident>(true).Last();
            foreach (int state in new[] { resident.IdleStateHash, resident.WalkStateHash })
            foreach (float phase in new[] { 0f, .3f, .7f })
            {
                animator.Play(state, 0, phase); animator.Update(0);
                foreach (var renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var baked = new Mesh();
                    try { renderer.BakeMesh(baked); Assert.That(baked.bounds.center.magnitude, Is.LessThan(3), renderer.name); }
                    finally { Object.DestroyImmediate(baked); }
                }
            }
        }
        finally { Object.DestroyImmediate(instance); }
    }

    [Test]
    public void AllDoorsAreSolidAndBelongToTheirCorrectPlanet()
    {
        foreach (var path in new[] { "Assets/Prefabs/RabbitHomeworld/RabbitHomeworld.prefab", "Assets/Resources/SnagonHomeworld/SnagonHomeworld.prefab" })
        {
            var world = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var doors = world.GetComponentsInChildren<VisitHouseDoor>(true);
            Assert.That(doors.Length, Is.EqualTo(path.Contains("Snagon") ? 6 : 18));
            Assert.That(world.GetComponentsInChildren<RabbitHouseInterior>(true), Is.Empty);
            foreach (var door in doors)
            {
                Assert.That(door.IsExit, Is.False);
                Assert.That(VisitHouseCatalog.Load().Find(door.HouseKey).Planet, Is.EqualTo(door.Planet));
                Assert.That(door.TryGetComponent<BoxCollider>(out var collider), Is.True);
                Assert.That(collider.isTrigger, Is.False);
                Assert.That(door.gameObject.layer, Is.EqualTo(16));
            }
        }
    }

    [Test]
    public void DedicatedRoomsHaveContinuousFloorsAndClearEntrySpawns()
    {
        foreach (var definition in VisitHouseCatalog.Load().Houses)
        {
            var room = Object.Instantiate(definition.InteriorPrefab, definition.Slot, Quaternion.identity);
            try
            {
                Physics.SyncTransforms();
                var shell = room.GetComponentsInChildren<MeshCollider>(true).Single();
                foreach (var point in new[] { new Vector3(0, 1, 0), new Vector3(-1, 1, -1), new Vector3(1, 1, 1) })
                {
                    var ray = new Ray(room.transform.TransformPoint(point), Vector3.down);
                    Assert.That(shell.Raycast(ray, out var hit, 2), Is.True, definition.Key);
                    Assert.That(Mathf.Abs(room.transform.InverseTransformPoint(hit.point).y), Is.LessThan(.011f));
                }
                room.TryGetComponent<VisitHouseRoom>(out var data);
                Vector3 foot = data.Spawn.position;
                Assert.That(Physics.OverlapCapsule(foot + Vector3.up * .23f, foot + Vector3.up * 1.62f, .2f, 1 << 16,
                    QueryTriggerInteraction.Ignore).Any(c => c.transform.IsChildOf(room.transform)), Is.False, definition.Key);
                foreach (var direction in new[] { Vector3.left, Vector3.right, Vector3.forward, Vector3.back, Vector3.up })
                    Assert.That(room.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger).Any(c =>
                        c.Raycast(new Ray(room.transform.position + Vector3.up * 1.8f, direction), out _, 10)), Is.True, definition.Key + direction);
            }
            finally { Object.DestroyImmediate(room); }
        }
    }
}
