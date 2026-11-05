using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace WareFlow.Game.EditorTools
{
    /// <summary>
    /// The Windows player (the GitHub copy the plan's decisions call for): the main scene built for 64-bit Windows into a
    /// folder of its own, the game's credits beside the exe, the window's settings as the game wants them (a resizable
    /// window that keeps running in the background, so the simulation is not paused by a click elsewhere), and the version
    /// from Player Settings (2.0.0 for the Unity game). From the menu (WareFlow > Build Windows player) or the command line:
    ///   Unity.exe -batchmode -quit -projectPath unity/WareFlow -executeMethod WareFlow.Game.EditorTools.BuildTools.Windows
    ///     [-buildOut unity/Build/WareFlow]
    /// Nothing here signs, packages or publishes the build.
    /// </summary>
    public static class BuildTools
    {
        const string Scene = "Assets/WareFlow/Scenes/WareFlow.unity";

        static string Arg(string name, string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == name && !args[i + 1].StartsWith("-", StringComparison.Ordinal)) return args[i + 1];
            return fallback;
        }

        /// <summary>The player's window: resizable, windowed at 1600 × 900 the first time, running in the background.</summary>
        static void PlayerWindow()
        {
            PlayerSettings.companyName = "WareFlow";
            PlayerSettings.productName = "WareFlow";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            PlayerSettings.visibleInBackground = true;
            PlayerSettings.allowFullscreenSwitch = true;
        }

        [MenuItem("WareFlow/Build Windows player")]
        public static void WindowsFromMenu() => Build(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Build", "WareFlow")), false);

        /// <summary>The command-line entry: builds and quits with 0 on success, 1 on failure.</summary>
        public static void Windows() => Build(Path.GetFullPath(Arg("-buildOut", Path.Combine(Application.dataPath, "..", "..", "Build", "WareFlow"))), true);

        static void Build(string outDir, bool exit)
        {
            try
            {
                SceneTools.EnsurePanelSettings();
                PlayerWindow();
                Directory.CreateDirectory(outDir);
                var options = new BuildPlayerOptions
                {
                    scenes = new[] { Scene },
                    locationPathName = Path.Combine(outDir, "WareFlow.exe"),
                    target = BuildTarget.StandaloneWindows64,
                    targetGroup = BuildTargetGroup.Standalone,
                    options = BuildOptions.None,
                };
                var report = BuildPipeline.BuildPlayer(options);
                var sum = report.summary;
                bool ok = sum.result == BuildResult.Succeeded;
                if (ok)
                {
                    // the sounds' licences go with the game (some are CC BY-SA and must be credited)
                    var credits = Path.Combine(Application.dataPath, "WareFlow", "Resources", "Audio", "CREDITS.md");
                    if (File.Exists(credits)) File.Copy(credits, Path.Combine(outDir, "SOUND-CREDITS.md"), true);
                }
                Debug.Log($"WareFlow build: {sum.result} in {sum.totalTime.TotalSeconds:0}s, {sum.totalSize / (1024 * 1024)} MB, {sum.totalErrors} error(s), {sum.totalWarnings} warning(s), at {options.locationPathName}.");
                if (exit) EditorApplication.Exit(ok ? 0 : 1);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                if (exit) EditorApplication.Exit(1);
            }
        }
    }
}
