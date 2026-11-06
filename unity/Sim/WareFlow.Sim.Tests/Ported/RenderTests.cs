using System.Collections.Generic;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/render.test.ts: of the renderer's pure parts, the staff list it draws from. The other seven tests are not
    /// ported: the footprints (render/footprints footprintOf), the route previews and alert pins (render/worldMarkers
    /// routePreview, alertPins) and the labels (render/worldLabels worldLabelSpecs, with three.js anchors) live in the Unity
    /// game assembly (Game/Footprints.cs, Game/WorldMarkers.cs, Game/WorldLabels), which the tests cannot reference.
    /// </summary>
    public class RenderTests
    {
        [Fact(DisplayName = "the cached staff list follows hiring and letting go")]
        public void TheCachedStaffListFollowsHiringAndLettingGo()
        {
            var h = Create();
            int n = StaffSystem.Members(h.s).Count;
            h.cmd.SetAutoCrew(false);
            h.cmd.SetStaffCount(ShiftId.night, FloorRole.clerk, 2);
            Assert.True(StaffSystem.Members(h.s).Count == n + 1, "one more clerk hired");
            h.cmd.SetStaffCount(ShiftId.night, FloorRole.clerk, 0);
            StaffSystem.SyncRoster(h.s);
            Assert.True(StaffSystem.Members(h.s).Count == n + 1, "clerks let go at home stay on the books for a day");
            foreach (var m in StaffSystem.Members(h.s)) if (m.dismissed) m.dismissedAt -= STAFF.rehireHours * 60 * SIM_SECONDS_PER_GAME_MINUTE;
            StaffSystem.SyncRoster(h.s);
            Assert.True(StaffSystem.Members(h.s).Count <= n, "and are struck off after it");
            var ids = StaffSystem.Members(h.s).Map(m => m.id);
            ids.SortOrdinal();
            var keys = h.s.staff.Keys;
            keys.SortOrdinal();
            Assert.Equal(keys, ids);
        }
    }
}
