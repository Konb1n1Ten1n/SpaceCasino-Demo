using UnityEngine;

namespace SpaceCasino.RabbitHomeworld
{
    /// <summary>既存の依頼用ライトの有効状態を、結合済みモデルの発光にも反映する。</summary>
    public sealed class RabbitHomeworldWaymarkVisual : MonoBehaviour
    {
        public Renderer[] Targets;
        public Material Lit;
        public Material Unlit;

        void OnEnable() => Apply(Lit);
        void OnDisable() => Apply(Unlit);

        void Apply(Material material)
        {
            if (material == null || Targets == null) return;
            foreach (Renderer target in Targets)
                if (target != null) target.sharedMaterial = material;
        }
    }
}
