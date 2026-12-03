using System;
using UnityEngine;

namespace TextImport
{
    [Serializable]
    public class TranslationData
    {
        public LocalizationLanguage language;
        [Multiline] public string text;
    }
}
