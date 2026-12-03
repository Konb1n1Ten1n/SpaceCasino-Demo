using System.Collections.Generic;
using UnityEngine;

public static class BuildPlacementHologramController
{
    public const string RuntimeTemplateResourcePath = "BuildPlacementHologram/BuildPlacementHologramRuntime";

    public static readonly int ModeId = Shader.PropertyToID("_BuildHologramMode");
    public static readonly int InvalidId = Shader.PropertyToID("_BuildHologramInvalid");
    public static readonly int RevealId = Shader.PropertyToID("_BuildHologramReveal");
    public static readonly int RevealMinYId = Shader.PropertyToID("_BuildHologramRevealMinY");
    public static readonly int RevealMaxYId = Shader.PropertyToID("_BuildHologramRevealMaxY");
    public static readonly int ColorId = Shader.PropertyToID("_BuildHologramColor");
    public static readonly int InvalidColorId = Shader.PropertyToID("_BuildHologramInvalidColor");
    public static readonly int AlphaId = Shader.PropertyToID("_BuildHologramAlpha");
    public static readonly int NoiseScaleId = Shader.PropertyToID("_BuildHologramNoiseScale");
    public static readonly int NoiseSpeedId = Shader.PropertyToID("_BuildHologramNoiseSpeed");
    public static readonly int GlitchStrengthId = Shader.PropertyToID("_BuildHologramGlitchStrength");
    public static readonly int ScanLineDensityId = Shader.PropertyToID("_BuildHologramScanLineDensity");
    public static readonly int ScanLineIntensityId = Shader.PropertyToID("_BuildHologramScanLineIntensity");
    public static readonly int ScanLineOpacityId = Shader.PropertyToID("_BuildHologramScanLineOpacity");
    public static readonly int ScanLineSharpnessId = Shader.PropertyToID("_BuildHologramScanLineSharpness");
    public static readonly int SurfaceBlendId = Shader.PropertyToID("_BuildHologramSurfaceBlend");
    public static readonly int BlockNoiseAmountId = Shader.PropertyToID("_BuildHologramBlockNoiseAmount");
    public static readonly int PreviewTimeId = Shader.PropertyToID("_BuildHologramPreviewTime");

    private const string RuntimeFallbackShaderName = "SpaceCasino/RelaxBenchUnlit";
    private const string BaseMapName = "_BaseMap";
    private const string MainTexName = "_MainTex";
    private const string BaseColorName = "_BaseColor";
    private const string MainColorName = "_Color";
    private const string TintColorName = "_TintColor";
    private const string VegetationVatKeyword = "_VEGETATION_VAT";

    private static readonly int BaseColorId = Shader.PropertyToID(BaseColorName);
    private static readonly int MainColorId = Shader.PropertyToID(MainColorName);
    private static readonly int PulseMinId = Shader.PropertyToID("_PulseMin");
    private static readonly int PulseMaxId = Shader.PropertyToID("_PulseMax");
    private static readonly int PulseSpeedId = Shader.PropertyToID("_PulseSpeed");
    private static readonly int FresnelIntensityId = Shader.PropertyToID("_FresnelIntensity");
    private static readonly int VegetationVatEnabledId = Shader.PropertyToID("_VegetationVatEnabled");
    private static readonly int VegetationVatTextureId = Shader.PropertyToID("_VegetationVatTex");
    private static readonly int VegetationVatDurationId = Shader.PropertyToID("_VegetationVatDuration");
    private static readonly int VegetationVatFrameCountId = Shader.PropertyToID("_VegetationVatFrameCount");
    private static readonly int VegetationVatMaxDisplacementId = Shader.PropertyToID("_VegetationVatMaxDisplacement");
    private static readonly Dictionary<int, TargetState> TargetStates = new Dictionary<int, TargetState>();

    private static MaterialPropertyBlock s_Block;
    private static Material s_RuntimeTemplateMaterial;
    private static Shader s_RuntimeFallbackShader;

    public static void SetState(GameObject target, bool active, bool invalid)
    {
        if (target == null) return;

        if (!active)
        {
            RestoreTargetState(target);
            return;
        }

        TargetState state = EnsureTargetState(target);
        if (state == null) return;

        float modeValue = active ? 1f : 0f;
        float invalidValue = active && invalid ? 1f : 0f;

        for (int i = 0; i < state.Renderers.Count; i++)
        {
            RendererState rendererState = state.Renderers[i];
            Renderer renderer = rendererState.Renderer;
            if (renderer == null) continue;

            ApplyMaterialState(rendererState.HologramMaterials, modeValue, invalidValue);
            ApplyPropertyBlock(renderer, modeValue, invalidValue);
        }
    }

    public static void Clear(GameObject target)
    {
        if (target == null) return;
        RestoreTargetState(target);
    }

    /// <summary>
    /// 設置直後の「下からの実体化」進捗を設定する。事前に <see cref="SetState"/> でホログラム化しておくこと。
    /// reveal01 が 0→1 で、各レンダラーのローカルY下端から上端へ実体化ラインが上がる。
    /// reveal01 に負値を渡すとリビールを無効化（従来のプレビュー表示に戻す）。
    /// </summary>
    public static void SetReveal(GameObject target, float reveal01)
    {
        if (target == null) return;
        if (!TargetStates.TryGetValue(target.GetInstanceID(), out TargetState state)) return;

        for (int i = 0; i < state.Renderers.Count; i++)
        {
            RendererState rendererState = state.Renderers[i];
            if (rendererState.Renderer == null) continue;

            float minY = 0f;
            float maxY = 1f;
            if (TryGetLocalYBounds(rendererState.Renderer, out float boundsMin, out float boundsMax))
            {
                minY = boundsMin;
                maxY = boundsMax;
            }

            Material[] materials = rendererState.HologramMaterials;
            if (materials == null) continue;
            for (int m = 0; m < materials.Length; m++)
            {
                Material material = materials[m];
                if (material == null) continue;
                SetFloatIfPresent(material, RevealId, reveal01);
                SetFloatIfPresent(material, RevealMinYId, minY);
                SetFloatIfPresent(material, RevealMaxYId, maxY);
            }
        }
    }

    /// <summary>レンダラーのメッシュのローカルY範囲（頂点空間）を返す。シェーダーの positionOS.y と同じ空間。</summary>
    private static bool TryGetLocalYBounds(Renderer renderer, out float minY, out float maxY)
    {
        minY = 0f;
        maxY = 1f;
        if (renderer is MeshRenderer && renderer.TryGetComponent<MeshFilter>(out MeshFilter filter)
            && filter.sharedMesh != null)
        {
            Bounds b = filter.sharedMesh.bounds;
            minY = b.min.y;
            maxY = b.max.y;
            return true;
        }
        if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
        {
            Bounds b = skinned.sharedMesh.bounds;
            minY = b.min.y;
            maxY = b.max.y;
            return true;
        }
        return false;
    }

    private static TargetState EnsureTargetState(GameObject target)
    {
        int targetId = target.GetInstanceID();
        if (TargetStates.TryGetValue(targetId, out TargetState existingState))
        {
            return existingState;
        }

        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
        TargetState state = new TargetState(target);

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (!CanReplaceRendererMaterials(renderer)) continue;

            Material[] originalMaterials = renderer.sharedMaterials;
            if (originalMaterials == null || originalMaterials.Length == 0) continue;

            Material[] hologramMaterials = new Material[originalMaterials.Length];
            for (int slot = 0; slot < originalMaterials.Length; slot++)
            {
                hologramMaterials[slot] = CreateHologramMaterial(originalMaterials[slot]);
            }

            renderer.sharedMaterials = hologramMaterials;
            state.Renderers.Add(new RendererState(renderer, originalMaterials, hologramMaterials));
        }

        if (state.Renderers.Count == 0)
        {
            return null;
        }

        TargetStates[targetId] = state;
        return state;
    }

    private static Material CreateHologramMaterial(Material source)
    {
        Material material;
        if (SupportsHologram(source))
        {
            material = new Material(source);
        }
        else
        {
            Material template = RuntimeTemplateMaterial;
            if (template != null)
            {
                material = new Material(template);
            }
            else
            {
                Shader shader = RuntimeFallbackShader;
                if (shader != null)
                {
                    material = new Material(shader);
                }
                else if (source != null)
                {
                    material = new Material(source);
                }
                else
                {
                    Shader spriteShader = Shader.Find("Sprites/Default");
                    material = new Material(spriteShader);
                }
            }

            CopyVisibleMaterialValues(source, material);
        }

        CopyVegetationVatValues(source, material);

        material.name = source != null ? $"{source.name}_BuildPlacementPreview" : "BuildPlacementPreview";
        material.hideFlags = HideFlags.HideAndDontSave;
        SetFloatIfPresent(material, ModeId, 1f);
        SetFloatIfPresent(material, InvalidId, 0f);
        SetFloatIfPresent(material, PreviewTimeId, -1f);
        SetFloatIfPresent(material, RevealId, -1f); // 既定はリビール無効（プレビュー表示）
        DisableTemplateDecorativeGlow(material);
        return material;
    }

    private static void ApplyMaterialState(Material[] materials, float modeValue, float invalidValue)
    {
        if (materials == null) return;

        for (int i = 0; i < materials.Length; i++)
        {
            Material material = materials[i];
            if (material == null) continue;

            SetFloatIfPresent(material, ModeId, modeValue);
            SetFloatIfPresent(material, InvalidId, invalidValue);
        }
    }

    /// <summary>
    /// 既に破棄された GameObject の後始末に使う。target が Unity 的 null になっても、
    /// 生成したホログラム材質（HideAndDontSave）と辞書エントリを instanceID で回収する。
    /// </summary>
    public static void ClearByInstanceId(int instanceId)
    {
        RestoreTargetState(instanceId);
    }

    private static void RestoreTargetState(GameObject target)
    {
        if (target == null) return;
        RestoreTargetState(target.GetInstanceID());
    }

    private static void RestoreTargetState(int targetId)
    {
        if (!TargetStates.TryGetValue(targetId, out TargetState state))
        {
            return;
        }

        for (int i = 0; i < state.Renderers.Count; i++)
        {
            RendererState rendererState = state.Renderers[i];
            Renderer renderer = rendererState.Renderer;
            if (renderer != null)
            {
                renderer.sharedMaterials = rendererState.OriginalMaterials;
                ApplyPropertyBlock(renderer, 0f, 0f);
            }

            DestroyGeneratedMaterials(rendererState.HologramMaterials);
        }

        TargetStates.Remove(targetId);
    }

    private static void DestroyGeneratedMaterials(Material[] materials)
    {
        if (materials == null) return;

        for (int i = 0; i < materials.Length; i++)
        {
            Material material = materials[i];
            if (material == null) continue;

            if (Application.isPlaying)
            {
                Object.Destroy(material);
            }
            else
            {
                Object.DestroyImmediate(material);
            }
        }
    }

    private static void ApplyPropertyBlock(Renderer renderer, float modeValue, float invalidValue)
    {
        if (s_Block == null)
        {
            s_Block = new MaterialPropertyBlock();
        }

        renderer.GetPropertyBlock(s_Block);
        s_Block.SetFloat(ModeId, modeValue);
        s_Block.SetFloat(InvalidId, invalidValue);
        renderer.SetPropertyBlock(s_Block);
    }

    private static void CopyVisibleMaterialValues(Material source, Material target)
    {
        if (source == null || target == null) return;

        Texture mainTexture = GetTextureIfPresent(source, BaseMapName, MainTexName, "_BaseColorMap", "_Texture", "_Albedo");
        if (mainTexture != null)
        {
            SetTextureIfPresent(target, BaseMapName, mainTexture);
            SetTextureIfPresent(target, MainTexName, mainTexture);
        }

        Color mainColor = Color.white;
        if (source.HasProperty(BaseColorName))
        {
            mainColor = source.GetColor(BaseColorName);
        }
        else if (source.HasProperty(MainColorName))
        {
            mainColor = source.GetColor(MainColorName);
        }
        else if (source.HasProperty(TintColorName))
        {
            mainColor = source.GetColor(TintColorName);
        }

        SetColorIfPresent(target, BaseColorId, mainColor);
        SetColorIfPresent(target, MainColorId, mainColor);
    }

    /// <summary>焼き込みアニメーションの設定をホログラム用材質へ引き継ぐ。</summary>
    private static void CopyVegetationVatValues(Material source, Material target)
    {
        if (target == null) return;

        target.DisableKeyword(VegetationVatKeyword);
        SetFloatIfPresent(target, VegetationVatEnabledId, 0f);

        if (source == null
            || !source.IsKeywordEnabled(VegetationVatKeyword)
            || !HasVegetationVatProperties(source)
            || !HasVegetationVatProperties(target))
        {
            return;
        }

        Texture texture = source.GetTexture(VegetationVatTextureId);
        if (texture == null) return;

        target.SetFloat(VegetationVatEnabledId, source.GetFloat(VegetationVatEnabledId));
        target.SetTexture(VegetationVatTextureId, texture);
        target.SetFloat(VegetationVatDurationId, source.GetFloat(VegetationVatDurationId));
        target.SetFloat(VegetationVatFrameCountId, source.GetFloat(VegetationVatFrameCountId));
        target.SetFloat(VegetationVatMaxDisplacementId, source.GetFloat(VegetationVatMaxDisplacementId));
        target.EnableKeyword(VegetationVatKeyword);
    }

    private static bool HasVegetationVatProperties(Material material)
    {
        return material != null
            && material.HasProperty(VegetationVatEnabledId)
            && material.HasProperty(VegetationVatTextureId)
            && material.HasProperty(VegetationVatDurationId)
            && material.HasProperty(VegetationVatFrameCountId)
            && material.HasProperty(VegetationVatMaxDisplacementId);
    }

    private static void DisableTemplateDecorativeGlow(Material material)
    {
        SetFloatIfPresent(material, PulseMinId, 0f);
        SetFloatIfPresent(material, PulseMaxId, 0f);
        SetFloatIfPresent(material, PulseSpeedId, 0f);
        SetFloatIfPresent(material, FresnelIntensityId, 0f);
    }

    private static bool CanReplaceRendererMaterials(Renderer renderer)
    {
        return renderer is MeshRenderer || renderer is SkinnedMeshRenderer;
    }

    private static bool SupportsHologram(Material material)
    {
        return material != null && material.HasProperty(ModeId);
    }

    private static Material RuntimeTemplateMaterial
    {
        get
        {
            if (s_RuntimeTemplateMaterial == null)
            {
                s_RuntimeTemplateMaterial = Resources.Load<Material>(RuntimeTemplateResourcePath);
            }

            return s_RuntimeTemplateMaterial;
        }
    }

    private static Shader RuntimeFallbackShader
    {
        get
        {
            if (s_RuntimeFallbackShader == null)
            {
                s_RuntimeFallbackShader = Shader.Find(RuntimeFallbackShaderName);
            }

            return s_RuntimeFallbackShader;
        }
    }

    private static void SetFloatIfPresent(Material material, int propertyId, float value)
    {
        if (material != null && material.HasProperty(propertyId))
        {
            material.SetFloat(propertyId, value);
        }
    }

    private static void SetColorIfPresent(Material material, int propertyId, Color value)
    {
        if (material != null && material.HasProperty(propertyId))
        {
            material.SetColor(propertyId, value);
        }
    }

    private static void SetTextureIfPresent(Material material, string propertyName, Texture value)
    {
        if (material != null && material.HasProperty(propertyName))
        {
            material.SetTexture(propertyName, value);
        }
    }

    private static Texture GetTextureIfPresent(Material material, params string[] propertyNames)
    {
        if (material == null) return null;

        for (int i = 0; i < propertyNames.Length; i++)
        {
            string propertyName = propertyNames[i];
            if (!material.HasProperty(propertyName)) continue;

            Texture texture = material.GetTexture(propertyName);
            if (texture != null)
            {
                return texture;
            }
        }

        return null;
    }

    private sealed class TargetState
    {
        public readonly GameObject Target;
        public readonly List<RendererState> Renderers = new List<RendererState>();

        public TargetState(GameObject target)
        {
            Target = target;
        }
    }

    private sealed class RendererState
    {
        public readonly Renderer Renderer;
        public readonly Material[] OriginalMaterials;
        public readonly Material[] HologramMaterials;

        public RendererState(Renderer renderer, Material[] originalMaterials, Material[] hologramMaterials)
        {
            Renderer = renderer;
            OriginalMaterials = originalMaterials;
            HologramMaterials = hologramMaterials;
        }
    }
}
