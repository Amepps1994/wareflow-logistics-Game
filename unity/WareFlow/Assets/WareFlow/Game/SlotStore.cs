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
    }

    /// <summary>
    /// The save slots' files in a folder (slot1.json … slot3.json, each with the .bak its last save replaced and the
    /// .deleted a delete left): reading a career, what each slot holds for the title screen, saving, importing, exporting
    /// and deleting, the first free slot and the latest career. GameRunner keeps one for the saves folder; no Unity in
    /// here, so the tests run it in a folder of their own. What goes wrong is told to `warn` (the game's log) as well as
    /// returned.
    /// </summary>
    public sealed class SlotStore
    {
        /// <summary>The folder the slots are kept in.</summary>
        public readonly string Dir;
        readonly Action<string> warn;

        public SlotStore(string dir, Action<string> warn = null)
        {
            Dir = dir;
            this.warn = warn;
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

        /// <summary>A slot's career as a network, or null (no file, or one that cannot be read).</summary>
        public Network Read(int slot, out JToken settings)
        {
            settings = null;
            try
            {
                var loaded = SaveSystem.RestoreSave(File.ReadAllText(PathOf(slot)));
                if (loaded == null) return null;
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

        /// <summary>Each slot's summary as last read, kept while its file is not written again.</summary>
        readonly Dictionary<int, (DateTime at, SlotSummary sum)> summaryCache = new Dictionary<int, (DateTime, SlotSummary)>();

        /// <summary>What a slot holds, or null when it is empty.</summary>
        public SlotSummary Summary(int slot)
        {
            var path = PathOf(slot);
            if (!File.Exists(path)) return null;
            var at = File.GetLastWriteTimeUtc(path);
            if (summaryCache.TryGetValue(slot, out var hit) && hit.at == at) return hit.sum;
            var sum = new SlotSummary { slot = slot };
            try
            {
                // read as SaveSystem.RestoreSave reads a save's text, so the slot is unreadable here exactly when loading fails
                var raw = Parse(File.ReadAllText(path));
                var loaded = SaveSystem.RestoreSave(raw);
                if (loaded == null) sum.unreadable = true;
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
            catch
            {
                sum.unreadable = true;
            }
            summaryCache[slot] = (at, sum);
            return sum;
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
            if (loaded == null) return "That file is not a WareFlow save, or it is from a newer version.";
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

        /// <summary>Copy a slot's file to a file of the player's choosing; false when it could not be.</summary>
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
    }
}
