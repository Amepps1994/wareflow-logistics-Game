using System;
using System.Linq;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Fixes6
{
    /// <summary>
    /// A forklift's driver going home with nobody to take over (the end of a shift short of operators, or let go during it):
    /// they park it in a bay first. Before 2.6.1 a driver whose forklift had only just finished its job got off where it
    /// stood, on the cross aisle, and nobody aboard it could move it for the rest of the shift: a forklift queueing for a
    /// door lane behind it turned back and forth for hours on a flat battery and the yard stopped.
    /// </summary>
    public class StaffHandoverTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        [Fact(DisplayName = "a driver who leaves with nobody to take over parks the forklift in a bay first, not on the cross aisle")]
        public void ParksBeforeGoingHome()
        {
            var h = Create();
            Quiet(h.s);
            var L = Site.GetLayout(h.s);
            bool Free(Forklift x) => StaffSystem.CanWork(h.s, x) && x.taskId == null && string.IsNullOrEmpty(x.chargerId) && x.brokenUntil <= h.s.time;
            // the opening's first jobs done: a crewed forklift with nothing to do
            for (int k = 0; k < 240 && !h.s.forklifts.Values.Any(Free); k++) h.Run(MIN);
            // the roster cut to one operator a shift (Staff tab, crews by hand): the shift on lets one go now
            Assert.True(h.cmd.SetAutoCrew(false).ok);
            var shift = WareFlow.Sim.Config.Staff.ShiftAt(h.s.time);
            Assert.True(h.cmd.SetStaffCount(shift, FloorRole.@operator, 1).ok);
            var driver = h.s.staff.Values.First(m => m.dismissed && m.role == StaffRole.@operator && m.post is PostForklift);
            var f = h.s.forklifts[((PostForklift)driver.post).id];
            // they finish the job in hand, then go home with nobody to take over
            for (int k = 0; k < 240 && (driver.status == StaffStatus.working || driver.status == StaffStatus.handover); k++) h.Run(5 * 30 * TICK);
            Assert.NotEqual(StaffStatus.working, driver.status);
            Assert.NotEqual(StaffStatus.handover, driver.status);
            // the forklift stands parked in a bay, off the aisles, with nobody aboard
            Assert.False(StaffSystem.Crewed(h.s, f));
            Assert.False(string.IsNullOrEmpty(f.parkedAt));
            Assert.Contains(L.parkSpots, p => Math.Abs(p.x - f.x) < 1.2 && Math.Abs(p.z - f.z) < 2.2);
        }
    }
}
