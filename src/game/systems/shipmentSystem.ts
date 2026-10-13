/**
 * ShipmentSystem — outbound order release (allocation + pick tasks), status
 * progression driven by what trucks and forklifts physically did, delivery,
 * revenue, penalties and the on-time record.
 */
import type { DelayCause, NotificationLink, Shipment, Truck } from '../../types/game';
import { ECONOMY, ON_TIME_WINDOW, REPUTATION } from '../config/balance';
import { XP_PER_PALLET } from '../config/levels';
import { createTask } from '../entities/factories';
import type { SimContext } from '../simulation/context';
import { adjustReputation, earn, notify, penalize, truckCenter } from '../simulation/helpers';
import { dockX, LANES } from '../layout/siteLayout';
import { taskPriority } from './taskSystem';
import { cancelTask } from './taskSystem';
import { product } from '../../data/products';
import { gameMinutes } from '../../utils/format';
import { DELAY, DELAY_NOTICE_MIN } from '../config/delays';
import { mainDelay } from './delaySystem';
import { recordContractOutcome } from './contractSystem';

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
  const docks = Object.values(s.docks).filter((d) => d.mode !== 'inbound');
  const pool = docks.length ? docks : Object.values(s.docks);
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

export function releaseOutbound(ctx: SimContext, sh: Shipment): void {
  sh.released = true;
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
    if (ctx.mods.smart) {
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
  if (short > 0 && wasShort === 0) {
    const missing = sh.lines
      .map((l) => ({ l, have: sh.palletIds.filter((id) => s.pallets[id]?.sku === l.sku).length }))
      .filter((x) => x.have < x.l.pallets)
      .map((x) => `${x.l.pallets - x.have} × ${product(x.l.sku).name}`)
      .join(', ');
    notify(ctx, 'warning', `${sh.id} is short of stock`, `Missing ${missing}. Reorder or wait for inbound deliveries.`, { kind: 'shipment', id: sh.id });
  } else if (short === 0 && wasShort > 0) {
    notify(ctx, 'success', `${sh.id} fully allocated`, 'Stock arrived; picking can finish.', { kind: 'shipment', id: sh.id }, false);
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
  if (!onTime) {
    m.lateToday++;
    const cause = mainDelay(sh);
    if (cause) {
      const by = (m.lateByCause ??= {});
      by[cause] = (by[cause] ?? 0) + 1;
    }
  }
  adjustReputation(s, onTime ? REPUTATION.onTime : REPUTATION.late);
  if (!inFull) adjustReputation(s, REPUTATION.partial * (1 - fraction));
  s.progress.xp += Math.round(sh.totalPallets * fraction * (onTime ? XP_PER_PALLET.onTime : XP_PER_PALLET.late) * (sh.priority === 'rush' ? XP_PER_PALLET.rushMult : 1));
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
  earn(ctx, sh.revenueEarned, `Received ${sh.id}`, c);
  if (!onTime) {
    sh.penaltyCharged = Math.round(sh.penalty * fraction);
    penalize(ctx, sh.penaltyCharged, `Late unloading ${sh.id}`);
  }
  recordOutcome(ctx, sh, onTime, fraction);
  const lateBy = Math.round(gameMinutes(s.time - sh.deadline));
  notify(
    ctx,
    onTime ? 'success' : 'warning',
    `${sh.id} delivered`,
    onTime
      ? `${t.id} unloaded ${sh.picked} pallets from ${sh.origin}. +$${sh.revenueEarned.toLocaleString('en-US')}`
      : `Unloaded ${lateBy} min late${lateReason(sh)}. Penalty $${sh.penaltyCharged.toLocaleString('en-US')}.`,
    { kind: 'shipment', id: sh.id },
    true,
    onTime ? undefined : lateLink(sh),
  );
}

export function deliverOutbound(ctx: SimContext, sh: Shipment): void {
  const { s } = ctx;
  if (sh.status === 'delivered') return;
  sh.status = 'delivered';
  sh.steps.delivered = s.time;
  const fraction = sh.totalPallets ? sh.loaded / sh.totalPallets : 1;
  const onTime = s.time <= sh.deadline;
  sh.late = !onTime;
  let revenue = sh.revenue * fraction;
  if (onTime) revenue *= 1 + ECONOMY.onTimeBonusShare;
  sh.revenueEarned = Math.round(revenue);
  const at = { x: LANES.spine.south, z: LANES.road.z };
  earn(ctx, sh.revenueEarned, `Delivered ${sh.id}`, at);
  let penalty = 0;
  if (!onTime) penalty += sh.penalty * fraction;
  // damaged pallets shipped "as is" come back as claims
  penalty += sh.damagedShipped * 220;
  if (sh.damagedShipped > 0) adjustReputation(s, -2 * sh.damagedShipped);
  if (penalty > 0) {
    sh.penaltyCharged = Math.round(penalty);
    penalize(ctx, sh.penaltyCharged, onTime ? `Damage claim ${sh.id}` : `Late delivery ${sh.id}`);
  }
  recordOutcome(ctx, sh, onTime, fraction);
  const lateBy = Math.round(gameMinutes(s.time - sh.deadline));
  const short = fraction < 0.999;
  notify(
    ctx,
    onTime && !short ? 'success' : 'warning',
    `${sh.id} delivered to ${sh.destination}`,
    onTime
      ? `${sh.loaded}/${sh.totalPallets} pallets on time${short ? ', short of the order' : ''}. +$${sh.revenueEarned.toLocaleString('en-US')}`
      : `${lateBy} min late${lateReason(sh)}. Penalty $${sh.penaltyCharged.toLocaleString('en-US')}.`,
    { kind: 'shipment', id: sh.id },
    true,
    onTime ? undefined : lateLink(sh),
  );
}

function prune(ctx: SimContext): void {
  const { s } = ctx;
  const done = Object.values(s.shipments)
    .filter((sh) => (sh.status === 'delivered' || sh.status === 'cancelled') && !(sh.truckId && s.trucks[sh.truckId]))
    .sort((a, b) => (b.steps.delivered ?? 0) - (a.steps.delivered ?? 0));
  for (const sh of done.slice(24)) delete s.shipments[sh.id];
}
