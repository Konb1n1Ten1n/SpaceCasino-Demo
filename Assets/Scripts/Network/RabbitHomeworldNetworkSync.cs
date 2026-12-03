using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Mirror;
using SpaceCasino.RabbitHomeworld;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>訪問解放・頼み事・住民をホストの世界として配信する。ゲストのセーブへは適用しない。</summary>
    public sealed class RabbitHomeworldNetworkSync : NetworkBehaviour
    {
        public static RabbitHomeworldNetworkSync Instance { get; private set; }
        RabbitHomeworldController m_World;
        RabbitHomeworldController m_Snagon;
        int m_NextRequestId = 1;
        ulong m_Revision;
        int m_ClientEpoch;
        readonly Dictionary<int, UniTaskCompletionSource<bool>> m_Pending = new();
        readonly Dictionary<(NetworkConnectionToClient, int), bool> m_Results = new();
        readonly Queue<(NetworkConnectionToClient, int)> m_ResultOrder = new();
        void Awake() { Instance = this; }
        void OnDestroy() { if (Instance == this) Instance = null; CompletePending(); }
        public override void OnStartServer()
        {
            m_Revision = 0;
            m_World = RabbitHomeworldController.Instance;
            m_Snagon = RabbitHomeworldController.Snagon;
            if (m_World != null) m_World.StateChanged += Publish;
            if (m_Snagon != null) m_Snagon.StateChanged += PublishSnagon;
        }
        public override void OnStopServer()
        {
            if (m_World != null) m_World.StateChanged -= Publish;
            if (m_Snagon != null) m_Snagon.StateChanged -= PublishSnagon;
            m_Results.Clear(); m_ResultOrder.Clear();
        }
        public override void OnStartClient()
        {
            m_ClientEpoch++;
            if (!isServer)
            {
                RabbitHomeworldController.Instance?.EnterGuestWorld();
                RabbitHomeworldController.Snagon?.EnterGuestWorld();
                CmdSnapshot();
            }
        }
        public override void OnStopClient() { m_ClientEpoch++; CompletePending(); }
        void CompletePending()
        {
            foreach (var promise in m_Pending.Values) promise.TrySetResult(false);
            m_Pending.Clear();
        }
        [Server] void Publish() => PublishWorld(m_World);
        [Server] void PublishSnagon() => PublishWorld(m_Snagon);
        [Server] void PublishWorld(RabbitHomeworldController world)
        {
            if (world == null || !world.IsReady) return;
            RpcSnapshot(world.WorldId, ++m_Revision, world.EffectiveVisitGrowthStage,
                world.GetQuestStates(), world.GetRespawnUnix(0), world.GetRespawnUnix(1), world.GetResidentIds());
        }
        [Command(requiresAuthority = false)] void CmdSnapshot(NetworkConnectionToClient sender = null)
        {
            if (sender == null) return;
            SendSnapshot(sender, m_World);
            SendSnapshot(sender, m_Snagon);
        }
        void SendSnapshot(NetworkConnectionToClient sender, RabbitHomeworldController world)
        {
            if (world == null || !world.IsReady) return;
            TargetSnapshot(sender, world.WorldId, ++m_Revision, world.EffectiveVisitGrowthStage,
                world.GetQuestStates(), world.GetRespawnUnix(0), world.GetRespawnUnix(1), world.GetResidentIds());
        }
        [ClientRpc] void RpcSnapshot(GamePlanetId planet, ulong revision, int maxGrowth, int[] quests, long respawn0, long respawn1, string[] ids)
        {
            if (!isServer) ApplySnapshotAsync(m_ClientEpoch, planet, revision, maxGrowth, quests, respawn0, respawn1, ids).Forget();
        }
        [TargetRpc] void TargetSnapshot(NetworkConnectionToClient target, GamePlanetId planet, ulong revision, int maxGrowth, int[] quests, long respawn0, long respawn1, string[] ids)
        {
            if (!isServer) ApplySnapshotAsync(m_ClientEpoch, planet, revision, maxGrowth, quests, respawn0, respawn1, ids).Forget();
        }
        async UniTaskVoid ApplySnapshotAsync(int epoch, GamePlanetId planet, ulong revision, int maxGrowth, int[] quests, long respawn0, long respawn1, string[] ids)
        {
            try
            {
                await UniTask.WaitUntil(() => epoch != m_ClientEpoch ||
                    RabbitHomeworldController.ForPlanet(planet) is { IsReady: true } &&
                    SaveManager.Instance != null && SaveManager.Instance.IsLoadCompleted,
                    cancellationToken: this.GetCancellationTokenOnDestroy());
                if (epoch == m_ClientEpoch && isClient && NetworkClient.active)
                    RabbitHomeworldController.ForPlanet(planet)?.ApplyHostSnapshot(revision, maxGrowth, quests, respawn0, respawn1, ids);
            }
            catch (OperationCanceledException) { }
        }
        bool IsAtTarget(NetworkConnectionToClient sender, RabbitHomeworldController world, Transform target)
        {
            return sender != null && sender.identity != null && target != null &&
                sender.identity.TryGetComponent<NetworkPlayerAvatar>(out var avatar) &&
                avatar.Location == (world.IsSnagon ? PlayerLocation.SnagonHomeworld : PlayerLocation.RabbitHomeworld) &&
                (avatar.transform.position - target.position).sqrMagnitude <= 30f * 30f;
        }
        void Remember((NetworkConnectionToClient, int) key, bool result)
        {
            m_Results[key] = result; m_ResultOrder.Enqueue(key);
            while (m_ResultOrder.Count > 256) m_Results.Remove(m_ResultOrder.Dequeue());
        }
        [Command(requiresAuthority = false)] void CmdAct(GamePlanetId planet, RabbitWorldAction action, int shopId, string individualId, int requestId,
            NetworkConnectionToClient sender = null)
        {
            if (sender == null) return;
            var key = (sender, requestId);
            if (!m_Results.TryGetValue(key, out bool result))
            {
                var world = RabbitHomeworldController.ForPlanet(planet);
                bool closing = world != null && world.IsSnagon && CameraManager.Instance?.UICanvasCtrl?.IsClosingHostSession == true;
                result = world != null && !closing && IsAtTarget(sender, world, world.GetActionTarget(action, shopId, individualId)) &&
                    world.TryAct(action, shopId, individualId);
                if (result && world.IsSnagon && action != RabbitWorldAction.Recruit)
                    SaveManager.Instance?.SaveImmediateAsync().Forget();
                Remember(key, result);
            }
            TargetResult(sender, requestId, result);
        }
        [Command(requiresAuthority = false)] void CmdPurchase(GamePlanetId planet, int shopId, int productId, int quantity, int requestId,
            NetworkConnectionToClient sender = null)
        {
            if (sender == null) return;
            var key = (sender, requestId);
            if (!m_Results.TryGetValue(key, out bool result))
            {
                var world = RabbitHomeworldController.ForPlanet(planet);
                result = world != null && world.ValidatePurchase(shopId, productId, quantity) &&
                    IsAtTarget(sender, world, world.GetActionTarget(RabbitWorldAction.AcceptQuest, shopId, null));
                Remember(key, result);
            }
            TargetResult(sender, requestId, result);
        }
        [TargetRpc] void TargetResult(NetworkConnectionToClient target, int requestId, bool result)
        { if (m_Pending.TryGetValue(requestId, out var promise)) promise.TrySetResult(result); }

        public UniTask<bool> RequestActionAsync(RabbitWorldAction action, int shopId, string individualId = null,
            GamePlanetId planet = GamePlanetId.RabbitHomeworld) =>
            SendAsync(id => CmdAct(planet, action, shopId, individualId ?? string.Empty, id));
        public UniTask<bool> RequestPurchaseAsync(int shopId, int productId, int quantity,
            GamePlanetId planet = GamePlanetId.RabbitHomeworld) =>
            SendAsync(id => CmdPurchase(planet, shopId, productId, quantity, id));
        async UniTask<bool> SendAsync(Action<int> send)
        {
            if (!isClient || !NetworkClient.active) return false;
            int id = m_NextRequestId++;
            var promise = new UniTaskCompletionSource<bool>();
            m_Pending[id] = promise;
            try
            {
                send(id);
                return await promise.Task.Timeout(TimeSpan.FromSeconds(5));
            }
            catch (TimeoutException) { return false; }
            finally { m_Pending.Remove(id); }
        }
    }
}
