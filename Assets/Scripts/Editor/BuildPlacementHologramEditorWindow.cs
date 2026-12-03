#if UNITY_EDITOR

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public sealed class BuildPlacementHologramEditorWindow : EditorWindow
{
    private enum BuiltinPreviewObject
    {
        None,
        Cube,
        Sphere
    }

    private sealed class HologramWindowState : ScriptableObject
    {
        public Color HologramColor = new Color(0f, 1.4f, 2.2f, 1f);
        public Color InvalidColor = new Color(2.5f, 0.15f, 0.1f, 1f);
        public float Alpha = 0.42f;
        public float NoiseScale = 7.5f;
        public float NoiseSpeed = 2f;
        public float GlitchStrength = 0.045f;
        public float ScanLineDensity = 32f;
        public float ScanLineIntensity = 0.7f;
        public float ScanLineOpacity = 0.85f;
        public float ScanLineSharpness = 0.18f;
        public float SurfaceBlend = 0.55f;
        public float BlockNoiseAmount = 0.35f;
        public float PreviewTimeScale = 1f;
        public BuildObjectData PreviewBuildObjectData;
        public BuiltinPreviewObject BuiltinPreviewObject = BuiltinPreviewObject.Cube;
        public bool PreviewInvalid;

        public void ResetValues()
        {
            HologramColor = new Color(0f, 1.4f, 2.2f, 1f);
            InvalidColor = new Color(2.5f, 0.15f, 0.1f, 1f);
            Alpha = 0.42f;
            NoiseScale = 7.5f;
            NoiseSpeed = 2f;
            GlitchStrength = 0.045f;
            ScanLineDensity = 32f;
            ScanLineIntensity = 0.7f;
            ScanLineOpacity = 0.85f;
            ScanLineSharpness = 0.18f;
            SurfaceBlend = 0.55f;
            BlockNoiseAmount = 0.35f;
            PreviewTimeScale = 1f;
            PreviewInvalid = false;
        }
    }

    private static readonly string[] TargetDirectories =
    {
        "Assets/Models/Decorations",
        "Assets/Shaders/Benchmaterial",
        "Assets/Shaders/Fauntainmaterial",
        "Assets/Shaders/Galaxymaterial",
        "Assets/Shaders/MeteorKitchnCar",
        "Assets/Shaders/StreetLight",
        "Assets/Shaders/Toriimaterial",
        "Assets/Resources/BuildPlacementHologram"
    };

    private HologramWindowState _state;
    private PreviewRenderUtility _previewUtility;
    private GameObject _previewInstance;
    private Object _currentPreviewSource;
    private BuiltinPreviewObject _currentBuiltinPreviewObject;
    private readonly List<Material> _previewMaterials = new List<Material>();
    private bool _previewDirty = true;
    private bool _previewPlaying;
    private float _previewTime;
    private double _lastPreviewTick;

    [MenuItem("Tools/SpaceCasino/Build Placement Hologram")]
    private static void Open()
    {
        GetWindow<BuildPlacementHologramEditorWindow>("Build Hologram");
    }

    private void OnEnable()
    {
        EnsureState();
        Undo.undoRedoPerformed += HandleUndoRedo;
        EditorApplication.update += UpdatePreviewPlayback;
        _lastPreviewTick = EditorApplication.timeSinceStartup;
    }

    private void OnDisable()
    {
        Undo.undoRedoPerformed -= HandleUndoRedo;
        EditorApplication.update -= UpdatePreviewPlayback;
        CleanupPreview();

        if (_state != null)
        {
            DestroyImmediate(_state);
            _state = null;
        }
    }

    private void OnGUI()
    {
        EnsureState();

        EditorGUILayout.LabelField("Build Placement Hologram", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Settings are applied to supported build-object materials. Preview Object uses BuildObjectData.BuildObjPrefab; Cube/Sphere are fallback preview meshes.", MessageType.Info);

        DrawHologramSettings();

        EditorGUILayout.Space(8);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Apply To Target Materials", GUILayout.Height(28)))
            {
                ApplyToTargetMaterials();
            }

            if (GUILayout.Button("Reset Values", GUILayout.Height(28)))
            {
                Undo.RecordObject(_state, "Reset Build Hologram Settings");
                _state.ResetValues();
                MarkStateChanged(true);
            }
        }

        EditorGUILayout.Space(8);
        DrawPreviewSettings();

        Rect previewRect = GUILayoutUtility.GetRect(10f, 280f, GUILayout.ExpandWidth(true));
        DrawPreview(previewRect);
    }

    private void DrawHologramSettings()
    {
        EditorGUI.BeginChangeCheck();
        Color hologramColor = EditorGUILayout.ColorField(new GUIContent("Hologram Color"), _state.HologramColor, true, true, true);
        Color invalidColor = EditorGUILayout.ColorField(new GUIContent("Invalid Color"), _state.InvalidColor, true, true, true);
        float alpha = EditorGUILayout.Slider("Alpha", _state.Alpha, 0.05f, 1f);
        float noiseScale = EditorGUILayout.Slider("Noise Scale", _state.NoiseScale, 0.1f, 20f);
        float noiseSpeed = EditorGUILayout.Slider("Noise Speed", _state.NoiseSpeed, 0.1f, 10f);
        float glitchStrength = EditorGUILayout.Slider("Glitch Strength", _state.GlitchStrength, 0f, 0.25f);
        float scanLineDensity = EditorGUILayout.Slider("Scan Line Density", _state.ScanLineDensity, 1f, 80f);
        float scanLineIntensity = EditorGUILayout.Slider("Scan Line Intensity", _state.ScanLineIntensity, 0f, 2f);
        float scanLineOpacity = EditorGUILayout.Slider("Scan Line Opacity", _state.ScanLineOpacity, 0f, 1f);
        float scanLineSharpness = EditorGUILayout.Slider("Scan Line Sharpness", _state.ScanLineSharpness, 0.02f, 0.5f);
        float surfaceBlend = EditorGUILayout.Slider("Surface Blend", _state.SurfaceBlend, 0f, 1f);
        float blockNoiseAmount = EditorGUILayout.Slider("Block Noise Amount", _state.BlockNoiseAmount, 0f, 1f);

        if (!EditorGUI.EndChangeCheck()) return;

        Undo.RecordObject(_state, "Change Build Hologram Settings");
        _state.HologramColor = hologramColor;
        _state.InvalidColor = invalidColor;
        _state.Alpha = alpha;
        _state.NoiseScale = noiseScale;
        _state.NoiseSpeed = noiseSpeed;
        _state.GlitchStrength = glitchStrength;
        _state.ScanLineDensity = scanLineDensity;
        _state.ScanLineIntensity = scanLineIntensity;
        _state.ScanLineOpacity = scanLineOpacity;
        _state.ScanLineSharpness = scanLineSharpness;
        _state.SurfaceBlend = surfaceBlend;
        _state.BlockNoiseAmount = blockNoiseAmount;
        MarkStateChanged(false);
    }

    private void DrawPreviewSettings()
    {
        EditorGUILayout.LabelField("Preview", EditorStyles.boldLabel);

        EditorGUI.BeginChangeCheck();
        BuildObjectData previewBuildObjectData = (BuildObjectData)EditorGUILayout.ObjectField("Preview Object Data", _state.PreviewBuildObjectData, typeof(BuildObjectData), false);
        BuiltinPreviewObject builtinPreviewObject = (BuiltinPreviewObject)EditorGUILayout.EnumPopup("Fallback Object", _state.BuiltinPreviewObject);
        bool previewInvalid = EditorGUILayout.Toggle("Invalid Preview", _state.PreviewInvalid);
        float previewTimeScale = EditorGUILayout.Slider("Preview Time Scale", _state.PreviewTimeScale, 0.1f, 4f);

        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(_state, "Change Build Hologram Preview");
            _state.PreviewBuildObjectData = previewBuildObjectData;
            _state.BuiltinPreviewObject = builtinPreviewObject;
            _state.PreviewInvalid = previewInvalid;
            _state.PreviewTimeScale = previewTimeScale;
            MarkStateChanged(true);
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            string playLabel = _previewPlaying ? "Stop" : "Play";
            if (GUILayout.Button(playLabel, GUILayout.Height(26)))
            {
                _previewPlaying = !_previewPlaying;
                _lastPreviewTick = EditorApplication.timeSinceStartup;
                Repaint();
            }

            if (GUILayout.Button("Reset Time", GUILayout.Height(26)))
            {
                _previewTime = 0f;
                UpdatePreviewMaterialSettings();
                Repaint();
            }
        }
    }

    private void ApplyToTargetMaterials()
    {
        string[] materialGuids = AssetDatabase.FindAssets("t:Material", TargetDirectories);
        int appliedCount = 0;

        for (int i = 0; i < materialGuids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(materialGuids[i]);
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!SupportsHologram(material)) continue;

            Undo.RecordObject(material, "Apply Build Hologram Settings");
            ApplySettings(material, false, false, -1f);
            EditorUtility.SetDirty(material);
            appliedCount++;
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[BuildPlacementHologramEditorWindow] Applied hologram settings to {appliedCount} materials.");
    }

    private void DrawPreview(Rect rect)
    {
        if (Event.current.type != EventType.Repaint)
        {
            return;
        }

        EnsurePreview();
        if (_previewUtility == null || _previewInstance == null)
        {
            EditorGUI.DrawRect(rect, new Color(0.08f, 0.09f, 0.1f, 1f));
            return;
        }

        Bounds bounds = CalculateBounds(_previewInstance);
        float radius = Mathf.Max(0.5f, bounds.extents.magnitude);
        Vector3 center = bounds.center;

        _previewUtility.BeginPreview(rect, GUIStyle.none);
        Camera camera = _previewUtility.camera;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.04f, 0.05f, 0.07f, 1f);
        camera.nearClipPlane = 0.01f;
        camera.farClipPlane = Mathf.Max(100f, radius * 10f);
        camera.transform.position = center + new Vector3(0f, radius * 0.35f, -radius * 3.2f);
        camera.transform.rotation = Quaternion.LookRotation(center - camera.transform.position, Vector3.up);

        _previewUtility.lights[0].intensity = 1.6f;
        _previewUtility.lights[0].transform.rotation = Quaternion.Euler(35f, 35f, 0f);
        _previewUtility.lights[1].intensity = 0.5f;
        _previewUtility.Render();

        Texture previewTexture = _previewUtility.EndPreview();
        GUI.DrawTexture(rect, previewTexture, ScaleMode.StretchToFill, false);
    }

    private void EnsurePreview()
    {
        Object desiredSource = GetPreviewPrefab();
        BuiltinPreviewObject desiredBuiltin = desiredSource == null ? _state.BuiltinPreviewObject : BuiltinPreviewObject.None;

        if (_previewUtility == null)
        {
            _previewUtility = new PreviewRenderUtility();
            _previewUtility.cameraFieldOfView = 30f;
            _previewDirty = true;
        }

        if (!_previewDirty && _previewInstance != null && _currentPreviewSource == desiredSource && _currentBuiltinPreviewObject == desiredBuiltin)
        {
            UpdatePreviewMaterialSettings();
            return;
        }

        CleanupPreviewInstance();
        _currentPreviewSource = desiredSource;
        _currentBuiltinPreviewObject = desiredBuiltin;

        _previewInstance = CreatePreviewInstance(desiredSource, desiredBuiltin);
        if (_previewInstance == null)
        {
            _previewDirty = false;
            return;
        }

        SetHideFlagsRecursive(_previewInstance, HideFlags.HideAndDontSave);
        ApplyPreviewMaterials(_previewInstance, desiredBuiltin != BuiltinPreviewObject.None);
        _previewUtility.AddSingleGO(_previewInstance);
        _previewDirty = false;
    }

    private Object GetPreviewPrefab()
    {
        return _state.PreviewBuildObjectData != null ? _state.PreviewBuildObjectData.BuildObjPrefab : null;
    }

    private GameObject CreatePreviewInstance(Object desiredSource, BuiltinPreviewObject desiredBuiltin)
    {
        if (desiredSource is GameObject sourceObject)
        {
            GameObject instance = PrefabUtility.InstantiatePrefab(sourceObject) as GameObject;
            if (instance == null)
            {
                instance = Instantiate(sourceObject);
            }

            return instance;
        }

        return desiredBuiltin switch
        {
            BuiltinPreviewObject.Cube => GameObject.CreatePrimitive(PrimitiveType.Cube),
            BuiltinPreviewObject.Sphere => GameObject.CreatePrimitive(PrimitiveType.Sphere),
            _ => null
        };
    }

    private void ApplyPreviewMaterials(GameObject instance, bool forceFallbackMaterial)
    {
        Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (!CanReplaceRendererMaterials(renderer)) continue;

            Material[] sharedMaterials = renderer.sharedMaterials;
            for (int j = 0; j < sharedMaterials.Length; j++)
            {
                Material source = sharedMaterials[j];
                Material previewMaterial = CreatePreviewMaterial(source, forceFallbackMaterial);
                sharedMaterials[j] = previewMaterial;
            }

            renderer.sharedMaterials = sharedMaterials;
        }
    }

    private Material CreatePreviewMaterial(Material source, bool forceFallbackMaterial)
    {
        Material material = null;
        if (!forceFallbackMaterial && SupportsHologram(source))
        {
            material = new Material(source);
        }
        else
        {
            Material template = Resources.Load<Material>(BuildPlacementHologramController.RuntimeTemplateResourcePath);
            if (template != null)
            {
                material = new Material(template);
            }
            else
            {
                Shader shader = Shader.Find("SpaceCasino/RelaxBenchUnlit");
                material = shader != null ? new Material(shader) : new Material(Shader.Find("Sprites/Default"));
            }

            CopyMaterialValues(source, material);
        }

        material.hideFlags = HideFlags.HideAndDontSave;
        ApplySettings(material, true, _state.PreviewInvalid, _previewTime);
        _previewMaterials.Add(material);
        return material;
    }

    private void UpdatePreviewMaterialSettings()
    {
        for (int i = 0; i < _previewMaterials.Count; i++)
        {
            Material material = _previewMaterials[i];
            if (material == null) continue;
            ApplySettings(material, true, _state.PreviewInvalid, _previewTime);
        }
    }

    private void ApplySettings(Material material, bool active, bool invalid, float previewTime)
    {
        if (material == null) return;

        SetFloatIfPresent(material, BuildPlacementHologramController.ModeId, active ? 1f : 0f);
        SetFloatIfPresent(material, BuildPlacementHologramController.InvalidId, invalid ? 1f : 0f);
        SetColorIfPresent(material, BuildPlacementHologramController.ColorId, _state.HologramColor);
        SetColorIfPresent(material, BuildPlacementHologramController.InvalidColorId, _state.InvalidColor);
        SetFloatIfPresent(material, BuildPlacementHologramController.AlphaId, _state.Alpha);
        SetFloatIfPresent(material, BuildPlacementHologramController.NoiseScaleId, _state.NoiseScale);
        SetFloatIfPresent(material, BuildPlacementHologramController.NoiseSpeedId, _state.NoiseSpeed);
        SetFloatIfPresent(material, BuildPlacementHologramController.GlitchStrengthId, _state.GlitchStrength);
        SetFloatIfPresent(material, BuildPlacementHologramController.ScanLineDensityId, _state.ScanLineDensity);
        SetFloatIfPresent(material, BuildPlacementHologramController.ScanLineIntensityId, _state.ScanLineIntensity);
        SetFloatIfPresent(material, BuildPlacementHologramController.ScanLineOpacityId, _state.ScanLineOpacity);
        SetFloatIfPresent(material, BuildPlacementHologramController.ScanLineSharpnessId, _state.ScanLineSharpness);
        SetFloatIfPresent(material, BuildPlacementHologramController.SurfaceBlendId, _state.SurfaceBlend);
        SetFloatIfPresent(material, BuildPlacementHologramController.BlockNoiseAmountId, _state.BlockNoiseAmount);
        SetFloatIfPresent(material, BuildPlacementHologramController.PreviewTimeId, active ? previewTime : -1f);
    }

    private static bool SupportsHologram(Material material)
    {
        return material != null && material.HasProperty(BuildPlacementHologramController.ModeId);
    }

    private static bool CanReplaceRendererMaterials(Renderer renderer)
    {
        if (renderer == null) return false;

        return renderer.GetType().Name != "VFXRenderer";
    }

    private static void CopyMaterialValues(Material source, Material target)
    {
        if (source == null || target == null) return;

        Shader targetShader = target.shader;
        target.CopyPropertiesFromMaterial(source);
        target.shader = targetShader;

        Texture mainTexture = GetTextureIfPresent(source, "_BaseMap", "_MainTex", "_BaseColorMap", "_Texture");
        if (mainTexture != null)
        {
            SetTextureIfPresent(target, "_BaseMap", mainTexture);
            SetTextureIfPresent(target, "_MainTex", mainTexture);
        }

        Color mainColor = Color.white;
        if (source.HasProperty("_BaseColor"))
        {
            mainColor = source.GetColor("_BaseColor");
        }
        else if (source.HasProperty("_Color"))
        {
            mainColor = source.GetColor("_Color");
        }

        SetColorIfPresent(target, Shader.PropertyToID("_BaseColor"), mainColor);
        SetColorIfPresent(target, Shader.PropertyToID("_Color"), mainColor);
    }

    private static void SetFloatIfPresent(Material material, int propertyId, float value)
    {
        if (material.HasProperty(propertyId))
        {
            material.SetFloat(propertyId, value);
        }
    }

    private static void SetColorIfPresent(Material material, int propertyId, Color value)
    {
        if (material.HasProperty(propertyId))
        {
            material.SetColor(propertyId, value);
        }
    }

    private static void SetTextureIfPresent(Material material, string propertyName, Texture value)
    {
        if (material.HasProperty(propertyName))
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
            if (material.HasProperty(propertyName))
            {
                Texture texture = material.GetTexture(propertyName);
                if (texture != null)
                {
                    return texture;
                }
            }
        }

        return null;
    }

    private static Bounds CalculateBounds(GameObject target)
    {
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            return new Bounds(target.transform.position, Vector3.one);
        }

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
        {
            bounds.Encapsulate(renderers[i].bounds);
        }

        return bounds;
    }

    private static void SetHideFlagsRecursive(GameObject target, HideFlags hideFlags)
    {
        target.hideFlags = hideFlags;
        Transform[] children = target.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            children[i].gameObject.hideFlags = hideFlags;
        }
    }

    private void EnsureState()
    {
        if (_state != null) return;

        _state = CreateInstance<HologramWindowState>();
        _state.hideFlags = HideFlags.HideAndDontSave;
    }

    private void MarkStateChanged(bool rebuildPreview)
    {
        EditorUtility.SetDirty(_state);
        _previewDirty |= rebuildPreview;
        UpdatePreviewMaterialSettings();
        Repaint();
    }

    private void HandleUndoRedo()
    {
        _previewDirty = true;
        UpdatePreviewMaterialSettings();
        Repaint();
    }

    private void UpdatePreviewPlayback()
    {
        if (!_previewPlaying)
        {
            _lastPreviewTick = EditorApplication.timeSinceStartup;
            return;
        }

        double now = EditorApplication.timeSinceStartup;
        float deltaTime = (float)(now - _lastPreviewTick);
        _lastPreviewTick = now;
        _previewTime += deltaTime * Mathf.Max(0.01f, _state != null ? _state.PreviewTimeScale : 1f);
        UpdatePreviewMaterialSettings();
        Repaint();
    }

    private void CleanupPreview()
    {
        CleanupPreviewInstance();
        _previewUtility?.Cleanup();
        _previewUtility = null;
    }

    private void CleanupPreviewInstance()
    {
        if (_previewInstance != null)
        {
            DestroyImmediate(_previewInstance);
            _previewInstance = null;
        }

        for (int i = 0; i < _previewMaterials.Count; i++)
        {
            if (_previewMaterials[i] != null)
            {
                DestroyImmediate(_previewMaterials[i]);
            }
        }

        _previewMaterials.Clear();
        _currentPreviewSource = null;
        _currentBuiltinPreviewObject = BuiltinPreviewObject.None;
    }
}

#endif
