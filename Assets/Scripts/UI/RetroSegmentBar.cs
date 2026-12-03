using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>
    /// 目盛りを <see cref="Image"/> で並べた棒。HP や EN の残量を出すのに使う。
    ///
    /// ⚠️ <b>目盛りを文字で描かないこと。</b> ■（U+25A0）や ・（U+30FB）は日本語フォントにしか
    ///    無いことがあり、EN / RU のフォントに切り替えた瞬間だけ豆腐になる。TMP の
    ///    <c>HasCharacter</c> は動的フォントで true を返すので、当てにして確かめられない。
    ///    Image ならフォントに一切依存しないので、5 言語すべてで同じ絵になる。
    ///
    /// ⚠️ 目盛りは作り直さない。<see cref="SetValue"/> は色を塗り替えるだけにすること。
    ///    毎ターン作り直すと、ゲームパッドのフォーカスが外れる原因になるうえ GC も回る。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RetroSegmentBar : MonoBehaviour
    {
        private readonly List<Image> m_Segments = new();

        private Color m_Filled = Color.white;
        private Color m_Empty = new Color(1f, 1f, 1f, 0.16f);

        /// <summary>いま使っている目盛りの数。上限が変わる EN 用に絞れるようにしてある。</summary>
        private int m_Active;

        /// <summary>作れる目盛りの最大数。</summary>
        public int Capacity => m_Segments.Count;

        /// <summary>
        /// 目盛りを並べた棒を作る。<paramref name="width"/> と <paramref name="height"/> は
        /// 棒全体の大きさで、1 目盛りの幅は間隔から自動で決まる。
        /// </summary>
        public static RetroSegmentBar Create(
            Transform parent, string name, int segments,
            float width, float height, float spacing, Color filled, Color empty)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);

            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 0.5f);
            rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.sizeDelta = new Vector2(width, height);

            RetroSegmentBar bar = go.AddComponent<RetroSegmentBar>();
            bar.m_Filled = filled;
            bar.m_Empty = empty;
            bar.Build(Mathf.Max(1, segments), width, height, spacing);
            return bar;
        }

        private void Build(int segments, float width, float height, float spacing)
        {
            float cell = (width - spacing * (segments - 1)) / segments;

            for (int i = 0; i < segments; i++)
            {
                var go = new GameObject($"Seg{i}", typeof(RectTransform));
                go.transform.SetParent(transform, false);

                var rect = (RectTransform)go.transform;
                rect.anchorMin = new Vector2(0f, 0.5f);
                rect.anchorMax = new Vector2(0f, 0.5f);
                rect.pivot = new Vector2(0f, 0.5f);
                rect.anchoredPosition = new Vector2(i * (cell + spacing), 0f);
                rect.sizeDelta = new Vector2(cell, height);

                Image image = go.AddComponent<Image>();
                image.color = m_Empty;
                // ⚠️ 棒はクリックを塞がないこと。コマンドのボタンの上に重なる場面がある
                image.raycastTarget = false;

                m_Segments.Add(image);
            }

            m_Active = segments;
        }

        /// <summary>色を差し替える（敵は赤、隊員はシアン、といった塗り分けに使う）。</summary>
        public void SetColors(Color filled, Color empty)
        {
            m_Filled = filled;
            m_Empty = empty;
        }

        /// <summary>
        /// 使う目盛りの数を変える。余った目盛りは隠す。
        /// EN の上限は強化で伸びるので、伸びたぶんだけ棒も伸びて見えるようにするためのもの。
        /// </summary>
        public void SetActiveSegments(int count)
        {
            m_Active = Mathf.Clamp(count, 0, m_Segments.Count);
            for (int i = 0; i < m_Segments.Count; i++)
                m_Segments[i].gameObject.SetActive(i < m_Active);
        }

        /// <summary>
        /// 残量を塗る。
        /// ⚠️ 0 でないのに空になると「倒れている」と見分けが付かないので、
        ///    1 以上あれば必ず 1 目盛りは点ける（文字の棒だったころと同じ扱い）。
        /// </summary>
        public void SetValue(int value, int max)
        {
            int filled = 0;
            if (max > 0 && m_Active > 0)
                filled = Mathf.Clamp(Mathf.CeilToInt(m_Active * (value / (float)max)), 0, m_Active);
            if (value > 0 && filled == 0) filled = 1;

            for (int i = 0; i < m_Segments.Count; i++)
            {
                if (i >= m_Active) continue;
                m_Segments[i].color = i < filled ? m_Filled : m_Empty;
            }
        }

        /// <summary>棒ごと出す／消す。</summary>
        public void SetVisible(bool visible)
        {
            if (gameObject.activeSelf != visible) gameObject.SetActive(visible);
        }
    }
}
