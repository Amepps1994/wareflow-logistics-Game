/**
 * ConveyorSystem — the inbound conveyors (layout/conveyors.ts).
 *
 * At a dock with a conveyor no forklift unloads: the dock crew lifts each cage
 * of mail or parcels, or pallet of goods, off the docked truck onto the boom
 * (quick with a dock checker at the door, slow when the driver has to do it
 * alone), and it rides the line to the sorting area. There a free sort lane is
 * found for it before it turns over the lane; it drops down that lane's chute,
 * a sorter scans, checks and labels it, and a forklift puts it away by demand.
 * The belt keeps a gap between consignments and two lines take turns where
 * they join; with every sort lane full the line backs up to the door and the
 * crew stops unloading until there is room again. At the parcel hub the chute
 * bank is a loop sorter: a consignment that finds no free chute goes on past
 * them, round the return leg and onto the run again, and drops into the first
 * free chute it comes to, as a real loop sorter's trays carry it round; the
 * line from the doors gives way to one coming round, and only puts more onto
 * the loop while it has room (LOOP_ROOM), so it never jams full.
 *
 * It also finishes fitting a conveyor once its dock is clear: no truck, no
 * staged pallets, no forklift work there. The first conveyor in turns the
 * site's other "any" docks over to outbound, so deliveries go to the
 * conveyor and the forklifts load orders.
 *
 * Runs after the dock system.
 */
import type { Dock, GameState, Pallet, PalletLocation } from '../../types/game';
import { CONVEYOR, LOOP, ROOT, conveyorDocks, conveyorNet, pointAt, type ConveyorNet } from '../layout/conveyors';
import { DOCK_XS, dockName, type SiteLayout } from '../layout/siteLayout';
import { isHub } from '../config/warehouse';
import type { SimContext } from '../simulation/context';
import { isDockedStatus, notify, slotFree } from '../simulation/helpers';
import { doorPace, checkerAt } from './staffSystem';
import { plural } from '../../utils/format';

type BeltLoc = Extract<PalletLocation, { kind: 'conveyor' }>;

const onBelt = (p: Pallet): p is Pallet & { loc: BeltLoc } => p.loc.kind === 'conveyor';

/**
 * How full the hub's loop sorter may get with consignments going round (a share of what its run over the chutes and
 * its return leg hold at the belt's gap): the line from the doors waits at the turn beyond that, so the loop always
 * has room to turn.
 */
const LOOP_ROOM = 0.7;

/** The reservation a consignment on the belt holds on the sort lane it is heading for. */
export const beltClaim = (palletId: string) => `belt:${palletId}`;

/** Is this slot reservation a consignment's on the conveyor (not a forklift job's)? */
export function isBeltClaim(reservedBy: string | null | undefined): boolean {
  return !!reservedBy && reservedBy.startsWith('belt:');
}

/** The site's conveyor line as it stands (null without a sorting area or a conveyor). */
export function siteConveyor(s: GameState, L: SiteLayout): ConveyorNet | null {
  return conveyorNet(L, conveyorDocks(s.docks));
}

/** Does this dock have a conveyor (working, or being fitted)? Forklifts never work its lane. */
export function hasConveyor(d: Dock | undefined): boolean {
  return !!d?.conveyor;
}

/** Cages and pallets on the conveyors now. */
export function onConveyors(s: GameState): Pallet[] {
  return Object.values(s.pallets).filter(onBelt);
}

export function conveyorSystem(ctx: SimContext): void {
  const { s, L } = ctx;
  if (s.tick % 15 === 3) finishFitting(ctx);
  const net = siteConveyor(s, L);
  const items = Object.values(s.pallets).filter(onBelt);
  if (!net) {
    if (items.length) strand(ctx, items);
    return;
  }
  load(ctx, net, items);
  move(ctx, net, items);
}

// ---------------------------------------------------------------------------
// The dock crew lifts the load onto the boom
// ---------------------------------------------------------------------------

/** How fast the crew at a conveyor door unloads: a dock checker's pace there, or the driver alone. */
export function crewPace(s: GameState, dockId: string): number {
  return checkerAt(s, dockId) ? doorPace(s, dockId) : 1 / CONVEYOR.noCrew;
}

function load(ctx: SimContext, net: ConveyorNet, items: (Pallet & { loc: BeltLoc })[]): void {
  const { s } = ctx;
  for (const dockId of net.docks) {
    const d = s.docks[dockId];
    if (!d || d.status === 'offline') continue;
    const t = d.truckId ? s.trucks[d.truckId] : undefined;
    if (!t || t.direction !== 'inbound' || t.assignedDock !== d.id || !isDockedStatus(t) || !t.cargo.length) continue;
    if (s.time < (d.beltAt ?? 0)) continue;
    const feeder = net.feeder[dockId]!;
    // the end of the boom must be clear of the last one put on
    if (items.some((p) => p.loc.seg === feeder && p.loc.s < CONVEYOR.gap)) continue;
    const pid = t.cargo.pop()!;
    const p = s.pallets[pid];
    if (!p) continue;
    p.loc = { kind: 'conveyor', dockId, seg: feeder, s: 0, ps: 0, lane: null, held: 0 };
    p.taskId = null;
    items.push(p as Pallet & { loc: BeltLoc });
    t.lastProgressAt = s.time;
    const sh = s.shipments[t.shipmentId];
    if (sh?.type === 'inbound') sh.picked++;
    d.beltAt = s.time + CONVEYOR.unloadSeconds / crewPace(s, dockId);
    const at = pointAt(net.segments[feeder]!, 0);
    ctx.fx.push({ type: 'sound', id: 'loadClunk', x: at.x, z: at.z });
  }
}

// ---------------------------------------------------------------------------
// The belts run
// ---------------------------------------------------------------------------

function move(ctx: SimContext, net: ConveyorNet, items: (Pallet & { loc: BeltLoc })[]): void {
  const { s, dt } = ctx;
  const gap = CONVEYOR.gap;
  const bySeg = new Map<string, (Pallet & { loc: BeltLoc })[]>();
  for (const p of items) {
    // a segment the line no longer has (a conveyor was fitted or taken out under it): on to the root
    if (!net.segments[p.loc.seg]) {
      const own = net.feeder[p.loc.dockId];
      p.loc.seg = own ?? ROOT;
      p.loc.s = 0;
      p.loc.ps = 0;
    }
    const list = bySeg.get(p.loc.seg);
    if (list) list.push(p);
    else bySeg.set(p.loc.seg, [p]);
  }
  const step = CONVEYOR.speed * dt;
  // the hub's loop sorter: one at the end of the return leg waiting to come onto the run again, and how many are going
  // round (on the leg, or on the run with no chute yet) against the room it has
  const loop = net.loop;
  const loopSeg = loop ? net.segments[LOOP] : undefined;
  const rootLen = net.segments[ROOT]!.length;
  let merging = false;
  let roomOnLoop = false;
  if (loop && loopSeg) {
    const onLeg = bySeg.get(LOOP) ?? [];
    merging = onLeg.some((p) => p.loc.s >= loopSeg.length - 1e-6);
    const going = onLeg.length + (bySeg.get(ROOT) ?? []).filter((p) => !p.loc.lane && p.loc.s >= loop.entersAt).length;
    roomOnLoop = going < Math.floor(((rootLen - loop.entersAt + loopSeg.length) / gap) * LOOP_ROOM);
  }
  // each segment's consignments move up to the one ahead (downstream first, so it has already moved)
  for (const id of net.order) {
    const seg = net.segments[id]!;
    const list = (bySeg.get(id) ?? []).sort((a, b) => b.loc.s - a.loc.s);
    let ahead = Infinity;
    const left: (Pallet & { loc: BeltLoc })[] = [];
    for (const p of list) {
      const loc = p.loc;
      loc.ps = loc.s;
      let target = Math.min(loc.s + step, ahead - gap, seg.length);
      if (id === ROOT) {
        // over the sorting area it needs a lane to drop into, or it waits at the turn (at the hub it goes on round the
        // loop sorter while the loop has room, and takes the first free chute it comes to)
        if (!loc.lane && target >= net.decideAt) {
          loc.lane = claimLane(ctx, net, p.id, loc.s >= net.decideAt ? loc.s : -Infinity);
          if (!loc.lane && !(loop && (loc.s >= loop.entersAt || roomOnLoop))) target = Math.min(target, net.decideAt);
        }
        // the line from the doors gives way to a consignment coming round onto the run
        if (loop && merging && loc.s < loop.entersAt - gap) target = Math.min(target, loop.entersAt - gap);
        const chute = loc.lane ? net.chutes[loc.lane] : undefined;
        if (loc.lane && chute !== undefined && target >= chute) {
          if (dropInLane(ctx, p, loc.lane)) continue;
          // its lane was taken after all: find another before going on
          loc.lane = null;
          target = Math.min(target, chute);
        }
      }
      loc.s = Math.max(loc.s, target);
      ahead = loc.s;
      left.push(p);
    }
    bySeg.set(id, left);
  }
  // where segments join, the consignment that has waited longest goes on once the next segment's start is clear
  for (const id of net.order) {
    const ins = net.inputs[id] ?? [];
    if (!ins.length) continue;
    const here = bySeg.get(id) ?? [];
    const tail = here.reduce((m, p) => Math.min(m, p.loc.s), Infinity);
    const waiting: (Pallet & { loc: BeltLoc })[] = [];
    for (const inId of ins) {
      const list = bySeg.get(inId) ?? [];
      const head = list[0];
      if (head && head.loc.s >= net.segments[inId]!.length - 1e-6) waiting.push(head);
    }
    if (!waiting.length) continue;
    waiting.sort((a, b) => b.loc.held - a.loc.held);
    const go = tail >= gap ? waiting.shift()! : null;
    for (const p of waiting) p.loc.held += ctx.dt;
    if (!go) continue;
    const from = bySeg.get(go.loc.seg)!;
    from.splice(from.indexOf(go), 1);
    go.loc.seg = id;
    go.loc.s = 0;
    go.loc.ps = 0;
    go.loc.held = 0;
    here.push(go);
    bySeg.set(id, here);
  }
  if (loop && loopSeg) goRound(ctx, net, bySeg, loop.entersAt, rootLen, loopSeg.length);
  void s;
}

/**
 * The hub's loop sorter: a consignment at the end of the run over the chutes with no chute goes onto the return leg
 * once its start is clear, and one at the end of the leg comes onto the run again once the run is clear either side of
 * where it joins (it has the right of way: the line from the doors waits for it).
 */
function goRound(ctx: SimContext, net: ConveyorNet, bySeg: Map<string, (Pallet & { loc: BeltLoc })[]>, entersAt: number, rootLen: number, loopLen: number): void {
  const gap = CONVEYOR.gap;
  const run = bySeg.get(ROOT) ?? [];
  const leg = bySeg.get(LOOP) ?? [];
  const last = run.find((p) => !p.loc.lane && p.loc.s >= rootLen - 1e-6);
  if (last && leg.reduce((m, p) => Math.min(m, p.loc.s), Infinity) >= gap) {
    run.splice(run.indexOf(last), 1);
    last.loc.seg = LOOP;
    last.loc.s = 0;
    last.loc.ps = 0;
    last.loc.held = 0;
    leg.push(last);
  }
  const head = leg.find((p) => p.loc.s >= loopLen - 1e-6);
  if (!head) {
    bySeg.set(ROOT, run);
    bySeg.set(LOOP, leg);
    return;
  }
  if (run.some((p) => Math.abs(p.loc.s - entersAt) < gap)) head.loc.held += ctx.dt;
  else {
    leg.splice(leg.indexOf(head), 1);
    head.loc.seg = ROOT;
    head.loc.s = entersAt;
    head.loc.ps = entersAt;
    head.loc.held = 0;
    run.push(head);
  }
  bySeg.set(ROOT, run);
  bySeg.set(LOOP, leg);
  void net;
}

/**
 * The free sort lane for this consignment, reserved for it; null with every lane taken. Where the sorting area has
 * more than one lane off the cross aisle (the hub's two), the one with the fewest cages waiting or on their way is
 * chosen, so the forklifts' work is spread over both entries instead of queueing for the first; within a lane, the
 * chute that comes first along the line.
 */
function claimLane(ctx: SimContext, net: ConveyorNet, palletId: string, after = -Infinity): string | null {
  const { s, L } = ctx;
  const load = new Map<string, number>();
  for (const id of L.sortSlotIds) {
    const zone = L.nodes[L.slots[id]!.node]?.zone ?? 'sort';
    const st = s.slots[id];
    load.set(zone, (load.get(zone) ?? 0) + (st?.palletId || st?.reservedBy ? 1 : 0));
  }
  let best: string | null = null;
  let bestLoad = Infinity;
  let bs = Infinity;
  for (const id of L.sortSlotIds) {
    // (one going round can only take a chute still ahead of it)
    if (!slotFree(s, id) || (net.chutes[id] ?? Infinity) <= after + 0.05) continue;
    const zone = L.nodes[L.slots[id]!.node]?.zone ?? 'sort';
    const n = load.get(zone) ?? 0;
    const at = net.chutes[id] ?? Infinity;
    if (n < bestLoad || (n === bestLoad && at < bs)) {
      bestLoad = n;
      bs = at;
      best = id;
    }
  }
  if (best) s.slots[best]!.reservedBy = beltClaim(palletId);
  return best;
}

/** Down the chute into its sort lane, to wait there for a sorter. False when something else got there first. */
function dropInLane(ctx: SimContext, p: Pallet, lane: string): boolean {
  const { s, L } = ctx;
  const st = s.slots[lane];
  if (!st || st.palletId || (st.reservedBy && st.reservedBy !== beltClaim(p.id))) return false;
  st.reservedBy = null;
  st.palletId = p.id;
  p.loc = { kind: 'slot', slotId: lane };
  s.metrics.conveyedToday = (s.metrics.conveyedToday ?? 0) + 1;
  const def = L.slots[lane];
  if (def) ctx.fx.push({ type: 'sound', id: 'loadClunk', x: def.x, z: def.z });
  return true;
}

/**
 * Consignments left on a conveyor the site no longer has (a save edited by hand, a layout that changed under them):
 * each goes into a free sort lane, or failing that a free staging lane, so nothing is lost on a belt that is not there.
 */
function strand(ctx: SimContext, items: Pallet[]): void {
  const { s, L } = ctx;
  for (const p of items) {
    const free = [...L.sortSlotIds, ...L.docks.flatMap((d) => d.stageSlots)].find((id) => slotFree(s, id));
    if (!free) return;
    if (p.loc.kind === 'conveyor' && p.loc.lane && s.slots[p.loc.lane]?.reservedBy === beltClaim(p.id)) s.slots[p.loc.lane]!.reservedBy = null;
    s.slots[free]!.palletId = p.id;
    p.loc = { kind: 'slot', slotId: free };
  }
}

// ---------------------------------------------------------------------------
// Fitting
// ---------------------------------------------------------------------------

/**
 * Where a site's next conveyor goes: the dock without one nearest the sorting area (the shortest line), as long as
 * another dock is left for the forklifts to load orders at. Null when none is.
 */
export function conveyorDockFor(s: GameState): Dock | null {
  // a hub's conveyors are its inbound doors in the north wall: none is fitted to a loading door
  if (isHub(s)) return null;
  const free = Object.values(s.docks).filter((d) => !d.conveyor);
  if (free.length < 2) return null;
  const x = (d: Dock) => DOCK_XS[d.number - 1] ?? 0;
  return free.sort((a, b) => Math.abs(x(a) - CONVEYOR.rootX) - Math.abs(x(b) - CONVEYOR.rootX) || b.number - a.number)[0] ?? null;
}

/**
 * A site that opens with its conveyors already in (a new career, a newly opened site): `count` docks nearest the
 * sorting area get one, working at once, and the others load orders.
 */
export function openWithConveyors(s: GameState, count: number): void {
  if (isHub(s)) return;
  for (let i = 0; i < count; i++) {
    const d = conveyorDockFor(s);
    if (!d) break;
    d.conveyor = 'fitted';
    d.mode = 'inbound';
    d.beltAt = s.time;
  }
  for (const d of Object.values(s.docks)) if (!d.conveyor && d.mode === 'any') d.mode = 'outbound';
}

/** Is a dock clear for the fitters: no truck at it or booked for it, nothing staged in its lanes, no forklift work there? */
export function dockClear(ctx: SimContext, d: Dock): boolean {
  const { s, L } = ctx;
  if (d.truckId || d.queue.length) return false;
  const def = L.docks.find((k) => k.id === d.id);
  if (def?.stageSlots.some((id) => s.slots[id]?.palletId || s.slots[id]?.reservedBy)) return false;
  if (Object.values(s.tasks).some((k) => k.dockId === d.id || (k.destSlot && def?.stageSlots.includes(k.destSlot)))) return false;
  return !Object.values(s.shipments).some(
    (sh) => sh.type === 'outbound' && sh.plannedDock === d.id && (sh.status === 'orderConfirmed' || sh.status === 'picked' || sh.status === 'loading'),
  );
}

/** Start fitting a conveyor to a dock: no new trucks or orders go there, and orders planned there that have nothing staged yet move to another door. */
export function startFitting(ctx: SimContext, d: Dock, choose: (shipmentId: string) => string): void {
  const { s, L } = ctx;
  d.conveyor = 'fitting';
  const def = L.docks.find((k) => k.id === d.id);
  for (const sh of Object.values(s.shipments)) {
    if (sh.type !== 'outbound' || sh.plannedDock !== d.id || sh.truckId === d.truckId) continue;
    if (sh.status !== 'orderConfirmed' && sh.status !== 'picked') continue;
    const staged = sh.palletIds.some((id) => {
      const p = s.pallets[id];
      return p?.loc.kind === 'slot' && def?.stageSlots.includes(p.loc.slotId);
    });
    const busy = Object.values(s.tasks).some((k) => k.shipmentId === sh.id && k.status === 'active');
    if (staged || busy) continue;
    // picks still to come go to the new door's staging lane
    sh.plannedDock = choose(sh.id);
  }
}

function finishFitting(ctx: SimContext): void {
  const { s, L } = ctx;
  if (!L.sortingArea) return;
  for (const d of Object.values(s.docks)) if (d.conveyor === 'fitting' && dockClear(ctx, d)) conveyorIn(ctx, d);
}

/** The conveyor at a dock is in and working; the first one turns the site's other "any" docks over to outbound. */
export function conveyorIn(ctx: SimContext, d: Dock): void {
  const { s } = ctx;
  const first = !Object.values(s.docks).some((o) => o.conveyor === 'fitted');
  d.conveyor = 'fitted';
  d.mode = 'inbound';
  d.beltAt = s.time;
  // deliveries go to the conveyor now; the other doors load orders (the player can open any of them to both again)
  const turned = first
    ? Object.values(s.docks)
        .filter((o) => o !== d && !o.conveyor && o.mode === 'any')
        .map((o) => {
          o.mode = 'outbound';
          return o.number;
        })
        .sort((a, b) => a - b)
    : [];
  const others = turned.length
    ? ` ${turned.length === 1 ? 'Dock' : 'Docks'} ${turned.join(', ')} now ${turned.length === 1 ? 'takes' : 'take'} outbound trucks only: set a dock to "Inbound & outbound" in its panel to let it take deliveries by forklift again.`
    : '';
  notify(
    ctx,
    'success',
    `Conveyor working at ${dockName(d)}`,
    `Deliveries at ${dockName(d)} ride the conveyor to the sorting area: the dock crew lifts each cage or pallet onto it, and no forklift is needed at the door.${others}`,
    { kind: 'dock', id: d.id },
  );
}

/** "3 cages and pallets on the conveyors" for the dock panel and the Performance tab. */
export function beltLoadText(n: number): string {
  return n ? `${plural(n, 'consignment')} on the line` : 'Running empty';
}
