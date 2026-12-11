using System;
using System.Collections.Generic;
using Xunit;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group3Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/economy.test.ts: running costs, detention, the road queue, midnight, fees and the end of credit.</summary>
    public class EconomyTests
    {
        const double GAME_HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

        [Fact(DisplayName = "running costs accrue per game hour for the facility, each forklift and the crew on site")]
        public void RunningCostsAccruePerGameHour()
        {
            var h = Create();
            Quiet(h.s);
            foreach (var f in h.s.forklifts.Values) f.battery = 100; // no charging during the hour
            double SpentSoFar() => h.s.economy.costsTotal + h.s.economy.costAccumulator + h.s.staffing.wageAccumulator;
            double before = SpentSoFar();
            h.Run(GAME_HOUR);
            double spent = SpentSoFar() - before;
            // the day crew at 08:00: two operators, a checker for each of the three doors, one gate clerk
            // (veterans join already skilled, and are paid a little more)
            double wages = StaffSystem.ShiftWagePerHour(h.s, ShiftId.day);
            double skilledPay = 0;
            foreach (var m in StaffSystem.Members(h.s).Filter(m => m.shift == ShiftId.day)) skilledPay += Staff.SKILL.payRise[Staff.SkillLevel(m.xp) - 1];
            Assert.Equal(2 * 26 + 3 * 18 + 18 + skilledPay, wages);
            double expected = ECONOMY.facilityPerHour + 2 * ECONOMY.forkliftPerHour + wages;
            Ok(Math.Abs(spent - expected) < 6, $"spent ${Js.Fixed(spent, 2)}, expected about ${Js.S(expected)}");
            // a new game costs what it did before staff were added, but for skilled pay (the classic building keeps its $14
            // forklifts after audit 2.10, as a building from before sizes)
            Assert.Equal(14, ECONOMY.forkliftPerHour);
            Assert.Equal(179, expected - skilledPay);
        }

        [Fact(DisplayName = "trucks queuing on the public road cost reputation at the configured rate, a truck a game minute")]
        public void TrucksQueuingOnThePublicRoadCostReputation()
        {
            var h = Create();
            Quiet(h.s);
            // two trucks stopped on the approach road, outside the gate, with road still ahead of them
            var trucks = h.s.trucks.Values;
            var pair = new[] { trucks[0], trucks[1] };
            for (int k = 0; k < pair.Length; k++)
            {
                var t = pair[k];
                t.status = TruckStatus.approaching;
                t.speed = 0;
                t.pts = new List<Vec2> { new Vec2(4 * k, Site.LANES.gateZ + 10) };
                t.motion = new TruckMotion { path = new List<Vec2>(), cum = new List<double> { 0, 40 }, s = 0, reverse = false, onArrive = OnArrive.gateStop, holdAt = -1, docking = false, dockX = 0 };
            }
            h.s.reputation = 80;
            var ctx = SimContext.Make(h.s, new List<SimEffect>(), TICK);
            // ten game minutes of the once-a-second check, with nothing else moving
            for (int i = 0; i < 10 * SIM_SECONDS_PER_GAME_MINUTE * 30; i++)
            {
                h.s.tick++;
                EconomySystem.Run(ctx);
            }
            double lost = 80 - h.s.reputation;
            // within one game hour the C# game holds the service's losses to REPUTATION.hourCap (the 2.3 plan): six would come off, the cap allows four
            double expected = Math.Min(2 * 10 * ECONOMY.roadQueueRepPerMinute, REPUTATION.hourCap);
            Ok(Math.Abs(lost - expected) < 0.01, $"lost {Js.Fixed(lost, 3)}, expected {Js.S(expected)}");
            Ok(Math.Abs(h.s.metrics.repToday.Get(ReputationCause.road) + lost) < 0.01, "booked to the road");
        }

        [Fact(DisplayName = "carriers bill detention when a truck stays beyond the free window")]
        public void CarriersBillDetention()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            var t = h.s.trucks["TRK-2489"]; // waiting in staging
            t.gateInAt = h.s.time - (ECONOMY.detentionFreeMinutes + 20) * SIM_SECONDS_PER_GAME_MINUTE;
            double pens = h.s.economy.penaltiesTotal;
            h.Run(2);
            Ok(t.detentionCharged >= 20 * ECONOMY.detentionPerMinute - ECONOMY.detentionPerMinute, $"charged {Js.S(t.detentionCharged)}");
            Assert.Equal(t.detentionCharged, h.s.economy.penaltiesTotal - pens);
        }

        [Fact(DisplayName = "midnight closes the day and resets daily counters")]
        public void MidnightClosesTheDayAndResetsDailyCounters()
        {
            var h = Create();
            Quiet(h.s);
            h.s.metrics.putawayToday = 12;
            h.s.economy.revenueToday = 999;
            // jump to 23:59 on day 1
            h.s.time = DAY_SIM_SECONDS - 8 * 3600 / 10.0 - 2;
            h.Run(4);
            Assert.Equal(2, h.s.day);
            Assert.Equal(0, h.s.metrics.putawayToday);
            Assert.Equal(0, h.s.economy.revenueToday);
            Ok(h.s.economy.days.Last().revenue >= 999, "the closed day keeps its revenue");
        }

        [Fact(DisplayName = "training, repairs and fees are costs of the day, shown apart from the running costs; purchases are neither")]
        public void TrainingRepairsAndFeesAreCostsOfTheDay()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(600); // wages and running costs on the books
            var e = h.s.economy;
            double Running(PerfView v) => v.costsToday - v.wagesToday - v.feesToday;
            var before = (costs: e.costsToday, fees: e.feesToday, total: e.feesTotal, view: Views.Perf(h.s));
            Ok(Running(before.view) > 0);
            double cash = e.cash;
            double Paid()
            {
                double d = cash - e.cash;
                cash = e.cash;
                Ok(d > 0, "it was paid for");
                return d;
            }
            double fees = 0;
            Ok(h.cmd.TrainShift(ShiftId.day).ok);
            fees += Paid();
            var dock = h.s.docks["D2"];
            dock.status = DockStatus.offline;
            dock.offlineUntil = h.s.time + 120;
            Ok(h.cmd.RepairDock(dock.id).ok);
            fees += Paid();
            Ok(h.cmd.ReorderSku("TPE-48").ok);
            fees += Paid();
            Ok(h.cmd.CancelContract(h.s.contracts.active.Keys[0]).ok);
            fees += Paid();
            var breakdown = EventSystem.TriggerEvent(h.Ctx(), EventKind.forkliftBreakdown);
            Ok(h.cmd.ResolveEvent(breakdown.id, "repair").ok);
            fees += Paid();
            var fault = EventSystem.TriggerEvent(h.Ctx(), EventKind.dockFault);
            Ok(h.cmd.ResolveEvent(fault.id, "repair").ok);
            fees += Paid();
            ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { etaMinutes = 30 });
            var traffic = EventSystem.TriggerEvent(h.Ctx(), EventKind.trafficDelay);
            Ok(h.cmd.ResolveEvent(traffic.id, "expedite").ok);
            fees += Paid();
            var mismatch = EventSystem.TriggerEvent(h.Ctx(), EventKind.inventoryMismatch);
            Ok(h.cmd.ResolveEvent(mismatch.id, "writeoff").ok);
            fees += Paid();
            Assert.Equal(fees, e.feesToday - before.fees);
            Assert.Equal(fees, e.feesTotal - before.total);
            Assert.True(e.costsToday - before.costs == fees, "still costs of the day: the net, the day table and the day report are unchanged");
            var view = Views.Perf(h.s);
            Assert.True(view.feesToday == before.view.feesToday + fees, "Finances shows them on their own row");
            Assert.True(Running(view) == Running(before.view), "and the running costs did not jump");
            Ok(e.ledger.GetRange(Math.Max(0, e.ledger.Count - 8), Math.Min(8, e.ledger.Count)).All(l => l.kind == LedgerKind.fee));
            // a purchase is an investment, outside the day's costs
            Ok(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            Paid();
            Assert.Equal(fees, e.feesToday - before.fees);
            Assert.Equal(fees, e.costsToday - before.costs);
            // midnight: the day's fees close with the day, the running total keeps them
            h.s.time = DAY_SIM_SECONDS - 8 * 3600 / 10.0 - 2;
            h.Run(4);
            Assert.Equal(2, h.s.day);
            Assert.Equal(0, e.feesToday);
            Assert.Equal(fees, e.feesTotal - before.total);
            Ok(e.days.Last().costs >= before.costs + fees, "the closed day counts them as costs");
        }

        [Fact(DisplayName = "Finances shows the wages booked so far, so the running costs never go down as the clock runs")]
        public void FinancesShowsTheWagesBookedSoFar()
        {
            var h = Create();
            Quiet(h.s);
            double Running(PerfView v) => v.costsToday - v.wagesToday - v.feesToday;
            double last = Running(Views.Perf(h.s));
            // two game hours, looked at every game minute: wages accrue every tick but are booked $25 at a time
            for (int minute = 1; minute <= 120; minute++)
            {
                h.Run(SIM_SECONDS_PER_GAME_MINUTE);
                var v = Views.Perf(h.s);
                Ok(Running(v) >= last, $"minute {minute}: running costs went from ${Js.S(last)} to ${Js.S(Running(v))}");
                Assert.True(v.wagesToday == JsMath.Round(h.s.staffing.wagesToday - h.s.staffing.wageAccumulator), "the wages on the books");
                last = Running(v);
            }
            Ok(last > 0 && Views.Perf(h.s).wagesToday > 0);
            // midnight: the day's wages close with the day
            h.s.time = DAY_SIM_SECONDS - 8 * 3600 / 10.0 - 2;
            h.Run(4);
            Assert.Equal(2, h.s.day);
            Ok(h.s.economy.wagesPaidToday <= 25, "at most the first payment of the new day");
        }

        [Fact(DisplayName = "running out of credit ends the game")]
        public void RunningOutOfCreditEndsTheGame()
        {
            var h = Create();
            h.s.economy.cash = CREDIT_LIMIT - 1;
            h.sim.Tick();
            Assert.True(h.s.gameOver);
            Ok(h.s.notifications.Any(n => n.severity == NotificationSeverity.critical));
        }

        [Fact(DisplayName = "metrics follow the work done")]
        public void MetricsFollowTheWorkDone()
        {
            var h = Create();
            Ok(Math.Abs(MetricsSystem.OnTimeRate(h.s) - 54.0 / 56) < 1e-9);
            int moves = MetricsSystem.ThroughputPerHour(h.s);
            h.Run(240, () =>
            {
                // for (const ev of h.s.events): by index, as the list may change while it is walked
                var events = h.s.events;
                for (int i = 0; i < events.Count; i++) if (!events[i].resolved) h.cmd.ResolveEvent(events[i].id, events[i].defaultOption);
                return false;
            });
            Ok(MetricsSystem.ThroughputPerHour(h.s) > moves, "pallet moves counted");
            Ok(MetricsSystem.DockUtilization(h.s) > 0 && MetricsSystem.DockUtilization(h.s) <= 1);
        }
    }
}
