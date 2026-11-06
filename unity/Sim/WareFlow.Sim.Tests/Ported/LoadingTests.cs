using System.Collections.Generic;
using Xunit;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group3Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/loading.test.ts: a forklift that starts loading a truck stays on it.</summary>
    public class LoadingTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        [Fact(DisplayName = "a forklift that starts loading a truck keeps loading it until it is done, rather than one cage and away")]
        public void AForkliftThatStartsLoadingATruckKeepsLoadingIt()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var t = s.trucks["TRK-2206"];
            Assert.True(t.assignedDock == "D1", "the set-up: TRK-2206 loading at Dock 1");
            var sh = s.shipments[t.shipmentId];
            // its order's cages all staged in its door's lane, each with its load job, and two forklifts free for them
            var stage = h.L().docks[0].stageSlots.Filter(id => string.IsNullOrEmpty(s.slots[id].palletId) && string.IsNullOrEmpty(s.slots[id].reservedBy));
            foreach (var id in stage.GetRange(0, System.Math.Min(3, stage.Count)))
            {
                var p = Factories.CreatePallet(s, sh.lines[0].sku, new PalletInSlot(id));
                s.slots[id].palletId = p.id;
                p.shipmentId = sh.id;
                sh.palletIds.Add(p.id);
                sh.totalPallets++;
                sh.picked++;
                Factories.CreateTask(s, TaskType.load, new EndpointSlot(id), new EndpointTruck(t.id), new TaskOpts { palletId = p.id, truckId = t.id, shipmentId = sh.id, priority = TaskSystem.TaskPriority(s, TaskType.load, t, sh) });
            }
            var loads = s.tasks.Values.Filter(k => k.type == TaskType.load && k.truckId == t.id);
            Ok(loads.Count >= 4, $"{loads.Count} loads to do");
            foreach (var f in s.forklifts.Values)
            {
                f.taskId = null;
                f.steps = new List<ForkliftStep>();
                f.locks = new List<string>();
                f.waitingFor = null;
                f.loadingTruck = null;
            }
            foreach (var k in loads)
            {
                k.status = TaskStatus.pending;
                k.forkliftId = null;
            }
            s.locks = new OrderedMap<string>();
            s.lockQueue = new OrderedMap<List<string>>();
            // one forklift on automatic work; the others are the player's
            var fleet = s.forklifts.Values;
            var one = fleet[0];
            for (int i = 1; i < fleet.Count; i++) fleet[i].manual = true;
            Ok(h.Run(5 * MIN, () => loads.Any(k => k.status == TaskStatus.active && k.forkliftId == one.id)), "the forklift starts on the truck");
            // then a more pressing job elsewhere, a put-away out of Dock 2's lane: without the rule the forklift would leave
            // the truck for it after that one cage
            var other = h.L().docks[1].stageSlots.FindFirst(id => string.IsNullOrEmpty(s.slots[id].palletId) && string.IsNullOrEmpty(s.slots[id].reservedBy));
            var op = Factories.CreatePallet(s, "BX-M", new PalletInSlot(other));
            s.slots[other].palletId = op.id;
            var away = Factories.CreateTask(s, TaskType.putaway, new EndpointSlot(other), new EndpointStorage(), new TaskOpts { palletId = op.id, priority = 95 });
            Ok(away.priority > Js.Max(loads.Map(k => k.priority)), "the put-away outranks the loads");
            // every job the forklift takes until the order is loaded is one of that order's cages
            var seq = new List<string>();
            Ok(
                h.Run(40 * MIN, () =>
                {
                    if (!string.IsNullOrEmpty(one.taskId) && seq.Last() != one.taskId) seq.Add(one.taskId);
                    return sh.loaded >= sh.totalPallets;
                }),
                $"the order is loaded ({sh.loaded} of {sh.totalPallets})");
            Ok(seq.Count >= loads.Count, $"{seq.Count} jobs taken for {loads.Count} loads");
            Ok(!seq.Contains(away.id), "it never left the truck for the put-away");
            Ok(seq.All(id => loads.Any(k => k.id == id)), $"every job was one of the truck's loads ({string.Join(", ", seq)})");
            h.Run(2 * MIN);
            Assert.True(one.loadingTruck == null, "and it is free for other work once the truck is loaded");
            Assert.Empty(Invariants.CheckInvariants(s));
        }
    }
}
