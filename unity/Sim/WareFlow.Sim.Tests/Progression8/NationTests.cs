using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;

namespace WareFlow.Sim.Tests.Progression8
{
    /// <summary>
    /// Lead the nation, the goals chapter for the national stage, and the hall of fame's stars (round 8, levels and
    /// progression: Config/Goals NATION, Config/Levels, Network.OpenNation, CheckHallStars).
    /// </summary>
    public class NationTests
    {
        static Network Career(int level, double xp = -1)
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            st.economy.cash = 200000;
            var n = new Network(new List<GameState> { st });
            n.progress.level = level;
            n.progress.xp = xp >= 0 ? xp : Levels.LevelXp(level);
            return n;
        }

        [Fact(DisplayName = "eight goals for the national stage, kept apart from the eighteen: 26 in four chapters")]
        public void EightGoals()
        {
            Assert.Equal(18, Goals.GOALS.Count);
            Assert.Equal(8, Goals.NATION.Count);
            Assert.Equal(26, Goals.TOTAL);
            Assert.Equal(4, Goals.GOAL_CHAPTERS.Length);
            Assert.Equal(Goals.NATION_CHAPTER, Goals.GOAL_CHAPTERS[3]);
            Assert.All(Goals.NATION, g => Assert.Equal(3, g.chapter));
            var ids = Goals.GOALS.Select(g => g.id).Concat(Goals.NATION.Select(g => g.id)).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
            Assert.All(Goals.NATION, g => Assert.True(g.reward > 0));
        }

        [Fact(DisplayName = "below level 5 the chapter stays shut: the goals view and the save are as before")]
        public void ShutBelowFive()
        {
            var n = Career(4);
            for (int i = 0; i < 31; i++) n.Tick();
            Assert.Null(n.progress.nation);
            var v = GoalViews.View(n.States, n.progress);
            Assert.Equal(18, v.total);
            Assert.DoesNotContain(v.rows, r => r.chapter == 3);
        }

        [Fact(DisplayName = "reaching level 5 in play opens the chapter with a notice; its goals pay when met")]
        public void OpensInPlay()
        {
            var n = Career(4);
            n.progress.xp = Levels.LevelXp(5) + 10;
            for (int i = 0; i < 61; i++) n.Tick();
            Assert.Equal(5, n.progress.level);
            Assert.True(n.progress.nation);
            var s = n.Active.state;
            Assert.Contains(s.notifications, x => x.title == $"A new chapter of goals: {Goals.NATION_CHAPTER}");
            var v = GoalViews.View(n.States, n.progress);
            Assert.Equal(26, v.total);
            Assert.Equal(8, v.rows.Count(r => r.chapter == 3));
            // a know-how perk taken: its goal pays at the next goals check
            double cash = s.economy.cash;
            var r = new GameCommands(() => n.Active).TakePerk("dock-drill");
            Assert.True(r.ok, r.message);
            n.CheckGoals();
            Assert.Contains("nation-perk", n.progress.goals);
            Assert.DoesNotContain("nation-perk", n.progress.goalsCarried ?? new List<string>());
            Assert.Contains(s.notifications, x => x.title == "Goal complete: Take a know-how perk");
            Assert.Equal(cash + Goals.NationById("nation-perk").reward, s.economy.cash);
        }

        [Fact(DisplayName = "a save from before the chapter, past level 5, opens it on load with what it has met counted, unpaid")]
        public void CarriedOnLoad()
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            st.progress.level = 6;
            st.progress.xp = Levels.LevelXp(6);
            st.progress.perks = new List<string> { "sales-team", "dock-drill" };
            var n = new Network(new List<GameState> { st });
            Assert.True(n.progress.nation);
            Assert.Contains("nation-perk", n.progress.goals);
            Assert.Contains("nation-perk", n.progress.goalsCarried);
            n.CheckGoals();
            Assert.DoesNotContain(n.Active.state.notifications, x => x.title == "Goal complete: Take a know-how perk");
            Assert.DoesNotContain(n.Active.state.economy.ledger, e => e.label == "Goal: Take a know-how perk");
            var row = GoalViews.View(n.States, n.progress).rows.First(r => r.id == "nation-perk");
            Assert.True(row.carried);
        }

        [Fact(DisplayName = "a national or flagship contract keeps its size class when signed; smaller ones do not")]
        public void TierKept()
        {
            var n = Career(5);
            var s = n.Active.state;
            var ctx = SimContext.Make(s, n.Active.effects, Balance.TICK);
            ContractOffer Offer(int tier)
            {
                ContractOffer o = null;
                for (int i = 0; i < 40 && o == null; i++) o = ContractSystem.MakeOffer(s);
                Assert.NotNull(o);
                o.tier = tier;
                o.renewalOf = null;
                s.contracts.offers.Add(o);
                return o;
            }
            var r = ContractSystem.AcceptOffer(ctx, Offer(5).id);
            Assert.True(r.ok, r.message);
            Assert.Equal(5, r.contract.tier);
            Assert.True(Goals.NationFactsOf(n.States, n.progress).national);
            Assert.False(Goals.NationFactsOf(n.States, n.progress).flagship);
            var r2 = ContractSystem.AcceptOffer(ctx, Offer(2).id);
            Assert.True(r2.ok, r2.message);
            Assert.Null(r2.contract.tier);
        }

        [Fact(DisplayName = "past level 10 every 60,000 XP is a star: $25,000 each, and a perk point for the first six")]
        public void HallStars()
        {
            double top = Levels.LevelXp(10);
            Assert.Equal(0, Levels.HallStars(9, top + 500000));
            Assert.Equal(0, Levels.HallStars(10, top + 59999));
            Assert.Equal(1, Levels.HallStars(10, top + 60000));
            Assert.Equal(6, Perks.STAR_POINTS);
            var n = Career(10, Levels.StarXp(2) + 1);
            var s = n.Active.state;
            double cash = s.economy.cash;
            Assert.Equal(11, PerkSystem.Points(n.progress));
            n.CheckHallStars();
            Assert.Equal(2, n.progress.hallStars);
            Assert.Equal(cash + 2 * Levels.STAR_PRIZE, s.economy.cash);
            Assert.Contains(s.notifications, x => x.title == "Hall of fame: star 2" && x.body.Contains("perk point"));
            Assert.Contains(s.economy.ledger, e => e.label == "Hall of fame star 1" && FinanceViews.IsReward(e));
            // told once
            n.CheckHallStars();
            Assert.Equal(cash + 2 * Levels.STAR_PRIZE, s.economy.cash);
            // the points stop when the board can be filled
            n.progress.xp = Levels.StarXp(9);
            Assert.Equal(Perks.ALL.Count, PerkSystem.Points(n.progress));
            var v = CareerViews.View(n.States, n.progress);
            Assert.Equal(9, v.stars);
            Assert.Contains("hall of fame star 10", v.nextText);
        }

        [Fact(DisplayName = "the road says what level 5 and level 10 add: the goals chapter and the stars")]
        public void Road()
        {
            Assert.Contains(CareerViews.Unlocks(5), x => x.Contains(Goals.NATION_CHAPTER));
            Assert.Contains(CareerViews.Unlocks(10), x => x.Contains("hall of fame star"));
        }
    }
}
