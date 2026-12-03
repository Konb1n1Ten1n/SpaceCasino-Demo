#if UNITY_EDITOR
using UnityEngine;

namespace SpaceCasino.EditorTools.ObjectInspection
{
    // 検査シーン内だけの出典と分離前の姿勢。ゲーム用Prefabへ追加しない。
    [DisallowMultipleComponent]
    public sealed class ObjectInspectionInstance : MonoBehaviour
    {
        public bool IsDisplayRoot;
        public string EntryId;
        public string SourcePath;
        public string SourceHash;
        public Transform[] Parts = System.Array.Empty<Transform>();
        public Vector3[] PartPositions = System.Array.Empty<Vector3>();

        void OnEnable()
        {
            // 追加で開いた検査用の灯り・複製を、通常ゲームのPlayへ持ち込まない。
            if (Application.isPlaying) gameObject.SetActive(false);
        }
    }
}
#endif
