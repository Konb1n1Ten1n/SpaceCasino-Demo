using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// お絵描きツールパレットUI。描画モード中のみ表示され、
/// 現在編集中の PaintableCanvas にブラシ設定と操作を反映する。
/// HomeScene の UI Canvas 配下に1つだけ配置する（シングルトン）。
/// </summary>
public class PaintCanvasUI : MonoBehaviour
{
    public static PaintCanvasUI Instance { get; private set; }

    [Header("ルート")]
    [SerializeField] private GameObject m_Root; // パレット全体の表示ルート

    [Header("色パレット")]
    [Tooltip("色ボタン。各ボタンに割り当てる色は m_PaletteColors と同順")]
    [SerializeField] private Button[] m_ColorButtons;
    [SerializeField] private Color[] m_PaletteColors;

    [Header("ブラシ太さ")]
    [SerializeField] private Slider m_SizeSlider; // 1..64 (whole numbers)

    [Header("ツール")]
    [SerializeField] private Toggle m_EraserToggle;
    [SerializeField] private Button m_UndoButton;
    [SerializeField] private Button m_ClearButton;
    [SerializeField] private Button m_ExitButton;

    [Header("選択中カラーの強調")]
    [Tooltip("選択中の色ボタンの拡大率")]
    [SerializeField] private float m_SelectedButtonScale = 1.18f;
    [Tooltip("非選択の色ボタンの不透明度。下げるほど選択中が目立つ")]
    [Range(0.1f, 1f)][SerializeField] private float m_UnselectedButtonAlpha = 0.5f;
    [Tooltip("選択切り替えのアニメーション時間（秒）")]
    [Min(0f)][SerializeField] private float m_SelectionTweenDuration = 0.12f;

    [Header("ブラシカーソル")]
    [Tooltip("カーソルの輪郭色。白系の色を白いキャンバス上で見失わないために描く")]
    [SerializeField] private Color m_BrushCursorOutlineColor = new Color(0.04f, 0.05f, 0.08f, 0.85f);
    [Tooltip("カーソルの輪郭の太さ（画面px）")]
    [Min(0f)][SerializeField] private float m_BrushCursorOutlineWidth = 2f;
    [Tooltip("カーソルの最小表示半径（画面px）。細いブラシでも見えるようにする")]
    [Min(1f)][SerializeField] private float m_BrushCursorMinRadius = 3f;

    private PaintableCanvas m_Current;

    // 選択強調用（各色ボタンの CanvasGroup。無ければ実行時に付ける）
    private CanvasGroup[] m_ColorButtonGroups;
    private int m_SelectedColorIndex = -1;

    // ブラシカーソル（実行時生成）
    private RectTransform m_BrushCursorRoot;
    private RectTransform m_BrushCursorOutlineRect;
    private RectTransform m_BrushCursorFillRect;
    private Image m_BrushCursorOutlineImage;
    private Image m_BrushCursorFillImage;
    private RectTransform m_BrushCursorParentRect;
    private Canvas m_BrushCursorCanvas;
    private Sprite m_CircleSprite;
    private Texture2D m_CircleTexture;
    private bool m_CursorLoopRunning;

    private void Awake()
    {
        Instance = this;

        if (m_ColorButtons != null)
        {
            m_ColorButtonGroups = new CanvasGroup[m_ColorButtons.Length];
            for (int i = 0; i < m_ColorButtons.Length; i++)
            {
                if (m_ColorButtons[i] == null) continue;
                int idx = i;
                m_ColorButtons[i].onClick.AddListener(() => OnColorSelected(idx));

                // 選択強調で不透明度を落とすため、無ければ CanvasGroup を用意する
                if (!m_ColorButtons[i].TryGetComponent(out CanvasGroup group))
                    group = m_ColorButtons[i].gameObject.AddComponent<CanvasGroup>();
                m_ColorButtonGroups[i] = group;
            }
        }
        if (m_SizeSlider != null)
        {
            m_SizeSlider.wholeNumbers = true;
            m_SizeSlider.minValue = 1;
            m_SizeSlider.maxValue = 64;
            m_SizeSlider.onValueChanged.AddListener(OnSizeChanged);
        }
        if (m_EraserToggle != null) m_EraserToggle.onValueChanged.AddListener(OnEraserChanged);
        if (m_UndoButton != null) m_UndoButton.onClick.AddListener(OnUndo);
        if (m_ClearButton != null) m_ClearButton.onClick.AddListener(OnClear);
        if (m_ExitButton != null) m_ExitButton.onClick.AddListener(OnExit);

        if (m_Root != null) m_Root.SetActive(false);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        DestroyBrushCursor();
    }

    // 描画色の見本は共通のボタン色へ置き換えない。
    public bool IsPaletteColor(Transform target)
    {
        if (m_ColorButtons == null) return false;
        foreach (Button button in m_ColorButtons)
            if (button != null && button.transform == target) return true;
        return false;
    }

    public void PreservePaletteColors()
    {
        if (m_ColorButtons == null) return;
        foreach (Button button in m_ColorButtons)
            if (button != null && !button.TryGetComponent(out SpaceCasino.UI.OasPreserveArtwork _))
                button.gameObject.AddComponent<SpaceCasino.UI.OasPreserveArtwork>();
    }

    public void Show(PaintableCanvas canvas)
    {
        m_Current = canvas;
        if (m_Root != null) m_Root.SetActive(true);

        // 初期ブラシ設定を反映
        if (m_Current != null)
        {
            if (m_EraserToggle != null) m_Current.SetEraser(m_EraserToggle.isOn);
            if (m_SizeSlider != null) m_Current.SetBrushRadius((int)m_SizeSlider.value);
            if (m_PaletteColors != null && m_PaletteColors.Length > 0)
            {
                m_Current.SetBrushColor(m_PaletteColors[0]);
                m_SelectedColorIndex = 0;
            }
            else
            {
                m_SelectedColorIndex = -1;
            }
        }

        ApplySelectionVisuals(false);
        StartBrushCursor();
    }

    public void Hide()
    {
        if (m_Root != null) m_Root.SetActive(false);
        m_Current = null;
        SetBrushCursorVisible(false);
    }

    private void OnColorSelected(int index)
    {
        if (m_Current == null || m_PaletteColors == null) return;
        if (index < 0 || index >= m_PaletteColors.Length) return;
        if (m_EraserToggle != null && m_EraserToggle.isOn) m_EraserToggle.isOn = false;
        m_Current.SetBrushColor(m_PaletteColors[index]);
        m_SelectedColorIndex = index;
        ApplySelectionVisuals(true);
    }

    private void OnSizeChanged(float v)
    {
        m_Current?.SetBrushRadius((int)v);
    }

    private void OnEraserChanged(bool on)
    {
        m_Current?.SetEraser(on);
        // 消しゴム中は選択色を使わないので、色ボタンの強調も解除する
        ApplySelectionVisuals(true);
    }

    private void OnUndo() => m_Current?.RequestUndo();
    private void OnClear() => m_Current?.RequestClear();
    private void OnExit() => m_Current?.ExitPaintMode();

    // ------------------------------------------------------------------
    // 選択中カラーの強調
    // ------------------------------------------------------------------

    /// <summary>選択中の色ボタンを拡大し、非選択を減光する。消しゴム中はどれも強調しない。</summary>
    private void ApplySelectionVisuals(bool animate)
    {
        if (m_ColorButtons == null || m_ColorButtonGroups == null) return;

        bool eraser = m_EraserToggle != null && m_EraserToggle.isOn;
        float duration = animate ? m_SelectionTweenDuration : 0f;

        for (int i = 0; i < m_ColorButtons.Length; i++)
        {
            Button button = m_ColorButtons[i];
            if (button == null) continue;

            bool selected = !eraser && i == m_SelectedColorIndex;
            float targetScale = selected ? Mathf.Max(0.1f, m_SelectedButtonScale) : 1f;
            float targetAlpha = selected ? 1f : m_UnselectedButtonAlpha;

            Transform buttonTransform = button.transform;
            buttonTransform.DOKill();
            if (duration > 0f)
                buttonTransform.DOScale(targetScale, duration).SetEase(Ease.OutBack).SetLink(gameObject);
            else
                buttonTransform.localScale = Vector3.one * targetScale;

            CanvasGroup group = m_ColorButtonGroups[i];
            if (group == null) continue;

            group.DOKill();
            if (duration > 0f)
                group.DOFade(targetAlpha, duration).SetLink(gameObject);
            else
                group.alpha = targetAlpha;
        }
    }

    // ------------------------------------------------------------------
    // ブラシカーソル（現在の色と太さをそのまま画面上に見せる）
    // ------------------------------------------------------------------

    private void StartBrushCursor()
    {
        EnsureBrushCursor();
        if (m_BrushCursorRoot == null || m_CursorLoopRunning) return;

        m_CursorLoopRunning = true;
        BrushCursorLoopAsync().Forget();
    }

    private async UniTaskVoid BrushCursorLoopAsync()
    {
        var token = this.GetCancellationTokenOnDestroy();
        try
        {
            while (m_Current != null && !token.IsCancellationRequested)
            {
                UpdateBrushCursor();
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }
        finally
        {
            m_CursorLoopRunning = false;
            SetBrushCursorVisible(false);
        }
    }

    private void UpdateBrushCursor()
    {
        if (m_BrushCursorRoot == null || m_Current == null)
        {
            SetBrushCursorVisible(false);
            return;
        }

        Mouse mouse = Mouse.current;
        // パレット上ではキャンバスに描けないため、カーソルも出さない
        bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        // ESCメニュー・設定・フィードバック表示中は PaintableCanvas 側が描画入力を止めている。
        // カーソルだけ動くと描けるように見えてしまうため、同じゲートを掛ける。
        var ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
        bool blockedByModalUi = ui != null && ui.IsCameraControlBlockedByUi;
        if (mouse == null || overUi || blockedByModalUi)
        {
            SetBrushCursorVisible(false);
            return;
        }

        Vector2 screenPos = mouse.position.ReadValue();
        if (!m_Current.TryGetBrushCursorRadius(screenPos, out Vector2 radiusPx))
        {
            SetBrushCursorVisible(false);
            return;
        }

        Camera uiCamera = m_BrushCursorCanvas != null && m_BrushCursorCanvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? m_BrushCursorCanvas.worldCamera
            : null;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                m_BrushCursorParentRect, screenPos, uiCamera, out Vector2 localPoint))
        {
            SetBrushCursorVisible(false);
            return;
        }

        // スクリーンpx → Canvas単位（CanvasScaler の拡縮を打ち消す）
        float scaleFactor = m_BrushCursorCanvas != null ? Mathf.Max(0.0001f, m_BrushCursorCanvas.scaleFactor) : 1f;
        float radiusX = Mathf.Max(m_BrushCursorMinRadius, radiusPx.x) / scaleFactor;
        float radiusY = Mathf.Max(m_BrushCursorMinRadius, radiusPx.y) / scaleFactor;
        float outline = m_BrushCursorOutlineWidth / scaleFactor;

        m_BrushCursorRoot.anchoredPosition = localPoint;
        m_BrushCursorFillRect.sizeDelta = new Vector2(radiusX * 2f, radiusY * 2f);
        m_BrushCursorOutlineRect.sizeDelta = new Vector2((radiusX + outline) * 2f, (radiusY + outline) * 2f);

        bool eraser = m_EraserToggle != null && m_EraserToggle.isOn;
        Color fill = eraser ? m_Current.BackgroundColor : GetSelectedColor();
        fill.a = 1f;
        m_BrushCursorFillImage.color = fill;
        m_BrushCursorOutlineImage.color = m_BrushCursorOutlineColor;

        SetBrushCursorVisible(true);
    }

    private Color GetSelectedColor()
    {
        if (m_PaletteColors == null || m_PaletteColors.Length == 0) return Color.black;
        int index = Mathf.Clamp(m_SelectedColorIndex, 0, m_PaletteColors.Length - 1);
        return m_PaletteColors[index];
    }

    private void SetBrushCursorVisible(bool visible)
    {
        if (m_BrushCursorRoot == null) return;
        if (m_BrushCursorRoot.gameObject.activeSelf == visible) return;
        m_BrushCursorRoot.gameObject.SetActive(visible);
    }

    private void EnsureBrushCursor()
    {
        if (m_BrushCursorRoot != null) return;

        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas == null)
        {
            Debug.LogWarning("[PaintCanvasUI] 親に Canvas が見つからないため、ブラシカーソルを生成できません。", this);
            return;
        }
        m_BrushCursorCanvas = canvas.rootCanvas != null ? canvas.rootCanvas : canvas;

        // 親はこのコンポーネント自身の RectTransform（パレットのルート）にする。
        // ルート Canvas 直下に生やすとパレットの表示範囲から外れ、パレットを隠す操作から漏れる。
        m_BrushCursorParentRect = transform as RectTransform;
        if (m_BrushCursorParentRect == null)
        {
            Debug.LogWarning("[PaintCanvasUI] RectTransform ではないため、ブラシカーソルを生成できません。", this);
            return;
        }

        m_CircleTexture = CreateCircleTexture();
        m_CircleSprite = Sprite.Create(
            m_CircleTexture,
            new Rect(0f, 0f, m_CircleTexture.width, m_CircleTexture.height),
            new Vector2(0.5f, 0.5f));
        m_CircleSprite.name = "PaintBrushCursorCircle";

        var rootObject = new GameObject("PaintBrushCursor");
        m_BrushCursorRoot = rootObject.AddComponent<RectTransform>();
        m_BrushCursorRoot.SetParent(m_BrushCursorParentRect, false);
        m_BrushCursorRoot.SetAsLastSibling();
        // 変換元の矩形（m_BrushCursorParentRect）のピボットを基準に座標を受け取るため、
        // アンカーを親のピボットに合わせる。ここがずれると親の矩形次第でカーソルがオフセットする。
        m_BrushCursorRoot.anchorMin = m_BrushCursorParentRect.pivot;
        m_BrushCursorRoot.anchorMax = m_BrushCursorParentRect.pivot;
        m_BrushCursorRoot.pivot = new Vector2(0.5f, 0.5f);
        m_BrushCursorRoot.sizeDelta = Vector2.zero;

        m_BrushCursorOutlineImage = CreateCursorImage("Outline", m_BrushCursorRoot, out m_BrushCursorOutlineRect);
        m_BrushCursorFillImage = CreateCursorImage("Fill", m_BrushCursorRoot, out m_BrushCursorFillRect);

        m_BrushCursorRoot.gameObject.SetActive(false);
    }

    private Image CreateCursorImage(string objectName, RectTransform parent, out RectTransform rect)
    {
        var imageObject = new GameObject(objectName);
        rect = imageObject.AddComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;

        Image image = imageObject.AddComponent<Image>();
        image.sprite = m_CircleSprite;
        image.raycastTarget = false; // カーソル自身がクリックを奪わないようにする
        return image;
    }

    /// <summary>カーソル用の円テクスチャを作る。縁は1pxぶん滑らかにしてジャギを抑える。</summary>
    private static Texture2D CreateCircleTexture()
    {
        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "PaintBrushCursorTex",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        var pixels = new Color32[size * size];
        float center = (size - 1) * 0.5f;
        float radius = size * 0.5f - 1f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - center;
                float dy = y - center;
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(radius - distance);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false);
        return texture;
    }

    private void DestroyBrushCursor()
    {
        if (m_BrushCursorRoot != null) Destroy(m_BrushCursorRoot.gameObject);
        if (m_CircleSprite != null) Destroy(m_CircleSprite);
        if (m_CircleTexture != null) Destroy(m_CircleTexture);

        m_BrushCursorRoot = null;
        m_BrushCursorOutlineRect = null;
        m_BrushCursorFillRect = null;
        m_BrushCursorOutlineImage = null;
        m_BrushCursorFillImage = null;
        m_CircleSprite = null;
        m_CircleTexture = null;
    }
}
