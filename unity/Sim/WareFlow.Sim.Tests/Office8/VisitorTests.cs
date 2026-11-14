using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Office8
{
    /// <summary>
    /// Round 8, visitors to the site office (Systems.OfficeVisitors): drawn only, planned from hashes and read from the
    /// sim clock: the courier each morning, a candidate while a post is recruited for, the auditor on an audit's day.
    /// </summary>
    public class VisitorTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        static Ported.SimHarness Office(int level)
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = level;
            var want = level >= 3
                ? new[] { (OfficeRole.manager, 1), (OfficeRole.logistics, 2), (OfficeRole.accountant, 1), (OfficeRole.it, 1), (OfficeRole.sales, 2), (OfficeRole.hr, 1), (OfficeRole.safety, 1) }
                : new[] { (OfficeRole.logistics, 1), (OfficeRole.accountant, 1) };
            foreach (var (role, n) in want) Assert.True(h.cmd.SetOfficeCount(role, n).ok, role.ToString());
            Assert.True(h.Run(20 * MIN, () => OfficeEffects.OfficeStaff(s).All(m => m.status == StaffStatus.working)), "everyone at their desk");
            return h;
        }

        /// <summary>Every visitor moment of a day, a sim second apart, by visitor.</summary>
        static Dictionary<string, List<(double t, VisitorMoment o)>> Day(GameState s, int day)
        {
            var o = new Dictionary<string, List<(double, VisitorMoment)>>();
            for (double t = WarningSystem.TimeAt(day, 5); t < WarningSystem.TimeAt(day, 23); t += 1)
                foreach (var m in OfficeVisitors.At(s, t))
                {
                    if (!o.TryGetValue(m.id, out var list)) o[m.id] = list = new List<(double, VisitorMoment)>();
                    list.Add((t, m));
                }
            return o;
        }

        static void Smooth(List<(double t, VisitorMoment o)> trip)
        {
            for (int i = 1; i < trip.Count; i++)
            {
                var a = trip[i - 1].o;
                var b = trip[i].o;
                double moved = MathUtil.Hypot(a.x - b.x, a.z - b.z);
                Assert.True(moved <= OfficeDay.WALK * (trip[i].t - trip[i - 1].t) + 1e-6, $"{b.id} moved {moved:0.000} m at {Format.ClockString(trip[i].t)}");
            }
        }

        [Fact(DisplayName = "no office, no visitors; with one, a courier walks in from the road to reception and back, the same every time")]
        public void Courier()
        {
            var h = Create();
            Quiet(h.s);
            int day = Format.DayOf(h.s.time) + 1;
            Assert.Empty(Day(h.s, day));
            h = Office(1);
            var s = h.s;
            var visits = Day(s, day);
            Assert.Single(visits);
            var trip = visits.Values.Single();
            Assert.All(trip, x => Assert.Equal(VisitorKind.courier, x.o.kind));
            Smooth(trip);
            // in from the road, at the counter in the morning, and gone again
            Assert.False(trip[0].o.inside);
            Assert.False(trip[trip.Count - 1].o.inside);
            var at = trip.Where(x => !x.o.walking).ToList();
            Assert.NotEmpty(at);
            Assert.All(at, x => Assert.True(OfficeDesks.InOfficeBlock(new Vec2(x.o.x, x.o.z)) && x.o.inside));
            Assert.All(at, x => Assert.StartsWith("Handing the post", x.o.doing));
            Assert.InRange(at[0].t, WarningSystem.TimeAt(day, 9), WarningSystem.TimeAt(day, 12.5));
            // planned again (a fresh cache), it is the same
            var again = Day(s, day);
            Assert.Equal(trip.Count, again.Values.Single().Count);
        }

        [Fact(DisplayName = "while a post is recruited for, a candidate waits at reception and is interviewed across the HR advisor's desk while the advisor is at it")]
        public void Candidate()
        {
            var h = Office(3);
            var s = h.s;
            int day = Format.DayOf(s.time) + 1;
            // no real books, or no vacancy: only the courier
            Assert.DoesNotContain(Day(s, day).Values, v => v[0].o.kind == VisitorKind.candidate);
            s.progress.business = new BusinessState();
            var vac = new Vacancy { shift = ShiftId.evening, role = StaffRole.checker, readyAt = WarningSystem.TimeAt(day, 20) };
            s.staffing.vacancies = new List<Vacancy> { vac };
            var trips = Day(s, day).Values.Where(v => v[0].o.kind == VisitorKind.candidate).ToList();
            Assert.Single(trips);
            var trip = trips[0];
            Smooth(trip);
            var hr = OfficeEffects.OfficeStaff(s).Single(m => m.role == StaffRole.hr);
            var talk = trip.Where(x => !x.o.walking && x.o.atTable).ToList();
            Assert.NotEmpty(talk);
            Assert.All(talk, x =>
            {
                Assert.Equal(OfficeVisitors.HrChair.x, x.o.x, 6);
                Assert.Equal(OfficeVisitors.HrChair.z, x.o.z, 6);
                Assert.Contains("interview", x.o.doing);
                Assert.True(OfficeDay.At(s, hr, x.t).atDesk, $"the HR advisor at their desk at {Format.ClockString(x.t)}");
            });
            Assert.Contains(trip, x => !x.o.walking && x.o.seated && !x.o.atTable && x.o.doing.StartsWith("Waiting at reception"));
            // inside the vacancy's life: over before the new hire starts
            Assert.True(trip[trip.Count - 1].t < vac.readyAt);
        }

        [Fact(DisplayName = "on an audit's day the auditor signs in, sits in on the morning meeting and works through the records in the meeting room")]
        public void Auditor()
        {
            var h = Office(3);
            var s = h.s;
            int day = Format.DayOf(s.time) + 1;
            var a = new Audit { id = "AU-1", site = s.siteId, scheme = "iso9001", at = WarningSystem.TimeAt(day, 8), until = WarningSystem.TimeAt(day, 16) };
            s.progress.accreditation = new AccreditationBook();
            s.progress.accreditation.audits.Add(a);
            var trip = Day(s, day).Values.Single(v => v[0].o.kind == VisitorKind.auditor);
            Smooth(trip);
            Assert.Contains(trip, x => x.o.doing == "Signing in at reception for the audit");
            Assert.Contains(trip, x => x.o.doing == "Sitting in on the morning meeting" && x.t >= WarningSystem.TimeAt(day, 8.45) && x.t <= WarningSystem.TimeAt(day, 8.75));
            var records = trip.Where(x => x.o.doing != null && x.o.doing.StartsWith("Auditing")).ToList();
            Assert.True(records.Count > 0);
            Assert.All(records, x => Assert.True(x.o.atTable && x.o.inside));
            Assert.True(trip[trip.Count - 1].t >= a.until - 10 * MIN);
            // the next day, no auditor
            Assert.DoesNotContain(Day(s, day + 1).Values, v => v[0].o.kind == VisitorKind.auditor);
        }
    }
}
