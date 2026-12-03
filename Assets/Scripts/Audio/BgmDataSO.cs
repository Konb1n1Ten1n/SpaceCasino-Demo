using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// BGMクリップを管理するScriptableObject
/// </summary>
[CreateAssetMenu(fileName = "BgmDataSO", menuName = "Audio/BgmDataSO")]
public class BgmDataSO : ScriptableObject
{
    [SerializeField]
    private List<BgmEntry> _entries = new List<BgmEntry>();

    private Dictionary<BgmType, BgmEntry> _lookup;

    private void OnEnable()
    {
        BuildLookup();
    }

    private void BuildLookup()
    {
        _lookup = new Dictionary<BgmType, BgmEntry>();
        foreach (BgmEntry entry in _entries)
        {
            if (entry.Clip != null && !_lookup.ContainsKey(entry.Type))
            {
                _lookup.Add(entry.Type, entry);
            }
        }
    }

    /// <summary>
    /// 指定したBgmTypeに対応するBgmEntryを返す。見つからない場合はnullを返す。
    /// </summary>
    public BgmEntry GetEntry(BgmType type)
    {
        if (_lookup == null) BuildLookup();
        _lookup.TryGetValue(type, out BgmEntry entry);
        return entry;
    }

    /// <summary>
    /// 指定したBgmTypeに対応するAudioClipを返す。見つからない場合はnullを返す。
    /// </summary>
    public AudioClip GetClip(BgmType type)
    {
        return GetEntry(type)?.Clip;
    }
}

[Serializable]
public class BgmEntry
{
    [SerializeField]
    private BgmType _type;

    [SerializeField]
    private AudioClip _clip;

    [SerializeField]
    [Range(0f, 1f)]
    [Tooltip("このBGM個別の音量スケール（0〜1）")]
    private float _volumeScale = 1f;

    public BgmType Type => _type;
    public AudioClip Clip => _clip;
    public float VolumeScale => _volumeScale;
}
