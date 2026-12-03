using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SpaceCasino.RabbitHomeworld;
using SpaceCasino.SnagonHomeworld;
using SpaceCasino.VisitHouses;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class VisitHouseDoorCollisionTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [TestCase(false)]
    [TestCase(true)]
    public void EveryOwnedExteriorDoorBlocksTheActualNativeWalkingPredicate(bool snow)
    {
        string path = snow ? "Assets/Resources/SnagonHomeworld/SnagonHomeworld.prefab" : "Assets/Prefabs/RabbitHomeworld/RabbitHomeworld.prefab";
        var sources = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponentsInChildren<VisitHouseDoor>(true);
        Assert.That(sources.Length, Is.EqualTo(snow ? 6 : 18));
        var root = new GameObject("VisitDoorCollisionTest"); root.SetActive(false);
        root.transform.position = Vector3.one * 10000;
        Type controllerType = snow ? typeof(SnagonHomeworldController) : typeof(RabbitHomeworldController);
        var instance = controllerType.GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        object previous = instance.GetValue(null);
        GameObject doorObject = null;
        try
        {
            var planet = root.AddComponent<PlanetCtrl>();
            var controller = root.AddComponent(controllerType);
            if (snow) controllerType.GetField("m_Planet", Private).SetValue(controller, planet);
            else ((RabbitHomeworldController)controller).Planet = planet;
            instance.SetValue(null, controller);
            var cameraObject = new GameObject("Camera"); cameraObject.transform.SetParent(root.transform, false);
            var camera = cameraObject.AddComponent<Home_CameraMoveCtrl>(); camera.enabled = false;
            typeof(Home_CameraMoveCtrl).GetField("m_Target", Private).SetValue(camera, root.transform);
            var predicate = typeof(Home_CameraMoveCtrl).GetMethod("IsFootprintBlocked", Private, null,
                new[] { typeof(Quaternion), typeof(float) }, null);
            foreach (var source in sources)
            {
                doorObject = Object.Instantiate(source.gameObject);
                doorObject.transform.SetParent(root.transform, false);
                doorObject.transform.SetPositionAndRotation(root.transform.position + Vector3.up * 50, source.transform.rotation);
                doorObject.transform.localScale = source.transform.lossyScale;
                doorObject.TryGetComponent<VisitHouseDoor>(out var door);
                doorObject.TryGetComponent<BoxCollider>(out var box);
                root.SetActive(true); Physics.SyncTransforms();
                Vector3 delta = box.bounds.center - root.transform.position;
                Quaternion rotation = Quaternion.LookRotation(delta.normalized, doorObject.transform.forward);
                bool Blocked() => (bool)predicate.Invoke(camera, new object[] { rotation, delta.magnitude });
                Assert.That(Blocked(), Is.True, door.HouseKey);
                box.isTrigger = true;
                Assert.That(Blocked(), Is.False, door.HouseKey + " trigger");
                box.isTrigger = false; door.IsExit = true;
                Assert.That(Blocked(), Is.False, door.HouseKey + " exit");
                door.IsExit = false; door.Planet = GamePlanetId.Home;
                Assert.That(Blocked(), Is.False, door.HouseKey + " wrong planet");
                door.Planet = source.Planet; doorObject.transform.SetParent(null, true);
                Assert.That(Blocked(), Is.False, door.HouseKey + " unowned");
                Object.DestroyImmediate(doorObject); doorObject = null;
            }
        }
        finally
        {
            instance.SetValue(null, previous);
            if (doorObject != null) Object.DestroyImmediate(doorObject);
            Object.DestroyImmediate(root); Physics.SyncTransforms();
        }
    }
}
