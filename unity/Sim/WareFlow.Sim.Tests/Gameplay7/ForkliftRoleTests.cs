using System.Linq;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Gameplay7
{
    /// <summary>
    /// Forklift work roles (round 7, Config.FORKLIFT_ROLE, Systems/ForkliftRoles): dispatch gives a forklift on goods in only
    /// unloading, put-away, moves and counts, and one on goods out only picks and loads; a job given by hand is its own.
    /// </summary>
    public class ForkliftRoleTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        static Task Job(TaskType type, bool manual = false, string forkliftId = null) => new Task { id = "TK-x", type = type, manual = manual, forkliftId = forkliftId };

        [Fact(DisplayName = "goods in takes unloading, put-away, moves and counts; goods out picks and loads; any work all; a job by hand whatever the role")]
        public void Takes()
        {
            var f = new Forklift { id = "FL-1" };
            foreach (TaskType t in System.Enum.GetValues(typeof(TaskType))) Assert.True(ForkliftRoles.Takes(f, Job(t)));
            f.role = ForkliftRole.goodsIn;
            Assert.True(ForkliftRoles.Takes(f, Job(TaskType.unload)));
            Assert.True(ForkliftRoles.Takes(f, Job(TaskType.putaway)));
            Assert.True(ForkliftRoles.Takes(f, Job(TaskType.move)));
            Assert.True(ForkliftRoles.Takes(f, Job(TaskType.recount)));
            Assert.False(ForkliftRoles.Takes(f, Job(TaskType.pick)));
            Assert.False(ForkliftRoles.Takes(f, Job(TaskType.load)));
            Assert.True(ForkliftRoles.Takes(f, Job(TaskType.load, true, "FL-1")));
            Assert.False(ForkliftRoles.Takes(f, Job(TaskType.load, true, "FL-2")));
            f.role = ForkliftRole.goodsOut;
            Assert.True(ForkliftRoles.Takes(f, Job(TaskType.pick)));
            Assert.True(ForkliftRoles.Takes(f, Job(TaskType.load)));
            Assert.False(ForkliftRoles.Takes(f, Job(TaskType.unload)));
            Assert.False(ForkliftRoles.Takes(f, Job(TaskType.putaway)));
        }

        [Fact(DisplayName = "played: two hours of a busy classic site with a forklift on each side, and every job dispatched keeps to its forklift's side")]
        public void Played()
        {
            var h = Create();
            h.Run(5);
            var fl = h.s.forklifts.Values.ToList();
            Assert.True(fl.Count >= 2);
            Assert.True(h.cmd.SetForkliftRole(fl[0].id, ForkliftRole.goodsIn).ok);
            Assert.True(h.cmd.SetForkliftRole(fl[1].id, ForkliftRole.goodsOut).ok);
            int seenIn = 0, seenOut = 0;
            h.Run(120 * MIN, () =>
            {
                foreach (var f in h.s.forklifts.Values)
                {
                    var k = f.taskId != null ? h.s.tasks[f.taskId] : null;
                    if (k == null || k.manual) continue;
                    Assert.True(ForkliftRoles.Takes(f, k), $"{f.id} ({f.role}) on a {k.type}");
                    if (f.role == ForkliftRole.goodsIn) seenIn++;
                    if (f.role == ForkliftRole.goodsOut) seenOut++;
                }
                return false;
            });
            Assert.True(seenIn > 0);
            Assert.True(seenOut > 0);
        }

        [Fact(DisplayName = "a side no forklift's role takes, with jobs of it waiting, is named on the panel and in Needs attention")]
        public void Unserved()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            Assert.Empty(Gameplay7Views.Issues(h.s));
            foreach (var f in h.s.forklifts.Values) h.cmd.SetForkliftRole(f.id, ForkliftRole.goodsIn);
            var c = h.s.contracts.active.Values.First();
            ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), priority = Priority.standard, pallets = 2, etaMinutes = 30 });
            Assert.True(ForkliftRoles.Unserved(h.s, true) > 0);
            Assert.Equal(0, ForkliftRoles.Unserved(h.s, false));
            var v = Gameplay7Views.Role(h.s, h.s.forklifts.Values.First());
            Assert.Contains("goods-out", v.warning);
            Assert.Equal(h.s.forklifts.Count, v.counts[(int)ForkliftRole.goodsIn]);
            Assert.Contains(Gameplay7Views.Issues(h.s), b => b.id == "roles");
            Assert.Contains(Views.Bottlenecks(h.s), b => b.id == "roles");
            // one back on any work: served again
            h.cmd.SetForkliftRole(h.s.forklifts.Values.First().id, ForkliftRole.any);
            Assert.Equal(0, ForkliftRoles.Unserved(h.s, true));
            Assert.Null(h.s.forklifts.Values.First().role);
        }

        [Fact(DisplayName = "saved and loaded, a forklift keeps its role; a fleet on any work saves no role")]
        public void Saved()
        {
            var h = Create();
            // (staff members have a role of their own: the forklift's record is looked at)
            var f = h.s.forklifts.Values.First();
            Assert.DoesNotContain("\"role\":", Stringify(f));
            h.cmd.SetForkliftRole(f.id, ForkliftRole.goodsOut);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.Equal(ForkliftRole.goodsOut, back.state.forklifts[f.id].role);
            Assert.Contains("\"role\":\"goodsOut\"", Stringify(back.state.forklifts[f.id]));
        }
    }
}
