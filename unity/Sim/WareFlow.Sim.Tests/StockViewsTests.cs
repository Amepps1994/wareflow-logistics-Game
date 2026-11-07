using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tests.Ported;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The Stock tab's words (UiModel/StockViews.cs): the classic building's page as it has always read, a parcel hub's
    /// holding rows and what its storage strategy steers there (checked against the hub at work: the sorters push the
    /// cages, the forklifts put back and re-slot them), the storage map's row names, and the Reorder chip's check against
    /// the ReorderSku command's refusals.
    /// </summary>
    [Collection(SharedLayoutsAlone.Name)]
    public class StockViewsTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        static readonly SlottingStrategy[] STRATEGIES = { SlottingStrategy.nearest, SlottingStrategy.demand, SlottingStrategy.grouped };

        static StockWords WordsUnder(GameState s, SlottingStrategy m)
        {
            s.slotting.strategy = m;
            return StockViews.Words(s);
        }

        [Fact(DisplayName = "the classic building's Stock tab reads as it always has: the racks, the nearest free rack slot, and each strategy's own line")]
        public void TheClassicBuildingsStockTabReadsAsItAlwaysHas()
        {
            var h = Create();
            Assert.False(Warehouse.IsHub(h.s));
            var w = WordsUnder(h.s, SlottingStrategy.nearest);
            Assert.False(w.hub);
            Assert.Equal("Stock rises when a delivery’s pallets land in the racks and falls as orders are picked. Each client keeps about eight hours of its orders here, so its deliveries follow what it sells.", w.explain);
            Assert.Equal("Units in rack storage, and how full the racks are.", w.stockTip);
            Assert.Equal("pallet", w.unit);
            Assert.Equal("in racks", w.kept);
            Assert.Null(w.lead);
            Assert.Equal(new[] { "The nearest free rack slot", "Fast movers near the docks, slow movers further in", "Next to pallets of the same product" }, w.titles);
            Assert.Equal("Empty slot", w.emptyTip);
            Assert.Equal("front (near the docks)", w.front);
            Assert.Equal("nearest slot", w.aside);
            Assert.Equal("Each pallet goes to the nearest free rack slot. Shortest put-away trips.", w.chosen);
            w = WordsUnder(h.s, SlottingStrategy.demand);
            Assert.Equal("by demand", w.aside);
            Assert.Equal("Fast movers are kept near the docks and low in the racks, slow movers further in. Idle forklifts tidy up one pallet at a time.", w.chosen);
            w = WordsUnder(h.s, SlottingStrategy.grouped);
            Assert.Equal("grouped", w.aside);
            Assert.Equal("Pallets go next to others of the same product, so stock is easy to find and count (fewer stock discrepancies).", w.chosen);
        }

        [Fact(DisplayName = "once the classic building has a sorting area, its Nearest line says the pallets the sorters scanned are stored by demand")]
        public void WithASortingAreaTheClassicNearestLineNamesTheScan()
        {
            var h = Create();
            h.s.economy.cash += 100000;
            Assert.Equal("Each pallet goes to the nearest free rack slot. Shortest put-away trips.", WordsUnder(h.s, SlottingStrategy.nearest).chosen);
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.sortingArea).ok);
            Assert.True(Site.GetLayout(h.s).sortingArea);
            Assert.Equal("Each pallet goes to the nearest free rack slot, except those the sorting area has scanned, which are stored by demand. Shortest put-away trips.", WordsUnder(h.s, SlottingStrategy.nearest).chosen);
            // the other strategies read as before
            Assert.Equal("Pallets go next to others of the same product, so stock is easy to find and count (fewer stock discrepancies).", WordsUnder(h.s, SlottingStrategy.grouped).chosen);
        }

        [Fact(DisplayName = "a parcel hub's Stock tab speaks of its holding rows, never of racks, and says the strategy steers the forklifts while the sorters push to the nearest free place")]
        public void AParcelHubsStockTabSpeaksOfItsHoldingRows()
        {
            var h = Create(start: "unit");
            Assert.True(Warehouse.IsHub(h.s));
            var chosen = new HashSet<string>();
            foreach (var m in STRATEGIES)
            {
                var w = WordsUnder(h.s, m);
                Assert.True(w.hub);
                Assert.Equal("cage", w.unit);
                Assert.Equal("in the holding rows", w.kept);
                Assert.Contains("holding rows", w.explain);
                Assert.Contains("holding rows", w.stockTip);
                Assert.Contains("The sorters push every cage to the nearest free place in the holding rows", w.lead);
                Assert.Contains("forklifts", w.lead);
                Assert.Equal(3, w.titles.Length);
                var said = new List<string> { w.explain, w.stockTip, w.kept, w.aside, w.lead, w.chosen, w.emptyTip, w.front };
                said.AddRange(w.titles);
                foreach (var text in said)
                {
                    Assert.False(string.IsNullOrEmpty(text));
                    Assert.DoesNotContain("rack", text, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("pallet", text, StringComparison.OrdinalIgnoreCase);
                }
                chosen.Add(w.chosen);
            }
            Assert.Equal(3, chosen.Count);
            Assert.Equal("no tidying", WordsUnder(h.s, SlottingStrategy.nearest).aside);
            // a cage the sort benches scanned goes back by demand under Nearest too (SlottingSystem.ChooseStorageSlot), and
            // the page says so rather than offering Nearest as the shorter put-back
            Assert.Contains("back by demand, as By demand does", WordsUnder(h.s, SlottingStrategy.nearest).chosen);
            Assert.DoesNotContain("put cages back", WordsUnder(h.s, SlottingStrategy.demand).chosen);
            Assert.Contains("idle forklifts", WordsUnder(h.s, SlottingStrategy.demand).chosen);
            Assert.Contains("fewer stock discrepancies", WordsUnder(h.s, SlottingStrategy.grouped).chosen);
        }

        [Fact(DisplayName = "the storage map calls a hub's rows holding rows, by the names its places carry, and leaves the classic racks, the cold room and the hazard cage as they are")]
        public void TheStorageMapCallsAHubsRowsHoldingRows()
        {
            var hub = Create(start: "unit");
            var rows = StorageViews.View(hub.s).rows;
            Assert.NotEmpty(rows);
            int holding = 0;
            foreach (var row in rows)
            {
                var (label, title) = StockViews.RowName(true, row);
                if (row.title.StartsWith("Rack ", StringComparison.Ordinal))
                {
                    holding++;
                    string n = row.title.Substring(5);
                    Assert.Equal($"H{n}", label);
                    Assert.Equal($"Holding row {n}", title);
                    // the same name every place in it carries ("Holding row 2 · position 5")
                    foreach (var col in row.cols)
                        foreach (var cell in col)
                            Assert.StartsWith($"{title} · ", cell.label);
                }
                else Assert.Equal((row.label, row.title), (label, title));
            }
            Assert.True(holding > 0, "the hub has holding rows");
            Assert.Equal(("Cold", "Cold room"), StockViews.RowName(true, new StorageRow { label = "Cold", title = "Cold room" }));
            Assert.Equal(("Haz", "Hazard cage"), StockViews.RowName(true, new StorageRow { label = "Haz", title = "Hazard cage" }));
            var classic = Create();
            foreach (var row in StorageViews.View(classic.s).rows) Assert.Equal((row.label, row.title), StockViews.RowName(false, row));
        }

        [Fact(DisplayName = "at a parcel hub the sorters fill the holding rows whatever the strategy, and only By demand do idle forklifts move cages between holding-row places")]
        public void AtAParcelHubOnlyByDemandDoIdleForkliftsMoveCages()
        {
            foreach (var m in STRATEGIES)
            {
                var h = Create(start: "unit");
                var L = h.L();
                h.s.slotting.strategy = m;
                int pushed = 0, reslots = 0;
                var ends = new HashSet<string>();
                for (int i = 0; i < 6; i++)
                {
                    h.Run(HOUR, () =>
                    {
                        var mv = h.s.slotting.move;
                        if (mv != null)
                        {
                            ends.Add(mv.from);
                            ends.Add(mv.to);
                        }
                        return false;
                    });
                    AutoResolve(h);
                    pushed = Math.Max(pushed, h.s.metrics.pushedToday ?? 0);
                    reslots = Math.Max(reslots, h.s.slotting.movesToday);
                }
                Assert.True(pushed > 0, $"{m}: the sorters pushed cages to the holding rows");
                if (m == SlottingStrategy.demand)
                {
                    Assert.True(reslots > 0, "by demand, idle forklifts re-slotted cages");
                    // between storage places (the hazard cage keeps its own), the holding rows among them
                    foreach (var id in ends) Assert.Equal(SlotKind.rack, L.slots[id].kind);
                    Assert.Contains(ends, id => L.slots[id].label.StartsWith("Holding row ", StringComparison.Ordinal));
                }
                else
                {
                    Assert.Equal(0, reslots);
                    Assert.Empty(ends);
                }
            }
        }

        [Fact(DisplayName = "at a parcel hub a cage left in a staging lane when its truck leaves part-loaded is put back in a holding row by a forklift")]
        public void AtAParcelHubACageLeftInAStagingLaneIsPutBackByAForklift()
        {
            // (at a hub the two rules often pick the same place from a staging lane: one level, near the lanes)
            var (h, L, putaway, left) = PutBackOfAScannedLoadLeftInItsLane("unit", rulesMustDiffer: false);
            Assert.Equal(SlotKind.rack, L.slots[putaway.destSlot].kind);
            // (cold and hazard goods keep to their own rooms)
            var storage = Products.Product(h.s.pallets[left].sku).storage;
            if (storage != StorageType.cold && storage != StorageType.hazard) Assert.StartsWith("Holding row ", L.slots[putaway.destSlot].label);
        }

        [Fact(DisplayName = "in the classic building a pallet the sorting area scanned, left in a staging lane, is put away where By demand would put it, also under Nearest")]
        public void AScannedPalletLeftInALaneIsPutAwayByDemand()
        {
            var (_, L, putaway, _) = PutBackOfAScannedLoadLeftInItsLane("classic", rulesMustDiffer: true);
            Assert.Equal(SlotKind.rack, L.slots[putaway.destSlot].kind);
        }

        /// <summary>
        /// The first order whose truck is at its door with some of it aboard and the rest still in its lane is sent away
        /// (with `rulesMustDiffer`, one whose left-behind load the two rules below place differently), the load is marked
        /// as scanned by the sorting area, and its put-away, once the game has resolved it, is taken back and resolved
        /// again in the same state: under Nearest it goes where By demand puts a scanned load, as the Stock page says, and
        /// not (where they differ) where Nearest puts stock never scanned.
        /// </summary>
        static (SimHarness h, SiteLayout L, Task putaway, string left) PutBackOfAScannedLoadLeftInItsLane(string start, bool rulesMustDiffer)
        {
            var h = Create(start: start);
            var L = h.L();
            string left = null;
            bool RulesDiffer(string sku, double x)
            {
                string plain = SlottingSystem.ChooseStorageSlot(h.Ctx(), sku, x, Site.INTERIOR.crossZ, sorted: false);
                h.s.slotting.strategy = SlottingStrategy.demand;
                string byDemand = SlottingSystem.ChooseStorageSlot(h.Ctx(), sku, x, Site.INTERIOR.crossZ, sorted: true);
                h.s.slotting.strategy = SlottingStrategy.nearest;
                return plain != byDemand;
            }
            bool sent = h.Run(10 * HOUR, () =>
            {
                AutoResolve(h);
                foreach (var t in h.s.trucks.ValuesInPlace)
                {
                    if (t.direction != TruckDirection.outbound || !Helpers.IsDockedStatus(t)) continue;
                    var sh = h.s.shipments[t.shipmentId];
                    if (sh == null || sh.loaded < 1 || sh.loaded >= sh.totalPallets) continue;
                    string staged = sh.palletIds.FindFirst(pid => h.s.pallets[pid]?.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.stage
                        && (!rulesMustDiffer || RulesDiffer(h.s.pallets[pid].sku, L.slots[ps.slotId].x)));
                    if (staged == null || !h.cmd.DepartTruck(t.id).ok) continue;
                    left = staged;
                    return true;
                }
                return false;
            });
            Assert.True(sent, $"{start}: a truck sent away part-loaded with a load still in its lane");
            Assert.Equal(SlottingStrategy.nearest, h.s.slotting?.strategy ?? SlottingStrategy.nearest);
            // as a load the sorting area scanned (the first truck's may be opening stock, never scanned)
            h.s.pallets[left].sorted = true;
            Task putaway = null;
            Assert.True(h.Run(2 * HOUR, () =>
            {
                var p = h.s.pallets[left];
                var k = p?.taskId != null ? h.s.tasks[p.taskId] : null;
                if (k != null && k.type == TaskType.putaway && k.destSlot != null) putaway = k;
                return putaway != null;
            }), $"{left} given a put-away");
            var cage = h.s.pallets[left];
            var stage = L.slots[((PalletInSlot)cage.loc).slotId];
            string chosen = putaway.destSlot;
            h.s.slots[chosen].reservedBy = null;
            putaway.destSlot = null;
            string neverScanned = SlottingSystem.ChooseStorageSlot(h.Ctx(), cage.sku, stage.x, Site.INTERIOR.crossZ, sorted: false);
            Assert.Equal(Helpers.FindStorageSlot(h.Ctx(), cage.sku, stage.x, Site.INTERIOR.crossZ), neverScanned);
            h.s.slotting.strategy = SlottingStrategy.demand;
            string byDemand = SlottingSystem.ChooseStorageSlot(h.Ctx(), cage.sku, stage.x, Site.INTERIOR.crossZ, sorted: true);
            h.s.slotting.strategy = SlottingStrategy.nearest;
            if (rulesMustDiffer) Assert.NotEqual(neverScanned, byDemand);
            var resolve = typeof(TaskSystem).GetMethod("ResolveDestination", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.True((bool)resolve.Invoke(null, new object[] { h.Ctx(), putaway }));
            Assert.Equal(byDemand, putaway.destSlot);
            Assert.Equal(chosen, putaway.destSlot);
            return (h, L, putaway, left);
        }

        [Fact(DisplayName = "the Reorder chip books where the command would, and near the credit line is off with the order panel's words, as the command refuses it")]
        public void TheReorderChipIsOffNearTheCreditLine()
        {
            foreach (var start in new[] { "classic", "unit" })
            {
                var h = Create(start: start);
                Quiet(h.s);
                // an active product nothing is bringing in, kept at room temperature
                string sku = h.s.activeSkus.Find(k => Helpers.InboundFor(h.s, k) == null && Products.Product(k).storage != StorageType.cold);
                Assert.True(sku != null, $"{start}: a product to reorder");
                double cash = h.s.economy.cash;
                // $100 of credit left: less than the reorder's fee
                h.s.economy.cash = CREDIT_LIMIT + 100;
                string why = StockViews.ReorderRefusal(h.s, sku);
                Assert.Equal($"Reordering it costs ${Js.S(ECONOMY.reorderFee)}. {Blockers.CreditBlocker(Helpers.CreditLeft(h.s), ECONOMY.reorderFee)}", why);
                var refused = h.cmd.ReorderSku(sku);
                Assert.False(refused.ok, $"{start}: the command refuses it too");
                Assert.Equal(Blockers.CreditBlocker(Helpers.CreditLeft(h.s), ECONOMY.reorderFee), refused.message);
                // with the cash back, the chip books, and so does the command
                h.s.economy.cash = cash;
                Assert.Null(StockViews.ReorderRefusal(h.s, sku));
                var booked = h.cmd.ReorderSku(sku);
                Assert.True(booked.ok, booked.message);
                // and once the delivery is booked the chip names it, as the command refuses a second truck
                var pending = Helpers.InboundFor(h.s, sku);
                Assert.NotNull(pending);
                Assert.StartsWith($"{pending.id} already brings it and arrives in about ", StockViews.ReorderRefusal(h.s, sku));
                Assert.False(h.cmd.ReorderSku(sku).ok);
            }
        }

        [Fact(DisplayName = "the Reorder chip is off for a cold product with no cold room and for a product no client takes, as the command refuses them")]
        public void TheReorderChipIsOffForTheCommandsOtherRefusals()
        {
            var h = Create(start: "unit");
            Quiet(h.s);
            Assert.False(Sites.EffectiveFixtures(h.s).coldRoom);
            var cold = Products.PRODUCTS.Find(p => p.storage == StorageType.cold);
            Assert.NotNull(cold);
            if (!h.s.activeSkus.Contains(cold.sku)) h.s.activeSkus.Add(cold.sku);
            Assert.Equal("Build a cold room (Upgrades) to reorder it.", StockViews.ReorderRefusal(h.s, cold.sku));
            Assert.False(h.cmd.ReorderSku(cold.sku).ok);
            var gone = Products.PRODUCTS.Find(p => p.storage != StorageType.cold && !h.s.activeSkus.Contains(p.sku));
            Assert.NotNull(gone);
            Assert.Equal("No client here takes it any more, so it cannot be reordered.", StockViews.ReorderRefusal(h.s, gone.sku));
            Assert.False(h.cmd.ReorderSku(gone.sku).ok);
        }

        [Fact(DisplayName = "reading the Stock tab's words and the Reorder chip's check leaves the state exactly as it was")]
        public void ReadingTheStockWordsLeavesTheStateAsItWas()
        {
            foreach (var start in new[] { "classic", "unit" })
            {
                var h = Create(start: start);
                h.Run(30 * MIN);
                string before = Fingerprint(h.s);
                StockViews.Words(h.s);
                foreach (var p in Products.PRODUCTS) StockViews.ReorderRefusal(h.s, p.sku);
                foreach (var row in StorageViews.View(h.s).rows) StockViews.RowName(Warehouse.IsHub(h.s), row);
                Assert.Equal(before, Fingerprint(h.s));
            }
        }
    }

    /// <summary>
    /// Tests that play the hub and the classic building for hours run one at a time, with no other test's simulation
    /// beside them: the layouts the simulation keeps (Site.GetLayout) are shared by every game in the process, and a
    /// layout's conveyor nets are filled in as games first ask for them (Conveyors.ConveyorNetOf). That cache is locked
    /// since a4fcc0d; the collection stays, as these tests are long and gain little from running beside others.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class SharedLayoutsAlone
    {
        public const string Name = "Shared layouts: one game at a time";
    }
}
