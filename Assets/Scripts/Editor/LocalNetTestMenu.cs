using UnityEditor;
using UnityEngine;
using SpaceCasino.Network;

/// <summary>
/// エディタを「ローカルマルチプレイのホスト」として起動するためのトグル。
/// 有効時、Play Mode入りで SpaceCasinoNetworkManager がKCPホストを自動開始する。
/// ゲスト側は、プレイテスト版（PLAYTEST_BUILD）または Development Build のビルドを
/// -localnet 引数付きで起動する。
/// </summary>
static class LocalNetTestMenu
{
    const string MenuPath = "Tools/SpaceCasino/ローカルMPテスト：エディタをホストにする";

    [MenuItem(MenuPath, false, 100)]
    static void Toggle()
    {
        bool enabled = !EditorPrefs.GetBool(LocalNetConfig.EditorPrefKey, false);
        EditorPrefs.SetBool(LocalNetConfig.EditorPrefKey, enabled);
        Debug.Log($"[LocalNetTest] エディタ ローカルホスト: {(enabled ? "ON（次のPlayでKCPホスト開始）" : "OFF（通常Steam経路）")}");
    }

    [MenuItem(MenuPath, true)]
    static bool ToggleValidate()
    {
        Menu.SetChecked(MenuPath, EditorPrefs.GetBool(LocalNetConfig.EditorPrefKey, false));
        return true;
    }
}
