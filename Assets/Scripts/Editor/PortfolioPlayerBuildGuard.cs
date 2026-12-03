using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;

namespace SpaceCasino.EditorTools
{
    internal sealed class PortfolioPlayerBuildGuard : IPreprocessBuildWithReport
    {
        public int callbackOrder => -100;

        public void OnPreprocessBuild(BuildReport report)
        {
            var defines = new HashSet<string>(
                PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Standalone)
                    .Split(';', StringSplitOptions.RemoveEmptyEntries));
            var profile = BuildProfile.GetActiveBuildProfile();
            if (profile != null)
                defines.UnionWith(profile.scriptingDefines ?? Array.Empty<string>());

            if (report.summary.platform != BuildTarget.StandaloneWindows64 ||
                report.summary.GetSubtarget<StandaloneBuildSubtarget>() != StandaloneBuildSubtarget.Player ||
                PlayerSettings.companyName != "ParasiteGameStudio" ||
                PlayerSettings.productName != "SpaceCasino Portfolio Demo" ||
                !defines.Contains("DEMO_BUILD") || !defines.Contains("PORTFOLIO_DEMO") ||
                defines.Contains("PLAYTEST_BUILD") || defines.Contains("SPACECASINO_DEBUG"))
            {
                throw new BuildFailedException(
                    "The portfolio demo requires the Windows x64 desktop player, the portfolio company and product names, and the portfolio demo scripting defines without playtest or debug defines.");
            }

            var config = AssetDatabase.LoadAssetAtPath<DemoConfigSO>("Assets/Resources/DemoConfig.asset");
            if (config == null || config.MaxStarChip <= 0 || config.MaxGrowthStageIndex < 0 ||
                config.UnlockPoker || config.UnlockBaccarat)
            {
                throw new BuildFailedException("The portfolio demo requires the single-player demo restrictions.");
            }
        }
    }
}
