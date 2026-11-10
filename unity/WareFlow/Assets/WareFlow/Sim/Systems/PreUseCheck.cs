using System;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Operations;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// The forklift pre-use check (Config.Operations PRE_USE; the realistic operations pass). The first operator to climb
    /// aboard a forklift in a shift walks round it before driving it: it takes no work for PRE_USE.minutes (it may still
    /// finish a charge it is on). A worn forklift (Maintenance.WearHazard) may show its worn part at the check, drawn from
    /// the service's own random stream as wear is: the part is replaced there and then, a short repair at the shift's
    /// start in place of a breakdown in the middle of a job, and its wear goes back to the onset (Maintenance.WearHours).
    /// A forklift the game opened with, or one already driven when a save from before checks was made, counts as checked
    /// until the next operator takes it over.
    /// </summary>
    public static class PreUseCheck
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A check under way: it takes no new work until it is done.</summary>
        public static bool Checking(GameState s, Forklift f) => f.checkUntil != null && f.checkUntil.Value > s.time;

        /// <summary>Has this forklift been checked in the shift under way?</summary>
        public static bool CheckedThisShift(GameState s, Forklift f) => f.checkedAt != null && f.checkedAt.Value >= ShiftStartedAt(s.time);

        /// <summary>
        /// An operator has just climbed aboard (StaffSystem's boarding beat): the first of the shift checks the forklift
        /// before driving it. Nothing for one checked already this shift, broken down or in service.
        /// </summary>
        public static void Begin(SimContext ctx, Forklift f, StaffMember m)
        {
            var s = ctx.s;
            if (CheckedThisShift(s, f) || f.brokenUntil > s.time) return;
            f.checkedAt = s.time;
            // a methodical operator is no quicker at a walk-round: it takes the time it takes
            f.checkUntil = s.time + PRE_USE.minutes * MIN;
            s.metrics.checksToday = (s.metrics.checksToday ?? 0) + 1;
        }

        /// <summary>The chance the check finds a worn forklift's worn part before it fails (0 on one that is not worn).</summary>
        public static double CatchChance(Forklift f) => Math.Min(PRE_USE.maxChance, Maintenance.WearHazard(f) * PRE_USE.shiftHours * PRE_USE.catchShare);

        /// <summary>Once a tick (after the staff move): checks that are done, and what they found.</summary>
        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (f.checkUntil == null || f.checkUntil.Value > s.time) continue;
                f.checkUntil = null;
                double p = CatchChance(f);
                if (p <= 0 || f.brokenUntil > s.time) continue;
                if (Maintenance.Draw(s) >= p) continue;
                // the worn part is found and replaced at once: wear back to the onset, a short repair, the fitter paid
                f.serviceBusy = f.busyTime - WEAR.onsetHours * 60 * MIN;
                f.brokenUntil = s.time + PRE_USE.repairMinutes * MIN;
                Helpers.Spend(ctx, PRE_USE.repairCost, $"{f.id} pre-use defect fixed", LedgerKind.fee);
                Maintenance.LogFound(s, f, PRE_USE.repairCost);
                s.metrics.defectsToday = (s.metrics.defectsToday ?? 0) + 1;
                var who = StaffSystem.DriverOf(s, f);
                Helpers.Record(ctx, NotificationSeverity.success, $"{f.id}: a defect found at its pre-use check",
                    $"{(who != null ? who.name : "Its operator")} found a worn part on the walk-round; it is being replaced before it can fail (back at {Format.ClockString(f.brokenUntil)}, ${Js.S(PRE_USE.repairCost)}).",
                    new EntityRef(EntityKind.forklift, f.id));
            }
        }
    }
}
