using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;

namespace WareFlow.Sim.Systems
{
    public sealed class MoveOption
    {
        /// <summary>Game minutes from the booking as it stands (negative: earlier).</summary>
        public double minutes;
        public bool ok;
        /// <summary>Why it is refused (empty when it is not).</summary>
        public string reason;
        /// <summary>The arrival it would have.</summary>
        public double eta;
        /// <summary>Game minutes it would leave before it must be done by, less its own door time.</summary>
        public double spare;
    }

    public sealed class MoveResult
    {
        public bool ok;
        public string message;
        /// <summary>What it cost (0 when the office's free changes covered it).</summary>
        public double fee;
    }

    /// <summary>One move the Dock schedule's spread planner proposes: a truck and how far its booking moves.</summary>
    public sealed class PlannedMove
    {
        public string truckId;
        public double minutes;
    }

    /// <summary>
    /// Dock appointments (the original `systems/appointments.ts`): the site asks a carrier for another slot for a truck
    /// that is booked but has not set off yet, so arrivals bunched at the rush spread over the quieter quarter-hours
    /// either side. A truck's booked arrival and its setting off move together by a quarter of an hour at a time; its
    /// deadline, load, client, pay and penalty never move. Express and rush loads, collections, the guided shift's trucks
    /// and a truck held up on the road keep their bookings. Each quarter-hour slot takes no more booked arrivals of a
    /// direction than the doors that direction may use. Nothing here runs in the tick and nothing draws a random number.
    /// </summary>
    public static class Appointments
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        public static AppointmentBook EmptyAppointments(int day = 1) => new AppointmentBook { day = day, free = 0, charged = 0, fees = 0, later = 0, earlier = 0 };

        /// <summary>Today's rebookings (a book from an earlier day reads as empty: nothing is reset in the tick).</summary>
        public static AppointmentBook BookToday(GameState s)
        {
            var b = s.appointments;
            return b != null && b.day == s.day ? b : EmptyAppointments(s.day);
        }

        /// <summary>Changes a day the site office makes for nothing: the routine ones, and more per logistics coordinator on the roster.</summary>
        public static int FreeAllowance(GameState s) => APPOINTMENTS.freePerDay + APPOINTMENTS.perCoordinator * OfficeEffects.OfficeStaff(s, OfficeRole.logistics).Count;

        /// <summary>Free changes left today.</summary>
        public static int FreeLeft(GameState s) => Math.Max(0, FreeAllowance(s) - BookToday(s).free);

        /// <summary>Does a dock take trucks of this direction (a conveyor door takes deliveries only; one being fitted takes none)?</summary>
        public static bool DockTakes(Dock d, TruckDirection dir)
        {
            if (d.conveyor == DockConveyor.fitting) return false;
            if (d.conveyor == DockConveyor.fitted) return dir == TruckDirection.inbound;
            return d.mode == DockMode.any || (d.mode == DockMode.inbound ? dir == TruckDirection.inbound : dir == TruckDirection.outbound);
        }

        /// <summary>Doors that take a direction's trucks (open to it, whether or not a fault has one shut just now).</summary>
        public static int DoorsFor(GameState s, TruckDirection dir) => s.docks.CountWhere(d => DockTakes(d, dir));

        /// <summary>The quarter-hour slot of a sim time (counted from the first midnight).</summary>
        public static int SlotOf(double time) => (int)Math.Floor((SHIFT_START_HOUR * 60 + Format.GameMinutes(time)) / APPOINTMENTS.step);

        /// <summary>Pallets still to cross a truck's door: aboard a delivery, still to load on an order.</summary>
        public static double PalletsLeft(GameState s, Truck t)
        {
            if (t.direction == TruckDirection.inbound) return t.cargo.Count;
            var sh = s.shipments[t.shipmentId];
            return sh != null ? Math.Max(0, sh.totalPallets - sh.loaded - sh.@short) : t.cargo.Count;
        }

        /// <summary>Game minutes a truck is likely to hold its door: the manoeuvres and its pallets, as the capacity forecast counts them.</summary>
        public static double DoorMinutes(GameState s, Truck t, bool conveyor = false)
        {
            double per = conveyor ? WORKLOAD.conveyorPerPallet : WORKLOAD.dockPerPallet;
            double scale = t.direction == TruckDirection.inbound ? DockQueue.DOOR_QUEUE.inScale : DockQueue.DOOR_QUEUE.outScale;
            return (WORKLOAD.dockBase + PalletsLeft(s, t) * per) * scale;
        }

        /// <summary>The latest a truck can be done by at this site: a delivery's deadline, an order's leave-by.</summary>
        public static double DoneBy(GameState s, Truck t)
        {
            var sh = s.shipments[t.shipmentId];
            return sh != null ? Helpers.LeaveBy(sh) : t.deadline;
        }

        /// <summary>Why this truck's booking cannot move at all, or null if it can (some of its moves may still be refused).</summary>
        public static string MoveBlock(GameState s, Truck t)
        {
            if (t == null) return "That truck is not booked at this site.";
            if (t.tutorial) return $"{t.id} belongs to the guided shift.";
            if (t.spawned || (t.status != TruckStatus.scheduled && t.status != TruckStatus.delayed)) return $"{t.id} is already on its way in.";
            if (t.status == TruckStatus.delayed) return $"{t.id} is held up on the road: it comes when it can.";
            var sh = s.shipments[t.shipmentId];
            if (sh == null || sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled) return $"{t.id} has no live shipment.";
            if (sh.collection) return $"{t.id} is the client's own truck collecting its stock: it keeps its slot.";
            if (sh.priority == Priority.express) return $"{t.id} is an express load: the customer's slot is fixed.";
            if (sh.priority == Priority.rush) return $"{t.id} is a rush order: it comes as soon as it can.";
            if (Format.GameMinutes(t.spawnAt - s.time) < APPOINTMENTS.noticeMinutes) return $"{t.id} is about to set off: too late to rebook it.";
            return null;
        }

        /// <summary>The moves a booking is offered, a quarter of an hour apart.</summary>
        public static readonly double[] MOVE_STEPS = { -APPOINTMENTS.step, APPOINTMENTS.step, 2 * APPOINTMENTS.step, 3 * APPOINTMENTS.step };

        /// <summary>
        /// Whether a booking can move by `minutes` from where it stands, and why not. `planned` holds moves not made yet (the
        /// spread planner's), in sim seconds per truck, counted where they would put their trucks when a slot is checked.
        /// </summary>
        public static MoveOption CheckMove(GameState s, Truck t, double minutes, Dictionary<string, double> planned = null)
        {
            double delta = minutes * MIN;
            double eta = t.eta + delta;
            double spare = Format.GameMinutes(DoneBy(s, t) - eta) - DoorMinutes(s, t) - APPOINTMENTS.keepMargin;
            MoveOption No(string reason) => new MoveOption { minutes = minutes, ok = false, reason = reason, eta = eta, spare = spare };
            string block = MoveBlock(s, t);
            if (block != null) return No(block);
            if (!Js.Finite(minutes) || minutes == 0 || minutes % APPOINTMENTS.step != 0) return No($"Bookings move by {Js.S(APPOINTMENTS.step)} minutes at a time.");
            double booked = t.appointment?.bookedEta ?? t.eta;
            double from = Format.GameMinutes(eta - booked);
            if (from > APPOINTMENTS.maxLater + 1e-6) return No($"The carrier can't come more than {Js.S(APPOINTMENTS.maxLater)} minutes after its first booking ({Format.ClockString(booked)}).");
            if (from < -APPOINTMENTS.maxEarlier - 1e-6) return No($"The carrier can't come more than {Js.S(APPOINTMENTS.maxEarlier)} minutes before its first booking ({Format.ClockString(booked)}).");
            // earlier: the driver still needs the notice before setting off
            if (delta < 0 && Format.GameMinutes(t.spawnAt + delta - s.time) < APPOINTMENTS.noticeMinutes) return No($"Too soon: the driver needs {Js.S(APPOINTMENTS.noticeMinutes)} minutes' notice to set off earlier.");
            // later: the deadline stays, so it must still leave time to be handled
            if (delta > 0 && spare < 0)
            {
                string what = t.direction == TruckDirection.inbound ? "unloaded" : "loaded and out of the gate";
                return No($"Its deadline stays at {Format.ClockString(DoneBy(s, t))}: arriving at {Format.ClockString(eta)} would leave too little time to be {what}.");
            }
            // the slot: no more booked arrivals of a direction than the doors it may use
            int doors = DoorsFor(s, t.direction);
            if (doors == 0) return No($"No door takes {(t.direction == TruckDirection.inbound ? "deliveries" : "orders")} at the moment.");
            int slot = SlotOf(eta);
            int inSlot = 0;
            foreach (var o in s.trucks.ValuesInPlace)
            {
                if (o.id == t.id || o.direction != t.direction || o.checkedIn) continue;
                if (o.status != TruckStatus.scheduled && o.status != TruckStatus.delayed && o.status != TruckStatus.approaching) continue;
                double moved = planned != null && planned.TryGetValue(o.id, out var pm) ? pm : 0;
                if (SlotOf(o.eta + moved) == slot) inSlot++;
            }
            if (inSlot >= doors)
            {
                string label = Format.ClockString(slot * APPOINTMENTS.step * MIN - SHIFT_START_HOUR * 60 * MIN);
                return No($"The {label} slot already has {(t.direction == TruckDirection.inbound ? Format.Plural(inSlot, "delivery", "deliveries") : Format.Plural(inSlot, "order"))} booked for {Format.Plural(doors, "door")}.");
            }
            return new MoveOption { minutes = minutes, ok = true, reason = "", eta = eta, spare = spare };
        }

        /// <summary>Move a booked arrival by `minutes` (a quarter-hour step): checked again here, whatever the screen allowed.</summary>
        public static MoveResult MoveArrival(SimContext ctx, string truckId, double minutes, Dictionary<string, double> planned = null)
        {
            var s = ctx.s;
            var t = s.trucks[truckId];
            if (t == null) return new MoveResult { ok = false, message = "That truck is not booked at this site.", fee = 0 };
            var check = CheckMove(s, t, minutes, planned);
            if (!check.ok) return new MoveResult { ok = false, message = check.reason, fee = 0 };
            var book = s.appointments = BookToday(s);
            bool free = book.free < FreeAllowance(s);
            double fee = free ? 0 : APPOINTMENTS.fee;
            if (fee != 0)
            {
                Helpers.Spend(ctx, fee, $"Rebooking {t.id}", LedgerKind.fee);
                book.charged++;
                book.fees += fee;
            }
            else book.free++;
            var a = t.appointment ??= new TruckAppointment { bookedEta = t.eta, bookedSpawnAt = t.spawnAt, changes = 0, changedAt = s.time, free = 0, fees = 0, day = s.day };
            if (a.day != s.day)
            {
                a.day = s.day;
                a.free = 0;
            }
            double before = Format.GameMinutes(t.eta - a.bookedEta);
            double delta = minutes * MIN;
            t.eta += delta;
            t.spawnAt += delta;
            var sh = s.shipments[t.shipmentId];
            if (sh != null) sh.eta = t.eta;
            a.changes++;
            a.changedAt = s.time;
            if (fee != 0) a.fees += fee;
            else a.free++;
            // today's later/earlier count: where the booking stands against its first slot
            Tally(book, before, Format.GameMinutes(t.eta - a.bookedEta));
            if (Math.Abs(t.eta - a.bookedEta) < 1e-6) t.appointment = null;
            string when = Format.ClockString(t.eta);
            string keep = Format.ClockString(DoneBy(s, t));
            string cost = fee != 0 ? $" The carrier charged ${Js.S(fee)}." : "";
            return new MoveResult { ok = true, message = $"{t.id} now arrives at {when} (its deadline stays {keep}).{cost}", fee = fee };
        }

        /// <summary>Count a booking's change against its first slot in today's later/earlier figures.</summary>
        static void Tally(AppointmentBook book, double before, double after)
        {
            int Side(double m) => m > 1e-6 ? 1 : m < -1e-6 ? -1 : 0;
            int a = Side(before);
            int b = Side(after);
            if (a == b) return;
            if (a == 1) book.later = Math.Max(0, book.later - 1);
            else if (a == -1) book.earlier = Math.Max(0, book.earlier - 1);
            if (b == 1) book.later++;
            else if (b == -1) book.earlier++;
        }

        /// <summary>Put a moved booking back in its first slot, if the driver has not been told to set off yet.</summary>
        public static MoveResult UndoArrival(SimContext ctx, string truckId)
        {
            var s = ctx.s;
            var t = s.trucks[truckId];
            var a = t?.appointment;
            if (t == null || a == null) return new MoveResult { ok = false, message = "That booking has not been moved.", fee = 0 };
            string block = MoveBlock(s, t);
            if (block != null) return new MoveResult { ok = false, message = block, fee = 0 };
            if (Format.GameMinutes(a.bookedSpawnAt - s.time) < APPOINTMENTS.noticeMinutes) return new MoveResult { ok = false, message = $"Too late: the driver would have had to set off at {Format.ClockString(a.bookedSpawnAt)}.", fee = 0 };
            var book = s.appointments = BookToday(s);
            Tally(book, Format.GameMinutes(t.eta - a.bookedEta), 0);
            if (a.day == s.day) book.free = Math.Max(0, book.free - a.free);
            t.eta = a.bookedEta;
            t.spawnAt = a.bookedSpawnAt;
            var sh = s.shipments[t.shipmentId];
            if (sh != null) sh.eta = t.eta;
            t.appointment = null;
            string back = a.day == s.day && a.free != 0 ? $" {a.free} free change{(a.free == 1 ? "" : "s")} back." : "";
            return new MoveResult { ok = true, message = $"{t.id} is back in its {Format.ClockString(t.eta)} slot.{back}", fee = 0 };
        }
    }
}
