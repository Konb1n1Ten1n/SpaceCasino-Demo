#if UNITY_EDITOR
using UnityEditor;

/// <summary>
/// 惑星上に描画される全Gizmo（PlanetCtrl / BuildObjectCtrl / SphericalPathfinder /
/// SphericalMovement）の一括表示ON/OFFを管理するエディタ専用ゲート。
/// 値は EditorPrefs に保存され、全シーン・全惑星・Unity再起動をまたいで永続化される。
/// 各コンポーネントの OnDrawGizmos(Selected) はこのフラグを最優先で参照する（マスターANDゲート）。
/// </summary>
public static class PlanetGizmoVisibility
{
    // EditorPrefs 保存キー（全シーン・全惑星共通）
    private const string PrefKey = "SpaceCasino.PlanetGizmoVisibility.Enabled";

    // Tools メニュー登録用パス（ショートカット付き / チェック更新用のショートカット無し）
    private const string MenuPathWithShortcut = "Tools/SpaceCasino/惑星Gizmoを表示 %#g";
    private const string MenuPathForChecked   = "Tools/SpaceCasino/惑星Gizmoを表示";

    /// <summary>
    /// 惑星Gizmoを一括表示するかどうか（既定: true）。
    /// setter で EditorPrefs へ保存し、シーンビューを再描画する。
    /// </summary>
    public static bool Enabled
    {
        get => EditorPrefs.GetBool(PrefKey, true);
        set
        {
            if (Enabled == value) return;
            EditorPrefs.SetBool(PrefKey, value);
            SceneView.RepaintAll();
        }
    }

    // Tools メニューからのトグル本体
    [MenuItem(MenuPathWithShortcut)]
    private static void ToggleFromMenu()
    {
        Enabled = !Enabled;
    }

    // メニューにチェックマークを表示する検証関数
    [MenuItem(MenuPathWithShortcut, true)]
    private static bool ToggleFromMenuValidate()
    {
        Menu.SetChecked(MenuPathForChecked, Enabled);
        return true;
    }
}
#endif
