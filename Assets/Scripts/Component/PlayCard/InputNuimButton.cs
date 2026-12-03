using UnityEngine;
using UnityEngine.Events;

public class InputNuimButton : MonoBehaviour
{
    public UnityEvent OnClick;

    [SerializeField] ModelUICameraCtrl m_ModelUICtrl;

    public void NumSelect(int num)
    {
        m_ModelUICtrl.PlayCard.SharedUI.NumFieldPanel.TMP.text =
            m_ModelUICtrl.PlayCard.SharedUI.NumFieldPanel.TMP.text + num.ToString();
    }

    public void NumDelete()
    {
        if (!string.IsNullOrEmpty(m_ModelUICtrl.PlayCard.SharedUI.NumFieldPanel.TMP.text))
        {
            int currentLength = m_ModelUICtrl.PlayCard.SharedUI.NumFieldPanel.TMP.text.Length;

            m_ModelUICtrl.PlayCard.SharedUI.NumFieldPanel.TMP.text =
                m_ModelUICtrl.PlayCard.SharedUI.NumFieldPanel.TMP.text.Substring(0, currentLength - 1);
        }
    }

    /*
    public void NumDecision()
    {
        m_ModelUICtrl.PlayCard.PokerGroup.OnDecision = true;
    }
    */
}
