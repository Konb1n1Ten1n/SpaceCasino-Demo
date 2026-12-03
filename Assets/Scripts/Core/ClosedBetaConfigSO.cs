using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// クローズドベータテスト用初期設定
/// 新規セーブ作成時のみ適用される
/// </summary>
[CreateAssetMenu(fileName = "ClosedBetaConfig", menuName = "SpaceCasino/ClosedBetaConfigSO")]
public class ClosedBetaConfigSO : ScriptableObject
{
    // かつてここに ResetOnFirstLaunchPerVersion（同バージョンの初回起動で全スロット削除）があった。
    // セーブをバージョン間で引き継ぐようにしたため撤去してある。
    // 互換不能な変更で旧セーブを捨てる必要が出たときは、
    // SaveSystemConfig.MINIMUM_COMPATIBLE_SAVE_VERSION を上げること。

    [Header("初期チップ額")]
    public int InitialStarChip = 1000;

    [Header("初期インベントリ（建築オブジェクトデータベースから選択）")]
    public List<BuildObjectData> InitialInventoryItems = new List<BuildObjectData>();
}
