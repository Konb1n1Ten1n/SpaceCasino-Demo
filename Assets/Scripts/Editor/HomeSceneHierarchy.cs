using System;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>機能別の親を置いても、Editorツールから既存の配置単位を解決する。</summary>
public static class HomeSceneHierarchy
{
    static readonly string[] Groups = { "Systems", "Worlds", "Cameras", "UI", "Environment", "DeveloperTools" };

    public static GameObject FindRoot(Scene scene, string name)
    {
        GameObject found = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            Match(root);
            if (Array.IndexOf(Groups, root.name) < 0) continue;
            foreach (Transform child in root.transform) Match(child.gameObject);
        }
        return found;

        void Match(GameObject candidate)
        {
            if (candidate.name != name) return;
            if (found != null) throw new InvalidOperationException("配置単位が重複しています: " + name);
            found = candidate;
        }
    }

    public static GameObject FindActive(string path)
    {
        string relative = path.TrimStart('/');
        int separator = relative.IndexOf('/');
        string name = separator < 0 ? relative : relative.Substring(0, separator);
        GameObject found = null;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded) continue;
            var root = FindRoot(scene, name);
            var target = root == null ? null : separator < 0 ? root.transform : root.transform.Find(relative.Substring(separator + 1));
            if (target == null || !target.gameObject.activeInHierarchy) continue;
            if (found != null) throw new InvalidOperationException("ロード済みシーン間で配置先が重複しています: " + path);
            found = target.gameObject;
        }
        return found;
    }

    /// <summary>整理済みシーンの再配置先を保持する。旧シーンでは従来のルートを使う。</summary>
    public static void KeepGroup(GameObject instance, string groupName)
    {
        if (Array.IndexOf(Groups, groupName) < 0) throw new ArgumentException("配置先の機能グループが不明です。", nameof(groupName));
        GameObject group = null;
        foreach (var root in instance.scene.GetRootGameObjects())
        {
            if (root.name != groupName) continue;
            if (group != null) throw new InvalidOperationException("機能グループが重複しています: " + groupName);
            group = root;
        }
        if (group == null) return;
        if (group.transform.position != Vector3.zero || group.transform.rotation != Quaternion.identity || group.transform.lossyScale != Vector3.one || !group.activeSelf)
            throw new InvalidOperationException("機能グループの有効状態・Transformが初期値ではありません: " + groupName);
        UnityEditor.Undo.SetTransformParent(instance.transform, group.transform, "機能グループへ配置");
    }
}
