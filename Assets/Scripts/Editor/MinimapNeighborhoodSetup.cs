using System;
using System.Collections.Generic;
using System.IO;
using SpaceCasino.UI.Minimap;
using SpaceCasino.UI.Distortion;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>周辺地図のアセット設定と固定地形の水域ベイク。地形の生成処理は呼ばない。</summary>
public static class MinimapNeighborhoodSetup
{
    const string Art = "Assets/Textures/UI/Minimap/";
    const string WaterPath = Art + "CasinoWaterMask.png";
    static readonly Color PlayerColor = new Color32(215, 255, 0, 255);

    [MenuItem("Tools/SpaceCasino/Minimap/周辺地図を設定")]
    public static void Apply()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Play Mode を停止してください。");
        var hud = UnityEngine.Object.FindFirstObjectByType<MinimapHud>(FindObjectsInactive.Include);
        if (hud == null) throw new InvalidOperationException("ミニマップのあるシーンを開いてください。");
        var casinoWater = AssetDatabase.LoadAssetAtPath<Texture2D>(WaterPath);
        if (casinoWater == null) throw new InvalidOperationException("先にカジノの水域をベイクしてください。");
        var serialized = new SerializedObject(hud);
        var bindings = serialized.FindProperty("m_Planets");
        Sprite cube = ImportIcon("cube"), alien = ImportIcon("alien"), player = ImportIcon("navigation");
        for (int i = 0; i < bindings.arraySize; i++)
        {
            var binding = bindings.GetArrayElementAtIndex(i);
            var planet = binding.FindPropertyRelative("Planet").objectReferenceValue as PlanetCtrl;
            bool home = planet != null && planet.TryGetComponent<SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetTerrainApplier>(out _);
            binding.FindPropertyRelative("HalfRangeMeters").floatValue = home ? 20f : 40f;
            if (!home) binding.FindPropertyRelative("WaterMask").objectReferenceValue = casinoWater;
            var iconSet = binding.FindPropertyRelative("IconSet").objectReferenceValue;
            if (iconSet == null) continue;
            var styles = new SerializedObject(iconSet);
            var entries = styles.FindProperty("m_Entries");
            for (int e = 0; e < entries.arraySize; e++)
            {
                var entry = entries.GetArrayElementAtIndex(e);
                var category = (MinimapCategory)entry.FindPropertyRelative("Category").intValue;
                Sprite sprite = category == MinimapCategory.Building ? cube :
                    category == MinimapCategory.Npc ? alien : category == MinimapCategory.RemotePlayer ? player : null;
                if (sprite == null) continue;
                entry.FindPropertyRelative("Sprite").objectReferenceValue = sprite;
                entry.FindPropertyRelative("Color").colorValue = Color.white;
                entry.FindPropertyRelative("SizePx").floatValue = category == MinimapCategory.RemotePlayer ? 18f : 16f;
            }
            styles.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(iconSet);
            AssetDatabase.SaveAssetIfDirty(iconSet);
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
        if (hud.TryGetComponent<UiDistortionTarget>(out var distortion)) distortion.enabled = false;

        var arrow = serialized.FindProperty("m_SelfArrow").objectReferenceValue as RectTransform;
        foreach (Transform child in arrow) child.gameObject.SetActive(false);
        if (!arrow.TryGetComponent<Image>(out var arrowImage)) arrowImage = arrow.gameObject.AddComponent<Image>();
        arrowImage.sprite = player;
        arrowImage.color = PlayerColor;
        arrowImage.raycastTarget = false;
        arrow.sizeDelta = Vector2.one * 24f;

        Transform northLabel = hud.transform.Find("View/NorthLabel");
        if (northLabel != null) northLabel.gameObject.SetActive(false);
        var disc = serialized.FindProperty("m_DiscImage").objectReferenceValue as Image;
        disc.material.SetColor("_WaterColor", new Color(0.3f, 0.72f, 0.9f, 1f).linear);
        disc.material.SetFloat("_MaskOnly", 0f);
        EditorUtility.SetDirty(disc.material);
        AssetDatabase.SaveAssetIfDirty(disc.material);

        var clip = hud.transform.Find("View/Clip") as RectTransform;
        float ratio = serialized.FindProperty("m_DiscRadiusRatio").floatValue;
        clip.sizeDelta = disc.rectTransform.rect.size * ratio;
        if (!clip.TryGetComponent<Image>(out var clipImage)) throw new InvalidOperationException("ミニマップのマスク Image がありません。");
        const string maskPath = "Assets/Shaders/UI/Minimap/MinimapClip.mat";
        var mask = AssetDatabase.LoadAssetAtPath<Material>(maskPath);
        if (mask == null)
        {
            mask = new Material(disc.material.shader) { name = "MinimapClip" };
            AssetDatabase.CreateAsset(mask, maskPath);
        }
        mask.SetFloat("_MaskOnly", 1f);
        mask.SetFloat("_DiscRadius", 1f);
        EditorUtility.SetDirty(mask);
        AssetDatabase.SaveAssetIfDirty(mask);
        clipImage.sprite = null;
        clipImage.type = Image.Type.Simple;
        clipImage.material = mask;
        EditorUtility.SetDirty(hud);
        EditorSceneManager.MarkSceneDirty(hud.gameObject.scene);
        EditorSceneManager.SaveScene(hud.gameObject.scene);
    }

    static Sprite ImportIcon(string name)
    {
        string path = Art + name + ".png";
        AssetDatabase.ImportAsset(path);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.filterMode = FilterMode.Bilinear;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    [MenuItem("Tools/SpaceCasino/Minimap/カジノの水域をベイク")]
    public static string BakeCasinoWater()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Play Mode を停止してください。");
        var hud = UnityEngine.Object.FindFirstObjectByType<MinimapHud>(FindObjectsInactive.Include);
        var bindings = new SerializedObject(hud).FindProperty("m_Planets");
        PlanetCtrl planet = null;
        for (int i = 0; i < bindings.arraySize; i++)
        {
            var candidate = bindings.GetArrayElementAtIndex(i).FindPropertyRelative("Planet").objectReferenceValue as PlanetCtrl;
            if (candidate != null && candidate.transform.Find("mdl_CasinoPlanet_Sea") != null) { planet = candidate; break; }
        }
        if (planet == null) throw new InvalidOperationException("カジノ惑星の海がありません。");
        Transform sea = planet.transform.Find("mdl_CasinoPlanet_Sea");
        Transform terrain = planet.transform.Find("mdl_CasinoPlanet_Terrain");
        if (terrain == null) throw new InvalidOperationException("カジノ惑星の地形がありません。");

        Scene preview = EditorSceneManager.NewPreviewScene();
        var meshes = new List<Mesh>();
        try
        {
            float outerRadius = 1f;
            List<MeshCollider> water = CopyColliders(sea, planet.transform, preview, meshes, ref outerRadius);
            List<MeshCollider> land = CopyColliders(terrain, planet.transform, preview, meshes, ref outerRadius);
            outerRadius += 10f;
            Physics.SyncTransforms();
            var pixels = new Color32[MinimapWaterAtlas.Width * MinimapWaterAtlas.Height];
            int count = 0;
            for (int y = 0; y < MinimapWaterAtlas.Height; y++)
            for (int x = 0; x < MinimapWaterAtlas.Width; x++)
            {
                Vector3 direction = MinimapWaterAtlas.DirectionAtPixel(x, y);
                Ray ray = new Ray(direction * outerRadius, -direction);
                float waterDistance = ClosestHit(water, ray, outerRadius);
                bool wet = waterDistance < float.PositiveInfinity && waterDistance < ClosestHit(land, ray, outerRadius);
                pixels[y * MinimapWaterAtlas.Width + x] = new Color32(wet ? (byte)255 : (byte)0, 0, 0, 255);
                if (wet) count++;
            }
            if (count == 0 || count == pixels.Length) throw new InvalidOperationException("水域ベイクが全面同色になりました。メッシュを確認してください。");
            Texture2D texture = MinimapWaterAtlas.CreateTexture(pixels);
            try { File.WriteAllBytes(WaterPath, texture.EncodeToPNG()); }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
            AssetDatabase.ImportAsset(WaterPath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(WaterPath);
            importer.sRGBTexture = false;
            importer.mipmapEnabled = false;
            importer.wrapModeU = TextureWrapMode.Repeat;
            importer.wrapModeV = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.isReadable = true;
            importer.SaveAndReimport();
            return $"水域ベイク完了: {count}/{pixels.Length} ピクセル";
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
            foreach (Mesh mesh in meshes) UnityEngine.Object.DestroyImmediate(mesh);
        }
    }

    static List<MeshCollider> CopyColliders(Transform source, Transform planet, Scene scene, List<Mesh> meshes, ref float outerRadius)
    {
        var colliders = new List<MeshCollider>();
        foreach (MeshFilter filter in source.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            var mesh = UnityEngine.Object.Instantiate(filter.sharedMesh);
            meshes.Add(mesh);
            Vector3[] vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = planet.InverseTransformPoint(filter.transform.TransformPoint(vertices[i]));
                outerRadius = Mathf.Max(outerRadius, vertices[i].magnitude);
            }
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            var go = new GameObject("水域ベイク_" + filter.name);
            SceneManager.MoveGameObjectToScene(go, scene);
            var collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            colliders.Add(collider);
        }
        return colliders;
    }

    static float ClosestHit(List<MeshCollider> colliders, Ray ray, float distance)
    {
        float closest = float.PositiveInfinity;
        foreach (MeshCollider collider in colliders)
            if (collider.Raycast(ray, out RaycastHit hit, distance)) closest = Mathf.Min(closest, hit.distance);
        return closest;
    }
}
