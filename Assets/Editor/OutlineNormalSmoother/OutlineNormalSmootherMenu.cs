using UnityEngine;
using UnityEditor;

namespace OutlineNormalSmoother
{
    public class OutlineNormalSmootherMenu
    {
        [MenuItem("Assets/Outline Normal Smoother/Bake Smooth Normal to Selected Meshes")]
        private static void BakeSmoothNormalToSelectedMeshes()
        {
            var selectedObjects = Selection.objects;
            int processedCount = 0;

            foreach (var obj in selectedObjects)
            {
                // GameObject �̏ꍇ
                if (obj is GameObject gameObject)
                {
                    ProcessGameObject(gameObject, ref processedCount);
                }
                // Mesh Asset �̏ꍇ
                else if (obj is Mesh mesh)
                {
                    OutlineNormalBaker.BakeOutlineNormalToMesh(mesh);
                    EditorUtility.SetDirty(mesh);
                    processedCount++;
                }
            }

            if (processedCount > 0)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log($"Baked outline normals to {processedCount} mesh(es)");
            }
            else
            {
                Debug.LogWarning("No valid meshes found in selection");
            }
        }

        private static void ProcessGameObject(GameObject gameObject, ref int processedCount)
        {
            // MeshFilter
            var meshFilters = gameObject.GetComponentsInChildren<MeshFilter>(true);
            foreach (var mf in meshFilters)
            {
                if (mf.sharedMesh != null)
                {
                    OutlineNormalBaker.BakeOutlineNormalToMesh(mf.sharedMesh);
                    EditorUtility.SetDirty(mf.sharedMesh);
                    processedCount++;
                }
            }

            // SkinnedMeshRenderer
            var skinnedMeshRenderers = gameObject.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var smr in skinnedMeshRenderers)
            {
                if (smr.sharedMesh != null)
                {
                    OutlineNormalBaker.BakeOutlineNormalToMesh(smr.sharedMesh);
                    EditorUtility.SetDirty(smr.sharedMesh);
                    processedCount++;
                }
            }
        }

        [MenuItem("Assets/Outline Normal Smoother/Bake Smooth Normal to Selected Meshes", true)]
        private static bool ValidateBakeSmoothNormalToSelectedMeshes()
        {
            return Selection.objects.Length > 0;
        }
    }
}
