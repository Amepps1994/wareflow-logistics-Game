using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tests.Ported;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The scenarios of the 2026-11-06 Unity brief, as this game has them: a pallet-level warehouse where each forklift
    /// owns one job at a time, orders are counted short in pallets, and deliveries and orders pay once. Each runs a few
    /// sim minutes of a real opening (a sim minute is 60 sim seconds, ten minutes on the site clock).
    /// </summary>
    public class BriefScenarioTests
    {
        static bool Empty(string x) => string.IsNullOrEmpty(x);

        const double SIM_MINUTE = 60;

        /// <summary>Who owns which job right now: a job claimed by two forklifts, or a forklift on two jobs, in words (empty when none).</summary>
        static List<string> DoubleOwners(GameState s)
        {
            var o = new List<string>();
            var byJob = new Dictionary<string, string>();
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (Empty(f.taskId)) continue;
                if (byJob.TryGetValue(f.taskId, out var other)) o.Add($"{f.taskId} is worked by both {other} and {f.id}");
                byJob[f.taskId] = f.id;
            }
            var byForklift = new Dictionary<string, string>();
            foreach (var t in s.tasks.ValuesInPlace)
            {
                if (t.status != TaskStatus.active || Empty(t.forkliftId)) continue;
                if (byForklift.TryGetValue(t.forkliftId, out var other)) o.Add($"{t.forkliftId} has both {other} and {t.id}");
                byForklift[t.forkliftId] = t.id;
            }
            return o;
        }

        [Fact(DisplayName = "across several minutes of dispatch with four forklifts no job has two forklifts and no forklift has two jobs")]
        public void AcrossSeveralMinutesOfDispatchWithFourForkliftsNoJobHasTwoForkliftsAndNoForkliftHasTwoJobs()
        {
            var h = Create(seed: 9);
            h.s.economy.cash += 50000;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            Assert.Equal(4, h.s.forklifts.Count);
            var problems = new List<string>();
            var started = new HashSet<string>();
            var workers = new HashSet<string>();
            h.Run(5 * SIM_MINUTE, () =>
            {
                foreach (var x in DoubleOwners(h.s)) problems.Add($"{Js.Fixed(h.s.time, 1)} s: {x}");
                foreach (var x in Invariants.TaskViolations(h.s)) problems.Add($"{Js.Fixed(h.s.time, 1)} s: {x}");
                foreach (var t in h.s.tasks.ValuesInPlace)
                {
                    if (t.status != TaskStatus.active) continue;
                    started.Add(t.id);
                    workers.Add(t.forkliftId);
                }
                AutoResolve(h);
                return false;
            });
            Assert.True(problems.Count == 0, string.Join("\n", problems.Count > 10 ? problems.GetRange(0, 10) : problems));
            Assert.True(started.Count >= 20, $"plenty of jobs handed out ({started.Count})");
            Assert.True(workers.Count == 4, $"to every forklift ({workers.Count})");
        }

        [Fact(DisplayName = "an order short of a product is no longer short once a delivery of it is in the racks, and its truck loads in full and leaves")]
        public void AnOrderShortOfAProductIsNoLongerShortOnceADeliveryOfItIsInTheRacks()
        {
            var h = Create();
            Quiet(h.s);
            // no safety helmets in the racks yet: they come in on TRK-2481
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "HLM-Y", pallets = 2, etaMinutes = 30, allowanceMinutes = 300 });
            var sh = h.s.shipments[id];
            Assert.Equal(2, sh.@short);
            var inbound = h.s.shipments[h.s.trucks["TRK-2481"].shipmentId];
            Assert.True(h.Run(10 * SIM_MINUTE, () => sh.@short == 0), $"the order found its stock (short {sh.@short})");
            // what it was given is the delivery's helmets, found in the racks (an order takes stock from rack slots only)
            Assert.Equal(2, sh.palletIds.Count);
            foreach (var pid in sh.palletIds)
            {
                var p = h.s.pallets[pid];
                Assert.True(p != null && p.sku == "HLM-Y" && inbound.palletIds.Contains(pid), $"{pid} is a pallet of helmets off TRK-2481");
            }
            string truck = sh.truckId;
            Assert.True(h.Run(20 * SIM_MINUTE, () => h.s.trucks[truck] == null), $"{truck} loaded and gone ({h.s.trucks[truck]?.status.ToString() ?? "gone"}, {sh.loaded}/{sh.totalPallets} aboard)");
            Assert.Equal(sh.totalPallets, sh.loaded);
            Assert.True(sh.status == ShipmentStatus.inTransit || sh.status == ShipmentStatus.delivered, sh.status.ToString());
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "with the racks and the staging lanes full a delivery waits, saying storage is full, and no slot ever holds two pallets")]
        public void WithTheRacksAndTheStagingLanesFullADeliveryWaitsSayingStorageIsFull()
        {
            var h = Create();
            Quiet(h.s);
            var L = h.L();
            FillRacks(h);
            foreach (var d in L.docks)
                foreach (var sid in d.stageSlots)
                    if (Helpers.SlotFree(h.s, sid)) h.s.slots[sid].palletId = Factories.CreatePallet(h.s, "BX-M", new PalletInSlot(sid)).id;
            var t = h.s.trucks["TRK-2481"];
            var problems = new List<string>();
            WaitReason wait = null;
            bool told = h.Run(10 * SIM_MINUTE, () =>
            {
                // two pallets in one slot: a slot's pallet that stands elsewhere, or a pallet in a slot that holds another
                foreach (var x in Invariants.PalletViolations(h.s)) problems.Add($"{Js.Fixed(h.s.time, 1)} s: {x}");
                var seen = new HashSet<string>();
                foreach (var p in h.s.pallets.ValuesInPlace)
                    if (p.loc is PalletInSlot ps && !seen.Add(ps.slotId)) problems.Add($"{Js.Fixed(h.s.time, 1)} s: {ps.slotId} holds two pallets");
                if (t.status != TruckStatus.unloading || Empty(t.assignedDock)) return false;
                var unloads = h.s.tasks.Values.Filter(k => k.type == TaskType.unload && k.truckId == t.id);
                wait = Waiting.DockWait(h.s, t.assignedDock);
                return unloads.Count > 0 && unloads.All(k => k.status == TaskStatus.pending && k.blockedReason.IndexOf("storage full", StringComparison.OrdinalIgnoreCase) >= 0) && wait != null;
            });
            Assert.True(problems.Count == 0, string.Join("\n", problems.Count > 10 ? problems.GetRange(0, 10) : problems));
            Assert.True(told, $"TRK-2481's unloads wait, saying why ({t.status}; {string.Join(", ", h.s.tasks.Values.Filter(k => k.truckId == t.id).Map(k => $"{k.type} {k.status} '{k.blockedReason}'"))})");
            Assert.Equal(TruckStatus.unloading, t.status);
            Assert.True(t.cargo.Count > 0, "pallets still aboard with nowhere to go");
            // what came off before the room ran out went to the door's staging lane as it emptied, never into a rack
            foreach (var pid in h.s.shipments[t.shipmentId].palletIds)
            {
                var p = h.s.pallets[pid];
                Assert.True(!(p.loc is PalletInSlot ps) || L.slots[ps.slotId].kind != SlotKind.rack, $"{pid} is in {(p.loc is PalletInSlot q ? q.slotId : p.loc.kind)}");
            }
            Assert.Equal("This truck's load is held up", wait.title);
            Assert.Equal("Storage full: nowhere to put pallets.", wait.detail);
            // the job list's bottleneck agrees: the putaways from the staging lanes are stuck for room too
            Assert.True(h.s.tasks.Values.Any(k => k.type == TaskType.putaway && k.status == TaskStatus.pending && k.blockedReason.IndexOf("storage full", StringComparison.OrdinalIgnoreCase) >= 0), "the staged pallets wait for rack space, saying so");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        public static IEnumerable<object[]> Openings()
        {
            yield return new object[] { "classic" };
            yield return new object[] { "unit" };
        }

        [Theory(DisplayName = "a game saved and loaded half way through unloading a delivery earns and pays exactly what the same game does without the round trip")]
        [MemberData(nameof(Openings))]
        public void AGameSavedAndLoadedHalfWayThroughUnloadingADeliveryEarnsAndPaysExactlyWhatTheSameGameDoes(string start)
        {
            var h = Create(start: start);
            var t = h.s.trucks["TRK-2481"];
            string inbound = t.shipmentId;
            int aboard = t.cargo.Count;
            Assert.True(h.Run(10 * SIM_MINUTE, () => t.status == TruckStatus.unloading && t.cargo.Count <= aboard / 2), $"half way through unloading TRK-2481 ({t.status}, {t.cargo.Count} aboard)");
            Assert.NotEqual(ShipmentStatus.delivered, h.s.shipments[inbound].status);
            string text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject()));
            var loaded = SaveSystem.RestoreSave(text);
            Assert.NotNull(loaded);
            var copy = new Simulation(loaded.state);
            // both play on for ten sim minutes, tick for tick
            for (int i = 0; i < 10 * SIM_MINUTE * 30; i++)
            {
                h.sim.Tick();
                copy.Tick();
                if (i % 60 == 0)
                {
                    h.sim.DrainEffects();
                    copy.DrainEffects();
                }
            }
            var a = h.s;
            var b = copy.state;
            Assert.Equal(ShipmentStatus.delivered, a.shipments[inbound].status);
            Assert.Equal(ShipmentStatus.delivered, b.shipments[inbound].status);
            Assert.Equal(a.economy.cash, b.economy.cash);
            Assert.Equal(a.economy.revenueTotal, b.economy.revenueTotal);
            Assert.Equal(a.economy.costsTotal, b.economy.costsTotal);
            Assert.Equal(a.staffing.wagesTotal, b.staffing.wagesTotal);
            Assert.Equal(a.staffing.wagesToday, b.staffing.wagesToday);
            Assert.Equal(a.economy.wagesPaidToday, b.economy.wagesPaidToday);
            Assert.True(a.staffing.wagesTotal > 0, "wages were paid meanwhile");
        }

        [Fact(DisplayName = "delivering an order or a delivery a second time pays nothing more")]
        public void DeliveringAnOrderOrADeliveryASecondTimePaysNothingMore()
        {
            var h = Create();
            Quiet(h.s);
            var e = h.s.economy;
            int Booked(string label) => e.ledger.Count(x => x.label == label);

            var order = h.s.shipments["SHP-78431"];
            Assert.Equal(ShipmentStatus.inTransit, order.status);
            double cash = e.cash;
            double revenue = e.revenueTotal;
            ShipmentSystem.DeliverOutbound(h.Ctx(), order);
            Assert.True(e.revenueTotal > revenue, "the first delivery pays");
            double cash1 = e.cash;
            double revenue1 = e.revenueTotal;
            Assert.Equal(revenue1 - revenue, order.revenueEarned);
            Assert.Equal(cash + order.revenueEarned - order.penaltyCharged, cash1);
            ShipmentSystem.DeliverOutbound(h.Ctx(), order);
            Assert.Equal(cash1, e.cash);
            Assert.Equal(revenue1, e.revenueTotal);

            // a delivery is received (and paid for what came off) as its last pallet leaves the truck: then once more, twice
            var t = h.s.trucks["TRK-2481"];
            var delivery = h.s.shipments[t.shipmentId];
            Assert.True(h.Run(10 * SIM_MINUTE, () => delivery.status == ShipmentStatus.delivered), $"TRK-2481 unloaded ({t.cargo.Count} aboard)");
            Assert.True(delivery.revenueEarned > 0 && Booked($"Received {delivery.id}") == 1, "the receipt paid");
            double cash2 = e.cash;
            double revenue2 = e.revenueTotal;
            ShipmentSystem.DeliverInbound(h.Ctx(), delivery, t);
            ShipmentSystem.DeliverInbound(h.Ctx(), delivery, t);
            Assert.Equal(cash2, e.cash);
            Assert.Equal(revenue2, e.revenueTotal);

            // nor does the game's own delivery of the order when its time comes: each is on the books once
            Assert.True(h.s.time > order.deliverAt, "the order's own delivery time has passed");
            Assert.Equal(1, Booked($"Delivered {order.id}"));
            Assert.Equal(1, Booked($"Received {delivery.id}"));
        }

        /// <summary>
        /// Why a job still in the list is not being worked, as the HUD can say it: the job's own reason (the dock panel and
        /// the job list show it), a lane holding it back, every forklift busy (the "waiting for a free forklift" line), or
        /// its door already having all the forklifts it takes on its work (the door shows the one working it). Null when
        /// none of these holds.
        /// </summary>
        static string Explained(GameState s, Task t, bool fleetBusy, Dictionary<string, int> atDoor)
        {
            if (!Empty(t.blockedReason)) return t.blockedReason;
            if (!Empty(t.heldBy)) return $"held for {t.heldBy}";
            if (fleetBusy) return "every forklift busy";
            string lane = TaskSystem.LaneOf(s, t);
            if (lane != null && atDoor.TryGetValue(lane, out var n) && n >= TaskSystem.ForkliftsPerDoor(s)) return $"{lane} has its forklifts";
            return null;
        }

        [Fact(DisplayName = "thirty sim minutes of the unit on autopilot keep the state sound and leave no job waiting five minutes without a reason the HUD can show")]
        public void ThirtySimMinutesOfTheUnitOnAutopilotKeepTheStateSoundAndLeaveNoJobWaitingWithoutAReason()
        {
            var h = Create(start: "unit");
            Assert.True(h.s.settings.autopilot, "on autopilot");
            var problems = new List<string>();
            var unexplainedSince = new Dictionary<string, double>();
            int checks = 0;
            int completed = 0;
            h.Run(30 * SIM_MINUTE, () =>
            {
                // once a sim second
                if (h.s.tick % 30 != 0) return false;
                checks++;
                AutoResolve(h);
                foreach (var x in Invariants.CheckInvariants(h.s)) problems.Add($"{Js.Fixed(h.s.time, 1)} s: {x}");
                bool fleetBusy = !h.s.forklifts.Some(f => TaskSystem.ForkliftAvailable(h.s, f));
                var atDoor = new Dictionary<string, int>();
                foreach (var t in h.s.tasks.ValuesInPlace)
                {
                    if (t.status != TaskStatus.active) continue;
                    string lane = TaskSystem.LaneOf(h.s, t);
                    if (lane != null) atDoor[lane] = (atDoor.TryGetValue(lane, out var n) ? n : 0) + 1;
                }
                var still = new HashSet<string>();
                foreach (var t in h.s.tasks.ValuesInPlace)
                {
                    if (t.status != TaskStatus.pending || Explained(h.s, t, fleetBusy, atDoor) != null) continue;
                    still.Add(t.id);
                    if (!unexplainedSince.ContainsKey(t.id)) unexplainedSince[t.id] = h.s.time;
                    else if (h.s.time - unexplainedSince[t.id] > 5 * SIM_MINUTE && h.s.time - t.createdAt > 5 * SIM_MINUTE)
                    {
                        problems.Add($"{Js.Fixed(h.s.time, 1)} s: {t.type} {t.id} for {t.palletId ?? "no pallet"} has waited {Js.Fixed((h.s.time - t.createdAt) / SIM_MINUTE, 1)} sim minutes with nothing to say why");
                        unexplainedSince[t.id] = h.s.time;
                    }
                }
                foreach (var k in new List<string>(unexplainedSince.Keys)) if (!still.Contains(k)) unexplainedSince.Remove(k);
                completed = Math.Max(completed, h.s.metrics.completedToday);
                return false;
            });
            Assert.True(checks >= 1790, $"checked once a sim second ({checks})");
            Assert.True(problems.Count == 0, string.Join("\n", problems.Count > 10 ? problems.GetRange(0, 10) : problems));
            Assert.True(completed > 0, "the unit saw trucks through");
        }
    }
}
