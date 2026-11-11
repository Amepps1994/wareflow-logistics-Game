using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Achievements;

namespace WareFlow.Sim.Tests.Features5
{
    /// <summary>
    /// The company group of achievements (round 5): research, the trade league, accreditations, specialist clients, key
    /// accounts and courses. Each reads records the career keeps anyway; none is earned by a new career.
    /// </summary>
    public class CompanyAchievementTests
    {
        static Network Career()
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = true });
            return new Network(new List<GameState> { st });
        }

        static HashSet<string> Earned(Network n)
        {
            var f = AchievementFactsOf(n.States, n.progress);
            return new HashSet<string>(ACHIEVEMENTS.Where(a => a.group == AchievementGroup.company && a.done(f)).Select(a => a.id));
        }

        [Fact(DisplayName = "thirteen company achievements after the original thirty, in their own group, none earned by a new career")]
        public void TheGroup()
        {
            var company = ACHIEVEMENTS.Where(a => a.group == AchievementGroup.company).ToList();
            // round 5's thirteen and round 7's Premier division (Progression7/LevelsTests)
            Assert.Equal(14, company.Count);
            // appended: the original thirty keep their places (round 7's come after these thirteen)
            Assert.All(ACHIEVEMENTS.Skip(30).Take(13), a => Assert.Equal(AchievementGroup.company, a.group));
            Assert.All(company, a => Assert.True(a.detail.EndsWith(".") && a.title.Length > 0));
            Assert.Equal("The company", ACHIEVEMENT_GROUPS[AchievementGroup.company]);
            Assert.Empty(Earned(Career()));
            var v = SiteViews.AchievementsOf(Career().States, Career().progress);
            Assert.Equal(14, v.groups.Find(g => g.group == AchievementGroup.company).rows.Count);
        }

        [Fact(DisplayName = "research, the league and the trophies each earn theirs")]
        public void ResearchAndLeague()
        {
            var n = Career();
            n.progress.research = new ResearchState();
            n.progress.research.done.Add("wrap");
            Assert.Contains("research-first", Earned(n));
            Assert.DoesNotContain("research-focus", Earned(n));
            n.progress.research.done.Add("focus-lean");
            Assert.Contains("research-focus", Earned(n));
            n.progress.research.done.AddRange(new[] { "maintenance", "gate-cameras", "scanners", "dock-lights", "booking-portal", "eta-alerts", "near-miss", "yard-planning" });
            Assert.Contains("research-ten", Earned(n));
            n.progress.league = new LeagueState();
            Assert.DoesNotContain("league-win", Earned(n));
            n.progress.league.trophies.Add(new Trophy { kind = "league", title = "x" });
            Assert.Contains("league-win", Earned(n));
            Assert.DoesNotContain("trade-award", Earned(n));
            for (int i = 0; i < 9; i++) n.progress.league.trophies.Add(new Trophy { kind = "on-time", title = "y" });
            Assert.Contains("trade-award", Earned(n));
            Assert.Contains("trophy-cabinet", Earned(n));
            Assert.DoesNotContain("league-national", Earned(n));
            n.progress.league.division = League.DIVISIONS.Length - 1;
            Assert.Contains("league-national", Earned(n));
        }

        [Fact(DisplayName = "accreditations: a pass, an AA+, all five held at once, and a specialist client signed")]
        public void Accreditations()
        {
            var n = Career();
            var s = n.Active.state;
            var book = n.progress.accreditation = new AccreditationBook();
            book.history.Add(new AuditRecord { site = s.siteId, scheme = "iso9001", grade = null });
            Assert.DoesNotContain("certified", Earned(n));
            book.history.Add(new AuditRecord { site = s.siteId, scheme = "iso9001", grade = "AA", unannounced = false });
            Assert.Contains("certified", Earned(n));
            Assert.DoesNotContain("aa-plus", Earned(n));
            book.history.Add(new AuditRecord { site = s.siteId, scheme = "iso9001", grade = "AA", unannounced = true });
            Assert.Contains("aa-plus", Earned(n));
            foreach (var d in Accreditation.SCHEMES)
                book.certs.Add(new Certificate { site = s.siteId, scheme = d.id, grade = "A", until = s.time + 1000 });
            Assert.Contains("fully-accredited", Earned(n));
            book.certs[0].lapsed = true;
            Assert.DoesNotContain("fully-accredited", Earned(n));
            Assert.DoesNotContain("specialist", Earned(n));
            s.contracts.past.Add(new Contract { client = "Castlegate Motors", status = ContractStatus.ended });
            Assert.Contains("specialist", Earned(n));
        }

        [Fact(DisplayName = "a key account and five people back from a course")]
        public void PeopleAndClients()
        {
            var n = Career();
            var s = n.Active.state;
            var c = s.contracts.active.Values.First();
            c.key = true;
            Assert.Contains("key-account", Earned(n));
            int i = 0;
            foreach (var m in s.staff.Values)
            {
                if (i++ >= 5) break;
                m.course = StaffTraitId.quickCounter;
            }
            Assert.Equal(i >= 5, Earned(n).Contains("courses"));
        }

        [Fact(DisplayName = "the network announces a company achievement like any other, counting every achievement")]
        public void Announced()
        {
            var n = Career();
            var s = n.Active.state;
            n.CheckAchievements();
            n.progress.research = new ResearchState();
            n.progress.research.done.Add("wrap");
            n.CheckAchievements();
            Assert.Contains(n.progress.achievements, a => a.id == "research-first");
            Assert.Contains(s.notifications, x => x.title == "Achievement: Research and development" && x.body.EndsWith($"of {ACHIEVEMENTS.Count} earned."));
        }
    }
}
