using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tests.Ported;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.StockControl;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Sim5
{
    /// <summary>
    /// Round 5's stock control and racking (Config/StockControl, StockSystem, Racking) and the real books' last pieces
    /// (BusinessSystem5): goods in against the advice note, cycle counts, shipping short, customer returns graded at the sort,
    /// damage to the racking and the morning rack walk; the shrinkage allowance, corporation tax and the insurance excess.
    /// </summary>
    public class StockControlTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        static SimHarness Game(string start = null)
        {
            var h = Create(start: start);
            Quiet(h.s);
            return h;
        }

        static SimHarness Real(int seed = 20481) =>
            new SimHarness(new Simulation(InitialState.CreateInitialState(new NewGameOptions { seed = seed, unit = true, business = true })));

        /// <summary>A free rack pallet of goods standing still (the first).</summary>
        static Pallet FreeRackPallet(SimHarness h) =>
            h.s.pallets.Values.First(p => p.loc is PalletInSlot ps && h.L().slots[ps.slotId]?.kind == SlotKind.rack && string.IsNullOrEmpty(p.taskId) && string.IsNullOrEmpty(p.shipmentId) && Data.Products.Product(p.sku).freight == Freight.goods && p.units > 6);

        // -------------------------------------------------------------------------------------------------------------
        // Goods in
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "a delivery booked now holds a few goods pallets short or over its advice note, the same each time for the seed")]
        public void AdvisedDeliveries()
        {
            int Differ(SimHarness h)
            {
                int n = 0;
                for (int i = 0; i < 12; i++)
                {
                    string id = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { sku = "BX-M", pallets = 6, etaMinutes = 30 });
                    foreach (var pid in h.s.shipments[id].palletIds)
                    {
                        var p = h.s.pallets[pid];
                        Assert.Equal(Data.Products.Product("BX-M").unitsPerPallet, p.recordedUnits);
                        if (p.units != p.recordedUnits) n++;
                        if (p.units < p.recordedUnits) Assert.InRange(p.recordedUnits - p.units, 1, JsMath.Round(p.recordedUnits * GOODS_IN.shortMax) + 1);
                    }
                }
                return n;
            }
            int a = Differ(Game()), b = Differ(Game());
            Assert.Equal(a, b);
            // about one pallet in twelve, over 72
            Assert.InRange(a, 1, 20);
        }

        [Fact(DisplayName = "a dock checker at the door counts a short pallet and notes it on the delivery note; with nobody there it is signed for unchecked")]
        public void CountedAtTheDoor()
        {
            var h = Game();
            var ctx = h.Ctx();
            string id = ScheduleSystem.ScheduleInbound(ctx, new InboundOpts { sku = "BX-M", pallets = 2, etaMinutes = 30 });
            var sh = h.s.shipments[id];
            var p1 = h.s.pallets[sh.palletIds[0]];
            var p2 = h.s.pallets[sh.palletIds[1]];
            p1.units = p1.recordedUnits - 4;
            p2.units = p2.recordedUnits - 3;
            var dock = h.s.docks.Values.First();
            // nobody at the door: signed for unchecked
            foreach (var m in h.s.staff.Values) if (m.post is PostDock pd && pd.id == dock.id) m.post = null;
            Assert.Null(StaffSystem.CheckerAt(h.s, dock.id));
            StockSystem.Received(ctx, p1, dock.id);
            Assert.Equal(dock.id, p1.uncheckedAt);
            Assert.Equal(p1.units + 4, p1.recordedUnits);
            Assert.Equal(1, h.s.stock.today.@unchecked);
            // a checker at the door: counted, noted against the supplier, the records right
            var checker = h.s.staff.Values.First(m => m.role == StaffRole.checker);
            checker.status = StaffStatus.working;
            checker.post = new PostDock(dock.id);
            StockSystem.Received(ctx, p2, dock.id);
            Assert.Equal(p2.units, p2.recordedUnits);
            Assert.Null(p2.uncheckedAt);
            Assert.Equal(3, sh.osd);
            Assert.Equal(1, h.s.stock.today.noted);
            Assert.Equal(2, h.s.stock.today.received);
            Assert.Contains(h.s.notifications, n => n.title == $"Goods in: {p2.id} short" && n.read);
        }

        [Fact(DisplayName = "at a site that sorts, a pallet off a door with nobody at it is left for the sort scan to count, not signed for unchecked")]
        public void SortingSiteCountsAtTheSort()
        {
            var h = Game("unit");
            var ctx = h.Ctx();
            Assert.True(h.L().sortingArea);
            string id = ScheduleSystem.ScheduleInbound(ctx, new InboundOpts { sku = "BX-M", pallets = 1, etaMinutes = 30 });
            var p = h.s.pallets[h.s.shipments[id].palletIds[0]];
            p.units = p.recordedUnits - 2;
            var dock = h.s.docks.Values.First();
            foreach (var m in h.s.staff.Values) if (m.post is PostDock pd && pd.id == dock.id) m.post = null;
            StockSystem.Received(ctx, p, dock.id);
            Assert.Null(p.uncheckedAt);
            Assert.Equal(0, h.s.stock.today.@unchecked);
            Assert.Equal(p.units + 2, p.recordedUnits);
        }

        [Fact(DisplayName = "the sort scan notes a short the door did not count, and grades a customer return: unsellable units to the client, the grading billed")]
        public void SortScan()
        {
            var h = Game("unit");
            var ctx = h.Ctx();
            var p = FreeRackPallet(h);
            // a short the sort scan found (FinishSort has put its records right by then)
            StockSystem.Sorted(ctx, p, 3);
            Assert.Equal(1, h.s.stock.today.noted);
            // a customer return: graded at the scan, which takes longer
            p.returns = true;
            Assert.Equal(RETURNS.gradeFactor, StockSystem.ScanFactor(p));
            double before = p.units, revenue = h.s.economy.revenueToday;
            StockSystem.Sorted(ctx, p, 0);
            Assert.Null(p.returns);
            Assert.True(p.units < before && p.units >= before * (1 - RETURNS.scrapMax) - 1);
            Assert.Equal(p.units, p.recordedUnits);
            Assert.Equal(revenue + RETURNS.fee, h.s.economy.revenueToday, 6);
            Assert.Equal(1, h.s.stock.today.returns);
            Assert.Equal(before - p.units, h.s.stock.today.scrapped, 6);
            Assert.Equal(1, StockSystem.ScanFactor(p));
        }

        [Fact(DisplayName = "a short the sort scan finds on a delivery is the supplier's to make good, not stock lost: a flagged pallet's, a return's or a stored pallet's is")]
        public void SortScanShortIsTheSuppliers()
        {
            var h = Game("unit");
            var ctx = h.Ctx();
            string id = ScheduleSystem.ScheduleInbound(ctx, new InboundOpts { sku = "BX-M", pallets = 1, etaMinutes = 30 });
            var p = h.s.pallets[h.s.shipments[id].palletIds[0]];
            // still on its delivery: noted against the supplier, as a dock checker's count at the door is
            Assert.True(StockSystem.SupplierVariance(h.s, p));
            // stock an inventory mismatch flagged has gone missing here
            p.flagged = true;
            Assert.False(StockSystem.SupplierVariance(h.s, p));
            p.flagged = null;
            // a customer return is graded, not counted against an advice note
            p.returns = true;
            Assert.False(StockSystem.SupplierVariance(h.s, p));
            p.returns = null;
            // a pallet put away long ago, off no delivery
            Assert.False(StockSystem.SupplierVariance(h.s, FreeRackPallet(h)));
            // none in the guided shift (no advice notes then)
            h.s.tutorial.active = true;
            Assert.False(StockSystem.SupplierVariance(h.s, p));
        }

        [Fact(DisplayName = "now and then a retail client's delivery is a load of its customers' returns, at a site that sorts")]
        public void ReturnsLoads()
        {
            var h = Game("unit");
            var ctx = h.Ctx();
            var c = h.s.contracts.active.Values.First(k => Data.Clients.ClientDef(k.client)?.category == "Retail");
            int returns = 0;
            for (int i = 0; i < 60; i++)
            {
                var b = ScheduleSystem.ContractBooking(c);
                string id = ScheduleSystem.ScheduleInbound(ctx, new InboundOpts { booking = b, pallets = 2, etaMinutes = 30 });
                if (id == null) continue;
                var sh = h.s.shipments[id];
                if (sh.returns != true) continue;
                returns++;
                Assert.Contains("returns", sh.origin);
                Assert.All(sh.palletIds, pid => Assert.Equal(h.s.pallets[pid].recordedUnits, h.s.pallets[pid].units));
                Assert.All(sh.palletIds.Where(pid => Data.Products.Product(h.s.pallets[pid].sku).freight == Freight.goods), pid => Assert.True(h.s.pallets[pid].returns));
            }
            Assert.InRange(returns, 1, 15);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Cycle counts
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "a cycle count is booked in a quiet moment for the pallet longest uncounted, and puts its records right")]
        public void CycleCount()
        {
            var h = Game();
            var p = FreeRackPallet(h);
            p.units -= 5;
            // the oldest on record by far: the first to be counted once the floor is quiet
            p.receivedAt = -30 * HOUR;
            Assert.True(h.Run(3 * HOUR, () => p.countedAt != null), "no count came");
            Assert.Equal(p.units, p.recordedUnits);
            Assert.Null(p.uncheckedAt);
            var st = h.s.stock;
            Assert.True(st.today.counts >= 1);
            Assert.True(st.today.found >= 1);
            Assert.Contains(h.s.notifications, n => n.title == $"Cycle count: {p.id} 5 short" && n.read);
        }

        [Fact(DisplayName = "a variance the mismatch card flagged and the player left as it was is recounted at once, and kept from orders meanwhile")]
        public void FlaggedVarianceRecounted()
        {
            var h = Game();
            Harness.AutoResolve(h);
            var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.inventoryMismatch);
            Assert.NotNull(ev);
            var p = h.s.pallets[ev.data.palletId];
            Assert.True(p.flagged);
            Assert.True(p.recordedUnits > p.units);
            // while the card is up nothing is booked
            h.Run(2);
            Assert.Null(p.taskId);
            Assert.True(h.cmd.ResolveEvent(ev.id, "ignore").ok);
            h.Run(2);
            var task = h.s.tasks[p.taskId];
            Assert.Equal(TaskType.recount, task.type);
            Assert.Equal(COUNT.flaggedPriority, task.priority);
            Assert.True(h.Run(2 * HOUR, () => p.flagged == null), "not recounted");
            Assert.Equal(p.units, p.recordedUnits);
            Assert.Contains(h.s.notifications, n => n.title.StartsWith($"Cycle count: {p.id}") && n.read);
        }

        [Fact(DisplayName = "the system counts at most COUNT.perHour an hour, one at a time, and none while counts are switched off")]
        public void CountPace()
        {
            var h = Game();
            int lastHour = -1, started = 0, most = 0;
            string last = null;
            h.Run(12 * HOUR, () =>
            {
                var st = h.s.stock;
                if (st?.countTask != null && st.countTask != last)
                {
                    last = st.countTask;
                    int hour = Helpers.GameHourOf(h.s.time);
                    if (hour != lastHour)
                    {
                        lastHour = hour;
                        started = 0;
                    }
                    started++;
                    most = Math.Max(most, started);
                    Assert.Equal(1, h.s.tasks.Values.Count(k => k.type == TaskType.recount && k.priority == COUNT.priority));
                }
                return false;
            });
            Assert.InRange(most, 1, COUNT.perHour);
            Assert.True(h.cmd.SetCycleCounts(false).ok);
            int counts = h.s.stock.today.counts;
            h.Run(3 * HOUR);
            Assert.DoesNotContain(h.s.tasks.Values, k => k.type == TaskType.recount && k.priority == COUNT.priority && k.status == TaskStatus.pending);
            Assert.True(h.s.stock.today.counts <= counts + 1);
            Assert.True(h.cmd.SetCycleCounts(true).ok);
            Assert.Null(h.s.stock.countsOff);
        }

        [Fact(DisplayName = "record accuracy by location counts the rack pallets of goods whose records match")]
        public void Accuracy()
        {
            var h = Game();
            var (share, pallets, wrong) = StockSystem.Accuracy(h.s, h.L());
            Assert.Equal(1, share);
            Assert.Equal(0, wrong);
            var p = FreeRackPallet(h);
            p.units -= 2;
            var (share2, pallets2, wrong2) = StockSystem.Accuracy(h.s, h.L());
            Assert.Equal(pallets, pallets2);
            Assert.Equal(1, wrong2);
            Assert.Equal((double)(pallets - 1) / pallets, share2.Value, 9);
            var v = StockControlViews.Of(h.s);
            Assert.NotNull(v.accuracy);
            Assert.Contains("match their records", v.accuracyText);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Shipping short
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "a pallet short of its records goes out short: the customer claims the units and a fee, and it is no perfect order")]
        public void ShippedShort()
        {
            var h = Game();
            var ctx = h.Ctx();
            var p = FreeRackPallet(h);
            p.units -= 6;
            var sh = new Shipment { id = "SHP-T", type = ShipmentType.outbound };
            StockSystem.Loaded(h.s, sh, p);
            Assert.Equal(6, sh.unitsShort);
            Assert.Equal(1, sh.palletsShort);
            Assert.True(StockSystem.ShippedShort(sh));
            double value = 6 * Data.Products.Product(p.sku).unitValue;
            double rep = h.s.reputation;
            Assert.Equal(JsMath.Round((value + SHORT_SHIP.feePerPallet) * DIFFICULTY.Of(h.s.progress).penalties), StockSystem.ShortClaims(ctx, sh));
            Assert.True(h.s.reputation < rep || rep == 0);
            Assert.Equal(1, h.s.stock.today.shortShipped);
            Assert.Contains("6 units short", StockSystem.ShortNote(sh));
            // in full: nothing to claim
            var whole = new Shipment { id = "SHP-W", type = ShipmentType.outbound };
            StockSystem.Loaded(h.s, whole, h.s.pallets.Values.First(x => x != p && x.units == x.recordedUnits));
            Assert.Equal(0, StockSystem.ShortClaims(ctx, whole));
        }

        // -------------------------------------------------------------------------------------------------------------
        // The racking
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "amber damage keeps the bay from being refilled until the contractor's routine visit repairs it, for a fee")]
        public void Amber()
        {
            var h = Game();
            Assert.True(h.cmd.DebugRackStrike(RackGrade.amber).ok);
            var d = h.s.stock.racking.Single();
            Assert.Equal(RackGrade.amber, d.grade);
            Assert.NotNull(d.foundAt);
            Assert.True(d.slots.Count >= 2);
            Assert.All(d.slots, id => Assert.True(h.s.slots[id].isOut));
            Assert.All(d.slots, id => Assert.False(Helpers.SlotFree(h.s, id)));
            // nothing is moved out of an amber bay
            Assert.DoesNotContain(h.s.tasks.Values, k => k.type == TaskType.move && k.from is EndpointSlot es && d.slots.Contains(es.slotId));
            Assert.Equal(d.foundAt.Value + RACKING.routineHours * HOUR, d.repairAt.Value, 6);
            double fees = h.s.economy.feesToday;
            Assert.True(h.Run(RACKING.routineHours * HOUR + 5, () => h.s.stock.racking == null), "not repaired");
            Assert.All(d.slots, id => Assert.Null(h.s.slots[id].isOut));
            Assert.Contains(h.s.economy.ledger, l => l.label == $"Racking repair: {d.label}");
        }

        [Fact(DisplayName = "red damage has the bay unloaded at once, and its card asks about a call-out, which repairs it within hours")]
        public void Red()
        {
            var h = Game();
            Assert.True(h.cmd.DebugRackStrike(RackGrade.red).ok);
            var d = h.s.stock.racking.Single();
            int loaded = d.slots.Count(id => !string.IsNullOrEmpty(h.s.slots[id].palletId) && string.IsNullOrEmpty(h.s.pallets[h.s.slots[id].palletId].shipmentId));
            Assert.True(loaded >= 1);
            h.Run(2);
            Assert.Equal(loaded, h.s.tasks.Values.Count(k => k.type == TaskType.move && k.from is EndpointSlot es && d.slots.Contains(es.slotId)));
            var ev = h.s.events.Single(e => !e.resolved && e.kind == EventKind.rackDamage);
            Assert.Equal(d.eventId, ev.id);
            Assert.Equal("routine", ev.defaultOption);
            double cash = h.s.economy.cash;
            Assert.True(h.cmd.ResolveEvent(ev.id, "callout").ok);
            Assert.True(d.callout);
            Assert.Equal(cash - Racking.CalloutCost(h.s), h.s.economy.cash, 6);
            Assert.True(d.repairAt.Value <= h.s.time + RACKING.calloutHours * HOUR + 1e-6);
            Assert.True(h.Run(RACKING.calloutHours * HOUR + 5, () => h.s.stock.racking == null), "not repaired");
            // a call-out was paid for: no routine fee on top
            Assert.DoesNotContain(h.s.economy.ledger, l => l.label == $"Racking repair: {d.label}");
        }

        [Fact(DisplayName = "a knock nobody reports is found at the morning rack walk")]
        public void RackWalk()
        {
            var h = Game();
            var L = h.L();
            var def = L.slots[L.rackSlotIds.First(id => Racking.Racked(L, L.slots[id]))];
            var d = Racking.Strike(h.Ctx(), null, def, RackGrade.amber);
            Assert.Null(d.foundAt);
            Assert.All(d.slots, id => Assert.Null(h.s.slots[id].isOut));
            Assert.Empty(StockControlViews.Racking(h.s));
            Assert.Single(StockControlViews.Racking(h.s, true));
            int day = h.s.day;
            Assert.True(h.Run(30 * HOUR, () => d.foundAt != null), "the walk did not find it");
            Assert.InRange(Format.HourOf(d.foundAt.Value), RACKING.walkHour, RACKING.walkHour + 0.05);
            Assert.All(d.slots, id => Assert.True(h.s.slots[id].isOut));
        }

        [Fact(DisplayName = "a red bay that comes down damages its pallets and goes on the accident record")]
        public void Collapse()
        {
            var h = Game();
            Assert.True(h.cmd.DebugRackStrike(RackGrade.collapsed).ok);
            var d = h.s.stock.racking.Single();
            Assert.Equal(RackGrade.collapsed, d.grade);
            Assert.True(d.slots.Where(id => h.s.slots[id].palletId != null).All(id => h.s.pallets[h.s.slots[id].palletId].damaged));
            Assert.Equal(1, h.s.safety.accidents);
            Assert.Contains(h.s.economy.ledger, l => l.label == $"Racking collapse: {d.label}" && l.amount == -EventSystem.Scaled(h.s, RACKING.collapseCost));
            Assert.Contains(h.s.notifications, n => n.title == $"Racking collapse: {d.label}" && n.severity == NotificationSeverity.critical);
        }

        [Fact(DisplayName = "a parcel hub's holding rows stand on the floor: no racking to knock")]
        public void HubHasNoRacking()
        {
            var h = Game("unit");
            var L = h.L();
            Assert.True(L.hub);
            Assert.DoesNotContain(L.rackSlotIds, id => Racking.Racked(L, L.slots[id]));
            Assert.False(h.cmd.DebugRackStrike(RackGrade.red).ok);
        }

        [Fact(DisplayName = "the strike chance follows the driver, the bonus, the small hours and safety training")]
        public void StrikeChance()
        {
            var h = Game();
            var f = h.s.forklifts.Values.First();
            double k = Racking.StrikeChance(h.s, f);
            Assert.InRange(k, RACKING.strikeChance * 0.6 * 0.8 - 1e-12, RACKING.strikeChance * 1.5 * 1.3 * 1.4 * 1.25 + 1e-12);
            h.s.upgrades[UpgradeId.safetyTraining] = 1;
            Assert.Equal(k * RACKING.training, Racking.StrikeChance(h.s, f), 12);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The day, the guided shift and old saves
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "the day's stock control goes into its record and the day report says it")]
        public void DayRecord()
        {
            var h = Game();
            var ctx = h.Ctx();
            Assert.True(h.cmd.DebugRackStrike(RackGrade.amber).ok);
            int day = h.s.day;
            h.Run(DAY_SIM_SECONDS + 10, () => h.s.day > day);
            var rec = h.s.economy.days.Last();
            Assert.NotNull(rec.stock);
            Assert.Equal(1, rec.stock.damaged);
            string line = StockControlViews.DayLine(new List<StockDay> { rec.stock });
            Assert.Contains("Racking: 1 knock, 1 bay found damaged.", line);
            Assert.Null(StockControlViews.DayLine(new List<StockDay> { null }));
            var report = DayReports.DayReportOf(new List<GameState> { h.s }, rec.day);
            Assert.Equal(line, report.stock);
        }

        [Fact(DisplayName = "nothing of it runs while the guided first shift does")]
        public void NotInTheGuidedShift()
        {
            var h = Create(tutorial: true);
            Assert.True(h.s.tutorial.active);
            h.Run(20 * MIN);
            Assert.Null(h.s.stock);
            var t = h.s.trucks.Values.First();
            int before = t.cargo.Count(pid => h.s.pallets[pid].units != h.s.pallets[pid].recordedUnits);
            StockSystem.Advise(h.s, t);
            Assert.Equal(before, t.cargo.Count(pid => h.s.pallets[pid].units != h.s.pallets[pid].recordedUnits));
        }

        [Fact(DisplayName = "a save keeps the stock control and the racking, and a save from before has none and loads as it was")]
        public void Saves()
        {
            var h = Game();
            Assert.True(h.cmd.DebugRackStrike(RackGrade.amber).ok);
            var p = FreeRackPallet(h);
            p.countedAt = h.s.time;
            string save = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject()));
            Assert.Contains("\"stock\":", save);
            Assert.Contains("\"out\":true", save);
            Assert.Contains("\"countedAt\":", save);
            var back = SaveSystem.RestoreSave(save);
            var s2 = back.state;
            Assert.Equal(h.s.stock.racking[0].label, s2.stock.racking[0].label);
            Assert.True(s2.slots[h.s.stock.racking[0].slots[0]].isOut);
            // a fresh game saved before anything happened: none of it in the text
            var fresh = Create();
            string before = SaveSystem.Serialize(SaveSystem.MakeSaveFile(fresh.s, new JObject()));
            Assert.DoesNotContain("\"stock\"", before);
            Assert.DoesNotContain("\"out\"", before);
            Assert.DoesNotContain("countedAt", before);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The real books
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "taxable profit: the operating result before depreciation, less interest and the month's investment in full")]
        public void TaxableProfit()
        {
            var lines = new Dictionary<BizLine, double>
            {
                [BizLine.handling] = 10000,
                [BizLine.fixedFees] = 2000,
                [BizLine.credits] = 500,
                [BizLine.floorWages] = 4000,
                [BizLine.rent] = 1000,
                [BizLine.interest] = 100,
                [BizLine.capex] = 3000,
                [BizLine.tax] = 999,
            };
            Assert.Equal(12000 - 500 - 4000 - 1000 - 100 - 3000, BusinessSystem.TaxableProfit(lines));
            var b = new BusinessState { taxLosses = 1000 };
            Assert.Equal(JsMath.Round((3400 - 1000) * TAX.rate), BusinessSystem.TaxEstimate(b, 3400));
            Assert.Equal(0, BusinessSystem.TaxEstimate(b, -50));
        }

        [Fact(DisplayName = "corporation tax: each closed month assessed after the losses carried forward, and paid at the quarter")]
        public void Taxes()
        {
            var h = Real();
            var b = h.s.progress.business;
            var ctx = h.Ctx();
            // a career's books from the start: month 0 a loss, month 1 a profit; assessed as each closes
            b.taxMonth = -1;
            b.months.Clear();
            b.months.Add(new MonthBook { month = 0, days = 7, lines = new Dictionary<BizLine, double> { [BizLine.handling] = 5000, [BizLine.floorWages] = 7000 } });
            b.months.Add(new MonthBook { month = 1, days = 7, lines = new Dictionary<BizLine, double> { [BizLine.handling] = 20000, [BizLine.floorWages] = 6000 } });
            BusinessSystem.Taxes(ctx, League.FirstDay(1));
            Assert.Equal(0, b.taxMonth);
            Assert.Equal(2000, b.taxLosses);
            Assert.Equal(0, b.months[0].lines[BizLine.tax]);
            Assert.Null(b.taxDue);
            // find the next first day of a quarter's month after month 1
            int m = 2;
            while (Array.IndexOf(TAX.payMonths, Weather.MonthOf(League.FirstDay(m))) < 0) m++;
            double cash = h.s.economy.cash;
            if (m == 2)
            {
                BusinessSystem.Taxes(ctx, League.FirstDay(2));
                Assert.Equal(JsMath.Round((14000 - 2000) * TAX.rate), b.taxPaid);
            }
            else
            {
                BusinessSystem.Taxes(ctx, League.FirstDay(2));
                Assert.Equal(JsMath.Round((14000 - 2000) * TAX.rate), b.taxDue);
                Assert.Null(b.taxLosses);
                Assert.Equal(cash, h.s.economy.cash);
                BusinessSystem.Taxes(ctx, League.FirstDay(m));
                Assert.Equal(JsMath.Round((14000 - 2000) * TAX.rate), b.taxPaid);
            }
            Assert.Null(b.taxDue);
            Assert.Equal(cash - b.taxPaid.Value, h.s.economy.cash, 6);
            Assert.Contains(h.s.notifications, n => n.title == "Corporation tax paid");
            // the month's accounts show it below the operating profit
            var pnl = BusinessViews.Month(new List<GameState> { h.s }, b, 1, false);
            Assert.Contains(pnl.lines, l => l.label == "Corporation tax" && l.amount == -(14000 - 2000) * TAX.rate);
            Assert.Equal(pnl.profit - (14000 - 2000) * TAX.rate, pnl.afterTax.Value, 6);
        }

        [Fact(DisplayName = "books from before tax start with the month after the one that last closed")]
        public void TaxFromAnOldSave()
        {
            var h = Real();
            var b = h.s.progress.business;
            Assert.Null(b.taxMonth);
            BusinessSystem.Taxes(h.Ctx(), League.FirstDay(5) + 2);
            Assert.Equal(4, b.taxMonth);
            Assert.Null(b.taxDue);
        }

        [Fact(DisplayName = "the shrinkage allowance: a client's stock losses past it come off its invoice as the month ends")]
        public void Shrinkage()
        {
            var h = Real();
            var ctx = h.Ctx();
            var cs = StockSystem.ClientStockOf(h.s, "Northgate Retail");
            cs.received = 100000;
            cs.lost = 2400;
            var small = StockSystem.ClientStockOf(h.s, "Metro Builders");
            small.received = 100000;
            small.lost = 200;
            int month = League.MonthOf(h.s.day);
            // not yet the month's end
            BusinessSystem.SettleShrinkage(ctx, h.s.day, h.s.day + 1 > League.LastDay(month) ? h.s.day : h.s.day + 1);
            Assert.NotNull(h.s.stock.losses);
            BusinessSystem.SettleShrinkage(ctx, League.LastDay(month), League.LastDay(month) + 1);
            Assert.Null(h.s.stock.losses);
            var inv = BusinessSystem.Draft(h.s, "Northgate Retail");
            Assert.Equal(2400 - 100000 * ALLOWANCE.share, inv.claims, 6);
            Assert.Equal(0, BusinessSystem.Draft(h.s, "Metro Builders").claims);
            Assert.Equal(2400 - 100000 * ALLOWANCE.share, BusinessSystem.DayLines(h.s).Get(BizLine.shrinkage), 6);
            Assert.Equal(0, BusinessSystem.DayLines(h.s).Get(BizLine.detention));
        }

        [Fact(DisplayName = "on the real books an injured worker's claim costs the insurer's excess; on a classic career the claim itself")]
        public void InjuryExcess()
        {
            Assert.Equal(INSURANCE.excess, BusinessSystem.InjuryClaim(Real().s));
            Assert.Equal(SAFETY.claim, BusinessSystem.InjuryClaim(Game().s));
        }
    }
}
