using System;
using System.Collections.Generic;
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
    /// Dump/storage-dump.ts).
    /// </summary>
    public class StorageViewsTests
    {
        const string FIXTURE = "storage-ts.json";
        const string SAVE = "save:";

        public static IEnumerable<object[]> Scenarios()
        {
            foreach (var p in ((JObject)Fixture.Load(FIXTURE)).Properties()) yield return new object[] { p.Name };
        }

        /// <summary>Each opening, as Dump/storage-dump.ts builds it: views-dump's, or one of them with its storage strategy set.</summary>
        static GameState Opening(string name)
        {
            switch (name)
            {
                case "classic-demand": return WithStrategy(SimTests.Opening("classic"), SlottingStrategy.demand);
                case "regional-demand": return WithStrategy(SimTests.Opening("regional"), SlottingStrategy.demand);
                case "unit-grouped": return WithStrategy(SimTests.Opening("unit"), SlottingStrategy.grouped);
                default: return SimTests.Opening(name);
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
            var shots = (JArray)Fixture.Load(FIXTURE)[name];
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
                if (d.Count > 0) throw new XunitException($"{name}: the storage view differs from the TypeScript game's at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }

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
