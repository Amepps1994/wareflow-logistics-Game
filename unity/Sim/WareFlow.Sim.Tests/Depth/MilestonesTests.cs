using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Tests.Depth
{
    /// <summary>
    /// Goals after the top level (the 2.3 plan, phase 2 item 2): once the 18 goals are done the goals card carries on with
    /// the career milestones, ladders whose rungs keep rising and pay like goals.
    /// </summary>
    public class MilestonesTests
    {
        static Network Fresh()
        {
            var n = new Network(new List<GameState> { InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 }) });
            n.progress.level = 4;
            n.Active.state.economy.cash = 100000;
            n.Spread(n.Active.state);
            return n;
        }

        static void AllGoals(Network n) => n.progress.goals = Goals.GOALS.Select(g => g.id).ToList();

        static Goals.LadderDef Ladder(string id) => Goals.LADDERS.First(l => l.id == id);

        [Fact(DisplayName = "before every goal is done there are no milestones on the card, and none is paid")]
        public void NoMilestonesBeforeTheGoalsAreDone()
        {
            var n = Fresh();
            n.progress.goals = Goals.GOALS.Take(17).Select(g => g.id).ToList();
            n.Active.state.economy.days.Add(new DayRecord { day = 1, revenue = 90000, costs = 1000, penalties = 0, shipments = 50, late = 0 });
            var v = GoalViews.View(n.States, n.progress);
            Assert.Null(v.milestones);
            Assert.Equal(0, v.milestonesDone);
            Assert.False(Goals.AllGoalsDone(n.progress));
            n.CheckGoals();
            Assert.DoesNotContain(n.progress.goals, id => id.StartsWith("milestone:"));
        }

        [Fact(DisplayName = "once every goal is done the card shows each ladder's next rung, closest to done first")]
        public void TheCardShowsTheNextRungs()
        {
            var n = Fresh();
            AllGoals(n);
            var s = n.Active.state;
            s.economy.days.Add(new DayRecord { day = 1, revenue = 30000, costs = 7500, penalties = 0, shipments = 50, late = 0 });
            var v = GoalViews.View(n.States, n.progress);
            Assert.Equal(Goals.LADDERS.Count, v.milestones.Count);
            Assert.Equal(3, v.next.Count);
            Assert.Equal(Goals.MILESTONES_CHAPTER, v.chapter);
            Assert.Equal(Goals.GOALS.Count, v.done);
            Assert.Equal(Goals.GOALS.Count, v.total);
            // $22,500 of $45,000: the best-day rung is half way, ahead of the rest
            Assert.Equal("milestone:best-day:1", v.next[0].id);
            Assert.Equal(0.5, v.next[0].share);
            Assert.Equal("A $45,000 day", v.next[0].title);
            Assert.Equal(GoalState.active, v.next[0].state);
            for (int i = 1; i < v.next.Count; i++) Assert.True(v.next[i - 1].share >= v.next[i].share);
        }

        [Fact(DisplayName = "a milestone met pays once to the company, and the next rung up takes its place")]
        public void AMilestonePaysOnceAndTheNextRungComes()
        {
            var n = Fresh();
            AllGoals(n);
            var s = n.Active.state;
            s.economy.days.Add(new DayRecord { day = 1, revenue = 52000, costs = 2000, penalties = 0, shipments = 50, late = 0 });
            double cash = s.economy.cash;
            var l = Ladder("best-day");
            double reward = l.reward(1, 45000);
            n.CheckGoals();
            Assert.Contains("milestone:best-day:1", n.progress.goals);
            Assert.Equal(cash + reward, s.economy.cash);
            Assert.Equal("Milestone: A $45,000 day", s.notifications[0].title);
            Assert.Contains("Next: A $60,000 day.", s.notifications[0].body);
            Assert.Equal(NotificationLink.goals, s.notifications[0].link);
            Assert.Equal("Milestone: A $45,000 day", s.economy.ledger.Last().label);
            n.CheckGoals();
            n.CheckGoals();
            Assert.Equal(cash + reward, s.economy.cash);
            Assert.Single(n.progress.goals, id => id.StartsWith("milestone:best-day:"));
            var v = GoalViews.View(n.States, n.progress);
            Assert.Equal(1, v.milestonesDone);
            Assert.Equal(reward, v.milestonesEarned);
            Assert.Contains(v.milestones, r => r.id == "milestone:best-day:2" && r.title == "A $60,000 day");
        }

        [Fact(DisplayName = "the ladders keep rising, and the punctual-days ladder ends with the 14 days the sites remember")]
        public void LaddersRise()
        {
            foreach (var l in Goals.LADDERS)
            {
                double prev = 0;
                for (int k = 1; k <= 6; k++)
                {
                    double? t = l.target(k);
                    Assert.True(t != null, $"{l.id} rung {k}");
                    Assert.True(t.Value > prev, $"{l.id} rises at rung {k}");
                    Assert.True(l.reward(k, t.Value) > 0);
                    prev = t.Value;
                }
            }
            Assert.Equal(14, Ladder("punctual-run").target(6));
            Assert.Null(Ladder("punctual-run").target(7));
            Assert.Equal(200000, Ladder("best-day").target(8));
            Assert.Equal(35, Ladder("streak").target(7));
        }

        [Fact(DisplayName = "punctual days count in a row, across the sites, only with enough shipments and enough of them on time")]
        public void PunctualRunCountsDaysInARow()
        {
            var n = Fresh();
            var days = n.Active.state.economy.days;
            days.Clear();
            void Day(int d, int shipments, int late) => days.Add(new DayRecord { day = d, shipments = shipments, late = late });
            Day(1, 40, 1);
            Day(2, 40, 0);
            Day(3, 20, 0); // too few
            Day(4, 50, 2);
            Day(5, 50, 2);
            Day(6, 50, 2);
            Day(7, 50, 5); // 90%
            Assert.Equal(3, Goals.PunctualRun(n.States));
            days.Clear();
            Day(4, 50, 2);
            Day(6, 50, 2); // a gap in the record breaks the run
            Assert.Equal(1, Goals.PunctualRun(n.States));
        }

        [Fact(DisplayName = "milestones met are kept with the career's goals in its save")]
        public void MilestonesAreSaved()
        {
            var n = Fresh();
            AllGoals(n);
            n.Active.state.economy.days.Add(new DayRecord { day = 1, revenue = 70000, costs = 1000, penalties = 0, shipments = 50, late = 0 });
            n.CheckGoals();
            var text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(n.Active.state, null));
            var back = new Network(new List<GameState> { SaveSystem.RestoreSave(text).state });
            Assert.Contains("milestone:best-day:1", back.progress.goals);
            Assert.Equal(2, Goals.NextRung(back.progress, Ladder("best-day")));
        }
    }
}
