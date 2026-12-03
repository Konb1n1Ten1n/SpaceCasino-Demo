using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.UI.Minimap
{
    /// <summary>
    /// ミニマップに「目的地」として出したいオブジェクトへ付けるマーカー。
    /// ポータルのように自動収集の対象にならないものは、これを付けて分類を宣言する。
    ///
    /// 卓（チンチロ / トランプ / ルーレット / スロット）と建築オブジェクト・NPC・他プレイヤーは
    /// <see cref="MinimapTargetCollector"/> が型から自動で拾うので、このコンポーネントは不要。
    /// 付いている場合はこちらが優先される（同じ卓が二重に出ることはない）。
    /// </summary>
    [DisallowMultipleComponent]
    public class MinimapLandmark : MonoBehaviour
    {
        [SerializeField, Tooltip("ミニマップ上での分類。惑星ごとの MinimapIconSetSO がこの分類の見た目を持つ")]
        MinimapCategory m_Category = MinimapCategory.Facility;

        public MinimapCategory Category => m_Category;

        static readonly List<MinimapLandmark> s_Active = new List<MinimapLandmark>();

        /// <summary>有効になっているランドマークの一覧（読み取り専用）</summary>
        public static IReadOnlyList<MinimapLandmark> Active => s_Active;

        /// <summary>
        /// ⚠️ Enter Play Mode Options でドメインリロードを切っていると static がプレイをまたいで残る。
        ///    残ると破棄済みオブジェクトの参照が積み上がるので、起動のたびに必ず空にする。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_Active.Clear();

        void OnEnable() => s_Active.Add(this);

        void OnDisable() => s_Active.Remove(this);
    }
}
