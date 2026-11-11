using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Office;
using static WareFlow.Sim.Tests.Ported.Harness;
using Desks = WareFlow.Sim.Layout.OfficeDesks;

namespace WareFlow.Sim.Tests.Office7
{
    /// <summary>
    /// Round 7, the office and the staff: the HR advisor and the health and safety advisor, two office roles with desks
    /// of their own in the people office, and what each does for the site. A site without them works exactly as before.
    /// </summary>
    public class OfficeRolesTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        static List<StaffMember> InRole(GameState s, OfficeRole role) =>
            StaffSystem.Members(s).Where(m => m.role == StaffRoles.Of(role) && !m.dismissed).ToList();

        [Fact(DisplayName = "HR and safety are office roles appended to the list, so a save from before reads the same")]
        public void RolesAreAppended()
        {
            Assert.Equal(new[] { OfficeRole.manager, OfficeRole.logistics, OfficeRole.accountant, OfficeRole.it, OfficeRole.sales, OfficeRole.hr, OfficeRole.safety }, OFFICE_ROLES);
            Assert.Equal(OfficeRole.hr, StaffRoles.AsOffice(StaffRole.hr));
            Assert.Equal(StaffRole.safety, StaffRoles.Of(OfficeRole.safety));
            Assert.True(StaffRoles.IsOffice(StaffRole.hr) && StaffRoles.IsOffice(StaffRole.safety));
            Assert.False(StaffRoles.IsFloor(StaffRole.hr) || StaffRoles.IsFloor(StaffRole.safety));
            Assert.Equal("HR advisor", Staff.ROLE_LABEL[StaffRole.hr]);
            Assert.Equal("Health and safety advisor", Staff.ROLE_LABEL[StaffRole.safety]);
            Assert.Equal(1, OFFICE_ROLE_DEFS[OfficeRole.hr].max);
            Assert.Equal(1, OFFICE_ROLE_DEFS[OfficeRole.safety].max);
            Assert.True(Staff.STAFF.wagePerHour[StaffRole.hr] > 0 && Staff.STAFF.wagePerHour[StaffRole.safety] > 0);
            // a new game keeps the office's five roles in its state, as before: the new ones appear only once filled
            var h = Create();
            Assert.Equal(5, h.s.staffing.office.Count);
            string save = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null));
            Assert.DoesNotContain("\"hr\"", save);
            Assert.DoesNotContain("\"lead\"", save);
            // and the organiser trait and the time management course take them as office staff
            Assert.Contains(StaffRole.hr, Staff.TRAIT_BY_ID[StaffTraitId.organiser].roles);
            Assert.Contains(Courses.COURSES, c => c.roles.Contains(StaffRole.safety));
        }

        [Fact(DisplayName = "both floors give nine desks: the people office's two go to the HR and safety advisors, inside the block")]
        public void PeopleOfficeDesks()
        {
            Assert.Equal(9, OfficeDesks(3));
            Assert.Equal(4, OfficeDesks(2));
            var none = new HashSet<int>();
            Assert.Equal(7, Desks.PickDesk(OfficeRole.hr, 9, none));
            Assert.Equal(8, Desks.PickDesk(OfficeRole.safety, 9, none));
            Assert.Equal(0, Desks.PickDesk(OfficeRole.hr, 4, none));
            // the original's seven desks are where they were, for every role
            Assert.Equal(4, Desks.PickDesk(OfficeRole.manager, 9, none));
            Assert.Equal(5, Desks.PickDesk(OfficeRole.it, 9, none));
            foreach (var d in Desks.OFFICE_DESKS)
                foreach (var p in Desks.DeskRoute(d)) Assert.True(Desks.InOfficeBlock(p), $"{p} on the way to a desk is in the block");
            var room = Desks.OFFICE_ROOMS.people;
            foreach (var d in Desks.OFFICE_DESKS.Skip(7))
            {
                Assert.Equal(DeskRoom.people, d.room);
                Assert.True(d.x > room.x0 && d.x < room.x1 && d.z > room.z0 && d.z < room.z1, "in the people office");
            }
            // they come with the people office: not before both floors are rented (and not listed until then)
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = 2;
            var refused = h.cmd.SetOfficeCount(OfficeRole.hr, 1);
            Assert.False(refused.ok);
            Assert.Contains("people office", refused.message);
            Assert.DoesNotContain(StaffViews.View(s).office.rows, r => r.role == OfficeRole.hr || r.role == OfficeRole.safety);
            // hired with both floors rented, the HR advisor walks to their own desk there
            s.upgrades[UpgradeId.siteOffice] = 3;
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.hr, 1).ok);
            Assert.False(h.cmd.SetOfficeCount(OfficeRole.hr, 2).ok);
            var hr = InRole(s, OfficeRole.hr)[0];
            Assert.Equal(ShiftId.day, hr.shift);
            Assert.True(h.Run(15 * MIN, () => hr.status == StaffStatus.working), "the HR advisor reached the office");
            Assert.Equal(7, ((PostOffice)hr.post).slot);
            var desk = Desks.OFFICE_DESKS[7];
            Assert.True(Math.Abs(hr.x - desk.x) < 1e-6 && Math.Abs(hr.z - desk.z) < 1e-6, "sitting at the people office desk");
            Assert.Equal(9, StaffViews.View(s).office.desks);
            Assert.Contains(StaffViews.View(s).office.rows, r => r.role == OfficeRole.safety);
        }

        [Fact(DisplayName = "an HR advisor makes sick calls and resignations rarer and recruiting quicker; without one, every number is as it was")]
        public void HrEffects()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = 3;
            var fx = OfficeEffects.Of(s);
            Assert.Equal(1.0, fx.sick);
            Assert.Equal(1.0, fx.quit);
            Assert.Equal(1.0, fx.recruit);
            Assert.False(fx.hr);
            var op = StaffSystem.Members(s).First(m => m.role == StaffRole.@operator);
            double quit = BusinessStaff.QuitChance(s, op);
            double lead = BusinessStaff.LeadHours(s, StaffRole.@operator);
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.hr, 1).ok);
            var hr = InRole(s, OfficeRole.hr)[0];
            hr.xp = 0;
            hr.trait = StaffTraitId.quickLearner;
            OfficeEffects.OfficeChanged(s);
            StaffSystem.WelfareChanged(s);
            fx = OfficeEffects.Of(s);
            Assert.True(fx.hr);
            Assert.Equal(1 - OFFICE.hrSickCut, fx.sick, 9);
            Assert.Equal(1 - OFFICE.hrQuitCut, fx.quit, 9);
            Assert.Equal(1 - OFFICE.hrRecruitCut, fx.recruit, 9);
            Assert.Equal(quit * (1 - OFFICE.hrQuitCut), BusinessStaff.QuitChance(s, op), 12);
            Assert.Equal(lead * (1 - OFFICE.hrRecruitCut), BusinessStaff.LeadHours(s, StaffRole.@operator), 9);
            // an expert organiser goes further, down to the floors
            hr.xp = Staff.SKILL.xpFor[2];
            hr.trait = StaffTraitId.organiser;
            OfficeEffects.OfficeChanged(s);
            fx = OfficeEffects.Of(s);
            Assert.Equal(Math.Max(OFFICE.hrSickFloor, 1 - OFFICE.hrSickCut * OFFICE.skill[2] * 1.2), fx.sick, 9);
            Assert.True(fx.sick >= OFFICE.hrSickFloor && fx.quit >= OFFICE.hrQuitFloor && fx.recruit >= OFFICE.hrRecruitFloor);
        }

        [Fact(DisplayName = "a health and safety advisor makes near misses rarer and safer and lifts the safety score")]
        public void SafetyEffects()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = 3;
            var op = StaffSystem.Members(s).First(m => m.role == StaffRole.@operator);
            double before = SafetySystem.SiteSafety(s).score;
            Assert.Equal(PolicySystem.NearMissCooldown(s), PolicySystem.NearMissCooldown(s, op));
            Assert.DoesNotContain(SafetySystem.SiteSafety(s).reasons, r => r.label == "Health and safety advisor");
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.safety, 1).ok);
            var adv = InRole(s, OfficeRole.safety)[0];
            adv.xp = 0;
            adv.trait = StaffTraitId.quickLearner;
            OfficeEffects.OfficeChanged(s);
            var fx = OfficeEffects.Of(s);
            Assert.Equal(1 + OFFICE.safetyCooldown, fx.nearMissCooldown, 9);
            Assert.Equal(1 - OFFICE.safetyAccidentCut, fx.accident, 9);
            Assert.Equal(OFFICE.safetyScore, fx.safetyScore, 9);
            Assert.Equal(SAFETY.cooldown * (1 + OFFICE.safetyCooldown), PolicySystem.NearMissCooldown(s, op), 9);
            var score = SafetySystem.SiteSafety(s);
            Assert.Contains(score.reasons, r => r.label == "Health and safety advisor" && r.delta == OFFICE.safetyScore);
            Assert.Equal(Math.Min(100, before + OFFICE.safetyScore), score.score);
        }

        [Fact(DisplayName = "set back to none, the new roles leave nothing in a save once the people are struck off, so it can go back to 2.6.1")]
        public void LeavesNothingBehind()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = 3;
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.hr, 1).ok);
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.safety, 1).ok);
            Assert.Contains("\"hr\"", SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, null)));
            h.Run(2 * HOUR);
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.hr, 0).ok);
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.safety, 0).ok);
            Assert.False(s.staffing.office.ContainsKey(OfficeRole.hr));
            Assert.Equal(5, s.staffing.office.Count);
            // a day on the books, then struck off
            h.Run((Staff.STAFF.rehireHours + 10) * HOUR);
            Assert.DoesNotContain(StaffSystem.Members(s), m => m.role == StaffRole.hr || m.role == StaffRole.safety);
            string save = SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, null));
            Assert.DoesNotContain("\"hr\"", save);
            Assert.DoesNotContain("\"safety\":", save.Replace("\"safety\":{", ""));
        }

        /// <summary>A quiet classic game on day `day` at 09:00, its day crew Experts (as Gameplay2.MoraleTests does).</summary>
        static (Ported.SimHarness h, List<StaffMember> experts) Experts(int day = Morale.MORALE.firstDay)
        {
            var h = Create();
            Quiet(h.s);
            h.Run(WarningSystem.TimeAt(2, 9) - h.s.time);
            double skip = WarningSystem.TimeAt(day, 9) - h.s.time;
            h.s.time += skip;
            foreach (var t in h.s.trucks.Values)
            {
                t.spawnAt += skip;
                t.eta += skip;
            }
            h.Run(1);
            StaffSystem.WelfareChanged(h.s);
            var experts = h.s.staff.Values.Where(m => m.shift == ShiftId.day && StaffRoles.IsFloor(m.role) && !m.dismissed).ToList();
            foreach (var m in experts) m.xp = Staff.SKILL.xpFor[2];
            return (h, experts);
        }

        [Fact(DisplayName = "with HR in, a shift with nothing wrong eases its Experts from poor welfare up; without, it waits for good welfare")]
        public void HrEasesStrain()
        {
            foreach (bool withHr in new[] { false, true })
            {
                var (h, experts) = Experts();
                var s = h.s;
                // two people on the road today: welfare 54, neither poor nor good
                s.carPark.overflowToday = 2;
                if (withHr)
                {
                    s.upgrades[UpgradeId.siteOffice] = 3;
                    Assert.True(h.cmd.SetOfficeCount(OfficeRole.hr, 1).ok);
                }
                StaffSystem.WelfareChanged(s);
                double w = StaffSystem.SiteWelfare(s).score;
                Assert.True(w >= Morale.MORALE.poor && w < Morale.MORALE.good, $"welfare {w}");
                foreach (var m in experts) m.strain = 2;
                h.Run(WarningSystem.TimeAt(Morale.MORALE.firstDay, 10) - s.time + 1);
                foreach (var m in experts.Where(m => m.status != StaffStatus.offsite)) Assert.Equal(withHr ? 1 : 2, m.strain);
            }
        }
    }
}
