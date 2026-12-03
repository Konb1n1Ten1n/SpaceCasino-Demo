using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class RendererGroupAlpha : MonoBehaviour
{
    [SerializeField, Range(0f, 1f)]
    private float alpha = 1f;

    [SerializeField, Tooltip("深度を書き込む透明材質を、フェード中だけ深度書き込みなしの個体用材質に切り替える")]
    private bool disableDepthWriteDuringFade;

    [SerializeField]
    private List<string> targetColorProperties = new List<string> { "_BaseColor", "_Color", "_FaceColor" };

    public float Alpha
    {
        get => alpha;
        set { alpha = Mathf.Clamp01(value); ApplyAlpha(); }
    }

    private float inheritedAlpha = 1f;
    private List<RendererGroupAlpha> childGroups = new List<RendererGroupAlpha>();
    public float TotalAlpha => alpha * inheritedAlpha;

    private class MaterialData
    {
        public Renderer renderer;
        public int materialIndex;
        public int propertyId;
        public Color originalColor;
        public Color currentColor;
    }

    private class TMPData
    {
        public TMP_Text textComponent;
        public float originalAlpha;
    }

    private class GraphicData
    {
        public Graphic graphic;
        public Color originalColor;
        public Color currentColor;
    }

    private List<MaterialData> materialDataList = new List<MaterialData>();
    private List<TMPData> tmpDataList = new List<TMPData>();
    private List<GraphicData> graphicDataList = new List<GraphicData>();
    private MaterialPropertyBlock mpb;
    private readonly Dictionary<Renderer, Material[]> originalFadeMaterials = new Dictionary<Renderer, Material[]>();
    private readonly List<Material> temporaryFadeMaterials = new List<Material>();

#if UNITY_EDITOR
    void OnValidate()
    {
        if (Application.isPlaying) ApplyAlpha();
    }
#endif

    void Awake() => Initialize();

    void OnDestroy() => RestoreFadeMaterials();

    public void Initialize()
    {
        RestoreFadeMaterials();
        materialDataList.Clear();
        tmpDataList.Clear();
        graphicDataList.Clear();
        childGroups.Clear();
        mpb = new MaterialPropertyBlock();

        // 親グループを見つけて現在のアルファを継承
        var parent = transform.parent != null ? transform.parent.GetComponentInParent<RendererGroupAlpha>(true) : null;
        inheritedAlpha = parent != null ? parent.TotalAlpha : 1f;

        // 直下の子グループをリスト化（二重管理防止）
        foreach (var group in GetComponentsInChildren<RendererGroupAlpha>(true))
        {
            if (group == this) continue;
            if (group.transform.parent != null && group.transform.parent.GetComponentInParent<RendererGroupAlpha>(true) == this)
                childGroups.Add(group);
        }

        // TextMeshProの取得
        foreach (var tmp in GetComponentsInChildren<TMP_Text>(true))
        {
            if (tmp.GetComponentInParent<RendererGroupAlpha>(true) != this) continue;
            tmpDataList.Add(new TMPData { textComponent = tmp, originalAlpha = tmp.alpha });
        }

        // UI Graphicの取得
        foreach (var g in GetComponentsInChildren<Graphic>(true))
        {
            if (g.GetComponent<TMP_Text>() != null) continue;
            if (g.GetComponentInParent<RendererGroupAlpha>(true) != this) continue;
            graphicDataList.Add(new GraphicData { graphic = g, originalColor = g.color, currentColor = g.color });
        }

        // 通常のRendererの取得
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            // 管理権限のチェック（一番近い親が自分であること）
            if (r.GetComponentInParent<RendererGroupAlpha>(true) != this) continue;

            // ★追加: TMP本体のMeshRendererを除外（TMP_Text側で一括管理するため、二重掛けを防止）
            if (r.GetComponent<TMP_Text>() != null) continue;

            // TMPが生成するSubMeshなどは除外（念のためTMP_SubMeshコンポーネントも弾く）
            if (r.name.Contains("SubMesh") || r.GetComponent<TMPro.TMP_SubMesh>() != null) continue;

            Material[] materials = r.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                Material mat = materials[i];
                if (mat == null) continue;

                foreach (var propName in targetColorProperties)
                {
                    int propId = Shader.PropertyToID(propName);
                    if (mat.HasProperty(propId))
                    {
                        materialDataList.Add(new MaterialData
                        {
                            renderer = r,
                            materialIndex = i,
                            propertyId = propId,
                            originalColor = mat.GetVector(propId), // 生のHDR値を保持
                            currentColor = mat.GetVector(propId)
                        });
                        //break;
                    }
                }
            }
        }
        ApplyAlpha();
    }

    public void SetOverrideColor(Component target, Color newColor, int materialIndex = 0)
    {
        if (target is Renderer r)
        {
            foreach (var d in materialDataList)
                if (d.renderer == r && d.materialIndex == materialIndex) d.currentColor = newColor;
        }
        else if (target is Graphic g)
        {
            foreach (var d in graphicDataList)
                if (d.graphic == g) d.currentColor = newColor;
        }
        ApplyAlpha();
    }

    /// <summary>
    /// 特定の Renderer + propertyName + materialIndex を指定して色をオーバーライドします。
    /// </summary>
    public void SetOverrideColorByProperty(Renderer r, string propertyName, Color newColor, int materialIndex = 0)
    {
        int propId = Shader.PropertyToID(propertyName);
        foreach (var d in materialDataList)
        {
            if (d.renderer == r && d.materialIndex == materialIndex && d.propertyId == propId)
            {
                d.currentColor = newColor;
            }
        }
        ApplyAlpha();
    }

    /// <summary>
    /// 特定の Renderer + propertyName + materialIndex の色をオリジナルに戻します。
    /// </summary>
    public void ResetColorByProperty(Renderer r, string propertyName, int materialIndex = 0)
    {
        int propId = Shader.PropertyToID(propertyName);
        foreach (var d in materialDataList)
        {
            if (d.renderer == r && d.materialIndex == materialIndex && d.propertyId == propId)
            {
                d.currentColor = d.originalColor;
            }
        }
        ApplyAlpha();
    }

    /// <summary>
    /// 管理下の全マテリアルカラーへ色相・彩度・明度のバリエーションを適用します。
    /// 低彩度（白・黒・グレー系）のカラーは色相シフトの影響をほぼ受けないため、
    /// 目・口など無彩色パーツの見た目は維持されます。
    /// </summary>
    /// <param name="hueShift">色相シフト量（-0.5〜0.5、1.0で一周）</param>
    /// <param name="saturationScale">彩度スケール（1.0で変化なし）</param>
    /// <param name="valueScale">明度スケール（1.0で変化なし）</param>
    public void ApplyColorVariation(float hueShift, float saturationScale, float valueScale)
    {
        foreach (var d in materialDataList)
        {
            Color baseColor = d.originalColor;
            float originalAlpha = baseColor.a;

            Color.RGBToHSV(baseColor, out float h, out float s, out float v);
            h = Mathf.Repeat(h + hueShift, 1f);
            s = Mathf.Clamp01(s * saturationScale);

            // 低彩度カラー（白目など）は明度も変化させず元の見た目を保つ
            if (s > 0.05f)
                v = Mathf.Max(0f, v * valueScale);

            Color shifted = Color.HSVToRGB(h, s, v, true);
            shifted.a = originalAlpha;
            d.currentColor = shifted;
        }
        ApplyAlpha();
    }

    public void ResetColor(Component target, int materialIndex = 0)
    {
        if (target is Renderer r)
        {
            foreach (var d in materialDataList)
                if (d.renderer == r && d.materialIndex == materialIndex) d.currentColor = d.originalColor;
        }
        else if (target is Graphic g)
        {
            foreach (var d in graphicDataList)
                if (d.graphic == g) d.currentColor = d.originalColor;
        }
        ApplyAlpha();
    }

    public void SetInheritedAlpha(float parentAlpha)
    {
        inheritedAlpha = parentAlpha;
        ApplyAlpha();
    }

    private void ApplyAlpha()
    {
        float finalAlpha = TotalAlpha;
        UpdateFadeMaterials(finalAlpha < 1f);

        foreach (var d in graphicDataList)
        {
            if (d.graphic == null) continue;
            Color c = d.currentColor;
            c.a *= finalAlpha;
            d.graphic.color = c;
        }

        foreach (var d in tmpDataList)
            if (d.textComponent != null) d.textComponent.alpha = d.originalAlpha * finalAlpha;

        if (mpb == null) return;
        foreach (var d in materialDataList)
        {
            if (d.renderer == null) continue;
            d.renderer.GetPropertyBlock(mpb, d.materialIndex);
            Color c = d.currentColor;
            c.a *= finalAlpha;
            mpb.SetVector(d.propertyId, c);
            d.renderer.SetPropertyBlock(mpb, d.materialIndex);
        }

        foreach (var child in childGroups)
            if (child != null) child.SetInheritedAlpha(finalAlpha);
    }

    private void UpdateFadeMaterials(bool fading)
    {
        if (!disableDepthWriteDuringFade || !fading)
        {
            RestoreFadeMaterials();
            return;
        }
        if (originalFadeMaterials.Count > 0) return;

        foreach (var data in materialDataList)
        {
            var renderer = data.renderer;
            if (renderer == null || originalFadeMaterials.ContainsKey(renderer)) continue;
            var originals = renderer.sharedMaterials;
            var replacements = (Material[])originals.Clone();
            bool changed = false;
            for (int i = 0; i < originals.Length; i++)
            {
                var source = originals[i];
                if (source == null || !source.HasProperty("_Surface") || source.GetFloat("_Surface") != 1f ||
                    !source.HasProperty("_ZWrite") || source.GetFloat("_ZWrite") == 0f) continue;

                // 共有アセットは変更せず、この個体のフェードだけに適用する。
                var instance = new Material(source) { hideFlags = HideFlags.DontSave };
                instance.SetFloat("_ZWrite", 0f);
                if (instance.HasProperty("_ZWriteControl")) instance.SetFloat("_ZWriteControl", 2f);
                instance.SetShaderPassEnabled("DepthOnly", false);
                replacements[i] = instance;
                temporaryFadeMaterials.Add(instance);
                changed = true;
            }
            if (!changed) continue;
            originalFadeMaterials.Add(renderer, originals);
            renderer.sharedMaterials = replacements;
        }
    }

    private void RestoreFadeMaterials()
    {
        foreach (var pair in originalFadeMaterials)
        {
            if (pair.Key == null) continue;
            var current = pair.Key.sharedMaterials;
            for (int i = 0; i < current.Length && i < pair.Value.Length; i++)
            {
                // 別処理が差し替えた材質は巻き戻さない。
                if (temporaryFadeMaterials.Contains(current[i])) current[i] = pair.Value[i];
            }
            pair.Key.sharedMaterials = current;
        }
        originalFadeMaterials.Clear();
        foreach (var material in temporaryFadeMaterials)
        {
            if (Application.isPlaying) Destroy(material);
            else DestroyImmediate(material);
        }
        temporaryFadeMaterials.Clear();
    }
}
