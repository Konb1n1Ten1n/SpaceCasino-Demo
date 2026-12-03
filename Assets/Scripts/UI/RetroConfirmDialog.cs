using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>
    /// 「はい / いいえ」だけの確認ダイアログ。画面はコードで組み立てる。
    ///
    /// ⚠️ 呼び出し側でカメラ操作を止め、カーソルを出してから開くこと。
    ///    この画面はカーソルとカメラの状態を触らない（触ると、開く前の状態が
    ///    呼び出し経路ごとに違うため元に戻せなくなる）。
    /// </summary>
    [DisallowMultipleComponent]
    public class RetroConfirmDialog : MonoBehaviour
    {
        /// <summary>タイトルUI(-1)・UI Canvas(0)・スロット選択(500) より手前。家の暗転(700)より奥。</summary>
        const int CANVAS_SORTING_ORDER = 600;

        UniTaskCompletionSource<bool> _completion;
        bool _resolved;

        /// <summary>
        /// 確認ダイアログを開き、押されるまで待つ。
        /// </summary>
        /// <returns>肯定ボタンが押されたら true</returns>
        /// <param name="referenceCanvas">
        /// 前後関係とレイヤーを合わせる相手（ゲーム内の UI キャンバス）。
        /// ⚠️ 必ず渡すこと。null だと ScreenSpaceOverlay へ落ち、このプロジェクトでは
        ///    HUD の後ろに隠れたまま暗幕だけがクリックを吸う状態になりうる。
        /// </param>
        public static async UniTask<bool> ShowAsync(
            string message, string yesLabel, string noLabel,
            TMP_FontAsset font, Canvas referenceCanvas, CancellationToken token)
        {
            var go = new GameObject(nameof(RetroConfirmDialog));
            var dialog = go.AddComponent<RetroConfirmDialog>();

            try
            {
                return await dialog.RunAsync(message, yesLabel, noLabel, font, referenceCanvas, token);
            }
            finally
            {
                if (go != null) Destroy(go);
            }
        }

        Button BuildPresentation(
            string message, string yesLabel, string noLabel, TMP_FontAsset font,
            Canvas referenceCanvas)
        {
            int fallbackLayer = LayerMask.NameToLayer("UI");
            if (fallbackLayer < 0) fallbackLayer = 0;

            int uiLayer = RetroUiFactory.CreateScreenCanvas(
                gameObject, CANVAS_SORTING_ORDER, referenceCanvas, fallbackLayer);

            // ⚠️ 暗幕は必ずクリックを塞ぐこと。塞がないと確認中に背後のUIを押せてしまう。
            Image dim = RetroUiFactory.CreateImage(transform, "Dim", RetroUiFactory.ScreenDim, blockRaycast: true);
            RetroUiFactory.Stretch(dim.rectTransform);

            Image panel = RetroUiFactory.CreateImage(transform, "Panel", RetroUiFactory.PanelBg, blockRaycast: true);
            RectTransform panelRect = panel.rectTransform;
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.anchoredPosition = Vector2.zero;
            panelRect.sizeDelta = new Vector2(760f, 300f);
            RetroUiFactory.AddFrame(panelRect);

            TMP_Text messageText = RetroUiFactory.CreateText(
                panel.transform, "Message", message, 30f, TextAlignmentOptions.Center, font);
            RectTransform messageRect = messageText.rectTransform;
            messageRect.anchorMin = new Vector2(0f, 1f);
            messageRect.anchorMax = new Vector2(1f, 1f);
            messageRect.pivot = new Vector2(0.5f, 1f);
            messageRect.offsetMin = new Vector2(40f, 0f);
            messageRect.offsetMax = new Vector2(-40f, -40f);
            messageRect.sizeDelta = new Vector2(messageRect.sizeDelta.x, 150f);

            Button yes = RetroUiFactory.CreateButton(
                panel.transform, "Yes", yesLabel, 28f, font, () => Resolve(true));
            RectTransform yesRect = (RectTransform)yes.transform;
            yesRect.anchorMin = new Vector2(0.5f, 0f);
            yesRect.anchorMax = new Vector2(0.5f, 0f);
            yesRect.pivot = new Vector2(1f, 0f);
            yesRect.anchoredPosition = new Vector2(-20f, 40f);
            yesRect.sizeDelta = new Vector2(280f, 64f);

            Button no = RetroUiFactory.CreateButton(
                panel.transform, "No", noLabel, 28f, font, () => Resolve(false));
            RectTransform noRect = (RectTransform)no.transform;
            noRect.anchorMin = new Vector2(0.5f, 0f);
            noRect.anchorMax = new Vector2(0.5f, 0f);
            noRect.pivot = new Vector2(0f, 0f);
            noRect.anchoredPosition = new Vector2(20f, 40f);
            noRect.sizeDelta = new Vector2(280f, 64f);

            // ⚠️ フォーカスはこの 2 つの中だけで回すこと。自動ナビゲーションのままだと
            //    暗幕の裏の UI へ抜けてしまう。
            RetroUiFactory.SetNavigation(yes, null, null, null, no);
            RetroUiFactory.SetNavigation(no, null, null, yes, null);

            RetroUiFactory.ApplyLayerRecursively(transform, uiLayer);
            return no;
        }

        async UniTask<bool> RunAsync(string message, string yesLabel, string noLabel, TMP_FontAsset font,
            Canvas referenceCanvas, CancellationToken token)
        {
            _completion = new UniTaskCompletionSource<bool>();
            Button no = BuildPresentation(message, yesLabel, noLabel, font, referenceCanvas);

            try
            {
                // ⚠️ フォーカスは 1 フレーム置いてから当てること。この画面はインタラクト入力
                //    （Enter・ゲームパッドの決定）が押されたフレームに同期的に開かれ、
                //    UniTask の再開は EventSystem.Update より前に走る。同じフレームで
                //    選択を割り当てると、開くのに使った入力がそのまま Submit として
                //    「やめる」に配られ、ダイアログが一瞬で閉じる。
                //    （UniTask の再開が EventSystem.Update より前に走ることは
                //     SaveSlotSelectCtrl.RunAsync のコメントに実測が残っている。
                //     ただしあちらが待っているのは「方向入力が離れること」で、対策の対象は
                //     開いた瞬間に行が光る別問題。こちらは決定入力なので 1 フレーム置けば足りる
                //     — Submit は押下エッジでしか発火しないため。）
                await UniTask.NextFrame(cancellationToken: token);

                if (EventSystem.current != null && no != null)
                    EventSystem.current.SetSelectedGameObject(no.gameObject);

                using (token.Register(() => Resolve(false)))
                {
                    return await _completion.Task;
                }
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

#if UNITY_EDITOR
        public static RetroConfirmDialog CreateEditorPreview(Canvas reference, TMP_FontAsset font)
        {
            var go = new GameObject("OasConfirmPreview");
            go.hideFlags = HideFlags.HideAndDontSave;
            var dialog = go.AddComponent<RetroConfirmDialog>();
            dialog.BuildPresentation("変更を適用しますか？", "適用する", "戻る", font, reference);
            if (go.TryGetComponent(out GraphicRaycaster raycaster)) raycaster.enabled = false;
            foreach (Button button in go.GetComponentsInChildren<Button>(true)) button.onClick.RemoveAllListeners();
            return dialog;
        }
#endif

        void Resolve(bool result)
        {
            if (_resolved) return;
            _resolved = true;
            _completion.TrySetResult(result);
        }
    }
}
