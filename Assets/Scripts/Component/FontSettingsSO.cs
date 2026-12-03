using TMPro;
using TextImport;
using UnityEngine;

[CreateAssetMenu(fileName = "FontSettings", menuName = "Localization/FontSettingsSO")]
public class FontSettingsSO : ScriptableObject
{
    [Header("JP / EN")]
    public TMP_FontAsset fontJpEn;

    [Header("CN")]
    public TMP_FontAsset fontCn;

    [Header("RU")]
    public TMP_FontAsset fontRu;

    [Header("KO")]
    public TMP_FontAsset fontKo;

    public TMP_FontAsset GetFont(LocalizationLanguage language)
    {
        return language switch
        {
            LocalizationLanguage.CN => fontCn,
            LocalizationLanguage.RU => fontRu,
            LocalizationLanguage.KO => fontKo,
            _                       => fontJpEn, // JP / EN
        };
    }
}
