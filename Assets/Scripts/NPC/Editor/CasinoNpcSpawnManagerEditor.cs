#if UNITY_EDITOR
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace SpaceCasino.NPC.Editor
{
    [CustomEditor(typeof(CasinoNpcSpawnManager))]
    public sealed class CasinoNpcSpawnManagerEditor : UnityEditor.Editor
    {
        private SerializedProperty _pathfinder;
        private SerializedProperty _spawnRoot;
        private SerializedProperty _spawnCount;
        private SerializedProperty _minimumSpawnDistance;
        private SerializedProperty _spawnPositionRetryCount;
        private SerializedProperty _useCircularSpawnRange;
        private SerializedProperty _spawnCircleCenterOffset;
        private SerializedProperty _spawnCircleRadius;
        private SerializedProperty _spawnTable;
        private ReorderableList _tableList;

        private void OnEnable()
        {
            _pathfinder = serializedObject.FindProperty("_pathfinder");
            _spawnRoot = serializedObject.FindProperty("_spawnRoot");
            _spawnCount = serializedObject.FindProperty("_spawnCount");
            _minimumSpawnDistance = serializedObject.FindProperty("_minimumSpawnDistance");
            _spawnPositionRetryCount = serializedObject.FindProperty("_spawnPositionRetryCount");
            _useCircularSpawnRange = serializedObject.FindProperty("_useCircularSpawnRange");
            _spawnCircleCenterOffset = serializedObject.FindProperty("_spawnCircleCenterOffset");
            _spawnCircleRadius = serializedObject.FindProperty("_spawnCircleRadius");
            _spawnTable = serializedObject.FindProperty("_spawnTable");

            _tableList = new ReorderableList(serializedObject, _spawnTable, true, true, true, true)
            {
                drawHeaderCallback = rect => EditorGUI.LabelField(rect, "NPC Spawn Route Table"),
                elementHeight = EditorGUIUtility.singleLineHeight + 6f,
                drawElementCallback = DrawEntry
            };
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.PropertyField(_pathfinder);
            EditorGUILayout.PropertyField(_spawnRoot);
            EditorGUILayout.PropertyField(_spawnCount);
            EditorGUILayout.PropertyField(_minimumSpawnDistance);
            EditorGUILayout.PropertyField(_spawnPositionRetryCount);
            EditorGUILayout.Space(4f);
            EditorGUILayout.PropertyField(_useCircularSpawnRange);
            if (_useCircularSpawnRange.boolValue)
            {
                EditorGUILayout.PropertyField(_spawnCircleCenterOffset);
                EditorGUILayout.PropertyField(_spawnCircleRadius);
            }
            EditorGUILayout.Space(4f);
            _tableList.DoLayoutList();
            DrawWeightVisualization();
            serializedObject.ApplyModifiedProperties();
        }

        private void DrawEntry(Rect rect, int index, bool isActive, bool isFocused)
        {
            SerializedProperty element = _spawnTable.GetArrayElementAtIndex(index);
            SerializedProperty npcData = element.FindPropertyRelative("_npcData");
            SerializedProperty weight = element.FindPropertyRelative("_weight");
            rect.y += 3f;
            float weightWidth = Mathf.Min(120f, rect.width * 0.35f);
            Rect npcRect = new Rect(rect.x, rect.y, rect.width - weightWidth - 4f, EditorGUIUtility.singleLineHeight);
            Rect weightRect = new Rect(npcRect.xMax + 4f, rect.y, weightWidth, EditorGUIUtility.singleLineHeight);
            EditorGUI.PropertyField(npcRect, npcData, GUIContent.none);
            EditorGUI.PropertyField(weightRect, weight, GUIContent.none);
        }

        private void DrawWeightVisualization()
        {
            float totalWeight = 0f;
            for (int i = 0; i < _spawnTable.arraySize; i++)
            {
                SerializedProperty entry = _spawnTable.GetArrayElementAtIndex(i);
                if (entry.FindPropertyRelative("_npcData").objectReferenceValue != null)
                    totalWeight += Mathf.Max(0f, entry.FindPropertyRelative("_weight").floatValue);
            }

            EditorGUILayout.LabelField("Spawn Ratio", EditorStyles.boldLabel);
            if (totalWeight <= 0f)
            {
                EditorGUILayout.HelpBox("有効な NpcDataSO と Weight を設定してください。", MessageType.Info);
                return;
            }

            for (int i = 0; i < _spawnTable.arraySize; i++)
            {
                SerializedProperty entry = _spawnTable.GetArrayElementAtIndex(i);
                NpcDataSO npcData = entry.FindPropertyRelative("_npcData").objectReferenceValue as NpcDataSO;
                float weight = Mathf.Max(0f, entry.FindPropertyRelative("_weight").floatValue);
                if (npcData == null || weight <= 0f)
                    continue;

                float ratio = weight / totalWeight;
                Rect rect = GUILayoutUtility.GetRect(18f, 18f);
                EditorGUI.DrawRect(rect, new Color(0.18f, 0.18f, 0.18f));
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width * ratio, rect.height), new Color(0.15f, 0.65f, 0.9f));
                EditorGUI.LabelField(rect, $"{npcData.name}: {ratio * 100f:0.0}%", EditorStyles.whiteLabel);
            }
        }
    }
}
#endif
