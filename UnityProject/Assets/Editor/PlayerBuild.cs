using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace reromanlee.BlockyMesher.ContinuousIntegration
{
    public static class PlayerBuild
    {
        private static readonly string[] ScenePaths =
        {
            "Assets/Samples/InfiniteTerrain/InfiniteTerrain.unity",
            "Assets/Samples/Raft/Raft.unity",
            "Assets/Samples/ItemShowcase/ItemShowcase.unity"
        };

        public static void Build()
        {
            foreach (string scenePath in ScenePaths)
            {
                if (!File.Exists(scenePath))
                {
                    throw new BuildFailedException($"{scenePath} is missing; copy UnityPackage/Samples~ into Assets/Samples first.");
                }
            }

            BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
            if (target == BuildTarget.Android)
            {
                PlayerSettings.companyName = "reromanlee";
                PlayerSettings.productName = "BlockyMesher";
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.reromanlee.blockymesher.samples");
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                if (TryReadCommandLineValue("-androidTargetSdk", out string targetSdk) && int.TryParse(targetSdk, out int sdkLevel) && sdkLevel > 0)
                {
                    PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)sdkLevel;
                }
            }

            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = ScenePaths,
                target = target,
                targetGroup = BuildPipeline.GetBuildTargetGroup(target),
                locationPathName = ReadCommandLineValue("-customBuildPath")
            });

            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new BuildFailedException($"The {target} build ended as {report.summary.result} with {report.summary.totalErrors} errors.");
            }
        }

        private static string ReadCommandLineValue(string flag)
        {
            if (TryReadCommandLineValue(flag, out string value))
            {
                return value;
            }
            throw new ArgumentException($"Missing command-line flag: {flag}");
        }

        private static bool TryReadCommandLineValue(string flag, out string value)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(arguments, flag);
            if (index < 0 || index >= arguments.Length - 1)
            {
                value = null;
                return false;
            }
            value = arguments[index + 1];
            return true;
        }
    }
}
