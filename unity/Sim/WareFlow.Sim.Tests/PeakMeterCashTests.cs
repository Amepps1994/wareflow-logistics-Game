using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tools;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The peaks suite's cash check (Sim.Tools PeakMeter, Meter.Conservation): every dollar the company's cash moves is in
    /// some site's books. The 2.3 depth pass moves the cash four more ways outside the day's revenue and costs, each with a
    /// ledger line only: a forklift sold back, the rescue loan paid in and repaid, a career milestone and the yearly peak's
    /// bonus. The check counts them as the HUD's Finances lines do (FinanceViews.IsReward), so none reads as unbooked.
    /// </summary>
    public class PeakMeterCashTests
    {
        [Fact(DisplayName = "the peaks suite's cash check finds a forklift sold back, the rescue loan, a milestone and the peak bonus in the books")]
        public void EveryCashMoveIsInTheBooks()
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            Quiet(st);
            var n = new Network(new List<GameState> { st }) { rescueLoan = true };
            var s = n.Active.state;
            s.economy.cash = 100000;
            n.Spread(s);
            var sims = n.sites.Values.ToList();
            var m = new Meter();
            void Look()
            {
                n.Tick();
                m.Second(n.Active, sims);
            }
            Look();

            // a forklift bought, then sold back
            var cmd = new GameCommands(n.Active);
            Assert.True(cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            var f = s.forklifts.Values.OrderByDescending(x => int.Parse(x.id.Substring(3))).First();
            if (!string.IsNullOrEmpty(f.chargerId)) TaskSystem.LeaveCharger(s, f);
            f.status = ForkliftStatus.idle;
            var sold = cmd.SellForklift(f.id);
            Assert.True(sold.ok, sold.message);
            Look();

            // a milestone and the peak bonus, paid as the network pays them: into the cash, with a revenue line only
            var ctx = SimContext.Make(s, n.Active.effects, 0);
            s.economy.cash += 5000;
            Helpers.AddLedger(ctx, LedgerKind.revenue, 5000, "Milestone: 1,000 shipments delivered");
            s.economy.cash += 12000;
            Helpers.AddLedger(ctx, LedgerKind.revenue, 12000, "Peak season bonus (grade A)");
            n.Spread(s);
            Look();

            // the rescue loan: the cash below the credit line (set by hand, so a move the check rightly reads as unbooked)
            int before = m.unbookedCount;
            s.economy.cash = CREDIT_LIMIT - 500;
            n.Spread(s);
            Look();
            Assert.Equal(before + 1, m.unbookedCount);
            Assert.NotNull(n.progress.loan);
            // its repayment at midnight, from day 1's takings
            n.progress.loan.repaidThrough = 0;
            s.day = 2;
            s.economy.days.Add(new DayRecord { day = 1, revenue = 8000 });
            n.CheckLoan();
            Assert.Equal(n.progress.loan.total - 2000, n.progress.loan.owed);
            Look();

            Assert.Equal(1, m.unbookedCount);
            Assert.Contains(s.economy.ledger, l => l.kind == LedgerKind.loan && l.amount > 0);
            Assert.Contains(s.economy.ledger, l => l.kind == LedgerKind.loan && l.amount == -2000);
        }
    }
}
