using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.Casino.Result
{
    /// <summary>
    /// スクリーンスペースUGUI上の RawImage にリザルトVFXを合成する表示面。
    /// リザルトパネルの子として、テキストより後ろの階層に置くこと。
    /// </summary>
    [RequireComponent(typeof(RawImage))]
    public class UguiResultVfxSurface : MonoBehaviour, ICasinoResultVfxSurface
    {
        [SerializeField, Tooltip("VFXのRenderTextureを表示するRawImage")]
        RawImage m_RawImage;

        public bool IsValid => m_RawImage != null;

        void Awake()
        {
            if (m_RawImage == null && !TryGetComponent(out m_RawImage))
                Debug.LogError("[CasinoResultVfx] UguiResultVfxSurface に RawImage がありません。", this);

            SetVisible(false);
        }

        public void Bind(RenderTexture renderTexture)
        {
            if (m_RawImage == null) return;
            m_RawImage.texture = renderTexture;
        }

        public void SetAlpha(float alpha)
        {
            if (m_RawImage == null) return;
            Color c = m_RawImage.color;
            c.a = Mathf.Clamp01(alpha);
            m_RawImage.color = c;
        }

        public void SetVisible(bool visible)
        {
            if (m_RawImage == null) return;
            m_RawImage.enabled = visible;
        }
    }
}
