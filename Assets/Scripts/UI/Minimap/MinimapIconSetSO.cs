using System;
using UnityEngine;

namespace SpaceCasino.UI.Minimap
{
    /// <summary>
    /// 惑星ごとのミニマップアイコン定義。
    /// ホーム惑星とカジノ惑星でレーダー本体は共有し、このアセットだけ差し替えて中身を変える。
    ///
    /// 定義が無い分類は「出さない」として扱う。増やしたい分類だけ並べればよい。
    /// </summary>
    [CreateAssetMenu(fileName = "MinimapIconSet", menuName = "SpaceCasino/Minimap Icon Set")]
    public class MinimapIconSetSO : ScriptableObject
    {
        /// <summary>1 分類ぶんの見た目定義</summary>
        [Serializable]
        public class Entry
        {
            public MinimapCategory Category;

            [Tooltip("この分類をミニマップに出すか。false のときは収集自体を行わない")]
            public bool Visible = true;

            [Tooltip("アイコンのスプライト。未設定なら MinimapHud のアイコン雛形のスプライトを使う")]
            public Sprite Sprite;

            [Tooltip("アイコンの色（アルファも効く）")]
            public Color Color = Color.white;

            [Tooltip("アイコンの一辺（px）")]
            [Range(2f, 48f)] public float SizePx = 8f;

            [Tooltip("表示上限に達したとき、この値が大きい分類から先に残す")]
            [Range(0, 100)] public int Priority = 50;

            [Tooltip("この分類を同時に出す上限（0 = 制限なし）。" +
                     "草のように数が桁違いに多いものが盤面と表示枠を食い潰すのを防ぐ")]
            [Min(0)] public int MaxCount;
        }

        [SerializeField] Entry[] m_Entries = Array.Empty<Entry>();

        /// <summary>
        /// MinimapCategory の値を添字にした逆引き表。
        /// アセットの編集で作り直せるよう NonSerialized で持ち、OnValidate / OnDisable で捨てる。
        /// </summary>
        [NonSerialized] Entry[] m_Lookup;

        /// <summary>
        /// 分類に対応する定義を返す。未定義、または Visible が false のときは null。
        /// </summary>
        public Entry Find(MinimapCategory category)
        {
            if (m_Lookup == null)
                BuildLookup();

            int index = (int)category;
            if (index < 0 || index >= m_Lookup.Length)
                return null;

            Entry entry = m_Lookup[index];
            return entry != null && entry.Visible ? entry : null;
        }

        /// <summary>指定した分類を収集・表示する必要があるか</summary>
        public bool IsVisible(MinimapCategory category) => Find(category) != null;

        void BuildLookup()
        {
            int max = 0;
            if (m_Entries != null)
            {
                for (int i = 0; i < m_Entries.Length; i++)
                {
                    if (m_Entries[i] == null) continue;
                    max = Mathf.Max(max, (int)m_Entries[i].Category);
                }
            }

            m_Lookup = new Entry[max + 1];
            if (m_Entries == null) return;

            for (int i = 0; i < m_Entries.Length; i++)
            {
                Entry entry = m_Entries[i];
                if (entry == null) continue;

                int index = (int)entry.Category;
                if (index < 0 || index >= m_Lookup.Length) continue;

                // 同じ分類が重複しているときは先勝ちにする（後から足した重複で既存の見た目が変わらないように）
                if (m_Lookup[index] == null)
                    m_Lookup[index] = entry;
            }
        }

        void OnValidate() => m_Lookup = null;

        void OnDisable() => m_Lookup = null;
    }
}
