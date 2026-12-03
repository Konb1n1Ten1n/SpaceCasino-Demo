using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// NPC出現条件を定義するScriptableObject
/// </summary>
[CreateAssetMenu(fileName = "NpcSpawnCondition", menuName = "NPC/NpcSpawnConditionSO")]
public class NpcSpawnConditionSO : ScriptableObject
{
    [Header("ポイント条件")]
    [Tooltip("出現に必要な建築ポイントの合計閾値")]
    public int RequiredPoints = 0;

    [Header("ゲーム進行条件（将来拡張用）")]
    public List<NpcProgressCondition> ProgressConditions = new List<NpcProgressCondition>();

    /// <summary>
    /// 指定したポイントと進行フラグ群でこの条件を満たすか判定する
    /// </summary>
    public bool IsMet(int currentPoints, IReadOnlyDictionary<string, bool> boolFlags, IReadOnlyDictionary<string, int> intFlags)
    {
        if (currentPoints < RequiredPoints) return false;

        foreach (var cond in ProgressConditions)
        {
            if (!cond.IsMet(boolFlags, intFlags)) return false;
        }

        return true;
    }
}

/// <summary>
/// 進行フラグ条件の種別
/// </summary>
public enum NpcConditionType
{
    Bool,
    Int
}

/// <summary>
/// 個別の進行フラグ条件
/// </summary>
[Serializable]
public class NpcProgressCondition
{
    [Tooltip("フラグキー名")]
    public string FlagKey;

    [Tooltip("条件種別")]
    public NpcConditionType ConditionType = NpcConditionType.Bool;

    [Tooltip("Bool条件: 必要な値")]
    public bool RequiredBool = true;

    [Tooltip("Int条件: 必要な最小値")]
    public int RequiredMinInt = 0;

    public bool IsMet(IReadOnlyDictionary<string, bool> boolFlags, IReadOnlyDictionary<string, int> intFlags)
    {
        if (string.IsNullOrEmpty(FlagKey)) return true;

        switch (ConditionType)
        {
            case NpcConditionType.Bool:
                if (boolFlags == null) return false;
                return boolFlags.TryGetValue(FlagKey, out bool bVal) && bVal == RequiredBool;
            case NpcConditionType.Int:
                if (intFlags == null) return false;
                return intFlags.TryGetValue(FlagKey, out int iVal) && iVal >= RequiredMinInt;
            default:
                return true;
        }
    }
}
