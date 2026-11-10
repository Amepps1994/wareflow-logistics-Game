using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group1Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/trucks.test.ts: trucks at the gate, on the road, at the docks and in staging, held, sent away and dispatched short.</summary>
    public class TrucksTests
    {
        [Fact(DisplayName = "an arriving truck drives to the gate and checks in")]
        public void AnArrivingTruckDrivesToTheGateAndChecksIn()
        {
            var h = Create(tutorial: true);
            Truck T() => h.s.trucks["TRK-2481"];
            Eq(T().status, TruckStatus.approaching);
            bool ok = h.Run(60, () => T().status == TruckStatus.waitingAtGate && T().checkedIn);
            Ok(ok, $"status {T().status}");
            Eq(T().assignedDock, null, "the tutorial truck waits for the player");
        }

        [Fact(DisplayName = "an assigned truck drives and reverses onto its dock without teleporting")]
        public void AnAssignedTruckDrivesAndReversesOntoItsDockWithoutTeleporting()
        {
            var h = Create(tutorial: true);
            Truck T() => h.s.trucks["TRK-2481"];
            h.Run(60, () => T().checkedIn);
            var r = h.cmd.AssignDock("TRK-2481", "D2");
            Ok(r.ok, r.message);
            Eq(h.s.docks["D2"].status, DockStatus.reserved);
            var seen = new HashSet<TruckStatus>();
            double maxStep = 0;
            for (int i = 0; i < 30 * 120 && T().status != TruckStatus.unloading; i++)
            {
                var before = new List<Vec2>(T().pts);
                h.sim.Tick();
                seen.Add(T().status);
                var pts = T().pts;
                for (int k = 0; k < pts.Count; k++) maxStep = Math.Max(maxStep, JsMath.Hypot(pts[k].x - before[k].x, pts[k].z - before[k].z));
            }
            Eq(T().status, TruckStatus.unloading);
            Ok(seen.Contains(TruckStatus.movingToDock) && seen.Contains(TruckStatus.docking), string.Join(", ", seen));
            Eq(h.s.docks["D2"].status, DockStatus.occupied);
            // the fastest any chain point may move in one tick, with a small margin for trailer swing
            Ok(maxStep < TRUCK.roadSpeed * TICK * 1.6, $"largest step {Js.Fixed(maxStep, 3)} m");
        }

        [Fact(DisplayName = "a truck assigned to a busy dock queues and docks when it frees up")]
        public void ATruckAssignedToABusyDockQueuesAndDocksWhenItFreesUp()
        {
            var h = Create(tutorial: true);
            Truck T() => h.s.trucks["TRK-2481"];
            // TRK-2489 (waiting in staging) takes Dock 2 first
            Ok(h.cmd.AssignDock("TRK-2489", "D2").ok);
            h.Run(60, () => T()?.checkedIn == true);
            var r = h.cmd.AssignDock("TRK-2481", "D2");
            Ok(r.ok);
            Match(r.message, "queued");
            Ok(h.s.docks["D2"].queue.Contains("TRK-2481"));
            bool docked = h.Run(900, () => T()?.assignedDock == "D2" && T()?.status == TruckStatus.unloading);
            Ok(docked, $"TRK-2481 is {T()?.status}");
            var first = h.s.trucks["TRK-2489"];
            Ok(first == null || first.status == TruckStatus.leaving || first.status == TruckStatus.inTransit, $"the first truck loaded and pulled away ({first?.status})");
        }

        [Fact(DisplayName = "trucks due at the same moment enter the road one at a time")]
        public void TrucksDueAtTheSameMomentEnterTheRoadOneAtATime()
        {
            var h = Create();
            Quiet(h.s);
            for (int i = 0; i < 4; i++) h.cmd.Debug.SpawnTruck(i % 2 != 0 ? TruckDirection.outbound : TruckDirection.inbound);
            double minGap = double.PositiveInfinity;
            h.Run(240, () =>
            {
                var live = h.s.trucks.Values.Filter(x => x.spawned && (x.status == TruckStatus.approaching || x.status == TruckStatus.waitingAtGate));
                for (int a = 0; a < live.Count; a++)
                    for (int b = a + 1; b < live.Count; b++)
                    {
                        var pa = live[a].pts[0];
                        var pb = live[b].pts[0];
                        minGap = Math.Min(minGap, JsMath.Hypot(pa.x - pb.x, pa.z - pb.z));
                    }
                return false;
            });
            Ok(minGap > 3, $"closest approach {Js.Fixed(minGap, 2)} m");
        }

        [Fact(DisplayName = "hold parks a truck in staging and depart sends it off site")]
        public void HoldParksATruckInStagingAndDepartSendsItOffSite()
        {
            var h = Create(tutorial: true);
            const string id = "TRK-2481";
            h.Run(60, () => h.s.trucks[id]?.checkedIn == true);
            Ok(h.cmd.HoldTruck(id, true).ok);
            Ok(h.Run(90, () => h.s.trucks[id]?.status == TruckStatus.queued && h.s.trucks[id]?.motion == null), $"status {h.s.trucks[id]?.status}");
            int? stall = h.s.trucks[id].stall;
            NotEq(stall, null);
            Eq(h.s.stalls[stall.Value], id);
            var r = h.cmd.DepartTruck(id);
            Ok(r.ok, r.message);
            Ok(h.Run(240, () => h.s.trucks[id] == null), "the truck left the map");
            Ok(!h.s.stalls.Contains(id), "its staging bay is free again");
        }

        /// <summary>The tutorial's inbound truck docked at Dock 2 by the player, with nothing off it yet.</summary>
        static SimHarness UnloadingAtDock2()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            h.Run(60, () => h.s.trucks["TRK-2481"]?.checkedIn == true);
            Ok(h.cmd.AssignDock("TRK-2481", "D2").ok);
            Ok(h.Run(200, () => h.s.trucks["TRK-2481"]?.status == TruckStatus.unloading), "docked");
            return h;
        }

        static int StillHere(SimHarness h, Shipment sh) => sh.palletIds.Count(id => h.s.pallets[id] != null);

        [Fact(DisplayName = "sending a part-unloaded truck away pays for what came off and turns back the forklifts heading for it")]
        public void SendingAPartUnloadedTruckAwayPaysForWhatCameOffAndTurnsBackTheForkliftsHeadingForIt()
        {
            var h = UnloadingAtDock2();
            var t = h.s.trucks["TRK-2481"];
            var sh = h.s.shipments[t.shipmentId];
            Task Heading() => h.s.tasks.Find(k => k.truckId == t.id && k.status == TaskStatus.active && k.from.kind == "truck" && !string.IsNullOrEmpty(k.forkliftId) && string.IsNullOrEmpty(h.s.forklifts[k.forkliftId].carried));
            Ok(h.Run(600, () => sh.picked >= 2 && Heading() != null), $"pallets off and a forklift on its way (picked {sh.picked})");
            var f = h.s.forklifts[Heading().forkliftId];
            int picked = sh.picked;
            int total = sh.totalPallets;
            double cash = h.s.economy.cash;
            int completed = h.s.metrics.completedToday;
            var r = h.cmd.DepartTruck(t.id);
            Ok(r.ok, r.message);
            Eq(f.taskId, null, "the forklift on its way turned back");
            Eq(sh.status, ShipmentStatus.delivered);
            Eq(sh.totalPallets, total, "the order size is not rewritten");
            Num(sh.revenueEarned, JsMath.Round(sh.revenue * ((double)picked / total) * (1 + ECONOMY.onTimeBonusShare)), "paid pro rata");
            Ok(h.s.economy.cash > cash, "the money is in");
            Eq(h.s.metrics.completedToday, completed + 1);
            Eq(h.s.metrics.onTimeWindow.Last(), false, "a part delivery is not an on-time one");
            Ok(h.Run(240, () => h.s.trucks[t.id] == null), "it left");
            Eq(sh.picked, picked, "nothing more came off the departing truck");
            Eq(StillHere(h, sh), picked, "only the pallets that came off stay on site");
        }

        [Fact(DisplayName = "a late delivery sent away part-unloaded still pays its penalty and counts as late")]
        public void ALateDeliverySentAwayPartUnloadedStillPaysItsPenaltyAndCountsAsLate()
        {
            var h = UnloadingAtDock2();
            var t = h.s.trucks["TRK-2481"];
            var sh = h.s.shipments[t.shipmentId];
            Ok(h.Run(600, () => sh.picked >= 2), "pallets off");
            sh.deadline = h.s.time - 60;
            double rep = h.s.reputation;
            int late = h.s.metrics.lateToday;
            Ok(h.cmd.DepartTruck(t.id).ok);
            Eq(sh.late, true);
            Ok(sh.penaltyCharged > 0, "penalised");
            Eq(h.s.metrics.lateToday, late + 1);
            Ok(h.s.reputation < rep);
        }

        [Fact(DisplayName = "sending a truck away before anything came off refuses the delivery")]
        public void SendingATruckAwayBeforeAnythingCameOffRefusesTheDelivery()
        {
            var h = UnloadingAtDock2();
            var t = h.s.trucks["TRK-2481"];
            var sh = h.s.shipments[t.shipmentId];
            Eq(sh.picked, 0);
            double rep = h.s.reputation;
            double cash = h.s.economy.cash;
            Ok(h.cmd.DepartTruck(t.id).ok);
            Eq(sh.status, ShipmentStatus.cancelled);
            Num(h.s.reputation, rep - 3);
            Num(h.s.economy.cash, cash);
            Ok(h.Run(240, () => h.s.trucks[t.id] == null), "it left");
            Ok(h.s.tasks.Values.All(k => k.truckId != t.id), "no job for it is left");
            Ok(h.s.forklifts.Values.All(f => string.IsNullOrEmpty(f.carried)), "nothing was taken off it");
        }

        [Fact(DisplayName = "an inbound truck part-unloaded and moved to staging is sent away like from its door: paid for what came off")]
        public void AnInboundTruckPartUnloadedAndMovedToStagingIsSentAwayLikeFromItsDoor()
        {
            var h = UnloadingAtDock2();
            var t = h.s.trucks["TRK-2481"];
            var sh = h.s.shipments[t.shipmentId];
            bool Busy() => h.s.tasks.Some(k => k.truckId == t.id && k.status == TaskStatus.active);
            // once two pallets are off, both forklifts are called away ("Drive here"), so the truck can be moved
            Ok(h.Run(900, () =>
            {
                if (sh.picked < 2) return false;
                foreach (var f in h.s.forklifts.Values) if (!f.manual && string.IsNullOrEmpty(f.carried)) h.cmd.ForkliftMoveTo(f.id, f.x, f.z);
                return !Busy();
            }), $"pallets off and the forklifts called away (picked {sh.picked})");
            var r0 = h.cmd.MoveTruckToStaging(t.id);
            Ok(r0.ok, r0.message);
            Ok(h.Run(120, () => TruckSystem.TruckAtRest(t) == "stall"), $"in staging ({t.status})");
            int picked = sh.picked;
            int total = sh.totalPallets;
            int aboard = t.cargo.Count;
            double cash = h.s.economy.cash;
            double rep = h.s.reputation;
            int completed = h.s.metrics.completedToday;
            var r = h.cmd.DepartTruck(t.id);
            Ok(r.ok, r.message);
            Eq(sh.status, ShipmentStatus.delivered);
            Num(sh.revenueEarned, JsMath.Round(sh.revenue * ((double)picked / total) * (1 + ECONOMY.onTimeBonusShare)), "paid pro rata");
            Ok(h.s.economy.cash > cash, "the money is in");
            Eq(h.s.metrics.completedToday, completed + 1);
            double record = rep + OnTimeReputation(rep) + REPUTATION.partial * (1 - (double)picked / total);
            Ok(Math.Abs(h.s.reputation - record) < 1e-9, $"the delivery’s own record ({Js.S(record)}), not a refusal ({Js.S(h.s.reputation)})");
            Ok(h.s.notifications.Any(n => n.title == $"{t.id} sent away with {aboard} pallets"), "told what went back");
            Ok(h.Run(240, () => h.s.trucks[t.id] == null), "it left");
            Eq(sh.picked, picked, "nothing more came off it");
            Ok(h.s.tasks.Values.All(k => k.truckId != t.id), "no job for it is left");
            Eq(StillHere(h, sh), picked, "only the pallets that came off stay on site");
        }

        /// <summary>An outbound truck short of stock, docked and part-loaded, with no forklift working it.</summary>
        static (Func<Truck> t, string shId) PartLoadedAndStalled(SimHarness h)
        {
            Quiet(h.s);
            h.cmd.HoldTruck("TRK-2481", true); // the inbound delivery stays out of the way
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "PLC-40", pallets = 8, etaMinutes = 1 });
            var sh = h.s.shipments[id];
            Eq(sh.@short, 2, "six in stock, so the order is two short");
            sh.deadline += 3000; // nothing gives up on it during the test
            Truck T() => h.s.trucks[sh.truckId];
            bool Busy() => h.s.tasks.Some(k => k.truckId == T().id && k.status == TaskStatus.active);
            Ok(h.Run(900, () => TruckSystem.TruckAtRest(T()) == "dock" && sh.loaded == 6 && !Busy()), $"loaded what there is ({sh.loaded}/{sh.totalPallets}, {T().status})");
            return (T, id);
        }

        [Fact(DisplayName = "an outbound truck moved to staging part-loaded is dispatched with its pallets rather than turned away")]
        public void AnOutboundTruckMovedToStagingPartLoadedIsDispatchedWithItsPalletsRatherThanTurnedAway()
        {
            var h = Create();
            var (t, shId) = PartLoadedAndStalled(h);
            var sh = h.s.shipments[shId];
            Ok(h.cmd.MoveTruckToStaging(t().id).ok);
            Ok(h.Run(120, () => TruckSystem.TruckAtRest(t()) == "stall"), "in staging");
            int onBoard = t().cargo.Count;
            var r = h.cmd.DepartTruck(t().id);
            Ok(r.ok, r.message);
            NotEq(sh.status, ShipmentStatus.cancelled, "not cancelled");
            Ok(h.s.notifications.Any(n => n.title == $"{t().id} dispatched part-loaded"), "told it left part-loaded");
            Ok(h.Run(900, () => sh.status == ShipmentStatus.delivered), $"delivered ({sh.status})");
            Eq(sh.loaded, onBoard);
            Num(sh.revenueEarned, JsMath.Round(sh.revenue * ((double)onBoard / sh.totalPallets) * (1 + ECONOMY.onTimeBonusShare)), "paid for the pallets on board");
        }

        [Fact(DisplayName = "holding or re-assigning a truck does not bring its offline dock back")]
        public void HoldingOrReAssigningATruckDoesNotBringItsOfflineDockBack()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            var t = h.s.trucks["TRK-2481"];
            var d2 = h.s.docks["D2"];
            var d3 = h.s.docks["D3"];
            // booked on Dock 2 while still on the road, then the door fails
            Ok(h.cmd.AssignDock(t.id, "D2").ok);
            Eq(d2.status, DockStatus.reserved);
            d2.status = DockStatus.offline;
            d2.offlineUntil = h.s.time + 600;
            Ok(h.cmd.HoldTruck(t.id, true).ok);
            Eq(d2.truckId, null);
            Eq(d2.status, DockStatus.offline, "a hold does not repair the door");
            d2.status = DockStatus.available;
            d2.offlineUntil = 0;
            Ok(h.cmd.AssignDock(t.id, "D3").ok);
            d3.status = DockStatus.offline;
            d3.offlineUntil = h.s.time + 600;
            Ok(h.cmd.AssignDock(t.id, "D2").ok);
            Eq(d3.truckId, null);
            Eq(d3.status, DockStatus.offline, "nor does moving the booking");
        }

        [Fact(DisplayName = "releasing a hold hands the truck back to the autopilot")]
        public void ReleasingAHoldHandsTheTruckBackToTheAutopilot()
        {
            var h = Create();
            Quiet(h.s);
            var t = h.s.trucks["TRK-2489"]; // outbound, waiting in staging
            Ok(h.cmd.HoldTruck(t.id, true).ok);
            Eq(t.manual, true);
            h.Run(60);
            Eq(t.assignedDock, null, "held");
            Ok(h.cmd.HoldTruck(t.id, false).ok);
            Eq(t.manual, false, "back with the autopilot");
            Ok(h.Run(60, () => !string.IsNullOrEmpty(t.assignedDock)), "the autopilot docks it again");
        }

        [Fact(DisplayName = "a short outbound truck under the player’s orders is told once that it has missed its departure")]
        public void AShortOutboundTruckUnderThePlayersOrdersIsToldOnceThatItHasMissedItsDeparture()
        {
            var h = Create();
            Quiet(h.s);
            // nothing in stock and nothing coming: the order stays short
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "TPE-48", pallets = 2, etaMinutes = 1 });
            var sh = h.s.shipments[id];
            Eq(sh.@short, 2);
            Truck T() => h.s.trucks[sh.truckId];
            Ok(h.Run(120, () => T().checkedIn), "at the gate");
            Ok(h.cmd.AssignDock(T().id, "D3").ok);
            Ok(h.Run(200, () => TruckSystem.TruckAtRest(T()) == "dock"), "docked by hand");
            string title = $"{T().id} has missed its departure";
            sh.deadline = h.s.time + sh.transitTime + EXIT_ALLOWANCE - 1; // its leave-by time has just passed
            h.Run(30);
            Eq(h.s.notifications.Count(n => n.title == title), 1, "one warning");
            Deep(h.s.notifications.FindFirst(n => n.title == title).entity, new EntityRef(EntityKind.truck, T().id), "linked to the truck");
            Eq(TruckSystem.TruckAtRest(T()), "dock", "still the player’s to dispatch");
            h.Run(60);
            Eq(h.s.notifications.Count(n => n.title == title), 1, "said once");
            // handed back to the autopilot, it leaves with what it has
            T().manual = false;
            Ok(h.Run(30, () => TruckSystem.TruckAtRest(T()) != "dock"), "the autopilot dispatched it");
            Ok(h.s.notifications.Any(n => n.title == $"{T().id} left part-loaded"));
        }

        [Fact(DisplayName = "the autopilot sends a short outbound truck off part-loaded at its leave-by time, so it still reaches the customer on time")]
        public void TheAutopilotSendsAShortOutboundTruckOffPartLoadedAtItsLeaveByTime()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.HoldTruck("TRK-2481", true); // the inbound delivery stays out of the way
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "PLC-40", pallets = 8, etaMinutes = 1 });
            var sh = h.s.shipments[id];
            Eq(sh.@short, 2, "six in stock, so the order is two short");
            Truck T() => h.s.trucks[sh.truckId];
            bool delayed = false;
            Func<bool> Watch(Func<bool> until) => () =>
            {
                delayed = delayed || Views.Tracking(h.s, sh).status == "Delayed";
                return until();
            };
            Ok(h.Run(900, Watch(() => T().status == TruckStatus.leaving)), $"the autopilot gave up on the missing pallets ({T().status}, {sh.loaded}/{sh.totalPallets})");
            Eq(sh.loaded, 6, "with what there is");
            Ok(h.s.notifications.Any(n => n.title == $"{T().id} left part-loaded"));
            double after = h.s.time - Helpers.LeaveBy(sh);
            // (sent off as the time to let it go from the door before its leave-by time came, so it pulls out by then: DockLock, round 4)
            Ok(after > -DockLock.PLANNED_LOCK_OUT - TICK && after <= TICK + 1e-9, $"pulled out by its leave-by time ({Js.Fixed(after, 3)} s after)");
            Ok(h.Run(900, Watch(() => sh.status == ShipmentStatus.delivered)), $"delivered ({sh.status})");
            Eq(sh.late, false, $"delivered {Format.ClockString(sh.steps.delivered ?? double.NaN)}, due {Format.ClockString(sh.deadline)}");
            Num(sh.penaltyCharged, 0);
            Eq(delayed, false, "never shown as Delayed: it left in time");
        }
    }
}
