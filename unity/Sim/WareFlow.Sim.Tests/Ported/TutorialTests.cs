using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Tutorial;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/tutorial.test.ts: the guided first shift (systems/progressionSystem), its reward, skipping it, and its card text.</summary>
    public class TutorialTests
    {
        const string SKIP_MESSAGE = "Tutorial skipped. Yard autopilot is on.";

        /// <summary>The dock the guided shift's express order is staged at: Dock 3 in the classic building, Dock 1 in the small unit.</summary>
        static string OutDock(SimHarness h) => h.s.shipments[h.s.trucks[TUTORIAL_OUTBOUND_TRUCK].shipmentId].plannedDock;

        /// <summary>After the order has left: the crew, an upgrade (or not now), contracts and growing, as the player clicks through them.</summary>
        static void ClickThroughTheRest(SimHarness h, double pace = 0)
        {
            foreach (var step in new[] { TUTORIAL_STEP.upgrades, TUTORIAL_STEP.contracts, TUTORIAL_STEP.grow, TUTORIAL_STEP.done })
            {
                if (pace != 0) h.Run(pace);
                h.cmd.TutorialAdvance(step);
            }
        }

        /// <summary>The yard part of the guided shift: find the delivery, dock it, watch the unload, look at the stock, send the order.</summary>
        static void PlayTheYard(SimHarness h, double pace = 0)
        {
            if (pace != 0) h.Run(pace);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            if (pace != 0) h.Run(pace);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.True(h.Run(120, () => h.s.trucks[TUTORIAL_TRUCK]?.checkedIn == true), "the tutorial truck reached the gate");
            if (pace != 0) h.Run(pace);
            // the delivery goes to the inbound door: in the north wall at a hub, Dock 2 in the classic building
            Assert.True(h.cmd.AssignDock(TUTORIAL_TRUCK, h.s.docks["N1"] != null ? "N1" : "D2").ok);
            Assert.True(h.Run(1800, () => h.s.tutorial.step == TUTORIAL_STEP.stock), "the inbound load was put away");
            if (pace != 0) h.Run(pace);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            if (pace != 0) h.Run(pace);
            Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, OutDock(h)).ok);
            Assert.True(h.Run(1800, () => h.s.tutorial.step == TUTORIAL_STEP.staff), "the outbound delivery left");
        }

        [Theory(DisplayName = "{start}: the guided shift runs from the first delivery to growing the business, pays its reward, and leaves the first decision a normal gap away")]
        [InlineData("classic")]
        [InlineData("unit")]
        public void TheGuidedShiftRunsFromTheFirstDeliveryToGrowingTheBusiness(string start)
        {
            var h = Create(tutorial: true, start: start);
            double cash = h.s.economy.cash;
            double xp = h.s.progress.xp;
            PlayTheYard(h);
            Assert.True(h.s.tutorial.active, "the shift goes on to the crew, upgrades and contracts");
            Assert.True(h.s.notifications.Any(n => n.title == "Order on its way"));
            double beforeEnd = h.s.economy.cash;
            ClickThroughTheRest(h);
            Assert.False(h.s.tutorial.active);
            Assert.True(h.s.tutorial.done);
            Assert.True(h.s.settings.autopilot);
            Assert.True(h.s.economy.cash - beforeEnd == TUTORIAL_REWARD.cash, "the reward is paid");
            Assert.True(h.s.economy.cash > cash, "and the company is better off for the shift");
            Assert.True(h.s.progress.xp - xp >= TUTORIAL_REWARD.xp, "with XP for it");
            Assert.True(h.s.economy.ledger.Any(e => e.label == "Mission: first shift" && e.amount == TUTORIAL_REWARD.cash));
            var notices = h.s.notifications.Filter(n => n.title == "Tutorial complete");
            Assert.Single(notices);
            Assert.Equal(NotificationLink.goals, notices[0].link);
            double doneAt = notices[0].t;
            Assert.True(doneAt > EVENTS.firstAfter, "the shift outlasts the default first-event time, so the gap matters");
            Assert.True(h.s.scheduler.nextEventAt >= doneAt + EVENTS.minGap, $"next event at {Js.S(h.s.scheduler.nextEventAt)}, done at {Js.S(doneAt)}");
            h.Run(EVENTS.minGap - 2);
            Assert.True(h.s.events.Count == 0, "no decision inside the gap");
        }

        [Fact(DisplayName = "the small unit plays the guided shift with vans: the delivery at the inbound door, the order staged at Dock 1")]
        public void TheSmallUnitPlaysTheGuidedShiftWithVans()
        {
            var h = Create(tutorial: true, start: "unit");
            Assert.Equal("{\"size\":1,\"expansions\":0,\"sorting\":true,\"hub\":true}", Stringify(h.s.building));
            Assert.True(h.s.docks.Count == 3, "two van doors for the orders and the inbound door");
            foreach (var t in h.s.trucks.ValuesInPlace) Assert.True(t.kind == TruckKind.van, t.id);
            Assert.Equal("D1", OutDock(h));
            Assert.True(h.s.trucks[TUTORIAL_TRUCK].cargo.Count <= 5, "a van load");
            PlayTheYard(h);
            // and every truck the clients send afterwards is a van too
            ClickThroughTheRest(h);
            // every truck seen in the yard over the next two hours (the yard can stand empty for a moment between them)
            var seen = new Dictionary<string, TruckKind>();
            h.Run(Format.SimSecondsFromGameMinutes(120), () =>
            {
                foreach (var t in h.s.trucks.ValuesInPlace) seen[t.id] = t.kind;
                return false;
            });
            Assert.True(seen.Count > 0);
            foreach (var kv in seen) Assert.True(kv.Value == TruckKind.van, $"{kv.Key} is a {kv.Value}");
        }

        [Fact(DisplayName = "buying an upgrade during the upgrade step moves the shift on")]
        public void BuyingAnUpgradeDuringTheUpgradeStepMovesTheShiftOn()
        {
            var h = Create(tutorial: true, start: "unit");
            h.s.tutorial.step = TUTORIAL_STEP.upgrades;
            var r = h.cmd.PurchaseUpgrade(UpgradeId.forkliftSpeed);
            Assert.True(r.ok, r.message);
            Assert.Equal(TUTORIAL_STEP.contracts, h.s.tutorial.step);
            // at any other step a purchase leaves the step alone
            var g = Create(tutorial: true, start: "unit");
            g.s.tutorial.step = TUTORIAL_STEP.staff;
            g.cmd.PurchaseUpgrade(UpgradeId.forkliftSpeed);
            Assert.Equal(TUTORIAL_STEP.staff, g.s.tutorial.step);
        }

        [Fact(DisplayName = "turning the delivery away during the guided shift moves on to the stock and the outbound order instead of getting stuck")]
        public void TurningTheDeliveryAwayDuringTheGuidedShiftMovesOn()
        {
            var h = Create(tutorial: true);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.True(h.Run(120, () => h.s.trucks[TUTORIAL_TRUCK]?.checkedIn == true), "the tutorial truck reached the gate");
            var r = h.cmd.DepartTruck(TUTORIAL_TRUCK);
            Assert.True(r.ok, r.message);
            Assert.True(h.Run(120, () => h.s.tutorial.step == TUTORIAL_STEP.stock), "once the truck is gone the shift moves on");
            Assert.True(h.s.tutorial.active);
            Assert.True(h.s.notifications.Any(n => n.title == "Delivery turned away" && n.body.Contains(TUTORIAL_OUTBOUND_TRUCK)), "the player is told what to do next");
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            Assert.Equal("Waiting for your dock assignment", h.s.trucks[TUTORIAL_OUTBOUND_TRUCK]?.note); // with the autopilot off, only the player can dock it
            Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, "D3").ok);
            Assert.True(h.Run(900, () => h.s.tutorial.step == TUTORIAL_STEP.staff), "the outbound delivery left");
            ClickThroughTheRest(h);
            Assert.True(h.s.tutorial.done);
            Assert.True(h.s.settings.autopilot);
        }

        [Fact(DisplayName = "the last step ends the shift at once and never twice")]
        public void TheLastStepEndsTheShiftAtOnceAndNeverTwice()
        {
            var h = Create(tutorial: true);
            h.s.tutorial.step = TUTORIAL_STEP.grow;
            h.s.time = 1000;
            h.s.scheduler.nextEventAt = 1010;
            double cash = h.s.economy.cash;
            Assert.True(h.cmd.TutorialAdvance(TUTORIAL_STEP.done).ok);
            Assert.True(h.s.tutorial.done);
            Assert.False(h.s.tutorial.active);
            Assert.Equal(1000 + EVENTS.minGap, h.s.scheduler.nextEventAt);
            Assert.Equal(cash + TUTORIAL_REWARD.cash, h.s.economy.cash);
            // a later check finds the shift over: nothing more is paid or told
            ProgressionSystem.TutorialSystem(h.Ctx());
            Assert.False(h.cmd.TutorialAdvance(TUTORIAL_STEP.done).ok);
            Assert.Equal(1, h.s.notifications.Count(n => n.title == "Tutorial complete"));
            Assert.Equal(cash + TUTORIAL_REWARD.cash, h.s.economy.cash);
        }

        [Fact(DisplayName = "skipping delays the next event by the normal gap but never pulls one closer")]
        public void SkippingDelaysTheNextEventByTheNormalGapButNeverPullsOneCloser()
        {
            var h = Create(tutorial: true);
            h.s.scheduler.nextEventAt = h.s.time + 10;
            var r = h.cmd.SkipTutorial();
            Assert.True(r.ok);
            Assert.Equal(SKIP_MESSAGE, r.message);
            Assert.Equal(h.s.time + EVENTS.minGap, h.s.scheduler.nextEventAt);
            var far = Create(tutorial: true);
            Quiet(far.s);
            double before = far.s.scheduler.nextEventAt;
            far.cmd.SkipTutorial();
            Assert.True(far.s.scheduler.nextEventAt == before, "a gap already further out is kept");
        }

        /// <summary>JSON.stringify({ tutorial, autopilot, next, cash, notes }).</summary>
        static string Snapshot(SimHarness h, double next) =>
            $"{{\"tutorial\":{Stringify(h.s.tutorial)},\"autopilot\":{Stringify(h.s.settings.autopilot)},\"next\":{Js.S(next)},\"cash\":{Js.S(h.s.economy.cash)},\"notes\":{h.s.notifications.Count}}}";

        [Fact(DisplayName = "skipping twice is harmless")]
        public void SkippingTwiceIsHarmless()
        {
            var h = Create(tutorial: true);
            var first = h.cmd.SkipTutorial();
            string snapshot = Snapshot(h, h.s.scheduler.nextEventAt);
            h.Run(5);
            double next = h.s.scheduler.nextEventAt;
            var second = h.cmd.SkipTutorial();
            Assert.Equal(first.ok, second.ok);
            Assert.Equal(first.message, second.message);
            Assert.Equal(SKIP_MESSAGE, second.message);
            Assert.True(h.s.scheduler.nextEventAt == next, "the second skip does not move the next event");
            Assert.Equal(snapshot, Snapshot(h, next));
            Assert.True(h.s.trucks.Values.All(t => !t.tutorial));
        }

        [Fact(DisplayName = "a skipped shift pays nothing and leaves the state playable")]
        public void ASkippedShiftPaysNothingAndLeavesTheStatePlayable()
        {
            var h = Create(tutorial: true);
            double cash = h.s.economy.cash;
            double xp = h.s.progress.xp;
            h.cmd.SkipTutorial();
            Assert.Equal(cash, h.s.economy.cash);
            Assert.Equal(xp, h.s.progress.xp);
            Assert.True(h.Run(60));
            Assert.False(h.s.tutorial.active);
            Assert.False(h.cmd.TutorialAdvance(3).ok, "steps cannot advance once the shift is over");
            Assert.Equal(0, h.s.tutorial.step);
        }

        [Fact(DisplayName = "a quick start was offered the guided shift but did not take it")]
        public void AQuickStartWasOfferedTheGuidedShiftButDidNotTakeIt()
        {
            var h = Create(tutorial: false);
            Assert.True(h.s.tutorial.offered);
            Assert.False(h.s.tutorial.done);
            Assert.False(h.s.tutorial.active);
            Assert.True(h.s.settings.autopilot);
            var g = Create(tutorial: true);
            Assert.True(g.s.tutorial.offered);
            Assert.True(g.s.tutorial.active);
        }

        [Fact(DisplayName = "a slow guided shift books no client trucks; once it is done, a first delivery is on its way and a first order has time to be picked")]
        public void ASlowGuidedShiftBooksNoClientTrucks()
        {
            var h = Create(tutorial: true);
            var opening = new HashSet<string>(h.s.shipments.Keys);
            // a player who reads each card for a while
            PlayTheYard(h, 60);
            List<Shipment> Fresh() => h.s.shipments.Values.Filter(sh => !opening.Contains(sh.id));
            Assert.Empty(Fresh()); // nothing booked while the shift runs
            ClickThroughTheRest(h, 30);
            double doneAt = h.s.time;
            var clients = h.s.contracts.active.Values;
            foreach (var c in clients) Assert.True(c.warnedAt == -1, $"{c.client} has no service warning");
            // nothing was booked during the shift; the yard is empty now, so a first delivery is on its way and a first order is
            // booked with time to pick it before its truck comes (it used to be every client's delivery and order at once)
            var booked = Fresh();
            var types = booked.Map(sh => sh.type.ToString());
            types.SortOrdinal();
            Assert.Equal(new[] { "inbound", "outbound" }, types);
            var order = booked.FindFirst(sh => sh.type == ShipmentType.outbound);
            Assert.True(order.eta - doneAt >= Format.SimSecondsFromGameMinutes(20), $"the order's truck is due {Js.S(JsMath.Round(Format.GameMinutes(order.eta - doneAt)))} min after the end");
            foreach (var c in clients) Assert.True(c.nextInAt >= doneAt + Format.SimSecondsFromGameMinutes(15) && c.nextOutAt >= doneAt + Format.SimSecondsFromGameMinutes(15), $"{c.client}'s flows follow");
            bool Arrived() => booked.Any(sh => !string.IsNullOrEmpty(sh.truckId) && h.s.trucks[sh.truckId]?.checkedIn == true);
            Assert.True(h.Run(Format.SimSecondsFromGameMinutes(8), Arrived), "the first client truck is at the gate within a few minutes of the end");
        }

        [Theory(DisplayName = "{start}: after a guided shift played at a new player’s pace, no order runs late in the first hour on autopilot")]
        [InlineData("classic")]
        [InlineData("unit")]
        public void AfterAGuidedShiftPlayedAtANewPlayersPaceNoOrderRunsLateInTheFirstHourOnAutopilot(string start)
        {
            // about 45 real seconds (at 1x) to read each card and act, as in a play-test where an order went Delayed by 10:23
            const double pace = 45;
            foreach (int seed in new[] { 4, 5, 8, 10 })
            {
                var h = Create(tutorial: true, seed: seed, start: start);
                PlayTheYard(h, pace);
                ClickThroughTheRest(h, pace);
                Assert.True(h.s.tutorial.done);
                var late = new List<string>();
                h.Run(Format.SimSecondsFromGameMinutes(60), () =>
                {
                    if (h.s.tick % 30 == 0)
                        foreach (var sh in h.s.shipments.ValuesInPlace)
                            if ((Describe.ShipmentStatusText(sh, h.s) == "Delayed" || sh.late) && !late.Contains(sh.id)) late.Add(sh.id);
                    return false;
                });
                Assert.True(late.Count == 0, $"seed {seed}: late within the hour: {string.Join(", ", late)}");
            }
        }

        [Theory(DisplayName = "a player who takes {pace} s at each step of the guided shift still sends its express order out on time")]
        [InlineData(15.0)]
        [InlineData(60.0)]
        public void APlayerWhoTakesTheirTimeAtEachStepStillSendsItsExpressOrderOutOnTime(double pace)
        {
            foreach (var start in new[] { "classic", "unit" })
            {
                var h = Create(tutorial: true, start: start);
                var sh = h.s.shipments["SHP-78450"];
                string delayed = "";
                bool Watch()
                {
                    if (delayed == "" && Describe.ShipmentStatusText(sh, h.s) == "Delayed") delayed = $"Delayed at {Js.S(JsMath.Round(h.s.time))} s";
                    return false;
                }
                void React() => h.Run(pace, Watch);
                React();
                h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
                React();
                h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
                Assert.True(h.Run(120, () => h.s.trucks[TUTORIAL_TRUCK]?.checkedIn == true), "the tutorial truck reached the gate");
                React();
                Assert.True(h.cmd.AssignDock(TUTORIAL_TRUCK, h.s.docks["N1"] != null ? "N1" : "D2").ok);
                Assert.True(h.Run(1800, () => Watch() || h.s.tutorial.step == TUTORIAL_STEP.stock), "the inbound load was put away");
                // a look at the stock list
                React();
                h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
                // the wait the shift imposed is not booked as a missed dock assignment
                Assert.Equal(0, sh.delays != null && sh.delays.TryGetValue(DelayCause.assign, out var assign) ? assign : 0);
                React();
                Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, OutDock(h)).ok);
                Assert.True(h.Run(3600, () => Watch() || sh.status == ShipmentStatus.delivered), $"{start}: the express order was delivered");
                Assert.True(delayed == "", $"{start}: never shown Delayed during the shift ({delayed})");
                Assert.False(sh.late, $"{start}: delivered on time");
                Assert.Equal(0, sh.penaltyCharged);
            }
        }

        [Fact(DisplayName = "the guided shift holds its express order only until the loading step: after that its clock runs")]
        public void TheGuidedShiftHoldsItsExpressOrderOnlyUntilTheLoadingStep()
        {
            var h = Create(tutorial: true);
            var sh = h.s.shipments["SHP-78450"];
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.True(h.Run(120, () => h.s.trucks[TUTORIAL_TRUCK]?.checkedIn == true), "the tutorial truck reached the gate");
            Assert.True(h.cmd.AssignDock(TUTORIAL_TRUCK, "D2").ok);
            Assert.True(h.Run(1800, () => h.s.tutorial.step == TUTORIAL_STEP.stock), "the inbound load was put away");
            // reading the stock list a long while: the order still waits. (The original read it for 600 s, 100 game minutes; since
            // the shift stops holding the yard after half an hour on a step, this reads it just under that, the longest the old
            // hold still holds alone. What a longer read does now: the test after this one.)
            h.Run(Format.SimSecondsFromGameMinutes(ProgressionSystem.TUTORIAL_WAIT_YARD) - 10);
            Assert.True(Describe.ShipmentStatusText(sh, h.s) != "Delayed", "held while the player is on the stock step");
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            double deadline = sh.deadline;
            double left = Describe.Clock(h.s, sh).left;
            // left in the yard, its clock runs: the order is the player's to send. (The original left it until it turned Delayed,
            // 45 game minutes on; since the shift hands the yard over after half an hour on a step, and from then keeps the order's
            // clock waiting for the player again, this leaves it just under that. What a longer wait does now:
            // FirstShiftDoorTests, a guided career left on the loading step.)
            h.Run(Format.SimSecondsFromGameMinutes(ProgressionSystem.TUTORIAL_WAIT_YARD) - 10);
            Assert.Null(h.s.tutorial.handoverAt);
            Assert.True(Describe.Clock(h.s, sh).left <= left - 27, $"its leave-by counts down ({Js.S(left)} min left, now {Js.S(Describe.Clock(h.s, sh).left)})");
            Assert.True(sh.deadline == deadline, "the deadline stopped moving once the order was the player’s to send");
        }

        [Fact(DisplayName = "the guided shift's stock list left two hours: the yard is handed over at half an hour, the autopilot docks TRK-2489 at an hour, and its express order goes out on time, with no detention billed for the wait")]
        public void TheGuidedShiftsStockListLeftTwoHours()
        {
            var h = Create(tutorial: true);
            var sh = h.s.shipments["SHP-78450"];
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.True(h.Run(120, () => h.s.trucks[TUTORIAL_TRUCK]?.checkedIn == true), "the tutorial truck reached the gate");
            Assert.True(h.cmd.AssignDock(TUTORIAL_TRUCK, "D2").ok);
            Assert.True(h.Run(1800, () => h.s.tutorial.step == TUTORIAL_STEP.stock), "the inbound load was put away");
            double stockAt = h.s.tutorial.stepAt.Value;
            double dockedAt = -1, detentionAtHandover = -1, detention = 0;
            h.Run(Format.SimSecondsFromGameMinutes(120), () =>
            {
                var t = h.s.trucks[TUTORIAL_OUTBOUND_TRUCK];
                if (t != null)
                {
                    detention = Math.Max(detention, t.detentionCharged);
                    if (dockedAt < 0 && !string.IsNullOrEmpty(t.assignedDock)) dockedAt = h.s.time;
                }
                if (detentionAtHandover < 0 && h.s.tutorial.handoverAt != null) detentionAtHandover = detention;
                return false;
            });
            Assert.Equal(TUTORIAL_STEP.stock, h.s.tutorial.step);
            double handover = h.s.tutorial.handoverAt ?? -1;
            double wait = Format.SimSecondsFromGameMinutes(ProgressionSystem.TUTORIAL_WAIT_YARD);
            Assert.True(handover >= stockAt + wait && handover <= stockAt + wait + 1.01, $"handed over {Js.S(Format.GameMinutes(handover - stockAt))} game min into the step");
            double own = Format.SimSecondsFromGameMinutes(ProgressionSystem.TUTORIAL_WAIT_OWN);
            // (as soon as the autopilot's own short wait has passed: the hold kept the truck's wait starting afresh)
            Assert.True(dockedAt >= stockAt + own && dockedAt <= stockAt + own + Format.SimSecondsFromGameMinutes(5), $"docked {Js.S(Format.GameMinutes(dockedAt - stockAt))} game min into the step");
            Assert.True(h.Run(Format.SimSecondsFromGameMinutes(120), () => sh.status == ShipmentStatus.delivered), "delivered");
            Assert.False(sh.late);
            Assert.Equal(0, sh.penaltyCharged);
            // none billed from the handover on (what the truck billed before it, on site since before the shift began, is the original's)
            Assert.Equal(detentionAtHandover, detention);
        }

        [Fact(DisplayName = "skipping the guided shift starts the clients’ flows from that moment instead of in a burst")]
        public void SkippingTheGuidedShiftStartsTheClientsFlowsFromThatMoment()
        {
            var h = Create(tutorial: true);
            // a long read of the welcome card: every opening flow is overdue (they were due 16 and 22 game minutes in). The
            // original read it for 1800 s, five game hours; since the shift hands the yard over after half an hour on a step,
            // and the flows start then, this reads it just under that.
            h.Run(Format.SimSecondsFromGameMinutes(ProgressionSystem.TUTORIAL_WAIT_YARD) - 10);
            int before = h.s.shipments.Count;
            h.cmd.SkipTutorial();
            double at = h.s.time;
            var next = new List<double>();
            foreach (var c in h.s.contracts.active.ValuesInPlace)
            {
                next.Add(c.nextInAt);
                next.Add(c.nextOutAt);
            }
            next.StableSort((a, b) => a - b);
            Assert.True(next[0] >= at + Format.SimSecondsFromGameMinutes(10), "the opening trucks are still in the yard: the flows start as at a fresh site");
            for (int i = 1; i < next.Count; i++)
                Assert.True(next[i] - next[i - 1] >= Format.SimSecondsFromGameMinutes(3), $"staggered, not one burst ({string.Join(", ", next.Map(t => Js.S(JsMath.Round((t - at) / 6))))} min)");
            h.Run(60);
            Assert.True(h.s.shipments.Count == before, "no burst of bookings at the skip");
        }

        [Fact(DisplayName = "the unload step says how to open the roof again, on the key the player has it on")]
        public void TheUnloadStepSaysHowToOpenTheRoofAgainOnTheKeyThePlayerHasItOn()
        {
            // the roof lifts by itself for this step and closes again after it; nothing else in the shift mentions it
            foreach (bool conveyor in new[] { false, true })
            {
                StepContext V(string roofKey = "C", string opsKey = null) => new StepContext { outDock = "1", outTo = "Leeds", vans = false, conveyor = conveyor, roofKey = roofKey, opsKey = opsKey };
                bool Says(StepCopy c, string text) => c.points != null && c.points.Any(p => p.Contains(text));
                var unload = TutorialCopy.Step(TUTORIAL_STEP.unload, V());
                Assert.True(Says(unload, "Press C, or the roof button"), $"the {(conveyor ? "conveyor" : "forklift")} unload step names the roof key");
                Assert.True(Says(TutorialCopy.Step(TUTORIAL_STEP.unload, V(roofKey: "K")), "Press K,"), "a moved key is the one named");
                Assert.True(Says(unload, "I frames the whole warehouse floor (the Operations view)"), "and the Operations view");
                Assert.True(Says(TutorialCopy.Step(TUTORIAL_STEP.unload, V(opsKey: "J")), "J frames the whole warehouse floor"));
                // the other steps are as they were
                foreach (var step in new[] { TUTORIAL_STEP.welcome, TUTORIAL_STEP.dock, TUTORIAL_STEP.stock, TUTORIAL_STEP.load })
                    Assert.True(!Stringify(TutorialCopy.Step(step, V())).Contains("roof"), $"step {step} says nothing of the roof");
            }
        }
    }
}
