#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// レトロダイアログのクローム構造を検査・修復するエディタツール。
/// 対象 = 直下に「PanelFrame」子を持つ全 GameObject（シーン＋プレハブ横断）。
/// - Audit: 基準構造への適合を検査して不適合を一覧レポート（読み取り専用）
/// - Backfill: Panel系で Screen 子が無いものへ Screen 追加＋ScanLines 調整（冪等）
/// </summary>
public static class RetroDialogAuditor
{
    // 基準クローム値（本指示書のバリアントA/Bと同値）
    static readonly Color PanelBg = Hex(0x161007, 0.96f);
    static readonly Color ButtonBg = Hex(0xFFFFFF, 1.00f);
    static readonly Color FrameCol = Hex(0xFFB45E, 0.50f);
    static readonly Color ScreenCol = new Color(0.078f, 0.059f, 0.035f, 1f);

    const float ScanAlpha = 0.15f;
    const float ColorTol = 0.02f;
    const float ScreenTol = 0.06f;
    const string ScanLinesPath = "Assets/Textures/RetroUI/ScanLines.png";

    // 改変禁止の基準テンプレートは検査・バックフィルとも対象外にする。
    // ItemSlider はダイアログではなく HUD 部品（グライム付き別スタイル・ルート Image なし構成が意図）。
    static readonly HashSet<string> Exempt = new HashSet<string> { "BuildDialogue", "ItemSlider" };

    enum Variant
    {
        Panel,
        Button,
        Unknown,
    }

    [MenuItem("Tools/Retro UI/Audit Dialog Chrome")]
    static void AuditAll()
    {
        int total = 0;
        int invalid = 0;
        var report = new List<string>();

        ForEachTargetAsset(true, (assetPath, roots) =>
        {
            foreach (var chrome in FindChromeRoots(roots, assetPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)))
            {
                total++;
                var failures = AuditOne(chrome);
                if (failures.Count == 0) continue;

                invalid++;
                foreach (var failure in failures)
                    report.Add($"{assetPath} :: {HierarchyPath(chrome)} : {failure}");
            }

            return false;
        });

        foreach (var line in report)
            Debug.LogWarning($"[RetroAudit] {line}");

        Debug.Log($"[RetroAudit] 検査完了。対象 {total} / 適合 {total - invalid} / 不適合 {invalid}");
    }

    [MenuItem("Tools/Retro UI/Backfill Screen (Panel variant)")]
    static void BackfillAll()
    {
        if (!EditorUtility.DisplayDialog(
                "Screen バックフィル",
                "Panel系クロームに Screen（暗い内側画面）を追加します。事前にVCSでコミット推奨。実行しますか？",
                "実行",
                "中止"))
            return;

        int added = 0;
        ForEachTargetAsset(false, (assetPath, roots) =>
        {
            bool dirty = false;
            foreach (var chrome in FindChromeRoots(roots, assetPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)))
            {
                if (!BackfillOne(chrome)) continue;

                added++;
                dirty = true;
            }

            if (dirty)
                Debug.Log($"[RetroBackfill] {assetPath}: 変更あり");

            return dirty;
        });

        AssetDatabase.SaveAssets();
        Debug.Log($"[RetroBackfill] 完了。Screen 追加 {added} 件。続けて Audit を実行して不適合ゼロを確認すること。");
    }

    /// <summary>
    /// Assets/Prefabs 配下のプレハブ、次いで Assets/Scenes 直下のシーンを処理する。
    /// processor が true を返した場合のみ、編集用に開いたアセットを保存する。
    /// </summary>
    static void ForEachTargetAsset(bool readOnly, Func<string, GameObject[], bool> processor)
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var probe = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (probe == null || !ContainsPanelFrame(probe.transform)) continue;

            if (readOnly)
            {
                processor(path, new[] { probe });
                continue;
            }

            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (processor(path, new[] { root }))
                    PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        foreach (var guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets/Scenes" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            if (!processor(path, scene.GetRootGameObjects())) continue;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
    }

    static bool ContainsPanelFrame(Transform root) =>
        root.GetComponentsInChildren<Transform>(true).Any(transform => transform.name == "PanelFrame");

    /// <summary>直下に PanelFrame 子を持つクロームルートを列挙する。</summary>
    static List<Transform> FindChromeRoots(GameObject[] roots, bool skipPrefabInstances)
    {
        var results = new List<Transform>();
        foreach (var root in roots)
        {
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child.name != "PanelFrame" || child.parent == null) continue;

                var owner = child.parent;
                if (Exempt.Contains(owner.name)) continue;
                if (skipPrefabInstances && PrefabUtility.IsPartOfPrefabInstance(owner.gameObject)) continue;
                if (!results.Contains(owner)) results.Add(owner);
            }
        }

        return results;
    }

    static Variant Classify(Transform root)
    {
        if (!root.TryGetComponent<Image>(out var image)) return Variant.Unknown;
        if (Approx(image.color, PanelBg, ColorTol)) return Variant.Panel;
        if (Approx(image.color, ButtonBg, ColorTol)) return Variant.Button;
        return Variant.Unknown;
    }

    /// <summary>1クロームを基準構造と照合し、不適合メッセージを返す。</summary>
    static List<string> AuditOne(Transform root)
    {
        var failures = new List<string>();

        if (root.GetComponents<Component>().Any(component => component == null))
            failures.Add("不明なスクリプトが残っている");

        if (!root.TryGetComponent<Image>(out var image))
        {
            failures.Add("ルートに Image が無い");
            return failures;
        }

        if (image.type != Image.Type.Sliced)
            failures.Add($"ルート Image.type が Sliced でない ({image.type})");
        if (image.sprite == null || image.sprite.name != "UISprite")
            failures.Add("ルート sprite が UISprite でない");
        if (image.material != null && image.material != image.defaultMaterial)
            failures.Add("ルートに独自マテリアルが刺さっている");

        var variant = Classify(root);
        if (variant == Variant.Unknown)
        {
            failures.Add($"ルート色が基準色（Panel/Button）と不一致＝分類不能 ({image.color})");
            return failures;
        }

        var frame = root.Find("PanelFrame");
        if (frame == null)
        {
            failures.Add("PanelFrame が無い");
            return failures;
        }

        if (frame.GetSiblingIndex() != 0)
            failures.Add($"PanelFrame が index0 でない ({frame.GetSiblingIndex()})");
        CheckImage(frame, Image.Type.Sliced, "UISprite", FrameCol, ColorTol, failures, "PanelFrame");
        CheckFullStretch(frame, failures, "PanelFrame");

        var screen = root.Find("Screen");
        var scanLines = root.Find("ScanLines");

        if (variant == Variant.Panel)
        {
            AuditPanel(screen, scanLines, failures);
        }
        else
        {
            if (screen != null) failures.Add("Button系なのに Screen がある");
            if (scanLines != null) failures.Add("Button系なのに ScanLines がある");
        }

        foreach (var legacy in new[] { "CreamWindow", "GrimeVignette", "DustScratches" })
        {
            if (root.Find(legacy) != null)
                failures.Add($"旧クローム残骸 {legacy} が残っている");
        }

        return failures;
    }

    static void AuditPanel(Transform screen, Transform scanLines, List<string> failures)
    {
        if (screen == null)
        {
            failures.Add("Panel系なのに Screen が無い（バックフィル未適用）");
        }
        else
        {
            if (screen.GetSiblingIndex() != 1)
                failures.Add($"Screen が index1 でない ({screen.GetSiblingIndex()})");
            CheckImage(screen, Image.Type.Sliced, "UISprite", ScreenCol, ScreenTol, failures, "Screen");
            CheckUniformInset(screen, 4f, 10f, failures, "Screen");

            if (screen.TryGetComponent<Image>(out var screenImage) && !Mathf.Approximately(screenImage.color.a, 1f))
                failures.Add($"Screen の alpha が 1.00 でない ({screenImage.color.a:F2})");
        }

        if (scanLines == null)
        {
            failures.Add("Panel系なのに ScanLines が無い");
            return;
        }

        if (scanLines.GetSiblingIndex() != 2)
            failures.Add($"ScanLines が index2 でない ({scanLines.GetSiblingIndex()})");
        if (scanLines.TryGetComponent<Image>(out var scanImage))
        {
            if (scanImage.type != Image.Type.Tiled)
                failures.Add("ScanLines が Tiled でない");
            if (scanImage.sprite == null || scanImage.sprite.name != "ScanLines")
                failures.Add("ScanLines の sprite が ScanLines でない");
            if (Mathf.Abs(scanImage.color.a - ScanAlpha) > ColorTol)
                failures.Add($"ScanLines の alpha が {ScanAlpha} でない ({scanImage.color.a:F2})");
        }
        else
        {
            failures.Add("ScanLines に Image が無い");
        }

        if (screen != null && !SameOffsets(screen, scanLines))
            failures.Add("ScanLines のインセットが Screen と一致しない");
    }

    /// <summary>Panel系で Screen 未適用のクロームを補完し、変更時だけ true を返す。</summary>
    static bool BackfillOne(Transform root)
    {
        if (Classify(root) != Variant.Panel || root.Find("Screen") != null) return false;

        var rectTransform = (RectTransform)root;
        float shortSide = Mathf.Min(rectTransform.rect.width, rectTransform.rect.height);
        float inset = shortSide >= 200f ? 8f : 6f;

        var screen = NewStretchImage(
            root,
            "Screen",
            UISpriteBuiltin(),
            Image.Type.Sliced,
            ScreenCol,
            new Vector2(inset, inset),
            new Vector2(-inset, -inset));
        screen.transform.SetSiblingIndex(1);

        var scanLines = root.Find("ScanLines");
        if (scanLines != null && scanLines.TryGetComponent<Image>(out var scanImage))
        {
            var scanRect = (RectTransform)scanLines;
            scanRect.anchorMin = Vector2.zero;
            scanRect.anchorMax = Vector2.one;
            scanRect.offsetMin = new Vector2(inset, inset);
            scanRect.offsetMax = new Vector2(-inset, -inset);

            var color = scanImage.color;
            color.a = ScanAlpha;
            scanImage.color = color;
            scanLines.SetSiblingIndex(2);
        }
        else
        {
            var scan = NewStretchImage(
                root,
                "ScanLines",
                LoadScanLines(),
                Image.Type.Tiled,
                new Color(1f, 1f, 1f, ScanAlpha),
                new Vector2(inset, inset),
                new Vector2(-inset, -inset));
            scan.transform.SetSiblingIndex(2);
        }

        EditorUtility.SetDirty(root.gameObject);
        return true;
    }

    static void CheckImage(
        Transform transform,
        Image.Type type,
        string spriteName,
        Color color,
        float tolerance,
        List<string> failures,
        string label)
    {
        if (!transform.TryGetComponent<Image>(out var image))
        {
            failures.Add($"{label} に Image が無い");
            return;
        }

        if (image.type != type)
            failures.Add($"{label} の type が {type} でない ({image.type})");
        if (image.sprite == null || image.sprite.name != spriteName)
            failures.Add($"{label} の sprite が {spriteName} でない");
        if (!Approx(image.color, color, tolerance))
            failures.Add($"{label} の色が基準と不一致 ({image.color})");
        if (image.raycastTarget)
            failures.Add($"{label} の raycastTarget が true");
    }

    static void CheckFullStretch(Transform transform, List<string> failures, string label)
    {
        var rectTransform = (RectTransform)transform;
        if (rectTransform.anchorMin != Vector2.zero || rectTransform.anchorMax != Vector2.one ||
            rectTransform.offsetMin.sqrMagnitude > 0.01f || rectTransform.offsetMax.sqrMagnitude > 0.01f)
        {
            failures.Add($"{label} がフルストレッチでない");
        }
    }

    static void CheckUniformInset(Transform transform, float min, float max, List<string> failures, string label)
    {
        var rectTransform = (RectTransform)transform;
        bool uniform = Mathf.Approximately(rectTransform.offsetMin.x, rectTransform.offsetMin.y) &&
                       Mathf.Approximately(rectTransform.offsetMax.x, rectTransform.offsetMax.y) &&
                       Mathf.Approximately(rectTransform.offsetMin.x, -rectTransform.offsetMax.x);
        float inset = rectTransform.offsetMin.x;
        if (rectTransform.anchorMin != Vector2.zero || rectTransform.anchorMax != Vector2.one || !uniform ||
            inset < min || inset > max)
        {
            failures.Add($"{label} のインセットが上下左右同値の {min}〜{max}px でない (offMin={rectTransform.offsetMin}, offMax={rectTransform.offsetMax})");
        }
    }

    static bool SameOffsets(Transform first, Transform second)
    {
        var firstRect = (RectTransform)first;
        var secondRect = (RectTransform)second;
        return (firstRect.offsetMin - secondRect.offsetMin).sqrMagnitude < 0.01f &&
               (firstRect.offsetMax - secondRect.offsetMax).sqrMagnitude < 0.01f;
    }

    static Image NewStretchImage(
        Transform parent,
        string name,
        Sprite sprite,
        Image.Type type,
        Color color,
        Vector2 offsetMin,
        Vector2 offsetMax)
    {
        var gameObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        gameObject.transform.SetParent(parent, false);

        var rectTransform = (RectTransform)gameObject.transform;
        rectTransform.anchorMin = Vector2.zero;
        rectTransform.anchorMax = Vector2.one;
        rectTransform.offsetMin = offsetMin;
        rectTransform.offsetMax = offsetMax;

        if (!gameObject.TryGetComponent<Image>(out var image)) return null;

        image.sprite = sprite;
        image.type = type;
        image.color = color;
        image.pixelsPerUnitMultiplier = 1f;
        image.raycastTarget = false;
        image.material = null;
        return image;
    }

    static string HierarchyPath(Transform transform)
    {
        var builder = new System.Text.StringBuilder(transform.name);
        for (var parent = transform.parent; parent != null; parent = parent.parent)
            builder.Insert(0, parent.name + "/");
        return builder.ToString();
    }

    static bool Approx(Color first, Color second, float tolerance) =>
        Mathf.Abs(first.r - second.r) <= tolerance &&
        Mathf.Abs(first.g - second.g) <= tolerance &&
        Mathf.Abs(first.b - second.b) <= tolerance &&
        Mathf.Abs(first.a - second.a) <= tolerance;

    static Sprite UISpriteBuiltin() =>
        AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");

    static Sprite LoadScanLines() =>
        AssetDatabase.LoadAssetAtPath<Sprite>(ScanLinesPath);

    static Color Hex(int rgb, float alpha) => new Color(
        ((rgb >> 16) & 0xFF) / 255f,
        ((rgb >> 8) & 0xFF) / 255f,
        (rgb & 0xFF) / 255f,
        alpha);
}
#endif
