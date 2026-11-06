using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using WareFlow.Game;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The game's save safety with no Unity in it (Game/SafeFile.cs, Game/SlotOrder.cs and the profile's reading in
    /// Game/PlayerProfile.cs): a file written whole or not at all, the file it replaces kept as a backup, a failed write
    /// leaving the old file as it was, Continue's latest career by the time it was saved, and a profile keeping when it
    /// was made. Each file test works in a folder of its own under the system's temp folder.
    /// </summary>
    public class SafeFileTests : IDisposable
    {
        readonly string dir = Path.Combine(Path.GetTempPath(), "wareflow-safefile-" + Guid.NewGuid().ToString("N"));

        public SafeFileTests() => Directory.CreateDirectory(dir);

        public void Dispose()
        {
            try
            {
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(dir, true);
            }
            catch (Exception)
            {
                // (a temp folder left behind is no failure of the code under test)
            }
        }

        string At(string name) => Path.Combine(dir, name);

        [Fact(DisplayName = "a new file is written whole, a replaced one is kept as the backup with its old text, and no .tmp is left")]
        public void AReplacedFileIsKeptAsTheBackup()
        {
            string path = At("slot1.json"), bak = path + ".bak";
            Assert.Null(SafeFile.WriteAtomic(path, "one", bak));
            Assert.Equal("one", File.ReadAllText(path));
            Assert.False(File.Exists(bak));
            Assert.Null(SafeFile.WriteAtomic(path, "two", bak));
            Assert.Equal("two", File.ReadAllText(path));
            Assert.Equal("one", File.ReadAllText(bak));
            Assert.Null(SafeFile.WriteAtomic(path, "three", bak));
            Assert.Equal("three", File.ReadAllText(path));
            Assert.Equal("two", File.ReadAllText(bak));
            Assert.False(File.Exists(path + ".tmp"));
        }

        [Fact(DisplayName = "without a backup path the file is replaced and nothing is kept beside it; the text is UTF-8 without a byte order mark, as File.WriteAllText writes it")]
        public void WithoutABackupNothingIsKept()
        {
            string path = At("settings.json");
            Assert.Null(SafeFile.WriteAtomic(path, "{\"a\":1}", null));
            Assert.Null(SafeFile.WriteAtomic(path, "{\"badge\":\"rosé\"}", null));
            Assert.Equal(new[] { path }, Directory.GetFiles(dir));
            var bytes = File.ReadAllBytes(path);
            Assert.Equal((byte)'{', bytes[0]);
            Assert.Equal("{\"badge\":\"rosé\"}", File.ReadAllText(path));
        }

        [Fact(DisplayName = "the folder is made when it is not there yet")]
        public void TheFolderIsMade()
        {
            string path = Path.Combine(dir, "saves", "deeper", "profile.json");
            Assert.Null(SafeFile.WriteAtomic(path, "x", null));
            Assert.Equal("x", File.ReadAllText(path));
        }

        [Fact(DisplayName = "a write over a directory fails with the reason and leaves the directory, its file and no .tmp")]
        public void AWriteOverADirectoryFails()
        {
            string path = At("slot2.json");
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "inside.txt"), "kept");
            string why = SafeFile.WriteAtomic(path, "new", path + ".bak");
            Assert.False(string.IsNullOrEmpty(why));
            Assert.True(Directory.Exists(path));
            Assert.Equal("kept", File.ReadAllText(Path.Combine(path, "inside.txt")));
            Assert.False(File.Exists(path + ".tmp"));
            Assert.False(File.Exists(path + ".bak"));
        }

        [Fact(DisplayName = "a write over a read-only file fails with the reason and leaves the old text, its backup and no .tmp")]
        public void AWriteOverAReadOnlyFileFails()
        {
            string path = At("slot3.json"), bak = path + ".bak";
            Assert.Null(SafeFile.WriteAtomic(path, "old", bak));
            Assert.Null(SafeFile.WriteAtomic(path, "older kept", bak));
            File.SetAttributes(path, FileAttributes.ReadOnly);
            string why = SafeFile.WriteAtomic(path, "new", bak);
            Assert.False(string.IsNullOrEmpty(why));
            Assert.Equal("older kept", File.ReadAllText(path));
            Assert.Equal("old", File.ReadAllText(bak));
            Assert.False(File.Exists(path + ".tmp"));
        }

        [Fact(DisplayName = "a write over a file another program holds open fails with the reason and leaves the old text and no .tmp")]
        public void AWriteOverAHeldFileFails()
        {
            string path = At("slot1.json");
            Assert.Null(SafeFile.WriteAtomic(path, "old", null));
            string why;
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) why = SafeFile.WriteAtomic(path, "new", path + ".bak");
            Assert.False(string.IsNullOrEmpty(why));
            Assert.Equal("old", File.ReadAllText(path));
            Assert.False(File.Exists(path + ".tmp"));
        }

        [Fact(DisplayName = "a replace that failed part way, the old file moved aside and the new one not in place, puts the new text in place and drops an internal backup")]
        public void APartReplaceKeepsTheNewText()
        {
            // the state Windows' ReplaceFile documents for ERROR_UNABLE_TO_MOVE_REPLACEMENT: no file under its name, the
            // old text in the backup, the new text still in the .tmp
            string path = At("settings.json"), tmp = path + ".tmp", bak = path + ".old";
            File.WriteAllText(bak, "old");
            File.WriteAllText(tmp, "new");
            Assert.True(SafeFile.Recover(path, tmp, bak, false, true));
            Assert.Equal("new", File.ReadAllText(path));
            Assert.Equal(new[] { path }, Directory.GetFiles(dir));
            // a backup the caller asked for stays
            string slot = At("slot1.json");
            File.WriteAllText(slot + ".bak", "old");
            File.WriteAllText(slot + ".tmp", "new");
            Assert.True(SafeFile.Recover(slot, slot + ".tmp", slot + ".bak", true, true));
            Assert.Equal("new", File.ReadAllText(slot));
            Assert.Equal("old", File.ReadAllText(slot + ".bak"));
            Assert.False(File.Exists(slot + ".tmp"));
        }

        [Fact(DisplayName = "a replace that failed part way with no new text to move in puts the old text back from the backup")]
        public void APartReplaceWithoutTheNewTextRestoresTheOld()
        {
            string path = At("profile.json"), tmp = path + ".tmp", bak = path + ".old";
            File.WriteAllText(bak, "old");
            Assert.False(SafeFile.Recover(path, tmp, bak, false, true));
            Assert.Equal("old", File.ReadAllText(path));
            // nothing else touched: a write that did not get as far as a replace leaves the file and takes the .tmp away
            File.WriteAllText(tmp, "half");
            Assert.False(SafeFile.Recover(path, tmp, bak, false, true));
            Assert.Equal("old", File.ReadAllText(path));
            Assert.False(File.Exists(tmp));
        }

        [Fact(DisplayName = "a write into a folder that cannot be written to fails with the reason and leaves the old file as it was")]
        public void AWriteIntoAReadOnlyFolderFails()
        {
            if (!OperatingSystem.IsWindows()) return;
            string folder = At("locked");
            string path = Path.Combine(folder, "slot1.json");
            Assert.Null(SafeFile.WriteAtomic(path, "old", null));
            // no new files in the folder for this user (Windows ignores a folder's read-only attribute, so an access rule says it)
            var info = new DirectoryInfo(folder);
            var me = WindowsIdentity.GetCurrent().User;
            var deny = new FileSystemAccessRule(me, FileSystemRights.CreateFiles, AccessControlType.Deny);
            var acl = info.GetAccessControl();
            acl.AddAccessRule(deny);
            info.SetAccessControl(acl);
            string why;
            try
            {
                why = SafeFile.WriteAtomic(path, "new", path + ".bak");
            }
            finally
            {
                acl = info.GetAccessControl();
                acl.RemoveAccessRule(deny);
                info.SetAccessControl(acl);
            }
            Assert.False(string.IsNullOrEmpty(why));
            Assert.Equal("old", File.ReadAllText(path));
            Assert.Equal(new[] { path }, Directory.GetFiles(folder));
        }

        // ------------------------------------------------------------------ the latest career

        sealed class Slot
        {
            public int slot;
            public string savedAt;
            public bool unreadable;
        }

        static int? Latest(params Slot[] slots) => SlotOrder.Latest(slots, s => s != null && !s.unreadable, s => s.savedAt)?.slot;

        [Fact(DisplayName = "Continue takes the career saved last across a year boundary, whether savedAt is ISO or the month-first text a date gave")]
        public void TheLatestCareerAcrossAYearBoundary()
        {
            Assert.Equal(2, Latest(new Slot { slot = 1, savedAt = "2026-12-31T23:59:59.000Z" }, new Slot { slot = 2, savedAt = "2027-01-01T00:00:01.000Z" }));
            Assert.Equal(1, Latest(new Slot { slot = 1, savedAt = "2027-01-01T00:00:01.000Z" }, new Slot { slot = 2, savedAt = "2026-12-31T23:59:59.000Z" }));
            // the text the title screen used to compare: by its characters the December save looked the later one
            Assert.True(string.CompareOrdinal("12/31/2026 23:59:59", "01/01/2027 00:00:01") > 0);
            Assert.Equal(2, Latest(new Slot { slot = 1, savedAt = "12/31/2026 23:59:59" }, new Slot { slot = 2, savedAt = "01/01/2027 00:00:01" }));
            // a time with its zone is compared at the same instant: 00:30 in a zone an hour ahead is 23:30 the night before
            Assert.Equal(2, Latest(new Slot { slot = 1, savedAt = "2027-01-01T00:30:00+01:00" }, new Slot { slot = 2, savedAt = "2026-12-31T23:45:00.000Z" }));
        }

        [Fact(DisplayName = "on a tie the lower slot wins, the same moment however its text is written")]
        public void ATieGoesToTheLowerSlot()
        {
            Assert.Equal(1, Latest(new Slot { slot = 1, savedAt = "2026-11-06T10:00:00.000Z" }, new Slot { slot = 2, savedAt = "2026-11-06T10:00:00.000Z" }, new Slot { slot = 3, savedAt = "2026-11-06T09:00:00.000Z" }));
            Assert.Equal(2, Latest(new Slot { slot = 2, savedAt = "2026-11-06T10:00:00.000Z" }, new Slot { slot = 3, savedAt = "2026-11-06T10:00:00.0000000Z" }));
        }

        [Fact(DisplayName = "empty and unreadable slots do not count, and a save whose time cannot be read comes after any with one")]
        public void OnlyReadableSlotsCount()
        {
            Assert.Null(Latest(null, null, null));
            Assert.Null(Latest(new Slot { slot = 1, savedAt = "2026-11-06T10:00:00.000Z", unreadable = true }));
            Assert.Equal(3, Latest(null, new Slot { slot = 2, savedAt = "2027-01-01T00:00:00.000Z", unreadable = true }, new Slot { slot = 3, savedAt = "2026-01-01T00:00:00.000Z" }));
            Assert.Equal(2, Latest(new Slot { slot = 1, savedAt = "not a time" }, new Slot { slot = 2, savedAt = "2020-01-01T00:00:00.000Z" }));
            Assert.Equal(2, Latest(new Slot { slot = 2, savedAt = "2020-01-01T00:00:00.000Z" }, new Slot { slot = 3, savedAt = null }));
            Assert.Equal(1, Latest(new Slot { slot = 1, savedAt = "" }, new Slot { slot = 2, savedAt = "never" }));
            var all = new List<Slot> { new Slot { slot = 1, savedAt = "2026-06-01T12:00:00.000Z" } };
            Assert.Same(all[0], SlotOrder.Latest(all, s => true, s => s.savedAt));
        }

        // ------------------------------------------------------------------ the profile

        [Fact(DisplayName = "a stored profile keeps when it was made, and text after it or text that is not JSON is still refused")]
        public void AProfileKeepsItsCreatedAt()
        {
            const string stored = "{\"version\":1,\"name\":\"Andrew Epps\",\"title\":\"Operations Manager\",\"badge\":\"blue\",\"createdAt\":\"2026-03-04T05:06:07.890Z\"}";
            var p = Profiles.Parse(stored);
            Assert.NotNull(p);
            Assert.Equal("2026-03-04T05:06:07.890Z", p.createdAt);
            Assert.Equal(stored, p.ToJson());
            // without a createdAt it is taken as made at the start of 1970, as the original's
            Assert.Equal("1970-01-01T00:00:00.000Z", Profiles.Parse("{\"name\":\"Sam\"}").createdAt);
            Assert.Null(Profiles.Parse(stored + " trailing"));
            Assert.Null(Profiles.Parse("not json"));
            Assert.Null(Profiles.Parse(""));
        }
    }
}
