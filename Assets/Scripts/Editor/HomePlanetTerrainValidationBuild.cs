using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>整地のIL2CPP・複数クライアント検証用。ビルド設定を変更せず検証用プレイヤーを出力する。</summary>
public static class HomePlanetTerrainValidationBuild
{
    public static void Build()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-terrainBuildOutput");
        if (index < 0 || index + 1 >= args.Length) throw new ArgumentException("-terrainBuildOutput に出力先を指定してください。");
        string output = Path.GetFullPath(args[index + 1]);
        if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.IL2CPP)
            throw new InvalidOperationException("検証対象はIL2CPPビルドです。");
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
            locationPathName = Path.Combine(output, "SpaceCasinoTerrainTest.exe"),
            target = BuildTarget.StandaloneWindows64, targetGroup = BuildTargetGroup.Standalone,
            subtarget = (int)StandaloneBuildSubtarget.Player,
#if PLAYTEST_BUILD
            options = BuildOptions.None
#else
            options = BuildOptions.Development
#endif
        });
        Debug.Log($"[TerrainValidationBuild] {report.summary.result} errors={report.summary.totalErrors} time={report.summary.totalTime}");
        if (Application.isBatchMode) EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
    }
}
