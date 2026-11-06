using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group4Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/slotting.test.ts: storage strategies, demand classes and re-slotting (systems/slottingSystem).</summary>
    public class SlottingTests
    {
        /// <summary>No trucks, orders or jobs; forklifts parked; stock stays in the racks.</summary>
        static void IdleWarehouse(SimHarness h)
        {
            var s = h.s;
            Quiet(s);
            foreach (var t in s.trucks.Values)
            {
                foreach (var pid in t.cargo) s.pallets.Remove(pid);
                s.trucks.Remove(t.id);
            }
            foreach (var task in s.tasks.Values) TaskSystem.CancelTask(s, task);
            foreach (var f in s.forklifts.Values)
            {
                if (!string.IsNullOrEmpty(f.carried)) s.pallets.Remove(f.carried);
                f.carried = null;
                f.taskId = null;
                f.steps = new List<ForkliftStep>();
                f.stepIndex = 0;
                f.locks = new List<string>();
                f.waitingFor = null;
                f.battery = 90;
            }
            s.locks = new OrderedMap<string>();
            s.lockQueue = new OrderedMap<List<string>>();
            s.shipments = new OrderedMap<Shipment>();
            s.stalls = s.stalls.Map(_ => (string)null);
            foreach (var d in s.docks.Values)
            {
                d.truckId = null;
                d.queue = new List<string>();
                d.status = DockStatus.available;
            }
            foreach (var kv in s.slots)
            {
                var st = kv.Value;
                st.reservedBy = null;
                if (!string.IsNullOrEmpty(st.palletId) && s.pallets[st.palletId] == null) st.palletId = null;
                if (!string.IsNullOrEmpty(st.palletId) && h.L().slots[kv.Key].kind == SlotKind.stage)
                {
                    s.pallets.Remove(st.palletId);
                    st.palletId = null;
                }
            }
            foreach (var p in s.pallets.Values)
            {
                p.shipmentId = null;
                p.taskId = null;
            }
        }

        /// <summary>Empty every rack slot.</summary>
        static void ClearRacks(SimHarness h)
        {
            foreach (var id in h.L().rackSlotIds)
            {
                var st = h.s.slots[id];
                if (!string.IsNullOrEmpty(st.palletId)) h.s.pallets.Remove(st.palletId);
                st.palletId = null;
                st.reservedBy = null;
            }
        }

        static Pallet Place(SimHarness h, string sku, string slotId)
        {
            var p = Factories.CreatePallet(h.s, sku, new PalletInSlot(slotId));
            h.s.slots[slotId].palletId = p.id;
            return p;
        }

        static DemandClass? Zone(Dictionary<string, DemandClass> zones, string id) => zones.TryGetValue(id, out var z) ? z : (DemandClass?)null;

        static OrderedMap<double> Demand(params (string sku, double n)[] xs)
        {
            var o = new OrderedMap<double>();
            foreach (var (sku, n) in xs) o[sku] = n;
            return o;
        }

        [Fact]
        public void DemandDecaysWithItsHalfLifeAndRanksProductsIntoABAndCByShareOfPicks()
        {
            var h = Create();
            IdleWarehouse(h);
            var s = h.s;
            s.slotting.seeded = true;
            s.slotting.demand = Demand(("BX-M", 50), ("WTR-24", 20), ("GLV-N", 15), ("PLC-40", 10), ("TPE-48", 5));
            s.slotting.lastDecayAt = s.time;
            var cls = SlottingSystem.DemandClasses(s);
            // shares before each product: 0, 50%, 70%, 85%, 95%
            Assert.Equal(DemandClass.A, cls["BX-M"]);
            Assert.Equal(DemandClass.B, cls["WTR-24"]);
            Assert.Equal(DemandClass.B, cls["GLV-N"]);
            Assert.Equal(DemandClass.C, cls["PLC-40"]);
            Assert.Equal(DemandClass.C, cls["TPE-48"]);
            h.Run(SLOTTING.halfLife);
            Assert.True(Math.Abs(s.slotting.demand["BX-M"] - 25) < 0.6, $"decayed to {Js.S(s.slotting.demand["BX-M"])}");
        }

        [Fact]
        public void AFreshGameSeedsDemandSoTheClassesMeanSomethingFromTheStart()
        {
            var h = Create();
            h.Run(1);
            Assert.True(h.s.slotting.seeded);
            var cls = new List<DemandClass>(SlottingSystem.DemandClasses(h.s).Values);
            Assert.True(cls.Contains(DemandClass.A) && cls.Contains(DemandClass.C));
        }

        [Fact]
        public void NearestKeepsTheOriginalPutAwayChoiceExactly()
        {
            var h = Create();
            var ctx = h.Ctx();
            foreach (var sku in new[] { "BX-M", "WTR-24", "GLV-N" })
                foreach (var (x, z) in new[] { (-30.0, -24.2), (-6.0, -24.2), (-36.0, -40.0) })
                    Assert.Equal(Helpers.FindStorageSlot(ctx, sku, x, z), SlottingSystem.ChooseStorageSlot(ctx, sku, x, z));
        }

        [Fact]
        public void ByDemandStoresAFastMoverInACheaperSlotThanASlowMover()
        {
            var h = Create();
            IdleWarehouse(h);
            ClearRacks(h);
            var s = h.s;
            s.slotting.strategy = SlottingStrategy.demand;
            s.slotting.seeded = true;
            s.slotting.demand = Demand(("BX-M", 40), ("WTR-24", 3));
            var table = SlotCost.SlotCosts(h.L());
            var ctx = h.Ctx();
            string a = SlottingSystem.ChooseStorageSlot(ctx, "BX-M", -22, -24.2);
            string c = SlottingSystem.ChooseStorageSlot(ctx, "WTR-24", -22, -24.2);
            Assert.True(a != null && c != null);
            Assert.True(table.cost[a] < table.cost[c], $"A at {a} ({Js.S(table.cost[a])}) vs C at {c} ({Js.S(table.cost[c])})");
            var zones = SlottingSystem.ClassZones(s, h.L());
            Assert.Equal(DemandClass.A, Zone(zones, a));
            Assert.True(Zone(zones, c) != DemandClass.A, "a slow mover stays out of prime space while it has a nearby alternative");
            Assert.True(h.L().slots[a].level == 0, "fast movers go low");
        }

        [Fact]
        public void GroupedPutsAPalletNextToOneOfTheSameProduct()
        {
            var h = Create();
            IdleWarehouse(h);
            ClearRacks(h);
            h.s.slotting.strategy = SlottingStrategy.grouped;
            var L = h.L();
            // a lone pallet of tape deep in rack 2
            string anchor = L.rackSlotIds.FindFirst(id => L.slots[id].group == 1 && L.slots[id].bay == 7 && L.slots[id].level == 0);
            Place(h, "TPE-48", anchor);
            string got = SlottingSystem.ChooseStorageSlot(h.Ctx(), "TPE-48", -38, -24.2);
            Assert.True(SlottingSystem.Neighbours(L, anchor).Contains(got), $"{got} is not next to {anchor}");
            // a product with no pallets yet falls back to the nearest slot
            Assert.Equal(Helpers.FindStorageSlot(h.Ctx(), "GLV-N", -38, -24.2), SlottingSystem.ChooseStorageSlot(h.Ctx(), "GLV-N", -38, -24.2));
        }

        /// <summary>An A-class pallet parked at the very back of the general racks, with prime space free.</summary>
        static (Pallet p, string back, List<string> order) MisplacedFastMover(SimHarness h)
        {
            IdleWarehouse(h);
            ClearRacks(h);
            var s = h.s;
            s.slotting.strategy = SlottingStrategy.demand;
            s.slotting.seeded = true;
            s.slotting.demand = Demand(("BX-M", 40), ("WTR-24", 2));
            s.slotting.lastMoveAt = -1e9;
            var order = SlotCost.SlotCosts(h.L()).order[SlotZone.general];
            string back = order[order.Count - 1];
            var p = Place(h, "BX-M", back);
            return (p, back, order);
        }

        [Fact]
        public void ReSlottingBringsAMisplacedFastMoverForwardOnePalletAtATimeWithoutChangingStockOnHand()
        {
            var h = Create();
            var (p, back, _) = MisplacedFastMover(h);
            var s = h.s;
            var L = h.L();
            double stock = Helpers.StockOnHand(s, L);
            int maxMoves = 0;
            bool stockChanged = false;
            bool done = h.Run(240, () =>
            {
                maxMoves = Math.Max(maxMoves, s.tasks.Values.Count(t => t.type == TaskType.move));
                if (Helpers.StockOnHand(s, L) != stock) stockChanged = true;
                return s.slotting.movesToday >= 1 && s.slotting.move == null;
            });
            Assert.True(done, "the pallet was re-slotted");
            Assert.True(maxMoves == 1, "never more than one re-slot at a time");
            Assert.True(!stockChanged, "stock on hand stayed the same throughout");
            Assert.Equal("slot", p.loc.kind);
            string to = ((PalletInSlot)p.loc).slotId;
            Assert.NotEqual(back, to);
            Assert.Equal(DemandClass.A, Zone(SlottingSystem.ClassZones(s, L), to));
            Assert.True(SlotCost.SlotCosts(L).cost[to] < SlotCost.SlotCosts(L).cost[back] - SLOTTING.reslotMinGain);
            Assert.Null(s.slotting.move);
            Assert.True(s.slotting.reslotTravelToday > 0);
        }

        [Fact]
        public void ReSlottingWaitsWhileThereIsRealWorkAndNeverTouchesPalletsOnAnOrder()
        {
            var h = Create();
            var (p, _, _) = MisplacedFastMover(h);
            var s = h.s;
            // a pallet promised to an order is left alone
            p.shipmentId = "SHP-TEST";
            Assert.Null(SlottingSystem.FindReslot(h.Ctx()));
            p.shipmentId = null;
            // nothing happens while a pick is waiting in the queue
            var other = Place(h, "WTR-24", SlotCost.SlotCosts(h.L()).order[SlotZone.general][5]);
            other.shipmentId = "SHP-TEST";
            var pick = new Task
            {
                id = "T-BUSY",
                type = TaskType.pick,
                status = TaskStatus.pending,
                priority = 10,
                palletId = other.id,
                shipmentId = "SHP-TEST",
                truckId = null,
                dockId = null,
                from = new EndpointSlot(((PalletInSlot)other.loc).slotId),
                to = new EndpointOutbound("SHP-TEST"),
                forkliftId = null,
                createdAt = s.time,
                startedAt = -1,
                destSlot = null,
                manual = false,
                blockedReason = "",
            };
            s.tasks[pick.id] = pick;
            other.taskId = pick.id;
            for (int i = 0; i < 30 * 30; i++)
            {
                h.sim.Tick();
                // the fake order has no shipment, so keep its pick waiting
                if (s.tasks[pick.id] != null) s.tasks[pick.id].status = TaskStatus.pending;
            }
            Assert.Null(s.slotting.move);
            Assert.Equal(0, s.slotting.movesToday);
        }

        [Fact]
        public void SwitchingAwayFromByDemandDropsAReSlotThatHasNotStarted()
        {
            var h = Create();
            MisplacedFastMover(h);
            var s = h.s;
            // re-slots are planned on ticks divisible by 15 and jobs handed out on ticks divisible by 6:
            // start so the plan lands on tick 15, then keep the forklifts back so it stays pending
            s.tick = 1;
            h.Run(3, () => s.slotting.move != null);
            Assert.True(s.slotting.move != null, "a re-slot was planned");
            foreach (var f in s.forklifts.Values) f.manual = true;
            Assert.Equal(TaskStatus.pending, s.tasks[s.slotting.move.taskId].status);
            string id = s.slotting.move.taskId;
            string to = s.slotting.move.to;
            Assert.True(s.slots[to].reservedBy == id, "its destination is held");
            h.cmd.SetSlotting(SlottingStrategy.nearest);
            h.Run(1);
            Assert.Null(s.slotting.move);
            Assert.Null(s.tasks[id]);
            Assert.Null(s.slots[to].reservedBy);
        }

        [Fact]
        public void TravelPerPalletMoveCountsCompletedMoves()
        {
            var h = Create();
            h.Run(600, () => h.s.metrics.travelMovesToday >= 3);
            var t = SlottingSystem.TravelPerMove(h.s);
            Assert.True(h.s.metrics.travelMovesToday >= 3);
            Assert.True(t.today != null && t.today > 5 && t.today < 200, $"travel {t.today}");
        }

        [Fact]
        public void ASaveKeepsTheStrategyAndDemandAnOldSaveGetsTheNearestStrategy()
        {
            var h = Create();
            h.cmd.SetSlotting(SlottingStrategy.grouped);
            h.s.slotting.demand["BX-M"] = 12.5;
            var back = SaveSystem.RestoreSave(SaveJson(h.s));
            Assert.Equal(SlottingStrategy.grouped, back.state.slotting.strategy);
            Assert.Equal(12.5, back.state.slotting.demand["BX-M"]);

            var old = SaveJson(h.s);
            var st = (Newtonsoft.Json.Linq.JObject)old["state"];
            st.Remove("slotting");
            ((Newtonsoft.Json.Linq.JObject)st["metrics"]).Remove("travelToday");
            var loaded = SaveSystem.RestoreSave(old);
            Assert.Equal(SlottingStrategy.nearest, loaded.state.slotting.strategy);
            Assert.Equal(0, loaded.state.metrics.travelToday);
            Assert.Equal(0, loaded.state.slotting.trips.Count);
        }
    }
}
