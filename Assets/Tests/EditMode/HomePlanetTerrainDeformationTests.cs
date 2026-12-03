using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using UnityEditor;
using UnityEngine;

public sealed class HomePlanetTerrainDeformationTests
{
    HomePlanetTerrainProfileSO _profile;
    Mesh _mesh;
    HomePlanetTerrainDeformation _model;

    [SetUp]
    public void SetUp()
    {
        _profile = ScriptableObject.CreateInstance<HomePlanetTerrainProfileSO>();
        var serialized = new SerializedObject(_profile);
        serialized.FindProperty("_useSpherifiedCube").boolValue = false;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        _mesh = CreateMesh(_profile.MeshResolution, false);
        _model = new HomePlanetTerrainDeformation(123u, _profile, _mesh);
    }

    [TearDown]
    public void TearDown()
    {
        UnityEngine.Object.DestroyImmediate(_mesh);
        UnityEngine.Object.DestroyImmediate(_profile);
    }

    [TestCase(1, 0, 0)]
    [TestCase(1, 1, 0)]
    [TestCase(-1, -1, -1)]
    [TestCase(0, 0, -1)]
    public void FlattenPreservesOutsideAndSetsInnerHeight(int x, int y, int z)
    {
        Vector3 center = new Vector3(x, y, z).normalized;
        TerrainFlattenQuote quote = _model.QuoteFlatten(center, 8f, 4.2f);
        Assert.That(quote.IsValid, Is.True);
        int inner = 0, feather = 0;
        for (int i = 0; i < _model.VertexCount; i++)
        {
            float distance = Vector3.Angle(center, _model.Directions[i]) * Mathf.Deg2Rad * 50f;
            float before = _model.Vertex(i).magnitude, after = _model.Vertex(i, quote).magnitude;
            if (distance < 6.4f) { Assert.That(after, Is.EqualTo(54.2f).Within(0.00003f)); inner++; }
            else if (distance >= 8f) Assert.That(after, Is.EqualTo(before));
            else
            {
                Assert.That(after, Is.InRange(Mathf.Min(before, 54.2f) - 0.00003f, Mathf.Max(before, 54.2f) + 0.00003f));
                feather++;
            }
        }
        Assert.That(inner, Is.GreaterThan(0));
        Assert.That(feather, Is.GreaterThan(0));
        Assert.That(quote.Cost, Is.EqualTo((int)Math.Ceiling(quote.Volume)));
    }

    [Test]
    public void SharedEdgesHaveIdenticalFinalRadius()
    {
        Commit(_model, _model.QuoteFlatten(new Vector3(1, 1, 1).normalized, 10f, 0f));
        var radii = new Dictionary<Vector3Int, float>();
        for (int i = 0; i < _model.VertexCount; i++)
        {
            var key = Vector3Int.RoundToInt(_model.Directions[i] * 100000f);
            float radius = _model.Vertex(i).magnitude;
            if (radii.TryGetValue(key, out float first)) Assert.That(radius, Is.EqualTo(first).Within(0.00003f));
            else radii.Add(key, radius);
        }
    }

    [Test]
    public void CutAndFillBothContributeToPrice()
    {
        var fill = _model.QuoteFlatten(Vector3.right, 10f, 6f);
        var cut = _model.QuoteFlatten(Vector3.right, 10f, 0f);
        var mixed = _model.QuoteFlatten(Vector3.right, 10f, 3f);
        Assert.That(fill.Volume, Is.GreaterThan(mixed.Volume));
        Assert.That(cut.Volume, Is.GreaterThan(mixed.Volume));
        Assert.That(mixed.Volume, Is.GreaterThan(0d));
        // 3mは両端の中点。同じ面積・フェザーで、切土と盛土の符号付き差を独立に比較する。
        double signed = (fill.Volume - cut.Volume) * 0.5d;
        Assert.That(mixed.Volume, Is.GreaterThan(Math.Abs(signed) + 1d));
    }

    [Test]
    public void NoChangeIsFreeAndOldQuoteCannotBeCommittedTwice()
    {
        var quote = _model.QuoteFlatten(Vector3.right, 10f, 3f);
        Commit(_model, quote);
        Assert.That(_model.IsCurrent(quote), Is.False);
        Assert.Throws<TargetInvocationException>(() => Commit(_model, quote));
        var inner = _model.QuoteFlatten(Vector3.right, 2f, 3f);
        Assert.That(inner.HasChanges, Is.False);
        Assert.That(inner.Cost, Is.Zero);
        var other = new HomePlanetTerrainDeformation(123u, _profile, _mesh);
        Assert.That(other.IsCurrent(inner), Is.False);
    }

    [Test]
    public void SnapshotRoundTripRejectsCorruptionAndGenerationMismatchWithoutMutation()
    {
        Commit(_model, _model.QuoteFlatten(Vector3.back, 7f, 0.2f));
        byte[] bytes = _model.Encode();
        var copy = new HomePlanetTerrainDeformation(123u, _profile, _mesh);
        copy.Decode(bytes, 1);
        CollectionAssert.AreEqual(bytes, copy.Encode());
        Assert.Throws<InvalidDataException>(() => copy.Decode(bytes, 2));
        Assert.Throws<InvalidDataException>(() => copy.Decode(null, 1));
        Assert.Throws<InvalidDataException>(() => copy.Decode(Array.Empty<byte>(), 0));
        CollectionAssert.AreEqual(bytes, copy.Encode());
        byte[] corrupt = (byte[])bytes.Clone(); corrupt[corrupt.Length / 2] ^= 0x80;
        Assert.Throws<InvalidDataException>(() => copy.Decode(corrupt));
        CollectionAssert.AreEqual(bytes, copy.Encode());
        var different = new HomePlanetTerrainDeformation(124u, _profile, _mesh);
        Assert.Throws<InvalidDataException>(() => different.Decode(bytes));
        copy.Decode(null);
        Assert.That(copy.Revision, Is.Zero);
        Vector3[] original = _mesh.vertices;
        for (int i = 0; i < copy.VertexCount; i++) Assert.That(copy.Vertex(i), Is.EqualTo(original[i]).Using(Vector3Comparer.Instance));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SamplingMatchesPhysicsRaycastsAcrossAllFaces(bool spherified)
    {
        if (spherified)
        {
            var serialized = new SerializedObject(_profile);
            serialized.FindProperty("_useSpherifiedCube").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            UnityEngine.Object.DestroyImmediate(_mesh);
            _mesh = CreateMesh(_profile.MeshResolution, true);
            _model = new HomePlanetTerrainDeformation(123u, _profile, _mesh);
        }
        var go = new GameObject("整地テスト地形");
        try
        {
            var collider = go.AddComponent<MeshCollider>(); collider.sharedMesh = _mesh;
            Physics.SyncTransforms();
            var random = new System.Random(981);
            for (int i = 0; i < 512; i++)
            {
                var direction = new Vector3((float)random.NextDouble() * 2f - 1f,
                    (float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f).normalized;
                Assert.That(collider.Raycast(new Ray(direction * 80f, -direction), out RaycastHit hit, 80f), Is.True);
                Assert.That(_model.SampleRadius(direction), Is.EqualTo(hit.point.magnitude).Within(0.0002f));
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    [TestCase(-0.1f, 5f)]
    [TestCase(6.1f, 5f)]
    [TestCase(3f, 1.9f)]
    [TestCase(3f, 10.1f)]
    [TestCase(float.NaN, 5f)]
    public void InvalidInputsCannotBeApplied(float height, float radius)
    {
        Assert.That(_model.QuoteFlatten(Vector3.right, radius, height).IsValid, Is.False);
    }

    [Test]
    public void SnapshotRestoresHostSurfaceAcrossGenerationDifferences()
    {
        Commit(_model, _model.QuoteFlatten(new Vector3(-1,-1,-1).normalized, 10f, 4.7f));
        Mesh otherMesh = UnityEngine.Object.Instantiate(_mesh);
        try
        {
            var vertices = otherMesh.vertices;
            for (int i = 0; i < vertices.Length; i++) vertices[i] = vertices[i].normalized * (vertices[i].magnitude + 0.002f);
            otherMesh.vertices = vertices;
            var guest = new HomePlanetTerrainDeformation(123u, _profile, otherMesh);
            byte[] snapshot = HomePlanetTerrainSnapshotCodec.Encode(_model, null);
            HomePlanetTerrainSnapshotCodec.Decode(snapshot, guest, 1, _profile.ErosionResolution);
            CollectionAssert.AreEqual(_model.Encode(), guest.Encode());
            for (int i = 0; i < _model.VertexCount; i++) Assert.That(Vector3.Distance(_model.Vertex(i), guest.Vertex(i)), Is.LessThan(0.00003f));
            byte[] before = guest.Encode();
            Assert.Throws<InvalidDataException>(() => HomePlanetTerrainSnapshotCodec.Decode(snapshot, guest, 2, _profile.ErosionResolution));
            byte[] damaged = (byte[])snapshot.Clone(); damaged[damaged.Length / 2] ^= 0x80;
            Assert.Catch(() => HomePlanetTerrainSnapshotCodec.Decode(damaged, guest, 1, _profile.ErosionResolution));
            CollectionAssert.AreEqual(before, guest.Encode());
        }
        finally { UnityEngine.Object.DestroyImmediate(otherMesh); }
    }

    [Test]
    public void SaveRejectsDifferentGenerationSettings()
    {
        byte[] before = _model.Encode();
        var serialized = new SerializedObject(_profile);
        serialized.FindProperty("_baseFrequency").floatValue += .1f;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        var changed = new HomePlanetTerrainDeformation(123u, _profile, _mesh);
        Assert.Throws<InvalidDataException>(() => changed.Decode(before));
    }

    [Test]
    public void GeneratedTerrainAndMessagePackRoundTrip()
    {
        Assert.That(HomePlanetTerrainSelfTest.Run(), Does.StartWith("[TerrainSelfTest] PASS"));
    }

    static void Commit(HomePlanetTerrainDeformation model, TerrainFlattenQuote quote) =>
        typeof(HomePlanetTerrainDeformation).GetMethod("Commit", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(model, new object[] { quote });

    static Mesh CreateMesh(int res, bool spherified)
    {
        var vertices = new Vector3[6 * res * res];
        var triangles = new List<int>();
        for (int face = 0; face < 6; face++)
        for (int y = 0; y < res; y++)
        for (int x = 0; x < res; x++)
        {
            float u = x * 2f / (res - 1) - 1f, v = y * 2f / (res - 1) - 1f;
            Vector3 d = face switch { 0 => new Vector3(1,v,-u), 1 => new Vector3(-1,v,u),
                2 => new Vector3(u,1,-v), 3 => new Vector3(u,-1,v), 4 => new Vector3(u,v,1), _ => new Vector3(-u,v,-1) };
            if (spherified)
            {
                Vector3 square = Vector3.Scale(d, d);
                d = new Vector3(d.x * Mathf.Sqrt(1f - (square.y + square.z) / 2f + square.y * square.z / 3f),
                    d.y * Mathf.Sqrt(1f - (square.z + square.x) / 2f + square.z * square.x / 3f),
                    d.z * Mathf.Sqrt(1f - (square.x + square.y) / 2f + square.x * square.y / 3f));
            }
            d.Normalize();
            int a = face * res * res + y * res + x;
            vertices[a] = d * (53f + d.y * 1.5f + Mathf.Sin(d.z * 18f) * 0.5f);
            if (x == res - 1 || y == res - 1) continue;
            triangles.AddRange(new[] { a, a+1, a+res, a+1, a+res+1, a+res });
        }
        var mesh = new Mesh { vertices = vertices, triangles = triangles.ToArray() };
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        return mesh;
    }

    sealed class Vector3Comparer : System.Collections.IEqualityComparer
    {
        public static readonly Vector3Comparer Instance = new Vector3Comparer();
        public new bool Equals(object a, object b) => Vector3.Distance((Vector3)a, (Vector3)b) < 0.00002f;
        public int GetHashCode(object obj) => 0;
    }
}
