using UnityEngine;

/// <summary>
/// 採掘システムのグローバル設定を保持する ScriptableObject。
/// 旧 Phase1_MiningSite を置き換えたもの。
/// 速度アップなどのプレイヤー購入済みアップグレードはここで管理し、
/// （自動採掘は購入制を廃止して常時有効になった）
/// NPC個体ごとの採掘状態は <see cref="SpaceCasino.NPC.NpcRuntimeData"/> で管理する。
/// </summary>
[CreateAssetMenu(fileName = "MiningSite", menuName = "MiningSite/MiningSiteSO")]
public class MiningSiteSO : ScriptableObject
{
    public const int DEFAULT_SPEED_LEVEL = 0;

    /// <summary>
    /// 旧「自動採掘」の購入価格。購入制を廃止したため、
    /// 購入済みだったセーブへ一度だけ返す返金額としてのみ使う（SaveManager.LoadCoreAsync）。
    /// </summary>
    public const int LEGACY_AUTOMATIC_MINING_PRICE = 50000;

    [SerializeField]
    [Range(0, 3)]
    private int _speedLevel = DEFAULT_SPEED_LEVEL;

    public int SpeedMaxLevel = 3;
    public float SpeedMultiplier = 0.8f;
    public int SpeedUpPrice = 12000;

    /// <summary>
    /// 自動採掘。購入制を廃止したので常に有効で、切り替える手段は持たない。
    /// 旧セーブの「購入済み」フラグは <see cref="MiningSettingsData.Automatic"/> にだけ残っており、
    /// 一度きりの返金判定にのみ使う（SaveManager.LoadCoreAsync）。
    /// </summary>
    public bool AutomaticMining => true;

    public int SpeedLevel
    {
        get => _speedLevel;
        set
        {
            if (_speedLevel != value)
            {
                _speedLevel = Mathf.Clamp(value, 0, SpeedMaxLevel);
                MarkDirty();
            }
        }
    }

    /// <summary>
    /// SpeedLevel に応じた採掘時間の乗数を返す。
    /// SpeedLevel=0 なら 1.0、1上がるごとに SpeedMultiplier を乗算する。
    /// </summary>
    public float GetDurationMultiplier()
    {
        float multiplier = 1f;
        for (int i = 0; i < _speedLevel; i++)
            multiplier *= SpeedMultiplier;
        return multiplier;
    }

    private void MarkDirty()
    {
        if (Application.isPlaying && SaveManager.Instance != null)
        {
            SaveManager.Instance.MarkDirty();
        }
    }
}
