using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using SpaceCasino.RabbitHomeworld;
using SpaceCasino.VisitHouses;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class RabbitHouseVisualGeometryTests
{
    [Test]
    public void FloorPlanksAndBackingHaveDistinctUpwardSurfaces()
    {
        var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/VisitHouses/RabbitRoom.fbx");
        var mesh = model.GetComponentInChildren<MeshFilter>().sharedMesh;
        Assert.That(mesh.bounds.size.x, Is.EqualTo(5.27f).Within(.001f));
        Assert.That(Quaternion.Angle(model.transform.localRotation, Quaternion.identity), Is.LessThan(.01f));
        var vertices = mesh.vertices;
        var indices = mesh.triangles;
        foreach (var point in new[] { new Vector2(.13f, .21f), new Vector2(-1.1f, -.8f), new Vector2(1.1f, .8f) })
        {
            var heights = new List<float>();
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 a = vertices[indices[i]], b = vertices[indices[i + 1]], c = vertices[indices[i + 2]];
                if (Mathf.Abs(a.y - b.y) > .0001f || Mathf.Abs(a.y - c.y) > .0001f ||
                    a.y < -.02f || a.y > .001f || Vector3.Cross(b - a, c - a).y <= 0) continue;
                float divisor = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                if (Mathf.Abs(divisor) < .000001f) continue;
                float u = ((b.z - c.z) * (point.x - c.x) + (c.x - b.x) * (point.y - c.z)) / divisor;
                float v = ((c.z - a.z) * (point.x - c.x) + (a.x - c.x) * (point.y - c.z)) / divisor;
                if (u > 0 && v > 0 && u + v < 1) heights.Add(a.y);
            }
            Assert.That(heights.Count(y => Mathf.Abs(y) < .0001f), Is.EqualTo(1), point.ToString());
            Assert.That(heights.Count(y => Mathf.Abs(y + .01f) < .0001f), Is.EqualTo(1), point.ToString());
        }
    }

    [Test]
    public void AllRabbitExteriorsHaveOneArticulatedDoorInEveryLod()
    {
        var world = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/RabbitHomeworld/RabbitHomeworld.prefab");
        var doors = world.GetComponentsInChildren<VisitHouseDoor>(true);
        Assert.That(doors.Length, Is.EqualTo(18));
        foreach (var door in doors)
        {
            Assert.That(door.Leaf, Is.Not.Null, door.HouseKey);
            Assert.That(door.transform.parent.InverseTransformPoint(door.Leaf.position),
                Is.EqualTo(new Vector3(-.55f, 0, -1.83f)).Using(Vector3Comparer.Instance), door.HouseKey);
            Assert.That(door.GetComponentsInChildren<MeshRenderer>(true).Length, Is.EqualTo(3), door.HouseKey);
            Assert.That(door.GetComponentsInChildren<LODGroup>(true), Is.Empty, door.HouseKey);
            Assert.That(Quaternion.Angle(door.Leaf.localRotation, Quaternion.identity), Is.LessThan(.01f));
            foreach (var lod in door.GetComponentInParent<LODGroup>(true).GetLODs())
            {
                Assert.That(lod.renderers.Length, Is.EqualTo(2), door.HouseKey);
                Assert.That(lod.renderers.Count(r => r.transform.IsChildOf(door.Leaf)), Is.EqualTo(1));
                var body = lod.renderers.Single(r => !r.transform.IsChildOf(door.Leaf));
                Assert.That(body.TryGetComponent<MeshFilter>(out var filter), Is.True);
                Assert.That(filter.sharedMesh.bounds.min.z, Is.GreaterThan(-2.3f));
            }
        }
    }

    [Test]
    public void VisitRoomDoorsAnimateAndCloseWhenDisabled()
    {
        foreach (var definition in VisitHouseCatalog.Load().Houses)
        {
            var source = definition.InteriorPrefab.GetComponentInChildren<VisitHouseDoor>(true);
            var instance = Object.Instantiate(source.gameObject);
            try
            {
                Assert.That(instance.TryGetComponent<VisitHouseDoor>(out var door), Is.True);
                Assert.That(door.Leaf, Is.Not.Null);
                door.SetOpenImmediate(true);
                Assert.That(Quaternion.Angle(door.Leaf.localRotation, Quaternion.identity), Is.GreaterThan(100));
                instance.SetActive(false);
                typeof(VisitHouseDoor).GetMethod("OnDisable", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic).Invoke(door, null);
                Assert.That(Quaternion.Angle(door.Leaf.localRotation, Quaternion.identity), Is.LessThan(.01f));
                using var cancellation = new CancellationTokenSource();
                cancellation.Cancel();
                var error = Assert.Throws<System.Reflection.TargetInvocationException>(() =>
                    typeof(VisitHouseDoor).GetMethod("AnimateAsync").Invoke(door, new object[] { true, cancellation.Token }));
                Assert.That(error.InnerException, Is.TypeOf<System.OperationCanceledException>());
            }
            finally { Object.DestroyImmediate(instance); }
        }
    }

    sealed class Vector3Comparer : IEqualityComparer<Vector3>
    {
        public static readonly Vector3Comparer Instance = new Vector3Comparer();
        public bool Equals(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < .001f;
        public int GetHashCode(Vector3 value) => 0;
    }
}
