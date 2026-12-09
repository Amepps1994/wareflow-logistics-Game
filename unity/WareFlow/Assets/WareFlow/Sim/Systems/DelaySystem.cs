using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// DelaySystem (the original `systems/delaySystem.ts`): where shipments lose time. Twice a sim second it looks at
    /// every truck on site and, if it is waiting, books the time to a cause. Arrival delays on the road are booked when
    /// the truck checks in. Each shipment keeps its own breakdown; the site keeps today's totals.
    /// </summary>
    public static class DelaySystem
    {
        /// <summary>Ticks between samples (every half sim second).</summary>
        const int STEP = 15;

        static bool ModeFits(DockMode mode, TruckDirection dir) => mode == DockMode.any || (mode == DockMode.inbound ? dir == TruckDirection.inbound : dir == TruckDirection.outbound);

        /// <summary>A door this truck could be sent to right now: free, nobody booked or queued for it, the right mode.</summary>
        static bool FittingDockFree(GameState s, Truck t) =>
            s.docks.Some(d => d.status == DockStatus.available && d.truckId == null && d.queue.Count == 0 && d.conveyor != DockConveyor.fitting && ModeFits(d.mode, t.direction));

        /// <summary>
        /// Why a checked-in truck still waits for a door: a dock shortage when none fits it; rack space when the autopilot
        /// keeps it off the free one because its load would not fit; otherwise nobody has sent it to the free one yet.
        /// </summary>
        static DelayCause? DockWait(GameState s, Truck t)
        {
            if (!FittingDockFree(s, t)) return DelayCause.dock;
            if (t.hold) return null;
            // kept off a free door by the autopilot because the racks could not take its load
            return s.settings.autopilot && t.waitCause == DelayCause.storage ? DelayCause.storage : DelayCause.assign;
        }

        /// <summary>Why this truck is losing time right now, or null while it is moving or being worked.</summary>
        public static DelayCause? DelayCauseOf(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            var mods = ctx.mods;
            switch (t.status)
            {
                case TruckStatus.approaching:
                {
                    // stopped in the queue on the way to the barrier (not just slowing for a turn)
                    if (t.speed > 0.3 || t.blockedFor < 0.5) return null;
                    var head = s.gate.entryTruck != null ? s.trucks[s.gate.entryTruck] : null;
                    if (head == null || !head.checkedIn) return DelayCause.gate;
                    return FittingDockFree(s, head) ? DelayCause.assign : DelayCause.dock;
                }
                case TruckStatus.waitingAtGate:
                    if (!t.checkedIn) return s.time - t.statusSince > TRUCK.checkInTime * mods.checkIn * (s.shipments[t.shipmentId]?.advised == true ? mods.advisedCheckIn : 1) ? DelayCause.gate : (DelayCause?)null;
                    return DockWait(s, t);
                case TruckStatus.queued:
                    // booked on a busy door: a dock shortage
                    return t.assignedDock != null ? DelayCause.dock : DockWait(s, t);
                case TruckStatus.waiting:
                    return t.waitCause ?? DelayCause.forklift;
                case TruckStatus.movingToDock:
                case TruckStatus.docking:
                case TruckStatus.leaving:
                    return t.blockedFor > 0.5 ? DelayCause.traffic : (DelayCause?)null;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Is the shipment still on the clock (its deadline not yet met or missed for good)? An order in transit has left; a
        /// delivery in transit is still on its way here (held at the truck stop, say).
        /// </summary>
        static bool Counting(Shipment sh) =>
            sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled && !(sh.status == ShipmentStatus.inTransit && sh.type == ShipmentType.outbound);

        /// <summary>Book `seconds` of lost time against a truck's shipment and today's totals.</summary>
        public static void AddDelay(GameState s, Truck t, DelayCause cause, double seconds)
        {
            if (seconds <= 0) return;
            var today = s.metrics.delayToday ??= new Dictionary<DelayCause, double>();
            today[cause] = today.Get(cause) + seconds;
            // the guided shift's own trucks, held for the player while it runs: whose this wait was
            if (cause == DelayCause.assign) ProgressionSystem.NoteShiftWait(s, t, seconds);
            var sh = s.shipments[t.shipmentId];
            if (sh != null && Counting(sh))
            {
                var d = sh.delays ??= new Dictionary<DelayCause, double>();
                d[cause] = d.Get(cause) + seconds;
            }
        }

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.tick % STEP != 0) return;
            double dt = STEP * ctx.dt;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                // a delivery held at the truck stop, the yard having no door or staging bay for it: a dock shortage
                if (TruckSystem.AtTruckStop(s, t)) AddDelay(s, t, DelayCause.dock, dt);
                if (!t.spawned) continue;
                var cause = DelayCauseOf(ctx, t);
                if (cause != null) AddDelay(s, t, cause.Value, dt);
            }
        }

        /// <summary>The cause that cost a shipment the most time (null if it lost none worth naming).</summary>
        public static DelayCause? MainDelay(Shipment sh, double minSeconds = 0)
        {
            DelayCause? best = null;
            double bestT = minSeconds;
            foreach (var c in Delays.DELAY_CAUSES)
            {
                double v = sh.delays.Get(c);
                if (v > bestT)
                {
                    best = c;
                    bestT = v;
                }
            }
            return best;
        }

        /// <summary>Total time a shipment lost (sim seconds).</summary>
        public static double TotalDelay(Shipment sh)
        {
            double sum = 0;
            foreach (var c in Delays.DELAY_CAUSES) sum += sh.delays.Get(c);
            return sum;
        }
    }
}
