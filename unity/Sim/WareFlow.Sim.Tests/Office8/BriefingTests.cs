using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Briefings;
using static WareFlow.Sim.Config.Leads;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Office8
{
    /// <summary>
    /// Round 8, start-of-shift briefings (Config.Briefings): with them on, a shift with a lead is called in early and
    /// briefed at the board in the break area by its lead, then works a little faster and safer while the lead is at work.
    /// </summary>
    public class BriefingTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        static List<StaffMember> Crew(GameState s, ShiftId shift, StaffRole? role = null) =>
            StaffSystem.Members(s).Where(m => m.shift == shift && StaffRoles.IsFloor(m.role) && !m.dismissed && (role == null || m.role == role)).ToList();

        /// <summary>A quiet classic game run on to `hour` on day 1, with an evening lead (a dock checker made Skilled) and briefings as given.</summary>
        static (Ported.SimHarness h, StaffMember lead) Evening(bool briefings, double hour)
        {
            var h = Create();
            Quiet(h.s);
            var lead = Crew(h.s, ShiftId.evening, StaffRole.checker).First();
            lead.xp = Staff.SKILL.xpFor[1];
            Assert.True(h.cmd.MakeLead(lead.id).ok);
            if (briefings) Assert.True(h.cmd.SetBriefings(true).ok);
            h.Run(WarningSystem.TimeAt(1, hour) - h.s.time);
            return (h, lead);
        }

        [Fact(DisplayName = "briefings off, or a shift without a lead: crews are called at the usual time and nothing changes")]
        public void OffChangesNothing()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            Assert.False(BriefingSystem.On(s));
            Assert.All(StaffSystem.Members(s), m => Assert.Equal(0, BriefingSystem.CallEarly(s, m)));
            // on, but no lead anywhere: still nothing
            Assert.True(h.cmd.SetBriefings(true).ok);
            Assert.True(BriefingSystem.On(s));
            Assert.All(StaffSystem.Members(s), m => Assert.Equal(0, BriefingSystem.CallEarly(s, m)));
            Assert.All(StaffSystem.Members(s), m => Assert.Equal(1, BriefingSystem.Pace(s, m)));
            Assert.Null(BriefingSystem.UnderWay(s));
            // turned off again: the field goes, so the save is as before
            Assert.True(h.cmd.SetBriefings(false).ok);
            Assert.Null(s.staffing.briefings);
            string text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, null));
            Assert.DoesNotContain("\"briefings\"", text);
        }

        [Fact(DisplayName = "a shift with a lead is called in early and briefed at the board, then goes to its posts at the start of the shift")]
        public void CalledEarlyAndBriefed()
        {
            // without briefings, the evening crew is still at home at 13:41
            var (h0, _) = Evening(false, 13 + 41 / 60.0);
            Assert.All(Crew(h0.s, ShiftId.evening).Where(m => m.role != StaffRole.clerk), m => Assert.Equal(StaffStatus.offsite, m.status));
            // with them, it is on its way in (called 22 minutes before 14:00)
            var (h, lead) = Evening(true, 13 + 41 / 60.0);
            var s = h.s;
            Assert.All(Crew(s, ShiftId.evening).Where(m => m.offUntil == null), m => Assert.NotEqual(StaffStatus.offsite, m.status));
            // the evening crew's floor members are called BRIEFING.minutes early; the day crew and the office are not
            Assert.All(Crew(s, ShiftId.evening), m => Assert.Equal(BRIEFING.minutes, BriefingSystem.CallEarly(s, m)));
            Assert.All(Crew(s, ShiftId.day), m => Assert.Equal(0, BriefingSystem.CallEarly(s, m)));
            // 13:55: the briefing is under way, the lead at the board, the crew in the break area with them
            h.Run(WarningSystem.TimeAt(1, 13 + 55 / 60.0) - s.time);
            Assert.Equal(ShiftId.evening, BriefingSystem.UnderWay(s));
            Assert.True(lead.post is PostBreak pb && pb.slot == LEAD_SLOT, $"{lead.name}: {lead.post?.kind} {lead.status}");
            Assert.True(BriefingSystem.Running(s, lead));
            Assert.StartsWith("Running the evening shift's briefing", StaffSystem.StaffActivity(s, lead));
            var mates = Crew(s, ShiftId.evening).Where(m => m != lead && BriefingSystem.InBriefing(s, m)).ToList();
            Assert.NotEmpty(mates);
            Assert.All(mates, m => Assert.StartsWith($"At the evening shift's briefing with {lead.name.Split(' ')[0]}", StaffSystem.StaffActivity(s, m)));
            // nobody else stands at the lead's place
            Assert.DoesNotContain(StaffSystem.Members(s), m => m != lead && m.post is PostBreak p && p.slot == LEAD_SLOT && m.status != StaffStatus.offsite);
            // 14:10: over, and the crew at work
            h.Run(WarningSystem.TimeAt(1, 14 + 10 / 60.0) - s.time);
            Assert.Null(BriefingSystem.UnderWay(s));
            Assert.Contains(Crew(s, ShiftId.evening, StaffRole.@operator), m => m.post is PostForklift);
            Assert.DoesNotContain(StaffSystem.Members(s), m => BriefingSystem.InBriefing(s, m));
        }

        [Fact(DisplayName = "a briefed shift works faster and keeps to the walkways while its lead is at work; without briefings, only the lead's own")]
        public void Effects()
        {
            var (h, lead) = Evening(true, 15);
            var s = h.s;
            var mate = Crew(s, ShiftId.evening).First(m => m != lead && m.status != StaffStatus.offsite);
            Assert.True(LeadSystem.AtWork(s, ShiftId.evening));
            double small = StaffSystem.SmallHours(s, mate);
            Assert.Equal(small * LEADS.pace * BRIEFING.pace, StaffSystem.ShiftPace(s, mate), 12);
            Assert.Equal(PolicySystem.NearMissCooldown(s) * OfficeEffects.Of(s).nearMissCooldown * LEADS.nearMissCooldown * BRIEFING.nearMissCooldown, PolicySystem.NearMissCooldown(s, mate), 9);
            // off: the lead's own effect alone
            Assert.True(h.cmd.SetBriefings(false).ok);
            Assert.Equal(small * LEADS.pace, StaffSystem.ShiftPace(s, mate), 12);
            Assert.Equal(PolicySystem.NearMissCooldown(s) * OfficeEffects.Of(s).nearMissCooldown * LEADS.nearMissCooldown, PolicySystem.NearMissCooldown(s, mate), 9);
            // the night shift has no lead: nothing at all
            var night = Crew(s, ShiftId.night)[0];
            Assert.True(h.cmd.SetBriefings(true).ok);
            Assert.Equal(StaffSystem.SmallHours(s, night), StaffSystem.ShiftPace(s, night));
        }

        [Fact(DisplayName = "the switch survives a save and a reload")]
        public void SaveAndReload()
        {
            var (h, lead) = Evening(true, 13 + 56 / 60.0);
            string text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null));
            var back = SaveSystem.RestoreSave(text).state;
            Assert.True(BriefingSystem.On(back));
            Assert.Equal(ShiftId.evening, BriefingSystem.UnderWay(back));
            Assert.True(BriefingSystem.Running(back, back.staff[lead.id]));
        }

        [Fact(DisplayName = "the advisor suggests briefings once a shift has a lead, and not once they are on")]
        public void AdvisorTip()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var states = new List<GameState> { s };
            Assert.Contains("briefings", UiModel.Advisor.IDS);
            Assert.Null(UiModel.Advisor.Make("briefings", states, s.progress, s));
            var lead = Crew(s, ShiftId.day)[0];
            lead.xp = Staff.SKILL.xpFor[1];
            Assert.True(h.cmd.MakeLead(lead.id).ok);
            var tip = UiModel.Advisor.Make("briefings", states, s.progress, s);
            Assert.NotNull(tip);
            Assert.True(h.cmd.SetBriefings(true).ok);
            Assert.Null(UiModel.Advisor.Make("briefings", states, s.progress, s));
        }

        [Fact(DisplayName = "the Staff tab's line says which shifts brief, and what is under way")]
        public void View()
        {
            var (h, lead) = Evening(false, 13.5);
            var v = UiModel.Office8Views.Briefing(h.s);
            Assert.False(v.on);
            Assert.Equal(new[] { "Evening" }, v.shifts);
            Assert.Contains("the evening shift would hold one", v.text);
            Assert.True(h.cmd.SetBriefings(true).ok);
            h.Run(WarningSystem.TimeAt(1, 13 + 55 / 60.0) - h.s.time);
            v = UiModel.Office8Views.Briefing(h.s);
            Assert.True(v.on);
            Assert.Contains("the evening shift holds a briefing", v.text);
            Assert.StartsWith($"The evening shift's briefing with {lead.name.Split(' ')[0]} is under way, until 14:00", v.now);
        }
    }
}
