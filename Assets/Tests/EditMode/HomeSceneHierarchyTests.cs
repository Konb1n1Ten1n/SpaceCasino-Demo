using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class HomeSceneHierarchyTests
{
    static Type Helper => Assembly.Load("SpaceCasino.Editor").GetType("HomeSceneHierarchy", true);
    static GameObject Find(Scene scene, string name) => (GameObject)Helper.GetMethod("FindRoot").Invoke(null, new object[] { scene, name });

    [Test]
    public void ResolvesLegacyAndGroupedInactiveRootsWithoutMatchingNestedNames()
    {
        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var group = new GameObject("Worlds");
            SceneManager.MoveGameObjectToScene(group, scene);
            var planet = new GameObject("PlanetCasino_Terrain");
            SceneManager.MoveGameObjectToScene(planet, scene);
            Assert.That(Find(scene, planet.name), Is.SameAs(planet));
            planet.transform.SetParent(group.transform);
            group.SetActive(false);
            Assert.That(Find(scene, planet.name), Is.SameAs(planet));
            var child = new GameObject("NestedOnly");
            child.transform.SetParent(planet.transform);
            Assert.That(Find(scene, child.name), Is.Null);
            var duplicate = new GameObject(planet.name);
            SceneManager.MoveGameObjectToScene(duplicate, scene);
            var exception = Assert.Throws<TargetInvocationException>(() => Find(scene, planet.name));
            Assert.That(exception.InnerException, Is.TypeOf<InvalidOperationException>());
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    [Test]
    public void ActiveLookupIncludesOtherLoadedScenesAndIgnoresInactiveTargets()
    {
        var previous = SceneManager.GetActiveScene();
        if (string.IsNullOrEmpty(previous.path))
            Assert.Ignore("未保存のUntitledシーンを保護するため、保存済みシーンを開いたEditorで実行してください。");
        Scene first = default;
        try
        {
            first = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var group = new GameObject("Worlds");
            SceneManager.MoveGameObjectToScene(group, first);
            var planet = new GameObject("HierarchyProbePlanet");
            planet.transform.SetParent(group.transform);
            var child = new GameObject("Terrain");
            child.transform.SetParent(planet.transform);
            SceneManager.SetActiveScene(previous);
            var lookup = Helper.GetMethod("FindActive");
            const string path = "/HierarchyProbePlanet/Terrain";
            Assert.That(lookup.Invoke(null, new object[] { path }), Is.SameAs(child));
            group.SetActive(false);
            Assert.That(lookup.Invoke(null, new object[] { path }), Is.Null);
        }
        finally
        {
            SceneManager.SetActiveScene(previous);
            if (first.IsValid()) EditorSceneManager.CloseScene(first, true);
        }
    }

    [Test]
    public void RegenerationKeepsWorldTransformAndRejectsChangedGroup()
    {
        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var instance = new GameObject("PlanetCasino_Terrain");
            SceneManager.MoveGameObjectToScene(instance, scene);
            var position = new Vector3(250, 0, 0);
            instance.transform.position = position;
            var keep = Helper.GetMethod("KeepGroup");
            keep.Invoke(null, new object[] { instance, "Worlds" });
            Assert.That(instance.transform.parent, Is.Null);
            var group = new GameObject("Worlds");
            SceneManager.MoveGameObjectToScene(group, scene);
            keep.Invoke(null, new object[] { instance, "Worlds" });
            keep.Invoke(null, new object[] { instance, "Worlds" });
            Assert.That(instance.transform.parent, Is.SameAs(group.transform));
            Assert.That(instance.transform.position, Is.EqualTo(position));
            Assert.That(group.transform.childCount, Is.EqualTo(1));
            group.transform.localScale = Vector3.one * 2;
            var exception = Assert.Throws<TargetInvocationException>(() => keep.Invoke(null, new object[] { instance, "Worlds" }));
            Assert.That(exception.InnerException, Is.TypeOf<InvalidOperationException>());
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }
}
