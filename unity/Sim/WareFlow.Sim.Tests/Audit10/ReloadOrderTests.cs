using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Game;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;

namespace WareFlow.Sim.Tests.Audit10
{
    /// <summary>
    /// Audit 2.10, readiness: a save and reload must not change what the career does next (a problem report's save has to
    /// play on as the player's did). A product's reorder level taken off left a gap in a plain dictionary that the next
    /// level set filled, so the levels were looped in another order than after a reload (which has no gap), and the two
    /// booked their deliveries in another order (2.9.0: a truck carried another shipment within 6 game hours). The loops
    /// now go in the products' order.
    /// </summary>
    public class ReloadOrderTests
    {
        static string SaveOf(Network n)
        {
            var a = n.Active.state;
            return SaveSystem.Serialize(SaveSystem.MakeSaveFile(a, new JObject(), n.States.Where(s => s != a)));
        }

        static Network Load(string text)
        {
            var r = SaveSystem.RestoreSave(text);
            var states = new List<GameState> { r.state };
            states.AddRange(r.others);
            return new Network(states, r.selectedSite);
        }

        static void Run(Network net, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                net.Tick();
                if (i % 60 == 0) net.DrainEffects();
            }
        }

        [Fact(DisplayName = "a career whose reorder levels were changed plays on after a save and reload as it would have without one")]
        public void ReorderLevelsBookTheSameAfterAReload()
        {
            var net = new Network(new List<GameState> { InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 77, unit = false }) });
            Run(net, 3600 * 3);
            var s = net.Active.state;
            s.economy.cash += 100000;
            // the products with the fewest pallets here first, so their levels book
            var skus = s.activeSkus.Where(ReorderLevels.Levelled).OrderBy(k => s.pallets.ValuesInPlace.Count(p => p.sku == k)).ThenBy(k => k, System.StringComparer.Ordinal).ToList();
            Assert.True(skus.Count >= 3, $"the set-up: three products to set levels on ({string.Join(",", skus)})");
            int level = Config.REORDER_LEVEL.levels.Max();
            // three levels set and the first one taken off: a gap in the dictionary
            void Levels(Network n)
            {
                var c = new GameCommands(n.Active);
                n.Active.state.reorders?.levels.Clear();
                foreach (var k in new[] { 0, 1, 2 }) Assert.True(c.SetReorderLevel(skus[k], level).ok);
                Assert.True(c.SetReorderLevel(skus[0], 0).ok);
            }
            Levels(net);
            string text = SaveOf(net);
            // played on (the same gap, made the same way) and quit and loaded again (no gap)
            var playedOn = Load(text);
            Levels(playedOn);
            var reloaded = Load(text);
            // the player then sets a level on another product in both: into the gap (first) in one, last in the other; and
            // one delivery is left of the day's share, so the order the levels are looked at in decides which product gets it
            foreach (var n in new[] { playedOn, reloaded })
            {
                Assert.True(new GameCommands(n.Active).SetReorderLevel(skus[0], level).ok);
                var b = n.Active.state.reorders;
                b.day = n.Active.state.day;
                b.booked = Config.REORDER_LEVEL.perDay - 1;
            }
            Run(playedOn, 4 * 3600 * 3);
            Run(reloaded, 4 * 3600 * 3);
            Assert.True(playedOn.Active.state.reorders.booked == Config.REORDER_LEVEL.perDay && reloaded.Active.state.reorders.booked == Config.REORDER_LEVEL.perDay, "the set-up: the last delivery of the day's share was booked");
            // the levels themselves stay in the dictionaries' two orders (the gap); nothing they did differs
            var d = SaveCompare.Differences(SaveOf(playedOn), SaveOf(reloaded), 6);
            Assert.DoesNotContain(d, x => !x.StartsWith("$.state.reorders.levels: the same members in another order"));
        }
    }
}
