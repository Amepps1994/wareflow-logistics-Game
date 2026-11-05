using System;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// OfficeSystem (the original `systems/officeSystem.ts`): the part of the office's work that happens on the clock:
    /// the IT technicians reconcile the stock records, one pallet whose records and contents disagree every few minutes
    /// per technician, from the system and without a forklift.
    /// </summary>
    public static class OfficeSystem
    {
        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.office == null || s.tick % 30 != 19) return;
            int techs = OfficeEffects.Of(s).staffed[OfficeRole.it];
            if (techs == 0) return;
            if (s.time < s.office.nextReconcileAt) return;
            s.office.nextReconcileAt = s.time + (Office.OFFICE.reconcileMinutes * SIM_SECONDS_PER_GAME_MINUTE) / techs;
            // the pallet whose records are furthest out, standing still in the racks (one on the move or booked for a recount is left to the forklift)
            Pallet worst = null;
            double gap = 0;
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (p.taskId != null || !(p.loc is PalletInSlot ps) || ctx.L.slots[ps.slotId]?.kind != SlotKind.rack) continue;
                double d = Math.Abs(p.recordedUnits - p.units);
                if (d > gap)
                {
                    gap = d;
                    worst = p;
                }
            }
            if (worst == null) return;
            double diff = worst.recordedUnits - worst.units;
            worst.recordedUnits = worst.units;
            s.metrics.shrinkToday += diff;
            s.office.recordsFixedToday++;
            Helpers.Record(ctx, NotificationSeverity.info, $"Records fixed: {worst.id}",
                $"IT reconciled {Products.Product(worst.sku).name} from the system: {(diff > 0 ? "−" : "+")}{Js.S(Math.Abs(diff))} units, no recount needed.",
                new EntityRef(EntityKind.pallet, worst.id));
        }
    }
}
