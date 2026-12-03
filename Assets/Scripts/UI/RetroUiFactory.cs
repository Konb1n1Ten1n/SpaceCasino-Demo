using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>
    /// コードから組み立てるレトロUIの共通部品。
    /// <see cref="SaveSlotSelectCtrl"/> が持っていた作り方をそのまま切り出したもので、
    /// 配色・枠線・ボタンの反転表現をこの 1 箇所に集約する。
    ///
    /// ⚠️ 既存の <see cref="SaveSlotSelectCtrl"/> は書き換えていない。あちらの配色定数は
    ///    このクラスと同じ値だが、片方だけ変えると 2 画面の見た目がずれる。
    ///    色を変えるときは両方を直すこと。
    /// </summary>
    public static class RetroUiFactory
    {
        /// <summary>全画面を覆う暗幕の色。</summary>
        public static readonly Color ScreenDim = new Color(0.025f, 0.035f, 0.055f, 0.72f);

        /// <summary>行・ボタンの通常時の背景。</summary>
        public static readonly Color PanelBg = OasHudTheme.Panel;

        /// <summary>選択・ホバー時の背景（クリーム反転）。</summary>
        public static readonly Color ActiveBg = OasHudTheme.Selected;

        /// <summary>押せない行・ボタンの背景。</summary>
        public static readonly Color DisabledBg = OasHudTheme.Detail;

        /// <summary>通常時の文字色（HUDアウトライン枠色に合わせたアンバー）。</summary>
        public static readonly Color TextNormal = OasHudTheme.Body;

        /// <summary>反転時の文字色。</summary>
        public static readonly Color TextActive = OasHudTheme.SelectedText;

        /// <summary>押せないときの文字色。</summary>
        public static readonly Color TextDisabled = OasHudTheme.Muted;

        /// <summary>中抜き枠の色（HUDアウトライン枠色の標準）。</summary>
        public static readonly Color FrameColor = Color.clear;

        /// <summary>親いっぱいに広げる。</summary>
        public static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        /// <param name="blockRaycast">
        /// true にすると、この Image が後ろのボタンへのクリックを塞ぐ。
        /// ⚠️ 暗幕には必ず true を渡すこと。CanvasGroup.blocksRaycasts は
        /// 「そのグループの中に raycastTarget を持つ Graphic があること」が前提で、
        /// 透過させたままだと確認ダイアログの後ろの UI を押せてしまう。
        /// </param>
        public static Image CreateImage(Transform parent, string name, Color color, bool blockRaycast = false)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Image image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = blockRaycast;
            if (!OasHudTheme.IsCabinet(parent) && (color == OasHudTheme.Panel || color == OasHudTheme.Card || color == OasHudTheme.Detail))
                OasPixelFrameGraphic.Attach(image);
            return image;
        }

        /// <summary>
        /// 中抜きの枠線を重ねる。
        ///
        /// ⚠️ <see cref="Outline"/> は使えない。あれは元のグラフィックのメッシュを複製して
        ///    ずらす効果なので、中身が透明な Image に付けても何も描かれない。
        ///    辺ごとに細い Image を4枚置くのが、コード生成では確実で軽い。
        /// </summary>
        public static void AddFrame(RectTransform target, float thickness = 2f)
        {
            AddFrame(target, thickness, FrameColor);
        }

        /// <summary>色を指定して枠を付ける（アーケード調の太い枠のように、標準色と変えたいとき）。</summary>
        public static void AddFrame(RectTransform target, float thickness, Color color)
        {
            var frameGo = new GameObject("Frame", typeof(RectTransform));
            frameGo.transform.SetParent(target, false);
            Stretch((RectTransform)frameGo.transform);

            CreateFrameEdge(frameGo.transform, "Top", new Vector2(0f, 1f), new Vector2(1f, 1f), thickness, true, color);
            CreateFrameEdge(frameGo.transform, "Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), thickness, true, color);
            CreateFrameEdge(frameGo.transform, "Left", new Vector2(0f, 0f), new Vector2(0f, 1f), thickness, false, color);
            CreateFrameEdge(frameGo.transform, "Right", new Vector2(1f, 0f), new Vector2(1f, 1f), thickness, false, color);
        }

        private static void CreateFrameEdge(
            Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, float thickness,
            bool horizontal, Color color)
        {
            Image edge = CreateImage(parent, name, color);
            RectTransform rect = edge.rectTransform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = horizontal ? new Vector2(0f, thickness) : new Vector2(thickness, 0f);
        }

        /// <summary>文字を作る。フォントは呼び出し側が現在の言語のものを渡す。</summary>
        public static TMP_Text CreateText(
            Transform parent, string name, string content, float size,
            TextAlignmentOptions alignment, TMP_FontAsset font)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);

            TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
            text.text = content;
            text.fontSize = size;
            text.alignment = alignment;
            text.color = OasHudTheme.For(parent).Body;
            text.raycastTarget = false;

            if (font != null) text.font = font;

            return text;
        }

        /// <summary>反転表現つきのボタンを作る。</summary>
        public static Button CreateButton(
            Transform parent, string name, string label, float size,
            TMP_FontAsset font, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);

            Image background = go.AddComponent<Image>();
            background.color = OasHudTheme.For(parent).Panel;
            AddFrame((RectTransform)go.transform);

            TMP_Text text = CreateText(go.transform, "Label", label, size, TextAlignmentOptions.Center, font);
            Stretch(text.rectTransform);

            Button button = go.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = background;
            if (onClick != null) button.onClick.AddListener(onClick);

            AttachRowView(go, button, background, new List<TMP_Text> { text });

            return button;
        }

        /// <summary>
        /// 作ったあとのボタンを別の配色へ塗り替える。
        ///
        /// ⚠️ <see cref="SaveSlotRowView"/> を作り直さず、同じものに新しい配色を入れ直すこと。
        ///    付け直すと、既にフォーカスが載っているボタンの見た目が初期状態へ戻る。
        /// ⚠️ 枠は <see cref="AddFrame"/> が "Frame" の子として 4 枚の Image を置いている。
        ///    ここも塗り替えないと、中身だけ変わって枠だけ元の色で残る。
        /// </summary>
        public static void RestyleButton(
            Button button, Color background, Color active, Color disabled,
            Color textNormal, Color textActive, Color textDisabled, Color frame)
        {
            if (button == null) return;

            if (button.TryGetComponent(out Image image)) image.color = background;

            Transform frameRoot = button.transform.Find("Frame");
            if (frameRoot != null)
            {
                for (int i = 0; i < frameRoot.childCount; i++)
                {
                    if (frameRoot.GetChild(i).TryGetComponent(out Image edge)) edge.color = frame;
                }
            }

            var texts = new List<TMP_Text>(button.GetComponentsInChildren<TMP_Text>(true));
            foreach (TMP_Text text in texts) text.color = textNormal;

            if (button.TryGetComponent(out SaveSlotRowView view))
            {
                view.Setup(button, image, texts,
                           background, active, disabled, textNormal, textActive, textDisabled);
            }
        }

        /// <summary>反転表現（選択・ホバーでクリーム反転）を付ける。</summary>
        public static SaveSlotRowView AttachRowView(
            GameObject target, Selectable selectable, Image background, List<TMP_Text> texts)
        {
            SaveSlotRowView view = target.AddComponent<SaveSlotRowView>();
            var palette = OasHudTheme.For(target.transform);
            view.Setup(
                selectable, background, texts,
                palette.Panel, palette.Selected, palette.Detail,
                palette.Body, palette.SelectedText, palette.Muted);
            OasPixelFrameGraphic.Attach(background);
            return view;
        }

        /// <summary>
        /// 明示ナビゲーションを設定する。
        /// 渡さなかった方向へはフォーカスが移らないので、ダイアログの中に閉じ込められる。
        /// </summary>
        public static void SetNavigation(
            Selectable target, Selectable up, Selectable down, Selectable left, Selectable right)
        {
            if (target == null) return;

            var navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = up,
                selectOnDown = down,
                selectOnLeft = left,
                selectOnRight = right,
            };
            target.navigation = navigation;
        }

        /// <summary>
        /// コード生成の画面を載せるキャンバスを作り、参照キャンバスと同じ描き方に揃える。
        ///
        /// ⚠️ ScreenSpaceOverlay では手前に出ない。このプロジェクトの UI は
        ///    オーバーレイ「カメラ」（URP のカメラスタックの最後）で描かれており、
        ///    実測でそちらが Screen Space - Overlay のキャンバスより後に合成される。
        ///    sortingOrder を 32767 まで上げても手前に出なかった
        ///    （<see cref="SaveSlotSelectCtrl"/> の ApplyCanvasRenderMode に実測の記録がある）。
        ///    参照キャンバスが ScreenSpaceCamera なら、同じカメラ・同じ距離・同じレイヤーに載せる。
        ///
        /// ⚠️ レイヤーも参照キャンバスに合わせること。あのカメラのカリングマスクは UI レイヤー
        ///    だけなので、既定の Default レイヤーのままだと画面ごと消える。
        /// </summary>
        /// <param name="reference">
        /// 前後関係とレイヤーを合わせる相手（ゲーム内の UI キャンバス）。
        /// null・停止中・ScreenSpaceCamera でない場合は素の全画面表示へ落とす。
        /// </param>
        /// <returns>設定したレイヤー番号（呼び出し側が子へ適用するために返す）</returns>
        public static int CreateScreenCanvas(GameObject root, int sortingOrder, Canvas reference, int fallbackLayer)
        {
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.sortingOrder = sortingOrder;

            bool matched = reference != null
                && reference.renderMode == RenderMode.ScreenSpaceCamera
                && reference.worldCamera != null
                && reference.worldCamera.isActiveAndEnabled;

            int uiLayer;
            if (matched)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = reference.worldCamera;
                canvas.planeDistance = reference.planeDistance;
                uiLayer = reference.gameObject.layer;
            }
            else
            {
                // 参照先が見つからない・止まっているときは素の全画面表示にする。
                // 前後関係は保証できないが、何も出ないよりはよい。
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                uiLayer = fallbackLayer;
            }

            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            root.AddComponent<GraphicRaycaster>();
            ApplyLayerRecursively(root.transform, uiLayer);

            return uiLayer;
        }

        /// <summary>
        /// ブラウン管の走査線を最前面に重ねる。<paramref name="alpha"/> が 0 なら何もしない。
        ///
        /// ⚠️ 走査線は「暗い横線」なので raycastTarget を必ず false にすること。
        ///    true のままだと画面全面を覆って、下のボタンが一切押せなくなる。
        /// </summary>
        /// <param name="referenceHeight">
        /// キャンバスの基準解像度の高さ。1 テクセルを 1 ピクセルに乗せる繰り返し数を出すのに使う。
        /// </param>
        public static RawImage CreateScanlineOverlay(Transform parent, float alpha, int period,
                                                     float referenceHeight)
        {
            if (alpha <= 0f || period < 2 || referenceHeight <= 0f) return null;

            var go = new GameObject("Scanlines", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.transform.SetAsLastSibling();
            var rect = (RectTransform)go.transform;
            Stretch(rect);

            RawImage image = go.AddComponent<RawImage>();
            image.texture = GetScanlineTexture(period);
            image.color = new Color(0f, 0f, 0f, alpha);
            image.raycastTarget = false;
            FitScanlines(image, referenceHeight, period);
            return image;
        }

        /// <summary>
        /// 走査線の繰り返し数を、実際に画面へ描かれる高さ（ピクセル）に合わせ直す。
        /// 縮小されたキャンバスで基準解像度のまま繰り返すと、周期が整数ピクセルに乗らず
        /// 縞がうねる（モアレ）。1 本の暗い行が 1 画面ピクセルに乗るよう、描画高さで割る。
        /// </summary>
        public static void FitScanlines(RawImage image, float pixelHeight, int period)
        {
            if (image == null || period < 2 || pixelHeight <= 0f) return;
            image.uvRect = new Rect(0f, 0f, 1f, Mathf.Max(1f, Mathf.Round(pixelHeight / period)));
        }

        /// <summary>
        /// 中央が明るく縁へ向かって消える「蛍光の地明かり」を敷く。ブラウン管の電源が
        /// 入っているときの、管の内側からの光を表す。
        ///
        /// ⚠️ raycastTarget は必ず false。画面全面を覆うので、true だと下のボタンが押せない。
        /// </summary>
        public static RawImage CreateRadialGlow(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Stretch((RectTransform)go.transform);

            RawImage image = go.AddComponent<RawImage>();
            image.texture = GetRadialGlowTexture();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>地明かりのテクスチャ。作り直さないよう控えておく。</summary>
        private static Texture2D s_RadialGlowTexture;

        private static Texture2D GetRadialGlowTexture()
        {
            // ⚠️ DisableDomainReload では static が Play をまたいで残る（走査線と同じ理由で == 判定）
            if (s_RadialGlowTexture != null) return s_RadialGlowTexture;

            const int size = 96;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "RetroRadialGlow",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };

            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // 中心 1 → 縁 0。楕円ではなく円で落とし、角は完全に消す
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - r);
                    a = a * a * (3f - 2f * a); // smoothstep
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply(false, false);

            s_RadialGlowTexture = tex;
            return tex;
        }

        /// <summary>周期ごとの走査線テクスチャ（1×period）。作り直さないよう控えておく。</summary>
        private static readonly Dictionary<int, Texture2D> s_ScanlineTextures = new();

        private static Texture2D GetScanlineTexture(int period)
        {
            // ⚠️ DisableDomainReload では static が Play をまたいで残る。
            //    破棄済み（fake-null）を掴んだままにならないよう Unity の == で判定する。
            if (s_ScanlineTextures.TryGetValue(period, out Texture2D cached) && cached != null) return cached;

            var tex = new Texture2D(1, period, TextureFormat.RGBA32, false)
            {
                name = $"RetroScanlines_{period}",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                hideFlags = HideFlags.HideAndDontSave,
            };
            for (int y = 0; y < period; y++)
                tex.SetPixel(0, y, y == 0 ? Color.white : Color.clear);
            tex.Apply(false, false);

            s_ScanlineTextures[period] = tex;
            return tex;
        }

        /// <summary>
        /// 既存のキャンバスの子として、前後関係だけを分けるキャンバスを作る。
        ///
        /// ⚠️ これは「入れ子キャンバス」専用。入れ子では renderMode も CanvasScaler も無視され、
        ///    sortingOrder は overrideSorting を立てないと効かない。
        ///    親を持たない画面には <see cref="CreateScreenCanvas"/> を使うこと
        ///    （ScreenSpaceOverlay ではこのプロジェクトの UI より手前に出ない）。
        ///
        /// ⚠️ <b>GraphicRaycaster は入れ子側にも必ず要る。</b>「親が持っているから不要」は誤りで、
        ///    付け忘れると中のボタンが描画はされるのに一切押せない。
        ///    Graphic は自分より上の<b>最も近い</b> Canvas に登録され（<c>Graphic.canvas</c>）、
        ///    GraphicRaycaster は<b>自分の Canvas ぶんだけ</b>を走査するため、
        ///    親の Raycaster からは入れ子の中身が見えない。
        ///    2026-08-29 実測: 未装着だと <c>EventSystem.RaycastAll</c> のヒット数 0、
        ///    装着すると 1（二重には拾わない）。
        /// </summary>
        public static Canvas CreateNestedCanvas(GameObject root, int sortingOrder, int uiLayer)
        {
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = sortingOrder;

            // 入れ子は親の矩形を継がないので、自分で親いっぱいに広げる
            if (root.transform is RectTransform rect) Stretch(rect);

            root.AddComponent<GraphicRaycaster>();

            ApplyLayerRecursively(root.transform, uiLayer);
            return canvas;
        }

        /// <summary>自分と子孫のレイヤーをまとめて設定する。</summary>
        public static void ApplyLayerRecursively(Transform target, int layer)
        {
            target.gameObject.layer = layer;
            for (int i = 0; i < target.childCount; i++)
                ApplyLayerRecursively(target.GetChild(i), layer);
        }
    }
}
