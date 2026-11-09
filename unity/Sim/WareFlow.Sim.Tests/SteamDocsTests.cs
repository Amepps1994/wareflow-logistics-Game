using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The Steam pages written for the Unity game (docs/steam) against the game itself: the store draft's and the folder
    /// index's counts of goals, achievements, guided-shift steps and sites are the simulation's own, the store draft names
    /// the later sites as the game does, the pages rewritten for 2.x name none of the Electron game's tools, and the
    /// build menu, the player's switches and the Steam scripts they tell Andrew to use are the ones the repository has.
    /// Read from the repository, found from the test's own folder upwards as ShippedNoticesTests finds unity/, so a goal
    /// added later, a switch renamed or a 1.x line copied back fails here rather than reaching the store text Andrew
    /// approves or a command that no longer works.
    /// </summary>
    public class SteamDocsTests
    {
        static readonly string[] WORDS = { "no", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve" };

        static string Word(int n) => n >= 0 && n < WORDS.Length ? WORDS[n] : n.ToString(CultureInfo.InvariantCulture);

        /// <summary>The pages rewritten for the Unity game (the others are the 1.x record, or general with 2.x notes; the
        /// index, README.md, names the 1.x tools on purpose, to say they work only on the Electron game).</summary>
        static readonly string[] UNITY_PAGES = { "store-page-draft.md", "steam-build-and-qa.md", "steamworks-setup.md", "save-integrity-and-cloud-options.md", "release-checklist.md" };

        /// <summary>The pages that give the Unity game's commands: the rewritten ones, the index and the laptop run.</summary>
        static readonly string[] COMMAND_PAGES = UNITY_PAGES.Concat(new[] { "README.md", "human-test-kit.md", "marketing-assets-checklist.md", "playtest-plan.md" }).ToArray();

        /// <summary>What only the Electron game had: its package scripts, folders and files.</summary>
        static readonly Regex ELECTRON_ONLY = new Regex(@"\bnpm\b|release-steam|app\.asar|electron-builder|desktop/main\.mjs|steam-validate\.mjs|steampipe-scripts\.mjs|package\.json", RegexOptions.IgnoreCase);

        /// <summary>The repository's root (the folder holding docs/steam and unity/WareFlow).</summary>
        static string RepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "docs", "steam", "README.md")) && Directory.Exists(Path.Combine(dir.FullName, "unity", "WareFlow"))) return dir.FullName;
            }
            throw new Xunit.Sdk.XunitException("docs/steam not found above " + AppContext.BaseDirectory);
        }

        static string Read(string page) => File.ReadAllText(Path.Combine(RepoRoot(), "docs", "steam", page));

        static string GameDir() => Path.Combine(RepoRoot(), "unity", "WareFlow", "Assets", "WareFlow", "Game");

        /// <summary>Every "N goals" (or "N career goals") and "N achievements" (or "N in-game achievements") in a page is the game's count, and it names the guided shift's steps and the sites in words.</summary>
        static void CountsAreTheGames(string page)
        {
            string text = Read(page);
            int goalCount = Goals.GOALS.Count, achievementCount = Achievements.ACHIEVEMENTS.Count;
            var goals = Regex.Matches(text, @"\b(\d+) (?:career )?goals\b").Cast<Match>().Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
            Assert.True(goals.Count > 0, $"{page} gives no number of goals");
            Assert.All(goals, n => Assert.True(n == goalCount, $"{page} says {n} goals; the game has {goalCount} (Sim/Config/Goals.cs)"));
            var achievements = Regex.Matches(text, @"\b(\d+) (?:in-game )?achievements\b").Cast<Match>().Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
            Assert.True(achievements.Count > 0, $"{page} gives no number of achievements");
            Assert.All(achievements, n => Assert.True(n == achievementCount, $"{page} says {n} achievements; the game has {achievementCount} (Sim/Config/Achievements.cs)"));
            Assert.True(text.Contains($"{Word(Tutorial.TUTORIAL_STEPS)}-step guided first shift"), $"{page} should call the guided first shift {Word(Tutorial.TUTORIAL_STEPS)}-step, as Sim/Config/Misc.cs has it");
            Assert.True(text.Contains($"{Word(Sites.SITES.Count)} sites"), $"{page} should say \"{Word(Sites.SITES.Count)} sites\", as Sim/Config/Sites.cs has them");
        }

        [Fact(DisplayName = "the store draft counts the goals, the achievements, the guided shift's steps and the sites as the game has them")]
        public void TheStoreDraftsCountsAreTheGames() => CountsAreTheGames("store-page-draft.md");

        [Fact(DisplayName = "the Steam folder's index counts them as the game has them too, with the goals' chapters")]
        public void TheIndexsCountsAreTheGames()
        {
            CountsAreTheGames("README.md");
            string chapters = $"{Goals.GOALS.Count} goals in {Word(Goals.GOAL_CHAPTERS.Length)} chapters";
            Assert.True(Read("README.md").Contains(chapters), $"README.md should say \"{chapters}\", as Sim/Config/Goals.cs has them");
        }

        [Fact(DisplayName = "the store draft names the sites a career opens after the first, as the game names them")]
        public void TheStoreDraftNamesTheSites()
        {
            string draft = Read("store-page-draft.md");
            foreach (var site in Sites.SITES.Skip(1)) Assert.True(draft.Contains(site.name), $"store-page-draft.md should name {site.name} (Sim/Config/Sites.cs), on one line");
        }

        [Fact(DisplayName = "the pages rewritten for the Unity game name none of the Electron game's tools, folders or files")]
        public void TheUnityPagesNameNoElectronTools()
        {
            foreach (var page in UNITY_PAGES)
            {
                var lines = File.ReadAllLines(Path.Combine(RepoRoot(), "docs", "steam", page));
                for (int i = 0; i < lines.Length; i++)
                {
                    var m = ELECTRON_ONLY.Match(lines[i]);
                    Assert.False(m.Success, $"{page}:{i + 1} names \"{m.Value}\", which only the 1.x Electron game had: describe the Unity game, or leave 1.x to its page in Git (git show 80ca2c3:docs/steam/{page})");
                }
            }
        }

        [Fact(DisplayName = "every player switch the Steam pages give (-wareflowSmoke, -wareflowSaveCheck …) is one the game reads")]
        public void ThePagesGiveOnlySwitchesTheGameReads()
        {
            var known = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in Directory.EnumerateFiles(GameDir(), "*.cs", SearchOption.AllDirectories))
                foreach (Match m in Regex.Matches(File.ReadAllText(file), "\"(-wareflow[A-Za-z]+)\"")) known.Add(m.Groups[1].Value);
            Assert.Contains("-wareflowSmoke", known);
            foreach (var page in COMMAND_PAGES)
                foreach (Match m in Regex.Matches(Read(page), @"(?<![\w-])-wareflow[A-Za-z]+"))
                    Assert.True(known.Contains(m.Value), $"{page} gives {m.Value}, which no file under Game reads: give the switch the game has (unity/README.md lists them)");
        }

        [Fact(DisplayName = "every script under unity/ that the Steam pages tell Andrew to run is in the repository")]
        public void ThePagesNameOnlyScriptsThatExist()
        {
            int named = 0;
            foreach (var page in COMMAND_PAGES)
                foreach (Match m in Regex.Matches(Read(page), @"unity/(?:Steam|Installer|Sim)/[\w.-]+\.ps1"))
                {
                    named++;
                    Assert.True(File.Exists(Path.Combine(RepoRoot(), m.Value.Replace('/', Path.DirectorySeparatorChar))), $"{page} names {m.Value}, which is not in the repository");
                }
            Assert.True(named > 0, "the Steam pages name no script under unity/");
        }

        [Fact(DisplayName = "the build menu items and BuildTools methods the Steam pages name are the ones Editor/BuildTools.cs has")]
        public void ThePagesNameTheBuildAsBuildToolsHasIt()
        {
            string tools = File.ReadAllText(Path.Combine(GameDir(), "Editor", "BuildTools.cs"));
            int named = 0;
            foreach (var page in COMMAND_PAGES)
            {
                string text = Read(page);
                foreach (Match m in Regex.Matches(text, @"WareFlow > (Build [A-Za-z]+ player)"))
                {
                    named++;
                    Assert.True(tools.Contains($"[MenuItem(\"WareFlow/{m.Groups[1].Value}\")]"), $"{page} names the menu item WareFlow > {m.Groups[1].Value}, which Editor/BuildTools.cs does not have");
                }
                // (BuildTools.cs, the file, is not a method)
                foreach (Match m in Regex.Matches(text, @"\bBuildTools\.(?!cs\b)([A-Za-z]+)\b"))
                {
                    named++;
                    Assert.True(Regex.IsMatch(tools, $@"public static void {m.Groups[1].Value}\(\)"), $"{page} names BuildTools.{m.Groups[1].Value}, which Editor/BuildTools.cs does not have as a public method");
                }
            }
            Assert.True(named > 0, "the Steam pages name no build menu item or BuildTools method");
        }
    }
}
