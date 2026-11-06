using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// A pallet the player has a forklift pick up and then gives no order for is stored by the forklift itself after
    /// a while (ForkliftSystem's hold step). A pallet the sorting area scanned goes by demand there, as the put-away and
    /// StoreElsewhere place it, and as the Stock page says; the 1.x game left the scan out of this one call.
    /// </summary>
    public class PickUpStoreTests
    {
        const double MINUTE = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MINUTE;

        [Fact(DisplayName = "a cage the sort benches scanned, picked up and left on the forks, is stored where By demand would put it, also under Nearest")]
        public void AScannedCageLeftOnTheForksIsStoredByDemand()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Assert.Equal(SlottingStrategy.nearest, s.slotting.strategy);
            string forklift = null, pallet = null;
            // where the scan sends a cage and where Nearest sends stock never scanned are different places from this one
            // (its own place counted free, as it is once lifted), so the check below can tell the two rules apart
            bool RulesDiffer(Pallet p, string slotId)
            {
                var def = h.L().slots[slotId];
                var st = s.slots[slotId];
                string was = st.palletId;
                st.palletId = null;
                string plain = SlottingSystem.ChooseStorageSlot(h.Ctx(), p.sku, def.x, def.z, sorted: false);
                string byScan = SlottingSystem.ChooseStorageSlot(h.Ctx(), p.sku, def.x, def.z, sorted: true);
                st.palletId = was;
                return plain != byScan;
            }
            // a scanned cage resting in a holding row, and a forklift free to take the order
            Assert.True(h.Run(4 * HOUR, () =>
            {
                foreach (var p in s.pallets.ValuesInPlace)
                {
                    if (p.sorted != true || !string.IsNullOrEmpty(p.taskId) || !(p.loc is PalletInSlot ps)) continue;
                    if (h.L().slots[ps.slotId]?.kind != SlotKind.rack || !RulesDiffer(p, ps.slotId)) continue;
                    foreach (var f in s.forklifts.ValuesInPlace)
                    {
                        if (!h.cmd.ForkliftPickUp(f.id, p.id).ok) continue;
                        forklift = f.id;
                        pallet = p.id;
                        return true;
                    }
                }
                return false;
            }), "a scanned cage in a holding row picked up by a forklift");
            Task task = null;
            // no drop order: once it has the cage and the hold runs out, the forklift picks a place for it
            Assert.True(h.Run(10 * MINUTE, () =>
            {
                var f = s.forklifts[forklift];
                var k = f?.taskId != null ? s.tasks[f.taskId] : null;
                if (f?.carried == pallet && k != null && k.destSlot != null) task = k;
                return task != null;
            }), $"{forklift} stores {pallet} by itself");
            var fl = s.forklifts[forklift];
            var cage = s.pallets[pallet];
            string chosen = task.destSlot;
            // the same choice made again in the same state, by the scan and without it
            s.slots[chosen].reservedBy = null;
            string byScan = SlottingSystem.ChooseStorageSlot(h.Ctx(), cage.sku, fl.x, fl.z, sorted: true);
            string plain = SlottingSystem.ChooseStorageSlot(h.Ctx(), cage.sku, fl.x, fl.z, sorted: false);
            s.slots[chosen].reservedBy = task.id;
            Assert.Equal(byScan, chosen);
            Assert.NotEqual(plain, byScan);
        }
    }
}
