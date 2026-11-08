using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.UiModel;
using Xunit;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The traffic heat map's view model against the TypeScript game's: the same openings run to the same ticks as
    /// ViewTests, and every zone's figures, band, tone and sentence, the hottest zone, the window's minutes and the
    /// toolbar's one-line summary compared value for value (Fixtures/traffic-ts.json.gz, made by Dump/traffic-dump.ts),
    /// over the HUD's two-hour window and a few others; and the bands' labels, tones and colours. The guided career left
    /// untouched is compared with the C# game's own recording (traffic-cs.json.gz): see <see cref="CS_RUNS"/>.
    /// </summary>
    public class TrafficViewsTests
    {
        static JToken Data => Fixture.Load("traffic-ts.json");

        /// <summary>
        /// The runs compared with the C# game's own recording (traffic-cs.json, its "runs") at the same ticks, where the game
        /// plays differently on purpose (SimTests.CS_CASES says what and why): classic-tutorial's forklifts work the
        /// clients' trucks from the yard's handover on, so the heat map is the original's to tick 3000 and its own from
        /// tick 10000.
        /// </summary>
        static readonly HashSet<string> CS_RUNS = SimTests.CS_CASES;
        const string CS_FIXTURE = "traffic-cs.json";

        /// <summary>A run's snapshots: the TypeScript game's, or for one of <see cref="CS_RUNS"/> the C# game's own.</summary>
        static JArray Shots(string name) => (JArray)(CS_RUNS.Contains(name) ? Fixture.Load(CS_FIXTURE)["runs"] : Data["runs"])[name];

        public static IEnumerable<object[]> Scenarios()
        {
            foreach (var p in ((JObject)Data["runs"]).Properties()) yield return new object[] { p.Name };
        }

        /// <summary>The windows besides the HUD's own the view is also read over (as Dump/traffic-dump.ts reads them).</summary>
        static readonly int[] SPANS = { 6, TrafficViews.HEAT_KEEP, 0 };

        /// <summary>Everything the traffic view model gives, in one object, as Dump/traffic-dump.ts builds it.</summary>
        public static JToken ViewsOf(GameState s)
        {
            var spans = new JObject();
            foreach (var span in SPANS) spans[Js.S(span)] = Fixture.ToJson(TrafficViews.View(s, span));
            return new JObject
            {
                ["view"] = Fixture.ToJson(TrafficViews.View(s)),
                ["summary"] = TrafficViews.HeatSummary(s),
                ["spans"] = spans,
            };
        }

        [Fact]
        public void TheBandsReadAsTheTypeScriptGamesDo()
        {
            var mine = new JObject
            {
                ["HEAT_LABEL"] = Fixture.ToJson(TrafficViews.HEAT_LABEL),
                ["HEAT_TONE"] = Fixture.ToJson(TrafficViews.HEAT_TONE),
                ["HEAT_COLOR"] = Fixture.ToJson(TrafficViews.HEAT_COLOR),
                ["HEAT_SPAN"] = TrafficViews.HEAT_SPAN,
                ["HEAT_KEEP"] = TrafficViews.HEAT_KEEP,
            };
            Fixture.Same(Data["constants"], mine, "the heat bands' constants");
        }

        [Theory]
        [MemberData(nameof(Scenarios))]
        public void ReadTheTrafficAsTheTypeScriptGameDoes(string name)
        {
            var shots = Shots(name);
            var sim = new Simulation(SimTests.Opening(name));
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
                var d = Fixture.Diff(shot["views"], ViewsOf(sim.state), 30);
                if (d.Count > 0) throw new XunitException($"{name}: the traffic views differ from {(CS_RUNS.Contains(name) ? "the C# game's own recording (traffic-cs.json)" : "the TypeScript game's")} at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }

        /// <summary>Records the C# game's own views of the runs in <see cref="CS_RUNS"/> (Fixtures/traffic-cs.json.gz), at the TypeScript fixture's ticks.</summary>
        [Fact(Skip = Fixture.RECORD)]
        public void RecordTheCSharpGamesOwnTrafficFixture()
        {
            var runs = new JObject();
            foreach (var name in CS_RUNS) runs[name] = Fixture.Play((JArray)Data["runs"][name], SimTests.Opening(name), "views", ViewsOf);
            Fixture.WriteRecording(CS_FIXTURE, new JObject { ["runs"] = runs });
        }

        /// <summary>The guided career's own recording is the TypeScript game's at every snapshot before its shift hands the yard over (Fixture.SameBeforeHandover).</summary>
        [Fact]
        public void TheGuidedRunsOwnRecordingIsTheOriginalsUntilTheHandover() =>
            Fixture.GuidedCasesSameBeforeHandover(CS_RUNS, SimTests.Opening, n => (JArray)Data["runs"][n], Shots, "views", CS_FIXTURE);
    }
}
