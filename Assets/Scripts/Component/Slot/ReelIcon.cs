using UnityEngine;

public class ReelIcon : MonoBehaviour
{
    [SerializeField] ReelIconData m_IconData;
    MeshRenderer m_MeshRenderer;
    MaterialPropertyBlock m_Mpb;
    int m_CurrentBorderType;

    const string MAIN_TEX_PROPERTY = "_MainTex";
    const string BORDER_TYPE_PROPERTY = "_BorderType";

    void Awake()
    {
        m_MeshRenderer = GetComponent<MeshRenderer>();
        m_Mpb = new MaterialPropertyBlock();
    }

    public void SetIconData(ReelIconData data)
    {
        m_IconData = data;

        if (m_IconData != null && m_IconData.IconTexture != null)
        {
            ApplyTexture();
        }
    }

    void ApplyTexture()
    {
        if (m_MeshRenderer == null)
            m_MeshRenderer = GetComponent<MeshRenderer>();

        if (m_MeshRenderer != null && m_IconData != null && m_IconData.IconTexture != null)
        {
            m_MeshRenderer.GetPropertyBlock(m_Mpb);
            m_Mpb.SetTexture(MAIN_TEX_PROPERTY, m_IconData.IconTexture);
            m_MeshRenderer.SetPropertyBlock(m_Mpb);
        }
    }

    public ReelIconData GetIconData()
    {
        return m_IconData;
    }

    /// <summary>
    /// Gradient(2) > Solid(1) > None(0) の優先度で上書きする
    /// </summary>
    public void SetBorderType(int borderType)
    {
        if (borderType <= m_CurrentBorderType) return;

        m_CurrentBorderType = borderType;
        ApplyBorderType();
    }

    /// <summary>
    /// 優先度を無視して強制リセット
    /// </summary>
    public void ResetBorder()
    {
        m_CurrentBorderType = 0;
        ApplyBorderType();
    }

    void ApplyBorderType()
    {
        if (m_MeshRenderer == null) return;

        m_MeshRenderer.GetPropertyBlock(m_Mpb);
        m_Mpb.SetFloat(BORDER_TYPE_PROPERTY, m_CurrentBorderType);
        m_MeshRenderer.SetPropertyBlock(m_Mpb);
    }
}
