using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// SEクリップを管理するScriptableObject
/// </summary>
[CreateAssetMenu(fileName = "SeDataSO", menuName = "Audio/SeDataSO")]
public class SeDataSO : ScriptableObject
{
    [SerializeField]
    private List<SeEntry> _entries = new List<SeEntry>();

    private Dictionary<SeType, SeEntry> _lookup;

    private void OnEnable()
    {
        BuildLookup();
    }

    private void BuildLookup()
    {
        _lookup = new Dictionary<SeType, SeEntry>();
        foreach (SeEntry entry in _entries)
        {
            if (entry.Clip != null && !_lookup.ContainsKey(entry.Type))
            {
                _lookup.Add(entry.Type, entry);
            }
        }
    }

    /// <summary>
    /// 指定したSeTypeに対応するSeEntryを返す。見つからない場合はnullを返す。
    /// </summary>
    public SeEntry GetEntry(SeType type)
    {
        if (_lookup == null) BuildLookup();
        _lookup.TryGetValue(type, out SeEntry entry);
        return entry;
    }
}

[Serializable]
public class SeEntry
{
    [SerializeField]
    private SeType _type;

    [SerializeField]
    private AudioClip _clip;

    [SerializeField]
    [Tooltip("同時再生できる上限数")]
    private int _maxSimultaneous = 3;

    [SerializeField]
    //[Range(0f, 1f)]
    [Tooltip("このSE個別の音量スケール（0〜1）")]
    private float _volumeScale = 1f;

    public SeType Type => _type;
    public AudioClip Clip => _clip;
    public int MaxSimultaneous => _maxSimultaneous;
    public float VolumeScale => _volumeScale;
}
