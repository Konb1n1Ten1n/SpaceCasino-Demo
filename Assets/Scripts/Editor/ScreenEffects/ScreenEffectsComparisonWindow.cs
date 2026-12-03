using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using SpaceCasino.Rendering;

public sealed class ScreenEffectsComparisonWindow : EditorWindow
{
    static ScreenEffectsProfile s_Profile;
    static ScreenEffectsController s_Controller;
    static UniversalRenderPipelineAsset s_Pipeline;
    static ScriptableRendererData[] s_RendererList;
    static VolumeProfile s_PreviousVolume;
    static VolumeProfile s_PreviousQualityVolume;
    static VolumeProfile s_PreviewVolume;
    static readonly List<(int index, ScriptableRendererData original, ScriptableRendererData preview)> s_Renderers = new();
    static readonly List<Object> s_Owned = new();
    static readonly List<ScriptableRendererFeature> s_Ao = new();
    static bool s_AutoEnablePending;
    static int s_LastAoQuality = -1;
    Vector2 _scroll;
    ScreenEffectsProfile _template;
    int _previewEffect;
    bool _strongPreview = true;
    static readonly string[] s_EffectNames = { "色収差", "DOF（会話・卓）", "Dirt（ホームの明部）", "Fog（未解放範囲）", "Rim（対象材質）", "AO" };

    public static void PreviewEffect(int effect, bool strong)
    {
        if (effect < 0 || effect >= s_EffectNames.Length) return;
        var p = Profile;
        p.Chromatic = p.DepthOfField = p.Dirt = p.Fog = p.Rim = p.OverrideAo = false;
        switch (effect)
        {
            case 0: p.Chromatic = true; p.ChromaticPixels = strong ? 12 : .6f; break;
            case 1: p.DepthOfField = true; p.BlurPixels = strong ? 3 : 1.5f; p.FocusFade = strong ? 4 : 8; break;
            case 2: p.Dirt = true; p.DirtIntensity = strong ? .8f : .4f; break;
            case 3: p.Fog = true; p.FogOpacity = strong ? 1 : .94f; p.FogDistance = strong ? 6 : 12; break;
            case 4: p.Rim = true; p.RimIntensity = strong ? .5f : .4f; p.RimPower = strong ? 1.5f : 2f; break;
            case 5: p.OverrideAo = true; p.AmbientOcclusion = true; p.AoIntensity = strong ? 1.5f : .9f; p.AoRadius = strong ? .65f : .5f; break;
        }
        Enable(); ApplyAo();
    }

    [MenuItem("SpaceCasino/描画/画面効果の比較")]
    public static void Open() => GetWindow<ScreenEffectsComparisonWindow>("画面効果の比較");

    [InitializeOnLoadMethod]
    static void RegisterCleanup()
    {
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        EditorApplication.update += OnEditorUpdate;
        AssemblyReloadEvents.beforeAssemblyReload += Disable;
    }
    static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode) s_AutoEnablePending = true;
        else if (state == PlayModeStateChange.ExitingPlayMode || state == PlayModeStateChange.EnteredEditMode)
        { Disable(); if (s_Profile != null) DestroyImmediate(s_Profile); s_Profile = null; }
    }
    static void OnEditorUpdate()
    {
        if (s_AutoEnablePending && Enable()) s_AutoEnablePending = false;
        if (s_Controller != null && s_LastAoQuality != GraphicsQualityApplier.CurrentEffectQuality) ApplyAo();
    }
    public static ScreenEffectsProfile Profile
    {
        get
        {
            if (s_Profile == null)
            {
                s_Profile = CreateInstance<ScreenEffectsProfile>();
                s_Profile.hideFlags = HideFlags.HideAndDontSave;
            }
            return s_Profile;
        }
    }
    public static bool Enable()
    {
        if (!EditorApplication.isPlaying || CameraManager.Instance == null) return false;
        if (s_Controller != null) return true;
        var source = (QualitySettings.renderPipeline ?? GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
        if (source == null) return false;
        // 公開APIは読み取り専用。SerializedObjectの適用によるパイプライン再作成も避ける。
        var rendererField = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        s_RendererList = rendererField?.GetValue(source) as ScriptableRendererData[];
        if (s_RendererList == null) return false;
        try
        {
            // パイプラインの切替はVFX全体の再インポートを誘発するため、描画データだけを一時差し替えする。
            s_Pipeline = source;
            s_PreviousVolume = source.volumeProfile;
            s_PreviousQualityVolume = VolumeManager.instance.qualityDefaultProfile;
            for (int i = 0; i < source.rendererDataList.Length; i++)
            {
                var original = source.rendererDataList[i];
                if (original == null) continue;
                var clone = Instantiate(original); Own(clone);
                clone.rendererFeatures.Clear();
                foreach (var feature in original.rendererFeatures)
                {
                    if (feature == null) continue;
                    var copy = Instantiate(feature); Own(copy); clone.rendererFeatures.Add(copy);
                    if (copy is ScreenSpaceAmbientOcclusion)
                        s_Ao.Add(copy);
                }
                var effects = CreateInstance<ScreenEffectsFeature>(); Own(effects);
                effects.name = "画面効果比較";
                effects.CompositeShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/ScreenEffects/ScreenEffectsComposite.shader");
                effects.RimShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/ScreenEffects/ScreenEffectsRim.shader");
                clone.rendererFeatures.Add(effects); clone.SetDirty();
                s_Renderers.Add((i, original, clone));
                s_RendererList[i] = clone;
            }
            if (source.volumeProfile != null)
            {
                var volume = Instantiate(source.volumeProfile); Own(volume);
                volume.components = new List<VolumeComponent>();
                foreach (var component in source.volumeProfile.components)
                { var copy = Instantiate(component); Own(copy); volume.components.Add(copy); }
                s_PreviewVolume = volume;
                s_Pipeline.volumeProfile = s_PreviewVolume;
                VolumeManager.instance.SetQualityDefaultProfile(s_PreviewVolume);
            }
            s_Controller = CameraManager.Instance.gameObject.AddComponent<ScreenEffectsController>();
            s_Controller.Profile = Profile;
            if (Profile.DirtTexture == null) { var dirt = CreateDirt(); Own(dirt); Profile.DirtTexture = dirt; }
            ApplyAo(); return true;
        }
        catch (System.Exception ex)
        { Debug.LogError("[画面効果比較] 初期化を中止しました: " + ex.Message); Disable(); return false; }
    }
    static void Own(Object value) { value.hideFlags = HideFlags.HideAndDontSave; s_Owned.Add(value); }
    public static void Disable()
    {
        s_AutoEnablePending = false;
        if (s_Controller != null) { DestroyImmediate(s_Controller); s_Controller = null; }
        if (s_Pipeline != null)
        {
            foreach (var renderer in s_Renderers)
            {
                if (renderer.index >= s_RendererList.Length ||
                    s_RendererList[renderer.index] != renderer.preview) continue;
                s_RendererList[renderer.index] = renderer.original;
                renderer.original.SetDirty();
                // 比較用Featureを破棄する前に、そのFeatureを使っていたRendererを解放する。
                s_Pipeline.GetRenderer(renderer.index);
            }
            if (s_Pipeline.volumeProfile == s_PreviewVolume) s_Pipeline.volumeProfile = s_PreviousVolume;
        }
        if (s_PreviewVolume != null && VolumeManager.instance.qualityDefaultProfile == s_PreviewVolume)
            VolumeManager.instance.SetQualityDefaultProfile(s_PreviousQualityVolume);
        for (int i = s_Owned.Count - 1; i >= 0; i--) if (s_Owned[i] != null) DestroyImmediate(s_Owned[i]);
        s_Owned.Clear(); s_Ao.Clear(); s_Renderers.Clear();
        s_Pipeline = null; s_RendererList = null; s_PreviousVolume = null; s_PreviousQualityVolume = null;
        s_PreviewVolume = null; s_LastAoQuality = -1;
    }
    public static void ApplyAo()
    {
        if (s_Pipeline == null) return;
        if (s_PreviewVolume != null && s_LastAoQuality != GraphicsQualityApplier.CurrentEffectQuality)
            VolumeManager.instance.OnVolumeProfileChanged(s_PreviewVolume);
        s_LastAoQuality = GraphicsQualityApplier.CurrentEffectQuality;
        foreach (var feature in s_Ao)
        {
            feature.SetActive(Profile.OverrideAo ? Profile.AmbientOcclusion : GraphicsQualityApplier.CurrentEffectQuality == 0);
            var serialized = new SerializedObject(feature);
            var intensity = serialized.FindProperty("m_Settings.Intensity");
            if (intensity != null) intensity.floatValue = Profile.AoIntensity;
            var radius = serialized.FindProperty("m_Settings.Radius");
            if (radius != null) radius.floatValue = Profile.AoRadius;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
    static Texture2D CreateDirt()
    {
        var texture = new Texture2D(256,256,TextureFormat.RGBA32,false,true) { name="比較用レンズ汚れ",wrapMode=TextureWrapMode.Clamp };
        var pixels = new Color[256*256];
        for (int y=0;y<256;y++) for(int x=0;x<256;x++)
        {
            float u=x/255f,v=y/255f;
            float broad=Mathf.PerlinNoise(u*13.7f+17,v*13.7f+31);
            float fine=Mathf.PerlinNoise(u*113.3f+9,v*113.3f+41);
            float value=Mathf.SmoothStep(0,1,Mathf.Clamp01((broad-.5f)*4))*Mathf.Pow(fine,1.5f);
            pixels[y*256+x]=new Color(value,value,value,1);
        }
        texture.SetPixels(pixels); texture.Apply(false,true); return texture;
    }
    void OnInspectorUpdate() { if(s_Controller!=null) ApplyAo(); Repaint(); }
    void OnGUI()
    {
        if (Event.current.type == EventType.ScrollWheel)
        {
            _scroll.y = Mathf.Max(0f, _scroll.y + Event.current.delta.y * 20f);
            Event.current.Use();
            Repaint();
        }
        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        try { DrawContents(); }
        finally { EditorGUILayout.EndScrollView(); }
    }
    void DrawContents()
    {
        var p = Profile;
        bool active = s_Controller != null && s_Pipeline != null;
        EditorGUILayout.HelpBox(active ? "B：選択中の効果を表示。Aで設定を残したまま現行表示に戻せます。" : "A：現行表示。Play開始時はDirt・Rimと通常品質のAOを表示します。A/Bで比較できます。", MessageType.Info);
        EditorGUILayout.LabelField("比較の操作", EditorStyles.boldLabel);
        using (new EditorGUILayout.HorizontalScope())
        using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying))
        {
            if (GUILayout.Button("A：現行表示")) { Disable(); GUIUtility.ExitGUI(); }
            if (GUILayout.Button("B：調整中の設定を表示")) { Enable(); GUIUtility.ExitGUI(); }
        }
        _previewEffect = EditorGUILayout.Popup("単独プリセット", _previewEffect, s_EffectNames);
        _strongPreview = EditorGUILayout.Toggle("差を確認する強めの設定", _strongPreview);
        EditorGUILayout.HelpBox("強めの設定は違いを見つけるための確認用です。DOFは会話・卓の操作中だけ、DirtとFogはホームの緑化段階に応じて働きます。", MessageType.None);
        using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying))
            if (GUILayout.Button("この効果だけ試す")) { PreviewEffect(_previewEffect, _strongPreview); GUIUtility.ExitGUI(); }
        _template=(ScreenEffectsProfile)EditorGUILayout.ObjectField("比較プロファイル",_template,typeof(ScreenEffectsProfile),false);
        using(new EditorGUI.DisabledScope(_template==null))
            if(GUILayout.Button("プロファイルの値を一時コピー"))
            { EditorUtility.CopySerialized(_template,p); p.hideFlags=HideFlags.HideAndDontSave; ApplyAo(); GUIUtility.ExitGUI(); }
        using(new EditorGUILayout.HorizontalScope())
        {
            if(GUILayout.Button("選択を解除")) { p.Chromatic=p.DepthOfField=p.Dirt=p.Fog=p.Rim=p.OverrideAo=false; ApplyAo(); GUIUtility.ExitGUI(); }
            if(GUILayout.Button("全効果を選択")) { p.Chromatic=p.DepthOfField=p.Dirt=p.Fog=p.Rim=p.OverrideAo=true; p.AmbientOcclusion=true; ApplyAo(); GUIUtility.ExitGUI(); }
        }
        p.Chromatic=EditorGUILayout.Toggle("色収差",p.Chromatic);
        p.ChromaticPixels=EditorGUILayout.Slider("周辺のずれ（px）",p.ChromaticPixels,0,20);
        p.DepthOfField=EditorGUILayout.Toggle("会話・卓の背景ぼかし",p.DepthOfField);
        p.BlurPixels=EditorGUILayout.Slider("ぼかし半径",p.BlurPixels,0,4);
        p.FocusMargin=EditorGUILayout.FloatField("対象奥の余白（m）",p.FocusMargin);
        p.FocusFade=EditorGUILayout.FloatField("ぼかしの遷移幅（m）",p.FocusFade);
        p.Dirt=EditorGUILayout.Toggle("ホームのレンズ汚れ",p.Dirt);
        p.DirtIntensity=EditorGUILayout.Slider("汚れ強度",p.DirtIntensity,0,1);
        p.DirtTexture=(Texture2D)EditorGUILayout.ObjectField("汚れマスク",p.DirtTexture,typeof(Texture2D),false,GUILayout.Height(EditorGUIUtility.singleLineHeight));
        p.Fog=EditorGUILayout.Toggle("未解放範囲を霧にする",p.Fog);
        p.FogColor=EditorGUILayout.ColorField("霧の色",p.FogColor);
        p.FogDistance=EditorGUILayout.Slider("境界からの遷移幅（m）",p.FogDistance,.1f,40);
        p.FogOpacity=EditorGUILayout.Slider("霧の濃さ",p.FogOpacity,0,1);
        p.Rim=EditorGUILayout.Toggle("輪郭光",p.Rim);
        p.RimIntensity=EditorGUILayout.Slider("輪郭光の強度",p.RimIntensity,0,.5f);
        p.RimPower=EditorGUILayout.Slider("輪郭光の細さ",p.RimPower,1,8);
        p.RimColor=EditorGUILayout.ColorField("輪郭光の色",p.RimColor);
        p.OverrideAo=EditorGUILayout.Toggle("AOの品質制限を手動上書き",p.OverrideAo);
        p.AmbientOcclusion=EditorGUILayout.Toggle("AO有効",p.AmbientOcclusion);
        p.AoIntensity=EditorGUILayout.Slider("AO強度",p.AoIntensity,0,2);
        p.AoRadius=EditorGUILayout.Slider("AO半径",p.AoRadius,.05f,2f);
        EditorGUILayout.LabelField("通常のエフェクト品質",GraphicsQualityApplier.CurrentEffectQuality.ToString());
        EditorGUILayout.LabelField("品質設定による通常AO", GraphicsQualityApplier.CurrentEffectQuality == 0 ? "有効" : "無効");
        bool aoEnabled = active && p.OverrideAo ? p.AmbientOcclusion : GraphicsQualityApplier.CurrentEffectQuality == 0;
        EditorGUILayout.LabelField("現在のAO", aoEnabled ?
            (active ? $"有効 / 強度 {p.AoIntensity:F2} / 半径 {p.AoRadius:F2}m" : "有効 / 現行設定") : "無効");
        if (active) ApplyAo();
        if (active && !(p.Chromatic || p.DepthOfField || p.Dirt || p.Fog || p.Rim || p.OverrideAo))
            EditorGUILayout.HelpBox("効果が選ばれていません。「この効果だけ試す」か上のチェックで選んでください。", MessageType.Warning);
        if (active && s_Controller.WorldCamera == null)
            EditorGUILayout.HelpBox("対象の3Dカメラを待っています。まだ効果は描画されていません。", MessageType.Warning);
        if (active && p.DepthOfField)
            EditorGUILayout.HelpBox(s_Controller.FocusEnd > 0 ? $"DOF：対象の奥端 {s_Controller.FocusEnd:F1}m より後方をぼかします。" : "DOF：待機中。宇宙人と会話するか、卓でゲームを開始してください。", MessageType.None);
        if (active && p.Dirt)
        {
            var bloom = VolumeManager.instance.stack.GetComponent<Bloom>();
            bool bloomEnabled = bloom != null && bloom.IsActive() && bloom.intensity.value > 0;
            EditorGUILayout.HelpBox(s_Controller.DirtWeight > 0 && bloomEnabled && p.DirtIntensity > 0 ?
                $"Dirt：描画条件成立。緑化係数 {s_Controller.DirtWeight:F2}、Bloom強度 {bloom.intensity.value:F2}。明るい光源を暗い背景に重ねると見えます。" :
                "Dirt：現在は描画なし。強度0、ホームの段階4、ホーム以外、またはBloom無効時は消えます。", MessageType.None);
        }
        if (active && p.Rim)
        {
            int visible = 0;
            foreach (var owned in s_Owned) if (owned is ScreenEffectsFeature effects) visible += effects.VisibleRimCount;
            EditorGUILayout.LabelField("輪郭光の追加パス候補（画角内）", visible.ToString());
        }
        if (active && p.Fog)
        {
            var ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
            bool atHome = StartSceneManager.Instance != null && StartSceneManager.Instance.LandingOnMyPlanet &&
                ui != null && !ui.IsAtCasinoPlanet && !ui.IsMovingToPlanet;
            EditorGUILayout.HelpBox(atHome && s_Controller.FogWeight > 0 ? "Fog：未解放範囲だけに適用。境界の外側が見える方向で比較してください。" : "Fog：現在は適用なし。ホームの未解放範囲があるときだけ有効です。", MessageType.None);
        }
        if(s_Controller!=null)
        {
            EditorGUILayout.HelpBox(s_Controller.Status,MessageType.None);
            EditorGUILayout.LabelField("ピントを保つ奥端",s_Controller.FocusEnd.ToString("F2"));
            EditorGUILayout.LabelField("CPUフレーム時間（ms）",s_Controller.CpuFrameMilliseconds > 0 ? s_Controller.CpuFrameMilliseconds.ToString("F2") : "未取得");
            EditorGUILayout.LabelField("GPUフレーム時間（ms）",s_Controller.GpuFrameMilliseconds > 0 ? s_Controller.GpuFrameMilliseconds.ToString("F2") : "未取得（Profilerで確認）");
        }
        EditorGUILayout.LabelField("画面効果の描画時間はProfilerの「画面効果比較」で確認できます。");
    }
}
