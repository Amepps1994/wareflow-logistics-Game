using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The credits and licences the Windows player carries beside its exe (Game/Editor/BuildTools.cs copies them from
    /// under Assets; unity/Installer/build-installer.ps1 packs them): the third-party notices name each package the
    /// player is built with at the version the project locks, and the Unity version it is made with; every font the
    /// game has is a Barlow face, whose licence goes with it; and BuildTools and the installer name the same files. All
    /// read from the repository, found from the test's own folder upwards, so a package update or a new font that the
    /// notices do not cover fails here rather than shipping.
    /// </summary>
    public class ShippedNoticesTests
    {
        /// <summary>Packages in the lock file that put nothing in the player: editor tools, the test framework and its
        /// helpers, and Burst, which Unity 6.6 keeps in the engine (the package is a shim of type forwarders).</summary>
        static readonly HashSet<string> NOT_IN_THE_PLAYER = new HashSet<string>
        {
            "com.unity.burst",
            "com.unity.ext.nunit",
            "com.unity.graph-authoring",
            "com.unity.ide.visualstudio",
            "com.unity.nuget.mono-cecil",
            "com.unity.searcher",
            "com.unity.test-framework",
            "com.unity.test-framework.performance",
        };

        /// <summary>The repository's unity folder (the one holding WareFlow/Packages and Installer).</summary>
        static string UnityDir()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "WareFlow", "Packages", "packages-lock.json"))) return dir.FullName;
                var below = Path.Combine(dir.FullName, "unity");
                if (File.Exists(Path.Combine(below, "WareFlow", "Packages", "packages-lock.json"))) return below;
            }
            throw new Xunit.Sdk.XunitException("unity/WareFlow/Packages not found above " + AppContext.BaseDirectory);
        }

        static string Assets => Path.Combine(UnityDir(), "WareFlow", "Assets");

        static string Notices() => File.ReadAllText(Path.Combine(Assets, "WareFlow", "Game", "Editor", "THIRD-PARTY-NOTICES.txt"));

        static Dictionary<string, string> LockedVersions()
        {
            var lockFile = JObject.Parse(File.ReadAllText(Path.Combine(UnityDir(), "WareFlow", "Packages", "packages-lock.json")));
            return ((JObject)lockFile["dependencies"]).Properties().ToDictionary(p => p.Name, p => (string)p.Value["version"]);
        }

        [Fact(DisplayName = "the third-party notices name every package the player is built with, at the version the project locks, and no other")]
        public void TheNoticesNameEveryPackageAtItsLockedVersion()
        {
            var locked = LockedVersions();
            string notices = Notices();
            var inPlayer = locked.Where(p => !NOT_IN_THE_PLAYER.Contains(p.Key) && !p.Key.StartsWith("com.unity.modules.", StringComparison.Ordinal));
            foreach (var p in inPlayer)
                Assert.True(notices.Contains($"({p.Key}) {p.Value}") || notices.Contains($"{p.Key} {p.Value}"),
                    $"THIRD-PARTY-NOTICES.txt does not name {p.Key} {p.Value} (packages-lock.json): add it, with its licence and any third-party notices its folder carries, or list it in NOT_IN_THE_PLAYER if the player has none of it");
            var named = Regex.Matches(notices, @"\b(com\.unity\.[a-z0-9.-]+[a-z0-9])\)? (\d+\.\d+\.\d+)").Select(m => (name: m.Groups[1].Value, version: m.Groups[2].Value)).ToList();
            Assert.NotEmpty(named);
            foreach (var (name, version) in named)
            {
                Assert.True(locked.ContainsKey(name), $"THIRD-PARTY-NOTICES.txt names {name}, which the project no longer has");
                Assert.True(locked[name] == version, $"THIRD-PARTY-NOTICES.txt names {name} {version}; the project locks {locked[name]}");
            }
        }

        [Fact(DisplayName = "the third-party notices name the Unity version the project is made with")]
        public void TheNoticesNameTheProjectsUnityVersion()
        {
            var m = Regex.Match(File.ReadAllText(Path.Combine(UnityDir(), "WareFlow", "ProjectSettings", "ProjectVersion.txt")), @"m_EditorVersion: (\S+)");
            Assert.True(m.Success, "no m_EditorVersion in ProjectVersion.txt");
            Assert.Contains($"made with Unity {m.Groups[1].Value},", Notices());
        }

        [Fact(DisplayName = "every font the game has is a Barlow face, and the OFL that covers them names the Barlow Project Authors, as the notices do")]
        public void EveryFontIsCoveredByTheShippedOfl()
        {
            var fonts = Directory.GetFiles(Assets, "*.*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileName)
                .ToList();
            Assert.NotEmpty(fonts);
            foreach (var f in fonts) Assert.True(f.StartsWith("Barlow", StringComparison.Ordinal), $"{f} is not a Barlow face: ship its own licence and name it in THIRD-PARTY-NOTICES.txt");
            string ofl = File.ReadAllText(Path.Combine(Assets, "WareFlow", "Resources", "Fonts", "OFL.txt"));
            Assert.Contains("SIL Open Font License, Version 1.1", ofl);
            Assert.Contains("Copyright 2017 The Barlow Project Authors", ofl);
            Assert.Contains("Copyright 2017 The Barlow Project Authors", Notices());
            Assert.Contains("SIL Open Font License, Version 1.1", Notices());
        }

        [Fact(DisplayName = "every credits and licence file BuildTools copies beside the exe is under Assets, and the installer packs the same files")]
        public void BuildToolsAndTheInstallerShipTheSameNotices()
        {
            string build = File.ReadAllText(Path.Combine(Assets, "WareFlow", "Game", "Editor", "BuildTools.cs"));
            var copied = Regex.Matches(build, @"\(""(WareFlow/[^""]+)"", ""([^""]+)""\)").Select(m => (from: m.Groups[1].Value, to: m.Groups[2].Value)).ToList();
            // the sounds' and the surface textures' credits, the fonts' licence and the notices
            Assert.Equal(4, copied.Count);
            foreach (var (from, _) in copied) Assert.True(File.Exists(Path.Combine(Assets, from)), $"BuildTools copies Assets/{from}, which is not there");
            string installer = File.ReadAllText(Path.Combine(UnityDir(), "Installer", "build-installer.ps1"));
            var m = Regex.Match(installer, @"^\$notices = @\(([^)]*)\)", RegexOptions.Multiline);
            Assert.True(m.Success, "no $notices list in build-installer.ps1");
            var packed = Regex.Matches(m.Groups[1].Value, @"'([^']+)'").Select(x => x.Groups[1].Value);
            Assert.Equal(copied.Select(c => c.to).OrderBy(x => x, StringComparer.Ordinal), packed.OrderBy(x => x, StringComparer.Ordinal));
        }
    }
}
