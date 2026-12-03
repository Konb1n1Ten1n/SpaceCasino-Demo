using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class RabbitWorldHousePlacementTests
{
    const string WorldPath = "Assets/Prefabs/RabbitHomeworld/RabbitHomeworld.prefab";
    const string HousePath = "Assets/Prefabs/RabbitHomeworld/BlenderProps/RH15.prefab";

    [Test]
    public void EveryPlacedHouseHasAnOpenEntranceAndTheSameWallCollision()
    {
        var world = AssetDatabase.LoadAssetAtPath<GameObject>(WorldPath);
        var reference = AssetDatabase.LoadAssetAtPath<GameObject>(HousePath);
        var expected = reference.GetComponentsInChildren<BoxCollider>(true);
        var houses = world.GetComponentsInChildren<MeshFilter>(true)
            .Where(f => f.sharedMesh != null && f.sharedMesh.name == "RH15_VillageHouse_COL").ToArray();
        Assert.That(houses.Length, Is.EqualTo(18));
        Assert.That(expected.Length, Is.EqualTo(6));
        foreach (var house in houses)
        {
            var path = AnimationUtility.CalculateTransformPath(house.transform, world.transform);
            Assert.That(house.GetComponents<MeshCollider>(), Is.Empty, path);
            var walls = house.GetComponentsInChildren<BoxCollider>(true).Where(c => c.name == "RH15_Wall_COL").ToArray();
            Assert.That(walls.Length, Is.EqualTo(6), path);
            foreach (var geometry in expected)
                Assert.That(walls.Count(w => w.center == geometry.center && w.size == geometry.size), Is.EqualTo(1), path);
            foreach (var wall in walls)
            {
                Assert.That(wall.enabled && !wall.isTrigger, Is.True, path);
                Assert.That(wall.name, Is.EqualTo("RH15_Wall_COL"), path);
                Assert.That(wall.gameObject.layer, Is.EqualTo(16), path);
                Assert.That(expected.Count(e => e.center == wall.center && e.size == wall.size), Is.EqualTo(1), path);
                Assert.That(wall.transform.localPosition, Is.EqualTo(Vector3.zero), path);
                Assert.That(wall.transform.localRotation, Is.EqualTo(Quaternion.identity), path);
                Assert.That(wall.transform.localScale, Is.EqualTo(Vector3.one), path);
            }
            var lods = house.transform.parent.GetComponentsInChildren<MeshFilter>(true)
                .Where(f => f.sharedMesh != null && f.sharedMesh.name.StartsWith("RH15_VillageHouse_LOD")).ToArray();
            Assert.That(lods.Length, Is.EqualTo(3), path);
            foreach (var lod in lods)
            {
                Assert.That(lod.transform.localPosition, Is.EqualTo(house.transform.localPosition), path);
                Assert.That(lod.transform.localRotation, Is.EqualTo(house.transform.localRotation), path);
                Assert.That(lod.transform.localScale, Is.EqualTo(house.transform.localScale), path);
            }
        }
    }

    [Test]
    public void CapsulesCanEnterAndExitEveryPlacedHouseButCannotCrossItsWalls()
    {
        var world = AssetDatabase.LoadAssetAtPath<GameObject>(WorldPath);
        var houses = world.GetComponentsInChildren<MeshFilter>(true)
            .Where(f => f.sharedMesh != null && f.sharedMesh.name == "RH15_VillageHouse_COL").ToArray();
        Assert.That(houses.Length, Is.EqualTo(18));
        foreach (var source in houses)
        {
            GameObject collision = null;
            try
            {
                collision = Object.Instantiate(source.gameObject);
                collision.transform.SetPositionAndRotation(source.transform.position + Vector3.one * 10000f, source.transform.rotation);
                collision.transform.localScale = source.transform.lossyScale;
                collision.SetActive(true);
                Physics.SyncTransforms();
                var walls = collision.GetComponentsInChildren<Collider>(true).Where(c => c.name == "RH15_Wall_COL").ToArray();
                var path = AnimationUtility.CalculateTransformPath(source.transform, world.transform);
                var lintel = collision.transform.TransformPoint(new Vector3(0f, 2.45f, -1.75f));
                Assert.That(Physics.OverlapSphere(lintel, .03f, 1 << 16, QueryTriggerInteraction.Ignore)
                    .Any(hit => walls.Contains(hit)), Is.True, path + " lintel");
                for (var i = 0; i <= 40; i++)
                {
                    float z = -3f + i * .1f;
                    Assert.That(Overlaps(collision.transform, walls, 0f, z), Is.False, path + " z=" + z);
                }
                foreach (var point in new[] { new Vector2(-1.78f, 0f), new Vector2(1.78f, 0f),
                    new Vector2(0f, 1.75f), new Vector2(-1.2f, -1.75f), new Vector2(1.2f, -1.75f) })
                    Assert.That(Overlaps(collision.transform, walls, point.x, point.y), Is.True, path + " " + point);
            }
            finally
            {
                if (collision != null) Object.DestroyImmediate(collision);
                Physics.SyncTransforms();
            }
        }
    }

    [Test]
    public void EachPlacedEntranceAccommodatesThePlanetRadialPlayerCapsule()
    {
        var world = AssetDatabase.LoadAssetAtPath<GameObject>(WorldPath);
        var houses = world.GetComponentsInChildren<MeshFilter>(true)
            .Where(f => f.sharedMesh != null && f.sharedMesh.name == "RH15_VillageHouse_COL").ToArray();
        Assert.That(houses.Length, Is.EqualTo(18));
        var blocked = new System.Collections.Generic.List<string>();
        foreach (var source in houses)
        {
            GameObject collision = null;
            try
            {
                collision = Object.Instantiate(source.gameObject);
                collision.transform.SetPositionAndRotation(source.transform.position + Vector3.one * 10000f, source.transform.rotation);
                collision.transform.localScale = source.transform.lossyScale;
                collision.SetActive(true);
                Physics.SyncTransforms();
                var walls = collision.GetComponentsInChildren<Collider>(true).Where(c => c.name == "RH15_Wall_COL").ToArray();
                bool fits = false;
                for (int i = 0; i <= 200 && !fits; i++)
                {
                    var localCenter = new Vector3(-1f + i * .01f, 1.05f, -1.75f);
                    var radial = (source.transform.TransformPoint(localCenter) - world.transform.position).normalized;
                    var center = collision.transform.TransformPoint(localCenter);
                    fits = !Physics.OverlapCapsule(center - radial * .6f, center + radial * .6f,
                        .4f, 1 << 16, QueryTriggerInteraction.Ignore).Any(hit => walls.Contains(hit));
                }
                if (!fits) blocked.Add(AnimationUtility.CalculateTransformPath(source.transform, world.transform));
            }
            finally
            {
                if (collision != null) Object.DestroyImmediate(collision);
                Physics.SyncTransforms();
            }
        }
        Assert.That(blocked, Is.Empty);
    }

    static bool Overlaps(Transform house, Collider[] walls, float x, float z)
    {
        var bottom = house.TransformPoint(new Vector3(x, .45f, z));
        var top = house.TransformPoint(new Vector3(x, 1.65f, z));
        return Physics.OverlapCapsule(bottom, top, .4f, 1 << 16, QueryTriggerInteraction.Ignore)
            .Any(hit => walls.Contains(hit));
    }
}
