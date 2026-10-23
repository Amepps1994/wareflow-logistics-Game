/**
 * Why a forklift is standing still, in a sentence a player can act on: what it waits for (a lane, the junction,
 * the one in front, a charger, a crew, a repair), what that holds up, and what can be done about it now, if
 * anything. Read from the simulation's own state (locks and their queues, who blocks whom, junction waits);
 * nothing here changes the simulation. The forklift panel, the Needs attention list and the delay advice use it.
 */
import type { EntityRef, Forklift, GameState } from '../../types/game';
import type { Tone } from './describe';
import { getLayout, type SiteLayout } from '../layout/siteLayout';
import { mouths } from '../pathfinding/navGraph';
import { crewed } from '../systems/staffSystem';
import { holdingPosition } from '../systems/taskSystem';
import { inService } from '../systems/maintenance';
import { clockString } from '../../utils/format';
import { FORKLIFT_REPAIR } from '../config/balance';

export type WaitKind = 'broken' | 'crew' | 'charger' | 'lane' | 'junction' | 'traffic' | 'ring' | 'held' | 'breakdownAhead' | 'crewAhead';

export interface WaitReason {
  kind: WaitKind;
  tone: Tone;
  /** What it waits for, in a line. */
  title: string;
  /** What that holds up, and when it should clear. */
  detail: string;
  /** What the player can do about it now, when there is something worth doing ('' when it clears by itself). */
  action: string;
  /** The forklift at the root of it, to link to (not the forklift itself). */
  cause: EntityRef | null;
}

/** "Dock 2's lane", "aisle A1", "the charging lane". */
export function laneTitle(zone: string): string {
  if (zone.startsWith('dock:')) return `Dock ${zone.slice(6)}'s lane`;
  if (zone.startsWith('aisle:')) return `aisle ${zone.slice(7)}`;
  if (zone === 'cold') return 'the cold room';
  if (zone === 'hazard') return 'the hazard cage';
  if (zone === 'chargelane') return 'the charging lane';
  if (zone === 'sort') return 'the sorting area';
  if (zone === 'sort2') return "the sorting area's east lane";
  if (zone === 'hold') return 'the holding strip';
  return zone;
}

/** The lanes whose mouths a junction box on the cross aisle serves ("Dock 2 and aisle A2"). */
export function junctionTitle(L: SiteLayout, boxId: string): string {
  const x = Number(boxId.slice(1));
  const names = mouths(L)
    .filter((m) => Math.abs(m.x - x) < 1.6)
    .map((m) => laneTitle(m.zone).replace("'s lane", ''));
  return names.length ? `the junction by ${[...new Set(names)].join(' and ')}` : 'the junction';
}

/** Will this forklift stay where it is until something is done (or a repair runs its course)? */
function stuckKind(s: GameState, o: Forklift): 'broken' | 'crew' | 'held' | null {
  if (o.brokenUntil > s.time) return 'broken';
  if (!crewed(s, o)) return 'crew';
  if (holdingPosition(o) && !o.taskId && !o.steps.length) return 'held';
  return null;
}

/**
 * The forklift at the head of the line `f` waits in: following who blocks whom on the aisle and who holds the lane
 * each one queues for. `ring` when the line comes back round to itself (each waits for the next).
 */
export function headOfLine(s: GameState, f: Forklift): { head: Forklift; ring: boolean; depth: number } {
  const seen = new Set<string>([f.id]);
  let cur = f;
  for (let k = 0; k < 10; k++) {
    let next: string | null | undefined = null;
    if (cur.waitingFor) next = s.locks[cur.waitingFor];
    else if (cur.speed < 0.05 && cur.blockedBy) next = cur.blockedBy;
    const o = next ? s.forklifts[next] : undefined;
    if (!o || o === cur) return { head: cur, ring: false, depth: k };
    if (seen.has(o.id)) return { head: o, ring: true, depth: k + 1 };
    seen.add(o.id);
    cur = o;
    if (stuckKind(s, cur)) return { head: cur, ring: false, depth: k + 1 };
  }
  return { head: cur, ring: true, depth: 10 };
}

/** What a forklift held up behind `head` (broken down, uncrewed or held for the player) can be told. */
function stuckAhead(s: GameState, head: Forklift, kind: 'broken' | 'crew' | 'held'): Pick<WaitReason, 'kind' | 'tone' | 'detail' | 'action'> {
  const cause = s.events.find((e) => !e.resolved && e.kind === 'forkliftBreakdown' && e.data.forkliftId === head.id);
  // off the floor for the service the player booked, where it stopped: nothing to repair, it is back when that ends
  if (kind === 'broken' && inService(s, head))
    return { kind: 'breakdownAhead', tone: 'info', detail: `${head.id} stopped in its way for its service and is back on the floor at ${clockString(head.brokenUntil)}. It goes round when the other lane is clear.`, action: '' };
  if (kind === 'broken')
    return {
      kind: 'breakdownAhead',
      tone: 'warn',
      detail: `${head.id} has broken down in its way and is back in service at ${clockString(head.brokenUntil)}. It goes round when the other lane is clear.`,
      action: cause ? `Repair ${head.id} now from its breakdown card ($${FORKLIFT_REPAIR.cost}) to clear the way sooner.` : '',
    };
  if (kind === 'crew')
    return { kind: 'crewAhead', tone: 'warn', detail: `${head.id} has nobody aboard, so it stays where it is.`, action: `Put an operator on ${head.id} for this shift in the Staff tab.` };
  return {
    kind: 'held',
    tone: 'info',
    detail: `${head.id} is holding position for your orders. It makes way for traffic when it can.`,
    action: `Send ${head.id} back to automatic work (Resume in its panel) to free the spot.`,
  };
}

/**
 * Why `f` is waiting, or null when it is working, driving or simply idle with nothing to do. Short stops in
 * traffic (under `patience` seconds) are not worth explaining.
 */
export function forkliftWait(s: GameState, f: Forklift, patience = 4): WaitReason | null {
  const L = getLayout(s);
  // a service starts only on a free forklift (systems/maintenance): no fault, and no job of its own handed on
  if (inService(s, f)) {
    return { kind: 'broken', tone: 'info', title: 'In service', detail: `Its preventive service ends at ${clockString(f.brokenUntil)}; it takes no work until then.`, action: '', cause: null };
  }
  if (f.brokenUntil > s.time) {
    const card = s.events.some((e) => !e.resolved && e.kind === 'forkliftBreakdown' && e.data.forkliftId === f.id);
    return {
      kind: 'broken',
      tone: 'bad',
      title: 'Broken down',
      detail: `A hydraulic fault: back in service at ${clockString(f.brokenUntil)}. Its job has gone back to the others.`,
      action: card ? `Repair now from the breakdown card ($${FORKLIFT_REPAIR.cost}) to have it back sooner.` : '',
      cause: null,
    };
  }
  if (!crewed(s, f)) {
    return { kind: 'crew', tone: 'warn', title: 'Nobody aboard', detail: 'Without an operator on this shift it stays parked and takes no work.', action: 'Add a forklift operator for this shift in the Staff tab.', cause: null };
  }
  if (f.chargeAfterJob && !f.taskId && !f.chargerId) {
    const total = Object.keys(s.chargers).length;
    return {
      kind: 'charger',
      tone: 'warn',
      title: 'Waiting for a free charger',
      detail: `All ${total} charger${total === 1 ? ' is' : 's are'} in use, and its battery is at ${Math.round(f.battery)}%.`,
      action: 'The fast charger (Upgrades) shortens every charge, so chargers come free sooner.',
      cause: null,
    };
  }
  const queued = f.status === 'queued' && f.waitingFor;
  const blocked = f.status === 'blocked' && f.blockedFor > patience;
  if (!queued && !blocked) return null;
  const { head, ring, depth } = headOfLine(s, f);
  const headStuck = head !== f ? stuckKind(s, head) : null;
  if (queued) {
    const zone = f.waitingFor!;
    const lockedBy = s.locks[zone];
    const holder = lockedBy ? s.forklifts[lockedBy] : undefined;
    const ahead = (s.lockQueue[zone] ?? []).filter((id) => id !== f.id && s.forklifts[id]?.waitingFor === zone);
    const mine = (s.lockQueue[zone] ?? []).indexOf(f.id);
    const before = mine < 0 ? ahead.length : ahead.filter((id) => (s.lockQueue[zone] ?? []).indexOf(id) < mine).length;
    const title = `Waiting for ${laneTitle(zone)}`;
    if (holder && headStuck && head === holder) return { title, cause: { kind: 'forklift', id: holder.id }, ...stuckAhead(s, holder, headStuck) };
    const inside = holder ? `${holder.id} is working in it, and only one forklift fits in a lane at a time.` : 'The lane is about to come free.';
    const line = before > 0 ? ` ${before} more ${before === 1 ? 'is' : 'are'} ahead of it in line.` : '';
    // a line for one door: more forklifts sent to its work than its lane takes
    const crowd = before >= 1 && zone.startsWith('dock:') && s.settings.forkliftsPerDoor !== 1;
    return {
      kind: 'lane',
      tone: 'info',
      title,
      detail: `${inside}${line}`,
      action: crowd ? 'Forklifts queue for this door: set Forklifts per door to One (Settings, Operations) to send the spare ones to other work.' : '',
      cause: holder ? { kind: 'forklift', id: holder.id } : null,
    };
  }
  // held up on the cross aisle
  const secs = Math.round(f.blockedFor);
  if (headStuck) return { title: `Held up for ${secs} s`, cause: { kind: 'forklift', id: head.id }, ...stuckAhead(s, head, headStuck) };
  if (ring) {
    return {
      kind: 'ring',
      tone: 'warn',
      title: `Held up for ${secs} s`,
      detail: `Forklifts are waiting on each other${f.junctionWait ? ` at ${junctionTitle(L, f.junctionWait.box)}` : ''}; one gives way within a few seconds.`,
      action: '',
      cause: { kind: 'forklift', id: head.id },
    };
  }
  const by = f.blockedBy ? s.forklifts[f.blockedBy] : undefined;
  if (f.junctionWait) {
    return {
      kind: 'junction',
      tone: 'info',
      title: `Giving way at ${junctionTitle(L, f.junctionWait.box)}`,
      detail: by ? `${by.id} has the right of way through it; it goes once that one is through.` : 'It goes once the junction is clear.',
      action: '',
      cause: by ? { kind: 'forklift', id: by.id } : null,
    };
  }
  return {
    kind: 'traffic',
    tone: 'info',
    title: `Held up for ${secs} s`,
    detail: by ? `Behind ${by.id}${depth > 1 && head !== by ? `, in a line led by ${head.id}` : ''}; it drives on once the way ahead clears.` : 'It drives on once the way ahead clears.',
    action: '',
    cause: by ? { kind: 'forklift', id: (depth > 1 ? head : by).id } : null,
  };
}

/**
 * Why the truck at a dock is not getting on: a forklift working its load that is itself held up (in its words), its
 * jobs held back by where they would go, or waiting for a free forklift. Null when the door is working, empty or
 * served by a conveyor crew.
 */
export function dockWait(s: GameState, dockId: string): Pick<WaitReason, 'title' | 'detail' | 'action' | 'tone' | 'cause'> | null {
  const d = s.docks[dockId];
  const t = d?.truckId ? s.trucks[d.truckId] : undefined;
  if (!d || !t || t.assignedDock !== dockId || d.conveyor === 'fitted') return null;
  if (t.status !== 'loading' && t.status !== 'unloading' && t.status !== 'waiting') return null;
  const tasks = Object.values(s.tasks).filter((k) => k.truckId === t.id);
  for (const k of tasks) {
    const f = k.status === 'active' && k.forkliftId ? s.forklifts[k.forkliftId] : undefined;
    const w = f ? forkliftWait(s, f) : null;
    if (f && w) return { title: `${f.id}, on this truck's load: ${w.title.charAt(0).toLowerCase()}${w.title.slice(1)}`, detail: w.detail, action: w.action, tone: w.tone, cause: { kind: 'forklift', id: f.id } };
  }
  const pending = tasks.filter((k) => k.status === 'pending');
  // its jobs wait in the list for a lane that has all the forklifts it takes, or is shut by a breakdown
  const lane = pending.find((k) => k.heldBy);
  if (lane?.heldBy) {
    const holderId = s.locks[lane.heldBy];
    const holder = holderId ? s.forklifts[holderId] : undefined;
    const broken = !!holder && holder.brokenUntil > s.time;
    const card = broken && s.events.some((e) => !e.resolved && e.kind === 'forkliftBreakdown' && e.data.forkliftId === holder.id);
    const conveyor = lane.heldBy === 'sort' && !d.conveyor && t.direction === 'inbound';
    return {
      title: `Waiting for ${laneTitle(lane.heldBy)}`,
      detail: `${lane.blockedReason}.`,
      action: card
        ? `Repair ${holder.id} now from its breakdown card ($${FORKLIFT_REPAIR.cost}) to open it sooner.`
        : conveyor
          ? `A conveyor at Dock ${d.number} (its panel) would take this door's deliveries to the sort lanes without a forklift.`
          : '',
      tone: broken ? 'warn' : 'info',
      cause: holder ? { kind: 'forklift', id: holder.id } : null,
    };
  }
  const held = pending.find((k) => k.blockedReason);
  if (held) return { title: "This truck's load is held up", detail: `${held.blockedReason}.`, action: '', tone: 'warn', cause: null };
  if (pending.length && !tasks.some((k) => k.status === 'active')) {
    const fleet = Object.values(s.forklifts);
    const free = fleet.filter((f) => !f.taskId && f.brokenUntil <= s.time && crewed(s, f)).length;
    return {
      title: 'Waiting for a forklift',
      detail: free ? `${free} forklift${free === 1 ? ' is' : 's are'} free and on the way to this work.` : `All ${fleet.length} forklift${fleet.length === 1 ? ' is' : 's are'} busy with other work; this truck's pallets are next in line by priority.`,
      action: free || t.priority ? '' : 'Prioritize the truck (its panel) to have its pallets taken first.',
      tone: free ? 'info' : 'warn',
      cause: null,
    };
  }
  return null;
}
