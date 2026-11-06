using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Tests.Ported.Group6Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/sorting.test.ts: the sorting area, its sort lanes and the sorters who scan deliveries before they are put away.</summary>
    public class SortingTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        static readonly ShiftId[] SHIFTS = { ShiftId.day, ShiftId.evening, ShiftId.night };

        /// <summary>A site with the sorting area built and `sorters` on every shift (the classic opening takes every upgrade).</summary>
        static SimHarness Sorting(int sorters = 1)
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.economy.cash += 100000;
            s.progress.level = 2;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.sortingArea).ok, "the sorting area is built");
            foreach (var shift in SHIFTS) Assert.True(h.cmd.SetStaffCount(shift, FloorRole.sorter, sorters).ok);
            return h;
        }

        static List<Pallet> InSortLane(GameState s, SiteLayout L) => s.pallets.Values.Filter(p => p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.sort);

        static bool InRacks(GameState s, SiteLayout L, string id)
        {
            var p = s.pallets[id];
            return p != null && p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack;
        }

        static bool SorterAtTheBenches(GameState s) => StaffSystem.Members(s).Any(m => m.role == StaffRole.sorter && m.status == StaffStatus.working && m.post?.kind == "sort");

        [Fact(DisplayName = "a site without the sorting area can buy it at any size; built, it adds eight sort lanes off the cross aisle, a sorter on every shift and a conveyor")]
        public void ASiteWithoutTheSortingAreaCanBuyItAtAnySize()
        {
            // a small unit from a career started before the sorting area came built in (the classic building, no hub)
            var small = Create(start: "unit");
            ClassicUnit(small.s);
            small.s.building.sorting = null;
            foreach (var d in small.s.docks.ValuesInPlace)
            {
                d.conveyor = null;
                d.beltAt = null;
                d.mode = DockMode.any;
            }
            foreach (var shift in SHIFTS) small.s.staffing.roster.counts[shift][FloorRole.sorter] = 0;
            var def = Upgrades.UPGRADE_BY_ID[UpgradeId.sortingArea];
            Assert.Equal(1, Sites.UpgradeLimit(def, small.s)); // room for it in a small unit
            Assert.False(Sites.NeedsBiggerSize(def, small.s));
            Assert.Null(Sites.SizeForNextLevel(def, small.s));
            Assert.False(small.cmd.SetStaffCount(ShiftId.day, FloorRole.sorter, 1).ok, "no sorters without a sorting area");
            small.s.economy.cash = 100000;
            Assert.True(small.cmd.PurchaseUpgrade(UpgradeId.sortingArea).ok);
            // its conveyor goes in at the dock nearest it (Dock 2 is free), and Dock 1, loading an order, goes over to outbound
            Assert.Equal(DockConveyor.fitted, small.s.docks["D2"].conveyor);
            Assert.Equal(DockMode.inbound, small.s.docks["D2"].mode);
            Assert.Equal(DockMode.outbound, small.s.docks["D1"].mode);
            Assert.Equal(1, Sites.UpgradeLimit(def, small.s)); // bought once
            Assert.False(small.cmd.PurchaseUpgrade(UpgradeId.sortingArea).ok);
            var L = small.L();
            Assert.True(L.sortingArea);
            Assert.Equal(8, L.sortSlotIds.Count);
            foreach (var id in L.sortSlotIds)
            {
                var sl = L.slots[id];
                Assert.Equal(SlotKind.sort, sl.kind);
                Assert.Equal("sort", L.nodes[sl.node]?.zone);
                Assert.True(small.s.slots[id] != null, "the lane has state");
            }
            Assert.True(NavGraph.IsLockedZone("sort"), "one forklift at a time in the lane");
            Assert.True(L.nodes["sort:spur"] != null && L.adj["sort:spur"].Count >= 2, "the spur joins the cross aisle");
            Assert.True(L.sortSlotIds.All(id => !L.rackSlotIds.Contains(id)), "sort lanes are not storage");
            foreach (var shift in SHIFTS) Assert.True(small.s.staffing.roster.counts[shift][FloorRole.sorter] == 1, $"a sorter on the {shift} shift");
            Assert.True(small.s.notifications.Any(n => n.title == "Upgrade: Sorting area"));
            // the sort benches are on the walkways
            var g = Walkways.WalkGraphOf(L);
            for (int b = 0; b < Site.INTERIOR.sortBayXs.Length; b++) Assert.True(g.nodes.ContainsKey($"srt{b}") && g.indoor.Contains($"srt{b}"));
            Assert.Contains(FloorRole.sorter, StaffViews.View(small.s).floorRoles);
            Assert.DoesNotContain(FloorRole.sorter, StaffViews.View(Create().s).floorRoles); // no sorter column without a sorting area
        }

        [Fact(DisplayName = "deliveries are unloaded into the sort lanes, scanned by a sorter and only then put away, with stock counted as it lands in the racks")]
        public void DeliveriesAreUnloadedIntoTheSortLanesScannedByASorterAndOnlyThenPutAway()
        {
            var h = Sorting(1);
            var s = h.s;
            var L = h.L();
            // the sorter walks in from the car park and on to the benches (about a quarter of an hour)
            Assert.True(h.Run(20 * MIN, () => SorterAtTheBenches(s)), "a sorter at the sort benches");
            Assert.Equal(1, StaffSystem.SortersOnDuty(s));
            // TRK-2481 brings 8 pallets: each goes into a sort lane, not straight into the racks
            var inbound = s.shipments.Find(x => x.type == ShipmentType.inbound && x.status != ShipmentStatus.delivered);
            double stock0 = Helpers.StockOnHand(s, L);
            bool sawLane = false, sawSorted = false, stockRoseEarly = false;
            var ids = new HashSet<string>(inbound.palletIds);
            Assert.True(
                h.Run(90 * MIN, () =>
                {
                    var lanes = InSortLane(s, L).Filter(p => ids.Contains(p.id));
                    if (lanes.Count > 0) sawLane = true;
                    if (lanes.Any(p => p.sorted == true)) sawSorted = true;
                    // stock does not rise while every pallet of the delivery is still off the racks (in lanes, on trucks or forks)
                    int stored = ids.Count(id => InRacks(s, L, id));
                    if (stored == 0 && Helpers.StockOnHand(s, L) > stock0 + 1) stockRoseEarly = true;
                    return ids.All(id => InRacks(s, L, id));
                }),
                "every pallet of the delivery reached the racks");
            Assert.True(sawLane, "pallets went through the sort lanes");
            Assert.True(sawSorted, "the sorter scanned them there");
            Assert.True(!stockRoseEarly, "stock on hand rose only as pallets reached the racks");
            foreach (var id in ids) Assert.True(s.pallets[id].sorted == true, $"{id} was sorted");
            Assert.True((s.metrics.sortedToday ?? 0) >= ids.Count, $"sorted today: {s.metrics.sortedToday}");
            Assert.True(Helpers.StockOnHand(s, L) > stock0);
            Assert.Empty(Invariants.CheckInvariants(s));
            // a pallet in a lane is incoming stock, not on hand
            var inv = Helpers.ComputeInventory(s, L);
            Assert.True(inv.Values.All(e => Js.Finite(e.incoming)));
        }

        [Fact(DisplayName = "without a sorter on duty the lanes are cleared unscanned, and the Staff tab and Needs attention say so")]
        public void WithoutASorterOnDutyTheLanesAreClearedUnscanned()
        {
            var h = Sorting(1);
            var s = h.s;
            var L = h.L();
            foreach (var shift in SHIFTS) Assert.True(h.cmd.SetStaffCount(shift, FloorRole.sorter, 0).ok);
            h.Run(1);
            Assert.Equal(0, StaffSystem.SortersOnDuty(s));
            var inbound = s.shipments.Find(x => x.type == ShipmentType.inbound && x.status != ShipmentStatus.delivered);
            var ids = new HashSet<string>(inbound.palletIds);
            bool flagged = false;
            Assert.True(
                h.Run(90 * MIN, () =>
                {
                    if (Helpers.SortLaneCounts(s, L).unsorted > 0)
                    {
                        if (Views.Bottlenecks(s).Any(b => b.id == "sorters")) flagged = true;
                        if (StaffViews.View(s).issues.Any(i => i.key == "sort")) flagged = true;
                    }
                    return ids.All(id => InRacks(s, L, id));
                }),
                "the delivery still reached the racks");
            Assert.True(flagged, "the empty benches were flagged while pallets waited");
            Assert.True(ids.All(id => s.pallets[id].sorted != true), "nobody scanned them");
            Assert.Empty(Invariants.CheckInvariants(s));
        }

        [Fact(DisplayName = "full sort lanes send a delivery straight to the racks instead, and the lanes count as room for the autopilot")]
        public void FullSortLanesSendADeliveryStraightToTheRacksInstead()
        {
            var h = Sorting(0);
            var s = h.s;
            var L = h.L();
            // fill every lane with pallets that are going nowhere (booked for a job, so nothing moves them)
            foreach (var id in L.sortSlotIds)
            {
                var p = Factories.CreatePallet(s, "BX-M", new PalletInSlot(id));
                s.slots[id].palletId = p.id;
                p.taskId = "T-held";
                // { ...Object.values(s.tasks)[0]!, id: 'T-held', status: 'active', palletId: p.id, forkliftId: null }
                var held = ShallowCopy(s.tasks.Values[0]);
                held.id = "T-held";
                held.status = TaskStatus.active;
                held.palletId = p.id;
                held.forkliftId = null;
                s.tasks["T-held"] = held;
            }
            var inbound = s.shipments.Find(x => x.type == ShipmentType.inbound && x.status != ShipmentStatus.delivered);
            var ids = new HashSet<string>(inbound.palletIds);
            Assert.True(h.Run(90 * MIN, () => ids.All(id => InRacks(s, L, id))), "the delivery went into the racks");
            Assert.True(ids.All(id => s.pallets[id].sorted != true));
        }

        [Fact(DisplayName = "a sorter scans faster with skill, a sharp eye and the automated sorter")]
        public void ASorterScansFasterWithSkillASharpEyeAndTheAutomatedSorter()
        {
            var h = Sorting(1);
            var s = h.s;
            Assert.True(h.Run(20 * MIN, () => SorterAtTheBenches(s)));
            var sorter = StaffSystem.Members(s).FindFirst(m => m.role == StaffRole.sorter && m.status == StaffStatus.working);
            sorter.trait = StaffTraitId.quickLearner;
            sorter.xp = 0;
            var L = h.L();
            string lane = L.sortSlotIds[0];
            double Time(bool upgrades, StaffTraitId trait)
            {
                sorter.trait = trait;
                s.upgrades[UpgradeId.automatedSorting] = upgrades ? 1 : 0;
                var p = Factories.CreatePallet(s, "BX-M", new PalletInSlot(lane));
                s.slots[lane].palletId = p.id;
                double t0 = s.time;
                Assert.True(h.Run(60, () => p.sorted == true), "scanned");
                double took = s.time - t0;
                // clear the lane for the next run
                s.slots[lane].palletId = null;
                s.pallets.Remove(p.id);
                return took;
            }
            double plain = Time(false, StaffTraitId.quickLearner);
            Assert.True(plain >= STAFF.sortSeconds * 0.9, $"a rookie takes about {STAFF.sortSeconds} s ({Js.Fixed(plain, 1)} s)");
            double sharp = Time(false, StaffTraitId.sharpEye);
            Assert.True(sharp < plain, $"sharp eye {Js.Fixed(sharp, 1)} s < {Js.Fixed(plain, 1)} s");
            double automated = Time(true, StaffTraitId.quickLearner);
            Assert.True(automated < plain * 0.65, $"automated {Js.Fixed(automated, 1)} s");
        }

        [Fact(DisplayName = "a save from before the sorting area loads with no sorters rostered and plays on")]
        public void ASaveFromBeforeTheSortingAreaLoadsWithNoSortersRosteredAndPlaysOn()
        {
            var h = Create();
            h.Run(20);
            var file = SaveJson(h.s);
            file["version"] = 7;
            foreach (var shift in ((JObject)file["state"]["staffing"]["roster"]["counts"]).Properties()) ((JObject)shift.Value).Remove("sorter");
            ((JObject)file["state"]["metrics"]).Remove("sortedToday");
            var res = SaveSystem.RestoreSave(file);
            Assert.NotNull(res);
            Assert.Equal(0, res.state.staffing.roster.counts[ShiftId.day][FloorRole.sorter]);
            Assert.Equal(0, res.state.metrics.sortedToday);
            Assert.True(res.state.staffing.roster.counts[ShiftId.day][FloorRole.checker] == 3, "the rest of the roster as it was");
        }
    }
}
