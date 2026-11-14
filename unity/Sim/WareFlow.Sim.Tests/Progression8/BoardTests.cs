using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;

namespace WareFlow.Sim.Tests.Progression8
{
    /// <summary>
    /// The board's monthly targets (round 8, levels and progression: Config/Board, Systems/BoardSystem,
    /// Network.CheckBoard): nothing in the career's first month, three targets one of each sort as the second begins, sized
    /// from the month before; a target paid the moment it is met, the bonus for all three, the month judged and kept once
    /// it is over; none in a challenge.
    /// </summary>
    public class BoardTests
    {
        /// <summary>A career with its site's clock moved to `day` (the network's checks read the day and the time), and records for days before it.</summary>
        internal static Network Career(int day, int shipmentsADay = 30, double revenueADay = 20000, double xpADay = 4000, int level = 3)
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            st.economy.cash = 100000;
            var n = new Network(new List<GameState> { st });
            n.progress.level = level;
            n.progress.xp = Levels.LevelXp(level);
            MoveTo(n, day, shipmentsADay, revenueADay, xpADay);
            return n;
        }

        internal static void MoveTo(Network n, int day, int shipmentsADay = 30, double revenueADay = 20000, double xpADay = 4000)
        {
            var s = n.Active.state;
            s.time = Board.DayStart(day) + Balance.DAY_SIM_SECONDS / 24;
            s.day = day;
            s.economy.days.RemoveAll(d => d.day >= day);
            for (int d = 1; d < day; d++)
                if (!s.economy.days.Exists(r => r.day == d))
                    s.economy.days.Add(new DayRecord { day = d, shipments = shipmentsADay, late = shipmentsADay / 10, revenue = revenueADay, costs = revenueADay * 0.6, penalties = revenueADay * 0.02, xp = xpADay });
            s.metrics.completedToday = 0;
            s.metrics.lateToday = 0;
            s.metrics.xpToday = 0;
            s.economy.revenueToday = 0;
            s.economy.costsToday = 0;
            s.economy.penaltiesToday = 0;
            // the day's target already judged for the day before (CheckDaily sets the new day's)
            n.progress.daily = Daily.MakeDailyTarget(n.States, day, 24, 0, 0);
        }

        [Fact(DisplayName = "the first month has no board; the second begins with three targets, one of each sort, and a notice")]
        public void SecondMonthSetsThree()
        {
            var n = Career(5);
            n.CheckBoard();
            Assert.Null(n.progress.board);
            MoveTo(n, League.FirstDay(Board.FIRST_MONTH));
            n.CheckBoard();
            var m = n.progress.board.current;
            Assert.NotNull(m);
            Assert.Equal(Board.FIRST_MONTH, m.month);
            Assert.Equal(8, m.fromDay);
            Assert.Equal(14, m.toDay);
            Assert.Null(m.late);
            Assert.Equal(3, m.targets.Count);
            Assert.Contains(m.targets[0].kind, Board.VOLUME);
            Assert.Contains(m.targets[1].kind, Board.SERVICE);
            Assert.Contains(m.targets[2].kind, Board.GROWTH);
            var s = n.Active.state;
            Assert.Contains(s.notifications, x => x.title == $"{League.MonthName(Board.FIRST_MONTH)}: the board's targets" && x.body.Contains("This month:"));
            // set once: a second check the same month changes nothing
            n.CheckBoard();
            Assert.Same(m, n.progress.board.current);
            Assert.Equal(1, s.notifications.Count(x => x.title.EndsWith("the board's targets", System.StringComparison.Ordinal)));
        }

        [Fact(DisplayName = "targets are sized from the month before: 5% more shipments, profit and XP, on time two points up, penalties and accidents cut")]
        public void Sizing()
        {
            var n = Career(8, shipmentsADay: 30, revenueADay: 20000, xpADay: 4000);
            var states = n.States;
            var last = BoardSystem.Figures(states, 1, 7);
            Assert.Equal(210, last.shipments);
            Assert.Equal(28000, last.xp);
            var p = n.progress;
            double now = n.Active.state.time;
            for (int seed = 0; seed < 30; seed++)
            {
                var m = BoardSystem.MakeMonth(states, p, 1, now, seed);
                foreach (var t in m.targets)
                {
                    switch (t.kind)
                    {
                        case BoardKind.shipments: Assert.Equal(220, t.target); break; // 210 x 1.05 = 220.5, to the nearest 5
                        case BoardKind.xp: Assert.Equal(29400, t.target); break;
                        case BoardKind.profit: Assert.Equal(krounded(last.net * 1.05), t.target); break;
                        case BoardKind.clean: Assert.Equal(0.02, t.target, 6); break; // 2% last month, cut a fifth, never under 2%
                        case BoardKind.safety: Assert.Equal(0, t.target); break; // no accident last month: none
                        case BoardKind.onTime: Assert.Equal(0.92, t.target, 6); Assert.Equal(126, t.min); break; // 90% last month
                        case BoardKind.reputation: Assert.Equal(System.Math.Min(99, System.Math.Floor(n.Active.state.reputation) + 3), t.target); break;
                        case BoardKind.sign: Assert.Equal(1, t.target); break; // two from level 4
                        case BoardKind.dailies: Assert.Equal(5, t.target); break;
                    }
                    // each pays 1.5% of the month's revenue ($140,000) and 3% of its XP
                    Assert.Equal(2000, t.cash);
                    Assert.Equal(850, t.xp);
                }
                Assert.Equal(2000, m.bonus);
            }
            static double krounded(double x) => JsMath.Round(x / 500) * 500;
        }

        [Fact(DisplayName = "the sorts rotate with the month, nothing random: the same career gets the same targets")]
        public void Deterministic()
        {
            var a = Career(8);
            var b = Career(8);
            var ka = BoardSystem.KindsFor(a.States, a.progress, 1, a.CareerSeed);
            var kb = BoardSystem.KindsFor(b.States, b.progress, 1, b.CareerSeed);
            Assert.Equal(ka, kb);
            var volumes = Enumerable.Range(1, 3).Select(m => BoardSystem.KindsFor(a.States, a.progress, m, 7)[0]).ToList();
            Assert.Equal(3, volumes.Distinct().Count());
            // no research project open and none in hand: never a research target; too little cash: never an investment one
            var s = a.Active.state;
            s.economy.cash = 0;
            a.Spread(s);
            for (int m = 1; m < 20; m++)
            {
                var k = BoardSystem.KindsFor(a.States, a.progress, m, 3);
                Assert.NotEqual(BoardKind.invest, k[2]);
            }
        }

        [Fact(DisplayName = "a target met pays its cash and XP at once, booked as a reward; all three bring the bonus")]
        public void PaidWhenMet()
        {
            var n = Career(8);
            n.CheckBoard();
            var m = n.progress.board.current;
            // make the month's three easy to check: shipments, reputation and a new client
            m.targets[0] = new BoardTarget { kind = BoardKind.shipments, target = 20, cash = 2000, xp = 850 };
            m.targets[1] = new BoardTarget { kind = BoardKind.reputation, target = 50, cash = 2000, xp = 850 };
            m.targets[2] = new BoardTarget { kind = BoardKind.dailies, target = 1, cash = 2000, xp = 850 };
            var s = n.Active.state;
            double cash = s.economy.cash, xp = n.progress.xp;
            s.metrics.completedToday = 25;
            n.CheckBoard();
            Assert.True(m.targets[0].met);
            Assert.True(m.targets[1].met); // reputation 72 is past 50
            Assert.False(m.targets[2].met);
            Assert.Equal(cash + 4000, s.economy.cash);
            Assert.Equal(xp + 1700, n.progress.xp);
            Assert.Contains(s.economy.ledger, e => e.label == "Board: Complete 20 shipments" && FinanceViews.IsReward(e));
            Assert.Contains(s.notifications, x => x.title == "Board target met: Complete 20 shipments");
            // a daily target met counts towards the third: all three, and the bonus
            BoardSystem.NoteDaily(n.progress, 8);
            n.CheckBoard();
            Assert.True(m.targets[2].met);
            Assert.Equal(cash + 6000 + m.bonus, s.economy.cash);
            Assert.Contains(s.notifications, x => x.title == "The board is delighted");
            Assert.Contains(s.economy.ledger, e => e.label == $"Board: {League.MonthName(1)} bonus" && FinanceViews.IsReward(e));
        }

        [Fact(DisplayName = "a month is judged once it is over and its last daily target judged: the verdict kept, the next month set in the same notice")]
        public void JudgedAndNextSet()
        {
            var n = Career(8);
            n.CheckBoard();
            var m = n.progress.board.current;
            m.targets[0] = new BoardTarget { kind = BoardKind.shipments, target = 20, cash = 2000, xp = 850 };
            m.targets[1] = new BoardTarget { kind = BoardKind.safety, target = 0, cash = 2000, xp = 850 };
            m.targets[2] = new BoardTarget { kind = BoardKind.dailies, target = 5, cash = 2000, xp = 850 };
            n.Active.state.metrics.completedToday = 25;
            n.CheckBoard();
            // the safety target waits for the month's end
            Assert.True(m.targets[0].met);
            Assert.False(m.targets[1].met);
            // the next month's first day, before its daily target has judged day 14: not yet
            MoveTo(n, 15);
            n.progress.daily = Daily.MakeDailyTarget(n.States, 14, 24, 0, 0);
            n.CheckBoard();
            Assert.Same(m, n.progress.board.current);
            n.progress.daily = Daily.MakeDailyTarget(n.States, 15, 24, 0, 0);
            n.CheckBoard();
            var b = n.progress.board;
            Assert.Equal(1, b.months);
            Assert.Single(b.history);
            Assert.Equal(2, b.history[0].met); // shipments and no accident; the dailies missed
            Assert.Equal(new[] { true, true, false }, b.history[0].hits);
            // the figures the verdict was given on: 30 shipments a day for a week, no accident, no daily target
            Assert.Equal(new double[] { 20, 0, 5 }, b.history[0].targets);
            Assert.Equal(new double[] { 210, 0, 0 }, b.history[0].values);
            Assert.Equal(0, b.good);
            Assert.Equal(2, b.current.month);
            var s = n.Active.state;
            Assert.Contains(s.notifications, x => x.title == $"{League.MonthName(2)}: the board's targets" && x.body.StartsWith($"{League.MonthName(1)}: the board is pleased, 2 of 3 met.", System.StringComparison.Ordinal));
            var v = BoardViews.View(n.States, n.progress);
            Assert.Equal(League.MonthName(2), v.month);
            Assert.Equal(3, v.rows.Count);
            Assert.Single(v.record);
            Assert.Equal("Pleased", v.record[0].verdict);
        }

        [Fact(DisplayName = "an accident in the month misses the safety target")]
        public void SafetyMissed()
        {
            var n = Career(8);
            n.CheckBoard();
            var m = n.progress.board.current;
            m.targets[1] = new BoardTarget { kind = BoardKind.safety, target = 0, cash = 2000, xp = 850 };
            n.Active.state.safety.accidents++;
            Assert.Equal(BoardTargetState.missed, BoardViews.View(n.States, n.progress).rows[1].state);
            MoveTo(n, 15);
            n.CheckBoard();
            Assert.False(n.progress.board.history[0].hits[1]);
        }

        [Fact(DisplayName = "a save from before the board, loaded mid-month, gets the month's targets cut to the days left")]
        public void LateMonth()
        {
            var n = Career(11);
            n.CheckBoard();
            var m = n.progress.board.current;
            Assert.True(m.late);
            Assert.Equal(8, m.fromDay);
            var full = BoardSystem.MakeMonth(n.States, n.progress, 1, Board.DayStart(8), n.CareerSeed);
            for (int i = 0; i < 3; i++)
                if (m.targets[i].kind == BoardKind.shipments || m.targets[i].kind == BoardKind.xp || m.targets[i].kind == BoardKind.profit)
                    Assert.True(m.targets[i].target < full.targets[i].target, $"{m.targets[i].kind} cut: {m.targets[i].target} < {full.targets[i].target}");
            Assert.Contains(n.Active.state.notifications, x => x.body.Contains("Set part-way through the month"));
        }

        [Fact(DisplayName = "no board in a challenge or during the guided shift")]
        public void NotInChallenge()
        {
            var n = Career(8);
            n.progress.challenge = new ChallengeRun { id = "turnaround" };
            n.CheckBoard();
            Assert.Null(n.progress.board);
            Assert.NotNull(BoardViews.View(n.States, n.progress).closed);
        }

        [Fact(DisplayName = "the board's record saves and loads; a career without it saves no board")]
        public void SavesAndLoads()
        {
            var n = Career(8);
            string before = SaveSystem.Serialize(SaveSystem.MakeSaveFile(n.Active.state, new JObject()));
            Assert.DoesNotContain("\"board\"", before);
            n.CheckBoard();
            string save = SaveSystem.Serialize(SaveSystem.MakeSaveFile(n.Active.state, new JObject()));
            var res = SaveSystem.RestoreSave(JToken.Parse(save));
            Assert.NotNull(res);
            var b = res.state.progress.board;
            Assert.NotNull(b?.current);
            Assert.Equal(n.progress.board.current.targets.Select(t => t.kind), b.current.targets.Select(t => t.kind));
            Assert.Equal(n.progress.board.current.targets.Select(t => t.target), b.current.targets.Select(t => t.target));
        }

        [Fact(DisplayName = "the five round 8 achievements: a good month, the board's favourite, Lead the nation, a hall of fame star, every perk")]
        public void Achievements()
        {
            string[] ids = { "board-month", "board-run", "nation", "hall-star", "all-perks" };
            Assert.Equal(ids, Config.Achievements.ACHIEVEMENTS.Skip(48).Select(a => a.id));
            var n = Career(8);
            var facts = Config.Achievements.AchievementFactsOf(n.States, n.progress);
            Assert.All(ids, id => Assert.False(Config.Achievements.ACHIEVEMENT_BY_ID[id].done(facts)));
            n.progress.board = new BoardState { good = 1, best = Board.FAVOURITE_RUN };
            n.progress.hallStars = 1;
            n.progress.perks = Perks.ALL.Select(p => p.id).ToList();
            n.progress.goals = Goals.NATION.Select(g => g.id).ToList();
            facts = Config.Achievements.AchievementFactsOf(n.States, n.progress);
            Assert.All(ids, id => Assert.True(Config.Achievements.ACHIEVEMENT_BY_ID[id].done(facts), id));
        }
    }
}
