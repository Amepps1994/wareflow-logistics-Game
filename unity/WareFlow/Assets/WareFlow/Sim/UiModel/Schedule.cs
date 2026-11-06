using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;

namespace WareFlow.Sim.UiModel
{
    public enum ScheduleStage { booked, road, yard, door }

    public sealed class ScheduleMove
    {
        public double minutes;
        /// <summary>"+15", "−15".</summary>
        public string label;
        public bool ok;
        /// <summary>What it does, or why it cannot.</summary>
        public string tip;
    }

    public sealed class ScheduleTruck
    {
        public string id;
        /// <summary>Why rebooking would not help this truck even where a move is allowed.</summary>
        public string note;
        public TruckDirection direction;
        public ScheduleStage stage;
        public string who;
        public double pallets;
        public string eta;
        public string firstEta;
        public string moved;
        public string due;
        public string wait;
        public string waitLong;
        public Tone waitTone;
        public string @fixed;
        public List<ScheduleMove> moves = new List<ScheduleMove>();
        public bool canUndo;
        public double order;
    }

    public sealed class ScheduleSlot
    {
        public int key;
        public string at;
        public bool now;
        public List<ScheduleTruck> trucks = new List<ScheduleTruck>();
        public int inbound;
        public int outbound;
    }

    public sealed class ScheduleBand
    {
        public string hour;
        public double inbound;
        public double outbound;
        public string wait;
        public QueueRisk risk;
        public bool rush;
    }

    public sealed class SpreadMove
    {
        public string id;
        public string label;
        public string from;
        public string to;
        public string due;
        public double spare;
        public bool tight;
    }

    public sealed class SpreadView
    {
        public List<SpreadMove> moves = new List<SpreadMove>();
        public string saves;
        public string before;
        public string after;
        public int free;
        public int charged;
        public double fees;
    }

    public sealed class DoorCountsView
    {
        public int inbound;
        public int outbound;
        public int conveyor;
    }

    public sealed class ScheduleView
    {
        public string siteCode;
        public int freeLeft;
        public int allowance;
        public double fee;
        public double feesToday;
        public int changedToday;
        public DoorCountsView doors;
        public List<ScheduleSlot> slots = new List<ScheduleSlot>();
        public string yard;
        public Tone yardTone;
        public SpreadView spread;
        public SpreadView spreadPaid;
        public List<ScheduleBand> bands = new List<ScheduleBand>();
        public List<string> risks = new List<string>();
    }

    public sealed class Notice
    {
        public string title;
        public string detail;
    }

    /// <summary>
    /// The Dock schedule page (the original `ui-model/schedule.ts`): what is coming, what can move, why not, what it costs
    /// and what it may make late. The next hour and a quarter in quarter-hour slots, the "Spread arrivals" plan, and the
    /// rest of the day by the hour. Figures from the timeline and the forecast are estimates and say so.
    /// </summary>
    public static class Schedule
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>An estimate for a chip: never finer than five minutes.</summary>
        public static string WaitShort(double min)
        {
            if (!Js.Finite(min)) return "no door";
            if (min < 2.5) return "no wait";
            if (min < 7.5) return "short wait";
            return $"wait ~{Js.S(JsMath.Round(min / 5) * 5)} min";
        }

        /// <summary>An estimate in words: never finer than five minutes.</summary>
        public static string WaitWords(double min)
        {
            if (!Js.Finite(min)) return "no door takes it";
            if (min < 2.5) return "no wait likely";
            if (min < 7.5) return "likely waits a few minutes";
            return $"likely waits about {Js.S(JsMath.Round(min / 5) * 5)} min";
        }

        static Tone WaitTone(double min) => !Js.Finite(min) || min >= 15 ? Tone.bad : min >= 7.5 ? Tone.warn : Tone.good;

        static string Signed(double m) => m > 0 ? $"+{Js.S(m)}" : $"−{Js.S(Math.Abs(m))}";

        static ScheduleStage? StageOf(Truck t)
        {
            if (t.status == TruckStatus.scheduled || t.status == TruckStatus.delayed) return ScheduleStage.booked;
            if (!t.spawned) return null;
            if (t.status == TruckStatus.approaching) return ScheduleStage.road;
            if (t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued) return ScheduleStage.yard;
            if (t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking) return ScheduleStage.door;
            return null;
        }

        static string WhoOf(GameState s, Truck t)
        {
            var sh = s.shipments[t.shipmentId];
            string c = !string.IsNullOrEmpty(sh?.contractId) ? s.contracts.active[sh.contractId]?.client : null;
            return c ?? sh?.customer ?? Carriers.Carrier(t.carrierId).name;
        }

        static ScheduleTruck TruckRow(GameState s, Truck t, ScheduleStage stage, Timeline tl)
        {
            var e = tl.Of(t.id);
            double wait = e != null ? e.wait : 0;
            var a = t.appointment;
            string blocked = stage == ScheduleStage.booked ? (Appointments.MoveBlock(s, t) ?? "") : "";
            var offered = new List<ScheduleMove>();
            if (stage == ScheduleStage.booked && blocked == "")
                foreach (double m in Appointments.MOVE_STEPS)
                {
                    var c = Appointments.CheckMove(s, t, m);
                    double spare = Math.Max(0, Math.Floor(c.spare / 5) * 5);
                    string tip = c.ok ? $"Arrive {Format.ClockString(c.eta)} instead of {Format.ClockString(t.eta)}; it must still be done by {Format.ClockString(Appointments.DoneBy(s, t))}{(m > 0 ? $" (about {Js.S(spare)} min to spare after its door time)" : "")}" : c.reason;
                    offered.Add(new ScheduleMove { minutes = m, label = Signed(m), ok = c.ok, tip = tip });
                }
            // no move it could make: one line saying why (a later move's reason first: it is the one a player looks for)
            bool none = offered.Count > 0 && !offered.Any(m => m.ok);
            var moves = none ? new List<ScheduleMove>() : offered;
            string fixd = blocked != "" ? blocked : none ? (offered.FindFirst(m => m.minutes > 0)?.tip ?? offered[0].tip) : "";
            double movedBy = a != null ? JsMath.Round(Format.GameMinutes(t.eta - a.bookedEta)) : 0;
            return new ScheduleTruck
            {
                id = t.id,
                note = NoHelp(s, t),
                direction = t.direction,
                stage = stage,
                who = WhoOf(s, t),
                pallets = Appointments.PalletsLeft(s, t),
                eta = stage == ScheduleStage.yard || stage == ScheduleStage.door ? "here" : Format.ClockString(t.eta),
                firstEta = a != null ? Format.ClockString(a.bookedEta) : "",
                moved = a != null && movedBy != 0 ? $"{Signed(movedBy)} min" : "",
                due = Format.ClockString(Appointments.DoneBy(s, t)),
                wait = stage == ScheduleStage.door ? "to a door" : WaitShort(wait),
                waitLong = stage == ScheduleStage.door ? "on its way to a door" : $"Estimate: {WaitWords(wait)} for a door",
                waitTone = stage == ScheduleStage.door ? Tone.good : WaitTone(wait),
                @fixed = fixd,
                moves = moves,
                order = stage == ScheduleStage.yard || stage == ScheduleStage.door ? -1 : t.eta,
                canUndo = a != null && stage == ScheduleStage.booked && blocked == "" && Format.GameMinutes(a.bookedSpawnAt - s.time) >= APPOINTMENTS.noticeMinutes,
            };
        }

        /// <summary>A move's spare time below which it is shown as tight (game minutes after its door time).</summary>
        const double TIGHT = 15;

        /// <summary>Why moving a truck would not help, whatever the timeline says: the rebooking moves when it arrives, not what holds a door.</summary>
        static string NoHelp(GameState s, Truck t)
        {
            var sh = s.shipments[t.shipmentId];
            if (t.direction == TruckDirection.outbound && sh != null && sh.@short > 0) return $"Short of stock ({sh.@short} pallet{(sh.@short == 1 ? "" : "s")}): a later slot does not bring the stock sooner.";
            int shut = s.docks.CountWhere(d => d.status == DockStatus.offline);
            if (shut > 0 && shut >= Appointments.DoorsFor(s, t.direction)) return "Every door it may use is shut for a fault: it waits for the repair, whenever it comes.";
            if (t.direction == TruckDirection.inbound)
            {
                // a delivery held at its conveyor door because every sort lane is full (dockSystem's own reason)
                bool backedUp = s.trucks.Some(x => x.status == TruckStatus.waiting && x.waitCause == DelayCause.sorting);
                if (backedUp) return "The conveyors are backed up to the sorting area: deliveries wait for it at the door, which a new slot does not change.";
            }
            return "";
        }

        static SpreadView SpreadOf(GameState s, bool paid)
        {
            var p = DoorTimeline.PlanSpread(s, paid);
            if (p.moves.Count == 0) return null;
            double saved = p.before.waitTotal - p.after.waitTotal;
            var planned = new Dictionary<string, double>();
            var moves = new List<SpreadMove>();
            foreach (var m in p.moves)
            {
                var t = s.trucks[m.truckId];
                var c = Appointments.CheckMove(s, t, m.minutes, planned);
                planned[m.truckId] = m.minutes * MIN;
                double spare = Math.Max(0, Math.Floor(c.spare / 5) * 5);
                moves.Add(new SpreadMove { id = m.truckId, label = $"{m.truckId} {Signed(m.minutes)} min", from = Format.ClockString(t.eta), to = Format.ClockString(c.eta), due = Format.ClockString(Appointments.DoneBy(s, t)), spare = spare, tight = m.minutes > 0 && c.spare < TIGHT });
            }
            return new SpreadView
            {
                moves = moves,
                saves = $"about {Js.S(Math.Max(5, JsMath.Round(saved / 5) * 5))} truck-minutes of yard waiting, if the estimate is right",
                before = YardWords(p.before),
                after = YardWords(p.after),
                free = p.free,
                charged = p.charged,
                fees = p.fees,
            };
        }

        static string YardWords(Timeline tl)
        {
            int waiting = tl.entries.Count(e => e.wait >= 2.5);
            if (waiting == 0) return "no truck likely to wait for a door";
            return $"{waiting} truck{(waiting == 1 ? "" : "s")} likely to wait, the longest {WaitWords(tl.waitMax).Replace("likely waits ", "")}";
        }

        /// <summary>The rest of the day by the hour: trucks the contracts are expected to bring and the forecast's door wait.</summary>
        static List<ScheduleBand> Bands(GameState s)
        {
            var sup = CapacityForecast.SupplyOf(s);
            var d = CapacityForecast.DemandOf(s, sup);
            var o = new List<ScheduleBand>();
            int start = (int)Math.Floor(Format.HourOf(s.time)) + 1;
            var clients = s.contracts.active.Values.Filter(c => c.status == ContractStatus.active);
            for (int k = 0; k < APPOINTMENTS.bandHours; k++)
            {
                int h = (start + k) % 24;
                double f = RateAt(h + 0.5) / RATE_MEAN;
                // deliveries an hour: a client on off-peak deliveries sends none in the rush and a little more at other hours
                double inPerHour = 0;
                foreach (var c in clients) inPerHour += (c.terms.inPerDay * OffPeak.DeliveryRateFactor(c.terms.offPeak == true, h + 0.5, RATE_MEAN)) / 24;
                var q = DockQueue.DoorQueues(
                    new DoorSet { inOnly = sup.conveyorDoors + sup.inForkliftDoors - sup.bothDoors, outOnly = sup.outDoors - sup.bothDoors, both = sup.bothDoors },
                    new DoorStream { trucksPerHour = inPerHour, minutesPerTruck = d.inTrucks > 0 ? (d.inDockMinutes / d.inTrucks) * DockQueue.DOOR_QUEUE.inScale : 0 },
                    new DoorStream { trucksPerHour = (d.outTrucks * f) / 24, minutesPerTruck = d.outTrucks > 0 ? (d.outDockMinutes / d.outTrucks) * DockQueue.DOOR_QUEUE.outScale : 0 },
                    DockQueue.DOOR_QUEUE);
                DirectionQueue worst = null;
                foreach (var x in q) if (worst == null || x.waitMinutes > worst.waitMinutes) worst = x;
                o.Add(new ScheduleBand
                {
                    hour = $"{Js.Pad(h, 2)}:00",
                    inbound = JsMath.Round(inPerHour * 10) / 10,
                    outbound = JsMath.Round(((d.outTrucks * f) / 24) * 10) / 10,
                    wait = worst != null ? WaitWords(worst.waitMinutes) : "no trucks expected",
                    risk = worst?.risk ?? QueueRisk.low,
                    rush = RateAt(h + 0.5) > 1,
                });
            }
            return o;
        }

        /// <summary>Waits from which booked trucks are worth a line in Needs attention (game minutes, the timeline's estimate).</summary>
        const double BUNCHED_WAIT = 10;

        /// <summary>
        /// Booked trucks the door timeline expects to wait BUNCHED_WAIT or more for a door, when the Dock schedule could
        /// spread them with today's free changes: a line for Needs attention (null when there is nothing to do about it there).
        /// </summary>
        public static Notice BunchedArrivals(GameState s)
        {
            if (s.tutorial.active || !s.trucks.Some(t => t.status == TruckStatus.scheduled)) return null;
            // only while the yard is already backing up (two trucks or more waiting for a door)
            int waiting = s.trucks.CountWhere(t => t.spawned && (t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued || (t.status == TruckStatus.approaching && t.speed < 0.4)));
            if (waiting < 2) return null;
            var tl = DoorTimeline.Play(s);
            var waits = tl.entries.Filter(e => e.booked && Js.Finite(e.wait) && e.wait >= BUNCHED_WAIT);
            if (waits.Count == 0) return null;
            var plan = DoorTimeline.PlanSpread(s);
            if (plan.moves.Count == 0) return null;
            int n = waits.Count;
            double longest = double.NegativeInfinity;
            foreach (var e in waits) longest = Math.Max(longest, e.wait);
            return new Notice
            {
                title = n == 1 ? "A booked truck is likely to queue for a door" : $"{n} booked trucks are likely to queue for a door",
                detail = $"Estimate: the longest {WaitWords(longest).Replace("likely waits ", "")}. The Dock schedule can move {plan.moves.Count} arrival{(plan.moves.Count == 1 ? "" : "s")} with today's free changes.",
            };
        }

        public static ScheduleView View(GameState s)
        {
            var tl = DoorTimeline.Play(s);
            int now = Appointments.SlotOf(s.time);
            var slots = new Dictionary<int, ScheduleSlot>();
            var order = new List<ScheduleSlot>();
            ScheduleSlot SlotAt(int key)
            {
                if (!slots.TryGetValue(key, out var sl))
                {
                    double simAt = (key * APPOINTMENTS.step - SHIFT_START_HOUR * 60) * MIN;
                    sl = new ScheduleSlot { key = key, at = Format.ClockString(simAt), now = key == now };
                    slots[key] = sl;
                    order.Add(sl);
                }
                return sl;
            }
            // every slot from now to the furthest booking (at least the next hour), so empty quarter-hours show as room
            for (int k = now; k <= now + 4; k++) SlotAt(k);
            foreach (var t in s.trucks.ValuesInPlace)
            {
                var stage = StageOf(t);
                if (stage == null) continue;
                int key = stage == ScheduleStage.booked || stage == ScheduleStage.road ? Math.Max(now, Appointments.SlotOf(t.eta)) : now;
                var sl = SlotAt(key);
                sl.trucks.Add(TruckRow(s, t, stage.Value, tl));
                if (stage == ScheduleStage.booked || stage == ScheduleStage.road)
                {
                    if (t.direction == TruckDirection.inbound) sl.inbound++;
                    else sl.outbound++;
                }
            }
            foreach (var sl in order) sl.trucks.StableSort((a, b) => a.order != b.order ? a.order - b.order : string.CompareOrdinal(a.id, b.id) < 0 ? -1 : 1);
            var book = Appointments.BookToday(s);
            var spread = SpreadOf(s, false);
            var spreadPaid = Appointments.FreeLeft(s) == 0 || spread == null ? SpreadOf(s, true) : null;
            var risks = new List<string>
            {
                "An order waits at its door until its stock is picked: a short-staffed floor or a full sorting area keeps doors longer than the estimate allows.",
                "Weather, traffic on the public road, breakdowns and door faults can make any truck late or early.",
                "Moves keep each shipment's deadline: a truck moved later has less time to be handled, so it can still be late.",
            };
            order.StableSort((a, b) => a.key - b.key);
            return new ScheduleView
            {
                siteCode = Sites.SiteDef(s.siteId).code,
                freeLeft = Appointments.FreeLeft(s),
                allowance = Appointments.FreeAllowance(s),
                fee = APPOINTMENTS.fee,
                feesToday = book.fees,
                changedToday = book.free + book.charged,
                doors = new DoorCountsView { inbound = Appointments.DoorsFor(s, TruckDirection.inbound), outbound = Appointments.DoorsFor(s, TruckDirection.outbound), conveyor = s.docks.CountWhere(d => d.conveyor == DockConveyor.fitted) },
                slots = order,
                yard = YardWords(tl),
                yardTone = tl.waitMax >= 15 ? Tone.bad : tl.waitMax >= 7.5 ? Tone.warn : Tone.good,
                spread = spread,
                spreadPaid = spreadPaid,
                bands = Bands(s),
                risks = risks,
            };
        }
    }
}
