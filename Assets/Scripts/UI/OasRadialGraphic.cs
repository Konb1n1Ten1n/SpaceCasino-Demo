using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>図形をテクスチャにせず、選択方向を正確に描くラジアル。</summary>
    [ExecuteAlways, RequireComponent(typeof(CanvasRenderer))]
    public sealed class OasRadialGraphic : MaskableGraphic
    {
        int m_Count = 6;
        int m_Selected = -1;
        public void SetState(int count, int selected)
        {
            m_Count = Mathf.Clamp(count, 2, 16); m_Selected = selected; SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = GetPixelAdjustedRect();
            float outer = Mathf.Min(rect.width, rect.height) * .48f;
            float inner = outer * .53f;
            const int segments = 24;
            for (int slice = 0; slice < m_Count; slice++)
            {
                float step = 360f / m_Count;
                float start = slice * step - step * .5f + 1.2f;
                Color fill = slice == m_Selected ? OasHudTheme.Selected : OasHudTheme.Card;
                for (int part = 0; part < segments; part++)
                {
                    float a = (start + (step - 2.4f) * part / segments) * Mathf.Deg2Rad;
                    float b = (start + (step - 2.4f) * (part + 1) / segments) * Mathf.Deg2Rad;
                    Vector2 pa = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                    Vector2 pb = new Vector2(Mathf.Sin(b), Mathf.Cos(b));
                    int index = vh.currentVertCount;
                    vh.AddVert(rect.center + pa * inner, fill, Vector2.zero);
                    vh.AddVert(rect.center + pa * outer, fill, Vector2.zero);
                    vh.AddVert(rect.center + pb * outer, fill, Vector2.zero);
                    vh.AddVert(rect.center + pb * inner, fill, Vector2.zero);
                    vh.AddTriangle(index, index + 1, index + 2);
                    vh.AddTriangle(index, index + 2, index + 3);
                }
            }
        }
    }
}
