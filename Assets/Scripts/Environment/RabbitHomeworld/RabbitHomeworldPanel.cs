using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.RabbitHomeworld
{
    /// <summary>保存済みのOAS案内/住民会話パネル。実行時は文言と操作だけを差し替える。</summary>
    public sealed class RabbitHomeworldPanel : MonoBehaviour
    {
        public TMP_Text Header;
        public TMP_Text Body;
        public TMP_Text Footer;
        public Button[] Buttons;
        public CompactNpcDialogueLayout DialogueLayout;

        /// <summary>文言と有効状態を設定した後、既存の選択表示へ実行時参照を渡す。</summary>
        public void RefreshChoiceViews()
        {
            DialogueLayout?.Refresh();
            foreach (var button in Buttons)
            {
                if (button == null) continue;
                if (!button.TryGetComponent<SaveSlotRowView>(out var view))
                    view = button.gameObject.AddComponent<SaveSlotRowView>();
                var palette = OasHudTheme.For(button.transform);
                var background = button.targetGraphic as Image;
                if (background == null) button.TryGetComponent(out background);
                view.Setup(button, background, new List<TMP_Text>(button.GetComponentsInChildren<TMP_Text>(true)),
                    palette.Panel, palette.Selected, palette.Detail, palette.Body, palette.SelectedText, palette.Muted);
            }
        }
        public void SetText(string header, string body, string footer, TMP_FontAsset font)
        {
            Header.text = header; Body.text = body; Footer.text = footer;
            foreach (var text in GetComponentsInChildren<TMP_Text>(true)) if (font != null) text.font = font;
        }
    }
}
