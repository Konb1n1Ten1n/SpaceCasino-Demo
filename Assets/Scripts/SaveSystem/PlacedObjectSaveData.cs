using MessagePack;

/// <summary>
/// 配置オブジェクトのセーブデータ
/// </summary>
[MessagePackObject]
public class PlacedObjectSaveData
{
    [Key(0)]
    public string UniqueId { get; set; }

    [Key(1)]
    public int DataIndex { get; set; }

    [Key(2)]
    public float PosX { get; set; }

    [Key(3)]
    public float PosY { get; set; }

    [Key(4)]
    public float PosZ { get; set; }

    [Key(5)]
    public float RotX { get; set; }

    [Key(6)]
    public float RotY { get; set; }

    [Key(7)]
    public float RotZ { get; set; }

    [Key(8)]
    public float RotW { get; set; }

    /// <summary>
    /// お絵描きキャンバスの描画内容（PNGエンコード済みバイト列）。
    /// 描画キャンバス以外の配置物では null。
    /// </summary>
    [Key(9)]
    public byte[] PaintPng { get; set; }

    public PlacedObjectSaveData()
    {
        UniqueId = System.Guid.NewGuid().ToString();
        DataIndex = -1;
        PosX = PosY = PosZ = 0f;
        RotX = RotY = RotZ = 0f;
        RotW = 1f;
        PaintPng = null;
    }

    public PlacedObjectSaveData(string uniqueId, int dataIndex, UnityEngine.Vector3 position, UnityEngine.Quaternion rotation)
    {
        UniqueId = uniqueId;
        DataIndex = dataIndex;
        PosX = position.x;
        PosY = position.y;
        PosZ = position.z;
        RotX = rotation.x;
        RotY = rotation.y;
        RotZ = rotation.z;
        RotW = rotation.w;
    }

    public UnityEngine.Vector3 GetPosition()
    {
        return new UnityEngine.Vector3(PosX, PosY, PosZ);
    }

    public UnityEngine.Quaternion GetRotation()
    {
        return new UnityEngine.Quaternion(RotX, RotY, RotZ, RotW);
    }
}
