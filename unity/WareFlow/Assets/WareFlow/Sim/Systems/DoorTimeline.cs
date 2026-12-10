using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;

namespace WareFlow.Sim.Systems
{
    public sealed class TimelineEntry
    {
        public string truckId;
        public TruckDirection direction;
        /// <summary>Sim time it reaches the gate (its place in the yard's order for a truck already waiting there).</summary>
        public double arrive;
        /// <summary>Sim time it is likely to reach a door, and which.</summary>
        public double start;
        public string dockId;
        /// <summary>Game minutes it is likely to wait in the yard for that door.</summary>
        public double wait;
        /// <summary>Booked and not on the road yet.</summary>
        public bool booked;
    }

    public sealed class Timeline
    {
        public List<TimelineEntry> entries = new List<TimelineEntry>();
        public Dictionary<string, TimelineEntry> byId = new Dictionary<string, TimelineEntry>();
        /// <summary>Game minutes of yard waiting, all trucks together, and the longest one truck's.</summary>
        public double waitTotal;
        public double waitMax;

        public TimelineEntry Of(string truckId) => byId.TryGetValue(truckId, out var e) ? e : null;
    }

    public sealed class TimelineOptions
    {
        /// <summary>Count the clients' next bookings too (each active contract's next delivery and order).</summary>
        public bool expected;
        /// <summary>Door minutes times this (the calibration's door time; 1 is the capacity forecast's).</summary>
        public double doorScale = 1;
    }

    /// <summary>A truck not booked yet, weighed as if it were (a spot job's: SpotWork.Fit): its id in the timeline, way, arrival and pallets.</summary>
    public sealed class TimelineExtra
    {
        public string id;
        public TruckDirection direction;
        public double arrive;
        public double pallets;
    }

    public sealed class SpreadPlan
    {
        public List<PlannedMove> moves = new List<PlannedMove>();
        public Timeline before;
        public Timeline after;
        /// <summary>Of the moves, those the office's free changes cover and those a carrier charges for, and what that costs.</summary>
        public int free;
        public int charged;
        public double fees;
    }

    /// <summary>
    /// The doors over the next hour, truck by truck (the original `systems/doorTimeline.ts`): an estimate of when each
    /// truck on site, on the road or booked reaches a door and how long it waits in the yard first, and the plan the Dock
    /// schedule's "Spread arrivals" proposes from it. Every door is free when its truck's remaining pallets are across, a
    /// shut door from when its fault ends; trucks waiting in the yard go first in the order they came, then each arrival
    /// takes the door that frees soonest among those that take its direction, after the yard's look. Pure.
    /// </summary>
    public static class DoorTimeline
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        sealed class DoorClock
        {
            public string id;
            public int number;
            public double freeAt;
            public bool conveyor;
            public Dock dock;
        }

        enum Stage { door, yard, road, booked }

        /// <summary>Where a truck stands in the doors' order: at a door, waiting in the yard, on the road, or booked.</summary>
        static Stage? StageOf(Truck t)
        {
            if (t.status == TruckStatus.scheduled || t.status == TruckStatus.delayed) return Stage.booked;
            if (!t.spawned) return null;
            if (Helpers.IsDockedStatus(t) || t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking) return Stage.door;
            if (t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued) return Stage.yard;
            if (t.status == TruckStatus.approaching) return Stage.road;
            return null;
        }

        /// <summary>A truck in the doors' order: a real one, or a client's next booking (`expected`).</summary>
        sealed class Arrival
        {
            public string id;
            public TruckDirection direction;
            public double arrive;
            public bool booked;
            public bool expected;
            public int order;
            public Func<bool, double> minutes;
        }

        /// <summary>Game minutes after a booking its truck arrives, on average (deliveries 20–34, orders 24–38).</summary>
        const double BOOKED_AHEAD_IN = 27, BOOKED_AHEAD_OUT = 31;

        /// <summary>How far ahead a client's next booking is counted (game minutes of booking time from now).</summary>
        const double EXPECTED_WITHIN = 45;

        /// <summary>
        /// The timeline the game uses, as the appointment audit calibrated it: the clients' next bookings counted and door
        /// times 1.3 times the forecast's.
        /// </summary>
        public static readonly TimelineOptions TIMELINE = new TimelineOptions { expected = true, doorScale = 1.3 };

        /// <summary>
        /// Play the doors forward from now. `shifts` moves booked trucks' arrivals (sim seconds per truck id), as a planned
        /// rebooking would; `extra` adds trucks not booked yet, each with an entry of its own.
        /// </summary>
        public static Timeline Play(GameState s, Dictionary<string, double> shifts = null, TimelineOptions opts = null, List<TimelineExtra> extra = null)
        {
            opts ??= TIMELINE;
            double now = s.time;
            double k = opts.doorScale;
            var docks = s.docks.Values;
            docks.StableSort((a, b) => a.number - b.number);
            var doors = new List<DoorClock>();
            var byDoor = new Dictionary<string, DoorClock>();
            foreach (var d in docks)
            {
                var c = new DoorClock { id = d.id, number = d.number, freeAt = d.status == DockStatus.offline ? Math.Max(now, d.offlineUntil) : now, conveyor = d.conveyor == DockConveyor.fitted, dock = d };
                doors.Add(c);
                byDoor[d.id] = c;
            }
            var queue = new List<Arrival>();
            Arrival Real(Truck t, double arrive, bool booked, int order) => new Arrival
            {
                id = t.id, direction = t.direction, arrive = arrive, booked = booked, expected = false, order = order,
                minutes = conveyor => Appointments.DoorMinutes(s, t, conveyor) * k,
            };
            foreach (var t in s.trucks.ValuesInPlace)
            {
                var at = StageOf(t);
                if (at == null) continue;
                if (at == Stage.door)
                {
                    // at its door or on the way there: the door is free once its pallets are across
                    if (!string.IsNullOrEmpty(t.assignedDock) && byDoor.TryGetValue(t.assignedDock, out var d))
                    {
                        double lead = Helpers.IsDockedStatus(t) ? 0 : 2 * MIN;
                        d.freeAt = Math.Max(d.freeAt, now + lead + Appointments.DoorMinutes(s, t, d.conveyor) * k * MIN);
                    }
                    continue;
                }
                if (at == Stage.yard)
                {
                    // a truck the yard has given a free door to goes there next
                    if (!string.IsNullOrEmpty(t.assignedDock) && byDoor.TryGetValue(t.assignedDock, out var d) && s.docks[d.id]?.truckId == t.id)
                    {
                        d.freeAt = Math.Max(d.freeAt, now + 2 * MIN + Appointments.DoorMinutes(s, t, d.conveyor) * k * MIN);
                        continue;
                    }
                    queue.Add(Real(t, Math.Min(now, t.waitStartAt > 0 ? t.waitStartAt : t.statusSince), false, 0));
                    continue;
                }
                double shift = shifts != null && shifts.TryGetValue(t.id, out var sh) ? sh : 0;
                queue.Add(Real(t, Math.Max(now, t.eta + shift), at == Stage.booked, 1));
            }
            if (opts.expected) queue.AddRange(NextBookings(s, k));
            if (extra != null)
                foreach (var x in extra)
                {
                    double pallets = x.pallets;
                    double scale = x.direction == TruckDirection.inbound ? DockQueue.DOOR_QUEUE.inScale : DockQueue.DOOR_QUEUE.outScale;
                    queue.Add(new Arrival
                    {
                        id = x.id, direction = x.direction, arrive = Math.Max(now, x.arrive), booked = true, expected = false, order = 1,
                        minutes = conveyor => (WORKLOAD.dockBase + pallets * (conveyor ? WORKLOAD.conveyorPerPallet : WORKLOAD.dockPerPallet)) * scale * k,
                    });
                }
            queue.StableSort((a, b) => a.order != b.order ? a.order - b.order : a.arrive != b.arrive ? a.arrive - b.arrive : string.CompareOrdinal(a.id, b.id) < 0 ? -1 : 1);
            var tl = new Timeline();
            double look = DockQueue.DOOR_QUEUE.assignMinutes * MIN;
            foreach (var q in queue)
            {
                double ready = Math.Max(now, q.arrive) + look;
                DoorClock best = null;
                double bestStart = double.PositiveInfinity;
                foreach (var d in doors)
                {
                    if (!Appointments.DockTakes(d.dock, q.direction)) continue;
                    double start = Math.Max(ready, d.freeAt);
                    if (start < bestStart - 1e-6)
                    {
                        best = d;
                        bestStart = start;
                    }
                }
                if (q.expected)
                {
                    // a booking not made yet holds a door like any truck, but is no entry of its own
                    if (best != null) best.freeAt = bestStart + q.minutes(best.conveyor) * MIN;
                    continue;
                }
                if (best == null)
                {
                    tl.entries.Add(new TimelineEntry { truckId = q.id, direction = q.direction, arrive = q.arrive, start = double.PositiveInfinity, dockId = null, wait = double.PositiveInfinity, booked = q.booked });
                    continue;
                }
                best.freeAt = bestStart + q.minutes(best.conveyor) * MIN;
                double wait = Math.Max(0, Format.GameMinutes(bestStart - Math.Max(now, q.arrive)) - DockQueue.DOOR_QUEUE.assignMinutes);
                tl.entries.Add(new TimelineEntry { truckId = q.id, direction = q.direction, arrive = q.arrive, start = bestStart, dockId = best.id, wait = wait, booked = q.booked });
            }
            foreach (var e in tl.entries)
            {
                tl.byId[e.truckId] = e;
                if (!Js.Finite(e.wait)) continue;
                tl.waitTotal += e.wait;
                tl.waitMax = Math.Max(tl.waitMax, e.wait);
            }
            return tl;
        }

        /// <summary>The clients' next bookings within EXPECTED_WITHIN game minutes: a truck each at its average arrival and load.</summary>
        static List<Arrival> NextBookings(GameState s, double k)
        {
            var o = new List<Arrival>();
            double now = s.time;
            foreach (var c in s.contracts.active.ValuesInPlace)
            {
                if (c.status != ContractStatus.active) continue;
                var t = c.terms;
                double pallets = (t.pallets[0] + t.pallets[1]) / 2.0;
                foreach (var dir in new[] { TruckDirection.inbound, TruckDirection.outbound })
                {
                    double at = dir == TruckDirection.inbound ? c.nextInAt : c.nextOutAt;
                    if (!(at >= now) || Format.GameMinutes(at - now) > EXPECTED_WITHIN) continue;
                    double scale = dir == TruckDirection.inbound ? DockQueue.DOOR_QUEUE.inScale : DockQueue.DOOR_QUEUE.outScale;
                    o.Add(new Arrival
                    {
                        id = $"next:{c.id}:{dir}",
                        direction = dir,
                        arrive = at + (dir == TruckDirection.inbound ? BOOKED_AHEAD_IN : BOOKED_AHEAD_OUT) * MIN,
                        booked = true,
                        expected = true,
                        order = 1,
                        minutes = conveyor => (WORKLOAD.dockBase + pallets * (conveyor ? WORKLOAD.conveyorPerPallet : WORKLOAD.dockPerPallet)) * scale * k,
                    });
                }
            }
            return o;
        }

        /// <summary>Fewest game minutes of yard waiting a move must save, all trucks together, to be worth a change.</summary>
        const double MIN_GAIN = 5;
        /// <summary>A move may not bring any truck to its door later than this (game minutes): moved ones included.</summary>
        const double NO_LATER = 2;
        /// <summary>Most moves in one plan.</summary>
        const int MAX_MOVES = 8;
        /// <summary>A truck is moved later only when the timeline expects it to wait this many game minutes beyond the move, with this many to spare.</summary>
        const double LATER_MARGIN = 10;
        const double LATER_SPARE = 10;
        /// <summary>A truck is brought earlier only into a door the timeline expects free then (game minutes of wait at most).</summary>
        const double EARLIER_WAIT = 2.5;

        /// <summary>
        /// Spread the booked arrivals: the best move at a time (the one that saves most yard waiting, all trucks together),
        /// while one saves at least MIN_GAIN game minutes and brings no truck to its door later than it would have come.
        /// Within the free changes left today, or with `paid`, carrier-charged ones too.
        /// </summary>
        public static SpreadPlan PlanSpread(GameState s, bool paid = false, double? minGainOpt = null, double? laterMarginOpt = null)
        {
            double minGain = minGainOpt ?? MIN_GAIN;
            double laterMargin = laterMarginOpt ?? LATER_MARGIN;
            var before = Play(s);
            var shifts = new Dictionary<string, double>();
            var moves = new List<PlannedMove>();
            int freeNow = Appointments.FreeLeft(s);
            int budget = paid ? MAX_MOVES : Math.Min(MAX_MOVES, freeNow);
            var cur = before;
            var candidates = s.trucks.Values.Filter(t => Appointments.MoveBlock(s, t) == null);
            while (moves.Count < budget)
            {
                Truck bestT = null;
                double bestMinutes = 0, bestGain = 0;
                Timeline bestTl = null;
                foreach (var t in candidates)
                {
                    if (shifts.ContainsKey(t.id)) continue;
                    foreach (double minutes in Appointments.MOVE_STEPS)
                    {
                        var check = Appointments.CheckMove(s, t, minutes, shifts);
                        if (!check.ok) continue;
                        double was = cur.Of(t.id)?.wait ?? 0;
                        if (minutes > 0 && (was < minutes + laterMargin || check.spare < LATER_SPARE)) continue;
                        var trial = new Dictionary<string, double>(shifts) { [t.id] = minutes * MIN };
                        var tl = Play(s, trial);
                        if (minutes < 0 && (tl.Of(t.id)?.wait ?? double.PositiveInfinity) > EARLIER_WAIT) continue;
                        double gain = cur.waitTotal - tl.waitTotal;
                        if (gain < minGain || (bestT != null && gain <= bestGain)) continue;
                        // nobody reaches a door later than they would have
                        bool worse = false;
                        foreach (var e in tl.entries)
                        {
                            var w = cur.Of(e.truckId);
                            if (w != null && Js.Finite(w.start) && e.start > w.start + NO_LATER * MIN)
                            {
                                worse = true;
                                break;
                            }
                        }
                        if (!worse)
                        {
                            bestT = t;
                            bestMinutes = minutes;
                            bestTl = tl;
                            bestGain = gain;
                        }
                    }
                }
                if (bestT == null) break;
                shifts[bestT.id] = bestMinutes * MIN;
                moves.Add(new PlannedMove { truckId = bestT.id, minutes = bestMinutes });
                cur = bestTl;
            }
            int free = Math.Min(moves.Count, freeNow);
            int charged = moves.Count - free;
            return new SpreadPlan { moves = moves, before = before, after = cur, free = free, charged = charged, fees = charged * APPOINTMENTS.fee };
        }
    }
}
