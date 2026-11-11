using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth3
{
    /// <summary>
    /// Courses (Config.Courses, CourseSystem): one person learns a second strength on top of their own trait; away from a
    /// training centre it costs their next shift, with one it is cheaper and costs nothing but the fee.
    /// </summary>
    public class CourseTests
    {
        static Ported.SimHarness Game()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            return h;
        }

        static StaffMember Operator(GameState s, StaffTraitId notTrait) =>
            s.staff.Values.First(m => m.role == StaffRole.@operator && !m.dismissed && m.trait != notTrait && m.agency != true);

        [Fact(DisplayName = "an operator's course: the fee is booked, the strength stacks on their own trait, and they spend their next shift at the college")]
        public void ACourseAwayFromTheCentre()
        {
            var h = Game();
            var m = Operator(h.s, StaffTraitId.ecoDriver);
            var own = StaffSystem.TraitOf(m);
            double cash = h.s.economy.cash;
            var r = h.cmd.SendOnCourse(m.id, StaffTraitId.ecoDriver);
            Assert.True(r.ok, r.message);
            Assert.Equal(StaffTraitId.ecoDriver, m.course);
            Assert.Equal(cash - 900, h.s.economy.cash, 6);
            Assert.Contains(h.s.economy.ledger, l => l.kind == LedgerKind.fee && l.label == $"Course: Eco driving for {m.name}");
            // the strength stacks on the trait they came with; the label stays their own
            Assert.Equal((own.drain ?? 1) * 0.75, StaffSystem.EffectsOf(m).drain.Value, 9);
            Assert.Equal(own.label, StaffSystem.TraitOf(m).label);
            // away for their next shift, back for the one after
            Assert.Equal(StaffOff.course, m.off);
            Assert.Equal(MoraleSystem.NextStart(h.s, m.shift) + 8 * 60 * SIM_SECONDS_PER_GAME_MINUTE, m.offUntil.Value, 6);
            Assert.Contains("college", r.message);
            // one each
            Assert.False(h.cmd.SendOnCourse(m.id, StaffTraitId.steadyHands).ok);
        }

        [Fact(DisplayName = "sent on a course during their shift, they work the rest of it and go to the college for the next")]
        public void ACourseStartsWithItsShift()
        {
            var h = Game();
            h.Run(20 * 60 * SIM_SECONDS_PER_GAME_MINUTE);
            var m = h.s.staff.Values.First(x => x.role == StaffRole.@operator && x.status == StaffStatus.working && x.agency != true && x.trait != StaffTraitId.ecoDriver);
            Assert.True(h.cmd.SendOnCourse(m.id, StaffTraitId.ecoDriver).ok);
            double next = MoraleSystem.NextStart(h.s, m.shift);
            Assert.Equal(next, m.offFrom.Value, 6);
            Assert.False(WarningSystem.Away(h.s, m));
            Assert.StartsWith("At the college", PolicyViews.Courses(h.s, m.id).away);
            h.Run(30 * SIM_SECONDS_PER_GAME_MINUTE);
            Assert.Equal(StaffStatus.working, m.status);
            h.Run(next - h.s.time + 30 * SIM_SECONDS_PER_GAME_MINUTE);
            Assert.True(WarningSystem.Away(h.s, m));
            Assert.Equal(StaffStatus.offsite, m.status);
        }

        [Fact(DisplayName = "with a training centre a course is a quarter cheaper and nobody misses a shift")]
        public void ACourseAtTheCentre()
        {
            var h = Game();
            h.s.upgrades[UpgradeId.trainingCentre] = 1;
            var m = Operator(h.s, StaffTraitId.steadyHands);
            double cash = h.s.economy.cash;
            Assert.True(h.cmd.SendOnCourse(m.id, StaffTraitId.steadyHands).ok);
            Assert.Equal(cash - 1100 * Courses.centreFactor, h.s.economy.cash, 6);
            Assert.Null(m.offUntil);
            Assert.Equal((StaffSystem.TraitOf(m).handling ?? 1) * 1.2, StaffSystem.EffectsOf(m).handling.Value, 9);
        }

        [Fact(DisplayName = "only the courses for their role, never the trait they have; agency temps and people away are refused")]
        public void WhoMayGo()
        {
            var h = Game();
            var checker = h.s.staff.Values.First(m => m.role == StaffRole.checker && !m.dismissed);
            var offered = CourseSystem.CoursesFor(checker);
            Assert.All(offered, c => Assert.Contains(StaffRole.checker, c.roles));
            Assert.DoesNotContain(offered, c => c.teaches == checker.trait);
            Assert.False(h.cmd.SendOnCourse(checker.id, StaffTraitId.ecoDriver).ok);
            checker.agency = true;
            Assert.Null(PolicyViews.Courses(h.s, checker.id));
            checker.agency = null;
            checker.offUntil = h.s.time + 1000;
            checker.off = StaffOff.sick;
            Assert.NotNull(CourseSystem.Block(h.s, checker, CourseSystem.Find(StaffTraitId.quickCounter)));
        }

        [Fact(DisplayName = "a course eases an Expert's strain a step")]
        public void ACourseEasesStrain()
        {
            var h = Game();
            var m = Operator(h.s, StaffTraitId.ecoDriver);
            m.xp = SKILL.xpFor[2];
            m.strain = 2;
            Assert.True(h.cmd.SendOnCourse(m.id, StaffTraitId.ecoDriver).ok);
            Assert.Equal(1, m.strain);
        }

        [Fact(DisplayName = "the person panel's Courses view: prices and refusals, the course taken, and it survives a save")]
        public void ViewAndSave()
        {
            var h = Game();
            var m = Operator(h.s, StaffTraitId.ecoDriver);
            var v = PolicyViews.Courses(h.s, m.id);
            Assert.Null(v.taken);
            Assert.Contains(v.options, o => o.teaches == StaffTraitId.ecoDriver && o.cost == 900 && o.block == null);
            Assert.Contains("college", v.note);
            Assert.True(h.cmd.SendOnCourse(m.id, StaffTraitId.ecoDriver).ok);
            v = PolicyViews.Courses(h.s, m.id);
            Assert.StartsWith("Eco driving:", v.taken);
            Assert.Empty(v.options);
            Assert.NotNull(v.away);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.Equal(StaffTraitId.ecoDriver, back.state.staff[m.id].course);
            Assert.Equal(StaffOff.course, back.state.staff[m.id].off);
        }

        [Fact(DisplayName = "the office: an organiser course makes an office worker's work go a fifth further")]
        public void OfficeCourse()
        {
            var h = Game();
            var m = h.s.staff.Values.First(x => x.role == StaffRole.@operator);
            double before = OfficeEffects.OfficeWeight(m);
            m.role = StaffRole.accountant;
            m.trait = StaffTraitId.briskWalker;
            double plain = OfficeEffects.OfficeWeight(m);
            m.course = StaffTraitId.organiser;
            Assert.Equal(plain * 1.2, OfficeEffects.OfficeWeight(m), 9);
            Assert.True(before > 0);
        }
    }
}
