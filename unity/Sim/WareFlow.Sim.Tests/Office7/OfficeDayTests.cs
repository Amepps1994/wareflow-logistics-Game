using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Office7
{
    /// <summary>
    /// Round 7, the office's day (Systems.OfficeDay): the people at the office's desks get up from them through the day,
    /// drawn only, from the sim clock; the simulation keeps them at their desks.
    /// </summary>
    public class OfficeDayTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A quiet classic game with the office rented to `level` and every desk filled, run until they are all at their desks.</summary>
        static Ported.SimHarness FullOffice(int level)
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = level;
            var want = level >= 3
                ? new[] { (OfficeRole.manager, 1), (OfficeRole.logistics, 2), (OfficeRole.accountant, 1), (OfficeRole.it, 1), (OfficeRole.sales, 2), (OfficeRole.hr, 1), (OfficeRole.safety, 1) }
                : level == 2
                    ? new[] { (OfficeRole.manager, 1), (OfficeRole.logistics, 1), (OfficeRole.accountant, 1), (OfficeRole.sales, 1) }
                    : new[] { (OfficeRole.logistics, 1), (OfficeRole.accountant, 1) };
            foreach (var (role, n) in want) Assert.True(h.cmd.SetOfficeCount(role, n).ok, role.ToString());
            Assert.True(h.Run(20 * MIN, () => OfficeEffects.OfficeStaff(s).All(m => m.status == StaffStatus.working)), "everyone at their desk");
            return h;
        }

        static List<StaffMember> Office(GameState s) => OfficeEffects.OfficeStaff(s).OrderBy(m => m.id, StringComparer.Ordinal).ToList();

        [Fact(DisplayName = "through a whole day everyone stays in the block, walks no faster than walking pace, and is back at their desk between errands")]
        public void AWholeDay()
        {
            var h = FullOffice(3);
            var s = h.s;
            Assert.Equal(9, Office(s).Count);
            int day = Format.DayOf(s.time);
            foreach (var m in Office(s))
            {
                var desk = OfficeDesks.OfficeDeskAt(((PostOffice)m.post).slot);
                OfficeMoment? prev = null;
                var seen = new HashSet<OfficeDoing>();
                double step = 1;
                for (double t = WarningSystem.TimeAt(day + 1, 6.2); t < WarningSystem.TimeAt(day + 1, 13.95); t += step)
                {
                    var o = OfficeDay.At(s, m, t);
                    Assert.True(OfficeDesks.InOfficeBlock(new Vec2(o.x, o.z)), $"{m.role} at {Format.ClockString(t)}: ({o.x:0.00}, {o.z:0.00}) in the block");
                    if (prev != null)
                    {
                        double moved = MathUtil.Hypot(o.x - prev.Value.x, o.z - prev.Value.z);
                        Assert.True(moved <= OfficeDay.WALK * step + 1e-6, $"{m.role} at {Format.ClockString(t)} moved {moved:0.000} m in a sim second");
                    }
                    if (o.doing == OfficeDoing.desk)
                    {
                        Assert.True(o.atDesk && o.seated);
                        Assert.Equal(desk.x, o.x);
                        Assert.Equal(desk.z, o.z);
                    }
                    seen.Add(o.doing);
                    prev = o;
                }
                Assert.True(seen.Count >= 4, $"{m.role}: {string.Join(", ", seen)}");
                Assert.Contains(OfficeDoing.lunch, seen);
                Assert.Contains(OfficeDoing.meeting, seen);
            }
        }

        [Fact(DisplayName = "the morning meeting: the manager at the whiteboard, the others round the table, the sim keeping everyone at their desks")]
        public void MorningMeeting()
        {
            var h = FullOffice(2);
            var s = h.s;
            // run on to 08:36 on day 1: the meeting is on
            h.Run(WarningSystem.TimeAt(1, 8.6) - s.time);
            foreach (var m in Office(s))
            {
                var o = OfficeDay.At(s, m, s.time);
                Assert.Equal(OfficeDoing.meeting, o.doing);
                Assert.False(o.walking);
                var room = OfficeDesks.OFFICE_ROOMS.meeting;
                Assert.True(o.x > room.x0 && o.x < room.x1 && o.z > room.z0 && o.z < room.z1, $"{m.role} in the meeting room");
                if (m.role == StaffRole.manager)
                {
                    Assert.False(o.seated);
                    Assert.StartsWith("Running the morning meeting", StaffSystem.StaffActivity(s, m));
                }
                else
                {
                    Assert.True(o.seated);
                    Assert.StartsWith("In the morning meeting", StaffSystem.StaffActivity(s, m));
                }
                // the simulation's own record: at their desk
                var desk = OfficeDesks.OfficeDeskAt(((PostOffice)m.post).slot);
                Assert.Equal(desk.x, m.x);
                Assert.Equal(desk.z, m.z);
            }
            // and no two in one chair
            var places = Office(s).Select(m => OfficeDay.At(s, m, s.time)).Select(o => (Math.Round(o.x, 3), Math.Round(o.z, 3))).ToList();
            Assert.Equal(places.Count, places.Distinct().Count());
        }

        [Fact(DisplayName = "a corner of the ground floor has no meeting room: no meeting, and lunch at the desk")]
        public void FirstLevel()
        {
            var h = FullOffice(1);
            var s = h.s;
            int day = Format.DayOf(s.time) + 1;
            foreach (var m in Office(s))
            {
                bool lunchAtDesk = false;
                for (double t = WarningSystem.TimeAt(day, 6.5); t < WarningSystem.TimeAt(day, 14); t += 6)
                {
                    var o = OfficeDay.At(s, m, t);
                    Assert.NotEqual(OfficeDoing.meeting, o.doing);
                    if (o.doing == OfficeDoing.lunch)
                    {
                        Assert.True(o.atDesk);
                        lunchAtDesk = true;
                    }
                }
                Assert.True(lunchAtDesk);
            }
        }

        [Fact(DisplayName = "the day is the same every time it is asked for, and away from the desk only while they are at work there")]
        public void Deterministic()
        {
            var h = FullOffice(3);
            var s = h.s;
            var m = Office(s)[0];
            int day = Format.DayOf(s.time) + 1;
            var a = new List<OfficeMoment>();
            for (double t = WarningSystem.TimeAt(day, 7); t < WarningSystem.TimeAt(day, 13); t += 30) a.Add(OfficeDay.At(s, m, t));
            int i = 0;
            for (double t = WarningSystem.TimeAt(day, 7); t < WarningSystem.TimeAt(day, 13); t += 30, i++)
            {
                var b = OfficeDay.At(s, m, t);
                Assert.Equal(a[i].x, b.x);
                Assert.Equal(a[i].z, b.z);
                Assert.Equal(a[i].doing, b.doing);
            }
            // on their way in, or home: their own position, not the plan's
            m.status = StaffStatus.walking;
            var w = OfficeDay.At(s, m, WarningSystem.TimeAt(day, 8.6));
            Assert.Equal(OfficeDoing.desk, w.doing);
        }
    }
}
