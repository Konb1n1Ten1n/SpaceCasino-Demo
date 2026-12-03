using UnityEngine;

namespace SpaceCasino.Casino.Result
{
    /// <summary>
    /// ModelUICamera が描く3D空間のクアッドにリザルトVFXを合成する表示面。
    /// ShowDownGroup の子として、カードやテキストより奥に置くこと。
    /// </summary>
    [RequireComponent(typeof(MeshRenderer))]
    public class ModelSpaceResultVfxSurface : MonoBehaviour, ICasinoResultVfxSurface
    {
        [SerializeField, Tooltip("VFXのRenderTextureを表示するクアッドのMeshRenderer")]
        MeshRenderer m_Renderer;

        [SerializeField, Tooltip("RenderTextureを差すマテリアルプロパティ名")]
        string m_TextureProperty = "_BaseMap";

        [SerializeField, Tooltip("不透明度を差すマテリアルプロパティ名")]
        string m_ColorProperty = "_BaseColor";

        MaterialPropertyBlock m_Mpb;
        int m_TexturePropertyId;
        int m_ColorPropertyId;

        public bool IsValid => m_Renderer != null;

        void Awake()
        {
            if (m_Renderer == null && !TryGetComponent(out m_Renderer))
                Debug.LogError("[CasinoResultVfx] ModelSpaceResultVfxSurface に MeshRenderer がありません。", this);

            m_Mpb = new MaterialPropertyBlock();
            m_TexturePropertyId = Shader.PropertyToID(m_TextureProperty);
            m_ColorPropertyId = Shader.PropertyToID(m_ColorProperty);

            SetVisible(false);
        }

        public void Bind(RenderTexture renderTexture)
        {
            if (m_Renderer == null || renderTexture == null) return;

            m_Renderer.GetPropertyBlock(m_Mpb);
            m_Mpb.SetTexture(m_TexturePropertyId, renderTexture);
            m_Renderer.SetPropertyBlock(m_Mpb);
        }

        public void SetAlpha(float alpha)
        {
            if (m_Renderer == null) return;

            m_Renderer.GetPropertyBlock(m_Mpb);
            Color c = Color.white;
            c.a = Mathf.Clamp01(alpha);
            m_Mpb.SetColor(m_ColorPropertyId, c);
            m_Renderer.SetPropertyBlock(m_Mpb);
        }

        public void SetVisible(bool visible)
        {
            if (m_Renderer == null) return;
            m_Renderer.enabled = visible;
        }
    }
}
