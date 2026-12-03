using UnityEngine;

[CreateAssetMenu(fileName = "ShopConfig", menuName = "Shop/ShopConfig")]
public class ShopConfigSO : ScriptableObject
{
    [Tooltip("ショップの枠数（ランダム選択される掲載アイテム数）")]
    [Range(1, 20)] public int SlotCount = 6;

    [Tooltip("ショップが更新される時刻リスト（ローカル時間・0〜23 の整数で指定）")]
    public int[] RefreshHours = { 0, 3, 6, 9, 12, 15, 18, 21 };
}
