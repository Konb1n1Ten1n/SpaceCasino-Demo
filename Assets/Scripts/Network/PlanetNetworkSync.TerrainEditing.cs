using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Mirror;
using SpaceCasino.NPC;
using UnityEngine;

namespace SpaceCasino.Network
{
    public partial class PlanetNetworkSync
    {
        const int TerrainChunkBytes = 8192;
        const int TerrainChunkObjects = 64;
        bool m_IsGuestBaseTerrainReady;
        bool m_TerrainWorldQueueRunning;
        int m_TerrainSnapshotSerial;
        int m_LastTerrainSnapshotSerial;
        int m_ReceivingTerrainSnapshotSerial;
        readonly Queue<Func<UniTask>> m_TerrainWorldQueue = new Queue<Func<UniTask>>();
        TerrainWorldSnapshot m_ReceivingTerrainWorld;
        CancellationTokenSource m_TerrainSessionCts;
        int m_TerrainSnapshotFailures;

        void ResetTerrainWorldSession()
        {
            StopTerrainWorldSession();
            m_TerrainSessionCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
            IsGuestTerrainReady = false;
            HasGuestTerrainFailed = false;
        }

        void StopTerrainWorldSession()
        {
            m_TerrainSessionCts?.Cancel();
            m_TerrainSessionCts?.Dispose();
            m_TerrainSessionCts = null;
            m_TerrainWorldQueue.Clear();
            m_ReceivingTerrainWorld = null;
            m_ReceivingTerrainSnapshotSerial = m_LastTerrainSnapshotSerial = m_TerrainSnapshotFailures = 0;
            m_IsGuestBaseTerrainReady = m_TerrainWorldQueueRunning = false;
        }

        sealed class TerrainWorldSnapshot
        {
            public int Serial, Revision, ExpectedChunks, NextChunk;
            public readonly List<byte> Terrain = new List<byte>();
            public readonly List<PlacedObjectNetData> Objects = new List<PlacedObjectNetData>();
        }

        bool RejectGuestEditDuringTerrainChange(NetworkConnectionToClient sender, int requestId)
        {
            if (m_IsHouseInterior || !TryResolveTerrainApplier(out var terrain) || !terrain.IsTerrainEditingBusy) return false;
            TargetGuestRequestResult(sender, requestId, false);
            return true;
        }

        [Server]
        void ServerOnTerrainEdited()
        {
            foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
                if (conn != null && conn.isReady) ServerSendTerrainWorldSnapshotAsync(conn).Forget();
        }

        async UniTaskVoid ServerSendTerrainWorldSnapshotAsync(NetworkConnectionToClient conn)
        {
            CancellationToken ct = this.GetCancellationTokenOnDestroy();
            float deadline = Time.realtimeSinceStartup + 20f;
            try
            {
                await UniTask.WaitUntil(() => !isServer || Time.realtimeSinceStartup >= deadline ||
                    (TryResolveTerrainApplier(out var t) && t.TerrainDeformation != null), cancellationToken: ct);
                if (!isServer || conn == null || !conn.isReady || !TryResolveTerrainApplier(out var terrain) || terrain.TerrainDeformation == null) return;
                PlanetCtrl planet = ResolvePlanet();
                if (planet == null) return;
                if (m_PlanetSeed == 0u && SaveManager.Instance != null && SaveManager.Instance.IsPlanetSeedReady)
                    m_PlanetSeed = SaveManager.Instance.PlanetSeed;
                ServerRefreshGrowth();
                byte[] bytes = terrain.CaptureTerrainSnapshot();
                int revision = terrain.TerrainRevision;
                var objects = planet.GetPlacedObjectsData();
                int serial = ++m_TerrainSnapshotSerial;
                int chunks = Mathf.Max(1, Mathf.Max((bytes.Length + TerrainChunkBytes - 1) / TerrainChunkBytes,
                    (objects.Count + TerrainChunkObjects - 1) / TerrainChunkObjects));
                // awaitを挟まず、地形と配置物を同じ世代として信頼順序付きで送る。
                for (int chunk = 0; chunk < chunks; chunk++)
                {
                    int offset = chunk * TerrainChunkBytes;
                    byte[] part = new byte[Mathf.Clamp(bytes.Length - offset, 0, TerrainChunkBytes)];
                    if (part.Length > 0) Buffer.BlockCopy(bytes, offset, part, 0, part.Length);
                    int start = chunk * TerrainChunkObjects;
                    var items = new PlacedObjectNetData[Mathf.Clamp(objects.Count - start, 0, TerrainChunkObjects)];
                    for (int i = 0; i < items.Length; i++)
                    {
                        var src = objects[start + i];
                        m_PlacedOwners.TryGetValue(src.UniqueId, out ulong owner);
                        items[i] = new PlacedObjectNetData { UniqueId = src.UniqueId, DataIndex = src.DataIndex,
                            LocalPosition = src.GetPosition(), LocalRotation = src.GetRotation(), OwnerSteamId = owner };
                    }
                    TargetTerrainWorldChunk(conn, serial, revision, chunk, chunks, part, items);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Debug.LogError($"[整地同期] 送信に失敗しました: {ex}"); }
        }

        [TargetRpc]
        void TargetTerrainWorldChunk(NetworkConnectionToClient target, int serial, int revision, int chunk, int total,
            byte[] terrainBytes, PlacedObjectNetData[] objects)
        {
            if (isServer || m_IsHouseInterior || !MultiplayerSession.IsGuest || m_TerrainSessionCts == null) return;
            if (total < 1 || total > 2048 || chunk < 0 || chunk >= total || revision < 0 ||
                terrainBytes == null || terrainBytes.Length > TerrainChunkBytes || objects == null || objects.Length > TerrainChunkObjects)
            { RequestTerrainSnapshotAgain(); return; }
            if (serial <= m_LastTerrainSnapshotSerial) return;
            if (chunk == 0)
            {
                m_ReceivingTerrainWorld = new TerrainWorldSnapshot { Serial = serial, Revision = revision, ExpectedChunks = total };
                m_ReceivingTerrainSnapshotSerial = serial;
                WatchTerrainSnapshotAsync(serial).Forget();
            }
            var pending = m_ReceivingTerrainWorld;
            if (pending == null || pending.Serial != serial || pending.Revision != revision ||
                pending.ExpectedChunks != total || pending.NextChunk != chunk)
            { RequestTerrainSnapshotAgain(); return; }
            pending.Terrain.AddRange(terrainBytes);
            pending.Objects.AddRange(objects);
            pending.NextChunk++;
            if (pending.NextChunk != total) return;
            m_ReceivingTerrainWorld = null;
            m_ReceivingTerrainSnapshotSerial = 0;
            m_TerrainWorldQueue.Enqueue(() => ApplyTerrainWorldSnapshotAsync(pending));
            StartTerrainWorldQueue();
        }

        async UniTaskVoid WatchTerrainSnapshotAsync(int serial)
        {
            try
            {
                await UniTask.Delay(TimeSpan.FromSeconds(15), ignoreTimeScale: true, cancellationToken: m_TerrainSessionCts.Token);
                if (m_ReceivingTerrainSnapshotSerial == serial) RequestTerrainSnapshotAgain();
            }
            catch (OperationCanceledException) { }
        }

        void RequestTerrainSnapshotAgain()
        {
            m_ReceivingTerrainWorld = null;
            m_ReceivingTerrainSnapshotSerial = 0;
            if (++m_TerrainSnapshotFailures > 3)
            { AbortGuestJoin(MultiplayerDisconnectReason.TerrainRegenerateFailed); return; }
            if (isClient && NetworkClient.isConnected && MultiplayerSession.IsGuest) CmdRequestSnapshot();
        }

        void EnqueueTerrainWorldAction(Action action)
        {
            m_TerrainWorldQueue.Enqueue(() => { action(); return UniTask.CompletedTask; });
            StartTerrainWorldQueue();
        }

        void StartTerrainWorldQueue()
        {
            if (!m_TerrainWorldQueueRunning && m_TerrainSessionCts != null) RunTerrainWorldQueueAsync().Forget();
        }

        async UniTaskVoid RunTerrainWorldQueueAsync()
        {
            m_TerrainWorldQueueRunning = true;
            CancellationToken ct = m_TerrainSessionCts.Token;
            try
            {
                await UniTask.WaitUntil(() => !MultiplayerSession.IsGuest || HasGuestTerrainFailed ||
                    (m_IsGuestBaseTerrainReady && SaveManager.Instance != null && SaveManager.Instance.IsLoadCompleted), cancellationToken: ct);
                while (m_TerrainWorldQueue.Count > 0 && MultiplayerSession.IsGuest && !HasGuestTerrainFailed)
                {
                    // チャンクを受信し終わるまで後続の差分を適用しない。
                    await UniTask.WaitUntil(() => m_ReceivingTerrainSnapshotSerial == 0 || !MultiplayerSession.IsGuest, cancellationToken: ct);
                    if (!MultiplayerSession.IsGuest) break;
                    await m_TerrainWorldQueue.Dequeue()();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Debug.LogError($"[整地同期] 世界の復元に失敗しました: {ex}");
                m_TerrainWorldQueue.Clear();
                RequestTerrainSnapshotAgain();
            }
            finally { m_TerrainWorldQueueRunning = false; }
        }

        async UniTask ApplyTerrainWorldSnapshotAsync(TerrainWorldSnapshot snapshot)
        {
            if (snapshot.Serial <= m_LastTerrainSnapshotSerial || !MultiplayerSession.IsGuest) return;
            if (!TryResolveTerrainApplier(out var terrain) || terrain.TerrainDeformation == null)
                throw new InvalidOperationException("ホスト地形が未準備です。");
            if (snapshot.Revision < terrain.TerrainRevision && IsGuestTerrainReady) { RequestTerrainSnapshotAgain(); return; }
            PlanetCtrl planet = ResolvePlanet();
            if (planet == null) throw new InvalidOperationException("同期先の惑星がありません。");
            var retained = new HashSet<string>();
            foreach (var item in snapshot.Objects)
                if (string.IsNullOrEmpty(item.UniqueId) || !retained.Add(item.UniqueId) || !IsSanePlanetLocalPose(item.LocalPosition, item.LocalRotation))
                    throw new InvalidOperationException("整地に付随する配置物のデータが不正です。");
            CancellationToken ct = m_TerrainSessionCts.Token;
            float[] oldRadii = terrain.TerrainDeformation.CopyRadii();
            var actors = new List<SphericalMovement>();
            foreach (var actor in FindObjectsByType<SphericalMovement>(FindObjectsSortMode.None))
                if (actor.Planet == planet) { actor.BeginTerrainEdit(); actors.Add(actor); }
            try
            {
                terrain.ApplyRemoteTerrain(snapshot.Terrain.ToArray(), snapshot.Revision);
                var moved = new List<GameObject>();
                m_PlacedOwners.Clear();
                foreach (var item in snapshot.Objects)
                {
                    GameObject obj = planet.FindPlacedObject(item.UniqueId);
                    if (obj == null)
                    {
                        planet.ApplyRemotePlacedObject(item.UniqueId, item.DataIndex, item.LocalPosition, item.LocalRotation);
                        obj = planet.FindPlacedObject(item.UniqueId);
                    }
                    if (obj != null)
                    {
                        obj.transform.localPosition = item.LocalPosition;
                        obj.transform.localRotation = item.LocalRotation;
                        moved.Add(obj);
                    }
                    RememberPlacedOwner(item.UniqueId, item.OwnerSteamId);
                }
                var previousObjects = planet.GetPlacedObjectsData();
                foreach (var old in previousObjects) if (!retained.Contains(old.UniqueId)) planet.RemoveRemotePlacedObject(old.UniqueId);
                foreach (var actor in actors) actor.FollowEditedTerrain(terrain.transform, terrain.TerrainDeformation, oldRadii);
                Physics.SyncTransforms();
                planet.NotifyPlacedObjectsMoved(moved, false);
                try { await terrain.RefreshEditedNavigationAsync(planet, Vector3.up, 0f, ct); }
                catch (Exception ex) when (!(ex is OperationCanceledException) && MultiplayerSession.IsGuest)
                {
                    Debug.LogWarning($"[整地同期] 局所経路更新に失敗したため全体を再構築します: {ex.Message}");
                    planet.Pathfinder?.RebuildGraph();
                }
                if (!MultiplayerSession.IsGuest) return;
                m_LastTerrainSnapshotSerial = snapshot.Serial;
                m_TerrainSnapshotFailures = 0;
                ReapplyGrabStates();
                IsGuestTerrainReady = true;
                MultiplayerSession.CompleteGuestJoinProgress();
            }
            finally { foreach (var actor in actors) if (actor != null) actor.EndTerrainEdit(); }
        }
    }
}
