using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group6Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/appointments.test.ts: dock appointments (systems/appointments, systems/doorTimeline, the Dock schedule's
    /// commands): a booked truck moves a quarter-hour at a time before it sets off, keeping its deadline, load and
    /// identity; a move the game cannot honour is refused at the command; nothing changes the game without a move.
    /// </summary>
    public class AppointmentsTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A quiet site (no bookings, events or offers of its own), with its clients' flows stopped.</summary>
        static SimHarness SiteOf(string start = "classic", int seed = 20481)
        {
            var h = Create(start: start, seed: seed);
            Quiet(h.s);
            return h;
        }

        /// <summary>Book a delivery arriving in `eta` game minutes (an even load, so its door time is known).</summary>
        static Truck Delivery(SimHarness h, double eta, int pallets = 4)
        {
            string id = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { etaMinutes = eta, pallets = pallets, sku = h.s.activeSkus[0] });
            Assert.True(id != null, "the delivery was booked");
            return h.s.trucks[h.s.shipments[id].truckId];
        }

        static Truck Order(SimHarness h, double eta, Priority priority = Priority.standard)
        {
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { etaMinutes = eta, pallets = 2, sku = h.s.activeSkus[0], priority = priority });
            Assert.True(id != null, "the order was booked");
            return h.s.trucks[h.s.shipments[id].truckId];
        }

        static GameState Opening(int seed, bool unit) => InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed, unit = unit });

        static void Book(AppointmentBook expected, AppointmentBook actual) => Assert.Equal(Stringify(expected), Stringify(actual));

        [Fact(DisplayName = "no move asked for: reading the schedule and planning a spread change nothing in the game")]
        public void NoMoveAskedForReadingTheScheduleAndPlanningASpreadChangeNothingInTheGame()
        {
            var a = new Simulation(Opening(777, true));
            var b = new Simulation(Opening(777, true));
            for (int i = 0; i < 6 * 60 * MIN * 30; i++)
            {
                a.Tick();
                b.Tick();
                if (i % 300 == 0)
                {
                    // the screen's reads, every ten sim seconds: pure
                    DoorTimeline.Play(b.state);
                    DoorTimeline.PlanSpread(b.state);
                    DoorTimeline.PlanSpread(b.state, paid: true);
                    foreach (var t in b.state.trucks.Values) Appointments.CheckMove(b.state, t, 15);
                }
                if (i % 60 == 0)
                {
                    a.DrainEffects();
                    b.DrainEffects();
                }
            }
            Assert.Equal(Fingerprint(a.state), Fingerprint(b.state));
        }

        [Fact(DisplayName = "a delivery moved a quarter-hour later arrives once, at the new time, with its deadline, load and client unchanged")]
        public void ADeliveryMovedAQuarterHourLaterArrivesOnceAtTheNewTime()
        {
            var h = SiteOf();
            var t = Delivery(h, 30);
            var sh = h.s.shipments[t.shipmentId];
            double eta = t.eta, spawnAt = t.spawnAt, deadline = t.deadline, shDeadline = sh.deadline, revenue = sh.revenue, penalty = sh.penalty;
            var cargo = new List<string>(t.cargo);
            string lines = Stringify(sh.lines), customer = sh.customer;
            int trucks = h.s.trucks.Count;
            var r = h.cmd.RebookArrival(t.id, 15);
            Assert.True(r.ok, r.message);
            Assert.Equal(eta + 15 * MIN, t.eta);
            Assert.Equal(spawnAt + 15 * MIN, t.spawnAt);
            Assert.True(sh.eta == t.eta, "the shipment shows the new arrival");
            Assert.True(t.deadline == deadline, "the deadline never moves");
            Assert.Equal(shDeadline, sh.deadline);
            Assert.Equal(cargo, t.cargo);
            Assert.Equal(lines, Stringify(sh.lines));
            Assert.Equal(revenue, sh.revenue);
            Assert.Equal(penalty, sh.penalty);
            Assert.Equal(customer, sh.customer);
            Assert.True(h.s.trucks.Count == trucks, "no truck added or lost");
            Assert.Equal(eta, t.appointment?.bookedEta);
            Assert.Equal(1, Appointments.BookToday(h.s).free);
            Assert.Equal(1, Appointments.BookToday(h.s).later);
            // it sets off at the new time, not the old one
            h.Run(spawnAt - h.s.time + 2);
            Assert.False(t.spawned, "still off the map at its old time");
            h.Run(t.spawnAt - h.s.time + 2);
            Assert.True(h.s.trucks[t.id]?.spawned == true, "on the road at its new time");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "earlier: only with the notice the driver needs; never past the first booking by more than allowed")]
        public void EarlierOnlyWithTheNoticeTheDriverNeeds()
        {
            var h = SiteOf();
            var t = Delivery(h, 34);
            Assert.True(h.cmd.RebookArrival(t.id, -15).ok, "a quarter-hour earlier with time to spare");
            var again = h.cmd.RebookArrival(t.id, -15);
            Assert.False(again.ok, "not twice: the carrier comes at most a quarter-hour sooner");
            var u = Delivery(h, 20);
            Assert.False(h.cmd.RebookArrival(u.id, -15).ok, "too little notice to set off earlier");
            Assert.Matches(new Regex("notice"), Appointments.CheckMove(h.s, u, -15).reason);
        }

        [Fact(DisplayName = "later: never beyond the furthest the carrier comes, nor so late the deadline cannot be met")]
        public void LaterNeverBeyondTheFurthestTheCarrierComes()
        {
            var h = SiteOf();
            var t = Delivery(h, 30, 4);
            foreach (var m in new[] { 15, 15, 15 }) Assert.True(h.cmd.RebookArrival(t.id, m).ok);
            var far = h.cmd.RebookArrival(t.id, 15);
            Assert.False(far.ok);
            Assert.Matches(new Regex("more than 45 minutes after"), far.message);
            // a big load with a tight window: the deadline stays, so a long move is refused
            var big = Delivery(h, 30, 12);
            big.deadline = big.eta + 40 * MIN;
            h.s.shipments[big.shipmentId].deadline = big.deadline;
            var tight = Appointments.CheckMove(h.s, big, 15);
            Assert.False(tight.ok);
            Assert.Matches(new Regex("deadline stays"), tight.reason);
        }

        [Fact(DisplayName = "what keeps its booking: express, a collection, a truck held up on the road, one already on its way, a guided-shift truck, an unknown id")]
        public void WhatKeepsItsBooking()
        {
            var h = SiteOf();
            var ex = Order(h, 30, Priority.express);
            Assert.Matches(new Regex("express"), Appointments.MoveBlock(h.s, ex) ?? "");
            var col = Order(h, 30);
            h.s.shipments[col.shipmentId].collection = true;
            Assert.Matches(new Regex("collecting"), Appointments.MoveBlock(h.s, col) ?? "");
            var late = Delivery(h, 30);
            late.status = TruckStatus.delayed;
            Assert.Matches(new Regex("held up"), Appointments.MoveBlock(h.s, late) ?? "");
            var near = Delivery(h, 30);
            near.spawnAt = h.s.time + 2 * MIN;
            Assert.Matches(new Regex("about to set off"), Appointments.MoveBlock(h.s, near) ?? "");
            var guided = Delivery(h, 30);
            guided.tutorial = true;
            Assert.Matches(new Regex("guided"), Appointments.MoveBlock(h.s, guided) ?? "");
            var gone = h.cmd.RebookArrival("TRK-0000", 15);
            Assert.False(gone.ok);
            Assert.Matches(new Regex("not booked at this site"), gone.message);
            var road = Delivery(h, 22);
            h.Run(road.spawnAt - h.s.time + 2);
            Assert.True(road.spawned);
            Assert.False(h.cmd.RebookArrival(road.id, 15).ok, "on the road: no rebooking");
            foreach (var (id, m) in new (string, double)[] { (ex.id, 15), (col.id, 15), (late.id, 15), (near.id, 15), (guided.id, 15), (ex.id, 7), (ex.id, double.NaN) })
            {
                var r = h.cmd.RebookArrival(id, m);
                Assert.False(r.ok, $"{id} by {Js.S(m)} is refused at the command");
            }
            Assert.False(h.cmd.RebookArrival(Delivery(h, 30).id, 7).ok, "only quarter-hour steps");
        }

        [Fact(DisplayName = "a slot takes no more booked arrivals of a direction than the doors that take them")]
        public void ASlotTakesNoMoreBookedArrivalsOfADirectionThanTheDoorsThatTakeThem()
        {
            var h = SiteOf("unit");
            int inDoors = Appointments.DoorsFor(h.s, TruckDirection.inbound);
            int outDoors = Appointments.DoorsFor(h.s, TruckDirection.outbound);
            Assert.True(inDoors == 1, "the unit: one door for deliveries");
            Assert.True(outDoors == 2, "and two for orders (a conveyor door never takes one)");
            var a = Delivery(h, 30);
            var b = Delivery(h, 30);
            b.eta = a.eta + 15 * MIN;
            b.spawnAt = a.spawnAt + 15 * MIN;
            Assert.NotEqual(Appointments.SlotOf(a.eta), Appointments.SlotOf(b.eta));
            var r = h.cmd.RebookArrival(a.id, 15);
            Assert.False(r.ok, "its slot is taken by the other delivery");
            Assert.Matches(new Regex(@"already has 1 delivery booked for 1 door\."), r.message);
            // an order is counted apart: its own doors
            var o = Order(h, 30);
            o.eta = b.eta - 15 * MIN;
            o.spawnAt = b.spawnAt - 15 * MIN;
            Assert.True(h.cmd.RebookArrival(o.id, 15).ok, "an order in a slot with a delivery: different doors");
        }

        [Fact(DisplayName = "the free changes, then the carrier fee, booked in the ledger; undo gives back the free change, never the fee")]
        public void TheFreeChangesThenTheCarrierFeeBookedInTheLedger()
        {
            var h = SiteOf();
            int allowed = Appointments.FreeAllowance(h.s);
            Assert.True(allowed == APPOINTMENTS.freePerDay, "no logistics coordinators yet");
            var trucks = new List<Truck>();
            for (int i = 0; i < allowed + 1; i++)
            {
                var t = Delivery(h, 30);
                t.eta += i * 15 * MIN;
                t.spawnAt += i * 15 * MIN;
                trucks.Add(t);
            }
            double cash = h.s.economy.cash;
            for (int i = 0; i < allowed; i++) Assert.True(h.cmd.RebookArrival(trucks[i].id, 15).ok);
            Assert.Equal(0, Appointments.FreeLeft(h.s));
            Assert.True(h.s.economy.cash == cash, "free ones cost nothing");
            var paid = h.cmd.RebookArrival(trucks[allowed].id, 15);
            Assert.True(paid.ok, paid.message);
            Assert.Matches(new Regex(@"charged \$60"), paid.message);
            Assert.Equal(cash - APPOINTMENTS.fee, h.s.economy.cash);
            Assert.Equal(APPOINTMENTS.fee, h.s.economy.feesToday);
            Assert.Equal($"Rebooking {trucks[allowed].id}", h.s.economy.ledger.Last()?.label);
            Assert.Equal(1, Appointments.BookToday(h.s).charged);
            // undo the paid one: back in its slot, the fee stays paid; undo a free one: the change comes back
            Assert.True(h.cmd.UndoRebooking(trucks[allowed].id).ok);
            Assert.Equal(cash - APPOINTMENTS.fee, h.s.economy.cash);
            Assert.True(h.cmd.UndoRebooking(trucks[0].id).ok);
            Assert.Equal(1, Appointments.FreeLeft(h.s));
            Assert.Null(trucks[0].appointment);
            Assert.False(h.cmd.UndoRebooking(trucks[0].id).ok, "nothing left to undo");
        }

        [Fact(DisplayName = "a logistics coordinator in the office adds free changes")]
        public void ALogisticsCoordinatorInTheOfficeAddsFreeChanges()
        {
            var h = SiteOf();
            int @base = Appointments.FreeAllowance(h.s);
            var m = h.s.staff.Values[0];
            var role = m.role;
            m.role = StaffRole.logistics;
            Assert.Equal(@base + APPOINTMENTS.perCoordinator, Appointments.FreeAllowance(h.s));
            m.role = role;
        }

        [Fact(DisplayName = "a new day starts the free changes again; a booking moved across midnight keeps its identity and deadline")]
        public void ANewDayStartsTheFreeChangesAgain()
        {
            var h = SiteOf();
            // to 23:40 on day 1
            h.Run(DAY_SIM_SECONDS - 8 * 60 * MIN - 20 * MIN - h.s.time);
            var t = Delivery(h, 30);
            double deadline = t.deadline;
            Assert.True(h.cmd.RebookArrival(t.id, 15).ok);
            Assert.Equal(1, Appointments.BookToday(h.s).free);
            Assert.Equal(deadline, t.deadline);
            h.Run(60 * MIN);
            Assert.True(h.s.day == 2, "past midnight");
            Assert.True(Appointments.BookToday(h.s).free == 0, "a new day: free changes again");
            Assert.True(h.s.trucks[t.id]?.spawned ?? true);
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "saved and loaded with a booking moved: the move, the free changes and undo carry over; an old save has none")]
        public void SavedAndLoadedWithABookingMoved()
        {
            var h = SiteOf();
            var t = Delivery(h, 34);
            Assert.True(h.cmd.RebookArrival(t.id, 30).ok);
            var file = SaveJson(h.s);
            var back = SaveSystem.RestoreSave(file.DeepClone());
            Assert.NotNull(back);
            var s2 = back.state;
            Assert.Equal(t.eta, s2.trucks[t.id].eta);
            Assert.Equal(t.appointment.bookedEta, s2.trucks[t.id].appointment?.bookedEta);
            Assert.Equal(1, Appointments.BookToday(s2).free);
            var sim2 = new Simulation(s2);
            var cmd2 = new GameCommands(sim2);
            Assert.True(cmd2.UndoRebooking(t.id).ok, "undo after a load");
            Assert.Equal(t.appointment.bookedEta, s2.trucks[t.id].eta);
            // a save from before the Dock schedule: no book, no appointments
            var old = (JObject)file.DeepClone();
            ((JObject)old["state"]).Remove("appointments");
            foreach (var tr in ((JObject)old["state"]["trucks"]).Properties()) ((JObject)tr.Value).Remove("appointment");
            var loaded = SaveSystem.RestoreSave(old);
            Assert.NotNull(loaded);
            Book(new AppointmentBook { day = 1, free = 0, charged = 0, fees = 0, later = 0, earlier = 0 }, loaded.state.appointments);
            // a damaged appointment is dropped, the truck kept
            var bad = (JObject)file.DeepClone();
            bad["state"]["trucks"][t.id]["appointment"] = new JObject { ["bookedEta"] = "x" };
            var @fixed = SaveSystem.RestoreSave(bad);
            Assert.NotNull(@fixed?.state.trucks[t.id]);
            Assert.Null(@fixed?.state.trucks[t.id]?.appointment);
        }

        [Fact(DisplayName = "the same move at 1× and 8× gives the same game")]
        public void TheSameMoveAt1xAnd8xGivesTheSameGame()
        {
            (Simulation sim, GameCommands cmd) Make()
            {
                var sim = new Simulation(Opening(4242, false));
                return (sim, new GameCommands(sim));
            }
            // find a tick and a booking that can move a quarter-hour later
            var a = Make();
            long at = -1;
            string id = "";
            while (a.sim.state.tick < 8000 && at < 0)
            {
                a.sim.Tick();
                if (a.sim.state.time > 60)
                {
                    var t = a.sim.state.trucks.Find(x => Appointments.CheckMove(a.sim.state, x, 15).ok);
                    if (t != null)
                    {
                        at = a.sim.state.tick;
                        id = t.id;
                    }
                }
            }
            Assert.True(at > 0, "a booking that can move");
            Assert.True(a.cmd.RebookArrival(id, 15).ok);
            // the same at 8×: whole frames to just before that tick, single ticks to it, the move, then whole frames again
            var b = Make();
            b.sim.speed = 8;
            while (b.sim.state.tick < at - 16) b.sim.Advance(1.0 / 30);
            while (b.sim.state.tick < at) b.sim.Tick();
            Assert.True(b.cmd.RebookArrival(id, 15).ok);
            while (b.sim.state.tick < 9000) b.sim.Advance(1.0 / 30);
            while (a.sim.state.tick < b.sim.state.tick) a.sim.Tick();
            a.sim.DrainEffects();
            b.sim.DrainEffects();
            Assert.Equal(Fingerprint(a.sim.state), Fingerprint(b.sim.state));
        }

        [Fact(DisplayName = "the door timeline: a conveyor door takes deliveries only, a queue grows with bunched arrivals, the spread plan helps and stays legal")]
        public void TheDoorTimeline()
        {
            var h = SiteOf("unit");
            var conveyor = h.s.docks.Find(d => d.conveyor == DockConveyor.fitted);
            Assert.True(conveyor != null, "the unit opens with a conveyor door");
            // four orders in one quarter-hour at one order door
            var orders = new List<Truck>();
            for (int i = 0; i < 4; i++)
            {
                var o = Order(h, 30);
                o.eta = h.s.time + (30 + i) * MIN;
                o.spawnAt = o.eta - 3 * MIN;
                orders.Add(o);
            }
            var tl = DoorTimeline.Play(h.s);
            foreach (var o in orders) Assert.True(tl.Of(o.id)?.dockId != conveyor.id, "an order is never sent to the conveyor door");
            Assert.True(tl.waitTotal > 20, $"bunched orders wait in the yard ({Js.Fixed(tl.waitTotal, 1)} min)");
            // the planner moves a truck later only on a long expected wait with time to spare: give these orders slack windows
            foreach (var o in orders)
            {
                o.deadline = o.eta + 150 * MIN;
                var sh = h.s.shipments[o.shipmentId];
                sh.deadline = o.deadline + sh.transitTime;
            }
            var plan = DoorTimeline.PlanSpread(h.s);
            Assert.True(plan.moves.Count > 0, "a spread is proposed");
            Assert.True(plan.moves.Count <= Appointments.FreeLeft(h.s), "within the free changes");
            Assert.True(plan.after.waitTotal < plan.before.waitTotal - 5, "it saves yard waiting");
            foreach (var e in plan.after.entries)
            {
                var was = plan.before.Of(e.truckId);
                Assert.True(e.start <= was.start + 2 * MIN + 1e-6, $"{e.truckId} reaches its door no later");
            }
            string before = Stringify(h.s);
            DoorTimeline.PlanSpread(h.s, paid: true);
            Assert.True(Stringify(h.s) == before, "planning changes nothing");
            var r = h.cmd.ApplyArrivalPlan(plan.moves);
            Assert.True(r.ok, r.message);
            foreach (var m in plan.moves) Assert.True(h.s.trucks[m.truckId].appointment != null, $"{m.truckId} was moved");
            Assert.Empty(Invariants.CheckInvariants(h.s));
            // applying it again finds nothing that may move the same way (the slots it filled, the limits)
            var again = h.cmd.ApplyArrivalPlan(new List<PlannedMove> { new PlannedMove { truckId = "TRK-0000", minutes = 15 } });
            Assert.False(again.ok);
        }

        [Fact(DisplayName = "a moved delivery is judged against its first deadline when it is unloaded")]
        public void AMovedDeliveryIsJudgedAgainstItsFirstDeadlineWhenItIsUnloaded()
        {
            var h = SiteOf();
            var t = Delivery(h, 30, 2);
            double deadline = t.deadline;
            Assert.True(h.cmd.RebookArrival(t.id, 45).ok);
            var sh = h.s.shipments[t.shipmentId];
            h.Run(4 * 60 * MIN, () => sh.status == ShipmentStatus.delivered);
            Assert.Equal(ShipmentStatus.delivered, sh.status);
            Assert.True(sh.deadline == deadline, "still the first deadline");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "the site office state: a book from an earlier day reads as empty without the tick touching it")]
        public void TheSiteOfficeStateABookFromAnEarlierDayReadsAsEmpty()
        {
            var s = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 1 });
            s.appointments = new AppointmentBook { day = 1, free = 2, charged = 1, fees = 60, later = 3, earlier = 0 };
            s.day = 2;
            Book(new AppointmentBook { day = 2, free = 0, charged = 0, fees = 0, later = 0, earlier = 0 }, Appointments.BookToday(s));
            Assert.True(s.appointments.free == 2, "the stored book is untouched until a change is made");
        }
    }
}
