using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 常時画面にかけるドローンカメラ映像風フィルター。
/// 自身の子として最前面のオーバーレイCanvasを生成し、
/// フルスクリーンのImageへフィルターマテリアル（UI/URP/SpaceCasino/DroneCameraFilter）を適用する。
/// シーンをまたいで存続するシングルトン（HomeScene / CasinoScene の両方に配置してよい。重複は自壊する）。
/// </summary>
public class DroneCameraFilterCtrl : MonoBehaviour
{
    private const int MaxUiExclusions = 16;
    private static readonly List<UiExclusion> s_UiExclusions = new List<UiExclusion>(MaxUiExclusions);
    private static readonly Vector3[] s_WorldCorners = new Vector3[4];
    private static int s_UiExclusionVersion;

    private sealed class UiExclusion
    {
        public RectTransform Rect;
        public float Radius;
    }

    [Header("フィルター設定")]
    [Tooltip("フィルター描画に使用するマテリアル（UI/URP/SpaceCasino/DroneCameraFilter）")]
    [SerializeField] private Material _filterMaterial;

    [Tooltip("フィルター全体の強度（Imageの頂点アルファとしてシェーダーに渡る）")]
    [SerializeField, Range(0f, 1f)] private float _intensity = 1f;

    [Tooltip("オーバーレイCanvasのソート順（全UIより手前に描画するため大きめの値）")]
    [SerializeField] private int _sortingOrder = 32000;

    private static DroneCameraFilterCtrl _instance;
    public static DroneCameraFilterCtrl Instance => _instance;

    private Image _filterImage;
    private Material _runtimeFilterMaterial;
    private readonly Vector4[] _uiExclusionRects = new Vector4[MaxUiExclusions];
    private readonly float[] _uiExclusionRadii = new float[MaxUiExclusions];
    private int _lastUiExclusionFrame = -1;
    private int _lastUiExclusionVersion = -1;

    // UI表示中の一時抑制からフェード復帰する際の基準強度（Awakeでインスペクタ値をキャプチャ）
    private float _baseIntensity = 1f;
    // 抑制/復帰フェード用のTween（開閉の多重呼び出しに備えて保持し、再入時にKillする）
    private Tween _intensityTween;

    /// <summary>フィルター全体の強度（0で非表示）</summary>
    public float Intensity
    {
        get => _intensity;
        set
        {
            _intensity = Mathf.Clamp01(value);
            ApplyIntensity();
        }
    }

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
        DontDestroyOnLoad(gameObject);

        // 設定画面を閉じたときに戻す基準強度を保存しておく
        _baseIntensity = _intensity;

        CreateFilterCanvas();
    }

    private void OnEnable()
    {
        if (_instance != this) return;
        Canvas.willRenderCanvases += RefreshUiExclusions;
    }

    private void OnDisable()
    {
        Canvas.willRenderCanvases -= RefreshUiExclusions;
    }

    /// <summary>ドローン映像フィルターを重ねないUI矩形を登録する。</summary>
    internal static void RegisterUiExclusion(RectTransform rect, float cornerRadius = 0f)
    {
        if (rect == null) return;
        for (int i = 0; i < s_UiExclusions.Count; i++)
        {
            UiExclusion entry = s_UiExclusions[i];
            if (entry.Rect != rect) continue;
            float radius = Mathf.Max(0f, cornerRadius);
            if (!Mathf.Approximately(entry.Radius, radius))
            {
                entry.Radius = radius;
                s_UiExclusionVersion++;
            }
            return;
        }
        s_UiExclusions.Add(new UiExclusion
        {
            Rect = rect,
            Radius = Mathf.Max(0f, cornerRadius),
        });
        s_UiExclusionVersion++;
    }

    /// <summary>登録済みのUI矩形を除外対象から外す。</summary>
    internal static void UnregisterUiExclusion(RectTransform rect)
    {
        if (rect == null) return;
        bool removed = false;
        for (int i = s_UiExclusions.Count - 1; i >= 0; i--)
            if (s_UiExclusions[i].Rect == null || s_UiExclusions[i].Rect == rect)
            {
                s_UiExclusions.RemoveAt(i);
                removed = true;
            }
        if (removed) s_UiExclusionVersion++;
    }

    /// <summary>
    /// フィルター描画用のオーバーレイCanvasとフルスクリーンImageを生成する。
    /// GraphicRaycasterは追加せず、raycastTargetも無効化して入力を一切遮らない。
    /// </summary>
    private void CreateFilterCanvas()
    {
        if (_filterMaterial == null)
        {
            Debug.LogWarning("[DroneCameraFilterCtrl] フィルターマテリアルが未設定のため、フィルターを生成しません。");
            return;
        }

        var canvasObject = new GameObject("DroneCameraFilterCanvas");
        canvasObject.layer = LayerMask.NameToLayer("UI");
        canvasObject.transform.SetParent(transform, false);

        var canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = _sortingOrder;

        var imageObject = new GameObject("FilterImage");
        imageObject.layer = canvasObject.layer;
        imageObject.transform.SetParent(canvasObject.transform, false);

        _filterImage = imageObject.AddComponent<Image>();
        _runtimeFilterMaterial = new Material(_filterMaterial)
        {
            name = $"{_filterMaterial.name} (Runtime)",
            hideFlags = HideFlags.HideAndDontSave,
        };
        _runtimeFilterMaterial.SetInt("_UiExclusionCount", 0);
        _filterImage.material = _runtimeFilterMaterial;
        _filterImage.raycastTarget = false;

        RectTransform rect = _filterImage.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        ApplyIntensity();
    }

    private void RefreshUiExclusions()
    {
        if (_runtimeFilterMaterial == null ||
            (_lastUiExclusionFrame == Time.frameCount && _lastUiExclusionVersion == s_UiExclusionVersion))
            return;
        _lastUiExclusionFrame = Time.frameCount;
        _lastUiExclusionVersion = s_UiExclusionVersion;

        int count = 0;
        for (int i = s_UiExclusions.Count - 1; i >= 0; i--)
        {
            UiExclusion entry = s_UiExclusions[i];
            if (entry.Rect == null)
            {
                s_UiExclusions.RemoveAt(i);
                s_UiExclusionVersion++;
                continue;
            }
            if (count >= MaxUiExclusions || !IsUiExclusionVisible(entry.Rect) ||
                !TryGetScreenRect(entry.Rect, entry.Radius, out Vector4 screenRect, out float radius))
                continue;
            _uiExclusionRects[count] = screenRect;
            _uiExclusionRadii[count] = radius;
            count++;
        }

        _runtimeFilterMaterial.SetInt("_UiExclusionCount", count);
        if (count <= 0) return;
        _runtimeFilterMaterial.SetVectorArray("_UiExclusionRects", _uiExclusionRects);
        _runtimeFilterMaterial.SetFloatArray("_UiExclusionRadii", _uiExclusionRadii);
    }

    private static bool IsUiExclusionVisible(RectTransform rect)
    {
        if (!rect.gameObject.activeInHierarchy) return false;
        float alpha = 1f;
        for (Transform current = rect; current != null; current = current.parent)
        {
            if (!current.TryGetComponent(out CanvasGroup group)) continue;
            alpha *= group.alpha;
            if (alpha <= 0.001f) return false;
            if (group.ignoreParentGroups) break;
        }
        return true;
    }

    private static bool TryGetScreenRect(RectTransform rect, float cornerRadius,
        out Vector4 screenRect, out float radiusPixels)
    {
        Canvas canvas = null;
        for (Transform current = rect; current != null; current = current.parent)
        {
            if (!current.TryGetComponent(out canvas)) continue;
            break;
        }
        Camera eventCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera
            : null;

        rect.GetWorldCorners(s_WorldCorners);
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 max = new Vector2(float.MinValue, float.MinValue);
        for (int i = 0; i < s_WorldCorners.Length; i++)
        {
            Vector2 point = RectTransformUtility.WorldToScreenPoint(eventCamera, s_WorldCorners[i]);
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        min.x = Mathf.Clamp(min.x, 0f, Screen.width);
        min.y = Mathf.Clamp(min.y, 0f, Screen.height);
        max.x = Mathf.Clamp(max.x, 0f, Screen.width);
        max.y = Mathf.Clamp(max.y, 0f, Screen.height);
        float width = max.x - min.x;
        float height = max.y - min.y;
        if (width <= 1f || height <= 1f)
        {
            screenRect = Vector4.zero;
            radiusPixels = 0f;
            return false;
        }

        float localWidth = Mathf.Max(0.001f, Mathf.Abs(rect.rect.width));
        float localHeight = Mathf.Max(0.001f, Mathf.Abs(rect.rect.height));
        float pixelScale = Mathf.Min(width / localWidth, height / localHeight);
        radiusPixels = Mathf.Clamp(cornerRadius * pixelScale, 0f, Mathf.Min(width, height) * 0.5f);
        screenRect = new Vector4(min.x, min.y, max.x, max.y);
        return true;
    }

    private void ApplyIntensity()
    {
        if (_filterImage == null) return;

        _filterImage.color = new Color(1f, 1f, 1f, _intensity);
        _filterImage.enabled = _intensity > 0f;
    }

    /// <summary>
    /// UI（設定画面など）の表示中にフィルターを一時的に抑制/復帰する。
    /// suppressed=true で強度0へ、false で基準強度（Awakeで保存した値）へ、指定秒でフェードする。
    /// </summary>
    /// <param name="suppressed">true=抑制（0へ） / false=復帰（基準強度へ）</param>
    /// <param name="duration">フェード秒数（0以下で即時）</param>
    public void SetSuppressed(bool suppressed, float duration = 0.15f)
    {
        float target = suppressed ? 0f : _baseIntensity;

        // 開閉を素早く繰り返しても破綻しないよう、進行中のフェードは必ず止めてから張り直す
        _intensityTween?.Kill();
        _intensityTween = null;

        if (duration <= 0f)
        {
            Intensity = target;
            return;
        }

        // Intensity セッターが Clamp01 と ApplyIntensity を行うため、必ずセッター経由でフェードする。
        // 設定中に Time.timeScale が 0 でも動作するよう、非スケール時間で更新する。
        _intensityTween = DOTween.To(() => _intensity, v => Intensity = v, target, duration)
            .SetUpdate(true);
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (Application.isPlaying)
            ApplyIntensity();
    }
#endif

    private void OnDestroy()
    {
        Canvas.willRenderCanvases -= RefreshUiExclusions;
        _intensityTween?.Kill();
        _intensityTween = null;

        if (_runtimeFilterMaterial != null)
        {
            Destroy(_runtimeFilterMaterial);
            _runtimeFilterMaterial = null;
        }

        if (_instance == this)
        {
            _instance = null;
        }
    }
}
