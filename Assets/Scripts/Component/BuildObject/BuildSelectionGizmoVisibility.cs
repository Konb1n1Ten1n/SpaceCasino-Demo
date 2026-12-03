#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// 建築オブジェクトの「右クリック選択の判定ボックス」をシーンビューへ一括表示するエディタ専用トグル。
/// 値は EditorPrefs に保存され、全シーン・Unity 再起動をまたいで永続化される。
/// Play Mode に入らなくても（Edit Mode でも）表示される。
///
/// ⚠️ <see cref="PlanetGizmoVisibility"/> とは別のトグルにしてある。設置物は草を含めて数千個になり得るので、
///    惑星Gizmoを出すたびに選択ボックスまで出るとシーンビューが埋まって作業できなくなる。
/// </summary>
public static class BuildSelectionGizmoVisibility
{
    const string EnabledPrefKey = "SpaceCasino.BuildSelectionGizmo.Enabled";
    const string MaxDistancePrefKey = "SpaceCasino.BuildSelectionGizmo.MaxDistance";

    const string MenuPathToggle = "Tools/SpaceCasino/建築の右クリック判定ボックスを表示";
    const string MenuPathDistance30 = "Tools/SpaceCasino/建築の右クリック判定ボックスの表示距離/30m";
    const string MenuPathDistance60 = "Tools/SpaceCasino/建築の右クリック判定ボックスの表示距離/60m";
    const string MenuPathDistance120 = "Tools/SpaceCasino/建築の右クリック判定ボックスの表示距離/120m";
    const string MenuPathDistanceAll = "Tools/SpaceCasino/建築の右クリック判定ボックスの表示距離/全部（重い）";

    const float DefaultMaxDistance = 60f;

    /// <summary>判定ボックスを一括表示するかどうか（既定: false）。</summary>
    public static bool Enabled
    {
        get => EditorPrefs.GetBool(EnabledPrefKey, false);
        set
        {
            if (Enabled == value) return;
            EditorPrefs.SetBool(EnabledPrefKey, value);
            SceneView.RepaintAll();
        }
    }

    /// <summary>この距離より遠い設置物のボックスは描かない（m）。0 なら距離で間引かない。</summary>
    public static float MaxDistance
    {
        get => EditorPrefs.GetFloat(MaxDistancePrefKey, DefaultMaxDistance);
        set
        {
            if (Mathf.Approximately(MaxDistance, value)) return;
            EditorPrefs.SetFloat(MaxDistancePrefKey, Mathf.Max(0f, value));
            SceneView.RepaintAll();
        }
    }

    [MenuItem(MenuPathToggle)]
    static void ToggleFromMenu()
    {
        Enabled = !Enabled;
    }

    [MenuItem(MenuPathToggle, true)]
    static bool ToggleFromMenuValidate()
    {
        Menu.SetChecked(MenuPathToggle, Enabled);
        return true;
    }

    [MenuItem(MenuPathDistance30)]
    static void SetDistance30() => MaxDistance = 30f;

    [MenuItem(MenuPathDistance30, true)]
    static bool SetDistance30Validate()
    {
        Menu.SetChecked(MenuPathDistance30, Mathf.Approximately(MaxDistance, 30f));
        return true;
    }

    [MenuItem(MenuPathDistance60)]
    static void SetDistance60() => MaxDistance = 60f;

    [MenuItem(MenuPathDistance60, true)]
    static bool SetDistance60Validate()
    {
        Menu.SetChecked(MenuPathDistance60, Mathf.Approximately(MaxDistance, 60f));
        return true;
    }

    [MenuItem(MenuPathDistance120)]
    static void SetDistance120() => MaxDistance = 120f;

    [MenuItem(MenuPathDistance120, true)]
    static bool SetDistance120Validate()
    {
        Menu.SetChecked(MenuPathDistance120, Mathf.Approximately(MaxDistance, 120f));
        return true;
    }

    [MenuItem(MenuPathDistanceAll)]
    static void SetDistanceAll() => MaxDistance = 0f;

    [MenuItem(MenuPathDistanceAll, true)]
    static bool SetDistanceAllValidate()
    {
        Menu.SetChecked(MenuPathDistanceAll, MaxDistance <= 0f);
        return true;
    }
}
#endif
