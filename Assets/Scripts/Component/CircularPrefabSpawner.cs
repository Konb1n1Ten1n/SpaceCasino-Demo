using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine.SceneManagement;
#endif

[ExecuteInEditMode]
public class CircularPrefabSpawner : MonoBehaviour
{
    [Header("生成設定")]
    [Tooltip("円形に配置するプレハブ")]
    public GameObject prefabToSpawn;

    [Tooltip("生成する数")]
    [Range(1, 100)]
    public int count = 5;

    [Tooltip("円の半径（XZ平面）")]
    public float radius = 5f;

    [Header("向きの微調整")]
    [Tooltip("モデルのデフォルトの向きがおかしい場合、ここで角度を足して補正できます（Yで左右回転、X/Zで傾き）")]
    public Vector3 rotationOffset = Vector3.zero;

    [Header("ビルド設定")]
    [Tooltip("チェックを入れると、ビルド時に生成したプレハブも一緒に削除されます（プレハブをゲームに残したい場合はオフのままにしてください）")]
    public bool destroyPrefabsOnBuild = false;

    // 生成されたオブジェクトのリスト（シリアライズして状態を保持）
    [HideInInspector, SerializeField]
    private List<GameObject> generatedObjects = new List<GameObject>();

    // 変更検知用キャッシュ
    private int lastCount;
    private float lastRadius;
    private GameObject lastPrefab;
    private Vector3 lastRotationOffset;

    void Update()
    {
        // プレイモード中（ゲーム実行中）は何もしない
        if (Application.isPlaying) return;

#if UNITY_EDITOR
        // インスペクターの値が変更された場合のみ再計算を行う
        if (HasChanged())
        {
            GenerateAndPosition();
            UpdateLastValues();
        }
#endif
    }

    private bool HasChanged()
    {
        return count != lastCount ||
               radius != lastRadius ||
               prefabToSpawn != lastPrefab ||
               rotationOffset != lastRotationOffset;
    }

    private void UpdateLastValues()
    {
        lastCount = count;
        lastRadius = radius;
        lastPrefab = prefabToSpawn;
        lastRotationOffset = rotationOffset;
    }

    private void GenerateAndPosition()
    {
#if UNITY_EDITOR
        if (prefabToSpawn == null)
        {
            ClearGeneratedObjects();
            return;
        }

        // nullになったり、ヒエラルキー上で別の親に移動されたオブジェクトをリストから除外
        generatedObjects.RemoveAll(item => item == null || item.transform.parent != this.transform);

        // 指定数に足りない場合は追加生成
        while (generatedObjects.Count < count)
        {
            // プレハブのリンクを維持したままインスタンス化
            GameObject newObj = (GameObject)PrefabUtility.InstantiatePrefab(prefabToSpawn, this.transform);

            // プレハブ以外（シーン上のオブジェクト等）がアタッチされた場合のフォールバック
            if (newObj == null)
            {
                newObj = Instantiate(prefabToSpawn, this.transform);
            }
            generatedObjects.Add(newObj);
        }

        // 指定数より多い場合は末尾から削除
        while (generatedObjects.Count > count)
        {
            int lastIndex = generatedObjects.Count - 1;
            GameObject objToRemove = generatedObjects[lastIndex];
            generatedObjects.RemoveAt(lastIndex);

            if (objToRemove != null)
            {
                DestroyImmediate(objToRemove);
            }
        }

        // XZ平面に円形に配置し、親（中心）の方向を向かせる
        float angleStep = 360f / count;
        for (int i = 0; i < generatedObjects.Count; i++)
        {
            float angleInDegrees = i * angleStep;
            float angleInRadians = angleInDegrees * Mathf.Deg2Rad;

            // XZ平面の座標計算
            float x = Mathf.Sin(angleInRadians) * radius;
            float z = Mathf.Cos(angleInRadians) * radius;

            Vector3 targetLocalPosition = new Vector3(x, 0, z);
            generatedObjects[i].transform.localPosition = targetLocalPosition;

            // 親オブジェクトを向く（中心方向を見る）
            if (radius > 0.001f)
            {
                // 親のワールド座標 - 子のワールド座標 ＝ 中心を向くベクトル
                Vector3 lookDirection = transform.position - generatedObjects[i].transform.position;

                if (lookDirection != Vector3.zero)
                {
                    // 中心を向く基本の回転を作成
                    Quaternion baseRotation = Quaternion.LookRotation(lookDirection);

                    // 基本の回転に対して、インスペクターで指定したオフセット分をローカル空間で追加回転させる
                    generatedObjects[i].transform.rotation = baseRotation * Quaternion.Euler(rotationOffset);
                }
            }
        }
#endif
    }

    public void ClearGeneratedObjects()
    {
        foreach (var obj in generatedObjects)
        {
            if (obj != null) DestroyImmediate(obj);
        }
        generatedObjects.Clear();
    }
}

#if UNITY_EDITOR
/// <summary>
/// ビルド時に実行され、シーンからこのスクリプト（ジェネレーター）を自動的に破棄するプロセッサ
/// </summary>
public class CircularPrefabSpawnerBuildProcessor : IProcessSceneWithReport
{
    public int callbackOrder => 0;

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (BuildPipeline.isBuildingPlayer)
        {
#if UNITY_2023_1_OR_NEWER
            var spawners = Object.FindObjectsByType<CircularPrefabSpawner>(FindObjectsInactive.Include, FindObjectsSortMode.None);
#else
            var spawners = Object.FindObjectsOfType<CircularPrefabSpawner>(true);
#endif

            foreach (var spawner in spawners)
            {
                if (spawner.destroyPrefabsOnBuild)
                {
                    spawner.ClearGeneratedObjects();
                }

                Object.DestroyImmediate(spawner);
            }
        }
    }
}
#endif