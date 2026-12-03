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
    /// Kenney Input Prompts の PNG から、TMP Sprite Asset とそのアトラスを作り直す。
    ///
    /// 詰める絵は <see cref="InputPromptIconSetSO"/> の対応表から機械的に決まる。
    /// 対応表にキーを足したらこのメニューを1回叩けば追随する。
    ///
    /// ⚠️ 生成物の m_Version を空にしないこと。TMP_SpriteAsset は material があって version が
    ///    空だと UpgradeSpriteAsset() を走らせ、空の spriteInfoList から表を作り直したうえで
    ///    **その空の状態をディスクへ保存する**。スプライトが全部消える。
    /// </summary>
    public static class InputPromptSpriteAssetBuilder
    {
        const string IconSetPath = "Assets/SOdata/InputPrompt/InputPromptIconSet.asset";
        const string OutputDir = "Assets/Fonts/InputPrompts";
        const string KenneyRoot = "Assets/kenney_input-prompts_1.5";

        const int IconSize = 64;   // Kenney Default の実寸
        const int Padding = 2;

        [MenuItem("Tools/Input Prompts/Sprite Asset を再生成")]
        public static void Rebuild()
        {
            var iconSet = AssetDatabase.LoadAssetAtPath<InputPromptIconSetSO>(IconSetPath);
            if (iconSet == null)
            {
                Debug.LogError($"[InputPrompts] 定義アセットが見つかりません: {IconSetPath}");
                return;
            }

            Directory.CreateDirectory(Path.Combine(ProjectRoot, OutputDir));

            // ⚠️ HintGlyphName は対応表を通らない直接指定なので、ここで拾わないとアトラスに入らない。
            //    入っていない名前を指定すると実行時に無言でヒント行が消える。
            var extra = CollectQuestHintGlyphNames();

            // キーボード側は Flairs（行頭の印）も同じアトラスへ入れる
            var kbm = BuildOne(
                "KenneyInputKBM Sprites",
                iconSet.EnumerateKeyboardAtlasGlyphNames().Concat(extra),
                new[] { $"{KenneyRoot}/Keyboard & Mouse/Default", $"{KenneyRoot}/Flairs/Default" });

            var pad = BuildOne(
                "KenneyInputXbox Sprites",
                iconSet.EnumerateGamepadAtlasGlyphNames(),
                new[] { $"{KenneyRoot}/Xbox Series/Default" });

            var playStation = BuildOne(
                "KenneyInputPlayStation Sprites",
                iconSet.EnumeratePlayStationAtlasGlyphNames(),
                new[] { $"{KenneyRoot}/PlayStation Series/Default" });

            var switchPad = BuildOne(
                "KenneyInputSwitch Sprites",
                iconSet.EnumerateSwitchAtlasGlyphNames(),
                new[] { $"{KenneyRoot}/Nintendo Switch/Default" });

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // ⚠️ 生成したアセットを定義SOへ書き戻すこと。
            //    .asset を消してから再生成すると新しい GUID で作られ、SO の参照が
            //    Missing のまま残る。そうなると入力アイコンもクエストの印も
            //    エラーひとつ出さずに消える（null は空文字を返すだけなので気づけない）。
            WriteBackReferences(iconSet, kbm.asset, pad.asset, playStation.asset, switchPad.asset);

            AssetDatabase.SaveAssets();

            if (kbm.ok && pad.ok && playStation.ok && switchPad.ok)
                Debug.Log("[InputPrompts] Sprite Asset を再生成しました。");
            else Debug.LogWarning("[InputPrompts] 再生成しましたが、取り込めなかった絵があります（上の警告参照）。");
        }

        /// <summary>
        /// クエスト定義が直接指定しているグリフ名を集める（対応表を通らない経路のため）。
        /// </summary>
        static IEnumerable<string> CollectQuestHintGlyphNames()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:TutorialQuestSetSO"))
            {
                var set = AssetDatabase.LoadAssetAtPath<TutorialQuestSetSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (set == null || set.Quests == null) continue;

                foreach (var q in set.Quests)
                    if (q != null && !string.IsNullOrEmpty(q.HintGlyphName))
                        yield return q.HintGlyphName;
            }
        }

        /// <summary>
        /// 生成したアセットを定義SOへ結び直す。既に同じものが入っていれば何もしない。
        /// </summary>
        static void WriteBackReferences(
            InputPromptIconSetSO iconSet,
            TMP_SpriteAsset keyboard,
            TMP_SpriteAsset gamepad,
            TMP_SpriteAsset playStation,
            TMP_SpriteAsset switchPad)
        {
            var so = new SerializedObject(iconSet);
            var kbProp = so.FindProperty("m_KeyboardSprites");
            var padProp = so.FindProperty("m_GamepadSprites");
            var playStationProp = so.FindProperty("m_PlayStationSprites");
            var switchProp = so.FindProperty("m_SwitchSprites");
            if (kbProp == null || padProp == null || playStationProp == null || switchProp == null)
            {
                Debug.LogError("[InputPrompts] 定義SOのフィールド名が変わっています。書き戻せません。");
                return;
            }

            bool changed = false;
            if (keyboard != null && kbProp.objectReferenceValue != keyboard) { kbProp.objectReferenceValue = keyboard; changed = true; }
            if (gamepad != null && padProp.objectReferenceValue != gamepad) { padProp.objectReferenceValue = gamepad; changed = true; }
            if (playStation != null && playStationProp.objectReferenceValue != playStation) { playStationProp.objectReferenceValue = playStation; changed = true; }
            if (switchPad != null && switchProp.objectReferenceValue != switchPad) { switchProp.objectReferenceValue = switchPad; changed = true; }

            if (!changed) return;

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(iconSet);
            Debug.LogWarning("[InputPrompts] 定義SOの参照を張り直しました（生成物のGUIDが変わっていました）。");
        }

        static (bool ok, TMP_SpriteAsset asset) BuildOne(string assetName, IEnumerable<string> glyphNames, string[] sourceDirs)
        {
            // 重複を潰して安定した順序にする（アトラスの並びが毎回変わると差分が無意味に膨らむ）
            List<string> names = glyphNames
                .Where(n => !string.IsNullOrEmpty(n))
                .Distinct()
                .OrderBy(n => n, System.StringComparer.Ordinal)
                .ToList();

            // 元 PNG を探す
            var found = new List<(string name, string path)>();
            var missing = new List<string>();
            foreach (string n in names)
            {
                string hit = sourceDirs
                    .Select(d => Path.Combine(ProjectRoot, d, n + ".png"))
                    .FirstOrDefault(File.Exists);

                if (hit == null) missing.Add(n);
                else found.Add((n, hit));
            }

            if (missing.Count > 0)
            {
                Debug.LogWarning($"[InputPrompts] {assetName}: 対応表に在るのに元PNGが無い絵が {missing.Count} 件あります。" +
                                 "この操作は文字表記へ退避します → " + string.Join(", ", missing));
            }
            if (found.Count == 0)
            {
                Debug.LogError($"[InputPrompts] {assetName}: 詰める絵が1枚もありません。中止します。");
                return (false, null);
            }

            // ⚠️ 列数は「2の冪へ丸めた幅」から逆算すること。
            //    先に ceil(sqrt(枚数)) で列を決めてから幅を丸めると、幅だけ広がって列が増えず
            //    高さも同じだけ丸められる。実測で 97枚が 1024x1024（空白57%）になっていたが、
            //    幅から逆算すれば 15列7行 = 1024x512 に収まる（空白14%・VRAM半分）。
            const int cell = IconSize + Padding * 2;
            int width = NextPowerOfTwo(Mathf.CeilToInt(Mathf.Sqrt(found.Count)) * cell);
            int cols = Mathf.Max(1, width / cell);
            int rows = Mathf.CeilToInt((float)found.Count / cols);
            int height = NextPowerOfTwo(rows * cell);

            var atlas = new Texture2D(width, height, TextureFormat.RGBA32, false);
            atlas.SetPixels32(new Color32[width * height]);

            var rects = new List<RectInt>(found.Count);
            var tmp = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            int skipped = 0;
            for (int i = 0; i < found.Count; i++)
            {
                if (!tmp.LoadImage(File.ReadAllBytes(found[i].path)) ||
                    tmp.width != IconSize || tmp.height != IconSize)
                {
                    // ⚠️ 飛ばした分も rects に空を積むこと。名前と矩形は位置で対応させている。
                    Debug.LogWarning($"[InputPrompts] {found[i].name} は {IconSize}x{IconSize} ではないので飛ばします。");
                    rects.Add(new RectInt(0, 0, 0, 0));
                    skipped++;
                    continue;
                }

                int col = i % cols, row = i / cols;
                int x = col * cell + Padding;
                int y = height - (row + 1) * cell + Padding;
                atlas.SetPixels32(x, y, IconSize, IconSize, tmp.GetPixels32());
                rects.Add(new RectInt(x, y, IconSize, IconSize));
            }
            atlas.Apply(false, false);

            string texPath = $"{OutputDir}/{assetName} Atlas.png";
            File.WriteAllBytes(Path.Combine(ProjectRoot, texPath), atlas.EncodeToPNG());
            Object.DestroyImmediate(atlas);
            Object.DestroyImmediate(tmp);
            AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
            if (!ConfigureAtlasImporter(texPath, Mathf.Max(width, height)))
                return (false, null);

            var atlasTex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            var sa = WriteSpriteAsset(assetName, atlasTex, found.Select(f => f.name).ToList(), rects);

            Debug.Log($"[InputPrompts] {assetName}: {found.Count - skipped} 枚 / アトラス {width}x{height}"
                      + (skipped > 0 ? $"（サイズ違いで {skipped} 枚を除外）" : string.Empty));

            // 飛ばした絵も「参照されるのに出ない」ので、成功として扱わない
            return (missing.Count == 0 && skipped == 0, sa);
        }

        static bool ConfigureAtlasImporter(string texPath, int maxSize)
        {
            var imp = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (imp == null)
            {
                Debug.LogError($"[InputPrompts] アトラスのインポータを取得できません: {texPath}");
                return false;
            }
            imp.textureType = TextureImporterType.Default;
            imp.spriteImportMode = SpriteImportMode.None;
            imp.alphaIsTransparency = true;
            imp.mipmapEnabled = false;
            imp.filterMode = FilterMode.Bilinear;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.maxTextureSize = Mathf.Max(512, Mathf.NextPowerOfTwo(maxSize));

            // ⚠️ BC7 は非可逆。64px のキーキャップでは劣化はまず見えないが、
            //    絵柄を差し替えたときは一度目視すること。戻すならここを Uncompressed にする。
            var standalone = new TextureImporterPlatformSettings
            {
                name = "Standalone",
                overridden = true,
                maxTextureSize = imp.maxTextureSize,
                format = TextureImporterFormat.BC7,
                textureCompression = TextureImporterCompression.CompressedHQ,
                crunchedCompression = false,
            };
            imp.SetPlatformTextureSettings(standalone);
            imp.textureCompression = TextureImporterCompression.CompressedHQ;
            imp.SaveAndReimport();
            return true;
        }

        static TMP_SpriteAsset WriteSpriteAsset(string assetName, Texture2D atlasTex, List<string> names, List<RectInt> rects)
        {
            string soPath = $"{OutputDir}/{assetName}.asset";
            var sa = AssetDatabase.LoadAssetAtPath<TMP_SpriteAsset>(soPath);
            bool isNew = sa == null;
            if (isNew) sa = ScriptableObject.CreateInstance<TMP_SpriteAsset>();

            sa.name = assetName;
            sa.spriteSheet = atlasTex;
            SetPrivate(sa, "m_Version", "1.1.0");
            SetPrivate(sa, "m_FaceInfo", new FaceInfo
            {
                familyName = assetName,
                pointSize = IconSize,
                scale = 1f,
                lineHeight = IconSize,
                ascentLine = IconSize,
                baseline = 0f,
                descentLine = 0f,
            });

            var glyphs = new List<TMP_SpriteGlyph>();
            var chars = new List<TMP_SpriteCharacter>();
            for (int i = 0; i < names.Count; i++)
            {
                if (rects[i].width == 0) continue;   // 取り込めなかったもの

                var g = new TMP_SpriteGlyph
                {
                    index = (uint)glyphs.Count,
                    metrics = new GlyphMetrics(IconSize, IconSize, 0f, IconSize * 0.88f, IconSize * 1.06f),
                    glyphRect = new GlyphRect(rects[i].x, rects[i].y, rects[i].width, rects[i].height),
                    scale = 1f,
                    atlasIndex = 0,
                };
                glyphs.Add(g);
                chars.Add(new TMP_SpriteCharacter(0xFFFE, g) { name = names[i], scale = 1f });
            }
            SetPrivate(sa, "m_GlyphTable", glyphs);
            SetPrivate(sa, "m_SpriteCharacterTable", chars);

            if (isNew) AssetDatabase.CreateAsset(sa, soPath);

            // マテリアルは作り直さず、既にあるものを使い回す（参照を切らないため）。
            // ⚠️ まず m_Material が実際に指しているものを見ること。サブアセットだけを探すと、
            //    外部の .mat を指している場合に「見つからない」と誤判定して勝手に差し替え、
            //    そのマテリアルを参照していた TMP_Text が別物を描くようになる。
            Material mat = sa.material;
            if (mat == null)
                mat = AssetDatabase.LoadAllAssetsAtPath(soPath).OfType<Material>().FirstOrDefault();
            if (mat == null)
            {
                Shader shader = Shader.Find("TextMeshPro/Sprite");
                if (shader == null)
                {
                    Debug.LogError("[InputPrompts] シェーダー TextMeshPro/Sprite が見つかりません。" +
                                   "TMP Essential Resources が未導入の可能性があります。");
                    return sa;
                }
                mat = new Material(shader) { name = assetName + " Material" };
                AssetDatabase.AddObjectToAsset(mat, sa);
            }
            mat.SetTexture(ShaderUtilities.ID_MainTex, atlasTex);
            SetPrivate(sa, "m_Material", mat);

            sa.UpdateLookupTables();
            EditorUtility.SetDirty(sa);
            EditorUtility.SetDirty(mat);
            return sa;
        }

        /// <summary>
        /// TMP_SpriteAsset の該当プロパティは setter が internal なので、裏のフィールドへ直接入れる。
        /// </summary>
        static void SetPrivate(object target, string fieldName, object value)
        {
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

            System.Type t = target.GetType();
            System.Reflection.FieldInfo f = null;
            while (t != null && f == null)
            {
                f = t.GetField(fieldName, flags);
                t = t.BaseType;
            }
            if (f == null) throw new System.Exception($"[InputPrompts] フィールドが見つかりません: {fieldName}");
            f.SetValue(target, value);
        }

        static int NextPowerOfTwo(int v)
        {
            int size = 64;
            while (size < v) size *= 2;
            return size;
        }

        static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;
    }
}
