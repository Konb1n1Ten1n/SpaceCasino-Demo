#if UNITY_EDITOR
using UnityEngine;

public class CircleSetPos : MonoBehaviour
{
    [Header("配置設定")]
    public float radius = 3f;          // 円の半径
    public float startAngle = 0f;      // 開始角度
    public float angleOffset = 0f;     // 子ごとの角度オフセット
    [Header("子オブジェクトの回転")]
    public float childRotation = 0f;    // 任意の回転追加

    public void ArrangeChildren()
    {
        int count = transform.childCount;
        if (count == 0) return;

        float angleStep = 360f / count;

        for (int i = 0; i < count; i++)
        {
            Transform child = transform.GetChild(i);

            float angle = startAngle + angleStep * i + angleOffset;
            float rad = angle * Mathf.Deg2Rad;

            Vector3 pos = new Vector3(Mathf.Cos(rad), 0, Mathf.Sin(rad)) * radius;
            child.localPosition = pos;

            child.LookAt(transform.position);

            child.localRotation *= Quaternion.Euler(childRotation, 0, 0);
        }
    }

}
#endif