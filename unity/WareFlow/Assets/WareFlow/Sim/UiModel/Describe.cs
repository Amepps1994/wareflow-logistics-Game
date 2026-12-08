using System;
using System.Collections.Generic;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.UiModel
{
    public enum Tone { good, info, warn, bad, neutral, accent }

    public sealed class DockActivityInfo
    {
        public string label;
        public Tone tone;
        public double? progress;
        public Truck truck;
    }

    public sealed class ShipmentClock
    {
        /// <summary>"Leave by" while an outbound load is still at the site, "Due at customer" once it is on its way, "Deadline" inbound.</summary>
        public string label;
        /// <summary>"39 min left", "6 min late"; once finished, "was late" or ''.</summary>
        public string countdown;
        /// <summary>The time and the countdown: "09:31 · 39 min left".</summary>
        public string text;
        /// <summary>Game minutes left before that time (negative once past; Infinity for a collection, which has none).</summary>
        public double left;
        public bool late;
        /// <summary>An outbound load still at the site: its delivery deadline and the drive there, for a second line ('' otherwise).</summary>
        public string due;
        /// <summary>An outbound load on its way: when it reaches the customer, the time its lateness is counted to (null otherwise).</summary>
        public double? eta;
    }

    /// <summary>
    /// Pure helpers that turn simulation state into words, tones and positions for the HUD and world labels (the
    /// original `ui-model/describe.ts`).
    /// </summary>
    public static class Describe
    {
        /// <summary>JavaScript's `str.slice(n)`: the rest from n, or '' past the end.</summary>
        public static string Slice(string str, int n) => str == null || n >= str.Length ? "" : str.Substring(n);

        public static readonly Dictionary<TruckStatus, string> TRUCK_STATUS_LABEL = new Dictionary<TruckStatus, string>
        {
            [TruckStatus.scheduled] = "En route", [TruckStatus.delayed] = "Delayed", [TruckStatus.approaching] = "Approaching",
            [TruckStatus.waitingAtGate] = "At gate", [TruckStatus.queued] = "Queued", [TruckStatus.movingToDock] = "Moving to dock",
            [TruckStatus.docking] = "Docking", [TruckStatus.loading] = "Loading", [TruckStatus.unloading] = "Unloading",
            [TruckStatus.waiting] = "Waiting", [TruckStatus.leaving] = "Leaving", [TruckStatus.inTransit] = "In transit",
            [TruckStatus.completed] = "Completed",
        };

        public static readonly Dictionary<TruckStatus, Tone> TRUCK_STATUS_TONE = new Dictionary<TruckStatus, Tone>
        {
            [TruckStatus.scheduled] = Tone.neutral, [TruckStatus.delayed] = Tone.warn, [TruckStatus.approaching] = Tone.info,
            [TruckStatus.waitingAtGate] = Tone.warn, [TruckStatus.queued] = Tone.warn, [TruckStatus.movingToDock] = Tone.info,
            [TruckStatus.docking] = Tone.info, [TruckStatus.loading] = Tone.good, [TruckStatus.unloading] = Tone.good,
            [TruckStatus.waiting] = Tone.warn, [TruckStatus.leaving] = Tone.neutral, [TruckStatus.inTransit] = Tone.accent,
            [TruckStatus.completed] = Tone.neutral,
        };

        public static readonly Dictionary<ForkliftStatus, string> FORKLIFT_STATUS_LABEL = new Dictionary<ForkliftStatus, string>
        {
            [ForkliftStatus.idle] = "Idle", [ForkliftStatus.moving] = "Moving", [ForkliftStatus.pickingUp] = "Picking up",
            [ForkliftStatus.carrying] = "Carrying", [ForkliftStatus.droppingOff] = "Dropping off", [ForkliftStatus.charging] = "Charging",
            [ForkliftStatus.queued] = "Waiting for lane", [ForkliftStatus.blocked] = "Blocked", [ForkliftStatus.broken] = "Broken down",
        };

        /// <summary>A forklift's status in words: one off the floor for a service reads so, not broken down.</summary>
        public static string ForkliftStatusLabel(GameState s, Forklift f) => f.status == ForkliftStatus.broken && Maintenance.InService(s, f) ? "In service" : FORKLIFT_STATUS_LABEL[f.status];

        public static readonly Dictionary<ForkliftStatus, Tone> FORKLIFT_STATUS_TONE = new Dictionary<ForkliftStatus, Tone>
        {
            [ForkliftStatus.idle] = Tone.neutral, [ForkliftStatus.moving] = Tone.info, [ForkliftStatus.pickingUp] = Tone.good,
            [ForkliftStatus.carrying] = Tone.good, [ForkliftStatus.droppingOff] = Tone.good, [ForkliftStatus.charging] = Tone.warn,
            [ForkliftStatus.queued] = Tone.info, [ForkliftStatus.blocked] = Tone.warn, [ForkliftStatus.broken] = Tone.bad,
        };

        /// <summary>Held up long enough to flag on the map: a few seconds stuck in traffic, or a long wait for a lane.</summary>
        public static bool ForkliftHeldUp(Forklift f) => (f.status == ForkliftStatus.blocked && f.blockedFor > 6) || (f.status == ForkliftStatus.queued && f.blockedFor > 45);

        public static readonly Dictionary<TractorStatus, string> TRACTOR_STATUS_LABEL = new Dictionary<TractorStatus, string>
        {
            [TractorStatus.parked] = "In its bay", [TractorStatus.driving] = "Driving", [TractorStatus.assisting] = "Guiding a truck in",
            [TractorStatus.waiting] = "Waiting by the docks", [TractorStatus.returning] = "Returning to bay", [TractorStatus.yielding] = "Giving way",
        };

        public static readonly Dictionary<TractorStatus, Tone> TRACTOR_STATUS_TONE = new Dictionary<TractorStatus, Tone>
        {
            [TractorStatus.parked] = Tone.neutral, [TractorStatus.driving] = Tone.info, [TractorStatus.assisting] = Tone.good,
            [TractorStatus.waiting] = Tone.neutral, [TractorStatus.returning] = Tone.info, [TractorStatus.yielding] = Tone.warn,
        };

        /// <summary>Short status words for tables.</summary>
        public static readonly Dictionary<TractorStatus, string> TRACTOR_STATUS_SHORT = new Dictionary<TractorStatus, string>
        {
            [TractorStatus.parked] = "In bay", [TractorStatus.driving] = "Driving", [TractorStatus.assisting] = "Guiding",
            [TractorStatus.waiting] = "Waiting", [TractorStatus.returning] = "To bay", [TractorStatus.yielding] = "Giving way",
        };

        static int SpotNumber(string spot) => int.TryParse(Slice(spot, 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var k) ? k : 0;

        /// <summary>A spot in a few characters: 'Bay', 'Docks 1–2', 'Dock 1'.</summary>
        public static string TractorSpotShort(GameState s, string spot)
        {
            if (string.IsNullOrEmpty(spot)) return "Yard";
            if (spot == "bay") return "Bay";
            int k = SpotNumber(spot);
            bool Has(int n) => s.docks[$"D{n}"] != null;
            if (Has(k) && Has(k + 1)) return $"Docks {k}–{k + 1}";
            if (Has(k)) return $"Dock {k}";
            if (Has(k + 1)) return $"Dock {k + 1}";
            return "Docks";
        }

        /// <summary>Where a yard-tractor spot is, in words ('bay' or a gap between docks).</summary>
        public static string TractorSpotText(GameState s, string spot)
        {
            if (string.IsNullOrEmpty(spot)) return "";
            if (spot == "bay") return "in its bay";
            int k = SpotNumber(spot);
            bool Has(int n) => s.docks[$"D{n}"] != null;
            if (Has(k) && Has(k + 1)) return $"between Docks {k} and {k + 1}";
            if (Has(k)) return $"beside Dock {k}";
            if (Has(k + 1)) return $"beside Dock {k + 1}";
            return "by the docks";
        }

        /// <summary>One line on what YT-1 is doing right now.</summary>
        public static string TractorActivity(GameState s, YardTractor y)
        {
            var truck = !string.IsNullOrEmpty(y.truckId) ? s.trucks[y.truckId] : null;
            string dock = !string.IsNullOrEmpty(y.dockId) ? $"Dock {Slice(y.dockId, 1)}" : "";
            switch (y.status)
            {
                case TractorStatus.parked:
                    return "Parked in its bay east of the docks. It drives out when trucks are on their way to the docks.";
                case TractorStatus.assisting:
                    return $"Guiding {truck?.id ?? "a truck"} onto {(dock != "" ? dock : "the dock")}: it reverses 60% faster.";
                case TractorStatus.waiting:
                    return y.manual ? $"Waiting {TractorSpotText(s, y.at)}, as ordered." : $"Waiting {TractorSpotText(s, y.at)} for the next truck.";
                case TractorStatus.returning:
                    return "Heading back to its bay: the yard is quiet.";
                case TractorStatus.yielding:
                    return "Stopped to give way to a truck.";
                default:
                    if (truck != null && dock != "") return $"On the way to {dock} to guide {truck.id} in.";
                    if (!string.IsNullOrEmpty(y.dest) && y.dest != "bay") return $"Moving to wait {TractorSpotText(s, y.dest)}.";
                    return "Driving across the yard.";
            }
        }

        public static readonly Dictionary<DockStatus, string> DOCK_STATUS_LABEL = new Dictionary<DockStatus, string>
        {
            [DockStatus.available] = "Available", [DockStatus.reserved] = "Booked", [DockStatus.occupied] = "Occupied", [DockStatus.offline] = "Offline",
        };

        public static readonly Dictionary<ShipmentStatus, string> SHIPMENT_STATUS_LABEL = new Dictionary<ShipmentStatus, string>
        {
            [ShipmentStatus.orderConfirmed] = "Order confirmed", [ShipmentStatus.picked] = "Picked", [ShipmentStatus.loading] = "Loading",
            [ShipmentStatus.loaded] = "Loaded", [ShipmentStatus.inTransit] = "In transit", [ShipmentStatus.arriving] = "Arriving",
            [ShipmentStatus.unloading] = "Unloading", [ShipmentStatus.delivered] = "Delivered", [ShipmentStatus.delayed] = "Delayed",
            [ShipmentStatus.cancelled] = "Cancelled",
        };

        /// <summary>An outbound load whose truck has pulled out of its dock (or left the site): only the road trip is left.</summary>
        public static bool OnItsWay(GameState s, Shipment sh)
        {
            if (sh.type != ShipmentType.outbound) return false;
            if (sh.status == ShipmentStatus.inTransit) return true;
            var t = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
            return t?.status == TruckStatus.leaving;
        }

        /// <summary>When an outbound load whose truck is driving out of the yard will reach the customer.</summary>
        static double LeavingArrival(GameState s, Shipment sh)
        {
            var t = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
            double o = t?.status == TruckStatus.leaving ? t.statusSince : s.time;
            return Math.Max(s.time, o + EXIT_ALLOWANCE) + sh.transitTime;
        }

        /// <summary>
        /// Is a shipment running late? An outbound load still at the site is once its leave-by time has passed; once its
        /// truck is on its way, when it will reach the customer after the deadline. An inbound delivery is once past its
        /// deadline. A collection never is.
        /// </summary>
        public static bool RunningLate(GameState s, Shipment sh)
        {
            if (sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled || sh.collection) return false;
            if (sh.type == ShipmentType.inbound) return s.time > sh.deadline;
            if (sh.status == ShipmentStatus.inTransit) return sh.deliverAt > sh.deadline;
            if (OnItsWay(s, sh)) return LeavingArrival(s, sh) > sh.deadline;
            // loaded and being let go from its door (DockLock): late if it will pull away too late to make it
            var t = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
            if (t?.releaseAt != null) return t.releaseAt.Value + EXIT_ALLOWANCE + sh.transitTime > sh.deadline;
            return s.time > Helpers.LeaveBy(sh);
        }

        public static Tone ShipmentTone(Shipment sh, GameState s)
        {
            if (sh.status == ShipmentStatus.cancelled) return Tone.neutral;
            if (sh.status == ShipmentStatus.delivered) return sh.late ? Tone.warn : Tone.good;
            if (RunningLate(s, sh)) return Tone.bad;
            if (sh.@short > 0) return Tone.warn;
            if (sh.status == ShipmentStatus.loading || sh.status == ShipmentStatus.unloading) return Tone.good;
            return Tone.info;
        }

        /// <summary>Display status: lifecycle status, or "Delayed" once it is running late.</summary>
        public static string ShipmentStatusText(Shipment sh, GameState s) => RunningLate(s, sh) ? "Delayed" : SHIPMENT_STATUS_LABEL[sh.status];

        /// <summary>Minutes since the shift start on the clock ClockString shows.</summary>
        static double ClockMinute(double t) => Math.Floor((SHIFT_START_HOUR * 3600 + t * GAME_SECONDS_PER_SIM_SECOND) / 60);

        /// <summary>What a shipment's countdown runs to: an outbound load counts down to its leave-by time while it is at the site.</summary>
        public static ShipmentClock Clock(GameState s, Shipment sh)
        {
            bool outbound = sh.type == ShipmentType.outbound;
            bool done = sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled;
            if (sh.collection) return new ShipmentClock { label = "Deadline", countdown = "", text = "None: a collection", left = double.PositiveInfinity, late = false, due = "", eta = null };
            bool atSite = outbound && !done && !OnItsWay(s, sh);
            double until = atSite ? Helpers.LeaveBy(sh) : sh.deadline;
            string label = atSite ? "Leave by" : outbound ? "Due at customer" : "Deadline";
            string due = atSite ? $"{Format.ClockString(sh.deadline)} · {Format.FmtDuration(Format.GameMinutes(sh.transitTime))} drive" : "";
            double left = JsMath.Round(Format.GameMinutes(until - s.time));
            bool late = RunningLate(s, sh);
            // on its way: how late it will reach the customer (fixed once on the road), not how long ago the deadline was
            bool onWay = outbound && !atSite && !done;
            double arrives = onWay ? (sh.status == ShipmentStatus.inTransit ? Math.Max(sh.deliverAt, s.time) : LeavingArrival(s, sh)) : s.time;
            string countdown = done ? (sh.late ? "was late" : "") : late ? $"{Format.FmtDuration(Math.Max(1, ClockMinute(arrives) - ClockMinute(until)))} late" : $"{Format.FmtDuration(left)} left";
            string text = countdown != "" ? $"{Format.ClockString(until)} · {countdown}" : Format.ClockString(until);
            return new ShipmentClock { label = label, countdown = countdown, text = text, left = left, late = late, due = due, eta = onWay ? arrives : (double?)null };
        }

        /// <summary>Effective dock status for tables (adds loading/unloading/docking detail).</summary>
        public static DockActivityInfo DockActivity(GameState s, string dockId)
        {
            var d = s.docks[dockId];
            if (d == null) return new DockActivityInfo { label = "—", tone = Tone.neutral, progress = null, truck = null };
            var t = !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
            if (d.status == DockStatus.offline) return new DockActivityInfo { label = "Offline", tone = Tone.bad, progress = null, truck = t };
            if (t == null) return new DockActivityInfo { label = d.queue.Count > 0 ? $"Available · {d.queue.Count} queued" : "Available", tone = Tone.neutral, progress = null, truck = null };
            if (t.status == TruckStatus.movingToDock || t.status == TruckStatus.approaching || t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued)
                return new DockActivityInfo { label = "Booked", tone = Tone.info, progress = null, truck = t };
            if (t.status == TruckStatus.docking) return new DockActivityInfo { label = "Docking", tone = Tone.info, progress = null, truck = t };
            double p = TruckSystem.TruckProgress(s, t);
            if (t.status == TruckStatus.waiting) return new DockActivityInfo { label = "Waiting", tone = Tone.warn, progress = p, truck = t };
            if (t.status == TruckStatus.loading || t.status == TruckStatus.unloading) return new DockActivityInfo { label = TRUCK_STATUS_LABEL[t.status], tone = Tone.good, progress = p, truck = t };
            return new DockActivityInfo { label = TRUCK_STATUS_LABEL[t.status], tone = TRUCK_STATUS_TONE[t.status], progress = null, truck = t };
        }

        public static string TruckCargoText(GameState s, Truck t)
        {
            var sh = s.shipments[t.shipmentId];
            if (sh == null) return Format.Plural(t.cargo.Count, "pallet");
            if (t.direction == TruckDirection.inbound) return $"{sh.totalPallets - t.cargo.Count}/{sh.totalPallets}";
            return $"{t.cargo.Count}/{sh.totalPallets}";
        }

        /// <summary>"Dock 2", or at a hub's north wall "Inbound door 1": the door's name from its own record.</summary>
        public static string DoorName(GameState s, string dockId)
        {
            if (string.IsNullOrEmpty(dockId)) return "";
            var d = s.docks[dockId];
            return d != null ? DockName(d) : $"Dock {Slice(dockId, 1)}";
        }

        /// <summary>Short activity line for a truck: "Unloading 3/8 at Dock 2".</summary>
        public static string TruckActivity(GameState s, Truck t)
        {
            string dock = !string.IsNullOrEmpty(t.assignedDock) ? DoorName(s, t.assignedDock) : "";
            if (TruckSystem.AtTruckStop(s, t)) return t.note;
            switch (t.status)
            {
                case TruckStatus.scheduled:
                    return $"Arrives {Format.ClockString(t.eta)} ({Format.FmtRelative(t.eta - s.time)})";
                case TruckStatus.delayed:
                    return $"Delayed {Js.S(t.delayMinutes)} min, now {Format.ClockString(t.eta)}";
                case TruckStatus.approaching:
                    return !string.IsNullOrEmpty(t.note) ? t.note : "On the road to the gate";
                case TruckStatus.waitingAtGate:
                    return !string.IsNullOrEmpty(t.note) ? t.note : "At the gate";
                case TruckStatus.queued:
                    return !string.IsNullOrEmpty(t.note) ? t.note : "Waiting in staging";
                case TruckStatus.movingToDock:
                    return $"Heading to {dock}";
                case TruckStatus.docking:
                    return $"Reversing onto {dock}";
                case TruckStatus.loading:
                case TruckStatus.unloading:
                    // being locked onto its door, or let go from it (DockLock): the note says what is being done
                    if ((DockLock.Securing(s, t) || DockLock.Releasing(t)) && !string.IsNullOrEmpty(t.note)) return $"{t.note} · {dock}";
                    // at a conveyor door the dock crew lifts the load onto the conveyor
                    if (t.status == TruckStatus.unloading && !string.IsNullOrEmpty(t.assignedDock) && s.docks[t.assignedDock]?.conveyor == DockConveyor.fitted) return $"Unloading {TruckCargoText(s, t)} onto the conveyor at {dock}";
                    return $"{TRUCK_STATUS_LABEL[t.status]} {TruckCargoText(s, t)} at {dock}";
                case TruckStatus.waiting:
                    return $"{(!string.IsNullOrEmpty(t.note) ? t.note : "Waiting")} · {dock}";
                case TruckStatus.leaving:
                    return !string.IsNullOrEmpty(t.note) ? t.note : "Leaving the site";
                case TruckStatus.inTransit:
                    return $"On the way to {t.destination}";
                default:
                    return TRUCK_STATUS_LABEL[t.status];
            }
        }

        /// <summary>"Unloading TRK-2481 at Dock 2" style line for a forklift.</summary>
        public static string ForkliftActivity(GameState s, Forklift f, SiteLayout L = null)
        {
            if (f.status == ForkliftStatus.broken) return $"{(Maintenance.InService(s, f) ? "In service" : "Broken down")}, back {Format.FmtRelative(f.brokenUntil - s.time)}";
            // the operator's walk-round before the shift's first job (PreUseCheck)
            if (PreUseCheck.Checking(s, f) && string.IsNullOrEmpty(f.taskId)) return $"Pre-use check: forks, tyres, brakes, horn, lights; ready {Format.FmtRelative(f.checkUntil.Value - s.time)}";
            // parked while its operator has their rest break (StaffBreaks)
            var resting = string.IsNullOrEmpty(f.taskId) ? StaffSystem.OnBreakFrom(s, f) : null;
            if (resting != null && !(f.steps.At(f.stepIndex) is StepCharge)) return $"Parked: {resting.name.Split(' ')[0]} is on a rest break until {Format.ClockString(resting.restUntil.Value)}";
            var step = f.steps.At(f.stepIndex);
            if (step is StepCharge sc) return $"Charging at {sc.chargerId}";
            if (string.IsNullOrEmpty(f.taskId))
            {
                // the charger is booked as it sets off: plugged in only once it gets there
                StepCharge plug = null;
                for (int i = f.stepIndex < 0 ? 0 : f.stepIndex; i < f.steps.Count; i++)
                    if (f.steps[i] is StepCharge c)
                    {
                        plug = c;
                        break;
                    }
                if (plug != null) return $"Heading to charger {plug.chargerId}";
                if (!string.IsNullOrEmpty(f.chargerId)) return $"Parked at charger {f.chargerId}";
                if (f.chargeAfterJobSet) return "Waiting for a free charger";
                if (f.steps.Count > 0) return "Repositioning";
                return f.manual ? "Holding position" : "Waiting for work";
            }
            var task = s.tasks[f.taskId];
            if (task == null) return "Working";
            if (!string.IsNullOrEmpty(f.waitingFor))
            {
                string z = f.waitingFor;
                string where = z.StartsWith("dock:", StringComparison.Ordinal) ? $"Dock {Slice(z, 6)}" : z.StartsWith("aisle:", StringComparison.Ordinal) ? $"aisle {Slice(z, 7)}" : z;
                return $"Waiting for {where} to clear";
            }
            string dock = !string.IsNullOrEmpty(task.dockId) ? $"Dock {Slice(task.dockId, 1)}" : "";
            switch (task.type)
            {
                case TaskType.unload:
                    return $"Unloading {task.truckId ?? ""} at {dock}";
                case TaskType.load:
                    return $"Loading {task.truckId ?? ""} at {dock}";
                case TaskType.pick:
                {
                    var sh = !string.IsNullOrEmpty(task.shipmentId) ? s.shipments[task.shipmentId] : null;
                    return $"Picking for {sh?.id ?? "order"}{(!string.IsNullOrEmpty(f.carried) ? " → staging" : "")}";
                }
                case TaskType.putaway:
                    return "Putting stock away";
                case TaskType.recount:
                    return "Recounting a rack slot";
                case TaskType.move:
                {
                    if (f.steps.At(f.stepIndex) is StepHold) return "Holding a pallet: awaiting orders";
                    string dest = !string.IsNullOrEmpty(task.destSlot) && L != null ? L.slots[task.destSlot]?.label ?? "" : "";
                    if (s.slotting?.move?.taskId == task.id) return $"Re-slotting{(dest != "" ? $" to {dest}" : "")} (quiet time)";
                    return dest != "" ? $"Moving pallet to {dest}" : "Moving a pallet";
                }
                default:
                    return "Working";
            }
        }

        public static string EntityLabel(GameState s, EntityRef r)
        {
            switch (r.kind)
            {
                case EntityKind.dock:
                    return DoorName(s, r.id);
                case EntityKind.stall:
                    return $"Staging bay {(int.TryParse(r.id, out var n) ? n + 1 : 0)}";
                case EntityKind.charger:
                    return $"Charger {r.id}";
                case EntityKind.tractor:
                    return $"Yard tractor {r.id}";
                case EntityKind.staff:
                    return s.staff?[r.id]?.name ?? r.id;
                case EntityKind.warehouse:
                    return s.siteName;
                case EntityKind.gate:
                    return "Site gate";
                default:
                    return r.id;
            }
        }

        /// <summary>World position used to focus the camera on an entity (plan coordinates: x east, y up, z south).</summary>
        public static (double x, double y, double z)? EntityWorldPos(GameState s, SiteLayout L, EntityRef r)
        {
            switch (r.kind)
            {
                case EntityKind.truck:
                {
                    var t = s.trucks[r.id];
                    if (t == null || !t.spawned) return null;
                    var c = Helpers.TruckCenter(t);
                    return (c.x, 0, c.z);
                }
                case EntityKind.forklift:
                {
                    var f = s.forklifts[r.id];
                    return f != null ? (f.x, FLOOR_Y, f.z) : ((double, double, double)?)null;
                }
                case EntityKind.pallet:
                {
                    var p = s.pallets[r.id];
                    if (p == null) return null;
                    var wp = Helpers.PalletWorldPos(s, L, p);
                    if (!wp.visible && p.loc is PalletOnTruck pt)
                    {
                        var t = s.trucks[pt.truckId];
                        if (t != null && t.spawned)
                        {
                            var c = Helpers.TruckCenter(t);
                            return (c.x, 0, c.z);
                        }
                        return null;
                    }
                    return (wp.x, wp.y, wp.z);
                }
                case EntityKind.dock:
                    return (DockX(r.id), 0, DockWallZ(r.id) + DockDir(r.id) * 3);
                case EntityKind.slot:
                {
                    var d = L.slots[r.id];
                    return d != null ? (d.x, d.y, d.z) : ((double, double, double)?)null;
                }
                case EntityKind.stall:
                {
                    if (!int.TryParse(r.id, out var i) || i < 0 || i >= STALL_XS.Length) return null;
                    return (STALL_XS[i], 0, (STALL_Z.north + STALL_Z.south) / 2);
                }
                case EntityKind.charger:
                {
                    var c = L.chargers.Find(k => k.id == r.id);
                    return c != null ? (c.x, FLOOR_Y, c.z) : ((double, double, double)?)null;
                }
                case EntityKind.tractor:
                {
                    var y = s.yard?.tractor;
                    if (y == null) return null;
                    return ((y.pts[0].x + y.pts[1].x) / 2, 0, (y.pts[0].z + y.pts[1].z) / 2);
                }
                case EntityKind.staff:
                {
                    var m = s.staff?[r.id];
                    if (m == null || m.status == StaffStatus.offsite) return null;
                    return (m.x, m.indoor ? FLOOR_Y : 0, m.z);
                }
                case EntityKind.warehouse:
                    return ((L.building.x0 + L.building.x1) / 2, 0, (L.building.z0 + L.building.z1) / 2);
                case EntityKind.gate:
                    return (LANES.spine.x, 0, LANES.gateZ);
                case EntityKind.shipment:
                {
                    var sh = s.shipments[r.id];
                    if (!string.IsNullOrEmpty(sh?.truckId)) return EntityWorldPos(s, L, new EntityRef(EntityKind.truck, sh.truckId));
                    return null;
                }
                default:
                    return null;
            }
        }

        /// <summary>Is the entity inside the warehouse (needs the cutaway to be seen)?</summary>
        public static bool IsInterior(GameState s, EntityRef r)
        {
            if (r == null) return false;
            if (r.kind == EntityKind.forklift || r.kind == EntityKind.slot || r.kind == EntityKind.charger) return true;
            if (r.kind == EntityKind.staff) return s.staff?[r.id]?.indoor == true;
            if (r.kind == EntityKind.pallet)
            {
                var p = s.pallets[r.id];
                return p != null && (p.loc is PalletInSlot || p.loc is PalletOnForklift || p.loc is PalletWithStaff || p.loc is PalletOnConveyor);
            }
            return false;
        }

        public static string PalletTitle(GameState s, string id)
        {
            var p = s.pallets[id];
            return p != null ? Products.Product(p.sku).name : id;
        }

        public static string CarrierName(string id) => Carriers.Carrier(id).name;

        public static double MinutesLeft(GameState s, double simTime) => JsMath.Round(Format.GameMinutes(simTime - s.time));
    }
}
