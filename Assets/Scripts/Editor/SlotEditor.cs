#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;

[CustomEditor(typeof(SlotCtrl))]
public class SlotEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        SlotCtrl slot = (SlotCtrl)target;

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Reel Controls", EditorStyles.boldLabel);

        // プレイモード中のみボタンを有効化
        GUI.enabled = Application.isPlaying;
        
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Start AllReel"))
        {
            slot.StartSpin();
        }
        if (GUILayout.Button("Stop AllReel"))
        {
            slot.StopAtRandomIcon();
        }
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Stop Reel Left"))
        {
            slot.StopAtIcon(0, 2);
        }
        if (GUILayout.Button("Stop Reel Center"))
        {
            slot.StopAtIcon(1, 2);
        }
        if (GUILayout.Button("Stop Reel Right"))
        {
            slot.StopAtIcon(2, 2);
        }
        EditorGUILayout.EndHorizontal();

        GUI.enabled = true;
        
        if (!Application.isPlaying)
        {
            EditorGUILayout.HelpBox("リールの制御はプレイモード中のみ使用可能です。", MessageType.Info);
        }
    }
}
#endif
