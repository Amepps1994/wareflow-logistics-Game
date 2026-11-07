using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/delays.test.ts: the delay breakdown. Time a truck waits is booked to a cause on its shipment and in today's
    /// totals, late notices name the main cause, the day's totals roll over at midnight and the Performance view picks
    /// the biggest fix.
    /// </summary>
    public class DelaysTests
    {
        static double Min(double m) => m * SIM_SECONDS_PER_GAME_MINUTE;

        static Dictionary<DelayCause, double> Delays(params (DelayCause cause, double seconds)[] xs)
        {
            var o = new Dictionary<DelayCause, double>();
            foreach (var (c, v) in xs) o[c] = v;
            return o;
        }

        [Fact]
        public void ATruckWaitingInStagingWithNoDoorToBeHadBooksTheTimeToDock()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            // every door out of action (the one being loaded stays offline once its truck has gone), so the arriving truck has to wait
            foreach (var d in h.s.docks.Values) d.status = DockStatus.offline;
            h.Run(120, () => h.s.trucks["TRK-2481"]?.status == TruckStatus.queued || h.s.trucks["TRK-2481"]?.checkedIn == true);
            var t = h.s.trucks["TRK-2481"];
            h.cmd.MoveTruckToStaging(t.id);
            h.Run(60);
            var sh = h.s.shipments[t.shipmentId];
            Assert.True(sh.delays.Get(DelayCause.dock) > 30, $"dock delay {Js.S(sh.delays.Get(DelayCause.dock))}");
            Assert.True(h.s.metrics.delayToday.Get(DelayCause.dock) >= sh.delays.Get(DelayCause.dock));
            Assert.Equal(DelayCause.dock, DelaySystem.MainDelay(sh));
            Assert.Equal(0, sh.delays.Get(DelayCause.assign));
        }

        [Fact]
        public void ACheckedInTruckKeptWaitingWhileADoorStandsFreeBooksTheTimeToAssignWhoseAdviceIsNotAnotherDock()
        {
            var h = Create(tutorial: true); // the tutorial truck waits at the gate for the player, with two doors free
            Quiet(h.s);
            h.Run(60, () => h.s.trucks["TRK-2481"]?.checkedIn == true);
            h.Run(30);
            var t = h.s.trucks["TRK-2481"];
            var sh = h.s.shipments[t.shipmentId];
            Assert.True(sh.delays.Get(DelayCause.assign) > 20, $"assign delay {Js.S(sh.delays.Get(DelayCause.assign))}");
            Assert.True(sh.delays.Get(DelayCause.dock) == 0, "no dock shortage");
            Assert.Equal(DelayCause.assign, DelaySystem.MainDelay(sh));
            Assert.NotEqual(UpgradeId.extraDock, Config.Delays.DELAY[DelayCause.assign].upgrade);
            h.s.metrics.delayToday = Delays((DelayCause.assign, Min(40)));
            // The original advised Operations software here too; while the guided shift holds the yard autopilot no quicker
            // autopilot helps, so the C# game says what does (DelayViews.TutorialAssignAdvice). Without the shift, as before.
            var guided = DelayViews.View(h.s).advice;
            Assert.Null(guided?.upgrade);
            Assert.Equal(DelayViews.TutorialAssignAdvice(), guided?.detail);
            h.s.tutorial.active = false;
            Assert.Equal(UpgradeId.opsSoftware, DelayViews.View(h.s).advice?.upgrade);
        }

        [Fact]
        public void ATruckThePlayerHoldsInStagingBooksNothingWhileADoorStandsFreeAndDockOnlyOnceNoneFits()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            const string id = "TRK-2481";
            h.Run(60, () => h.s.trucks[id]?.checkedIn == true);
            Assert.True(h.cmd.HoldTruck(id, true).ok);
            var t = h.s.trucks[id];
            Assert.True(h.Run(90, () => t.status == TruckStatus.queued && t.motion == null), $"in staging ({t.status})");
            var sh = h.s.shipments[t.shipmentId];
            double assign = sh.delays.Get(DelayCause.assign);
            h.Run(60);
            Assert.True(sh.delays.Get(DelayCause.assign) == assign, "its wait is the player’s choice, not a slow autopilot");
            Assert.True(sh.delays.Get(DelayCause.dock) == 0, "and no dock shortage while doors stand free");
            foreach (var d in h.s.docks.Values) d.status = DockStatus.offline;
            h.Run(60);
            Assert.True(sh.delays.Get(DelayCause.dock) > 30, $"dock delay {Js.S(sh.delays.Get(DelayCause.dock))}");
            Assert.Equal(assign, sh.delays.Get(DelayCause.assign));
        }

        [Fact]
        public void ADockedTruckNobodyWorksBooksTheTimeToForklift()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            h.Run(60, () => h.s.trucks["TRK-2481"]?.checkedIn == true);
            h.cmd.AssignDock("TRK-2481", "D2");
            h.Run(200, () => h.s.trucks["TRK-2481"]?.status == TruckStatus.unloading);
            // both forklifts out of action
            foreach (var f in h.s.forklifts.Values) f.brokenUntil = h.s.time + 1e6;
            h.Run(90);
            var t = h.s.trucks["TRK-2481"];
            Assert.Equal(TruckStatus.waiting, t.status);
            Assert.Equal(DelayCause.forklift, t.waitCause);
            var sh = h.s.shipments[t.shipmentId];
            Assert.True(sh.delays.Get(DelayCause.forklift) > 30, $"forklift delay {Js.S(sh.delays.Get(DelayCause.forklift))}");
        }

        [Fact]
        public void RoadDelaysAreBookedWhenTheTruckChecksIn()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            var t = h.s.trucks["TRK-2481"];
            t.delayMinutes = 12;
            h.Run(60, () => t.checkedIn);
            var sh = h.s.shipments[t.shipmentId];
            Assert.True(Math.Abs(sh.delays.Get(DelayCause.road) - Min(12)) < 1e-6);
        }

        [Fact]
        public void ALateDeliverysNoticeNamesWhatCostItTheMostTime()
        {
            var h = Create();
            Quiet(h.s);
            var sh = h.s.shipments.Values.FindFirst(x => x.type == ShipmentType.outbound && !string.IsNullOrEmpty(x.truckId) && h.s.trucks[x.truckId] != null && x.status != ShipmentStatus.inTransit);
            var t = h.s.trucks[sh.truckId];
            DelaySystem.AddDelay(h.s, t, DelayCause.dock, Min(31));
            DelaySystem.AddDelay(h.s, t, DelayCause.forklift, Min(6));
            sh.deadline = h.s.time - Min(14);
            Assert.Equal(", lost 31 min waiting for a free dock", ShipmentSystem.LateReason(sh));
            ShipmentSystem.DeliverOutbound(h.Ctx(), sh);
            var notice = h.s.notifications.FindFirst(n => n.title.StartsWith($"{sh.id} delivered", StringComparison.Ordinal));
            Assert.Matches(new Regex("lost 31 min waiting for a free dock"), notice.body);
            Assert.Equal(1, h.s.metrics.lateByCause.Get(DelayCause.dock));
            Assert.True(Math.Abs(DelaySystem.TotalDelay(sh) - Min(37)) < 1e-6);
            Assert.True(DelayViews.ShipmentDelayText(sh) == "37 min · 31 min waiting for a dock, 6 min waiting for forklifts", "each cause has its unit");
        }

        [Fact]
        public void ATrucksTimeLostReadsInMinutesForEachCauseAndTheTrackingCardsTotalAddsThemUp()
        {
            var h = Create();
            Quiet(h.s);
            var sh = h.s.shipments.Values.FindFirst(x => !string.IsNullOrEmpty(x.truckId) && h.s.trucks[x.truckId] != null && x.status != ShipmentStatus.inTransit);
            var t = h.s.trucks[sh.truckId];
            sh.delays = new Dictionary<DelayCause, double>();
            DelaySystem.AddDelay(h.s, t, DelayCause.assign, Min(17));
            Assert.True(DelayViews.ShipmentDelayText(sh) == "17 min waiting for a dock assignment", "one cause: no total ahead of it");
            Assert.Equal("17 min", Views.Tracking(h.s, sh).lostTotal);
            // 16.6 and 16.6 minutes: the total is the two minutes shown added up, not 33
            sh.delays = new Dictionary<DelayCause, double>();
            DelaySystem.AddDelay(h.s, t, DelayCause.dock, Min(16.6));
            DelaySystem.AddDelay(h.s, t, DelayCause.forklift, Min(16.6));
            Assert.Equal("34 min · 17 min waiting for a dock, 17 min waiting for forklifts", DelayViews.ShipmentDelayText(sh));
            Assert.Equal("34 min", Views.Tracking(h.s, sh).lostTotal);
        }

        [Fact]
        public void TodaysTotalsAreKeptWithTheDayAndResetAtMidnight()
        {
            var h = Create();
            Quiet(h.s);
            var t = h.s.trucks.Values[0];
            DelaySystem.AddDelay(h.s, t, DelayCause.gate, Min(9));
            double before = h.s.metrics.delayToday.Get(DelayCause.gate);
            Assert.True(before >= Min(9));
            h.Run(DAY_SIM_SECONDS - h.s.time + 5, () =>
            {
                AutoResolve(h);
                return h.s.day > 1;
            });
            Assert.Equal(2, h.s.day);
            var rec = h.s.economy.days[h.s.economy.days.Count - 1];
            Assert.True(rec.delays.Get(DelayCause.gate) >= before, "yesterday keeps its delays");
            Assert.True(h.s.metrics.delayToday.Get(DelayCause.gate) < before, "today starts afresh");
        }

        [Fact]
        public void TheBreakdownRanksCausesAndAdvisesOnTheBiggestOneTheSiteCanFix()
        {
            var h = Create();
            Quiet(h.s);
            h.s.metrics.delayToday = Delays((DelayCause.road, Min(90)), (DelayCause.forklift, Min(45)), (DelayCause.dock, Min(30)), (DelayCause.gate, Min(5)));
            h.s.metrics.lateByCause = new Dictionary<DelayCause, int> { [DelayCause.forklift] = 2 };
            var v = DelayViews.View(h.s);
            Assert.Equal(new[] { DelayCause.road, DelayCause.forklift, DelayCause.dock, DelayCause.gate }, v.rows.Map(r => r.cause));
            Assert.Equal(170, v.totalMinutes);
            Assert.Equal(2, v.rows[1].late);
            Assert.True(v.advice?.cause == DelayCause.forklift, "road delays are not the site’s to fix");
            Assert.Equal(UpgradeId.buyForklift, v.advice?.upgrade);
            h.s.metrics.delayToday = Delays((DelayCause.gate, Min(10)));
            Assert.True(DelayViews.View(h.s).advice == null, "small losses need no advice");
        }

        [Fact]
        public void ABuildingWithNoRoomForAnotherDockIsToldToGrowNotToAddOneOneWithEveryDockBuiltNeither()
        {
            var unit = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 5, unit = true });
            Quiet(unit);
            unit.metrics.delayToday = Delays((DelayCause.dock, Min(60)));
            var v = DelayViews.View(unit).advice;
            Assert.Equal(DelayCause.dock, v.cause);
            Assert.Matches(new Regex("^This building has no room for another dock: growing it"), v.detail);
            Assert.True(v.upgrade == UpgradeId.extraDock, "the Upgrades page has the size to grow into");
            var classic = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 5, unit = false });
            Quiet(classic);
            classic.upgrades[UpgradeId.extraDock] = 2;
            classic.metrics.delayToday = Delays((DelayCause.dock, Min(60)));
            var w = DelayViews.View(classic).advice;
            Assert.Matches(new Regex("^Every dock this building takes is built"), w.detail);
            Assert.Null(w.upgrade);
            // racks: once every rack line the unit takes is built, the same
            unit.metrics.delayToday = Delays((DelayCause.storage, Min(60)));
            Assert.True(Regex.IsMatch(DelayViews.View(unit).advice.detail, "^Expand storage"), "room for another rack line first");
            unit.upgrades[UpgradeId.expandedStorage] = Sites.UpgradeLimit(Upgrades.UPGRADE_BY_ID[UpgradeId.expandedStorage], unit);
            Assert.Matches(new Regex("no room for more racks: growing it"), DelayViews.View(unit).advice.detail);
        }
    }
}
