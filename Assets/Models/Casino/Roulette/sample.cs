using UnityEngine;
using System.Collections.Generic;
#if UNITY_EDITOR
using TMPro;
using System.Linq;
using Unity.VisualScripting;
#endif

public class sample : MonoBehaviour
{
    [SerializeField] Transform m_BedParent;
    [SerializeField] List<Transform> m_BedTrans = new List<Transform>();

#if UNITY_EDITOR
    [ContextMenu("Get Num Trans")]
    void GetTrans()
    {
        foreach(Transform child in m_BedParent)
        {
            m_BedTrans.Add(child);
        }
    }

    [ContextMenu("Attach TMpro on Num")]
    void OnNumText()
    {
        int i = 0;
        foreach (var c in m_BedTrans)
        {
            GameObject go = Instantiate(new GameObject(), c);
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.text = i.ToString();
            i++;
        }
    }

    [ContextMenu("Select Bet Trans")]
    void SelectBedTrans()
    {
        UnityEditor.Selection.objects = m_BedTrans
            .Where(o => o != null)
            .SelectMany(t => t.Cast<Transform>())
            .Select(o => o.gameObject)
            .Cast<UnityEngine.Object>()
            .ToArray();
    }

    [ContextMenu("Assign Bet Area")]
    void AssignBetAreaComponent()
    {
        int i = 37;
        foreach (Transform c in m_BedParent)
        {
            var betArea = c.AddComponent<BetArea>();
            //betArea.m_Role = (BettingDividend)i;
            i++;
        }
    }
#endif
}
