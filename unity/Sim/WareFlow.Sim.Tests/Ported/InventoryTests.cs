using System.Collections.Generic;
using System.Text.RegularExpressions;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Group1Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/inventory.test.ts: stock on hand, the inventory view, unloading with storage full, low-stock alerts.</summary>
    public class InventoryTests
    {
        [Fact(DisplayName = "stock rises only when a pallet lands in a rack")]
        public void StockRisesOnlyWhenAPalletLandsInARack()
        {
            var h = Create(tutorial: true);
            h.Run(60, () => h.s.trucks["TRK-2481"]?.checkedIn == true);
            h.cmd.AssignDock("TRK-2481", "D2");
            string shipId = h.s.trucks["TRK-2481"].shipmentId;
            var ids = new List<string>(h.s.shipments[shipId].palletIds);
            double stock = Helpers.StockOnHand(h.s, h.L());
            int rises = 0;
            int rogue = 0;
            Dictionary<string, string> Where()
            {
                var m = new Dictionary<string, string>();
                foreach (var id in ids) m[id] = h.s.pallets[id]?.loc.kind ?? "gone";
                return m;
            }
            var prev = Where();
            bool AllStored() => ids.All(id =>
            {
                var p = h.s.pallets[id];
                return p?.loc is PalletInSlot ps && h.L().slots[ps.slotId]?.kind == SlotKind.rack;
            });
            for (int i = 0; i < 30 * 400 && !AllStored(); i++)
            {
                h.sim.Tick();
                double now = Helpers.StockOnHand(h.s, h.L());
                var cur = Where();
                if (now > stock)
                {
                    rises++;
                    // some pallet of this delivery must have gone from the forks into a slot this very tick
                    bool landed = ids.Any(id => prev[id] == "forklift" && cur[id] == "slot");
                    if (!landed) rogue++;
                }
                stock = now;
                prev = cur;
            }
            Eq(h.s.shipments[shipId].status, ShipmentStatus.delivered);
            Eq(rises, 8, "one rise per pallet");
            Eq(rogue, 0);
        }

        [Fact(DisplayName = "inventory view separates stored, incoming and staged units")]
        public void InventoryViewSeparatesStoredIncomingAndStagedUnits()
        {
            var h = Create();
            var inv = Helpers.ComputeInventory(h.s, h.L());
            // TRK-2481 carries 5 pallets of BX-M and 3 of HLM-Y
            Ok(inv["BX-M"].incoming >= 5 * 60, $"incoming BX-M {Js.S(inv["BX-M"].incoming)}");
            Ok(inv["HLM-Y"].incoming > 0);
            // TRK-2489's order is staged at Dock 3: GLV-N and BX-M
            Ok(inv["GLV-N"].staged > 0);
            Num(inv["BX-M"].quantity, 334);
        }

        [Fact(DisplayName = "when racks and staging are full, unloading stops with a reason")]
        public void WhenRacksAndStagingAreFullUnloadingStopsWithAReason()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            // wait until the opening load at Dock 1 has gone, then fill racks and staging lanes
            h.Run(180, () => h.s.trucks["TRK-2481"]?.checkedIn == true && h.s.trucks["TRK-2206"] == null);
            FillRacks(h);
            var L = h.L();
            foreach (var d in L.docks)
            {
                foreach (var sid in d.stageSlots)
                {
                    var st = h.s.slots[sid];
                    if (string.IsNullOrEmpty(st.palletId) && string.IsNullOrEmpty(st.reservedBy)) st.reservedBy = "blocked-for-test";
                }
            }
            h.cmd.AssignDock("TRK-2481", "D2");
            h.Run(150, () => h.s.trucks["TRK-2481"]?.status == TruckStatus.unloading || h.s.trucks["TRK-2481"]?.status == TruckStatus.waiting);
            h.Run(10);
            var unloads = h.s.tasks.Values.Filter(k => k.type == TaskType.unload && k.truckId == "TRK-2481");
            Ok(unloads.Count > 0);
            Ok(unloads.All(k => k.status == TaskStatus.pending), "nothing could start");
            Ok(unloads.Any(k => Regex.IsMatch(k.blockedReason ?? "", "Storage full")), string.Join("; ", unloads.Map(k => k.blockedReason)));
            Eq(h.s.trucks["TRK-2481"].cargo.Count, 8);
        }

        [Fact(DisplayName = "a low-stock warning is raised once per product until it recovers")]
        public void ALowStockWarningIsRaisedOncePerProductUntilItRecovers()
        {
            var h = Create();
            Quiet(h.s);
            var L = h.L();
            // remove all but one pallet of plastic containers
            var plc = h.s.pallets.Values.Filter(p => p.sku == "PLC-40" && p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack);
            foreach (var p in plc.GetRange(1, plc.Count - 1))
            {
                if (p.loc is PalletInSlot ps) h.s.slots[ps.slotId].palletId = null;
                h.s.pallets.Remove(p.id);
            }
            int Count() => h.s.notifications.Count(n => n.title == "Low stock: Plastic Container");
            h.Run(5);
            Eq(Count(), 1);
            h.Run(30);
            Eq(Count(), 1, "not repeated");
            Ok(h.s.lowStockAlerted.Contains("PLC-40"));
        }
    }
}
