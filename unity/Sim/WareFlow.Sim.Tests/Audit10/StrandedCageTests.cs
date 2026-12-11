using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using WareFlow.Sim.Tests.Ported;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.Invariants;

namespace WareFlow.Sim.Tests.Audit10
{
    /// <summary>
    /// The parcel hub's full-rows hold (found in 2.9.0 and, once the special-room stall was gone, the commonest game over
    /// left: On a shoestring, Cold start). A scanned cage an open order was short of went on that order's books at the
    /// chute even with every holding row position taken. The pick is made from the row, so the cage could not reach the
    /// truck, yet the order was short of nothing: the truck at its door neither left part-loaded at its time nor gave the door
    /// up to a truck whose load was staged, and the rows, emptied only by those loads, stayed full. With every door held so,
    /// the yard and the gate filled. Now a cage goes on an order's books only while a row position can take it.
    /// </summary>
    public class StrandedCageTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const string SKU = "PCL-M";

        [Fact(DisplayName = "with the holding rows full an order's truck is not held at its door by cages stuck at the chutes: they stay off its books and it leaves part-loaded at its time")]
        public void FullRowsDoNotHoldTheDoor()
        {
            // the hub of a new career, with nothing booked but what the test books
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            foreach (var t in s.trucks.Values.Where(t => !t.spawned)) t.spawnAt = s.time + 1e6;
            s.settings.autopilot = true;
            var L = h.L();
            Assert.True(L.hub);
            Assert.Contains(SKU, s.activeSkus);
            string filler = s.activeSkus.First(k => k != SKU && Products.Product(k).storage == StorageType.general);

            // none of the product in the rows, every general row position full of something else
            foreach (var p in s.pallets.Values.Where(p => p.sku == SKU).ToList())
            {
                if (p.loc is PalletInSlot ps && s.slots[ps.slotId]?.palletId == p.id) s.slots[ps.slotId].palletId = null;
                s.pallets.Remove(p.id);
            }
            foreach (var id in L.rackSlotIds.Where(id => Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], SKU)).ToList())
                s.slots[id].palletId = Factories.CreatePallet(s, filler, new PalletInSlot(id)).id;
            Assert.False(L.rackSlotIds.Any(id => Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], SKU)), "the rows are full");

            // an order for two, short of both
            var contract = s.contracts.active.Values.First(c => c.client == "Larkspur Post");
            string oid = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(contract), sku = SKU, pallets = 2, etaMinutes = 30 });
            var order = s.shipments[oid];
            string truck = order.truckId;
            Assert.Equal(2, order.@short);

            // two scanned cages of it at the chutes, with nowhere to be pushed
            var cages = new List<string>();
            foreach (var id in L.sortSlotIds.Where(id => Helpers.SlotFree(s, id)).Take(2))
            {
                var p = Factories.CreatePallet(s, SKU, new PalletInSlot(id));
                p.sorted = true;
                s.slots[id].palletId = p.id;
                cages.Add(p.id);
            }

            // with nowhere to go they stay off the order's books (it is short of them, as it really is), so its truck leaves
            // at its time instead of holding the door for good
            double leaveBy = Helpers.LeaveBy(order);
            bool Gone() => s.trucks[truck] == null || s.trucks[truck].status == TruckStatus.leaving || s.trucks[truck].status == TruckStatus.inTransit || s.trucks[truck].status == TruckStatus.completed;
            Assert.True(h.Run(leaveBy - s.time + 60 * MIN, Gone), $"the truck left part-loaded at its time ({s.trucks[truck]?.status} {s.trucks[truck]?.note}, short {order.@short})");
            Assert.Equal(0, order.loaded);
            bool AtChute(string pid) => s.pallets[pid]?.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.sort;
            Assert.All(cages, pid => Assert.True(AtChute(pid) && s.pallets[pid].shipmentId == null, $"{pid} still at the chutes, off any order's books"));

            // and once row positions are free the cages leave the bank for them (and on, should an order want them)
            foreach (var spot in L.rackSlotIds.Where(id => s.slots[id].palletId is string pid && s.pallets[pid]?.sku == filler).Take(2).ToList())
            {
                s.pallets.Remove(s.slots[spot].palletId);
                s.slots[spot].palletId = null;
            }
            Assert.True(h.Run(30 * MIN, () => !cages.Any(AtChute)), "the cages pushed from the bank to the free row positions");
            Assert.Empty(CheckInvariants(s));
        }
    }
}
