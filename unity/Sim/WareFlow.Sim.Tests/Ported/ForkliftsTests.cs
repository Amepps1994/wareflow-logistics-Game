using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Tests.Ported.Group2Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/forklifts.test.ts: dispatch, lane locks, charging, manual orders and holding position.</summary>
    [Collection(Group2StaticHooks.Name)]
    public class ForkliftsTests
    {
        static bool Empty(string x) => string.IsNullOrEmpty(x);

        /// <summary>Both forklifts idle on the open floor at chosen spots, nothing else going on.</summary>
        static SimHarness IdleFleet()
        {
            var h = Create();
            Quiet(h.s);
            // (round 5: an idle fleet stays idle: the cycle counts, which a quiet site books for a free forklift, switched off)
            h.cmd.SetCycleCounts(false);
            h.Run(240, () => h.s.forklifts.Values.All(f => Empty(f.taskId) && f.steps.Count == 0) && h.s.trucks["TRK-2206"] == null);
            foreach (var k in h.s.tasks.Values) h.s.tasks.Remove(k.id);
            foreach (var p in h.s.pallets.Values) p.taskId = null;
            h.cmd.SetAutopilot(false);
            // The fleet as the opening has always left it (these tests' premises): FL-01 parked in the bay at x -12.6 and
            // FL-02 standing on the cross aisle by Dock 1. Since the dock routine (round 4: TRK-2206 is let go from its door
            // before it pulls away) the two finish the opening the other way round, so they are put back.
            var f1 = h.s.forklifts["FL-01"];
            var f2 = h.s.forklifts["FL-02"];
            Pose(f1, -12.623582274808888, -27.5, -Math.PI / 2, 0.05, "P:-12.6", 4.15);
            Pose(f2, -33.82136362089417, -23.35, 0, FORKLIFT.travelForkHeight, null, 0);
            return h;
        }

        /// <summary>An idle forklift set where and how it stands: parked in a bay (how far into it) or not.</summary>
        static void Pose(Forklift f, double x, double z, double heading, double fork, string parkedAt, double parked)
        {
            f.x = f.prevX = x;
            f.z = f.prevZ = z;
            f.heading = f.prevHeading = heading;
            f.fork = f.prevFork = fork;
            f.parkedAt = parkedAt;
            f.parked = parked;
            f.steps = new List<ForkliftStep>();
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.speed = 0;
        }

        static void Place(Forklift f, double x, double z)
        {
            f.x = x;
            f.z = z;
            f.parked = 0;
            f.parkedAt = null;
        }

        [Fact(DisplayName = "the nearest available forklift gets the job")]
        public void TheNearestAvailableForkliftGetsTheJob()
        {
            var h = IdleFleet();
            var L = h.L();
            // a stored pallet on the east side of the racks, FL-02 parked east, FL-01 west
            string slotId = L.rackSlotIds.First(id => !Empty(h.s.slots[id].palletId) && L.slots[id].group == 4);
            var pallet = h.s.pallets[h.s.slots[slotId].palletId];
            var f1 = h.s.forklifts["FL-01"];
            var f2 = h.s.forklifts["FL-02"];
            Place(f1, -44.2, -24.2);
            Place(f2, -12.6, -24.2);
            string dest = L.docks[2].stageSlots[0];
            var task = Factories.CreateTask(h.s, TaskType.move, new EndpointSlot(slotId), new EndpointSlot(dest), new TaskOpts { palletId = pallet.id, destSlot = dest, priority = 60 });
            h.Run(0.5);
            Assert.Equal("FL-02", task.forkliftId);
            Assert.True(h.Run(120, () => h.s.tasks[task.id] == null), "the move finished");
            var loc = Assert.IsType<PalletInSlot>(h.s.pallets[pallet.id].loc);
            Assert.Equal(dest, loc.slotId);
        }

        [Fact(DisplayName = "narrow zones are held by one forklift at a time")]
        public void NarrowZonesAreHeldByOneForkliftAtATime()
        {
            var h = Create(seed: 9);
            h.s.economy.cash += 50000;
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            int violations = 0;
            h.Run(900, () =>
            {
                foreach (var kv in h.s.locks)
                {
                    var f = h.s.forklifts[kv.Value];
                    if (f == null || !f.locks.Contains(kv.Key)) violations++;
                }
                var held = new Dictionary<string, string>();
                foreach (var f in h.s.forklifts.Values)
                {
                    foreach (var z in f.locks)
                    {
                        if (held.ContainsKey(z) && held[z] != f.id) violations++;
                        held[z] = f.id;
                    }
                }
                // for (const ev of h.s.events) if (!ev.resolved) h.cmd.resolveEvent(ev.id, ev.defaultOption): autoResolve's loop
                AutoResolve(h);
                return false;
            });
            Assert.Equal(0, violations);
        }

        [Fact(DisplayName = "a forklift low on battery drives to a charger and charges")]
        public void AForkliftLowOnBatteryDrivesToAChargerAndCharges()
        {
            var h = IdleFleet();
            var f = h.s.forklifts["FL-01"];
            f.battery = h.s.settings.chargeThreshold - 5;
            Assert.True(h.Run(60, () => f.status == ForkliftStatus.charging), $"status {f.status}");
            Assert.False(Empty(f.chargerId));
            double before = f.battery;
            h.Run(30);
            Assert.True(f.battery > before + 5, $"battery {Js.Fixed(before, 1)} → {Js.Fixed(f.battery, 1)}");
        }

        [Fact(DisplayName = "a forklift on its way to a charger reads as heading there, then charging, then parked there once charged")]
        public void AForkliftOnItsWayToAChargerReadsAsHeadingThereThenChargingThenParked()
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            f.battery = h.s.settings.chargeThreshold - 5;
            Assert.True(h.Run(10, () => !Empty(f.chargerId)), "sets off for a charger");
            string c = f.chargerId;
            // the charger is booked as it sets off: it used to read "Parked at charger C1" all the way there
            Assert.Equal($"Heading to charger {c}", Describe.ForkliftActivity(h.s, f, L));
            Assert.True(h.Run(60, () => f.status == ForkliftStatus.charging), $"plugged in ({f.status})");
            Assert.Equal($"Charging at {c}", Describe.ForkliftActivity(h.s, f, L));
            f.battery = FORKLIFT.chargeTarget - 0.1;
            // the tick the charge ends its finished steps are still listed (cleared on the next): it is parked there already
            Assert.True(h.Run(10, () => f.steps.Count > 0 && f.stepIndex >= f.steps.Count), "charged");
            Assert.Equal($"Parked at charger {c}", Describe.ForkliftActivity(h.s, f, L));
            Assert.True(h.Run(10, () => f.steps.Count == 0), "steps cleared");
            Assert.Equal($"Parked at charger {c}", Describe.ForkliftActivity(h.s, f, L));
        }

        [Fact(DisplayName = "broken or flat forklifts are not given work")]
        public void BrokenOrFlatForkliftsAreNotGivenWork()
        {
            var h = Create();
            var f = h.s.forklifts["FL-01"];
            Assert.True(TaskSystem.ForkliftAvailable(h.s, f));
            f.brokenUntil = h.s.time + 60;
            Assert.False(TaskSystem.ForkliftAvailable(h.s, f));
            f.brokenUntil = 0;
            f.battery = 3;
            Assert.False(TaskSystem.ForkliftAvailable(h.s, f));
        }

        [Fact(DisplayName = "a manual pick-up waits for orders, then stores where the player says")]
        public void AManualPickUpWaitsForOrdersThenStoresWhereThePlayerSays()
        {
            var h = IdleFleet();
            var L = h.L();
            string slotId = L.rackSlotIds.First(id => !Empty(h.s.slots[id].palletId));
            string pid = h.s.slots[slotId].palletId;
            var r = h.cmd.ForkliftPickUp("FL-01", pid);
            Assert.True(r.ok, r.message);
            Assert.True(h.Run(90, () => h.s.pallets[pid].loc.kind == "forklift"), "picked up");
            string target = L.rackSlotIds.First(id => Empty(h.s.slots[id].palletId) && Empty(h.s.slots[id].reservedBy) && L.slots[id].zone == SlotZone.general);
            var r2 = h.cmd.ForkliftStoreAt("FL-01", target);
            Assert.True(r2.ok, r2.message);
            Assert.True(h.Run(120, () => h.s.pallets[pid].loc.kind == "slot"), "stored");
            Assert.Equal(target, Assert.IsType<PalletInSlot>(h.s.pallets[pid].loc).slotId);
        }

        [Fact(DisplayName = "a pallet picked up with no order after it is put away by the forklift itself, and the player is told where")]
        public void APalletPickedUpWithNoOrderAfterItIsPutAwayByTheForkliftItself()
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            string slotId = L.rackSlotIds.First(id => !Empty(h.s.slots[id].palletId));
            string pid = h.s.slots[slotId].palletId;
            Assert.True(h.cmd.ForkliftPickUp("FL-01", pid).ok);
            Assert.True(h.Run(90, () => h.s.pallets[pid].loc.kind == "forklift"), "picked up");
            Assert.True(h.Run(120, () => !Empty(h.s.tasks[f.taskId ?? ""]?.destSlot)), "gives up waiting for orders");
            string dest = h.s.tasks[f.taskId].destSlot;
            // it used to put the pallet away without a word
            var note = h.s.notifications.Find(n => n.title == $"FL-01 is putting {pid} away");
            Assert.True(note != null, "the player is told");
            Assert.Matches(new Regex("^No order came for it in \\d+ min, so it is (storing it at|returning it to) "), note.body);
            Assert.True(note.body.Contains(L.slots[dest].label), note.body);
            Assert.True(h.Run(120, () => Empty(f.taskId)), "stored");
            Assert.Equal(dest, Assert.IsType<PalletInSlot>(h.s.pallets[pid].loc).slotId);
            Assert.False(f.manual, "and back on automatic work");
        }

        /// <summary>Four forklifts working one small site, where the cross aisle gets busy.</summary>
        static SimHarness BusyFleet()
        {
            var h = Create(seed: 9);
            h.s.economy.cash += 50000;
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            return h;
        }

        [Fact(DisplayName = "forklifts queue for a lane clear of every lane mouth")]
        public void ForkliftsQueueForALaneClearOfEveryLaneMouth()
        {
            var h = BusyFleet();
            var ms = NavGraph.Mouths(h.L());
            int waits = 0;
            var inMouth = new List<string>();
            h.Run(900, () =>
            {
                foreach (var f in h.s.forklifts.Values)
                {
                    if (Empty(f.waitingFor) || Math.Abs(f.z - INTERIOR.crossZ) > 1.3) continue;
                    waits++;
                    double d = Math.Sign(JsMath.Cos(f.heading));
                    double lo = Math.Min(f.x - d * FORKLIFT.bodyRear, f.x + d * FORKLIFT.bodyFront);
                    double hi = Math.Max(f.x - d * FORKLIFT.bodyRear, f.x + d * FORKLIFT.bodyFront);
                    var m = ms.Find(m => hi > m.x - FORKLIFT.mouthHalf + 0.05 && lo < m.x + FORKLIFT.mouthHalf - 0.05);
                    if (m != null && inMouth.Count < 5) inMouth.Add($"{f.id} waits for {f.waitingFor} at x={Js.Fixed(f.x, 1)} in the mouth of {m.zone}");
                }
                AutoResolve(h);
                return false;
            });
            Assert.True(waits > 0, "some forklift had to queue");
            Assert.Empty(inMouth);
        }

        [Fact(DisplayName = "a busy fleet rarely has to break a jam by driving through another forklift")]
        public void ABusyFleetRarelyHasToBreakAJamByDrivingThroughAnotherForklift()
        {
            var h = BusyFleet();
            int ghosts = 0;
            var last = new Dictionary<string, double>();
            h.Run(1800, () =>
            {
                foreach (var f in h.s.forklifts.Values)
                {
                    if (f.ghostUntil > (last.TryGetValue(f.id, out var g) ? g : 0)) ghosts++;
                    last[f.id] = f.ghostUntil;
                }
                AutoResolve(h);
                return false;
            });
            // forklifts used to queue in lane mouths and shut in whoever was driving out: about 100 here, 40 once
            // they queued clear of the mouths, 15 with junction right-of-way and overtaking (tests/traffic.test.ts)
            Assert.True(ghosts <= 20, $"{ghosts} forklifts drove through another");
        }

        [Fact(DisplayName = "a forklift called away from inside an aisle keeps the aisle until it has driven out")]
        public void AForkliftCalledAwayFromInsideAnAisleKeepsTheAisleUntilItHasDrivenOut()
        {
            var h = IdleFleet();
            var L = h.L();
            string slotId = L.rackSlotIds.First(id => !Empty(h.s.slots[id].palletId));
            string pid = h.s.slots[slotId].palletId;
            var f = h.s.forklifts["FL-01"];
            string Zone() => L.nodes[TaskSystem.CurrentNode(L, f)].zone;
            Assert.True(h.cmd.ForkliftPickUp("FL-01", pid).ok);
            Assert.True(h.Run(90, () => Zone().StartsWith("aisle:", StringComparison.Ordinal) && Empty(f.carried)), "drove into the aisle");
            string aisle = Zone();
            Assert.Equal("FL-01", h.s.locks[aisle]);
            var park = L.parkSpots[0];
            Assert.True(h.cmd.ForkliftMoveTo("FL-01", park.x, park.z).ok);
            Assert.True(h.s.locks[aisle] == "FL-01", "nobody else is let in while it stands there");
            Assert.True(h.Run(60, () => h.s.locks[aisle] != "FL-01"), "hands the aisle on");
            Assert.True(Zone() != aisle, "only once it is out");
        }

        /// <summary>A free general rack slot (optionally in a given lane zone, at a given level, or away from a rack face).</summary>
        static string FreeRackSlot(SimHarness h, string zone = null, int? level = null, int? notGroup = null)
        {
            var L = h.L();
            string id = L.rackSlotIds.FirstOrDefault(id =>
            {
                var def = L.slots[id];
                var st = h.s.slots[id];
                if (def.zone != SlotZone.general || !Empty(st.palletId) || !Empty(st.reservedBy)) return false;
                if (!Empty(zone) && L.nodes[def.node].zone != zone) return false;
                if (level != null && def.level != level) return false;
                return notGroup == null || def.group != notGroup;
            });
            Assert.True(!Empty(id), $"a free slot (zone {zone}, level {level}, notGroup {notGroup})");
            return id;
        }

        [Fact(DisplayName = "a loaded forklift redirected before it enters the lane it claimed gives that lane up")]
        public void ALoadedForkliftRedirectedBeforeItEntersTheLaneItClaimedGivesThatLaneUp()
        {
            var h = IdleFleet();
            var L = h.L();
            string ZoneOf(string slotId) => L.nodes[L.slots[slotId].node].zone;
            var f = h.s.forklifts["FL-01"];
            string stored = L.rackSlotIds.First(id => !Empty(h.s.slots[id].palletId));
            string pid = h.s.slots[stored].palletId;
            var lanes = L.rackSlotIds.Select(ZoneOf).Distinct().Where(z => z.StartsWith("aisle:", StringComparison.Ordinal) && z != ZoneOf(stored)).ToList();
            string first = lanes[lanes.Count - 1];
            string second = lanes[0];
            Assert.True(h.cmd.ForkliftPickUp("FL-01", pid).ok);
            Assert.True(h.Run(90, () => f.carried == pid), "picked up");
            Assert.True(h.cmd.ForkliftStoreAt("FL-01", FreeRackSlot(h, zone: first)).ok);
            // the claim window: it holds the lane but is still on the cross aisle
            Assert.True(h.Run(120, () => f.locks.Contains(first) && L.nodes[TaskSystem.CurrentNode(L, f)].zone == "main"), "lane claimed from the cross aisle");
            string target = FreeRackSlot(h, zone: second);
            Assert.True(h.cmd.ForkliftStoreAt("FL-01", target).ok);
            Assert.True(Empty(h.s.locks[first]), "the lane it will not enter is released at once");
            Assert.True(h.Run(240, () => Empty(f.taskId) && f.steps.Count == 0), "finished");
            Assert.Equal(target, Assert.IsType<PalletInSlot>(h.s.pallets[pid].loc).slotId);
            Assert.True(h.s.locks.Count == 0, "no lane stays locked");
            Assert.Empty(f.locks);
        }

        [Fact(DisplayName = "a pallet lifted from an upper beam comes down to travel height before the forklift drives off with it")]
        public void APalletLiftedFromAnUpperBeamComesDownToTravelHeightBeforeTheForkliftDrivesOff()
        {
            foreach (bool orderBeforePick in new[] { true, false })
            {
                var h = IdleFleet();
                var L = h.L();
                string upper = FreeRackSlot(h, level: 1);
                var p = Factories.CreatePallet(h.s, "BX-M", new PalletInSlot(upper));
                h.s.slots[upper].palletId = p.id;
                var f = h.s.forklifts["FL-01"];
                string target = FreeRackSlot(h, level: 0, notGroup: L.slots[upper].group);
                Assert.True(h.cmd.ForkliftPickUp("FL-01", p.id).ok);
                if (!orderBeforePick) Assert.True(h.Run(90, () => f.carried == p.id), "picked up");
                Assert.True(h.cmd.ForkliftStoreAt("FL-01", target).ok);
                double highest = 0;
                bool Watch()
                {
                    if (!Empty(f.carried) && f.speed > 1) highest = Math.Max(highest, f.fork);
                    return false;
                }
                if (orderBeforePick) Assert.True(h.Run(90, () => { Watch(); return f.carried == p.id; }), "picked up");
                bool stored = h.Run(240, () => Watch() || h.s.pallets[p.id].loc.kind == "slot");
                Assert.True(stored, "stored");
                Assert.Equal(target, Assert.IsType<PalletInSlot>(h.s.pallets[p.id].loc).slotId);
                Assert.True(highest < FORKLIFT.travelForkHeight + 0.1, $"drove loaded with the fork at {Js.Fixed(highest, 2)} m (order {(orderBeforePick ? "before" : "after")} the pick)");
            }
        }

        [Fact(DisplayName = "a forklift that breaks down on the way to its bay parks there once repaired")]
        public void AForkliftThatBreaksDownOnTheWayToItsBayParksThereOnceRepaired()
        {
            var h = IdleFleet();
            var L = h.L();
            // both out on the cross aisle, away from their bays, so whichever one the event picks is on a parking trip
            var xs = new[] { -44.2, -12.6 };
            int i = 0;
            foreach (var g in h.s.forklifts.Values)
            {
                Place(g, xs[i++], -24.2);
                g.idleSince = 0;
            }
            h.Run(1);
            Assert.Equal(2, h.s.forklifts.Values.Count(g => !Empty(g.parkedAt) && g.steps.Count > 0));
            var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.forkliftBreakdown);
            var f = h.s.forklifts[ev.data.forkliftId];
            Assert.True(f.parkedAt == null, "the interrupted parking trip is forgotten");
            h.cmd.ResolveEvent(ev.id, "repair");
            Assert.True(h.Run(30, () => f.status != ForkliftStatus.broken), "repaired");
            Assert.True(h.Run(90, () => !Empty(f.parkedAt) && f.steps.Count == 0), "parked again");
            var spot = L.parkSpots.Find(p => "P:" + Js.S(p.x) == f.parkedAt);
            double off = JsMath.Hypot(f.x - spot.x, f.z - spot.z);
            Assert.True(off < 1, $"standing in its bay ({Js.Fixed(off, 1)} m off)");
        }

        [Fact(DisplayName = "a charge order to a busy charger is refused without touching the forklift’s job")]
        public void AChargeOrderToABusyChargerIsRefusedWithoutTouchingTheForkliftsJob()
        {
            var h = IdleFleet();
            var L = h.L();
            Assert.True(h.cmd.ForkliftCharge("FL-01", "C1").ok);
            string slotId = L.rackSlotIds.First(id => !Empty(h.s.slots[id].palletId));
            var f = h.s.forklifts["FL-02"];
            Assert.True(h.cmd.ForkliftPickUp("FL-02", h.s.slots[slotId].palletId).ok);
            h.Run(2);
            string taskId = f.taskId;
            var steps = f.steps;
            int at = f.stepIndex;
            var r = h.cmd.ForkliftCharge("FL-02", "C1");
            Assert.False(r.ok);
            Assert.Matches("in use by FL-01", r.message);
            Assert.Equal(taskId, f.taskId);
            Assert.True(h.s.tasks[taskId] != null, "the pick-up order survives");
            Assert.Same(steps, f.steps);
            Assert.Equal(at, f.stepIndex);
            Assert.Equal("FL-01", h.s.chargers["C1"].forkliftId);
        }

        [Fact(DisplayName = "a forklift plugged in at its charger can be told to charge there again")]
        public void AForkliftPluggedInAtItsChargerCanBeToldToChargeThereAgain()
        {
            var h = IdleFleet();
            var f = h.s.forklifts["FL-01"];
            f.battery = 90;
            Assert.True(h.cmd.ForkliftCharge("FL-01", "C1").ok);
            Assert.True(h.Run(120, () => f.battery > 99.9 && f.steps.Count == 0), $"charged and plugged in ({Js.Fixed(f.battery, 0)}%, {f.steps.Count} steps)");
            // the other charger is taken, so only its own will do
            Assert.True(h.cmd.ForkliftCharge("FL-02", "C2").ok);
            f.battery = 60;
            var r = h.cmd.ForkliftCharge("FL-01");
            Assert.True(r.ok, r.message);
            Assert.Matches("C1", r.message);
            Assert.True(h.Run(10, () => f.status == ForkliftStatus.charging), f.status.ToString());
        }

        [Fact(DisplayName = "a charge ordered while carrying happens once the pallet is down")]
        public void AChargeOrderedWhileCarryingHappensOnceThePalletIsDown()
        {
            var h = IdleFleet();
            var L = h.L();
            string slotId = L.rackSlotIds.First(id => !Empty(h.s.slots[id].palletId));
            string pid = h.s.slots[slotId].palletId;
            var f = h.s.forklifts["FL-01"];
            Assert.True(h.cmd.ForkliftPickUp("FL-01", pid).ok);
            Assert.True(h.Run(90, () => f.carried == pid), "picked up");
            var r = h.cmd.ForkliftCharge("FL-01");
            Assert.True(r.ok, r.message);
            Assert.Equal((object)true, f.chargeAfterJob);
            Assert.True(h.cmd.ForkliftStoreAt("FL-01", FreeRackSlot(h)).ok);
            Assert.True(h.Run(120, () => h.s.pallets[pid].loc.kind == "slot"), "stored");
            Assert.True(h.Run(90, () => f.status == ForkliftStatus.charging), $"then charges ({f.status})");
            Assert.Equal((object)false, f.chargeAfterJob);
        }

        /// <summary>FL-01 carrying a pallet under a manual pick-up, ordered from charger C2's menu to charge there.</summary>
        static (Forklift f, string pid) CarryingAndBoundForC2(SimHarness h)
        {
            var L = h.L();
            string slotId = L.rackSlotIds.First(id => !Empty(h.s.slots[id].palletId));
            string pid = h.s.slots[slotId].palletId;
            var f = h.s.forklifts["FL-01"];
            Assert.True(h.cmd.ForkliftPickUp("FL-01", pid).ok);
            Assert.True(h.Run(90, () => f.carried == pid), "picked up");
            var r = h.cmd.ForkliftCharge("FL-01", "C2");
            Assert.True(r.ok, r.message);
            Assert.Matches("C2", r.message);
            Assert.Equal((object)"C2", f.chargeAfterJob);
            return (f, pid);
        }

        [Fact(DisplayName = "a charge ordered from a charger’s menu while carrying goes to that charger once the pallet is down")]
        public void AChargeOrderedFromAChargersMenuWhileCarryingGoesToThatChargerOnceThePalletIsDown()
        {
            var h = IdleFleet();
            var (f, pid) = CarryingAndBoundForC2(h);
            Assert.True(h.cmd.ForkliftStoreAt("FL-01", FreeRackSlot(h)).ok);
            Assert.True(h.Run(120, () => h.s.pallets[pid].loc.kind == "slot"), "stored");
            Assert.True(h.Run(90, () => f.status == ForkliftStatus.charging), $"then charges ({f.status})");
            Assert.True(f.chargerId == "C2", "at the charger it was given, not the first free one");
            Assert.Equal((object)false, f.chargeAfterJob);
        }

        [Fact(DisplayName = "a charger chosen while carrying that is taken by the time the pallet is down gives way to a free one")]
        public void AChargerChosenWhileCarryingThatIsTakenByTheTimeThePalletIsDownGivesWayToAFreeOne()
        {
            var h = IdleFleet();
            var (f, pid) = CarryingAndBoundForC2(h);
            Assert.True(h.cmd.ForkliftCharge("FL-02", "C2").ok);
            Assert.True(h.cmd.ForkliftStoreAt("FL-01", FreeRackSlot(h)).ok);
            Assert.True(h.Run(120, () => h.s.pallets[pid].loc.kind == "slot"), "stored");
            Assert.True(h.Run(90, () => f.status == ForkliftStatus.charging), $"then charges ({f.status})");
            Assert.Equal("C1", f.chargerId);
            Assert.Equal("FL-02", h.s.chargers["C2"].forkliftId);
            Assert.Equal((object)false, f.chargeAfterJob);
        }

        [Fact(DisplayName = "a pallet whose shipment record is gone becomes plain stock when it is racked")]
        public void APalletWhoseShipmentRecordIsGoneBecomesPlainStockWhenItIsRacked()
        {
            var h = IdleFleet();
            var L = h.L();
            string slotId = L.rackSlotIds.First(id => !Empty(h.s.slots[id].palletId));
            string pid = h.s.slots[slotId].palletId;
            var p = h.s.pallets[pid];
            // an inbound tag left behind by a pruned save: no shipment of that id exists any more
            p.shipmentId = "SHP-00000";
            Assert.True(h.cmd.ForkliftPickUp("FL-01", pid).ok);
            Assert.True(h.Run(90, () => h.s.forklifts["FL-01"].carried == pid), "picked up");
            string target = FreeRackSlot(h);
            Assert.True(h.cmd.ForkliftStoreAt("FL-01", target).ok);
            Assert.True(h.Run(120, () => p.loc.kind == "slot"), "stored");
            Assert.Equal(target, Assert.IsType<PalletInSlot>(p.loc).slotId);
            Assert.True(p.shipmentId == null, "sellable again");
        }

        /// <summary>A pallet in a rack slot of the given aisle (one is put there if none is).</summary>
        static string PalletInAisle(SimHarness h, string zone)
        {
            var L = h.L();
            bool InAisle(string id) => L.nodes[L.slots[id].node].zone == zone && L.slots[id].zone == SlotZone.general;
            string stored = L.rackSlotIds.FirstOrDefault(id => InAisle(id) && !Empty(h.s.slots[id].palletId));
            if (stored != null) return h.s.slots[stored].palletId;
            string slotId = L.rackSlotIds.First(id => InAisle(id) && Empty(h.s.slots[id].reservedBy));
            var p = Factories.CreatePallet(h.s, "BX-M", new PalletInSlot(slotId));
            h.s.slots[slotId].palletId = p.id;
            return p.id;
        }

        [Fact(DisplayName = "“Drive to Dock 2” takes the forklift to the cross aisle by the dock lane, clear of the junctions, and it holds there until resumed")]
        public void DriveToDock2TakesTheForkliftToTheCrossAisleByTheDockLaneAndItHoldsThereUntilResumed()
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            var r = h.cmd.ForkliftMoveTo("FL-01", DockX("D2"), BUILDING.z1 - 2.5);
            Assert.True(r.ok, r.message);
            Assert.Matches(new Regex(@"the cross aisle by Dock 2: it waits there, out of the lane, until you resume automatic work\. It gives way to traffic, and goes back to automatic work if it would have to move far\."), r.message);
            Assert.True(h.Run(120, () => f.steps.Count == 0), "arrived");
            // it used to stop at the junction node, in the lane mouth, 7 to 10 m short of the dock
            Assert.True(Math.Abs(f.z - INTERIOR.crossZ) < 1.3 && !Junctions.InAnyBox(L, f), $"on the cross aisle, clear of every junction ({Js.Fixed(f.x, 1)}, {Js.Fixed(f.z, 1)})");
            Assert.True(Math.Abs(f.x - DockX("D2")) < 4, $"beside the dock lane (x {Js.Fixed(f.x, 1)})");
            Assert.True(f.manual, "still under the player’s orders");
            Assert.Equal("Holding position", Describe.ForkliftActivity(h.s, f, L));
            Assert.False(TaskSystem.ForkliftAvailable(h.s, f), "dispatch passes it by");
            double ax = f.x, az = f.z;
            h.Run(120);
            // and it used to drive off to park about 2 s after it got there
            Assert.True(JsMath.Hypot(f.x - ax, f.z - az) < 0.05 && Empty(f.parkedAt) && f.manual, "still holding position, not parked");
            Assert.True(h.cmd.ForkliftResume("FL-01").ok);
            Assert.True(h.Run(60, () => !Empty(f.parkedAt) && f.steps.Count == 0), "parks once it is back on automatic work");
        }

        [Fact(DisplayName = "a forklift’s status changes with an order at once, also while the game is paused")]
        public void AForkliftsStatusChangesWithAnOrderAtOnceAlsoWhileTheGameIsPaused()
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            var g = h.s.forklifts["FL-02"];
            Assert.True(h.cmd.ForkliftCharge("FL-02").ok);
            Assert.True(h.Run(120, () => g.status == ForkliftStatus.charging), $"FL-02 charging ({g.status})");
            // FL-01 on an automatic job, lifting a pallet
            string slotId = L.rackSlotIds.First(id => !Empty(h.s.slots[id].palletId) && L.slots[id].group == 4);
            string dest = L.docks[2].stageSlots[0];
            Factories.CreateTask(h.s, TaskType.move, new EndpointSlot(slotId), new EndpointSlot(dest), new TaskOpts { palletId = h.s.slots[slotId].palletId, destSlot = dest, priority = 60 });
            Assert.True(h.Run(120, () => f.status == ForkliftStatus.pickingUp), $"FL-01 picking up ({f.status})");
            // paused: no tick runs between the orders and the panel; the chips used to keep "Charging" and "Picking up"
            foreach (var x in new[] { f, g })
            {
                Assert.True(h.cmd.ForkliftMoveTo(x.id, DockX("D3"), BUILDING.z1 - 2.5).ok);
                Assert.Equal("Repositioning", Describe.ForkliftActivity(h.s, x, L));
                Assert.True(x.status == ForkliftStatus.moving, $"{x.id}'s chip");
            }
            Assert.True(h.cmd.ForkliftResume("FL-01").ok);
            Assert.Equal(ForkliftStatus.idle, f.status);
            Assert.True(h.cmd.ForkliftCharge("FL-01").ok);
            Assert.Equal(ForkliftStatus.moving, f.status);
        }

        [Fact(DisplayName = "a drive order says “by” a dock only when no other lane’s mouth lies between where it waits and that dock")]
        public void ADriveOrderSaysByADockOnlyWhenNoOtherLanesMouthLiesBetweenWhereItWaitsAndThatDock()
        {
            var bas = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 1 });
            var progress = bas.progress;
            progress.level = 4;
            var sim = new Simulation(InitialState.CreateSiteState("regional", new SiteOpening { seed = 1, time = 0, tick = 0, day = 1, cash = 200000, reputation = 80, progress = progress }));
            var cmd = new GameCommands(sim);
            var f = sim.state.forklifts["FL-01"];
            Assert.True(!Empty(f.parkedAt), "from its parking bay");
            // from the bays, the nearest place to wait for Dock 3 is on the far side of aisle 3, beside Dock 2
            var L = Site.GetLayout(sim.state);
            var a3 = NavGraph.Mouths(L).Find(m => m.zone == "aisle:A3");
            Assert.True(TaskSystem.HoldSpot(L, f, DockX("D3")).Value.x < a3.x - FORKLIFT.mouthHalf, "the premise");
            var d3 = cmd.ForkliftMoveTo("FL-01", DockX("D3"), BUILDING.z1 - 2.5);
            Assert.Matches("the nearest clear spot on the cross aisle to Dock 3", d3.message);
            Assert.True(cmd.ForkliftResume("FL-01").ok);
            Assert.Matches("the cross aisle by Dock 4", cmd.ForkliftMoveTo("FL-01", DockX("D4"), BUILDING.z1 - 2.5).message);
        }

        [Fact(DisplayName = "a forklift holding position pulls forward out of the way of one held up behind it, and holds on there")]
        public void AForkliftHoldingPositionPullsForwardOutOfTheWayOfOneHeldUpBehindIt()
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            var g = h.s.forklifts["FL-02"];
            Assert.True(h.cmd.ForkliftMoveTo("FL-01", DockX("D2"), BUILDING.z1 - 2.5).ok);
            Assert.True(h.Run(120, () => f.steps.Count == 0), "holding by Dock 2");
            double x0 = f.x;
            var ghosts = new List<string>();
            ForkliftSystem.trafficTraceGhost = (a, b, why) => ghosts.Add($"{a.id} through {b.id}: {why}");
            try
            {
                // FL-02 comes along the cross aisle behind it, for a pallet in the aisle just past it
                string pid = PalletInAisle(h, "aisle:A2");
                Assert.True(h.cmd.ForkliftPickUp("FL-02", pid).ok);
                Assert.True(h.Run(150, () => g.carried == pid), "FL-02 got by and picked the pallet up");
                h.Run(20);
            }
            finally
            {
                ForkliftSystem.trafficTraceGhost = null;
            }
            Assert.True(Math.Abs(f.x - x0) > 1, $"FL-01 moved up (from {Js.Fixed(x0, 1)} to {Js.Fixed(f.x, 1)})");
            Assert.True(f.manual && f.steps.Count == 0 && Empty(f.parkedAt), "and holds position there");
            Assert.True(Math.Abs(f.z - INTERIOR.crossZ) < 1.3 && !Junctions.InAnyBox(L, f), "clear of every junction");
            Assert.Empty(ghosts);
        }

        [Fact(DisplayName = "a forklift holding position whose battery runs low leaves to charge, and is back on automatic work")]
        public void AForkliftHoldingPositionWhoseBatteryRunsLowLeavesToCharge()
        {
            var h = IdleFleet();
            var f = h.s.forklifts["FL-01"];
            Assert.True(h.cmd.ForkliftMoveTo("FL-01", -14, INTERIOR.crossZ).ok);
            Assert.True(h.Run(120, () => f.steps.Count == 0), "arrived");
            h.Run(10);
            Assert.True(f.manual && Empty(f.chargerId) && f.steps.Count == 0, "holding position");
            f.battery = h.s.settings.chargeThreshold - 1;
            Assert.True(h.Run(10, () => !Empty(f.chargerId)), "heads for a charger");
            Assert.False(f.manual, "the hold is over");
            Assert.True(h.s.notifications.Any(n => n.title == "FL-01 left its position to charge"), "and the player is told why it left");
            Assert.True(h.Run(240, () => f.status == ForkliftStatus.charging), $"charges ({f.status})");
            // sent off with a low battery and a charger free: it would turn straight back to charge, so the order is refused
            var g = h.s.forklifts["FL-02"];
            g.battery = h.s.settings.chargeThreshold - 1;
            var refused = h.cmd.ForkliftMoveTo("FL-02", -14, INTERIOR.crossZ);
            Assert.True(!refused.ok && !g.manual, "refused");
            Assert.Matches(new Regex(@"battery is low \(\d+%\), so it would go straight back to charge"), refused.message);
            // with every charger taken it goes, and the order says it leaves to charge once one is free
            foreach (var c in h.s.chargers.Values) c.forkliftId ??= "FL-09";
            Assert.Matches(new Regex(@"battery is low \(\d+%\), so it leaves to charge once a charger is free"), h.cmd.ForkliftMoveTo("FL-02", -14, INTERIOR.crossZ).message);
        }

        static void Hold(Forklift f, double x, double z, double heading, double holdX)
        {
            Place(f, x, z);
            f.heading = heading;
            f.manual = true;
            f.holdX = holdX;
            f.steps = new List<ForkliftStep>();
            f.stepIndex = 0;
            f.stepProgress = 0;
        }

        [Fact(DisplayName = "a forklift holding position where it cannot pull forward gives up the hold rather than shut in the one behind it")]
        public void AForkliftHoldingPositionWhereItCannotPullForwardGivesUpTheHold()
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            var g = h.s.forklifts["FL-02"];
            // sent to Dock 2 and moved up out of the way since: facing west past the dock, as far west as a forklift can stand
            // clear of the lane mouths, with nowhere further to pull forward to
            Hold(f, -33.05, INTERIOR.crossZ - FORKLIFT.laneOffset, HEADINGS.west, DockX("D2"));
            Assert.True(TaskSystem.CanHoldHere(L, f) && TaskSystem.MoveOnSpot(L, f.x, -1) == null, "the premise");
            // a drive order from the east never leaves it there: it would wait short of Dock 2, with room to pull forward
            var spot = TaskSystem.HoldSpot(L, Copy(g, o => { o.x = -12; o.z = INTERIOR.crossZ - FORKLIFT.laneOffset; o.heading = HEADINGS.west; o.parked = 0; }), f.x);
            Assert.True(spot != null && spot.Value.dir == -1 && spot.Value.x > -30, $"it would wait elsewhere ({(spot != null ? Js.Fixed(spot.Value.x, 2) : "undefined")})");
            h.Run(5);
            Assert.True(f.manual && Math.Abs(f.x + 33.05) < 0.01, "holding");
            // FL-02 comes along behind it, for a pallet in the aisle beyond it
            string pid = PalletInAisle(h, "aisle:A1");
            Assert.True(h.cmd.ForkliftPickUp("FL-02", pid).ok);
            Assert.True(h.Run(60, () => !f.manual), "gives up the hold");
            Assert.True(h.s.notifications.Any(n => n.title == "FL-01 gave up its position"), "and the player is told why");
            Assert.True(h.Run(150, () => g.carried == pid), "FL-02 gets by");
        }

        [Fact(DisplayName = "a forklift holding position that would have to pull forward a long way from where it was sent gives up the hold instead")]
        public void AForkliftHoldingPositionThatWouldHaveToPullForwardALongWayGivesUpTheHoldInstead()
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            var g = h.s.forklifts["FL-02"];
            // sent to Dock 2 from the west: facing east just past the dock lane, where the next clear spot ahead lies beyond
            // the mouths of aisle 3 and Dock 3
            Hold(f, -27.8, INTERIOR.crossZ + FORKLIFT.laneOffset, HEADINGS.east, DockX("D2"));
            Assert.True(TaskSystem.CanHoldHere(L, f) && Math.Abs(TaskSystem.MoveOnSpot(L, f.x, 1).x - DockX("D2")) > TaskSystem.HOLD_NEAR, "the premise");
            var ghosts = new List<string>();
            ForkliftSystem.trafficTraceGhost = (a, b, why) => ghosts.Add($"{a.id} through {b.id}: {why}");
            try
            {
                // FL-02 comes along behind it, for a pallet in the aisle past it
                Place(g, -34, INTERIOR.crossZ + FORKLIFT.laneOffset);
                g.heading = HEADINGS.east;
                g.steps = new List<ForkliftStep>();
                g.stepIndex = 0;
                g.stepProgress = 0;
                string pid = PalletInAisle(h, "aisle:A3");
                Assert.True(h.cmd.ForkliftPickUp("FL-02", pid).ok);
                Assert.True(h.Run(150, () => g.carried == pid), "FL-02 gets by");
            }
            finally
            {
                ForkliftSystem.trafficTraceGhost = null;
            }
            // it used to hold on wherever traffic pushed it, 15 to 25 m off by the end of a busy hour
            Assert.False(f.manual, "the hold is over");
            var note = h.s.notifications.Find(n => n.title == "FL-01 gave up its position");
            Assert.Matches("pull forward a long way from where you sent it", note?.body ?? "");
            Assert.Empty(ghosts);
        }

        [Fact(DisplayName = "a drive order cut short by a breakdown is over, but a forklift already holding position holds on through one")]
        public void ADriveOrderCutShortByABreakdownIsOverButAForkliftAlreadyHoldingPositionHoldsOnThroughOne()
        {
            foreach (bool arrived in new[] { false, true })
            {
                var h = IdleFleet();
                Assert.True(h.cmd.ForkliftMoveTo("FL-01", -16, INTERIOR.crossZ).ok);
                Assert.True(h.cmd.ForkliftMoveTo("FL-02", -6, INTERIOR.crossZ).ok);
                var all = h.s.forklifts.Values;
                if (arrived) Assert.True(h.Run(120, () => all.All(x => x.steps.Count == 0)), "both holding");
                else h.Run(1);
                var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.forkliftBreakdown);
                var f = h.s.forklifts[ev.data.forkliftId];
                double ax = f.x, az = f.z;
                // the card says when the order is over (it used to end without a word)
                Assert.True(Regex.IsMatch(ev.message, "Its drive order is cancelled") == !arrived, ev.message);
                h.cmd.ResolveEvent(ev.id, "repair");
                Assert.True(h.Run(30, () => f.status != ForkliftStatus.broken), "repaired");
                if (arrived)
                {
                    h.Run(30);
                    Assert.True(f.manual && JsMath.Hypot(f.x - ax, f.z - az) < 0.05, "holds on where it was");
                }
                else
                {
                    Assert.False(f.manual, "back on automatic work");
                    Assert.True(h.Run(90, () => !Empty(f.parkedAt) && f.steps.Count == 0), "parks like any idle forklift");
                }
            }
        }

        [Theory(DisplayName = "a forklift holding position that breaks down as it pulls forward out of the way keeps its hold")]
        [InlineData(0.5, "repair")]
        [InlineData(1.5, "wait")]
        public void AForkliftHoldingPositionThatBreaksDownAsItPullsForwardKeepsItsHold(double into, string choice)
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            Assert.True(h.cmd.ForkliftMoveTo("FL-01", DockX("D2"), BUILDING.z1 - 2.5).ok);
            Assert.True(h.Run(120, () => f.steps.Count == 0), "holding by Dock 2");
            // FL-02 comes along the cross aisle behind it, for a pallet in the aisle just past it
            Assert.True(h.cmd.ForkliftPickUp("FL-02", PalletInAisle(h, "aisle:A2")).ok);
            Assert.True(h.Run(150, () => f.steps.Count > 0), "FL-01 pulls forward");
            h.Run(into);
            // the breakdown lands on FL-01 (the first of the two it picks from)
            for (int k = 0; k < 16; k++)
            {
                int rng = h.s.rng;
                if (Rng.NextRandom(h.s) < 0.5)
                {
                    h.s.rng = rng;
                    break;
                }
            }
            var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.forkliftBreakdown);
            Assert.True(ev.data.forkliftId == "FL-01", "the premise");
            Assert.True(!TaskSystem.CanHoldHere(L, f), $"stopped part way, where it may not wait ({Js.Fixed(f.x, 1)})");
            // it used to drop the hold without a word, and drive off to park once repaired
            Assert.True(f.manual && f.holdX == DockX("D2"), "still under the player’s orders");
            Assert.DoesNotMatch("drive order is cancelled", ev.message);
            h.cmd.ResolveEvent(ev.id, choice);
            Assert.True(h.Run(120, () => f.status != ForkliftStatus.broken), "repaired");
            // then on to a place it may wait near Dock 2: out of FL-02's way if that one still waits, else the nearest
            Assert.True(h.Run(60, () => f.steps.Count == 0 && TaskSystem.CanHoldHere(L, f)), "holding position again");
            Assert.True(f.manual && f.holdX == DockX("D2") && Empty(f.parkedAt), $"holding by Dock 2 ({Js.Fixed(f.x, 1)}, {Js.Fixed(f.z, 1)})");
            Assert.True(!Junctions.InAnyBox(L, f) && Math.Abs(f.x - DockX("D2")) <= TaskSystem.HOLD_NEAR, "clear of every junction, near where it was sent");
        }

        public static IEnumerable<object[]> SentTo()
        {
            yield return new object[] { "Dock 2", DockX("D2"), BUILDING.z1 - 2.5 };
            yield return new object[] { "Dock 3", DockX("D3"), BUILDING.z1 - 2.5 };
            yield return new object[] { "the floor at x -16", -16.0, INTERIOR.crossZ };
        }

        [Theory(DisplayName = "two forklifts sent to the same place both hold position, apart and clear of every junction")]
        [MemberData(nameof(SentTo))]
        public void TwoForkliftsSentToTheSamePlaceBothHoldPositionApartAndClearOfEveryJunction(string label, double x, double z)
        {
            var h = IdleFleet();
            var L = h.L();
            var a = h.s.forklifts["FL-01"];
            var b = h.s.forklifts["FL-02"];
            Assert.True(h.Run(60, () => !Empty(a.parkedAt) && !Empty(b.parkedAt) && a.steps.Count == 0 && b.steps.Count == 0), "both parked");
            Assert.True(h.cmd.ForkliftMoveTo("FL-01", x, z).ok, label);
            Assert.True(h.cmd.ForkliftMoveTo("FL-02", x, z).ok, label);
            h.Run(120);
            // the second used to pull up behind the first, which made way for it until it gave up its hold, or stood in a junction
            foreach (var f in new[] { a, b })
            {
                Assert.True(f.manual && f.holdX == x && f.steps.Count == 0, $"{f.id} holding position (at {Js.Fixed(f.x, 1)})");
                Assert.True(!Junctions.InAnyBox(L, f), $"{f.id} clear of every junction (at {Js.Fixed(f.x, 2)})");
            }
            Assert.True(Math.Abs(a.x - b.x) >= FORKLIFT.bodyFront + FORKLIFT.bodyRear || Math.Abs(a.z - b.z) > 1, $"apart ({Js.Fixed(a.x, 1)}, {Js.Fixed(b.x, 1)})");
            Assert.True(Math.Abs(a.x - x) <= TaskSystem.HOLD_NEAR, $"the first holds where it was sent ({Js.Fixed(a.x, 1)})");
            Assert.Empty(h.s.notifications.Where(n => Regex.IsMatch(n.title, "gave up")).Select(n => n.title));
        }

        static void BrokenAt(Forklift o, double x, double until)
        {
            Place(o, x, INTERIOR.crossZ - FORKLIFT.laneOffset);
            o.heading = HEADINGS.west;
            o.steps = new List<ForkliftStep>();
            o.stepIndex = 0;
            o.stepProgress = 0;
            o.brokenUntil = until;
        }

        [Fact(DisplayName = "a forklift sent to where a broken-down forklift stands holds position next to it")]
        public void AForkliftSentToWhereABrokenDownForkliftStandsHoldsPositionNextToIt()
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            var g = h.s.forklifts["FL-02"];
            // FL-02 broke down on the cross aisle, on the spot FL-01 is sent to
            BrokenAt(g, -16, h.s.time + 1000);
            Assert.True(h.cmd.ForkliftMoveTo("FL-01", -16, INTERIOR.crossZ).ok);
            Assert.True(h.Run(120, () => f.steps.Count == 0), "arrived");
            Assert.True(f.manual && TaskSystem.CanHoldHere(L, f) && !Junctions.BodiesOverlap(f, g), $"holding beside it ({Js.Fixed(f.x, 1)}, {Js.Fixed(f.z, 1)})");
        }

        [Theory(DisplayName = "a forklift sent to x, between two broken-down forklifts, gets there and holds position")]
        [InlineData(-11.0)]
        [InlineData(-15.0)]
        public void AForkliftSentBetweenTwoBrokenDownForkliftsGetsThereAndHoldsPosition(double x)
        {
            var h = IdleFleet();
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            var L = h.L();
            Assert.True(h.Run(60, () => h.s.forklifts.Values.All(o => !Empty(o.parkedAt) && o.steps.Count == 0)), "all parked");
            var f = h.s.forklifts.Values.Find(o => o.parkedAt == "P:-7.6");
            Assert.True(f != null, "the premise: one parked in the bay at -7.6");
            // the other two broke down in the westbound lane, one just across the way out of the bays
            var others = h.s.forklifts.Values.Where(o => o != f).ToList();
            BrokenAt(others[0], -15, h.s.time + 1000);
            BrokenAt(others[1], -11.2, h.s.time + 1000);
            Assert.True(h.cmd.ForkliftMoveTo(f.id, x, INTERIOR.crossZ).ok);
            // it used to pick a new spot over and over: the same one each time, or each of two by turns
            Assert.True(h.Run(120, () => f.steps.Count == 0), $"arrived (at {Js.Fixed(f.x, 1)}, {Js.Fixed(f.z, 1)})");
            Assert.True(f.manual && TaskSystem.CanHoldHere(L, f), $"holding position (at {Js.Fixed(f.x, 1)}, {Js.Fixed(f.z, 1)})");
        }

        [Theory(DisplayName = "a forklift holding position across a parking bay lets the forklift parked there out")]
        [InlineData("west", -1.0)]
        [InlineData("east", 0.5)]
        public void AForkliftHoldingPositionAcrossAParkingBayLetsTheForkliftParkedThereOut(string from, double dx)
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            var g = h.s.forklifts["FL-02"];
            Assert.True(h.Run(60, () => !Empty(f.parkedAt) && !Empty(g.parkedAt) && f.steps.Count == 0 && g.steps.Count == 0), "both parked");
            double bx = double.Parse(g.parkedAt.Substring(2), System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(h.cmd.ForkliftMoveTo("FL-01", from == "east" ? -0.5 : -18, INTERIOR.crossZ).ok);
            Assert.True(h.Run(120, () => f.steps.Count == 0));
            Assert.True(h.cmd.ForkliftMoveTo("FL-01", bx + dx, INTERIOR.crossZ).ok);
            Assert.True(h.Run(120, () => f.steps.Count == 0));
            Assert.True(Math.Sign(JsMath.Cos(f.heading)) == (from == "west" ? 1 : -1), "the premise");
            string sid = L.rackSlotIds.First(id => L.nodes[L.slots[id].node].zone == "aisle:A1" && L.slots[id].zone == SlotZone.general && Empty(h.s.slots[id].palletId));
            var p = Factories.CreatePallet(h.s, "BX-M", new PalletInSlot(sid));
            h.s.slots[sid].palletId = p.id;
            Assert.True(h.cmd.ForkliftPickUp("FL-02", p.id).ok);
            double overlap = 0;
            double t0 = h.s.time;
            double o = -1;
            h.Run(60, () =>
            {
                if (Junctions.BodiesOverlap(f, g)) overlap += TICK;
                if (o < 0 && g.parked <= 0.01) o = h.s.time - t0;
                return o >= 0;
            });
            // it used to move up only for one coming along behind it: one backing out beside it waited 12 s, then backed into it
            Assert.True(o >= 0 && o < 7, $"out of its bay after {Js.Fixed(o, 1)} s");
            Assert.True(overlap < 0.05, $"bodies overlapped {Js.Fixed(overlap, 1)} s");
            Assert.True(f.manual && f.holdX != null, "still holding position");
        }

        [Fact(DisplayName = "at the shift change a forklift holding position is handed over where it stands; with no relief coming its driver parks it")]
        public void AtTheShiftChangeAForkliftHoldingPositionIsHandedOverWhereItStands()
        {
            const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;
            double At(double hh, double m = 0) => (hh - 8) * HOUR + m * SIM_SECONDS_PER_GAME_MINUTE; // a new game starts at 08:00
            foreach (bool relief in new[] { true, false })
            {
                var h = Create();
                Quiet(h.s);
                // (round 5: the cycle counts switched off, so the quiet site's forklifts stand as this test's premise has them)
                h.cmd.SetCycleCounts(false);
                h.Run(At(13, 40));
                if (!relief)
                {
                    Assert.True(h.cmd.SetAutoCrew(false).ok);
                    Assert.True(h.cmd.SetStaffCount(ShiftId.evening, FloorRole.@operator, 0).ok);
                }
                var f = h.s.forklifts["FL-01"];
                Assert.True(h.Run(120, () => Empty(f.taskId) && Empty(f.carried)), "free for orders");
                Assert.True(h.cmd.ForkliftMoveTo("FL-01", DockX("D2"), BUILDING.z1 - 2.5).ok);
                Assert.True(h.Run(120, () => f.steps.Count == 0), "holding by Dock 2");
                double sx = f.x, sz = f.z;
                h.Run(At(14, 30) - h.s.time);
                var d = StaffSystem.DriverOf(h.s, f);
                if (relief)
                {
                    Assert.True(d?.shift == ShiftId.evening, "the evening crew took it over");
                    Assert.True(f.manual && JsMath.Hypot(f.x - sx, f.z - sz) < 0.05, "and it holds on where it was");
                }
                else
                {
                    // left empty on the cross aisle it could not make way for anyone
                    Assert.True(d == null, "its driver went home");
                    Assert.True(!f.manual && !Empty(f.parkedAt) && f.steps.Count == 0, $"parked first ({Js.Fixed(f.x, 1)}, {Js.Fixed(f.z, 1)})");
                    Assert.True(h.s.notifications.Any(n => n.title == "FL-01 parked at the shift change"), "and the player is told why");
                }
            }
        }

        [Fact(DisplayName = "a forklift on its way to hold position carries on after a save and load; a save from before holding position loads without one")]
        public void AForkliftOnItsWayToHoldPositionCarriesOnAfterASaveAndLoad()
        {
            var h = IdleFleet();
            Assert.True(h.cmd.ForkliftMoveTo("FL-01", DockX("D2"), BUILDING.z1 - 2.5).ok);
            h.Run(3);
            var file = SaveFile(h.s);
            var copy = new Simulation(SaveSystem.RestoreSave(file).state);
            var f = copy.state.forklifts["FL-01"];
            Assert.True(f.holdX == DockX("D2"), "it remembers where it was sent");
            for (int i = 0; i < 120 / TICK && f.steps.Count > 0; i++) copy.Tick();
            Assert.True(f.manual && TaskSystem.CanHoldHere(Site.GetLayout(copy.state), f) && Empty(f.parkedAt), $"holding by Dock 2 ({Js.Fixed(f.x, 1)}, {Js.Fixed(f.z, 1)})");
            // older saves have no such field: nobody is holding position in them
            foreach (var g in ((Newtonsoft.Json.Linq.JObject)file["state"]["forklifts"]).Properties()) ((Newtonsoft.Json.Linq.JObject)g.Value).Remove("holdX");
            var old = SaveSystem.RestoreSave(file).state;
            Assert.True(old.forklifts.Values.All(g => g.holdX == null));
        }

        [Fact(DisplayName = "wherever a forklift is sent, on any site, it waits on the cross aisle clear of every junction, with room to pull forward")]
        public void WhereverAForkliftIsSentOnAnySiteItWaitsOnTheCrossAisleClearOfEveryJunction()
        {
            var h = Create();
            var bas = h.s.forklifts["FL-01"];
            var layouts = new[] { "southfield", "riverside", "eastport", "regional" }.Select(siteId => Site.GetLayout(new SizedSite(siteId, new Dictionary<UpgradeId, int>(), null))).ToList();
            layouts.Add(Site.GetLayout(new SizedSite("southfield", new Dictionary<UpgradeId, int> { [UpgradeId.extraDock] = 2, [UpgradeId.expandedStorage] = 3, [UpgradeId.coldRoom] = 1, [UpgradeId.fastCharger] = 1 }, null)));
            foreach (var L in layouts)
            {
                var park = L.parkSpots[0];
                var door = L.nodes[L.docks[0].doorNode];
                // setting off from a parking bay, from a dock door, and along either lane of the cross aisle
                var starts = new (double x, double z, double heading, double parked)[]
                {
                    (park.x, park.z, HEADINGS.north, Math.Abs(INTERIOR.crossZ - park.z)),
                    (door.x, door.z, HEADINGS.north, 0),
                    (-20, INTERIOR.crossZ + FORKLIFT.laneOffset, HEADINGS.east, 0),
                    (-20, INTERIOR.crossZ - FORKLIFT.laneOffset, HEADINGS.west, 0),
                };
                foreach (var start in starts)
                {
                    for (double x = BUILDING.x0; x <= BUILDING.x1; x += 0.5)
                    {
                        var f = Copy(bas, o => { o.x = start.x; o.z = start.z; o.heading = start.heading; o.parked = start.parked; });
                        var spot = TaskSystem.HoldSpot(L, f, x);
                        Assert.True(spot != null, $"somewhere to wait for x={Js.S(x)}");
                        var sp = spot.Value;
                        // where it pulls up (up to 4 cm short), facing the way it came
                        var at = Copy(f, o => { o.x = sp.x - sp.dir * 0.04; o.z = INTERIOR.crossZ + sp.dir * FORKLIFT.laneOffset; o.heading = sp.dir > 0 ? HEADINGS.east : HEADINGS.west; o.parked = 0; });
                        Assert.True(!Junctions.InAnyBox(L, at) && TaskSystem.CanHoldHere(L, at), $"x={Js.S(x)} from ({Js.S(start.x)}, {Js.S(start.z)}): it waits at {Js.Fixed(sp.x, 2)}, clear of every junction");
                        var on = TaskSystem.MoveOnSpot(L, sp.x, sp.dir);
                        Assert.True(on != null, $"x={Js.S(x)}: room to pull forward from {Js.Fixed(sp.x, 2)}");
                        // and where it pulls forward to it stands clear of the junctions too (it used to keep one with its tail)
                        Assert.True(!Junctions.InAnyBox(L, Copy(at, o => o.x = on.x - sp.dir * 0.04)), $"x={Js.S(x)}: it pulls forward from {Js.Fixed(sp.x, 2)} to {Js.Fixed(on.x, 2)}, clear of every junction");
                    }
                }
            }
        }
    }
}
