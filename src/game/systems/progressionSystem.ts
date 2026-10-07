/**
 * ProgressionSystem — network level-ups (more traffic, products, bigger
 * trucks, tighter deadlines) and the first-session tutorial checks.
 */
import { LEVELS, levelDef } from '../config/levels';
import { PRODUCTS } from '../../data/products';
import type { GameState } from '../../types/game';
import type { SimContext } from '../simulation/context';
import { notify } from '../simulation/helpers';
import { effectiveFixtures } from '../config/sites';

export function activeSkusFor(s: GameState): string[] {
  const cold = effectiveFixtures(s.siteId, s.upgrades).coldRoom;
  return PRODUCTS.filter((p) => p.unlockLevel <= s.progress.level && (p.storage !== 'cold' || cold)).map((p) => p.sku);
}

/**
 * Refresh the active product list. Newly contracted products start with no
 * stock, which is expected rather than an emergency, so they are marked as
 * already alerted (the level-up notice explains them) until they recover.
 */
export function refreshActiveSkus(s: GameState): void {
  const want = activeSkusFor(s);
  for (const sku of want) if (!s.activeSkus.includes(sku) && !s.lowStockAlerted.includes(sku)) s.lowStockAlerted.push(sku);
  s.activeSkus = want;
}

export function progressionSystem(ctx: SimContext): void {
  const { s } = ctx;
  if (s.tick % 30 !== 11) return;
  const next = LEVELS.find((l) => l.level === s.progress.level + 1);
  if (next && s.progress.xp >= next.xp) {
    s.progress.level = next.level;
    refreshActiveSkus(s);
    notify(ctx, 'success', `Network level ${next.level}: ${next.name}`, next.unlockText);
    ctx.fx.push({ type: 'sound', id: 'success' });
  }
  if (activeSkusFor(s).length !== s.activeSkus.length) refreshActiveSkus(s);
  tutorialSystem(ctx);
}

export const TUTORIAL_TRUCK = 'TRK-2481';
export const TUTORIAL_OUTBOUND_TRUCK = 'TRK-2489';

/**
 * Steps: 0 welcome, 1 click the arriving truck, 2 assign a dock, 3 watch the
 * unload, 4 complete an outbound delivery, 5 done. Step 1 advances from the UI
 * (selection); the rest advance from simulation state here.
 */
export function tutorialSystem(ctx: SimContext): void {
  const { s } = ctx;
  const tut = s.tutorial;
  if (!tut.active) return;
  const truck = s.trucks[TUTORIAL_TRUCK];
  if (tut.step === 2 && truck && truck.assignedDock) {
    tut.step = 3;
    truck.tutorial = false;
  }
  if (tut.step === 3) {
    const sh = Object.values(s.shipments).find((x) => x.truckId === TUTORIAL_TRUCK || x.id === truck?.shipmentId);
    if (!truck || sh?.status === 'delivered') {
      tut.step = 4;
      notify(ctx, 'success', 'Shipment received', 'Every pallet was put away and the stock count went up as each one landed.', null, false);
    }
  }
  if (tut.step === 4) {
    const out = s.trucks[TUTORIAL_OUTBOUND_TRUCK];
    const sh = out ? s.shipments[out.shipmentId] : Object.values(s.shipments).find((x) => x.truckId === TUTORIAL_OUTBOUND_TRUCK);
    const done = !out || !sh || sh.status === 'inTransit' || sh.status === 'delivered';
    if (done) {
      tut.step = 5;
      tut.active = false;
      tut.done = true;
      s.settings.autopilot = true;
      notify(ctx, 'success', 'Tutorial complete', `Your outbound delivery is on its way. The yard autopilot is now on; ${levelDef(s.progress.level).name} is yours to run.`);
    }
  }
}
