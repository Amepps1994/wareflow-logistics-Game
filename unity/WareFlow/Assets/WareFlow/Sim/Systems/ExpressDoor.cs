using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// An express door (round 7, Config.EXPRESS_DOOR): a door that loads orders, kept for the hot loads. The yard autopilot
    /// (DockSystem.YardAutopilot) gives it to an express or rush order's truck, or one the player prioritised, ahead of any
    /// other door; another truck may have it last, and only while none of those waits in the yard or is due at the gate
    /// within EXPRESS_DOOR.lookaheadMinutes, or once EXPRESS_DOOR.openToQueue trucks wait for a door. Orders are staged by it the same way (ShipmentSystem.ChoosePlannedDock). The player's own
    /// door orders are not held to it. A site with no express door plays as before.
    /// </summary>
    public static class ExpressDoor
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>Can this door be an express door: one that loads orders (not a delivery-only or conveyor door, nor a hub's north door)?</summary>
        public static bool Eligible(Dock d) => d != null && d.conveyor == null && d.side != DockSide.north && d.mode != DockMode.inbound;

        /// <summary>Doors at the site that could be express doors (they load orders).</summary>
        public static int OrderDoors(GameState s)
        {
            int n = 0;
            foreach (var x in s.docks.ValuesInPlace) if (Eligible(x)) n++;
            return n;
        }

        /// <summary>Is it kept for express and rush orders now?</summary>
        public static bool Kept(Dock d) => d?.express == true && Eligible(d);

        /// <summary>An express or rush order's truck, or one the player prioritised: the trucks an express door is kept for.</summary>
        public static bool Urgent(GameState s, Truck t)
        {
            if (t == null || t.direction != TruckDirection.outbound) return t?.priority == true;
            if (t.priority) return true;
            var sh = s.shipments[t.shipmentId];
            return sh != null && (sh.priority == Priority.express || sh.priority == Priority.rush);
        }

        /// <summary>Is the order one an express door is kept for (staging)?</summary>
        public static bool Urgent(Shipment sh) => sh != null && (sh.priority == Priority.express || sh.priority == Priority.rush);

        /// <summary>
        /// Is a truck the door is kept for in the yard without a door, or due at the gate within the look-ahead? Such a truck
        /// keeps the express doors for itself.
        /// </summary>
        public static bool UrgentDue(GameState s)
        {
            double horizon = s.time + EXPRESS_DOOR.lookaheadMinutes * MIN;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!string.IsNullOrEmpty(t.assignedDock) || !Urgent(s, t)) continue;
                if (t.status == TruckStatus.leaving || t.status == TruckStatus.inTransit) continue;
                if (t.checkedIn || t.spawned || t.eta <= horizon) return true;
            }
            return false;
        }

        /// <summary>
        /// The free doors `fits` the yard autopilot may give truck `t`, in its order: an urgent truck takes an express door
        /// first; another truck takes one only last, and none while an urgent one is due. The list is returned as it came
        /// when none of the doors is an express door.
        /// </summary>
        public static List<Dock> Fits(GameState s, List<Dock> fits, Truck t)
        {
            if (!fits.Exists(Kept)) return fits;
            var kept = fits.FindAll(Kept);
            var others = fits.FindAll(d => !Kept(d));
            if (Urgent(s, t))
            {
                kept.AddRange(others);
                return kept;
            }
            if (!UrgentDue(s) || Queue(s) >= EXPRESS_DOOR.openToQueue) others.AddRange(kept);
            return others;
        }

        /// <summary>Trucks waiting for a door: queued in staging or on a hub's dock lane, or at the gate with none given.</summary>
        public static int Queue(GameState s)
        {
            int n = 0;
            foreach (var t in s.trucks.ValuesInPlace)
                if (t.status == TruckStatus.queued || (t.status == TruckStatus.waitingAtGate && string.IsNullOrEmpty(t.assignedDock))) n++;
            return n;
        }

        /// <summary>What an express door adds to a door's score for staging an order there (ShipmentSystem.ChoosePlannedDock; lower is better).</summary>
        public static double PlanScore(Dock d, Shipment sh) => !Kept(d) ? 0 : Urgent(sh) ? -EXPRESS_DOOR.planFor : EXPRESS_DOOR.planAgainst;

        /// <summary>Keep a door for express and rush orders, or not. Returns why not, or null.</summary>
        public static string Set(GameState s, string dockId, bool on)
        {
            var d = s.docks[dockId];
            if (d == null) return "Unknown dock.";
            if (on && !Eligible(d))
                return d.conveyor != null || d.side == DockSide.north
                    ? $"{Layout.Site.DockName(d)} takes deliveries only: an express door loads orders."
                    : $"{Layout.Site.DockName(d)} only receives: set it to Outbound or Both first.";
            int doors = 0;
            foreach (var x in s.docks.ValuesInPlace) if (Eligible(x)) doors++;
            if (on && doors < EXPRESS_DOOR.minDoors) return $"With {doors} doors that load orders, keeping one for express would leave the other trucks too few: it takes {EXPRESS_DOOR.minDoors} or more.";
            d.express = on ? true : (bool?)null;
            return null;
        }
    }
}
