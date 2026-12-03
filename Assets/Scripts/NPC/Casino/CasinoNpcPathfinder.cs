using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.NPC.Navigation;
using UnityEngine;

namespace SpaceCasino.NPC
{
    public sealed class CasinoNpcPathfinder : MonoBehaviour
    {
        [Header("Navigation Area")]
        [SerializeField] private BoxCollider _walkArea;
        [SerializeField, Min(0.25f)] private float _cellSize = 1.25f;
        [SerializeField, Min(0.05f)] private float _agentRadius = 0.45f;
        [SerializeField, Min(0f)] private float _surfaceOffset = 0.02f;
        [SerializeField] private LayerMask _groundLayers = 1 << 7;
        [SerializeField] private LayerMask _obstacleLayers = (1 << 15) | (1 << 16);

        [Header("Circular Movement Range")]
        [SerializeField] private bool _useCircularMovementRange = true;
        [SerializeField] private Vector3 _movementCircleCenterOffset;
        [SerializeField, Min(0.1f)] private float _movementCircleRadius = 50f;

        [Header("A* Constraints")]
        [SerializeField] private bool _allowDiagonal = true;
        [SerializeField] private bool _preventDiagonalCornerCutting = true;
        [SerializeField, Min(0f)] private float _obstacleClearance = 0.1f;

        [Header("Visualization")]
        [SerializeField] private bool _drawNodes;
        [SerializeField] private bool _drawGraphEdges;
        [SerializeField] private bool _drawBlockedNodes = true;

        private readonly List<Node> _nodes = new List<Node>();
        private readonly Dictionary<Vector2Int, Node> _nodesByGrid = new Dictionary<Vector2Int, Node>();
        private readonly List<Vector3> _blockedPositions = new List<Vector3>();
        private bool _isInitialized;
        private bool _isInitializing;

#if UNITY_EDITOR
        private readonly Dictionary<Vector2Int, EditorPreviewNode> _editorPreviewByGrid = new Dictionary<Vector2Int, EditorPreviewNode>();
        private readonly List<EditorPreviewNode> _editorPreviewNodes = new List<EditorPreviewNode>();
        private readonly List<Vector3> _editorBlockedPositions = new List<Vector3>();
        private readonly List<PreviewEdge> _editorPreviewEdges = new List<PreviewEdge>();
        private bool _editorPreviewDirty = true;
        private double _nextEditorPreviewRefreshTime;
#endif

        public bool IsReady => _isInitialized && _nodes.Count > 0;
        public int NodeCount => _nodes.Count;
        public float AgentRadius => _agentRadius;
        public float ObstacleCheckRadius => _agentRadius + _obstacleClearance;
        public LayerMask ObstacleLayers => _obstacleLayers;

        private void Reset()
        {
            _walkArea = GetComponent<BoxCollider>();
            if (_walkArea != null)
                _walkArea.isTrigger = true;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            _editorPreviewDirty = true;
        }
#endif

        public async UniTask InitializeAsync(CancellationToken cancellationToken)
        {
            if (IsReady || _isInitializing)
                return;

            _isInitializing = true;
            try
            {
                await BuildGraphAsync(cancellationToken);
            }
            finally
            {
                _isInitializing = false;
            }
        }

        public bool TryGetRandomPoint(out Vector3 point)
        {
            if (!IsReady)
            {
                point = default;
                return false;
            }

            point = _nodes[Random.Range(0, _nodes.Count)].Position;
            return true;
        }

        public async UniTask<List<Vector3>> FindPathAsync(Vector3 start, Vector3 goal, CancellationToken cancellationToken)
        {
            if (!IsReady)
                return null;

            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            await UniTask.SwitchToThreadPool();

            Node startNode = FindClosestNode(start);
            Node goalNode = FindClosestNode(goal);
            List<Node> nodePath = NpcAStar.FindPath(
                startNode,
                goalNode,
                node => node.Neighbors,
                (from, to) => Vector3.Distance(from.Position, to.Position),
                node => Vector3.Distance(node.Position, goalNode.Position),
                cancellationToken);

            await UniTask.SwitchToMainThread();

            if (nodePath == null)
                return null;

            var path = new List<Vector3>(nodePath.Count);
            for (int i = 0; i < nodePath.Count; i++)
                path.Add(nodePath[i].Position);

            return path;
        }

        [ContextMenu("Rebuild Casino NPC Graph")]
        public void RebuildGraph()
        {
            _isInitialized = false;
            InitializeAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTask BuildGraphAsync(CancellationToken cancellationToken)
        {
            _isInitialized = false;
            _nodes.Clear();
            _nodesByGrid.Clear();
            _blockedPositions.Clear();
            Physics.SyncTransforms();

            if (!TryGetWalkBounds(out Bounds bounds))
            {
                Debug.LogWarning("[CasinoNpcPathfinder] Walk Area または Ground レイヤーのコライダーを設定してください。", this);
                return;
            }

            float cellSize = Mathf.Max(0.25f, _cellSize);
            int width = Mathf.FloorToInt(bounds.size.x / cellSize);
            int depth = Mathf.FloorToInt(bounds.size.z / cellSize);
            float startX = bounds.min.x + cellSize * 0.5f;
            float startZ = bounds.min.z + cellSize * 0.5f;

            for (int z = 0; z < depth; z++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                for (int x = 0; x < width; x++)
                {
                    Vector3 probe = new Vector3(startX + x * cellSize, bounds.max.y + 0.5f, startZ + z * cellSize);
                    if (!IsInsideMovementRange(probe))
                        continue;

                    float rayDistance = bounds.size.y + 1f;
                    if (!Physics.Raycast(probe, Vector3.down, out RaycastHit hit, rayDistance, _groundLayers, QueryTriggerInteraction.Ignore))
                        continue;

                    Vector3 position = hit.point + Vector3.up * _surfaceOffset;
                    if (Physics.CheckSphere(position + Vector3.up * ObstacleCheckRadius, ObstacleCheckRadius, _obstacleLayers, QueryTriggerInteraction.Ignore))
                    {
                        _blockedPositions.Add(position);
                        continue;
                    }

                    var node = new Node(new Vector2Int(x, z), position);
                    _nodes.Add(node);
                    _nodesByGrid.Add(node.Grid, node);
                }

                if ((z & 7) == 0)
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }

            foreach (Node node in _nodes)
                ConnectNode(node);

            _isInitialized = true;
        }

        private bool TryGetWalkBounds(out Bounds bounds)
        {
            if (_walkArea != null)
            {
                bounds = _walkArea.bounds;
                if (_useCircularMovementRange)
                {
                    Vector3 center = MovementCircleCenter;
                    bounds.center = new Vector3(center.x, bounds.center.y, center.z);
                    bounds.size = new Vector3(_movementCircleRadius * 2f, bounds.size.y, _movementCircleRadius * 2f);
                }
                return bounds.size.x > 0f && bounds.size.z > 0f;
            }

            Collider[] colliders = Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            bool found = false;
            bounds = default;
            int groundMask = _groundLayers.value;

            foreach (Collider collider in colliders)
            {
                if (collider.gameObject.scene != gameObject.scene || (groundMask & (1 << collider.gameObject.layer)) == 0)
                    continue;

                if (found)
                    bounds.Encapsulate(collider.bounds);
                else
                {
                    bounds = collider.bounds;
                    found = true;
                }
            }

            return found;
        }

        private Vector3 MovementCircleCenter => transform.TransformPoint(_movementCircleCenterOffset);

        private bool IsInsideMovementRange(Vector3 position)
        {
            if (!_useCircularMovementRange)
                return true;

            Vector3 delta = position - MovementCircleCenter;
            delta.y = 0f;
            return delta.sqrMagnitude <= _movementCircleRadius * _movementCircleRadius;
        }

        private void ConnectNode(Node node)
        {
            for (int z = -1; z <= 1; z++)
            for (int x = -1; x <= 1; x++)
            {
                if (x == 0 && z == 0)
                    continue;
                if (!_allowDiagonal && x != 0 && z != 0)
                    continue;

                Vector2Int offset = new Vector2Int(x, z);
                if (!_nodesByGrid.TryGetValue(node.Grid + offset, out Node neighbor))
                    continue;
                if (x != 0 && z != 0 && _preventDiagonalCornerCutting && !HasCardinalNeighbors(node.Grid, offset))
                    continue;
                if (IsSegmentBlocked(node.Position, neighbor.Position))
                    continue;

                node.Neighbors.Add(neighbor);
            }
        }

        private bool HasCardinalNeighbors(Vector2Int grid, Vector2Int offset)
        {
            return _nodesByGrid.ContainsKey(grid + new Vector2Int(offset.x, 0)) &&
                   _nodesByGrid.ContainsKey(grid + new Vector2Int(0, offset.y));
        }

        private bool IsSegmentBlocked(Vector3 from, Vector3 to)
        {
            float radius = ObstacleCheckRadius;
            Vector3 origin = from + Vector3.up * radius;
            Vector3 target = to + Vector3.up * radius;
            Vector3 delta = target - origin;
            float distance = delta.magnitude;
            if (distance <= Mathf.Epsilon)
                return false;

            if (Physics.CheckSphere(origin, radius, _obstacleLayers, QueryTriggerInteraction.Ignore) ||
                Physics.CheckSphere(target, radius, _obstacleLayers, QueryTriggerInteraction.Ignore))
                return true;

            return Physics.SphereCast(origin, radius, delta / distance, out _, distance, _obstacleLayers, QueryTriggerInteraction.Ignore);
        }

        private Node FindClosestNode(Vector3 position)
        {
            Node closest = null;
            float closestDistance = float.MaxValue;

            foreach (Node node in _nodes)
            {
                float distance = (node.Position - position).sqrMagnitude;
                if (distance >= closestDistance)
                    continue;

                closest = node;
                closestDistance = distance;
            }

            return closest;
        }

        private sealed class Node
        {
            public readonly Vector2Int Grid;
            public readonly Vector3 Position;
            public readonly List<Node> Neighbors = new List<Node>(8);

            public Node(Vector2Int grid, Vector3 position)
            {
                Grid = grid;
                Position = position;
            }
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (!Application.isPlaying)
            {
                DrawEditorPreview();
                return;
            }

            if (_walkArea != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireCube(_walkArea.bounds.center, _walkArea.bounds.size);
            }

            if (_useCircularMovementRange)
            {
                Gizmos.color = Color.cyan;
                DrawHorizontalCircle(MovementCircleCenter, _movementCircleRadius);
            }

            if (!_drawNodes)
            {
                if (!_drawGraphEdges)
                    return;
            }

            if (_drawNodes)
            {
                Gizmos.color = new Color(0f, 1f, 0.4f, 0.45f);
                foreach (Node node in _nodes)
                    Gizmos.DrawCube(node.Position, Vector3.one * Mathf.Min(_cellSize * 0.25f, 0.2f));
            }

            if (_drawGraphEdges)
            {
                Gizmos.color = new Color(0.2f, 0.7f, 1f, 0.25f);
                foreach (Node node in _nodes)
                foreach (Node neighbor in node.Neighbors)
                    if (node.Grid.x < neighbor.Grid.x || node.Grid.x == neighbor.Grid.x && node.Grid.y < neighbor.Grid.y)
                        Gizmos.DrawLine(node.Position, neighbor.Position);
            }

            if (_drawBlockedNodes)
            {
                Gizmos.color = new Color(1f, 0f, 0f, 0.7f);
                foreach (Vector3 position in _blockedPositions)
                    Gizmos.DrawCube(position, Vector3.one * Mathf.Min(_cellSize * 0.5f, 0.5f));
            }
        }

        private void DrawEditorPreview()
        {
            if (_editorPreviewDirty || UnityEditor.EditorApplication.timeSinceStartup >= _nextEditorPreviewRefreshTime)
                RefreshEditorPreview();

            if (_walkArea != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireCube(_walkArea.bounds.center, _walkArea.bounds.size);
            }

            if (_useCircularMovementRange)
            {
                Gizmos.color = Color.cyan;
                DrawHorizontalCircle(MovementCircleCenter, _movementCircleRadius);
            }

            if (_drawNodes)
            {
                Gizmos.color = new Color(0f, 1f, 0.4f, 0.45f);
                foreach (EditorPreviewNode node in _editorPreviewNodes)
                    Gizmos.DrawCube(node.Position, Vector3.one * Mathf.Min(_cellSize * 0.25f, 0.2f));
            }

            if (_drawGraphEdges)
            {
                foreach (PreviewEdge edge in _editorPreviewEdges)
                {
                    Gizmos.color = edge.IsBlocked
                        ? new Color(1f, 0f, 0f, 0.55f)
                        : new Color(0.2f, 0.7f, 1f, 0.35f);
                    Gizmos.DrawLine(edge.From, edge.To);
                }
            }

            if (_drawBlockedNodes)
            {
                Gizmos.color = new Color(1f, 0f, 0f, 0.7f);
                foreach (Vector3 position in _editorBlockedPositions)
                    Gizmos.DrawCube(position, Vector3.one * Mathf.Min(_cellSize * 0.5f, 0.5f));
            }
        }

        private void RefreshEditorPreview()
        {
            _editorPreviewDirty = false;
            _nextEditorPreviewRefreshTime = UnityEditor.EditorApplication.timeSinceStartup + 0.25d;
            _editorPreviewByGrid.Clear();
            _editorPreviewNodes.Clear();
            _editorBlockedPositions.Clear();
            _editorPreviewEdges.Clear();
            Physics.SyncTransforms();

            if (!TryGetWalkBounds(out Bounds bounds))
                return;

            float cellSize = Mathf.Max(0.25f, _cellSize);
            int width = Mathf.FloorToInt(bounds.size.x / cellSize);
            int depth = Mathf.FloorToInt(bounds.size.z / cellSize);
            float startX = bounds.min.x + cellSize * 0.5f;
            float startZ = bounds.min.z + cellSize * 0.5f;

            for (int z = 0; z < depth; z++)
            for (int x = 0; x < width; x++)
            {
                Vector3 probe = new Vector3(startX + x * cellSize, bounds.max.y + 0.5f, startZ + z * cellSize);
                if (!IsInsideMovementRange(probe) ||
                    !Physics.Raycast(probe, Vector3.down, out RaycastHit hit, bounds.size.y + 1f, _groundLayers, QueryTriggerInteraction.Ignore))
                    continue;

                Vector3 position = hit.point + Vector3.up * _surfaceOffset;
                if (Physics.CheckSphere(position + Vector3.up * ObstacleCheckRadius, ObstacleCheckRadius, _obstacleLayers, QueryTriggerInteraction.Ignore))
                {
                    _editorBlockedPositions.Add(position);
                    continue;
                }

                var node = new EditorPreviewNode(new Vector2Int(x, z), position);
                _editorPreviewNodes.Add(node);
                _editorPreviewByGrid.Add(node.Grid, node);
            }

            if (!_drawGraphEdges)
                return;

            foreach (EditorPreviewNode node in _editorPreviewNodes)
            {
                AddEditorPreviewEdge(node, new Vector2Int(1, 0));
                AddEditorPreviewEdge(node, new Vector2Int(0, 1));
                if (_allowDiagonal)
                {
                    AddEditorPreviewEdge(node, new Vector2Int(1, 1));
                    AddEditorPreviewEdge(node, new Vector2Int(1, -1));
                }
            }
        }

        private void AddEditorPreviewEdge(EditorPreviewNode node, Vector2Int offset)
        {
            if (!_editorPreviewByGrid.TryGetValue(node.Grid + offset, out EditorPreviewNode neighbor))
                return;
            if (offset.x != 0 && offset.y != 0 && _preventDiagonalCornerCutting &&
                (!_editorPreviewByGrid.ContainsKey(node.Grid + new Vector2Int(offset.x, 0)) ||
                 !_editorPreviewByGrid.ContainsKey(node.Grid + new Vector2Int(0, offset.y))))
                return;

            _editorPreviewEdges.Add(new PreviewEdge(node.Position, neighbor.Position, IsSegmentBlocked(node.Position, neighbor.Position)));
        }

        private sealed class EditorPreviewNode
        {
            public readonly Vector2Int Grid;
            public readonly Vector3 Position;

            public EditorPreviewNode(Vector2Int grid, Vector3 position)
            {
                Grid = grid;
                Position = position;
            }
        }

        private readonly struct PreviewEdge
        {
            public readonly Vector3 From;
            public readonly Vector3 To;
            public readonly bool IsBlocked;

            public PreviewEdge(Vector3 from, Vector3 to, bool isBlocked)
            {
                From = from;
                To = to;
                IsBlocked = isBlocked;
            }
        }

        private static void DrawHorizontalCircle(Vector3 center, float radius)
        {
            const int Segments = 64;
            Vector3 previous = center + Vector3.forward * radius;
            for (int i = 1; i <= Segments; i++)
            {
                float angle = Mathf.PI * 2f * i / Segments;
                Vector3 current = center + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * radius;
                Gizmos.DrawLine(previous, current);
                previous = current;
            }
        }
#endif
    }
}
