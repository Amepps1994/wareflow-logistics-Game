using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Hire;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth3
{
    /// <summary>
    /// Forklifts on hire (Config.Hire, HireSystem): a day's hire billed ahead, an operator called in, handed back when free
    /// with no refund, serviced by the hire company, never the site's to sell, and kept apart from the forklifts it owns.
    /// </summary>
    public class HireTests
    {
        static Ported.SimHarness Game()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            return h;
        }

        [Fact(DisplayName = "hiring: the next forklift number, the first day paid at once, an operator on every shift called in")]
        public void Hiring()
        {
            var h = Game();
            int fleet = h.s.forklifts.Count;
            int operators = h.s.staff.Values.Count(m => m.role == StaffRole.@operator && !m.dismissed);
            double cash = h.s.economy.cash;
            var r = h.cmd.HireForklift();
            Assert.True(r.ok, r.message);
            Assert.Equal(fleet + 1, h.s.forklifts.Count);
            var f = h.s.forklifts.Values.Last();
            Assert.Equal($"FL-{Js.Pad(fleet + 1, 2)}", f.id);
            Assert.Equal(h.s.time, f.hiredAt.Value, 6);
            Assert.Equal(h.s.time + DAY_SIM_SECONDS, f.hirePaidTo.Value, 6);
            Assert.Equal(cash - HIRE.perDay, h.s.economy.cash, 6);
            Assert.Contains(h.s.economy.ledger, l => l.kind == LedgerKind.cost && l.label == $"Forklift hire: {f.id}, first day");
            Assert.Equal(operators + 3, h.s.staff.Values.Count(m => m.role == StaffRole.@operator && !m.dismissed));
            Assert.Equal(0, h.s.upgrades.Get(UpgradeId.buyForklift));
        }

        [Fact(DisplayName = "the hire is billed a day ahead for as long as the forklift stays")]
        public void BilledDaily()
        {
            var h = Game();
            Assert.True(h.cmd.HireForklift().ok);
            var f = h.s.forklifts.Values.Last();
            // (the ledger keeps its last 80 lines only, so the bills are read off what the hire is paid to)
            double hired = f.hiredAt.Value;
            h.Run(DAY_SIM_SECONDS - 60);
            Assert.Equal(hired + DAY_SIM_SECONDS, f.hirePaidTo.Value, 6);
            h.Run(120);
            Assert.Equal(hired + 2 * DAY_SIM_SECONDS, f.hirePaidTo.Value, 6);
            Assert.Contains(h.s.economy.ledger, l => l.label == $"Forklift hire: {f.id}" && l.amount == -HIRE.perDay);
        }

        [Fact(DisplayName = "handing back: refused while it works, then it leaves the fleet with no refund and its operators go off the roster")]
        public void HandingBack()
        {
            var h = Game();
            Assert.True(h.cmd.HireForklift().ok);
            var f = h.s.forklifts.Values.Last();
            f.taskId = "TSK-X";
            Assert.False(h.cmd.ReturnForklift(f.id).ok);
            f.taskId = null;
            f.chargerId = null;
            foreach (var c in h.s.chargers.ValuesInPlace) if (c.forkliftId == f.id) c.forkliftId = null;
            double cash = h.s.economy.cash;
            int fleet = h.s.forklifts.Count;
            var r = h.cmd.ReturnForklift(f.id);
            Assert.True(r.ok, r.message);
            Assert.Equal(fleet - 1, h.s.forklifts.Count);
            Assert.Null(h.s.forklifts[f.id]);
            Assert.Equal(cash, h.s.economy.cash, 6);
            // the roster follows the fleet again: as many operators wanted as forklifts on each shift
            Assert.Equal(h.s.forklifts.Count, StaffSystem.Wanted(h.s, ShiftId.day, StaffRole.@operator));
            // a forklift the site owns goes back by selling, not handing back
            Assert.False(h.cmd.ReturnForklift(h.s.forklifts.Values.First().id).ok);
        }

        [Fact(DisplayName = "a hired forklift is never the site's to sell, and buying after one went back takes a number of its own")]
        public void HiredAndBoughtApart()
        {
            var h = Game();
            h.s.economy.cash = 100000;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            var bought = h.s.forklifts.Values.Last();
            Assert.True(h.cmd.HireForklift().ok);
            var hired = h.s.forklifts.Values.Last();
            Assert.NotEqual(bought.id, hired.id);
            Assert.Contains("on hire", Maintenance.SellBlock(h.s, hired));
            // the newest the site bought is still the one it may sell, with a hired one numbered after it
            Assert.DoesNotContain("goes back first", Maintenance.SellBlock(h.s, bought) ?? "");
            foreach (var c in h.s.chargers.ValuesInPlace) if (c.forkliftId == hired.id) c.forkliftId = null;
            hired.chargerId = null;
            hired.taskId = null;
            // hired FL-n+2 goes back while bought FL-n+1 stays; the next one bought is FL-n+2 again, not a clash
            Assert.True(h.cmd.ReturnForklift(hired.id).ok);
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            Assert.Equal(h.s.forklifts.Count, h.s.forklifts.Values.Select(f => f.id).Distinct().Count());
        }

        [Fact(DisplayName = "at most three on hire, within the fleet's room; the hire company services them, so no worn part fails")]
        public void Limits()
        {
            var h = Game();
            h.s.economy.cash = 100000;
            for (int i = 0; i < HIRE.max; i++) Assert.True(h.cmd.HireForklift().ok);
            Assert.False(h.cmd.HireForklift().ok);
            var f = h.s.forklifts.Values.Last();
            f.busyTime = 10000 * 60 * SIM_SECONDS_PER_GAME_MINUTE;
            f.totalTime = 60 * DAY_SIM_SECONDS;
            Assert.Equal(0, Maintenance.WearHazard(f));
        }

        [Fact(DisplayName = "the Upgrades tab's hire view and the save keep the hire")]
        public void ViewAndSave()
        {
            var h = Game();
            var v = PolicyViews.Hire(h.s);
            Assert.Null(v.block);
            Assert.Empty(v.hired);
            Assert.True(v.dayCost > HIRE.perDay);
            Assert.True(h.cmd.HireForklift().ok);
            v = PolicyViews.Hire(h.s);
            Assert.Single(v.hired);
            Assert.Contains("on hire 1 day", v.hired[0].text);
            var id = v.hired[0].id;
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.NotNull(back.state.forklifts[id].hiredAt);
            Assert.NotNull(back.state.forklifts[id].hirePaidTo);
        }
    }
}
