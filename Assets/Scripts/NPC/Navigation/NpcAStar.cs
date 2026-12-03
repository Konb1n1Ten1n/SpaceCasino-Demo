using System;
using System.Collections.Generic;
using System.Threading;

namespace SpaceCasino.NPC.Navigation
{
    public static class NpcAStar
    {
        public static List<TNode> FindPath<TNode>(
            TNode start,
            TNode goal,
            Func<TNode, IReadOnlyList<TNode>> getNeighbors,
            Func<TNode, TNode, float> getTraversalCost,
            Func<TNode, float> getHeuristic,
            CancellationToken cancellationToken) where TNode : class
        {
            if (start == null || goal == null || getNeighbors == null || getTraversalCost == null || getHeuristic == null)
                return null;

            var openSet = new MinHeap<TNode>();
            var closedSet = new HashSet<TNode>();
            var gCosts = new Dictionary<TNode, float> { [start] = 0f };
            var parents = new Dictionary<TNode, TNode>();

            openSet.Push(start, getHeuristic(start));

            while (openSet.Count > 0)
            {
                if (cancellationToken.IsCancellationRequested)
                    return null;

                TNode current = openSet.Pop();
                if (!closedSet.Add(current))
                    continue;

                if (ReferenceEquals(current, goal))
                    return ReconstructPath(current, parents);

                IReadOnlyList<TNode> neighbors = getNeighbors(current);
                if (neighbors == null)
                    continue;

                float currentCost = gCosts[current];
                for (int i = 0; i < neighbors.Count; i++)
                {
                    TNode neighbor = neighbors[i];
                    if (neighbor == null || closedSet.Contains(neighbor))
                        continue;

                    float nextCost = currentCost + getTraversalCost(current, neighbor);
                    if (gCosts.TryGetValue(neighbor, out float knownCost) && nextCost >= knownCost)
                        continue;

                    gCosts[neighbor] = nextCost;
                    parents[neighbor] = current;
                    openSet.Push(neighbor, nextCost + getHeuristic(neighbor));
                }
            }

            return null;
        }

        private static List<TNode> ReconstructPath<TNode>(TNode endNode, Dictionary<TNode, TNode> parents) where TNode : class
        {
            var path = new List<TNode>();
            for (TNode node = endNode; node != null; parents.TryGetValue(node, out node))
                path.Add(node);

            path.Reverse();
            return path;
        }

        private sealed class MinHeap<TNode> where TNode : class
        {
            private readonly List<HeapItem> _items = new List<HeapItem>();

            public int Count => _items.Count;

            public void Push(TNode node, float priority)
            {
                _items.Add(new HeapItem(node, priority));
                SiftUp(_items.Count - 1);
            }

            public TNode Pop()
            {
                TNode node = _items[0].Node;
                int lastIndex = _items.Count - 1;
                _items[0] = _items[lastIndex];
                _items.RemoveAt(lastIndex);

                if (_items.Count > 0)
                    SiftDown(0);

                return node;
            }

            private void SiftUp(int index)
            {
                while (index > 0)
                {
                    int parent = (index - 1) / 2;
                    if (_items[parent].Priority <= _items[index].Priority)
                        return;

                    Swap(parent, index);
                    index = parent;
                }
            }

            private void SiftDown(int index)
            {
                while (true)
                {
                    int left = index * 2 + 1;
                    int right = left + 1;
                    int smallest = index;

                    if (left < _items.Count && _items[left].Priority < _items[smallest].Priority)
                        smallest = left;
                    if (right < _items.Count && _items[right].Priority < _items[smallest].Priority)
                        smallest = right;
                    if (smallest == index)
                        return;

                    Swap(index, smallest);
                    index = smallest;
                }
            }

            private void Swap(int left, int right)
            {
                HeapItem temporary = _items[left];
                _items[left] = _items[right];
                _items[right] = temporary;
            }

            private readonly struct HeapItem
            {
                public readonly TNode Node;
                public readonly float Priority;

                public HeapItem(TNode node, float priority)
                {
                    Node = node;
                    Priority = priority;
                }
            }
        }
    }
}
