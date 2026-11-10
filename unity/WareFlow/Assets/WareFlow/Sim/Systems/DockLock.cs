using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Operations;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Locking a truck onto its door and letting it go (Config.Operations DOCK_LOCK; the realistic operations pass). No
    /// forklift goes into a trailer until its wheel is chocked and the dock leveller is down: the door's work starts
    /// DOCK_LOCK.in… game minutes after the truck backs on (DockSystem holds the jobs, the conveyor crew waits). Once the
    /// last pallet is off or on, the truck stays on the door while it is let go (Truck.releaseAt): an outbound load is
    /// strapped and its delivery note signed, the leveller raised and the chock taken out (the driver shuts and seals the
    /// trailer doors off the bay, on the way to the gate). A dock checker at the door makes both quicker. The time is part
    /// of the door's work, not a delay: the truck's status stays loading or unloading, with a note that says what is being
    /// done. Carriers' booked slots allow for it (ScheduleSystem: BookedIn, BookedOut). The guided first shift keeps its
    /// doors as they were, so a new player learns the yard first.
    /// </summary>
    public static class DockLock
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        static bool Checked(GameState s, Dock d) => d != null && StaffSystem.CheckerAt(s, d.id) != null;

        /// <summary>The routine runs at this site now (not while the guided first shift does).</summary>
        static bool Runs(GameState s) => !s.tutorial.active;

        /// <summary>Sim seconds the lock-in takes at this door now (quicker with a dock checker there).</summary>
        public static double LockIn(GameState s, Dock d) => Runs(s) ? (Checked(s, d) ? DOCK_LOCK.inChecker : DOCK_LOCK.inAlone) * MIN : 0;

        /// <summary>Sim seconds letting this truck go takes at this door now: an outbound load secured and signed for, an emptied delivery only unlocked.</summary>
        public static double LockOut(GameState s, Dock d, Truck t) => !Runs(s) ? 0 :
            (t.direction == TruckDirection.outbound && t.cargo.Count > 0 ? (Checked(s, d) ? DOCK_LOCK.outLoadedChecker : DOCK_LOCK.outLoadedAlone) : DOCK_LOCK.outEmpty) * MIN;

        /// <summary>
        /// The time an order's plan allows for letting its truck go once it is loaded (the longer of the two, with no checker
        /// at the door): its loading is to be done this long before its leave-by time (Helpers.LeaveBy, when it pulls out).
        /// </summary>
        public const double PLANNED_LOCK_OUT = DOCK_LOCK.outLoadedAlone * MIN;

        /// <summary><see cref="PLANNED_LOCK_OUT"/> while the routine runs at the site (none in the guided first shift).</summary>
        public static double LetGoAllowance(GameState s) => Runs(s) ? PLANNED_LOCK_OUT : 0;

        /// <summary>
        /// What a booked slot allows for the dock routine (ScheduleSystem: a carrier's booking is sized for the whole visit,
        /// not only the handling): locking on before a delivery is unloaded, and letting an order's truck go once loaded
        /// (sim seconds, at the standard time without a checker, in whole minutes as slots are booked). The windows the
        /// contracts name are the handling.
        /// </summary>
        public static readonly double BookedIn = System.Math.Ceiling(DOCK_LOCK.inAlone) * MIN;
        public const double BookedOut = PLANNED_LOCK_OUT;

        /// <summary>Docked and still being locked on: the chock going in, the leveller coming down. No work at its door yet.</summary>
        public static bool Securing(GameState s, Dock d, Truck t) =>
            t != null && Helpers.IsDockedStatus(t) && t.releaseAt == null && Format.IsSet(t.dockedAt) && s.time < t.dockedAt + LockIn(s, d);

        /// <summary>The same, read from the truck alone (its own door).</summary>
        public static bool Securing(GameState s, Truck t) => t != null && Securing(s, t.assignedDock != null ? s.docks[t.assignedDock] : null, t);

        /// <summary>Done at the door and being let go (Truck.releaseAt).</summary>
        public static bool Releasing(Truck t) => t?.releaseAt != null;

        /// <summary>Its door's work is open: locked on and not being let go (the door's jobs may start).</summary>
        public static bool Open(GameState s, Truck t) => t != null && !Releasing(t) && !Securing(s, t);

        /// <summary>
        /// The truck's work at the door is done: start letting it go (nothing new if it already is), or, where the routine
        /// does not run, send it off at once as before. An emptied delivery is booked by its caller first, so the shipment
        /// may be pruned before the truck pulls away.
        /// </summary>
        public static void StartRelease(SimContext ctx, Dock d, Truck t)
        {
            if (t.releaseAt != null) return;
            var s = ctx.s;
            double outFor = LockOut(s, d, t);
            if (outFor <= 0)
            {
                DockSystem.FinishAtDock(ctx, t);
                return;
            }
            t.releaseAt = s.time + outFor;
            t.lastProgressAt = s.time;
            t.note = ReleaseNote(t);
        }

        static string ReleaseNote(Truck t) =>
            t.direction == TruckDirection.outbound && t.cargo.Count > 0 ? "Load strapped and the delivery note signed; leveller up, chock out (the doors are sealed off the bay)" : "Dock leveller up, chock out: free to go";

        /// <summary>
        /// A docked truck being locked on or let go, once a tick before its door's work (DockSystem): true when that is
        /// what happens to it this tick (its door's work waits). A truck let go far enough pulls away.
        /// </summary>
        public static bool Hold(SimContext ctx, Dock d, Truck t)
        {
            var s = ctx.s;
            if (t.releaseAt != null)
            {
                t.lastProgressAt = s.time;
                if (s.time + 1e-9 < t.releaseAt.Value)
                {
                    TruckSystem.SetTruckStatus(t, t.direction == TruckDirection.inbound ? TruckStatus.unloading : TruckStatus.loading, s.time);
                    t.note = ReleaseNote(t);
                    t.waitCause = null;
                    return true;
                }
                t.releaseAt = null;
                DockSystem.FinishAtDock(ctx, t);
                return true;
            }
            if (!Securing(s, d, t)) return false;
            t.lastProgressAt = s.time;
            TruckSystem.SetTruckStatus(t, t.direction == TruckDirection.inbound ? TruckStatus.unloading : TruckStatus.loading, s.time);
            t.note = Checked(s, d) ? "Wheel chocked, the checker lowering the dock leveller" : "Driver chocking the wheel, then the dock leveller down";
            t.waitCause = null;
            return true;
        }
    }
}
