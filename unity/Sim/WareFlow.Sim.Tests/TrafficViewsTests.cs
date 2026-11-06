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
    /// over the HUD's two-hour window and a few others; and the bands' labels, tones and colours.
    /// </summary>
    public class TrafficViewsTests
    {
        static JToken Data => Fixture.Load("traffic-ts.json");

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
            var shots = (JArray)Data["runs"][name];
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
                if (d.Count > 0) throw new XunitException($"{name}: the traffic views differ from the TypeScript game's at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }
    }
}
