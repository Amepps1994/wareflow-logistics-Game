using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// A headless player of round 8's choices (Config/Gameplay8), on top of the career check's player: spot work on, taking
    /// every offer it can do while the yard is not backed up (an outside firm's load only while the general racks are under
    /// 85% full), and the overflow store with its automatic call-back on, sending up to eight free pallets whenever the
    /// general racks are 88% full or more: of the slow stock first, else of the product with the most free past what its
    /// orders want kept (OverflowStore.Keep), never one an order is short of. Spot offers the work here would make late are
    /// left (SpotWork.Refusal says so), and none is taken from the eve of an announced audit until the auditor leaves. For
    /// the challenge calibration (`challenge --player=grow8`).
    /// </summary>
    public sealed class Round8Player
    {
        readonly Network net;
        public int taken, sent;

        /// <summary>Choices left out for a diagnosis (`WAREFLOW_R8_OFF=spot,overflow`).</summary>
        static readonly string OFF = System.Environment.GetEnvironmentVariable("WAREFLOW_R8_OFF") ?? "";

        public Round8Player(Network net) => this.net = net;

        /// <summary>Once every two sim seconds (60 ticks), on the site on screen.</summary>
        public void Act(long tick)
        {
            if (tick % 60 != 29) return;
            var sim = net.Active;
            var s = sim.state;
            if (s.tutorial.active) return;
            var cmd = new GameCommands(sim);
            var L = Layout.Site.GetLayout(s);
            double full = Gameplay8Views.RacksFull(s, L);
            bool backed = ReorderLevels.YardBacked(s);
            if (!OFF.Contains("spot"))
            {
                if (!SpotWork.On(s) && SpotWork.Available(s)) cmd.SetSpotWork(true);
                foreach (var o in s.spot?.offers.ToList() ?? new System.Collections.Generic.List<SpotOffer>())
                {
                    // the yard backed up, or an auditor due or on the floor (the eve notice: no new work while they watch)
                    if (backed || AccreditationSystem.Watched(s.progress, s.siteId, s.time) != null) break;
                    bool outside = o.kind == SpotKind.through || o.kind == SpotKind.storage;
                    if (outside && full >= 0.85) continue;
                    if (SpotWork.Refusal(s, L, o) == null && cmd.AcceptSpot(o.id).ok) taken++;
                }
            }
            if (!OFF.Contains("overflow"))
            {
                if (s.overflow?.auto != true) cmd.SetOverflowAuto(true);
                if (full >= 0.88)
                {
                    // the slow stock first, then the product with the most free past what its orders want kept (audit 2.10:
                    // before, the one with the most free pallets, which its orders wanted most, so it came back at once)
                    var slow = new System.Collections.Generic.HashSet<string>(SlowStockSystem.Lines(s).Select(l => l.sku));
                    int Spare(string k) => OverflowStore.FreeInRacks(s, L, k) - OverflowStore.Keep(s, k);
                    var best = s.activeSkus.Where(k => OverflowStore.Storable(k) && Spare(k) >= 4)
                        .OrderByDescending(k => slow.Contains(k)).ThenByDescending(Spare).ThenBy(k => k, System.StringComparer.Ordinal).FirstOrDefault();
                    if (best != null)
                    {
                        int n = System.Math.Min(System.Math.Min(8, Spare(best)), OverflowStore.TripMax(s));
                        if (n >= 4 && OverflowStore.SendRefusal(s, L, best, n) == null && cmd.SendToOverflow(best, n).ok) sent += n;
                    }
                }
            }
        }
    }
}
