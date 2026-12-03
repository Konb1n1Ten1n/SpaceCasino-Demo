using TextImport;
using UnityEngine;

/// <summary>
/// 緑化ポイントの算出に使うカテゴリ。
/// 係数は GreenPointConfigSO で調整する。
/// 既存アセットの未設定値が Furniture になるよう、Furniture を 0 に固定すること。
/// </summary>
public enum GreenCategory
{
    /// <summary>一般家具・装飾。係数の基準となる</summary>
    Furniture = 0,
    /// <summary>植生。草・生垣・鉢植え・樹木など</summary>
    Vegetation = 1,
    /// <summary>自然物。樹木系の単品や水を伴う造形物</summary>
    Natural = 2,
    /// <summary>建材・地面。柵やデカールなど緑化への寄与が薄いもの</summary>
    Structure = 3
}

/// <summary>
/// 建築オブジェクトを設置できる場所。
///
/// ⚠️ <see cref="Outdoor"/> を 0 に固定すること。このフィールドを持たない古いアセットは
///    0 として読まれるので、既定は「従来どおり屋外だけ」に倒れる。屋内に置けるものは
///    移行時に <see cref="Both"/> を書き込んである（旧 IndoorPlaceable = true の 34 件）。
/// </summary>
public enum BuildPlaceArea
{
    /// <summary>屋外（惑星の地表）だけに置ける</summary>
    Outdoor = 0,

    /// <summary>ドローンステーション（家）の屋内だけに置ける。屋外には置けない</summary>
    Indoor = 1,

    /// <summary>屋外・屋内のどちらにも置ける</summary>
    Both = 2
}

[CreateAssetMenu(fileName = "BuildObjectData", menuName = "Inventory Data/BuildObjectData")]
public class BuildObjectData : ScriptableObject
{
    public int DataIndex;
    public GameObject BuildObjPrefab;
    public Sprite BuildObjIcon;
    public TextDataSO BuildObjNameText;
    public TextDataSO BuildObjDescriptionText;
    [Range(1, 3)] public int Rarity;
    public int Price;

    [Header("設置できる場所")]
    [Tooltip("この建築オブジェクトを置ける場所。\n" +
             "⚠️ 既定値の Outdoor に意味がある。このフィールドを持たない古いアセットは Outdoor として " +
             "読まれ、従来どおり屋外だけに置ける。\n" +
             "Indoor は「家の中専用」。屋外では配置一覧のアイコンが薄くなり、選んでも置けない。")]
    public BuildPlaceArea PlaceArea = BuildPlaceArea.Outdoor;

    [Header("緑化")]
    [Tooltip("緑化ポイントの算出カテゴリ。係数は GreenPointConfigSO で設定する")]
    public GreenCategory GreenPointCategory = GreenCategory.Furniture;
    [Tooltip("緑化ポイントを直接指定する。-1 のときは価格とカテゴリ係数から自動算出する")]
    public int GreenPointOverride = -1;

    [Tooltip("ショップの品揃えの抽選から外す。配布イベントでしか手に入らないものに使う。\n" +
             "⚠️ 外してもマスタDB（BuildObjectInventory）からは絶対に消さないこと。" +
             "設置済みの実体はマスタDBの DataIndex から作り直されるため、消すと" +
             "セーブに残った配置物が復元できず、次回起動で家ごと消える。")]
    public bool ExcludeFromShop = false;

    [Tooltip("ショップ更新時に決定される在庫数の最小値")]
    [Range(1, 99)] public int MinStock = 1;
    [Tooltip("ショップ更新時に決定される在庫数の最大値")]
    [Range(1, 99)] public int MaxStock = 3;
}
