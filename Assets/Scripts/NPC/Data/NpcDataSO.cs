using UnityEngine;

/// <summary>
/// NPCのデータを定義するScriptableObject
/// </summary>
[CreateAssetMenu(fileName = "NpcData", menuName = "NPC/NpcDataSO")]
public class NpcDataSO : ScriptableObject
{
    [Header("識別")]
    [Tooltip("CSV内のNpcIdと一致させる一意なID")]
    public string NpcId;

    [Header("表示名（言語別）")]
    public string NameJP;
    public string NameEN;
    public string NameCN;
    public string NameRU;
    public string NameKO;

    [Header("プレハブ")]
    [Tooltip("シーンにInstantiateするNPCプレハブ")]
    public GameObject NpcPrefab;

    [Header("AI移動設定")]
    [Tooltip("球面上の移動速度（m/s）")]
    public float MoveSpeed = 2.5f;

    [Header("出現条件")]
    public NpcSpawnConditionSO Condition;

    [Header("会話CSV")]
    [Tooltip("このNPCの会話セリフが記載されたCSVファイル（TextAsset）")]
    public TextAsset DialogueCsv;

    [Header("Animatorパラメータ名")]
    [Tooltip("通常歩行パラメータ名")]
    public string AnimParamIsWalk = "isWalk";
    [Tooltip("疲労歩行パラメータ名（素材未完成の間はisWalkと同じにする）")]
    public string AnimParamIsTiredWalk = "isWalk";
    [Tooltip("疲労待機パラメータ名")]
    public string AnimParamIsTired = "isTired";
    [Tooltip("Happyトリガーパラメータ名")]
    public string AnimParamHappy = "Happy";
    [Tooltip("捕獲トリガーパラメータ名")]
    public string AnimParamCapture = "Capture";

    [Header("採掘：NPCアイコン")]
    [Tooltip("採掘UIに表示するNPCのアイコン画像")]
    public Sprite MiningIcon;

    [Header("採掘：罪状テキスト")]
    [Tooltip("捕獲時にランダム選択する罪状テキスト群。全NPCで共通のアセットを指定する。")]
    public CrimeTextDataSO CrimeTextData;

    [Header("採掘：個体値生成範囲（獲得チップ）")]
    [Tooltip("捕獲時にランダム決定する獲得チップの最小値")]
    public int MinChip = 10;
    [Tooltip("捕獲時にランダム決定する獲得チップの最大値")]
    public int MaxChip = 50;

    [Header("採掘：個体値生成範囲（採掘所要時間）")]
    [Tooltip("捕獲時にランダム決定する採掘所要時間の最小値（秒）")]
    public int MinDurationSec = 30;
    [Tooltip("捕獲時にランダム決定する採掘所要時間の最大値（秒）")]
    public int MaxDurationSec = 120;

    [Header("採掘：推定稼働限界の生成範囲")]
    [Tooltip("稼働限界（時間）の最小値")]
    public int MinLifespanHour = 48;
    [Tooltip("稼働限界（時間）の最大値")]
    public int MaxLifespanHour = 120;
    [Tooltip("稼働限界（分）の最小値（0〜59）")]
    [Range(0, 59)] public int MinLifespanMin = 0;
    [Tooltip("稼働限界（分）の最大値（0〜59）")]
    [Range(0, 59)] public int MaxLifespanMin = 59;
    [Tooltip("稼働限界（秒）の最小値（0〜59）")]
    [Range(0, 59)] public int MinLifespanSec = 0;
    [Tooltip("稼働限界（秒）の最大値（0〜59）")]
    [Range(0, 59)] public int MaxLifespanSec = 59;

    [Header("採掘：労働セリフ（言語別）")]
    [Tooltip("採掘詳細UIに表示する嘆きのセリフ（日本語）")]
    [TextArea(2, 4)] public string MiningDialogueJP;
    [TextArea(2, 4)] public string MiningDialogueEN;
    [TextArea(2, 4)] public string MiningDialogueCN;
    [TextArea(2, 4)] public string MiningDialogueRU;
    [TextArea(2, 4)] public string MiningDialogueKO;

    /// <param name="langIndex">0=JP, 1=EN, 2=CN, 3=RU, 4=KO</param>
    public string GetDisplayName(int langIndex)
    {
        switch (langIndex)
        {
            case 1: return string.IsNullOrEmpty(NameEN) ? NameJP : NameEN;
            case 2: return string.IsNullOrEmpty(NameCN) ? NameJP : NameCN;
            case 3: return string.IsNullOrEmpty(NameRU) ? NameJP : NameRU;
            case 4: return string.IsNullOrEmpty(NameKO) ? NameJP : NameKO;
            default: return NameJP;
        }
    }

    /// <summary>
    /// 採掘労働セリフを言語に応じて返す。
    /// </summary>
    /// <param name="langIndex">0=JP, 1=EN, 2=CN, 3=RU, 4=KO</param>
    public string GetMiningDialogue(int langIndex)
    {
        switch (langIndex)
        {
            case 1: return string.IsNullOrEmpty(MiningDialogueEN) ? MiningDialogueJP : MiningDialogueEN;
            case 2: return string.IsNullOrEmpty(MiningDialogueCN) ? MiningDialogueJP : MiningDialogueCN;
            case 3: return string.IsNullOrEmpty(MiningDialogueRU) ? MiningDialogueJP : MiningDialogueRU;
            case 4: return string.IsNullOrEmpty(MiningDialogueKO) ? MiningDialogueJP : MiningDialogueKO;
            default: return MiningDialogueJP;
        }
    }

    /// <summary>
    /// 稼働限界範囲の最小値を合計秒数で返す。
    /// </summary>
    public long GetMinLifespanSec()
    {
        return (long)MinLifespanHour * 3600L + (long)MinLifespanMin * 60L + MinLifespanSec;
    }

    /// <summary>
    /// 稼働限界範囲の最大値を合計秒数で返す。
    /// </summary>
    public long GetMaxLifespanSec()
    {
        return (long)MaxLifespanHour * 3600L + (long)MaxLifespanMin * 60L + MaxLifespanSec;
    }
}
