using System.Linq;
using NUnit.Framework;
using SpaceCasino.NPC;
using UnityEditor;
using UnityEngine;

public sealed class RabbitHopLocomotionTests
{
    [Test]
    public void ContactIntervalsStayOutsideFlightWindows()
    {
        var lift = new AnimationCurve(new Keyframe(0, 0), new Keyframe(.2f, 0),
            new Keyframe(.4f, .5f), new Keyframe(.6f, .5f), new Keyframe(.8f, 0), new Keyframe(1, 0));
        var windows = RabbitHopLocomotion.FlightWindows(lift, .025f);
        Assert.That(windows.Length, Is.EqualTo(1));
        Assert.That(windows[0].x, Is.GreaterThan(.2f));
        Assert.That(windows[0].y, Is.LessThan(.8f));
        for (int i = 0; i < 1000; i++)
        {
            float phase = i / 1000f;
            if (windows.Any(w => phase > w.x + .001f && phase < w.y - .001f))
                Assert.That(lift.Evaluate(phase), Is.GreaterThan(.025f));
        }
    }

    [Test]
    public void RabbitPrefabHasOneOptInGaitWithPersistentSourceAssets()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Aliens/pfb_mdl_Rabbit.prefab");
        Assert.That(prefab.GetComponents<RabbitHopLocomotion>().Length, Is.EqualTo(1));
        Assert.That(prefab.TryGetComponent<RabbitHopLocomotion>(out var hop), Is.True);
        Assert.That(hop.IsConfigured, Is.True);
        var data = new SerializedObject(hop);
        var clip = (AnimationClip)data.FindProperty("_walkClip").objectReferenceValue;
        var controller = (AnimatorOverrideController)data.FindProperty("_controller").objectReferenceValue;
        Assert.That(data.FindProperty("_walkStateFullPath").stringValue, Is.Not.Empty);
        Assert.That(AssetDatabase.GetAssetPath(clip), Does.StartWith("Assets/Models/RabbitHomeworld/RabbitHop20261028/"));
        Assert.That(controller.runtimeAnimatorController, Is.EqualTo(AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
            "Assets/Models/Aliens/LegacyRestyle_v008/Animation/RabbitAlien_Game.controller")));
        Assert.That(controller.animationClips.Contains(clip), Is.True);
        Assert.That(prefab.TryGetComponent<Animator>(out var animator), Is.True);
        Assert.That(animator.runtimeAnimatorController, Is.EqualTo(controller), "ゲスト生成ではNPCBrain.Initializeが呼ばれません。");
        Assert.That(clip.length, Is.GreaterThan(0));
    }

    [Test]
    public void DisabledGaitCannotRequestTravel()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Aliens/pfb_mdl_Rabbit.prefab");
        var root = Object.Instantiate(prefab);
        try
        {
            Assert.That(root.TryGetComponent<RabbitHopLocomotion>(out var hop), Is.True);
            hop.SetIntent(true);
            Assert.That(hop.HasIntent, Is.True);
            hop.enabled = false;
            hop.SetIntent(true);
            Assert.That(hop.HasIntent, Is.False);
            Assert.That(hop.MovementScale(.02f), Is.Zero);
            Assert.That(hop.ConfigureRemote(AssetDatabase.LoadAssetAtPath<NpcDataSO>(
                "Assets/SOdata/NPC/npcid_rabbit/RabbitData.asset")), Is.False);
            hop.enabled = true;
            Assert.That(hop.HasIntent, Is.False);
        }
        finally { Object.DestroyImmediate(root); }
    }
}
