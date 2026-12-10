using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/events.test.ts: the decision events (breakdowns, faults, damaged and miscounted pallets, rush orders, delays) and the fixes for them.</summary>
    public class EventsTests
    {
        static GameEvent Trigger(SimHarness h, EventKind kind) => EventSystem.TriggerEvent(h.Ctx(), kind);

        static double? Cost(GameEvent ev, string option) => ev.options.Find(o => o.id == option)?.cost;

        [Fact(DisplayName = "forklift breakdown: repairing costs money and returns it to service")]
        public void ForkliftBreakdownRepairingCostsMoneyAndReturnsItToService()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.forkliftBreakdown);
            Assert.True(ev != null, "event raised");
            var f = h.s.forklifts[ev.data.forkliftId];
            Assert.True(f.brokenUntil > h.s.time + 60);
            Assert.True(f.taskId == null, "its job went back to the queue");
            double cash = h.s.economy.cash;
            Assert.True(h.cmd.ResolveEvent(ev.id, "repair").ok);
            Assert.Equal(cash - FORKLIFT_REPAIR.cost, h.s.economy.cash);
            Assert.True(h.Run(15, () => f.status != ForkliftStatus.broken), "back in service");
        }

        [Fact(DisplayName = "dock fault: the dock goes offline until it is repaired")]
        public void DockFaultTheDockGoesOfflineUntilItIsRepaired()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.dockFault);
            var d = h.s.docks[ev.data.dockId];
            Assert.Equal(DockStatus.offline, d.status);
            h.cmd.ResolveEvent(ev.id, "repair");
            Assert.True(h.Run(25, () => d.status != DockStatus.offline));
        }

        [Fact(DisplayName = "a decision whose subject has passed on its own closes quietly, before its timer runs out")]
        public void ADecisionWhoseSubjectHasPassedOnItsOwnClosesQuietlyBeforeItsTimerRunsOut()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.forkliftBreakdown);
            var f = h.s.forklifts[ev.data.forkliftId];
            // held at a background site: the card outlives the breakdown
            ev.expiresAt = h.s.time + 10_000;
            f.brokenUntil = h.s.time + 1;
            h.Run(5);
            Assert.True(ev.resolved, "nothing was left to decide");
            Assert.Equal(ev.defaultOption, ev.chosen);
            Assert.True(!h.s.notifications.Any(n => n.body.StartsWith("No decision was made", StringComparison.Ordinal)), "and no \"no decision was made\" notice");
            var fault = Trigger(h, EventKind.dockFault);
            fault.expiresAt = h.s.time + 10_000;
            var d = h.s.docks[fault.data.dockId];
            d.offlineUntil = h.s.time + 1;
            h.Run(5);
            Assert.True(d.status != DockStatus.offline);
            Assert.True(fault.resolved, "the dock is back: the repair card is gone");
        }

        [Fact(DisplayName = "repacking a damaged pallet that already went aboard withdraws the claim booked at loading")]
        public void RepackingADamagedPalletThatAlreadyWentAboardWithdrawsTheClaimBookedAtLoading()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.damagedPallet);
            var p = h.s.pallets[ev.data.palletId];
            Assert.True(p.damaged);
            // the pallet was picked and loaded while the card was held at a background site
            var t = h.s.trucks.Values[0];
            var sh = h.s.shipments[t.shipmentId];
            p.loc = new PalletOnTruck(t.id);
            sh.damagedShipped = 1;
            double cash = h.s.economy.cash;
            Assert.True(h.cmd.ResolveEvent(ev.id, "repack").ok);
            Assert.Equal(cash - ECONOMY.repackCost, h.s.economy.cash);
            Assert.False(p.damaged);
            Assert.True(sh.damagedShipped == 0, "no claim on delivery");
        }

        [Fact(DisplayName = "an ignored decision takes its default when the timer runs out")]
        public void AnIgnoredDecisionTakesItsDefaultWhenTheTimerRunsOut()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.peakSurge);
            h.Run(EVENTS.decisionTimeout + 1);
            Assert.True(ev.resolved);
            Assert.Equal(ev.defaultOption, ev.chosen);
        }

        [Fact(DisplayName = "accepting a rush order books a rush shipment")]
        public void AcceptingARushOrderBooksARushShipment()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.rushOrder);
            Assert.True(ev != null, "there is stock to sell");
            h.cmd.ResolveEvent(ev.id, "accept");
            var rush = h.s.shipments.Values.Filter(sh => sh.priority == Priority.rush);
            Assert.Single(rush);
            Assert.True(rush[0].revenue > 0);
            // the card promises the window the booking really gets: until its leave-by time, when it turns Delayed
            double minutes = double.Parse(Regex.Match(ev.message, @"leave within (\d+) min").Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.Equal(minutes, (Helpers.LeaveBy(rush[0]) - rush[0].eta) / SIM_SECONDS_PER_GAME_MINUTE);
        }

        [Fact(DisplayName = "traffic delays and early arrivals move the shipment’s ETA with the truck’s")]
        public void TrafficDelaysAndEarlyArrivalsMoveTheShipmentsEtaWithTheTrucks()
        {
            var h = Create();
            Quiet(h.s);
            var id = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { etaMinutes = 30 });
            var sh = h.s.shipments[id];
            var t = h.s.trucks[sh.truckId];
            double booked = t.eta;
            Assert.Equal(booked, sh.eta);
            var ev = Trigger(h, EventKind.trafficDelay);
            Assert.True(ev.data.truckId == t.id, "the only truck on the road");
            Assert.True(t.eta > booked, "delayed");
            Assert.True(sh.eta == t.eta, "tracking shows the new arrival");
            h.cmd.ResolveEvent(ev.id, "expedite");
            Assert.True(sh.eta == t.eta, "and the rerouted one");
            // a delayed truck is never early; a second booking is the only one still on schedule
            var id2 = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { etaMinutes = 30 });
            var sh2 = h.s.shipments[id2];
            var t2 = h.s.trucks[sh2.truckId];
            var early = Trigger(h, EventKind.earlyArrival);
            Assert.Equal(t2.id, early.data.truckId);
            h.cmd.ResolveEvent(early.id, "accept");
            Assert.Equal(h.s.time, t2.spawnAt);
            Assert.True(sh2.eta == t2.eta, "and the early one");
        }

        [Fact(DisplayName = "a damaged pallet can be repacked")]
        public void ADamagedPalletCanBeRepacked()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.damagedPallet);
            var p = h.s.pallets[ev.data.palletId];
            Assert.True(p.damaged);
            h.cmd.ResolveEvent(ev.id, "repack");
            Assert.False(p.damaged);
        }

        [Fact(DisplayName = "a paid option that would pass the credit line is refused and the card stays open; the free default still works")]
        public void APaidOptionThatWouldPassTheCreditLineIsRefusedAndTheCardStaysOpenTheFreeDefaultStillWorks()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.dockFault);
            Assert.True(Cost(ev, "repair") == DOCK_REPAIR.cost, "the option carries its price");
            Assert.True(Cost(ev, "schedule") == null, "the default is free");
            // $100 less left than the repair costs
            double cash = CREDIT_LIMIT + DOCK_REPAIR.cost - 100;
            h.s.economy.cash = cash;
            var r = h.cmd.ResolveEvent(ev.id, "repair");
            Assert.False(r.ok);
            Assert.Equal($"That would pass the $15,000 credit line; ${DOCK_REPAIR.cost - 100} of credit is left.", r.message);
            Assert.True(!ev.resolved, "the decision is still open");
            Assert.True(h.s.economy.cash == cash, "nothing was charged");
            Assert.True(h.cmd.ResolveEvent(ev.id, "schedule").ok, "the free option is always there");
            h.Run(TICK);
            Assert.True(!h.s.gameOver, "the click did not end the run");
            // the other paid options carry their prices too
            var mismatch = Trigger(h, EventKind.inventoryMismatch);
            Assert.Equal(ECONOMY.recountCost, Cost(mismatch, "recount"));
            Assert.True((Cost(mismatch, "writeoff") ?? 0) > 0);
            Assert.Null(Cost(mismatch, "ignore"));
        }

        [Fact(DisplayName = "inventory mismatch: a recount corrects the records")]
        public void InventoryMismatchARecountCorrectsTheRecords()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.inventoryMismatch);
            var p = h.s.pallets[ev.data.palletId];
            Assert.True(p.recordedUnits > p.units);
            h.cmd.ResolveEvent(ev.id, "recount");
            Assert.True(h.Run(240, () => p.recordedUnits == p.units), "a forklift scanned it");
        }

        [Fact(DisplayName = "a damaged pallet whose card ran out can still be repacked, once")]
        public void ADamagedPalletWhoseCardRanOutCanStillBeRepackedOnce()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.damagedPallet);
            var p = h.s.pallets[ev.data.palletId];
            h.Run(EVENTS.decisionTimeout + 1);
            Assert.True(ev.chosen == "ship", "nobody decided: it would ship as is");
            Assert.True(p.damaged);
            Assert.True(p.loc.kind == "slot", "the set-up: still in the racks");
            double cash = h.s.economy.cash;
            var r = h.cmd.RepackPallet(p.id);
            Assert.True(r.ok, r.message);
            Assert.True(!p.damaged, "no claim when it ships");
            Assert.Equal(cash - ECONOMY.repackCost, h.s.economy.cash);
            Assert.Equal($"{p.id} is not damaged.", h.cmd.RepackPallet(p.id).message);
            Assert.True(h.s.economy.cash == cash - ECONOMY.repackCost, "a second click is not a second bill");
        }

        [Fact(DisplayName = "a stock mismatch left as it was can still be recounted, and a forklift puts the records right")]
        public void AStockMismatchLeftAsItWasCanStillBeRecountedAndAForkliftPutsTheRecordsRight()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.inventoryMismatch);
            var p = h.s.pallets[ev.data.palletId];
            h.Run(EVENTS.decisionTimeout + 1);
            Assert.Equal("ignore", ev.chosen);
            Assert.True(p.recordedUnits > p.units);
            // round 5 (StockSystem.Recounts): a variance left as it was is recounted by the warehouse system on its own, so
            // the pallet is booked for a free recount at once and a paid one is refused as already booked; before, it stood
            // in the racks until the player paid for one
            Assert.True(h.s.tasks[p.taskId]?.type == TaskType.recount, "the system booked its recount");
            double cash = h.s.economy.cash;
            Assert.Equal($"A recount of {p.id} is already booked.", h.cmd.RecountPallet(p.id).message);
            Assert.True(h.s.economy.cash == cash, "nothing paid for it");
            Assert.True(h.Run(240, () => p.recordedUnits == p.units), "a forklift counted it");
            Assert.Equal($"{p.id} matches its records.", h.cmd.RecountPallet(p.id).message);
        }

        [Fact(DisplayName = "a repack or recount ordered while its card is still open answers the card, so it is paid once")]
        public void ARepackOrRecountOrderedWhileItsCardIsStillOpenAnswersTheCardSoItIsPaidOnce()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.damagedPallet);
            var p = h.s.pallets[ev.data.palletId];
            double cash = h.s.economy.cash;
            Assert.True(h.cmd.RepackPallet(p.id).ok);
            Assert.True(ev.resolved);
            Assert.Equal("repack", ev.chosen);
            Assert.True(!h.cmd.ResolveEvent(ev.id, "repack").ok, "the card has gone");
            var mismatch = Trigger(h, EventKind.inventoryMismatch);
            var q = h.s.pallets[mismatch.data.palletId];
            Assert.True(h.cmd.RecountPallet(q.id).ok);
            Assert.Equal("recount", mismatch.chosen);
            Assert.True(h.s.tasks[q.taskId]?.type == TaskType.recount, "a forklift is booked to count it");
            Assert.False(h.cmd.ResolveEvent(mismatch.id, "recount").ok);
            Assert.Equal(cash - ECONOMY.repackCost - ECONOMY.recountCost, h.s.economy.cash);
            Assert.True(h.s.economy.feesToday == ECONOMY.repackCost + ECONOMY.recountCost, "both on the Finances fees row");
        }

        [Fact(DisplayName = "a repack or recount the pallet cannot take is refused with the reason, and nothing is charged")]
        public void ARepackOrRecountThePalletCannotTakeIsRefusedWithTheReasonAndNothingIsCharged()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.damagedPallet);
            h.cmd.ResolveEvent(ev.id, "ship");
            var p = h.s.pallets[ev.data.palletId];
            p.recordedUnits = p.units + 4;
            double cash = h.s.economy.cash;
            // past the credit line (less left than the cheaper of the two, a recount)
            h.s.economy.cash = CREDIT_LIMIT + ECONOMY.recountCost - 10;
            Assert.Matches(new Regex("credit line"), h.cmd.RepackPallet(p.id).message);
            Assert.Matches(new Regex("credit line"), h.cmd.RecountPallet(p.id).message);
            h.s.economy.cash = cash;
            // aboard a truck that has pulled away from its dock; nor is a pallet on its way out recounted
            var t = h.s.trucks.Find(x => !Helpers.IsDockedStatus(x));
            p.loc = new PalletOnTruck(t.id);
            Assert.Equal($"{p.id} is aboard {t.id}, which has left its dock.", h.cmd.RepackPallet(p.id).message);
            Assert.Equal($"{p.id} is already aboard {t.id}.", h.cmd.RecountPallet(p.id).message);
            Assert.True(p.damaged);
            Assert.Equal(p.units + 4, p.recordedUnits);
            Assert.Equal(cash, h.s.economy.cash);
        }

        [Fact(DisplayName = "a damaged or miscounted pallet on the move is repacked or recounted where it is, as its card would be")]
        public void ADamagedOrMiscountedPalletOnTheMoveIsRepackedOrRecountedWhereItIsAsItsCardWouldBe()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.damagedPallet);
            h.cmd.ResolveEvent(ev.id, "ship");
            var p = h.s.pallets[ev.data.palletId];
            var racked = p.loc;
            if (racked.kind != "slot") throw new InvalidOperationException("the set-up: a racked pallet");
            var rackedSlot = ((PalletInSlot)racked).slotId;
            double cash = h.s.economy.cash;
            double Fees(double n) => cash - n;
            // up on a forklift's forks: repacked there, and its records are fixed at once
            p.loc = new PalletOnForklift("FL-01");
            p.recordedUnits = p.units + 4;
            Assert.True(h.cmd.RepackPallet(p.id).ok);
            Assert.False(p.damaged);
            Assert.Equal($"{p.id} recounted: its records are fixed.", h.cmd.RecountPallet(p.id).message);
            Assert.Equal(p.units, p.recordedUnits);
            Assert.Equal(Fees(ECONOMY.repackCost + ECONOMY.recountCost), h.s.economy.cash);
            // busy with another job in the racks: fixed at once, and the job goes ahead
            p.loc = racked;
            p.recordedUnits = p.units + 4;
            var job = Factories.CreateTask(h.s, TaskType.move, new EndpointSlot(rackedSlot), new EndpointStorage(), new TaskOpts { palletId = p.id });
            Assert.True(h.cmd.RecountPallet(p.id).ok);
            Assert.Equal(p.units, p.recordedUnits);
            Assert.True(p.taskId == job.id, "its job is kept");
            h.s.tasks.Remove(job.id);
            p.taskId = null;
            // waiting in a staging lane for its truck: no forklift is sent to count it there, so its loading never waits on a count
            var stage = h.L().slots.Keys.Find(id => h.L().slots[id].kind == SlotKind.stage);
            p.loc = new PalletInSlot(stage);
            p.recordedUnits = p.units + 4;
            p.damaged = true;
            Assert.True(h.cmd.RecountPallet(p.id).ok);
            Assert.Equal(p.units, p.recordedUnits);
            Assert.Null(p.taskId);
            Assert.True(!h.s.tasks.Values.Any(x => x.type == TaskType.recount));
            Assert.True(h.cmd.RepackPallet(p.id).ok, "a damaged one picked for an order is repacked where it waits");
            Assert.False(p.damaged);
            // aboard a truck still at its dock: the claim booked when it was loaded is withdrawn
            var t = h.s.trucks.Find(Helpers.IsDockedStatus);
            var sh = h.s.shipments[t.shipmentId];
            p.loc = new PalletOnTruck(t.id);
            p.damaged = true;
            sh.damagedShipped = 1;
            Assert.True(h.cmd.RepackPallet(p.id).ok);
            Assert.False(p.damaged);
            Assert.True(sh.damagedShipped == 0, "no claim on delivery");
            Assert.Equal(Fees(3 * ECONOMY.repackCost + 3 * ECONOMY.recountCost), h.s.economy.cash);
        }

        [Fact(DisplayName = "picking up a pallet whose recount is booked counts it on the way, so the recount is never paid twice")]
        public void PickingUpAPalletWhoseRecountIsBookedCountsItOnTheWaySoTheRecountIsNeverPaidTwice()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.inventoryMismatch);
            h.cmd.ResolveEvent(ev.id, "ignore");
            var p = h.s.pallets[ev.data.palletId];
            Assert.True(h.cmd.RecountPallet(p.id).ok);
            var recount = h.s.tasks[p.taskId];
            Assert.Equal(TaskType.recount, recount.type);
            double cash = h.s.economy.cash;
            // once a forklift is on its way to count it, it is left to finish
            recount.status = TaskStatus.active;
            recount.forkliftId = "FL-02";
            Assert.Equal($"FL-02 is counting {p.id}.", h.cmd.ForkliftPickUp("FL-01", p.id).message);
            recount.status = TaskStatus.pending;
            recount.forkliftId = null;
            // still waiting for a forklift: the pick-up does it, and the records are right
            Assert.True(h.cmd.ForkliftPickUp("FL-01", p.id).ok);
            Assert.True(p.recordedUnits == p.units, "the paid recount is done");
            Assert.True(!h.s.tasks.Values.Any(x => x.type == TaskType.recount));
            Assert.Equal($"{p.id} matches its records.", h.cmd.RecountPallet(p.id).message);
            Assert.True(h.s.economy.cash == cash, "nothing more to pay");
        }

        [Fact(DisplayName = "a damaged pallet shipped as is, or a mismatch ignored, leaves a quiet link to the pallet in the bell")]
        public void ADamagedPalletShippedAsIsOrAMismatchIgnoredLeavesAQuietLinkToThePalletInTheBell()
        {
            var h = Create();
            Quiet(h.s);
            var ev = Trigger(h, EventKind.damagedPallet);
            int fx = h.sim.effects.Count;
            Assert.True(h.cmd.ResolveEvent(ev.id, "ship").ok);
            Group5Helpers.DeepEqual($"{{\"kind\":\"pallet\",\"id\":\"{ev.data.palletId}\"}}", h.s.notifications[0].entity);
            Assert.Equal("Left as it was: open the pallet to repack it later.", h.s.notifications[0].body);
            var mismatch = Trigger(h, EventKind.inventoryMismatch);
            Assert.True(h.cmd.ResolveEvent(mismatch.id, "ignore").ok);
            Group5Helpers.DeepEqual($"{{\"kind\":\"pallet\",\"id\":\"{mismatch.data.palletId}\"}}", h.s.notifications[0].entity);
            Assert.Equal("Left as it was: open the pallet to recount it later.", h.s.notifications[0].body);
            Assert.True(!h.sim.effects.GetRange(fx, h.sim.effects.Count - fx).Any(e => e.type == "toast"), "no toast: the player has just chosen it");
            // a fix leaves no notice
            var writeoff = Trigger(h, EventKind.inventoryMismatch);
            int before = h.s.notifications.Count;
            Assert.True(h.cmd.ResolveEvent(writeoff.id, "writeoff").ok);
            Assert.Equal(before, h.s.notifications.Count);
            // nor does one already aboard its truck, which has nothing left to offer later
            var loaded = Trigger(h, EventKind.inventoryMismatch);
            h.s.pallets[loaded.data.palletId].loc = new PalletOnTruck(h.s.trucks.Keys[0]);
            Assert.True(h.cmd.ResolveEvent(loaded.id, "ignore").ok);
            Assert.Equal(before, h.s.notifications.Count);
        }
    }
}
