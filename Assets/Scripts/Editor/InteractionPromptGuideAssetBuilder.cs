using System.Collections.Generic;
using System.IO;
using System.Linq;
using SpaceCasino.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore;

namespace SpaceCasino.EditorTools
{
    /// <summary>
    /// 操作ガイド専用の入力アイコン一式を生成する。
    /// 共有アセットは変更せず、アウトライン用の透明余白を含む別アトラスへ複製する。
    /// </summary>
    public static class InteractionPromptGuideAssetBuilder
    {
        const string SourceIconSetPath = "Assets/SOdata/InputPrompt/InputPromptIconSet.asset";
        const string GuideIconSetPath = "Assets/SOdata/InputPrompt/InteractionPromptGuideIconSet.asset";
        const string OutputDirectory = "Assets/Fonts/InputPrompts/Guide";
        const string KenneyRoot = "Assets/kenney_input-prompts_1.5";
        const string ShaderName = "SpaceCasino/UI/Interaction Prompt Guide Sprite";

        const int IconSize = 64;
        const int EffectPadding = 10;
        const int CellSize = IconSize + EffectPadding * 2;

        static readonly Color GuideColor = new Color32(0xD6, 0xCF, 0xC1, 0xFF);

        [MenuItem("Tools/Input Prompts/操作ガイド専用アセットを生成")]
        static void BuildFromMenu()
        {
            InputPromptIconSetSO iconSet = BuildGuideAssets();
            if (iconSet != null)
                Selection.activeObject = iconSet;
        }

        /// <summary>
        /// 操作ガイド専用の4種のTMP Sprite Asset、外部マテリアル、定義SOを生成して返す。
        /// 生成に失敗した場合はnullを返す。Prefabへの割り当てや保存は呼び出し側が行う。
        /// </summary>
        public static InputPromptIconSetSO BuildGuideAssets()
        {
            var sourceIconSet = AssetDatabase.LoadAssetAtPath<InputPromptIconSetSO>(SourceIconSetPath);
            if (sourceIconSet == null)
            {
                Debug.LogError($"[操作ガイド] 元の入力アイコン定義が見つかりません: {SourceIconSetPath}");
                return null;
            }

            Shader shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogError($"[操作ガイド] 専用スプライトシェーダーが見つかりません: {ShaderName}");
                return null;
            }

            Directory.CreateDirectory(Path.Combine(ProjectRoot, OutputDirectory));

            SpriteBuildResult keyboard = BuildOne(
                "InteractionGuideInputKBM Sprites",
                sourceIconSet.EnumerateKeyboardAtlasGlyphNames(),
                new[] { $"{KenneyRoot}/Keyboard & Mouse/Default", $"{KenneyRoot}/Flairs/Default" },
                shader);
            SpriteBuildResult xbox = BuildOne(
                "InteractionGuideInputXbox Sprites",
                sourceIconSet.EnumerateGamepadAtlasGlyphNames(),
                new[] { $"{KenneyRoot}/Xbox Series/Default" },
                shader);
            SpriteBuildResult playStation = BuildOne(
                "InteractionGuideInputPlayStation Sprites",
                sourceIconSet.EnumeratePlayStationAtlasGlyphNames(),
                new[] { $"{KenneyRoot}/PlayStation Series/Default" },
                shader);
            SpriteBuildResult switchPad = BuildOne(
                "InteractionGuideInputSwitch Sprites",
                sourceIconSet.EnumerateSwitchAtlasGlyphNames(),
                new[] { $"{KenneyRoot}/Nintendo Switch/Default" },
                shader);

            if (!keyboard.Succeeded || !xbox.Succeeded || !playStation.Succeeded || !switchPad.Succeeded)
            {
                Debug.LogError("[操作ガイド] 専用入力アイコンの生成に失敗しました。上のエラーを確認してください。");
                return null;
            }

            InputPromptIconSetSO guideIconSet = CreateOrUpdateIconSet(
                sourceIconSet,
                keyboard.Asset,
                xbox.Asset,
                playStation.Asset,
                switchPad.Asset);

            AssetDatabase.SaveAssetIfDirty(guideIconSet);
            Debug.Log($"[操作ガイド] 専用入力アイコンを生成しました: {GuideIconSetPath}");
            return guideIconSet;
        }

        static SpriteBuildResult BuildOne(
            string assetName,
            IEnumerable<string> glyphNames,
            string[] sourceDirectories,
            Shader shader)
        {
            List<string> names = glyphNames
                .Where(name => !string.IsNullOrEmpty(name))
                .Distinct()
                .OrderBy(name => name, System.StringComparer.Ordinal)
                .ToList();

            var sources = new List<(string Name, string Path)>();
            var missing = new List<string>();
            for (int i = 0; i < names.Count; i++)
            {
                string glyphName = names[i];
                string sourcePath = sourceDirectories
                    .Select(directory => Path.Combine(ProjectRoot, directory, glyphName + ".png"))
                    .FirstOrDefault(File.Exists);
                if (sourcePath == null) missing.Add(glyphName);
                else sources.Add((glyphName, sourcePath));
            }

            if (missing.Count > 0)
            {
                Debug.LogError($"[操作ガイド] {assetName}: 元PNGがないグリフがあります: " +
                               string.Join(", ", missing));
                return SpriteBuildResult.Failed;
            }
            if (sources.Count == 0)
            {
                Debug.LogError($"[操作ガイド] {assetName}: 生成対象のグリフがありません。");
                return SpriteBuildResult.Failed;
            }

            int atlasWidth = NextPowerOfTwo(Mathf.CeilToInt(Mathf.Sqrt(sources.Count)) * CellSize);
            int columns = Mathf.Max(1, atlasWidth / CellSize);
            int rows = Mathf.CeilToInt((float)sources.Count / columns);
            int atlasHeight = NextPowerOfTwo(rows * CellSize);

            var atlas = new Texture2D(atlasWidth, atlasHeight, TextureFormat.RGBA32, false);
            atlas.SetPixels32(new Color32[atlasWidth * atlasHeight]);
            var sourceTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var glyphRects = new List<RectInt>(sources.Count);

            try
            {
                for (int i = 0; i < sources.Count; i++)
                {
                    if (!sourceTexture.LoadImage(File.ReadAllBytes(sources[i].Path)) ||
                        sourceTexture.width != IconSize || sourceTexture.height != IconSize)
                    {
                        Debug.LogError($"[操作ガイド] {sources[i].Name} は {IconSize}x{IconSize} ではありません。");
                        return SpriteBuildResult.Failed;
                    }

                    int column = i % columns;
                    int row = i / columns;
                    int cellX = column * CellSize;
                    int cellY = atlasHeight - (row + 1) * CellSize;
                    atlas.SetPixels32(
                        cellX + EffectPadding,
                        cellY + EffectPadding,
                        IconSize,
                        IconSize,
                        sourceTexture.GetPixels32());
                    glyphRects.Add(new RectInt(cellX, cellY, CellSize, CellSize));
                }

                atlas.Apply(false, false);
                string texturePath = $"{OutputDirectory}/{assetName} Atlas.png";
                File.WriteAllBytes(Path.Combine(ProjectRoot, texturePath), atlas.EncodeToPNG());
                AssetDatabase.ImportAsset(texturePath, ImportAssetOptions.ForceUpdate);
                if (!ConfigureAtlasImporter(texturePath, Mathf.Max(atlasWidth, atlasHeight)))
                    return SpriteBuildResult.Failed;

                Texture2D importedAtlas = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
                TMP_SpriteAsset spriteAsset = WriteSpriteAsset(
                    assetName,
                    importedAtlas,
                    sources.Select(source => source.Name).ToList(),
                    glyphRects,
                    shader);

                Debug.Log($"[操作ガイド] {assetName}: {sources.Count}枚 / {atlasWidth}x{atlasHeight} / 余白{EffectPadding}px");
                return spriteAsset != null
                    ? new SpriteBuildResult(true, spriteAsset)
                    : SpriteBuildResult.Failed;
            }
            finally
            {
                Object.DestroyImmediate(atlas);
                Object.DestroyImmediate(sourceTexture);
            }
        }

        static bool ConfigureAtlasImporter(string texturePath, int maxSize)
        {
            if (!(AssetImporter.GetAtPath(texturePath) is TextureImporter importer))
            {
                Debug.LogError($"[操作ガイド] アトラスのインポーターを取得できません: {texturePath}");
                return false;
            }

            importer.textureType = TextureImporterType.Default;
            importer.spriteImportMode = SpriteImportMode.None;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.maxTextureSize = Mathf.Max(512, Mathf.NextPowerOfTwo(maxSize));
            importer.textureCompression = TextureImporterCompression.Uncompressed;

            var standalone = new TextureImporterPlatformSettings
            {
                name = "Standalone",
                overridden = true,
                maxTextureSize = importer.maxTextureSize,
                format = TextureImporterFormat.RGBA32,
                textureCompression = TextureImporterCompression.Uncompressed,
                crunchedCompression = false,
            };
            importer.SetPlatformTextureSettings(standalone);
            importer.SaveAndReimport();
            return true;
        }

        static TMP_SpriteAsset WriteSpriteAsset(
            string assetName,
            Texture2D atlas,
            List<string> names,
            List<RectInt> rects,
            Shader shader)
        {
            string assetPath = $"{OutputDirectory}/{assetName}.asset";
            TMP_SpriteAsset spriteAsset = AssetDatabase.LoadAssetAtPath<TMP_SpriteAsset>(assetPath);
            bool isNew = spriteAsset == null;
            if (isNew) spriteAsset = ScriptableObject.CreateInstance<TMP_SpriteAsset>();

            spriteAsset.name = assetName;
            spriteAsset.spriteSheet = atlas;
            SetPrivate(spriteAsset, "m_Version", "1.1.0");
            SetPrivate(spriteAsset, "m_FaceInfo", new FaceInfo
            {
                familyName = assetName,
                pointSize = IconSize,
                scale = 1f,
                lineHeight = IconSize,
                ascentLine = IconSize,
                baseline = 0f,
                descentLine = 0f,
            });

            var glyphs = new List<TMP_SpriteGlyph>(names.Count);
            var characters = new List<TMP_SpriteCharacter>(names.Count);
            for (int i = 0; i < names.Count; i++)
            {
                var glyph = new TMP_SpriteGlyph
                {
                    index = (uint)i,
                    metrics = new GlyphMetrics(
                        CellSize,
                        CellSize,
                        -EffectPadding,
                        IconSize * 0.88f + EffectPadding,
                        IconSize * 1.06f),
                    glyphRect = new GlyphRect(rects[i].x, rects[i].y, rects[i].width, rects[i].height),
                    scale = 1f,
                    atlasIndex = 0,
                };
                glyphs.Add(glyph);
                characters.Add(new TMP_SpriteCharacter(0xFFFE, glyph) { name = names[i], scale = 1f });
            }
            SetPrivate(spriteAsset, "m_GlyphTable", glyphs);
            SetPrivate(spriteAsset, "m_SpriteCharacterTable", characters);

            if (isNew) AssetDatabase.CreateAsset(spriteAsset, assetPath);

            Material material = CreateOrUpdateMaterial(assetName, atlas, shader);
            if (material == null) return null;
            SetPrivate(spriteAsset, "m_Material", material);

            spriteAsset.UpdateLookupTables();
            EditorUtility.SetDirty(spriteAsset);
            AssetDatabase.SaveAssetIfDirty(material);
            AssetDatabase.SaveAssetIfDirty(spriteAsset);
            return spriteAsset;
        }

        static Material CreateOrUpdateMaterial(string assetName, Texture2D atlas, Shader shader)
        {
            string materialPath = $"{OutputDirectory}/{assetName} Material.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            bool isNew = material == null;
            if (isNew)
            {
                material = new Material(shader) { name = assetName + " Material" };
                material.SetColor("_OutlineColor", new Color(0f, 0f, 0f, 0.9f));
                material.SetFloat("_OutlineWidth", 1f);
                material.SetColor("_HaloColor", new Color(0f, 0f, 0f, 0.45f));
                material.SetFloat("_HaloWidth", 1.75f);
                material.SetFloat("_HaloSoftness", 0.25f);
                material.SetFloat("_EffectPadding", EffectPadding);
                AssetDatabase.CreateAsset(material, materialPath);
            }
            else if (material.shader != shader)
            {
                material.shader = shader;
            }

            material.SetTexture(ShaderUtilities.ID_MainTex, atlas);
            EditorUtility.SetDirty(material);
            return material;
        }

        static InputPromptIconSetSO CreateOrUpdateIconSet(
            InputPromptIconSetSO source,
            TMP_SpriteAsset keyboard,
            TMP_SpriteAsset xbox,
            TMP_SpriteAsset playStation,
            TMP_SpriteAsset switchPad)
        {
            InputPromptIconSetSO guide = AssetDatabase.LoadAssetAtPath<InputPromptIconSetSO>(GuideIconSetPath);
            bool isNew = guide == null;
            if (isNew)
            {
                guide = ScriptableObject.CreateInstance<InputPromptIconSetSO>();
                EditorUtility.CopySerialized(source, guide);
                guide.name = "InteractionPromptGuideIconSet";
                AssetDatabase.CreateAsset(guide, GuideIconSetPath);
            }

            var serialized = new SerializedObject(guide);
            serialized.FindProperty("m_KeyboardSprites").objectReferenceValue = keyboard;
            serialized.FindProperty("m_GamepadSprites").objectReferenceValue = xbox;
            serialized.FindProperty("m_PlayStationSprites").objectReferenceValue = playStation;
            serialized.FindProperty("m_SwitchSprites").objectReferenceValue = switchPad;
            if (isNew)
            {
                serialized.FindProperty("m_InlineSizePercent").floatValue = 100f;
                serialized.FindProperty("m_InlineVerticalOffsetEm").floatValue = 0f;
                serialized.FindProperty("m_StandaloneSizePercent").floatValue = 100f;
                serialized.FindProperty("m_IconColor").colorValue = GuideColor;
                serialized.FindProperty("m_MarkColor").colorValue = GuideColor;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(guide);
            return guide;
        }

        static void SetPrivate(object target, string fieldName, object value)
        {
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

            System.Type type = target.GetType();
            System.Reflection.FieldInfo field = null;
            while (type != null && field == null)
            {
                field = type.GetField(fieldName, flags);
                type = type.BaseType;
            }

            if (field == null)
                throw new System.Exception($"[操作ガイド] フィールドが見つかりません: {fieldName}");
            field.SetValue(target, value);
        }

        static int NextPowerOfTwo(int value)
        {
            int size = 64;
            while (size < value) size *= 2;
            return size;
        }

        static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

        readonly struct SpriteBuildResult
        {
            public static readonly SpriteBuildResult Failed = new SpriteBuildResult(false, null);

            public readonly bool Succeeded;
            public readonly TMP_SpriteAsset Asset;

            public SpriteBuildResult(bool succeeded, TMP_SpriteAsset asset)
            {
                Succeeded = succeeded;
                Asset = asset;
            }
        }
    }
}
