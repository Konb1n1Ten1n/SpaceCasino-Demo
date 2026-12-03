using System;
using UnityEngine;

/// <summary>
/// 捕獲NPCに付与される「罪状」テキストをまとめた ScriptableObject。
/// 捕獲時に <see cref="GetRandomIndex"/> でインデックスをランダム決定し、
/// そのインデックスを <see cref="NpcRuntimeData.CrimeTextIndex"/> に保存する。
/// 表示時は <see cref="GetText"/> でテキストを取得する。
/// </summary>
[CreateAssetMenu(fileName = "CrimeTextData", menuName = "Mining/CrimeTextDataSO")]
public class CrimeTextDataSO : ScriptableObject
{
    [Serializable]
    public class CrimeEntry
    {
        public string TextJP;
        public string TextEN;
        public string TextCN;
        public string TextRU;
        public string TextKO;

        /// <param name="langIndex">0=JP, 1=EN, 2=CN, 3=RU, 4=KO</param>
        public string GetText(int langIndex)
        {
            switch (langIndex)
            {
                case 1: return string.IsNullOrEmpty(TextEN) ? TextJP : TextEN;
                case 2: return string.IsNullOrEmpty(TextCN) ? TextJP : TextCN;
                case 3: return string.IsNullOrEmpty(TextRU) ? TextJP : TextRU;
                case 4: return string.IsNullOrEmpty(TextKO) ? TextJP : TextKO;
                default: return TextJP;
            }
        }
    }

    [SerializeField]
    private CrimeEntry[] _entries = Array.Empty<CrimeEntry>();

    public int EntryCount => _entries != null ? _entries.Length : 0;

    /// <summary>
    /// 罪状リストからランダムにインデックスを返す。
    /// エントリが空の場合は -1 を返す。
    /// </summary>
    public int GetRandomIndex()
    {
        if (_entries == null || _entries.Length == 0) return -1;
        return UnityEngine.Random.Range(0, _entries.Length);
    }

    /// <summary>
    /// 指定インデックスの罪状テキストを返す。
    /// インデックスが範囲外の場合は空文字列を返す。
    /// </summary>
    /// <param name="index"><see cref="NpcRuntimeData.CrimeTextIndex"/> に保存されたインデックス</param>
    /// <param name="langIndex">0=JP, 1=EN, 2=CN, 3=RU, 4=KO</param>
    public string GetText(int index, int langIndex)
    {
        if (_entries == null || index < 0 || index >= _entries.Length) return string.Empty;
        return _entries[index].GetText(langIndex);
    }
}
