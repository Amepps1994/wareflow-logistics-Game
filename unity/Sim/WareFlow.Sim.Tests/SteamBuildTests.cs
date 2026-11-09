using System;
using System.IO;
using System.Linq;
using WareFlow.Game;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>The repository's unity folder, found from the test's own folder upwards (as ShippedNoticesTests finds it).</summary>
    static class SteamBuildRepo
    {
        public static string UnityDir()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "WareFlow", "Packages", "packages-lock.json"))) return dir.FullName;
                var below = Path.Combine(dir.FullName, "unity");
                if (File.Exists(Path.Combine(below, "WareFlow", "Packages", "packages-lock.json"))) return below;
            }
            throw new Xunit.Sdk.XunitException("unity/WareFlow/Packages not found above " + AppContext.BaseDirectory);
        }

        public static string PathOf(params string[] parts) => Path.Combine(new[] { UnityDir() }.Concat(parts).ToArray());

        public static string GameFile(string file) => PathOf("WareFlow", "Assets", "WareFlow", "Game", file);
    }

    /// <summary>
    /// The data folder pinned to LocalLow\WareFlow\WareFlow whatever the company or product name becomes
    /// (Game/DataFolder.cs): today's path kept to the character, a new name still landing in the 2.2.0 folder, the
    /// path's own separators, and every use of Unity's persistentDataPath going through the pin. The uninstaller never
    /// removes the folder.
    /// </summary>
    public class DataFolderTests
    {
        const string TODAY = "C:/Users/player/AppData/LocalLow/WareFlow/WareFlow";

        [Fact(DisplayName = "the pinned folder is the one 2.0.0 to 2.2.0 used: WareFlow/WareFlow, with everything in saves")]
        public void ThePinnedNames()
        {
            Assert.Equal("WareFlow", DataFolder.COMPANY);
            Assert.Equal("WareFlow", DataFolder.PRODUCT);
            Assert.Equal("saves", DataFolder.SAVES);
        }

        [Fact(DisplayName = "with today's names the folder is Unity's persistentDataPath to the character")]
        public void TodaysNamesKeepThePathAsItIs()
        {
            Assert.Same(TODAY, DataFolder.Pinned(TODAY, "WareFlow", "WareFlow"));
            const string back = @"C:\Users\player\AppData\LocalLow\WareFlow\WareFlow";
            Assert.Same(back, DataFolder.Pinned(back, "WareFlow", "WareFlow"));
            Assert.Same(TODAY + "/", DataFolder.Pinned(TODAY + "/", "WareFlow", "WareFlow"));
            // so the saves folder GameRunner makes of it is 2.2.0's
            Assert.Equal(Path.Combine(TODAY, "saves"), Path.Combine(DataFolder.Pinned(TODAY, "WareFlow", "WareFlow"), DataFolder.SAVES));
        }

        [Theory(DisplayName = "a new company or product name keeps the folder at LocalLow/WareFlow/WareFlow")]
        [InlineData("C:/Users/player/AppData/LocalLow/Andrew Epps Games/WareFlow", "Andrew Epps Games", "WareFlow")]
        [InlineData("C:/Users/player/AppData/LocalLow/WareFlow/WareFlow Logistics Command", "WareFlow", "WareFlow Logistics Command")]
        [InlineData("C:/Users/player/AppData/LocalLow/Some Publisher Ltd/WareFlow Logistics Command", "Some Publisher Ltd", "WareFlow Logistics Command")]
        [InlineData("C:/Users/player/AppData/LocalLow/Some Publisher/WareFlow/", "Some Publisher", "WareFlow")]
        [InlineData("C:/Users/player/AppData/LocalLow/Wareflow/WareFlow", "Wareflow", "WareFlow")]
        public void ANewNameKeepsTheFolder(string unity, string company, string product)
        {
            Assert.Equal(TODAY, DataFolder.Pinned(unity, company, product));
        }

        [Fact(DisplayName = "the folder keeps the path's own separators")]
        public void BackslashesStayBackslashes()
        {
            Assert.Equal(@"C:\Users\player\AppData\LocalLow\WareFlow\WareFlow", DataFolder.Pinned(@"C:\Users\player\AppData\LocalLow\Publisher\WareFlow", "Publisher", "WareFlow"));
        }

        [Fact(DisplayName = "a company name with a separator in it is taken off whole")]
        public void ANameWithASeparator()
        {
            Assert.Equal(TODAY, DataFolder.Pinned("C:/Users/player/AppData/LocalLow/AC/DC/WareFlow", "AC/DC", "WareFlow"));
        }

        [Fact(DisplayName = "names the path does not end with (Unity changed a character, or none given) still lose the last two folders")]
        public void NamesUnityChanged()
        {
            Assert.Equal(TODAY, DataFolder.Pinned("C:/Users/player/AppData/LocalLow/Pub_Inc/WareFlow", "Pub:Inc", "WareFlow"));
            Assert.Equal(TODAY, DataFolder.Pinned("C:/Users/player/AppData/LocalLow/Publisher/WareFlow", null, null));
        }

        [Fact(DisplayName = "the editor's folders on macOS and Linux are pinned the same way")]
        public void OtherSystems()
        {
            Assert.Equal("/Users/player/Library/Application Support/WareFlow/WareFlow", DataFolder.Pinned("/Users/player/Library/Application Support/Publisher/WareFlow", "Publisher", "WareFlow"));
            Assert.Equal("/home/player/.config/unity3d/WareFlow/WareFlow", DataFolder.Pinned("/home/player/.config/unity3d/Publisher/WareFlow", "Publisher", "WareFlow"));
        }

        [Fact(DisplayName = "a path not known yet, or with no root above the two folders, is left as it is")]
        public void NothingToPin()
        {
            Assert.Equal("", DataFolder.Pinned("", "WareFlow", "WareFlow"));
            Assert.Null(DataFolder.Pinned(null, "WareFlow", "WareFlow"));
            foreach (var p in new[] { "WareFlow", "C:/WareFlow", "/Publisher/WareFlow" })
                Assert.Same(p, DataFolder.Pinned(p, "Publisher", "WareFlow"));
        }

        [Fact(DisplayName = "the game reads Unity's persistentDataPath only through DataFolder.Pinned")]
        public void EveryUseOfThePersistentDataPathIsPinned()
        {
            var root = SteamBuildRepo.PathOf("WareFlow", "Assets", "WareFlow");
            var uses = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .SelectMany(f => File.ReadAllLines(f).Select((text, i) => (at: $"{Path.GetFileName(f)}:{i + 1}", line: text.Trim())))
                .Where(x => x.line.Contains("Application.persistentDataPath") && !x.line.StartsWith("//", StringComparison.Ordinal))
                .ToList();
            Assert.NotEmpty(uses);
            foreach (var (at, line) in uses)
                Assert.True(line.Contains("DataFolder.Pinned(Application.persistentDataPath"), $"{at} reads Application.persistentDataPath without DataFolder.Pinned: {line}");
        }

        [Fact(DisplayName = "the uninstaller removes only the game's own files and shortcuts, never the data folder")]
        public void TheUninstallerLeavesTheSaves()
        {
            var nsi = File.ReadAllLines(SteamBuildRepo.PathOf("Installer", "WareFlow.nsi"));
            int from = Array.FindIndex(nsi, l => l.Trim() == "Section \"Uninstall\"");
            Assert.True(from >= 0, "WareFlow.nsi has no Uninstall section");
            int to = Array.FindIndex(nsi, from + 1, l => l.Trim() == "SectionEnd");
            Assert.True(to > from, "WareFlow.nsi's Uninstall section has no end");
            for (int i = from; i < to; i++)
            {
                var l = nsi[i].Trim();
                if (!l.StartsWith("Delete ", StringComparison.Ordinal) && !l.StartsWith("RMDir ", StringComparison.Ordinal)) continue;
                Assert.True(l.Contains("$INSTDIR") || l.Contains("$DESKTOP\\") || l.Contains("$SMPROGRAMS\\"), $"WareFlow.nsi:{i + 1} removes something outside the game's folder and its shortcuts: {l}");
                Assert.DoesNotContain("LocalLow", l, StringComparison.OrdinalIgnoreCase);
            }
            // the generated list of what the uninstaller removes (build-installer.ps1) names only the game's folder
            var removes = File.ReadAllLines(SteamBuildRepo.PathOf("Installer", "build-installer.ps1")).Where(l => l.Contains("$remove.Add(")).ToList();
            Assert.NotEmpty(removes);
            Assert.All(removes, l => Assert.Contains("$INSTDIR\\", l));
        }
    }

    /// <summary>
    /// The GitHub and Steam copies (Game/BuildChannel.cs): without the Steam build's define it is the GitHub copy, the update
    /// check runs only there, and the define lives in BuildTools.Steam alone, never in Player Settings, where it would reach
    /// the editor and the GitHub build.
    /// </summary>
    public class BuildChannelTests
    {
        [Fact(DisplayName = "a copy built without the Steam define (the GitHub copy, the editor, these tests) is the GitHub copy")]
        public void WithoutTheDefineItIsTheGitHubCopy()
        {
            Assert.False(BuildChannel.Steam);
            Assert.Equal("github", BuildChannel.Name);
        }

        [Fact(DisplayName = "the update check runs only in the GitHub copy, and there as the setting says")]
        public void TheUpdateCheckRunsOnlyInTheGitHubCopy()
        {
            Assert.True(BuildChannel.UpdateCheckRuns(false, true));
            Assert.False(BuildChannel.UpdateCheckRuns(false, false));
            Assert.False(BuildChannel.UpdateCheckRuns(true, true));
            Assert.False(BuildChannel.UpdateCheckRuns(true, false));
        }

        [Fact(DisplayName = "the Steam define is the one BuildChannel tests for, only the Steam build passes it, and Player Settings never carry it")]
        public void TheDefineBelongsToTheSteamBuildAlone()
        {
            Assert.Equal("WAREFLOW_STEAM", BuildChannel.STEAM_DEFINE);
            var channel = File.ReadAllText(SteamBuildRepo.GameFile("BuildChannel.cs"));
            Assert.Contains("#if " + BuildChannel.STEAM_DEFINE, channel);
            var tools = File.ReadAllText(SteamBuildRepo.PathOf("WareFlow", "Assets", "WareFlow", "Game", "Editor", "BuildTools.cs"));
            Assert.Contains("if (steam) options.extraScriptingDefines = new[] { BuildChannel.STEAM_DEFINE };", tools);
            var settings = File.ReadAllText(SteamBuildRepo.PathOf("WareFlow", "ProjectSettings", "ProjectSettings.asset"));
            Assert.DoesNotContain(BuildChannel.STEAM_DEFINE, settings);
        }

        [Fact(DisplayName = "the Steam copy never starts the GitHub check, whoever asks, and Settings draws its line only where it is offered")]
        public void TheSteamCopyHasNoUpdateCheck()
        {
            // UpdateCheck.cs and the HUD hold Unity and HTTP, so their gating is checked in their source
            var check = File.ReadAllText(SteamBuildRepo.GameFile("UpdateCheck.cs"));
            Assert.Contains("public static bool Offered => !BuildChannel.Steam;", check);
            int start = check.IndexOf("public static void Start(string current)", StringComparison.Ordinal);
            Assert.True(start >= 0, "UpdateCheck.Start(string) is gone");
            int body = check.IndexOf('{', start);
            Assert.StartsWith("if (!Offered) return;", check.Substring(body + 1).TrimStart());
            var title = File.ReadAllText(SteamBuildRepo.GameFile("HudTitle.cs"));
            Assert.Contains("if (UpdateCheck.Offered) Line(\"Check for updates\"", title);
            var runner = File.ReadAllText(SteamBuildRepo.GameFile("GameRunner.cs"));
            Assert.Contains("CheckForUpdates => BuildChannel.UpdateCheckRuns(BuildChannel.Steam, GameSettings.UpdateCheck);", runner);
        }
    }
}
