using TMPro;
using Unity.VisualScripting;
using UnityEngine;
using System.Collections.Generic;

public class TestOfTest : MonoBehaviour
{
    [SerializeField] int TextOffset;
    [SerializeField] Transform root;

    [SerializeField, ReadOnly] Transform[] parents;
    [SerializeField, ReadOnly] List<TextMeshPro> saveTMPs = new List<TextMeshPro>();

    [ContextMenu("GetParents")]
    void GetParents()
    {
        parents = root.GetComponentsInChildren<Transform>();
    }

    [ContextMenu("SetTMP")]
    void SetTMP()
    {
        foreach (Transform t in parents)
        {
            saveTMPs.Add(Instantiate(new GameObject(), t).AddComponent<TextMeshPro>());
        }
    }

#if UNITY_EDITOR
    [ContextMenu("SelectTMP")]
    void SelectTMP()
    {
        var objects = new UnityEngine.Object[saveTMPs.Count];
        for (int i = 0; i < saveTMPs.Count; i++)
        {
            objects[i] = saveTMPs[i].gameObject;
        }
        UnityEditor.Selection.objects = objects;
    }
#endif

    [ContextMenu("SetText")]
    void SetText()
    {
        int count = saveTMPs.Count;
        for (int i = 0; i < count; i++)
        {
            int textIndex = ((i - TextOffset) % count + count) % count;
            saveTMPs[i].text = textIndex.ToString();
        }
    }

    [ContextMenu("AddBetArea")]
    void AddBetArea()
    {
        int count = parents.Length;
        for (int i = 0; i < count; i++)
        {
            int textIndex = ((i - TextOffset) % count + count) % count;
            var bet = parents[i].gameObject.AddComponent<BetArea>();
            bet.SetRole((BettingDividend)Mathf.Clamp(textIndex, 0, 36));
        }
    }
}
