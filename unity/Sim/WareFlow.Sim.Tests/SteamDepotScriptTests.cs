using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The Steam depot's scripts (unity/Steam) against what they must stay in step with, read from the repository as
    /// ShippedNoticesTests reads it: the depot carries the same player files and the same credits and licences as the
    /// installer packs, checks the credits against the files Editor/BuildTools copies beside the exe, fills exactly the
    /// placeholders steam/steamworks-templates hold, and tells the Steam build from the GitHub one by a property
    /// Game/BuildChannel.cs really compiles as a constant. The scripts' own logic is checked by
    /// unity/Steam/steam-selftest.ps1.
    /// </summary>
    public class SteamDepotScriptTests
    {
        /// <summary>The repository's unity folder (the one holding Steam/SteamDepot.psm1).</summary>
        static string UnityDir()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Steam", "SteamDepot.psm1"))) return dir.FullName;
                var below = Path.Combine(dir.FullName, "unity");
                if (File.Exists(Path.Combine(below, "Steam", "SteamDepot.psm1"))) return below;
            }
            throw new Xunit.Sdk.XunitException("unity/Steam/SteamDepot.psm1 not found above " + AppContext.BaseDirectory);
        }

        static string Module() => File.ReadAllText(Path.Combine(UnityDir(), "Steam", "SteamDepot.psm1"));

        /// <summary>The quoted items of a PowerShell list such as <c>$name = @('a', 'b')</c> at the start of a line.</summary>
        static List<string> QuotedList(string text, string variable, string where)
        {
            var m = Regex.Match(text, "^" + Regex.Escape(variable) + @" = @\(([^)]*)\)", RegexOptions.Multiline);
            Assert.True(m.Success, $"no {variable} list in {where}");
            return Regex.Matches(m.Groups[1].Value, "'([^']+)'").Select(x => x.Groups[1].Value).ToList();
        }

        /// <summary>The value of a PowerShell string such as <c>$name = 'a'</c> at the start of a line.</summary>
        static string QuotedValue(string text, string variable, string where)
        {
            var m = Regex.Match(text, "^" + Regex.Escape(variable) + @" = '([^']+)'", RegexOptions.Multiline);
            Assert.True(m.Success, $"no {variable} string in {where}");
            return m.Groups[1].Value;
        }

        [Fact(DisplayName = "the Steam depot carries the same player files and the same credits and licences as the installer packs")]
        public void TheDepotAndTheInstallerShipTheSameFiles()
        {
            string module = Module();
            string installer = File.ReadAllText(Path.Combine(UnityDir(), "Installer", "build-installer.ps1"));
            foreach (var (depot, packed) in new[] { ("$script:Required", "$required"), ("$script:Optional", "$optional"), ("$script:Notices", "$notices") })
            {
                var inDepot = QuotedList(module, depot, "SteamDepot.psm1");
                Assert.NotEmpty(inDepot);
                Assert.Equal(QuotedList(installer, packed, "build-installer.ps1"), inDepot);
            }
        }

        [Fact(DisplayName = "the Steam depot checks its credits and licences against the files Editor/BuildTools copies beside the exe")]
        public void TheDepotChecksTheNoticesBuildToolsCopies()
        {
            string build = File.ReadAllText(Path.Combine(UnityDir(), "WareFlow", "Assets", "WareFlow", "Game", "Editor", "BuildTools.cs"));
            var copied = Regex.Matches(build, @"\(""(WareFlow/[^""]+)"", ""([^""]+)""\)")
                .Select(m => $"{m.Groups[2].Value} <- {m.Groups[1].Value}").OrderBy(x => x, StringComparer.Ordinal).ToList();
            var compared = Regex.Matches(Module(), @"^\s*'([^']+)'\s*=\s*'(WareFlow/[^']+)'", RegexOptions.Multiline)
                .Select(m => $"{m.Groups[1].Value} <- {m.Groups[2].Value}").OrderBy(x => x, StringComparer.Ordinal).ToList();
            // the sounds' and the surface textures' credits, the fonts' licence and the notices
            Assert.Equal(4, copied.Count);
            Assert.Equal(copied, compared);
        }

        [Fact(DisplayName = "the SteamPipe templates hold exactly the placeholders the Steam scripts fill, with a preview flag and a branch the scripts choose")]
        public void TheTemplatesHoldThePlaceholdersTheScriptsFill()
        {
            string templates = Path.Combine(Path.GetDirectoryName(UnityDir()), "steam", "steamworks-templates");
            // the header comment is left out, as both the scripts and the original's fillTemplate leave it out
            var bodies = new[] { "app_build.template.vdf", "depot_build.template.vdf" }
                .Select(f => Regex.Replace(File.ReadAllText(Path.Combine(templates, f)), @"^(\s*//.*\r?\n|\s*\r?\n)*", ""))
                .ToList();
            var used = bodies.SelectMany(b => Regex.Matches(b, "<([A-Z_]+)>").Select(m => m.Groups[1].Value)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            var filled = QuotedList(Module(), "$script:VdfPlaceholders", "SteamDepot.psm1").OrderBy(x => x, StringComparer.Ordinal).ToList();
            Assert.Equal(filled, used);
            Assert.Contains("\"Preview\" \"<PREVIEW>\"", bodies[0]);
            Assert.Contains("\"SetLive\" \"<SET_LIVE_BRANCH>\"", bodies[0]);
            Assert.Contains("\"DepotID\" \"<WINDOWS_DEPOT_ID>\"", bodies[1]);
        }

        [Fact(DisplayName = "the Steam depot tells the Steam build from the GitHub one by a property Game/BuildChannel compiles as a constant: true under the Steam build's define, false in any other player")]
        public void TheChannelCheckReadsAPropertyBuildChannelCompilesAsAConstant()
        {
            string module = Module();
            string type = QuotedValue(module, "$script:ChannelType", "SteamDepot.psm1");
            string property = QuotedValue(module, "$script:ChannelProperty", "SteamDepot.psm1");
            string assembly = QuotedValue(module, "$script:ChannelAssembly", "SteamDepot.psm1");
            int dot = type.LastIndexOf('.');
            Assert.True(dot > 0, $"$script:ChannelType '{type}' is not a namespace and a class");
            string ns = type.Substring(0, dot), name = type.Substring(dot + 1);
            string game = Path.Combine(UnityDir(), "WareFlow", "Assets", "WareFlow", "Game");

            // the check reads the Game assembly's DLL, the one Game/*.cs compile into
            string asmdef = File.ReadAllText(Path.Combine(game, "WareFlow.Game.asmdef"));
            Assert.True(Regex.IsMatch(asmdef, "\"name\":\\s*\"" + Regex.Escape(Path.GetFileNameWithoutExtension(assembly)) + "\""),
                $"Game/WareFlow.Game.asmdef does not name the assembly {Path.GetFileName(assembly)}, which unity/Steam's channel check reads");

            string source = Path.Combine(game, name + ".cs");
            Assert.True(File.Exists(source), $"Game/{name}.cs (phase 3 item 1, the Steam build channel) is not there: unity/Steam's channel check reads {type}.{property} from the player's {Path.GetFileName(assembly)}");
            string code = File.ReadAllText(source);
            Assert.True(Regex.IsMatch(code, @"\bnamespace " + Regex.Escape(ns) + @"\b"), $"Game/{name}.cs is not in the namespace {ns}");
            Assert.True(Regex.IsMatch(code, @"\bstatic class " + Regex.Escape(name) + @"\b"), $"Game/{name}.cs has no static class {name}");
            Assert.True(Regex.IsMatch(code, @"\bpublic static bool " + Regex.Escape(property) + @"\b"), $"Game/{name}.cs has no public static bool {property}");
            // the getter whose IL the check reads: a constant true under the define, a constant false in every other player
            Assert.True(Regex.IsMatch(code, @"#if \w+\s+return true;"), $"{name}.{property} does not return a constant true under the Steam build's define");
            Assert.True(Regex.IsMatch(code, @"#else\s+return false;\s+#endif"), $"{name}.{property} does not return a constant false in a player built without the define");
        }
    }
}
