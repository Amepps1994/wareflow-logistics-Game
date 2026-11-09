using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The traffic heat map's cause panel against the TypeScript game's: the same openings run to the same ticks as the
    /// view tests, and for every zone of the heat map what is going on there, the figures and trend, the jobs waiting on
    /// it, the choices that act on it and the caution compared word for word, with the heat map reading behind them
    /// (Fixtures/trafficCause-ts.json.gz, made by Dump/trafficCause-dump.ts). The guided career left untouched is compared
    /// with the C# game's own recording (trafficCause-cs.json.gz): see <see cref="SimTests.CS_CASES"/>.
    /// </summary>
    public class TrafficCauseTests
    {
        const string FIXTURE = "trafficCause-ts.json";

        /// <summary>
        /// The cases compared with the C# game's own recording (trafficCause-cs.json) at the same ticks, where the game plays
        /// differently on purpose (SimTests.CS_CASES says what and why): classic-tutorial's forklifts work the clients'
        /// trucks from the yard's handover on, so the heat map and its causes are their own from then.
        /// </summary>
        /// <summary>SimTests.CS_CASES, and the classic building with a sorting area, whose floor the reputation rule moves too (SimTests.REPUTATION_RULE_CASES).</summary>
        static readonly HashSet<string> CS_CASES = new HashSet<string>(SimTests.CS_CASES) { "classic-sorting" };
        const string CS_FIXTURE = "trafficCause-cs.json";

        /// <summary>An id no site has a zone for (Dump/trafficCause-dump.ts's NO_ZONE).</summary>
        const string NO_ZONE = "aisle:none";

        /// <summary>
        /// The view tests' openings, and one beyond them (the dump's classicWithSorting): the classic building with its
        /// sorting area bought before the first tick, for a sorting area outside a parcel hub.
        /// </summary>
        static GameState Opening(string name)
        {
            if (name != "classic-sorting") return SimTests.Opening(name);
            var s = SimTests.Opening("classic");
            var r = new Commands.GameCommands(new Simulation(s)).PurchaseUpgrade(UpgradeId.sortingArea);
            if (!r.ok) throw new XunitException($"could not buy the sorting area: {r.message}");
            return s;
        }

        public static IEnumerable<object[]> Scenarios()
        {
            foreach (var p in ((JObject)Fixture.Load(FIXTURE)).Properties()) yield return new object[] { p.Name };
        }

        /// <summary>The storage strategies, each of which changes what a rack aisle's panel offers (the dump's STRATEGIES).</summary>
        static readonly SlottingStrategy[] STRATEGIES = { SlottingStrategy.nearest, SlottingStrategy.demand, SlottingStrategy.grouped };

        /// <summary>
        /// The cause panel for every zone and the heat map reading behind it, as Dump/trafficCause-dump.ts builds it; and
        /// each rack aisle's panel under each storage strategy, the strategy put back before the game runs on.
        /// </summary>
        public static JToken CausesOf(GameState s)
        {
            var v = TrafficViews.View(s);
            var aisles = v.zones.Filter(z => z.kind == TrafficZoneKind.aisle);
            var keep = s.slotting.strategy;
            var strategies = new JObject();
            foreach (var st in STRATEGIES)
            {
                s.slotting.strategy = st;
                var a = new JArray();
                foreach (var z in aisles) a.Add(J(TrafficCause.ZoneCause(s, z.id)));
                strategies[st.ToString()] = a;
            }
            s.slotting.strategy = keep;
            var causes = new JArray();
            foreach (var z in v.zones) causes.Add(J(TrafficCause.ZoneCause(s, z.id)));
            return new JObject
            {
                ["heat"] = new JObject { ["zones"] = J(v.zones), ["hottest"] = v.hottest != null ? new JValue(v.hottest.id) : JValue.CreateNull(), ["minutes"] = v.minutes },
                ["causes"] = causes,
                ["none"] = J(TrafficCause.ZoneCause(s, NO_ZONE)),
                ["strategies"] = strategies,
            };
        }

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
                    else if (v.Type == JTokenType.String && ((string)v == "Infinity" || (string)v == "-Infinity" || (string)v == "NaN")) v.Value = null;
                    break;
            }
        }

        [Theory]
        [MemberData(nameof(Scenarios))]
        public void ExplainTheTrafficAsTheTypeScriptGameDoes(string name)
        {
            var shots = Fixture.Shots(FIXTURE, CS_FIXTURE, CS_CASES, name);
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
                var d = Fixture.Diff(shot["views"], CausesOf(sim.state), 30);
                if (d.Count > 0) throw new XunitException($"{name}: the traffic causes differ from {Fixture.Whose(FIXTURE, CS_FIXTURE, CS_CASES, name)} at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }

        /// <summary>Records the C# game's own causes for the cases in <see cref="CS_CASES"/> (Fixtures/trafficCause-cs.json.gz), at the TypeScript fixture's ticks.</summary>
        [Fact(Skip = Fixture.RECORD)]
        public void RecordTheCSharpGamesOwnTrafficCauseFixture()
        {
            var o = new JObject();
            foreach (var name in CS_CASES) o[name] = Fixture.Play(FIXTURE, name, Opening(name), "views", CausesOf);
            Fixture.WriteRecording(CS_FIXTURE, o);
        }

        /// <summary>The guided career's own recording is the TypeScript game's at every snapshot before its shift hands the yard over (Fixture.SameBeforeHandover).</summary>
        [Fact]
        public void TheGuidedCasesOwnRecordingIsTheOriginalsUntilTheHandover() =>
            Fixture.GuidedCasesSameBeforeHandover(FIXTURE, CS_FIXTURE, CS_CASES, Opening, "views");
    }
}
