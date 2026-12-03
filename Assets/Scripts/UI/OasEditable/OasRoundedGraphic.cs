using UnityEngine;
using UnityEngine.UI;

/// <summary>スプライトを追加せず、保存可能な角丸面と細線を描くUGUI Graphic。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CanvasRenderer))]
public sealed class OasRoundedGraphic : MaskableGraphic
{
    [SerializeField, Min(0f), Tooltip("角丸の半径。PrefabまたはSceneに保存した値を使用する")]
    float m_Radius = 9f;

    [SerializeField, Min(0f), Tooltip("枠線の太さ。PrefabまたはSceneに保存した値を使用する")]
    float m_BorderWidth;

    [SerializeField, Tooltip("枠線色。PrefabまたはSceneに保存した値を使用する")]
    Color m_BorderColor = Color.clear;

    public float Radius { get => m_Radius; set { m_Radius = Mathf.Max(0f, value); SetVerticesDirty(); } }
    public float BorderWidth { get => m_BorderWidth; set { m_BorderWidth = Mathf.Max(0f, value); SetVerticesDirty(); } }
    public Color BorderColor { get => m_BorderColor; set { m_BorderColor = value; SetVerticesDirty(); } }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect rect = GetPixelAdjustedRect();
        if (rect.width <= 0f || rect.height <= 0f) return;

        const int segmentsPerCorner = 4;
        const int perimeterCount = segmentsPerCorner * 4 + 4;
        float radius = Mathf.Min(m_Radius, Mathf.Min(rect.width, rect.height) * 0.5f);
        float border = Mathf.Min(m_BorderWidth, radius);
        Vector2[] outer = BuildPerimeter(rect, radius, segmentsPerCorner, perimeterCount);

        if (border <= 0.01f)
        {
            AddFan(vh, rect.center, outer, color);
            return;
        }

        Rect innerRect = new Rect(rect.xMin + border, rect.yMin + border,
            rect.width - border * 2f, rect.height - border * 2f);
        Vector2[] inner = BuildPerimeter(innerRect, Mathf.Max(0f, radius - border), segmentsPerCorner, perimeterCount);
        int centerIndex = vh.currentVertCount;
        vh.AddVert(rect.center, color, new Vector2(0.5f, 0.5f));
        for (int i = 0; i < perimeterCount; i++) vh.AddVert(inner[i], color, Vector2.zero);
        for (int i = 0; i < perimeterCount; i++)
            vh.AddTriangle(centerIndex, centerIndex + i + 1, centerIndex + ((i + 1) % perimeterCount) + 1);

        int outerStart = vh.currentVertCount;
        for (int i = 0; i < perimeterCount; i++) vh.AddVert(outer[i], m_BorderColor, Vector2.zero);
        int innerStart = vh.currentVertCount;
        for (int i = 0; i < perimeterCount; i++) vh.AddVert(inner[i], m_BorderColor, Vector2.zero);
        for (int i = 0; i < perimeterCount; i++)
        {
            int next = (i + 1) % perimeterCount;
            vh.AddTriangle(outerStart + i, outerStart + next, innerStart + next);
            vh.AddTriangle(outerStart + i, innerStart + next, innerStart + i);
        }
    }

    static void AddFan(VertexHelper vh, Vector2 center, Vector2[] perimeter, Color32 tint)
    {
        vh.AddVert(center, tint, new Vector2(0.5f, 0.5f));
        for (int i = 0; i < perimeter.Length; i++) vh.AddVert(perimeter[i], tint, Vector2.zero);
        for (int i = 0; i < perimeter.Length; i++)
            vh.AddTriangle(0, i + 1, ((i + 1) % perimeter.Length) + 1);
    }

    static Vector2[] BuildPerimeter(Rect rect, float radius, int segments, int count)
    {
        var points = new Vector2[count];
        int index = 0;
        AddCorner(points, ref index, new Vector2(rect.xMin + radius, rect.yMin + radius), radius, 180f, 270f, segments);
        AddCorner(points, ref index, new Vector2(rect.xMax - radius, rect.yMin + radius), radius, 270f, 360f, segments);
        AddCorner(points, ref index, new Vector2(rect.xMax - radius, rect.yMax - radius), radius, 0f, 90f, segments);
        AddCorner(points, ref index, new Vector2(rect.xMin + radius, rect.yMax - radius), radius, 90f, 180f, segments);
        return points;
    }

    static void AddCorner(Vector2[] points, ref int index, Vector2 center, float radius,
        float startDegrees, float endDegrees, int segments)
    {
        for (int i = 0; i <= segments; i++)
        {
            float radians = Mathf.Lerp(startDegrees, endDegrees, i / (float)segments) * Mathf.Deg2Rad;
            points[index++] = center + new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * radius;
        }
    }
}
