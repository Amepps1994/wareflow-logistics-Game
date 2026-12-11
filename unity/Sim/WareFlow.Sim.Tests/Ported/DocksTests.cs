using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group1Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.Invariants;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/docks.test.ts: unload jobs, docks freeing up and failing, repairs, the yard autopilot and its door choices.</summary>
    public class DocksTests
    {
        static bool AtRestOutside(Truck t) => TruckSystem.TruckAtRest(t) == "stall" || TruckSystem.TruckAtRest(t) == "gate";

        static string Inbound(SimHarness h, string sku, int pallets) => ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { sku = sku, pallets = pallets, etaMinutes = 1 });

        static string Outbound(SimHarness h, string sku, int pallets, double etaMinutes = 1, double? allowanceMinutes = null) =>
            ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = sku, pallets = pallets, etaMinutes = etaMinutes, allowanceMinutes = allowanceMinutes });

        static Truck TruckOf(SimHarness h, string shipmentId) => h.s.trucks[h.s.shipments[shipmentId].truckId];

        /// <summary>A pallet of BX-M in every free staging position by the doors.</summary>
        static void FillStaging(SimHarness h)
        {
            foreach (var d in h.L().docks)
                foreach (var sid in d.stageSlots)
                    if (Helpers.SlotFree(h.s, sid)) h.s.slots[sid].palletId = Factories.CreatePallet(h.s, "BX-M", new PalletInSlot(sid)).id;
        }

        static List<Dock> DocksInOrder(SimHarness h) => h.s.docks.Values.Sorted((a, b) => a.number - b.number);

        [Fact(DisplayName = "docking an inbound truck creates one unload job per pallet")]
        public void DockingAnInboundTruckCreatesOneUnloadJobPerPallet()
        {
            var h = Create(tutorial: true);
            h.Run(60, () => h.s.trucks["TRK-2481"]?.checkedIn == true);
            h.cmd.AssignDock("TRK-2481", "D2");
            h.Run(120, () => h.s.trucks["TRK-2481"]?.status == TruckStatus.unloading);
            h.Run(0.5);
            var unloads = h.s.tasks.Values.Filter(k => k.type == TaskType.unload && k.truckId == "TRK-2481");
            Eq(unloads.Count, 8);
            Ok(unloads.All(k => k.dockId == "D2"));
        }

        [Fact(DisplayName = "a dock frees up once its truck has been served and left")]
        public void ADockFreesUpOnceItsTruckHasBeenServedAndLeft()
        {
            var h = Create();
            Quiet(h.s);
            Eq(h.s.docks["D1"].status, DockStatus.occupied);
            bool freed = h.Run(240, () => h.s.docks["D1"].status == DockStatus.available && string.IsNullOrEmpty(h.s.docks["D1"].truckId));
            Ok(freed, $"Dock 1 is {h.s.docks["D1"].status}");
            var sh = h.s.shipments["SHP-78442"];
            Eq(sh.loaded, sh.totalPallets, "the last pallet was loaded before it left");
        }

        [Fact(DisplayName = "an offline dock refuses trucks until it is repaired")]
        public void AnOfflineDockRefusesTrucksUntilItIsRepaired()
        {
            var h = Create(tutorial: true);
            var d = h.s.docks["D3"];
            d.status = DockStatus.offline;
            d.offlineUntil = h.s.time + 600;
            h.Run(60, () => h.s.trucks["TRK-2481"]?.checkedIn == true);
            var r = h.cmd.AssignDock("TRK-2481", "D3");
            Eq(r.ok, false);
            double cash = h.s.economy.cash;
            Ok(h.cmd.RepairDock("D3").ok);
            Num(h.s.economy.cash, cash - DOCK_REPAIR.cost);
            Ok(h.Run(30, () => h.s.docks["D3"].status == DockStatus.available), "repaired within half a minute");
            Ok(h.cmd.AssignDock("TRK-2481", "D3").ok);
        }

        [Fact(DisplayName = "\"Repair now\" is billed once: a click while the crew is on its way is free, and one past the credit line is refused")]
        public void RepairNowIsBilledOnce()
        {
            var h = Create();
            Quiet(h.s);
            var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.dockFault);
            var d = h.s.docks[ev.data.dockId];
            double cash = h.s.economy.cash;
            Ok(h.cmd.RepairDock(d.id).ok);
            Eq(ev.resolved, true, "the open fault card is answered");
            Num(h.s.economy.cash, cash - DOCK_REPAIR.cost);
            h.Run(1);
            Eq(d.status, DockStatus.offline, "the crew is still at work");
            var again = h.cmd.RepairDock(d.id);
            Ok(again.ok);
            Match(again.message, @"^Dock \d is already due back in \d+ s\.$");
            Num(h.s.economy.cash, cash - DOCK_REPAIR.cost, "no second bill");
            Eq(h.s.economy.ledger.Count(l => l.label.StartsWith("Repair Dock", StringComparison.Ordinal)), 1);
            Ok(h.Run(25, () => d.status != DockStatus.offline), "back online");
            // a fault left to its default can still be hurried, but not past the credit line
            var ev2 = EventSystem.TriggerEvent(h.Ctx(), EventKind.dockFault);
            var d2 = h.s.docks[ev2.data.dockId];
            Ok(h.cmd.ResolveEvent(ev2.id, "schedule").ok);
            Ok(d2.offlineUntil > h.s.time + 60, "offline for a while");
            h.s.economy.cash = CREDIT_LIMIT + 100;
            var refused = h.cmd.RepairDock(d2.id);
            Eq(refused.ok, false);
            Match(refused.message, @"credit line; \$100 of credit is left");
            Num(h.s.economy.cash, CREDIT_LIMIT + 100);
            h.s.economy.cash = 10000;
            Ok(h.cmd.RepairDock(d2.id).ok);
            Num(h.s.economy.cash, 10000 - DOCK_REPAIR.cost);
            Ok(d2.offlineUntil <= h.s.time + 18, "the wait is cut short");
        }

        [Fact(DisplayName = "the yard autopilot respects dock modes")]
        public void TheYardAutopilotRespectsDockModes()
        {
            var h = Create();
            Quiet(h.s);
            // only Dock 3 takes outbound work; the outbound truck in staging must go there
            h.cmd.SetDockMode("D2", DockMode.inbound);
            h.cmd.SetDockMode("D1", DockMode.inbound);
            h.Run(120, () => !string.IsNullOrEmpty(h.s.trucks["TRK-2489"]?.assignedDock));
            Eq(h.s.trucks["TRK-2489"]?.assignedDock, "D3");
        }

        [Fact(DisplayName = "the autopilot leaves trucks alone while it is switched off")]
        public void TheAutopilotLeavesTrucksAloneWhileItIsSwitchedOff()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            h.Run(90);
            Eq(h.s.trucks["TRK-2489"].assignedDock, null);
            Eq(h.s.trucks["TRK-2481"].assignedDock, null);
        }

        [Fact(DisplayName = "a truck pulling out keeps its dock until it is clear of the door, so the next one cannot box it in")]
        public void ATruckPullingOutKeepsItsDockUntilItIsClearOfTheDoor()
        {
            var h = Create();
            Quiet(h.s);
            var t = h.s.trucks["TRK-2206"];
            var d = h.s.docks["D1"];
            // the staged truck is queued for Dock 1 while TRK-2206 finishes loading there
            var next = h.s.trucks["TRK-2489"];
            h.cmd.AssignDock(next.id, "D1");
            Ok(h.Run(240, () => t.status == TruckStatus.leaving), "TRK-2206 leaves");
            Eq(t.clearingDock, "D1");
            Eq(d.truckId, t.id, "still held while it pulls out");
            Eq(d.status, DockStatus.reserved);
            h.Run(1);
            NotEq(next.status, TruckStatus.movingToDock, "the next truck is not sent across the way out");
            // once the leaving truck is well along the lane the dock is handed on
            Ok(h.Run(60, () => string.IsNullOrEmpty(t.clearingDock)), "released");
            Ok(t.pts.All(p => p.x > -38 + 12 || p.z > 13), "clear of the door when released");
            Ok(h.Run(10, () => next.status == TruckStatus.movingToDock || next.status == TruckStatus.docking), "then the queued truck goes in");
        }

        [Fact(DisplayName = "with a free door, a checked-in truck is sent straight to it instead of detouring through staging")]
        public void WithAFreeDoorACheckedInTruckIsSentStraightToIt()
        {
            var h = Create();
            Quiet(h.s);
            var t = h.s.trucks["TRK-2481"];
            var seen = new List<TruckStatus>();
            Ok(h.Run(240, () =>
            {
                if (!seen.Contains(t.status)) seen.Add(t.status);
                return Helpers.IsDockedStatus(t);
            }), $"docked ({t.status})");
            Ok(!seen.Contains(TruckStatus.queued), $"went {string.Join(" → ", seen)}");
            var sh = h.s.shipments[t.shipmentId];
            // (one half-second sample at most: the doors are all taken for a moment while TRK-2206 is let go from Dock 1 before it
            // pulls away, round 4's dock routine)
            Ok((sh.delays.TryGetValue(DelayCause.dock, out var lost) ? lost : 0) <= 0.5 + 1e-9, $"no dock shortage was booked while doors stood free ({Js.S(lost)} s)");
        }

        [Fact(DisplayName = "with the racks and staging full, a free door goes to a waiting outbound truck before another inbound one")]
        public void WithTheRacksAndStagingFullAFreeDoorGoesToAWaitingOutboundTruckFirst()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            var inb = h.s.trucks["TRK-2481"];
            var outb = h.s.trucks["TRK-2489"]; // outbound, waiting in staging from the start
            Ok(h.Run(120, () => AtRestOutside(inb)), $"inbound waiting ({inb.status})");
            FillRacks(h);
            FillStaging(h);
            // first come first served would give the inbound truck the next door
            inb.waitStartAt = 0;
            outb.waitStartAt = h.s.time;
            h.cmd.SetAutopilot(true);
            h.Run(5);
            Eq(inb.assignedDock, null, "held back while nothing could be put away and an outbound truck waits");
            Ok(h.Run(10, () => !string.IsNullOrEmpty(outb.assignedDock)), "the outbound truck gets the door");
            Eq(inb.assignedDock, null);
        }

        [Fact(DisplayName = "while an outbound truck waits, an inbound one whose load would not all fit leaves the door to it")]
        public void WhileAnOutboundTruckWaitsAnInboundOneWhoseLoadWouldNotAllFitLeavesTheDoorToIt()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            var inb = h.s.trucks["TRK-2481"];
            var outb = h.s.trucks["TRK-2489"]; // outbound, waiting in staging from the start
            Ok(h.Run(120, () => AtRestOutside(inb)), $"inbound waiting ({inb.status})");
            FillRacks(h);
            // a little staging left, but less than the truck carries: it would unload part and then hold the door
            var L = h.L();
            int left = inb.cargo.Count - 1;
            foreach (var d in L.docks)
            {
                foreach (var sid in d.stageSlots)
                {
                    if (!Helpers.SlotFree(h.s, sid)) continue;
                    if (left > 0)
                    {
                        left--;
                        continue;
                    }
                    h.s.slots[sid].palletId = Factories.CreatePallet(h.s, "BX-M", new PalletInSlot(sid)).id;
                }
            }
            inb.waitStartAt = 0;
            outb.waitStartAt = h.s.time;
            h.cmd.SetAutopilot(true);
            Ok(h.Run(10, () => !string.IsNullOrEmpty(outb.assignedDock)), "the outbound truck gets a door");
            Eq(inb.assignedDock, null, "held back while its load does not fit");
            // it says why, and the wait is booked to rack space, not to a dock nobody assigned
            Eq(inb.waitCause, DelayCause.storage);
            h.Run(2);
            if (TruckSystem.TruckAtRest(inb) == "stall") Match(inb.note, "Storage too full to unload");
            Eq(DelaySystem.DelayCauseOf(h.Ctx(), inb), AtRestOutside(inb) ? DelayCause.storage : (DelayCause?)null);
        }

        [Fact(DisplayName = "an inbound truck kept off the outbound doors for lack of room still takes an inbound-only door")]
        public void AnInboundTruckKeptOffTheOutboundDoorsForLackOfRoomStillTakesAnInboundOnlyDoor()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            var inb = h.s.trucks["TRK-2481"];
            var outb = h.s.trucks["TRK-2489"]; // outbound, waiting in staging from the start
            // (and Dock 1 clear: TRK-2206 is let go from it before it pulls away, round 4's dock routine)
            Ok(h.Run(120, () => AtRestOutside(inb) && string.IsNullOrEmpty(h.s.docks["D1"].truckId)));
            FillRacks(h);
            var L = h.L();
            int left = inb.cargo.Count - 1;
            foreach (var d in L.docks)
            {
                foreach (var sid in d.stageSlots)
                {
                    if (!Helpers.SlotFree(h.s, sid)) continue;
                    if (left-- > 0) continue;
                    h.s.slots[sid].palletId = Factories.CreatePallet(h.s, "BX-M", new PalletInSlot(sid)).id;
                }
            }
            // Dock 1 takes deliveries only; the outbound truck could never use it
            h.cmd.SetDockMode("D1", DockMode.inbound);
            foreach (var d in h.s.docks.Values) if (d.id != "D1") d.status = DockStatus.offline;
            inb.waitStartAt = 0;
            h.cmd.SetAutopilot(true);
            Ok(h.Run(10, () => !string.IsNullOrEmpty(inb.assignedDock)), "Dock 1 is no use to the outbound truck, so the delivery gets it");
            Eq(inb.assignedDock, "D1");
            Eq(outb.assignedDock, null);
        }

        [Fact(DisplayName = "a delivery for the cold room at a door does not count against the general racks")]
        public void ADeliveryForTheColdRoomAtADoorDoesNotCountAgainstTheGeneralRacks()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            h.s.progress.level = 3;
            h.s.economy.cash = 1e6;
            Ok(h.cmd.PurchaseUpgrade(UpgradeId.coldRoom).ok);
            var cold = TruckOf(h, Inbound(h, "PEA-F", 6));
            var general = h.s.trucks["TRK-2481"];
            Ok(h.Run(300, () => AtRestOutside(cold)));
            int before = DockSystem.StorageRoom(h.Ctx(), general);
            int coldBefore = DockSystem.StorageRoom(h.Ctx(), cold);
            Ok(h.cmd.AssignDock(cold.id, "D1").ok);
            Eq(DockSystem.StorageRoom(h.Ctx(), general), before, "its frozen pallets go to the cold room, not to the general racks");
            // a second general delivery at a door does count
            Ok(h.Run(300, () => AtRestOutside(general)));
            var other = TruckOf(h, Inbound(h, "BX-M", 4));
            int roomForOther = DockSystem.StorageRoom(h.Ctx(), other);
            Ok(h.cmd.AssignDock(general.id, "D2").ok);
            Eq(DockSystem.StorageRoom(h.Ctx(), other), roomForOther - general.cargo.Count);
            // and a second cold delivery counts the first one, still aboard at its door
            var cold2 = TruckOf(h, Inbound(h, "PEA-F", 2));
            Ok(DockSystem.StorageRoom(h.Ctx(), cold2) <= coldBefore - cold.cargo.Count + 1);
        }

        [Fact(DisplayName = "with every door held by an inbound truck that cannot unload, the autopilot parks one in staging for a waiting outbound truck")]
        public void WithEveryDoorHeldByAnInboundTruckThatCannotUnloadTheAutopilotParksOneInStaging()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            var outb = h.s.trucks["TRK-2489"]; // outbound, waiting in staging from the start
            var ids = new List<string>();
            for (int k = 0; k < 3; k++) ids.Add(Inbound(h, "BX-M", 6));
            List<Truck> Ins() => ids.Map(id => TruckOf(h, id));
            Ok(h.Run(400, () => Ins().All(AtRestOutside)), "deliveries checked in");
            var docks = DocksInOrder(h);
            Ok(docks.Count <= 3);
            // docked by the autopilot earlier, when there was room; storage has filled since
            var first = Ins().GetRange(0, docks.Count);
            for (int i = 0; i < first.Count; i++)
            {
                Ok(h.cmd.AssignDock(first[i].id, docks[i].id).ok);
                first[i].manual = false;
            }
            FillRacks(h);
            FillStaging(h);
            Ok(h.Run(300, () => Ins().GetRange(0, docks.Count).All(t => t.status == TruckStatus.waiting && t.waitCause == DelayCause.storage)), "stuck at every door");
            Eq(outb.assignedDock, null);
            h.cmd.SetAutopilot(true);
            Ok(h.Run(120, () => !string.IsNullOrEmpty(outb.assignedDock)), "a door is freed for the outbound truck");
            var parked = Ins().Filter(t => TruckSystem.TruckAtRest(t) == "stall" || t.goal?.kind == "stall");
            Eq(parked.Count, 1, "one inbound truck makes way");
            Ok(h.s.notifications.Any(n => n.title == $"{parked[0].id} moved to staging bay {(parked[0].stall ?? 0) + 1}"));
            Ok(h.Run(600, () => Helpers.IsDockedStatus(outb) && outb.status == TruckStatus.loading), $"the outbound truck loads ({outb.status}: {outb.note})");
        }

        /// <summary>Deliveries docked at the first doors, the racks filled but for `room` slots, staging full: run until each is stuck.</summary>
        static (List<string> ids, Func<List<Truck>> ins) StuckAtDoors(SimHarness h, int[] loads, int room = 0, string sku = "BX-M")
        {
            var ids = new List<string>();
            foreach (var pallets in loads) ids.Add(Inbound(h, sku, pallets));
            List<Truck> Ins() => ids.Map(id => TruckOf(h, id));
            Ok(h.Run(400, () => Ins().All(AtRestOutside)), "deliveries checked in");
            var docks = DocksInOrder(h);
            var trucks = Ins();
            for (int i = 0; i < trucks.Count; i++)
            {
                Ok(h.cmd.AssignDock(trucks[i].id, docks[i].id).ok);
                trucks[i].manual = false;
            }
            var filled = FillRacks(h);
            foreach (var p in filled.GetRange(0, Math.Min(room, filled.Count)))
            {
                if (!(p.loc is PalletInSlot ps)) continue;
                h.s.slots[ps.slotId].palletId = null;
                h.s.pallets.Remove(p.id);
            }
            FillStaging(h);
            Ok(h.Run(300, () => Ins().All(t => t.status == TruckStatus.waiting && t.waitCause == DelayCause.storage)), "stuck at every door");
            return (ids, Ins);
        }

        static int HasPicked(SimHarness h, Truck t) => h.s.shipments[t.shipmentId].picked > 0 ? 1 : 0;

        [Fact(DisplayName = "with every door and staging bay taken by deliveries that cannot unload, the autopilot sends one away for a waiting outbound truck once the jam has lasted")]
        public void WithEveryDoorAndStagingBayTakenTheAutopilotSendsOneAwayOnceTheJamHasLasted()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            var outb = h.s.trucks["TRK-2489"]; // outbound, waiting in staging from the start
            Eq(h.s.docks.Count, 3);
            // room for a few pallets only: some loads come off before storage fills up
            var (_, ins) = StuckAtDoors(h, new[] { 8, 4, 6 }, 5);
            // and every staging bay is taken
            h.s.stalls = h.s.stalls.Map(id => id ?? "TRK-0000");
            h.Run(TRUCK.jamSendAway + 5);
            // the cheapest to send away: part-unloaded first (what came off is received), then the fewest pallets left
            var order = ins().Sorted((a, b) =>
            {
                int d = HasPicked(h, b) - HasPicked(h, a);
                return d != 0 ? d : a.cargo.Count - b.cargo.Count;
            });
            Ok(h.s.shipments[order[0].shipmentId].picked > 0, "part of a load came off");
            // a delivery the player prioritised is left alone
            Ok(h.cmd.PrioritizeTruck(order[0].id).ok);
            var pick = order[1];
            int left = pick.cargo.Count;
            var sh = h.s.shipments[pick.shipmentId];
            double rep = h.s.reputation;
            // the deliveries have waited longer than that already: the clock starts with the jam
            h.cmd.SetAutopilot(true);
            h.Run(TRUCK.jamSendAway - 2);
            Eq(outb.assignedDock, null, "no delivery is refused at once");
            Ok(ins().All(t => !string.IsNullOrEmpty(t.assignedDock)), "all three still at their doors");
            Ok(h.Run(30, () => !string.IsNullOrEmpty(outb.assignedDock)), "a door is freed for the outbound truck");
            Eq(pick.status, TruckStatus.leaving);
            Eq(ins().Count(t => t.status == TruckStatus.leaving), 1, "one delivery is sent away");
            Ok(h.s.notifications.Any(n => n.title == $"{pick.id} sent away with {left} pallet{(left == 1 ? "" : "s")}"));
            if (sh.picked > 0)
            {
                Eq(sh.status, ShipmentStatus.delivered, "what came off is received");
                Ok(sh.revenueEarned > 0 && sh.picked < sh.totalPallets);
            }
            else
            {
                Eq(sh.status, ShipmentStatus.cancelled);
                Ok(h.s.reputation < rep);
            }
            Ok(h.Run(600, () => Helpers.IsDockedStatus(outb) && outb.status == TruckStatus.loading), $"the outbound truck loads ({outb.status}: {outb.note})");
        }

        [Fact(DisplayName = "no delivery is sent away for an outbound truck whose order is wholly short of stock")]
        public void NoDeliveryIsSentAwayForAnOutboundTruckWhoseOrderIsWhollyShortOfStock()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            h.cmd.HoldTruck("TRK-2489", true); // the starting outbound truck stays out of the way
            var (ids, ins) = StuckAtDoors(h, new[] { 8, 4, 6 }, 0, "GLV-N");
            h.s.stalls = h.s.stalls.Map(id => id ?? "TRK-0000");
            // what came off earlier is relabelled, so the product is out of stock
            foreach (var p in h.s.pallets.Values) if (p.sku == "GLV-N" && p.loc.kind == "slot") p.sku = "BX-M";
            var osh = h.s.shipments[Outbound(h, "GLV-N", 3)];
            var outb = h.s.trucks[osh.truckId];
            Ok(h.Run(400, () => TruckSystem.TruckAtRest(outb) == "gate"), "the outbound truck waits at the gate");
            Eq(osh.@short, osh.totalPallets);
            h.cmd.SetAutopilot(true);
            h.Run(TRUCK.jamSendAway * 3);
            Ok(ids.All(id => h.s.shipments[id].status != ShipmentStatus.cancelled && h.s.shipments[id].status != ShipmentStatus.delivered), "nothing refused");
            Ok(ins().All(t => !string.IsNullOrEmpty(t.assignedDock)));
        }

        [Fact(DisplayName = "no delivery is sent away while an outbound truck holds a door that went offline under it")]
        public void NoDeliveryIsSentAwayWhileAnOutboundTruckHoldsADoorThatWentOfflineUnderIt()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            var outb = h.s.trucks["TRK-2489"]; // outbound, waiting in staging from the start
            Ok(h.cmd.AssignDock(outb.id, "D3").ok);
            Ok(h.Run(300, () => outb.status == TruckStatus.loading), "loading at Dock 3");
            // Dock 3 goes down under it
            h.s.docks["D3"].status = DockStatus.offline;
            h.s.docks["D3"].offlineUntil = h.s.time + 3000;
            var (ids, ins) = StuckAtDoors(h, new[] { 8, 6 }, 0);
            Eq(h.s.docks["D3"].truckId, outb.id);
            // and another order's truck waits at the gate with every bay taken
            h.s.stalls = h.s.stalls.Map(id => id ?? "TRK-0000");
            var next = TruckOf(h, Outbound(h, "BX-M", 2));
            Ok(h.Run(400, () => TruckSystem.TruckAtRest(next) == "gate"), "the next outbound truck waits at the gate");
            h.cmd.SetAutopilot(true);
            h.Run(TRUCK.jamSendAway * 3);
            Ok(ids.All(id => h.s.shipments[id].status != ShipmentStatus.cancelled && h.s.shipments[id].status != ShipmentStatus.delivered), "nothing refused");
            Ok(ins().All(t => !string.IsNullOrEmpty(t.assignedDock)));
        }

        [Fact(DisplayName = "a delivery held back for rack space stops saying so once no outbound truck waits and its load fits")]
        public void ADeliveryHeldBackForRackSpaceStopsSayingSoOnceNoOutboundTruckWaitsAndItsLoadFits()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            var inb = h.s.trucks["TRK-2481"];
            var outb = h.s.trucks["TRK-2489"]; // outbound, waiting in staging from the start
            Ok(h.Run(120, () => AtRestOutside(inb)));
            var filled = FillRacks(h);
            var L = h.L();
            int left = inb.cargo.Count - 1;
            foreach (var d in L.docks)
            {
                foreach (var sid in d.stageSlots)
                {
                    if (!Helpers.SlotFree(h.s, sid)) continue;
                    if (left-- > 0) continue;
                    h.s.slots[sid].palletId = Factories.CreatePallet(h.s, "BX-M", new PalletInSlot(sid)).id;
                }
            }
            inb.waitStartAt = 0;
            outb.waitStartAt = h.s.time;
            h.cmd.SetAutopilot(true);
            Ok(h.Run(10, () => !string.IsNullOrEmpty(outb.assignedDock)));
            Eq(inb.waitCause, DelayCause.storage);
            // the other doors go down and the racks empty: no door to give it, but storage is no longer why it waits
            foreach (var d in h.s.docks.Values) if (string.IsNullOrEmpty(d.truckId)) d.status = DockStatus.offline;
            foreach (var p in filled)
            {
                if (!(p.loc is PalletInSlot ps)) continue;
                h.s.slots[ps.slotId].palletId = null;
                h.s.pallets.Remove(p.id);
            }
            h.Run(2);
            Eq(inb.assignedDock, null);
            Eq(inb.waitCause, null);
            NoMatch(inb.note, "Storage too full");
        }

        [Fact(DisplayName = "an inbound truck whose cargo goes to the cold room is not held back from a door while only the general racks are full")]
        public void AnInboundTruckWhoseCargoGoesToTheColdRoomIsNotHeldBackWhileOnlyTheGeneralRacksAreFull()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.SetAutopilot(false);
            h.s.progress.level = 3;
            Ok(h.cmd.PurchaseUpgrade(UpgradeId.coldRoom).ok);
            h.cmd.HoldTruck("TRK-2481", true); // the general-goods delivery stays out of the way
            string id = Inbound(h, "PEA-F", 4);
            var sh = h.s.shipments[id];
            Truck Inb() => h.s.trucks[sh.truckId];
            var outb = h.s.trucks["TRK-2489"]; // outbound, waiting in staging from the start
            Ok(h.Run(300, () => AtRestOutside(Inb())), $"frozen goods waiting ({Inb().status})");
            FillRacks(h);
            FillStaging(h);
            // one door to be had, and the inbound truck has waited longest
            var open = h.s.docks.Values.Filter(d => string.IsNullOrEmpty(d.truckId) && d.status == DockStatus.available);
            for (int k = 1; k < open.Count; k++) open[k].status = DockStatus.offline;
            Inb().waitStartAt = 0;
            outb.waitStartAt = h.s.time;
            h.cmd.SetAutopilot(true);
            Ok(h.Run(10, () => !string.IsNullOrEmpty(Inb().assignedDock)), $"the cold room has room for it, so the door is its ({Inb().status})");
            Eq(outb.assignedDock, null, "the outbound truck waits its turn");
        }

        [Fact(DisplayName = "an outbound truck waiting at the only loading door for stock it cannot have yet gives the door up to a truck that is ready to load")]
        public void AnOutboundTruckWaitingAtTheOnlyLoadingDoorForStockGivesTheDoorUpToATruckReadyToLoad()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            // the unit's doors: Dock 1 loads orders, the other (the conveyor door) takes deliveries only
            foreach (var d in s.docks.Values) d.mode = d.id == "D1" ? DockMode.outbound : DockMode.inbound;
            int InRacks(string sku) => s.pallets.Values.Count(p => p.sku == sku && p.loc is PalletInSlot ps && h.L().slots[ps.slotId]?.kind == SlotKind.rack);
            // an order for a product the racks hold none of: its truck docks and waits for stock, with a long leave-by
            var none = Products.PRODUCTS.FindFirst(p => p.storage != StorageType.cold && InRacks(p.sku) == 0);
            string shortId = Outbound(h, none.sku, 3, 2, 240);
            var shortT = s.trucks[s.shipments[shortId].truckId];
            // (35 minutes: it is locked onto the door first, round 4's dock routine)
            Ok(h.Run(35 * SIM_SECONDS_PER_GAME_MINUTE, () => shortT.assignedDock == "D1" && shortT.status == TruckStatus.waiting && shortT.waitCause == DelayCause.stock), $"at the door waiting for stock ({shortT.status}: {shortT.note})");
            // an order for a product in stock: picked ahead of its truck, which then finds the door taken
            var stocked = Products.PRODUCTS.FindFirst(p => InRacks(p.sku) >= 2);
            string readyId = Outbound(h, stocked.sku, 2, 25);
            var ready = s.trucks[s.shipments[readyId].truckId];
            Ok(h.Run(45 * SIM_SECONDS_PER_GAME_MINUTE, () => ready.checkedIn && s.shipments[readyId].picked == 2), $"picked and checked in ({ready.status}: {ready.note}, picked {s.shipments[readyId].picked})");
            // the stock-out truck makes way: a staging bay for it, Dock 1 for the ready one
            Ok(h.Run(10 * SIM_SECONDS_PER_GAME_MINUTE, () => ready.assignedDock == "D1"), $"the ready truck gets the door ({ready.status}: {ready.note}; {shortT.id} {shortT.status}: {shortT.note})");
            Ok(shortT.goal?.kind == "stall" || TruckSystem.TruckAtRest(shortT) == "stall", $"{shortT.id} in a staging bay ({shortT.status}: {shortT.note})");
            Ok(s.notifications.Any(n => n.title == $"{shortT.id} moved to staging bay {(shortT.stall ?? 0) + 1}"), "the player is told");
            Ok(h.Run(30 * SIM_SECONDS_PER_GAME_MINUTE, () => s.shipments[readyId].loaded == 2 && ready.assignedDock == null), $"the ready truck loads and leaves ({ready.status}: {ready.note})");
            // with the door free again and nobody ready waiting, the stock-out truck gets it back to wait for its stock
            Ok(h.Run(15 * SIM_SECONDS_PER_GAME_MINUTE, () => shortT.assignedDock == "D1"), $"the door back ({shortT.status}: {shortT.note})");
            Assert.Empty(CheckInvariants(s));
        }
    }
}
