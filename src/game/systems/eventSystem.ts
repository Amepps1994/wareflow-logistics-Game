/**
 * EventSystem — occasional operational incidents that ask the player for a
 * decision. Only one decision is open at a time; each has a default that is
 * applied if the player lets the timer run out.
 */
import type { EventKind, EventOption, Forklift, GameEvent, GameState, Pallet, Truck } from '../../types/game';
import { DOCK_REPAIR, EVENTS, ECONOMY, EXIT_ALLOWANCE, FORKLIFT, FORKLIFT_REPAIR, REPUTATION } from '../config/balance';
import { STANDARD } from '../config/contracts';
import { createTask, nextEventId } from '../entities/factories';
import { product } from '../../data/products';
import type { SimContext } from '../simulation/context';
import { adjustReputation, computeInventory, dockRepairing, notify, spend } from '../simulation/helpers';
import { chance, pick, rand, randInt, weightedPick } from '../simulation/rng';
import { fmtDuration, gameMinutes, simSecondsFromGameMinutes, clockString } from '../../utils/format';
import { bookingForSku, scheduleOutbound } from './scheduleSystem';
import { clearSpot, dropLocks, holdingPosition, leaveCharger } from './taskSystem';
import { INTERIOR, dockName, type SiteLayout } from '../layout/siteLayout';
import { mouths } from '../pathfinding/navGraph';
import { officeEffects } from './officeEffects';
import { faultCaught } from './maintenance';

const opt = (id: string, label: string, tone: EventOption['tone'], hint: string, cost?: number): EventOption => ({ id, label, tone, hint, ...(cost ? { cost } : {}) });

/** Game minutes from a rush order's arrival until its truck must be out of the gate (the booking's allowance; the card gives its leave-by, EXIT_ALLOWANCE sooner). */
const RUSH_MINUTES = Math.round(50 * STANDARD.rushWindow);

/** The shipment's booked arrival follows its truck's, so tracking and the truck panel agree. */
function syncEta(s: GameState, t: Truck): void {
  const sh = s.shipments[t.shipmentId];
  if (sh) sh.eta = t.eta;
}

export function eventSystem(ctx: SimContext): void {
  const { s } = ctx;
  for (const ev of s.events) {
    if (ev.resolved) continue;
    if (s.time >= ev.expiresAt) resolveEvent(ctx, ev.id, ev.defaultOption, true);
    // a decision held while the site was in the background can outlast what it was about: nothing is left to decide
    else if (overtaken(s, ev)) resolveEvent(ctx, ev.id, ev.defaultOption);
  }
  // keep recently resolved events briefly so the UI can animate them out
  s.events = s.events.filter((e) => !e.resolved || s.time - e.expiresAt < 20);
  if (s.tutorial.active) return;
  const open = s.events.some((e) => !e.resolved);
  if (open || s.time < s.scheduler.nextEventAt) return;
  const ev = createRandomEvent(ctx);
  // a breakdown a service caught takes its turn like a decision (the next comes no sooner than after one)
  s.scheduler.nextEventAt = s.time + (ev || caught ? rand(s, EVENTS.minGap, EVENTS.maxGap) : 20);
}

/**
 * The event's subject has passed on its own (the dock is back, the forklift repaired, the truck in), or so nearly that
 * a repair would not bring it back any sooner, so the card only offers money for nothing.
 */
function overtaken(s: GameState, ev: GameEvent): boolean {
  const d = ev.data;
  switch (ev.kind) {
    case 'dockFault': {
      const dock = d.dockId ? s.docks[d.dockId] : undefined;
      return !dock || dock.status !== 'offline' || dockRepairing(s, dock);
    }
    case 'forkliftBreakdown': {
      const f = d.forkliftId ? s.forklifts[d.forkliftId] : undefined;
      return !f || f.brokenUntil - s.time <= FORKLIFT_REPAIR.seconds;
    }
    case 'trafficDelay':
    case 'earlyArrival': {
      const t = d.truckId ? s.trucks[d.truckId] : undefined;
      return !t || t.spawned;
    }
    case 'damagedPallet':
      return !(d.palletId && s.pallets[d.palletId]);
    default:
      return false;
  }
}

const WEIGHTS: Record<EventKind, number> = {
  rushOrder: 1.3,
  forkliftBreakdown: 1,
  trafficDelay: 1,
  dockFault: 0.8,
  inventoryMismatch: 0.9,
  earlyArrival: 0.9,
  peakSurge: 0.6,
  damagedPallet: 0.8,
};

/** A breakdown caught by a forklift's service this time round: no decision is raised in its place. */
let caught = false;

function createRandomEvent(ctx: SimContext): GameEvent | null {
  const { s } = ctx;
  caught = false;
  const kinds = (Object.keys(WEIGHTS) as EventKind[]).filter((k) => !s.scheduler.lastEventKinds.slice(-2).includes(k));
  // IT keeps the warehouse system honest, so stock goes missing (or uncounted) less often
  const mismatch = officeEffects(s).mismatch;
  for (let attempt = 0; attempt < 4; attempt++) {
    // grouped storage keeps each product together, so stock goes missing (or uncounted) less often
    const kind = weightedPick(s, kinds, (k) => WEIGHTS[k] * (k === 'inventoryMismatch' ? mismatch * (s.slotting?.strategy === 'grouped' ? 0.4 : 1) : 1));
    const ev = buildEvent(ctx, kind);
    if (caught) return null;
    if (ev) {
      s.events.push(ev);
      s.scheduler.lastEventKinds.push(kind);
      if (s.scheduler.lastEventKinds.length > 4) s.scheduler.lastEventKinds.shift();
      ctx.fx.push({ type: 'sound', id: ev.severity === 'info' ? 'chime' : 'warning' });
      return ev;
    }
  }
  return null;
}

/** Raise a specific event now (debug tools and tests). Null when its preconditions are not met. */
export function triggerEvent(ctx: SimContext, kind: EventKind): GameEvent | null {
  const ev = buildEvent(ctx, kind);
  if (!ev) return null;
  ctx.s.events.push(ev);
  ctx.fx.push({ type: 'sound', id: ev.severity === 'info' ? 'chime' : 'warning' });
  return ev;
}

function base(s: GameState, kind: EventKind, title: string, message: string, severity: GameEvent['severity'], options: EventOption[], def: string): GameEvent {
  return {
    id: nextEventId(s),
    kind,
    title,
    message,
    severity,
    createdAt: s.time,
    expiresAt: s.time + EVENTS.decisionTimeout,
    options,
    defaultOption: def,
    resolved: false,
    chosen: null,
    entity: null,
    data: {},
  };
}

function buildEvent(ctx: SimContext, kind: EventKind): GameEvent | null {
  const { s, L } = ctx;
  switch (kind) {
    case 'rushOrder': {
      const inv = computeInventory(s, L);
      const skus = s.activeSkus.filter((k) => (inv[k]?.pallets ?? 0) - (inv[k]?.reserved ?? 0) >= 2);
      if (!skus.length) return null;
      const sku = pick(s, skus);
      const pallets = Math.min(randInt(s, 2, 4), (inv[sku]!.pallets - inv[sku]!.reserved));
      const minutes = RUSH_MINUTES;
      // the allowance runs to the exit gate; its truck must pull out of the dock the drive out of the yard sooner
      const leaveWithin = minutes - gameMinutes(EXIT_ALLOWANCE);
      const client = bookingForSku(s, sku).client;
      const ev = base(
        s,
        kind,
        'Rush order',
        `${client ? `${client} asks for a priority shipment` : 'Priority shipment requested'}: ${pallets} pallets of ${product(sku).name}. The truck arrives in about 8 min and must leave within ${leaveWithin} min of arriving, for a ${Math.round((ECONOMY.rushMult - 1) * 100)}% premium.`,
        'info',
        [opt('accept', 'Accept', 'primary', 'Premium revenue, tight deadline'), opt('decline', 'Decline', 'neutral', 'Small reputation loss')],
        'decline',
      );
      ev.data = { sku, units: pallets, minutes };
      return ev;
    }
    case 'forkliftBreakdown': {
      const fl = Object.values(s.forklifts).filter((f) => f.brokenUntil <= s.time && !f.carried && f.status !== 'charging');
      if (fl.length < 2) return null;
      const f = pick(s, fl);
      // a fault on a forklift serviced lately may be caught before it fails (systems/maintenance: its own random stream)
      if (faultCaught(ctx, f)) {
        caught = true;
        return null;
      }
      const seconds = 90;
      const { orderOver } = breakDown(ctx, f, seconds);
      const ev = base(
        s,
        kind,
        'Forklift breakdown',
        `${f.id} has a hydraulic fault and is unavailable for ${fmtDuration(seconds / 6)}. A mobile technician can fix it now.${orderOver ? ' Its drive order is cancelled: once repaired it goes back to automatic work.' : ''}`,
        'warning',
        [opt('repair', `Repair now · $${FORKLIFT_REPAIR.cost}`, 'primary', `Back in service in about ${fmtDuration(gameMinutes(FORKLIFT_REPAIR.seconds))}`, FORKLIFT_REPAIR.cost), opt('wait', 'Wait it out', 'neutral', 'Free, but one forklift down')],
        'wait',
      );
      ev.entity = { kind: 'forklift', id: f.id };
      ev.data = { forkliftId: f.id };
      return ev;
    }
    case 'trafficDelay': {
      const trucks = Object.values(s.trucks).filter((t) => (t.status === 'scheduled' || t.status === 'delayed') && t.spawnAt - s.time > 8 && t.delayMinutes === 0);
      if (!trucks.length) return null;
      const t = pick(s, trucks);
      const minutes = randInt(s, 18, 32);
      const delay = simSecondsFromGameMinutes(minutes);
      t.delayMinutes = minutes;
      t.spawnAt += delay;
      t.eta += delay;
      syncEta(s, t);
      t.status = 'delayed';
      const ev = base(
        s,
        kind,
        'Traffic delay',
        `${t.id} (${t.direction}) is stuck in traffic. New arrival ${clockString(t.eta)}, ${minutes} min late.`,
        'warning',
        [opt('expedite', 'Reroute · $400', 'primary', 'Driver takes the toll road: delay halved', 400), opt('accept', 'Accept delay', 'neutral', 'Free; deadlines may slip')],
        'accept',
      );
      ev.entity = { kind: 'truck', id: t.id };
      ev.data = { truckId: t.id, minutes };
      return ev;
    }
    case 'dockFault': {
      const docks = Object.values(s.docks).filter((d) => d.status !== 'offline');
      if (docks.length < 2) return null;
      // prefer an empty dock so the fault is felt as lost capacity
      const empty = docks.filter((d) => !d.truckId);
      const d = empty.length && chance(s, 0.7) ? pick(s, empty) : pick(s, docks);
      d.status = 'offline';
      d.offlineUntil = s.time + 120;
      const ev = base(
        s,
        kind,
        'Dock fault',
        `${dockName(d)} door motor tripped. The door is offline for ${fmtDuration(20)} unless repaired now.`,
        'warning',
        [opt('repair', `Repair now · $${DOCK_REPAIR.cost}`, 'primary', `Back online in ~${fmtDuration(gameMinutes(DOCK_REPAIR.seconds))}`, DOCK_REPAIR.cost), opt('schedule', 'Schedule repair', 'neutral', 'Free, offline for 20 min')],
        'schedule',
      );
      d.faultEventId = ev.id;
      ev.entity = { kind: 'dock', id: d.id };
      ev.data = { dockId: d.id };
      return ev;
    }
    case 'inventoryMismatch': {
      const stored = Object.values(s.pallets).filter((p) => p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack' && !p.taskId && p.units > 10);
      if (!stored.length) return null;
      // a pallet the sorting area scanned and labelled is less likely to be the one that goes astray
      const p = weightedPick(s, stored, (x) => (x.sorted ? 0.35 : 1));
      const units = Math.min(p.units - 1, randInt(s, 5, 12));
      p.units -= units; // physical shrinkage; system records still show them
      const pr = product(p.sku);
      const ev = base(
        s,
        kind,
        'Inventory mismatch',
        `Cycle count flagged ${units} units missing from ${pr.sku} (${pr.name}) on ${p.id}. Records and shelves disagree.`,
        'warning',
        [
          opt('recount', `Recount · $${ECONOMY.recountCost}`, 'primary', 'A forklift checks the slot and fixes records', ECONOMY.recountCost),
          opt('writeoff', `Write off · $${Math.round(units * pr.unitValue)}`, 'neutral', 'Adjust records now', Math.round(units * pr.unitValue)),
          opt('ignore', 'Ignore', 'danger', 'Accuracy stays low'),
        ],
        'ignore',
      );
      ev.entity = { kind: 'pallet', id: p.id };
      ev.data = { palletId: p.id, sku: p.sku, units };
      return ev;
    }
    case 'earlyArrival': {
      const trucks = Object.values(s.trucks).filter((t) => t.direction === 'inbound' && t.status === 'scheduled' && t.spawnAt - s.time > 40);
      if (!trucks.length) return null;
      const t = pick(s, trucks);
      const minutes = Math.round((t.spawnAt - s.time) / 6);
      const ev = base(
        s,
        kind,
        'Supplier early arrival',
        `${t.id} from ${t.origin} is ${minutes} min ahead of schedule and can come in now.`,
        'info',
        [opt('accept', 'Let it in now', 'primary', 'Unload early, earn sooner'), opt('hold', 'Keep the booked slot', 'neutral', 'Truck waits off-site')],
        'hold',
      );
      ev.entity = { kind: 'truck', id: t.id };
      ev.data = { truckId: t.id, minutes };
      return ev;
    }
    case 'peakSurge': {
      const n = randInt(s, 2, 3);
      const ev = base(
        s,
        kind,
        'Peak demand',
        `A retailer offers ${n} extra inbound loads over the next hour at a 20% premium. Make sure you have dock and storage capacity.`,
        'info',
        [opt('accept', 'Take the loads', 'primary', `+${n} inbound trucks`), opt('decline', 'Decline', 'neutral', 'No change')],
        'decline',
      );
      ev.data = { units: n };
      return ev;
    }
    case 'damagedPallet': {
      const stored = Object.values(s.pallets).filter((p) => p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack' && !p.damaged);
      if (!stored.length) return null;
      const p = pick(s, stored);
      p.damaged = true;
      const pr = product(p.sku);
      const ev = base(
        s,
        kind,
        'Damaged pallet',
        `${p.id} (${pr.name}) was found crushed during a stock check. Shipping it as-is risks a customer claim.`,
        'warning',
        [opt('repack', `Repack · $${ECONOMY.repackCost}`, 'primary', 'Pallet is good as new', ECONOMY.repackCost), opt('ship', 'Ship as is', 'danger', 'Claim + reputation hit if shipped')],
        'ship',
      );
      ev.entity = { kind: 'pallet', id: p.id };
      ev.data = { palletId: p.id };
      return ev;
    }
    default:
      return null;
  }
}

export function resolveEvent(ctx: SimContext, eventId: string, optionId: string, timedOut = false): boolean {
  const { s } = ctx;
  const ev = s.events.find((e) => e.id === eventId);
  if (!ev || ev.resolved) return false;
  ev.resolved = true;
  ev.chosen = optionId;
  ev.expiresAt = s.time;
  const d = ev.data;
  switch (ev.kind) {
    case 'rushOrder':
      if (optionId === 'accept' && d.sku) {
        const id = scheduleOutbound(ctx, { priority: 'rush', sku: d.sku, pallets: d.units ?? 2, etaMinutes: 8, allowanceMinutes: d.minutes ?? RUSH_MINUTES });
        notify(ctx, 'info', 'Rush order accepted', id ? `${id} released for picking. Prioritise its truck when it arrives.` : '', id ? { kind: 'shipment', id } : null);
      } else adjustReputation(s, REPUTATION.declinedRush, 'declined');
      break;
    case 'forkliftBreakdown': {
      const f = d.forkliftId ? s.forklifts[d.forkliftId] : undefined;
      // nothing to pay for once a repair would not bring it back any sooner (a decision held at a background site can outlast the fault)
      if (f && optionId === 'repair' && f.brokenUntil - s.time > FORKLIFT_REPAIR.seconds) {
        spend(ctx, FORKLIFT_REPAIR.cost, `Repair ${f.id}`, 'fee');
        f.brokenUntil = s.time + FORKLIFT_REPAIR.seconds;
      }
      break;
    }
    case 'trafficDelay': {
      const t = d.truckId ? s.trucks[d.truckId] : undefined;
      if (t && optionId === 'expedite' && !t.spawned) {
        spend(ctx, 400, `Reroute ${t.id}`, 'fee');
        const back = simSecondsFromGameMinutes((t.delayMinutes || 0) / 2);
        t.spawnAt = Math.max(s.time, t.spawnAt - back);
        t.eta -= back;
        syncEta(s, t);
        t.delayMinutes = Math.round(t.delayMinutes / 2);
      }
      break;
    }
    case 'dockFault': {
      const dock = d.dockId ? s.docks[d.dockId] : undefined;
      if (dock && optionId === 'repair' && dock.status === 'offline' && !dockRepairing(s, dock)) {
        spend(ctx, DOCK_REPAIR.cost, `Repair ${dockName(dock)}`, 'fee');
        dock.offlineUntil = Math.min(dock.offlineUntil, s.time + DOCK_REPAIR.seconds);
      }
      break;
    }
    case 'inventoryMismatch': {
      const p = d.palletId ? s.pallets[d.palletId] : undefined;
      if (!p) break;
      if (optionId === 'recount') recountPallet(ctx, p);
      else if (optionId === 'writeoff') {
        const units = p.recordedUnits - p.units;
        spend(ctx, Math.round(units * product(p.sku).unitValue), `Write-off ${p.sku}`, 'fee');
        p.recordedUnits = p.units;
        s.metrics.shrinkToday += units;
      }
      break;
    }
    case 'earlyArrival': {
      const t = d.truckId ? s.trucks[d.truckId] : undefined;
      if (t && optionId === 'accept' && !t.spawned) {
        const shift = t.spawnAt - s.time;
        t.spawnAt = s.time;
        t.eta -= shift;
        syncEta(s, t);
      }
      break;
    }
    case 'peakSurge':
      if (optionId === 'accept') s.scheduler.surge += d.units ?? 2;
      break;
    case 'damagedPallet': {
      const p = d.palletId ? s.pallets[d.palletId] : undefined;
      if (p && optionId === 'repack' && p.damaged) repackPallet(ctx, p);
      break;
    }
    default:
      break;
  }
  // a pallet left as it was keeps a link in the bell, so its Repack or Recount can be found later (not one already aboard its truck)
  const left = d.palletId ? s.pallets[d.palletId] : undefined;
  const leftAsIs = !!left && left.loc.kind !== 'truck' && ((ev.kind === 'damagedPallet' && optionId === 'ship') || (ev.kind === 'inventoryMismatch' && optionId === 'ignore'));
  if (timedOut || leftAsIs) {
    const chosen = ev.options.find((o) => o.id === optionId);
    const body = timedOut ? 'No decision was made in time; the default was applied.' : `Left as it was: open the pallet to ${ev.kind === 'damagedPallet' ? 'repack' : 'recount'} it later.`;
    notify(ctx, 'info', `${ev.title}: ${chosen?.label ?? optionId}`, body, ev.entity, false);
  }
  return true;
}

/** The open decision about this pallet, if any (an order from its panel answers the card instead of paying twice). */
export function openPalletEvent(s: GameState, kind: 'damagedPallet' | 'inventoryMismatch', palletId: string): GameEvent | undefined {
  return s.events.find((e) => !e.resolved && e.kind === kind && e.data.palletId === palletId);
}

/** Repack a damaged pallet: paid, and it is good as new. */
export function repackPallet(ctx: SimContext, p: Pallet): void {
  const { s } = ctx;
  spend(ctx, ECONOMY.repackCost, `Repack ${p.id}`, 'fee');
  p.damaged = false;
  // already aboard a truck (repacked at the dock, or a decision held at a background site): the claim booked at loading is withdrawn
  if (p.loc.kind === 'truck') {
    const sh = s.shipments[s.trucks[p.loc.truckId]?.shipmentId ?? ''];
    if (sh && sh.damagedShipped > 0) sh.damagedShipped--;
  }
}

/**
 * Recount a pallet: paid, and a forklift scans it where it stands in the racks (one picked for an order or on
 * the move has its records corrected at once, so its loading never waits for a count).
 */
export function recountPallet(ctx: SimContext, p: Pallet): void {
  const { s } = ctx;
  spend(ctx, ECONOMY.recountCost, `Recount ${p.id}`, 'fee');
  if (p.loc.kind === 'slot' && ctx.L.slots[p.loc.slotId]?.kind === 'rack' && !p.taskId) {
    createTask(s, 'recount', { kind: 'slot', slotId: p.loc.slotId }, { kind: 'slot', slotId: p.loc.slotId }, { palletId: p.id, priority: 66 });
  } else p.recordedUnits = p.units;
}

/**
 * A forklift's motor fails where it stands (the breakdown event, and the traffic check's staged breakdowns):
 * out of service for `seconds`, its job back in the queue, its lane and any charger let go. Says whether a
 * drive order of the player's was cut short by it.
 */
export function breakDown(ctx: SimContext, f: Forklift, seconds: number): { orderOver: boolean } {
  const { s } = ctx;
  f.brokenUntil = s.time + seconds;
  // its motor is heard failing where it stands
  ctx.fx.push({ type: 'sound', id: 'breakdown', x: f.x, z: f.z });
  // a charger it was heading for is free again (it is sent back once repaired)
  if (f.chargerId) leaveCharger(s, f);
  f.chargeAfterJob = false;
  // a parking trip cut short: it parks again once repaired (one already standing in its bay keeps it)
  if (f.steps.length) f.parkedAt = null;
  // a "drive here" order cut short on the way: it is back on automatic work once repaired, and the card says so
  // (one already holding position for the player holds on there, pulling forward out of someone's way included)
  const step = f.steps[f.stepIndex];
  const orderOver = holdingPosition(f) && f.steps.length > 0 && !(step?.op === 'drive' && step.makeWay);
  if (orderOver) {
    f.manual = false;
    f.holdX = null;
  }
  // put its current job back in the queue
  if (f.taskId) {
    const task = s.tasks[f.taskId];
    if (task) {
      task.status = 'pending';
      task.forkliftId = null;
      if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
      task.destSlot = null;
      if (task.type === 'pick' && task.shipmentId) task.to = { kind: 'outbound', shipmentId: task.shipmentId };
    }
    f.taskId = null;
  }
  // a breakdown inside a lane keeps that lane shut until it is repaired and drives out
  dropLocks(ctx, f);
  f.steps = [];
  f.stepIndex = 0;
  f.stepProgress = 0;
  f.speed = 0;
  // A fault in a lane mouth on the cross aisle: the operator limps it forward to the next spot clear of the mouths
  // and stops there, out of the way of the lane (one stopped in the mouth used to shut it, and those coming out of
  // the lane drove through it after a while). Elsewhere it stops where it is, and so does one holding position for
  // the player (it holds on near where it was sent once repaired; limping on could take it further off).
  const spot = holdingPosition(f) ? null : pullOverSpot(ctx.L, f);
  if (spot) {
    f.steps = [{ op: 'drive', path: [{ x: f.x, z: f.z }, spot] }];
    f.pullOver = true;
  }
  return { orderOver };
}

/** Furthest a broken-down forklift limps to get out of a lane mouth (m). */
const PULL_OVER_REACH = 7;

/**
 * Where a forklift that breaks down on the cross aisle with its body in a lane mouth pulls over to: the next spot
 * clear of every mouth ahead of it, in its own lane, within reach. Null when it is not in a mouth, not lined up
 * with the aisle (turning in or out of a lane), or there is no such spot near enough.
 */
export function pullOverSpot(L: SiteLayout, f: { x: number; z: number; heading: number }): { x: number; z: number } | null {
  const dz = f.z - INTERIOR.crossZ;
  if (Math.abs(Math.abs(dz) - FORKLIFT.laneOffset) > 0.35) return null;
  const c = Math.cos(f.heading);
  if (Math.abs(c) < 0.9) return null;
  const dir = Math.sign(c);
  const lo = Math.min(f.x - dir * FORKLIFT.bodyRear, f.x + dir * FORKLIFT.bodyFront);
  const hi = Math.max(f.x - dir * FORKLIFT.bodyRear, f.x + dir * FORKLIFT.bodyFront);
  if (mouths(L).every((m) => hi <= m.x - FORKLIFT.mouthHalf || lo >= m.x + FORKLIFT.mouthHalf)) return null;
  // (a margin, since a drive ends within a few centimetres of its last point)
  const spot = clearSpot(L, f.x - dir * (FORKLIFT.releaseClear - 0.3), dir, 0.1);
  if (!spot || (spot.x - f.x) * dir < 0.3 || (spot.x - f.x) * dir > PULL_OVER_REACH) return null;
  return { x: spot.x, z: INTERIOR.crossZ + Math.sign(dz) * FORKLIFT.laneOffset };
}
