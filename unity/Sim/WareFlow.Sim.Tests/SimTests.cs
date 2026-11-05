using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Xunit;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The whole simulation against the TypeScript game: the same opening, the same ticks, and the whole game state
    /// compared value for value at each snapshot the dump took (Fixtures/sim-ts.json.gz, made by Dump/sim-dump.ts). The
    /// first snapshot that differs fails the test with the paths that differ.
    /// </summary>
    public class SimTests
    {
        /// <summary>A newly opened site, as the dump opens one: level 3, at the start of day 1.</summary>
        static GameState Site(string id, int seed)
        {
            var progress = InitialState.EmptyState(seed).progress;
            progress.level = 3;
            return InitialState.CreateSiteState(id, new SiteOpening { seed = seed, time = 0, tick = 0, day = 1, cash = 60000, reputation = 72, progress = progress });
        }

        /// <summary>Each scenario's opening, built as Dump/sim-dump.ts builds it.</summary>
        public static GameState Opening(string name)
        {
            switch (name)
            {
                case "classic": return InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
                case "classic-77": return InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 77 });
                case "classic-tutorial": return InitialState.CreateInitialState(new NewGameOptions { tutorial = true, seed = 20481 });
                case "unit": return InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = true });
                case "unit-5": return InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 5, unit = true });
                case "riverside": return Site("riverside", 31);
                case "regional": return Site("regional", 47);
                default: throw new ArgumentException($"no opening called {name}");
            }
        }

        public static IEnumerable<object[]> Scenarios()
        {
            foreach (var p in ((JObject)Fixture.Load("sim-ts.json")).Properties()) yield return new object[] { p.Name };
        }

        [Theory]
        [MemberData(nameof(Scenarios))]
        public void MatchesTheTypeScriptGame(string name)
        {
            var shots = (JArray)Fixture.Load("sim-ts.json")[name];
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
                List<string> d = Fixture.Diff(shot["state"], Fixture.ToJson(sim.state), 40);
                if (d.Count > 0) throw new XunitException($"{name}: the state differs from the TypeScript game at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }

        /// <summary>The comparison itself: the opening matches the first snapshot, and is told apart from the last.</summary>
        [Fact]
        public void TheComparisonTellsStatesApart()
        {
            var shots = (JArray)Fixture.Load("sim-ts.json")["classic"];
            Assert.True(shots.Count >= 10, $"only {shots.Count} snapshots");
            var s = Opening("classic");
            Assert.Empty(Fixture.Diff(shots[0]["state"], Fixture.ToJson(s)));
            Assert.NotEmpty(Fixture.Diff(shots[shots.Count - 1]["state"], Fixture.ToJson(s)));
            Assert.True((int)shots[shots.Count - 1]["state"]["progress"]["shipmentsCompleted"] > 20);
        }
    }
}
