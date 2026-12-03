using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SpaceCasino.NPC
{
    [Serializable]
    public sealed class CasinoNpcSpawnEntry
    {
        [SerializeField] private NpcDataSO _npcData;
        [SerializeField, Min(0f)] private float _weight = 1f;

        public NpcDataSO NpcData => _npcData;
        public float Weight => _weight;

        public CasinoNpcSpawnEntry(NpcDataSO npcData)
        {
            _npcData = npcData;
        }
    }

    public sealed class CasinoNpcSpawnManager : MonoBehaviour
    {
        private const string CasinoSceneName = "CasinoScene";

        [SerializeField] private CasinoNpcPathfinder _pathfinder;
        [SerializeField] private Transform _spawnRoot;
        [SerializeField, Min(0)] private int _spawnCount = 7;
        [SerializeField, Min(0.1f)] private float _minimumSpawnDistance = 1.5f;
        [SerializeField, Min(1)] private int _spawnPositionRetryCount = 30;
        [SerializeField, Range(0f, 1f), Tooltip("スポーンされるNPCが疲労(Tired)個体になる確率")]
        private float _tiredNpcChance = 0.3f;

        [Header("Circular Spawn Range")]
        [SerializeField] private bool _useCircularSpawnRange = true;
        [SerializeField] private Vector3 _spawnCircleCenterOffset;
        [SerializeField, Min(0.1f)] private float _spawnCircleRadius = 45f;

        [SerializeField] private List<CasinoNpcSpawnEntry> _spawnTable = new List<CasinoNpcSpawnEntry>();

        private readonly List<GameObject> _spawnedNpcs = new List<GameObject>();
        private bool _hasSpawned;

        public int SpawnCount => _spawnCount;
        public IReadOnlyList<CasinoNpcSpawnEntry> SpawnTable => _spawnTable;

        private void Awake()
        {
            _pathfinder ??= GetComponent<CasinoNpcPathfinder>();
            _spawnRoot ??= transform;
        }

        private void Start()
        {
            SpawnForCasinoEntryAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        public async UniTask SpawnForCasinoEntryAsync(CancellationToken cancellationToken = default)
        {
            if (_hasSpawned || gameObject.scene.name != CasinoSceneName || _spawnCount <= 0 || _pathfinder == null)
                return;

            await _pathfinder.InitializeAsync(cancellationToken);
            if (!_pathfinder.IsReady)
                return;

            _hasSpawned = true;
            for (int i = 0; i < _spawnCount; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                NpcDataSO npcData = SelectNpcData();
                if (npcData == null || !TryFindSpawnPosition(out Vector3 position))
                    continue;

                SpawnNpc(npcData, position);
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
        }

        public bool RegisterNpcData(NpcDataSO npcData)
        {
            if (npcData == null)
                return false;

            foreach (CasinoNpcSpawnEntry entry in _spawnTable)
            {
                if (entry != null && entry.NpcData == npcData)
                    return false;
            }

            _spawnTable.Add(new CasinoNpcSpawnEntry(npcData));
            return true;
        }

        public List<NpcDataSO> GetAllNpcDataList()
        {
            var result = new List<NpcDataSO>(_spawnTable.Count);
            foreach (CasinoNpcSpawnEntry entry in _spawnTable)
            {
                if (entry?.NpcData != null)
                    result.Add(entry.NpcData);
            }

            return result;
        }

        [ContextMenu("Respawn Casino NPCs")]
        private void RespawnCasinoNpcs()
        {
            DespawnAll();
            _hasSpawned = false;
            SpawnForCasinoEntryAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        private NpcDataSO SelectNpcData()
        {
            float totalWeight = 0f;
            foreach (CasinoNpcSpawnEntry entry in _spawnTable)
            {
                if (entry?.NpcData?.NpcPrefab != null)
                    totalWeight += entry.Weight;
            }

            if (totalWeight <= 0f)
                return null;

            float threshold = UnityEngine.Random.value * totalWeight;
            foreach (CasinoNpcSpawnEntry entry in _spawnTable)
            {
                if (entry?.NpcData?.NpcPrefab == null || entry.Weight <= 0f)
                    continue;

                threshold -= entry.Weight;
                if (threshold <= 0f)
                    return entry.NpcData;
            }

            return null;
        }

        private bool TryFindSpawnPosition(out Vector3 position)
        {
            float minDistSqr = _minimumSpawnDistance * _minimumSpawnDistance;
            for (int attempt = 0; attempt < _spawnPositionRetryCount; attempt++)
            {
                if (!_pathfinder.TryGetRandomPoint(out position))
                    break;
                if (!IsInsideSpawnRange(position))
                    continue;

                bool overlaps = false;
                foreach (GameObject npc in _spawnedNpcs)
                {
                    if (npc != null && (npc.transform.position - position).sqrMagnitude < minDistSqr)
                    {
                        overlaps = true;
                        break;
                    }
                }

                if (!overlaps)
                    return true;
            }

            position = default;
            return false;
        }

        private bool IsInsideSpawnRange(Vector3 position)
        {
            if (!_useCircularSpawnRange)
                return true;

            Vector3 delta = position - transform.TransformPoint(_spawnCircleCenterOffset);
            delta.y = 0f;
            return delta.sqrMagnitude <= _spawnCircleRadius * _spawnCircleRadius;
        }

        private void SpawnNpc(NpcDataSO npcData, Vector3 position)
        {
            GameObject instance = Instantiate(npcData.NpcPrefab, position, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f), _spawnRoot);
            DisableHomeSceneNpcComponents(instance);

            if (instance.TryGetComponent(out Rigidbody rigidbody))
            {
                rigidbody.useGravity = false;
                rigidbody.isKinematic = true;
            }

            if (!instance.TryGetComponent<CasinoNpcWanderController>(out var controller))
                controller = instance.AddComponent<CasinoNpcWanderController>();

            bool isTired = UnityEngine.Random.value < _tiredNpcChance;
            controller.Initialize(npcData, _pathfinder, isTired);
            _spawnedNpcs.Add(instance);
        }

        private static void DisableHomeSceneNpcComponents(GameObject instance)
        {
            if (instance.TryGetComponent<NPCBrain>(out var brain))
                brain.enabled = false;

            if (instance.TryGetComponent<SphericalMovement>(out var movement))
                movement.enabled = false;

            if (instance.TryGetComponent<NPCCtrl>(out var legacyController))
                legacyController.enabled = false;
        }

        private void OnDestroy()
        {
            DespawnAll();
        }

        private void DespawnAll()
        {
            foreach (GameObject npc in _spawnedNpcs)
            {
                if (npc != null)
                    Destroy(npc);
            }

            _spawnedNpcs.Clear();
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (!_useCircularSpawnRange)
                return;

            Gizmos.color = Color.magenta;
            Vector3 center = transform.TransformPoint(_spawnCircleCenterOffset);
            const int Segments = 64;
            Vector3 previous = center + Vector3.forward * _spawnCircleRadius;
            for (int i = 1; i <= Segments; i++)
            {
                float angle = Mathf.PI * 2f * i / Segments;
                Vector3 current = center + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * _spawnCircleRadius;
                Gizmos.DrawLine(previous, current);
                previous = current;
            }
        }
#endif
    }
}
