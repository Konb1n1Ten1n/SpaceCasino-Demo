using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using Mirror;
using NUnit.Framework;
using SpaceCasino.Network;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class CasinoTableIsolationTests
{
    const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.NonPublic;

    [TestCase(false)]
    [TestCase(true)]
    public void CasinoPointerReleaseStillReachesTheSourceAfterTheVisibleButtonCloses(bool disabled)
    {
        var events = new GameObject("events", typeof(UnityEngine.EventSystems.EventSystem));
        var source = new GameObject("source", typeof(UnityEngine.EventSystems.EventTrigger));
        var visible = new GameObject("visible", typeof(UnityEngine.UI.Button), typeof(SpaceCasino.UI.OasCasinoCommandRelay));
        var modelRoot = new GameObject("model");
        modelRoot.SetActive(false);
        var model = modelRoot.AddComponent<ModelUICameraCtrl>();
        try
        {
            source.TryGetComponent(out UnityEngine.EventSystems.EventTrigger trigger);
            var down = new UnityEngine.EventSystems.EventTrigger.Entry { eventID = UnityEngine.EventSystems.EventTriggerType.PointerDown };
            var up = new UnityEngine.EventSystems.EventTrigger.Entry { eventID = UnityEngine.EventSystems.EventTriggerType.PointerUp };
            down.callback.AddListener(model.ButtonClickDownAnimation);
            up.callback.AddListener(model.ButtonClickUpAnimation);
            trigger.triggers.Add(down);
            trigger.triggers.Add(up);
            visible.TryGetComponent(out SpaceCasino.UI.OasCasinoCommandRelay relay);
            visible.TryGetComponent(out UnityEngine.UI.Button button);
            relay.Source = source;
            relay.OnPointerDown(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current));
            Assert.That(model.isClickAnimation, Is.True);
            if (disabled)
            {
                visible.SetActive(false);
                typeof(SpaceCasino.UI.OasCasinoCommandRelay).GetMethod("OnDisable", InstanceFlags).Invoke(relay, null);
            }
            else button.interactable = false;
            if (!disabled) relay.OnPointerUp(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current));
            foreach (Tween tween in DOTween.TweensByTarget(source.transform)) tween.SetUpdate(UpdateType.Manual);
            DOTween.ManualUpdate(1f, 1f);
            Assert.That(model.isClickAnimation, Is.False);
        }
        finally
        {
            Object.DestroyImmediate(visible);
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(modelRoot);
            Object.DestroyImmediate(events);
        }
    }

    [Test]
    public void RemotePlayerSpeechBubblePrefabProvidesItsFadeGroup()
    {
        var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/SpeechBubble.prefab");
        Assert.That(prefab, Is.Not.Null);
        Assert.That(prefab.TryGetComponent(out SpeechBubble bubble), Is.True);
        var group = (RendererGroupAlpha)typeof(SpeechBubble).GetField("m_Group", InstanceFlags).GetValue(bubble);
        Assert.That(group, Is.Not.Null);
        Assert.That(group.transform, Is.EqualTo(prefab.transform));
    }

    [Test]
    public void AddingABetBeforeTheReadyFadeOutCompletesKeepsTheReadyButtonVisible()
    {
        var root = new GameObject("roulette-ready-race");
        root.SetActive(false);
        var readyRoot = new GameObject("ready", typeof(RendererGroupAlpha));
        try
        {
            var roulette = root.AddComponent<RouletteCtrl>();
            readyRoot.TryGetComponent(out RendererGroupAlpha ready);
            var type = typeof(RouletteCtrl);
            var setVisibility = type.GetMethod("SetReadyUiVisibility", InstanceFlags);
            var tweenField = type.GetField("m_ReadyFadeTween", InstanceFlags);
            setVisibility.Invoke(roulette, new object[] { ready, false });
            ((Tween)tweenField.GetValue(roulette)).SetUpdate(UpdateType.Manual);
            setVisibility.Invoke(roulette, new object[] { ready, true });
            Assert.That(readyRoot.activeSelf, Is.True, "visible-before-manual-update");
            ((Tween)tweenField.GetValue(roulette)).SetUpdate(UpdateType.Manual);
            DOTween.ManualUpdate(1f, 1f);
            Assert.That(readyRoot.activeSelf, Is.True, "visible-after-manual-update alpha=" + ready.Alpha);
            Assert.That(ready.Alpha, Is.EqualTo(1f));
        }
        finally { Object.DestroyImmediate(root); Object.DestroyImmediate(readyRoot); }
    }

    [Test]
    public void NonPresentingRouletteDoesNotDriveSharedUiFromItsPreviousBetState()
    {
        var root = new GameObject("background-roulette");
        root.SetActive(false);
        try
        {
            var roulette = root.AddComponent<RouletteCtrl>();
            var type = typeof(RouletteCtrl);
            type.GetField("m_PrevHasBet", InstanceFlags).SetValue(roulette, true);
            Assert.DoesNotThrow(() => type.GetMethod("Update", InstanceFlags).Invoke(roulette, null));
            Assert.That(type.GetField("m_PrevHasBet", InstanceFlags).GetValue(roulette), Is.True);
        }
        finally { Object.DestroyImmediate(root); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SeatTakeoverNoticeIsOnlyShownToParticipantsOfThatTable(bool seatedHere)
    {
        var localMode = typeof(LocalNetConfig).GetField("<IsLocalMode>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        bool previousMode = LocalNetConfig.IsLocalMode;
        var root = new GameObject("notification-table", typeof(NetworkIdentity), typeof(CasinoTableSession));
        try
        {
            localMode.SetValue(null, true);
            root.TryGetComponent(out CasinoTableSession session);
            var type = typeof(CasinoTableSession);
            var seats = (SyncList<TableSeatState>)type.GetField("m_Seats", InstanceFlags).GetValue(session);
            seats.IsWritable = () => true;
            seats.IsRecording = () => false;
            if (seatedHere)
                seats.Add(new TableSeatState { Occupant = TableSeatOccupant.LocalOrRemotePlayer, SteamId = NetworkSteamId.Local });
            bool notified = false;
            session.OnSeatAbandoned += (seat, displayName) => notified = true;
            var receive = type.GetMethods(InstanceFlags).Single(method => method.Name.StartsWith("UserCode_RpcNotifySeatAbandoned"));
            receive.Invoke(session, new object[] { 1, "other", NetworkSteamId.Local + 1 });
            Assert.That(notified, Is.EqualTo(seatedHere));
        }
        finally { Object.DestroyImmediate(root); localMode.SetValue(null, previousMode); }
    }

    [Test]
    public void FinalDecisionStillReachesTheLocalPresentationAfterTheServerReleasesItsSeat()
    {
        var localMode = typeof(LocalNetConfig).GetField("<IsLocalMode>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        bool previousMode = LocalNetConfig.IsLocalMode;
        var root = new GameObject("departing-table", typeof(NetworkIdentity), typeof(CasinoTableSession));
        try
        {
            localMode.SetValue(null, true);
            root.TryGetComponent(out CasinoTableSession session);
            var type = typeof(CasinoTableSession);
            var seats = (SyncList<TableSeatState>)type.GetField("m_Seats", InstanceFlags).GetValue(session);
            seats.IsWritable = () => true;
            seats.IsRecording = () => false;
            seats.Add(new TableSeatState { Occupant = TableSeatOccupant.LocalOrRemotePlayer, SteamId = NetworkSteamId.Local });
            Assert.That(session.RequestSeatAsync(default).GetAwaiter().GetResult(), Is.EqualTo(TableSeatClaimResult.Seated));
            type.GetField("m_DetachedAuthorityEnabled", InstanceFlags).SetValue(session, true);
            seats[0] = default;
            var receive = type.GetMethods(InstanceFlags).Single(method => method.Name.StartsWith("UserCode_RpcReceiveDecision"));
            var decision = new TableDecision { Sequence = 1, SeatIndex = 0, DecisionType = 6, Payload = new long[] { 0 } };
            receive.Invoke(session, new object[] { decision });
            Assert.That(session.TryConsumeDecision(0, 6, out var payload), Is.True);
            Assert.That(payload, Is.EqualTo(new long[] { 0 }));
            session.InvalidateDetachedInputRequests();
            receive.Invoke(session, new object[] { decision });
            Assert.That(session.TryConsumeDecision(0, 6, out _), Is.False);
        }
        finally { Object.DestroyImmediate(root); localMode.SetValue(null, previousMode); }
    }

    [Test]
    public void StartingAnInputInsideAnAwaitArgumentDoesNotReplaceTheEnclosingCardFlowToken()
    {
        var root = new GameObject("cards");
        root.SetActive(false);
        using var input = new System.Threading.CancellationTokenSource();
        try
        {
            var card = root.AddComponent<PlayCardCtrl>();
            var type = typeof(PlayCardCtrl);
            type.GetMethod("BeginLocalCardFlow", InstanceFlags).Invoke(card, null);
            var method = type.GetMethod("TutorialAwait", InstanceFlags, null, new[] { typeof(UniTask) }, null);
            var pending = new UniTaskCompletionSource();
            UniTask StartInputThenReturnPending()
            {
                type.GetField("m_LocalCardInputToken", InstanceFlags).SetValue(card, input.Token);
                return pending.Task;
            }
            var enclosing = ((UniTask)method.Invoke(card, new object[] { StartInputThenReturnPending() })).Preserve();
            input.Cancel();
            Assert.That(enclosing.Status, Is.EqualTo(UniTaskStatus.Pending));
            pending.TrySetResult();
            Assert.DoesNotThrow(() => enclosing.GetAwaiter().GetResult());
        }
        finally { Object.DestroyImmediate(root); }
    }

    [UnityEngine.TestTools.UnityTest]
    public System.Collections.IEnumerator CancelingInputWaitsForDeferredUiCleanupWithoutRegisteringTwice()
    {
        return UniTask.ToCoroutine(async () =>
        {
            var root = new GameObject("canceling-table", typeof(NetworkIdentity), typeof(CasinoTableSession));
            using var cancellation = new System.Threading.CancellationTokenSource();
            try
            {
                root.TryGetComponent(out CasinoTableSession session);
                bool closed = false;
                var wait = session.CollectDetachedLocalInputAsync(0, 2, 2, async token =>
                {
                    try
                    {
                        await UniTask.WaitUntil(() => false, cancellationToken: token);
                        return false;
                    }
                    finally
                    {
                        await UniTask.Yield();
                        closed = true;
                    }
                }, _ => throw new InvalidOperationException(), cancellation.Token).ToAsyncLazy().Task;
                cancellation.Cancel();
                bool canceled = false;
                try { await wait; }
                catch (OperationCanceledException) { canceled = true; }
                Assert.That(canceled, Is.True);
                Assert.That(closed, Is.True);
            }
            finally { cancellation.Cancel(); Object.DestroyImmediate(root); }
        });
    }

    [UnityEngine.TestTools.UnityTest]
    public System.Collections.IEnumerator ServerDecisionClosesAnUnansweredScreenWithoutConsumingItsResult()
    {
        return Cysharp.Threading.Tasks.UniTask.ToCoroutine(async () =>
        {
            var root = new GameObject("table", typeof(NetworkIdentity), typeof(CasinoTableSession));
            using var cancellation = new System.Threading.CancellationTokenSource();
            try
            {
                root.TryGetComponent(out CasinoTableSession session);
                bool closed = false;
                var decision = new long[] { 2, 15 };
                var wait = session.CollectDetachedLocalInputAsync(0, 2, 2, async token =>
                {
                    try
                    {
                        await new Cysharp.Threading.Tasks.UniTaskCompletionSource<bool>().Task.AttachExternalCancellation(token);
                        return false;
                    }
                    finally { closed = true; }
                }, _ => throw new InvalidOperationException(), cancellation.Token).Preserve();
                var queues = (Dictionary<(int, int), Queue<long[]>>)typeof(CasinoTableSession)
                    .GetField("m_DecisionQueues", InstanceFlags).GetValue(session);
                queues[(0, 2)] = new Queue<long[]>(new[] { decision });
                await wait;
                Assert.That(closed, Is.True);
                Assert.That(session.TryConsumeDecision(0, 2, out var result), Is.True);
                Assert.That(result, Is.SameAs(decision));
                Assert.That(((HashSet<(int, int)>)typeof(CasinoTableSession)
                    .GetField("m_ClientReadyInputs", InstanceFlags).GetValue(session)).Contains((0, 2)), Is.False);
            }
            finally { cancellation.Cancel(); Object.DestroyImmediate(root); }
        });
    }

    [Test]
    public void AuthorityCanRegisterBeforeMirrorAssignsItsNetworkIdentity()
    {
        var root = new GameObject("early-table", typeof(NetworkIdentity));
        try
        {
            var session = root.AddComponent<CasinoTableSession>();
            Assert.That(session.netIdentity, Is.Null);
            Assert.DoesNotThrow(() => session.RegisterDetachedAuthority(_ => Cysharp.Threading.Tasks.UniTask.CompletedTask));
            Assert.That(session.DetachedAuthorityEnabled, Is.False);
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void LateActionKeepsItsOriginalRequestWhileNextTurnWaitsForItsOwnScreen()
    {
        var root = new GameObject("table", typeof(NetworkIdentity), typeof(CasinoTableSession));
        try
        {
            root.TryGetComponent(out CasinoTableSession session);
            var type = typeof(CasinoTableSession);
            var latest = (Dictionary<(int, int), int>)type.GetField("m_ClientInputRequests", InstanceFlags).GetValue(session);
            var ready = (HashSet<(int, int)>)type.GetField("m_ClientReadyInputs", InstanceFlags).GetValue(session);
            var key = (1, 2);
            latest[key] = 10;
            ready.Add(key);
            var bind = type.GetMethod("TryBindDetachedInputRequest", InstanceFlags);
            var take = type.GetMethod("TryTakeDetachedInputRequest", InstanceFlags);
            object[] args = { key, 0 };
            Assert.That(bind.Invoke(session, args), Is.True);
            Assert.That(args[1], Is.EqualTo(10));
            latest[key] = 11;
            Assert.That(bind.Invoke(session, args), Is.False);
            Assert.That(take.Invoke(session, args), Is.True);
            Assert.That(args[1], Is.EqualTo(10));
            Assert.That(latest[key], Is.EqualTo(11));
            ready.Add(key);
            Assert.That(bind.Invoke(session, args), Is.True);
            Assert.That(args[1], Is.EqualTo(11));
            Assert.That(take.Invoke(session, args), Is.True);
            Assert.That(args[1], Is.EqualTo(11));
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void DestroyingCardInteractionCancelsBeforeDisposingAndKeepsItsCancelledToken()
    {
        var root = new GameObject("cards");
        root.SetActive(false);
        try
        {
            var card = root.AddComponent<PlayCardCtrl>();
            var type = typeof(PlayCardCtrl);
            type.GetMethod("BeginLocalCardFlow", InstanceFlags).Invoke(card, null);
            var token = (System.Threading.CancellationToken)type.GetProperty("TutorialCardToken", InstanceFlags).GetValue(card);
            Assert.DoesNotThrow(() => type.GetMethod("OnDestroy", InstanceFlags).Invoke(card, null));
            Assert.That(token.IsCancellationRequested, Is.True);
            Assert.That(type.GetProperty("TutorialCardToken", InstanceFlags).GetValue(card), Is.EqualTo(token));
            Assert.That(type.GetField("m_LocalCardFlowCts", InstanceFlags).GetValue(card), Is.Null);
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void DecisionsAtOneTableDoNotConsumeAnotherTablesQueue()
    {
        var first = new GameObject("first", typeof(NetworkIdentity), typeof(CasinoTableSession));
        var second = new GameObject("second", typeof(NetworkIdentity), typeof(CasinoTableSession));
        try
        {
            first.TryGetComponent(out CasinoTableSession a);
            second.TryGetComponent(out CasinoTableSession b);
            var field = typeof(CasinoTableSession).GetField("m_DecisionQueues", InstanceFlags);
            var aQueue = (Dictionary<(int, int), Queue<long[]>>)field.GetValue(a);
            var bQueue = (Dictionary<(int, int), Queue<long[]>>)field.GetValue(b);
            aQueue[(0, 1)] = new Queue<long[]>(new[] { new long[] { 11 } });
            bQueue[(0, 1)] = new Queue<long[]>(new[] { new long[] { 22 } });
            Assert.That(a.TryConsumeDecision(0, 1, out var fromA), Is.True);
            Assert.That(fromA, Is.EqualTo(new long[] { 11 }));
            Assert.That(a.TryConsumeDecision(0, 1, out _), Is.False);
            Assert.That(b.TryConsumeDecision(0, 1, out var fromB), Is.True);
            Assert.That(fromB, Is.EqualTo(new long[] { 22 }));
        }
        finally { Object.DestroyImmediate(first); Object.DestroyImmediate(second); }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(9)]
    [TestCase(1000)]
    [TestCase(int.MaxValue)]
    public void BaccaratNpcDecisionPreservesInputBalanceAndNeverExceedsIt(int balance)
    {
        var method = typeof(PlayCardCtrl).GetMethod("CreateNpcBaccaratBetPayload", BindingFlags.Static | BindingFlags.NonPublic);
        var random = UnityEngine.Random.state;
        try
        {
            for (int strength = 0; strength < 5; strength++)
                for (int seed = 0; seed < 100; seed++)
                {
                    UnityEngine.Random.InitState(seed);
                    var slot = new PlayerSlot { chips = balance, npcStrength = (NpcStrength)strength };
                    var payload = (long[])method.Invoke(null, new object[] { slot });
                    Assert.That(slot.chips, Is.EqualTo(balance));
                    Assert.That(payload.Length, Is.EqualTo(5));
                    Assert.That(payload.All(value => value >= 0), Is.True);
                    Assert.That(payload.Sum(), Is.LessThanOrEqualTo(balance));
                    Assert.That(payload.Take(3).Count(value => value > 0), Is.LessThanOrEqualTo(1));
                    Assert.That(payload.Skip(3).Count(value => value > 0), Is.LessThanOrEqualTo(1));
                }
        }
        finally { UnityEngine.Random.state = random; }
    }

    [Test]
    public void TiltedDiceAxisIsIndependentOfWorldGravity()
    {
        var table = new GameObject("tilted");
        try
        {
            table.transform.rotation = Quaternion.Euler(31f, 82f, -17f);
            var view = table.AddComponent<ChinchiroView>();
            var up = (Vector3)typeof(ChinchiroView).GetProperty("PhysicsUp", InstanceFlags).GetValue(view);
            Assert.That(Vector3.Dot(up, table.transform.up), Is.GreaterThan(0.99999f));
            Assert.That(Vector3.Dot(up, Vector3.up), Is.LessThan(0.99f));
        }
        finally { Object.DestroyImmediate(table); }
    }

    [Test]
    public void SlotDisconnectCompletesPendingClaimsWhoseContinuationsRemoveThemselves()
    {
        var root = new GameObject("network", typeof(NetworkIdentity), typeof(PlanetNetworkSync));
        try
        {
            root.TryGetComponent(out PlanetNetworkSync sync);
            var field = typeof(PlanetNetworkSync).GetField("m_CasinoSoloPending", InstanceFlags);
            var pending = (System.Collections.IDictionary)field.GetValue(sync);
            Type completionType = field.FieldType.GetGenericArguments()[1];
            bool notified = false;
            sync.OnCasinoSoloDisconnected += () => notified = true;
            for (int key = 1; key <= 2; key++)
            {
                object completion = Activator.CreateInstance(completionType);
                pending.Add(key, completion);
                object task = completionType.GetProperty("Task").GetValue(completion);
                object awaiter = task.GetType().GetMethod("GetAwaiter").Invoke(task, null);
                int capturedKey = key;
                Action remove = () => pending.Remove(capturedKey);
                awaiter.GetType().GetMethod("OnCompleted").Invoke(awaiter, new object[] { remove });
            }
            Assert.DoesNotThrow(() => typeof(PlanetNetworkSync).GetMethod("StopCasinoSoloClient", InstanceFlags).Invoke(sync, null));
            Assert.That(pending.Count, Is.Zero);
            Assert.That(notified, Is.True);
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void SoloCabinetsWithDuplicateNamesHaveDifferentStableKeys()
    {
        var root = new GameObject("root");
        try
        {
            var first = new GameObject("slot");
            var second = new GameObject("slot");
            first.transform.SetParent(root.transform);
            second.transform.SetParent(root.transform);
            Assert.That(PlanetNetworkSync.CasinoSoloKey(first.transform),
                Is.Not.EqualTo(PlanetNetworkSync.CasinoSoloKey(second.transform)));
        }
        finally { Object.DestroyImmediate(root); }
    }
}
