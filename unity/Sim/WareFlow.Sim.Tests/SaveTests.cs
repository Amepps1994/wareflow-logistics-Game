using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Save;
using Xunit;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// Old saves (the TypeScript tests' own, from WareFlow 1.4.0 to 1.11.0, in Fixtures/saves) loaded by the C# save code
    /// and run as a network of their sites, against the TypeScript game doing the same (Fixtures/saves-ts.json.gz, made by
    /// Dump/save-dump.ts): every site's whole state compared value for value after loading and at each snapshot.
    /// </summary>
    public class SaveTests
    {
        /// <summary>
        /// The saves compared with the C# game's own recording (saves-cs.json, at the TypeScript fixture's ticks), where the
        /// game plays differently on purpose: v1.11.0-grow-day4, a grown career whose reputation the rule of 2.3 moves from
        /// its first late shipment (SimTests.REPUTATION_RULE_CASES), and whose cards play at the incident scale's most;
        /// v1.4.0-two-sites, a career on day 6, whose daily target is set afresh on loading by the five-kind rotation of 2.3
        /// (Daily.DAILY_KINDS: day 6 asks for shipments, where the original's three kinds asked for a profit);
        /// v1.9.0-two-sites and v1.10.0-two-sites, whose second site has an Expert on a day past MORALE.firstDay at a
        /// welfare under MORALE.poor, so the morale look four hours into the shift strains them a step (MoraleSystem;
        /// StaffMember.strain, from tick 30000).
        /// </summary>
        static readonly HashSet<string> CS_CASES = new HashSet<string> { "v1.11.0-grow-day4", "v1.4.0-two-sites", "v1.9.0-two-sites", "v1.10.0-two-sites" };
        const string CS_FIXTURE = "saves-cs.json";

        static IEnumerable<(int at, JToken states)> Play(string name, JArray shots)
        {
            var res = SaveSystem.RestoreSave(Fixture.Load($"saves/{name}.json"));
            Assert.NotNull(res);
            var states = new List<GameState> { res.state };
            states.AddRange(res.others);
            var net = new Network(states, res.selectedSite);
            int i = 0;
            foreach (var shot in shots)
            {
                int at = (int)shot["tick"];
                while (i < at)
                {
                    net.Tick();
                    if (i % 60 == 0) net.DrainEffects();
                    i++;
                }
                yield return (at, Fixture.ToJson(net.States));
            }
        }

        public static IEnumerable<object[]> Saves()
        {
            foreach (var p in ((JObject)Fixture.Load("saves-ts.json")).Properties()) yield return new object[] { p.Name };
        }

        [Theory]
        [MemberData(nameof(Saves))]
        public void LoadsAndRunsLikeTheTypeScriptGame(string name)
        {
            var shots = Fixture.Shots("saves-ts.json", CS_FIXTURE, CS_CASES, name);
            int k = 0;
            foreach (var (at, states) in Play(name, shots))
            {
                var d = Fixture.Diff(shots[k++]["states"], states, 40);
                if (d.Count > 0) throw new XunitException($"{name}: the sites differ from {Fixture.Whose("saves-ts.json", CS_FIXTURE, CS_CASES, name)} at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }

        /// <summary>Records the C# game's own snapshots of the saves in <see cref="CS_CASES"/> (Fixtures/saves-cs.json.gz), at the TypeScript fixture's ticks.</summary>
        [Fact(Skip = Fixture.RECORD)]
        public void RecordTheCSharpGamesOwnSavesFixture()
        {
            var o = new JObject();
            foreach (var name in CS_CASES)
            {
                var shots = new JArray();
                foreach (var (at, states) in Play(name, (JArray)Fixture.Load("saves-ts.json")[name])) shots.Add(new JObject { ["tick"] = at, ["states"] = states });
                o[name] = shots;
            }
            Fixture.WriteRecording(CS_FIXTURE, o);
        }

        /// <summary>
        /// A save of a running game loads back as it was, but for what loading tidies (as the TypeScript game's loader does:
        /// a delivered order lists only the pallets still on site); and loading is settled: a second save and load changes
        /// nothing more.
        /// </summary>
        [Fact]
        public void ASaveRoundTripsThroughItsOwnFormat()
        {
            var s = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            var sim = new Simulation(s);
            for (int i = 0; i < 3000; i++) sim.Tick();
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, new JObject())));
            Assert.NotNull(back);
            var diff = Fixture.Diff(Fixture.ToJson(s), Fixture.ToJson(back.state));
            Assert.All(diff, d => Assert.Contains(".palletIds", d));
            var again = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(back.state, new JObject())));
            Fixture.Same(Fixture.ToJson(back.state), Fixture.ToJson(again.state), "a loaded save, saved and loaded again");
        }

        [Fact]
        public void ASaveFromANewerVersionIsRefused()
        {
            var raw = new JObject { ["version"] = 999, ["state"] = new JObject { ["time"] = 0 } };
            Assert.Null(SaveSystem.RestoreSave(raw));
            Assert.Null(SaveSystem.RestoreSave("not json"));
        }
    }
}
