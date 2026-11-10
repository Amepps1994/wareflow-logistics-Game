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
        /// (TutorialState.stepAt: 0.367 s) and the shift's own trucks' wait for a door (TutorialState.ownAssignWait, their
        /// orders' wait: 0.5 s at tick 30, 86 s at tick 3000), both from the first tutorial check, tick 11, the only
        /// differences until then, and, once a step has waited half an hour for the player (tick 5441), hands the yard to the autopilot
        /// (TutorialState.handoverAt): the clients' flows start and their trucks are docked; at an hour it docks the shift's
        /// own two trucks too (TRK-2481 at tick 10815, TRK-2489 at tick 10995), which bill no detention once the yard is
        /// handed over (ProgressionSystem.TUTORIAL_WAIT_YARD, TUTORIAL_WAIT_OWN). While the shift keeps a truck of its own
        /// waiting, its order's clock waits too (ProgressionSystem.HoldForThePlayer): from tick 6581, 36.5 game minutes in,
        /// the delivery's deadline stays 45 minutes off until it has a door, so it is unloaded on time where the original's
        /// 81.5-minute deadline made it late. Once both have left the site the shift ends by itself as a skip ends it, unpaid
        /// (tick 17261), and the day's offers and events come from then. From the handover it notes the shift's own trucks'
        /// wait for a door while it keeps them for the player (TutorialState.ownAssignWait: 320 s at tick 10000, 347 s from the
        /// shift's end on), which the advice for the day's wait for a door reads (DelayViews.CauseAdvice). Day 1 closes at +$6,307 with 39 shipped and one late
        /// (a client's order), its $810 of penalties a client's lateness, a client's detention and the damage claims of the
        /// day's events. Every other case, and the cases' list itself, stays on the TypeScript game's fixture; the C# game's
        /// recording is the original's until the handover (TheGuidedCasesOwnRecordingIsTheOriginalsUntilTheHandover).
        /// </summary>
        /// <summary>
        /// The cases the reputation rule of 2.3 moves (the 2.3 plan, phase 2 item 1, the rule Andrew took: a late shipment
        /// costs by how late it was, Balance.LateReputation, and the service's own losses are capped at REPUTATION.hourCap a
        /// game hour per site, Helpers.CapLoss). Every whole-game opening has a late shipment or a truck queued on the road
        /// within its days, so from its first such loss its reputation differs from the original's (higher), the state has
        /// GameState.repHour, and from there the offers' pay and pace (Contracts.PayForReputation, ContractSystem.OfferPace),
        /// the trucks they book and the floor play out differently. Their snapshots before the first loss are the original's.
        /// </summary>
        public static readonly HashSet<string> REPUTATION_RULE_CASES = new HashSet<string> { "classic", "classic-77", "unit", "unit-5", "riverside", "regional" };

        /// <summary>
        /// The guided career left untouched (above) and the cases the reputation rule moves (REPUTATION_RULE_CASES). The
        /// realistic operations pass of round 4 (Config.Operations: the dock routine, the forklift pre-use checks, staggered
        /// rest breaks, the small hours and the cold chain) moves every case again, recorded afresh from the C# game: a
        /// newly opened site's first bookings allow for the dock routine from tick 0 (riverside, regional), every other case
        /// from its first truck to dock (held at its door while it is locked on and let go) and its first rest break (09:00).
        /// The guided shift keeps its doors and its crew as they were while it runs, so the guided case is still the
        /// original's until its hand-over.
        /// </summary>
        public static readonly HashSet<string> CS_CASES = new HashSet<string>(REPUTATION_RULE_CASES) { "classic-tutorial" };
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

        /// <summary>
        /// The C# game's own recording of a guided case is the TypeScript game's at every snapshot before its shift hands the
        /// yard over, but for the times the C# game keeps for the shift's wait (Fixture.SameBeforeHandover): only the
        /// hand-over and what follows it may differ.
        /// </summary>
        [Fact]
        public void TheGuidedCasesOwnRecordingIsTheOriginalsUntilTheHandover() =>
            Fixture.GuidedCasesSameBeforeHandover(FIXTURE, CS_FIXTURE, CS_CASES, Opening, "state");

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
