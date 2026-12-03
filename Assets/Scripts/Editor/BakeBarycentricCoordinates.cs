using UnityEditor;
using UnityEngine;

namespace SpaceCasino.Editor
{
    /// <summary>
    /// メッシュの各三角形にBarycentric座標をUV2チャンネルにベイクするエディター拡張
    /// 頂点共有されたメッシュを分割（Unweld）してから、Barycentric座標を書き込む
    /// </summary>
    public static class BakeBarycentricCoordinates
    {
        [MenuItem("Tools/SpaceCasino/Bake Barycentric Coordinates")]
        private static void BakeToSelectedMesh()
        {
            GameObject selected = Selection.activeGameObject;
            if (selected == null)
            {
                Debug.LogWarning("[BakeBarycentricCoordinates] GameObjectを選択してください。");
                return;
            }

            MeshFilter meshFilter = selected.GetComponent<MeshFilter>();
            if (meshFilter == null || meshFilter.sharedMesh == null)
            {
                Debug.LogWarning("[BakeBarycentricCoordinates] 選択したオブジェクトにMeshFilterまたはメッシュがありません。");
                return;
            }

            Mesh originalMesh = meshFilter.sharedMesh;
            string originalAssetPath = AssetDatabase.GetAssetPath(originalMesh);
            
            // 元のメッシュデータを完全にコピー（参照を維持しない）
            Vector3[] copiedVertices = (Vector3[])originalMesh.vertices.Clone();
            Vector3[] copiedNormals = originalMesh.normals != null && originalMesh.normals.Length > 0 
                ? (Vector3[])originalMesh.normals.Clone() 
                : null;
            Vector2[] copiedUV = originalMesh.uv != null && originalMesh.uv.Length > 0 
                ? (Vector2[])originalMesh.uv.Clone() 
                : null;
            int[] copiedTriangles = (int[])originalMesh.triangles.Clone();
            string originalMeshName = originalMesh.name;
            int originalVertexCount = originalMesh.vertexCount;

            // バックアップ確認ダイアログ
            bool createBackup = EditorUtility.DisplayDialog(
                "メッシュのバックアップ",
                "元のメッシュ '" + originalMeshName + "' のバックアップを作成しますか？\n※このツールは頂点を分割（Unweld）します。",
                "はい（推奨）",
                "いいえ"
            );

            if (createBackup && !string.IsNullOrEmpty(originalAssetPath))
            {
                string backupPath = originalAssetPath.Replace(".asset", "_Backup.asset");
                backupPath = AssetDatabase.GenerateUniqueAssetPath(backupPath);
                AssetDatabase.CopyAsset(originalAssetPath, backupPath);
                Debug.Log("[BakeBarycentricCoordinates] バックアップ作成: " + backupPath);
            }

            // 新しいメッシュを作成（コピーしたデータを使用）
            Mesh newMesh = UnweldAndBakeBarycentric(
                copiedVertices, 
                copiedNormals, 
                copiedUV, 
                copiedTriangles, 
                originalMeshName
            );

            // 新しいアセットとして保存
            if (!string.IsNullOrEmpty(originalAssetPath))
            {
                // 元のファイルがFBX等の場合でも、必ず .asset 拡張子で保存
                string directory = System.IO.Path.GetDirectoryName(originalAssetPath);
                string fileNameWithoutExtension = System.IO.Path.GetFileNameWithoutExtension(originalAssetPath);
                string newAssetPath = System.IO.Path.Combine(directory, fileNameWithoutExtension + "_Barycentric.asset");

                // パスの重複を回避
                newAssetPath = AssetDatabase.GenerateUniqueAssetPath(newAssetPath);

                AssetDatabase.CreateAsset(newMesh, newAssetPath);
                meshFilter.sharedMesh = newMesh;
                EditorUtility.SetDirty(meshFilter);

                Debug.Log("[BakeBarycentricCoordinates] 新しいメッシュアセット作成: " + newAssetPath);
            }
            else
            {
                // アセットではないシーン内メッシュの場合
                meshFilter.sharedMesh = newMesh;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[BakeBarycentricCoordinates] 完了: " + newMesh.name + "\n元の頂点数: " + originalVertexCount + " → 分割後: " + newMesh.vertexCount);
        }

        [MenuItem("Tools/SpaceCasino/Bake Barycentric Coordinates", true)]
        private static bool ValidateBakeToSelectedMesh()
        {
            GameObject selected = Selection.activeGameObject;
            return selected != null && selected.GetComponent<MeshFilter>() != null;
        }

        /// <summary>
        /// メッシュの頂点を分割（Unweld）し、各三角形に独立したBarycentric座標を割り当てる
        /// </summary>
        private static Mesh UnweldAndBakeBarycentric(
            Vector3[] originalVertices,
            Vector3[] originalNormals,
            Vector2[] originalUV,
            int[] originalTriangles,
            string originalMeshName)
        {
            int triangleCount = originalTriangles.Length / 3;
            int newVertexCount = triangleCount * 3; // 各三角形が独立した3頂点を持つ

            // 新しいメッシュデータ
            Vector3[] newVertices = new Vector3[newVertexCount];
            Vector3[] newNormals = new Vector3[newVertexCount];
            Vector2[] newUV = new Vector2[newVertexCount];
            Vector2[] newUV2 = new Vector2[newVertexCount]; // Barycentric座標
            int[] newTriangles = new int[originalTriangles.Length];

            for (int i = 0; i < triangleCount; i++)
            {
                int triIndex = i * 3;
                int newIndex0 = triIndex + 0;
                int newIndex1 = triIndex + 1;
                int newIndex2 = triIndex + 2;

                int oldIndex0 = originalTriangles[triIndex + 0];
                int oldIndex1 = originalTriangles[triIndex + 1];
                int oldIndex2 = originalTriangles[triIndex + 2];

                // 頂点データをコピー
                newVertices[newIndex0] = originalVertices[oldIndex0];
                newVertices[newIndex1] = originalVertices[oldIndex1];
                newVertices[newIndex2] = originalVertices[oldIndex2];

                // 法線をコピー（存在する場合）
                if (originalNormals != null && originalNormals.Length > oldIndex0 
                    && originalNormals.Length > oldIndex1 && originalNormals.Length > oldIndex2)
                {
                    newNormals[newIndex0] = originalNormals[oldIndex0];
                    newNormals[newIndex1] = originalNormals[oldIndex1];
                    newNormals[newIndex2] = originalNormals[oldIndex2];
                }

                // UV0をコピー（存在する場合）
                if (originalUV != null && originalUV.Length > oldIndex0 
                    && originalUV.Length > oldIndex1 && originalUV.Length > oldIndex2)
                {
                    newUV[newIndex0] = originalUV[oldIndex0];
                    newUV[newIndex1] = originalUV[oldIndex1];
                    newUV[newIndex2] = originalUV[oldIndex2];
                }

                // Barycentric座標を割り当て（UV2チャンネル）
                // 頂点0: (1, 0, 0) → float2(1, 0) ※Z成分はシェーダーで復元
                // 頂点1: (0, 1, 0) → float2(0, 1)
                // 頂点2: (0, 0, 1) → float2(0, 0)
                newUV2[newIndex0] = new Vector2(1, 0);
                newUV2[newIndex1] = new Vector2(0, 1);
                newUV2[newIndex2] = new Vector2(0, 0);

                // 新しいインデックスを設定
                newTriangles[triIndex + 0] = newIndex0;
                newTriangles[triIndex + 1] = newIndex1;
                newTriangles[triIndex + 2] = newIndex2;
            }

            // 新しいメッシュを構築
            Mesh newMesh = new Mesh();
            newMesh.name = originalMeshName + "_Barycentric";
            newMesh.vertices = newVertices;
            newMesh.triangles = newTriangles;
            
            // 法線が有効な場合のみ設定、そうでなければ再計算
            bool hasValidNormals = originalNormals != null && originalNormals.Length > 0;
            if (hasValidNormals)
            {
                newMesh.normals = newNormals;
            }
            else
            {
                newMesh.RecalculateNormals();
            }

            // UV0が存在する場合のみ設定
            if (originalUV != null && originalUV.Length > 0)
            {
                newMesh.uv = newUV;
            }

            // UV2にBarycentric座標を書き込み
            newMesh.SetUVs(2, newUV2);

            newMesh.RecalculateBounds();
            newMesh.RecalculateTangents();

            Debug.Log("[BakeBarycentricCoordinates] 頂点分割完了:\n  三角形数: " + triangleCount + "\n  新頂点数: " + newVertexCount + "\n  UV2 (Barycentric): 書き込み完了");

            return newMesh;
        }
    }
}
