using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Save;
using WareFlow.Sim.UiModel;
using Xunit;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The Storage section of the Stock tab against the TypeScript game's: the same openings run to the same ticks as the
    /// other view tests (and three more with the by-demand and grouped strategies, and the old saves as networks of their
    /// sites), and the storage view (strategy, products and their demand classes, every rack slot by rack and bay, the
    /// counts, travel per move and the re-slot move) compared value for value (Fixtures/storage-ts.json.gz, made by
    /// Dump/storage-dump.ts). The classic-demand and classic-tutorial cases are compared with the C# game's own recording
    /// of them (Fixtures/storage-cs.json.gz, made by <see cref="RecordTheCSharpGamesOwnStorageFixture"/>): see <see cref="CS_CASES"/>.
    /// </summary>
    public class StorageViewsTests
    {
        const string FIXTURE = "storage-ts.json";
        const string SAVE = "save:";

        /// <summary>
        /// The cases where the C# game differs from the TypeScript game on purpose (Andrew's decision D-PARITY (b): one
        /// reviewed change at a time), checked against the C# game's own recording, storage-cs.json, at the same ticks.
        /// classic-demand: FL-01 breaks down on its way to a re-slot (tick 21350, day 1 09:58). The original put the move
        /// back in the list with no slot to go to, so it stood there until real work turned up; the C# game keeps the slot it
        /// was booked for (EventSystem.BreakDown, ForkliftSystem.KeepsDestination), and another forklift finishes it. The
        /// snapshots to tick 10000 are the original's; at tick 30000 there is one more re-slot today (6, the original 5),
        /// 60 m more re-slot travel (396 m, the original 336 m) and the products' picks per hour and the day's travel per
        /// move a little off, and from then on the floor plays out differently (other re-slots, other slots filled).
        /// classic-tutorial: the guided shift left on its welcome card hands the yard to the autopilot after half an hour
        /// (SimTests.CS_CASES says what and why), so the clients' deliveries and orders fill and empty the racks from then:
        /// the original's to tick 3000, the C# game's own from tick 10000. Every other case, and the cases' list itself,
        /// stays on the TypeScript game's fixture.
        /// </summary>
        /// (and every other case: the reputation rule of 2.3 moves them, as SimTests.REPUTATION_RULE_CASES says, the
        /// grouped and by-demand runs and the 1.11.0 save among them)
        static readonly HashSet<string> CS_CASES = new HashSet<string>
        {
            "classic-demand", "classic-tutorial", "classic", "classic-77", "regional", "regional-demand", "riverside",
            "save:v1.11.0-grow-day4", "unit", "unit-5", "unit-grouped",
        };
        const string CS_FIXTURE = "storage-cs.json";

        public static IEnumerable<object[]> Scenarios()
        {
            foreach (var p in ((JObject)Fixture.Load(FIXTURE)).Properties()) yield return new object[] { p.Name };
        }

        /// <summary>A case's snapshots: the TypeScript game's, or for a case in <see cref="CS_CASES"/> the C# game's own.</summary>
        static JArray Shots(string name) => (JArray)Fixture.Load(CS_CASES.Contains(name) ? CS_FIXTURE : FIXTURE)[name];

        /// <summary>Whose recording a case is compared with, for the failure message.</summary>
        static string Whose(string name) => CS_CASES.Contains(name) ? "the C# game's own recording (storage-cs.json)" : "the TypeScript game's";

        /// <summary>Each opening, as Dump/storage-dump.ts builds it: views-dump's, or one of them with its storage strategy set.</summary>
        static GameState Opening(string name)
        {
            switch (name)
            {
                case "classic-demand": return WithStrategy(SimTests.Opening("classic"), SlottingStrategy.demand);
                case "regional-demand": return WithStrategy(SimTests.Opening("regional"), SlottingStrategy.demand);
                case "unit-grouped": return WithStrategy(SimTests.Opening("unit"), SlottingStrategy.grouped);
                default:
                    // a saved career: the site on screen (its network plays the comparison)
                    if (name.StartsWith(SAVE, StringComparison.Ordinal)) return SaveSystem.RestoreSave(Fixture.Load($"saves/{name.Substring(SAVE.Length)}.json")).state;
                    return SimTests.Opening(name);
            }
        }

        static GameState WithStrategy(GameState s, SlottingStrategy strategy)
        {
            s.slotting.strategy = strategy;
            return s;
        }

        /// <summary>Everything the Storage section reads, as Dump/storage-dump.ts builds it.</summary>
        public static JToken StorageOf(GameState s) => new JObject { ["storage"] = J(StorageViews.View(s)) };

        /// <summary>A value as the TypeScript JSON would have it: Infinity and NaN written as null, as JSON.stringify writes them.</summary>
        static JToken J(object value)
        {
            var t = Fixture.ToJson(value);
            Clean(t);
            return t;
        }

        static void Clean(JToken t)
        {
            switch (t)
            {
                case JObject o:
                    foreach (var p in o.Properties()) Clean(p.Value);
                    break;
                case JArray a:
                    foreach (var x in a) Clean(x);
                    break;
                case JValue v:
                    if (v.Type == JTokenType.Float && (double.IsInfinity((double)v) || double.IsNaN((double)v))) v.Value = null;
                    break;
            }
        }

        [Theory]
        [MemberData(nameof(Scenarios))]
        public void ReadTheStorageAsTheTypeScriptGameDoes(string name)
        {
            var shots = Shots(name);
            if (name.StartsWith(SAVE, StringComparison.Ordinal))
            {
                string save = name.Substring(SAVE.Length);
                var res = SaveSystem.RestoreSave(Fixture.Load($"saves/{save}.json"));
                Assert.NotNull(res);
                var states = new List<GameState> { res.state };
                states.AddRange(res.others);
                var net = new Network(states, res.selectedSite);
                int n = 0;
                foreach (var shot in shots)
                {
                    int at = (int)shot["tick"];
                    while (n < at)
                    {
                        net.Tick();
                        if (n % 60 == 0) net.DrainEffects();
                        n++;
                    }
                    var all = new JArray();
                    foreach (var st in net.States) all.Add(StorageOf(st));
                    var d = Fixture.Diff(shot["views"], all, 30);
                    if (d.Count > 0) throw new XunitException($"{name}: the storage views differ from the TypeScript game's at tick {at}:\n  " + string.Join("\n  ", d));
                }
                return;
            }
            var sim = new Simulation(Opening(name));
            int i = 0;
            foreach (var shot in shots)
            {
                int at = (int)shot["tick"];
                while (i < at)
                {
                    sim.Tick();
                    if (i % 60 == 0) sim.DrainEffects();
                    i++;
                }
                var d = Fixture.Diff(shot["views"], StorageOf(sim.state), 30);
                if (d.Count > 0) throw new XunitException($"{name}: the storage view differs from {Whose(name)} at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }

        /// <summary>Why the recorder below is skipped.</summary>
        const string RECORD =
            "Records Fixtures/storage-cs.json.gz: take this Skip off, run it once (dotnet test --filter " +
            "\"FullyQualifiedName~RecordTheCSharpGamesOwnStorageFixture\"), put the Skip back and commit the file with what changed and why.";

        /// <summary>
        /// Records the C# game's own snapshots of the cases in <see cref="CS_CASES"/> (Fixtures/storage-cs.json.gz), played
        /// as the comparison above plays them and taken at the ticks the TypeScript fixture has them, written as
        /// storage-dump.ts writes its own (gzipped JSON, one list of { tick, views } a case). For a deliberate change only,
        /// with the values it moves listed in its commit.
        /// </summary>
        [Fact(Skip = RECORD)]
        public void RecordTheCSharpGamesOwnStorageFixture()
        {
            var o = new JObject();
            foreach (var name in CS_CASES)
            {
                // a saved career plays as a network, every site's storage at each snapshot, as the comparison reads it
                if (name.StartsWith(SAVE, StringComparison.Ordinal))
                {
                    var res = SaveSystem.RestoreSave(Fixture.Load($"saves/{name.Substring(SAVE.Length)}.json"));
                    var states = new List<GameState> { res.state };
                    states.AddRange(res.others);
                    var net = new Network(states, res.selectedSite);
                    var netShots = new JArray();
                    int n = 0;
                    foreach (var shot in (JArray)Fixture.Load(FIXTURE)[name])
                    {
                        int at = (int)shot["tick"];
                        while (n < at)
                        {
                            net.Tick();
                            if (n % 60 == 0) net.DrainEffects();
                            n++;
                        }
                        var all = new JArray();
                        foreach (var st in net.States) all.Add(StorageOf(st));
                        netShots.Add(new JObject { ["tick"] = at, ["views"] = all });
                    }
                    o[name] = netShots;
                    continue;
                }
                var sim = new Simulation(Opening(name));
                var shots = new JArray();
                int i = 0;
                foreach (var shot in (JArray)Fixture.Load(FIXTURE)[name])
                {
                    int at = (int)shot["tick"];
                    while (i < at)
                    {
                        sim.Tick();
                        if (i % 60 == 0) sim.DrainEffects();
                        i++;
                    }
                    shots.Add(new JObject { ["tick"] = at, ["views"] = StorageOf(sim.state) });
                }
                o[name] = shots;
            }
            string path = Path.Combine(SourceFolder(), "Fixtures", CS_FIXTURE + ".gz");
            using (var file = File.Create(path))
            using (var gz = new GZipStream(file, CompressionLevel.Optimal))
            using (var w = new StreamWriter(gz, new UTF8Encoding(false)))
                w.Write(o.ToString(Formatting.None));
        }

        /// <summary>This file's folder in the source tree (where the fixtures are kept; the tests read the copies beside the build).</summary>
        static string SourceFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path);

        /// <summary>The guided career's own recording is the TypeScript game's at every snapshot before its shift hands the yard over (Fixture.SameBeforeHandover).</summary>
        [Fact]
        public void TheGuidedCasesOwnRecordingIsTheOriginalsUntilTheHandover() =>
            Fixture.GuidedCasesSameBeforeHandover(FIXTURE, CS_FIXTURE, CS_CASES, Opening, "views");

        /// <summary>
        /// The fixture shows what the section is for: products of every class, slots holding pallets, slots a pallet is on its
        /// way to, and a re-slot move under way (its two ends marked on the map), so the comparison above is not of empty views.
        /// </summary>
        [Fact]
        public void TheFixtureCoversTheSection()
        {
            var seen = new HashSet<string>();
            foreach (var p in ((JObject)Fixture.Load(FIXTURE)).Properties())
                foreach (var shot in (JArray)p.Value)
                {
                    var views = shot["views"] is JArray a ? (IEnumerable<JToken>)a : new[] { shot["views"] };
                    foreach (var v in views)
                    {
                        var st = v["storage"];
                        seen.Add("strategy " + (string)st["strategy"]);
                        foreach (var pr in (JArray)st["products"]) seen.Add("product " + (string)pr["cls"]);
                        foreach (var row in (JArray)st["rows"])
                            foreach (var col in (JArray)row["cols"])
                                foreach (var c in (JArray)col)
                                {
                                    if (c["cls"].Type != JTokenType.Null) seen.Add("cell " + (string)c["cls"]);
                                    if ((bool)c["incoming"]) seen.Add("incoming");
                                    if (c["reslot"].Type != JTokenType.Null) seen.Add("reslot " + (string)c["reslot"]);
                                }
                        if (st["move"].Type != JTokenType.Null) seen.Add("move " + (string)st["move"]["kind"]);
                        if (st["travelToday"].Type != JTokenType.Null) seen.Add("travel");
                    }
                }
            foreach (var want in new[] { "strategy nearest", "strategy demand", "strategy grouped", "product A", "product B", "product C", "cell A", "cell B", "cell C", "incoming", "reslot from", "reslot to", "move forward", "move back", "travel" })
                Assert.Contains(want, seen);
        }

        /// <summary>The comparison itself: a view taken at the opening is told apart from the one the fixture has a day later.</summary>
        [Fact]
        public void TheComparisonTellsViewsApart()
        {
            var shots = (JArray)Fixture.Load(FIXTURE)["classic"];
            var s = Opening("classic");
            Assert.Empty(Fixture.Diff(shots[0]["views"], StorageOf(s)));
            Assert.NotEmpty(Fixture.Diff(shots[shots.Count - 1]["views"], StorageOf(s)));
        }
    }
}
