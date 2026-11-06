using System;
using System.Collections.Generic;
using System.Linq;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// A read-only snapshot of one site, for tracing a quiet or stuck spell (the original scripts/lib/nightTrace.ts, the
    /// career check's `--trace`): what is booked and when, the trucks by where they stand, each door, the outbound orders
    /// with their leave-by times and stock, the waiting jobs and why they wait, the forklifts, the staff on each role, and
    /// the day's completions. It reads the state and changes nothing, so a traced run plays exactly as an untraced one.
    /// </summary>
    public static class NightTrace
    {
        static readonly Dictionary<TruckStatus, string> WHERE = new Dictionary<TruckStatus, string>
        {
            [TruckStatus.scheduled] = "booked",
            [TruckStatus.delayed] = "booked",
            [TruckStatus.approaching] = "road",
            [TruckStatus.waitingAtGate] = "gate",
            [TruckStatus.queued] = "yard",
            [TruckStatus.movingToDock] = "toDoor",
            [TruckStatus.docking] = "toDoor",
            [TruckStatus.loading] = "door",
            [TruckStatus.unloading] = "door",
            [TruckStatus.waiting] = "doorWait",
            [TruckStatus.leaving] = "leaving",
        };

        static string Where(TruckStatus st) => WHERE.TryGetValue(st, out var w) ? w : st.ToString();

        /// <summary>Game minutes from now to sim time `t` (negative: already passed).</summary>
        static string MinsTo(GameState s, double t) => Js.S(JsMath.Round(Format.GameMinutes(t - s.time)));

        /// <summary>The completion counters the career check watches: orders delivered plus trucks finished at a door today.</summary>
        public static int Completions(GameState s) => s.progress.shipmentsCompleted + s.metrics.outboundTrucksToday + s.metrics.inboundTrucksToday;

        /// <summary>`Object.entries(o).sort()`: by "key,count" as text.</summary>
        static IEnumerable<KeyValuePair<string, int>> SortedEntries(Dictionary<string, int> o) => o.ToList().Sorted((a, b) => string.CompareOrdinal($"{a.Key},{a.Value}", $"{b.Key},{b.Value}"));

        public static List<string> Snapshot(GameState s)
        {
            var o = new List<string>();
            string head = $"{Format.ClockString(s.time)} d{s.day}";
            // bookings: when each contract books its next delivery and order
            var booked = s.contracts.active.Values
                .Filter(c => c.status == ContractStatus.active)
                .Select(c => $"{c.id} in {MinsTo(s, c.nextInAt)}m out {MinsTo(s, c.nextOutAt)}m ({Js.S(c.terms.inPerDay)}/{Js.S(c.terms.outPerDay)} a day)")
                .ToList();
            o.Add($"{head} bookings: {(booked.Count > 0 ? string.Join("; ", booked) : "no contracts")}");
            // trucks by where they are, per direction
            var by = new Dictionary<string, int>();
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (t.status == TruckStatus.inTransit || t.status == TruckStatus.completed) continue;
                string k = $"{(t.direction == TruckDirection.inbound ? "in" : "out")}:{(t.spawned ? Where(t.status) : "booked")}";
                by[k] = by.Get(k) + 1;
            }
            var trucks = SortedEntries(by).Select(kv => $"{kv.Key} {kv.Value}").ToList();
            o.Add($"  trucks: {(trucks.Count > 0 ? string.Join(", ", trucks) : "none")}");
            // trucks running late on the road (a traffic event or the weather pushed their arrival back)
            var late = s.trucks.Values.Filter(t => !t.spawned && (t.delayMinutes > 0 || (t.weatherMinutes ?? 0) > 0));
            if (late.Count > 0) o.Add($"  late on the road: {string.Join("; ", late.Select(t => $"{t.id} {t.direction} due in {MinsTo(s, t.eta)}m (+{Js.S(t.delayMinutes)}m traffic, +{Js.S(t.weatherMinutes ?? 0)}m weather)"))}");
            // each door
            var doors = s.docks.Values.Sorted((a, b) => a.number - b.number).Select(d =>
            {
                var t = !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
                string mode = d.conveyor == DockConveyor.fitted ? "in+belt" : d.mode.ToString();
                string at = t != null ? $"{t.id} {t.direction} {t.status}{(t.waitCause != null ? $"({t.waitCause})" : "")}" : "free";
                return $"D{d.number} {mode} {d.status} {at}{(d.queue.Count > 0 ? $" q{d.queue.Count}" : "")}";
            });
            o.Add($"  doors: {string.Join(" | ", doors)}");
            // outbound orders on site or due, with what they still need
            var orders = s.shipments.Values
                .Filter(sh => sh.type == ShipmentType.outbound && sh.status != ShipmentStatus.inTransit && sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled)
                .Select(sh =>
                {
                    var t = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
                    return $"{sh.id} leave-by {MinsTo(s, Helpers.LeaveBy(sh))}m picked {sh.picked}/{sh.totalPallets} loaded {sh.loaded} short {sh.@short} truck {(t != null ? (t.spawned ? Where(t.status) : "booked") : "-")}";
                })
                .ToList();
            o.Add($"  orders: {(orders.Count > 0 ? string.Join("; ", orders) : "none")}");
            var deliveries = s.shipments.Values.Filter(sh => sh.type == ShipmentType.inbound && sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled);
            o.Add($"  deliveries open: {deliveries.Count}{(deliveries.Count > 0 ? $" ({string.Join("; ", deliveries.Select(sh => $"{sh.id} eta {MinsTo(s, sh.eta)}m {sh.picked}/{sh.totalPallets}"))})" : "")}");
            // jobs waiting, by why, and the oldest
            var pending = s.tasks.Values.Filter(k => k.status == TaskStatus.pending);
            var why = new Dictionary<string, int>();
            foreach (var k in pending)
            {
                string w = !string.IsNullOrEmpty(k.heldBy) ? $"held:{k.heldBy}" : !string.IsNullOrEmpty(k.blockedReason) ? $"blocked:{(k.blockedReason.Length > 40 ? k.blockedReason.Substring(0, 40) : k.blockedReason)}" : "free";
                string key = $"{k.type} {w}";
                why[key] = why.Get(key) + 1;
            }
            double oldest = 0;
            foreach (var k in pending) oldest = Math.Max(oldest, s.time - k.createdAt);
            int active = s.tasks.CountWhere(k => k.status == TaskStatus.active);
            o.Add($"  jobs: {active} under way, {pending.Count} waiting{(pending.Count > 0 ? $" (oldest {Js.S(JsMath.Round(Format.GameMinutes(oldest)))}m: {string.Join(", ", why.Select(kv => $"{kv.Key} {kv.Value}"))})" : "")}");
            // the fleet
            var fl = s.forklifts.Values.Select(f =>
            {
                string job = !string.IsNullOrEmpty(f.taskId) ? (s.tasks[f.taskId] != null ? s.tasks[f.taskId].type.ToString() : "?") : "-";
                var bits = new List<string> { $"{f.id} {f.status} {Js.S(JsMath.Round(f.battery))}%", !string.IsNullOrEmpty(f.chargerId) ? $"on {f.chargerId}" : "", $"job {job}", StaffSystem.Crewed(s, f) ? "crewed" : "no crew" };
                if (f.brokenUntil > s.time) bits.Add("broken");
                if (!string.IsNullOrEmpty(f.waitingFor)) bits.Add($"waits {f.waitingFor}");
                return string.Join(" ", bits.Where(b => b.Length > 0));
            });
            o.Add($"  forklifts: {string.Join(" | ", fl)}");
            // staff by role on site
            var roles = new Dictionary<string, int>();
            foreach (var m in s.staff.ValuesInPlace)
                if (m.status != StaffStatus.offsite) roles[$"{m.role} {m.status}"] = roles.Get($"{m.role} {m.status}") + 1;
            var staff = SortedEntries(roles).Select(kv => $"{kv.Key} {kv.Value}").ToList();
            o.Add($"  staff: {(staff.Count > 0 ? string.Join(", ", staff) : "none on site")}");
            o.Add($"  done: orders delivered {s.progress.shipmentsCompleted}, trucks finished today in {s.metrics.inboundTrucksToday} out {s.metrics.outboundTrucksToday}; late today {s.metrics.lateToday}; reputation {Js.Fixed(s.reputation, 1)}; stock pallets {s.pallets.CountWhere(p => p.loc is PalletInSlot)}");
            return o;
        }
    }
}
