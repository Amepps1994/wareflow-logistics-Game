using System;
using System.Collections.Generic;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tests.Ported;
using Xunit;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// A forklift breaking down part way through a job that is not an ordinary dispatched one: the player's pick-up
    /// order (a move to wherever it is told next) and the slotting system's re-slot move. The breakdown used to put such a
    /// job back in the list with nowhere to take it, so no forklift could ever take it again: the pallet kept the dead job
    /// (a truck with it aboard held its door for good) and the forklift stayed under the player's orders until it next
    /// parked; the re-slot stood in the list until real work turned up. The original TypeScript game has the same fault.
    /// Both are fixed: the pick-up order ends, and the re-slot keeps the slot it was booked for. The re-slot fix is a
    /// deliberate change from the original (Andrew's decision D-PARITY (b)), so the storage views' classic-demand case is
    /// checked against the C# game's own recording (StorageViewsTests, storage-cs.json).
    /// </summary>
    public class BreakdownRecoveryTests
    {
        static bool Empty(string x) => string.IsNullOrEmpty(x);

        /// <summary>The forklifts the breakdown event picks from: not broken down already, not carrying, not charging.</summary>
        static List<Forklift> Breakable(GameState s) =>
            s.forklifts.Values.Filter(f => f.brokenUntil <= s.time && Empty(f.carried) && f.status != ForkliftStatus.charging);

        /// <summary>The breakdown event, steered onto this forklift (the game's random stream wound on to a pick of it).</summary>
        static GameEvent BreakDown(SimHarness h, Forklift f)
        {
            var s = h.s;
            var fl = Breakable(s);
            int at = fl.IndexOf(f);
            Assert.True(at >= 0 && fl.Count >= 2, $"the event can pick {f.id} ({fl.Count} to pick from)");
            for (int k = 0; k < 64; k++)
            {
                int rng = s.rng;
                if ((int)Math.Floor(Rng.NextRandom(s) * fl.Count) == at)
                {
                    s.rng = rng;
                    break;
                }
            }
            var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.forkliftBreakdown);
            Assert.True(ev != null && ev.data.forkliftId == f.id, $"the breakdown lands on {f.id}");
            return ev;
        }

        /// <summary>Run on until every forklift has set its pallet down (and none is charging), so the event can pick any of them.</summary>
        static void UntilAllFree(SimHarness h) =>
            Assert.True(h.Run(240, () => Breakable(h.s).Count == h.s.forklifts.Count), "every forklift free of pallets at once");

        public static IEnumerable<object[]> Openings()
        {
            yield return new object[] { "classic" };
            yield return new object[] { "unit" };
        }

        [Fact(DisplayName = "a pick-up order for a pallet inside a docked truck, cut short by a breakdown, is over: the truck is unloaded and leaves")]
        public void APickUpOrderForAPalletInsideADockedTruckCutShortByABreakdownIsOver()
        {
            var h = Create();
            Quiet(h.s);
            var t = h.s.trucks["TRK-2481"];
            Assert.True(h.Run(300, () => t.status == TruckStatus.unloading), $"TRK-2481 unloading at its door ({t.status})");
            UntilAllFree(h);
            // a pallet still aboard that no forklift is on its way to
            var p = t.cargo.Map(id => h.s.pallets[id]).FindFirst(x => Empty(x.taskId) || h.s.tasks[x.taskId]?.status == TaskStatus.pending);
            Assert.True(p != null, "a pallet aboard waiting for its unload");
            var f = h.s.forklifts["FL-01"];
            var r = h.cmd.ForkliftPickUp(f.id, p.id);
            Assert.True(r.ok, r.message);
            string job = f.taskId;
            h.Run(0.5);
            Assert.True(p.loc is PalletOnTruck && f.taskId == job, "on its way, the pallet still aboard");
            var ev = BreakDown(h, f);
            bool overAtOnce = h.s.tasks[job] == null && !f.manual;
            Assert.True(h.cmd.ResolveEvent(ev.id, "repair").ok);
            bool worked = false;
            bool gone = h.Run(900, () =>
            {
                if (f.brokenUntil <= h.s.time && !Empty(f.taskId) && h.s.tasks[f.taskId]?.manual == false) worked = true;
                return h.s.trucks["TRK-2481"] == null;
            });
            Assert.True(gone, $"TRK-2481 unloaded and gone (it is {t.status} with {t.cargo.Count} aboard; the order is {h.s.tasks[job]?.status.ToString() ?? "over"})");
            Assert.True(h.s.tasks[job] == null, "the pick-up order is over");
            Assert.True(p.taskId != job, "the pallet is free of it");
            Assert.True(p.loc is PalletInSlot, $"the pallet was unloaded and stored ({p.loc.kind})");
            Assert.False(f.manual, "the forklift is back on automatic work");
            Assert.True(worked, "and took automatic jobs once repaired");
            Assert.Equal(ShipmentStatus.delivered, h.s.shipments[t.shipmentId].status);
            Assert.Empty(Invariants.CheckInvariants(h.s));
            // over the moment it broke down, and the card said so
            Assert.True(overAtOnce, "the order ended with the breakdown");
            Assert.Contains($"Its order for {p.id} is cancelled: once repaired it goes back to automatic work.", ev.message);
        }

        [Theory(DisplayName = "a pick-up order for a stored pallet, cut short by a breakdown, is over: the pallet is free and the forklift back on automatic work")]
        [MemberData(nameof(Openings))]
        public void APickUpOrderForAStoredPalletCutShortByABreakdownIsOver(string start)
        {
            var h = Create(start: start);
            Quiet(h.s);
            UntilAllFree(h);
            var L = h.L();
            string slot = L.rackSlotIds.FindFirst(id => !Empty(h.s.slots[id].palletId) && Empty(h.s.pallets[h.s.slots[id].palletId].taskId) && Empty(h.s.pallets[h.s.slots[id].palletId].shipmentId));
            Assert.True(slot != null, "a stored pallet nobody is moving");
            var p = h.s.pallets[h.s.slots[slot].palletId];
            var f = h.s.forklifts["FL-01"];
            var r = h.cmd.ForkliftPickUp(f.id, p.id);
            Assert.True(r.ok, r.message);
            string job = f.taskId;
            h.Run(0.5);
            Assert.True(p.loc is PalletInSlot && f.taskId == job, "on its way, the pallet still in its slot");
            var ev = BreakDown(h, f);
            bool overAtOnce = h.s.tasks[job] == null && !f.manual;
            Assert.True(h.cmd.ResolveEvent(ev.id, "repair").ok);
            Assert.True(h.Run(120, () => f.brokenUntil <= h.s.time && (TaskSystem.ForkliftAvailable(h.s, f) || (!Empty(f.taskId) && h.s.tasks[f.taskId]?.manual == false))), $"repaired and free for automatic work (manual {f.manual}, job {f.taskId ?? "none"})");
            Assert.True(h.s.tasks[job] == null, "the pick-up order is over");
            Assert.True(p.taskId != job, "the pallet is free of it");
            Assert.False(f.manual, "the forklift is back on automatic work");
            Assert.Empty(Invariants.CheckInvariants(h.s));
            // over the moment it broke down (it used to stay under the player's orders until it next parked), and the card said so
            Assert.True(overAtOnce, "the order ended with the breakdown");
            Assert.Contains($"Its order for {p.id} is cancelled: once repaired it goes back to automatic work.", ev.message);
        }

        /// <summary>
        /// The opening's work done and the storage set to By demand, run on until the slotting system books a re-slot and a
        /// forklift is on its way to it (the pallet not lifted yet), with another one free for the breakdown event to pick.
        /// </summary>
        static (Forklift f, ReslotMove move) OnItsWayToAReslot(SimHarness h)
        {
            // the opening's trucks served and gone, so the floor falls quiet and the slotting system finds time to re-slot
            Assert.True(h.Run(1800, () => h.s.trucks.Count == 0 && h.s.tasks.Count == 0), $"the opening's work done ({h.s.trucks.Count} trucks, {h.s.tasks.Count} jobs)");
            Assert.True(h.cmd.SetSlotting(SlottingStrategy.demand).ok);
            Forklift f = null;
            Assert.True(h.Run(600, () =>
            {
                var m = h.s.slotting.move;
                var k = m != null ? h.s.tasks[m.taskId] : null;
                f = k?.status == TaskStatus.active ? h.s.forklifts[k.forkliftId] : null;
                return f != null && Empty(f.carried) && Breakable(h.s).Count >= 2;
            }), "a forklift on its way to a re-slot");
            var move = h.s.slotting.move;
            Assert.True(h.s.pallets[move.palletId].loc is PalletInSlot ps && ps.slotId == move.from, "the pallet still where it was");
            return (f, move);
        }

        /// <summary>The move is back in the list as it was booked: bound for its own slot, which is held for it, its pallet waiting for it.</summary>
        static void BackInTheListAsBooked(SimHarness h, string taskId, string to)
        {
            var job = h.s.tasks[taskId];
            Assert.True(job != null && job.status == TaskStatus.pending && Empty(job.forkliftId), $"the move is back in the list ({job?.status.ToString() ?? "gone"})");
            Assert.True(job.destSlot == to, $"still bound for {to} (bound for {job.destSlot ?? "nowhere"})");
            Assert.True(h.s.slots[to].reservedBy == taskId, $"{to} still held for it (held for {h.s.slots[to].reservedBy ?? "nobody"})");
            Assert.True(h.s.pallets[job.palletId].taskId == taskId, "its pallet waits for it");
        }

        [Theory(DisplayName = "a re-slot move cut short by a breakdown is finished or dropped, never left in the list with nowhere to go")]
        [MemberData(nameof(Openings))]
        public void AReslotMoveCutShortByABreakdownIsFinishedOrDropped(string start)
        {
            var h = Create(start: start);
            Quiet(h.s);
            var (f, move) = OnItsWayToAReslot(h);
            var p = h.s.pallets[move.palletId];
            var ev = BreakDown(h, f);
            BackInTheListAsBooked(h, move.taskId, move.to);
            Assert.True(h.cmd.ResolveEvent(ev.id, "repair").ok);
            // finished by whichever forklift takes it, or dropped (when the floor is no longer quiet)
            Assert.True(h.Run(300, () => h.s.slotting.move == null), $"the re-slot is over (its job is {h.s.tasks[move.taskId]?.status.ToString() ?? "gone"}, bound for {h.s.tasks[move.taskId]?.destSlot ?? "nowhere"})");
            Assert.True(h.s.tasks[move.taskId] == null, "its job is gone");
            Assert.True(p.taskId != move.taskId, "the pallet is free of it");
            Assert.True(h.s.slots[move.to].reservedBy != move.taskId, "its destination is not held for it");
            Assert.True(p.loc is PalletInSlot l && (l.slotId == move.to || l.slotId == move.from), $"the pallet is in one of the two slots ({p.loc.kind})");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Theory(DisplayName = "a re-slot move handed back when the player sends its forklift elsewhere keeps its slot, and another forklift finishes it")]
        [MemberData(nameof(Openings))]
        public void AReslotMoveHandedBackByThePlayersOrderKeepsItsSlotAndIsFinished(string start)
        {
            var h = Create(start: start);
            Quiet(h.s);
            var (f, move) = OnItsWayToAReslot(h);
            var p = h.s.pallets[move.palletId];
            // the player sends it to wait on the cross aisle where it is: its job is handed back (ForkliftSystem.CancelTaskBack)
            var r = h.cmd.ForkliftMoveTo(f.id, f.x, INTERIOR.crossZ);
            Assert.True(r.ok, r.message);
            Assert.True(Empty(f.taskId) && f.manual, $"{f.id} off on the player's order");
            BackInTheListAsBooked(h, move.taskId, move.to);
            Assert.True(h.Run(300, () => h.s.slotting.move == null), $"the re-slot is over (its job is {h.s.tasks[move.taskId]?.status.ToString() ?? "gone"}, bound for {h.s.tasks[move.taskId]?.destSlot ?? "nowhere"})");
            Assert.True(p.loc is PalletInSlot l && l.slotId == move.to, $"the pallet was moved to {move.to} ({p.loc.kind})");
            Assert.True(h.s.tasks[move.taskId] == null, "its job is gone");
            Assert.True(p.taskId != move.taskId, "the pallet is free of it");
            Assert.True(h.s.slots[move.to].reservedBy != move.taskId, "its slot is not held for it any longer");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "a cage on its way to the repack bench, handed back when the player sends its forklift elsewhere, keeps its bench position and gets there")]
        public void ACageOnItsWayToTheRepackBenchHandedBackKeepsItsBenchPositionAndGetsThere()
        {
            var h = Create(start: "unit");
            Quiet(h.s);
            Assert.True(h.Run(1800, () => h.s.trucks.Count == 0 && h.s.tasks.Count == 0), $"the opening's work done ({h.s.trucks.Count} trucks, {h.s.tasks.Count} jobs)");
            UntilAllFree(h);
            var s = h.s;
            var L = h.L();
            string lane = L.sortSlotIds.FindFirst(id => Helpers.SlotFree(s, id));
            string bench = L.repackSlotIds.FindFirst(id => Helpers.SlotFree(s, id));
            string slot = L.rackSlotIds.FindFirst(id => !Empty(s.slots[id].palletId) && Empty(s.pallets[s.slots[id].palletId].taskId) && Empty(s.pallets[s.slots[id].palletId].shipmentId));
            Assert.True(lane != null && bench != null && slot != null, "a free sort lane, a free bench position and a stored cage nobody is moving");
            // A scanned cage found damaged in a sort lane, booked for a forklift to the repack bench as the sort lanes book it
            // (InventorySystem: a free bench position, held for the move). The lanes book it so only at a site with a repack
            // bench that is not a parcel hub, and today only the hub has a bench (its sorters push the cages there), so it is
            // booked here by hand, at the hub, as InventorySystem would.
            var p = s.pallets[s.slots[slot].palletId];
            s.slots[slot].palletId = null;
            s.slots[lane].palletId = p.id;
            p.loc = new PalletInSlot(lane);
            p.sorted = true;
            p.damaged = true;
            var k = Factories.CreateTask(s, TaskType.move, new EndpointSlot(lane), new EndpointSlot(bench), new TaskOpts { palletId = p.id, destSlot = bench, priority = TaskSystem.TaskPriority(s, TaskType.move, null, null) });
            s.slots[bench].reservedBy = k.id;
            Forklift f = null;
            Assert.True(h.Run(120, () =>
            {
                f = k.status == TaskStatus.active ? s.forklifts[k.forkliftId] : null;
                return f != null && Empty(f.carried);
            }), $"a forklift on its way to the cage (the job is {k.status}{(Empty(k.blockedReason) ? "" : ": " + k.blockedReason)})");
            Assert.True(p.loc is PalletInSlot ps && ps.slotId == lane, "the cage still in its sort lane");
            var r = h.cmd.ForkliftMoveTo(f.id, f.x, INTERIOR.crossZ);
            Assert.True(r.ok, r.message);
            BackInTheListAsBooked(h, k.id, bench);
            bool there = false;
            Assert.True(h.Run(300, () =>
            {
                there |= p.loc is PalletInSlot b && b.slotId == bench;
                return s.tasks[k.id] == null;
            }), $"its job is done (it is {s.tasks[k.id]?.status.ToString() ?? "gone"}, bound for {s.tasks[k.id]?.destSlot ?? "nowhere"}; the cage is {p.loc.kind})");
            Assert.True(there, "the cage was set down at the bench");
            Assert.True(s.slots[bench].reservedBy != k.id, "the bench position is not held for it any longer");
            Assert.Empty(Invariants.CheckInvariants(s));
        }
    }
}
