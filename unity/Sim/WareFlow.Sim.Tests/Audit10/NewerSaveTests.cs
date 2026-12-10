using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Game;
using WareFlow.Sim.Save;
using WareFlow.Sim.Tests.Ported;
using Xunit;

namespace WareFlow.Sim.Tests.Audit10
{
    /// <summary>
    /// Audit 2.10, readiness: a newer WareFlow adds enum members and tagged kinds to its saves without a new save version
    /// (2.3 to 2.7 each did). 2.9 read such a save as damaged, offered its backup over it, and never said why a save would
    /// not load. Now SaveSystem keeps the reason (LastLoadError) and tells a value it does not know apart
    /// (LastLoadUnknownValue), and SlotStore treats that save as a newer version's: no backup offered or put over it, and
    /// the reason told to the log.
    /// </summary>
    public class NewerSaveTests : IDisposable
    {
        readonly string dir = Path.Combine(Path.GetTempPath(), "wareflow-newer-" + Guid.NewGuid().ToString("N"));
        readonly List<string> warnings = new List<string>();
        readonly List<string> notes = new List<string>();
        readonly SlotStore store;
        DateTime stamp = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

        public NewerSaveTests()
        {
            Directory.CreateDirectory(dir);
            store = new SlotStore(dir, warnings.Add, notes.Add);
        }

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

        void Put(string name, string text)
        {
            File.WriteAllText(At(name), text);
            stamp = stamp.AddSeconds(1);
            File.SetLastWriteTimeUtc(At(name), stamp);
        }

        static GameState Played(int ticks = 600)
        {
            var net = new Network(new List<GameState> { Harness.Create().s });
            for (int i = 0; i < ticks; i++)
            {
                net.Tick();
                if (i % 60 == 0) net.DrainEffects();
            }
            return net.Active.state;
        }

        static string SaveText(GameState s) => SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, new JObject()));

        static JObject Parsed(string text)
        {
            using var reader = new JsonTextReader(new StringReader(text)) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None };
            return (JObject)JToken.ReadFrom(reader);
        }

        /// <summary>The save with the first value of a property called `name` under its state set to `value` (one a newer version might write).</summary>
        static string WithValue(string text, string name, string value)
        {
            var o = Parsed(text);
            var p = ((JObject)o["state"]).Descendants().OfType<JProperty>().FirstOrDefault(x => x.Name == name && x.Value.Type == JTokenType.String);
            Assert.True(p != null, $"the save has a {name} to change");
            p.Value = value;
            return o.ToString(Formatting.None);
        }

        [Fact(DisplayName = "a save with an enum member this game does not know does not load, says so, and is told apart from a damaged one")]
        public void AnUnknownEnumMemberIsANewerVersions()
        {
            string text = WithValue(SaveText(Played()), "role", "drone pilot");
            Assert.Null(SaveSystem.RestoreSave(text));
            Assert.True(SaveSystem.LastLoadUnknownValue);
            Assert.Contains("drone pilot", SaveSystem.LastLoadError);
            // a cut-short file is only damaged
            Assert.Null(SaveSystem.RestoreSave(SaveText(Played(60)).Substring(0, 400)));
            Assert.False(SaveSystem.LastLoadUnknownValue);
            Assert.NotNull(SaveSystem.LastLoadError);
            // and a good one clears both
            Assert.NotNull(SaveSystem.RestoreSave(SaveText(Played(60))));
            Assert.False(SaveSystem.LastLoadUnknownValue);
            Assert.Null(SaveSystem.LastLoadError);
        }

        [Fact(DisplayName = "a save with a tagged kind this game does not know (a pallet's place) is a newer version's too")]
        public void AnUnknownKindIsANewerVersions()
        {
            var o = Parsed(SaveText(Played()));
            var loc = ((JObject)o["state"]).Descendants().OfType<JProperty>().FirstOrDefault(x => x.Name == "loc" && x.Value is JObject lo && lo["kind"] != null);
            Assert.True(loc != null, "the save has a pallet with a place");
            loc.Value["kind"] = "drone bay";
            Assert.Null(SaveSystem.RestoreSave(o.ToString(Formatting.None)));
            Assert.True(SaveSystem.LastLoadUnknownValue);
            Assert.Contains("drone bay", SaveSystem.LastLoadError);
        }

        [Fact(DisplayName = "a slot holding such a save reads as a newer version's: no backup offered or put over it, the reason in the log, and an import refused as newer")]
        public void TheSlotIsKeptForTheNewerVersion()
        {
            var s = Played();
            string newer = WithValue(SaveText(s), "role", "drone pilot");
            Put("slot1.json", newer);
            Put("slot1.json.bak", SaveText(s));
            var sum = store.Summary(1);
            Assert.True(sum.unreadable);
            Assert.True(sum.newer);
            Assert.Null(sum.backup);
            Assert.Contains(notes, n => n.StartsWith("WareFlow: slot 1 cannot be loaded (a newer version's save): ") && n.Contains("drone pilot"));
            Assert.Contains("newer version of WareFlow", store.RestoreBackup(1, out var kept));
            Assert.Null(kept);
            Assert.Equal(newer, File.ReadAllText(At("slot1.json")));
            Assert.Null(store.Read(1, out _));
            Assert.Contains(notes, n => n.StartsWith("WareFlow: slot 1 could not be loaded: ") && n.Contains("drone pilot"));
            Put("newer.json", newer);
            Assert.Equal("That save is from a newer version of WareFlow. Update the game to load it.", store.Import(At("newer.json"), 2));
            Assert.False(File.Exists(At("slot2.json")));
            // none of it is an error of the system's
            Assert.Empty(warnings);
        }
    }
}
