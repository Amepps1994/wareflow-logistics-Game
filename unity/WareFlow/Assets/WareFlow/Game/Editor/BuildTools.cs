using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace WareFlow.Game.EditorTools
{
    /// <summary>
    /// The Windows players: the GitHub copy (the plan's decisions call for it; unity/Installer packs it) and the Steam copy
    /// (Game/BuildChannel: the same game compiled with WAREFLOW_STEAM, so it has no GitHub update check, into a folder of
    /// its own). Each is the main scene built for 64-bit Windows into a folder of its own, the game's credits and licences
    /// beside the exe (Notices), the window's settings as the game wants them (a resizable window that keeps running in
    /// the background, so the simulation is not paused by a click elsewhere), and the game's identity written into Player
    /// Settings before each build: the product WareFlow, the company WareFlow (the original's package.json author; the
    /// saves folder no longer follows it, Game/DataFolder pins it), the version from GameVersion (2.0.0 for the Unity game)
    /// and the WareFlow icon (Resources/AppIcon.png, the original's desktop/icon.png) for the exe and its window. From the
    /// menu (WareFlow > Build Windows player, WareFlow > Build Steam player) or the command line:
    ///   Unity.exe -batchmode -quit -projectPath unity/WareFlow -executeMethod WareFlow.Game.EditorTools.BuildTools.Windows
    ///     [-buildOut unity/Build/WareFlow]
    ///   Unity.exe -batchmode -quit -projectPath unity/WareFlow -executeMethod WareFlow.Game.EditorTools.BuildTools.Steam
    ///     [-buildOut unity/Build/WareFlow-Steam]
    /// Nothing here signs, uploads or publishes a build, and the Steam copy holds no Steamworks code;
    /// unity/Installer/build-installer.ps1 packages the GitHub copy as an installer. Each build also leaves
    /// WareFlow_Data/build-info.json, the commit it was built from, for problem reports (WriteStamp).
    /// </summary>
    public static class BuildTools
    {
        const string Scene = "Assets/WareFlow/Scenes/WareFlow.unity";
        /// <summary>The game's icon (a copy of the original's desktop/icon.png, 512 × 512).</summary>
        const string AppIcon = "Assets/WareFlow/Resources/AppIcon.png";

        /// <summary>
        /// The credits and licences that go beside the exe, from under Assets: the sounds' credits (some are CC BY-SA and
        /// must be credited), the fonts' licence (the OFL asks for its text to go with every copy of the fonts) and the
        /// notices for the rest of what the player contains (Newtonsoft.Json, Unity's runtime and packages). A player
        /// without them is not one to ship, so a missing one fails the build. unity/Installer/build-installer.ps1 packs
        /// these names; keep the two lists in step.
        /// </summary>
        static readonly (string from, string to)[] Notices =
        {
            ("WareFlow/Resources/Audio/CREDITS.md", "SOUND-CREDITS.md"),
            ("WareFlow/Resources/Surfaces/CREDITS.md", "TEXTURE-CREDITS.md"),
            ("WareFlow/Resources/Fonts/OFL.txt", "OFL.txt"),
            ("WareFlow/Game/Editor/THIRD-PARTY-NOTICES.txt", "THIRD-PARTY-NOTICES.txt"),
        };

        static string Arg(string name, string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == name && !args[i + 1].StartsWith("-", StringComparison.Ordinal)) return args[i + 1];
            return fallback;
        }

        /// <summary>
        /// The player's window: resizable, windowed at 1600 × 900 before it maximises the first time (Game/WindowState
        /// keeps it as it was left after that), running in the background. Fullscreen is the game's own F11 and Alt+Enter
        /// (Unity's Alt+Enter would switch it a second time), and one copy at a time is the game's own (SingleInstance,
        /// which a check with its own saves folder gets past; Unity's would block it).
        /// </summary>
        static void PlayerWindow()
        {
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            PlayerSettings.visibleInBackground = true;
            PlayerSettings.allowFullscreenSwitch = false;
            PlayerSettings.forceSingleInstance = false;
            // straight into the title screen, as the original opened (Unity 6 lets every plan leave the splash out)
            PlayerSettings.SplashScreen.show = false;
        }

        /// <summary>The game's name, company, version and icon (GameVersion; the icon from Resources/AppIcon.png).</summary>
        static void PlayerIdentity()
        {
            PlayerSettings.productName = GameVersion.ProductName;
            PlayerSettings.companyName = GameVersion.Company;
            PlayerSettings.bundleVersion = GameVersion.Version;
            var icon = LoadIcon();
            if (icon == null)
            {
                Debug.LogWarning($"WareFlow build: {AppIcon} is missing; the player keeps the icon it had.");
                return;
            }
            // the default icon, and every size a Windows player asks for (16 to 1024 px), from the one picture
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            var sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Any);
            var icons = new Texture2D[sizes.Length];
            for (int i = 0; i < icons.Length; i++) icons[i] = icon;
            PlayerSettings.SetIcons(NamedBuildTarget.Standalone, icons, IconKind.Any);
        }

        /// <summary>The icon's texture, imported as an icon wants it: full quality, no mipmaps, its alpha as transparency.</summary>
        static Texture2D LoadIcon()
        {
            if (!File.Exists(Path.Combine(Application.dataPath, "..", AppIcon))) return null;
            if (AssetImporter.GetAtPath(AppIcon) == null) AssetDatabase.ImportAsset(AppIcon, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(AppIcon) is TextureImporter imp)
            {
                bool changed = false;
                if (imp.textureType != TextureImporterType.Default)
                {
                    imp.textureType = TextureImporterType.Default;
                    changed = true;
                }
                if (imp.mipmapEnabled)
                {
                    imp.mipmapEnabled = false;
                    changed = true;
                }
                if (imp.textureCompression != TextureImporterCompression.Uncompressed)
                {
                    imp.textureCompression = TextureImporterCompression.Uncompressed;
                    changed = true;
                }
                if (!imp.alphaIsTransparency)
                {
                    imp.alphaIsTransparency = true;
                    changed = true;
                }
                if (imp.npotScale != TextureImporterNPOTScale.None)
                {
                    imp.npotScale = TextureImporterNPOTScale.None;
                    changed = true;
                }
                if (changed) imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(AppIcon);
        }

        /// <summary>
        /// WareFlow_Data/build-info.json: the version, git's commit (HEAD, 12 characters), whether C# under Assets had
        /// changes not yet committed (Unity rewrites some .asset files on its own, so only *.cs counts), when it was built
        /// and with which Unity. The game's problem reports read it back (ProblemReport.ReadStamp). Without git it says the
        /// commit is unknown; the installer packs it with WareFlow_Data.
        /// </summary>
        static void WriteStamp(string dataDir)
        {
            try
            {
                string commit = Git("rev-parse --short=12 HEAD");
                // (--no-optional-locks: never git's index.lock, in case another git runs in the checkout meanwhile)
                string changed = commit != null ? Git("--no-optional-locks status --porcelain -uall -- \":/unity/WareFlow/Assets/*.cs\"") : null;
                if (commit == null) Debug.LogWarning("WareFlow build: git gave no commit (is git on the PATH?); the player's problem reports will say the build is unknown.");
                string path = Path.Combine(dataDir, ProblemReport.STAMP_FILE);
                File.WriteAllText(path, ProblemReport.StampJson(GameVersion.Version, commit, !string.IsNullOrEmpty(changed), DateTime.UtcNow, Application.unityVersion));
                Debug.Log($"WareFlow build: {ProblemReport.STAMP_FILE}: {ProblemReport.StampText(ProblemReport.ReadStamp(path))}.");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow build: {ProblemReport.STAMP_FILE} could not be written ({e.Message}); the player's problem reports will say the build is unknown.");
            }
        }

        /// <summary>
        /// A git command in the project's checkout: what it printed, trimmed, or null when it failed (no git, not a
        /// checkout, ten seconds gone). System.Diagnostics stays written out: a using of it would make Debug ambiguous.
        /// </summary>
        static string Git(string args)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("git", args)
                {
                    WorkingDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..")),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    if (p == null) return null;
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(10000)) return null;
                    return p.ExitCode == 0 ? output.Trim() : null;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The GitHub copy's folder, which unity/Installer/build-installer.ps1 packs: the Steam copy never goes there.</summary>
        static string GitHubFolder => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Build", "WareFlow"));

        /// <summary>The Steam copy's folder under unity/Build, beside the GitHub copy's.</summary>
        const string STEAM_FOLDER = "WareFlow-Steam";

        [MenuItem("WareFlow/Build Windows player")]
        public static void WindowsFromMenu() => Build(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Build", "WareFlow")), false);

        /// <summary>The command-line entry: builds and quits with 0 on success, 1 on failure.</summary>
        public static void Windows() => Build(Path.GetFullPath(Arg("-buildOut", Path.Combine(Application.dataPath, "..", "..", "Build", "WareFlow"))), true);

        /// <summary>
        /// The Steam copy (Game/BuildChannel): the same player compiled with the scripting define WAREFLOW_STEAM for this
        /// build alone, so it never asks GitHub for a newer release and Settings has no Check for updates line, into
        /// unity/Build/WareFlow-Steam. Nothing in it is Steamworks, and nothing uploads it.
        /// </summary>
        [MenuItem("WareFlow/Build Steam player")]
        public static void SteamFromMenu() => Build(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Build", STEAM_FOLDER)), false, true);

        /// <summary>The Steam copy from the command line (-buildOut, by default unity/Build/WareFlow-Steam): quits with 0 on success, 1 on failure.</summary>
        public static void Steam() => Build(Path.GetFullPath(Arg("-buildOut", Path.Combine(Application.dataPath, "..", "..", "Build", STEAM_FOLDER))), true, true);

        static void Build(string outDir, bool exit, bool steam = false)
        {
            try
            {
                // the installer packs the GitHub copy's folder: a Steam copy there would ship to GitHub players without the update check
                if (steam && string.Equals(outDir.TrimEnd('\\', '/'), GitHubFolder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                {
                    Debug.LogError($"WareFlow Steam build: {outDir} is the GitHub copy's folder, which the installer packs; build the Steam copy into a folder of its own (by default unity/Build/{STEAM_FOLDER}).");
                    if (exit) EditorApplication.Exit(1);
                    return;
                }
                SceneTools.EnsurePanelSettings();
                PlayerIdentity();
                PlayerWindow();
                Directory.CreateDirectory(outDir);
                var options = new BuildPlayerOptions
                {
                    scenes = new[] { Scene },
                    locationPathName = Path.Combine(outDir, "WareFlow.exe"),
                    target = BuildTarget.StandaloneWindows64,
                    targetGroup = BuildTargetGroup.Standalone,
                    // a development player for measuring (-buildDevelopment): the bench's -wareflowBenchPasses reads the
                    // GPU time of each render pass from the profiler's samplers, which only a development player has.
                    // Never one to ship.
                    options = Array.IndexOf(Environment.GetCommandLineArgs(), "-buildDevelopment") >= 0 ? BuildOptions.Development : BuildOptions.None,
                };
                // the Steam copy alone compiles with the define (BuildChannel); Player Settings never carry it, so the editor
                // and the GitHub copy compile as before (extraScriptingDefines adds to the project's own, the upscaler one too)
                if (steam) options.extraScriptingDefines = new[] { BuildChannel.STEAM_DEFINE };
                // STP's compute shaders stay in the player only if the build's pipeline asset selects STP (UpscalerChoice)
                var restoreUpscaler = UpscalerChoice.KeepStpForBuild();
                BuildReport report;
                try
                {
                    report = BuildPipeline.BuildPlayer(options);
                }
                finally
                {
                    restoreUpscaler();
                }
                var sum = report.summary;
                bool ok = sum.result == BuildResult.Succeeded;
                if (ok)
                {
                    // the commit beside the game's data, for problem reports (Game/ProblemReporter); a stamp that cannot be
                    // written leaves the reports saying the build is unknown, not a failed build
                    WriteStamp(Path.Combine(outDir, Path.GetFileNameWithoutExtension(options.locationPathName) + "_Data"));
                    var missing = new List<string>();
                    foreach (var (from, to) in Notices)
                    {
                        var source = Path.Combine(Application.dataPath, from.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(source)) File.Copy(source, Path.Combine(outDir, to), true);
                        else missing.Add("Assets/" + from);
                    }
                    if (missing.Count > 0)
                    {
                        Debug.LogError($"WareFlow build: {string.Join(", ", missing)} {(missing.Count == 1 ? "is" : "are")} missing, so the player in {outDir} goes without its credits and licences; it is not one to ship.");
                        ok = false;
                    }
                }
                Debug.Log($"WareFlow {PlayerSettings.bundleVersion} {(steam ? "Steam " : "")}build: {sum.result} in {sum.totalTime.TotalSeconds:0}s, {sum.totalSize / (1024 * 1024)} MB, {sum.totalErrors} error(s), {sum.totalWarnings} warning(s), at {options.locationPathName}.");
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
