using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using Xunit;
using static WareFlow.Sim.Config.Daily;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/daily.test.ts: the daily target (config/daily), set and judged by the network.</summary>
    public class DailyTests
    {
        static Network Career(bool tutorial = false) =>
            new Network(new List<GameState> { InitialState.CreateInitialState(new NewGameOptions { tutorial = tutorial, seed = 20481, unit = true }) });

        static DayRecord Record(int day, int shipments, int late, double net = 0) =>
            new DayRecord { day = day, revenue = Math.Max(0, net), costs = Math.Max(0, -net), penalties = 0, shipments = shipments, late = late, delays = new Dictionary<DelayCause, double>() };

        /// <summary>Midnight at every site: the day's record goes on the books and the new day starts.</summary>
        static void CloseDay(Network n, int shipments, int late, double net = 0)
        {
            foreach (var s in n.States)
            {
                s.economy.days.Add(Record(s.day, shipments, late, net));
                s.day += 1;
                s.metrics.completedToday = 0;
                s.metrics.lateToday = 0;
            }
        }

        static DailyProgressInfo P(int shipments, int late, double net = 0) => new DailyProgressInfo { shipments = shipments, late = late, net = net };

        [Fact(DisplayName = "the first target is set once the guided shift is over, for the hours left in the day")]
        public void TheFirstTargetIsSetOnceTheGuidedShiftIsOverForTheHoursLeftInTheDay()
        {
            var guided = Career(true);
            guided.CheckDaily();
            Assert.Null(guided.progress.daily); // no target while the guided shift runs
            var n = Career();
            n.CheckDaily();
            var d = n.progress.daily;
            Assert.NotNull(d); // a quick start gets one straight away
            Assert.Equal(1, d.day);
            Assert.Equal(0, d.streak);
            // 08:00: two thirds of the day are left
            double whole = JsMath.Round(BookedShipments(n.States) * DAILY.share);
            Assert.Equal(JsMath.Round(BookedShipments(n.States) * DAILY.share * (16.0 / 24)), d.shipments);
            Assert.True(d.shipments < whole);
            Assert.Equal(DAILY.onTime, d.onTime);
            Assert.True(d.reward > 0 && d.reward % 50 == 0);
        }

        [Fact(DisplayName = "a day met pays its reward and XP and builds a streak that raises the next reward; a missed day starts again")]
        public void ADayMetPaysItsRewardAndXpAndBuildsAStreak()
        {
            var n = Career();
            n.CheckDaily();
            var s = n.Active.state;
            var first = n.progress.daily;
            double cash = s.economy.cash;
            double xp = n.progress.xp;
            CloseDay(n, first.shipments, 0);
            n.CheckDaily();
            Assert.Equal(cash + first.reward, s.economy.cash);
            Assert.Equal(xp + DAILY.xp, n.progress.xp);
            Assert.True(s.notifications.Any(x => x.title == "Day 1 target met"));
            Assert.True(s.economy.ledger.Any(e => e.label == "Day 1 target" && e.amount == first.reward));
            var second = n.progress.daily;
            Assert.Equal(2, second.day);
            Assert.Equal(1, second.streak);
            Assert.Equal(1, second.best);
            // a whole day's target now, a punctual one (the kinds go in turn), with the streak's bonus on the reward
            Assert.Equal(DailyKind.punctual, KindOf(second));
            Assert.Equal(DAILY.punctualOnTime, second.onTime);
            // (this test moves the day on without the clock, so the hours left are those of the clock)
            double @base = JsMath.Round(BookedShipments(n.States) * DAILY.share * ((24 - Format.HourOf(s.time)) / 24));
            Assert.Equal(JsMath.Round(@base * DAILY.punctualShare), second.shipments);
            Assert.Equal(JsMath.Round((@base * DAILY.perShipment * 1.25 * StreakMultiplier(1)) / 50) * 50, second.reward);
            Assert.Matches(new Regex(@"Today: punctual day\.$"), s.notifications.FindFirst(x => x.title == "Day 1 target met").body); // the notice says what today asks for
            // judged once: a second check on the same day pays nothing more
            double after = s.economy.cash;
            n.CheckDaily();
            Assert.Equal(after, s.economy.cash);
            // too many late: missed, the streak starts again but the best is kept
            CloseDay(n, second.shipments, (int)Math.Ceiling(second.shipments * 0.5));
            n.CheckDaily();
            Assert.Equal(after, s.economy.cash);
            Assert.True(s.notifications.Any(x => x.title == "Day 2 target missed"));
            Assert.Equal(0, n.progress.daily.streak);
            Assert.Equal(1, n.progress.daily.best);
        }

        [Fact(DisplayName = "more clients make a bigger target and a bigger reward")]
        public void MoreClientsMakeABiggerTargetAndABiggerReward()
        {
            var n = Career();
            var states = n.States;
            var small = MakeDailyTarget(states, 2, 24, 0, 0, DailyKind.shipments);
            var s = n.Active.state;
            var c = s.contracts.active.Values[0];
            // { ...c, id: 'CT-999', client: 'Extra client' }: a shallow copy, sharing c's terms and record
            var extra = Group6Helpers.ShallowCopy(c);
            extra.id = "CT-999";
            extra.client = "Extra client";
            s.contracts.active["CT-999"] = extra;
            var big = MakeDailyTarget(states, 2, 24, 0, 0, DailyKind.shipments);
            Assert.True(big.shipments > small.shipments && big.reward > small.reward);
            Assert.True(DailyMet(big, P(big.shipments, (int)Math.Floor(big.shipments * (1 - DAILY.onTime)))));
            Assert.False(DailyMet(big, P(big.shipments - 1, 0)));
            Assert.Equal(StreakMultiplier(DAILY.streakCap), StreakMultiplier(10)); // the bonus stops growing
        }

        [Fact(DisplayName = "the target survives a save, and one that does not read right is set afresh")]
        public void TheTargetSurvivesASaveAndOneThatDoesNotReadRightIsSetAfresh()
        {
            var n = Career();
            n.CheckDaily();
            var d = n.progress.daily;
            var file = JObject.Parse(SaveSystem.Serialize(SaveSystem.MakeSaveFile(n.Active.state, new JObject())));
            var back = new Network(new List<GameState> { SaveSystem.RestoreSave(file).state });
            Assert.Equal(Harness.Stringify(d), Harness.Stringify(back.progress.daily));
            file["state"]["progress"]["daily"] = new JObject { ["day"] = "today" };
            var broken = new Network(new List<GameState> { SaveSystem.RestoreSave(file).state });
            Assert.Null(broken.progress.daily);
            Assert.Equal(2, ReadDaily(new JObject { ["day"] = 1, ["shipments"] = 9, ["onTime"] = 0.9, ["reward"] = 300, ["streak"] = 0, ["best"] = 2 })?.best);
            broken.CheckDaily();
            Assert.NotNull(broken.progress.daily);
        }

        [Fact(DisplayName = "each day asks for something different, in turn: shipments, a punctual day, then a profit day")]
        public void EachDayAsksForSomethingDifferentInTurn()
        {
            // the C# game (2.3) adds a clean day and a takings day after the original three: days 1 to 3 are as they were
            Assert.Equal(
                new[] { DailyKind.shipments, DailyKind.punctual, DailyKind.profit, DailyKind.clean, DailyKind.revenue, DailyKind.shipments, DailyKind.punctual, DailyKind.profit },
                new[] { 1, 2, 3, 4, 5, 6, 7, 8 }.Map(day => DailyKindOf(day)));
            Assert.Equal(new[] { DailyKind.shipments, DailyKind.punctual, DailyKind.profit, DailyKind.clean, DailyKind.revenue }, DAILY_KINDS);
            var n = Career();
            var states = n.States;
            var ship = MakeDailyTarget(states, 6, 24, 0, 0);
            var punctual = MakeDailyTarget(states, 7, 24, 0, 0);
            var profit = MakeDailyTarget(states, 8, 24, 0, 0);
            Assert.Equal(DailyKind.shipments, KindOf(ship));
            // a punctual day asks for fewer shipments, nearly all on time, and pays more
            Assert.True(punctual.shipments < ship.shipments);
            Assert.Equal(DAILY.punctualOnTime, punctual.onTime);
            Assert.True(punctual.reward > ship.reward);
            Assert.True(DailyMet(punctual, P(100, 3)));
            Assert.False(DailyMet(punctual, P(100, 4))); // 96% on time is not enough
            // a profit day asks for a net result from what the clients pay, and nothing about shipments
            Assert.Equal(JsMath.Round((BookedValue(states) * DAILY.profitShare) / 250) * 250, profit.net);
            Assert.True(profit.reward > ship.reward);
            Assert.True(DailyMet(profit, P(0, 9, profit.net.Value)));
            Assert.False(DailyMet(profit, P(500, 0, profit.net.Value - 1)));
        }

        [Fact(DisplayName = "a profit day is judged by the day’s net result, live and from the record after midnight")]
        public void AProfitDayIsJudgedByTheDaysNetResultLiveAndFromTheRecordAfterMidnight()
        {
            var n = Career();
            var s = n.Active.state;
            n.progress.daily = MakeDailyTarget(n.States, s.day, 16, 2, 2, DailyKind.profit);
            double goal = n.progress.daily.net.Value;
            s.economy.revenueToday = goal + 500;
            s.economy.costsToday = 400;
            s.economy.penaltiesToday = 50;
            Assert.Equal(goal + 50, DailyProgress(n.States, s.day).net); // live: revenue less costs and penalties
            double cash = s.economy.cash;
            double reward = n.progress.daily.reward;
            CloseDay(n, 0, 0, goal + 50);
            n.CheckDaily();
            Assert.Equal(cash + reward, s.economy.cash); // met: the reward is paid
            Assert.Equal(3, n.progress.daily.streak);
            var met = s.notifications.FindFirst(x => x.title == "Day 1 target met");
            Assert.Matches(new Regex("net against"), met.body);
            // the next profit day missed by a dollar
            n.progress.daily = MakeDailyTarget(n.States, s.day, 24, 3, 3, DailyKind.profit);
            double next = n.progress.daily.net.Value;
            CloseDay(n, 80, 0, next - 1);
            n.CheckDaily();
            var missed = s.notifications.FindFirst(x => x.title == $"Day {s.day - 1} target missed");
            Assert.Matches(new Regex(@"net of the \$[\d,]+ needed\. The 3-day streak starts again\."), missed.body);
            Assert.Equal(0, n.progress.daily.streak);
        }

        [Fact(DisplayName = "a target from before kinds asks for shipments; one with a kind that does not read right is set afresh")]
        public void ATargetFromBeforeKindsAsksForShipments()
        {
            var old = ReadDaily(new JObject { ["day"] = 3, ["shipments"] = 40, ["onTime"] = 0.9, ["reward"] = 1200, ["streak"] = 1, ["best"] = 2 });
            Assert.Null(old.kind);
            Assert.Equal(DailyKind.shipments, KindOf(old));
            Assert.True(DailyMet(old, P(40, 4)));
            Assert.Null(ReadDaily(new JObject { ["day"] = 3, ["kind"] = "gold", ["shipments"] = 40, ["onTime"] = 0.9, ["reward"] = 1200, ["streak"] = 1, ["best"] = 2 }));
            Assert.Null(ReadDaily(new JObject { ["day"] = 3, ["kind"] = "profit", ["shipments"] = 0, ["onTime"] = 0, ["reward"] = 1200, ["streak"] = 1, ["best"] = 2 })); // a profit day needs its net
            Assert.Equal(5000, ReadDaily(new JObject { ["day"] = 3, ["kind"] = "profit", ["shipments"] = 0, ["onTime"] = 0, ["net"] = 5000, ["reward"] = 1200, ["streak"] = 1, ["best"] = 2 })?.net);
        }
    }
}
