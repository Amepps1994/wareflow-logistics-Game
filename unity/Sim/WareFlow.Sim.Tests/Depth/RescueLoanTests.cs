using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth
{
    /// <summary>
    /// The opt-in rescue loan, off by default (the 2.3 plan, phase 2 item 5, the terms Andrew took): a Settings switch;
    /// offered once a career, the first time cash crosses the credit line; enough to get back above zero; repaid from each
    /// day's takings.
    /// </summary>
    public class RescueLoanTests
    {
        static Network Fresh(bool rescue)
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            Quiet(st);
            var n = new Network(new List<GameState> { st }) { rescueLoan = rescue };
            return n;
        }

        static void Overdraw(Network n, double cash)
        {
            n.Active.state.economy.cash = cash;
            n.Spread(n.Active.state);
        }

        [Fact(DisplayName = "with Rescue loan off, falling below the credit line ends the career as it always has")]
        public void OffEndsTheCareer()
        {
            var n = Fresh(false);
            Overdraw(n, CREDIT_LIMIT - 500);
            n.Tick();
            Assert.True(n.GameOver);
            Assert.Null(n.progress.loan);
            Assert.Equal("Credit line exhausted", n.Active.state.notifications[0].title);
            Assert.DoesNotContain("rescue", n.Active.state.notifications[0].body);
        }

        [Fact(DisplayName = "with it on, the first fall below the line brings the bank's loan: enough to get back above zero, owed with its charge")]
        public void OnLendsOnce()
        {
            var n = Fresh(true);
            Overdraw(n, CREDIT_LIMIT - 500);
            n.Tick();
            var s = n.Active.state;
            Assert.False(n.GameOver);
            var loan = n.progress.loan;
            Assert.NotNull(loan);
            Assert.Equal(0, loan.amount % LOAN.step);
            Assert.True(s.economy.cash >= LOAN.cushion, $"cash {s.economy.cash}");
            Assert.True(s.economy.cash < LOAN.cushion + LOAN.step + 100, $"cash {s.economy.cash}");
            Assert.Equal(JsMath.Round(loan.amount * (1 + LOAN.fee)), loan.total);
            Assert.Equal(loan.total, loan.owed);
            Assert.Equal(s.day, loan.day);
            Assert.Contains(s.notifications, x => x.title == "The bank's rescue loan" && x.severity == NotificationSeverity.critical);
            Assert.Contains(s.economy.ledger, l => l.kind == LedgerKind.loan && l.amount == loan.amount);
            // money moved, not earned: the day's revenue and costs are as they were
            Assert.True(s.economy.revenueToday < loan.amount);
            // below the line again: no second rescue
            Overdraw(n, CREDIT_LIMIT - 10);
            n.Tick();
            Assert.True(n.GameOver);
            Assert.Contains("already used once", s.notifications[0].body);
        }

        [Fact(DisplayName = "the loan is repaid from a quarter of each closed day's takings across the company, never taking the account below zero")]
        public void RepaidFromTheTakings()
        {
            var n = Fresh(true);
            var s = n.Active.state;
            n.progress.loan = new RescueLoan { day = 3, amount = 10000, total = 11000, owed = 11000, repaidThrough = 2 };
            s.day = 5;
            s.economy.days.Add(new DayRecord { day = 3, revenue = 8000 });
            s.economy.days.Add(new DayRecord { day = 4, revenue = 12000 });
            s.economy.cash = 20000;
            n.Spread(s);
            n.CheckLoan();
            Assert.Equal(6000, n.progress.loan.owed);
            Assert.Equal(4, n.progress.loan.repaidThrough);
            Assert.Equal(15000, s.economy.cash);
            Assert.Equal("Rescue loan repayment", s.notifications[0].title);
            Assert.Contains(s.economy.ledger, l => l.kind == LedgerKind.loan && l.amount == -5000);
            // the next day closed big, but only 2,000 is in hand: the bank takes no more than that
            s.day = 6;
            s.economy.days.Add(new DayRecord { day = 5, revenue = 40000 });
            s.economy.cash = 2000.6;
            n.Spread(s);
            n.CheckLoan();
            Assert.Equal(4000, n.progress.loan.owed);
            Assert.Equal(0.6, s.economy.cash, 6);
            // a day in hand clears it
            s.day = 7;
            s.economy.days.Add(new DayRecord { day = 6, revenue = 30000 });
            s.economy.cash = 9000;
            n.Spread(s);
            n.CheckLoan();
            Assert.Equal(0, n.progress.loan.owed);
            Assert.Equal(5000, s.economy.cash);
            Assert.Equal("Rescue loan repaid", s.notifications[0].title);
            // nothing more is taken
            s.day = 8;
            s.economy.days.Add(new DayRecord { day = 7, revenue = 30000 });
            n.CheckLoan();
            Assert.Equal(5000, s.economy.cash);
        }

        [Fact(DisplayName = "the loan is kept in the career's save; the switch is the player's setting and never saved")]
        public void SavedWithTheCareer()
        {
            var n = Fresh(true);
            Overdraw(n, CREDIT_LIMIT - 500);
            n.Tick();
            var text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(n.Active.state, null));
            Assert.DoesNotContain("rescueLoanOn", text);
            var back = new Network(new List<GameState> { SaveSystem.RestoreSave(text).state });
            Assert.False(back.rescueLoan);
            Assert.Equal(n.progress.loan.owed, back.progress.loan.owed);
            Assert.Equal(n.progress.loan.amount, back.progress.loan.amount);
            // a career saved before the loan has none
            var old = Fresh(false);
            Assert.DoesNotContain("\"loan\"", SaveSystem.Serialize(SaveSystem.MakeSaveFile(old.Active.state, null)));
        }

        [Fact(DisplayName = "with the loan on and unused, the credit warning says the bank steps in instead of the end")]
        public void CreditWarningNamesTheLoan()
        {
            var n = Fresh(true);
            Overdraw(n, -100);
            n.CheckCredit();
            Assert.Contains("where the rescue loan (Settings) steps in, once a career", n.Active.state.notifications[0].body);
            var m = Fresh(false);
            Overdraw(m, -100);
            m.CheckCredit();
            Assert.Contains("which ends the career", m.Active.state.notifications[0].body);
        }
    }
}
