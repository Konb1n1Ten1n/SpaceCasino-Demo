using System;
using TextImport;
using UnityEngine;
using SpaceCasino.NPC;

namespace SpaceCasino.RabbitHomeworld
{
    [Serializable]
    public sealed class RabbitHomeworldText
    {
        public string Key;
        public TextDataSO Text;
    }

    [CreateAssetMenu(menuName = "SpaceCasino/うさぎ星人の故郷", fileName = "RabbitHomeworldContent")]
    public sealed class RabbitHomeworldContent : ScriptableObject
    {
        [Tooltip("園芸屋3品、灯り工房3品、配達道具店3品の順。商品IDは配列の添字。")]
        public BuildObjectData[] Products = new BuildObjectData[9];
        public NpcDataSO Rabbit;
        public RabbitHomeworldText[] Texts;

        public BuildObjectData GetProduct(int shopId, int productId) =>
            shopId >= 0 && productId >= 0 && RabbitHomeworldRules.ShopForProduct(productId) == shopId && Products != null &&
            productId < Products.Length ? Products[productId] : null;

        public string GetText(string key, LocalizationLanguage language)
        {
            if (TryGetText(key, language, out var text)) return text;
            Debug.LogError($"[うさぎ星人の故郷] 文言が未登録です: {key}");
            return string.Empty;
        }

        public bool TryGetText(string key, LocalizationLanguage language, out string text)
        {
            if (Texts != null)
                foreach (var entry in Texts)
                    if (entry != null && entry.Key == key && entry.Text != null)
                    {
                        text = entry.Text.GetText(language);
                        return true;
                    }
            text = string.Empty;
            return false;
        }
    }
}
