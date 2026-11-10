using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Commands
{
    /// <summary>
    /// Stock control's commands (round 5, Config/StockControl): the Stock tab's cycle counts switch, and two tools for the
    /// debug panel and the batch pictures (a knock to the racking, a pallet signed for unchecked), which mark the career.
    /// </summary>
    public sealed partial class GameCommands
    {
        /// <summary>Cycle counts on (as built) or off at this site: off, the records are put right only by a recount or a customer's claim.</summary>
        public CommandResult SetCycleCounts(bool on)
        {
            var s = S();
            var st = StockSystem.Of(s);
            st.countsOff = on ? (bool?)null : true;
            if (!on && st.countTask != null)
            {
                // a count still waiting for a forklift is called off; one under way is finished
                var k = s.tasks[st.countTask];
                if (k != null && k.status == TaskStatus.pending)
                {
                    TaskSystem.CancelTask(s, k);
                    st.countTask = null;
                }
            }
            return Ok(on
                ? "Cycle counts on: the system counts a rack pallet whenever the floor is quiet."
                : "Cycle counts off: a pallet's records are put right only by a recount, or when its customer finds it short.");
        }

        /// <summary>
        /// Debug tools and the batch pictures: a knock to the racking of this grade at the first rack position with a pallet in
        /// it (or the first rack position), found at once as a driver's report would. Marks the career.
        /// </summary>
        public CommandResult DebugRackStrike(RackGrade grade)
        {
            var s = S();
            var c = Ctx();
            var L = c.L;
            string slot = null;
            foreach (var id in L.rackSlotIds)
            {
                if (!Racking.Racked(L, L.slots[id]) || Racking.DamageAt(s, id) != null) continue;
                if (slot == null) slot = id;
                if (!string.IsNullOrEmpty(s.slots[id]?.palletId))
                {
                    slot = id;
                    break;
                }
            }
            if (slot == null) return Fail("No racking here to knock.");
            Forklift f = null;
            foreach (var x in s.forklifts.ValuesInPlace)
            {
                f = x;
                break;
            }
            var d = Racking.Strike(c, f, L.slots[slot], grade == RackGrade.collapsed ? RackGrade.red : grade);
            if (d == null) return Fail("Nothing came of it.");
            if (grade == RackGrade.collapsed) Racking.Collapse(c, d);
            else if (d.foundAt == null)
            {
                d.reported = true;
                Racking.Found(c, d, "Reported by the driver");
            }
            s.progress.devToolsUsed = true;
            return Ok($"{d.label}: {d.grade}.");
        }

        /// <summary>Debug tools and the batch pictures: the first free rack pallet of goods made a few units short and signed for unchecked. Marks the career.</summary>
        public CommandResult DebugShortPallet()
        {
            var s = S();
            var L = Layout.Site.GetLayout(s);
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (!(p.loc is PalletInSlot ps) || L.slots[ps.slotId]?.kind != SlotKind.rack || !string.IsNullOrEmpty(p.taskId) || !string.IsNullOrEmpty(p.shipmentId) || p.units < 5) continue;
                if (Data.Products.Product(p.sku).freight != Freight.goods) continue;
                p.units -= 3;
                p.uncheckedAt = L.docks.Count > 0 ? L.docks[0].id : "";
                s.progress.devToolsUsed = true;
                return Ok($"{p.id}: 3 units short of its records, signed for unchecked.");
            }
            return Fail("No free rack pallet of goods.");
        }
    }
}
