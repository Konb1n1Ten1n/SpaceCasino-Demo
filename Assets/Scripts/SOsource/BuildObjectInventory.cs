using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "BuildObjectInventory", menuName = "Inventory Data/BuildObjectInventory")]
public class BuildObjectInventory : ScriptableObject
{
    public const int DEFAULT_INVENTORY_SIZE = 40;

    public List<BuildObjectData> BuildObjList = new List<BuildObjectData>();

    [NonSerialized]
    private Dictionary<int, BuildObjectData> m_IndexLookup;

    /// <summary>
    /// DataIndex から BuildObjectData を高速検索する（遅延初期化）
    /// </summary>
    public BuildObjectData FindByDataIndex(int dataIndex)
    {
        if (m_IndexLookup == null)
            BuildLookup();
        return m_IndexLookup.TryGetValue(dataIndex, out var result) ? result : null;
    }

    /// <summary>
    /// 検索用Dictionaryを構築する
    /// </summary>
    public void BuildLookup()
    {
        m_IndexLookup = new Dictionary<int, BuildObjectData>();
        foreach (var data in BuildObjList)
        {
            if (data != null && !m_IndexLookup.ContainsKey(data.DataIndex))
                m_IndexLookup.Add(data.DataIndex, data);
        }
    }

    /// <summary>
    /// Dictionaryキャッシュを無効化する（リスト変更後に呼ぶ）
    /// </summary>
    public void InvalidateLookup()
    {
        m_IndexLookup = null;
    }

    /// <summary>
    /// 現在の非nullアイテム数（占有スロット数）
    /// </summary>
    public int OccupiedCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < BuildObjList.Count; i++)
            {
                if (BuildObjList[i] != null)
                    count++;
            }
            return count;
        }
    }

    /// <summary>
    /// 上限（DEFAULT_INVENTORY_SIZE）までの空きスロット数
    /// </summary>
    public int FreeSlotCount => Mathf.Max(0, DEFAULT_INVENTORY_SIZE - OccupiedCount);

    /// <summary>
    /// 上限に達しておらず、まだアイテムを追加できるか
    /// </summary>
    public bool HasFreeSpace => OccupiedCount < DEFAULT_INVENTORY_SIZE;

    /// <summary>
    /// 上限を尊重して建築オブジェクトを追加する。
    /// 既存のnullスロットを優先して埋め、無ければ末尾に追加する。
    /// 上限（DEFAULT_INVENTORY_SIZE）に達している場合は何もせず false を返す。
    /// </summary>
    public bool TryAdd(BuildObjectData data)
    {
        if (data == null)
            return false;
        if (!HasFreeSpace)
            return false;

        for (int i = 0; i < BuildObjList.Count; i++)
        {
            if (BuildObjList[i] == null)
            {
                BuildObjList[i] = data;
                InvalidateLookup();
                return true;
            }
        }

        BuildObjList.Add(data);
        InvalidateLookup();
        return true;
    }
}
