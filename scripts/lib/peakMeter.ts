/**
 * What the multi-day regression suite (scripts/peaks.ts) measures in a run, shared with tests/peaks.test.ts: reputation
 * by the day and by cause, late shipments by cause, dock occupancy and dwell, the gate queue, how long waiting jobs and
 * a docked truck's own work wait, jobs that could start yet wait 30+ game minutes, and the safety nets (invariants,
 * orphaned jobs, economy figures). Also how two runs are compared after a save and load.
 */
import type { Simulation } from '../../src/game/simulation/Simulation';
import type { Network } from '../../src/game/simulation/Network';
import { makeContext } from '../../src/game/simulation/context';
import { isDockedStatus } from '../../src/game/simulation/helpers';
import { forkliftAvailable, forkliftsPerDoor, laneClaims, laneHold, laneOf } from '../../src/game/systems/taskSystem';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../../src/game/save/saveSystem';
import { SIM_SECONDS_PER_GAME_MINUTE, TICK } from '../../src/game/config/balance';
import { clockString } from '../../src/utils/format';
import type { DelayCause, GameState, LedgerEntry, ReputationCause, Task } from '../../src/types/game';
import { checkInvariants } from '../../tests/invariants';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;
const HOUR = 60 * MIN;

export const pct = (xs: number[], p: number) => {
  if (!xs.length) return 0;
  const a = [...xs].sort((x, y) => x - y);
  return a[Math.min(a.length - 1, Math.floor((p / 100) * a.length))]!;
};
export const r1 = (x: number) => Math.round(x * 10) / 10;
export const gm = (simSeconds: number) => simSeconds / MIN;

/** The truck standing at its door that a job serves (its load or unload, or a pick going onto it). */
export function ownTruck(s: GameState, t: Task) {
  const sh = t.shipmentId ? s.shipments[t.shipmentId] : undefined;
  const id = t.truckId ?? (t.type === 'pick' ? sh?.truckId : null);
  const tr = id ? s.trucks[id] : undefined;
  return tr && isDockedStatus(tr) && tr.assignedDock ? tr : null;
}

export class Meter {
  readonly rep: { t: number; v: number }[] = [];
  readonly lateByDay: Record<string, Partial<Record<DelayCause, number>>> = {};
  /** Reputation moved per day by cause (the game's repToday, as it stood before it reset at midnight). */
  readonly repByDay: Record<string, Partial<Record<ReputationCause, number>>> = {};
  readonly dayMins: Record<string, number> = {};
  private docked = 0;
  private doorSamples = 0;
  readonly dwell: number[] = [];
  private dockedAt = new Map<string, number>();
  over3h = 0;
  gateQueueMax = 0;
  /** Game minutes from the gate to a door, per truck, by direction (the yard wait the Dock schedule tries to spread). */
  readonly yardIn: number[] = [];
  readonly yardOut: number[] = [];
  private yardSeen = new Set<string>();
  readonly waiting: number[] = [];
  readonly heldToStart: number[] = [];
  readonly ownDoorWait: number[] = [];
  private firstHeld = new Map<string, number>();
  private ownSince = new Map<string, number>();
  private feasible = new Map<string, number>();
  private starvedIds = new Set<string>();
  starved30 = 0;
  ownDoorStarved30 = 0;
  readonly starvedExamples: string[] = [];
  readonly invariants: string[] = [];
  invariantCount = 0;
  readonly orphanExamples: string[] = [];
  orphanCount = 0;
  private orphanSeen = new Map<string, number>();
  readonly economyExamples: string[] = [];
  economyCount = 0;
  private lastTotals = new Map<string, { rev: number; cost: number; pen: number }>();
  minCash = Infinity;
  /** The company's cash and each site's books when last seen, for the cash-conservation check. */
  private lastCash: number | null = null;
  private books = new Map<string, { rev: number; cost: number; pen: number; entry: LedgerEntry | undefined }>();
  /** Cash that moved with nothing in the books to say why (the largest such move, and how many). */
  unbooked = 0;
  unbookedCount = 0;

  /** Once a sim second, with the site whose clock and company figures count (the first) and every open site. */
  second(homeSim: Simulation, sims: Simulation[]): void {
    const home = homeSim.state;
    for (const sim of sims) this.site(sim);
    this.conservation(home.economy.cash, sims);
    // per day: late shipments by cause (the day's record, before it resets at midnight), lowest reputation
    const day = `d${home.day}`;
    const late: Partial<Record<DelayCause, number>> = {};
    for (const sim of sims) for (const [k, n] of Object.entries(sim.state.metrics.lateByCause ?? {})) late[k as DelayCause] = (late[k as DelayCause] ?? 0) + (n ?? 0);
    this.lateByDay[day] = late;
    this.repByDay[day] = { ...(home.metrics.repToday ?? {}) };
    this.dayMins[day] = Math.min(this.dayMins[day] ?? Infinity, home.reputation);
    if (home.time > HOUR) this.minCash = Math.min(this.minCash, home.economy.cash);
    if (Math.round(home.time) % 60 === 0) this.rep.push({ t: home.time, v: home.reputation });
    // every ten game minutes: invariants, orphans and the economy
    if (Math.round(home.time) % 60 === 0) for (const sim of sims) this.checks(sim.state);
  }

  private site(sim: Simulation): void {
    const s = sim.state;
    const now = s.time;
    // docks
    for (const d of Object.values(s.docks)) {
      if (d.status === 'offline') continue;
      this.doorSamples++;
      if (Object.values(s.trucks).some((t) => t.assignedDock === d.id && isDockedStatus(t))) this.docked++;
    }
    for (const t of Object.values(s.trucks)) {
      const key = `${s.siteId}:${t.id}`;
      if (isDockedStatus(t)) {
        if (!this.dockedAt.has(key)) this.dockedAt.set(key, t.dockedAt > 0 ? t.dockedAt : now);
        if (!this.yardSeen.has(key) && t.gateInAt > -1e8) {
          this.yardSeen.add(key);
          (t.direction === 'inbound' ? this.yardIn : this.yardOut).push(gm(Math.max(0, (t.dockedAt > 0 ? t.dockedAt : now) - t.gateInAt)));
        }
      } else if (this.dockedAt.has(key)) {
        const dwell = gm(now - this.dockedAt.get(key)!);
        this.dwell.push(dwell);
        if (dwell > 180) this.over3h++;
        this.dockedAt.delete(key);
      }
    }
    // a truck that went from its door straight off the books
    for (const [key, at] of this.dockedAt) {
      if (!key.startsWith(`${s.siteId}:`) || s.trucks[key.slice(s.siteId.length + 1)]) continue;
      this.dwell.push(gm(now - at));
      this.dockedAt.delete(key);
    }
    const queued = Object.values(s.trucks).filter((t) => t.status === 'waitingAtGate' || t.status === 'queued').length;
    this.gateQueueMax = Math.max(this.gateQueueMax, queued);
    // jobs
    const ctx = makeContext(s, [], TICK);
    const claims = laneClaims(s);
    const free = Object.values(s.forklifts).some((f) => forkliftAvailable(s, f));
    const atDock: Record<string, number> = {};
    for (const t of Object.values(s.tasks)) {
      if (t.status !== 'active') continue;
      const d = laneOf(s, t);
      if (d) atDock[d] = (atDock[d] ?? 0) + 1;
    }
    for (const t of Object.values(s.tasks)) {
      const key = `${s.siteId}:${t.id}`;
      if (t.status === 'pending') {
        if (Math.round(now) % 60 === 0) this.waiting.push(gm(now - t.createdAt));
        if (t.heldBy && !this.firstHeld.has(key)) this.firstHeld.set(key, now);
        const own = ownTruck(s, t);
        if (own && !this.ownSince.has(key)) this.ownSince.set(key, now);
        // could it start now? no lane holds it, nothing blocks it, a forklift is free and its door has room
        const lane = laneOf(s, t);
        const feasible = !t.manual && free && !t.blockedReason && !laneHold(ctx, claims, t) && !(lane && (atDock[lane] ?? 0) >= forkliftsPerDoor(s));
        if (feasible) {
          const since = this.feasible.get(key) ?? now;
          this.feasible.set(key, since);
          if (now - since >= 30 * MIN && !this.starvedIds.has(key)) {
            this.starvedIds.add(key);
            this.starved30++;
            if (own) this.ownDoorStarved30++;
            if (this.starvedExamples.length < 6) this.starvedExamples.push(`d${s.day} ${clockString(now)} ${s.siteId} ${t.type} ${t.id}${own ? ` for ${own.id} at ${own.assignedDock}` : ''} startable for 30 game min`);
          }
        } else this.feasible.delete(key);
      } else if (t.status === 'active') {
        const held = this.firstHeld.get(key);
        if (held !== undefined) this.heldToStart.push(gm(t.startedAt - held));
        const own = this.ownSince.get(key);
        if (own !== undefined) this.ownDoorWait.push(gm(t.startedAt - own));
        this.firstHeld.delete(key);
        this.ownSince.delete(key);
        this.feasible.delete(key);
      }
    }
    for (const m of [this.firstHeld, this.ownSince, this.feasible]) for (const key of m.keys()) if (key.startsWith(`${s.siteId}:`) && !s.tasks[key.slice(s.siteId.length + 1)]) m.delete(key);
  }

  /**
   * Every dollar the company's cash moves is in some site's books: revenue, running costs, fees and wages, penalties,
   * or (only in the ledger) a purchase, a goal's or a day target's reward. A move with no entry for it is counted as
   * an economy fault. (A ledger that dropped entries since the last look, past its 80, cannot be checked: skipped.)
   */
  private conservation(cash: number, sims: Simulation[]): void {
    let booked = 0;
    let checkable = true;
    for (const sim of sims) {
      const e = sim.state.economy;
      const last = this.books.get(sim.state.siteId);
      booked += e.revenueTotal - (last?.rev ?? 0) - (e.costsTotal - (last?.cost ?? 0)) - (e.penaltiesTotal - (last?.pen ?? 0));
      const from = last?.entry ? e.ledger.indexOf(last.entry) + 1 : 0;
      if (last?.entry && from === 0) checkable = false;
      for (const l of e.ledger.slice(from)) if (l.kind === 'purchase' || (l.kind === 'revenue' && /^(Goal: |Day \d+ target$)/.test(l.label))) booked += l.amount;
      this.books.set(sim.state.siteId, { rev: e.revenueTotal, cost: e.costsTotal, pen: e.penaltiesTotal, entry: e.ledger[e.ledger.length - 1] });
    }
    if (this.lastCash !== null && checkable) {
      const gap = Math.abs(cash - this.lastCash - booked);
      if (gap > 0.5) {
        this.unbookedCount++;
        this.unbooked = Math.max(this.unbooked, gap);
        this.economyCount++;
        if (this.economyExamples.length < 6) this.economyExamples.push(`cash moved ${(cash - this.lastCash).toFixed(0)}, the books ${booked.toFixed(0)}`);
      }
    }
    this.lastCash = cash;
  }

  private checks(s: GameState): void {
    const bad = checkInvariants(s);
    this.invariantCount += bad.length;
    for (const b of bad) if (this.invariants.length < 6) this.invariants.push(`d${s.day} ${clockString(s.time)} ${s.siteId}: ${b}`);
    // a job for a pallet, truck or order that has gone, still there ten game minutes later
    const now = new Set<string>();
    for (const t of Object.values(s.tasks)) {
      if (t.status !== 'pending' && t.status !== 'active') continue;
      const tr = t.truckId ? s.trucks[t.truckId] : undefined;
      const sh = t.shipmentId ? s.shipments[t.shipmentId] : undefined;
      // (an unload under way may outlive its truck: the last pallet is aboard on its way in when the truck leaves)
      const why =
        t.palletId && !s.pallets[t.palletId]
          ? 'its pallet has gone'
          : t.status === 'pending' && t.truckId && (!tr || ['leaving', 'inTransit', 'completed'].includes(tr.status)) && (t.type === 'unload' || t.type === 'load')
            ? `its truck ${t.truckId} is ${tr?.status ?? 'gone'}`
            : t.shipmentId && (!sh || sh.status === 'cancelled')
              ? `its order ${t.shipmentId} is ${sh?.status ?? 'gone'}`
              : null;
      if (!why) continue;
      const key = `${s.siteId}:${t.id}`;
      now.add(key);
      const n = (this.orphanSeen.get(key) ?? 0) + 1;
      this.orphanSeen.set(key, n);
      if (n === 2) {
        this.orphanCount++;
        if (this.orphanExamples.length < 6) this.orphanExamples.push(`d${s.day} ${clockString(s.time)} ${s.siteId} ${t.status} ${t.type} ${t.id}: ${why}`);
      }
    }
    for (const key of this.orphanSeen.keys()) if (key.startsWith(`${s.siteId}:`) && !now.has(key)) this.orphanSeen.delete(key);
    // the economy: finite, and its running totals never fall
    const e = s.economy;
    const faults: string[] = [];
    for (const [k, v] of Object.entries({ cash: e.cash, revenueTotal: e.revenueTotal, costsTotal: e.costsTotal, penaltiesTotal: e.penaltiesTotal, reputation: s.reputation })) if (!Number.isFinite(v)) faults.push(`${k} is ${v}`);
    for (const l of e.ledger) if (!Number.isFinite(l.amount)) faults.push(`ledger ${l.label} ${l.amount}`);
    const last = this.lastTotals.get(s.siteId);
    if (last) {
      if (e.revenueTotal < last.rev - 0.01) faults.push(`revenue total fell ${last.rev} → ${e.revenueTotal}`);
      if (e.costsTotal < last.cost - 0.01) faults.push(`costs total fell ${last.cost} → ${e.costsTotal}`);
      if (e.penaltiesTotal < last.pen - 0.01) faults.push(`penalties total fell ${last.pen} → ${e.penaltiesTotal}`);
    }
    if (s.reputation < 0 || s.reputation > 100) faults.push(`reputation ${s.reputation}`);
    this.lastTotals.set(s.siteId, { rev: e.revenueTotal, cost: e.costsTotal, pen: e.penaltiesTotal });
    this.economyCount += faults.length;
    for (const f of faults) if (this.economyExamples.length < 6) this.economyExamples.push(`d${s.day} ${clockString(s.time)} ${s.siteId}: ${f}`);
  }

  docks() {
    return {
      occupiedPct: this.doorSamples ? r1((this.docked / this.doorSamples) * 100) : 0,
      dwellP50: r1(pct(this.dwell, 50)),
      dwellP95: r1(pct(this.dwell, 95)),
      dwellMax: r1(Math.max(0, ...this.dwell)),
      over3h: this.over3h,
      gateQueueMax: this.gateQueueMax,
      yardInP50: r1(pct(this.yardIn, 50)),
      yardInP95: r1(pct(this.yardIn, 95)),
      yardOutP50: r1(pct(this.yardOut, 50)),
      yardOutP95: r1(pct(this.yardOut, 95)),
      yardMean: r1([...this.yardIn, ...this.yardOut].reduce((a, x) => a + x, 0) / Math.max(1, this.yardIn.length + this.yardOut.length)),
    };
  }
}

/** The largest fall of reputation within `window` sim seconds, and when it ended. */
export function worstDrop(rep: { t: number; v: number }[], window: number): { drop: number; at: string; from: number } {
  let best = { drop: 0, at: '-', from: 0 };
  for (let i = 0; i < rep.length; i++) {
    for (let j = i + 1; j < rep.length && rep[j]!.t - rep[i]!.t <= window; j++) {
      const d = rep[i]!.v - rep[j]!.v;
      if (d > best.drop) best = { drop: r1(d), at: `d${dayAt(rep[j]!.t)} ${clockString(rep[j]!.t)}`, from: rep[i]!.t };
    }
  }
  return best;
}
export const dayAt = (t: number) => Math.floor((8 * 3600 + t * 10) / 86400) + 1;

/**
 * A digest of a network's sites for comparing two runs: everything a save keeps, as loading it reads it back (a load
 * drops references a running game keeps but never uses again, such as the pallet ids of an order delivered and gone,
 * so the unbroken run is read through the same normalisation before the two are compared).
 */
export function digest(net: Network): string {
  const home = net.active.state;
  const loaded = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(home, DEFAULT_SETTINGS, net.states.filter((x) => x !== home)))));
  if (!loaded) throw new Error('the save did not load');
  // with every object's keys in order: a loaded copy may build an object in a different order
  return JSON.stringify([loaded.state, ...loaded.others], (_k, v: unknown) => (v && typeof v === 'object' && !Array.isArray(v) ? Object.fromEntries(Object.entries(v).sort(([x], [y]) => (x < y ? -1 : x > y ? 1 : 0))) : v));
}

/** The first difference between two serialised states, as a path and the two values. */
export function firstDiff(a: unknown, b: unknown, path = ''): string | null {
  if (a === b) return null;
  if (typeof a !== typeof b || a === null || b === null || typeof a !== 'object') return `${path || '(root)'}: ${JSON.stringify(a)?.slice(0, 80)} vs ${JSON.stringify(b)?.slice(0, 80)}`;
  const keys = new Set([...Object.keys(a), ...Object.keys(b as object)]);
  for (const k of [...keys].sort()) {
    const d = firstDiff((a as Record<string, unknown>)[k], (b as Record<string, unknown>)[k], `${path}.${k}`);
    if (d) return d;
  }
  return null;
}

