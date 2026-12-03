using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using SpaceCasino.NPC;
using UnityEngine;

public class NpcMovementTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly List<GameObject> _objects = new List<GameObject>();
    private PlanetCtrl _planet;
    private readonly Vector3 _floor = new Vector3(5000f, 100f, 0f);

    [SetUp]
    public void SetUp()
    {
        var planetObject = Create("検証惑星", new Vector3(5000f, 0f, 0f));
        _planet = planetObject.AddComponent<PlanetCtrl>();
        var sphere = planetObject.AddComponent<SphereCollider>();
        sphere.radius = 100f;
        sphere.enabled = false;
        Set(_planet, "_planetCollider", sphere);
        Box("床", _floor - Vector3.up * 0.5f, new Vector3(20f, 1f, 20f));
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = _objects.Count - 1; i >= 0; i--)
            if (_objects[i] != null) Object.DestroyImmediate(_objects[i]);
        _objects.Clear();
        Physics.SyncTransforms();
    }

    [TestCase(0)]
    [TestCase(18)]
    public void GroundProbe_IgnoresNpcBodyAndFindsFloor(int layer)
    {
        var npc = Npc(_floor + Vector3.up * 0.015f, layer);
        Physics.SyncTransforms();
        object[] args = { npc.transform.position, 0f, default(RaycastHit) };
        Assert.That((bool)Call(npc, "TryGetTerrainHeight", args), Is.True);
        Assert.That(((RaycastHit)args[2]).collider.name, Is.EqualTo("床"));
        Assert.That((float)args[1], Is.EqualTo(100f).Within(0.002f));
    }

    [Test]
    public void GroundProbe_DenseDynamicCollidersDoNotHideFloor()
    {
        var npc = Npc(_floor + Vector3.up * 0.015f, 0);
        for (int i = 0; i < 40; i++)
        {
            var body = Box("密集した体", _floor + Vector3.up * (1f + i * 0.04f), Vector3.one * 0.025f);
            body.AddComponent<Rigidbody>().isKinematic = true;
        }
        Physics.SyncTransforms();
        object[] args = { npc.transform.position, 0f, default(RaycastHit) };
        Assert.That((bool)Call(npc, "TryGetTerrainHeight", args), Is.True);
        Assert.That(((RaycastHit)args[2]).collider.name, Is.EqualTo("床"));
    }

    [TestCase(0)]
    [TestCase(18)]
    public void GroundPenetration_ReturnsToFloorWithoutPhysicalContact(int layer)
    {
        var npc = Npc(_floor - Vector3.up * 0.08f, layer);
        Set(npc, "_groundCastInterval", 1);
        npc.TryGetComponent<Rigidbody>(out var rb);
        rb.linearVelocity = Vector3.down * 3f + Vector3.forward;
        Physics.SyncTransforms();
        Call(npc, "SnapToGround");
        Assert.That(rb.position.y, Is.EqualTo(_floor.y + 0.02f).Within(0.002f));
        Assert.That(rb.linearVelocity.y, Is.Zero.Within(0.001f));
        Assert.That(rb.linearVelocity.z, Is.EqualTo(1f).Within(0.001f));
    }

    [Test]
    public void GroundPenetration_UsesFeetAbovePivot()
    {
        var npc = Npc(_floor - Vector3.up * 0.33f, 0);
        npc.TryGetComponent<CapsuleCollider>(out var capsule);
        capsule.radius = 0.22f;
        capsule.height = 1.02f;
        capsule.center = Vector3.up * 0.76f;
        Set(npc, "_groundCastInterval", 1);
        Physics.SyncTransforms();
        Call(npc, "SnapToGround");
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position.y + 0.25f, Is.EqualTo(_floor.y + 0.02f).Within(0.002f));
    }

    [Test]
    public void GroundPenetration_DoesNotLiftAirborneNpc()
    {
        var npc = Npc(_floor + Vector3.up * 0.3f, 18);
        Set(npc, "_groundCastInterval", 1);
        Physics.SyncTransforms();
        var before = npc.transform.position;
        Call(npc, "SnapToGround");
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position, Is.EqualTo(before));
    }

    [Test]
    public void GroundPenetration_DoesNotLiftIntoCeiling()
    {
        var npc = Npc(_floor - Vector3.up * 0.08f, 18);
        Box("沈み込み復帰を妨げる天井", _floor + Vector3.up, new Vector3(3f, 0.3f, 3f));
        Set(npc, "_groundCastInterval", 1);
        Physics.SyncTransforms();
        var before = npc.transform.position;
        Call(npc, "SnapToGround");
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position, Is.EqualTo(before));
    }

    [Test]
    public void GraphProjection_IgnoresDecorativeNpc()
    {
        Npc(_floor, 0);
        var pathfinder = _planet.gameObject.AddComponent<SphericalPathfinder>();
        Set(pathfinder, "_planet", _planet);
        Physics.SyncTransforms();
        object[] args = { _floor, Vector3.zero, null };
        Assert.That((bool)Call(pathfinder, "TryProjectPointToTerrain", args), Is.True);
        Assert.That((string)args[2], Is.EqualTo("床"));
    }

    [TestCase(0)]
    [TestCase(18)]
    public void LowStep_LiftsToTreadOnlyOnceBeforeLanding(int layer)
    {
        var npc = StepCase(0.2f, layer);
        var before = npc.transform.position;
        Call(npc, "TryStepUp", Vector3.up);
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position.y - before.y, Is.InRange(0.18f, 0.23f));
        var after = rb.position;
        Set(npc, "_hasGroundContact", true);
        Call(npc, "TryStepUp", Vector3.up);
        Assert.That(rb.position, Is.EqualTo(after), "再接地前は同じ段差で浮上を積み重ねない");
    }

    [Test]
    public void TallStep_IsNotClimbed()
    {
        var npc = StepCase(0.5f, 18);
        var before = npc.transform.position;
        Call(npc, "TryStepUp", Vector3.up);
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position, Is.EqualTo(before));
    }

    [Test]
    public void LowRaisedTrim_UsesBodyContactWhenLowRayPassesUnderneath()
    {
        var npc = Npc(_floor + Vector3.up * 0.015f, 18);
        Box("地面から浮いた薄い縁", _floor + new Vector3(0f, 0.06f, 0.29f), new Vector3(4f, 0.04f, 0.1f));
        npc.MoveSpeed = 0.3f;
        Set(npc, "_isMoving", true);
        Set(npc, "_moveDirection", Vector3.forward);
        Set(npc, "_hasGroundContact", true);
        Physics.SyncTransforms();
        var before = npc.transform.position;
        Call(npc, "TryStepUp", Vector3.up);
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position.y - before.y, Is.InRange(0.05f, 0.1f));
    }

    [Test]
    public void LowRaisedTrim_DoesNotLiftBeforeBodyTouchesIt()
    {
        var npc = Npc(_floor + Vector3.up * 0.015f, 18);
        Box("まだ体が届かない縁", _floor + new Vector3(0f, 0.06f, 0.48f), new Vector3(4f, 0.04f, 0.1f));
        npc.MoveSpeed = 0.3f;
        Set(npc, "_isMoving", true);
        Set(npc, "_moveDirection", Vector3.forward);
        Set(npc, "_hasGroundContact", true);
        Physics.SyncTransforms();
        var before = npc.transform.position;
        Call(npc, "TryStepUp", Vector3.up);
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position, Is.EqualTo(before));
    }

    [Test]
    public void HorizontalCapsule_DetectsStepAtItsFrontEnd()
    {
        var npc = StepCase(0.2f, 18);
        npc.TryGetComponent<CapsuleCollider>(out var capsule);
        capsule.direction = 2;
        capsule.radius = 0.28f;
        capsule.height = 0.91f;
        capsule.center = Vector3.up * 0.28f;
        Physics.SyncTransforms();
        var before = npc.transform.position;
        Call(npc, "TryStepUp", Vector3.up);
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position.y - before.y, Is.InRange(0.18f, 0.23f));
    }

    [Test]
    public void Steps_ContinueAfterLandingWithoutCollisionCallback()
    {
        var npc = StepCase(0.2f, 0);
        Set(npc, "_groundCastInterval", 1);
        Call(npc, "TryStepUp", Vector3.up);
        npc.TryGetComponent<Rigidbody>(out var rb);
        Call(npc, "SnapToGround");
        Assert.That(Get<bool>(npc, "_stepAwaitingGroundContact"), Is.True, "踏面へ進む前は解除しない");

        npc.transform.position = rb.position + Vector3.forward * 0.7f;
        Box("次の段", _floor + new Vector3(0f, 0.3f, 2.04f), new Vector3(4f, 0.2f, 2f));
        Physics.SyncTransforms();
        Call(npc, "SnapToGround");
        Assert.That(Get<bool>(npc, "_stepAwaitingGroundContact"), Is.False, "真下の踏面へ着地したら解除する");
        Call(npc, "TryStepUp", Vector3.up);
        Assert.That(rb.position.y - _floor.y, Is.InRange(0.4f, 0.44f));
    }

    [Test]
    public void LowStep_DenseNpcCollidersDoNotHideClearance()
    {
        var npc = StepCase(0.2f, 0);
        for (int i = 0; i < 70; i++)
        {
            var other = Box("頭上判定に入る隣人", _floor + Vector3.up * (0.7f + i * 0.001f), Vector3.one * 0.01f);
            other.AddComponent<Rigidbody>().isKinematic = true;
        }
        Physics.SyncTransforms();
        Call(npc, "TryStepUp", Vector3.up);
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position.y - _floor.y, Is.InRange(0.2f, 0.24f));
    }

    [Test]
    public void MoveTo_DisabledMovementReportsFailure()
    {
        var npc = Npc(_floor, 18);
        npc.enabled = false;
        int failures = 0;
        npc.OnMoveFailed += () => failures++;
        npc.MoveTo(_floor + Vector3.forward);
        Assert.That(failures, Is.EqualTo(1));
        Assert.That(npc.IsMoving, Is.False);
    }

    [Test]
    public void LowStep_WithPivotBelowFeet_UsesActualSole()
    {
        var npc = StepCase(0.2f, 0);
        npc.TryGetComponent<CapsuleCollider>(out var capsule);
        capsule.radius = 0.22f;
        capsule.height = 1.02f;
        capsule.center = Vector3.up * 0.76f;
        npc.transform.position += new Vector3(0f, -0.25f, 0.15f);
        Physics.SyncTransforms();
        var before = npc.transform.position;
        Call(npc, "TryStepUp", Vector3.up);
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position.y - before.y, Is.InRange(0.18f, 0.23f));
    }

    [Test]
    public void InitialObstacleOverlap_StillAllowsWalkingOut()
    {
        var npc = Npc(_floor + Vector3.up * 0.015f, 18);
        var obstacle = Box("街灯の根元", _floor + new Vector3(0.38f, 0.4f, 0f), new Vector3(0.3f, 0.8f, 0.3f));
        obstacle.layer = 16;
        Physics.SyncTransforms();
        object[] args = { Vector3.left, default(RaycastHit) };
        Assert.That((bool)Call(npc, "IsImmediateMovementBlocked", args), Is.False);
    }

    [Test]
    public void NewObstacleAhead_IsStillBlocked()
    {
        var npc = Npc(_floor + Vector3.up * 0.015f, 18);
        var obstacle = Box("前方の壁", _floor + new Vector3(0f, 0.4f, 0.6f), new Vector3(3f, 0.8f, 0.1f));
        obstacle.layer = 16;
        Physics.SyncTransforms();
        object[] args = { Vector3.forward, default(RaycastHit) };
        Assert.That((bool)Call(npc, "IsImmediateMovementBlocked", args), Is.True);
    }

    [Test]
    public void LowCeiling_PreventsStepLift()
    {
        var npc = StepCase(0.2f, 18);
        Box("低い天井", _floor + Vector3.up * 1.1f, new Vector3(3f, 0.2f, 3f));
        Physics.SyncTransforms();
        var before = npc.transform.position;
        Call(npc, "TryStepUp", Vector3.up);
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position, Is.EqualTo(before));
    }

    [Test]
    public void AirborneNpc_IsNotLiftedByStep()
    {
        var npc = StepCase(0.2f, 18);
        Set(npc, "_hasGroundContact", false);
        var before = npc.transform.position;
        Call(npc, "TryStepUp", Vector3.up);
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.position, Is.EqualTo(before));
    }

    [Test]
    public void HeadOnNpcs_SteerToOppositeSides()
    {
        var a = Npc(_floor - Vector3.forward, 0);
        var b = Npc(_floor + Vector3.forward, 18);
        Set(a, "_moveDirection", Vector3.forward);
        Set(b, "_moveDirection", Vector3.back);
        Set(a, "_separationTickInterval", 1);
        Set(b, "_separationTickInterval", 1);
        Call(a, "ApplySeparation");
        Call(b, "ApplySeparation");
        Assert.That(Get<Vector3>(a, "_separationForce").x, Is.GreaterThan(0f));
        Assert.That(Get<Vector3>(b, "_separationForce").x, Is.LessThan(0f));
    }

    [Test]
    public void StopMove_CancelsStuckEscape()
    {
        var npc = Npc(_floor, 18);
        Set(npc, "_isMoving", true);
        Set(npc, "_moveDirection", Vector3.forward);
        Call(npc, "BeginStuckEscape");
        npc.StopMove();
        Call(npc, "ApplyStuckEscape");
        Assert.That(npc.IsMoving, Is.False);
        Assert.That(Get<Vector3>(npc, "_moveDirection"), Is.EqualTo(Vector3.zero));
        Assert.That(Get<float>(npc, "_stuckEscapeTimer"), Is.Zero);
    }

    [TestCase(0f)]
    [TestCase(90f)]
    [TestCase(180f)]
    public void SlopeWaypoint_ConsumesNearbyGroundPointsWithoutTurningBack(float latitude)
    {
        Vector3 up = Quaternion.AngleAxis(latitude, Vector3.forward) * Vector3.up;
        Vector3 ground = _planet.transform.position + up * 100f;
        var npc = Npc(ground + up * 0.55f, 18);
        Set(npc, "_hasGroundContact", true);
        Set(npc, "_waypointArrivalThreshold", 0.5f);
        Set(npc, "_currentPath", new List<Vector3>
        {
            ground, ground + Vector3.forward * 0.1f, ground + Vector3.forward * 3f
        });
        Set(npc, "_isMoving", true);
        Call(npc, "UpdateMoveDirection");
        Assert.That(Get<int>(npc, "_currentWaypointIndex"), Is.EqualTo(2));
        Assert.That(Vector3.Dot(Get<Vector3>(npc, "_moveDirection"), Vector3.forward), Is.GreaterThan(0.99f));
    }

    [TestCase(-3f)]
    [TestCase(3f)]
    public void Waypoint_DoesNotReachAnotherFloorByTangentDistanceOrOvershoot(float height)
    {
        var npc = Npc(_floor, 18);
        Set(npc, "_hasGroundContact", true);
        Set(npc, "_waypointArrivalThreshold", 0.5f);
        Set(npc, "_currentPath", new List<Vector3>
        {
            _floor + Vector3.up * height - Vector3.forward * 2f,
            _floor + Vector3.up * height - Vector3.forward * 0.01f
        });
        Assert.That((bool)Call(npc, "HasReachedWaypoint", 0, npc.transform.position, Vector3.up), Is.False);
        Assert.That((bool)Call(npc, "HasReachedWaypoint", 1, npc.transform.position, Vector3.up), Is.False);
    }

    [Test]
    public void Waypoint_AirborneNpcDoesNotUseExpandedGroundTolerance()
    {
        var npc = Npc(_floor + Vector3.up * 0.55f, 18);
        Set(npc, "_waypointArrivalThreshold", 0.5f);
        Set(npc, "_currentPath", new List<Vector3> { _floor });
        Assert.That((bool)Call(npc, "HasReachedWaypoint", 0, npc.transform.position, Vector3.up), Is.False);
    }

    [Test]
    public void SlowNpc_MakingUphillProgressDoesNotStartStuckEscape()
    {
        var npc = Npc(_floor, 18);
        npc.MoveSpeed = 0.15f;
        Set(npc, "_isMoving", true);
        Set(npc, "_moveDirection", Vector3.forward);
        Set(npc, "_currentPath", new List<Vector3> { _floor + Vector3.forward * 3f });
        Call(npc, "ResetStuckTracking");
        for (int i = 0; i < 4; i++)
        {
            npc.transform.position += Vector3.forward * 0.03f;
            Set(npc, "_stuckCheckTimer", 1f);
            Call(npc, "UpdateStuckDetection");
        }
        Assert.That(npc.IsMoving, Is.True);
        Assert.That(Get<int>(npc, "_consecutiveStuckCount"), Is.Zero);
        Assert.That(Get<float>(npc, "_stuckEscapeTimer"), Is.Zero);
    }

    [TestCase(0.15f)]
    [TestCase(0f)]
    public void SlowNpc_ActuallyStoppedStillStartsStuckEscape(float speed)
    {
        var npc = Npc(_floor, 18);
        npc.MoveSpeed = speed;
        Set(npc, "_isMoving", true);
        Set(npc, "_moveDirection", Vector3.forward);
        Set(npc, "_currentPath", new List<Vector3> { _floor + Vector3.forward * 3f });
        Call(npc, "ResetStuckTracking");
        for (int i = 0; i < 2; i++)
        {
            Set(npc, "_stuckCheckTimer", 1f);
            Call(npc, "UpdateStuckDetection");
        }
        Assert.That(Get<int>(npc, "_consecutiveStuckCount"), Is.EqualTo(1));
        Assert.That(Get<float>(npc, "_stuckEscapeTimer"), Is.GreaterThan(0f));
    }

    [Test]
    public void WalkAnimation_BriefContactSlowdownsDoNotRestartBlend()
    {
        var brain = WalkBrain();
        for (int i = 0; i < 20; i++)
        {
            bool walk = (bool)Call(brain, "ShouldPlayWalkAnimation", i % 2 == 0 ? 0.08f : 0f, 0.02f);
            Assert.That(walk, Is.True);
            brain.SetWalkAnimation(walk);
        }
        Assert.That((bool)Call(brain, "ShouldPlayWalkAnimation", 0f, 0.16f), Is.False);
    }

    [Test]
    public void WalkAnimation_UsesSeparateStartAndStopThresholds()
    {
        var brain = WalkBrain();
        Assert.That((bool)Call(brain, "ShouldPlayWalkAnimation", 0.02f, 0.02f), Is.False);
        brain.SetWalkAnimation(true);
        Assert.That((bool)Call(brain, "ShouldPlayWalkAnimation", 0.02f, 0.2f), Is.True);
        brain.Movement.StopMove();
        Assert.That((bool)Call(brain, "ShouldPlayWalkAnimation", 0.1f, 0.02f), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void UphillOvershoot_DoesNotTurnBackToLowerWaypoint(bool grounded)
    {
        var npc = Npc(_floor + new Vector3(0f, 1f, 1f), 18);
        Set(npc, "_waypointArrivalThreshold", 0.5f);
        Set(npc, "_hasGroundContact", grounded);
        Set(npc, "_currentPath", new List<Vector3>
        {
            _floor - new Vector3(0f, 1f, 1f), _floor
        });
        Assert.That((bool)Call(npc, "HasReachedWaypoint", 1, npc.transform.position, Vector3.up), Is.True);
    }

    [Test]
    public void WalkAnimation_StopsAfterSustainedSlowdown()
    {
        var brain = WalkBrain();
        brain.SetWalkAnimation(true);
        for (int i = 0; i < 7; i++)
            Assert.That((bool)Call(brain, "ShouldPlayWalkAnimation", 0f, 0.02f), Is.True);
        Assert.That((bool)Call(brain, "ShouldPlayWalkAnimation", 0f, 0.02f), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MovementFriction_RestoresOriginalOnStopAndDisable(bool disable)
    {
        var npc = Npc(_floor, 18);
        npc.TryGetComponent<CapsuleCollider>(out var body);
        var original = new PhysicsMaterial("検証用の停止摩擦") { staticFriction = 0.7f, dynamicFriction = 0.6f };
        try
        {
            body.sharedMaterial = original;
            Call(npc, "SetMovementFriction", true);
            var moving = body.sharedMaterial;
            Assert.That(moving, Is.Not.SameAs(original));
            Assert.That(moving.staticFriction, Is.Zero);
            Assert.That(moving.dynamicFriction, Is.Zero);
            Assert.That(moving.frictionCombine, Is.EqualTo(PhysicsMaterialCombine.Minimum));
            Call(npc, "SetMovementFriction", true);
            Assert.That(body.sharedMaterial, Is.SameAs(moving), "移動中にマテリアルを作り直さない");
            if (disable) Call(npc, "OnDisable");
            else npc.StopMove();
            Assert.That(body.sharedMaterial, Is.SameAs(original));
            Assert.That(original.staticFriction, Is.EqualTo(0.7f));
        }
        finally { body.sharedMaterial = null; Object.DestroyImmediate(original); }
    }

    private NPCBrain WalkBrain()
    {
        var npc = Npc(_floor, 18);
        var brain = npc.gameObject.AddComponent<NPCBrain>();
        Set(brain, "_movement", npc);
        Set(brain, "_walkSpeedThreshold", 0.025f);
        Set(npc, "_isMoving", true);
        return brain;
    }

    [Test]
    public void WaterEscape_StillMovesWithoutAnActivePath()
    {
        var npc = Npc(_floor, 18);
        npc.StopMove();
        Set(npc, "_isEscapingWater", true);
        Set(npc, "_waterEscapeTarget", _floor + Vector3.forward * 3f);
        Set(npc, "_waterEscapeCheckInterval", 1000f);
        Physics.SyncTransforms();
        Assert.That((bool)Call(npc, "TryEscapeFromWater"), Is.True);
        Assert.That(npc.IsMoving, Is.False, "水場からの直接移動は経路を作らない");
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.GetAccumulatedForce().z, Is.GreaterThan(0f));
    }

    [Test]
    public void IdleBraking_CancelsSlopeGravityAndSlowsSliding()
    {
        var npc = Npc(_floor, 18);
        Vector3 normal = Quaternion.AngleAxis(-25f, Vector3.right) * Vector3.up;
        Set(npc, "_hasGroundContact", true);
        Set(npc, "_groundNormal", normal);
        npc.TryGetComponent<Rigidbody>(out var rb);
        rb.linearVelocity = Vector3.ProjectOnPlane(Vector3.forward, normal).normalized * 0.5f;
        Vector3 expected = -rb.linearVelocity * 10f;
        Call(npc, "ApplyIdleBraking");
        Vector3 netAcceleration = rb.GetAccumulatedForce() / rb.mass + Vector3.down * 20f;
        Assert.That(Vector3.Distance(Vector3.ProjectOnPlane(netAcceleration, normal), expected), Is.LessThan(0.001f));
    }

    [Test]
    public void IdleBraking_DoesNotHoldAirborneNpc()
    {
        var npc = Npc(_floor, 18);
        Call(npc, "ApplyIdleBraking");
        npc.TryGetComponent<Rigidbody>(out var rb);
        Assert.That(rb.GetAccumulatedForce(), Is.EqualTo(Vector3.zero));
    }

    [Test]
    public void SlowStep_KeepsSingleTreadSupportUntilFootCrossesEdge()
    {
        var npc = StepCase(0.2f, 0);
        npc.MoveSpeed = 0.15f;
        Call(npc, "TryStepUp", Vector3.up);
        npc.TryGetComponent<Rigidbody>(out var rb);
        var lifted = rb.position;
        for (int i = 0; i < 40; i++)
        {
            rb.linearVelocity = Vector3.down * 0.4f;
            Assert.That((bool)Call(npc, "TryMaintainStepSupport", Vector3.up), Is.True);
        }
        Assert.That(rb.position.y, Is.EqualTo(lifted.y).Within(0.001f), "同じ踏面より高く積み上げない");
        Assert.That(rb.linearVelocity.y, Is.Zero.Within(0.001f));
        rb.position += Vector3.forward * 0.7f;
        Assert.That((bool)Call(npc, "TryMaintainStepSupport", Vector3.up), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StepSupport_ReleasesWhenTreadDisappearsOrNpcTurnsAway(bool turnsAway)
    {
        var npc = StepCase(0.2f, 0);
        Call(npc, "TryStepUp", Vector3.up);
        if (turnsAway) Set(npc, "_moveDirection", Vector3.back);
        else Get<Collider>(npc, "_stepSupportCollider").enabled = false;
        Assert.That((bool)Call(npc, "TryMaintainStepSupport", Vector3.up), Is.False);
        Assert.That(Get<Collider>(npc, "_stepSupportCollider"), Is.Null);
    }

    [Test]
    public void StopMove_ReleasesStepSupport()
    {
        var npc = StepCase(0.2f, 0);
        Call(npc, "TryStepUp", Vector3.up);
        npc.StopMove();
        Assert.That((bool)Call(npc, "TryMaintainStepSupport", Vector3.up), Is.False);
    }

    [TestCase(0f)]
    [TestCase(90f)]
    [TestCase(180f)]
    public void TalkFacing_ConvergesWithInterpolationAndReleasesAfterExit(float latitude)
    {
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        try
        {
            Quaternion frame = Quaternion.AngleAxis(latitude, Vector3.forward);
            Vector3 up = frame * Vector3.up;
            var npc = Npc(_planet.transform.position + up * 100f, 18);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(npc.gameObject, scene);
            Set(npc, "_gravityStrength", 0f);
            npc.TryGetComponent<Rigidbody>(out var body);
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.rotation = Quaternion.LookRotation(Vector3.back, up);
            Assert.That(body.isKinematic, Is.False);
            Assert.That(body.constraints, Is.EqualTo(RigidbodyConstraints.FreezeRotation));
            var brain = npc.gameObject.AddComponent<NPCBrain>();
            Set(brain, "_movement", npc);
            var target = Create("会話相手", body.position + Vector3.forward * 3f + up * 2f).transform;
            var talk = new TalkState(brain);
            talk.SetTarget(target);
            talk.Enter();
            var physics = UnityEngine.PhysicsSceneExtensions.GetPhysicsScene(scene);
            for (int i = 0; i < 100; i++)
            {
                talk.Tick();
                talk.FixedTick();
                Call(npc, "FixedUpdate");
                physics.Simulate(Time.fixedDeltaTime);
            }
            Assert.That(Vector3.Angle(body.rotation * Vector3.forward, Vector3.forward), Is.LessThan(0.1f));
            Assert.That(Vector3.Angle(body.rotation * Vector3.up, up), Is.LessThan(0.1f));
            Assert.That(body.interpolation, Is.EqualTo(RigidbodyInterpolation.Interpolate));

            talk.Exit();
            target.position = body.position + Vector3.back * 3f;
            for (int i = 0; i < 20; i++)
            {
                Call(npc, "FixedUpdate");
                physics.Simulate(Time.fixedDeltaTime);
            }
            Assert.That(Vector3.Angle(body.rotation * Vector3.forward, Vector3.forward), Is.LessThan(0.1f),
                "会話を終了した後は以前の相手を追わない");
        }
        finally
        {
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    [Test]
    public void NeighbourApproach_OverlappingBodiesMoveApart()
    {
        var npc = Npc(_floor, 18);
        Npc(_floor + Vector3.forward * 0.6f, 18);
        Vector3 velocity = (Vector3)Call(npc, "LimitNeighbourApproach", Vector3.forward * 0.2f, Vector3.up);
        Assert.That(Vector3.Dot(velocity, Vector3.forward), Is.LessThan(0f));
        Assert.That(velocity.y, Is.Zero.Within(0.0001f));
    }

    [Test]
    public void NeighbourApproach_DistantBodiesKeepTheirSpeed()
    {
        var npc = Npc(_floor, 18);
        Npc(_floor + Vector3.forward * 3f, 18);
        Vector3 velocity = (Vector3)Call(npc, "LimitNeighbourApproach", Vector3.forward * 0.2f, Vector3.up);
        Assert.That(Vector3.Distance(velocity, Vector3.forward * 0.2f), Is.LessThan(0.0001f));
    }

    [Test]
    public void NeighbourApproach_HorizontalCapsuleUsesBodyLength()
    {
        var npc = Npc(_floor, 18);
        npc.TryGetComponent<CapsuleCollider>(out var capsule);
        capsule.direction = 2;
        capsule.height = 1.6f;
        Assert.That((float)Call(npc, "GetSeparationRadius"), Is.EqualTo(0.8f).Within(0.0001f));
    }

    [TestCase(3f)]
    [TestCase(-200f)]
    public void NeighbourApproach_DifferentHeightDoesNotBlock(float height)
    {
        var npc = Npc(_floor, 18);
        Npc(_floor + Vector3.up * height + Vector3.forward * 0.6f, 18);
        Physics.SyncTransforms();
        Vector3 velocity = (Vector3)Call(npc, "LimitNeighbourApproach", Vector3.forward * 0.2f, Vector3.up);
        Assert.That(Vector3.Distance(velocity, Vector3.forward * 0.2f), Is.LessThan(0.0001f));
        Set(npc, "_moveDirection", Vector3.forward);
        Set(npc, "_separationTickInterval", 1);
        Call(npc, "ApplySeparation");
        Assert.That(Get<Vector3>(npc, "_separationForce").sqrMagnitude, Is.LessThan(0.0001f));
    }

    private SphericalMovement StepCase(float height, int layer)
    {
        var npc = Npc(_floor + Vector3.up * 0.015f, layer);
        Box("段差", _floor + new Vector3(0f, height * 0.5f, 1.34f), new Vector3(4f, height, 2f));
        Set(npc, "_isMoving", true);
        Set(npc, "_moveDirection", Vector3.forward);
        Set(npc, "_hasGroundContact", true);
        Physics.SyncTransforms();
        return npc;
    }

    private SphericalMovement Npc(Vector3 position, int layer)
    {
        var go = Create("検証NPC", position);
        go.layer = layer;
        var capsule = go.AddComponent<CapsuleCollider>();
        capsule.radius = 0.4f;
        capsule.height = 0.9f;
        capsule.center = Vector3.up * 0.45f;
        var movement = go.AddComponent<SphericalMovement>();
        Call(movement, "Awake");
        Call(movement, "OnEnable");
        movement.SetPlanet(_planet);
        movement.MoveSpeed = 1.8f;
        return movement;
    }

    private GameObject Create(string name, Vector3 position)
    {
        var go = new GameObject(name);
        go.transform.position = position;
        _objects.Add(go);
        return go;
    }

    private GameObject Box(string name, Vector3 position, Vector3 size)
    {
        var go = Create(name, position);
        go.AddComponent<BoxCollider>().size = size;
        return go;
    }

    private static object Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, Private).Invoke(target, args);

    private static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, Private).SetValue(target, value);

    private static T Get<T>(object target, string field) =>
        (T)target.GetType().GetField(field, Private).GetValue(target);
}
