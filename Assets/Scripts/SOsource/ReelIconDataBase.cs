using UnityEngine;

[CreateAssetMenu(fileName = "ReelIconDataBase", menuName = "SO/ReelIconDataBase")]
public class ReelIconDataBase : ScriptableObject
{
    [SerializeField] ReelIconData[] m_IconDataArray = new ReelIconData[9];

    public ReelIconData[] IconDataArray => m_IconDataArray;

    public ReelIconData GetIconData(ReelIconID iconID)
    {
        foreach (var data in m_IconDataArray)
        {
            if (data != null && data.IconID == iconID)
                return data;
        }
        return null;
    }

    public ReelIconData GetIconDataByIndex(int index)
    {
        if (index >= 0 && index < m_IconDataArray.Length)
            return m_IconDataArray[index];
        return null;
    }
}
