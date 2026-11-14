using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Gameplay8
{
    /// <summary>
    /// Round 8's features played for a game day in a running career (Config/Gameplay8): spot work on with every offer taken,
    /// and the slowest product's free pallets sent to the overflow store with the automatic call-back on, the invariants
    /// checked every sim second.
    /// </summary>
    public class SpotPlayTests
    {
        readonly ITestOutputHelper output;

        public SpotPlayTests(ITestOutputHelper output) => this.output = output;

        [Theory(DisplayName = "a day with every spot offer taken and stock in the overflow store: no broken invariant, jobs done and paid")]
        [InlineData(20481, "classic")]
        [InlineData(7, "classic")]
        [InlineData(20481, "unit")]
        [InlineData(99, "unit")]
        public void Day(int seed, string start)
        {
            var h = Create(seed: seed, start: start);
            AutoResolve(h);
            Assert.True(h.cmd.SetSpotWork(true).ok);
            Assert.True(h.cmd.SetOverflowAuto(true).ok);
            int sent = 0;
            double hours = 24;
            int seconds = (int)(hours * 60 / Format.GameMinutes(1));
            for (int i = 0; i < seconds; i++)
            {
                h.Run(1);
                AutoResolve(h);
                foreach (var o in h.s.spot.offers.ToList()) h.cmd.AcceptSpot(o.id);
                // once an hour: four free pallets of the product with the most free in the racks go to the store
                if (i % 360 == 100 && sent < 3)
                {
                    var L = h.L();
                    var best = h.s.activeSkus.Where(OverflowStore.Storable).OrderByDescending(k => OverflowStore.FreeInRacks(h.s, L, k)).FirstOrDefault();
                    if (best != null && h.cmd.SendToOverflow(best, 4).ok) sent++;
                }
                var bad = Invariants.CheckInvariants(h.s);
                Assert.True(bad.Count == 0, string.Join("\n", bad));
            }
            var b = h.s.spot;
            output.WriteLine($"{start} seed {seed}: taken {b.taken}, done {b.done}, missed {b.missed}, earned {b.earned}; kinds {string.Join(",", b.jobs.GroupBy(j => j.kind).Select(g => $"{g.Key}:{g.Count()}"))}");
            output.WriteLine($"overflow: sent {sent}, held {OverflowStore.HeldTotal(h.s)}, fees {h.s.overflow?.fees}; cash {h.s.economy.cash}, rep {h.s.reputation}");
            foreach (var j in b.jobs) output.WriteLine($"  {j.id} {j.kind} {j.customer} {j.sku}×{j.pallets} pay {j.pay} earned {j.earned} missed {j.missed}");
            Assert.True(b.taken >= 4);
            Assert.True(b.done >= 2);
            Assert.True(b.earned > 0);
        }
    }
}
