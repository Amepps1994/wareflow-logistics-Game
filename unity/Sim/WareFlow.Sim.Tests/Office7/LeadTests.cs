using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Leads;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Office7
{
    /// <summary>
    /// Round 7, shift leads (Config.Leads): one Skilled or Expert member of each floor shift promoted to lead it, for a
    /// raise; their crew works a little faster and safer while they are at work, and their Experts are eased.
    /// </summary>
    public class LeadTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        static List<StaffMember> Crew(GameState s, ShiftId shift, StaffRole? role = null) =>
            StaffSystem.Members(s).Where(m => m.shift == shift && StaffRoles.IsFloor(m.role) && !m.dismissed && (role == null || m.role == role)).ToList();

        [Fact(DisplayName = "a Skilled or Expert member of the floor can be made lead of their shift, for a raise; one lead a shift")]
        public void Promotion()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var day = Crew(s, ShiftId.day);
            var a = day[0];
            var b = day[1];
            a.xp = 0;
            var r = h.cmd.MakeLead(a.id);
            Assert.False(r.ok);
            Assert.Contains("rookie", r.message);
            a.xp = Staff.SKILL.xpFor[1];
            double wage = Staff.MemberWage(a);
            r = h.cmd.MakeLead(a.id);
            Assert.True(r.ok, r.message);
            Assert.True(a.lead);
            Assert.Equal(wage + LEADS.pay * Staff.SHIFT_BY_ID[ShiftId.day].premium, Staff.MemberWage(a), 9);
            Assert.Same(a, LeadSystem.LeadOf(s, ShiftId.day));
            Assert.Null(LeadSystem.LeadOf(s, ShiftId.night));
            // a night lead's raise carries the night premium
            var n = Crew(s, ShiftId.night)[0];
            n.xp = Staff.SKILL.xpFor[2];
            double nightWage = Staff.MemberWage(n);
            Assert.True(h.cmd.MakeLead(n.id).ok);
            Assert.Equal(nightWage + LEADS.pay * Staff.SHIFT_BY_ID[ShiftId.night].premium, Staff.MemberWage(n), 9);
            // a second lead on the day shift takes over: the first goes back to their post alone
            b.xp = Staff.SKILL.xpFor[2];
            Assert.True(h.cmd.MakeLead(b.id).ok);
            Assert.Null(a.lead);
            Assert.Equal(wage, Staff.MemberWage(a), 9);
            Assert.Same(b, LeadSystem.LeadOf(s, ShiftId.day));
            // stood down: their own pay again
            Assert.True(h.cmd.StandDownLead(b.id).ok);
            Assert.Null(b.lead);
            Assert.Null(LeadSystem.LeadOf(s, ShiftId.day));
            Assert.False(h.cmd.StandDownLead(b.id).ok);
            // not the office, not an agency temp
            s.upgrades[UpgradeId.siteOffice] = 1;
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.manager, 1).ok);
            var manager = StaffSystem.Members(s).First(m => m.role == StaffRole.manager);
            manager.xp = Staff.SKILL.xpFor[2];
            Assert.False(h.cmd.MakeLead(manager.id).ok);
            b.agency = true;
            Assert.False(h.cmd.MakeLead(b.id).ok);
        }

        [Fact(DisplayName = "a lead at work speeds up their shift and keeps it to the walkways; another shift, or the lead away, nothing")]
        public void LeadAtWork()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            h.Run(5 * MIN);
            var day = Crew(s, ShiftId.day);
            var lead = day.First(m => m.status != StaffStatus.offsite);
            var mate = day.First(m => m != lead);
            var night = Crew(s, ShiftId.night)[0];
            double pace = StaffSystem.ShiftPace(s, mate);
            double cooldown = PolicySystem.NearMissCooldown(s, mate);
            Assert.Equal(StaffSystem.SmallHours(s, mate), pace);
            lead.xp = Staff.SKILL.xpFor[1];
            Assert.True(h.cmd.MakeLead(lead.id).ok);
            Assert.True(LeadSystem.AtWork(s, ShiftId.day));
            Assert.Equal(pace * LEADS.pace, StaffSystem.ShiftPace(s, mate), 12);
            Assert.Equal(cooldown * LEADS.nearMissCooldown, PolicySystem.NearMissCooldown(s, mate), 9);
            Assert.Equal(StaffSystem.SmallHours(s, night), StaffSystem.ShiftPace(s, night));
            Assert.Equal(PolicySystem.NearMissCooldown(s), PolicySystem.NearMissCooldown(s, night));
            // home (or off sick), their shift is on its own again (from the next tick)
            lead.status = StaffStatus.offsite;
            LeadSystem.Changed(s);
            Assert.False(LeadSystem.AtWork(s, ShiftId.day));
            Assert.Equal(StaffSystem.SmallHours(s, mate), StaffSystem.ShiftPace(s, mate));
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

        [Fact(DisplayName = "being made lead lifts their strain and takes back their notice, and a lead is not worn down while others are")]
        public void PromotionKeepsThem()
        {
            var (h, experts) = Experts();
            var s = h.s;
            var lead = experts.First(m => m.status != StaffStatus.offsite);
            lead.strain = Morale.MORALE.notice;
            lead.noticeUntil = MoraleSystem.LeaveAt(s, lead);
            var r = h.cmd.MakeLead(lead.id);
            Assert.True(r.ok, r.message);
            Assert.Contains("take back their notice", r.message);
            Assert.Null(lead.noticeUntil);
            Assert.Null(lead.strain);
            // four on the road: poor welfare strains the shift's Experts at 10:00, not its lead
            s.carPark.overflowToday = 4;
            StaffSystem.WelfareChanged(s);
            Assert.True(StaffSystem.SiteWelfare(s).score < Morale.MORALE.poor);
            h.Run(WarningSystem.TimeAt(Morale.MORALE.firstDay, 10) - s.time + 1);
            Assert.Null(lead.strain);
            Assert.Contains(experts, m => m != lead && m.strain == 1);
        }

        [Fact(DisplayName = "a lead at work eases their shift's Experts from poor welfare up, as HR does")]
        public void LeadEasesStrain()
        {
            var (h, experts) = Experts();
            var s = h.s;
            s.carPark.overflowToday = 2;
            StaffSystem.WelfareChanged(s);
            var lead = experts.First(m => m.status != StaffStatus.offsite);
            Assert.True(h.cmd.MakeLead(lead.id).ok);
            foreach (var m in experts) if (m != lead) m.strain = 2;
            h.Run(WarningSystem.TimeAt(Morale.MORALE.firstDay, 10) - s.time + 1);
            Assert.All(experts.Where(m => m != lead && m.status != StaffStatus.offsite), m => Assert.Equal(1, m.strain));
            // the evening shift has no lead: its Experts are left as they are at 18:00
            var evening = StaffSystem.Members(s).Where(m => m.shift == ShiftId.evening && StaffRoles.IsFloor(m.role) && !m.dismissed).ToList();
            foreach (var m in evening)
            {
                m.xp = Staff.SKILL.xpFor[2];
                m.strain = 2;
            }
            // (the car park's count of cars on the road put back to two before the evening's look)
            h.Run(WarningSystem.TimeAt(Morale.MORALE.firstDay, 17.9) - s.time);
            s.carPark.overflowToday = 2;
            StaffSystem.WelfareChanged(s);
            h.Run(WarningSystem.TimeAt(Morale.MORALE.firstDay, 18) - s.time + 1);
            Assert.All(evening.Where(m => m.status != StaffStatus.offsite), m => Assert.Equal(2, m.strain));
        }

        [Fact(DisplayName = "the Staff tab offers each shift's most experienced Skilled person, and a panel offers making them lead or standing them down")]
        public void Views()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            foreach (var m in StaffSystem.Members(s)) m.xp = 0;
            var v = UiModel.LeadViews.Of(s);
            Assert.Equal(3, v.rows.Count);
            Assert.Equal(0, v.led);
            Assert.All(v.rows, r => Assert.Null(r.candidateId));
            var day = Crew(s, ShiftId.day);
            day[0].xp = Staff.SKILL.xpFor[1];
            day[1].xp = Staff.SKILL.xpFor[2];
            v = UiModel.LeadViews.Of(s);
            Assert.Equal(day[1].id, v.rows[0].candidateId);
            var p = UiModel.LeadViews.Person(s, day[0].id);
            Assert.False(p.isLead);
            Assert.StartsWith("Make day shift lead", p.action);
            Assert.Null(UiModel.LeadViews.Person(s, day[2].id).action);
            Assert.True(h.cmd.MakeLead(day[1].id).ok);
            v = UiModel.LeadViews.Of(s);
            Assert.Equal(1, v.led);
            Assert.Equal(day[1].id, v.rows[0].leadId);
            Assert.True(UiModel.LeadViews.Person(s, day[1].id).isLead);
            Assert.Contains(day[1].name, UiModel.LeadViews.Person(s, day[0].id).hint);
        }

        [Fact(DisplayName = "a lead survives a save and a reload; nobody else carries the field")]
        public void SaveAndReload()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var a = Crew(s, ShiftId.evening)[0];
            a.xp = Staff.SKILL.xpFor[1];
            Assert.True(h.cmd.MakeLead(a.id).ok);
            string text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, null));
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "\"lead\":"));
            var back = SaveSystem.RestoreSave(text).state;
            Assert.True(back.staff[a.id].lead);
            Assert.Equal(a.id, LeadSystem.LeadOf(back, ShiftId.evening)?.id);
            Assert.Equal(Staff.MemberWage(a), Staff.MemberWage(back.staff[a.id]), 9);
        }
    }
}
