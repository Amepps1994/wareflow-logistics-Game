using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Xunit;
using WareFlow.Sim.Save;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group3Helpers;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/saveSafety.test.ts: saves players already have must keep loading. The released versions' real saves
    /// (tests/fixtures/saves, copied to Fixtures/saves) load and play on here as in the original. The rest of that file is
    /// about where saves are kept: the browser's localStorage (a full disk, a newer version's save kept from Continue, the
    /// settings and profile beside the slots) and the desktop app's bridge that writes it to disk. The Unity game keeps its
    /// save slots as files (Game/GameRunner.cs, which this project cannot reference), so those tests are not ported, nor
    /// the storage half of the 1.4.0 test (Continue finding the slot) and its checkSaveText summary, which belongs to that
    /// storage layer and has no counterpart in Sim/Save.
    /// </summary>
    public class SaveSafetyTests
    {
        /// <summary>A save fixture as JSON.parse reads its text (a copy of the shared fixture).</summary>
        static JObject SaveFixture(string name) => (JObject)Fixture.Load($"saves/{name}.json").DeepClone();

        // made by scripts/save-fixture.ts from the v1.4.0 release's own code (tag v1.4.0, 727454b): Southfield and
        // Riverside, game day 6, as players of 1.4.0 have it in localStorage
        [Fact(DisplayName = "a two-site career saved by WareFlow 1.4.0 loads with both sites, its money and its settings, and plays on")]
        public void ATwoSiteCareerSavedBy140LoadsAndPlaysOn()
        {
            var raw = SaveFixture("v1.4.0-two-sites");
            Assert.True((int)raw["version"] == 7, "the fixture is the save format 1.4.0 writes");
            // (checkSaveText's summary, two sites on day 6, is the storage layer's: not in Sim/Save)
            var res = SaveSystem.RestoreSave(raw);
            Ok(res != null, "1.4.0 save refused");
            Assert.Equal("southfield", res.state.siteId);
            DeepEqual(res.others.Map(s => s.siteId), new[] { "riverside" });
            Assert.True(res.state.economy.cash == (double)raw["state"]["economy"]["cash"], "the cash is as saved");
            Assert.Equal((int)raw["state"]["progress"]["level"], res.state.progress.level);
            Assert.True(res.state.pallets.Count == ((JObject)raw["state"]["pallets"]).Count, "no pallet lost");
            Assert.True(res.others[0].staff.Count == ((JObject)raw["others"][0]["staff"]).Count, "the second site keeps its crew");
            Assert.Equal(0.35, (double)res.settings["volume"]);
            Assert.Equal("all", (string)res.settings["labels"]);
            var states = new List<GameState> { res.state };
            states.AddRange(res.others);
            var net = new Network(states, res.selectedSite);
            for (int i = 0; i < JsMath.Round(600 / TICK); i++) net.Tick();
            foreach (var s in net.States) Ok(Js.Finite(s.economy.cash) && s.time > (double)raw["state"]["time"], $"{s.siteId} plays on");
            // (stored, it is the slot's career, which Continue picks up: localStorage, the storage layer's, not ported)
        }

        // made the same way from the v1.9.0 and v1.10.0 releases' own code (main b43eedd and 5aea9f1): Southfield and
        // Riverside, game day 6
        [Theory(DisplayName = "a two-site career saved by WareFlow {version} loads unchanged and plays on without breaking a rule")]
        [InlineData("1.9.0")]
        [InlineData("1.10.0")]
        public void ATwoSiteCareerSavedByARecentVersionLoadsUnchanged(string version)
        {
            var raw = SaveFixture($"v{version}-two-sites");
            Assert.True((int)raw["version"] == 10, $"the fixture is the save format {version} writes");
            var res = SaveSystem.RestoreSave(raw);
            Ok(res != null, $"{version} save refused");
            var ids = new List<string> { res.state.siteId };
            ids.AddRange(res.others.Map(s => s.siteId));
            DeepEqual(ids, new[] { "southfield", "riverside" });
            Assert.True(res.state.economy.cash == (double)raw["state"]["economy"]["cash"], "the cash is as saved");
            foreach (var (st, saved) in new[] { (res.state, (JObject)raw["state"]), (res.others[0], (JObject)raw["others"][0]) })
            {
                Assert.True(st.pallets.Count == ((JObject)saved["pallets"]).Count, $"{st.siteId}: no pallet lost");
                foreach (var f in st.forklifts.Values)
                {
                    var was = saved["forklifts"][f.id];
                    Ok(was != null && (double)was["x"] == f.x && (double)was["z"] == f.z, $"{st.siteId} {f.id} stands where it was saved");
                }
            }
            var states = new List<GameState> { res.state };
            states.AddRange(res.others);
            var net = new Network(states, res.selectedSite);
            for (int i = 0; i < JsMath.Round(900 / TICK); i++)
            {
                net.Tick();
                if (i % 300 == 0) foreach (var s in net.States) Assert.True(Invariants.CheckInvariants(s).Count == 0, $"{s.siteId} at {Js.Fixed(s.time, 0)} s: {string.Join("; ", Invariants.CheckInvariants(s))}");
            }
            foreach (var s in net.States) Ok(s.time > (double)raw["state"]["time"] && Js.Finite(s.economy.cash), $"{s.siteId} plays on");
        }
    }
}
