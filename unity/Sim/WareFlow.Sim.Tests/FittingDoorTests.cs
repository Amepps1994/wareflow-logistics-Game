using WareFlow.Sim.Commands;
using WareFlow.Sim.Tests.Ported;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// A door being fitted with a conveyor, as the dock's panel and its orders menu offer it (they ask
    /// GameCommands.DockRefusal, which AssignDock refuses with): the truck of the order already staged there may still
    /// load at it, and every other truck is turned away.
    /// </summary>
    [Collection(SharedLayoutsAlone.Name)]
    public class FittingDoorTests
    {
        [Fact(DisplayName = "a door being fitted with a conveyor still takes the truck of the order staged at it, and turns every other truck away")]
        public void ADoorBeingFittedStillTakesTheTruckOfTheOrderStagedAtIt()
        {
            var h = Create();
            var s = h.s;
            s.economy.cash += 100000;
            // the classic opening stages an order at Dock 3, the door the sorting area's conveyor goes to first
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.sortingArea).ok);
            var d = s.docks["D3"];
            Assert.Equal(DockConveyor.fitting, d.conveyor);
            var staged = s.shipments.Values.Find(sh => sh.type == ShipmentType.outbound && sh.plannedDock == "D3" && !string.IsNullOrEmpty(sh.truckId));
            Assert.NotNull(staged);
            var truck = s.trucks[staged.truckId];
            // the door free (the dock lists offer a free door's waiting trucks), and this truck not sent anywhere yet
            Assert.True(string.IsNullOrEmpty(d.truckId), $"Dock 3 is free ({d.truckId})");
            Assert.True(string.IsNullOrEmpty(truck.assignedDock), $"{truck.id} has no door yet ({truck.assignedDock})");
            Assert.Null(GameCommands.DockRefusal(s, truck, d));
            // every other truck with no door that a plain door would take (Dock 1) is turned away from it
            int others = 0;
            foreach (var t in s.trucks.Values)
            {
                if (t.id == truck.id || !string.IsNullOrEmpty(t.assignedDock) || s.shipments[t.shipmentId]?.plannedDock == "D3" || GameCommands.DockRefusal(s, t, s.docks["D1"]) != null) continue;
                Assert.Equal("Dock 3 is being fitted with a conveyor.", GameCommands.DockRefusal(s, t, d));
                others++;
            }
            Assert.True(others > 0, "another truck to turn away");
            var r = h.cmd.AssignDock(truck.id, "D3");
            Assert.True(r.ok, r.message);
            Assert.Equal("D3", truck.assignedDock);
        }
    }
}
