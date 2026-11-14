using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Office8
{
    /// <summary>
    /// Round 8, the Staff tab's Absence and wellbeing board (UiModel.Office8Views.Board) and the rest day given to a
    /// strained Expert before their notice (BriefingSystem.GiveRestDay).
    /// </summary>
    public class AbsenceBoardTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        [Fact(DisplayName = "the board lists who is away, booked off and wearing down, and says so when nobody is")]
        public void Board()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var b = UiModel.Office8Views.Board(s);
            Assert.Empty(b.away);
            Assert.Empty(b.strained);
            Assert.Equal("everyone in and holding up", b.summary);
            var crew = StaffSystem.Members(s).Where(m => StaffRoles.IsFloor(m.role) && !m.dismissed).OrderBy(m => m.id, System.StringComparer.Ordinal).ToList();
            var sick = crew[0];
            sick.off = StaffOff.sick;
            sick.offUntil = s.time + 8 * 60 * MIN;
            var booked = crew[1];
            booked.off = StaffOff.rest;
            booked.offFrom = s.time + 10 * 60 * MIN;
            booked.offUntil = s.time + 18 * 60 * MIN;
            var expert = crew[2];
            expert.xp = Staff.SKILL.xpFor[2];
            expert.strain = 2;
            b = UiModel.Office8Views.Board(s);
            Assert.Equal(sick.id, Assert.Single(b.away).id);
            Assert.StartsWith("Off sick, back ", b.away[0].what);
            Assert.Equal(booked.id, Assert.Single(b.booked).id);
            Assert.StartsWith("Rest day booked", b.booked[0].what);
            var row = Assert.Single(b.strained);
            Assert.Equal(expert.id, row.id);
            Assert.Equal(2, row.strain);
            Assert.True(row.canRest, row.restHint);
            Assert.Equal("1 away · 1 booked off · 1 Expert strained", b.summary);
        }

        [Fact(DisplayName = "a rest day before the notice: the next shift off, staggered, and two steps of strain eased; not for someone holding up")]
        public void RestDay()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var m = StaffSystem.Members(s).First(x => StaffRoles.IsFloor(x.role) && x.shift == ShiftId.evening && !x.dismissed);
            m.xp = Staff.SKILL.xpFor[2];
            var r = h.cmd.GiveRestDay(m.id);
            Assert.False(r.ok);
            Assert.Contains("holding up well", r.message);
            m.strain = 2;
            r = h.cmd.GiveRestDay(m.id);
            Assert.True(r.ok, r.message);
            Assert.Null(m.strain);
            Assert.Equal(StaffOff.rest, m.off);
            Assert.Equal(MoraleSystem.NextStart(s, ShiftId.evening), m.offFrom);
            Assert.Equal(m.offFrom + 8 * 60 * MIN, m.offUntil);
            // booked already: not again
            m.strain = 3;
            r = h.cmd.GiveRestDay(m.id);
            Assert.False(r.ok);
            Assert.Contains("booked already", r.message);
            // a rookie, or the office, is not on the board's list
            var rookie = StaffSystem.Members(s).First(x => StaffRoles.IsFloor(x.role) && x != m && !x.dismissed);
            rookie.xp = 0;
            rookie.strain = 2;
            Assert.False(h.cmd.GiveRestDay(rookie.id).ok);
            // strain 3 left at the next look eases to 1 with a rest day
            var other = StaffSystem.Members(s).First(x => StaffRoles.IsFloor(x.role) && x != m && x != rookie && !x.dismissed);
            other.xp = Staff.SKILL.xpFor[2];
            other.strain = 3;
            Assert.True(h.cmd.GiveRestDay(other.id).ok);
            Assert.Equal(1, other.strain);
        }
    }
}
