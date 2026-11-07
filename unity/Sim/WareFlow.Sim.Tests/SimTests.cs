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
    /// first snapshot that differs fails the test with the paths that differ. The guided career left untouched is compared
    /// with the C# game's own recording instead (see <see cref="CS_CASES"/>).
    /// </summary>
    public class SimTests
    {
        const string FIXTURE = "sim-ts.json";

        /// <summary>
        /// The cases where the C# game differs from the TypeScript game on purpose (Andrew's decision D-PARITY (b): one
        /// reviewed change at a time), checked against the C# game's own recording, sim-cs.json, at the same ticks.
        /// classic-tutorial: the guided shift left on its welcome card. The original held the yard for it all day: the
        /// autopilot off, no client truck booked, TRK-2481 at the gate and TRK-2489 in staging billing detention until
        /// midnight (day 1 closed at -$9,164, $7,280 of it detention). The C# game notes when each step began
        /// (TutorialState.stepAt, the only difference until then: 0.367 s, noted at the first tutorial check, tick 11) and,
        /// once a step has waited half an hour for the player (tick 5441), hands the yard to the autopilot
        /// (TutorialState.handoverAt): the clients' flows start and their trucks are docked; at an hour it docks the shift's
        /// own two trucks too (TRK-2481 at tick 10815, TRK-2489 at tick 10995), which bill no detention once the yard is
        /// handed over (ProgressionSystem.TUTORIAL_WAIT_YARD, TUTORIAL_WAIT_OWN). Day 1 closes at +$7,666 with 40 shipped.
        /// Every other case, and the cases' list itself, stays on the TypeScript game's fixture.
        /// </summary>
        public static readonly HashSet<string> CS_CASES = new HashSet<string> { "classic-tutorial" };
        const string CS_FIXTURE = "sim-cs.json";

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
            foreach (var p in ((JObject)Fixture.Load(FIXTURE)).Properties()) yield return new object[] { p.Name };
        }

        [Theory]
        [MemberData(nameof(Scenarios))]
        public void MatchesTheTypeScriptGame(string name)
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
                List<string> d = Fixture.Diff(shot["state"], Fixture.ToJson(sim.state), 40);
                if (d.Count > 0) throw new XunitException($"{name}: the state differs from {Fixture.Whose(FIXTURE, CS_FIXTURE, CS_CASES, name)} at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }

        /// <summary>
        /// Records the C# game's own snapshots of the cases in <see cref="CS_CASES"/> (Fixtures/sim-cs.json.gz), played as
        /// the comparison above plays them, at the ticks the TypeScript fixture has them. For a deliberate change only,
        /// with the values it moves listed in its commit.
        /// </summary>
        [Fact(Skip = Fixture.RECORD)]
        public void RecordTheCSharpGamesOwnSimFixture()
        {
            var o = new JObject();
            foreach (var name in CS_CASES) o[name] = Fixture.Play(FIXTURE, name, Opening(name), "state", s => Fixture.ToJson(s));
            Fixture.WriteRecording(CS_FIXTURE, o);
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
