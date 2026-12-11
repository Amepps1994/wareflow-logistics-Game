using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Hire;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Forklifts on hire (Config.Hire): the hire company bills a day at a time, in advance, from the moment one arrives
    /// (Forklift.hiredAt, hirePaidTo); it goes back when the player hands it back while it stands free. A site with none
    /// on hire keeps nothing new. Placing one on site is the commands' job (GameCommands.HireForklift), as buying one is.
    /// </summary>
    public static class HireSystem
    {
        public static bool Hired(Forklift f) => f?.hiredAt != null;

        public static int HiredCount(GameState s)
        {
            int n = 0;
            foreach (var f in s.forklifts.ValuesInPlace) if (f.hiredAt != null) n++;
            return n;
        }

        /// <summary>Why the site cannot take another forklift on hire now, or null (the credit line is the caller's check).</summary>
        public static string HireBlock(GameState s)
        {
            if (HiredCount(s) >= HIRE.max) return $"{HIRE.max} forklifts on hire already: the hire company will not send more to one site.";
            var def = Upgrades.UPGRADE_BY_ID[UpgradeId.buyForklift];
            int room = Sites.UpgradeLimit(def, s);
            if (s.upgrades.Get(UpgradeId.buyForklift) + HiredCount(s) >= room) return "The fleet is as big as this site can take: hand one back or sell one first.";
            return null;
        }

        /// <summary>Book the first day of a forklift that has just come on hire.</summary>
        public static void StartHire(SimContext ctx, Forklift f)
        {
            var s = ctx.s;
            f.hiredAt = s.time;
            f.hirePaidTo = s.time + DAY_SIM_SECONDS;
            f.model = HIRE.model;
            Helpers.Spend(ctx, HIRE.perDay, $"Forklift hire: {f.id}, first day", LedgerKind.cost);
        }

        /// <summary>A day's hire falls due: billed a day ahead, as long as the forklift is still here.</summary>
        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.tick % 30 != 13) return;
            List<Forklift> due = null;
            foreach (var f in s.forklifts.ValuesInPlace)
                if (f.hiredAt != null && s.time >= (f.hirePaidTo ?? 0)) (due ??= new List<Forklift>()).Add(f);
            if (due == null) return;
            foreach (var f in due)
            {
                f.hirePaidTo = (f.hirePaidTo ?? s.time) + DAY_SIM_SECONDS;
                Helpers.Spend(ctx, HIRE.perDay, $"Forklift hire: {f.id}", LedgerKind.cost);
            }
        }

        /// <summary>Why this forklift cannot go back to the hire company now, or null: it must be one on hire, and standing free.</summary>
        public static string ReturnBlock(GameState s, Forklift f)
        {
            if (f == null) return "Unknown forklift.";
            if (f.hiredAt == null) return $"{f.id} belongs to the site: sell it back instead.";
            if (f.brokenUntil > s.time) return $"{f.id} is broken down: it goes back once repaired.";
            if (!string.IsNullOrEmpty(f.carried)) return $"{f.id} is carrying a pallet: wait until it sets it down.";
            if (!string.IsNullOrEmpty(f.taskId)) return $"{f.id} is on a job: wait until it is free.";
            if (!string.IsNullOrEmpty(f.chargerId) || f.status == ForkliftStatus.charging) return $"{f.id} is on a charger: wait until it is off.";
            if (f.locks.Count > 0 || !string.IsNullOrEmpty(f.waitingFor)) return $"{f.id} is in a lane: wait until it is out.";
            return null;
        }

        /// <summary>Hand a forklift back: it leaves the fleet at once (no refund for the day it is paid to).</summary>
        public static ServiceResult Return(SimContext ctx, string id)
        {
            var s = ctx.s;
            var f = s.forklifts[id];
            string block = ReturnBlock(s, f);
            if (block != null) return new ServiceResult { ok = false, message = block };
            double days = System.Math.Max(1, System.Math.Round(((f.hirePaidTo ?? s.time) - f.hiredAt.Value) / DAY_SIM_SECONDS));
            Maintenance.TakeOffFleet(s, f);
            StaffSystem.SyncRoster(s);
            string msg = $"{f.id} went back to the hire company after {Format.Plural(days, "day")} ({Format.FmtMoney(days * HIRE.perDay)} in hire).";
            Helpers.Record(ctx, NotificationSeverity.info, $"{f.id} handed back", msg, null, NotificationLink.upgrades);
            return new ServiceResult { ok = true, message = msg };
        }

        /// <summary>What a day of hire with an operator on every shift comes to here (the hire, its running cost and the wages).</summary>
        public static double DayCost(GameState s)
        {
            double wages = s.staffing?.roster?.autoCrew == true ? UiModel.UpgradeCosts.RoleOnEveryShift(s, StaffRole.@operator) : 0;
            return JsMath.Round(HIRE.perDay + Business.ForkliftPerHour(s) * 24 + wages);
        }
    }
}
