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
        public static IEnumerable<object[]> Saves()
        {
            foreach (var p in ((JObject)Fixture.Load("saves-ts.json")).Properties()) yield return new object[] { p.Name };
        }

        [Theory]
        [MemberData(nameof(Saves))]
        public void LoadsAndRunsLikeTheTypeScriptGame(string name)
        {
            var shots = (JArray)Fixture.Load("saves-ts.json")[name];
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
                var d = Fixture.Diff(shot["states"], Fixture.ToJson(net.States), 40);
                if (d.Count > 0) throw new XunitException($"{name}: the sites differ from the TypeScript game at tick {at}:\n  " + string.Join("\n  ", d));
            }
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
