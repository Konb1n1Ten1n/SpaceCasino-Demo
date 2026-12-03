#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace SpaceCasino.NPC.Editor
{
    [CustomEditor(typeof(CasinoNpcPathfinder))]
    public sealed class CasinoNpcPathfinderEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var pathfinder = (CasinoNpcPathfinder)target;
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField($"Generated Nodes: {pathfinder.NodeCount}", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Ground Layers must contain the walkable floor. Obstacle Layers must contain walls, tables, and other blocking colliders.",
                MessageType.Info);

            if (GUILayout.Button("Rebuild A* Graph"))
                pathfinder.RebuildGraph();
        }
    }
}
#endif
