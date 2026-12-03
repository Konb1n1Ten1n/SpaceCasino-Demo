using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.UI;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.House
{
    /// <summary>
    /// 筐体のディスプレイに映す画面の土台。ゲーム選択メニューと各ゲームの画面が共用する。
    ///
    /// 画面は UI Camera の ScreenSpaceCamera キャンバスに描き、筐体のディスプレイ
    /// （<see cref="HouseMiniGameScreen"/>）の 4 隅をメインカメラで投影した矩形へ毎フレーム
    /// 合わせる（<see cref="FitToScreen"/>）。カメラは寄り切ると画面の真正面で止まるので、
    /// 投影は正確な長方形になり、見た目は面に貼ったのと変わらない。
    ///
    /// ⚠️ <b>World Space Canvas で面に直接貼らないこと。</b> 家の屋内は z = −20000 にあり、
    ///    float の精度が 2mm 刻みになって枠線と文字が波打つ。理由の詳細は
    ///    <see cref="HouseMiniGameScreen"/> の注意書き。
    ///
    /// 使い方: <see cref="Create"/> → <see cref="Content"/> の下に部品を組む → <see cref="Finish"/>。
    /// 中身は基準解像度（1920×1080）で組めばよく、投影への縮小は <see cref="Content"/> の
    /// localScale が受け持つ。ディスプレイ面が無い筐体では全画面へ倒す
    /// （そのとき <see cref="Content"/> はキャンバスそのもの）。
    ///
    /// ⚠️ 画面の部品（ゲーム側のコンポーネント）は、この土台と同じ GameObject に付けてよい。
    ///    土台の <see cref="Dispose"/> が GameObject ごと捨てるので、後始末が 1 か所で済む。
    /// </summary>
    public sealed class HouseMiniGameScreenCanvas : MonoBehaviour
    {
        /// <summary>寄り切って点灯するまでの秒数。ブラウン管の立ち上がり。</summary>
        public const float POWER_ON_SECONDS = 0.15f;

        /// <summary>この画面を描いている言語。開いた時点で 1 度だけ引く。</summary>
        public LocalizationLanguage Language { get; private set; }

        /// <summary>
        /// この画面に使うフォント。ディスプレイ面にドット風フォントが設定されていれば JP / EN だけそれ。
        /// ⚠️ ドット風フォントは日本語と英語にしか当てないこと。DotGothic16 はキリル文字・
        ///    ハングル・簡体字を持たないため、CN / RU / KO で当てると画面じゅうが豆腐になる。
        /// </summary>
        public TMP_FontAsset Font { get; private set; }

        /// <summary>キャンバスのレイヤー。あとから足した部品に <see cref="ApplyLayer"/> で掛ける。</summary>
        public int UiLayer { get; private set; }

        /// <summary>消灯・点灯と操作の受け付けをまとめて切り替える CanvasGroup。</summary>
        public CanvasGroup Group { get; private set; }

        /// <summary>筐体のディスプレイ面。無ければ全画面（<see cref="Content"/> はキャンバス直下）。</summary>
        public HouseMiniGameScreen ScreenSurface => m_ScreenSurface;

        /// <summary>ディスプレイ面へ投影しているか（false なら全画面へ倒している）。</summary>
        public bool HasScreenSurface => m_ScreenSurface != null;

        /// <summary>
        /// 画面の中身を組む親。ディスプレイ面があれば投影に合わせる矩形、無ければキャンバスそのもの。
        /// どちらでも基準解像度（1920×1080）で組んでよい。
        /// </summary>
        public RectTransform Content => m_ScreenRect != null ? m_ScreenRect : (RectTransform)transform;

        private Canvas m_Canvas;
        private HouseMiniGameScreen m_ScreenSurface;

        /// <summary>
        /// 画面の内容を載せる矩形。ディスプレイ面の投影に毎フレーム合わせる。
        /// 中身は基準解像度（1920×1080）で組み、この矩形の localScale で縮める。
        /// </summary>
        private RectTransform m_ScreenRect;

        /// <summary>投影に使うカメラ（メインカメラ）。UI を描く UI Camera とは別物。</summary>
        private Camera m_WorldCamera;

        private RawImage m_Scanlines;
        private Rect m_LastFit;
        private bool m_Finished;
        private static readonly Vector3[] s_Corners = new Vector3[4];

#if UNITY_EDITOR
        /// <summary>ゲーム・カメラ・保存を起動せず、表示専用コピーの土台を作る。</summary>
        public static HouseMiniGameScreenCanvas CreateEditorPreview(Transform parent,
            LocalizationLanguage language, TMP_FontAsset font)
        {
            RectTransform rect = OasGameUiStyle.Rect(parent, "筐体プレビュー");
            OasGameUiStyle.Stretch(rect);
            var view = rect.gameObject.AddComponent<HouseMiniGameScreenCanvas>();
            view.Language = language;
            view.Font = font;
            view.UiLayer = parent.gameObject.layer;
            view.Group = rect.gameObject.AddComponent<CanvasGroup>();
            view.Group.interactable = view.Group.blocksRaycasts = false;
            view.m_Finished = true;
            return view;
        }
#endif

        /// <summary>
        /// 土台を作る。部品はまだ無い。呼び出し側が <see cref="Content"/> の下に組み、
        /// 最後に <see cref="Finish"/> を呼ぶ。
        /// </summary>
        /// <param name="name">GameObject の名前（Hierarchy で見分けるため）。</param>
        /// <param name="screen">映す先のディスプレイ面。null なら全画面へ倒す。</param>
        /// <param name="sortingOrder">前後関係。家の暗転（700）より手前には出さないこと。</param>
        public static HouseMiniGameScreenCanvas Create(string name, HouseMiniGameScreen screen, int sortingOrder)
        {
            UIcanvasCtrl ui = FindFirstObjectByType<UIcanvasCtrl>();

            var go = new GameObject(name, typeof(RectTransform));
            HouseMiniGameScreenCanvas view = go.AddComponent<HouseMiniGameScreenCanvas>();

            view.Language = ui != null ? ui.CurrentLanguage : LocalizationLanguage.JP;
            view.Font = ui != null && ui.FontSettings != null
                ? ui.FontSettings.GetFont(view.Language)
                : null;

            if (screen != null && screen.RetroFont != null
                && (view.Language == LocalizationLanguage.JP
                    || view.Language == LocalizationLanguage.EN))
            {
                view.Font = screen.RetroFont;
            }

            int fallbackLayer = LayerMask.NameToLayer("UI");
            if (fallbackLayer < 0) fallbackLayer = 0;

            // ⚠️ 表示先は常に UI Camera の ScreenSpaceCamera キャンバス。ディスプレイ面があっても
            //    そこへ World Space で貼らない（理由はクラスの注意書き）。面がある場合は、
            //    その投影へ m_ScreenRect を毎フレーム合わせる。
            view.UiLayer = RetroUiFactory.CreateScreenCanvas(
                go, sortingOrder, ui != null ? ui.GameplayCanvas : null, fallbackLayer);
            go.TryGetComponent(out view.m_Canvas);

            // ⚠️ CanvasGroup は全画面へ倒した経路でも付ける。SetInteractable が null を見て
            //    黙って何もしない、という分岐を無くすため。
            view.Group = go.AddComponent<CanvasGroup>();
            view.m_ScreenSurface = screen;

            if (screen != null)
            {
                view.m_WorldCamera = ResolveWorldCamera();
                view.m_ScreenRect = CreateScreenRect(go.transform);
            }

            return view;
        }

        /// <summary>
        /// 部品を組み終えたら呼ぶ。走査線を最前面に重ね、レイヤーを揃え、投影合わせを始め、
        /// 消灯状態から点灯する（ブラウン管の立ち上がり）。
        ///
        /// ⚠️ 走査線は最後に足す（最前面に重ねたいので兄弟の最後に置く）。ここより後に
        ///    <see cref="Content"/> へ足した部品は走査線の上に乗るので、部品は開いたときに
        ///    全部作っておくこと。
        /// ⚠️ 2 度呼んでも走査線は 1 枚しか作らない。
        /// </summary>
        public void Finish()
        {
            if (this == null) return;

            if (!m_Finished)
            {
                m_Finished = true;

                if (m_ScreenSurface != null && m_ScreenRect != null)
                {
                    m_Scanlines = RetroUiFactory.CreateScanlineOverlay(
                        m_ScreenRect, m_ScreenSurface.ScanlineAlpha, m_ScreenSurface.ScanlinePeriod,
                        HouseMiniGameScreen.REFERENCE_HEIGHT);
                }

                if (m_ScreenSurface != null)
                {
                    FitToScreen();
                    FitToScreenAsync().Forget();
                }

                // 点灯。カメラ寄せの最中なら、直後の SetInteractable(false) が消灯し直す
                Group.alpha = 0f;
                Group.DOFade(1f, POWER_ON_SECONDS).SetEase(Ease.OutQuad).SetLink(gameObject);
            }

            ApplyLayer();
            OasGameUiStyle.Apply(Content, Font);
            if (m_Scanlines != null) m_Scanlines.enabled = false;
        }

        /// <summary>
        /// 子の全部にキャンバスのレイヤーを掛ける。
        /// ⚠️ UI Camera のカリングマスクは UI レイヤーだけなので、Default レイヤーのまま
        ///    作った部品は描かれない。部品を足したら必ず掛けること（<see cref="Finish"/> も掛ける）。
        /// </summary>
        public void ApplyLayer()
        {
            if (this == null) return;
            RetroUiFactory.ApplyLayerRecursively(transform, UiLayer);
        }

        /// <summary>
        /// 画面の操作を受け付けるかを切り替える。カメラが寄り切るまでの間 false にされる。
        ///
        /// 寄せているあいだは消灯し、寄り切ったら点灯する（ブラウン管の立ち上がり）。
        /// 寄せの途中は投影が台形で、長方形の画面を合わせても浮いて見えるので、そもそも出さない。
        ///
        /// ⚠️ 全画面へ倒した経路ではホストがこれを呼ばない（寄せが無い）ので、
        ///    <see cref="Finish"/> の点灯がそのまま効く。ここと Finish 以外で alpha を触らないこと。
        /// </summary>
        public void SetInteractable(bool interactable)
        {
            if (this == null || Group == null) return;
            Group.interactable = interactable;
            Group.blocksRaycasts = interactable;

            Group.DOKill();
            if (interactable)
            {
                Group.DOFade(1f, POWER_ON_SECONDS).SetEase(Ease.OutQuad).SetLink(gameObject);
            }
            else
            {
                Group.alpha = 0f;
            }
        }

        /// <summary>画面を捨てる（同じ GameObject に付いた部品ごと）。</summary>
        public void Dispose()
        {
            if (this == null) return;
            Destroy(gameObject);
        }

        /// <summary>
        /// ディスプレイ面の投影に使うカメラ（メインカメラ）を決める。
        /// ⚠️ マウス判定はこのカメラを通らない。判定は UI Camera（<see cref="m_Canvas"/> の
        ///    worldCamera）で、こちらは <see cref="FitToScreen"/> の投影計算にしか使わない。
        /// </summary>
        private static Camera ResolveWorldCamera()
        {
            Home_CameraMoveCtrl home = FindFirstObjectByType<Home_CameraMoveCtrl>();
            if (home != null && home.MainCamera != null) return home.MainCamera;
            return Camera.main;
        }

        /// <summary>
        /// 画面の内容を載せる矩形を作る。中身は基準解像度で組み、投影に合わせて縮める。
        /// </summary>
        private static RectTransform CreateScreenRect(Transform parent)
        {
            var go = new GameObject("ScreenRect", typeof(RectTransform));
            go.transform.SetParent(parent, false);

            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(HouseMiniGameScreen.REFERENCE_WIDTH,
                                         HouseMiniGameScreen.REFERENCE_HEIGHT);
            return rect;
        }

        /// <summary>
        /// ディスプレイ面の 4 隅をメインカメラで投影し、その矩形へ <see cref="m_ScreenRect"/> を合わせる。
        ///
        /// カメラが正面で止まっているときは投影が正確な長方形になるので、4 隅の外接矩形が
        /// そのまま画面になる。寄せの途中（台形）は <see cref="SetInteractable"/> が消灯している。
        ///
        /// ⚠️ 毎フレーム呼ぶが、値が変わらなければ RectTransform に触らないこと。
        ///    触るとキャンバスが毎フレーム組み直しになる。
        /// ⚠️ 画面がカメラの背後にある（z ≤ 0）ときは前回の位置のまま据え置く。
        ///    WorldToScreenPoint は背後の点にも値を返すので、それで合わせると裏返った矩形になる。
        /// </summary>
        private void FitToScreen()
        {
            if (m_ScreenRect == null || m_ScreenSurface == null || m_Canvas == null) return;

            Camera cam = m_WorldCamera;
            if (cam == null)
            {
                cam = ResolveWorldCamera();
                m_WorldCamera = cam;
                if (cam == null) return;
            }

            m_ScreenSurface.GetWorldCorners(s_Corners);

            var root = (RectTransform)transform;
            Camera eventCamera = m_Canvas.renderMode == RenderMode.ScreenSpaceOverlay
                ? null
                : m_Canvas.worldCamera;

            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            float minPixelY = float.MaxValue, maxPixelY = float.MinValue;

            for (int i = 0; i < 4; i++)
            {
                Vector3 screenPoint = cam.WorldToScreenPoint(s_Corners[i]);
                if (screenPoint.z <= 0f) return;

                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                        root, screenPoint, eventCamera, out Vector2 local))
                {
                    return;
                }

                minX = Mathf.Min(minX, local.x);
                maxX = Mathf.Max(maxX, local.x);
                minY = Mathf.Min(minY, local.y);
                maxY = Mathf.Max(maxY, local.y);
                minPixelY = Mathf.Min(minPixelY, screenPoint.y);
                maxPixelY = Mathf.Max(maxPixelY, screenPoint.y);
            }

            float width = maxX - minX;
            float height = maxY - minY;
            if (width < 1f || height < 1f) return;

            var fit = new Rect(minX, minY, width, height);
            if (Mathf.Abs(fit.x - m_LastFit.x) < 0.05f && Mathf.Abs(fit.y - m_LastFit.y) < 0.05f
                && Mathf.Abs(fit.width - m_LastFit.width) < 0.05f
                && Mathf.Abs(fit.height - m_LastFit.height) < 0.05f)
            {
                return;
            }
            m_LastFit = fit;

            m_ScreenRect.anchoredPosition = new Vector2(minX + width * 0.5f, minY + height * 0.5f);
            m_ScreenRect.localScale = new Vector3(
                width / HouseMiniGameScreen.REFERENCE_WIDTH,
                height / HouseMiniGameScreen.REFERENCE_HEIGHT,
                1f);

            // 走査線は「画面ピクセル」で周期を合わせる（縮小後に周期が割れるとうねる）
            RetroUiFactory.FitScanlines(m_Scanlines, maxPixelY - minPixelY, m_ScreenSurface.ScanlinePeriod);
        }

        /// <summary>
        /// 投影合わせを毎フレーム回す。
        /// ⚠️ Update は使わない（規約）。PostLateUpdate は DOTween の寄せと
        ///    <see cref="Home_CameraMoveCtrl"/> の Update の後なので、そのフレームのカメラで合う。
        /// </summary>
        private async UniTaskVoid FitToScreenAsync()
        {
            var token = this.GetCancellationTokenOnDestroy();
            while (true)
            {
                bool canceled = await UniTask.Yield(PlayerLoopTiming.PostLateUpdate, token)
                    .SuppressCancellationThrow();
                if (canceled || this == null) return;
                FitToScreen();
            }
        }
    }
}
