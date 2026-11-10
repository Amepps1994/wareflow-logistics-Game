using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Tests.Elements
{
    /// <summary>
    /// Challenges (round 3, new game elements): each starts as its site's first morning with the company it sets, plays
    /// like any career, earns stars that are never taken back, and ends when its time is up or every star is earned. It
    /// earns no goals, daily targets, achievements or league places.
    /// </summary>
    public class ChallengeTests
    {
        static Network Start(string id, int seed = 7) => new Network(new List<GameState> { ChallengeSystem.Create(Challenges.ById(id), seed) });

        public static IEnumerable<object[]> All() => Challenges.ALL.Select(c => new object[] { c.id });

        [Theory]
        [MemberData(nameof(All))]
        public void EachStartsAsItSays(string id)
        {
            var d = Challenges.ById(id);
            var n = Start(id);
            var s = n.Active.state;
            Assert.Equal(d.site, s.siteId);
            Assert.Equal(d.day, s.day);
            Assert.Equal((d.day - 1) * DAY_SIM_SECONDS, s.time, 6);
            Assert.Equal(8, Format.HourOf(s.time), 6);
            Assert.Equal(d.cash, s.economy.cash);
            Assert.Equal(d.reputation, s.reputation);
            Assert.Equal(d.level, n.progress.level);
            Assert.False(s.tutorial.active);
            Assert.DoesNotContain(s.economy.ledger, e => e.label.StartsWith("Opened "));
            var run = n.progress.challenge;
            Assert.Equal(id, run.id);
            Assert.Equal(d.day, run.startDay);
            Assert.Equal(s.time + d.days * DAY_SIM_SECONDS, run.endsAt, 6);
            Assert.Equal(0, run.stars);
            Assert.False(run.over);
            Assert.Equal(3, d.stars.Length);
            Assert.True(d.stars[0] < d.stars[1] && d.stars[1] < d.stars[2]);
            // and it plays: an hour on, nothing broken
            for (int i = 0; i < 360 * 30; i++)
            {
                n.Tick();
                if (i % 60 == 0) n.DrainEffects();
            }
            Assert.Empty(Invariants.CheckInvariants(n.Active.state));
            Assert.False(n.GameOver);
        }

        [Fact(DisplayName = "unlocks rise with the list, and the first two are open from the start")]
        public void Unlocks()
        {
            Assert.Equal(0, Challenges.ALL[0].unlock);
            Assert.Equal(0, Challenges.ALL[1].unlock);
            for (int i = 1; i < Challenges.ALL.Count; i++) Assert.True(Challenges.ALL[i].unlock >= Challenges.ALL[i - 1].unlock);
            Assert.True(Challenges.ALL.Last().unlock <= Challenges.ALL.Count * 3 - 6);
        }

        [Fact(DisplayName = "stars come as the measure reaches each target, one notice each, and are never taken back")]
        public void Stars()
        {
            var n = Start("turnaround");
            var s = n.Active.state;
            var d = Challenges.ById("turnaround");
            var seen = new List<(string, int, double)>();
            Network.onChallenge = (id, st, best) => seen.Add((id, st, best));
            try
            {
                n.CheckChallenge();
                Assert.Equal(0, n.progress.challenge.stars);
                s.reputation = d.stars[1] + 0.5;
                n.CheckChallenge();
                Assert.Equal(2, n.progress.challenge.stars);
                Assert.Equal($"{d.title}: 2 stars", s.notifications[0].title);
                s.reputation = d.stars[0] - 5;
                n.CheckChallenge();
                Assert.Equal(2, n.progress.challenge.stars);
                Assert.Equal(d.stars[1] + 0.5, n.progress.challenge.best);
                Assert.False(n.progress.challenge.over);
                s.reputation = d.stars[2];
                n.CheckChallenge();
                Assert.True(n.progress.challenge.over);
                Assert.Equal($"{d.title} is over: 3 of 3 stars", s.notifications[0].title);
                Assert.Equal(new[] { ("turnaround", 2, d.stars[1] + 0.5), ("turnaround", 3, d.stars[2]), ("turnaround", 3, d.stars[2]) }, seen.ToArray());
            }
            finally
            {
                Network.onChallenge = null;
            }
        }

        [Fact(DisplayName = "time up ends it with the stars it has; play goes on")]
        public void TimeUp()
        {
            var n = Start("make-it-pay");
            var s = n.Active.state;
            var run = n.progress.challenge;
            s.economy.revenueToday += Challenges.ById("make-it-pay").stars[0] + s.economy.costsToday + s.economy.penaltiesToday;
            n.CheckChallenge();
            Assert.Equal(1, run.stars);
            s.time = run.endsAt;
            n.CheckChallenge();
            Assert.True(run.over);
            Assert.Equal(1, run.stars);
            Assert.StartsWith("Time is up", s.notifications[0].body);
            n.Tick();
            Assert.False(n.GameOver);
        }

        [Fact(DisplayName = "shipments on time count from the challenge's first day, every site, today included")]
        public void OnTimeMeasure()
        {
            var n = Start("peak-rush");
            var s = n.Active.state;
            var d = Challenges.ById("peak-rush");
            var run = n.progress.challenge;
            s.economy.days.Add(new DayRecord { day = d.day - 1, shipments = 50, late = 0 });
            s.economy.days.Add(new DayRecord { day = d.day, shipments = 40, late = 4 });
            s.day = d.day + 1;
            s.metrics.completedToday = 10;
            s.metrics.lateToday = 1;
            Assert.Equal(36 + 9, ChallengeSystem.Measure(d, run, n.States));
        }

        [Fact(DisplayName = "profit is the operating profit since the start: purchases and sales aside, every closed day and today")]
        public void ProfitMeasure()
        {
            var n = Start("cold-start");
            var s = n.Active.state;
            var d = Challenges.ById("cold-start");
            var run = n.progress.challenge;
            s.economy.revenueToday = 0;
            s.economy.costsToday = 0;
            s.economy.penaltiesToday = 0;
            Assert.Equal(0, ChallengeSystem.Measure(d, run, n.States));
            // a forklift sold back, an upgrade bought: money moved, not profit
            s.economy.cash += 9000;
            s.economy.cash -= 20000;
            Assert.Equal(0, ChallengeSystem.Measure(d, run, n.States));
            s.economy.days.Add(new DayRecord { day = d.day - 1, revenue = 99999 });
            s.economy.days.Add(new DayRecord { day = d.day, revenue = 12000, costs = 3000, penalties = 500 });
            s.day = d.day + 1;
            s.economy.revenueToday = 2000;
            s.economy.costsToday = 700;
            s.economy.penaltiesToday = 100;
            Assert.Equal(8500 + 1200, ChallengeSystem.Measure(d, run, n.States));
        }

        [Fact(DisplayName = "a challenge career earns no goals, daily target or achievements")]
        public void NoCareerRewards()
        {
            var n = Start("cold-start");
            double cash = n.Active.state.economy.cash;
            for (int i = 0; i < 30 * 30; i++) n.Tick();
            n.CheckGoals();
            n.CheckDaily();
            n.CheckAchievements();
            Assert.Null(n.progress.daily);
            Assert.Null(n.progress.achievements);
            Assert.DoesNotContain(n.Active.state.economy.ledger, e => e.label.StartsWith("Goal: "));
            Assert.NotNull(n.progress.challenge);
        }

        [Fact(DisplayName = "a challenge saves and loads as itself")]
        public void Saves()
        {
            var n = Start("shoestring");
            Assert.Equal(Difficulty.demanding, n.progress.difficulty);
            var s = n.Active.state;
            var back = Save.SaveSystem.RestoreSave(Save.SaveSystem.Serialize(Save.SaveSystem.MakeSaveFile(s, new Newtonsoft.Json.Linq.JObject())));
            var n2 = new Network(new List<GameState> { back.state });
            Assert.Equal("shoestring", n2.progress.challenge.id);
            Assert.Equal(n.progress.challenge.endsAt, n2.progress.challenge.endsAt);
            Assert.Equal(n.progress.challenge.startCash, n2.progress.challenge.startCash);
            Assert.Equal(Difficulty.demanding, n2.progress.difficulty);
        }

        [Fact(DisplayName = "the view: the briefing, the targets with their stars, the time left")]
        public void View()
        {
            var n = Start("turnaround");
            var v = ElementsViews.Challenge(n.States, n.progress, n.Active.state);
            Assert.Equal("The turnaround", v.title);
            Assert.Equal(3, v.targets.Count);
            Assert.Equal("★ reputation 85", v.targets[0].text);
            Assert.StartsWith("3 days 0 h left", v.left);
            Assert.Equal("reputation 45", v.now);
            Assert.Null(ElementsViews.Challenge(n.States, new Progress(), n.Active.state));
        }
    }
}
