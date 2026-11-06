using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Tutorial;
using static WareFlow.Sim.Layout.Conveyors;
using static WareFlow.Sim.Tests.Ported.Group4Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.Tests.Ported.Invariants;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/conveyor.test.ts: the inbound conveyors (layout/conveyors, systems/conveyorSystem) and the parcel hub's line.</summary>
    public class ConveyorTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>The pallets on the line, by segment, nearest the end first.</summary>
        static Dictionary<string, List<double>> BySegment(GameState s)
        {
            var o = new Dictionary<string, List<double>>();
            foreach (var p in ConveyorSystem.OnConveyors(s))
            {
                if (!(p.loc is PalletOnConveyor c)) continue;
                if (!o.TryGetValue(c.seg, out var list)) o[c.seg] = list = new List<double>();
                list.Add(c.s);
            }
            foreach (var list in o.Values) list.StableSort((a, b) => b - a);
            return o;
        }

        /// <summary>The kind of slot a pallet stands in (rack, sort lane, staging), or null when it is not in one.</summary>
        static SlotKind? SlotKindOf(GameState s, SimHarness h, string id)
        {
            var loc = s.pallets[id]?.loc;
            return loc is PalletInSlot ps ? h.L().slots[ps.slotId]?.kind : null;
        }

        /// <summary>No two consignments on a segment closer than the belt's gap.</summary>
        static bool SpacingOk(GameState s)
        {
            foreach (var list in BySegment(s).Values)
                for (int i = 1; i < list.Count; i++)
                    if (list[i - 1] - list[i] < CONVEYOR.gap - 1e-6) return false;
            return true;
        }

        static Contract ContractOf(GameState s, string client) => s.contracts.active.Find(c => c.client == client);

        [Fact]
        public void ANewCareerOpensAsAParcelHubItsSortHallBuiltInTheInboundDoorInTheNorthWallWithItsConveyorBothVanDoorsLoadingOrdersNoneOfItCountsAsABoughtUpgrade()
        {
            var h = Create(start: "unit");
            var s = h.s;
            var L = h.L();
            Assert.True(L.sortingArea);
            Assert.True(L.hub, "a parcel hub");
            Assert.True(!s.upgrades.ContainsKey(UpgradeId.sortingArea), "the sorting area came with the building");
            Assert.True(s.building?.sorting == true);
            Assert.True(s.building?.hub == true);
            Assert.Equal(DockConveyor.fitted, s.docks["N1"].conveyor);
            Assert.Equal(DockMode.inbound, s.docks["N1"].mode);
            Assert.Equal(DockSide.north, s.docks["N1"].side);
            foreach (var id in new[] { "D1", "D2" })
            {
                Assert.True(s.docks[id].conveyor == null, $"{id} loads orders");
                Assert.Equal(DockMode.outbound, s.docks[id].mode);
                Assert.Equal(DockSide.south, s.docks[id].side);
            }
            Assert.True(L.sortSlotIds.Count == 16, "the chute bank: sixteen chutes, a cage at the foot of each");
            Assert.True(L.holdSlotIds.Count == 0, "no holding strip: the holding rows are the storage");
            Assert.True(L.rackSlotIds.Count >= 32 && L.rackSlotIds.All(id => L.slots[id].level == 0), "holding rows on the floor");
            Assert.Matches(new Regex("^Holding row 1 · position 1$"), L.slots[L.rackSlotIds[0]].label);
            Assert.True(L.repackSlotIds.Count == 2, "the repack bench");
            foreach (var shift in new[] { ShiftId.day, ShiftId.evening, ShiftId.night })
                Assert.True(s.staffing.roster.counts[shift][FloorRole.sorter] == 3, "three sorters a shift at the unit: they push the cages as well as scan them");
            var net = ConveyorSystem.SiteConveyor(s, L);
            Assert.True(net != null, "the line is there");
            Assert.Equal(new[] { "N1" }, net.docks);
            Assert.True(net.segments[net.feeder["N1"]].next == ROOT, "the door over the sort hall feeds the line straight");
            Assert.True(net.chutes.Count == 16, "a chute to every sort lane");
            // the line climbs from the door to run high behind the north wall, and comes down to the sort lanes
            var feeder = net.segments[net.feeder["N1"]];
            Assert.True(feeder.pts[0].y < 2.2 && feeder.pts[feeder.pts.Count - 1].y > 5, "up from the door to the overhead run");
            Assert.True(feeder.pts[0].z < L.building.z0 + 1, "from inside the north wall");
            Assert.True(Goals.GoalFactsOf(new List<GameState> { s }, s.progress).upgrades == 0, "the \"Buy an upgrade\" goal still waits for a purchase");
            Assert.Empty(CheckInvariants(s));
        }

        [Fact]
        public void ADeliveryAtAConveyorDoorIsUnloadedByTheDockCrewWithNoForkliftJobThereRidesToTheSortingAreaAndDropsIntoTheSortLanes()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            var truck = s.trucks[TUTORIAL_TRUCK];
            var cargo = new List<string>(truck.cargo);
            Assert.Equal(5, cargo.Count);
            // (round the west end of the building to the north yard: a longer drive than to a door on the yard)
            Assert.True(h.Run(16 * MIN, () => s.trucks[TUTORIAL_TRUCK]?.status == TruckStatus.unloading), "the autopilot sends the post van to the inbound door");
            Assert.Equal("N1", s.trucks[TUTORIAL_TRUCK].assignedDock);
            var rode = new HashSet<string>();
            double incoming = 0;
            bool forkliftAtDoor = false;
            bool spaced = true;
            h.Run(20 * MIN, () =>
            {
                foreach (var p in ConveyorSystem.OnConveyors(s)) rode.Add(p.id);
                if (s.tasks.Some(k => k.dockId == "N1" || k.truckId == TUTORIAL_TRUCK)) forkliftAtDoor = true;
                if (!SpacingOk(s)) spaced = false;
                if (ConveyorSystem.OnConveyors(s).Count > 0) incoming = Math.Max(incoming, Helpers.ComputeInventory(s, h.L())["PCL-M"]?.incoming ?? 0);
                return cargo.All(id => SlotKindOf(s, h, id) == SlotKind.sort);
            });
            Assert.True(rode.Count == 5, "every cage rode the conveyor");
            Assert.True(!forkliftAtDoor, "no forklift worked the conveyor door");
            Assert.True(spaced, "the belt kept its gap");
            Assert.True(incoming > 0, "on the belt it counts as incoming stock");
            var sh = s.shipments["SHP-78466"];
            Assert.True(sh.status == ShipmentStatus.delivered, "received once the last cage was off the van");
            Assert.Equal(5, sh.picked);
            Assert.True((s.metrics.conveyedToday ?? 0) >= 5);
            Assert.Empty(CheckInvariants(s));
            // then the sorter scans them and the forklifts put them away
            Assert.True(h.Run(90 * MIN, () => cargo.All(id => SlotKindOf(s, h, id) == SlotKind.rack)), "all put away");
            Assert.True(cargo.All(id => s.pallets[id].sorted == true), "each was scanned on the way");
        }

        [Fact]
        public void WithEverySortLaneFullTheLineBacksUpToTheDoorTheCrewStopsUnloadingAndTheTruckWaitsForTheSortingArea()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            // racks and sort lanes full, so nothing in the lanes can be put away and nothing on the line can drop
            FillRacks(h);
            foreach (var id in h.L().sortSlotIds)
            {
                var p = Factories.CreatePallet(s, "BX-M", new PalletInSlot(id));
                s.slots[id].palletId = p.id;
            }
            // the post van and eight more behind it, each to the conveyor door: more than the line and the loop sorter can hold
            var post = ContractOf(s, "Larkspur Post");
            var more = new List<string>();
            for (int i = 0; i < 8; i++) more.Add(ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(post), etaMinutes = 1, pallets = 5 }));
            var trucks = new List<string> { TUTORIAL_TRUCK };
            foreach (var id in more) trucks.Add(s.shipments[id].truckId);
            string waiter = "";
            bool spaced = true;
            h.Run(120 * MIN, () =>
            {
                foreach (var id in trucks)
                {
                    var t = s.trucks[id];
                    if (t?.status == TruckStatus.waiting && t.waitCause == DelayCause.sorting) waiter = id;
                }
                if (!SpacingOk(s)) spaced = false;
                return waiter != "";
            });
            Assert.True(waiter != "", "a truck waited at the door for the sorting area");
            h.Run(2); // a delay is booked every half second
            string t2 = waiter;
            string big = s.trucks[t2].shipmentId;
            Assert.True(spaced, "the belt kept its gap as it backed up");
            int lanes = h.L().sortSlotIds.Count(id => !string.IsNullOrEmpty(s.slots[id].palletId));
            Assert.True(lanes == 16, "every sort lane is full");
            Assert.True(ConveyorSystem.OnConveyors(s).Count > 0, "and the line is holding the rest");
            Assert.True(s.trucks[t2].cargo.Count > 0, "still some aboard");
            Assert.True(ConveyorSystem.OnConveyors(s).Count >= 12, $"the line is full ({ConveyorSystem.OnConveyors(s).Count} on it)");
            Assert.Matches(new Regex("backed up"), s.trucks[t2].note);
            Assert.True(s.shipments[big].delays.Get(DelayCause.sorting) > 0, "the wait is booked to the sorting area");
            Assert.Empty(CheckInvariants(s));
        }

        [Fact]
        public void AtAHubWhatFindsNoFreeChuteGoesRoundTheLoopSorterAndDropsIntoTheFirstChuteThatFreesAsItComesPast()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            var L = h.L();
            var net = ConveyorSystem.SiteConveyor(s, L);
            Assert.True(net.HasLoop && net.segments.ContainsKey(LOOP), "the hub has a loop sorter");
            // the holding rows full, so the sorters have nowhere to push to, and every chute's cage taken by a stand-in: the post
            // van's cages find no chute
            FillRacks(h);
            var fillers = L.sortSlotIds.Map(id =>
            {
                var p = Factories.CreatePallet(s, "BX-M", new PalletInSlot(id));
                s.slots[id].palletId = p.id;
                return p;
            });
            string round = "";
            bool spaced = true;
            h.Run(60 * MIN, () =>
            {
                var on = s.pallets.Values.FindFirst(p => p.loc is PalletOnConveyor c && c.seg == LOOP);
                if (on != null) round = on.id;
                if (!SpacingOk(s)) spaced = false;
                return round != "";
            });
            Assert.True(round != "", "a cage went round the return leg");
            Assert.True(spaced, "the belt kept its gap round the loop");
            // a chute frees: one going round takes it, and nothing is lost
            var freed = fillers[7];
            string lane = L.sortSlotIds[7];
            s.slots[lane].palletId = null;
            s.pallets.Remove(freed.id);
            Assert.True(h.Run(10 * MIN, () => !string.IsNullOrEmpty(s.slots[lane].palletId)), "a cage going round dropped into the freed chute");
            Assert.True(s.pallets[s.slots[lane].palletId]?.sku.StartsWith("BX", StringComparison.Ordinal) == false, "it is one of the van’s, not a stand-in");
            Assert.Empty(CheckInvariants(s));
        }

        [Fact]
        public void TwoConveyorDoorsShareTheLineTheirLoadsTakeTurnsWhereTheLinesJoinAndAllOfBothReachTheSortLanes()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.economy.cash += 200000;
            s.progress.level = 3;
            foreach (var u in new[] { UpgradeId.extraDock, UpgradeId.extraDock }) Assert.True(h.cmd.PurchaseUpgrade(u).ok);
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.sortingArea).ok);
            // the first conveyor goes in at Dock 4, by the sorting area; a second at Dock 5, east of it
            Assert.Equal(DockConveyor.fitted, s.docks["D4"].conveyor);
            var r = h.cmd.FitConveyor("D5");
            Assert.True(r.ok, r.message);
            Assert.Equal(DockConveyor.fitted, s.docks["D5"].conveyor);
            var net = ConveyorNetOf(h.L(), ConveyorDocks(s.docks));
            Assert.Equal(new[] { "D4", "D5" }, net.docks);
            Assert.True(net.inputs[ROOT].Count >= 2, "both lines feed the line over the sort lanes");
            // a delivery to each door at once
            var c = s.contracts.active.Values[0];
            var ids = new List<string>();
            for (int i = 0; i < 2; i++) ids.Add(ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(c), etaMinutes = 1, pallets = 4 }));
            var trucks = ids.Map(id => s.shipments[id].truckId);
            // booked onto the doors before they reach the gate
            Assert.True(h.cmd.AssignDock(trucks[0], "D4").ok);
            Assert.True(h.cmd.AssignDock(trucks[1], "D5").ok);
            var pallets = new List<string>();
            foreach (var id in ids) pallets.AddRange(s.shipments[id].palletIds);
            bool spaced = true;
            bool bothOnRoot = false;
            Assert.True(h.Run(40 * MIN, () =>
            {
                if (!SpacingOk(s)) spaced = false;
                var docks = new HashSet<string>();
                foreach (var p in ConveyorSystem.OnConveyors(s)) if (p.loc is PalletOnConveyor pc && pc.seg == ROOT) docks.Add(pc.dockId);
                if (docks.Count == 2) bothOnRoot = true;
                return pallets.All(id => s.pallets[id]?.loc is PalletInSlot);
            }), "every cage and pallet left the line");
            Assert.True(spaced, "the belt kept its gap at the join");
            Assert.True(bothOnRoot, "loads from both doors shared the line into the sorting area");
            Assert.Empty(CheckInvariants(s));
        }

        [Fact]
        public void AConveyorIsFittedOnceItsDoorIsClearNoNewTrucksOrOrdersGoThereMeanwhileThenTheOtherDoorsLoadOrders()
        {
            var h = Create();
            var s = h.s;
            s.economy.cash += 100000;
            // the classic opening stages TRK-2489's order at Dock 3, the dock nearest the sorting area
            Assert.False(string.IsNullOrEmpty(s.slots["S-D3-0"].palletId));
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.sortingArea).ok);
            Assert.True(s.docks["D3"].conveyor == DockConveyor.fitting, "its staged order has to go first");
            Assert.True(ShipmentSystem.ChoosePlannedDock(h.Ctx(), s.shipments.Values[0]) != "D3", "new orders are planned elsewhere");
            Assert.True(!h.cmd.AssignDock(TUTORIAL_TRUCK, "D3").ok, "no delivery is sent there meanwhile");
            Assert.True(h.Run(90 * MIN, () => s.docks["D3"].conveyor == DockConveyor.fitted), "fitted once the order has gone");
            Assert.Equal(DockMode.inbound, s.docks["D3"].mode);
            Assert.Equal(DockMode.outbound, s.docks["D1"].mode);
            Assert.Equal(DockMode.outbound, s.docks["D2"].mode);
            Assert.True(s.notifications.Any(n => n.title == "Conveyor working at Dock 3"));
            Assert.Empty(CheckInvariants(s));
        }

        [Fact]
        public void AConveyorDoorTakesNoOutboundTruckAndNoOrderAndItsLaneIsNeverUsedForStaging()
        {
            var h = Create(start: "unit");
            var s = h.s;
            var r = h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, "N1");
            Assert.False(r.ok);
            Assert.Matches(new Regex("conveyor"), r.message);
            Assert.True(!h.cmd.SetDockMode("N1", DockMode.any).ok, "its mode stays inbound");
            Assert.True(!h.cmd.SetDockMode("D1", DockMode.any).ok, "a hub's loading door keeps to orders too");
            foreach (var sh in s.shipments.Values) if (sh.type == ShipmentType.outbound) Assert.NotEqual("N1", ShipmentSystem.ChoosePlannedDock(h.Ctx(), sh));
            string stage = Helpers.FindStageSlot(h.Ctx(), "N1");
            Assert.True(stage?.StartsWith("S-D2-", StringComparison.Ordinal) == true, $"staging near the inbound door goes to the nearest loading door ({stage})");
            // and a delivery is never sent to a loading door
            var inbound = h.cmd.AssignDock(TUTORIAL_TRUCK, "D1");
            Assert.False(inbound.ok);
            Assert.Matches(new Regex("inbound doors"), inbound.message);
        }

        [Fact]
        public void ASaveKeepsTheCagesOnTheConveyorAndTheSortLanesTheyAreHeadingFor()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            Assert.True(h.Run(20 * MIN, () => ConveyorSystem.OnConveyors(s).Any(p => p.loc is PalletOnConveyor c && !string.IsNullOrEmpty(c.lane))), "a cage has its lane");
            var file = SaveJson(s);
            var res = SaveSystem.RestoreSave(file);
            Assert.NotNull(res);
            var before = ConveyorSystem.OnConveyors(s).Map(p => Stringify(new object[] { p.id, p.loc }));
            var after = ConveyorSystem.OnConveyors(res.state).Map(p => Stringify(new object[] { p.id, p.loc }));
            Assert.Equal(before, after);
            foreach (var p in ConveyorSystem.OnConveyors(res.state))
                if (p.loc is PalletOnConveyor c && !string.IsNullOrEmpty(c.lane)) Assert.Equal($"belt:{p.id}", res.state.slots[c.lane].reservedBy);
            Assert.Empty(CheckInvariants(res.state));
            // and it plays on: everything on the line reaches the sort lanes
            var sim = new Simulation(res.state);
            var ids = ConveyorSystem.OnConveyors(res.state).Map(p => p.id);
            for (int i = 0; i < 30 * 60 * 5 && ids.Any(id => sim.state.pallets[id]?.loc is PalletOnConveyor); i++) sim.Tick();
            Assert.True(ids.All(id => !(sim.state.pallets[id]?.loc is PalletOnConveyor)));
        }

        [Fact]
        public void AtTheClassicUnitTakingAConveyorOutWaitsForItsLineToRunEmptyThenForkliftsLoadAndUnloadAtTheDoorAgain()
        {
            var h = Create(start: "unit");
            var s = ClassicUnit(h.s);
            Quiet(s);
            Assert.True(h.Run(20 * MIN, () => ConveyorSystem.OnConveyors(s).Count > 0));
            // the van may still be at the door, or its last cages on the line
            Assert.False(h.cmd.RemoveConveyor("D2").ok);
            Assert.True(h.Run(30 * MIN, () => ConveyorSystem.OnConveyors(s).Count == 0 && string.IsNullOrEmpty(s.docks["D2"].truckId)));
            var r = h.cmd.RemoveConveyor("D2");
            Assert.True(r.ok, r.message);
            Assert.Null(s.docks["D2"].conveyor);
            Assert.Equal(DockMode.any, s.docks["D2"].mode);
            Assert.Null(ConveyorSystem.SiteConveyor(s, h.L()));
            // and a conveyor can go back in, at once at a clear door
            s.economy.cash += 10000;
            Assert.True(h.cmd.FitConveyor("D2").ok);
            Assert.Equal(DockConveyor.fitted, s.docks["D2"].conveyor);
            Assert.True(!h.cmd.FitConveyor("D1").ok, "one door stays for the forklifts");
        }

        [Fact]
        public void AHubsInboundDoorKeepsItsConveyorAndNoLoadingDoorGetsOneTheDeliveriesComeInAtTheNorthWall()
        {
            var h = Create(start: "unit");
            var s = h.s;
            s.economy.cash += 10000;
            var o = h.cmd.RemoveConveyor("N1");
            Assert.False(o.ok);
            Assert.Matches(new Regex("conveyor door"), o.message);
            var fit = h.cmd.FitConveyor("D1");
            Assert.False(fit.ok);
            Assert.Matches(new Regex("inbound doors"), fit.message);
            Assert.Equal(DockConveyor.fitted, s.docks["N1"].conveyor);
            Assert.Null(s.docks["D1"].conveyor);
        }

        [Fact]
        public void TheWorkloadCountsOneForkliftMoveForAConveyedPalletAndJudgesTheOutboundDoorsOnTheirOwn()
        {
            var h = Create(start: "unit");
            var s = ClassicUnit(h.s);
            var split = ContractSystem.WorkloadOf(s);
            // the same site with both doors open to both and no conveyor
            foreach (var d in s.docks.Values)
            {
                d.conveyor = null;
                d.mode = DockMode.any;
            }
            var shared = ContractSystem.WorkloadOf(s);
            Assert.True(split.movesPerHour < shared.movesPerHour, $"fewer forklift moves with the conveyor ({Format.ToFixed(split.movesPerHour, 1)} < {Format.ToFixed(shared.movesPerHour, 1)})");
            Assert.True(split.docks > shared.docks, "the one outbound door is busier than two shared ones");
        }

        [Fact]
        public void ASiteWhoseSortingAreaHasNoConveyorBoughtBeforeTheyCameWithItIsToldWhereToFitOne()
        {
            var h = Create(start: "unit");
            var s = ClassicUnit(h.s);
            Assert.True(!Views.Bottlenecks(s).Any(b => b.id == "conveyor"), "nothing to say with the conveyor in");
            foreach (var d in s.docks.Values)
            {
                d.conveyor = null;
                d.mode = DockMode.any;
            }
            var hint = Views.Bottlenecks(s).FindFirst(b => b.id == "conveyor");
            Assert.True(hint != null, "Needs attention suggests it");
            Assert.Equal("Fit a conveyor at Dock 2", hint.title);
            Fixture.Same(Fixture.ToJson(new EntityRef(EntityKind.dock, "D2")), hint.entity, "the hint's entity");
        }
    }
}
