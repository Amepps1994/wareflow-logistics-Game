using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// A headless player of round 7's choices (Config/Gameplay7), on top of the career check's player: an express door on the
    /// last door that loads orders (where three or more do), back orders for every client, a reorder level of 4 pallets on
    /// every product kept, and a call to the customer for an hour more on an order that is late or short of stock within
    /// half an hour of its leave-by time. For the challenge calibration (`challenge --player=grow7`).
    /// </summary>
    public sealed class Round7Player
    {
        readonly Network net;
        public int calls, levels, doors, backOrders;

        /// <summary>Choices left out for a diagnosis (`WAREFLOW_R7_OFF=door,back,levels,calls`): each one this player would otherwise make.</summary>
        static readonly string OFF = System.Environment.GetEnvironmentVariable("WAREFLOW_R7_OFF") ?? "";

        public Round7Player(Network net) => this.net = net;

        /// <summary>Once every two sim seconds (60 ticks), on the site on screen.</summary>
        public void Act(long tick)
        {
            if (tick % 60 != 13) return;
            var sim = net.Active;
            var s = sim.state;
            var cmd = new GameCommands(sim);
            var outDoors = s.docks.Values.Where(ExpressDoor.Eligible).OrderBy(d => d.number).ToList();
            if (!OFF.Contains("door") && outDoors.Count >= 3 && !outDoors.Any(d => d.express == true) && cmd.SetExpressDoor(outDoors.Last().id, true).ok) doors++;
            foreach (var c in s.contracts.active.Values)
                if (!OFF.Contains("back") && c.status == ContractStatus.active && c.backOrders != true && cmd.SetBackOrders(c.id, true).ok) backOrders++;
            foreach (var sku in s.activeSkus)
                if (!OFF.Contains("levels") && ReorderLevels.LevelOf(s, sku) == 0 && cmd.SetReorderLevel(sku, 4).ok) levels++;
            foreach (var sh in s.shipments.Values.ToList())
            {
                if (OFF.Contains("calls") || !Promises.Applies(s, sh) || sh.agreed != null) continue;
                bool late = Describe.RunningLate(s, sh);
                bool tight = sh.@short > 0 && Helpers.LeaveBy(sh) - s.time <= 30 * Balance.SIM_SECONDS_PER_GAME_MINUTE;
                if ((late || tight) && Promises.Refusal(s, sh) == null && cmd.AgreeLaterTime(sh.id, 60).ok) calls++;
            }
        }
    }
}
