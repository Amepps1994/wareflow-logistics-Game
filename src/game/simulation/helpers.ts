/** Shared simulation helpers: inventory views, slot search, money and notifications. */
import type {
  Dock,
  EntityRef,
  GameState,
  InventoryEntry,
  LedgerKind,
  NotificationLink,
  NotificationSeverity,
  Pallet,
  ReputationCause,
  Shipment,
  SlotZone,
  Truck,
  Vec2,
} from '../../types/game';
import { PRODUCTS, product } from '../../data/products';
import { TRUCK_SPECS, type TruckSpec } from '../config/vehicles';
import { FLOOR_Y, type SiteLayout, type SlotDef, truckPalletPos, dockX } from '../layout/siteLayout';
import { conveyorDocks, conveyorNet, pointAt } from '../layout/conveyors';
import { nextNotificationId } from '../entities/factories';
import type { SimContext } from './context';
import { CREDIT_LIMIT, DOCK_REPAIR, EXIT_ALLOWANCE, FORKLIFT } from '../config/balance';
import { officeEffects } from '../systems/officeEffects';

export const specOf = (t: Truck): TruckSpec => TRUCK_SPECS[t.kind];

// ---------------------------------------------------------------------------
// Inventory
// ---------------------------------------------------------------------------

/**
 * Inventory derived from where pallets physically are. Stock on hand only
 * counts pallets sitting in rack storage, so numbers change exactly when a
 * forklift drops a pallet into (or lifts one out of) a rack slot.
 */
export function computeInventory(s: GameState, L: SiteLayout): Record<string, InventoryEntry> {
  const inv: Record<string, InventoryEntry> = {};
  const entry = (sku: string) =>
    (inv[sku] ??= { sku, quantity: 0, physical: 0, pallets: 0, reserved: 0, incoming: 0, staged: 0 });
  for (const p of PRODUCTS) if (s.activeSkus.includes(p.sku)) entry(p.sku);
  for (const p of Object.values(s.pallets)) {
    const e = entry(p.sku);
    if (p.loc.kind === 'slot') {
      const def = L.slots[p.loc.slotId];
      if (def?.kind === 'rack') {
        e.quantity += p.recordedUnits;
        e.physical += p.units;
        e.pallets += 1;
        if (p.shipmentId && s.shipments[p.shipmentId]?.type === 'outbound') e.reserved += 1;
      } else if (def?.kind === 'stage' || def?.kind === 'sort' || def?.kind === 'repack' || def?.kind === 'hold') {
        // by a dock door, in a sort lane, at the repack bench or in the holding strip: on its way out, or still to be put away
        const sh = p.shipmentId ? s.shipments[p.shipmentId] : undefined;
        if (sh?.type === 'outbound') e.staged += p.recordedUnits;
        else e.incoming += p.recordedUnits;
      }
    } else if (p.loc.kind === 'truck') {
      const t = s.trucks[p.loc.truckId];
      if (t?.direction === 'inbound') e.incoming += p.recordedUnits;
    } else if (p.loc.kind === 'conveyor') {
      // off its truck, on its way to the sorting area
      e.incoming += p.recordedUnits;
    } else if (p.loc.kind === 'forklift' && inRackMove(s, L, p)) {
      e.quantity += p.recordedUnits;
      e.physical += p.units;
      e.pallets += 1;
    } else if (p.loc.kind === 'forklift' || p.loc.kind === 'staff') {
      const sh = p.shipmentId ? s.shipments[p.shipmentId] : undefined;
      if (sh?.type === 'outbound') e.staged += p.recordedUnits;
      else e.incoming += p.recordedUnits;
    }
  }
  return inv;
}

/**
 * The inbound shipment already booked with a product aboard, if any: on its
 * way or at the site, not yet delivered or turned away. A reorder while one
 * exists is a fee for a second truck, so the command refuses it and the
 * Inventory row reads "Arriving" instead of offering it, however little the
 * truck carries.
 */
export function inboundFor(s: GameState, sku: string): Shipment | undefined {
  return Object.values(s.shipments).find((sh) => sh.type === 'inbound' && sh.status !== 'delivered' && sh.status !== 'cancelled' && sh.lines.some((l) => l.sku === sku));
}

/**
 * When a shipment's work at this site must be done. An outbound deadline is delivery at the customer, so its
 * truck must pull out of the dock the road trip and the drive out of the yard (EXIT_ALLOWANCE) sooner; an
 * inbound deadline is already at this site.
 */
export function leaveBy(sh: Shipment): number {
  return sh.type === 'outbound' ? sh.deadline - sh.transitTime - EXIT_ALLOWANCE : sh.deadline;
}

export function stockOnHand(s: GameState, L: SiteLayout): number {
  let total = 0;
  for (const p of Object.values(s.pallets)) {
    if ((p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack') || inRackMove(s, L, p)) total += p.recordedUnits;
  }
  return total;
}

/**
 * A pallet on its way from one rack slot to another (a re-slot or a player's
 * move) is still stock: counting it out while it rides the forks would make
 * stock on hand dip and recover for no reason.
 */
export function inRackMove(s: GameState, L: SiteLayout, p: Pallet): boolean {
  if (p.loc.kind !== 'forklift' || p.shipmentId || !p.taskId) return false;
  const task = s.tasks[p.taskId];
  return !!task && task.type === 'move' && task.from.kind === 'slot' && L.slots[task.from.slotId]?.kind === 'rack';
}

/** Rack positions of one zone: the general racks by default, or the cold room or hazard cage (capacity 0 where the site has none). */
export function storageCounts(s: GameState, L: SiteLayout, zone: SlotZone = 'general'): { used: number; capacity: number; reserved: number } {
  let used = 0;
  let reserved = 0;
  let capacity = 0;
  for (const id of L.rackSlotIds) {
    const def = L.slots[id]!;
    if (def.zone !== zone) continue;
    capacity++;
    const st = s.slots[id];
    if (st?.palletId) used++;
    else if (st?.reservedBy) reserved++;
  }
  return { used, capacity, reserved };
}

/** Accuracy of system records vs physical stock (100 = perfect). */
export function inventoryAccuracy(s: GameState): number {
  let rec = 0;
  let diff = 0;
  for (const p of Object.values(s.pallets)) {
    rec += p.recordedUnits;
    diff += Math.abs(p.recordedUnits - p.units);
  }
  return rec > 0 ? Math.max(0, 100 - (diff / rec) * 100 * 4) : 100;
}

// ---------------------------------------------------------------------------
// Slot search
// ---------------------------------------------------------------------------

export function slotFree(s: GameState, id: string): boolean {
  const st = s.slots[id];
  return !!st && !st.palletId && !st.reservedBy;
}

export function slotAccepts(def: SlotDef, sku: string): boolean {
  const st = product(sku).storage;
  if (def.kind !== 'rack') return true;
  switch (st) {
    case 'cold':
      return def.zone === 'cold';
    case 'hazard':
      return def.zone === 'hazard';
    case 'fragile':
      return def.zone === 'general' && def.level <= 1;
    case 'oversize':
      return def.zone === 'general' && def.level === 0;
    default:
      return def.zone === 'general';
  }
}

/** Best free storage slot for a pallet, preferring low levels close to `near`. */
export function findStorageSlot(ctx: SimContext, sku: string, nearX: number, nearZ: number): string | null {
  const { s, L } = ctx;
  let best: string | null = null;
  let bestScore = Infinity;
  for (const id of L.rackSlotIds) {
    if (!slotFree(s, id)) continue;
    const def = L.slots[id]!;
    if (!slotAccepts(def, sku)) continue;
    const d = Math.abs(def.x - nearX) + Math.abs(def.z - nearZ);
    // keep heavy & fast movers low: each level up costs like 5 m of travel
    const score = d + def.level * 5 + (ctx.mods.smart ? 0 : def.bay * 0.3);
    if (score < bestScore) {
      bestScore = score;
      best = id;
    }
  }
  return best;
}

/** Free staging slot at a dock (or the neighbouring docks when it is full); never at a conveyor dock, whose lane the conveyor fills. */
export function findStageSlot(ctx: SimContext, dockId: string): string | null {
  const { s, L } = ctx;
  const order = [...L.docks].sort((a, b) => Math.abs(a.x - dockX(dockId)) - Math.abs(b.x - dockX(dockId)));
  for (const d of order) {
    if (s.docks[d.id]?.conveyor) continue;
    for (const sid of d.stageSlots) if (slotFree(s, sid)) return sid;
  }
  return null;
}

/** A free position in the hub's holding strip, nearest the door at `nearX` (null without a strip, or with every position taken). */
export function findHoldSlot(ctx: SimContext, nearX: number): string | null {
  const { s, L } = ctx;
  let best: string | null = null;
  let bd = Infinity;
  for (const id of L.holdSlotIds) {
    if (!slotFree(s, id)) continue;
    const d = Math.abs(L.slots[id]!.x - nearX);
    if (d < bd) {
      bd = d;
      best = id;
    }
  }
  return best;
}

export function freeStageSlots(s: GameState, L: SiteLayout, dockId: string): number {
  const d = L.docks.find((x) => x.id === dockId);
  return d ? d.stageSlots.filter((id) => slotFree(s, id)).length : 0;
}

/** The free sort lane nearest a dock door's x (the sorting area; null without one or with every lane taken). */
export function findSortSlot(ctx: SimContext, nearX: number): string | null {
  const { s, L } = ctx;
  let best: string | null = null;
  let bd = Infinity;
  for (const id of L.sortSlotIds) {
    if (!slotFree(s, id)) continue;
    const d = Math.abs(L.slots[id]!.x - nearX);
    if (d < bd) {
      bd = d;
      best = id;
    }
  }
  return best;
}

/** Pallets waiting in the sort lanes, and how many of them are still to be scanned. */
export function sortLaneCounts(s: GameState, L: SiteLayout): { waiting: number; unsorted: number } {
  let waiting = 0;
  let unsorted = 0;
  for (const id of L.sortSlotIds) {
    const pid = s.slots[id]?.palletId;
    const p = pid ? s.pallets[pid] : undefined;
    if (!p) continue;
    waiting++;
    if (!p.sorted) unsorted++;
  }
  return { waiting, unsorted };
}

// ---------------------------------------------------------------------------
// Positions
// ---------------------------------------------------------------------------

export interface WorldPos {
  x: number;
  y: number;
  z: number;
  heading: number;
  visible: boolean;
}

/** World position of a pallet for rendering and camera focus. */
/** How far ahead of a member of staff the cage they push rolls (m), and the pitch of the cages of a train. */
export const PUSH_REACH = 0.95;
export const PUSH_PITCH = 1.1;

export function palletWorldPos(s: GameState, L: SiteLayout, p: Pallet, alpha = 1): WorldPos {
  if (p.loc.kind === 'slot') {
    const def = L.slots[p.loc.slotId];
    if (def) {
      const heading = def.kind === 'stage' || def.kind === 'hold' ? 0 : def.heading;
      return { x: def.x, y: def.y, z: def.z, heading, visible: true };
    }
  } else if (p.loc.kind === 'forklift') {
    const f = s.forklifts[p.loc.forkliftId];
    if (f) {
      const x = f.prevX + (f.x - f.prevX) * alpha;
      const z = f.prevZ + (f.z - f.prevZ) * alpha;
      const h = f.prevHeading + angleShort(f.prevHeading, f.heading) * alpha;
      const fork = f.prevFork + (f.fork - f.prevFork) * alpha;
      return { x: x + Math.cos(h) * FORKLIFT.reach, y: FLOOR_Y + fork, z: z + Math.sin(h) * FORKLIFT.reach, heading: h, visible: true };
    }
  } else if (p.loc.kind === 'staff') {
    // pushed along in front of a member of staff, in a train: the lead cage first, the rest behind it
    const m = s.staff?.[p.loc.memberId];
    if (m) {
      const x = m.prevX + (m.x - m.prevX) * alpha;
      const z = m.prevZ + (m.z - m.prevZ) * alpha;
      const h = m.prevHeading + angleShort(m.prevHeading, m.heading) * alpha;
      const k = m.pushing === p.id ? 0 : 1 + (m.train?.findIndex((t) => t.id === p.id) ?? 0);
      const at = aheadOnPath(x, z, h, m.path, PUSH_REACH + k * PUSH_PITCH);
      return { x: at.x, y: FLOOR_Y, z: at.z, heading: at.heading, visible: true };
    }
  } else if (p.loc.kind === 'conveyor') {
    // drawn by the conveyor layer as the sacks, parcels or cartons it is made of; here, where it is for the camera
    const net = conveyorNet(L, conveyorDocks(s.docks));
    const seg = net?.segments[p.loc.seg];
    if (seg) {
      const at = pointAt(seg, p.loc.ps + (p.loc.s - p.loc.ps) * alpha);
      return { x: at.x, y: at.y, z: at.z, heading: at.yaw, visible: false };
    }
  } else if (p.loc.kind === 'truck') {
    const t = s.trucks[p.loc.truckId];
    if (t?.assignedDock && (t.status === 'unloading' || t.status === 'loading' || t.status === 'waiting')) {
      const pos = truckPalletPos(t.assignedDock);
      return { x: pos.x, y: FLOOR_Y, z: pos.z, heading: Math.PI / 2, visible: false };
    }
    if (t) return { x: t.pts[0]!.x, y: 1.2, z: t.pts[0]!.z, heading: 0, visible: false };
  }
  return { x: 0, y: 0, z: 0, heading: 0, visible: false };
}

/**
 * The point `reach` metres ahead of someone at (x, z) facing `h`, along the way they are walking (`path`, the points
 * still ahead), so a train of cages pushed in front follows the walkway round a corner instead of sticking out
 * straight; past the end of the way (or standing), straight on along the last leg. With the way's heading there.
 */
function aheadOnPath(x: number, z: number, h: number, path: readonly Vec2[], reach: number): { x: number; z: number; heading: number } {
  let px = x;
  let pz = z;
  let left = reach;
  let heading = h;
  for (const q of path) {
    const dx = q.x - px;
    const dz = q.z - pz;
    const len = Math.hypot(dx, dz);
    if (len < 1e-6) continue;
    heading = Math.atan2(dz, dx);
    if (len >= left) return { x: px + (dx / len) * left, z: pz + (dz / len) * left, heading };
    left -= len;
    px = q.x;
    pz = q.z;
  }
  return { x: px + Math.cos(heading) * left, z: pz + Math.sin(heading) * left, heading };
}

function angleShort(a: number, b: number): number {
  let d = (b - a) % (Math.PI * 2);
  if (d > Math.PI) d -= Math.PI * 2;
  if (d < -Math.PI) d += Math.PI * 2;
  return d;
}

/** Midpoint of a truck's body (for camera focus, labels). */
export function truckCenter(t: Truck, alpha = 1): { x: number; z: number } {
  const n = t.pts.length;
  let x = 0;
  let z = 0;
  for (let i = 0; i < n; i++) {
    const a = t.prevPts[i] ?? t.pts[i]!;
    const b = t.pts[i]!;
    x += a.x + (b.x - a.x) * alpha;
    z += a.z + (b.z - a.z) * alpha;
  }
  return { x: x / n, z: z / n };
}

// ---------------------------------------------------------------------------
// Money & notifications
// ---------------------------------------------------------------------------

export function addLedger(ctx: SimContext, kind: LedgerKind, amount: number, label: string): void {
  const e = ctx.s.economy;
  e.ledger.push({ t: ctx.s.time, kind, amount, label });
  if (e.ledger.length > 80) e.ledger.splice(0, e.ledger.length - 80);
}

/** Book revenue; with `at`, a +$ floats up there (followed by `note`, such as the XP the shipment earned). */
export function earn(ctx: SimContext, amount: number, label: string, at?: { x: number; z: number }, note = ''): void {
  if (amount <= 0) return;
  const e = ctx.s.economy;
  e.cash += amount;
  e.revenueToday += amount;
  e.revenueTotal += amount;
  addLedger(ctx, 'revenue', amount, label);
  if (at) ctx.fx.push({ type: 'float', x: at.x, y: 5, z: at.z, text: `+$${Math.round(amount).toLocaleString('en-US')}${note}`, tone: 'good' });
  ctx.fx.push({ type: 'sound', id: 'cash' });
}

/**
 * Charge a penalty, claim or detention invoice. With accountants in the office a share of it is disputed and never
 * paid (officeEffects.dispute); the Performance tab's Office section shows what they saved today.
 */
export function penalize(ctx: SimContext, amount: number, label: string, at?: { x: number; z: number }): void {
  if (amount <= 0) return;
  const s = ctx.s;
  const share = officeEffects(s).dispute;
  if (share > 0 && s.office) {
    const disputed = Math.round(amount * share);
    s.office.disputedToday += disputed;
    amount -= disputed;
    if (amount <= 0) return;
  }
  const e = s.economy;
  e.cash -= amount;
  e.penaltiesToday += amount;
  e.penaltiesTotal += amount;
  addLedger(ctx, 'penalty', -amount, label);
  if (at) ctx.fx.push({ type: 'float', x: at.x, y: 5, z: at.z, text: `−$${Math.round(amount).toLocaleString('en-US')}`, tone: 'bad' });
}

/** Credit still available before the bank freezes the account (the run ends below CREDIT_LIMIT). */
export function creditLeft(s: GameState): number {
  return s.economy.cash - CREDIT_LIMIT;
}

export function spend(ctx: SimContext, amount: number, label: string, kind: LedgerKind = 'cost'): void {
  const e = ctx.s.economy;
  e.cash -= amount;
  if (kind === 'cost' || kind === 'fee') {
    e.costsToday += amount;
    e.costsTotal += amount;
  }
  // a fee is a cost of the day too (net and the day report are unchanged); Finances shows it apart from the running costs
  if (kind === 'fee') {
    e.feesToday += amount;
    e.feesTotal += amount;
  }
  addLedger(ctx, kind, -amount, label);
}

/** Notices the bell keeps per site. */
export const NOTIFICATION_CAP = 60;

/**
 * File a notice in the bell, newest first. Past the cap the oldest read notice goes first, so routine records never
 * push out something the player has not seen yet.
 */
function fileNotice(s: GameState, n: GameState['notifications'][number]): void {
  const list = s.notifications;
  list.unshift(n);
  if (list.length <= NOTIFICATION_CAP) return;
  let i = list.length - 1;
  while (i >= 0 && !list[i]!.read) i--;
  list.splice(i >= 0 ? i : list.length - 1, 1);
}

export function notify(
  ctx: SimContext,
  severity: NotificationSeverity,
  title: string,
  body = '',
  entity: EntityRef | null = null,
  toast = true,
  link?: NotificationLink,
): void {
  const s = ctx.s;
  fileNotice(s, { id: nextNotificationId(s), t: s.time, severity, title, body, entity, ...(link ? { link } : {}), read: false });
  if (toast) ctx.fx.push({ type: 'toast', severity, title, body, entity, ...(link ? { link } : {}) });
  if (severity === 'warning' || severity === 'critical') ctx.fx.push({ type: 'sound', id: 'warning' });
  else if (severity === 'success') ctx.fx.push({ type: 'sound', id: 'chime' });
}

/**
 * A routine record: in the bell for the history (with its link to what it is about), but filed as read, with no toast
 * and no chime, so the bell's count only shows what needs the player. For news that is no news: an order delivered on
 * time and in full (its +$ already floats up in the world), or the confirmation of something the player just did.
 */
export function record(ctx: SimContext, severity: NotificationSeverity, title: string, body = '', entity: EntityRef | null = null, link?: NotificationLink): void {
  const s = ctx.s;
  fileNotice(s, { id: nextNotificationId(s), t: s.time, severity, title, body, entity, ...(link ? { link } : {}), read: true });
}

/** Change reputation (kept within 0–100), booking what it really moved to today's split by cause when one is given. */
export function adjustReputation(s: GameState, delta: number, cause?: ReputationCause): void {
  const before = s.reputation;
  s.reputation = Math.max(0, Math.min(100, s.reputation + delta));
  if (!cause || s.reputation === before) return;
  const by = (s.metrics.repToday ??= {});
  by[cause] = (by[cause] ?? 0) + (s.reputation - before);
}

/** Trucks physically inside the site (between the gate and the exit). */
export function isOnSite(t: Truck): boolean {
  return (
    t.spawned &&
    (t.status === 'waitingAtGate' ||
      t.status === 'queued' ||
      t.status === 'movingToDock' ||
      t.status === 'docking' ||
      t.status === 'loading' ||
      t.status === 'unloading' ||
      t.status === 'waiting' ||
      (t.status === 'leaving' && t.motion?.onArrive !== 'despawn'))
  );
}

export function isDockedStatus(t: Truck): boolean {
  return t.status === 'loading' || t.status === 'unloading' || t.status === 'waiting';
}

/**
 * An offline dock is due back within DOCK_REPAIR.seconds, because a repair was
 * paid for (from the decision card or the dock's button) or the fault is running
 * out: a repair now would not bring it back any sooner, so it would be paid for
 * nothing. The button, the dock panel, Needs attention, the command and the
 * decision card all read this.
 */
export function dockRepairing(s: GameState, d: Dock): boolean {
  return d.status === 'offline' && d.offlineUntil - s.time <= DOCK_REPAIR.seconds;
}
