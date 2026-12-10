using System.Linq;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Audit10
{
    /// <summary>
    /// Audit 2.10, operations: the basic yard autopilot docked an outbound truck at the lowest numbered free door, wherever its
    /// order was staged, so 52-68 % of loads were driven loaded across the hall from another door's staging lane (2.9.0, ops
    /// lane). Only planning (operations software, logistics coordinators) used the staging door. Now the basic autopilot uses
    /// it too when that door is free and fits.
    /// </summary>
    public class StagedDoorTests
    {
        [Fact(DisplayName = "the basic yard autopilot docks an outbound truck at the free door its order is staged at")]
        public void TheBasicAutopilotDocksAtTheStagingDoor()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            var t = h.s.trucks["TRK-2489"]; // outbound, waiting in staging from the start
            var sh = h.s.shipments[t.shipmentId];
            Assert.False(h.Ctx().mods.planned, "no operations software or coordinators at the start");
            Assert.True(h.Run(120, () => !string.IsNullOrEmpty(sh.plannedDock) && h.s.docks.Values.Count(d => d.truckId == null && d.mode != DockMode.inbound) >= 2),
                $"order staged ({sh.plannedDock}) and two loading doors free");
            // the order staged at the highest numbered free loading door, not the one first come first served would give
            var free = h.s.docks.Values.Where(d => d.truckId == null && d.queue.Count == 0 && d.status != DockStatus.offline && d.mode != DockMode.inbound && d.conveyor == null)
                .OrderBy(d => d.number).ToList();
            var staged = free.Last();
            Assert.NotEqual(free.First().id, staged.id);
            sh.plannedDock = staged.id;
            h.cmd.SetAutopilot(true);
            Assert.True(h.Run(30, () => !string.IsNullOrEmpty(t.assignedDock)), $"docked ({t.status})");
            Assert.Equal(staged.id, t.assignedDock);
        }

        [Fact(DisplayName = "the basic yard autopilot still docks an outbound truck at another free door while its staging door is taken")]
        public void AnotherDoorWhileTheStagingDoorIsTaken()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            var t = h.s.trucks["TRK-2489"];
            var sh = h.s.shipments[t.shipmentId];
            Assert.True(h.Run(120, () => !string.IsNullOrEmpty(sh.plannedDock)), "order staged");
            var staged = h.s.docks[sh.plannedDock];
            staged.status = DockStatus.offline;
            h.cmd.SetAutopilot(true);
            Assert.True(h.Run(30, () => !string.IsNullOrEmpty(t.assignedDock)), $"docked ({t.status})");
            Assert.NotEqual(staged.id, t.assignedDock);
        }
    }
}
