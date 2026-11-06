using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Config.Tutorial;
using static WareFlow.Sim.Layout.OfficeDesks;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.Tests.Ported.Invariants;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/hub.test.ts: the parcel hub at work (cross-docking, the sorters' cage trains, the north lane, the office desks) and what its views say.</summary>
    public class HubTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        static Contract ContractOf(GameState s, string client) => s.contracts.active.Find(c => c.client == client);

        [Fact]
        public void ASortedCageAnOpenOrderIsShortOfIsCrossDockedOnTheOrdersBooksAtTheScanPushedToAHoldingRowByTheSorterAndPickedFromThereForTheVan()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            // an order for more parcels than the racks hold: it is short until the post van's cages come in
            var post = ContractOf(s, "Larkspur Post");
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(post), sku = "PCL-M", pallets = 5, etaMinutes = 60 });
            var order = s.shipments[id];
            Assert.True(order.@short > 0, $"short of parcels ({order.@short})");
            var all = new List<string>(s.trucks[TUTORIAL_TRUCK].cargo).Filter(pid => s.pallets[pid].sku == "PCL-M");
            Assert.Equal(3, all.Count);
            // as many of the cages as the order is short of ride the conveyor, are sorted, and go to the order rather than the racks
            int want = Math.Min(order.@short, all.Count);
            List<string> Taken() => all.Filter(pid => s.pallets[pid]?.shipmentId == order.id);
            Assert.True(h.Run(60 * MIN, () => Taken().Count >= want), $"{want} cages of parcels allocated to the order ({Taken().Count})");
            var cages = Taken();
            foreach (var pid in cages)
            {
                var p = s.pallets[pid];
                Assert.True(p.sorted == true, "scanned by the sorter first");
                // on its way: at the bank, pushed by the sorter, in a holding row (its pick made from there), picked, staged or aboard
                SlotKind? kind = p.loc is PalletInSlot ps ? h.L().slots[ps.slotId]?.kind : null;
                bool onItsWay = p.loc is PalletWithStaff || p.loc is PalletOnForklift || p.loc is PalletOnTruck || kind == SlotKind.sort || kind == SlotKind.rack || kind == SlotKind.stage;
                Assert.True(onItsWay, $"{pid}: on its way from the bank to the van ({p.loc.kind} {kind?.ToString() ?? ""})");
            }
            Assert.True((s.metrics.pushedToday ?? 0) >= 1, "the sorter pushed cages from the bank");
            Assert.True((s.metrics.crossDockedToday ?? 0) >= want, $"{s.metrics.crossDockedToday} cross-docked");
            Assert.Equal(s.metrics.crossDockedToday, Views.Perf(s).crossDocked);
            // it reaches the order's door
            Assert.True(h.Run(60 * MIN, () => cages.All(pid => s.pallets[pid]?.loc is PalletOnTruck || (s.pallets[pid]?.loc is PalletInSlot ps && h.L().slots[ps.slotId]?.kind == SlotKind.stage))), "at the door or aboard");
            Assert.True(order.@short < 5, "the order is less short for it");
            Assert.Empty(CheckInvariants(s));
        }

        [Fact]
        public void ADeliveryBooksItsDockToStockTimeOnceItsLastPalletIsStockedAndTheDayCountsPerfectOrdersAndLabourHours()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            Assert.True(Views.Perf(s).dockToStock == null, "nothing stocked yet");
            var sh = s.shipments["SHP-78466"];
            Assert.True(h.Run(90 * MIN, () => sh.stocked == true), "the post van's delivery is stocked");
            double d2s = Views.Perf(s).dockToStock.Value;
            Assert.True(d2s > 0 && d2s < 120, $"dock to stock {Js.S(d2s)} min");
            Assert.True(s.metrics.dockToStockSamples.Count >= 1);
            // the opening order left on time, in full and undamaged: a perfect order
            Assert.True(s.metrics.completedToday >= 1);
            Assert.True((s.metrics.perfectToday ?? 0) >= 1, "a perfect order");
            double rate = Views.Perf(s).perfectRate.Value;
            Assert.True(rate > 0 && rate <= 100);
            // labour hours: everyone on site, by the hour
            double hours = s.staffing.hoursToday ?? 0;
            int here = StaffSystem.Members(s).Count(m => m.status != StaffStatus.offsite);
            Assert.True(hours > 0, "hours worked today");
            Assert.True(Math.Abs(hours - (here * s.time) / HOUR) < here * 0.5, $"{Format.ToFixed(hours, 2)} h for {here} people over {Format.ToFixed(s.time / HOUR, 2)} h");
            Assert.True(Views.Perf(s).movesPerLabourHour > 0);
        }

        [Fact]
        public void OfficeStaffTakeTheDeskOfTheirRoleWalkInThroughTheReceptionAndAlongTheCorridorToItAndLeaveTheSameWay()
        {
            // the rooms by level: a pod by the reception, then the manager's office and the IT room
            var none = new HashSet<int>();
            Assert.True(PickDesk(OfficeRole.manager, 2, none) == 0, "at the first level the manager sits in the pod");
            Assert.True(PickDesk(OfficeRole.manager, 7, none) == 4, "with both floors rented, in their own office");
            Assert.True(PickDesk(OfficeRole.it, 7, none) == 5, "IT in the IT room");
            Assert.Equal(0, PickDesk(OfficeRole.accountant, 7, none));
            Assert.True(PickDesk(OfficeRole.accountant, 7, new HashSet<int> { 0, 1, 2, 3, 6 }) == 4, "with the pods full, any free desk");
            Assert.True(PickDesk(OfficeRole.accountant, 2, new HashSet<int> { 0, 1 }) == -1, "none left");
            // the way in: along the corridor, never through a wall
            var toManager = DeskRoute(OFFICE_DESKS[4]);
            Assert.Equal(new Vec2(OFFICE_CORRIDOR.x, OFFICE_CORRIDOR.z1), toManager[0]);
            Assert.True(toManager.Any(p => Math.Abs(p.x - OFFICE_CORRIDOR.x) < 1e-9 && Math.Abs(p.z - OFFICE_CORRIDOR.z0) < 1e-9), "to the corridor's north end");
            // in the game: an accountant and a manager walk in and sit at their desks
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = 3;
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.manager, 1).ok);
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.accountant, 1).ok);
            List<StaffMember> InOffice() => StaffSystem.Members(s).Filter(m => m.post is PostOffice);
            bool walkedCorridor = false;
            bool throughDoor = false;
            Assert.True(h.Run(25 * MIN, () =>
            {
                foreach (var m in InOffice())
                {
                    if (m.status == StaffStatus.walking && Math.Abs(m.x - OFFICE_CORRIDOR.x) < 0.2 && m.z < OFFICE_CORRIDOR.z1 - 0.5) walkedCorridor = true;
                    if (m.status == StaffStatus.walking && JsMath.Hypot(m.x - OFFICE_DOOR_IN.x, m.z - OFFICE_DOOR_IN.z) < 0.4) throughDoor = true;
                }
                return InOffice().Count == 2 && InOffice().All(m => m.status == StaffStatus.working);
            }), "both at work");
            Assert.True(throughDoor, "in through the door");
            Assert.True(walkedCorridor, "along the corridor");
            var manager = InOffice().FindFirst(m => m.role == StaffRole.manager);
            Assert.True(((PostOffice)manager.post).slot == 4, "the manager in the manager's office");
            var desk = OFFICE_DESKS[4];
            Assert.True(JsMath.Hypot(manager.x - desk.x, manager.z - desk.z) < 0.05);
            // home time (the day shift ends at 14:00): back along the corridor and out of the door
            h.Run(6 * HOUR - s.time - 5 * MIN);
            bool outOfDoor = false;
            Assert.True(h.Run(40 * MIN, () =>
            {
                if (manager.status == StaffStatus.leaving && JsMath.Hypot(manager.x - OFFICE_DOOR_IN.x, manager.z - OFFICE_DOOR_IN.z) < 0.4) outOfDoor = true;
                return manager.status == StaffStatus.offsite;
            }) || manager.status == StaffStatus.leaving, "home");
            Assert.True(outOfDoor, "out through the door");
            Assert.Empty(CheckInvariants(s));
        }

        /// <summary>The number of the staff member at a desk slot, or null.</summary>
        static string AtDesk(GameState s, int slot) => StaffSystem.Members(s).FindFirst(m => m.post is PostOffice po && po.slot == slot)?.id;

        [Fact]
        public void TwoPeopleNeverShareADesk()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = 3;
            foreach (var (r, n) in new[] { (OfficeRole.manager, 1), (OfficeRole.logistics, 2), (OfficeRole.accountant, 2), (OfficeRole.it, 1), (OfficeRole.sales, 1) })
                Assert.True(h.cmd.SetOfficeCount(r, n).ok);
            Assert.True(h.Run(25 * MIN, () => StaffSystem.Members(s).Count(m => m.post is PostOffice && m.status == StaffStatus.working) == 7), "all seven at work");
            var slots = StaffSystem.Members(s).Filter(m => m.post is PostOffice).Map(m => ((PostOffice)m.post).slot);
            Assert.Equal(7, new HashSet<int>(slots).Count);
            Assert.True(AtDesk(s, 4) != null && s.staff[AtDesk(s, 4)].role == StaffRole.manager);
            Assert.True(AtDesk(s, 5) != null && s.staff[AtDesk(s, 5)].role == StaffRole.it);
        }

        [Fact]
        public void AtAHubTheDeliveryNextForABusyInboundDoorDrivesRoundBehindTheFirstWaitsOnTheNorthLaneAndBacksInWhenTheDoorIsHandedOn()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            var post = ContractOf(s, "Larkspur Post");
            string id = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(post), etaMinutes = 1, pallets = 4 });
            string t2 = s.shipments[id].truckId;
            var first = s.trucks[TUTORIAL_TRUCK];
            var n1 = s.docks["N1"];
            // the next delivery is queued for the door and sets off while the first still has it, rather than waiting at the gate
            Assert.True(h.Run(30 * MIN, () => s.trucks[t2].status == TruckStatus.movingToDock && s.trucks[t2].assignedDock == "N1"), "the next delivery heads round while the door is busy");
            Assert.Equal(new[] { t2 }, n1.queue);
            Assert.True(n1.truckId == TUTORIAL_TRUCK, "which the first still holds");
            Assert.True(first.status == TruckStatus.movingToDock || first.status == TruckStatus.docking || Helpers.IsDockedStatus(first), $"the first is on its way or at the door ({first.status})");
            Assert.Matches(new Regex("round to queue"), s.trucks[t2].note);
            // the crew is held up: the first delivery stays on the door a good while
            Assert.True(h.Run(30 * MIN, () => first.status == TruckStatus.unloading && first.assignedDock == "N1"), "the post van is unloading at the inbound door");
            n1.beltAt = s.time + 30 * MIN;
            // the follower reaches the north dock lane and waits there, at its reverse start east of the door, with the first still on it
            Assert.True(h.Run(20 * MIN, () => TruckSystem.TruckAtRest(s.trucks[t2]) == "approach"), "waiting on the north lane");
            var t = s.trucks[t2];
            Assert.True(Helpers.IsDockedStatus(first), "the first is still at the door");
            Assert.True(t.pts[0].z < Site.HUB.building.z0 - 10 && t.pts[0].x > Site.DockX("N1"), $"on the north dock lane east of the door ({Format.ToFixed(t.pts[0].x, 1)}, {Format.ToFixed(t.pts[0].z, 1)})");
            Assert.Matches(new Regex("north lane"), t.note);
            Assert.Equal(TruckStatus.queued, t.status);
            Assert.Null(t.stall);
            // the crew gets going again: the first finishes and leaves, the door is handed on to the one waiting, and it backs in
            n1.beltAt = s.time;
            bool overlap = false;
            Assert.True(h.Run(40 * MIN, () =>
            {
                if (t.status == TruckStatus.docking && first.assignedDock == "N1" && Helpers.IsDockedStatus(first)) overlap = true;
                return t.status == TruckStatus.unloading;
            }), "the follower unloads at the inbound door in its turn");
            Assert.True(!overlap, "it never backs onto the door while the first is still at it");
            Assert.Equal("N1", t.assignedDock);
            Assert.Empty(n1.queue);
            Assert.Empty(CheckInvariants(s));
        }

        [Fact]
        public void AtAHubASorterPushesATrainOfCagesToTheHoldingRowsThreeATripAndSetsThemDownSideBySide()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            var post = ContractOf(s, "Larkspur Post");
            // a delivery of nine cages: the bank fills faster than one sorter clears it, so trains form
            string id = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(post), etaMinutes = 1, pallets = 9 });
            Assert.False(string.IsNullOrEmpty(id));
            // one sorter on the floor today: the others stay out of it
            var sorters = StaffSystem.Members(s).Filter(m => m.role == StaffRole.sorter && m.status != StaffStatus.offsite);
            for (int i = 1; i < sorters.Count; i++) sorters[i].dismissed = true;
            int longest = 0;
            int trips = 0;
            int pushedBefore = 0;
            Assert.True(h.Run(120 * MIN, () =>
            {
                foreach (var m in StaffSystem.Members(s))
                {
                    if (m.role != StaffRole.sorter || string.IsNullOrEmpty(m.pushing)) continue;
                    longest = Math.Max(longest, 1 + (m.train?.Count ?? 0));
                }
                int pushed = s.metrics.pushedToday ?? 0;
                if (pushed > pushedBefore)
                {
                    if (pushed - pushedBefore >= 2) trips++;
                    pushedBefore = pushed;
                }
                return pushed >= 9;
            }), $"nine cages pushed to the rows ({s.metrics.pushedToday})");
            Assert.True(longest >= 2 && longest <= STAFF.cageTrain, $"a train of up to {STAFF.cageTrain} cages at a time (longest {longest})");
            Assert.True(trips >= 1, "at least one trip set down more than one cage");
            // a few minutes on, with no more deliveries coming: every cage sits in a holding row, none in hand
            h.Run(15 * MIN);
            foreach (var p in s.pallets.Values) Assert.True(!(p.loc is PalletWithStaff), $"{p.id} is still in hand");
            Assert.Empty(CheckInvariants(s));
        }

        [Fact]
        public void ASorterStruckByAForkliftMidPushSetsTheTrainDownFirstNothingLeavesTheFloorInTheirHandsNoPositionStaysBooked()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            var post = ContractOf(s, "Larkspur Post");
            Assert.False(string.IsNullOrEmpty(ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(post), etaMinutes = 1, pallets = 9 })));
            var sorters = StaffSystem.Members(s).Filter(m => m.role == StaffRole.sorter && m.status != StaffStatus.offsite);
            for (int i = 1; i < sorters.Count; i++) sorters[i].dismissed = true;
            StaffMember Pusher() => StaffSystem.Members(s).FindFirst(m => m.role == StaffRole.sorter && !string.IsNullOrEmpty(m.pushing) && (m.train?.Count ?? 0) >= 1 && m.path.Count > 2);
            Assert.True(h.Run(120 * MIN, () => Pusher() != null), "a sorter on the way to the rows with a train of two or more");
            var m = Pusher();
            var held = s.pallets.Values.Filter(p => p.loc is PalletWithStaff pw && pw.memberId == m.id);
            Assert.True(held.Count >= 2);
            int before = s.pallets.Count;
            // (before 24 October 2026 the train stayed in the injured sorter's hands off site, and left the books with a dismissal)
            SafetySystem.Accident(h.Ctx(), m, "FL-01");
            Assert.Equal(StaffStatus.offsite, m.status);
            Assert.Null(m.pushing);
            Assert.NotNull(m.train);
            Assert.Empty(m.train);
            foreach (var p in held) Assert.True(p.loc.kind == "slot", $"{p.id} set down");
            Assert.True(!s.slots.Values.Any(st => st.reservedBy == $"push:{m.id}"), "no position stays booked for them");
            Assert.True(s.pallets.Count == before, "no stock lost");
            Assert.Empty(CheckInvariants(s));
            // and the day goes on: the cages are picked from the rows like any others
            h.Run(10 * MIN);
            Assert.Empty(CheckInvariants(s));
        }

        [Fact]
        public void AtTheHubTheStaffTabNeedsAttentionAndTheDelayAdviceSayWhatNoSorterMeansTheCagesWaitAtTheChutesAndNothingReachesTheHoldingRows()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            var L = h.L();
            Assert.True(L.hub);
            // an unscanned cage at the chute bank, and every sorter off site
            string sid = L.sortSlotIds[0];
            string pid = s.pallets.Keys.FindFirst(id => s.pallets[id].loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack);
            var p = s.pallets[pid];
            s.slots[((PalletInSlot)p.loc).slotId].palletId = null;
            s.slots[sid].palletId = pid;
            p.loc = new PalletInSlot(sid);
            p.sorted = false;
            foreach (var m in StaffSystem.Members(s)) if (m.role == StaffRole.sorter) m.status = StaffStatus.offsite;
            var sv = StaffViews.View(s);
            Assert.True(sv.hub);
            var issue = sv.issues.FindFirst(i => i.key == "sort");
            Assert.True(issue != null, "the Staff tab flags it");
            Assert.Matches(new Regex("sort hall: 1 cage waits at the chutes unscanned"), issue.text);
            Assert.True(!issue.text.Contains("racks"), "a hub has holding rows, not racks");
            var item = Views.Bottlenecks(s).FindFirst(b => b.id == "sorters");
            Assert.True(item != null, "Needs attention flags it");
            Assert.Equal("Nobody in the sort hall", item.title);
            Assert.Matches(new Regex("holding rows"), item.detail);
            // a hub's sorter pushes the cages as well: a skilled one's pace reads so
            var sorters = StaffSystem.Members(s).Filter(m => m.role == StaffRole.sorter);
            foreach (var m in sorters) m.xp = 1_000_000;
            var sorter = sorters.Sorted((a, b) => StaffSystem.PaceOf(b) - StaffSystem.PaceOf(a))[0];
            Assert.True(StaffSystem.PaceOf(sorter) > 1, "an expert sorter works faster than the standard pace");
            Assert.Matches(new Regex(@"pushes them to the holding rows \d+% faster"), StaffViews.Person(s, sorter.id).skillText);
            // the conveyor backing up: the advice names the chutes and the holding rows, not sort lanes, racks or forklifts
            var advice = DelayViews.CauseAdvice(s, DelayCause.sorting);
            Assert.Matches(new Regex("chute in the sort hall"), advice.detail);
            Assert.Null(advice.upgrade);
            Assert.True(DelayViews.SortingAdvice(s) == null, "the forecast reading (forklift lane, put-away) is a classic site’s");
        }
    }
}
