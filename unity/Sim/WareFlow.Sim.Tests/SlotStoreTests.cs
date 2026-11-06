using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Game;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Tests.Ported;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The save slots' files with no Unity in them (Game/SlotStore.cs, what GameRunner delegates to): a career saved and
    /// read back, the save it replaces kept as the .bak, a failed write leaving the old file and saying why, imports of a
    /// damaged file, a save from a newer version and a good one, a delete moving the slot to .deleted, the first free slot
    /// and Continue's latest career. Each test works in a folder of its own under the system's temp folder, with saves
    /// made by SaveSystem from a harness game.
    /// </summary>
    public class SlotStoreTests : IDisposable
    {
        readonly string dir = Path.Combine(Path.GetTempPath(), "wareflow-slots-" + Guid.NewGuid().ToString("N"));
        readonly List<string> warnings = new List<string>();
        readonly SlotStore store;

        public SlotStoreTests()
        {
            Directory.CreateDirectory(dir);
            store = new SlotStore(dir, warnings.Add);
        }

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

        /// <summary>A new game's site run on for a while, as the game runs it (a network of one).</summary>
        static Network Played(int ticks = 600, int seed = Harness.SEED)
        {
            var net = new Network(new List<GameState> { Harness.Create(seed: seed).s });
            for (int i = 0; i < ticks; i++)
            {
                net.Tick();
                if (i % 60 == 0) net.DrainEffects();
            }
            return net;
        }

        /// <summary>A save's text for a site, as the game writes it, with the moment it was saved when given.</summary>
        static string SaveText(GameState s, string savedAt = null)
        {
            var file = SaveSystem.MakeSaveFile(s, new JObject());
            if (savedAt != null) file.savedAt = savedAt;
            return SaveSystem.Serialize(file);
        }

        /// <summary>A save's text parsed as the game parses it (savedAt kept as its text).</summary>
        static JObject Parsed(string text)
        {
            using var reader = new JsonTextReader(new StringReader(text)) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None };
            return (JObject)JToken.ReadFrom(reader);
        }

        /// <summary>A save as a newer WareFlow would write it: a version past the one this game reads.</summary>
        static string NewerText(GameState s)
        {
            var o = Parsed(SaveText(s));
            o["version"] = SAVE.version + 1;
            return o.ToString(Formatting.None);
        }

        // ------------------------------------------------------------------ save and read

        [Fact(DisplayName = "a career saved to a slot reads back as the same sites with its settings, and its summary says where it stands")]
        public void ASavedCareerReadsBack()
        {
            var net = Played(3000);
            var active = net.Active.state;
            var settings = new JObject { ["sound"] = false, ["labels"] = "all" };
            Assert.Null(store.Save(2, active, new List<GameState>(), settings));
            Assert.True(File.Exists(At("slot2.json")));
            Assert.False(File.Exists(At("slot2.json.tmp")));
            var back = store.Read(2, out var read);
            Assert.NotNull(back);
            Assert.True(JToken.DeepEquals(settings, read));
            Assert.Equal(active.siteId, back.activeId);
            // as SaveTests' own round trip: all that loading tidies is a delivered order's list of pallets still on site
            var diff = Fixture.Diff(Fixture.ToJson(net.States), Fixture.ToJson(back.States));
            Assert.All(diff, d => Assert.Contains(".palletIds", d));
            var sum = store.Summary(2);
            Assert.False(sum.unreadable);
            Assert.Equal(2, sum.slot);
            Assert.Equal(active.day, sum.day);
            Assert.Equal(active.time, sum.time);
            Assert.Equal(active.economy.cash, sum.cash);
            Assert.Equal(active.siteId, sum.siteId);
            Assert.Equal(1, sum.sites);
            Assert.Equal(active.progress.level, sum.level);
            // savedAt is the text the save was written with, an ISO time
            Assert.Equal((string)Parsed(File.ReadAllText(At("slot2.json")))["savedAt"], sum.savedAt);
            Assert.NotNull(SlotOrder.SavedAt(sum.savedAt));
            Assert.Empty(warnings);
        }

        [Fact(DisplayName = "a save over a slot keeps the career it replaced as slotN.json.bak, one generation back")]
        public void AReplacedSaveIsKeptAsTheBak()
        {
            var net = Played(300);
            Assert.Null(store.Save(1, net.Active.state, null, new JObject()));
            double first = net.Active.state.time;
            Assert.False(File.Exists(At("slot1.json.bak")));
            for (int i = 0; i < 300; i++) net.Tick();
            Assert.Null(store.Save(1, net.Active.state, null, new JObject()));
            double second = net.Active.state.time;
            Assert.True(second > first);
            Assert.Equal(second, SaveSystem.RestoreSave(File.ReadAllText(At("slot1.json"))).state.time);
            Assert.Equal(first, SaveSystem.RestoreSave(File.ReadAllText(At("slot1.json.bak"))).state.time);
            Assert.Equal(second, store.Summary(1).time);
        }

        [Fact(DisplayName = "a save into a read-only slot fails with the reason, and the save there before, its summary and its backup stay as they were")]
        public void AFailedSaveLeavesTheOldFile()
        {
            var net = Played(300);
            Assert.Null(store.Save(3, net.Active.state, null, new JObject()));
            Assert.Null(store.Save(3, net.Active.state, null, new JObject()));
            string before = File.ReadAllText(At("slot3.json")), bak = File.ReadAllText(At("slot3.json.bak"));
            var sumBefore = store.Summary(3);
            File.SetAttributes(At("slot3.json"), FileAttributes.ReadOnly);
            for (int i = 0; i < 300; i++) net.Tick();
            string why = store.Save(3, net.Active.state, null, new JObject());
            Assert.False(string.IsNullOrEmpty(why));
            Assert.Equal(before, File.ReadAllText(At("slot3.json")));
            Assert.Equal(bak, File.ReadAllText(At("slot3.json.bak")));
            Assert.False(File.Exists(At("slot3.json.tmp")));
            var sumAfter = store.Summary(3);
            Assert.False(sumAfter.unreadable);
            Assert.Equal(sumBefore.time, sumAfter.time);
            Assert.Equal(sumBefore.savedAt, sumAfter.savedAt);
        }

        [Fact(DisplayName = "an empty slot reads as nothing and says why in the log; a damaged one reads as nothing and its summary says it cannot be read")]
        public void EmptyAndDamagedSlotsReadAsNothing()
        {
            Assert.Null(store.Read(1, out var settings));
            Assert.Null(settings);
            Assert.Single(warnings);
            Assert.StartsWith("WareFlow: slot 1 could not be read (", warnings[0]);
            Assert.Null(store.Summary(1));
            File.WriteAllText(At("slot1.json"), "{\"version\":11,\"state\":{\"time\":");
            Assert.Null(store.Read(1, out _));
            Assert.True(store.Summary(1).unreadable);
            File.WriteAllText(At("slot2.json"), "not json at all");
            var all = store.Summaries();
            Assert.Equal(SAVE.slots, all.Length);
            Assert.True(all[0].unreadable);
            Assert.True(all[1].unreadable);
            Assert.Null(all[1].savedAt);
            Assert.Null(all[2]);
            // a damaged save is no error of the system's: only the missing file was logged
            Assert.Single(warnings);
        }

        [Fact(DisplayName = "a slot's summary is read again once its file is written again")]
        public void ASummaryFollowsItsFile()
        {
            var a = Played(60, 11).Active.state;
            File.WriteAllText(At("slot1.json"), SaveText(a, "2026-11-06T10:00:00.000Z"));
            Assert.Equal("2026-11-06T10:00:00.000Z", store.Summary(1).savedAt);
            File.WriteAllText(At("slot1.json"), SaveText(a, "2026-11-06T11:00:00.000Z"));
            File.SetLastWriteTimeUtc(At("slot1.json"), DateTime.UtcNow.AddMinutes(1));
            Assert.Equal("2026-11-06T11:00:00.000Z", store.Summary(1).savedAt);
        }

        // ------------------------------------------------------------------ import

        [Fact(DisplayName = "an import of a good save writes its text into the slot, the career it replaces kept as the .bak")]
        public void AGoodSaveImports()
        {
            var old = Played(60, 11).Active.state;
            Assert.Null(store.Save(1, old, null, new JObject()));
            string oldText = File.ReadAllText(At("slot1.json"));
            string from = At("exported.json");
            string text = SaveText(Played(300, 12).Active.state);
            File.WriteAllText(from, text);
            Assert.Null(store.Import(from, 1));
            Assert.Equal(text, File.ReadAllText(At("slot1.json")));
            Assert.Equal(oldText, File.ReadAllText(At("slot1.json.bak")));
            Assert.False(store.Summary(1).unreadable);
            // into an empty slot: nothing to keep
            Assert.Null(store.Import(from, 2));
            Assert.Equal(text, File.ReadAllText(At("slot2.json")));
            Assert.False(File.Exists(At("slot2.json.bak")));
            Assert.NotNull(store.Read(2, out _));
            Assert.Empty(warnings);
        }

        [Fact(DisplayName = "an import of a missing file is refused with the system's reason, and nothing is written")]
        public void AMissingFileIsRefused()
        {
            string why = store.Import(At("nowhere.json"), 1);
            Assert.StartsWith("The file could not be read: ", why);
            Assert.False(File.Exists(At("slot1.json")));
        }

        [Fact(DisplayName = "an import of a damaged file or of a save from a newer version is refused, saying which, and the slot is left as it was")]
        public void DamagedAndNewerSavesAreRefused()
        {
            Assert.Null(store.Save(1, Played(60).Active.state, null, new JObject()));
            string before = File.ReadAllText(At("slot1.json"));
            string damaged = At("damaged.json"), newer = At("newer.json"), notASave = At("notes.txt"), noState = At("version-only.json");
            File.WriteAllText(damaged, SaveText(Played(60, 12).Active.state).Substring(0, 400));
            File.WriteAllText(newer, NewerText(Played(60, 12).Active.state));
            File.WriteAllText(notASave, "a shopping list");
            // the version this game reads, with no site in it: damaged, not newer
            File.WriteAllText(noState, $"{{\"version\":{SAVE.version}}}");
            const string Damaged = "That file is not a WareFlow save, or it is damaged.";
            Assert.Equal(Damaged, store.Import(damaged, 1));
            Assert.Equal(Damaged, store.Import(notASave, 1));
            Assert.Equal(Damaged, store.Import(noState, 1));
            Assert.Equal("That save is from a newer version of WareFlow. Update the game to load it.", store.Import(newer, 2));
            Assert.Equal(before, File.ReadAllText(At("slot1.json")));
            Assert.False(File.Exists(At("slot1.json.bak")));
            Assert.False(File.Exists(At("slot2.json")));
            Assert.Empty(warnings);
        }

        [Fact(DisplayName = "an import into a read-only slot is refused with the reason, logged, and the career there stays")]
        public void AnImportThatCannotBeWrittenIsRefused()
        {
            Assert.Null(store.Save(1, Played(60).Active.state, null, new JObject()));
            string before = File.ReadAllText(At("slot1.json"));
            File.SetAttributes(At("slot1.json"), FileAttributes.ReadOnly);
            string from = At("exported.json");
            File.WriteAllText(from, SaveText(Played(60, 12).Active.state));
            string why = store.Import(from, 1);
            Assert.StartsWith("The save could not be written to slot 1: ", why);
            Assert.Equal(before, File.ReadAllText(At("slot1.json")));
            Assert.Single(warnings);
            Assert.StartsWith($"WareFlow: could not import {from} into slot 1 ({At("slot1.json")}): ", warnings[0]);
        }

        // ------------------------------------------------------------------ export and delete

        [Fact(DisplayName = "an export copies the slot's file as it is, and one that cannot be written says so in the log")]
        public void AnExportCopiesTheFile()
        {
            Assert.Null(store.Save(2, Played(60).Active.state, null, new JObject()));
            string to = At("out.json");
            Assert.True(store.Export(2, to));
            Assert.Equal(File.ReadAllBytes(At("slot2.json")), File.ReadAllBytes(to));
            // over a file already there
            Assert.True(store.Export(2, to));
            Assert.False(store.Export(3, At("empty.json")));
            Assert.False(File.Exists(At("empty.json")));
            Assert.Single(warnings);
            Assert.StartsWith("WareFlow: could not export slot 3: ", warnings[0]);
        }

        [Fact(DisplayName = "a delete moves the slot to slotN.json.deleted, a later delete takes the place of the earlier one, and an empty slot is left alone")]
        public void ADeleteMovesTheSlotAside()
        {
            Assert.False(store.Delete(1));
            Assert.False(File.Exists(At("slot1.json.deleted")));
            var first = Played(60, 11).Active.state;
            Assert.Null(store.Save(1, first, null, new JObject()));
            string firstText = File.ReadAllText(At("slot1.json"));
            Assert.NotNull(store.Summary(1));
            Assert.True(store.Delete(1));
            Assert.False(File.Exists(At("slot1.json")));
            Assert.Equal(firstText, File.ReadAllText(At("slot1.json.deleted")));
            Assert.Null(store.Summary(1));
            Assert.Equal(1, store.FreeSlot());
            // the next career there, deleted too, is the one kept
            Assert.Null(store.Save(1, Played(60, 12).Active.state, null, new JObject()));
            string secondText = File.ReadAllText(At("slot1.json"));
            Assert.True(store.Delete(1));
            Assert.Equal(secondText, File.ReadAllText(At("slot1.json.deleted")));
            Assert.Single(Directory.GetFiles(dir, "slot1.json.deleted*"));
        }

        // ------------------------------------------------------------------ free slot and the latest career

        [Fact(DisplayName = "the free slot is the first with no file, an unreadable file holding its slot too, and 0 when all three are in use")]
        public void TheFirstFreeSlot()
        {
            Assert.Equal(1, store.FreeSlot());
            File.WriteAllText(At("slot1.json"), "damaged");
            Assert.Equal(2, store.FreeSlot());
            File.WriteAllText(At("slot3.json"), SaveText(Played(30).Active.state));
            Assert.Equal(2, store.FreeSlot());
            // a backup or a deleted career does not hold a slot
            File.WriteAllText(At("slot2.json.bak"), "x");
            File.WriteAllText(At("slot2.json.deleted"), "x");
            Assert.Equal(2, store.FreeSlot());
            File.WriteAllText(At("slot2.json"), "x");
            Assert.Equal(0, store.FreeSlot());
        }

        [Fact(DisplayName = "Continue's career is the one saved last of those that can be read, by its time and the lower slot on a tie")]
        public void TheLatestCareer()
        {
            var s = Played(30).Active.state;
            Assert.Null(SlotStore.Latest(store.Summaries()));
            File.WriteAllText(At("slot1.json"), SaveText(s, "2026-12-31T23:59:59.000Z"));
            File.WriteAllText(At("slot2.json"), SaveText(s, "2027-01-01T00:00:01.000Z"));
            Assert.Equal(2, SlotStore.Latest(store.Summaries()).slot);
            // a damaged slot never counts, however recent its file
            File.WriteAllText(At("slot3.json"), $"{{\"version\":{SAVE.version},\"savedAt\":\"2030-01-01T00:00:00.000Z\"}}");
            Assert.Equal(2, SlotStore.Latest(store.Summaries()).slot);
            // the same moment written another way is a tie
            File.WriteAllText(At("slot3.json"), SaveText(s, "2027-01-01T01:00:01+01:00"));
            File.SetLastWriteTimeUtc(At("slot3.json"), DateTime.UtcNow.AddMinutes(1));
            Assert.Equal(2, SlotStore.Latest(store.Summaries()).slot);
            File.WriteAllText(At("slot1.json"), SaveText(s, "2027-01-01T00:00:02.000Z"));
            File.SetLastWriteTimeUtc(At("slot1.json"), DateTime.UtcNow.AddMinutes(2));
            Assert.Equal(1, SlotStore.Latest(store.Summaries()).slot);
        }

        // ------------------------------------------------------------------ unreadable slots: newer versions, backups and export

        DateTime stamp = DateTime.UtcNow.AddHours(1);

        /// <summary>Write a file as another program would, its time moved on a second each time, so a summary read before is never taken for it.</summary>
        void Put(string name, string text)
        {
            File.WriteAllText(At(name), text);
            stamp = stamp.AddSeconds(1);
            File.SetLastWriteTimeUtc(At(name), stamp);
        }

        [Fact(DisplayName = "a slot a newer version wrote says so, is never Continue's career, and no backup is offered or put over it")]
        public void ANewerVersionsSaveIsKept()
        {
            var s = Played(60).Active.state;
            string newer = NewerText(s);
            Put("slot1.json", newer);
            Put("slot1.json.bak", SaveText(s));
            var sum = store.Summary(1);
            Assert.True(sum.unreadable);
            Assert.True(sum.newer);
            Assert.Null(sum.backup);
            Assert.Null(store.Read(1, out _));
            Assert.Null(SlotStore.Latest(store.Summaries()));
            string why = store.RestoreBackup(1, out var kept);
            Assert.Contains("newer version of WareFlow", why);
            Assert.Null(kept);
            Assert.Equal(newer, File.ReadAllText(At("slot1.json")));
            Assert.Empty(Directory.GetFiles(dir, "*.unreadable*"));
            // a newer version's save of the version this game reads is not one: a damaged file is only damaged
            Put("slot2.json", "{\"version\":" + SAVE.version + ",\"state\":null}");
            Assert.True(store.Summary(2).unreadable);
            Assert.False(store.Summary(2).newer);
            Assert.Equal("wareflow-slot1-newer-version.json", SlotStore.ExportName(sum));
        }

        [Fact(DisplayName = "a damaged slot whose backup loads says what the backup holds, and Restore the backup puts it in place, the damaged file kept beside it and the backup kept")]
        public void RestoreTheBackup()
        {
            var net = Played(300);
            Assert.Null(store.Save(2, net.Active.state, null, new JObject()));
            double first = net.Active.state.time;
            for (int i = 0; i < 300; i++) net.Tick();
            Assert.Null(store.Save(2, net.Active.state, null, new JObject()));
            string bak = File.ReadAllText(At("slot2.json.bak"));
            // the last save cut short (a power cut, say): its backup is the one before
            string damaged = File.ReadAllText(At("slot2.json")).Substring(0, 500);
            Put("slot2.json", damaged);
            var sum = store.Summary(2);
            Assert.True(sum.unreadable);
            Assert.False(sum.newer);
            Assert.NotNull(sum.backup);
            Assert.False(sum.backup.unreadable);
            Assert.Equal(first, sum.backup.time);
            Assert.Equal((string)Parsed(bak)["savedAt"], sum.backup.savedAt);
            Assert.Null(SlotStore.Latest(store.Summaries()));

            Assert.Null(store.RestoreBackup(2, out var kept));
            Assert.Equal(At("slot2.json.unreadable"), kept);
            Assert.Equal(damaged, File.ReadAllText(kept));
            Assert.Equal(bak, File.ReadAllText(At("slot2.json")));
            Assert.Equal(bak, File.ReadAllText(At("slot2.json.bak")));
            Assert.False(File.Exists(At("slot2.json.tmp")));
            var back = store.Summary(2);
            Assert.False(back.unreadable);
            Assert.Null(back.backup);
            Assert.Equal(first, back.time);
            Assert.Equal(first, store.Read(2, out _).Active.state.time);
            Assert.Equal(2, SlotStore.Latest(store.Summaries()).slot);

            // damaged again: the first file set aside stays, the second takes the next name
            Put("slot2.json", "{\"version\":");
            Assert.Null(store.RestoreBackup(2, out var kept2));
            Assert.Equal(At("slot2.json.unreadable.2"), kept2);
            Assert.Equal("{\"version\":", File.ReadAllText(kept2));
            Assert.Equal(damaged, File.ReadAllText(At("slot2.json.unreadable")));
            Assert.Equal(bak, File.ReadAllText(At("slot2.json")));
            Assert.Empty(warnings);
        }

        [Fact(DisplayName = "a damaged slot with no backup, or a damaged one, offers no restore, and one asked for anyway leaves every file as it was")]
        public void NoRestoreWithoutABackupThatLoads()
        {
            Put("slot3.json", "garbage");
            Assert.Null(store.Summary(3).backup);
            Assert.Equal("Slot 3 has no backup to restore.", store.RestoreBackup(3, out var kept));
            Assert.Null(kept);
            Put("slot3.json.bak", "also garbage");
            Assert.Null(store.Summary(3).backup);
            Assert.Equal("The backup of slot 3 could not be read either.", store.RestoreBackup(3, out kept));
            Assert.Null(kept);
            Assert.Equal("garbage", File.ReadAllText(At("slot3.json")));
            Assert.Equal("also garbage", File.ReadAllText(At("slot3.json.bak")));
            Assert.Empty(Directory.GetFiles(dir, "*.unreadable*"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
            // a backup that loads after all is seen once it is written (the summary follows the backup's time too)
            Put("slot3.json.bak", SaveText(Played(60).Active.state));
            Assert.NotNull(store.Summary(3).backup);
        }

        [Fact(DisplayName = "a restore is refused for an empty slot and for one that can be read, and nothing is written")]
        public void NoRestoreForAnEmptyOrReadableSlot()
        {
            Assert.Equal("Slot 1 is empty: there is nothing to restore.", store.RestoreBackup(1, out _));
            Assert.False(File.Exists(At("slot1.json")));
            var net = Played(60);
            Assert.Null(store.Save(1, net.Active.state, null, new JObject()));
            Assert.Null(store.Save(1, net.Active.state, null, new JObject()));
            string text = File.ReadAllText(At("slot1.json"));
            Assert.Null(store.Summary(1).backup);
            Assert.Equal("The save in slot 1 can be read: pick Load to carry on with it.", store.RestoreBackup(1, out var kept));
            Assert.Null(kept);
            Assert.Equal(text, File.ReadAllText(At("slot1.json")));
            Assert.Empty(Directory.GetFiles(dir, "*.unreadable*"));
        }

        [Fact(DisplayName = "a restore into a slot that cannot be written fails with the reason, logged, and leaves the damaged file and the backup as they were")]
        public void ARestoreThatCannotBeWrittenFails()
        {
            string good = SaveText(Played(60).Active.state);
            Put("slot1.json", "damaged");
            Put("slot1.json.bak", good);
            Assert.NotNull(store.Summary(1).backup);
            File.SetAttributes(At("slot1.json"), FileAttributes.ReadOnly);
            string why = store.RestoreBackup(1, out var kept);
            Assert.StartsWith("The backup could not be put in place in slot 1: ", why);
            Assert.Null(kept);
            Assert.Equal("damaged", File.ReadAllText(At("slot1.json")));
            Assert.Equal(good, File.ReadAllText(At("slot1.json.bak")));
            Assert.Empty(Directory.GetFiles(dir, "*.unreadable*"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
            Assert.Single(warnings);
            Assert.StartsWith($"WareFlow: could not restore the backup of slot 1 ({At("slot1.json.bak")}): ", warnings[0]);
            // a file another program holds open is left too, and the restore says why
            File.SetAttributes(At("slot1.json"), FileAttributes.Normal);
            using (new FileStream(At("slot1.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.True(store.Summary(1).unreadable);
                Assert.StartsWith("The save in slot 1 cannot be opened right now (", store.RestoreBackup(1, out _));
            }
            Assert.Equal("damaged", File.ReadAllText(At("slot1.json")));
            Assert.Empty(Directory.GetFiles(dir, "*.unreadable*"));
        }

        [Fact(DisplayName = "a good save another program held open while the slots were read is read again once it is let go, and Restore the backup never moves it aside")]
        public void AGoodSaveHeldOpenForAMomentIsNotTakenForADamagedOne()
        {
            string older = SaveText(Played(60).Active.state);
            string newer = SaveText(Played(600).Active.state);
            Put("slot1.json", newer);
            Put("slot1.json.bak", older);
            using (new FileStream(At("slot1.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                // while it is held it cannot be read, so the card says so and offers the backup
                var held = store.Summary(1);
                Assert.True(held.unreadable);
                Assert.NotNull(held.backup);
                // a click on Restore the backup then is refused, nothing moved
                Assert.StartsWith("The save in slot 1 cannot be opened right now (", store.RestoreBackup(1, out var none));
                Assert.Null(none);
            }
            // let go: the same file, unchanged, reads as the career it is (the I/O failure was not kept as damage)
            var free = store.Summary(1);
            Assert.False(free.unreadable);
            Assert.Null(free.backup);
            // and a restore asked for with the old card still on screen is refused, the newer save left in its place
            Assert.Equal("The save in slot 1 can be read: pick Load to carry on with it.", store.RestoreBackup(1, out var kept));
            Assert.Null(kept);
            Assert.Equal(newer, File.ReadAllText(At("slot1.json")));
            Assert.Equal(older, File.ReadAllText(At("slot1.json.bak")));
            Assert.Empty(Directory.GetFiles(dir, "*.unreadable*"));
            Assert.Empty(warnings);
        }

        [Fact(DisplayName = "a damaged slot is exported as it is, under a name that says it could not be read; a career's export name gives its site and day")]
        public void ADamagedSlotIsExported()
        {
            Put("slot2.json", "{\"version\":11,\"state\":{\"time\":");
            var sum = store.Summary(2);
            Assert.Equal("wareflow-slot2-unreadable.json", SlotStore.ExportName(sum));
            string to = At("for-help.json");
            Assert.True(store.Export(2, to));
            Assert.Equal(File.ReadAllBytes(At("slot2.json")), File.ReadAllBytes(to));
            Assert.Null(store.Save(1, Played(60).Active.state, null, new JObject()));
            var career = store.Summary(1);
            Assert.Matches("^wareflow-[a-z-]+-day" + career.day + "\\.json$", SlotStore.ExportName(career));
            Assert.Empty(warnings);
        }
    }
}
