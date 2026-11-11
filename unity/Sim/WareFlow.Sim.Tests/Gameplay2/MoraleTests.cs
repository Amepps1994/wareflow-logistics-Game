using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Morale;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Gameplay2
{
    /// <summary>
    /// Experts who may leave (the proposal's gameplay item 12, the gentle way the depth report recommended): only Experts
    /// on the floor, only at a site that looks after its crews badly, a day's notice, and a rest day or a raise keeps them.
    /// </summary>
    public class MoraleTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        /// <summary>A quiet classic game on day `day` at 09:00 (the clock moved on with nothing else touched), its day crew Experts.</summary>
        static (Ported.SimHarness h, List<StaffMember> experts) Experts(int day = MORALE.firstDay)
        {
            var h = Create();
            Quiet(h.s);
            // through the first night to the next morning's day crew at work, then the clock is put forward a few days
            h.Run(WarningSystem.TimeAt(2, 9) - h.s.time);
            double skip = WarningSystem.TimeAt(day, 9) - h.s.time;
            h.s.time += skip;
            foreach (var t in h.s.trucks.Values)
            {
                t.spawnAt += skip;
                t.eta += skip;
            }
            // a few ticks for the new day's books (today's counts, the car park's road count) to roll over
            h.Run(1);
            StaffSystem.WelfareChanged(h.s);
            var experts = h.s.staff.Values.Where(m => m.shift == ShiftId.day && StaffRoles.IsFloor(m.role) && !m.dismissed).ToList();
            foreach (var m in experts) m.xp = SKILL.xpFor[2];
            return (h, experts);
        }

        /// <summary>Welfare pushed down: so many people parked on the road today.</summary>
        static void RoadParking(GameState s, int people)
        {
            s.carPark.overflowToday = people;
            StaffSystem.WelfareChanged(s);
        }

        static GameEvent OpenCard(Ported.SimHarness h) => h.s.events.FirstOrDefault(e => !e.resolved);

        [Fact(DisplayName = "a well-run site strains nobody: no notice ever comes, and nothing new is kept")]
        public void AWellRunSiteStrainsNobody()
        {
            var (h, experts) = Experts();
            Assert.Equal(WELFARE_NEUTRAL, StaffSystem.SiteWelfare(h.s).score);
            h.Run(2 * DAY_SIM_SECONDS / 3);
            Assert.All(experts, m => Assert.Null(m.strain));
            Assert.DoesNotContain(h.s.events, e => e.kind == EventKind.staffNotice);
        }

        const double WELFARE_NEUTRAL = 60;

        [Fact(DisplayName = "road parking strains the Experts at work four hours into their shift; Skilled and Rookie staff are not counted")]
        public void PoorWelfareStrains()
        {
            var (h, experts) = Experts();
            var rookie = experts[0];
            rookie.xp = 0;
            RoadParking(h.s, 4);
            Assert.True(StaffSystem.SiteWelfare(h.s).score < MORALE.poor);
            h.Run(WarningSystem.TimeAt(MORALE.firstDay, 10) - h.s.time + 1);
            Assert.Null(rookie.strain);
            Assert.All(experts.Skip(1).Where(m => m.status != StaffStatus.offsite), m => Assert.Equal(1, m.strain));
        }

        [Fact(DisplayName = "at three steps an Expert hands in their notice: they leave at the end of their next shift, and a rookie takes their place")]
        public void NoticeThenLeaving()
        {
            var (h, experts) = Experts();
            var m = experts.First(x => x.status != StaffStatus.offsite);
            m.strain = MORALE.notice;
            h.Run(5);
            var card = OpenCard(h);
            Assert.NotNull(card);
            Assert.Equal(EventKind.staffNotice, card.kind);
            Assert.Equal(m.id, card.data.staffId);
            Assert.Equal("later", card.defaultOption);
            Assert.Equal(MoraleSystem.NextStart(h.s, m.shift) + 8 * HOUR, m.noticeUntil.Value, 6);
            Assert.Contains("tomorrow 14:00", card.message);
            Assert.True(h.cmd.ResolveEvent(card.id, "later").ok);
            int crew = h.s.staff.Values.Count(x => x.shift == m.shift && x.role == m.role && !x.dismissed);
            // still at work today and tomorrow; gone once home after tomorrow's shift
            h.Run(m.noticeUntil.Value - h.s.time - 60);
            Assert.NotNull(h.s.staff[m.id]);
            h.Run(2 * HOUR);
            Assert.Null(h.s.staff[m.id]);
            Assert.Contains(h.s.notifications, n => n.title == $"{m.name} has left");
            var after = h.s.staff.Values.Where(x => x.shift == m.shift && x.role == m.role && !x.dismissed).ToList();
            Assert.Equal(crew, after.Count);
            Assert.Contains(after, x => x.xp < SKILL.xpFor[1]);
        }

        [Fact(DisplayName = "a rest day keeps them: their next shift off (the crew a person short), notice withdrawn, a step of strain left")]
        public void ARestDayKeepsThem()
        {
            var (h, experts) = Experts();
            var m = experts.First(x => x.status != StaffStatus.offsite);
            m.strain = MORALE.notice;
            h.Run(5);
            var card = OpenCard(h);
            Assert.True(h.cmd.ResolveEvent(card.id, "rest").ok);
            Assert.Null(m.noticeUntil);
            Assert.Equal(MORALE.afterRest, m.strain);
            Assert.Equal(StaffOff.rest, m.off);
            double next = MoraleSystem.NextStart(h.s, m.shift);
            Assert.Equal(next + 8 * HOUR, m.offUntil.Value, 6);
            // tomorrow's day shift goes without them
            h.Run(next - h.s.time + 30 * MIN);
            Assert.Equal(StaffStatus.offsite, m.status);
            Assert.StartsWith("On a rest day", StaffSystem.StaffActivity(h.s, m));
            Assert.Contains(StaffViews.View(h.s).issues, i => i.key == $"rest:{m.id}");
            // and the day after they are back
            h.Run(DAY_SIM_SECONDS);
            Assert.NotEqual(StaffStatus.offsite, m.status);
            Assert.NotNull(h.s.staff[m.id]);
        }

        [Fact(DisplayName = "a rest day given during their shift: they work the rest of it, and take the next one off")]
        public void ARestDayStartsWithItsShift()
        {
            var (h, experts) = Experts();
            var m = experts.First(x => x.status != StaffStatus.offsite && x.role == StaffRole.@operator);
            m.strain = MORALE.notice;
            h.Run(5);
            var card = OpenCard(h);
            Assert.True(h.cmd.ResolveEvent(card.id, "rest").ok);
            double next = MoraleSystem.NextStart(h.s, m.shift);
            Assert.Equal(next, m.offFrom.Value, 6);
            Assert.False(WarningSystem.Away(h.s, m));
            Assert.StartsWith("A rest day booked", MoraleViews.Of(h.s, m.id).restText);
            // still at work an hour later, on the shift they were on
            h.Run(HOUR);
            Assert.NotEqual(StaffStatus.offsite, m.status);
            Assert.NotEqual(StaffStatus.leaving, m.status);
            // and off on the next one
            h.Run(next - h.s.time + 30 * MIN);
            Assert.True(WarningSystem.Away(h.s, m));
            Assert.Equal(StaffStatus.offsite, m.status);
        }

        [Fact(DisplayName = "rest days given one after another to a crew's operators are staggered, never all on the same shift")]
        public void RestDaysAreStaggered()
        {
            var (h, experts) = Experts();
            var ops = experts.Where(x => x.role == StaffRole.@operator && x.agency != true).ToList();
            Assert.True(ops.Count >= 2);
            var ctx = h.Ctx();
            double next = MoraleSystem.NextStart(h.s, ops[0].shift);
            for (int i = 0; i < ops.Count; i++)
            {
                ops[i].noticeUntil = MoraleSystem.LeaveAt(h.s, ops[i]);
                MoraleSystem.Keep(ctx, ops[i], false);
                // each on a shift of its own: the next, the one after, ...
                Assert.Equal(next + i * DAY_SIM_SECONDS, ops[i].offFrom.Value, 6);
                Assert.Equal(next + i * DAY_SIM_SECONDS + 8 * HOUR, ops[i].offUntil.Value, 6);
            }
            // a checker's rest day is not held back by the operators'
            var checker = experts.First(x => x.role == StaffRole.checker);
            checker.noticeUntil = MoraleSystem.LeaveAt(h.s, checker);
            MoraleSystem.Keep(ctx, checker, false);
            Assert.Equal(next, checker.offFrom.Value, 6);
        }

        [Fact(DisplayName = "a raise keeps them: their pay goes up, strain is gone, and it takes two steps more to strain them to notice")]
        public void ARaiseKeepsThem()
        {
            var (h, experts) = Experts();
            var m = experts.First(x => x.status != StaffStatus.offsite);
            double wage = MemberWage(m);
            m.strain = MORALE.notice;
            h.Run(5);
            Assert.True(h.cmd.ResolveEvent(OpenCard(h).id, "raise").ok);
            Assert.Null(m.noticeUntil);
            Assert.Null(m.strain);
            Assert.Equal(MORALE.raise, m.raise);
            Assert.Equal(wage + MORALE.raise * SHIFT_BY_ID[m.shift].premium, MemberWage(m), 9);
            Assert.Equal(MORALE.notice + MORALE.raiseHolds, MoraleSystem.Threshold(m));
            m.strain = MORALE.notice;
            h.Run(5);
            Assert.DoesNotContain(h.s.events, e => !e.resolved && e.kind == EventKind.staffNotice);
        }

        [Fact(DisplayName = "one notice stands at a time at a site: the next Expert past their strain waits until it is settled")]
        public void OneNoticeAtATime()
        {
            var (h, experts) = Experts();
            var two = experts.Where(x => x.status != StaffStatus.offsite).Take(2).ToList();
            foreach (var m in two) m.strain = MORALE.notice;
            h.Run(5);
            Assert.True(h.cmd.ResolveEvent(OpenCard(h).id, "later").ok);
            h.Run(5);
            Assert.Null(OpenCard(h));
            Assert.Single(h.s.staff.Values, x => x.noticeUntil != null);
            var first = h.s.staff.Values.First(x => x.noticeUntil != null);
            Assert.True(h.cmd.KeepStaff(first.id, true).ok);
            h.Run(5);
            var card = OpenCard(h);
            Assert.NotNull(card);
            Assert.NotEqual(first.id, card.data.staffId);
        }

        [Fact(DisplayName = "the notice can still be withdrawn from their panel after the card has gone, until they leave")]
        public void KeepFromThePanel()
        {
            var (h, experts) = Experts();
            var m = experts.First(x => x.status != StaffStatus.offsite);
            m.strain = MORALE.notice;
            h.Run(5);
            Assert.True(h.cmd.ResolveEvent(OpenCard(h).id, "later").ok);
            Assert.NotNull(m.noticeUntil);
            var v = MoraleViews.Of(h.s, m.id);
            Assert.True(v.notice);
            Assert.Contains("hands in", v.noticeText);
            Assert.True(h.cmd.KeepStaff(m.id, true).ok);
            Assert.Null(m.noticeUntil);
            Assert.False(MoraleViews.Of(h.s, m.id).notice);
            Assert.False(h.cmd.KeepStaff(m.id, true).ok);
        }

        [Fact(DisplayName = "a manager or a breakroom eases them a step a shift")]
        public void GoodWelfareEases()
        {
            var (h, experts) = Experts();
            h.s.upgrades[UpgradeId.breakroom] = 1;
            StaffSystem.WelfareChanged(h.s);
            Assert.True(StaffSystem.SiteWelfare(h.s).score >= MORALE.good);
            var at = experts.Where(x => x.status != StaffStatus.offsite).ToList();
            foreach (var m in at) m.strain = 2;
            h.Run(WarningSystem.TimeAt(MORALE.firstDay, 10) - h.s.time + 1);
            Assert.All(at, m => Assert.Equal(1, m.strain));
        }

        [Fact(DisplayName = "before day 4 nobody is strained, whatever the site")]
        public void NotBeforeDayFour()
        {
            var (h, experts) = Experts(MORALE.firstDay - 1);
            RoadParking(h.s, 4);
            h.Run(WarningSystem.TimeAt(MORALE.firstDay - 1, 10) - h.s.time + 1);
            Assert.All(experts, m => Assert.Null(m.strain));
        }

        [Fact(DisplayName = "the developer tools' Expert's notice makes someone at work an Expert at the end of their strain, and their card goes up")]
        public void DeveloperToolsNotice()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(60);
            var r = h.cmd.Debug.StrainExpert();
            Assert.True(r.ok, r.message);
            var card = OpenCard(h);
            Assert.Equal(EventKind.staffNotice, card.kind);
            var m = h.s.staff[card.data.staffId];
            Assert.Equal(3, SkillLevel(m.xp));
            Assert.NotNull(m.noticeUntil);
            Assert.True(h.s.progress.devToolsUsed);
        }

        [Fact(DisplayName = "strain, a notice and a raise are kept in the save; staff without any write none of them")]
        public void KeptInTheSave()
        {
            var (h, experts) = Experts();
            string none = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null));
            Assert.DoesNotContain("\"strain\"", none);
            Assert.DoesNotContain("\"noticeUntil\"", none);
            Assert.DoesNotContain("\"raise\"", none);
            var m = experts[0];
            m.strain = 2;
            m.noticeUntil = h.s.time + 100;
            m.raise = 3;
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null))).state.staff[m.id];
            Assert.Equal(2, back.strain);
            Assert.Equal(m.noticeUntil, back.noticeUntil);
            Assert.Equal(3, back.raise);
        }
    }
}
