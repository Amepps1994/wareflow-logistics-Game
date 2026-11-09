using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using WareFlow.Game;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// Problem reports with no Unity in them (Game/ProblemReport.cs): what goes into the zip and its README, logs cut to
    /// their last part, files that are missing or too big left out and said so, the player's folders taken out of the
    /// text and a save copied byte for byte; the running marker that tells the next start the last run never quit; the
    /// build's stamp. Each test works in a folder of its own under the system's temp folder.
    /// </summary>
    public class ProblemReportTests : IDisposable
    {
        readonly string dir = Path.Combine(Path.GetTempPath(), "wareflow-report-" + Guid.NewGuid().ToString("N"));
        static readonly DateTime NOW = new DateTime(2026, 11, 9, 14, 30, 0, DateTimeKind.Utc);
        const string PROFILE = @"C:\Users\sam";

        public ProblemReportTests() => Directory.CreateDirectory(dir);

        public void Dispose()
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch (Exception)
            {
                // (a temp folder left behind is no failure of the code under test)
            }
        }

        string At(string name) => Path.Combine(dir, name);

        static Dictionary<string, byte[]> Entries(string zip)
        {
            var o = new Dictionary<string, byte[]>();
            using (var a = ZipFile.OpenRead(zip))
                foreach (var e in a.Entries)
                    using (var s = e.Open())
                    using (var m = new MemoryStream())
                    {
                        s.CopyTo(m);
                        o[e.FullName] = m.ToArray();
                    }
            return o;
        }

        static string Text(Dictionary<string, byte[]> e, string name) => Encoding.UTF8.GetString(e[name]);

        static string[] Sorted(IEnumerable<string> keys)
        {
            var a = new List<string>(keys);
            a.Sort(StringComparer.Ordinal);
            return a.ToArray();
        }

        [Fact(DisplayName = "a report zips its texts and files, each listed in a README that says nothing was sent")]
        public void AReportHoldsItsPartsAndAReadme()
        {
            File.WriteAllText(At("Player.log"), "Initialize engine version: 6000.6.8f1\nWareFlow: started\n");
            long logLength = new FileInfo(At("Player.log")).Length;
            var r = new ProblemReport(PROFILE);
            r.AddFacts("report.txt", new[] { ("WareFlow", "2.2.0"), ("Graphics card", "Intel(R) Arc(TM) A770") }, "the version and this computer");
            r.AddFile("Player.log", At("Player.log"), 1024, true, "the game's log");
            r.AddText("settings.json", "{\"sound\":true}", "your settings");
            r.Note("A note for the reader.");
            string zip = At("report.zip");
            Assert.Null(r.Write(zip, NOW));
            var e = Entries(zip);
            Assert.Equal(new[] { "Player.log", ProblemReport.README, "report.txt", "settings.json" }, Sorted(e.Keys));
            Assert.Equal("WareFlow:      2.2.0\r\nGraphics card: Intel(R) Arc(TM) A770\r\n", Text(e, "report.txt"));
            Assert.Equal("Initialize engine version: 6000.6.8f1\nWareFlow: started\n", Text(e, "Player.log"));
            Assert.Equal("{\"sound\":true}", Text(e, "settings.json"));
            string readme = Text(e, ProblemReport.README);
            Assert.StartsWith("WareFlow problem report\r\nSaved 2026-11-09 14:30 UTC. Nothing was sent", readme);
            Assert.Contains("- report.txt: the version and this computer (", readme);
            Assert.Contains($"- Player.log: the game's log ({logLength} bytes)", readme);
            Assert.Contains("- settings.json: your settings (14 bytes)", readme);
            Assert.Contains("- A note for the reader.", readme);
            Assert.False(File.Exists(zip + ".tmp"));
        }

        [Fact(DisplayName = "a log over its limit keeps its last part from the start of a line, and the README says how much of it")]
        public void ALongLogKeepsItsLastPart()
        {
            var sb = new StringBuilder();
            // 2,000 lines of 10 bytes: 20,000 bytes
            for (int i = 0; i < 2000; i++) sb.Append("line ").Append(i.ToString("0000")).Append('\n');
            File.WriteAllText(At("Player.log"), sb.ToString());
            // a cut on a line's start keeps that line
            var r = new ProblemReport(null);
            r.AddFile("Player.log", At("Player.log"), 1000, true);
            Assert.Null(r.Write(At("a.zip"), NOW));
            var e = Entries(At("a.zip"));
            string log = Text(e, "Player.log");
            Assert.StartsWith("line 1900\n", log);
            Assert.EndsWith("line 1999\n", log);
            Assert.Equal(1000, log.Length);
            Assert.Contains("- Player.log (the last 1000 bytes of 19.5 KB)", Text(e, ProblemReport.README));
            // a cut inside a line drops the rest of it
            r = new ProblemReport(null);
            r.AddFile("Player.log", At("Player.log"), 995, true);
            Assert.Null(r.Write(At("b.zip"), NOW));
            log = Text(Entries(At("b.zip")), "Player.log");
            Assert.StartsWith("line 1901\n", log);
            Assert.Equal(990, log.Length);
        }

        [Fact(DisplayName = "a save goes in byte for byte with nothing taken out; a missing file or one over its limit is left out and the README says why")]
        public void FilesLeftOutAreSaid()
        {
            File.WriteAllText(At("slot1.json"), "{\"note\":\"C:\\Users\\sam\\Documents\",\"badge\":\"rosé\"}");
            File.WriteAllBytes(At("big.json"), new byte[2048]);
            var r = new ProblemReport(PROFILE);
            r.AddFile("save/slot1.json", At("slot1.json"), 4096, false, "the saved game");
            r.AddFile("save/big.json", At("big.json"), 1024, false, "a big file");
            r.AddFile("Player-prev.log", At("Player-prev.log"), 1024, true, "the log of the run before");
            r.AddFile("none.log", null, 0, true);
            Assert.Null(r.Write(At("r.zip"), NOW));
            var e = Entries(At("r.zip"));
            Assert.Equal(File.ReadAllBytes(At("slot1.json")), e["save/slot1.json"]);
            Assert.DoesNotContain("save/big.json", e.Keys);
            Assert.DoesNotContain("Player-prev.log", e.Keys);
            string readme = Text(e, ProblemReport.README);
            Assert.Contains("- save/slot1.json: the saved game (", readme);
            Assert.Contains("as it is on the disk)", readme);
            Assert.Contains("- save/big.json: a big file: 2.0 KB, more than the 1.0 KB a report takes, so left out", readme);
            Assert.Contains("- Player-prev.log: the log of the run before: not on this computer, so left out", readme);
            Assert.Contains("- none.log: not on this computer, so left out", readme);
        }

        [Fact(DisplayName = "the user's folder and the temp folder are written %USERPROFILE% and %TEMP% with either slash and in any case; a longer name that only starts the same, and a drive's root, are left alone")]
        public void FoldersAreTakenOut()
        {
            string text = @"C:\Users\Sam\AppData\LocalLow\WareFlow\WareFlow\saves" + "\n"
                + "Loading C:/Users/sam/AppData/Local/Temp/WareFlow/x.png\n"
                + @"C:\Users\samantha\file.txt" + "\n"
                + @"C:\Users\SAM~1\AppData\Local\Temp\a";
            Assert.Equal(@"%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\saves" + "\n"
                + "Loading %USERPROFILE%/AppData/Local/Temp/WareFlow/x.png\n"
                + @"C:\Users\samantha\file.txt" + "\n"
                + @"%TEMP%\a", ProblemReport.Redact(text, @"C:\Users\sam", @"C:\Users\SAM~1\AppData\Local\Temp\"));
            Assert.Equal("nothing to hide", ProblemReport.Redact("nothing to hide", null, null));
            Assert.Equal(@"C:\Windows", ProblemReport.Redact(@"C:\Windows", @"C:\", null));
            Assert.Equal("", ProblemReport.Redact(null, PROFILE, null));
        }

        [Fact(DisplayName = "the texts, logs and notes in a report have the player's folders taken out, and the README says how they are written")]
        public void AReportTakesOutTheFolders()
        {
            File.WriteAllText(At("Player.log"), "Loading C:/Users/sam/AppData/LocalLow/WareFlow/WareFlow/saves/settings.json\n");
            var r = new ProblemReport(PROFILE);
            r.AddFacts("report.txt", new[] { ("Saves folder", @"C:\Users\sam\AppData\LocalLow\WareFlow\WareFlow\saves") });
            r.AddFile("Player.log", At("Player.log"), 0, true);
            r.Note(@"Unity's crash dump stays in C:\Users\sam\AppData\Local\Temp\WareFlow\WareFlow\Crashes\Crash_1.");
            Assert.Null(r.Write(At("r.zip"), NOW));
            var e = Entries(At("r.zip"));
            Assert.Equal(@"Saves folder: %USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\saves" + "\r\n", Text(e, "report.txt"));
            Assert.Equal("Loading %USERPROFILE%/AppData/LocalLow/WareFlow/WareFlow/saves/settings.json\n", Text(e, "Player.log"));
            string readme = Text(e, ProblemReport.README);
            Assert.Contains(@"%USERPROFILE%\AppData\Local\Temp\WareFlow\WareFlow\Crashes\Crash_1", readme);
            Assert.Contains("your Windows user folder is written %USERPROFILE%", readme);
            Assert.DoesNotContain(@"\sam", readme);
        }

        [Fact(DisplayName = "the user's name is taken out where it stands outside a folder: Unity's stack walker and crash handler lines, and any whole word that is one of the user's names")]
        public void TheUsersNameIsTakenOut()
        {
            File.WriteAllText(At("Player-prev.log"), "Crash!!!\nSymInit: Symbol-SearchPath: '.;C:\\Users\\sam\\x', symOptions: 530, UserName: 'Sam'\nOS-Version: 10.0.0\n");
            File.WriteAllText(At("error.log"), "D:\\Games\\WareFlow\\WareFlow.exe, run by sam.\nsam's samples\n");
            var r = new ProblemReport(PROFILE, null, new[] { "sam", "Samuel.Jones" });
            r.AddFile("Player-prev.log", At("Player-prev.log"), 0, true);
            r.AddFile("crash/error.log", At("error.log"), 0, true);
            r.AddText("report.txt", "Signed in as Samuel.Jones on PC-1\n");
            Assert.Null(r.Write(At("r.zip"), NOW));
            var e = Entries(At("r.zip"));
            string prev = Text(e, "Player-prev.log");
            Assert.Contains("UserName: '%USERNAME%'", prev);
            Assert.Contains("%USERPROFILE%\\x", prev);
            Assert.DoesNotContain("sam", prev, StringComparison.OrdinalIgnoreCase);
            string crash = Text(e, "crash/error.log");
            Assert.Contains("run by %USERNAME%.", crash);
            // a whole word only: "samples" stays
            Assert.Contains("%USERNAME%'s samples", crash);
            Assert.Equal("Signed in as %USERNAME% on PC-1\n", Text(e, "report.txt"));
            Assert.Contains("your Windows user name %USERNAME%", Text(e, ProblemReport.README));
            // with no names given, Unity's two forms are still taken out
            Assert.Equal("UserName: '%USERNAME%', run by %USERNAME%.", ProblemReport.Redact("UserName: 'kim', run by kim.", null, null));
        }

        [Fact(DisplayName = "a report replaces a file already at its name, leaves no .tmp, and refuses to be written over one of the files it reads")]
        public void WritingTheZip()
        {
            File.WriteAllText(At("Player.log"), "log\n");
            File.WriteAllText(At("report.zip"), "an older report");
            var r = new ProblemReport(null);
            r.AddFile("Player.log", At("Player.log"), 0, true);
            Assert.Null(r.Write(At("report.zip"), NOW));
            Assert.Equal("log\n", Text(Entries(At("report.zip")), "Player.log"));
            Assert.False(File.Exists(At("report.zip.tmp")));
            Assert.NotNull(r.Write(At("Player.log"), NOW));
            Assert.Equal("log\n", File.ReadAllText(At("Player.log")));
            Assert.NotNull(r.Write(null, NOW));
        }

        [Fact(DisplayName = "a log the game still has open for writing is read all the same")]
        public void ALogStillBeingWrittenIsRead()
        {
            string log = At("Player.log");
            using (var w = new FileStream(log, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            {
                var b = Encoding.UTF8.GetBytes("still running\n");
                w.Write(b, 0, b.Length);
                w.Flush();
                var r = new ProblemReport(null);
                r.AddFile("Player.log", log, 0, true);
                Assert.Null(r.Write(At("r.zip"), NOW));
            }
            Assert.Equal("still running\n", Text(Entries(At("r.zip")), "Player.log"));
        }

        [Fact(DisplayName = "a log that ends in Unity's crash report reads as a crash; one with errors and exceptions only does not")]
        public void CrashesInTheLog()
        {
            Assert.True(ProblemReport.LooksLikeCrash("WareFlow: started\nCrash!!!\nSymInit: Symbol-SearchPath: '.'"));
            Assert.True(ProblemReport.LooksLikeCrash("========== OUTPUTTING STACK TRACE ==================\n0x00007FF8 (UnityPlayer)"));
            Assert.False(ProblemReport.LooksLikeCrash("NullReferenceException: Object reference not set to an instance of an object\n  at WareFlow.Game.Hud.Update ()"));
            Assert.False(ProblemReport.LooksLikeCrash(""));
            Assert.False(ProblemReport.LooksLikeCrash(null));
            Assert.Null(ProblemReport.ReadTailOrNull(At("none.log"), 100));
            Assert.Null(ProblemReport.ReadTailOrNull(null, 100));
        }

        [Fact(DisplayName = "the running marker: nothing on a first start or after a clean quit; a start after a run that never quit gets that run's start, version and process")]
        public void TheRunningMarker()
        {
            string saves = At("saves");
            Assert.Null(RunMarker.Begin(saves, "2.2.0", 4242, NOW, out string why));
            Assert.Null(why);
            Assert.True(File.Exists(Path.Combine(saves, RunMarker.FILE)));
            // the run never quit: the next start finds it, and writes its own in its place
            var left = RunMarker.Begin(saves, "2.2.1", 77, NOW.AddHours(2), out why);
            Assert.NotNull(left);
            Assert.Equal("2026-11-09T14:30:00Z", left.startedAt);
            Assert.Equal("2.2.0", left.version);
            Assert.Equal(4242L, left.pid);
            Assert.Equal("2.2.1", RunMarker.Read(Path.Combine(saves, RunMarker.FILE)).version);
            // that one quits: its marker goes, and the start after it finds nothing
            RunMarker.End(saves);
            Assert.False(File.Exists(Path.Combine(saves, RunMarker.FILE)));
            Assert.Null(RunMarker.Begin(saves, "2.2.1", 78, NOW.AddHours(3), out _));
            Assert.Equal(new[] { Path.Combine(saves, RunMarker.FILE) }, Directory.GetFiles(saves));
        }

        [Fact(DisplayName = "a running marker that cannot be read still says the last run never quit; one that cannot be written says why; ending in a folder that is not there does nothing")]
        public void AnUnreadableMarker()
        {
            string saves = At("saves");
            Directory.CreateDirectory(saves);
            File.WriteAllText(Path.Combine(saves, RunMarker.FILE), "{not json");
            var left = RunMarker.Begin(saves, "2.2.0", 1, NOW, out _);
            Assert.NotNull(left);
            Assert.Null(left.startedAt);
            Assert.Null(left.version);
            Assert.Equal(0L, left.pid);
            // (no folder to write in: nothing found, nothing written in the current folder, and the reason instead of a throw)
            Assert.Null(RunMarker.Begin(null, "2.2.0", 1, NOW, out string why));
            Assert.NotNull(why);
            Assert.Null(RunMarker.Begin("", "2.2.0", 1, NOW, out why));
            Assert.NotNull(why);
            RunMarker.End(At("no-such-folder"));
            RunMarker.End(null);
            RunMarker.End("");
        }

        [Fact(DisplayName = "the build's stamp is read back as BuildTools writes it, and a missing or damaged one is unknown")]
        public void TheBuildStamp()
        {
            string path = At(ProblemReport.STAMP_FILE);
            File.WriteAllText(path, ProblemReport.StampJson("2.2.0", "3adb4cb1a2b3", true, NOW, "6000.6.8f1"));
            var s = ProblemReport.ReadStamp(path);
            Assert.Equal("2.2.0", s.version);
            Assert.Equal("3adb4cb1a2b3", s.commit);
            Assert.True(s.dirty);
            Assert.Equal("2026-11-09T14:30:00Z", s.builtAt);
            Assert.Equal("commit 3adb4cb1a2b3 plus changes not yet committed, built 2026-11-09T14:30:00Z with Unity 6000.6.8f1", ProblemReport.StampText(s));
            File.WriteAllText(path, ProblemReport.StampJson("2.2.0", null, false, NOW, null));
            Assert.Equal("commit unknown (git was not there when it was built), built 2026-11-09T14:30:00Z", ProblemReport.StampText(ProblemReport.ReadStamp(path)));
            Assert.Null(ProblemReport.ReadStamp(At("none.json")));
            File.WriteAllText(path, "<html>");
            Assert.Null(ProblemReport.ReadStamp(path));
            Assert.Equal("unknown (this copy has no build-info.json)", ProblemReport.StampText(null));
        }

        [Fact(DisplayName = "the suggested name carries the local date and time, the facts line up after their names, and sizes read as people read them")]
        public void NamesFactsAndSizes()
        {
            Assert.Equal("wareflow-problem-report-2026-11-09-0905.zip", ProblemReport.SuggestedName(new DateTime(2026, 11, 9, 9, 5, 30)));
            Assert.Equal("A:    1\r\nLong: 2\r\n", ProblemReport.Facts(new[] { ("A", "1"), ("Long", "2") }));
            Assert.Equal("512 bytes", ProblemReport.Size(512));
            Assert.Equal("1.5 KB", ProblemReport.Size(1536));
            Assert.Equal("8.0 MB", ProblemReport.Size(8L * 1024 * 1024));
        }

        [Fact(DisplayName = "the saves folder's list names each file with its size and time, then its folders, and says when the folder is not there")]
        public void TheSavesFolderList()
        {
            string saves = At("saves");
            Directory.CreateDirectory(Path.Combine(saves, "slot1.json.tmp"));
            File.WriteAllText(Path.Combine(saves, "slot1.json"), "{}");
            File.SetLastWriteTimeUtc(Path.Combine(saves, "slot1.json"), NOW);
            Assert.Equal("slot1.json  2 bytes  2026-11-09 14:30:00 UTC\r\nslot1.json.tmp/  folder\r\n", ProblemReport.Listing(saves));
            Assert.Equal("(the folder is not there)\r\n", ProblemReport.Listing(At("gone")));
            Directory.CreateDirectory(At("empty"));
            Assert.Equal("(the folder is empty)\r\n", ProblemReport.Listing(At("empty")));
        }

        [Fact(DisplayName = "the newest crash folder since the cut-off is found, and none when all are older or there is no folder")]
        public void TheNewestCrashFolder()
        {
            string crashes = At("Crashes");
            foreach (var (name, days) in new[] { ("Crash_2026-10-01", -40), ("Crash_2026-11-07", -2), ("Crash_2026-11-08", -1) })
                Directory.CreateDirectory(Path.Combine(crashes, name)).LastWriteTimeUtc = NOW.AddDays(days);
            Assert.Equal(Path.Combine(crashes, "Crash_2026-11-08"), ProblemReport.NewestFolder(crashes, NOW.AddDays(-14)));
            Assert.Null(ProblemReport.NewestFolder(crashes, NOW));
            Assert.Null(ProblemReport.NewestFolder(At("none"), NOW.AddDays(-14)));
        }
    }
}
