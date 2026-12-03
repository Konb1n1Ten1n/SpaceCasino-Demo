using System;
using TextImport;
using UnityEngine;

namespace SpaceCasino.RabbitHomeworld
{
    [Serializable]
    public sealed class RabbitHouseDefinition
    {
        public int Id;
        public TextDataSO Title;
        public TextDataSO[] DiaryPages = new TextDataSO[3];
    }

    public sealed class RabbitHouseContent : ScriptableObject
    {
        public RabbitHouseDefinition[] Houses = new RabbitHouseDefinition[6];
        public RabbitHomeworldText[] Labels = Array.Empty<RabbitHomeworldText>();
        public string Text(string key, LocalizationLanguage language)
        {
            foreach (var label in Labels)
                if (label.Key == key && label.Text != null) return label.Text.GetText(language);
            return string.Empty;
        }
    }
}
