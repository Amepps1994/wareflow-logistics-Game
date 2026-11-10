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
    /// The trade league (round 3, new game elements): rivals made from the career's seed alone, a month's table and
    /// places, prizes booked as rewards, trophies, the quarterly awards, and nothing written before a month has closed.
    /// </summary>
    public class LeagueTests
    {
        static Network Career(int seed = 20481)
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed, unit = true });
            return new Network(new List<GameState> { st });
        }

        /// <summary>Put the network at 00:30 on `day` with day records for the days before it (shipments and late a day).</summary>
        static void At(Network n, int day, int shipments, int late, int fromDay = 1)
        {
            var s = n.Active.state;
            s.day = day;
            s.time = (day - 1) * DAY_SIM_SECONDS - Format.SimSecondsFromGameMinutes(7.5 * 60);
            s.economy.days.Clear();
            for (int d = System.Math.Max(fromDay, day - 14); d < day; d++) s.economy.days.Add(new DayRecord { day = d, shipments = shipments, late = late });
            s.metrics.completedToday = 0;
            s.metrics.lateToday = 0;
        }

        [Fact(DisplayName = "the hash is the same every time, in [0, 1), and spread out")]
        public void Hash()
        {
            var xs = new List<double>();
            for (int i = 0; i < 2000; i++) xs.Add(LeagueSystem.Hash01(20481, i, i % 7, 3));
            Assert.All(xs, x => Assert.InRange(x, 0, 0.9999999999));
            Assert.Equal(xs[17], LeagueSystem.Hash01(20481, 17, 17 % 7, 3));
            Assert.InRange(xs.Average(), 0.45, 0.55);
            Assert.InRange(xs.Count(x => x < 0.1), 150, 250);
        }

        [Fact(DisplayName = "a rival's month: the same for the same seed, within its bounds, and different for another seed")]
        public void RivalMonths()
        {
            for (int div = 0; div < League.DIVISIONS.Length; div++)
                for (int r = 0; r < 4; r++)
                    for (int m = 0; m < 12; m++)
                    {
                        var a = LeagueSystem.RivalMonth(20481, div, r, m);
                        var b = LeagueSystem.RivalMonth(20481, div, r, m);
                        Assert.Equal(Json.Stringify(a), Json.Stringify(b));
                        Assert.InRange(a.OnTimeShare, 0.55, 1);
                        Assert.InRange(a.reputation, 30, 99);
                        Assert.InRange(a.accidents, 0, 4);
                        Assert.True(a.shipments > 0);
                    }
            var x = Enumerable.Range(0, 12).Select(m => LeagueSystem.RivalMonth(1, 1, 0, m).Score).ToList();
            var y = Enumerable.Range(0, 12).Select(m => LeagueSystem.RivalMonth(2, 1, 0, m).Score).ToList();
            Assert.NotEqual(x, y);
        }

        [Fact(DisplayName = "the score: 50 for all on time, 25 at reputation 100, 10 for no accidents, 15 for the division's volume")]
        public void Score()
        {
            Assert.Equal(100, League.Score(100, 0, 100, 0, 1));
            Assert.Equal(47.5 + 22.5 + 10 + 15, League.Score(100, 5, 90, 0, 1));
            Assert.Equal(47.5 + 22.5 + 5 + 7.5, League.Score(100, 5, 90, 2, 0.5));
            Assert.Equal(47.5 + 22.5, League.Score(100, 5, 90, 9, 0));
            Assert.Equal(0 + 17.5 + 10, League.Score(0, 0, 70, 0, 0));
            // the volume: the division's month, or its pace while the month runs (from a day in)
            Assert.Equal(0.5, League.Volume(160, 0));
            Assert.Equal(1, League.Volume(900, 0));
            Assert.Equal(1, League.Volume(160, 0, 0.5));
            Assert.Equal(League.Volume(10, 0, 1.0 / 7), League.Volume(10, 0, 0.01));
        }

        [Fact(DisplayName = "a quiet month of a few shipments, all on time, does not top a table of busier rivals")]
        public void QuietMonth()
        {
            var quiet = new LeagueFigures { shipments = 40, late = 0, reputation = 80, accidents = 0 };
            var rows = LeagueSystem.Table(20481, 1, 0, 1, quiet, "Us");
            Assert.True(LeagueSystem.PlaceOf(rows, true) > 1);
            var busy = new LeagueFigures { shipments = 1000, late = 30, reputation = 88, accidents = 0 };
            rows = LeagueSystem.Table(20481, 1, 0, 1, busy, "Us");
            Assert.Equal(1, LeagueSystem.PlaceOf(rows, true));
        }

        [Fact(DisplayName = "the table: best first, the company among the rivals, last and unplaced with too few shipments")]
        public void Table()
        {
            var good = new LeagueFigures { shipments = 300, late = 3, reputation = 95, accidents = 0 };
            var rows = LeagueSystem.Table(20481, 0, 0, 1, good, "Us");
            Assert.Equal(5, rows.Count);
            Assert.True(rows[0].you);
            Assert.Equal(1, LeagueSystem.PlaceOf(rows, true));
            for (int i = 1; i < rows.Count; i++) Assert.True(rows[i - 1].score >= rows[i].score);
            var few = new LeagueFigures { shipments = 4, late = 0, reputation = 99, accidents = 0 };
            rows = LeagueSystem.Table(20481, 0, 0, 1, few, "Us");
            Assert.True(rows[4].you);
            Assert.Equal(0, LeagueSystem.PlaceOf(rows, LeagueSystem.Ranked(few)));
        }

        [Fact(DisplayName = "nothing is written before the first month closes; on day 8 October is scored, paid and kept, once")]
        public void MonthCloses()
        {
            var n = Career();
            At(n, 7, 40, 1);
            n.CheckLeague();
            Assert.Null(n.progress.league);
            At(n, 8, 40, 1);
            var s = n.Active.state;
            double cash = s.economy.cash;
            n.CheckLeague();
            var lg = n.progress.league;
            Assert.NotNull(lg);
            Assert.Equal(0, lg.closed);
            var m = Assert.Single(lg.months);
            Assert.Equal(0, m.division);
            var you = m.rows.Single(r => r.you == true);
            Assert.Equal(7 * 40, you.shipments);
            Assert.Equal(7, you.late);
            Assert.Equal(LeagueSystem.COMPANY, you.name);
            Assert.InRange(m.place, 1, 5);
            Assert.Equal(m.place <= 3 ? League.DIVISIONS[0].prizes[m.place - 1] : 0, m.prize);
            Assert.Equal(cash + m.prize, s.economy.cash);
            Assert.StartsWith("October league: ", s.notifications[0].title);
            Assert.Equal(NotificationLink.company, s.notifications[0].link);
            if (m.prize > 0)
            {
                var row = s.economy.ledger.Last();
                Assert.StartsWith(LeagueSystem.PRIZE, row.label);
                Assert.True(FinanceViews.IsReward(row));
            }
            Assert.Equal(m.place == 1 ? 1 : 0, lg.trophies.Count);
            // closed once
            int notices = s.notifications.Count;
            n.CheckLeague();
            Assert.Single(lg.months);
            Assert.Equal(notices, s.notifications.Count);
        }

        [Fact(DisplayName = "a company far ahead of its rivals wins the month: a trophy and the first prize")]
        public void AWin()
        {
            var n = Career();
            n.Active.state.reputation = 99;
            n.Spread(n.Active.state);
            At(n, 8, 60, 0);
            n.CheckLeague();
            var lg = n.progress.league;
            Assert.Equal(1, lg.months[0].place);
            Assert.Equal(1, lg.months[0].rows[0].volume);
            var t = Assert.Single(lg.trophies);
            Assert.Equal("league", t.kind);
            Assert.Equal("Southfield & District League, October", t.title);
            Assert.Equal(League.DIVISIONS[0].prizes[0], t.prize);
        }

        [Fact(DisplayName = "too few shipments: the month is kept, not ranked, no prize")]
        public void NotRanked()
        {
            var n = Career();
            At(n, 8, 2, 0);
            double cash = n.Active.state.economy.cash;
            n.CheckLeague();
            Assert.Equal(0, n.progress.league.months[0].place);
            Assert.Equal(cash, n.Active.state.economy.cash);
            Assert.Equal("October league: not ranked", n.Active.state.notifications[0].title);
        }

        [Fact(DisplayName = "after December the trade awards: each one the company wins pays and is a trophy; rivals win the rest")]
        public void Awards()
        {
            var n = Career();
            n.Active.state.reputation = 99;
            n.Spread(n.Active.state);
            for (int month = 0; month < 3; month++)
            {
                At(n, League.FirstDay(month + 1), 80 + 10 * month, 0, League.FirstDay(month));
                n.CheckLeague();
            }
            var lg = n.progress.league;
            Assert.Equal(2, lg.closed);
            Assert.Equal(3, lg.months.Count);
            var s = n.Active.state;
            Assert.StartsWith("Trade awards, October to December: ", s.notifications[0].title);
            // a perfect company: best score, best on-time share and no accidents; most improved may go to a rival
            Assert.Contains(lg.trophies, t => t.kind == "operator");
            Assert.Contains(lg.trophies, t => t.kind == "on-time");
            Assert.Contains(lg.trophies, t => t.kind == "safety");
            var awards = LeagueSystem.Awards(LeagueSystem.SeedOf(n.States), lg, 2, LeagueSystem.COMPANY);
            Assert.Equal(League.AWARDS.Length, awards.Count);
            Assert.All(awards.Where(a => !a.you), a => Assert.Contains(League.DIVISIONS[0].rivals, r => r.name == a.winner));
            Assert.Equal(awards.Count(a => a.you), lg.trophies.Count(t => t.kind != "league"));
            Assert.All(s.economy.ledger.Where(x => x.label.StartsWith(LeagueSystem.PRIZE)), x => Assert.True(FinanceViews.IsReward(x)));
        }

        [Fact(DisplayName = "the division follows the network level month by month (a level-up is a promotion for the next month), and a challenge career has no league")]
        public void Divisions()
        {
            Assert.Equal(0, League.DivisionOf(1));
            Assert.Equal(1, League.DivisionOf(2));
            Assert.Equal(1, League.DivisionOf(3));
            Assert.Equal(2, League.DivisionOf(4));
            // a career's first month is the local league's, whatever the level reached in it
            var n = Career();
            n.progress.level = 3;
            Assert.Equal(0, LeagueSystem.DivisionNow(n.progress, 0));
            At(n, 8, 40, 0);
            n.CheckLeague();
            Assert.Equal(0, n.progress.league.months[0].division);
            Assert.Equal(1, n.progress.league.division);
            Assert.Contains(n.Active.state.notifications, x => x.title == "Promoted to the Regional Logistics League");
            // a career from before the league, first closing a later month, plays at its level
            var old = Career();
            old.progress.level = 3;
            Assert.Equal(1, LeagueSystem.DivisionNow(old.progress, 3));
            // a level-up during November: November stays in the Regional league, December is the National one
            n.progress.level = 4;
            Assert.Equal(1, LeagueSystem.DivisionNow(n.progress, 1));
            Assert.Contains("Promoted", ElementsViews.League(n.States, n.progress, n.Active.state).standing);
            At(n, 15, 40, 0, 8);
            n.CheckLeague();
            Assert.Equal(1, n.progress.league.months[1].division);
            Assert.Equal(2, n.progress.league.division);
            Assert.Contains(n.Active.state.notifications, x => x.title == "Promoted to the National Logistics League");
            var c = new Network(new List<GameState> { ChallengeSystem.Create(Challenges.ById("turnaround"), 7) });
            At(c, 8, 40, 0);
            c.CheckLeague();
            Assert.Null(c.progress.league);
            Assert.NotNull(ElementsViews.League(c.States, c.progress, c.Active.state).closed);
        }

        [Fact(DisplayName = "the view: the month so far, where the company stands, what the places pay")]
        public void View()
        {
            var n = Career();
            At(n, 3, 30, 1);
            var v = ElementsViews.League(n.States, n.progress, n.Active.state);
            Assert.Null(v.closed);
            Assert.Equal("Southfield & District League", v.division);
            Assert.Equal("October", v.month);
            Assert.StartsWith("Day 3 of 7 of October", v.when);
            Assert.Equal(5, v.rows.Count);
            Assert.Single(v.rows, r => r.you);
            Assert.NotNull(v.standing);
            Assert.Contains("$2,500", v.prizes);
            Assert.Contains("October to December", v.awards);
        }
    }
}
