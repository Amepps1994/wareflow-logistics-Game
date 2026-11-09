using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tests.Ported;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth
{
    /// <summary>
    /// Sell a forklift back (the proposal's deeper-management item 14): undo an over-buy, or raise cash near the credit
    /// line. Only a forklift the site bought, the newest first, when it stands free.
    /// </summary>
    public class SellForkliftTests
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A quiet site with one forklift bought, and that forklift standing free (off any charger).</summary>
        static (SimHarness h, Forklift f) WithOneBought()
        {
            var h = Create();
            Quiet(h.s);
            h.s.economy.cash = 100000;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            var f = h.s.forklifts.Values.OrderByDescending(x => int.Parse(x.id.Substring(3))).First();
            if (!string.IsNullOrEmpty(f.chargerId)) TaskSystem.LeaveCharger(h.s, f);
            f.status = ForkliftStatus.idle;
            return (h, f);
        }

        [Fact(DisplayName = "the fleet a site opened with stays: only a forklift it bought can be sold back")]
        public void TheOpeningFleetStays()
        {
            var h = Create();
            var f = h.s.forklifts.Values[0];
            Assert.Equal(0, h.s.upgrades.Get(UpgradeId.buyForklift));
            Assert.StartsWith("Only forklifts bought for the site", Maintenance.SellBlock(h.s, f));
            Assert.False(h.cmd.SellForklift(f.id).ok);
        }

        [Fact(DisplayName = "a bought forklift sells back when free, for what its age and hours leave of its price, and the next costs what it did")]
        public void SellsBack()
        {
            var (h, f) = WithOneBought();
            var def = Upgrades.UPGRADE_BY_ID[UpgradeId.buyForklift];
            double paid = Upgrades.UpgradeCost(def, 0);
            Assert.Equal(JsMath.Round(paid * WEAR.resaleNew / 50) * 50, Maintenance.ResaleValue(h.s, f));
            int fleet = h.s.forklifts.Count;
            double cash = h.s.economy.cash;
            double value = Maintenance.ResaleValue(h.s, f);
            Assert.Null(Maintenance.SellBlock(h.s, f));
            var r = h.cmd.SellForklift(f.id);
            Assert.True(r.ok, r.message);
            Assert.Equal(fleet - 1, h.s.forklifts.Count);
            Assert.Null(h.s.forklifts[f.id]);
            Assert.Equal(0, h.s.upgrades.Get(UpgradeId.buyForklift));
            Assert.Equal(cash + value, h.s.economy.cash);
            Assert.Contains(h.s.economy.ledger, l => l.kind == LedgerKind.purchase && l.amount == value && l.label == $"Sold {f.id} back");
            Assert.Equal(paid, Upgrades.UpgradeCost(def, h.s.upgrades.Get(UpgradeId.buyForklift)));
            Assert.Empty(h.s.staff.Values.Where(m => m.post is PostForklift pf && pf.id == f.id));
            // the site plays on with its fleet as it was, sound
            h.Run(120);
            Assert.Empty(Invariants.CheckInvariants(h.s));
            // and can buy one again, under the same id
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            Assert.NotNull(h.s.forklifts[f.id]);
        }

        [Fact(DisplayName = "the newest goes back first, and only when it stands free")]
        public void NewestFirstAndFree()
        {
            var (h, f) = WithOneBought();
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            Assert.EndsWith("goes back first: the newest forklift bought is the one sold.", Maintenance.SellBlock(h.s, f));
            var newest = h.s.forklifts.Values.OrderByDescending(x => int.Parse(x.id.Substring(3))).First();
            if (!string.IsNullOrEmpty(newest.chargerId)) TaskSystem.LeaveCharger(h.s, newest);
            newest.status = ForkliftStatus.idle;
            newest.taskId = "T-9999";
            Assert.Equal($"{newest.id} is on a job: wait until it is free.", Maintenance.SellBlock(h.s, newest));
            newest.taskId = null;
            newest.carried = "PAL-1";
            Assert.Equal($"{newest.id} is carrying a pallet: wait until it sets it down.", Maintenance.SellBlock(h.s, newest));
            newest.carried = null;
            newest.brokenUntil = h.s.time + 50;
            Assert.Equal($"{newest.id} is broken down: it is repaired first.", Maintenance.SellBlock(h.s, newest));
            newest.brokenUntil = 0;
            Assert.Null(Maintenance.SellBlock(h.s, newest));
        }

        [Fact(DisplayName = "the price falls with its age and its busy hours, never below a quarter of what it cost")]
        public void ThePriceFalls()
        {
            var (h, f) = WithOneBought();
            double paid = Upgrades.UpgradeCost(Upgrades.UPGRADE_BY_ID[UpgradeId.buyForklift], 0);
            double fresh = Maintenance.ResaleValue(h.s, f);
            f.totalTime = 10 * DAY_SIM_SECONDS;
            double older = Maintenance.ResaleValue(h.s, f);
            f.busyTime = 100 * HOUR;
            double worked = Maintenance.ResaleValue(h.s, f);
            Assert.True(fresh > older && older > worked, $"{fresh} {older} {worked}");
            Assert.Equal(JsMath.Round(paid * (WEAR.resaleNew - 10 * WEAR.resalePerDay - 100 * WEAR.resalePerBusyHour) / 50) * 50, worked);
            f.totalTime = 200 * DAY_SIM_SECONDS;
            Assert.Equal(JsMath.Round(paid * WEAR.resaleFloor / 50) * 50, Maintenance.ResaleValue(h.s, f));
        }
    }
}
