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
            // parked while its operator has their rest break (StaffBreaks): they take it back when it ends
            var resting = StaffSystem.OnBreakFrom(s, f);
            if (resting != null)
                return new WaitReason { kind = WaitKind.crew, tone = Tone.info, title = "Operator on a rest break", detail = $"{resting.name} parked it for their break and takes it back at {Format.ClockString(resting.restUntil.Value)}; a spare operator of the shift may take it over meanwhile.", action = "", cause = null };
            if (!StaffSystem.Crewed(s, f))
                return new WaitReason { kind = WaitKind.crew, tone = Tone.warn, title = "Nobody aboard", detail = "Without an operator on this shift it stays parked and takes no work.", action = "Add a forklift operator for this shift in the Staff tab.", cause = null };
            // its operator's walk-round before the shift's first job (PreUseCheck)
            if (PreUseCheck.Checking(s, f) && string.IsNullOrEmpty(f.taskId))
                return new WaitReason { kind = WaitKind.held, tone = Tone.info, title = "Pre-use check", detail = $"Its operator is checking the forks, chains, tyres, hydraulics, brakes, horn, lights and battery before the shift's first job, until {Format.ClockString(f.checkUntil.Value)}.", action = "", cause = null };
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
        /// by where they would go, or why the dispatcher has given none of them a forklift yet (NotTaken). Null when the door
        /// is working, empty or served by a conveyor crew.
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
            // none of its jobs has a forklift and nothing above holds them back: what the dispatcher's own checks say
            if (pending.Count > 0 && !tasks.Any(k => k.status == TaskStatus.active)) return NotTaken(s, t, pending);
            return null;
        }

        static string UpperFirst(string t) => string.IsNullOrEmpty(t) ? t : char.ToUpperInvariant(t[0]) + t.Substring(1);

        /// <summary>A job in a few words, for a sentence: "unloading PAL-1195", "loading PAL-1031".</summary>
        static string JobName(Task k)
        {
            string verb;
            switch (k.type)
            {
                case TaskType.unload: verb = "unloading"; break;
                case TaskType.load: verb = "loading"; break;
                case TaskType.pick: verb = "picking"; break;
                case TaskType.putaway: verb = "putting away"; break;
                case TaskType.recount: verb = "recounting"; break;
                default: verb = "moving"; break;
            }
            return string.IsNullOrEmpty(k.palletId) ? $"{verb} its next pallet" : $"{verb} {k.palletId}";
        }

        /// <summary>"FL-01", "FL-01 and FL-02", "FL-01, FL-02 and FL-03".</summary>
        static string Names(List<string> ids)
        {
            if (ids.Count == 0) return "";
            if (ids.Count == 1) return ids[0];
            return $"{string.Join(", ", ids.GetRange(0, ids.Count - 1))} and {ids[ids.Count - 1]}";
        }

        /// <summary>Why a forklift takes no new job, in the order TaskSystem.ForkliftAvailable checks it (none: it would take one).</summary>
        enum Unavailable { none, service, broken, busy, held, chargeOrdered, crew, shiftEnd, check, flat, charging, low, manoeuvre }

        /// <summary>The battery a forklift on a charger goes back to work at (TaskSystem.ForkliftAvailable).</summary>
        static double BackToWorkAt(Forklift f) => Math.Min(f.chargeTarget != 0 ? f.chargeTarget : FORKLIFT.chargeTarget, 90);

        static Unavailable UnavailableOf(GameState s, Forklift f)
        {
            if (TaskSystem.ForkliftAvailable(s, f)) return Unavailable.none;
            // in TaskSystem.ForkliftAvailable's order
            if (f.brokenUntil > s.time) return Maintenance.InService(s, f) ? Unavailable.service : Unavailable.broken;
            if (f.taskId != null) return Unavailable.busy;
            if (f.manual) return Unavailable.held;
            if (f.chargeAfterJobSet) return Unavailable.chargeOrdered;
            if (!StaffSystem.CanWork(s, f)) return StaffSystem.Crewed(s, f) ? Unavailable.shiftEnd : Unavailable.crew;
            if (PreUseCheck.Checking(s, f)) return Unavailable.check;
            if (f.battery <= FORKLIFT.criticalBattery) return Unavailable.flat;
            if (f.chargerId != null && f.battery < BackToWorkAt(f)) return Unavailable.charging;
            if (f.chargerId == null && f.battery < WarningSystem.ChargeThreshold(s) && s.chargers.Some(c => c.forkliftId == null)) return Unavailable.low;
            // a parking manoeuvre in a lane, a junction it is still driving out of, a jam it is breaking
            return Unavailable.manoeuvre;
        }

        static string UnavailableText(GameState s, Forklift f, Unavailable why)
        {
            string pct = $"{Js.S(JsMath.Round(f.battery))}%";
            switch (why)
            {
                case Unavailable.service: return $"{f.id} is in its service until {Format.ClockString(f.brokenUntil)}";
                case Unavailable.broken: return $"{f.id} has broken down and is back in service at {Format.ClockString(f.brokenUntil)}";
                case Unavailable.busy: return $"{f.id} is on other work";
                case Unavailable.held: return $"{f.id} is holding position for your orders";
                case Unavailable.chargeOrdered: return $"{f.id} charges first, as you ordered";
                case Unavailable.crew:
                {
                    var away = StaffSystem.OnBreakFrom(s, f);
                    return away != null ? $"{f.id} is parked while {away.name.Split(' ')[0]} has their rest break (back at {Format.ClockString(away.restUntil.Value)})" : $"{f.id} has nobody aboard";
                }
                case Unavailable.shiftEnd: return $"{f.id}'s operator is handing over at the end of the shift";
                case Unavailable.check: return $"{f.id}'s operator is doing its pre-use check until {Format.ClockString(f.checkUntil ?? s.time)}";
                case Unavailable.flat: return $"{f.id}'s battery is flat ({pct})";
                case Unavailable.charging: return $"{f.id} is charging ({pct}) and takes work again from {Js.S(BackToWorkAt(f))}%";
                case Unavailable.low: return $"{f.id} is low on battery ({pct}) and charges first";
                default: return $"{f.id} is finishing a manoeuvre";
            }
        }

        /// <summary>
        /// TaskSystem.Assignable and PickupPoint without their writes (Assignable clears and sets blockedReason): may the job
        /// start now as far as its pallet, its truck and its door go?
        /// </summary>
        static bool CouldStart(GameState s, SiteLayout L, Task k)
        {
            var p = k.palletId != null ? s.pallets[k.palletId] : null;
            if (k.palletId != null && p == null) return false;
            if (k.dockId != null && s.docks[k.dockId]?.status == DockStatus.offline) return false;
            var truck = k.truckId != null ? s.trucks[k.truckId] : null;
            switch (k.type)
            {
                case TaskType.unload:
                    if (truck == null || !Helpers.IsDockedStatus(truck) || p == null || !(p.loc is PalletOnTruck)) return false;
                    break;
                case TaskType.load:
                    if (truck == null || !Helpers.IsDockedStatus(truck) || p == null || !(p.loc is PalletInSlot)) return false;
                    break;
                case TaskType.pick:
                case TaskType.putaway:
                case TaskType.move:
                case TaskType.recount:
                    if (!(p != null && p.loc is PalletInSlot ps && L.slots[ps.slotId] != null)) return false;
                    // (a frozen order is picked to the door: ColdChain)
                    if (ColdChain.HoldPick(s, k, p)) return false;
                    break;
                default:
                    return false;
            }
            // where it picks the pallet up: its truck at a door, or its slot
            if (k.from is EndpointTruck et) return s.trucks[et.truckId]?.assignedDock != null;
            if (k.from is EndpointSlot es) return L.slots[es.slotId] != null;
            return false;
        }

        /// <summary>The job of these that dispatch hands out first: the best rank (priority less the door penalty), the older on a tie.</summary>
        static Task FirstInLine(SimContext ctx, List<Task> jobs, Dictionary<string, int> atDock)
        {
            Task best = null;
            double bestRank = 0;
            foreach (var k in jobs)
            {
                string lane = TaskSystem.LaneOf(ctx.s, k);
                double r = TaskSystem.EffectivePriority(ctx, k) - (lane != null ? TaskSystem.LanePenalty(atDock.Get(lane)) : 0);
                if (best == null || r > bestRank || (r == bestRank && k.createdAt < best.createdAt))
                {
                    best = k;
                    bestRank = r;
                }
            }
            return best;
        }

        /// <summary>What a replayed dispatch round (NextRound) found for the truck.</summary>
        sealed class Round
        {
            /// <summary>Jobs handed out by rank before the truck's first job came up.</summary>
            public int ahead;
            /// <summary>The truck's jobs handed a forklift.</summary>
            public int going;
            /// <summary>Another truck's job that took the last place the truck's door has this round (Forklifts per door), or null.</summary>
            public Task doorTakenBy;
            /// <summary>Free forklifts that go back to loading the truck they have just loaded (another one), before any rank.</summary>
            public readonly List<Forklift> relayers = new List<Forklift>();
            public readonly List<string> relayTrucks = new List<string>();
        }

        /// <summary>
        /// The next dispatch round as TaskSystem.Run plays it, read from the state as it is now without changing it: `free`
        /// forklifts (null: as many as it takes, to count the line for the next one to come free), a forklift that has just
        /// loaded a truck first taking that truck's next load ready at the door, then the best-ranked job each time (priority
        /// less the penalty of a door that already has forklifts on its work, the older on a tie), passing over a job at a door
        /// with all the forklifts it takes, one whose pallet is not where it takes it from, one held for a lane or kept back for
        /// want of somewhere to go (as the last round left them: heldBy, blockedReason) and one ordered for a forklift that is
        /// not free. The line is counted up to the truck's first job to come up (handed out or passed over), and no further;
        /// a job of another's that takes the truck's door first is named. It leaves out the lane claims each start adds (the
        /// round after settles those).
        /// </summary>
        static Round NextRound(SimContext ctx, Truck t, List<Forklift> free, Dictionary<string, int> atDock)
        {
            var s = ctx.s;
            var o = new Round();
            var door = new Dictionary<string, int>(atDock);
            // the first job handed to each door this round, to name the one that fills it
            var firstAt = new Dictionary<string, Task>();
            int perDoor = TaskSystem.ForkliftsPerDoor(s);
            int left = free != null ? free.Count : int.MaxValue;
            var pool = free != null ? new List<Forklift>(free) : new List<Forklift>();
            var queue = new List<(Task k, double p, string lane)>();
            foreach (var k in s.tasks.ValuesInPlace)
                if (k.status == TaskStatus.pending) queue.Add((k, TaskSystem.EffectivePriority(ctx, k), TaskSystem.LaneOf(s, k)));
            bool reached = false;
            void Hand(Task job, string lane, bool ranked)
            {
                if (lane != null)
                {
                    door[lane] = door.Get(lane) + 1;
                    if (!firstAt.ContainsKey(lane)) firstAt[lane] = job;
                }
                left--;
                if (job.truckId == t.id) o.going++;
                else if (ranked && !reached) o.ahead++;
            }
            // a forklift that has just loaded a truck keeps loading it, ahead of everything else (no rank, no door cap)
            foreach (var f in new List<Forklift>(pool))
            {
                var lt = !string.IsNullOrEmpty(f.loadingTruck) ? s.trucks[f.loadingTruck] : null;
                if (lt == null || !Helpers.IsDockedStatus(lt) || lt.assignedDock == null) continue;
                int bi = -1;
                for (int i = 0; i < queue.Count; i++)
                {
                    var q = queue[i];
                    if (q.k.type != TaskType.load || !(q.k.to is EndpointTruck qt) || qt.truckId != lt.id) continue;
                    if (q.k.manual && q.k.forkliftId != null && q.k.forkliftId != f.id) continue;
                    if (!CouldStart(s, ctx.L, q.k)) continue;
                    if (bi < 0 || q.p > queue[bi].p || (q.p == queue[bi].p && q.k.createdAt < queue[bi].k.createdAt)) bi = i;
                }
                if (bi < 0) continue;
                Hand(queue[bi].k, queue[bi].lane, false);
                if (lt.id != t.id)
                {
                    o.relayers.Add(f);
                    if (!o.relayTrucks.Contains(lt.id)) o.relayTrucks.Add(lt.id);
                }
                queue.RemoveAt(bi);
                pool.Remove(f);
            }
            double Rank(int i) => queue[i].p - (queue[i].lane != null ? TaskSystem.LanePenalty(door.Get(queue[i].lane)) : 0);
            while (left > 0 && queue.Count > 0)
            {
                int bi = 0;
                for (int i = 1; i < queue.Count; i++)
                {
                    double diff = Rank(i) - Rank(bi);
                    if (diff > 0 || (diff == 0 && queue[i].k.createdAt < queue[bi].k.createdAt)) bi = i;
                }
                var (job, _, lane) = queue[bi];
                queue.RemoveAt(bi);
                bool mineJob = job.truckId == t.id;
                if (lane != null && door.Get(lane) >= perDoor)
                {
                    // the truck's door full: by a job this round handed it ahead of the truck's, or already at the start. Named
                    // only at one forklift a door, where that job alone fills it (at two, the truck's starts when either of two
                    // is through, and the rank or busy wording says it)
                    if (mineJob && !reached && o.going == 0 && perDoor == 1 && firstAt.TryGetValue(lane, out var taker)) o.doorTakenBy = taker;
                    if (mineJob) reached = true;
                    if (mineJob && free == null) break;
                    continue;
                }
                bool passed = !CouldStart(s, ctx.L, job) || !string.IsNullOrEmpty(job.heldBy) || !string.IsNullOrEmpty(job.blockedReason);
                Forklift pin = null;
                if (!passed && job.manual && job.forkliftId != null)
                {
                    pin = pool.FindFirst(f => f.id == job.forkliftId);
                    passed = pin == null;
                }
                if (passed)
                {
                    // the line ends where the truck's first job comes up, whether it goes or not
                    if (mineJob) reached = true;
                    if (mineJob && free == null) break;
                    continue;
                }
                if (pin != null) pool.Remove(pin);
                Hand(job, lane, true);
                if (mineJob) reached = true;
                // counting the line for the next forklift to come free: it ends at the truck's first job
                if (free == null && reached) break;
            }
            return o;
        }

        /// <summary>
        /// Busy forklifts that go back to loading the truck they are loading now, which is not `t`: on finishing a load a
        /// forklift takes that truck's next load ready at the door before any other job (TaskSystem.Run's relay), so these
        /// are not the next to come free for anyone else's work while those loads last. Each ready load takes one forklift,
        /// and which finishes first is not known: a truck counts only when it has a ready load for every forklift loading
        /// it (otherwise the one left over goes to the rank order, and the usual wording holds).
        /// </summary>
        static (List<Forklift> forklifts, List<string> trucks) BusyRelays(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            var loaders = new Dictionary<string, List<Forklift>>();
            var order = new List<string>();
            foreach (var f in s.forklifts.Values)
            {
                var task = !string.IsNullOrEmpty(f.taskId) ? s.tasks[f.taskId] : null;
                if (task == null || task.status != TaskStatus.active || task.type != TaskType.load || !(task.to is EndpointTruck et) || et.truckId == t.id) continue;
                var lt = s.trucks[et.truckId];
                if (lt == null || !Helpers.IsDockedStatus(lt) || lt.assignedDock == null) continue;
                if (!loaders.TryGetValue(lt.id, out var on))
                {
                    on = new List<Forklift>();
                    loaders[lt.id] = on;
                    order.Add(lt.id);
                }
                on.Add(f);
            }
            var forklifts = new List<Forklift>();
            var trucks = new List<string>();
            foreach (var id in order)
            {
                var on = loaders[id];
                int ready = 0;
                foreach (var k in s.tasks.ValuesInPlace)
                    if (k.status == TaskStatus.pending && k.type == TaskType.load && k.to is EndpointTruck kt && kt.truckId == id
                        && !(k.manual && k.forkliftId != null && !on.Exists(f => f.id == k.forkliftId)) && CouldStart(s, ctx.L, k))
                        ready++;
                if (ready < on.Count) continue;
                forklifts.AddRange(on);
                trucks.Add(id);
            }
            return (forklifts, trucks);
        }

        /// <summary>
        /// A docked truck's jobs wait in the list with nothing holding them (no lane, no reason of their own): why the
        /// dispatcher (TaskSystem.Run, a round every 6 ticks) has given none of them a forklift, by its own checks on the state
        /// as it is now. Free forklifts the next round hands its work to (in a moment); its door already having all the
        /// forklifts it takes on its work, or another truck's job taking its last place first (Forklifts per door); a job
        /// ordered for a forklift that is not free; no forklift free, each one's reason named (TaskSystem.ForkliftAvailable)
        /// with the fix that frees one, and the forklifts that go back to loading another truck first; the free ones going to
        /// jobs that rank higher, or back to loading another truck. Dispatch has no other check: it never asks whether a
        /// forklift can reach a job (the nearest one goes). The original's two lines ("N forklifts are free and on the way to
        /// this work", "All N forklifts are busy with other work; ... next in line by priority") are kept word for word where
        /// they are true.
        /// </summary>
        static WaitReason NotTaken(GameState s, Truck t, List<Task> mine)
        {
            var ctx = SimContext.Make(s, new List<SimEffect>(), Balance.TICK);
            // forklifts on each door's work now (TaskSystem.Run's atDock)
            var atDock = new Dictionary<string, int>();
            foreach (var k in s.tasks.ValuesInPlace)
            {
                if (k.status != TaskStatus.active) continue;
                string d = TaskSystem.LaneOf(s, k);
                if (d != null) atDock[d] = atDock.Get(d) + 1;
            }
            int perDoor = TaskSystem.ForkliftsPerDoor(s);
            var first = FirstInLine(ctx, mine, atDock);
            string job = JobName(first);
            var fleet = s.forklifts.Values;
            var free = fleet.Filter(f => TaskSystem.ForkliftAvailable(s, f));
            string prioritize = t.priority ? "" : "Prioritize the truck (its panel) to have its pallets taken first.";
            string perDoorText = perDoor == 1 ? "One" : "Two";
            // another truck's job takes the last place the truck's door has, ahead of it
            WaitReason DoorTaken(Task taker, string act) => new WaitReason
            {
                title = "Waiting for a forklift",
                detail = $"{UpperFirst(JobName(taker))} ranks first at {Describe.DoorName(s, TaskSystem.LaneOf(s, taker))}, which takes {(perDoor == 1 ? "one forklift" : "two forklifts")} at a time with Forklifts per door at {perDoorText}: {job} starts when it is through.",
                action = act,
                tone = Tone.info,
                cause = null,
            };
            // free forklifts the next round gives its work to
            Round round = null;
            if (free.Count > 0)
            {
                round = NextRound(ctx, t, free, atDock);
                if (round.going > 0)
                    return new WaitReason
                    {
                        title = "Waiting for a forklift",
                        detail = round.going >= free.Count
                            ? $"{free.Count} forklift{(free.Count == 1 ? " is" : "s are")} free and on the way to this work."
                            : $"{free.Count} forklifts are free: {round.going} of them take{(round.going == 1 ? "s" : "")} this truck's work at the next dispatch round, in a moment.",
                        action = "",
                        tone = Tone.info,
                        cause = null,
                    };
                if (round.doorTakenBy != null) return DoorTaken(round.doorTakenBy, prioritize);
            }
            // its door already has all the forklifts it takes on its work (TaskSystem.ForkliftsPerDoor)
            bool DoorFull(Task k)
            {
                string ln = TaskSystem.LaneOf(s, k);
                return ln != null && atDock.Get(ln) >= perDoor;
            }
            if (mine.All(DoorFull))
            {
                string door = TaskSystem.LaneOf(s, first);
                int n = atDock.Get(door);
                var on = new List<string>();
                foreach (var k in s.tasks.ValuesInPlace)
                    if (k.status == TaskStatus.active && !string.IsNullOrEmpty(k.forkliftId) && TaskSystem.LaneOf(s, k) == door && !on.Contains(k.forkliftId)) on.Add(k.forkliftId);
                return new WaitReason
                {
                    title = "Waiting for a forklift",
                    detail = $"{Describe.DoorName(s, door)} already has {Format.Plural(n, "forklift")} on its work{(on.Count > 0 ? $" ({Names(on)})" : "")}, all a door takes at once with Forklifts per door at {perDoorText}: {job} starts when {(n == 1 ? "it is" : "one is")} through.",
                    // (no advice to raise the setting: One is what the congestion advice recommends, DelayViews and Views)
                    action = "",
                    tone = Tone.info,
                    cause = on.Count > 0 ? new EntityRef(EntityKind.forklift, on[0]) : null,
                };
            }
            // a job ordered for one forklift waits for that one
            var pinned = first.manual && first.forkliftId != null ? s.forklifts[first.forkliftId] : null;
            var off = pinned != null ? UnavailableOf(s, pinned) : Unavailable.none;
            if (off != Unavailable.none)
                return new WaitReason
                {
                    title = $"Waiting for {pinned.id}",
                    detail = $"{UpperFirst(job)} is ordered for {pinned.id}: {UnavailableText(s, pinned, off)}.",
                    action = "",
                    tone = Tone.warn,
                    cause = new EntityRef(EntityKind.forklift, pinned.id),
                };
            // no forklift free: why not, each one, and what frees one
            if (free.Count == 0)
            {
                if (fleet.Count == 0) return new WaitReason { title = "Waiting for a forklift", detail = $"This site has no forklift to start {job}.", action = "Buy one in Upgrades (Buy another forklift).", tone = Tone.warn, cause = null };
                var line0 = NextRound(ctx, t, null, atDock);
                int ahead = line0.ahead;
                string line = ahead == 1 ? "1 job ranks" : $"{ahead} jobs rank";
                var offs = fleet.Map(f => (f, why: UnavailableOf(s, f)));
                int busy = offs.Count(x => x.why == Unavailable.busy);
                // the busy ones that go back to loading another truck first: not the next for this truck's work
                var (relayers, relayTrucks) = BusyRelays(ctx, t);
                string relay = relayers.Count > 0 ? $"{Names(relayers.Map(f => f.id))} {(relayers.Count == 1 ? "goes" : "go")} back to loading {Names(relayTrucks)} while {(relayTrucks.Count == 1 ? "it has" : "they have")} pallets ready at the door" : null;
                bool allRelay = busy > 0 && relayers.Count == busy;
                // a job of another's ranking first at the truck's door, which takes one forklift: what comes after the busy ones
                var taker = line0.doorTakenBy;
                string takerText = taker != null ? $"{UpperFirst(JobName(taker))} ranks first at {Describe.DoorName(s, TaskSystem.LaneOf(s, taker))}, which takes one forklift at a time with Forklifts per door at {perDoorText}: {job} starts when it is through" : null;
                if (busy == fleet.Count)
                {
                    if (allRelay)
                        return new WaitReason
                        {
                            title = "Waiting for a forklift",
                            detail = $"All {fleet.Count} forklift{(fleet.Count == 1 ? " is" : "s are")} busy with other work, and {relay}{(ahead > 0 ? $"; then {line} ahead of this truck's pallets" : ": this truck's pallets come after that")}.",
                            // (a forklift's next load for the truck it is loading goes first whatever the priorities; the rank
                            // order after it is the truck's priority's to change)
                            action = ahead > 0 ? prioritize : "",
                            tone = Tone.warn,
                            cause = null,
                        };
                    if (taker != null) return DoorTaken(taker, prioritize);
                    return new WaitReason
                    {
                        title = "Waiting for a forklift",
                        detail = ahead == 0
                            ? $"All {fleet.Count} forklift{(fleet.Count == 1 ? " is" : "s are")} busy with other work; this truck's pallets are next in line by priority."
                            : $"All {fleet.Count} forklift{(fleet.Count == 1 ? " is" : "s are")} busy with other work, and {line} ahead of this truck's pallets.",
                        action = prioritize,
                        tone = Tone.warn,
                        cause = null,
                    };
                }
                var parts = new List<string>();
                if (busy == 1) parts.Add(UnavailableText(s, offs[offs.FindIndexOf(x => x.why == Unavailable.busy)].f, Unavailable.busy));
                else if (busy > 1) parts.Add($"{busy} are on other work");
                foreach (var x in offs) if (x.why != Unavailable.busy) parts.Add(UnavailableText(s, x.f, x.why));
                Forklift Find(Unavailable why, bool card = false)
                {
                    foreach (var x in offs) if (x.why == why && (!card || BreakdownCard(s, x.f.id))) return x.f;
                    return null;
                }
                var fix = Find(Unavailable.broken, true);
                string act;
                if (fix != null) act = $"Repair {fix.id} now from its breakdown card (${Format.FmtInt(EventSystem.BreakdownRepairCost(s, fix.id))}) to have it back sooner.";
                else if ((fix = Find(Unavailable.held)) != null) act = $"Send {fix.id} back to automatic work (Resume in its panel) to free it for this work.";
                else if ((fix = Find(Unavailable.crew)) != null) act = $"Put an operator on {fix.id} for this shift in the Staff tab.";
                else act = (busy > 0 && !allRelay) || ahead > 0 || taker != null ? prioritize : "";
                string tail = taker != null ? $" {takerText}."
                    : ahead > 0 ? $" {line} ahead of this truck's pallets."
                    : allRelay ? $" {UpperFirst(relay)}."
                    : busy > 0 ? " This truck's pallets are next in line by priority." : "";
                return new WaitReason
                {
                    title = "Waiting for a forklift",
                    detail = $"No forklift can start {job} now: {string.Join("; ", parts)}.{tail}",
                    action = act,
                    tone = Tone.warn,
                    cause = fix != null ? new EntityRef(EntityKind.forklift, fix.id) : null,
                };
            }
            // the free ones go to jobs that rank higher, or back to loading another truck, before this one's
            int before = round != null ? round.ahead : 0;
            int relaying = round != null ? round.relayers.Count : 0;
            if (before > 0 || relaying > 0)
            {
                if (relaying > 0 && before + relaying >= free.Count)
                    return new WaitReason
                    {
                        title = "Waiting for a forklift",
                        detail = $"{Names(round.relayers.Map(f => f.id))} {(relaying == 1 ? "goes" : "go")} back to loading {Names(round.relayTrucks)} first{(before > 0 ? $", and {(before == 1 ? "1 job ranks" : $"{before} jobs rank")} ahead of this truck's pallets" : "")}: {job} waits for the next forklift to come free.",
                        action = before > 0 ? prioritize : "",
                        tone = Tone.info,
                        cause = null,
                    };
                if (relaying == 0 && before >= free.Count)
                    return new WaitReason
                    {
                        title = "Waiting for a forklift",
                        detail = $"{Names(free.Map(f => f.id))} {(free.Count == 1 ? "is" : "are")} free, but {(before == 1 ? "1 job that ranks higher takes" : $"{before} jobs that rank higher take")} {(free.Count == 1 ? "it" : "them")} first: {job} waits for the next forklift to come free.",
                        action = prioritize,
                        tone = Tone.info,
                        cause = null,
                    };
            }
            // nothing the round checks names it, yet none of its jobs can be handed out as they stand (a pallet moved since
            // its job was made): the job list catches up within a tick or a round
            return new WaitReason
            {
                title = "Waiting for a forklift",
                detail = $"{Format.Plural(free.Count, "forklift")} {(free.Count == 1 ? "is" : "are")} free, but none of this truck's jobs can be handed out as they stand; the next dispatch round, in a moment, looks at them again.",
                action = "",
                tone = Tone.info,
                cause = null,
            };
        }
    }
}
