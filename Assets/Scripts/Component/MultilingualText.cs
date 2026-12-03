using TextImport;
using TMPro;
using UnityEngine;

public class MultilingualText : MonoBehaviour
{
    [SerializeField] TMP_Text m_TMP;
    [SerializeField] TextDataSO m_TextData;
    [SerializeField] UIcanvasCtrl m_UIcanvasCtrl;

    [Tooltip("このテキスト専用のフォント設定。未設定なら SetText に渡された全体設定を使う（レトロUI要素の部分適用用）")]
    [SerializeField] FontSettingsSO m_FontSettingsOverride;

#if UNITY_EDITOR
    [ContextMenu("Set UICanvas Component")]
    void InitialsSetText()
    {
        m_UIcanvasCtrl.MultilingualTextList.Add(this);
    }

    [ContextMenu("GetTMP")]
    void GetTMP()
    {
        if (!this.TryGetComponent<TMP_Text>(out m_TMP))
        {
            Debug.LogError("TMP_Text が見つかりませんでした。");
        }
    }
#endif

    public void SetText(LocalizationLanguage lang, FontSettingsSO fontSettings = null)
    {
        if (m_TMP == null || m_TextData == null)
        {
            Debug.LogWarning($"[MultilingualText] 参照未設定のためスキップ: {name}", this);
            return;
        }

        m_TMP.text = m_TextData.GetText(lang);

        // 個別指定があれば全体設定より優先する（レトロUI用フォントの部分適用）
        FontSettingsSO effectiveSettings = m_FontSettingsOverride != null ? m_FontSettingsOverride : fontSettings;
        if (effectiveSettings != null)
        {
            var font = effectiveSettings.GetFont(lang);
            if (font != null)
                m_TMP.font = font;
        }
    }
}
