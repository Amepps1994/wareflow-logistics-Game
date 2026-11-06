using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/reroute.test.ts: a forklift carrying a pallet to be stored in a lane a breakdown has shut stores it elsewhere
    /// (forkliftSystem's storeElsewhere) instead of standing at the lane's mouth until the repair, holding the slot meanwhile.
    /// </summary>
    public class RerouteTests
    {
        /// <summary>Four crewed forklifts at Southfield standing idle, racks full, no other work and none coming in.</summary>
        static SimHarness FourIdle()
        {
            var h = Create(tutorial: true, seed: 11);
            Quiet(h.s);
            h.cmd.SkipTutorial();
            h.s.economy.cash += 120000;
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            Assert.True(h.Run(600, () => h.s.forklifts.Count == 4 && h.s.forklifts.Values.All(f => !string.IsNullOrEmpty(f.driverId) && h.s.staff[f.driverId]?.status == StaffStatus.working)), "all four crewed");
            h.cmd.SetAutopilot(false);
            Assert.True(h.Run(900, () => h.s.forklifts.Values.All(f => string.IsNullOrEmpty(f.taskId)) && !h.s.trucks.Values.Any(t => !string.IsNullOrEmpty(t.assignedDock))), "the opening truck done");
            foreach (var k in h.s.tasks.Values) h.s.tasks.Remove(k.id);
            foreach (var p in h.s.pallets.Values) p.taskId = null;
            FillRacks(h);
            return h;
        }

        static string ZoneOfSlot(SimHarness h, string slotId) => h.L().nodes[h.L().slots[slotId].node].zone;

        /// <summary>Empty one rack slot of `aisle` (its pallet taken away), and return it.</summary>
        static string FreeSlotIn(SimHarness h, string aisle, HashSet<string> skip = null)
        {
            skip ??= new HashSet<string>();
            string id = h.L().rackSlotIds.First(x => ZoneOfSlot(h, x) == aisle && !skip.Contains(h.s.slots[x].palletId ?? "") && !string.IsNullOrEmpty(h.s.slots[x].palletId) && string.IsNullOrEmpty(h.s.pallets[h.s.slots[x].palletId]?.taskId));
            string pid = h.s.slots[id].palletId;
            h.s.pallets.Remove(pid);
            h.s.slots[id].palletId = null;
            return id;
        }

        /// <summary>A pallet set down in Dock 1's staging lane, and a put-away job for it.</summary>
        static (Task job, Pallet pallet) Putaway(SimHarness h)
        {
            string stage = h.L().docks[0].stageSlots.First(id => string.IsNullOrEmpty(h.s.slots[id].palletId) && string.IsNullOrEmpty(h.s.slots[id].reservedBy));
            var pallet = Factories.CreatePallet(h.s, "BX-M", new PalletInSlot(stage));
            h.s.slots[stage].palletId = pallet.id;
            var job = Factories.CreateTask(h.s, TaskType.putaway, new EndpointSlot(stage), new EndpointStorage(), new TaskOpts { palletId = pallet.id, priority = 42 });
            return (job, pallet);
        }

        [Fact(DisplayName = "carrying a pallet to an aisle that a breakdown has just shut, a forklift stores it elsewhere")]
        public void CarryingAPalletToAnAisleThatABreakdownHasJustShutAForkliftStoresItElsewhere()
        {
            var h = FourIdle();
            string a2 = FreeSlotIn(h, "aisle:A2");
            string a3 = FreeSlotIn(h, "aisle:A3");
            var (job, pallet) = Putaway(h);
            Forklift carrier = null;
            Assert.True(h.Run(120, () => (carrier = h.s.forklifts.Values.Find(f => f.carried == pallet.id)) != null), "picked up");
            string first = h.s.tasks[job.id].destSlot;
            Assert.True(first == a2 || first == a3, "bound for one of the two free slots");
            string shut = ZoneOfSlot(h, first);
            string other = first == a2 ? a3 : a2;
            // another forklift standing in that aisle breaks down there
            var node = h.L().nodes.Values.Where(n => n.zone == shut).ToList().Sorted((x, y) => x.z - y.z)[0];
            var broken = h.s.forklifts.Values.Find(f => f != carrier && string.IsNullOrEmpty(f.taskId));
            broken.x = node.x;
            broken.z = node.z;
            broken.prevX = node.x;
            broken.prevZ = node.z;
            broken.heading = -Math.PI / 2;
            broken.prevHeading = -Math.PI / 2;
            broken.steps = new List<ForkliftStep>();
            broken.stepIndex = 0;
            broken.parked = 0;
            broken.parkedAt = null;
            broken.chargerId = null;
            broken.locks = new List<string> { shut };
            h.s.locks[shut] = broken.id;
            EventSystem.BreakDown(h.Ctx(), broken, 300);
            Assert.True(h.Run(240, () => h.s.tasks[job.id] == null), "the put-away is done well before the repair");
            Assert.True(broken.brokenUntil > h.s.time, "still under repair");
            var loc = h.s.pallets[pallet.id].loc;
            Assert.True(loc is PalletInSlot l && l.slotId == other, $"stored in the other aisle's free slot ({other}), not {first}");
            Assert.True(h.s.slots[first].reservedBy == null, "the first slot was handed back");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "a forklift that breaks down after setting its pallet down does not put the finished job back in the list")]
        public void AForkliftThatBreaksDownAfterSettingItsPalletDownDoesNotPutTheFinishedJobBackInTheList()
        {
            var h = FourIdle();
            FreeSlotIn(h, "aisle:A2");
            var (job, pallet) = Putaway(h);
            Forklift f = null;
            // the pallet is down in its rack slot and the forklift is backing out of the aisle, the job not yet finished
            Assert.True(
                h.Run(240, () =>
                {
                    f = h.s.forklifts.Values.Find(x => x.taskId == job.id);
                    string from = job.from is EndpointSlot es ? es.slotId : "";
                    return f != null && pallet.loc is PalletInSlot l && l.slotId != from && string.IsNullOrEmpty(f.carried);
                }),
                "the set-up: set down, still on the job");
            string where = pallet.loc is PalletInSlot w ? w.slotId : "";
            EventSystem.BreakDown(h.Ctx(), f, 60);
            h.Run(1);
            Assert.True(h.s.tasks[job.id] == null, "the job is not waiting in the list again");
            Assert.True(pallet.loc is PalletInSlot l1 && l1.slotId == where, "the pallet stays where it was set down");
            h.Run(120);
            Assert.True(pallet.loc is PalletInSlot l2 && l2.slotId == where, "and nobody comes to move it again");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }
    }
}
