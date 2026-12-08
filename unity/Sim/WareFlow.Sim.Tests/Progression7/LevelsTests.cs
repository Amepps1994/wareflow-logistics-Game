using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;

namespace WareFlow.Sim.Tests.Progression7
{
    /// <summary>
    /// The national stage (round 7, levels and progression): network levels 5 to 10 after the Regional Distribution
    /// Center, what each opens (national and flagship contracts, the Premier division, a second company focus, a fourth
    /// offer, the hall of fame), and the careers saved before them, which keep their levels 1 to 4 exactly and come up to
    /// the level their XP has earned.
    /// </summary>
    public class LevelsTests
    {
        static Network Career(int level = 1, double cash = 200000, bool unit = true)
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = unit });
            st.economy.cash = cash;
            var n = new Network(new List<GameState> { st });
            n.progress.level = level;
            n.progress.xp = Levels.LevelXp(level);
            return n;
        }

        [Fact(DisplayName = "ten levels: the first four exactly as before, then six national ones, each step longer than the one before")]
        public void TenLevels()
        {
            Assert.Equal(10, Levels.LEVELS.Count);
            Assert.Equal(new double[] { 0, 3000, 10800, 31100 }, Levels.LEVELS.Take(4).Select(l => l.xp));
            Assert.Equal(Levels.NATIONAL_XP, Levels.LEVELS.Skip(4).Select(l => l.xp));
            Assert.Equal(Enumerable.Range(1, 10), Levels.LEVELS.Select(l => l.level));
            for (int i = 4; i < Levels.LEVELS.Count; i++)
            {
                double step = Levels.LEVELS[i].xp - Levels.LEVELS[i - 1].xp;
                double before = Levels.LEVELS[i - 1].xp - Levels.LEVELS[i - 2].xp;
                Assert.True(step > before, $"the step to level {i + 1} ({step}) is longer than the one before ({before})");
                Assert.True(step < before * 2, $"but not the curve's 2.6 times ({step} after {before})");
            }
            Assert.All(Levels.LEVELS, l => Assert.False(string.IsNullOrEmpty(l.name) || string.IsNullOrEmpty(l.unlockText)));
            Assert.Equal(Levels.LEVELS.Count, Levels.LEVELS.Select(l => l.name).Distinct().Count());
            // the curve version is unchanged: no saved career's XP moves
            Assert.Equal(2, Levels.XP_CURVE.version);
            Assert.Equal("Hall of Fame", Levels.LevelDef(99).name);
        }

        [Fact(DisplayName = "XP past several levels at once (a career saved at the old top) comes up to its level in one check, announced once")]
        public void CatchUp()
        {
            var n = Career(4);
            var s = n.Active.state;
            n.progress.xp = 200000;
            Assert.DoesNotContain(s.notifications, x => x.title.StartsWith("Network level", System.StringComparison.Ordinal));
            for (int i = 0; i < 31; i++) n.Tick();
            Assert.Equal(7, n.progress.level);
            // (the bell keeps the newest first)
            var notes = s.notifications.Where(x => x.title.StartsWith("Network level", System.StringComparison.Ordinal)).ToList();
            Assert.Single(notes);
            Assert.Equal("Network level 7: Logistics Group", notes[0].title);
            // and no further: level 8 asks for 265,000
            for (int i = 0; i < 60; i++) n.Tick();
            Assert.Equal(7, n.progress.level);
        }

        [Fact(DisplayName = "national contracts from level 5 and flagship from 8, at a distribution centre only; levels 1 to 4 offer what they did")]
        public void Tiers()
        {
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 5, 5, 6, 6, 6 }, Enumerable.Range(1, 10).Select(Contracts.TopTier));
            Assert.Equal("National", Contracts.TierDef(5).label);
            Assert.Equal("Flagship", Contracts.TierDef(6).label);
            Assert.True(Contracts.TierDef(5).value > Contracts.TierDef(4).value && Contracts.TierDef(6).value > Contracts.TierDef(5).value, "each pays more");
            Assert.True(Contracts.TierDef(6).sla > Contracts.TierDef(4).sla, "a flagship client expects more on time");
            BuildingState B(int size) => new BuildingState { size = size, expansions = 0 };
            ISizedSite Site(int size) => new SizedSite("southfield", new Dictionary<UpgradeId, int>(), B(size));
            // the old rule, min(level, the size's old cap), for levels 1 to 4
            int[] oldCap = { 1, 2, 4 };
            for (int size = 1; size <= 3; size++)
                for (int level = 1; level <= 4; level++)
                    Assert.Equal(System.Math.Max(1, System.Math.Min(level, oldCap[size - 1])), Warehouse.SiteTier(Site(size), level));
            Assert.Equal(1, Warehouse.SiteTier(Site(1), 10));
            Assert.Equal(2, Warehouse.SiteTier(Site(2), 10));
            Assert.Equal(5, Warehouse.SiteTier(Site(3), 5));
            Assert.Equal(5, Warehouse.SiteTier(Site(3), 7));
            Assert.Equal(6, Warehouse.SiteTier(Site(3), 8));
            // a site from before sizes counts as a distribution centre
            Assert.Equal(6, Warehouse.SiteTier(new SizedSite("southfield", new Dictionary<UpgradeId, int>(), null), 9));
        }

        [Fact(DisplayName = "a distribution centre at level 8 is offered flagship contracts, mostly")]
        public void FlagshipOffers()
        {
            var n = Career(8, 500000, unit: false);
            var s = n.Active.state;
            s.building = new BuildingState { size = 3, expansions = 0 };
            var tiers = new List<int>();
            for (int i = 0; i < 40; i++)
            {
                var o = ContractSystem.MakeOffer(s);
                if (o != null) tiers.Add(o.tier);
            }
            Assert.NotEmpty(tiers);
            Assert.All(tiers, t => Assert.InRange(t, 4, 6));
            Assert.True(tiers.Count(t => t == 6) > tiers.Count / 3, $"flagship first: {string.Join(",", tiers)}");
        }

        [Fact(DisplayName = "four offers open at a time from level 9, three before")]
        public void FourOffers()
        {
            Assert.Equal(3, Contracts.MaxOpenOffers(8));
            Assert.Equal(4, Contracts.MaxOpenOffers(9));
            Assert.Equal(4, Contracts.MaxOpenOffers(10));
            var n = Career(9, 500000);
            var s = n.Active.state;
            for (int i = 0; i < 30 * 60 * 60 && s.contracts.offers.Count(o => string.IsNullOrEmpty(o.renewalOf)) < 4; i++)
            {
                s.contracts.nextOfferAt = System.Math.Min(s.contracts.nextOfferAt, s.time);
                n.Tick();
            }
            Assert.Equal(4, s.contracts.offers.Count(o => string.IsNullOrEmpty(o.renewalOf)));
            Assert.Equal("", ContractViews.View(s).nextOffer);
        }

        [Fact(DisplayName = "the Premier Logistics League from level 6; the big-league achievement still counts the National League")]
        public void Premier()
        {
            Assert.Equal(new[] { 0, 1, 1, 2, 2, 3, 3, 3, 3, 3 }, Enumerable.Range(1, 10).Select(League.DivisionOf));
            var top = League.DIVISIONS[League.DIVISIONS.Length - 1];
            Assert.Equal("Premier Logistics League", top.name);
            Assert.Equal(4, top.rivals.Length);
            Assert.True(top.prizes[0] > League.DIVISIONS[2].prizes[0] && top.volume > League.DIVISIONS[2].volume);
            Assert.Equal("National Logistics League", League.DIVISIONS[League.NATIONAL_DIVISION].name);
            var n = Career(6);
            n.progress.league = new LeagueState { closed = 0, division = 3 };
            var f = Achievements.AchievementFactsOf(n.States, n.progress);
            Assert.True(Achievements.ACHIEVEMENT_BY_ID["league-national"].done(f), "the Premier is the National League or better");
            Assert.True(Achievements.ACHIEVEMENT_BY_ID["premier"].done(f));
            n.progress.league = new LeagueState { closed = 0, division = 2 };
            f = Achievements.AchievementFactsOf(n.States, n.progress);
            Assert.True(Achievements.ACHIEVEMENT_BY_ID["league-national"].done(f));
            Assert.False(Achievements.ACHIEVEMENT_BY_ID["premier"].done(f));
        }

        [Fact(DisplayName = "a second company focus from level 7, never a third")]
        public void SecondFocus()
        {
            var n = Career(6, 500000);
            var s = n.Active.state;
            var cmd = new GameCommands(() => n.Active);
            Assert.True(cmd.StartResearch("focus-quality").ok);
            s.time = n.progress.research.readyAt.Value;
            n.CheckResearch();
            Assert.Contains("only one focus", ResearchSystem.Blocker(s, Research.ById("focus-lean")));
            Assert.Contains("network level 7", ResearchSystem.Blocker(s, Research.ById("focus-lean")));
            Assert.Contains("only one focus", ElementsViews.Research(s).tiers[2].cards.Find(c => c.id == "focus-lean").reason);
            n.progress.level = 7;
            Assert.Null(ResearchSystem.Blocker(s, Research.ById("focus-lean")));
            Assert.Contains("another focus", ResearchSystem.Blocker(s, Research.ById("yard-planning")));
            Assert.True(cmd.StartResearch("focus-lean").ok);
            // the one in hand counts: the third is shut already
            Assert.Contains("two focuses already", ResearchSystem.Blocker(s, Research.ById("focus-express")));
            s.time = n.progress.research.readyAt.Value;
            n.CheckResearch();
            Assert.Equal(new List<string> { "focus-quality", "focus-lean" }, ResearchSystem.Focuses(n.progress));
            Assert.Equal("focus-quality", ResearchSystem.Focus(n.progress));
            Assert.Null(ResearchSystem.Blocker(s, Research.ById("yard-planning")));
            Assert.Contains("two focuses already", ResearchSystem.Blocker(s, Research.ById("focus-express")));
            var v = ElementsViews.Research(s);
            Assert.Equal("Quality assurance and Lean handling", v.focus);
            Assert.Contains("focuses", v.tiers[2].note);
            // both focuses' effects hold
            Assert.Equal(Research.QUALITY_ON_TIME_BONUS, ResearchSystem.OnTimeBonusFactor(s));
            Assert.Equal(Research.LEAN_HANDLING, ResearchSystem.Perked(s, SimContext.ComputeModifiers(s, Site.GetLayout(s))).handling / SimContext.ComputeModifiers(s, Site.GetLayout(s)).handling, 9);
        }

        [Fact(DisplayName = "the road: every level's openings, from the config, with a perk point from level 2")]
        public void Road()
        {
            Assert.Contains(CareerViews.Unlocks(2), l => l.StartsWith("Riverside Hub can open", System.StringComparison.Ordinal));
            Assert.Contains("Medium contract offers at a warehouse or bigger", CareerViews.Unlocks(2));
            Assert.Contains("Large contract offers at a distribution centre", CareerViews.Unlocks(3));
            Assert.Contains("National contract offers at a distribution centre", CareerViews.Unlocks(5));
            Assert.Contains("Flagship contract offers at a distribution centre", CareerViews.Unlocks(8));
            Assert.Contains("The Premier Logistics League, from the next month", CareerViews.Unlocks(6));
            Assert.Contains("The National Logistics League, from the next month", CareerViews.Unlocks(4));
            Assert.Contains("Research: a second company focus, and its follow-on", CareerViews.Unlocks(7));
            Assert.Contains("4 contract offers open at a time at every site, not 3", CareerViews.Unlocks(9));
            Assert.Contains("A place in the trade's hall of fame", CareerViews.Unlocks(10));
            Assert.Contains("The foundations row of perks", CareerViews.Unlocks(2));
            Assert.Contains("The know-how row of perks", CareerViews.Unlocks(5));
            Assert.Contains("The mastery row of perks", CareerViews.Unlocks(8));
            for (int l = 2; l <= 9; l++) Assert.Equal("A perk point", CareerViews.Unlocks(l).Last());
            Assert.Equal("The last perk point", CareerViews.Unlocks(10).Last());
            Assert.DoesNotContain(CareerViews.Unlocks(1), x => x.Contains("perk point"));
            Assert.Equal("Riverside Hub, medium contracts and a perk point", CareerViews.Brings(2));
            Assert.Equal("Regional Distribution Center, major contracts and a perk point", CareerViews.Brings(4));
            Assert.Equal("national contracts, the know-how perks and a perk point", CareerViews.Brings(5));
            Assert.Equal("the Premier Logistics League and a perk point", CareerViews.Brings(6));
            Assert.Equal("a second company focus and a perk point", CareerViews.Brings(7));
            Assert.Equal("flagship contracts, the mastery perks and a perk point", CareerViews.Brings(8));
            Assert.Equal("4 offers open at a time and a perk point", CareerViews.Brings(9));
            Assert.Equal("the hall of fame and the last perk point", CareerViews.Brings(10));
        }

        [Fact(DisplayName = "the career card: the bar to the next level, its pace from the day records, and the road's states")]
        public void Card()
        {
            var n = Career(4);
            n.progress.xp = 50000;
            var s = n.Active.state;
            s.economy.days.Add(new DayRecord { day = 1, xp = 4000 });
            s.economy.days.Add(new DayRecord { day = 2, xp = 5000 });
            s.economy.days.Add(new DayRecord { day = 3, xp = 6000 });
            var v = CareerViews.View(n.States, n.progress);
            Assert.Equal(4, v.level);
            Assert.Equal("50,000 / 70,000 XP", v.xpText);
            Assert.Equal("20,000 XP to level 5, National Network", v.nextText);
            Assert.Equal((50000 - 31100) / (70000.0 - 31100), v.share, 9);
            Assert.Equal("About 5,000 XP a day lately (the last 3 days): level 5 in about 4 days at that pace.", v.pace);
            Assert.Equal(new[] { LevelRowState.reached, LevelRowState.reached, LevelRowState.reached, LevelRowState.current, LevelRowState.next, LevelRowState.ahead }, v.levels.Take(6).Select(r => r.state));
            Assert.Equal("Start", v.levels[0].xpText);
            Assert.Equal("70,000 XP", v.levels[4].xpText);
            n.progress.level = 10;
            n.progress.xp = 512340;
            v = CareerViews.View(n.States, n.progress);
            // round 8: past the top level the card counts the hall of fame's stars (Progression8/NationTests)
            Assert.Equal("Hall of fame · no stars yet · 512,340 XP", v.xpText);
            Assert.Equal("27,660 XP to hall of fame star 1", v.nextText);
            Assert.Equal("About 5,000 XP a day lately (the last 3 days): star 1 in about 6 days at that pace.", v.pace);
            Assert.Equal((512340 - 480000) / 60000.0, v.share, 9);
        }

        [Fact(DisplayName = "the level-4 goal no longer calls itself the top on the Goals tab; its recorded line is untouched")]
        public void GoalLine()
        {
            Assert.StartsWith("The top level", Goals.GOAL_BY_ID["level-4"].detail);
            var n = Career(1);
            var row = GoalViews.View(n.States, n.progress).rows.Find(r => r.id == "level-4");
            Assert.Contains("Six more levels follow it", CareerViews.GoalDetail(row));
            var other = GoalViews.View(n.States, n.progress).rows.Find(r => r.id == "sign");
            Assert.Equal(other.detail, CareerViews.GoalDetail(other));
        }

        [Fact(DisplayName = "the national stage's achievements: levels 6, 8 and 10")]
        public void LevelAchievements()
        {
            var n = Career(8);
            var f = Achievements.AchievementFactsOf(n.States, n.progress);
            Assert.True(Achievements.ACHIEVEMENT_BY_ID["level-6"].done(f));
            Assert.True(Achievements.ACHIEVEMENT_BY_ID["level-8"].done(f));
            Assert.False(Achievements.ACHIEVEMENT_BY_ID["level-10"].done(f));
        }

        [Theory(DisplayName = "careers saved before the national stage load with their levels and no perks, and play on")]
        [InlineData("v1.4.0-two-sites")]
        [InlineData("v1.11.0-grow-day4")]
        public void OldCareers(string name)
        {
            var res = SaveSystem.RestoreSave(Fixture.Load($"saves/{name}.json"));
            var states = new List<GameState> { res.state };
            states.AddRange(res.others);
            var net = new Network(states, res.selectedSite);
            int level = net.progress.level;
            Assert.InRange(level, 1, 4);
            Assert.Null(net.progress.perks);
            for (int i = 0; i < 300; i++) net.Tick();
            Assert.Null(net.progress.perks);
            Assert.DoesNotContain("\"perks\"", Json.Stringify(net.progress));
            Assert.Equal(Perks.Points(net.progress.level), PerkSystem.Free(net.progress));
        }
    }
}
