using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.UiModel.Waiting;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/waiting.test.ts: telling the player why. Why a forklift waits (ui-model/waiting.ts), what to do about trucks
    /// held up by forklifts that are themselves congested (ui-model/delays.ts), what an upgrade would change before it is
    /// bought (ui-model/upgradeImpact.ts). (The decision cards folded to their title are the HUD's own state, stores/uiStore.ts.)
    /// </summary>
    public class WaitingTests
    {
        static (SimHarness h, Forklift f, Forklift o) TwoForklifts()
        {
            var h = Create();
            Quiet(h.s);
            return (h, h.s.forklifts["FL-01"], h.s.forklifts["FL-02"]);
        }

        static void Cause(EntityRef cause, string forkliftId)
        {
            Assert.NotNull(cause);
            Assert.Equal(EntityKind.forklift, cause.kind);
            Assert.Equal(forkliftId, cause.id);
        }

        [Fact(DisplayName = "a forklift at work, driving or idle has nothing to explain; a short stop in traffic neither")]
        public void AForkliftAtWorkDrivingOrIdleHasNothingToExplainAShortStopInTrafficNeither()
        {
            var (h, f, _) = TwoForklifts();
            f.status = ForkliftStatus.moving;
            Assert.Null(ForkliftWait(h.s, f));
            f.status = ForkliftStatus.idle;
            Assert.Null(ForkliftWait(h.s, f));
            f.status = ForkliftStatus.blocked;
            f.blockedFor = 2;
            Assert.True(ForkliftWait(h.s, f) == null, "a couple of seconds is not worth a note");
        }

        [Fact(DisplayName = "queueing for a lane: who is in it, how many are ahead, and the per-door setting when a door draws a line")]
        public void QueueingForALaneWhoIsInItHowManyAreAheadAndThePerDoorSettingWhenADoorDrawsALine()
        {
            var (h, f, o) = TwoForklifts();
            h.s.locks["dock:D2"] = o.id;
            h.s.lockQueue["dock:D2"] = new List<string> { f.id };
            f.status = ForkliftStatus.queued;
            f.waitingFor = "dock:D2";
            f.blockedFor = 12;
            var w = ForkliftWait(h.s, f);
            Assert.Equal(WaitKind.lane, w.kind);
            Assert.Equal("Waiting for Dock 2's lane", w.title);
            Assert.Matches(new Regex(@"FL-02 is working in it, and only one forklift fits in a lane at a time\."), w.detail);
            Cause(w.cause, "FL-02");
            Assert.True(w.action == "", "one waiting for a lane is normal: nothing to do");
            // a second one ahead of it in line for the same door: more forklifts sent to the door than its lane takes
            // ({ ...o, id: 'FL-09', waitingFor: 'dock:D2' })
            var third = Json.Parse<Forklift>(Json.Stringify(o));
            third.id = "FL-09";
            third.waitingFor = "dock:D2";
            h.s.forklifts["FL-09"] = third;
            h.s.lockQueue["dock:D2"] = new List<string> { "FL-09", f.id };
            w = ForkliftWait(h.s, f);
            Assert.Matches(new Regex(@"1 more is ahead of it in line\."), w.detail);
            Assert.Matches(new Regex("Forklifts per door to One"), w.action);
            h.s.settings.forkliftsPerDoor = 1;
            Assert.True(ForkliftWait(h.s, f).action == "", "already set to one a door");
            h.s.forklifts.Remove("FL-09");
        }

        [Fact(DisplayName = "held up behind a broken-down forklift: it says so and when it is back, and offers the repair while the card is open")]
        public void HeldUpBehindABrokenDownForkliftItSaysSoAndWhenItIsBackAndOffersTheRepairWhileTheCardIsOpen()
        {
            var (h, f, o) = TwoForklifts();
            f.status = ForkliftStatus.blocked;
            f.blockedFor = 14;
            f.blockedBy = o.id;
            f.speed = 0;
            var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.forkliftBreakdown);
            // the event picks one of the two at random: make it FL-02 whichever it picked
            ev.data.forkliftId = o.id;
            ev.entity = new EntityRef(EntityKind.forklift, o.id);
            o.brokenUntil = h.s.time + 90;
            f.brokenUntil = 0;
            var w = ForkliftWait(h.s, f);
            Assert.Equal(WaitKind.breakdownAhead, w.kind);
            Assert.Matches(new Regex(@"^FL-02 has broken down in its way and is back in service at \d\d:\d\d\. It goes round when the other lane is clear\.$"), w.detail);
            Assert.Matches(new Regex(@"^Repair FL-02 now from its breakdown card \(\$\d+\)"), w.action);
            Cause(w.cause, "FL-02");
            ev.resolved = true;
            Assert.True(ForkliftWait(h.s, f).action == "", "no card, no repair to offer");
            // the broken-down one itself
            var own = ForkliftWait(h.s, o);
            Assert.Equal(WaitKind.broken, own.kind);
            Assert.Equal(Tone.bad, own.tone);
        }

        [Fact(DisplayName = "held up behind one holding position for the player, or with nobody aboard: what to do about it")]
        public void HeldUpBehindOneHoldingPositionForThePlayerOrWithNobodyAboardWhatToDoAboutIt()
        {
            var (h, f, o) = TwoForklifts();
            f.status = ForkliftStatus.blocked;
            f.blockedFor = 9;
            f.blockedBy = o.id;
            f.speed = 0;
            o.manual = true;
            o.holdX = o.x;
            o.steps = new List<ForkliftStep>();
            o.taskId = null;
            o.speed = 0;
            var w = ForkliftWait(h.s, f);
            Assert.Equal(WaitKind.held, w.kind);
            Assert.Matches(new Regex("Send FL-02 back to automatic work"), w.action);
            o.manual = false;
            o.holdX = null;
            // nobody aboard FL-02: its operator goes home
            var driver = h.s.staff?[o.driverId ?? ""];
            if (driver != null) driver.status = StaffStatus.offsite;
            else o.driverId = null;
            w = ForkliftWait(h.s, f);
            Assert.Equal(WaitKind.crewAhead, w.kind);
            Assert.Matches(new Regex("Staff tab"), w.action);
        }

        [Fact(DisplayName = "a ring of forklifts waiting on each other is named as one, and clears by itself")]
        public void ARingOfForkliftsWaitingOnEachOtherIsNamedAsOneAndClearsByItself()
        {
            var (h, f, o) = TwoForklifts();
            f.status = ForkliftStatus.blocked;
            f.blockedFor = 3.5;
            f.blockedBy = o.id;
            f.speed = 0;
            o.status = ForkliftStatus.blocked;
            o.blockedFor = 3.5;
            o.blockedBy = f.id;
            o.speed = 0;
            Assert.True(HeadOfLine(h.s, f).ring);
            var w = ForkliftWait(h.s, f, 3);
            Assert.Equal(WaitKind.ring, w.kind);
            Assert.Equal("", w.action);
        }

        [Fact(DisplayName = "lanes and junctions are named as the player sees them")]
        public void LanesAndJunctionsAreNamedAsThePlayerSeesThem()
        {
            var (h, _, _) = TwoForklifts();
            Assert.Equal("Dock 3's lane", LaneTitle("dock:D3"));
            Assert.True(LaneTitle("aisle:A2") == "aisle 2", "as the forklift panel and the drive-here order name them");
            Assert.Equal("the charging lane", LaneTitle("chargelane"));
            // Dock 2 and aisle A2 meet the cross aisle at the same spot
            Assert.Matches(new Regex("^the junction by (Dock 2 and aisle 2|aisle 2 and Dock 2)$"), JunctionTitle(h.L(), "J-30.4"));
        }

        /// <summary>Today's forklift time: `work` game minutes with work in hand, `share` of it spent waiting.</summary>
        static void Congestion(SimHarness h, double work, double share)
        {
            h.s.metrics.forkliftWorkToday = work * SIM_SECONDS_PER_GAME_MINUTE;
            h.s.metrics.forkliftWaitToday = work * share * SIM_SECONDS_PER_GAME_MINUTE;
        }

        [Fact(DisplayName = "trucks held up by forklifts: more forklifts is the advice only while the fleet is not already waiting on itself")]
        public void TrucksHeldUpByForkliftsMoreForkliftsIsTheAdviceOnlyWhileTheFleetIsNotAlreadyWaitingOnItself()
        {
            var h = Create();
            Quiet(h.s);
            h.s.economy.cash += 50000;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok, "three forklifts");
            h.s.metrics.delayToday = new Dictionary<DelayCause, double> { [DelayCause.forklift] = 60 * SIM_SECONDS_PER_GAME_MINUTE };
            Congestion(h, 300, 0.1);
            var a = DelayViews.View(h.s).advice;
            Assert.Equal(DelayCause.forklift, a.cause);
            Assert.Equal(false, a.congested);
            Assert.Matches(new Regex("Buy another forklift"), a.detail);
            Assert.False(DelayViews.Congestion(h.s).congested);
            Congestion(h, 300, DelayViews.CONGESTED_SHARE + 0.1);
            a = DelayViews.View(h.s).advice;
            Assert.Equal(true, a.congested);
            Assert.Matches(new Regex("spent 35% of their working time today waiting for lanes and each other, so another forklift would mostly join the queue"), a.detail);
            Assert.DoesNotMatch(new Regex("Buy another forklift"), a.detail);
            Assert.NotEqual(UpgradeId.buyForklift, a.upgrade);
            // and the Needs attention list says so
            var t = Views.Bottlenecks(h.s).Find(b => b.id == "traffic");
            Assert.True(t != null, "listed");
            Assert.Matches(new Regex("^Forklift traffic: 35% of working time spent waiting$"), t.title);
            // a quiet morning says nothing yet
            Congestion(h, 20, 0.6);
            Assert.False(DelayViews.Congestion(h.s).congested);
        }

        [Fact(DisplayName = "an upgrade card says what the capacity forecast does with it, and whether it goes at what held the site up")]
        public void AnUpgradeCardSaysWhatTheCapacityForecastDoesWithItAndWhetherItGoesAtWhatHeldTheSiteUp()
        {
            var h = Create();
            Quiet(h.s);
            var more = GoalViews.Impact(h.s, UpgradeId.buyForklift);
            Assert.Matches(new Regex(@"^At the busiest hour: Forklifts \d+% → about \d+% \(estimate\)\.$"), more.load);
            var nums = Regex.Matches(more.load, @"\d+");
            double a = double.Parse(nums[0].Value, CultureInfo.InvariantCulture);
            double b = double.Parse(nums[1].Value, CultureInfo.InvariantCulture);
            Assert.True(b < a, "another forklift lowers it");
            Assert.Matches(new Regex(@"^At the busiest hour: Doors \d+% → about \d+%"), GoalViews.Impact(h.s, UpgradeId.extraDock).load);
            Assert.True(GoalViews.Impact(h.s, UpgradeId.carPark).load == "", "no estimate for what the model does not cover");
            // congested: another forklift is called out
            h.s.economy.cash += 50000;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            Congestion(h, 300, 0.4);
            var fit = GoalViews.Impact(h.s, UpgradeId.buyForklift);
            Assert.Equal(Tone.warn, fit.fitTone);
            Assert.Matches(new Regex("waiting on each other: another one adds to the queues"), fit.fit);
            // trucks waiting for a dock: another dock goes at it
            Congestion(h, 300, 0.05);
            h.s.metrics.delayToday = new Dictionary<DelayCause, double> { [DelayCause.dock] = 80 * SIM_SECONDS_PER_GAME_MINUTE };
            var dock = GoalViews.Impact(h.s, UpgradeId.extraDock);
            if (Sites.CanBuyUpgrade(h.s, UpgradeId.extraDock))
            {
                Assert.Equal(UpgradeId.extraDock, DelayViews.View(h.s).advice?.upgrade);
                Assert.Equal(Tone.good, dock.fitTone);
                Assert.Matches(new Regex(@"^Goes at today's biggest hold-up: waiting for a dock, 80 min lost so far\.$"), dock.fit);
            }
            else Assert.True(dock.fit == "", "a building with no room for a dock is not pointed at one");
        }

        [Fact(DisplayName = "a decision card folds to its title and timer and opens again; folding changes nothing in the game", Skip = "needs the React store (stores/uiStore.ts setEventFolded, foldedEvents), whose C# side is the HUD in the Unity game assembly")]
        public void ADecisionCardFoldsToItsTitleAndTimerAndOpensAgainFoldingChangesNothingInTheGame() { }

        [Fact(DisplayName = "a dock says why its truck is not getting on: the forklift on its load held up, or no forklift free")]
        public void ADockSaysWhyItsTruckIsNotGettingOnTheForkliftOnItsLoadHeldUpOrNoForkliftFree()
        {
            var h = Create();
            Quiet(h.s);
            // a fresh game opens with TRK-2206 loading at Dock 1
            var t = h.s.trucks["TRK-2206"];
            Assert.Equal("D1", t.assignedDock);
            List<Task> Mine() => h.s.tasks.Values.Filter(k => k.truckId == t.id);
            Assert.True(Mine().Count > 0, "its load is in jobs");
            // the forklift on one of its jobs queues for Dock 1's lane, held by the other forklift
            var job = Mine()[0];
            var f = h.s.forklifts["FL-01"];
            var o = h.s.forklifts["FL-02"];
            job.status = TaskStatus.active;
            job.forkliftId = f.id;
            f.taskId = job.id;
            h.s.locks["dock:D1"] = o.id;
            h.s.lockQueue["dock:D1"] = new List<string> { f.id };
            f.status = ForkliftStatus.queued;
            f.waitingFor = "dock:D1";
            f.blockedFor = 20;
            var w = DockWait(h.s, "D1");
            Assert.Matches(new Regex("^FL-01, on this truck's load: waiting for Dock 1's lane$"), w.title);
            Cause(w.cause, "FL-01");
            // nothing active, every forklift on other work
            foreach (var k in Mine())
            {
                k.status = TaskStatus.pending;
                k.forkliftId = null;
                k.blockedReason = "";
            }
            foreach (var x in new[] { f, o })
            {
                x.taskId = "T-other";
                x.status = ForkliftStatus.moving;
                x.waitingFor = null;
            }
            var busy = DockWait(h.s, "D1");
            Assert.Equal("Waiting for a forklift", busy.title);
            Assert.Matches(new Regex("^All 2 forklifts are busy with other work"), busy.detail);
            Assert.Matches(new Regex("^Prioritize the truck"), busy.action);
            t.priority = true;
            Assert.True(DockWait(h.s, "D1").action == "", "already prioritized");
            // a job held back by where it would go
            Mine()[0].blockedReason = "Staging lanes are full";
            Assert.Equal("Staging lanes are full.", DockWait(h.s, "D1").detail);
            Assert.True(DockWait(h.s, "D2") == null, "an empty dock has nothing to say");
        }
    }
}
