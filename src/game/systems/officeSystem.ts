/**
 * OfficeSystem — the part of the office's work that happens on the clock: the
 * IT technicians reconcile the stock records, one pallet whose records and
 * contents disagree every few minutes per technician, from the system and
 * without a forklift. The rest of the office's effects are multipliers the
 * other systems read (officeEffects): penalties disputed as they are charged,
 * running costs cut as they accrue, mismatches rarer, scanners quicker, offers
 * sooner, the autopilot and the floor's learning faster. Runs after the staff
 * system; the day's figures are reset with the other daily counters
 * (economySystem).
 */
import { OFFICE } from '../config/office';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { product } from '../../data/products';
import type { SimContext } from '../simulation/context';
import { record } from '../simulation/helpers';
import { officeEffects } from './officeEffects';

export function officeSystem(ctx: SimContext): void {
  const { s } = ctx;
  if (!s.office || s.tick % 30 !== 19) return;
  const techs = officeEffects(s).staffed.it;
  if (!techs) return;
  if (s.time < s.office.nextReconcileAt) return;
  s.office.nextReconcileAt = s.time + (OFFICE.reconcileMinutes * SIM_SECONDS_PER_GAME_MINUTE) / techs;
  // the pallet whose records are furthest out, standing still in the racks (one on the move or booked for a recount is left to the forklift)
  let worst = null as (typeof s.pallets)[string] | null;
  let gap = 0;
  for (const p of Object.values(s.pallets)) {
    if (p.taskId || p.loc.kind !== 'slot' || ctx.L.slots[p.loc.slotId]?.kind !== 'rack') continue;
    const d = Math.abs(p.recordedUnits - p.units);
    if (d > gap) {
      gap = d;
      worst = p;
    }
  }
  if (!worst) return;
  const diff = worst.recordedUnits - worst.units;
  worst.recordedUnits = worst.units;
  s.metrics.shrinkToday += diff;
  s.office.recordsFixedToday++;
  record(ctx, 'info', `Records fixed: ${worst.id}`, `IT reconciled ${product(worst.sku).name} from the system: ${diff > 0 ? '−' : '+'}${Math.abs(diff)} units, no recount needed.`, { kind: 'pallet', id: worst.id });
}
