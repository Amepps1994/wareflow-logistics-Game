using System;
using System.Collections.Generic;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tests.Ported;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// A forklift breaking down part way through a job that is not an ordinary dispatched one: the player's pick-up
    /// order (a move to wherever it is told next) and the slotting system's re-slot move. The breakdown used to put such a
    /// job back in the list with nowhere to take it, so no forklift could ever take it again: the pallet kept the dead job
    /// (a truck with it aboard held its door for good) and the forklift stayed under the player's orders until it next
    /// parked; the re-slot stood in the list until real work turned up. The original TypeScript game has the same fault.
    /// The pick-up is fixed; the re-slot is not yet (see its test).
    /// </summary>
    public class BreakdownRecoveryTests
    {
        /// <summary>Why the re-slot test is skipped.</summary>
        const string RESLOT_PARITY =
            "The re-slot is left as the original has it: the storage views' classic-demand fixture (storage-ts.json) records " +
            "a breakdown on a re-slot, and finishing or dropping the move instead gives 6 re-slots by tick 30000 where the " +
            "TypeScript game has 5. It needs the fix in the TypeScript game (eventSystem.ts) and that fixture recorded again.";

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

        [Theory(DisplayName = "a re-slot move cut short by a breakdown is finished or dropped, never left in the list with nowhere to go", Skip = RESLOT_PARITY)]
        [MemberData(nameof(Openings))]
        public void AReslotMoveCutShortByABreakdownIsFinishedOrDropped(string start)
        {
            var h = Create(start: start);
            Quiet(h.s);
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
            var p = h.s.pallets[move.palletId];
            Assert.True(p.loc is PalletInSlot ps && ps.slotId == move.from, "the pallet still where it was");
            var ev = BreakDown(h, f);
            Assert.True(h.cmd.ResolveEvent(ev.id, "repair").ok);
            // finished by whichever forklift takes it, or dropped (when the floor is no longer quiet)
            Assert.True(h.Run(300, () => h.s.slotting.move == null), $"the re-slot is over (its job is {h.s.tasks[move.taskId]?.status.ToString() ?? "gone"}, bound for {h.s.tasks[move.taskId]?.destSlot ?? "nowhere"})");
            Assert.True(h.s.tasks[move.taskId] == null, "its job is gone");
            Assert.True(p.taskId != move.taskId, "the pallet is free of it");
            Assert.True(h.s.slots[move.to].reservedBy != move.taskId, "its destination is not held for it");
            Assert.True(p.loc is PalletInSlot l && (l.slotId == move.to || l.slotId == move.from), $"the pallet is in one of the two slots ({p.loc.kind})");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }
    }
}
