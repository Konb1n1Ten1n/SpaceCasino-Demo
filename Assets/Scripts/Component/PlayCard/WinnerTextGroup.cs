using TMPro;
using UnityEngine;

public class WinnerTextGroup : MonoBehaviour
{
    [Tooltip("2人まで：1要素 3人以上：2要素")]
    [SerializeField] TextMeshPro[] m_WinnerTMP; // 3人以上の場合：[0] 左側 [1] 右側

    /// <summary>
    /// 全ての WinnerTMP にフォントを適用する
    /// </summary>
    public void ApplyFont(TMP_FontAsset font)
    {
        if (font == null) return;
        for (int i = 0; i < m_WinnerTMP.Length; i++)
        {
            if (m_WinnerTMP[i] != null)
                m_WinnerTMP[i].font = font;
        }
    }

    /// <summary>
    /// 2人までのテキスト
    /// </summary>
    /// <param name="text"></param>
    public void SetUpTo2PeopleWinnerText(string text)
    {
        m_WinnerTMP[0].text = text;
        if (!this.gameObject.activeSelf) 
            this.gameObject.SetActive(true);
    }

    /// <summary>
    /// 3人以上のテキスト
    /// </summary>
    /// <param name="text"></param>
    public void SetFrom3PeopleWinnerText(string leftText, string rightText)
    {
        m_WinnerTMP[0].text = leftText;
        m_WinnerTMP[1].text = rightText;
        if (!this.gameObject.activeSelf) 
            this.gameObject.SetActive(true);
    }
}
