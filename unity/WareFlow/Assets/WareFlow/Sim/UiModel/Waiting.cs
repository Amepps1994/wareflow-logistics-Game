using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.UiModel
{
    public enum WaitKind { broken, crew, charger, lane, junction, traffic, ring, held, breakdownAhead, crewAhead }

    public sealed class WaitReason
    {
        /// <summary>Null for a dock's reason (which has no kind of its own).</summary>
        public WaitKind? kind;
        public Tone tone;
        /// <summary>What it waits for, in a line.</summary>
        public string title;
        /// <summary>What that holds up, and when it should clear.</summary>
        public string detail;
        /// <summary>What the player can do about it now ('' when it clears by itself).</summary>
        public string action;
        /// <summary>The forklift at the root of it, to link to (not the forklift itself).</summary>
        public EntityRef cause;
    }

    /// <summary>
    /// Why a forklift is standing still, in a sentence a player can act on (the original `ui-model/waiting.ts`): what it
    /// waits for (a lane, the junction, the one in front, a charger, a crew, a repair), what that holds up, and what can be
    /// done about it now. Read from the simulation's own state; nothing here changes it.
    /// </summary>
    public static class Waiting
    {
        enum Stuck { broken, crew, held }

        /// <summary>"Dock 2's lane", "aisle A1", "the charging lane".</summary>
        public static string LaneTitle(string zone)
        {
            if (zone.StartsWith("dock:", StringComparison.Ordinal)) return $"Dock {Describe.Slice(zone, 6)}'s lane";
            if (zone.StartsWith("aisle:", StringComparison.Ordinal)) return $"aisle {Describe.Slice(zone, 7)}";
            if (zone == "cold") return "the cold room";
            if (zone == "hazard") return "the hazard cage";
            if (zone == "chargelane") return "the charging lane";
            if (zone == "sort") return "the sorting area";
            if (zone == "sort2") return "the sorting area's east lane";
            if (zone == "hold") return "the holding strip";
            return zone;
        }

        /// <summary>The lanes whose mouths a junction box on the cross aisle serves ("Dock 2 and aisle A2").</summary>
        public static string JunctionTitle(SiteLayout L, string boxId)
        {
            double x = double.TryParse(Describe.Slice(boxId, 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
            var names = new List<string>();
            foreach (var m in NavGraph.Mouths(L))
            {
                if (!(Math.Abs(m.x - x) < 1.6)) continue;
                string n = LaneTitle(m.zone).Replace("'s lane", "");
                if (!names.Contains(n)) names.Add(n);
            }
            return names.Count > 0 ? $"the junction by {string.Join(" and ", names)}" : "the junction";
        }

        /// <summary>Will this forklift stay where it is until something is done (or a repair runs its course)?</summary>
        static Stuck? StuckKind(GameState s, Forklift o)
        {
            if (o.brokenUntil > s.time) return Stuck.broken;
            if (!StaffSystem.Crewed(s, o)) return Stuck.crew;
            if (TaskSystem.HoldingPosition(o) && string.IsNullOrEmpty(o.taskId) && o.steps.Count == 0) return Stuck.held;
            return null;
        }

        /// <summary>
        /// The forklift at the head of the line `f` waits in: following who blocks whom on the aisle and who holds the lane
        /// each one queues for. `ring` when the line comes back round to itself.
        /// </summary>
        public static (Forklift head, bool ring, int depth) HeadOfLine(GameState s, Forklift f)
        {
            var seen = new HashSet<string> { f.id };
            var cur = f;
            for (int k = 0; k < 10; k++)
            {
                string next = null;
                if (!string.IsNullOrEmpty(cur.waitingFor)) next = s.locks[cur.waitingFor];
                else if (cur.speed < 0.05 && !string.IsNullOrEmpty(cur.blockedBy)) next = cur.blockedBy;
                var o = !string.IsNullOrEmpty(next) ? s.forklifts[next] : null;
                if (o == null || o == cur) return (cur, false, k);
                if (seen.Contains(o.id)) return (o, true, k + 1);
                seen.Add(o.id);
                cur = o;
                if (StuckKind(s, cur) != null) return (cur, false, k + 1);
            }
            return (cur, true, 10);
        }

        static bool BreakdownCard(GameState s, string forkliftId) => s.events.Any(e => !e.resolved && e.kind == EventKind.forkliftBreakdown && e.data.forkliftId == forkliftId);

        /// <summary>What a forklift held up behind `head` (broken down, uncrewed or held for the player) can be told.</summary>
        static WaitReason StuckAhead(GameState s, Forklift head, Stuck kind, string title, EntityRef cause)
        {
            bool card = BreakdownCard(s, head.id);
            // off the floor for the service the player booked, where it stopped: nothing to repair
            if (kind == Stuck.broken && Maintenance.InService(s, head))
                return new WaitReason { kind = WaitKind.breakdownAhead, tone = Tone.info, title = title, cause = cause, detail = $"{head.id} stopped in its way for its service and is back on the floor at {Format.ClockString(head.brokenUntil)}. It goes round when the other lane is clear.", action = "" };
            if (kind == Stuck.broken)
                return new WaitReason
                {
                    kind = WaitKind.breakdownAhead, tone = Tone.warn, title = title, cause = cause,
                    detail = $"{head.id} has broken down in its way and is back in service at {Format.ClockString(head.brokenUntil)}. It goes round when the other lane is clear.",
                    action = card ? $"Repair {head.id} now from its breakdown card (${Format.FmtInt(EventSystem.BreakdownRepairCost(s, head.id))}) to clear the way sooner." : "",
                };
            if (kind == Stuck.crew)
                return new WaitReason { kind = WaitKind.crewAhead, tone = Tone.warn, title = title, cause = cause, detail = $"{head.id} has nobody aboard, so it stays where it is.", action = $"Put an operator on {head.id} for this shift in the Staff tab." };
            return new WaitReason
            {
                kind = WaitKind.held, tone = Tone.info, title = title, cause = cause,
                detail = $"{head.id} is holding position for your orders. It makes way for traffic when it can.",
                action = $"Send {head.id} back to automatic work (Resume in its panel) to free the spot.",
            };
        }

        /// <summary>Why `f` is waiting, or null when it is working, driving or simply idle with nothing to do.</summary>
        public static WaitReason ForkliftWait(GameState s, Forklift f, double patience = 4)
        {
            var L = GetLayout(s);
            // a service starts only on a free forklift: no fault, and no job of its own handed on
            if (Maintenance.InService(s, f))
                return new WaitReason { kind = WaitKind.broken, tone = Tone.info, title = "In service", detail = $"Its preventive service ends at {Format.ClockString(f.brokenUntil)}; it takes no work until then.", action = "", cause = null };
            if (f.brokenUntil > s.time)
            {
                bool card = BreakdownCard(s, f.id);
                return new WaitReason
                {
                    kind = WaitKind.broken, tone = Tone.bad, title = "Broken down",
                    detail = $"A hydraulic fault: back in service at {Format.ClockString(f.brokenUntil)}. Its job has gone back to the others.",
                    action = card ? $"Repair now from the breakdown card (${Format.FmtInt(EventSystem.BreakdownRepairCost(s, f.id))}) to have it back sooner." : "",
                    cause = null,
                };
            }
            if (!StaffSystem.Crewed(s, f))
                return new WaitReason { kind = WaitKind.crew, tone = Tone.warn, title = "Nobody aboard", detail = "Without an operator on this shift it stays parked and takes no work.", action = "Add a forklift operator for this shift in the Staff tab.", cause = null };
            if (f.chargeAfterJobSet && string.IsNullOrEmpty(f.taskId) && string.IsNullOrEmpty(f.chargerId))
            {
                int total = s.chargers.Count;
                return new WaitReason
                {
                    kind = WaitKind.charger, tone = Tone.warn, title = "Waiting for a free charger",
                    detail = $"All {total} charger{(total == 1 ? " is" : "s are")} in use, and its battery is at {Js.S(JsMath.Round(f.battery))}%.",
                    action = "The fast charger (Upgrades) shortens every charge, so chargers come free sooner.",
                    cause = null,
                };
            }
            bool queued = f.status == ForkliftStatus.queued && !string.IsNullOrEmpty(f.waitingFor);
            bool blocked = f.status == ForkliftStatus.blocked && f.blockedFor > patience;
            if (!queued && !blocked) return null;
            var (head, ring, depth) = HeadOfLine(s, f);
            var headStuck = head != f ? StuckKind(s, head) : null;
            if (queued)
            {
                string zone = f.waitingFor;
                string lockedBy = s.locks[zone];
                var holder = !string.IsNullOrEmpty(lockedBy) ? s.forklifts[lockedBy] : null;
                var line = s.lockQueue[zone] ?? new List<string>();
                var ahead = line.Filter(id => id != f.id && s.forklifts[id]?.waitingFor == zone);
                int mine = line.IndexOf(f.id);
                int before = mine < 0 ? ahead.Count : ahead.Count(id => line.IndexOf(id) < mine);
                string title = $"Waiting for {LaneTitle(zone)}";
                if (holder != null && headStuck != null && head == holder) return StuckAhead(s, holder, headStuck.Value, title, new EntityRef(EntityKind.forklift, holder.id));
                string inside = holder != null ? $"{holder.id} is working in it, and only one forklift fits in a lane at a time." : "The lane is about to come free.";
                string more = before > 0 ? $" {before} more {(before == 1 ? "is" : "are")} ahead of it in line." : "";
                // a line for one door: more forklifts sent to its work than its lane takes
                bool crowd = before >= 1 && zone.StartsWith("dock:", StringComparison.Ordinal) && s.settings.forkliftsPerDoor != 1;
                return new WaitReason
                {
                    kind = WaitKind.lane, tone = Tone.info, title = title,
                    detail = $"{inside}{more}",
                    action = crowd ? "Forklifts queue for this door: set Forklifts per door to One (Settings, Operations) to send the spare ones to other work." : "",
                    cause = holder != null ? new EntityRef(EntityKind.forklift, holder.id) : null,
                };
            }
            // held up on the cross aisle
            double secs = JsMath.Round(f.blockedFor);
            if (headStuck != null) return StuckAhead(s, head, headStuck.Value, $"Held up for {Js.S(secs)} s", new EntityRef(EntityKind.forklift, head.id));
            if (ring)
                return new WaitReason
                {
                    kind = WaitKind.ring, tone = Tone.warn, title = $"Held up for {Js.S(secs)} s",
                    detail = $"Forklifts are waiting on each other{(f.junctionWait != null ? $" at {JunctionTitle(L, f.junctionWait.box)}" : "")}; one gives way within a few seconds.",
                    action = "",
                    cause = new EntityRef(EntityKind.forklift, head.id),
                };
            var by = !string.IsNullOrEmpty(f.blockedBy) ? s.forklifts[f.blockedBy] : null;
            if (f.junctionWait != null)
                return new WaitReason
                {
                    kind = WaitKind.junction, tone = Tone.info, title = $"Giving way at {JunctionTitle(L, f.junctionWait.box)}",
                    detail = by != null ? $"{by.id} has the right of way through it; it goes once that one is through." : "It goes once the junction is clear.",
                    action = "",
                    cause = by != null ? new EntityRef(EntityKind.forklift, by.id) : null,
                };
            return new WaitReason
            {
                kind = WaitKind.traffic, tone = Tone.info, title = $"Held up for {Js.S(secs)} s",
                detail = by != null ? $"Behind {by.id}{(depth > 1 && head != by ? $", in a line led by {head.id}" : "")}; it drives on once the way ahead clears." : "It drives on once the way ahead clears.",
                action = "",
                cause = by != null ? new EntityRef(EntityKind.forklift, (depth > 1 ? head : by).id) : null,
            };
        }

        static string LowerFirst(string t) => string.IsNullOrEmpty(t) ? t : char.ToLowerInvariant(t[0]) + t.Substring(1);

        /// <summary>
        /// Why the truck at a dock is not getting on: a forklift working its load that is itself held up, its jobs held back
        /// by where they would go, or waiting for a free forklift. Null when the door is working, empty or served by a conveyor crew.
        /// </summary>
        public static WaitReason DockWait(GameState s, string dockId)
        {
            var d = s.docks[dockId];
            var t = d != null && !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
            if (d == null || t == null || t.assignedDock != dockId || d.conveyor == DockConveyor.fitted) return null;
            if (t.status != TruckStatus.loading && t.status != TruckStatus.unloading && t.status != TruckStatus.waiting) return null;
            var tasks = s.tasks.Values.Filter(k => k.truckId == t.id);
            foreach (var k in tasks)
            {
                var f = k.status == TaskStatus.active && !string.IsNullOrEmpty(k.forkliftId) ? s.forklifts[k.forkliftId] : null;
                var w = f != null ? ForkliftWait(s, f) : null;
                if (f != null && w != null) return new WaitReason { title = $"{f.id}, on this truck's load: {LowerFirst(w.title)}", detail = w.detail, action = w.action, tone = w.tone, cause = new EntityRef(EntityKind.forklift, f.id) };
            }
            var pending = tasks.Filter(k => k.status == TaskStatus.pending);
            // its jobs wait in the list for a lane that has all the forklifts it takes, or is shut by a breakdown
            var lane = pending.FindFirst(k => !string.IsNullOrEmpty(k.heldBy));
            if (lane != null)
            {
                string holderId = s.locks[lane.heldBy];
                var holder = !string.IsNullOrEmpty(holderId) ? s.forklifts[holderId] : null;
                bool broken = holder != null && holder.brokenUntil > s.time;
                bool card = broken && BreakdownCard(s, holder.id);
                bool conveyor = lane.heldBy == "sort" && d.conveyor == null && t.direction == TruckDirection.inbound;
                return new WaitReason
                {
                    title = $"Waiting for {LaneTitle(lane.heldBy)}",
                    detail = $"{lane.blockedReason}.",
                    action = card
                        ? $"Repair {holder.id} now from its breakdown card (${Format.FmtInt(EventSystem.BreakdownRepairCost(s, holder.id))}) to open it sooner."
                        : conveyor
                            ? $"A conveyor at Dock {d.number} (its panel) would take this door's deliveries to the sort lanes without a forklift."
                            : "",
                    tone = broken ? Tone.warn : Tone.info,
                    cause = holder != null ? new EntityRef(EntityKind.forklift, holder.id) : null,
                };
            }
            var held = pending.FindFirst(k => !string.IsNullOrEmpty(k.blockedReason));
            if (held != null) return new WaitReason { title = "This truck's load is held up", detail = $"{held.blockedReason}.", action = "", tone = Tone.warn, cause = null };
            if (pending.Count > 0 && !tasks.Any(k => k.status == TaskStatus.active))
            {
                var fleet = s.forklifts.Values;
                int free = fleet.Count(f => string.IsNullOrEmpty(f.taskId) && f.brokenUntil <= s.time && StaffSystem.Crewed(s, f));
                return new WaitReason
                {
                    title = "Waiting for a forklift",
                    detail = free > 0 ? $"{free} forklift{(free == 1 ? " is" : "s are")} free and on the way to this work." : $"All {fleet.Count} forklift{(fleet.Count == 1 ? " is" : "s are")} busy with other work; this truck's pallets are next in line by priority.",
                    action = free > 0 || t.priority ? "" : "Prioritize the truck (its panel) to have its pallets taken first.",
                    tone = free > 0 ? Tone.info : Tone.warn,
                    cause = null,
                };
            }
            return null;
        }
    }
}
