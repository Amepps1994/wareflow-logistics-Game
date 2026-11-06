/**
 * ShipmentSystem — outbound order release (allocation + pick tasks), status
 * progression driven by what trucks and forklifts physically did, delivery,
 * revenue, penalties and the on-time record.
 */
import type { DelayCause, NotificationLink, Shipment, Truck } from '../../types/game';
import { ECONOMY, ON_TIME_WINDOW, REPUTATION, onTimeReputation } from '../config/balance';
import { XP_PER_PALLET } from '../config/levels';
import { createTask } from '../entities/factories';
import type { SimContext } from '../simulation/context';
import { adjustReputation, earn, notify, penalize, record, truckCenter } from '../simulation/helpers';
import { dockX, LANES } from '../layout/siteLayout';
import { taskPriority } from './taskSystem';
import { cancelTask } from './taskSystem';
import { freightWords, product } from '../../data/products';
import { gameMinutes, hourOf, plural } from '../../utils/format';
import { DELAY, DELAY_NOTICE_MIN } from '../config/delays';
import { TALLY_WEATHER, emptyTally } from '../config/achievements';
import { currentWeather } from './weatherSystem';
import { mainDelay } from './delaySystem';
import { recordContractOutcome } from './contractSystem';
import { officeEffects } from './officeEffects';

export function shipmentSystem(ctx: SimContext): void {
  const { s } = ctx;
  const slow = s.tick % 30 === 0;
  for (const sh of Object.values(s.shipments)) {
    if (sh.type === 'outbound') {
      if (!sh.released && sh.status === 'orderConfirmed') releaseOutbound(ctx, sh);
      if (slow && sh.released && sh.short > 0 && (sh.status === 'orderConfirmed' || sh.status === 'picked' || sh.status === 'loading')) {
        allocate(ctx, sh);
      }
      if ((sh.status === 'orderConfirmed' || sh.status === 'loading') && sh.short === 0 && sh.picked >= sh.totalPallets && sh.steps.picked === null) {
        sh.steps.picked = s.time;
        if (sh.status === 'orderConfirmed') sh.status = 'picked';
      }
      if (sh.status === 'inTransit') {
        if (slow) releaseLeftovers(ctx, sh);
        if (s.time >= sh.deliverAt) deliverOutbound(ctx, sh);
      }
    }
  }
  if (slow) prune(ctx);
}

// ---------------------------------------------------------------------------
// Outbound release & allocation
// ---------------------------------------------------------------------------

export function choosePlannedDock(ctx: SimContext, sh: Shipment): string {
  const { s } = ctx;
  // never a conveyor dock (its lane is the conveyor's) or one being fitted with one
  const docks = Object.values(s.docks).filter((d) => d.mode !== 'inbound' && !d.conveyor);
  const pool = docks.length ? docks : Object.values(s.docks).filter((d) => !d.conveyor);
  let best = pool[0]!;
  let bestScore = Infinity;
  for (const d of pool) {
    const planned = Object.values(s.shipments).filter(
      (o) => o.plannedDock === d.id && o.type === 'outbound' && (o.status === 'orderConfirmed' || o.status === 'picked'),
    ).length;
    const busy = d.truckId ? 0.6 : 0;
    const offline = d.status === 'offline' ? 5 : 0;
    const score = planned + busy + offline + d.number * 0.01;
    if (score < bestScore) {
      bestScore = score;
      best = d;
    }
  }
  void sh;
  return best.id;
}

/** Order processing: the order is checked, given its door and its stock allocated (the picks follow). */
export function releaseOutbound(ctx: SimContext, sh: Shipment): void {
  sh.released = true;
  sh.steps.processed ??= ctx.s.time;
  if (!sh.plannedDock) sh.plannedDock = choosePlannedDock(ctx, sh);
  allocate(ctx, sh);
}

/** Reserve stored pallets for the order and create pick tasks; count shortages. */
export function allocate(ctx: SimContext, sh: Shipment): void {
  const { s, L } = ctx;
  let short = 0;
  const truck = (sh.truckId ? s.trucks[sh.truckId] : null) ?? null;
  const planned = sh.plannedDock ? dockX(sh.plannedDock) : 0;
  for (const line of sh.lines) {
    const have = sh.palletIds.filter((id) => s.pallets[id]?.sku === line.sku).length;
    let need = line.pallets - have;
    if (need <= 0) continue;
    const candidates = Object.values(s.pallets).filter(
      (p) =>
        p.sku === line.sku &&
        !p.shipmentId &&
        !p.taskId &&
        p.loc.kind === 'slot' &&
        L.slots[p.loc.slotId]?.kind === 'rack',
    );
    // planned (operations software, or logistics coordinators): the stock nearest the order's door, low levels first
    if (ctx.mods.planned) {
      candidates.sort((a, b) => {
        const da = a.loc.kind === 'slot' ? Math.abs(L.slots[a.loc.slotId]!.x - planned) + L.slots[a.loc.slotId]!.level * 4 : 0;
        const db = b.loc.kind === 'slot' ? Math.abs(L.slots[b.loc.slotId]!.x - planned) + L.slots[b.loc.slotId]!.level * 4 : 0;
        return da - db;
      });
    } else candidates.sort((a, b) => a.receivedAt - b.receivedAt);
    for (const p of candidates) {
      if (need <= 0) break;
      if (p.loc.kind !== 'slot') continue;
      p.shipmentId = sh.id;
      sh.palletIds.push(p.id);
      createTask(s, 'pick', { kind: 'slot', slotId: p.loc.slotId }, { kind: 'outbound', shipmentId: sh.id }, {
        palletId: p.id,
        shipmentId: sh.id,
        truckId: sh.truckId,
        priority: taskPriority(s, 'pick', truck, sh),
      });
      need--;
    }
    short += Math.max(0, need);
  }
  const wasShort = sh.short;
  sh.short = short;
  // replenishment: every pallet of the order found in stock (at once, or once deliveries have brought it in)
  if (short === 0) sh.steps.replenished ??= s.time;
  if (short > 0 && wasShort === 0) {
    const missing = sh.lines
      .map((l) => ({ l, have: sh.palletIds.filter((id) => s.pallets[id]?.sku === l.sku).length }))
      .filter((x) => x.have < x.l.pallets)
      .map((x) => `${x.l.pallets - x.have} × ${product(x.l.sku).name}`)
      .join(', ');
    notify(ctx, 'warning', `${sh.id} is short of stock`, `Missing ${missing}. Reorder or wait for inbound deliveries.`, { kind: 'shipment', id: sh.id });
  } else if (short === 0 && wasShort > 0) {
    record(ctx, 'success', `${sh.id} fully allocated`, 'Stock arrived; picking can finish.', { kind: 'shipment', id: sh.id });
  }
}

/** After a part-loaded departure, return any allocated pallets left behind to stock. */
function releaseLeftovers(ctx: SimContext, sh: Shipment): void {
  const { s } = ctx;
  for (const pid of sh.palletIds) {
    const p = s.pallets[pid];
    if (!p || p.loc.kind === 'truck') continue;
    if (p.shipmentId === sh.id) {
      p.shipmentId = null;
      if (p.taskId) {
        const task = s.tasks[p.taskId];
        if (task && task.status === 'pending') cancelTask(s, task);
      }
    }
  }
  for (const task of Object.values(s.tasks)) {
    if (task.shipmentId === sh.id && task.status === 'pending') cancelTask(s, task);
  }
}

// ---------------------------------------------------------------------------
// Completion
// ---------------------------------------------------------------------------

/** The XP a finished shipment earns: per pallet delivered, a quarter as much when late, half again for a rush order. */
export function shipmentXp(sh: Shipment, onTime: boolean, fraction: number): number {
  return Math.round(sh.totalPallets * fraction * (onTime ? XP_PER_PALLET.onTime : XP_PER_PALLET.late) * (sh.priority === 'rush' ? XP_PER_PALLET.rushMult : 1));
}

/** What follows the +$ that floats up from a finished shipment: the XP it earned. */
const xpNote = (xp: number): string => (xp > 0 ? ` · +${xp.toLocaleString('en-US')} XP` : '');

/**
 * Book a finished shipment. The on-time record and the client's service level count it
 * only when it was on time AND in full; reputation and XP follow the time, with the
 * partial penalty for whatever was missing.
 */
function recordOutcome(ctx: SimContext, sh: Shipment, onTime: boolean, fraction: number): void {
  const { s } = ctx;
  const m = s.metrics;
  const inFull = fraction >= 0.999;
  m.onTimeWindow.push(onTime && inFull);
  if (m.onTimeWindow.length > ON_TIME_WINDOW) m.onTimeWindow.shift();
  m.completedToday++;
  // a perfect order: on time, in full and undamaged
  if (onTime && inFull && sh.damagedShipped === 0) m.perfectToday = (m.perfectToday ?? 0) + 1;
  if (!onTime) {
    m.lateToday++;
    const cause = mainDelay(sh);
    if (cause) {
      const by = (m.lateByCause ??= {});
      by[cause] = (by[cause] ?? 0) + 1;
    }
  }
  // the achievements' tally: shipments on time by night and in the weather (config/achievements.ts)
  if (onTime) {
    const tally = (s.progress.tally ??= emptyTally());
    const h = hourOf(s.time);
    if (h >= 22 || h < 6) tally.night++;
    const kind = TALLY_WEATHER[currentWeather(s).kind];
    if (kind) tally[kind]++;
  }
  // gains shrink towards the top, so reputation tracks the service instead of filling up
  adjustReputation(s, onTime ? onTimeReputation(s.reputation) : REPUTATION.late, onTime ? 'onTime' : 'late');
  if (!inFull) adjustReputation(s, REPUTATION.partial * (1 - fraction), 'short');
  const xp = shipmentXp(sh, onTime, fraction);
  s.progress.xp += xp;
  m.xpToday = (m.xpToday ?? 0) + xp;
  s.progress.shipmentsCompleted++;
  recordContractOutcome(ctx, sh, onTime && inFull);
}

/** The delay that cost a late shipment the most time, when it is worth naming in a notice (DELAY_NOTICE_MIN); null otherwise. */
function namedDelay(sh: Shipment): DelayCause | null {
  const cause = mainDelay(sh);
  if (!cause) return null;
  return Math.round(gameMinutes(sh.delays[cause] ?? 0)) >= DELAY_NOTICE_MIN ? cause : null;
}

/** ", lost 31 min waiting for a free dock" for a late notice, or '' when no delay stands out. */
export function lateReason(sh: Shipment): string {
  const cause = namedDelay(sh);
  if (!cause) return '';
  return `, lost ${Math.round(gameMinutes(sh.delays[cause] ?? 0))} min ${DELAY[cause].doing}`;
}

/** The tab that deals with the delay a late notice names: Upgrades when an upgrade addresses it, Staff when crewing does; none otherwise. */
export function lateLink(sh: Shipment): NotificationLink | undefined {
  const cause = namedDelay(sh);
  if (!cause) return undefined;
  const def = DELAY[cause];
  return def.upgrade ? 'upgrades' : def.staff ? 'staff' : undefined;
}

/** Inbound shipments are delivered when the last pallet is off the truck. */
export function deliverInbound(ctx: SimContext, sh: Shipment, t: Truck): void {
  const { s } = ctx;
  if (sh.status === 'delivered') return;
  sh.status = 'delivered';
  sh.steps.delivered = s.time;
  const fraction = sh.totalPallets ? sh.picked / sh.totalPallets : 1;
  const onTime = s.time <= sh.deadline;
  sh.late = !onTime;
  const c = truckCenter(t);
  let revenue = sh.revenue * fraction;
  if (onTime) revenue *= 1 + ECONOMY.onTimeBonusShare;
  sh.revenueEarned = Math.round(revenue);
  earn(ctx, sh.revenueEarned, `Received ${sh.id}`, c, xpNote(shipmentXp(sh, onTime, fraction)));
  if (!onTime) {
    sh.penaltyCharged = Math.round(sh.penalty * fraction);
    penalize(ctx, sh.penaltyCharged, `Late unloading ${sh.id}`);
  }
  recordOutcome(ctx, sh, onTime, fraction);
  const lateBy = Math.round(gameMinutes(s.time - sh.deadline));
  const title = `${sh.id} delivered`;
  const ref = { kind: 'shipment' as const, id: sh.id };
  // what came off: the whole order in its own words (cages of parcels, pallets of goods), or the pallets of a part load
  const what = fraction >= 0.999 ? freightWords(sh.lines) : plural(sh.picked, 'pallet');
  // on time and in full is routine: in the bell, already read, while the +$ floats up over the truck
  if (onTime && fraction >= 0.999) {
    record(ctx, 'success', title, `${t.id} unloaded ${what} from ${sh.origin}. +$${sh.revenueEarned.toLocaleString('en-US')}`, ref);
    return;
  }
  notify(
    ctx,
    onTime ? 'success' : 'warning',
    title,
    onTime
      ? `${t.id} unloaded ${what} from ${sh.origin}. +$${sh.revenueEarned.toLocaleString('en-US')}`
      : `Unloaded ${lateBy} min late${lateReason(sh)}. Penalty $${sh.penaltyCharged.toLocaleString('en-US')}.`,
    ref,
    true,
    onTime ? undefined : lateLink(sh),
  );
}

export function deliverOutbound(ctx: SimContext, sh: Shipment): void {
  const { s } = ctx;
  if (sh.status === 'delivered') return;
  sh.status = 'delivered';
  sh.steps.delivered = s.time;
  if (sh.collection) {
    deliverCollection(ctx, sh);
    return;
  }
  const fraction = sh.totalPallets ? sh.loaded / sh.totalPallets : 1;
  const onTime = s.time <= sh.deadline;
  sh.late = !onTime;
  let revenue = sh.revenue * fraction;
  if (onTime) revenue *= 1 + ECONOMY.onTimeBonusShare;
  // the shipping documents and tracking the logistics coordinators sent with it: the customer pays a little more
  const tracking = sh.tracking ? officeEffects(s).tracking : 0;
  if (tracking > 0 && s.office) s.office.trackingToday = (s.office.trackingToday ?? 0) + revenue * tracking;
  revenue *= 1 + tracking;
  sh.revenueEarned = Math.round(revenue);
  const at = { x: LANES.spine.south, z: LANES.road.z };
  earn(ctx, sh.revenueEarned, `Delivered ${sh.id}`, at, xpNote(shipmentXp(sh, onTime, fraction)));
  let penalty = 0;
  if (!onTime) penalty += sh.penalty * fraction;
  penalty += damageClaims(ctx, sh);
  if (penalty > 0) {
    sh.penaltyCharged = Math.round(penalty);
    penalize(ctx, sh.penaltyCharged, onTime ? `Damage claim ${sh.id}` : `Late delivery ${sh.id}`);
  }
  recordOutcome(ctx, sh, onTime, fraction);
  const lateBy = Math.round(gameMinutes(s.time - sh.deadline));
  const short = fraction < 0.999;
  const title = `${sh.id} delivered to ${sh.destination}`;
  const ref = { kind: 'shipment' as const, id: sh.id };
  // on time, in full and with no claims is routine (see deliverInbound)
  if (onTime && !short && sh.penaltyCharged === 0) {
    record(ctx, 'success', title, `${sh.loaded}/${sh.totalPallets} pallets on time. +$${sh.revenueEarned.toLocaleString('en-US')}`, ref);
    return;
  }
  notify(
    ctx,
    onTime && !short ? 'success' : 'warning',
    title,
    onTime
      ? `${sh.loaded}/${sh.totalPallets} pallets on time${short ? ', short of the order' : ''}. +$${sh.revenueEarned.toLocaleString('en-US')}${claimsNote(sh)}`
      : `${lateBy} min late${lateReason(sh)}. Penalty $${sh.penaltyCharged.toLocaleString('en-US')}.`,
    ref,
    true,
    onTime ? undefined : lateLink(sh),
  );
}

/**
 * A client who has gone took its leftover stock: it pays the handling fee for what went (no on-time bonus, and no
 * deadline to miss), plus claims for damaged pallets like any order. It is no shipment of the site's: the on-time
 * record, the client's service level, XP and the day's shipment counts leave it out.
 */
function deliverCollection(ctx: SimContext, sh: Shipment): void {
  sh.late = false;
  sh.revenueEarned = Math.round(sh.revenue * (sh.totalPallets ? sh.loaded / sh.totalPallets : 1));
  earn(ctx, sh.revenueEarned, `Collected ${sh.id}`, { x: LANES.spine.south, z: LANES.road.z });
  sh.penaltyCharged = damageClaims(ctx, sh);
  penalize(ctx, sh.penaltyCharged, `Damage claim ${sh.id}`);
  const names = sh.lines.map((l) => product(l.sku).name).join(' and ');
  const body = `${sh.customer} took ${plural(sh.loaded, 'pallet')} of ${names}. Handling fee +$${sh.revenueEarned.toLocaleString('en-US')}${claimsNote(sh)}`;
  // routine unless damaged pallets brought claims
  if (sh.penaltyCharged > 0) notify(ctx, 'info', `${sh.id} collected`, body, { kind: 'shipment', id: sh.id }, false);
  else record(ctx, 'info', `${sh.id} collected`, body, { kind: 'shipment', id: sh.id });
}

/** What a delivery's notice adds for the damaged pallets it took: the claims they brought. */
function claimsNote(sh: Shipment): string {
  return sh.penaltyCharged > 0 ? `, damage claims −$${sh.penaltyCharged.toLocaleString('en-US')} (${plural(sh.damagedShipped, 'damaged pallet')})` : '';
}

/** Damaged pallets shipped "as is" come back as claims, and cost reputation: what the claims come to. */
function damageClaims(ctx: SimContext, sh: Shipment): number {
  if (sh.damagedShipped > 0) adjustReputation(ctx.s, -2 * sh.damagedShipped, 'damaged');
  return sh.damagedShipped * 220;
}

function prune(ctx: SimContext): void {
  const { s } = ctx;
  const done = Object.values(s.shipments)
    .filter((sh) => (sh.status === 'delivered' || sh.status === 'cancelled') && !(sh.truckId && s.trucks[sh.truckId]))
    .sort((a, b) => (b.steps.delivered ?? 0) - (a.steps.delivered ?? 0));
  for (const sh of done.slice(24)) delete s.shipments[sh.id];
}
