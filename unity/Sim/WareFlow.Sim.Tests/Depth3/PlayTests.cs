using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth3
{
    /// <summary>
    /// The round's choices taken together in a game that plays on: the books stay whole (Invariants), the game goes on, and
    /// a save made with all of them loads back to the same state.
    /// </summary>
    public class PlayTests
    {
        [Fact(DisplayName = "a day and a half with every new choice taken: no broken invariant, no game over, and the save loads back as it was")]
        public void EveryChoiceTogether()
        {
            var h = Create();
            h.Run(60);
            Assert.True(h.cmd.SetPay(PayLevel.above).ok);
            foreach (var shift in Staff.SHIFT_IDS) Assert.True(h.cmd.SetBonus(shift, true).ok);
            Assert.True(h.cmd.SetTariff(EnergyTariff.timeOfUse).ok);
            Assert.True(h.cmd.SetChargeRule(ChargeRule.avoidPeak).ok);
            Assert.True(h.cmd.HireForklift().ok);
            Assert.True(h.cmd.SetKeyAccount(h.s.contracts.active.Values.First().id, true).ok);
            var op = h.s.staff.Values.First(m => m.role == StaffRole.@operator && !m.dismissed && m.agency != true);
            var course = CourseSystem.CoursesFor(op).First();
            Assert.True(h.cmd.SendOnCourse(op.id, course.teaches).ok);
            for (int i = 0; i < 12; i++)
            {
                h.Run(DAY_SIM_SECONDS / 8);
                AutoResolve(h);
                Assert.Empty(Invariants.CheckInvariants(h.s));
            }
            Assert.False(h.s.gameOver);
            Assert.True(PolicySystem.BonusToday(h.s) > 0 || h.s.policy.bonusToday > 0);
            Assert.True(h.s.forklifts.Values.Single(f => f.hiredAt != null).hirePaidTo > h.s.time);
            // (the first load drops references to things no longer on site, as loading does: the player's save check
            // compares a save read back and saved again, and so does this)
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            var again = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(back.state, null)));
            Assert.Equal(Fingerprint(back.state), Fingerprint(again.state));
            Assert.Equal(PayLevel.above, again.state.policy.pay);
            Assert.Equal(3, again.state.policy.bonus.Count);
            Assert.Equal(EnergyTariff.timeOfUse, again.state.policy.tariff);
            Assert.Equal(ChargeRule.avoidPeak, again.state.policy.charging);
            Assert.Single(again.state.forklifts.Values, f => f.hiredAt != null);
            Assert.Single(again.state.contracts.active.Values, c => c.key == true);
            Assert.Equal(course.teaches, again.state.staff[op.id].course);
        }
    }
}
