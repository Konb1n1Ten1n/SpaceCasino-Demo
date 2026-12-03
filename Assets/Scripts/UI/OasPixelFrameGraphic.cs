using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>面の内側だけに細い枠と角ピクセルを描く。入力とレイアウトには参加しない。</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(CanvasRenderer))]
    public sealed class OasPixelFrameGraphic : MaskableGraphic
    {
        [SerializeField] bool m_PatternOnly;
        [SerializeField] bool m_Corners = true;
        Graphic m_Surface;
        Color m_PreviousColor;
        bool m_PreviousEnabled;
        bool m_TintInitialized;
        bool m_PatternDirty;

        public static void Attach(Graphic surface, bool corners = true)
        {
            if (surface == null || OasHudTheme.IsCabinet(surface.transform) || surface.name == "RarityBadge" ||
                surface.GetComponentInParent<OasPreserveArtwork>(true) != null) return;
            // 件数が面の下端まで使う既存フィルターには外枠を重ねず、各入力欄の枠だけを使う。
            if (surface.name == "ShopInventoryFilters" ||
                surface.name == "OasHudSurface" && surface.transform.parent?.name == "ShopInventoryFilters")
            {
                if (surface.transform.Find("OasPixelFrame") is Transform existingFrame &&
                    existingFrame.TryGetComponent(out OasPixelFrameGraphic existingGraphic)) existingGraphic.enabled = false;
                return;
            }
            for (Transform parent = surface.transform.parent; parent != null; parent = parent.parent)
                if (parent.name == "RarityBadge") return;
            Transform child = surface.transform.Find("OasPixelFrame");
            OasPixelFrameGraphic frame;
            if (child == null)
            {
                var go = new GameObject("OasPixelFrame", typeof(RectTransform), typeof(CanvasRenderer));
                go.layer = surface.gameObject.layer;
                go.transform.SetParent(surface.transform, false);
                go.transform.SetAsFirstSibling();
                var rect = (RectTransform)go.transform;
                OasGameUiStyle.Stretch(rect);
                frame = go.AddComponent<OasPixelFrameGraphic>();
                go.AddComponent<LayoutElement>().ignoreLayout = true;
            }
            else if (!child.TryGetComponent(out frame)) return;
            frame.m_Surface = surface;
            frame.m_Corners = corners;
            frame.raycastTarget = false;
            frame.RefreshTint();
            frame.SetVerticesDirty();
        }

        /// <summary>ショップ見出しの余白だけに四角点群を置く。本文より後ろに描画する。</summary>
        public static void AddHeaderPattern(RectTransform header)
        {
            if (header == null) return;
            if (header.Find("OasPixelPattern") is Transform existing)
            {
                if (existing.TryGetComponent(out OasPixelFrameGraphic pattern)) pattern.SetVerticesDirty();
                return;
            }
            var go = new GameObject("OasPixelPattern", typeof(RectTransform), typeof(CanvasRenderer));
            go.SetActive(false);
            go.layer = header.gameObject.layer;
            go.transform.SetParent(header, false);
            go.transform.SetAsFirstSibling();
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(.53f, .08f);
            rect.anchorMax = new Vector2(.98f, .9f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            go.AddComponent<LayoutElement>().ignoreLayout = true;
            var frame = go.AddComponent<OasPixelFrameGraphic>();
            frame.m_PatternOnly = true;
            frame.color = OasHudTheme.Line;
            frame.raycastTarget = false;
            go.SetActive(true);
            frame.SetVerticesDirty();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            if (transform.parent != null) transform.parent.TryGetComponent(out m_Surface);
            Canvas.willRenderCanvases += RefreshTint;
            if (m_PatternOnly) TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnTextChanged);
            RefreshTint();
        }

        protected override void OnDisable()
        {
            Canvas.willRenderCanvases -= RefreshTint;
            if (m_PatternOnly) TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnTextChanged);
            base.OnDisable();
        }

        void RefreshTint()
        {
            if (m_PatternOnly)
            {
                if (m_PatternDirty) { m_PatternDirty = false; SetVerticesDirty(); }
                return;
            }
            if (m_Surface == null) return;
            Color fill = m_Surface.color * m_Surface.canvasRenderer.GetColor();
            bool visible = m_Surface.enabled && fill.a > .01f;
            if (m_TintInitialized && fill == m_PreviousColor && visible == m_PreviousEnabled) return;
            m_TintInitialized = true;
            m_PreviousColor = fill;
            m_PreviousEnabled = visible;
            bool light = fill.grayscale > .55f;
            Color edge = light ? OasHudTheme.SelectedText : OasHudTheme.Line;
            edge.a = visible ? fill.a * (fill == OasHudTheme.Detail ? .45f : 1f) : 0f;
            color = edge;
        }

        void OnTextChanged(UnityEngine.Object changed)
        {
            if (changed is TMP_Text label && label.transform.IsChildOf(transform.parent))
                m_PatternDirty = true;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width < 8f || r.height < 8f || color.a < .01f) return;
            if (m_PatternOnly)
            {
                TMP_Text[] labels = transform.parent.GetComponentsInChildren<TMP_Text>(true);
                // 下ほど大きく、右ほど濃い。見出し以外の面には点群を描かない。
                for (int row = 0; row < 5; row++)
                    for (int col = 0; col < 20; col++)
                    {
                        float size = Mathf.Lerp(8f, 2f, row / 4f);
                        Color tint = color;
                        tint.a *= Mathf.Lerp(.12f, .85f, col / 19f) * Mathf.Lerp(1f, .45f, row / 4f);
                        float x = r.xMin + col * r.width / 20f;
                        float y = r.yMin + row * r.height / 5f;
                        Vector3 world = transform.TransformPoint(new Vector3(x + size * .5f, y + size * .5f));
                        bool overlaps = false;
                        foreach (TMP_Text label in labels)
                        {
                            if (!label.isActiveAndEnabled || string.IsNullOrEmpty(label.text)) continue;
                            Vector3 local = label.transform.InverseTransformPoint(world);
                            Bounds bounds = label.textBounds;
                            if (local.x >= bounds.min.x - 8f && local.x <= bounds.max.x + 8f &&
                                local.y >= bounds.min.y - 8f && local.y <= bounds.max.y + 8f) { overlaps = true; break; }
                        }
                        if (!overlaps) Quad(vh, x, y, size, size, tint);
                    }
                return;
            }
            const float inset = 1.5f;
            const float stroke = 1f;
            float width = Mathf.Max(0f, r.width - inset * 2f);
            float height = Mathf.Max(0f, r.height - inset * 2f);
            Quad(vh, r.xMin + inset, r.yMin + inset, width, stroke, color);
            Quad(vh, r.xMin + inset, r.yMax - inset - stroke, width, stroke, color);
            Quad(vh, r.xMin + inset, r.yMin + inset, stroke, height, color);
            Quad(vh, r.xMax - inset - stroke, r.yMin + inset, stroke, height, color);
            if (!m_Corners || r.width < 72f || r.height < 40f) return;
            for (int x = 0; x < 2; x++)
                for (int y = 0; y < 2; y++)
                {
                    float cornerX = x == 0 ? r.xMin + 6f : r.xMax - 6f;
                    float cornerY = y == 0 ? r.yMin + 6f : r.yMax - 6f;
                    float sx = x == 0 ? 1f : -1f;
                    float sy = y == 0 ? 1f : -1f;
                    Pixel(cornerX, cornerY, 5f);
                    Pixel(cornerX + sx * 8f, cornerY, 3f);
                    Pixel(cornerX, cornerY + sy * 8f, 3f);
                }
            void Pixel(float x, float y, float size) => Quad(vh, x - size * .5f, y - size * .5f, size, size, color);
        }

        static void Quad(VertexHelper vh, float x, float y, float width, float height, Color tint)
        {
            int start = vh.currentVertCount;
            vh.AddVert(new Vector3(x, y), tint, Vector2.zero);
            vh.AddVert(new Vector3(x, y + height), tint, Vector2.zero);
            vh.AddVert(new Vector3(x + width, y + height), tint, Vector2.zero);
            vh.AddVert(new Vector3(x + width, y), tint, Vector2.zero);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start, start + 2, start + 3);
        }
    }
}
