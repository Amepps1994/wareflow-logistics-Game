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
