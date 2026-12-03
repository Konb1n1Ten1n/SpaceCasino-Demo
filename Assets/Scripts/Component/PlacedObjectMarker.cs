using UnityEngine;

/// <summary>
/// 配置されたオブジェクトにアタッチするマーカー
/// </summary>
public class PlacedObjectMarker : MonoBehaviour
{
    [SerializeField]
    private string _uniqueId;

    [SerializeField]
    private int _dataIndex = -1;

    public string UniqueId
    {
        get
        {
            if (string.IsNullOrEmpty(_uniqueId))
            {
                _uniqueId = System.Guid.NewGuid().ToString();
            }
            return _uniqueId;
        }
        set => _uniqueId = value;
    }

    public int DataIndex
    {
        get => _dataIndex;
        set => _dataIndex = value;
    }

    private void Awake()
    {
        if (string.IsNullOrEmpty(_uniqueId))
        {
            _uniqueId = System.Guid.NewGuid().ToString();
        }
    }
}
