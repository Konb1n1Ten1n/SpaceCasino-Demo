using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class CasinoBouncePhysicsTests
{
#if UNITY_EDITOR
    [OneTimeSetUp]
    public void SuspendAutomaticEditorPreviewInTheEmptyPhysicsScene()
    {
        System.Type comparison = null;
        foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
        {
            comparison = assembly.GetType("ScreenEffectsComparisonWindow");
            if (comparison != null) break;
        }
        Assert.That(comparison, Is.Not.Null);
        var pending = comparison.GetField("s_AutoEnablePending", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        bool previous = (bool)pending.GetValue(null);
        pending.SetValue(null, false);
        void Restore(UnityEditor.PlayModeStateChange state)
        {
            if (state != UnityEditor.PlayModeStateChange.ExitingPlayMode) return;
            pending.SetValue(null, previous);
            UnityEditor.EditorApplication.playModeStateChanged -= Restore;
        }
        UnityEditor.EditorApplication.playModeStateChanged += Restore;
    }
#endif

    [UnityEngine.TestTools.UnityTest]
    public System.Collections.IEnumerator DisabledDiceViewCannotRestartItsRollingAudio()
    {
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        const System.Reflection.BindingFlags statics = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var instance = typeof(GameManager<AudioManager>).GetField("m_Instance", statics);
        var previous = instance.GetValue(null);
        var managerRoot = new GameObject("audio-manager");
        managerRoot.SetActive(false);
        var manager = managerRoot.AddComponent<AudioManager>();
        var audioRoot = new GameObject("muted-roll-audio", typeof(AudioSource));
        var diceRoot = new GameObject("rolling-die", typeof(Rigidbody));
        var viewRoot = new GameObject("dice-view", typeof(ChinchiroView));
        var clip = AudioClip.Create("test-roll", 44100, 1, 44100, false);
        using var cancellation = new System.Threading.CancellationTokenSource();
        object pending = null;
        try
        {
            instance.SetValue(null, manager);
            audioRoot.TryGetComponent(out AudioSource audio);
            audio.mute = true;
            typeof(AudioManager).GetField("m_ChinchiroDiceRollLoopSource", fields).SetValue(manager, audio);
            typeof(AudioManager).GetField("m_ChinchiroDiceRollLoopClip", fields).SetValue(manager, clip);
            typeof(AudioManager).GetField("m_ChinchiroDiceRollLoopFadeOutDuration", fields).SetValue(manager, 0f);
            diceRoot.TryGetComponent(out Rigidbody body);
            body.useGravity = false;
            body.angularVelocity = Vector3.up * 10f;
            viewRoot.TryGetComponent(out ChinchiroView view);
            typeof(ChinchiroView).GetField("m_DiceRigidbodies", fields).SetValue(view, new[] { body });
            typeof(ChinchiroView).GetField("m_IsDiceRollPlaybackActive", fields).SetValue(view, true);
            pending = typeof(ChinchiroView).GetMethod("RunDiceRollLoopSEAsync", fields).Invoke(view, new object[] { cancellation.Token });
            yield return null;
            Assert.That(audio.isPlaying, Is.True);
            view.enabled = false;
            yield return null;
            yield return null;
            Assert.That(audio.isPlaying, Is.False);
            Assert.That(typeof(ChinchiroView).GetField("m_IsDiceRollPlaybackActive", fields).GetValue(view), Is.True);
            cancellation.Cancel();
            yield return null;
            var awaiter = pending.GetType().GetMethod("GetAwaiter").Invoke(pending, null);
            try { awaiter.GetType().GetMethod("GetResult").Invoke(awaiter, null); }
            catch (System.Reflection.TargetInvocationException error) when (error.InnerException is System.OperationCanceledException) { }
        }
        finally
        {
            cancellation.Cancel();
            Object.DestroyImmediate(viewRoot);
            Object.DestroyImmediate(diceRoot);
            Object.DestroyImmediate(audioRoot);
            Object.DestroyImmediate(managerRoot);
            Object.DestroyImmediate(clip);
            instance.SetValue(null, previous);
        }
    }

    [TestCase(0.4f, false, false)]
    [TestCase(1f, false, true)]
    [TestCase(1f, true, true)]
    [TestCase(3f, false, true)]
    public void SmallBodyBounceKeepsScaledThresholdWithoutChangingWorldPhysics(float speed, bool ccd, bool bounces)
    {
        float world = Physics.bounceThreshold;
        float expected;
        try
        {
            Physics.bounceThreshold = world * 0.3f;
            expected = SimulateSmallBody(speed, ccd, false);
        }
        finally { Physics.bounceThreshold = world; }
        float actual = SimulateSmallBody(speed, ccd, true);
        Assert.That(Physics.bounceThreshold, Is.EqualTo(world));
        Assert.That(actual, Is.EqualTo(expected).Within(0.03f));
        if (bounces) Assert.That(actual, Is.GreaterThan(speed * 0.5f));
        else Assert.That(actual, Is.LessThan(0.03f));
    }

    static float SimulateSmallBody(float speed, bool ccd, bool compensate)
    {
        float original = Physics.bounceThreshold;
        SimulationMode simulation = Physics.simulationMode;
        float step = Time.fixedDeltaTime;
        Time.fixedDeltaTime = 0.002f;
        Physics.simulationMode = SimulationMode.Script;
        var floor = new GameObject("floor", typeof(BoxCollider));
        var sphere = new GameObject("sphere", typeof(SphereCollider), typeof(Rigidbody));
        var material = new PhysicsMaterial { bounciness = 0.8f, bounceCombine = PhysicsMaterialCombine.Maximum,
            staticFriction = 0f, dynamicFriction = 0f };
        CasinoContactBounce bounce = null;
        try
        {
            floor.transform.position = Vector3.down * 0.5f;
            floor.transform.localScale = new Vector3(10, 1, 10);
            floor.TryGetComponent(out BoxCollider floorCollider);
            floorCollider.sharedMaterial = material;
            sphere.TryGetComponent(out SphereCollider collider);
            collider.sharedMaterial = material;
            sphere.TryGetComponent(out Rigidbody body);
            body.useGravity = false;
            body.linearDamping = 0f;
            body.collisionDetectionMode = ccd ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.Discrete;
            sphere.transform.position = new Vector3(0, 0.8f, 0);
            body.linearVelocity = Vector3.down * speed;
            if (compensate) bounce = new CasinoContactBounce(collider, 0.3f);
            Physics.SyncTransforms();
            float maximum = 0f;
            for (int i = 0; i < 500; i++)
            {
                Physics.Simulate(0.002f);
                maximum = Mathf.Max(maximum, body.linearVelocity.y);
            }
            Assert.That(Physics.bounceThreshold, Is.EqualTo(original));
            return maximum;
        }
        finally
        {
            bounce?.Dispose();
            Object.DestroyImmediate(sphere);
            Object.DestroyImmediate(floor);
            Object.DestroyImmediate(material);
            Physics.simulationMode = simulation;
            Time.fixedDeltaTime = step;
        }
    }

}
