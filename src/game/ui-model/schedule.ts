/**
 * The Dock schedule page: what is coming, what can move, why not, what it costs and what it may make late.
 *
 * - The next hour and a quarter in quarter-hour slots: every truck on site, on the road and booked, each with the wait
 *   the door timeline estimates for it (systems/doorTimeline) and, for a booking that can move, the moves on offer
 *   with what each leaves before its deadline.
 * - "Spread arrivals": the plan the timeline proposes, with the waiting it is likely to save.
 * - The rest of the day by the hour: the trucks the contracts are expected to bring and the door wait the capacity
 *   forecast's queue model gives each hour (systems/dockQueue), so the player sees the rush coming before it is booked.
 *
 * Figures from the timeline and the forecast are estimates and say so; the risks they leave out are listed with them.
 * Pure: state in, a view out.
 */
import type { GameState, Truck, TruckDirection } from '../../types/game';
import { APPOINTMENTS } from '../config/appointments';
import { SHIFT_START_HOUR, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { RATE_MEAN, rateAt } from '../config/contracts';
import { siteDef } from '../config/sites';
import { carrier } from '../../data/carriers';
import { clockString, gameMinutes, hourOf } from '../../utils/format';
import { MOVE_STEPS, bookToday, checkMove, doneBy, doorsFor, freeAllowance, freeLeft, moveBlock, palletsLeft, slotOf } from '../systems/appointments';
import { doorTimeline, planSpread, type Timeline } from '../systems/doorTimeline';
import { DOOR_QUEUE, doorQueues, type QueueRisk } from '../systems/dockQueue';
import { demandOf, supplyOf } from '../systems/capacityForecast';
import { deliveryRateFactor } from '../systems/offPeak';
import type { Tone } from './describe';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

export type ScheduleStage = 'booked' | 'road' | 'yard' | 'door';

export interface ScheduleMove {
  minutes: number;
  /** "+15", "−15". */
  label: string;
  ok: boolean;
  /** What it does, or why it cannot. */
  tip: string;
}

export interface ScheduleTruck {
  id: string;
  /**
   * Why rebooking would not help this truck even where a move is allowed: an order short of stock or waiting for its
   * picks (a later slot does not bring the stock sooner), a door shut for a fault, a sorting area that cannot take more.
   */
  note: string;
  direction: TruckDirection;
  stage: ScheduleStage;
  /** Who it carries for, and its load. */
  who: string;
  pallets: number;
  /** Arrival at the gate (booked trucks and those on the road), "now" for one already here. */
  eta: string;
  /** The first booked arrival, when it has been moved. */
  firstEta: string;
  /** "+30 min", "−15 min" from its first booking, when moved. */
  moved: string;
  /** Latest it can be done by: a delivery's deadline, an order's leave-by. */
  due: string;
  /** The estimated yard wait, in words, and its tone. */
  wait: string;
  /** The same in words, for its tooltip. */
  waitLong: string;
  waitTone: Tone;
  /** Why it cannot move (empty when it can or it is not booked). */
  fixed: string;
  moves: ScheduleMove[];
  canUndo: boolean;
  /** Sort order: on site first, then by arrival. */
  order: number;
}

export interface ScheduleSlot {
  key: number;
  /** "10:15". */
  at: string;
  now: boolean;
  trucks: ScheduleTruck[];
  /** Booked arrivals of each direction against the doors that take them. */
  inbound: number;
  outbound: number;
}

export interface ScheduleBand {
  /** "14:00". */
  hour: string;
  /** Trucks expected an hour from the contracts at that hour, and the door wait the forecast gives it. */
  inbound: number;
  outbound: number;
  wait: string;
  risk: QueueRisk;
  rush: boolean;
}

/** One move of a plan, in full: its arrival now and after, its deadline (unchanged), and the time it leaves after its door time. */
export interface SpreadMove {
  id: string;
  label: string;
  from: string;
  to: string;
  due: string;
  /** Game minutes to spare after its door time at the new arrival (rounded down to five). */
  spare: number;
  /** Little to spare: legal, but a slow door or a late forklift could make it late. */
  tight: boolean;
}

export interface SpreadView {
  moves: SpreadMove[];
  /** The waiting the plan is likely to save, in words. */
  saves: string;
  before: string;
  after: string;
  free: number;
  charged: number;
  fees: number;
}

export interface ScheduleView {
  siteCode: string;
  /** Free changes left today, the day's allowance, what a charged one costs, and today's fees. */
  freeLeft: number;
  allowance: number;
  fee: number;
  feesToday: number;
  changedToday: number;
  doors: { inbound: number; outbound: number; conveyor: number };
  slots: ScheduleSlot[];
  /** The yard over the next hour, in words. */
  yard: string;
  yardTone: Tone;
  spread: SpreadView | null;
  /** The plan with charged changes too, when the free ones run out first. */
  spreadPaid: SpreadView | null;
  bands: ScheduleBand[];
  risks: string[];
}

/** An estimate for a chip: never finer than five minutes. */
export function waitShort(min: number): string {
  if (!Number.isFinite(min)) return 'no door';
  if (min < 2.5) return 'no wait';
  if (min < 7.5) return 'short wait';
  return `wait ~${Math.round(min / 5) * 5} min`;
}

/** An estimate in words: never finer than five minutes. */
export function waitWords(min: number): string {
  if (!Number.isFinite(min)) return 'no door takes it';
  if (min < 2.5) return 'no wait likely';
  if (min < 7.5) return 'likely waits a few minutes';
  return `likely waits about ${Math.round(min / 5) * 5} min`;
}

const waitTone = (min: number): Tone => (!Number.isFinite(min) || min >= 15 ? 'bad' : min >= 7.5 ? 'warn' : 'good');

const signed = (m: number) => (m > 0 ? `+${m}` : `−${Math.abs(m)}`);

function stageOf(t: Truck): ScheduleStage | null {
  if (t.status === 'scheduled' || t.status === 'delayed') return 'booked';
  if (!t.spawned) return null;
  if (t.status === 'approaching') return 'road';
  if (t.status === 'waitingAtGate' || t.status === 'queued') return 'yard';
  if (t.status === 'movingToDock' || t.status === 'docking') return 'door';
  return null;
}

function whoOf(s: GameState, t: Truck): string {
  const sh = s.shipments[t.shipmentId];
  const c = sh?.contractId ? s.contracts.active[sh.contractId]?.client : null;
  return c ?? sh?.customer ?? carrier(t.carrierId).name;
}

function truckRow(s: GameState, t: Truck, stage: ScheduleStage, tl: Timeline): ScheduleTruck {
  const e = tl.byId[t.id];
  const wait = e ? e.wait : 0;
  const a = t.appointment;
  const blocked = stage === 'booked' ? (moveBlock(s, t) ?? '') : '';
  const offered: ScheduleMove[] =
    stage === 'booked' && !blocked
      ? MOVE_STEPS.map((m) => {
          const c = checkMove(s, t, m);
          const spare = Math.max(0, Math.floor(c.spare / 5) * 5);
          const tip = c.ok ? `Arrive ${clockString(c.eta)} instead of ${clockString(t.eta)}; it must still be done by ${clockString(doneBy(s, t))}${m > 0 ? ` (about ${spare} min to spare after its door time)` : ''}` : c.reason;
          return { minutes: m, label: signed(m), ok: c.ok, tip };
        })
      : [];
  // no move it could make: one line saying why (a later move's reason first: it is the one a player looks for)
  const none = offered.length > 0 && !offered.some((m) => m.ok);
  const moves = none ? [] : offered;
  const fixed = blocked || (none ? (offered.find((m) => m.minutes > 0)?.tip ?? offered[0]!.tip) : '');
  const movedBy = a ? Math.round(gameMinutes(t.eta - a.bookedEta)) : 0;
  return {
    id: t.id,
    note: noHelp(s, t),
    direction: t.direction,
    stage,
    who: whoOf(s, t),
    pallets: palletsLeft(s, t),
    eta: stage === 'yard' || stage === 'door' ? 'here' : clockString(t.eta),
    firstEta: a ? clockString(a.bookedEta) : '',
    moved: a && movedBy ? `${signed(movedBy)} min` : '',
    due: clockString(doneBy(s, t)),
    wait: stage === 'door' ? 'to a door' : waitShort(wait),
    waitLong: stage === 'door' ? 'on its way to a door' : `Estimate: ${waitWords(wait)} for a door`,
    waitTone: stage === 'door' ? 'good' : waitTone(wait),
    fixed,
    moves,
    order: stage === 'yard' || stage === 'door' ? -1 : t.eta,
    canUndo: !!a && stage === 'booked' && !blocked && gameMinutes(a.bookedSpawnAt - s.time) >= APPOINTMENTS.noticeMinutes,
  };
}

/** A move's spare time below which it is shown as tight (game minutes after its door time). */
const TIGHT = 15;

/**
 * Why moving a truck would not help, whatever the timeline says: the rebooking moves when it arrives, not what holds
 * a door once it is there.
 */
function noHelp(s: GameState, t: Truck): string {
  const sh = s.shipments[t.shipmentId];
  if (t.direction === 'outbound' && sh && sh.short > 0) return `Short of stock (${sh.short} pallet${sh.short === 1 ? '' : 's'}): a later slot does not bring the stock sooner.`;
  const shut = Object.values(s.docks).filter((d) => d.status === 'offline');
  if (shut.length && shut.length >= doorsFor(s, t.direction)) return 'Every door it may use is shut for a fault: it waits for the repair, whenever it comes.';
  if (t.direction === 'inbound') {
    // a delivery held at its conveyor door because every sort lane is full (dockSystem's own reason)
    const backedUp = Object.values(s.trucks).some((x) => x.status === 'waiting' && x.waitCause === 'sorting');
    if (backedUp) return 'The conveyors are backed up to the sorting area: deliveries wait for it at the door, which a new slot does not change.';
  }
  return '';
}

function spreadView(s: GameState, paid: boolean): SpreadView | null {
  const p = planSpread(s, { paid });
  if (!p.moves.length) return null;
  const saved = p.before.waitTotal - p.after.waitTotal;
  const planned: Record<string, number> = {};
  return {
    moves: p.moves.map((m) => {
      const t = s.trucks[m.truckId]!;
      const c = checkMove(s, t, m.minutes, planned);
      planned[m.truckId] = m.minutes * MIN;
      const spare = Math.max(0, Math.floor(c.spare / 5) * 5);
      return { id: m.truckId, label: `${m.truckId} ${signed(m.minutes)} min`, from: clockString(t.eta), to: clockString(c.eta), due: clockString(doneBy(s, t)), spare, tight: m.minutes > 0 && c.spare < TIGHT };
    }),
    saves: `about ${Math.max(5, Math.round(saved / 5) * 5)} truck-minutes of yard waiting, if the estimate is right`,
    before: yardWords(p.before),
    after: yardWords(p.after),
    free: p.free,
    charged: p.charged,
    fees: p.fees,
  };
}

function yardWords(tl: Timeline): string {
  const waiting = tl.entries.filter((e) => e.wait >= 2.5).length;
  if (!waiting) return 'no truck likely to wait for a door';
  return `${waiting} truck${waiting === 1 ? '' : 's'} likely to wait, the longest ${waitWords(tl.waitMax).replace('likely waits ', '')}`;
}

/** The rest of the day by the hour: trucks the contracts are expected to bring and the forecast's door wait. */
function bands(s: GameState): ScheduleBand[] {
  const sup = supplyOf(s);
  const d = demandOf(s, sup);
  const out: ScheduleBand[] = [];
  const start = Math.floor(hourOf(s.time)) + 1;
  const clients = Object.values(s.contracts.active).filter((c) => c.status === 'active');
  for (let k = 0; k < APPOINTMENTS.bandHours; k++) {
    const h = (start + k) % 24;
    const f = rateAt(h + 0.5) / RATE_MEAN;
    // deliveries an hour: a client on off-peak deliveries sends none in the rush and a little more at other hours
    const inPerHour = clients.reduce((a, c) => a + (c.terms.inPerDay * deliveryRateFactor(!!c.terms.offPeak, h + 0.5, RATE_MEAN)) / 24, 0);
    const q = doorQueues(
      { inOnly: sup.conveyorDoors + sup.inForkliftDoors - sup.bothDoors, outOnly: sup.outDoors - sup.bothDoors, both: sup.bothDoors },
      { trucksPerHour: inPerHour, minutesPerTruck: d.inTrucks > 0 ? (d.inDockMinutes / d.inTrucks) * DOOR_QUEUE.inScale : 0 },
      { trucksPerHour: (d.outTrucks * f) / 24, minutesPerTruck: d.outTrucks > 0 ? (d.outDockMinutes / d.outTrucks) * DOOR_QUEUE.outScale : 0 },
      DOOR_QUEUE,
    );
    let worst: (typeof q)[number] | null = null;
    for (const x of q) if (!worst || x.waitMinutes > worst.waitMinutes) worst = x;
    out.push({
      hour: `${String(h).padStart(2, '0')}:00`,
      inbound: Math.round(inPerHour * 10) / 10,
      outbound: Math.round(((d.outTrucks * f) / 24) * 10) / 10,
      wait: worst ? waitWords(worst.waitMinutes) : 'no trucks expected',
      risk: worst?.risk ?? 'low',
      rush: rateAt(h + 0.5) > 1,
    });
  }
  return out;
}

/** Waits from which booked trucks are worth a line in Needs attention (game minutes, the timeline's estimate). */
const BUNCHED_WAIT = 10;

/**
 * Booked trucks the door timeline expects to wait BUNCHED_WAIT or more for a door, when the Dock schedule could spread
 * them with today's free changes: a line for Needs attention (null when there is nothing to do about it there).
 */
export function bunchedArrivals(s: GameState): { title: string; detail: string } | null {
  if (s.tutorial.active || !Object.values(s.trucks).some((t) => t.status === 'scheduled')) return null;
  // only while the yard is already backing up (two trucks or more waiting for a door): where the multi-day suite
  // measured the spread helping, by keeping trucks off the public road; at a calm yard it has nothing to offer
  const waiting = Object.values(s.trucks).filter((t) => t.spawned && (t.status === 'waitingAtGate' || t.status === 'queued' || (t.status === 'approaching' && t.speed < 0.4))).length;
  if (waiting < 2) return null;
  const tl = doorTimeline(s);
  const waits = tl.entries.filter((e) => e.booked && Number.isFinite(e.wait) && e.wait >= BUNCHED_WAIT);
  if (!waits.length) return null;
  const plan = planSpread(s);
  if (!plan.moves.length) return null;
  const n = waits.length;
  const longest = Math.max(...waits.map((e) => e.wait));
  return {
    title: n === 1 ? 'A booked truck is likely to queue for a door' : `${n} booked trucks are likely to queue for a door`,
    detail: `Estimate: the longest ${waitWords(longest).replace('likely waits ', '')}. The Dock schedule can move ${plan.moves.length} arrival${plan.moves.length === 1 ? '' : 's'} with today's free changes.`,
  };
}

export function scheduleView(s: GameState): ScheduleView {
  const tl = doorTimeline(s);
  const now = slotOf(s.time);
  const slots = new Map<number, ScheduleSlot>();
  const slotAt = (key: number) => {
    let sl = slots.get(key);
    if (!sl) {
      const simAt = (key * APPOINTMENTS.step - SHIFT_START_HOUR * 60) * MIN;
      sl = { key, at: clockString(simAt), now: key === now, trucks: [], inbound: 0, outbound: 0 };
      slots.set(key, sl);
    }
    return sl;
  };
  // every slot from now to the furthest booking (at least the next hour), so empty quarter-hours show as room
  for (let k = now; k <= now + 4; k++) slotAt(k);
  for (const t of Object.values(s.trucks)) {
    const stage = stageOf(t);
    if (!stage) continue;
    const key = stage === 'booked' || stage === 'road' ? Math.max(now, slotOf(t.eta)) : now;
    const sl = slotAt(key);
    sl.trucks.push(truckRow(s, t, stage, tl));
    if (stage === 'booked' || stage === 'road') sl[t.direction]++;
  }
  for (const sl of slots.values()) sl.trucks.sort((a, b) => a.order - b.order || (a.id < b.id ? -1 : 1));
  const book = bookToday(s);
  const spread = spreadView(s, false);
  const spreadPaid = freeLeft(s) === 0 || !spread ? spreadView(s, true) : null;
  const risks = [
    'An order waits at its door until its stock is picked: a short-staffed floor or a full sorting area keeps doors longer than the estimate allows.',
    'Weather, traffic on the public road, breakdowns and door faults can make any truck late or early.',
    `Moves keep each shipment's deadline: a truck moved later has less time to be handled, so it can still be late.`,
  ];
  return {
    siteCode: siteDef(s.siteId).code,
    freeLeft: freeLeft(s),
    allowance: freeAllowance(s),
    fee: APPOINTMENTS.fee,
    feesToday: book.fees,
    changedToday: book.free + book.charged,
    doors: { inbound: doorsFor(s, 'inbound'), outbound: doorsFor(s, 'outbound'), conveyor: Object.values(s.docks).filter((d) => d.conveyor === 'fitted').length },
    slots: [...slots.values()].sort((a, b) => a.key - b.key),
    yard: yardWords(tl),
    yardTone: tl.waitMax >= 15 ? 'bad' : tl.waitMax >= 7.5 ? 'warn' : 'good',
    spread,
    spreadPaid,
    bands: bands(s),
    risks,
  };
}
