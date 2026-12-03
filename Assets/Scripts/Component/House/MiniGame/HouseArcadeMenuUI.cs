using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using SpaceCasino.UI;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SpaceCasino.House
{
    /// <summary>
    /// 筐体を起動したときにブラウン管へ映るゲーム選択メニュー。コードで組み立てる
    /// （<see cref="GalaxyPioneer.GalaxyPioneerUI"/> と同じ作り）。
    ///
    /// 筐体の搭載ゲーム（<see cref="HouseArcadeCabinet.Games"/>）を一覧に並べ、
    /// 題名・一行の説明・ハイスコアを出す。選ぶと <see cref="HouseMiniGameHost.StartGame"/> へ渡す。
    /// 画面の土台（投影合わせ・走査線・点灯）は <see cref="HouseMiniGameScreenCanvas"/> に任せる。
    ///
    /// ⚠️ 文言は開いた時点の言語で 1 度だけ引く。遊んでいるあいだ ESC は終了に使うので
    ///    設定画面を開けず、言語が変わることはない。
    /// ⚠️ ゲームパッドが有効なときだけ先頭の行を選択状態にする。マウス操作のときに
    ///    最初から 1 行が反転していると、ホバーした行と 2 つ光って見える。
    /// </summary>
    public sealed class HouseArcadeMenuUI : MonoBehaviour
    {
        /// <summary>
        /// 前後関係。家の暗転（700）より手前には出さない。ゲームの画面と同じ値でよい
        /// （同時に出ることはない。ゲームを始めるときにメニューは捨てられる）。
        /// </summary>
        private const int CANVAS_SORTING_ORDER = 690;

        // ---- 上からの段組み（画面上端からの距離。基準解像度 1920×1080）----
        private const float VENDOR_TOP = 64f;
        private const float VENDOR_SIZE = 24f;
        private const float VENDOR_HEIGHT = 36f;
        private const float TITLE_TOP = 104f;
        private const float TITLE_SIZE = 60f;
        private const float TITLE_HEIGHT = 90f;
        private const float RULE_TOP = 214f;
        private const float LIST_TOP = 250f;

        /// <summary>一覧の下端と画面の下端のあいだ（案内文のぶん）。</summary>
        private const float LIST_BOTTOM = 130f;

        // ---- 行 ----
        private const float ROW_WIDTH = 1240f;
        private const float ROW_HEIGHT_MAX = 112f;
        private const float ROW_GAP = 16f;
        private const float ROW_INSET = 36f;

        // ⚠️ <see cref="ClampToBox"/> を掛けた欄は、<b>箱の高さを文字サイズの 1.5 倍以上にすること。</b>
        //    TMP の Truncate は縦にも効くので、行の高さに満たない箱に入れた文字は
        //    はみ出すのではなく丸ごと消える。
        private const float ROW_TITLE_SIZE = 34f;
        private const float ROW_TITLE_HEIGHT = 52f;     // 34 × 1.53
        private const float ROW_TITLE_TOP = 8f;
        private const float ROW_SUMMARY_SIZE = 20f;
        private const float ROW_SUMMARY_HEIGHT = 32f;   // 20 × 1.6
        private const float ROW_SUMMARY_TOP = 60f;
        private const float ROW_SCORE_SIZE = 26f;
        private const float ROW_SCORE_HEIGHT = 40f;     // 26 × 1.54
        private const float ROW_SCORE_WIDTH = 380f;
        private const float ROW_TEXT_GAP = 20f;

        /// <summary>説明の行まで入る行の高さ。これより低い行では説明を出さない。</summary>
        private const float ROW_HEIGHT_WITH_SUMMARY = ROW_SUMMARY_TOP + ROW_SUMMARY_HEIGHT + 8f;

        // ---- 案内文（画面下端からの距離）----
        private const float HINT_BOTTOM = 56f;
        private const float HINT_SIZE = 24f;
        private const float HINT_HEIGHT = 40f;

        private HouseArcadeCabinet m_Cabinet;
        private HouseMiniGameScreenCanvas m_Screen;
        private LocalizationLanguage m_Language;
        private TMP_FontAsset m_Font;

        private readonly List<Button> m_Rows = new();

        /// <summary>ゲームを 1 度でも選んだか。捨てられる前の二度押しを弾く。</summary>
        private bool m_Started;

#if UNITY_EDITOR
        private IReadOnlyList<HouseMiniGameBase> m_PreviewGames;
        /// <summary>筐体の登録情報だけを読み、操作・記録・演出を起動しない。</summary>
        public static HouseArcadeMenuUI CreateEditorPreview(Transform parent,
            HouseArcadeCabinet cabinet, LocalizationLanguage language, TMP_FontAsset font)
        {
            var screen = HouseMiniGameScreenCanvas.CreateEditorPreview(parent, language, font);
            var view = screen.gameObject.AddComponent<HouseArcadeMenuUI>();
            view.m_Cabinet = cabinet;
            view.m_Screen = screen;
            view.m_Language = language;
            view.m_Font = font;
            // 停止中はAwakeによる筐体の結線を行わず、保存済みの搭載部品だけを表示する。
            view.m_PreviewGames = CollectPreviewGames(cabinet);
            view.BuildUi();
            OasGameUiStyle.Apply(screen.Content, font);
            return view;
        }

        static IReadOnlyList<HouseMiniGameBase> CollectPreviewGames(HouseArcadeCabinet cabinet)
        {
            var candidates = new List<HouseMiniGameBase>();
            if (cabinet == null) return candidates;
            var saved = new UnityEditor.SerializedObject(cabinet).FindProperty("m_Games");
            if (saved != null && saved.isArray)
                for (int i = 0; i < saved.arraySize; i++)
                    AddPreviewGame(candidates, saved.GetArrayElementAtIndex(i).objectReferenceValue as HouseMiniGameBase, cabinet);
            if (candidates.Count == 0)
                foreach (HouseMiniGameBase game in cabinet.GetComponentsInChildren<HouseMiniGameBase>(true))
                    AddPreviewGame(candidates, game, cabinet);
            var seen = new HashSet<int>();
            return candidates.FindAll(game => seen.Add(game.GameId));
        }

        static void AddPreviewGame(List<HouseMiniGameBase> candidates, HouseMiniGameBase game, HouseArcadeCabinet cabinet)
        {
            if (game == null || candidates.Contains(game)) return;
            // Cabinetの遅延キャッシュを変更せず、同じ親階層の判定だけを読む。
            for (Transform parent = game.transform; parent != null; parent = parent.parent)
                if (parent.TryGetComponent(out HouseArcadeCabinet owner))
                {
                    if (owner == cabinet) candidates.Add(game);
                    return;
                }
        }
#endif

        /// <summary>
        /// メニューを作る。<see cref="HouseMiniGameHost"/> がカメラとカーソルを押さえたあとに呼ばれる。
        /// </summary>
        public static HouseArcadeMenuUI Create(HouseArcadeCabinet cabinet)
        {
            if (cabinet == null) return null;

            HouseMiniGameScreenCanvas screen = HouseMiniGameScreenCanvas.Create(
                "HouseArcadeMenuUI", cabinet.ScreenSurface, CANVAS_SORTING_ORDER);

            HouseArcadeMenuUI view = screen.gameObject.AddComponent<HouseArcadeMenuUI>();
            view.m_Cabinet = cabinet;
            view.m_Screen = screen;
            view.m_Language = screen.Language;
            view.m_Font = screen.Font;

            try
            {
                view.BuildUi();
                screen.Finish();
                view.ApplyInitialSelectionAsync().Forget();
            }
            catch
            {
                // ⚠️ 組み立てに失敗した土台を残さないこと。呼び出し側（HouseMiniGameHost）は
                //    例外を見て筐体を畳むが、ここで捨てないと UI Camera のキャンバスが
                //    参照の無いまま残り、投影合わせのループも回り続ける。
                screen.Dispose();
                throw;
            }

            return view;
        }

        /// <summary>
        /// 画面の操作を受け付けるかを切り替える。カメラが寄り切るまでの間 false にされる。
        /// 点灯したら先頭の行へフォーカスを戻す（消灯中に EventSystem の選択が外れることがある）。
        /// </summary>
        public void SetInteractable(bool interactable)
        {
            if (this == null) return;
            m_Screen?.SetInteractable(interactable);
            if (interactable) ApplyInitialSelectionAsync().Forget();
        }

        /// <summary>画面を捨てる。</summary>
        public void Dispose()
        {
            if (this == null) return;
            Destroy(gameObject);
        }

        // ------------------------------------------------------------------
        // 組み立て
        // ------------------------------------------------------------------

        private void BuildUi()
        {
            Transform screen = m_Screen.Content;

            // 暗幕（消灯したブラウン管の地）。画面いっぱいを覆い、裏へクリックを抜かさない
            Image dim = RetroUiFactory.CreateImage(screen, "Dim", HouseArcadePalette.ScreenBg, blockRaycast: true);
            RetroUiFactory.Stretch(dim.rectTransform);

            // 地明かり。管の内側から光っているように見せる
            RetroUiFactory.CreateRadialGlow(screen, "Glow", HouseArcadePalette.ScreenGlow);

            // 発行元。ブランド名なので訳さない
            TMP_Text vendor = RetroUiFactory.CreateText(
                screen, "Vendor", HouseMiniGameText.VENDOR, VENDOR_SIZE, TextAlignmentOptions.Center, m_Font);
            vendor.color = HouseArcadePalette.TextDim;
            PlaceTopBox(vendor.rectTransform, VENDOR_TOP, VENDOR_HEIGHT, ROW_WIDTH);
            ClampToBox(vendor);

            TMP_Text title = RetroUiFactory.CreateText(
                screen, "Title", HouseMiniGameText.SelectGame(m_Language), TITLE_SIZE,
                TextAlignmentOptions.Center, m_Font);
            title.color = HouseArcadePalette.ScoreYellow;
            PlaceTopBox(title.rectTransform, TITLE_TOP, TITLE_HEIGHT, ROW_WIDTH);
            ClampToBox(title);

            Image rule = RetroUiFactory.CreateImage(screen, "Rule", Dimmed(HouseArcadePalette.FrameCyan));
            PlaceTopBox(rule.rectTransform, RULE_TOP, 2f, ROW_WIDTH);

            BuildRows(screen);

            TMP_Text hint = RetroUiFactory.CreateText(
                screen, "Hint", HouseMiniGameText.SelectHint(m_Language), HINT_SIZE,
                TextAlignmentOptions.Center, m_Font);
            hint.color = HouseArcadePalette.TextDim;
            PlaceBottomBox(hint.rectTransform, HINT_BOTTOM, HINT_HEIGHT, ROW_WIDTH);
            ClampToBox(hint);
        }

        /// <summary>
        /// ゲームの行を並べる。行の高さは本数に合わせて詰める（説明が入らないほど低くなったら説明を省く）。
        /// ⚠️ 一覧はスクロールしない。7 本を超えると行が 1 行ぶんの高さを割るので、
        ///    そのときは段組みを組み直すこと。
        /// </summary>
        private void BuildRows(Transform screen)
        {
            IReadOnlyList<HouseMiniGameBase> games = null;
#if UNITY_EDITOR
            games = m_PreviewGames;
#endif
            if (games == null) games = m_Cabinet != null ? m_Cabinet.Games : null;
            int count = games != null ? games.Count : 0;

            if (count == 0)
            {
                TMP_Text empty = RetroUiFactory.CreateText(
                    screen, "Empty", HouseMiniGameText.NoGames(m_Language), ROW_TITLE_SIZE,
                    TextAlignmentOptions.Center, m_Font);
                empty.color = HouseArcadePalette.TextDim;
                PlaceTopBox(empty.rectTransform, LIST_TOP + 120f, ROW_TITLE_HEIGHT, ROW_WIDTH);
                ClampToBox(empty);
                return;
            }

            float available = HouseMiniGameScreen.REFERENCE_HEIGHT - LIST_TOP - LIST_BOTTOM;
            float rowHeight = (available - ROW_GAP * (count - 1)) / count;
            rowHeight = Mathf.Clamp(rowHeight, ROW_TITLE_HEIGHT + ROW_TITLE_TOP * 2f, ROW_HEIGHT_MAX);
            bool showSummary = rowHeight >= ROW_HEIGHT_WITH_SUMMARY;

            SaveManager save = Application.isPlaying ? SaveManager.Instance : null;

            for (int i = 0; i < count; i++)
            {
                HouseMiniGameBase game = games[i];
                float top = LIST_TOP + i * (rowHeight + ROW_GAP);
                int best = save != null ? save.GetMiniGameBestScore(game.GameId) : 0;

                m_Rows.Add(CreateRow(screen, game, top, rowHeight, showSummary, best));
            }

            // ↑↓ で行を巡る（端で折り返す）。左右は割り当てない
            for (int i = 0; i < m_Rows.Count; i++)
            {
                Selectable up = m_Rows[(i - 1 + m_Rows.Count) % m_Rows.Count];
                Selectable down = m_Rows[(i + 1) % m_Rows.Count];
                RetroUiFactory.SetNavigation(m_Rows[i], up, down, null, null);
            }
        }

        private Button CreateRow(
            Transform parent, HouseMiniGameBase game, float top, float height, bool showSummary, int best)
        {
            var go = new GameObject($"Game_{game.GameId}", typeof(RectTransform));
            go.transform.SetParent(parent, false);

            Image background = go.AddComponent<Image>();
            background.color = RetroUiFactory.PanelBg;
            var rect = (RectTransform)go.transform;
            PlaceTopBox(rect, top, height, ROW_WIDTH);
            RetroUiFactory.AddFrame(rect);

            float titleWidth = ROW_WIDTH - ROW_INSET * 2f - ROW_SCORE_WIDTH - ROW_TEXT_GAP;
            var texts = new List<TMP_Text>();

            // 題名。説明があれば上段に、無ければ行の中央に置く
            TMP_Text titleText = RetroUiFactory.CreateText(
                go.transform, "Title", game.GetTitle(m_Language), ROW_TITLE_SIZE,
                TextAlignmentOptions.MidlineLeft, m_Font);
            string summary = showSummary ? game.GetSummary(m_Language) : null;
            bool hasSummary = !string.IsNullOrEmpty(summary);
            PlaceInRow(titleText.rectTransform, ROW_INSET, titleWidth, ROW_TITLE_HEIGHT,
                       hasSummary ? ROW_TITLE_TOP : (height - ROW_TITLE_HEIGHT) * 0.5f);
            ClampToBox(titleText);
            texts.Add(titleText);

            TMP_Text summaryText = null;
            if (hasSummary)
            {
                summaryText = RetroUiFactory.CreateText(
                    go.transform, "Summary", summary, ROW_SUMMARY_SIZE,
                    TextAlignmentOptions.MidlineLeft, m_Font);
                PlaceInRow(summaryText.rectTransform, ROW_INSET, titleWidth, ROW_SUMMARY_HEIGHT, ROW_SUMMARY_TOP);
                ClampToBox(summaryText);
                texts.Add(summaryText);
            }

            // ハイスコア。無ければ空欄（0 を出さない）
            TMP_Text scoreText = RetroUiFactory.CreateText(
                go.transform, "Best",
                best > 0 ? $"{HouseMiniGameText.BestScore(m_Language)} {best:N0}" : string.Empty,
                ROW_SCORE_SIZE, TextAlignmentOptions.MidlineRight, m_Font);
            PlaceInRow(scoreText.rectTransform, ROW_WIDTH - ROW_INSET - ROW_SCORE_WIDTH, ROW_SCORE_WIDTH,
                       ROW_SCORE_HEIGHT, (height - ROW_SCORE_HEIGHT) * 0.5f);
            ClampToBox(scoreText);
            texts.Add(scoreText);

            Button button = go.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = background;
            button.onClick.AddListener(() => OnRowClicked(game));

            SaveSlotRowView view = RetroUiFactory.AttachRowView(go, button, background, texts);
            HouseArcadePalette.StyleButton(button);

            // ⚠️ 行の反転（SaveSlotRowView）は文字を全部同じ色に塗る。通常時だけ説明と点を
            //    それぞれの色へ戻す。反転中・押せないときは行の色に従う。
            view.StateChanged += () =>
            {
                if (view == null || button == null) return;
                if (view.IsHighlighted || !button.interactable) return;
                if (summaryText != null) summaryText.color = HouseArcadePalette.TextDim;
                scoreText.color = HouseArcadePalette.ScoreYellow;
            };
            view.Refresh();

            return button;
        }

        private void OnRowClicked(HouseMiniGameBase game)
        {
            if (m_Started) return;
            m_Started = true;

            // ⚠️ ここでメニューは捨てられる。以後この画面のメンバーに触らないこと
            HouseMiniGameHost.StartGame(game);
        }

        // ------------------------------------------------------------------
        // フォーカス
        // ------------------------------------------------------------------

        /// <summary>
        /// ゲームパッドが有効なら先頭の行を選択する。
        /// ⚠️ 開いた直後の 1 フレームは当てない。UniTask の Update は EventSystem の Update より
        ///    先に走るので、同じフレームに当てると選択が飛ぶ（セーブスロット画面で実測）。
        /// </summary>
        private async UniTaskVoid ApplyInitialSelectionAsync()
        {
            bool canceled = await UniTask.Yield(PlayerLoopTiming.Update, this.GetCancellationTokenOnDestroy())
                .SuppressCancellationThrow();
            if (canceled || this == null) return;

            if (m_Rows.Count == 0) return;
            if (EventSystem.current == null) return;

            UIcanvasCtrl ui = FindFirstObjectByType<UIcanvasCtrl>();
            if (ui == null || !ui.IsGamepadActive) return;

            // すでにこの画面の行を選んでいるなら動かさない（↑↓で動かした先を戻さない）
            GameObject current = EventSystem.current.currentSelectedGameObject;
            if (current != null && current.transform.IsChildOf(transform)) return;

            EventSystem.current.SetSelectedGameObject(m_Rows[0].gameObject);
        }

        // ------------------------------------------------------------------
        // 配置の小道具
        // ------------------------------------------------------------------

        private static Color Dimmed(Color c) => new Color(c.r, c.g, c.b, 0.16f);

        /// <summary>画面上端を基準に、中央揃えで置く。</summary>
        private static void PlaceTopBox(RectTransform rect, float top, float height, float width)
        {
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -top);
            rect.sizeDelta = new Vector2(width, height);
        }

        /// <summary>画面下端を基準に、中央揃えで置く。</summary>
        private static void PlaceBottomBox(RectTransform rect, float bottom, float height, float width)
        {
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, bottom);
            rect.sizeDelta = new Vector2(width, height);
        }

        /// <summary>行の左上を基準に置く。</summary>
        private static void PlaceInRow(RectTransform rect, float left, float width, float height, float top)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(left, -top);
            rect.sizeDelta = new Vector2(width, height);
        }

        /// <summary>
        /// 折り返さず、箱からはみ出す分は切り詰める。
        /// ⚠️ 省略記号は使わない（フォントの「…」を引くので豆腐になる言語がある）。
        /// ⚠️ 箱の高さは文字サイズの 1.5 倍以上にすること（縦にも Truncate が効く）。
        /// </summary>
        private static void ClampToBox(TMP_Text text)
        {
            if (text == null) return;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Truncate;
        }
    }
}
