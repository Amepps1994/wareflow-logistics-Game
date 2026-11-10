using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Systems
{
    public sealed class ServiceResult
    {
        public bool ok;
        public string message;
    }

    /// <summary>
    /// Preventive forklift service (the original `systems/maintenance.ts`): the player sends a forklift for a service
    /// now, or books one for tonight at the night rate. While in service it is off the floor the way a broken-down one is
    /// (brokenUntil). For SERVICE.coverHours after the service, a breakdown that falls on it is caught SERVICE.catchShare
    /// of the time. Whether a fault is caught is drawn from the service's own random stream (MaintenanceRecord.rng), never
    /// the game's: a game in which nobody books a service draws nothing new and plays exactly as before.
    /// </summary>
    public static class Maintenance
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        public static MaintenanceRecord EmptyMaintenance(int seed = 1) => new MaintenanceRecord { rng = seed ^ 0x5e2d1ce, log = new List<MaintenanceEntry>() };

        /// <summary>One draw from the service's own stream (mulberry32, like the game's).</summary>
        static double ServiceRandom(MaintenanceRecord m)
        {
            int r = m.rng;
            double v = Rng.Next(ref r);
            m.rng = r;
            return v;
        }

        static void Log(GameState s, MaintenanceEntry entry)
        {
            var m = s.maintenance ??= EmptyMaintenance(s.seed);
            m.log.Add(entry);
            if (m.log.Count > SERVICE.logSize) m.log.RemoveRange(0, m.log.Count - SERVICE.logSize);
        }

        /// <summary>One draw from the service's own stream, for the other checks on the fleet (a pre-use check's find: PreUseCheck).</summary>
        public static double Draw(GameState s) => ServiceRandom(s.maintenance ??= EmptyMaintenance(s.seed));

        /// <summary>A worn part found and replaced at a pre-use check (PreUseCheck), in the log.</summary>
        public static void LogFound(GameState s, Forklift f, double cost) =>
            Log(s, new MaintenanceEntry { at = s.time, forkliftId = f.id, kind = MaintenanceKind.found, cost = cost });

        public static bool InService(GameState s, Forklift f) => (f.serviceUntil ?? double.NegativeInfinity) > s.time;

        /// <summary>Is a fault on this forklift covered by a recent service?</summary>
        public static bool ServiceCovers(GameState s, Forklift f) =>
            f.servicedAt != null && s.time - f.servicedAt.Value <= SERVICE.coverHours * 60 * MIN && s.time >= f.servicedAt.Value;

        /// <summary>A breakdown about to fall on this forklift: is it caught by its last service? (Draws only when it is covered.)</summary>
        public static bool FaultCaught(SimContext ctx, Forklift f)
        {
            var s = ctx.s;
            if (!ServiceCovers(s, f)) return false;
            var m = s.maintenance ??= EmptyMaintenance(s.seed);
            if (ServiceRandom(m) >= SERVICE.catchShare) return false;
            Log(s, new MaintenanceEntry { at = s.time, forkliftId = f.id, kind = MaintenanceKind.caught, cost = 0 });
            Helpers.Record(ctx, NotificationSeverity.success, $"{f.id}: a fault caught at its service", $"A worn hydraulic seal was replaced before it failed. Its service covers it until {Format.ClockString(f.servicedAt.Value + SERVICE.coverHours * 60 * MIN)}.", new EntityRef(EntityKind.forklift, f.id));
            return true;
        }

        /// <summary>The next start of the night service window (SERVICE.nightHour), or now if it is already night before the day shift.</summary>
        public static double NextNight(GameState s)
        {
            double h = Format.HourOf(s.time);
            if (h >= SERVICE.nightHour || h < SHIFT_START_HOUR - 2) return s.time;
            return s.time + (SERVICE.nightHour - h) * 60 * MIN;
        }

        /// <summary>Why this forklift cannot start a service right now, or null.</summary>
        public static string ServiceBlock(GameState s, Forklift f)
        {
            if (f == null) return "Unknown forklift.";
            if (InService(s, f)) return $"{f.id} is in service until {Format.ClockString(f.serviceUntil.Value)}.";
            if (f.brokenUntil > s.time) return $"{f.id} is broken down: it is repaired first.";
            if (!string.IsNullOrEmpty(f.carried)) return $"{f.id} is carrying a pallet: book its service for tonight, or wait until it sets it down.";
            if (!string.IsNullOrEmpty(f.taskId)) return $"{f.id} is on a job: book its service for tonight, or wait until it is free.";
            if (f.locks.Count > 0 || !string.IsNullOrEmpty(f.waitingFor)) return $"{f.id} is in a lane: book its service for tonight, or wait until it is out.";
            return null;
        }

        /// <summary>Take a free forklift off the floor for its service, now.</summary>
        static void StartService(SimContext ctx, Forklift f)
        {
            var s = ctx.s;
            double until = s.time + SERVICE.minutes * MIN;
            f.serviceUntil = until;
            f.brokenUntil = until;
            f.servicedAt = until;
            f.serviceAt = null;
            // a service puts its wear back to nothing (WEAR)
            f.serviceBusy = f.busyTime;
            if (!string.IsNullOrEmpty(f.chargerId)) TaskSystem.LeaveCharger(s, f);
            f.chargeAfterJob = false;
            // a parking trip cut short: it parks again afterwards (one already standing in its bay keeps it)
            if (f.steps.Count > 0) f.parkedAt = null;
            TaskSystem.DropLocks(ctx, f);
            f.steps = new List<ForkliftStep>();
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.speed = 0;
        }

        /// <summary>Service a forklift now (it must be free), or book it for tonight at the night rate.</summary>
        public static ServiceResult ServiceForklift(SimContext ctx, string id, bool tonight)
        {
            var s = ctx.s;
            var f = s.forklifts[id];
            if (f == null) return new ServiceResult { ok = false, message = "Unknown forklift." };
            if (InService(s, f)) return new ServiceResult { ok = false, message = $"{f.id} is in service until {Format.ClockString(f.serviceUntil.Value)}." };
            if (tonight)
            {
                if (f.serviceAt != null) return new ServiceResult { ok = false, message = $"{f.id}'s service is already booked for {Format.ClockString(f.serviceAt.Value)}." };
                f.serviceAt = NextNight(s);
                Log(s, new MaintenanceEntry { at = s.time, forkliftId = f.id, kind = MaintenanceKind.booked, cost = 0 });
                return new ServiceResult { ok = true, message = $"{f.id}'s service is booked from {Format.ClockString(f.serviceAt.Value)}, when it is free (${Js.S(SERVICE.feeNight)}, paid when it starts)." };
            }
            string block = ServiceBlock(s, f) ?? Blockers.CreditBlocker(Helpers.CreditLeft(s), SERVICE.feeNow);
            if (block != null) return new ServiceResult { ok = false, message = block };
            Helpers.Spend(ctx, SERVICE.feeNow, $"Service {f.id}", LedgerKind.fee);
            StartService(ctx, f);
            Log(s, new MaintenanceEntry { at = s.time, forkliftId = f.id, kind = MaintenanceKind.serviced, cost = SERVICE.feeNow });
            return new ServiceResult { ok = true, message = $"{f.id} is in service until {Format.ClockString(f.serviceUntil.Value)} (${Js.S(SERVICE.feeNow)})." };
        }

        /// <summary>Call off a booked service (one under way finishes).</summary>
        public static ServiceResult CancelService(SimContext ctx, string id)
        {
            var s = ctx.s;
            var f = s.forklifts[id];
            if (f == null || f.serviceAt == null) return new ServiceResult { ok = false, message = "No service is booked for it." };
            f.serviceAt = null;
            Log(s, new MaintenanceEntry { at = s.time, forkliftId = f.id, kind = MaintenanceKind.cancelled, cost = 0 });
            return new ServiceResult { ok = true, message = $"{f.id}'s service is called off." };
        }

        /// <summary>
        /// Once a sim second: start the night services that are due on forklifts that are free. A booked service whose fee
        /// would pass the credit line is called off instead, and the player told.
        /// </summary>
        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.tick % WEAR_TICKS == WEAR_TICKS / 2) WearCheck(ctx);
            if (s.tick % 30 != 0) return;
            foreach (var f in s.forklifts.Values)
            {
                if (f.serviceAt == null || f.serviceAt.Value > s.time || ServiceBlock(s, f) != null) continue;
                string credit = Blockers.CreditBlocker(Helpers.CreditLeft(s), SERVICE.feeNight);
                if (credit != null)
                {
                    f.serviceAt = null;
                    Log(s, new MaintenanceEntry { at = s.time, forkliftId = f.id, kind = MaintenanceKind.cancelled, cost = 0 });
                    Helpers.Notify(ctx, NotificationSeverity.warning, $"{f.id}'s service called off", credit, new EntityRef(EntityKind.forklift, f.id));
                    continue;
                }
                Helpers.Spend(ctx, SERVICE.feeNight, $"Service {f.id} (night)", LedgerKind.fee);
                StartService(ctx, f);
                Log(s, new MaintenanceEntry { at = s.time, forkliftId = f.id, kind = MaintenanceKind.serviced, cost = SERVICE.feeNight });
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Wear (WEAR)
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Ticks between wear checks: a game hour.</summary>
        const int WEAR_TICKS = 30 * 60 * 6;

        /// <summary>Busy game hours since its last service, or since new.</summary>
        public static double WearHours(Forklift f) => Math.Max(0, f.busyTime - (f.serviceBusy ?? 0)) / (60 * MIN);

        /// <summary>Game days since it joined the fleet.</summary>
        public static double AgeDays(Forklift f) => f.totalTime / DAY_SIM_SECONDS;

        /// <summary>The chance a game hour of a worn part failing on it now (0 short of both onsets).</summary>
        public static double WearHazard(Forklift f)
        {
            // the hire company keeps its own forklifts serviced (Config.Hire)
            if (f.hiredAt != null) return 0;
            double worn = Math.Max(0, WearHours(f) - WEAR.onsetHours) / 10 * WEAR.perTenHours;
            double old = Math.Max(0, AgeDays(f) - WEAR.ageOnsetDays) * WEAR.perAgeDay;
            return Math.Min(WEAR.maxPerHour, worn + old);
        }

        /// <summary>
        /// Once a game hour: a worn forklift (WearHazard above 0) that the breakdown card could pick may have a worn part
        /// fail, drawn from the service's own stream; at most one a check, and none while a decision is open at the site.
        /// </summary>
        public static void WearCheck(SimContext ctx)
        {
            var s = ctx.s;
            if (s.tutorial.active || s.events.Any(e => !e.resolved)) return;
            foreach (var f in s.forklifts.Values)
            {
                double p = WearHazard(f);
                if (p <= 0 || InService(s, f) || !EventSystem.CanBreakDown(s, f)) continue;
                var m = s.maintenance ??= EmptyMaintenance(s.seed);
                if (ServiceRandom(m) >= p) continue;
                Log(s, new MaintenanceEntry { at = s.time, forkliftId = f.id, kind = MaintenanceKind.worn, cost = 0 });
                EventSystem.WearBreakdown(ctx, f, WearHours(f));
                return;
            }
        }

        /// <summary>
        /// What a forklift's panel says about its wear: its busy hours since its service and its age, and how that weighs
        /// on a worn part failing.
        /// </summary>
        public static string WearLine(GameState s, Forklift f)
        {
            double hours = JsMath.Round(WearHours(f));
            double days = Math.Floor(AgeDays(f));
            string since = f.serviceBusy != null ? "since its last service" : "since it was new";
            string age = days >= WEAR.ageOnsetDays ? $" {Js.S(days)} days old: age adds to the chance, which only a new forklift mends." : days >= 1 ? $" {Js.S(days)} day{(days == 1 ? "" : "s")} old." : "";
            string state = hours < WEAR.onsetHours
                ? $"a worn part may fail from {Js.S(WEAR.onsetHours)}"
                : $"a worn part may fail any hour now (about {Js.S(JsMath.Round(WearHazard(f) * 100))}% an hour); a service puts it back to nothing";
            return $"{Js.S(hours)} busy hours {since}: {state}.{age}";
        }

        // -------------------------------------------------------------------------------------------------------------
        // Selling one back (WEAR.resale*)
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>A forklift's number (FL-04 is 4), or 0 for one with none.</summary>
        static int Number(Forklift f) => f?.id != null && f.id.StartsWith("FL-") && int.TryParse(f.id.Substring(3), out int n) ? n : 0;

        /// <summary>What this forklift fetches sold back now: a share of the price it was bought at, less its age and its hours.</summary>
        public static double ResaleValue(GameState s, Forklift f)
        {
            var def = Upgrades.UPGRADE_BY_ID[UpgradeId.buyForklift];
            int level = Math.Max(1, s.upgrades.Get(UpgradeId.buyForklift));
            double bought = Upgrades.UpgradeCost(def, level - 1);
            double share = WEAR.resaleNew - WEAR.resalePerDay * AgeDays(f) - WEAR.resalePerBusyHour * (f.busyTime / (60 * MIN));
            share = Math.Max(WEAR.resaleFloor, Math.Min(WEAR.resaleNew, share));
            return JsMath.Round(bought * share / 50) * 50;
        }

        /// <summary>
        /// Why this forklift cannot be sold back now, or null: only one the site bought, the newest first, and only when it
        /// stands free (no job, nothing aboard its forks, not charging, broken down, in service or in a lane).
        /// </summary>
        public static string SellBlock(GameState s, Forklift f)
        {
            if (f == null) return "Unknown forklift.";
            if (f.hiredAt != null) return $"{f.id} is on hire: hand it back to the hire company instead.";
            if (s.upgrades.Get(UpgradeId.buyForklift) <= 0) return "Only forklifts bought for the site can be sold back: the fleet it opened with stays.";
            // (a forklift on hire is not the site's to sell, so it never counts as the newest bought)
            var newest = s.forklifts.Values.Filter(x => x != null && x.hiredAt == null);
            newest.StableSort((a, b) => Number(b) - Number(a));
            if (newest.Count == 0 || newest[0] != f) return $"{newest.At(0)?.id ?? "The newest"} goes back first: the newest forklift bought is the one sold.";
            if (InService(s, f)) return $"{f.id} is in service until {Format.ClockString(f.serviceUntil.Value)}.";
            if (f.brokenUntil > s.time) return $"{f.id} is broken down: it is repaired first.";
            if (!string.IsNullOrEmpty(f.carried)) return $"{f.id} is carrying a pallet: wait until it sets it down.";
            if (!string.IsNullOrEmpty(f.taskId)) return $"{f.id} is on a job: wait until it is free.";
            if (!string.IsNullOrEmpty(f.chargerId) || f.status == ForkliftStatus.charging) return $"{f.id} is on a charger: wait until it is off.";
            if (f.locks.Count > 0 || !string.IsNullOrEmpty(f.waitingFor)) return $"{f.id} is in a lane: wait until it is out.";
            return null;
        }

        /// <summary>
        /// Sell the forklift back: the site's fleet is one fewer (and the next one bought costs what this one did), the cash
        /// is the company's, its operator goes to another post, and what it held is let go.
        /// </summary>
        /// <summary>
        /// A forklift leaves the site (sold back, or a hired one handed back): its operator steps off (the staff system finds
        /// them another post), and whatever it held, a charger, a lane queue, a job, is let go.
        /// </summary>
        public static void TakeOffFleet(GameState s, Forklift f)
        {
            if (s.staff != null)
            foreach (var m in s.staff.ValuesInPlace)
                if (m.post is PostForklift pf && pf.id == f.id)
                {
                    m.post = null;
                    if (m.status == StaffStatus.working || m.status == StaffStatus.handover) m.status = StaffStatus.idle;
                }
            foreach (var c in s.chargers.ValuesInPlace) if (c.forkliftId == f.id) c.forkliftId = null;
            foreach (var queue in s.lockQueue.ValuesInPlace) queue.RemoveAll(x => x == f.id);
            foreach (var other in s.forklifts.ValuesInPlace) if (other.blockedBy == f.id) other.blockedBy = null;
            foreach (var task in s.tasks.ValuesInPlace) if (task.forkliftId == f.id) task.forkliftId = null;
            s.forklifts.Remove(f.id);
        }

        public static ServiceResult SellForklift(SimContext ctx, string id)
        {
            var s = ctx.s;
            var f = s.forklifts[id];
            string block = SellBlock(s, f);
            if (block != null) return new ServiceResult { ok = false, message = block };
            double value = ResaleValue(s, f);
            TakeOffFleet(s, f);
            s.upgrades[UpgradeId.buyForklift] = s.upgrades.Get(UpgradeId.buyForklift) - 1;
            s.economy.cash += value;
            Helpers.AddLedger(ctx, LedgerKind.purchase, value, $"Sold {f.id} back");
            StaffSystem.SyncRoster(s);
            Log(s, new MaintenanceEntry { at = s.time, forkliftId = f.id, kind = MaintenanceKind.sold, cost = -value });
            Helpers.Record(ctx, NotificationSeverity.info, $"{f.id} sold back", $"{Format.FmtMoney(value)} for a forklift {Js.S(Math.Floor(AgeDays(f)))} days old with {Js.S(JsMath.Round(f.busyTime / (60 * MIN)))} busy hours.", null, NotificationLink.upgrades);
            return new ServiceResult { ok = true, message = $"{f.id} sold back for {Format.FmtMoney(value)}." };
        }

        /// <summary>Worn past the point the panel flags it (WEAR.wornHours past the onset, or old).</summary>
        public static bool Worn(Forklift f) => WearHours(f) >= WEAR.onsetHours + WEAR.wornHours || AgeDays(f) >= WEAR.ageOnsetDays;

        /// <summary>What a forklift's panel says about its service: under way, booked, covered, or due.</summary>
        public static string ServiceLine(GameState s, Forklift f)
        {
            if (InService(s, f)) return $"In service until {Format.ClockString(f.serviceUntil.Value)}.";
            if (f.serviceAt != null) return $"Service booked from {Format.ClockString(f.serviceAt.Value)}, when it is free.";
            if (ServiceCovers(s, f))
            {
                double left = JsMath.Round(Format.GameMinutes(f.servicedAt.Value + SERVICE.coverHours * 60 * MIN - s.time) / 60);
                return $"Serviced: about half of its faults are caught for another {Js.S(left)} h.";
            }
            return "No service in the last two days: a fault stops it as it comes.";
        }
    }
}
