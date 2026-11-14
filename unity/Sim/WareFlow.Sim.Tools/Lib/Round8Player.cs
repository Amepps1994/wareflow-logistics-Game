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
    /// 85% full), and the overflow store with its automatic call-back on, sending eight free pallets of the product with the
    /// most free whenever the general racks are 88% full or more. For the challenge calibration (`challenge --player=grow8`).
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
                    if (backed) break;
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
                    var shortOf = OverflowStore.ShortOf(s);
                    var best = s.activeSkus.Where(k => OverflowStore.Storable(k) && !shortOf.ContainsKey(k))
                        .OrderByDescending(k => OverflowStore.FreeInRacks(s, L, k)).FirstOrDefault();
                    if (best != null)
                    {
                        int n = System.Math.Min(8, OverflowStore.FreeInRacks(s, L, best));
                        if (n >= 4 && cmd.SendToOverflow(best, n).ok) sent += n;
                    }
                }
            }
        }
    }
}
