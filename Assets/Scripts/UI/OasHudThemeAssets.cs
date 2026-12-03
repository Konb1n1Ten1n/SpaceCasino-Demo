using UnityEngine;

/// <summary>モックB HUDだけが参照する言語別フォント設定。</summary>
[CreateAssetMenu(fileName = "OasHudTheme", menuName = "SpaceCasino/UI/OAS HUD Theme")]
public sealed class OasHudThemeAssets : ScriptableObject
{
    [Header("本文")]
    [Tooltip("TextImport/OutputData/FontSettings.asset を参照する")]
    [SerializeField] FontSettingsSO m_BodyFontSettings;

    [Header("見出し・主要数値")]
    [Tooltip("TextImport/OutputData/RetroFontSettings.asset を参照する")]
    [SerializeField] FontSettingsSO m_HeadingFontSettings;

    public FontSettingsSO BodyFontSettings => m_BodyFontSettings;
    public FontSettingsSO HeadingFontSettings => m_HeadingFontSettings;
}
