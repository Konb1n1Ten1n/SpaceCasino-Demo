#if UNITY_EDITOR

using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(PlanetCtrl))]
public class PlanetCtrlEditor : Editor
{
    private const string ObjectPaddingPropertyName = "_buildPlacementObjectPadding";

    public override void OnInspectorGUI()
    {
        // 惑星Gizmo一括表示トグル（EditorPrefs永続・全惑星共通のマスターANDゲート）
        EditorGUILayout.LabelField("惑星Gizmo 一括表示", EditorStyles.boldLabel);
        EditorGUI.BeginChangeCheck();
        bool showAllGizmos = EditorGUILayout.Toggle("惑星Gizmoを一括表示", PlanetGizmoVisibility.Enabled);
        if (EditorGUI.EndChangeCheck())
        {
            PlanetGizmoVisibility.Enabled = showAllGizmos;
        }
        EditorGUILayout.HelpBox(
            "OFFにすると惑星上の全Gizmo（配置判定ボックス・ナビグラフ・NPC経路）を一括で非表示にします。" +
            "個別トグルはこれがONのときのみ有効です。Tools/SpaceCasino/惑星Gizmoを表示 (Ctrl+Shift+G) からも切替できます。",
            MessageType.None);
        EditorGUILayout.Space(8);

        DrawDefaultInspector();

        EditorGUILayout.Space(10);
        EditorGUILayout.LabelField("Developer Build Placement", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Editor only. Assign BuildObjectData candidates, then place random prefabs on the planet mesh grid.",
            MessageType.Info);

        using (new EditorGUI.DisabledScope(Application.isPlaying))
        {
            if (GUILayout.Button("Random Place Build Objects", GUILayout.Height(30)))
            {
                foreach (Object selectedTarget in targets)
                {
                    if (selectedTarget is not PlanetCtrl planetCtrl) continue;

                    int placedCount = planetCtrl.EditorPlaceRandomBuildObjects();
                    Debug.Log($"[PlanetCtrlEditor] Placed {placedCount} build objects on {planetCtrl.name}.");
                }
            }
        }

        if (Application.isPlaying)
        {
            EditorGUILayout.HelpBox("Random placement is available in Edit Mode only.", MessageType.Warning);
        }
    }

    private void OnSceneGUI()
    {
        // 惑星Gizmo一括表示がOFFのときはシーンハンドルも描画しない（マスターANDゲート）
        if (!PlanetGizmoVisibility.Enabled) return;
        if (target is not PlanetCtrl planetCtrl) return;
        if (!planetCtrl.ShowBuildPlacementObjectValidationGizmos) return;
        if (!planetCtrl.EnableBuildPlacementObjectPaddingSceneHandle) return;

        PlacedObjectMarker marker = GetHandleMarker(planetCtrl);
        if (marker == null) return;
        if (!planetCtrl.TryGetBuildPlacementObjectValidationBox(marker.gameObject, out Vector3 center, out Vector3 baseHalfExtents, out Vector3 validationHalfExtents, out Quaternion rotation))
            return;

        Handles.color = planetCtrl.BuildPlacementObjectRadiusGizmoColor;
        Matrix4x4 previousMatrix = Handles.matrix;
        Handles.matrix = Matrix4x4.TRS(center, rotation, Vector3.one);
        Handles.DrawWireCube(Vector3.zero, validationHalfExtents * 2f);
        Handles.matrix = previousMatrix;

        bool useRightAxis = validationHalfExtents.x >= validationHalfExtents.z;
        Vector3 dragAxis = rotation * (useRightAxis ? Vector3.right : Vector3.forward);
        float baseAxisExtent = useRightAxis ? baseHalfExtents.x : baseHalfExtents.z;
        float validationAxisExtent = useRightAxis ? validationHalfExtents.x : validationHalfExtents.z;
        Vector3 handlePosition = center + dragAxis * validationAxisExtent;
        float handleSize = HandleUtility.GetHandleSize(handlePosition) * 0.12f;

        EditorGUI.BeginChangeCheck();
        Vector3 newHandlePosition = Handles.Slider(handlePosition, dragAxis, handleSize, Handles.CubeHandleCap, 0f);
        if (!EditorGUI.EndChangeCheck()) return;

        float newAxisExtent = Vector3.Dot(newHandlePosition - center, dragAxis.normalized);
        float newPadding = Mathf.Max(0f, newAxisExtent - baseAxisExtent);

        Undo.RecordObject(planetCtrl, "Adjust Build Placement Object Padding");
        planetCtrl.SetBuildPlacementObjectPadding(newPadding);

        serializedObject.Update();
        SerializedProperty paddingProperty = serializedObject.FindProperty(ObjectPaddingPropertyName);
        if (paddingProperty != null)
            paddingProperty.floatValue = planetCtrl.BuildPlacementObjectPadding;
        serializedObject.ApplyModifiedProperties();

        EditorUtility.SetDirty(planetCtrl);
        SceneView.RepaintAll();
    }

    private static PlacedObjectMarker GetHandleMarker(PlanetCtrl planetCtrl)
    {
        GameObject selectedObject = Selection.activeGameObject;
        if (selectedObject != null && selectedObject.transform.IsChildOf(planetCtrl.transform))
        {
            PlacedObjectMarker selectedMarker = selectedObject.GetComponentInParent<PlacedObjectMarker>();
            if (selectedMarker != null)
                return selectedMarker;
        }

        PlacedObjectMarker[] markers = planetCtrl.GetComponentsInChildren<PlacedObjectMarker>(true);
        return markers != null && markers.Length > 0 ? markers[0] : null;
    }
}

#endif
