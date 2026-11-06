using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Save;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Group4Helpers;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/peaks.test.ts: a grown site's evening peak, from a saved career (the fast part of the multi-day regression
    /// suite, scripts/peaks.ts). The fixture is the career check's player's own Southfield (seed 1, grown from the van unit
    /// to a warehouse with 7 forklifts and 9 clients) at 14:00 on day 4, made with 1.11.0's code
    /// (Fixtures/saves/v1.11.0-grow-day4.json.gz, the original's tests/fixtures/saves). The original's first test, the
    /// evening measured by scripts/lib/peakMeter.ts's Meter, is not here: the meter is a script of the regression suite's.
    /// </summary>
    public class PeaksTests
    {
        static Network Load(JToken file)
        {
            var res = SaveSystem.RestoreSave(file);
            Assert.True(res != null, "the fixture loads");
            var all = new List<GameState> { res.state };
            all.AddRange(res.others);
            return new Network(all, res.selectedSite);
        }

        static Network Load() => Load(Fixture.Load("saves/v1.11.0-grow-day4.json"));

        /// <summary>Tick until the site clock reaches `hour` (each event left to its default, as a player away from the screen).</summary>
        static void PlayTo(Network net, double hour)
        {
            GameState S() => net.Active.state;
            for (int i = 0; Format.HourOf(S().time) < hour && S().day == 4; i++)
            {
                net.Tick();
                if (i % 60 == 0) net.DrainEffects();
                foreach (var ev in S().events) if (!ev.resolved) ev.expiresAt = S().time;
            }
        }

        [Fact]
        public void SavedAndLoadedInTheMiddleOfThatPeak1800TheGameRunsOnExactlyAsTheUnbrokenOneDoes()
        {
            var net = Load();
            PlayTo(net, 18);
            string save = SaveSystem.Serialize(SaveSystem.MakeSaveFile(net.Active.state, DefaultSettings(), new List<GameState>()));
            var twin = Load(Parse(save));
            PlayTo(net, 20);
            PlayTo(twin, 20);
            // compared as a load reads them back (a load drops ids of pallets already gone with their trucks)
            string a = Digest(net);
            string b = Digest(twin);
            Assert.True(a == b, $"the loaded copy ran differently: {FirstDiff(Parse(a), Parse(b))}");
        }
    }
}
