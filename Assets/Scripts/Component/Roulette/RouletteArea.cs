using UnityEditor;
using UnityEngine;

public class RouletteArea : MonoBehaviour
{
    [SerializeField] GameObject m_SourceObject;
    [SerializeField] int m_GeneCnt;
    [SerializeField] float m_Radius = 5f;
    [SerializeField] float m_RotationAngle = 0f;
    [SerializeField] float m_ChildRotationOffset = 0f;

    void OnValidate()
    {
        ChildCntroller();
    }

    public void Generate()
    {
        // 既存の子オブジェクトをすべて破棄
        foreach (Transform child in transform)
        {
            Destroy(child.gameObject);
        }

        for (int i = 0; i < m_GeneCnt; i++)
        {
#if UNITY_EDITOR
            UnityEditor.PrefabUtility.InstantiatePrefab(m_SourceObject, this.transform);
#endif
        }

        ChildCntroller();
    }

    public void ChildCntroller()
    {
        int childCount = transform.childCount;
        if (childCount == 0) return;

        for (int i = 0; i < childCount; i++)
        {
            Transform child = transform.GetChild(i);

            // 円周上の角度を計算（回転オフセットを追加）
            float angle = (360f / childCount) * i + m_RotationAngle;
            float radian = angle * Mathf.Deg2Rad;

            // 円形配置の座標を計算
            float x = m_Radius * Mathf.Cos(radian);
            float z = m_Radius * Mathf.Sin(radian);

            // 子オブジェクトの位置を設定（ローカル座標）
            child.localPosition = new Vector3(x, 0f, z);

            // 中心を向くように回転を設定
            child.localRotation = Quaternion.Euler(0f, -angle + m_ChildRotationOffset, 0f);
        }
    }
}