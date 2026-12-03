using UnityEngine;
using UnityEditor;
using System.IO;

namespace OutlineNormalSmoother
{
    public class OutlineNormalImporter : AssetPostprocessor
    {
        private void OnPreprocessModel()
        {
            if (!ShouldBakeOutlineNormal(assetPath))
                return;

            var modelImporter = assetImporter as ModelImporter;
            if (modelImporter != null)
            {
                // 法線とタンジェントをインポート
                modelImporter.importNormals = ModelImporterNormals.Import;
                modelImporter.importTangents = ModelImporterTangents.CalculateMikk;
            }
        }

        private void OnPostprocessModel(GameObject gameObject)
        {
            if (!ShouldBakeOutlineNormal(assetPath))
                return;

            // すべてのメッシュにスムーズ法線をベイク
            var meshFilters = gameObject.GetComponentsInChildren<MeshFilter>(true);
            foreach (var meshFilter in meshFilters)
            {
                if (meshFilter.sharedMesh != null)
                {
                    var mesh = meshFilter.sharedMesh;
                    OutlineNormalBaker.BakeOutlineNormalToMesh(mesh);
                }
            }

            var skinnedMeshRenderers = gameObject.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var smr in skinnedMeshRenderers)
            {
                if (smr.sharedMesh != null)
                {
                    var mesh = smr.sharedMesh;
                    OutlineNormalBaker.BakeOutlineNormalToMesh(mesh);
                }
            }
        }

        private static bool ShouldBakeOutlineNormal(string assetPath)
        {
            // ファイル名に "_Outline" が含まれているかチェック
            string fileName = Path.GetFileNameWithoutExtension(assetPath);
            return fileName.EndsWith("_Outline");
        }
    }
}
