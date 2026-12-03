#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using System.Collections.Generic;

public class PlanetRotate : MonoBehaviour
{
    [SerializeField] bool m_onRotate;
    [SerializeField] Vector3 m_RotationSpeed = new Vector3(0f, 30f, 0f);

    [Header("Tree Placement")]
    [SerializeField] GameObject m_TreePrefab;
    [SerializeField] int m_TreeCount = 10;
    [SerializeField] bool m_AlignToSurface = true;
    [SerializeField] float m_RaycastDistance = 100f;
    [SerializeField] bool m_UseRaycast = true;
    [SerializeField] float m_MinimumDistance = 1f;

    void Update()
    {
        if (!m_onRotate) return;
        transform.Rotate(m_RotationSpeed * Time.deltaTime);
    }

    [ContextMenu("Plant Trees Randomly")]
    public void PlantTreesRandomly()
    {
        if (m_TreePrefab == null)
        {
            Debug.LogWarning("Tree prefab is not assigned!");
            return;
        }

        // 既存の木を削除（再配置の場合）
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            if (transform.GetChild(i).name.StartsWith(m_TreePrefab.name))
            {
                DestroyImmediate(transform.GetChild(i).gameObject);
            }
        }

        int planted = 0;

        if (m_UseRaycast)
        {
            planted = PlantWithRaycast();
        }
        else
        {
            planted = PlantWithRadius();
        }

        if (planted < m_TreeCount)
        {
            Debug.LogWarning($"Could only plant {planted}/{m_TreeCount} trees. Try increasing attempts or reducing minimum distance.");
        }
        else
        {
            Debug.Log($"Planted {planted} trees on the planet!");
        }
    }

    int PlantWithRaycast()
    {
        int planted = 0;
        int attempts = 0;
        int maxAttempts = m_TreeCount * 20;
        List<Vector3> plantedPositions = new List<Vector3>();

        while (planted < m_TreeCount && attempts < maxAttempts)
        {
            attempts++;

            // 球面上のランダムな方向を生成
            Vector3 randomDirection = Random.onUnitSphere;
            
            // 外側から内側に向けてRaycastを実行（より確実）
            Vector3 rayOrigin = transform.position + randomDirection * m_RaycastDistance;
            Vector3 rayDirection = -randomDirection;

            // コライダーに向けてRaycastを実行
            if (Physics.Raycast(rayOrigin, rayDirection, out RaycastHit hit, m_RaycastDistance))
            {
                // ヒットしたコライダーが自分自身または子オブジェクトの場合のみ配置
                if (hit.collider.transform == transform || hit.collider.transform.IsChildOf(transform))
                {
                    // 既存の木との距離チェック
                    bool tooClose = false;
                    foreach (Vector3 pos in plantedPositions)
                    {
                        if (Vector3.Distance(hit.point, pos) < m_MinimumDistance)
                        {
                            tooClose = true;
                            break;
                        }
                    }

                    if (!tooClose)
                    {
                        // プレハブをインスタンス化（プレハブリンクを維持）
                        GameObject tree = (GameObject)PrefabUtility.InstantiatePrefab(m_TreePrefab, transform);
                        tree.transform.position = hit.point;
                        tree.name = m_TreePrefab.name + "_" + planted;

                        // 表面の法線に沿って配置
                        if (m_AlignToSurface)
                        {
                            tree.transform.up = hit.normal;
                        }

                        plantedPositions.Add(hit.point);
                        planted++;
                    }
                }
            }
        }

        return planted;
    }

    int PlantWithRadius()
    {
        int planted = 0;
        int attempts = 0;
        int maxAttempts = m_TreeCount * 20;
        List<Vector3> plantedPositions = new List<Vector3>();
        
        // SphereColliderがあれば半径を取得、なければデフォルト値
        float radius = 5f;
        SphereCollider sphereCollider = GetComponent<SphereCollider>();
        if (sphereCollider != null)
        {
            radius = sphereCollider.radius * Mathf.Max(transform.localScale.x, transform.localScale.y, transform.localScale.z);
        }
        else
        {
            // メッシュの境界から半径を推定
            MeshFilter meshFilter = GetComponent<MeshFilter>();
            if (meshFilter != null && meshFilter.sharedMesh != null)
            {
                radius = meshFilter.sharedMesh.bounds.extents.magnitude;
            }
        }

        while (planted < m_TreeCount && attempts < maxAttempts)
        {
            attempts++;

            // 球面上のランダムな位置を生成
            Vector3 randomDirection = Random.onUnitSphere;
            Vector3 spawnPosition = transform.position + randomDirection * radius;

            // 既存の木との距離チェック
            bool tooClose = false;
            foreach (Vector3 pos in plantedPositions)
            {
                if (Vector3.Distance(spawnPosition, pos) < m_MinimumDistance)
                {
                    tooClose = true;
                    break;
                }
            }

            if (!tooClose)
            {
                // プレハブをインスタンス化（プレハブリンクを維持）
                GameObject tree = (GameObject)PrefabUtility.InstantiatePrefab(m_TreePrefab, transform);
                tree.transform.position = spawnPosition;
                tree.name = m_TreePrefab.name + "_" + planted;

                // 表面に沿って配置
                if (m_AlignToSurface)
                {
                    tree.transform.up = randomDirection;
                }

                plantedPositions.Add(spawnPosition);
                planted++;
            }
        }

        return planted;
    }

    [ContextMenu("Clear All Trees")]
    public void ClearAllTrees()
    {
        if (m_TreePrefab == null) return;

        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            if (transform.GetChild(i).name.StartsWith(m_TreePrefab.name))
            {
                DestroyImmediate(transform.GetChild(i).gameObject);
            }
        }

        Debug.Log("All trees cleared!");
    }
}
#endif

