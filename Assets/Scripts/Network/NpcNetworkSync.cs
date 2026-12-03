using System;
using System.Collections.Generic;
using Mirror;
using SpaceCasino.NPC;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>NPC個体のスポーン転送データ。</summary>
    public struct NpcSpawnNetData
    {
        public uint InstanceId;
        public string NpcId;
        public bool IsCasinoMob;
        public Vector3 Position;
        public Quaternion Rotation;
        public float HueShift;
        public float SaturationScale;
        public float ValueScale;
    }

    /// <summary>NPC個体のポーズ転送データ。</summary>
    public struct NpcPoseNetData
    {
        public uint InstanceId;
        public Vector3 Position;
        public Quaternion Rotation;
        public bool IsWalking;
    }

    /// <summary>ホスト権威でワールドNPCと装飾モブを同期する。</summary>
    public class NpcNetworkSync : NetworkBehaviour
    {
        [SerializeField, Tooltip("ポーズ配信の間隔（秒）")]
        float m_PoseSendInterval = 0.1f;
        [SerializeField, Tooltip("歩行判定の移動量しきい値")]
        float m_WalkDetectDistance = 0.01f;

        uint m_NextInstanceId = 1;
        readonly Dictionary<uint, GameObject> m_ServerInstances = new();
        readonly Dictionary<uint, NpcSpawnNetData> m_ServerSpawnData = new();
        readonly Dictionary<uint, Vector3> m_LastSentPositions = new();
        readonly Dictionary<uint, RemoteNpcPuppet> m_ClientPuppets = new();
        readonly List<uint> m_RemoveBuffer = new();
        readonly List<NpcPoseNetData> m_PoseBuffer = new();
        float m_PoseTimer;
        int m_PosesPerBatch;

        public override void OnStartServer()
        {
            m_PosesPerBatch = GetPoseBatchCapacity(NetworkMessages.MaxMessageSize(Channels.Unreliable));

            if (NpcSpawnManager.Instance != null)
            {
                NpcSpawnManager.Instance.OnNpcInstanceSpawned += ServerOnWorldNpcSpawned;
                var live = new List<(NpcDataSO data, GameObject instance, NpcColorVariation color)>();
                NpcSpawnManager.Instance.CollectLiveInstances(live);
                foreach (var (data, instance, color) in live)
                    ServerRegister(data, instance, color, false, true);
            }

            CasinoPlanetMobSpawner mobSpawner = FindAnyObjectByType<CasinoPlanetMobSpawner>(FindObjectsInactive.Include);
            if (mobSpawner != null)
            {
                mobSpawner.OnMobInstanceSpawned += ServerOnMobSpawned;
                var live = new List<(NpcDataSO data, GameObject instance)>();
                mobSpawner.CollectLiveInstances(live);
                foreach (var (data, instance) in live)
                    ServerRegister(data, instance, null, true, true);
            }
        }

        public override void OnStopServer()
        {
            if (NpcSpawnManager.Instance != null)
                NpcSpawnManager.Instance.OnNpcInstanceSpawned -= ServerOnWorldNpcSpawned;
            CasinoPlanetMobSpawner mobSpawner = FindAnyObjectByType<CasinoPlanetMobSpawner>(FindObjectsInactive.Include);
            if (mobSpawner != null)
                mobSpawner.OnMobInstanceSpawned -= ServerOnMobSpawned;
            m_ServerInstances.Clear();
            m_ServerSpawnData.Clear();
            m_LastSentPositions.Clear();
        }

        [Server] void ServerOnWorldNpcSpawned(NpcDataSO data, GameObject instance, NpcColorVariation color) => ServerRegister(data, instance, color, false, true);
        [Server] void ServerOnMobSpawned(NpcDataSO data, GameObject instance) => ServerRegister(data, instance, null, true, true);

        [Server]
        void ServerRegister(NpcDataSO data, GameObject instance, NpcColorVariation color, bool isCasinoMob, bool broadcast)
        {
            if (data == null || instance == null) return;
            uint id = m_NextInstanceId++;
            var spawnData = new NpcSpawnNetData
            {
                InstanceId = id,
                NpcId = data.NpcId,
                IsCasinoMob = isCasinoMob,
                Position = instance.transform.position,
                Rotation = instance.transform.rotation,
                HueShift = color != null ? color.HueShift : 0f,
                SaturationScale = color != null ? color.SaturationScale : 1f,
                ValueScale = color != null ? color.ValueScale : 1f,
            };
            m_ServerInstances[id] = instance;
            m_ServerSpawnData[id] = spawnData;
            m_LastSentPositions[id] = instance.transform.position;
            if (broadcast) RpcSpawnNpc(spawnData);
        }

        // ---------------- クライアント（ゲスト）側: スナップショットpull要求 ----------------

        public override void OnStartClient()
        {
            base.OnStartClient();

            // ホスト権威のNPCスナップショットをゲスト側からpull要求する。
            // OnServerReady内のサーバーpush（TargetRpc）はシーンオブジェクトのspawn直後という
            // タイミングで受信側に届かないことがあるため（Mirror既知の挙動）、spawn完了が保証される
            // この時点で明示的に要求する（PlanetNetworkSyncと同型）。
            if (!isServer)
                CmdRequestSnapshot();
        }

        [Command(requiresAuthority = false)]
        void CmdRequestSnapshot(NetworkConnectionToClient sender = null)
        {
            ServerSendSnapshot(sender);
        }

        /// <summary>参加直後のゲストへ現在生存中のNPCを送信する。</summary>
        [Server]
        public void ServerSendSnapshot(NetworkConnectionToClient connection)
        {
            foreach (NpcSpawnNetData data in m_ServerSpawnData.Values)
            {
                NpcSpawnNetData current = data;
                if (m_ServerInstances.TryGetValue(data.InstanceId, out GameObject instance) && instance != null)
                {
                    current.Position = instance.transform.position;
                    current.Rotation = instance.transform.rotation;
                }
                TargetSpawnNpc(connection, current);
            }
        }

        // AI・物理更新後のポーズを送るため、規約の例外として使用する。
        [ServerCallback]
        void LateUpdate()
        {
            m_PoseTimer += Time.deltaTime;
            if (m_PoseTimer < m_PoseSendInterval) return;
            m_PoseTimer = 0f;
            m_RemoveBuffer.Clear();
            m_PoseBuffer.Clear();

            foreach (var pair in m_ServerInstances)
            {
                if (pair.Value == null)
                {
                    m_RemoveBuffer.Add(pair.Key);
                    continue;
                }
                Vector3 position = pair.Value.transform.position;
                bool isWalking = m_LastSentPositions.TryGetValue(pair.Key, out Vector3 previous) &&
                    (position - previous).sqrMagnitude > m_WalkDetectDistance * m_WalkDetectDistance;
                if (pair.Value.TryGetComponent<RabbitHopLocomotion>(out var hop) && hop.isActiveAndEnabled && hop.IsConfigured)
                    isWalking = hop.HasIntent;
                m_LastSentPositions[pair.Key] = position;
                m_PoseBuffer.Add(new NpcPoseNetData { InstanceId = pair.Key, Position = position, Rotation = pair.Value.transform.rotation, IsWalking = isWalking });
            }

            foreach (uint id in m_RemoveBuffer)
            {
                m_ServerInstances.Remove(id);
                m_ServerSpawnData.Remove(id);
                m_LastSentPositions.Remove(id);
                RpcDespawnNpc(id);
            }
            if (m_PosesPerBatch == 0) return;
            for (int offset = 0; offset < m_PoseBuffer.Count;)
            {
                int count = Math.Min(m_PosesPerBatch, m_PoseBuffer.Count - offset);
                var poses = new NpcPoseNetData[count];
                m_PoseBuffer.CopyTo(offset, poses, 0, count);
                RpcUpdatePoses(poses);
                offset += count;
            }
        }

        static int GetPoseBatchCapacity(int maxMessageSize)
        {
            using NetworkWriterPooled writer = NetworkWriterPool.Get();
            NetworkMessages.Pack(new RpcMessage
            {
                netId = uint.MaxValue,
                componentIndex = byte.MaxValue,
                functionHash = ushort.MaxValue,
            }, writer);
            // 空のRPCペイロード用の長さ1バイトを引き、実際の長さを下の判定で加える。
            int available = maxMessageSize - (writer.Position - 1);

            writer.Reset();
            // 位置・回転・歩行状態は固定長で、個体IDには最大値を使って計測する。
            writer.Write(new NpcPoseNetData { InstanceId = uint.MaxValue });
            int poseSize = writer.Position;

            for (int count = available / poseSize; count > 0; --count)
            {
                int payloadSize = count * poseSize + Compression.VarUIntSize((ulong)count + 1);
                if (payloadSize + Compression.VarUIntSize((ulong)payloadSize + 1) <= available)
                    return count;
            }
            return 0;
        }

        [ClientRpc(channel = Channels.Unreliable)]
        void RpcUpdatePoses(NpcPoseNetData[] poses)
        {
            if (isServer) return;
            foreach (NpcPoseNetData pose in poses)
                if (m_ClientPuppets.TryGetValue(pose.InstanceId, out RemoteNpcPuppet puppet) && puppet != null)
                    puppet.PushPose(pose.Position, pose.Rotation, pose.IsWalking);
        }

        [ClientRpc] void RpcSpawnNpc(NpcSpawnNetData data) { if (!isServer) ClientSpawnPuppet(data); }
        [TargetRpc] void TargetSpawnNpc(NetworkConnectionToClient target, NpcSpawnNetData data) { if (!isServer) ClientSpawnPuppet(data); }

        [ClientRpc]
        void RpcDespawnNpc(uint instanceId)
        {
            if (isServer || !m_ClientPuppets.TryGetValue(instanceId, out RemoteNpcPuppet puppet)) return;
            m_ClientPuppets.Remove(instanceId);
            if (puppet != null) Destroy(puppet.gameObject);
        }

        void ClientSpawnPuppet(NpcSpawnNetData data)
        {
            if (m_ClientPuppets.ContainsKey(data.InstanceId)) return;
            NpcDataSO npcData = ResolveNpcData(data.NpcId, data.IsCasinoMob);
            if (npcData == null || npcData.NpcPrefab == null)
            {
                Debug.LogWarning($"[NpcNetworkSync] NpcDataが解決できません: {data.NpcId}");
                return;
            }
            GameObject instance = Instantiate(npcData.NpcPrefab, data.Position, data.Rotation);
            if (instance.scene.name == "HomeScene")
                SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetUniformLight.ApplyRenderingLayer(instance);
            if (instance.TryGetComponent<NPCBrain>(out var brain)) brain.enabled = false;
            if (instance.TryGetComponent<SphericalMovement>(out var movement)) movement.enabled = false;
            if (instance.TryGetComponent<NPCCtrl>(out var legacyCtrl)) legacyCtrl.enabled = false;
            if (instance.TryGetComponent<Rigidbody>(out var rigidbody)) { rigidbody.useGravity = false; rigidbody.isKinematic = true; }
            SetLayerRecursively(instance.transform, LayerMask.NameToLayer("Default"));
            RendererGroupAlpha rendererGroup = instance.GetComponentInChildren<RendererGroupAlpha>();
            if (rendererGroup != null) rendererGroup.ApplyColorVariation(data.HueShift, data.SaturationScale, data.ValueScale);
            RemoteNpcPuppet puppet = instance.AddComponent<RemoteNpcPuppet>();
            puppet.Initialize(npcData);
            m_ClientPuppets[data.InstanceId] = puppet;
        }

        NpcDataSO ResolveNpcData(string npcId, bool isCasinoMob)
        {
            if (isCasinoMob)
            {
                CasinoPlanetMobSpawner mobSpawner = FindAnyObjectByType<CasinoPlanetMobSpawner>(FindObjectsInactive.Include);
                return mobSpawner != null ? mobSpawner.FindNpcData(npcId) : null;
            }
            return NpcSpawnManager.Instance != null ? NpcSpawnManager.Instance.GetNpcData(npcId) : null;
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            foreach (RemoteNpcPuppet puppet in m_ClientPuppets.Values)
                if (puppet != null) Destroy(puppet.gameObject);
            m_ClientPuppets.Clear();
        }

        static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            for (int i = 0; i < root.childCount; i++) SetLayerRecursively(root.GetChild(i), layer);
        }
    }
}
