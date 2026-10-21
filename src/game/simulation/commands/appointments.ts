/** The Dock schedule: move a booked arrival, undo a move, or apply the spread the schedule proposed. */
import { freeLeft, moveArrival, undoArrival } from '../../systems/appointments';
import type { PlannedMove } from '../../systems/doorTimeline';
import { fail, ok, type CommandEnv, type CommandResult } from './result';

export function appointmentCommands({ ctx }: CommandEnv) {
  /** Move one booked arrival by a quarter-hour step (negative: earlier). */
  function rebookArrival(truckId: string, minutes: number): CommandResult {
    const c = ctx();
    const r = moveArrival(c, truckId, minutes);
    if (r.ok) c.fx.push({ type: 'sound', id: 'click' });
    return r.ok ? ok(r.message) : fail(r.message);
  }

  /** Put a moved booking back in its first slot. */
  function undoRebooking(truckId: string): CommandResult {
    const r = undoArrival(ctx(), truckId);
    return r.ok ? ok(r.message) : fail(r.message);
  }

  /**
   * Apply a spread the Dock schedule showed (systems/doorTimeline planSpread), move by move in its order: each is
   * checked again as it is made, so one the game has overtaken meanwhile (the truck set off, the slot filled, the free
   * changes ran out and `paid` was not given) is skipped and named.
   */
  function applyArrivalPlan(moves: PlannedMove[], paid = false): CommandResult {
    const c = ctx();
    if (!Array.isArray(moves) || !moves.length) return fail('Nothing to move: the arrivals are already as spread as the schedule can make them.');
    let made = 0;
    let fees = 0;
    const skipped: string[] = [];
    for (const m of moves) {
      if (!m || typeof m.truckId !== 'string' || typeof m.minutes !== 'number') continue;
      if (!paid && freeLeft(c.s) === 0) {
        skipped.push(`${m.truckId}: no free changes left today`);
        continue;
      }
      const r = moveArrival(c, m.truckId, m.minutes);
      if (r.ok) {
        made++;
        fees += r.fee;
      } else skipped.push(`${m.truckId}: ${r.message}`);
    }
    if (made) c.fx.push({ type: 'sound', id: 'click' });
    const cost = fees ? ` Carrier fees $${fees}.` : '';
    const skip = skipped.length ? ` Not moved: ${skipped.join('; ')}` : '';
    return made ? ok(`Moved ${made} arrival${made === 1 ? '' : 's'}.${cost}${skip}`) : fail(`No arrival moved.${skip}`);
  }

  return { rebookArrival, undoRebooking, applyArrivalPlan };
}
