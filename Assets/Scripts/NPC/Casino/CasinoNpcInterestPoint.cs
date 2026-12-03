using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// カジノNPCが立ち止まって観戦する興味ポイント。
    /// スロット・ルーレット・プレイカード・チンチロの席付近に配置し、
    /// +Z がゲーム台の方向を向くようにすること。
    /// </summary>
    public sealed class CasinoNpcInterestPoint : MonoBehaviour
    {
        static readonly List<CasinoNpcInterestPoint> s_Points = new List<CasinoNpcInterestPoint>();

        [SerializeField, Min(0f), Tooltip("観戦の最短秒数")]
        float m_WatchMinSeconds = 4f;

        [SerializeField, Min(0f), Tooltip("観戦の最長秒数")]
        float m_WatchMaxSeconds = 8f;

        [SerializeField, Range(0f, 1f), Tooltip("観戦中に Happy モーションを再生する確率")]
        float m_HappyChance = 0.6f;

        [SerializeField, Range(0f, 1f), Tooltip("疲労個体が観戦中に Tired(疲労待機) を再生する確率")]
        float m_TiredChance = 0.8f;

        public bool IsOccupied { get; private set; }
        public float WatchMinSeconds => m_WatchMinSeconds;
        public float WatchMaxSeconds => m_WatchMaxSeconds;
        public float HappyChance => m_HappyChance;
        public float TiredChance => m_TiredChance;

        void OnEnable() => s_Points.Add(this);
        void OnDisable() => s_Points.Remove(this);

        public void SetOccupied(bool value) => IsOccupied = value;

        /// <summary>
        /// 空いている観戦ポイントをランダムに1つ返す。全て占有中なら false。
        /// </summary>
        public static bool TryGetRandomFreePoint(out CasinoNpcInterestPoint point)
        {
            point = null;
            int freeCount = 0;
            for (int i = 0; i < s_Points.Count; i++)
            {
                if (!s_Points[i].IsOccupied)
                    freeCount++;
            }

            if (freeCount == 0)
                return false;

            int selected = Random.Range(0, freeCount);
            for (int i = 0; i < s_Points.Count; i++)
            {
                if (s_Points[i].IsOccupied)
                    continue;

                if (selected-- == 0)
                {
                    point = s_Points[i];
                    return true;
                }
            }

            return false;
        }

#if UNITY_EDITOR
        void OnDrawGizmos()
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(transform.position, 0.25f);
            Gizmos.DrawLine(transform.position, transform.position + transform.forward * 0.6f);
        }
#endif
    }
}
