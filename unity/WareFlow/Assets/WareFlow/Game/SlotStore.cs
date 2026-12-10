using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;

namespace WareFlow.Game
{
    /// <summary>What a save slot holds, for the title screen (the original's SaveSummary).</summary>
    public sealed class SlotSummary
    {
        public int slot;
        public int day;
        public double time;
        public double cash;
        public string siteId;
        public int sites;
        public int level;
        public string savedAt;
        public bool devToolsUsed;
        /// <summary>The file is there but could not be read.</summary>
        public bool unreadable;
        /// <summary>Why it could not be loaded (SaveSystem.LastLoadError), for the log.</summary>
        public string loadError;
        /// <summary>
        /// The file could not be read because a newer version of WareFlow wrote it (its version is past the one this game
        /// reads): it may well be sound, so the title screen says so and offers nothing that would take it out of the slot.
        /// </summary>
        public bool newer;
        /// <summary>For a slot that could not be read (and not a newer version's), what its backup slotN.json.bak holds when that loads, for Restore the backup; null otherwise.</summary>
        public SlotSummary backup;
    }

    /// <summary>
    /// The save slots' files in a folder (slot1.json … slot3.json, each with the .bak its last save replaced, the
    /// .deleted a delete left and the .unreadable file a backup put back moved aside): reading a career, what each slot
    /// holds for the title screen, saving, importing, exporting and deleting, putting an unreadable slot's backup back,
    /// the first free slot and the latest career. GameRunner keeps one for the saves folder; no Unity in here, so the
    /// tests run it in a folder of their own. What goes wrong is told to `warn` (the game's log) as well as returned.
    /// </summary>
    public sealed class SlotStore
    {
        /// <summary>The folder the slots are kept in.</summary>
        public readonly string Dir;
        readonly Action<string> warn;
        /// <summary>
        /// Told why a save that is there will not load (audit 2.10): no error of the system's, so not a warning, but the line
        /// a problem report needs, which was never written before (the game's log, as information).
        /// </summary>
        readonly Action<string> note;

        public SlotStore(string dir, Action<string> warn = null, Action<string> note = null)
        {
            Dir = dir;
            this.warn = warn;
            this.note = note;
        }

        /// <summary>A slot's file in a folder.</summary>
        public static string SlotPath(string dir, int slot) => Path.Combine(dir, $"slot{slot}.json");

        /// <summary>A slot's file in this store's folder.</summary>
        public string PathOf(int slot) => SlotPath(Dir, slot);

        /// <summary>A save's text parsed as SaveSystem.RestoreSave parses it: numbers as doubles, savedAt the string it was written as (not a date, whose text would be the month first).</summary>
        static JToken Parse(string text)
        {
            using (var reader = new JsonTextReader(new StringReader(text)) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None })
                return JToken.ReadFrom(reader);
        }

        /// <summary>
        /// A parsed save that a newer WareFlow wrote: its version, a number, is past the one this game reads (SaveSystem
        /// refuses those outright). Asked only of a save that would not load, as the original's checkSaveText does.
        /// </summary>
        static bool FromANewerVersion(JToken raw) =>
            raw is JObject o && o["version"] is JValue v && (v.Type == JTokenType.Integer || v.Type == JTokenType.Float) && (double)v > SAVE.version;

        /// <summary>Why a save's text that will not load is refused, in the original's words: a newer version's, or not a save (or a damaged one).</summary>
        static string RefusedBecause(string text, bool unknownValue)
        {
            // (a value this game does not know, an enum member or a kind a newer WareFlow added without a new save version:
            // SaveSystem.LastLoadUnknownValue; audit 2.10, before which such a save read as damaged)
            if (unknownValue) return "That save is from a newer version of WareFlow. Update the game to load it.";
            JToken raw;
            try
            {
                raw = Parse(text);
            }
            catch
            {
                raw = null;
            }
            return FromANewerVersion(raw) ? "That save is from a newer version of WareFlow. Update the game to load it." : "That file is not a WareFlow save, or it is damaged.";
        }

        /// <summary>A slot's career as a network, or null (no file, or one that cannot be read).</summary>
        public Network Read(int slot, out JToken settings)
        {
            settings = null;
            try
            {
                var loaded = SaveSystem.RestoreSave(File.ReadAllText(PathOf(slot)));
                if (loaded == null)
                {
                    note?.Invoke($"WareFlow: slot {slot} could not be loaded: {SaveSystem.LastLoadError}.");
                    return null;
                }
                var states = new List<GameState> { loaded.state };
                states.AddRange(loaded.others);
                settings = loaded.settings;
                return new Network(states, loaded.selectedSite);
            }
            catch (Exception e)
            {
                warn?.Invoke($"WareFlow: slot {slot} could not be read ({e.Message}).");
                return null;
            }
        }

        /// <summary>What each slot holds (null for an empty one).</summary>
        public SlotSummary[] Summaries()
        {
            var all = new SlotSummary[SAVE.slots];
            for (int k = 1; k <= SAVE.slots; k++) all[k - 1] = Summary(k);
            return all;
        }

        /// <summary>Each slot's summary as last read, kept while neither its file nor its backup is written again.</summary>
        readonly Dictionary<int, (DateTime at, DateTime bakAt, SlotSummary sum)> summaryCache = new Dictionary<int, (DateTime, DateTime, SlotSummary)>();

        /// <summary>What a slot holds, or null when it is empty; for one that cannot be read, what its backup holds when that loads.</summary>
        public SlotSummary Summary(int slot)
        {
            var path = PathOf(slot);
            if (!File.Exists(path)) return null;
            var at = File.GetLastWriteTimeUtc(path);
            // (a missing backup reads as a fixed time long ago)
            var bakAt = File.GetLastWriteTimeUtc(path + ".bak");
            if (summaryCache.TryGetValue(slot, out var hit) && hit.at == at && hit.bakAt == bakAt) return hit.sum;
            var sum = SummaryOf(path, slot, out string ioError);
            // why it cannot be loaded, in the log once each time the file changes (audit 2.10: never said before)
            if (sum.unreadable && ioError == null) note?.Invoke($"WareFlow: slot {slot} cannot be loaded{(sum.newer ? " (a newer version's save)" : "")}: {sum.loadError ?? "the file could not be read"}.");
            string bakError = null;
            if (sum.unreadable && !sum.newer)
            {
                var b = File.Exists(path + ".bak") ? SummaryOf(path + ".bak", slot, out bakError) : null;
                if (b != null && !b.unreadable) sum.backup = b;
            }
            // a file another program held open is not a damaged one: it is read again next time instead of staying
            // "could not be read" until the game restarts
            if (ioError == null && bakError == null) summaryCache[slot] = (at, bakAt, sum);
            return sum;
        }

        /// <summary>
        /// What a save file there holds, for a slot's summary. `ioError` is the system's words when another program holds
        /// the file open (it may read in a moment), as against a file that is damaged or cannot be read (null then).
        /// </summary>
        static SlotSummary SummaryOf(string path, int slot, out string ioError)
        {
            ioError = null;
            var sum = new SlotSummary { slot = slot };
            try
            {
                var at = File.GetLastWriteTimeUtc(path);
                // read as SaveSystem.RestoreSave reads a save's text, so the slot is unreadable here exactly when loading fails
                var raw = Parse(File.ReadAllText(path));
                var loaded = SaveSystem.RestoreSave(raw);
                if (loaded == null)
                {
                    sum.unreadable = true;
                    sum.newer = FromANewerVersion(raw) || SaveSystem.LastLoadUnknownValue;
                    sum.loadError = SaveSystem.LastLoadError;
                }
                else
                {
                    var s = loaded.state;
                    sum.day = s.day;
                    sum.time = s.time;
                    sum.cash = s.economy.cash;
                    sum.siteId = s.siteId;
                    sum.sites = 1 + loaded.others.Count;
                    sum.level = s.progress.level;
                    foreach (var o in loaded.others) sum.level = Math.Max(sum.level, o.progress.level);
                    sum.devToolsUsed = s.progress.devToolsUsed;
                    sum.savedAt = raw["savedAt"] is JValue v && v.Type == JTokenType.String ? (string)v : at.ToString("o");
                }
            }
            catch (IOException e) when (HeldOpen(e))
            {
                sum.unreadable = true;
                ioError = e.Message;
            }
            catch
            {
                // text that does not load, or a file that cannot be read at all (a bad sector, no access): damaged, and
                // its backup can be put in place (File.Replace only renames it)
                sum.unreadable = true;
            }
            return sum;
        }

        /// <summary>Another program has the file open (a sharing or lock violation): it may read in a moment.</summary>
        static bool HeldOpen(IOException e)
        {
            int code = e.HResult & 0xFFFF;
            return code == 32 || code == 33;
        }

        /// <summary>The first slot with nothing in it, or 0 when all are in use.</summary>
        public int FreeSlot()
        {
            for (int k = 1; k <= SAVE.slots; k++) if (!File.Exists(PathOf(k))) return k;
            return 0;
        }

        /// <summary>Continue's career: of the slots that can be loaded, the one saved last (by the time, not its text; the lower slot on a tie). Null when none can.</summary>
        public static SlotSummary Latest(IEnumerable<SlotSummary> sums) => SlotOrder.Latest(sums, s => s != null && !s.unreadable, s => s.savedAt);

        /// <summary>
        /// Write a career to a slot (`active` the site on screen, first, as the original game's saves are), whole or not
        /// at all, the save it replaces kept as slotN.json.bak. Null when it worked, or why not (the system's own words):
        /// it never throws, and a failed write leaves the file there before as it was.
        /// </summary>
        public string Save(int slot, GameState active, IEnumerable<GameState> others, JToken settings)
        {
            string path = PathOf(slot);
            string why;
            try
            {
                string text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(active, settings, others));
                why = SafeFile.WriteAtomic(path, text, path + ".bak");
            }
            catch (Exception e)
            {
                why = e.Message;
            }
            if (why == null) summaryCache.Remove(slot);
            return why;
        }

        /// <summary>Take in a save file exported from WareFlow (this game or the original) into a slot; the reason when it is refused.</summary>
        public string Import(string from, int slot)
        {
            string text;
            try
            {
                text = File.ReadAllText(from);
            }
            catch (Exception e)
            {
                return $"The file could not be read: {e.Message}";
            }
            LoadResult loaded;
            try
            {
                loaded = SaveSystem.RestoreSave(text);
            }
            catch
            {
                loaded = null;
            }
            if (loaded == null)
            {
                note?.Invoke($"WareFlow: {from} cannot be imported: {SaveSystem.LastLoadError}.");
                return RefusedBecause(text, SaveSystem.LastLoadUnknownValue);
            }
            // written whole or not at all, the career it replaces kept beside it as a .bak
            string path = PathOf(slot);
            string why = SafeFile.WriteAtomic(path, text, path + ".bak");
            if (why != null)
            {
                warn?.Invoke($"WareFlow: could not import {from} into slot {slot} ({path}): {why}");
                return $"The save could not be written to slot {slot}: {why}";
            }
            summaryCache.Remove(slot);
            return null;
        }

        /// <summary>
        /// The file name an export offers: a career's site and day (wareflow-southfield-day12.json), or for a save this game
        /// cannot load, its slot and why (wareflow-slot2-unreadable.json, wareflow-slot2-newer-version.json).
        /// </summary>
        public static string ExportName(SlotSummary s) => s.unreadable
            ? $"wareflow-slot{s.slot}-{(s.newer ? "newer-version" : "unreadable")}.json"
            : $"wareflow-{Sites.SiteDef(s.siteId).@short.ToLowerInvariant().Replace(' ', '-')}-day{s.day}.json";

        /// <summary>Copy a slot's file to a file of the player's choosing, as it is (one that cannot be read too, to send it for help); false when it could not be.</summary>
        public bool Export(int slot, string to)
        {
            try
            {
                File.Copy(PathOf(slot), to, true);
                return true;
            }
            catch (Exception e)
            {
                warn?.Invoke($"WareFlow: could not export slot {slot}: {e.Message}");
                return false;
            }
        }

        /// <summary>Delete a slot's career, kept beside it as slotN.json.deleted in case (in place of one an earlier delete left); false when the slot was empty.</summary>
        public bool Delete(int slot)
        {
            var path = PathOf(slot);
            if (!File.Exists(path)) return false;
            var gone = path + ".deleted";
            if (File.Exists(gone)) File.Delete(gone);
            File.Move(path, gone);
            summaryCache.Remove(slot);
            return true;
        }

        /// <summary>
        /// Put the backup of a slot that cannot be read (slotN.json.bak, the save before its last) in the slot's place,
        /// written whole or not at all once it is seen to load. The file that could not be read is never deleted: it is
        /// kept beside the slot as `keptAs` (slotN.json.unreadable, or .unreadable.2, .3 … when that name is taken), and the
        /// backup stays as it was. Refused for an empty slot, one that can be read and one a newer version wrote. Null when
        /// it worked, or why not, the files then left as they were.
        /// </summary>
        public string RestoreBackup(int slot, out string keptAs)
        {
            keptAs = null;
            string path = PathOf(slot), bak = path + ".bak";
            // judged from the file as it is now, never from a summary read earlier: a good save another program held open
            // a moment ago read as unreadable then, and must not be moved aside for it
            summaryCache.Remove(slot);
            if (!File.Exists(path)) return $"Slot {slot} is empty: there is nothing to restore.";
            var sum = SummaryOf(path, slot, out string ioError);
            if (ioError != null) return $"The save in slot {slot} cannot be opened right now ({ioError}). Try again in a moment.";
            if (sum.newer) return $"The save in slot {slot} is from a newer version of WareFlow, so its backup is not put over it. Update the game to load it.";
            if (!sum.unreadable) return $"The save in slot {slot} can be read: pick Load to carry on with it.";
            if (!File.Exists(bak)) return $"Slot {slot} has no backup to restore.";
            string text;
            try
            {
                text = File.ReadAllText(bak);
            }
            catch (Exception e)
            {
                return $"The backup of slot {slot} could not be read: {e.Message}";
            }
            if (SaveSystem.RestoreSave(text) == null) return $"The backup of slot {slot} could not be read either.";
            string kept = path + ".unreadable";
            for (int n = 2; File.Exists(kept); n++) kept = $"{path}.unreadable.{n}";
            // the backup's text takes the slot's place in one step, the file there moved to `kept` by the same replace
            string why = SafeFile.WriteAtomic(path, text, kept);
            if (why != null)
            {
                warn?.Invoke($"WareFlow: could not restore the backup of slot {slot} ({bak}): {why}");
                return $"The backup could not be put in place in slot {slot}: {why}";
            }
            summaryCache.Remove(slot);
            if (File.Exists(kept)) keptAs = kept;
            return null;
        }
    }
}
