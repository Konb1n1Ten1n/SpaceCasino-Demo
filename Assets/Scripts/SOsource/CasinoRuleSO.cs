using TextImport;
using UnityEngine;

[CreateAssetMenu(fileName = "CasinoRuleSO", menuName = "Casino/CasinoRuleSO")]
public class CasinoRuleSO : ScriptableObject
{
    [SerializeField] TextDataSO m_RuleTitleDataSO;
    [SerializeField] TextDataSO m_RuleMainTextDataSO;

    public string GetRuleName(LocalizationLanguage language)
    {
        if (m_RuleTitleDataSO == null) return string.Empty;
        return m_RuleTitleDataSO.GetText(language);
    }

    public string GetMainText(LocalizationLanguage language)
    {
        if (m_RuleMainTextDataSO == null) return string.Empty;
        return m_RuleMainTextDataSO.GetText(language);
    }
}
