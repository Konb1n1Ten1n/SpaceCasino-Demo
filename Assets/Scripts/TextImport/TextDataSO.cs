using System.Collections.Generic;
using UnityEngine;

namespace TextImport
{
    [CreateAssetMenu(fileName = "TextData", menuName = "Localization/TextDataSO")]
    public class TextDataSO : ScriptableObject
    {
        public string key;
        public List<TranslationData> translations = new List<TranslationData>();

        public string GetText(LocalizationLanguage language)
        {
            foreach (var t in translations)
            {
                if (t.language == language)
                    return t.text;
            }
            return string.Empty;
        }
    }
}
