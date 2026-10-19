/**
 * Forklift traffic check: runs busy sites on autopilot over several seeds and
 * reports how the fleet's traffic behaves.
 *
 *  - ghosts: a forklift drove through another to break a jam, and why
 *  - stalls: the longest time a crewed forklift with work made no progress
 *  - waits: time spent queueing for a lane or held up behind traffic
 *  - overlaps: forklift bodies drawn inside one another
 *  - invariants: lane locks, pallet locations and task ownership
 *
 * and, on a second line per scenario: how deep the overlaps go and the seconds forklifts spent driving
 * through one another, the 99th percentile wait, shipments completed per game hour, how long jobs waited
 * for a forklift and how many were still waiting at the end, seconds in which one stopped forklift held up
 * two or more others, where the long stalls happened, and the share of docked-truck time spent waiting.
 * Three staged scenarios (`staged`, not in `all`): breakdowns on the cross aisle by a lane mouth, a
 * forklift held by the player beside a mouth, and a save and reload in the middle of the run.
 *
 * Usage: npm run sim:traffic -- [scenario|all|staged|everything] [seeds=6] [simMinutes=60] [verbose] [--json=<file>]
 * (a scenario name matches every scenario it starts; `=name` or `a,b,c` picks those exactly)
 */
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import { Simulation } from '../src/game/simulation/Simulation';
import { createCommands } from '../src/game/simulation/commands';
import { getLayout } from '../src/game/layout/siteLayout';
import { currentNode, forkliftsPerDoor, laneOf } from '../src/game/systems/taskSystem';
import { trafficTrace } from '../src/game/systems/forkliftSystem';
import { gateNotes } from '../src/game/systems/junctions';
import { crewed } from '../src/game/systems/staffSystem';
import { missingFor } from '../src/game/systems/contractSystem';
import { checkInvariants, footprintDepth, footprintsOverlap } from '../tests/invariants';
import { BOX_DEPTH, junctionBoxes, stretchAround } from '../src/game/systems/junctions';
import { angleDiff } from '../src/utils/math';
import { breakDown } from '../src/game/systems/eventSystem';
import { mouths } from '../src/game/pathfinding/navGraph';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import { makeContext } from '../src/game/simulation/context';
import { FORKLIFT, TICK } from '../src/game/config/balance';
import { INTERIOR } from '../src/game/layout/siteLayout';
import { writeFileSync } from 'node:fs';
import { clockString } from '../src/utils/format';
import type { Forklift, GameState, Task, UpgradeId } from '../src/types/game';
import { isDockedStatus } from '../src/game/simulation/helpers';
import type { SiteId } from '../src/game/config/sites';

const argv = ((globalThis as { process?: { argv: string[] } }).process?.argv ?? []).slice(2);
const which = argv[0] ?? 'all';
const seeds = Number(argv[1] || 6);
const minutes = Number(argv[2] || 60);
const verbose = argv.includes('verbose');
/** Break the deep overlaps and the drive-throughs down by how they happen and where (slower). */
const diag = argv.includes('diag');
const jsonOut = argv.find((a) => a.startsWith('--json='))?.slice(7);

interface Scenario {
  name: string;
  site?: SiteId;
  level?: number;
  upgrades?: UpgradeId[];
  /** Sign every contract offer that arrives (busier yard). */
  busy?: boolean;
  /** Every ten sim minutes, the forklift driving nearest a lane mouth on the cross aisle breaks down there. */
  breakdowns?: boolean;
  /** One forklift is sent by the player to hold position on the cross aisle right beside a lane mouth. */
  hold?: boolean;
  /** Halfway through, the game is saved and loaded again, and runs on from the loaded copy. */
  reload?: boolean;
  /** Auto-charge below this battery level (Settings): set high, the forklifts queue for the chargers. */
  chargeThreshold?: number;
  /** Operators a shift, set by hand: fewer than the forklifts, so some stand uncrewed and change hands at shift ends. */
  operators?: number;
}

const SCENARIOS: Scenario[] = [
  { name: 'southfield', busy: true },
  { name: 'southfield-4fl', busy: true, upgrades: ['buyForklift', 'buyForklift'] },
  { name: 'southfield-cold', busy: true, level: 3, upgrades: ['coldRoom', 'buyForklift'] },
  {
    name: 'southfield-max',
    busy: true,
    level: 3,
    upgrades: ['extraDock', 'extraDock', 'expandedStorage', 'expandedStorage', 'expandedStorage', 'fastCharger', 'coldRoom', ...Array<UpgradeId>(6).fill('buyForklift')],
  },
  { name: 'eastport', site: 'eastport', busy: true, level: 3 },
  { name: 'regional', site: 'regional', busy: true, level: 4 },
  { name: 'regional-10fl', site: 'regional', busy: true, level: 4, upgrades: Array<UpgradeId>(6).fill('buyForklift') },
  { name: 'staged-breakdowns', busy: true, upgrades: ['buyForklift', 'buyForklift'], breakdowns: true },
  { name: 'staged-held-by-mouth', busy: true, upgrades: ['buyForklift', 'buyForklift'], hold: true },
  { name: 'staged-reload', busy: true, upgrades: ['buyForklift', 'buyForklift'], reload: true },
  { name: 'staged-chargers', busy: true, upgrades: ['buyForklift', 'buyForklift'], chargeThreshold: 60 },
  { name: 'staged-crew', busy: true, upgrades: ['buyForklift', 'buyForklift'], operators: 2 },
];
const STAGED = (sc: Scenario) => !!(sc.breakdowns || sc.hold || sc.reload || sc.chargeThreshold || sc.operators);

function build(sc: Scenario, seed: number): Simulation {
  let state: GameState;
  if (sc.site) {
    const base = createInitialState({ tutorial: false, seed });
    state = createSiteState(sc.site, { seed, time: 0, tick: 0, day: 1, cash: 200000, reputation: 80, progress: { ...base.progress, level: sc.level ?? 4 } });
  } else state = createInitialState({ tutorial: false, seed });
  const sim = new Simulation(state);
  const cmd = createCommands(sim);
  if (sc.level && sc.level > sim.state.progress.level) sim.state.progress.level = sc.level;
  for (const u of sc.upgrades ?? []) {
    sim.state.economy.cash += 60000;
    const r = cmd.purchaseUpgrade(u);
    if (!r.ok) console.log(`  ${sc.name}: ${u} not bought: ${r.message}`);
  }
  if (sc.chargeThreshold) cmd.setChargeThreshold(sc.chargeThreshold);
  if (sc.operators !== undefined) {
    cmd.setAutoCrew(false);
    for (const sh of ['day', 'evening', 'night'] as const) cmd.setStaffCount(sh, 'operator', sc.operators);
  }
  return sim;
}

interface Ghost {
  t: number;
  why: string;
  where: string;
  f: string;
  o: string;
  note: string;
}

function zoneOf(s: GameState, f: Forklift): string {
  const L = getLayout(s);
  return L.nodes[currentNode(L, f)]?.zone ?? '?';
}

function describe(s: GameState, f: Forklift): string {
  const st = f.steps[f.stepIndex];
  const bits = [`${f.id} ${f.status} in ${zoneOf(s, f)} at (${f.x.toFixed(1)}, ${f.z.toFixed(1)}) h=${f.heading.toFixed(2)}`, `op=${st?.op ?? 'none'}`];
  if (st?.op === 'drive') {
    const i = f.stepProgress === 0.5 ? 0 : Math.floor(f.stepProgress);
    bits.push(`next ${st.path.slice(i, i + 3).map((p) => `(${p.x.toFixed(1)},${p.z.toFixed(1)})`).join(' ')}`);
  }
  if (!crewed(s, f)) bits.push('UNCREWED');
  if (f.brokenUntil > s.time) bits.push('broken');
  if (f.parkedAt) bits.push(`parkedAt=${f.parkedAt}`);
  if (f.chargerId) bits.push(`charger=${f.chargerId}`);
  if (f.waitingFor) bits.push(`waitingFor=${f.waitingFor}`);
  if (f.locks.length) bits.push(`locks=${f.locks.join('+')}`);
  if (f.taskId) bits.push(`task=${f.taskId}`);
  if (f.blockedBy) bits.push(`blockedBy=${f.blockedBy}`);
  if (f.junctions?.length) bits.push(`boxes=${f.junctions.map((h) => `${h.box}:${h.cells}/${h.dir}${h.entered ? '' : '?'}`).join('+')}`);
  if (f.junctionWait) bits.push(`boxWait=${f.junctionWait.box}`);
  if (f.blockedBy && gateNotes.get(f)) bits.push(`[gate: ${gateNotes.get(f)}]`);
  return bits.join(' ');
}

/** Follow the line of forklifts in front of `f` (starting at `o`) to whatever holds it up. */
function rootOf(s: GameState, f: Forklift, o: Forklift): { r: Forklift; cycle: boolean } {
  const seen = new Set([f.id]);
  let cur = o;
  for (let k = 0; k < 16; k++) {
    if (seen.has(cur.id)) return { r: cur, cycle: true };
    seen.add(cur.id);
    const op = cur.steps[cur.stepIndex]?.op;
    if (op === 'drive' && cur.speed < 0.05 && cur.blockedBy && s.forklifts[cur.blockedBy]) {
      cur = s.forklifts[cur.blockedBy]!;
      continue;
    }
    if (op === 'acquire' && cur.waitingFor && s.locks[cur.waitingFor] && s.forklifts[s.locks[cur.waitingFor]!]) {
      const h = s.forklifts[s.locks[cur.waitingFor]!]!;
      if (seen.has(h.id)) return { r: cur, cycle: true };
    }
    return { r: cur, cycle: false };
  }
  return { r: cur, cycle: true };
}

function place(s: GameState, f: Forklift): string {
  const L = getLayout(s);
  const z = zoneOf(s, f);
  if (z !== 'main') return z;
  if (f.parked > 0.01) return 'parked off the aisle';
  const inMouth = Object.values(L.nodes).some((n) => n.zone !== 'main' && n.entry && Math.abs(L.nodes[n.entry]!.x - f.x) < 1.2 + 1.5);
  return inMouth ? 'aisle by a mouth' : 'aisle';
}

function rootKind(s: GameState, f: Forklift, o: Forklift): string {
  const { r, cycle } = rootOf(s, f, o);
  if (cycle) return `cycle (${place(s, r)})`;
  const op = r.steps[r.stepIndex]?.op;
  if (!crewed(s, r)) return `uncrewed ${place(s, r)}`;
  if (r.brokenUntil > s.time) return `broken ${place(s, r)}`;
  if (!r.steps.length) return `idle ${place(s, r)}`;
  if (op === 'acquire') return `queued ${place(s, r)}`;
  return `${op} ${place(s, r)}`;
}

/** Where a forklift is on the plan: a junction box, the stretch of cross aisle between two boxes, a lane, a bay. */
function spotOf(s: GameState, f: Forklift): string {
  if (f.parked > 0.01) return f.chargerId ? 'charger bay' : 'parking bay';
  if (Math.abs(f.z - INTERIOR.crossZ) > BOX_DEPTH) return zoneOf(s, f);
  const L = getLayout(s);
  const b = junctionBoxes(L).find((x) => f.x >= x.x0 && f.x <= x.x1);
  if (b) return b.id;
  const st = stretchAround(L, f.x);
  return `${Number.isFinite(st.x0) ? st.x0.toFixed(1) : 'W'}~${Number.isFinite(st.x1) ? st.x1.toFixed(1) : 'E'}`;
}

/** The kind of place `spotOf` names. */
function placeKind(spot: string): string {
  return spot.startsWith('J') ? 'in a junction' : spot.includes('~') ? 'between junctions' : spot.includes('bay') ? `in a ${spot}` : 'in a lane';
}

interface Pose {
  x: number;
  z: number;
  h: number;
}

/** Turning (on the spot or round a corner), driving straight, or standing, from its pose a sample ago. */
function motionOf(f: Forklift, prev: Pose | undefined): 'turning' | 'driving' | 'standing' {
  if (!prev) return f.speed > 0.05 ? 'driving' : 'standing';
  if (Math.abs(angleDiff(prev.h, f.heading)) > 0.02) return 'turning';
  return Math.hypot(f.x - prev.x, f.z - prev.z) > 0.01 ? 'driving' : 'standing';
}

/** What a standing forklift is doing there. */
function standingAs(s: GameState, f: Forklift): string {
  const op = f.steps[f.stepIndex]?.op;
  if (f.brokenUntil > s.time) return 'broken down';
  if (!crewed(s, f)) return 'uncrewed';
  if (!op) return f.chargerId ? 'plugged in' : 'idle';
  if (op === 'acquire') return 'queueing for a lane';
  if (op === 'drive') return 'held up';
  return `at work (${op})`;
}

/** How two forklifts came to be inside one another: who moves, how, and where. */
function mechanism(s: GameState, a: Forklift, b: Forklift, pa: Pose | undefined, pb: Pose | undefined): string {
  const ma = motionOf(a, pa);
  const mb = motionOf(b, pb);
  if (ma === 'standing' && mb === 'standing') return `both standing: ${[standingAs(s, a), standingAs(s, b)].sort().join(' / ')}`;
  if (ma === 'turning' || mb === 'turning') {
    const t = ma === 'turning' ? a : b;
    const o = t === a ? b : a;
    return `turning ${placeKind(spotOf(s, t))}, into one ${motionOf(o, o === a ? pa : pb) === 'standing' ? standingAs(s, o) : 'moving'}`;
  }
  if (ma === 'driving' && mb === 'driving') {
    const c = Math.cos(a.heading - b.heading);
    return `${c > 0.7 ? 'following' : c < -0.7 ? 'oncoming' : 'crossing'} ${placeKind(spotOf(s, a))}`;
  }
  const st = ma === 'standing' ? a : b;
  return `driving into one ${standingAs(s, st)} ${placeKind(spotOf(s, st))}`;
}

/** The kind of wait from `a` to `b` in a ring: for the lane `b` holds, at a junction, to turn round, behind it. */
function edgeKind(s: GameState, a: Forklift, b: Forklift): string {
  if (a.waitingFor && s.locks[a.waitingFor] === b.id) return 'lane';
  const st = a.steps[a.stepIndex];
  if (st?.op === 'advance') return 'bay';
  if (a.junctionWait) return 'junction';
  if (st?.op === 'drive') {
    const i = a.stepProgress === 0.5 ? 0 : Math.floor(a.stepProgress);
    const p = st.path[Math.min(i, st.path.length - 1)]!;
    if (Math.hypot(p.x - a.x, p.z - a.z) > 0.04 && Math.abs(angleDiff(a.heading, Math.atan2(p.z - a.z, p.x - a.x))) > 0.85) return 'turn';
  }
  return 'behind';
}

interface Result {
  /** (diag) Deep-overlap samples by how they happen; deep-overlap episodes by how they began; rings by the waits in them; drive-throughs by where. */
  mech: Record<string, number>;
  onsets: Record<string, number>;
  rings: Record<string, number>;
  ringNotes: Record<string, string[]>;
  mechNotes: Record<string, string[]>;
  ghostSpots: Record<string, number>;
  ghosts: Ghost[];
  moves: number;
  hours: number;
  stalls: { secs: number; what: string }[];
  waits: number[];
  overlaps: number;
  overlapNotes: string[];
  overlapKinds: Record<string, number>;
  violations: string[];
  tickMs: number;
  /** Overlap samples with the bodies more than 0.3 m inside one another, and the deepest seen (m). */
  overlapDeep: number;
  overlapMax: number;
  deepKinds: Record<string, number>;
  /** Overlap samples in the seconds after a drive-through while the two come apart (counted with the drive-throughs). */
  ghostTail: number;
  deepNotes: string[];
  /** Seconds spent driving through another forklift to break a jam (summed over forklifts). */
  ghostSecs: number;
  shipments: number;
  /** Seconds each job waited for a forklift (created to started), and jobs still waiting 10+ game minutes at the end. */
  jobWaits: number[];
  unserved: number;
  /** Seconds in which one stopped forklift (broken down, without a driver, idle, holding) held up two or more others. */
  multiBlock: number;
  /** Seconds of stalls of 10 s or more, by where the stalled forklift stood. */
  stallPlaces: Record<string, number>;
  /** Docked-truck seconds, and those the truck spent waiting (for stock or a forklift). */
  dockedSecs: number;
  dockWaitSecs: number;
  /** Job-seconds spent in the list, by why each job was not started (see pendingCause), sampled each second. */
  pendingBy: Record<string, number>;
  /** Job-seconds held back for a lane (Task.heldBy), by the lane. */
  heldByLane: Record<string, number>;
  /** Seconds in the list of every job that started (created to started), and of those still in the list at the end (censored). */
  listDone: number[];
  listOpen: number[];
  /** Seconds each job spent held back for a lane, for jobs that were held at all: started, and still in the list at the end. */
  heldDone: number[];
  heldOpen: number[];
  /** Jobs still in the list 10+ game minutes at the end, by why they wait and by type. */
  unservedBy: Record<string, number>;
  unservedType: Record<string, number>;
  /** The oldest job in the list at each door, inbound (unloads) and outbound (loads, picks for it), the worst seen (s). */
  oldestIn: Record<string, number>;
  oldestOut: Record<string, number>;
  /** Seconds each truck stood docked at a door (to leaving it). */
  dwell: number[];
  /** Shipments finished, and those late (or short). */
  done: number;
  late: number;
  /** Forklift-seconds by what the forklift was doing (working, charging, broken down, uncrewed, idle, the player's). */
  fleet: Record<string, number>;
  /** Sort-lane pallet-seconds and sort-lane capacity-seconds (occupancy share). */
  sortUsed: number;
  sortCap: number;
  /** Lane-claim samples (lanes with a claim at a time) and how many had LANE_ADMIT (2) or more. */
  claimSamples: number;
  claimFull: number;
  /** Jobs that waited 30+ game minutes (180 s) in the list with nothing in their way: no forklift came. */
  starved: number;
  /** The job that waited longest in the list: seconds, what it was and why it waited (the causes seen, in seconds). */
  longestJob: { secs: number; what: string; causes: Record<string, number> } | null;
}

/** Forklifts working each door's lane (as the dispatcher counts them for forkliftsPerDoor). */
function doorLoad(s: GameState): Record<string, number> {
  const out: Record<string, number> = {};
  for (const t of Object.values(s.tasks)) {
    if (t.status !== 'active') continue;
    const d = laneOf(s, t);
    if (d) out[d] = (out[d] ?? 0) + 1;
  }
  return out;
}

/**
 * Why a job in the list has not started: held back for a full or shut lane, blocked (nowhere to put it, dock offline),
 * its door already has the forklifts it takes, its truck is not at the door, or it is waiting for a forklift.
 */
function pendingCause(s: GameState, t: Task, atDoor: Record<string, number>): string {
  if (t.heldBy) return /shut/.test(t.blockedReason) ? 'lane shut (breakdown)' : t.heldBy === 'sort' ? 'held: sorting area full' : 'held: lane full';
  if (t.blockedReason) {
    if (/offline/i.test(t.blockedReason)) return 'dock offline';
    if (/staging/i.test(t.blockedReason)) return 'staging lanes full';
    if (/storage/i.test(t.blockedReason)) return 'storage full';
    if (/occupied/i.test(t.blockedReason)) return 'destination occupied';
    return 'blocked: other';
  }
  const lane = laneOf(s, t);
  if (lane && (atDoor[lane] ?? 0) >= forkliftsPerDoor(s)) return 'door has its forklifts';
  if ((t.type === 'load' || t.type === 'unload') && !(t.truckId && s.trucks[t.truckId] && isDockedStatus(s.trucks[t.truckId]!))) return 'truck not at door';
  return 'waiting for a forklift';
}

/** What a forklift is doing, for the fleet breakdown. */
function fleetState(s: GameState, f: Forklift): string {
  if (f.brokenUntil > s.time) return 'broken down';
  if (f.manual) return 'player order';
  if (!crewed(s, f)) return 'uncrewed';
  const op = f.steps[f.stepIndex]?.op;
  if (f.chargerId || op === 'charge') return 'charging';
  if (f.taskId) return 'working';
  if (f.steps.length) return 'parking';
  return f.parked > 0.01 ? 'idle in a bay' : 'idle on the floor';
}

/** Once a second: the job list by why each job waits, held times, the oldest job at each door, docked trucks, the fleet. */
function sampleBacklog(
  s: GameState,
  res: Result,
  heldSecs: Map<string, number>,
  freeSecs: Map<string, number>,
  starved: Set<string>,
  seen: Map<string, Task>,
  dockedSince: Map<string, number>,
  causesOf: Map<string, Record<string, number>>,
): void {
  const atDoor = doorLoad(s);
  const note = (t: Task, secs: number) => {
    if (res.longestJob && res.longestJob.secs >= secs) return;
    const sh = t.shipmentId ? s.shipments[t.shipmentId] : undefined;
    res.longestJob = { secs, what: `${t.id} ${t.type}${t.truckId ? ` for ${t.truckId}` : ''}${sh ? ` (${sh.id}${sh.collection ? ', collection' : ''})` : ''} lane ${laneOf(s, t) ?? '-'} priority ${t.priority}`, causes: { ...(causesOf.get(t.id) ?? {}) } };
  };
  const live = new Set<string>();
  for (const t of Object.values(s.tasks)) {
    if (t.status === 'active' && seen.has(t.id)) {
      // started since the last sample: its time in the list and held
      seen.delete(t.id);
      res.listDone.push(t.startedAt - t.createdAt);
      note(t, t.startedAt - t.createdAt);
      causesOf.delete(t.id);
      if (heldSecs.has(t.id)) res.heldDone.push(heldSecs.get(t.id)!);
      heldSecs.delete(t.id);
      freeSecs.delete(t.id);
      continue;
    }
    if (t.status !== 'pending') continue;
    live.add(t.id);
    seen.set(t.id, t);
    const c = pendingCause(s, t, atDoor);
    res.pendingBy[c] = (res.pendingBy[c] ?? 0) + 1;
    const cs = causesOf.get(t.id) ?? {};
    const key = t.heldBy ? `${c} (${t.heldBy})` : c;
    cs[key] = (cs[key] ?? 0) + 1;
    causesOf.set(t.id, cs);
    note(t, s.time - t.createdAt);
    if (t.heldBy) {
      heldSecs.set(t.id, (heldSecs.get(t.id) ?? 0) + 1);
      res.heldByLane[t.heldBy] = (res.heldByLane[t.heldBy] ?? 0) + 1;
    }
    if (c === 'waiting for a forklift') {
      const n = (freeSecs.get(t.id) ?? 0) + 1;
      freeSecs.set(t.id, n);
      if (n >= 180) starved.add(t.id);
    }
    const age = s.time - t.createdAt;
    const dock = t.type === 'unload' ? t.dockId : laneOf(s, t);
    if (dock) {
      const book = t.type === 'unload' ? res.oldestIn : res.oldestOut;
      book[dock] = Math.max(book[dock] ?? 0, age);
    }
  }
  // jobs gone from the list without starting (cancelled: the truck left, the pallet went): forget them
  for (const id of [...seen.keys()]) {
    if (live.has(id)) continue;
    if (!s.tasks[id]) {
      seen.delete(id);
      heldSecs.delete(id);
      freeSecs.delete(id);
    }
  }
  for (const t of Object.values(s.trucks)) {
    const docked = !!t.assignedDock && ['loading', 'unloading', 'waiting'].includes(t.status);
    if (docked && !dockedSince.has(t.id)) dockedSince.set(t.id, s.time);
    if (!docked && dockedSince.has(t.id)) {
      res.dwell.push(s.time - dockedSince.get(t.id)!);
      dockedSince.delete(t.id);
    }
  }
  for (const id of [...dockedSince.keys()]) if (!s.trucks[id]) dockedSince.delete(id);
  for (const f of Object.values(s.forklifts)) {
    const k = fleetState(s, f);
    res.fleet[k] = (res.fleet[k] ?? 0) + 1;
  }
  const L = getLayout(s);
  res.sortCap += L.sortSlotIds.length;
  for (const id of L.sortSlotIds) if (s.slots[id]?.palletId) res.sortUsed += 1;
  const claims: Record<string, number> = {};
  for (const [z, id] of Object.entries(s.locks)) if (s.forklifts[id]) claims[z] = 1;
  for (const f of Object.values(s.forklifts)) {
    const out: string[] = [];
    for (let k = f.stepIndex; k < f.steps.length; k++) {
      const st = f.steps[k]!;
      if (st.op === 'acquire' && !f.locks.includes(st.zone) && !out.includes(st.zone)) out.push(st.zone);
    }
    for (const z of out) claims[z] = (claims[z] ?? 0) + 1;
  }
  for (const n of Object.values(claims)) {
    res.claimSamples++;
    if (n >= 2) res.claimFull++;
  }
}

function runOne(sc: Scenario, seed: number): Result {
  let sim = build(sc, seed);
  let cmd = createCommands(sim);
  const s = () => sim.state;
  const res: Result = {
    mech: {},
    onsets: {},
    rings: {},
    ringNotes: {},
    mechNotes: {},
    ghostSpots: {},
    ghosts: [],
    moves: 0,
    hours: 0,
    stalls: [],
    waits: [],
    overlaps: 0,
    overlapNotes: [],
    overlapKinds: {},
    violations: [],
    tickMs: 0,
    overlapDeep: 0,
    overlapMax: 0,
    deepKinds: {},
    ghostTail: 0,
    deepNotes: [],
    ghostSecs: 0,
    shipments: 0,
    jobWaits: [],
    unserved: 0,
    multiBlock: 0,
    stallPlaces: {},
    dockedSecs: 0,
    dockWaitSecs: 0,
    pendingBy: {},
    heldByLane: {},
    listDone: [],
    listOpen: [],
    heldDone: [],
    heldOpen: [],
    unservedBy: {},
    unservedType: {},
    oldestIn: {},
    oldestOut: {},
    dwell: [],
    done: 0,
    late: 0,
    fleet: {},
    sortUsed: 0,
    sortCap: 0,
    claimSamples: 0,
    claimFull: 0,
    starved: 0,
    longestJob: null,
  };
  const causesOf = new Map<string, Record<string, number>>();
  /** per job in the list: seconds held back for a lane, and seconds waiting with nothing in its way */
  const heldSecs = new Map<string, number>();
  const freeSecs = new Map<string, number>();
  const starvedIds = new Set<string>();
  const seenTasks = new Map<string, Task>();
  const dockedSince = new Map<string, number>();
  let lastDone = s().metrics.completedToday;
  let lastLate = s().metrics.lateToday;
  const shipped0 = s().progress.shipmentsCompleted;
  let held = '';
  const started = new Set<string>();
  const mouthXs = mouths(getLayout(s())).map((m) => m.x);
  trafficTrace.ghost = (f, o, label) => {
    const [why, chain = ''] = label.split(' [');
    const ids = chain.replace(']', '').split('→').filter(Boolean);
    const seen = new Set<string>();
    const members = ids.filter((id) => !seen.has(id) && seen.add(id)).map((id) => s().forklifts[id]).filter((x): x is Forklift => !!x);
    const note = `[${chain}\n        ${members.map((m) => describe(s(), m)).join('\n        ')}`;
    if (diag) {
      // the waits round the ring (or along the line, when it is not one), and where the one driving through stands
      const edges: string[] = [];
      for (let k = 0; k + 1 < ids.length; k++) {
        const a = s().forklifts[ids[k]!];
        const b = s().forklifts[ids[k + 1]!];
        if (a && b) edges.push(edgeKind(s(), a, b));
      }
      const shape = `${(why ?? '').split(' ')[0]} ${[...edges].sort().join('+')}`;
      res.rings[shape] = (res.rings[shape] ?? 0) + 1;
      const ex = (res.ringNotes[shape] ??= []);
      if (ex.length < 3) ex.push(`${clockString(s().time)} at ${spotOf(s(), f)} ${note}`);
      const sp = spotOf(s(), f);
      res.ghostSpots[sp] = (res.ghostSpots[sp] ?? 0) + 1;
    }
    res.ghosts.push({ t: s().time, why: `${why}: ${rootKind(s(), f, o)}`, where: `${zoneOf(s(), f)}→${zoneOf(s(), o)}`, f: f.id, o: o.id, note });
  };
  const progress = new Map<string, { key: string; since: number; what: string }>();
  const waitStart = new Map<string, number>();
  const lastMoves = new Map<string, number>();
  const longest = new Map<string, { secs: number; what: string; since: number }>();
  /** (diag) each forklift's pose at the last overlap sample, and the pairs now deeper than 0.3 m inside one another */
  const poses = new Map<string, Pose>();
  const deepPairs = new Set<string>();
  const t0 = performance.now();
  const ticks = minutes * 60 * 30;
  for (let i = 0; i < ticks; i++) {
    if (sc.reload && i === Math.floor(ticks / 2)) {
      // save and load mid-run, and carry on from the loaded copy
      const loaded = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(sim.state, DEFAULT_SETTINGS))));
      if (!loaded) throw new Error('the save did not load');
      sim = new Simulation(loaded.state);
      cmd = createCommands(sim);
    }
    if (sc.hold && !held && i >= 30 * 60 && i % 300 === 0) {
      // a forklift free of a pallet is sent to wait on the aisle right by the second lane mouth, in the westbound lane
      // (the game picks the nearest spot it may wait at, clear of the mouth)
      const mx = mouthXs[Math.min(1, mouthXs.length - 1)]!;
      for (const f of Object.values(s().forklifts)) {
        if (f.carried) continue;
        const r = cmd.forkliftMoveTo(f.id, mx + FORKLIFT.mouthHalf + 0.4, INTERIOR.crossZ - FORKLIFT.laneOffset);
        if (r.ok) {
          held = f.id;
          if (seed === 1000) console.log(`  ${sc.name}: ${r.message}`);
          break;
        }
      }
    }
    if (sc.breakdowns && i > 0 && i % (30 * 600) === 0) {
      // the forklift driving on the cross aisle nearest a lane mouth breaks down where it is
      const near = (f: Forklift) => Math.min(...mouthXs.map((x) => Math.abs(x - f.x)));
      const cand = Object.values(s().forklifts)
        .filter((f) => f.brokenUntil <= s().time && !f.carried && f.speed > 0.3 && Math.abs(f.z - INTERIOR.crossZ) < 1.3)
        .sort((a, b) => near(a) - near(b) || (a.id < b.id ? -1 : 1));
      if (cand[0]) breakDown(makeContext(s(), sim.effects, TICK), cand[0], 90);
    }
    sim.tick();
    if (i % 60 === 0) sim.drainEffects();
    for (const f of Object.values(s().forklifts)) if (s().time < f.ghostUntil) res.ghostSecs += 1 / 30;
    if (i % 30 === 0) {
      for (const t of Object.values(s().tasks)) {
        if (t.status === 'active' && !started.has(t.id)) {
          started.add(t.id);
          res.jobWaits.push(t.startedAt - t.createdAt);
        }
      }
      // one stopped forklift that will not move off by itself, holding up two or more
      const roots: Record<string, number> = {};
      for (const f of Object.values(s().forklifts)) {
        if (f.status !== 'blocked' || !f.blockedBy || !s().forklifts[f.blockedBy]) continue;
        const { r, cycle } = rootOf(s(), f, s().forklifts[f.blockedBy]!);
        if (cycle) continue;
        const still = r.brokenUntil > s().time || !crewed(s(), r) || !r.steps.length || r.steps[r.stepIndex]?.op === 'hold';
        if (still) roots[r.id] = (roots[r.id] ?? 0) + 1;
      }
      for (const n of Object.values(roots)) if (n >= 2) res.multiBlock += 1;
      for (const d of Object.values(s().docks)) {
        const t = d.truckId ? s().trucks[d.truckId] : undefined;
        if (!t || t.assignedDock !== d.id || !['loading', 'unloading', 'waiting'].includes(t.status)) continue;
        res.dockedSecs += 1;
        if (t.status === 'waiting') res.dockWaitSecs += 1;
      }
      sampleBacklog(s(), res, heldSecs, freeSecs, starvedIds, seenTasks, dockedSince, causesOf);
      const m = s().metrics;
      res.done += m.completedToday >= lastDone ? m.completedToday - lastDone : m.completedToday;
      res.late += m.lateToday >= lastLate ? m.lateToday - lastLate : m.lateToday;
      lastDone = m.completedToday;
      lastLate = m.lateToday;
    }
    for (const ev of s().events) if (!ev.resolved && s().time - ev.createdAt > 4) cmd.resolveEvent(ev.id, ev.defaultOption);
    if (sc.busy && i % 900 === 0) {
      for (const o of [...s().contracts.offers]) if (!o.renewalOf && !missingFor(s(), o.skus)) cmd.acceptOffer(o.id);
    }
    for (const f of Object.values(s().forklifts)) {
      // moves: drops completed (movesToday resets each day)
      const m = lastMoves.get(f.id) ?? f.movesToday;
      res.moves += f.movesToday >= m ? f.movesToday - m : f.movesToday;
      lastMoves.set(f.id, f.movesToday);
      // waits in traffic or a lane queue
      const waiting = f.status === 'queued' || f.status === 'blocked';
      if (waiting && !waitStart.has(f.id)) waitStart.set(f.id, s().time);
      if (!waiting && waitStart.has(f.id)) {
        res.waits.push(s().time - waitStart.get(f.id)!);
        waitStart.delete(f.id);
      }
      // progress: position, step, fork, battery while charging
      const op = f.steps[f.stepIndex]?.op;
      const excused = !f.steps.length || op === 'charge' || op === 'hold' || !crewed(s(), f) || f.brokenUntil > s().time;
      const key = excused ? 'excused' : `${f.x.toFixed(1)},${f.z.toFixed(1)}|${f.stepIndex}|${f.steps.length}|${f.fork.toFixed(2)}|${f.heading.toFixed(2)}|${op === 'pick' || op === 'drop' || op === 'scan' || op === 'paperwork' ? f.stepProgress.toFixed(1) : ''}`;
      const p = progress.get(f.id);
      if (p && p.key !== key && p.key !== 'excused' && s().time - p.since >= 10) {
        const where = p.what || place(s(), f);
        res.stallPlaces[where] = (res.stallPlaces[where] ?? 0) + (s().time - p.since);
      }
      if (!p || p.key !== key) progress.set(f.id, { key, since: s().time, what: excused ? '' : place(s(), f) });
      else if (!excused) {
        const secs = s().time - p.since;
        const best = longest.get(f.id);
        if (!best || secs > best.secs) {
          // the picture 30 s into the stall (at its end the jam is already breaking up)
          const others = Object.values(s().forklifts)
            .filter((o) => o !== f)
            .map((o) => `\n        ${describe(s(), o)}`)
            .join('');
          const what = best && best.since === p.since && best.secs >= 30 ? best.what : `${clockString(s().time)} ${describe(s(), f)}${others}`;
          longest.set(f.id, { secs, what, since: p.since });
        }
      }
    }
    if (i % 3 === 0) {
      const fl = Object.values(s().forklifts);
      for (let a = 0; a < fl.length; a++) {
        for (let b = a + 1; b < fl.length; b++) {
          const fa = fl[a]!;
          const fb = fl[b]!;
          if (!footprintsOverlap(fa, fb)) {
            if (diag) deepPairs.delete(`${fa.id}|${fb.id}`);
            continue;
          }
          const ghosting = s().time < fa.ghostUntil || s().time < fb.ghostUntil;
          if (ghosting) continue;
          // still coming out of the one it drove through (it carries on until clear): part of that drive-through
          if (s().time < fa.ghostUntil + 3 || s().time < fb.ghostUntil + 3) {
            res.ghostTail++;
            continue;
          }
          res.overlaps++;
          const kind = [fa, fb].map((x) => `${x.steps[x.stepIndex]?.op ?? (x.parkedAt ? 'parked' : x.chargerId ? 'charger' : 'idle')}@${place(s(), x)}`).sort().join(' × ');
          const depth = footprintDepth(fa, fb);
          if (depth > 0.3) {
            res.overlapDeep++;
            res.deepKinds[kind] = (res.deepKinds[kind] ?? 0) + 1;
            if (diag) {
              const m = mechanism(s(), fa, fb, poses.get(fa.id), poses.get(fb.id));
              res.mech[m] = (res.mech[m] ?? 0) + 1;
              const mx = (res.mechNotes[m] ??= []);
              if (mx.length < 2 && !mx.some((n) => n.startsWith(clockString(s().time).slice(0, 3)))) mx.push(`${clockString(s().time)} depth ${depth.toFixed(2)} ${describe(s(), fa)}  ×  ${describe(s(), fb)}`);
              const key = `${fa.id}|${fb.id}`;
              if (!deepPairs.has(key)) {
                deepPairs.add(key);
                res.onsets[m] = (res.onsets[m] ?? 0) + 1;
              }
            }
            if (res.deepNotes.length < 6 && !res.deepNotes.some((n) => n.startsWith(clockString(s().time).slice(0, 4)))) res.deepNotes.push(`${clockString(s().time)} depth ${depth.toFixed(2)} ${describe(s(), fa)}  ×  ${describe(s(), fb)}`);
          }
          res.overlapMax = Math.max(res.overlapMax, depth);
          res.overlapKinds[kind] = (res.overlapKinds[kind] ?? 0) + 1;
          if (res.overlapNotes.length < 4) res.overlapNotes.push(`${clockString(s().time)} ${describe(s(), fa)}  ×  ${describe(s(), fb)}`);
        }
      }
      if (diag) for (const f of fl) poses.set(f.id, { x: f.x, z: f.z, h: f.heading });
    }
    if (i % 30 === 0) {
      for (const v of checkInvariants(s())) if (res.violations.length < 20) res.violations.push(`${clockString(s().time)} ${v}`);
    }
  }
  res.tickMs = (performance.now() - t0) / ticks;
  res.shipments = s().progress.shipmentsCompleted - shipped0;
  res.unserved = Object.values(s().tasks).filter((t) => t.status === 'pending' && s().time - t.createdAt > 60).length;
  for (const t of Object.values(s().tasks)) {
    if (t.status !== 'pending') continue;
    res.listOpen.push(s().time - t.createdAt);
    if (heldSecs.has(t.id)) res.heldOpen.push(heldSecs.get(t.id)!);
    if (s().time - t.createdAt > 60) {
      const c = pendingCause(s(), t, doorLoad(s()));
      res.unservedBy[c] = (res.unservedBy[c] ?? 0) + 1;
      res.unservedType[t.type] = (res.unservedType[t.type] ?? 0) + 1;
    }
  }
  res.starved = starvedIds.size;
  res.hours = (minutes * 60) / 360;
  res.stalls = [...longest.values()].sort((a, b) => b.secs - a.secs);
  trafficTrace.ghost = null;
  return res;
}

/** Sum a record field over the seeds, largest first. */
function sumBy(all: Result[], k: 'pendingBy' | 'heldByLane' | 'unservedBy' | 'unservedType' | 'fleet'): Record<string, number> {
  const out: Record<string, number> = {};
  for (const r of all) for (const [x, n] of Object.entries(r[k])) out[x] = (out[x] ?? 0) + n;
  return Object.fromEntries(Object.entries(out).sort((a, b) => b[1] - a[1]));
}

/** The backlog numbers: game minutes (6 s each) for times, shares in %. */
function backlogSummary(all: Result[]) {
  const gm = (x: number) => Math.round((x / 6) * 10) / 10;
  const r1 = (x: number) => Math.round(x * 10) / 10;
  const listAll = all.flatMap((r) => [...r.listDone, ...r.listOpen]);
  const heldAll = all.flatMap((r) => [...r.heldDone, ...r.heldOpen]);
  const heldOpen = all.flatMap((r) => r.heldOpen);
  const dwell = all.flatMap((r) => r.dwell);
  const pendingBy = sumBy(all, 'pendingBy');
  const total = Object.values(pendingBy).reduce((a, n) => a + n, 0);
  const secs = all.length * minutes * 60;
  const fleet = sumBy(all, 'fleet');
  const fleetTotal = Object.values(fleet).reduce((a, n) => a + n, 0);
  const heldLanes = sumBy(all, 'heldByLane');
  const worst = (k: 'oldestIn' | 'oldestOut') => {
    const out: Record<string, number> = {};
    for (const r of all) for (const [d, v] of Object.entries(r[k])) out[d] = Math.max(out[d] ?? 0, v);
    return Object.fromEntries(Object.entries(out).sort().map(([d, v]) => [d, gm(v)]));
  };
  const done = all.reduce((a, r) => a + r.done, 0);
  return {
    /** average jobs in the list at a time, and the share of that by why they wait (%) */
    listAvg: r1(total / secs),
    listShareBy: Object.fromEntries(Object.entries(pendingBy).map(([k, n]) => [k, r1((n / Math.max(1, total)) * 100)])),
    /** average jobs held back for a lane at a time, and by lane */
    heldAvg: r1(Object.values(heldLanes).reduce((a, n) => a + n, 0) / secs),
    heldByLane: Object.fromEntries(Object.entries(heldLanes).slice(0, 8).map(([k, n]) => [k, Math.round((n / secs) * 100) / 100])),
    /** game minutes in the list, every job (started, or still waiting at the end: censored, counted at its age then) */
    listP50: gm(pct(listAll, 0.5)),
    listP95: gm(pct(listAll, 0.95)),
    listP99: gm(pct(listAll, 0.99)),
    listMax: gm(Math.max(0, ...listAll)),
    /** game minutes held back for a lane, jobs ever held (started or still waiting at the end); and those still held at the end */
    heldJobs: heldAll.length,
    heldP50: gm(pct(heldAll, 0.5)),
    heldP95: gm(pct(heldAll, 0.95)),
    heldP99: gm(pct(heldAll, 0.99)),
    heldMax: gm(Math.max(0, ...heldAll)),
    heldOpenAtEnd: heldOpen.length,
    heldOpenMax: gm(Math.max(0, ...heldOpen)),
    unservedBy: sumBy(all, 'unservedBy'),
    unservedType: sumBy(all, 'unservedType'),
    starved: all.reduce((a, r) => a + r.starved, 0),
    /** the oldest job seen in the list at each door (game minutes) */
    oldestInbound: worst('oldestIn'),
    oldestOutbound: worst('oldestOut'),
    /** game minutes a truck stood docked */
    dwellP50: gm(pct(dwell, 0.5)),
    dwellP95: gm(pct(dwell, 0.95)),
    shipmentsDone: done,
    onTimePct: r1((1 - all.reduce((a, r) => a + r.late, 0) / Math.max(1, done)) * 100),
    fleetPct: Object.fromEntries(Object.entries(fleet).map(([k, n]) => [k, r1((n / Math.max(1, fleetTotal)) * 100)])),
    sortOccupancyPct: r1((all.reduce((a, r) => a + r.sortUsed, 0) / Math.max(1, all.reduce((a, r) => a + r.sortCap, 0))) * 100),
    laneClaimsFullPct: r1((all.reduce((a, r) => a + r.claimFull, 0) / Math.max(1, all.reduce((a, r) => a + r.claimSamples, 0))) * 100),
  };
}

function pct(xs: number[], q: number): number {
  if (!xs.length) return 0;
  const a = [...xs].sort((x, y) => x - y);
  return a[Math.min(a.length - 1, Math.floor(q * a.length))]!;
}

const list =
  which === 'all'
    ? SCENARIOS.filter((x) => !STAGED(x))
    : which === 'staged'
      ? SCENARIOS.filter(STAGED)
      : which === 'everything'
        ? SCENARIOS
        : which.includes(',') || which.startsWith('=')
          ? SCENARIOS.filter((x) => which.replace(/^=/, '').split(',').includes(x.name))
          : SCENARIOS.filter((x) => x.name === which || x.name.startsWith(which));
if (!list.length) {
  console.error(`No scenario ${which}. Scenarios: ${SCENARIOS.map((x) => x.name).join(', ')}`);
  (globalThis as { process?: { exit(n: number): void } }).process?.exit(1);
}
console.log(`forklift traffic: ${seeds} seeds × ${minutes} sim minutes (${((minutes * 60) / 360).toFixed(1)} game hours) per scenario`);
console.log('scenario          moves/h  ghosts  why                                   stall max   wait p50/p95   overlaps  invariants  ms/tick');
let bad = 0;
const summary: Record<string, Record<string, unknown>> = {};
for (const sc of list) {
  const all: Result[] = [];
  for (let k = 0; k < seeds; k++) all.push(runOne(sc, 1000 + k * 7919));
  const ghosts = all.flatMap((r) => r.ghosts);
  const whys: Record<string, number> = {};
  for (const g of ghosts) whys[g.why] = (whys[g.why] ?? 0) + 1;
  const wheres: Record<string, number> = {};
  for (const g of ghosts) wheres[g.where] = (wheres[g.where] ?? 0) + 1;
  const moves = all.reduce((a, r) => a + r.moves, 0);
  const hours = all.reduce((a, r) => a + r.hours, 0);
  const stall = all.flatMap((r) => r.stalls).sort((a, b) => b.secs - a.secs)[0];
  const waits = all.flatMap((r) => r.waits);
  const overlaps = all.reduce((a, r) => a + r.overlaps, 0);
  const violations = all.flatMap((r) => r.violations);
  const ms = all.reduce((a, r) => a + r.tickMs, 0) / all.length;
  bad += violations.length;
  console.log(
    [
      sc.name.padEnd(17),
      (moves / hours).toFixed(1).padStart(7),
      String(ghosts.length).padStart(7),
      ' ' + Object.entries(whys).map(([k, n]) => `${k} ${n}`).join(', ').padEnd(37),
      `${(stall?.secs ?? 0).toFixed(0)}s`.padStart(9),
      `${pct(waits, 0.5).toFixed(1)}/${pct(waits, 0.95).toFixed(1)}s`.padStart(14),
      String(overlaps).padStart(10),
      String(violations.length).padStart(11),
      ms.toFixed(3).padStart(8),
    ].join(' '),
  );
  const shipments = all.reduce((a, r) => a + r.shipments, 0);
  const jobWaits = all.flatMap((r) => r.jobWaits);
  const places: Record<string, number> = {};
  for (const r of all) for (const [k, n] of Object.entries(r.stallPlaces)) places[k] = (places[k] ?? 0) + n;
  const ext = {
    ghostSecs: all.reduce((a, r) => a + r.ghostSecs + r.ghostTail / 10, 0),
    overlapSecs: overlaps / 10,
    overlapDeepSecs: all.reduce((a, r) => a + r.overlapDeep, 0) / 10,
    overlapMax: Math.max(0, ...all.map((r) => r.overlapMax)),
    waitP99: pct(waits, 0.99),
    shipmentsPerHour: shipments / hours,
    jobWaitP95: pct(jobWaits, 0.95),
    jobWaitMax: Math.max(0, ...jobWaits),
    unserved: all.reduce((a, r) => a + r.unserved, 0),
    multiBlockSecs: all.reduce((a, r) => a + r.multiBlock, 0),
    dockWaitShare: all.reduce((a, r) => a + r.dockWaitSecs, 0) / Math.max(1, all.reduce((a, r) => a + r.dockedSecs, 0)),
    stallPlaces: Object.fromEntries(Object.entries(places).sort((a, b) => b[1] - a[1]).map(([k, n]) => [k, Math.round(n)])),
    backlog: backlogSummary(all),
  };
  const top = Object.entries(ext.stallPlaces).slice(0, 4).map(([k, n]) => `${k} ${n}s`).join(', ');
  console.log(
    `${' '.repeat(18)}through others ${ext.ghostSecs.toFixed(0)}s, overlapping ${ext.overlapSecs.toFixed(0)}s (${ext.overlapDeepSecs.toFixed(0)}s deeper than 0.3 m, deepest ${ext.overlapMax.toFixed(2)} m), wait p99 ${ext.waitP99.toFixed(1)}s, ` +
      `${ext.shipmentsPerHour.toFixed(2)} shipments/h, job wait p95/max ${ext.jobWaitP95.toFixed(0)}/${ext.jobWaitMax.toFixed(0)}s, unserved ${ext.unserved}, ` +
      `one-blocks-many ${ext.multiBlockSecs}s, docked trucks waiting ${(ext.dockWaitShare * 100).toFixed(0)}%, stalls by place: ${top || 'none'}`,
  );
  {
    const b = ext.backlog;
    const top = (o: Record<string, number>, n = 5) => Object.entries(o).slice(0, n).map(([k, v]) => `${k} ${v}`).join(', ');
    console.log(
      `${' '.repeat(18)}list avg ${b.listAvg} (${top(b.listShareBy)} %), in list p50/p95/p99/max ${b.listP50}/${b.listP95}/${b.listP99}/${b.listMax} game min, ` +
        `held avg ${b.heldAvg}, ${b.heldJobs} jobs held p50/p95/p99/max ${b.heldP50}/${b.heldP95}/${b.heldP99}/${b.heldMax} (${b.heldOpenAtEnd} still held at the end, longest ${b.heldOpenMax}), ` +
        `unserved by why: ${top(b.unservedBy)}; by type: ${top(b.unservedType)}; starved ${b.starved}; dwell p50/p95 ${b.dwellP50}/${b.dwellP95} game min; on time ${b.onTimePct}% of ${b.shipmentsDone}; ` +
        `fleet: ${top(b.fleetPct, 8)} %; sort lanes ${b.sortOccupancyPct}% full; lanes at their limit ${b.laneClaimsFullPct}% of claims`,
    );
  }
  summary[sc.name] = {
    movesPerHour: moves / hours,
    ghosts: ghosts.length,
    whys,
    stallMax: stall?.secs ?? 0,
    waitP50: pct(waits, 0.5),
    waitP95: pct(waits, 0.95),
    overlaps,
    violations: violations.length,
    msPerTick: ms,
    ...ext,
  };
  if (verbose) {
    console.log(`    ghost places: ${Object.entries(wheres).sort((a, b) => b[1] - a[1]).map(([k, n]) => `${k} ${n}`).join(', ')}`);
    for (const g of ghosts.slice(0, 8)) console.log(`    ghost ${clockString(g.t)} [${g.why}] ${g.note}`);
    if (stall) console.log(`    longest stall ${stall.secs.toFixed(0)}s: ${stall.what}`);
    const ljAt = all
      .map((r, k) => ({ j: r.longestJob, seed: 1000 + k * 7919 }))
      .filter((x) => !!x.j)
      .sort((a, b) => b.j!.secs - a.j!.secs)[0];
    const lj = ljAt?.j;
    if (lj) console.log(`    longest in the list ${(lj.secs / 6).toFixed(0)} game min (seed ${ljAt.seed}): ${lj.what}; waiting for: ${Object.entries(lj.causes).sort((a, b) => b[1] - a[1]).map(([k, n]) => `${k} ${n}s`).join(', ')}`);
    const kinds: Record<string, number> = {};
    for (const r of all) for (const [k, n] of Object.entries(r.overlapKinds)) kinds[k] = (kinds[k] ?? 0) + n;
    console.log(`    overlap kinds (0.1 s samples): ${Object.entries(kinds).sort((a, b) => b[1] - a[1]).slice(0, 12).map(([k, n]) => `${k} ${n}`).join(', ')}`);
    for (const r of all) for (const n of r.overlapNotes.slice(0, 2)) console.log(`    overlap ${n}`);
    const deep: Record<string, number> = {};
    for (const r of all) for (const [k, n] of Object.entries(r.deepKinds)) deep[k] = (deep[k] ?? 0) + n;
    console.log(`    deep overlap kinds (0.1 s samples): ${Object.entries(deep).sort((a, b) => b[1] - a[1]).slice(0, 10).map(([k, n]) => `${k} ${n}`).join(', ')}`);
    for (const r of all) for (const n of r.deepNotes.slice(0, 3)) console.log(`    deep ${n}`);
    for (const v of violations.slice(0, 8)) console.log(`    INVARIANT ${v}`);
  }
  if (diag) {
    const sum = (k: 'mech' | 'onsets' | 'rings' | 'ghostSpots') => {
      const out: Record<string, number> = {};
      for (const r of all) for (const [x, n] of Object.entries(r[k])) out[x] = (out[x] ?? 0) + n;
      return Object.fromEntries(Object.entries(out).sort((a, b) => b[1] - a[1]));
    };
    const d = { deepSecsBy: Object.fromEntries(Object.entries(sum('mech')).map(([k, n]) => [k, n / 10])), deepEpisodesBy: sum('onsets'), ringsBy: sum('rings'), ghostsAt: sum('ghostSpots') };
    const show = (o: Record<string, number>, n = 12) => Object.entries(o).slice(0, n).map(([k, v]) => `${k} ${Math.round(v)}`).join('; ');
    console.log(`    deep seconds by how: ${show(d.deepSecsBy)}`);
    console.log(`    deep episodes by how they began: ${show(d.deepEpisodesBy)}`);
    console.log(`    drive-throughs by the waits in the ring: ${show(d.ringsBy)}`);
    console.log(`    drive-throughs by where: ${show(d.ghostsAt, 16)}`);
    if (verbose) {
      for (const m of Object.keys(d.deepSecsBy).slice(0, 6)) {
        for (const n of all.flatMap((r) => r.mechNotes[m] ?? []).slice(0, 3)) console.log(`    deep ${m}: ${n}`);
      }
      for (const shape of Object.keys(d.ringsBy).slice(0, 4)) {
        for (const n of all.flatMap((r) => r.ringNotes[shape] ?? []).slice(0, 4)) console.log(`    ring ${shape}: ${n}`);
      }
    }
    summary[sc.name]!.diag = d;
  }
}
if (bad) console.log(`${bad} invariant violations`);
if (jsonOut) writeFileSync(jsonOut, JSON.stringify({ seeds, minutes, scenarios: summary }, null, 2));
