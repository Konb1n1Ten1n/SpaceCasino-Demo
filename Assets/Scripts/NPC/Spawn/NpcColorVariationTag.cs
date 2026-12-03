using UnityEngine;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// スポーンしたNPC個体に付与し、適用済みの色バリエーションを保持するランタイム専用タグ。
    /// セーブ時に <see cref="NpcSpawnManager"/> が生存個体から色を収集するために参照する。
    /// </summary>
    public class NpcColorVariationTag : MonoBehaviour
    {
        public NpcColorVariation Value = NpcColorVariation.Identity;
    }
}
