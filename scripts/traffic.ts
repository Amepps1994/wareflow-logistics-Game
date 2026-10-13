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
 * Usage: npm run sim:traffic -- [scenario|all] [seeds=6] [simMinutes=60] [verbose]
 */
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import { Simulation } from '../src/game/simulation/Simulation';
import { createCommands } from '../src/game/simulation/commands';
import { getLayout } from '../src/game/layout/siteLayout';
import { currentNode } from '../src/game/systems/taskSystem';
import { trafficTrace } from '../src/game/systems/forkliftSystem';
import { gateNotes } from '../src/game/systems/junctions';
import { crewed } from '../src/game/systems/staffSystem';
import { missingFor } from '../src/game/systems/contractSystem';
import { checkInvariants, footprintsOverlap } from '../tests/invariants';
import { clockString } from '../src/utils/format';
import type { Forklift, GameState, UpgradeId } from '../src/types/game';
import type { SiteId } from '../src/game/config/sites';

const argv = ((globalThis as { process?: { argv: string[] } }).process?.argv ?? []).slice(2);
const which = argv[0] ?? 'all';
const seeds = Number(argv[1] || 6);
const minutes = Number(argv[2] || 60);
const verbose = argv.includes('verbose');

interface Scenario {
  name: string;
  site?: SiteId;
  level?: number;
  upgrades?: UpgradeId[];
  /** Sign every contract offer that arrives (busier yard). */
  busy?: boolean;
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
];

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

interface Result {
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
}

function runOne(sc: Scenario, seed: number): Result {
  const sim = build(sc, seed);
  const cmd = createCommands(sim);
  const s = () => sim.state;
  const res: Result = { ghosts: [], moves: 0, hours: 0, stalls: [], waits: [], overlaps: 0, overlapNotes: [], overlapKinds: {}, violations: [], tickMs: 0 };
  trafficTrace.ghost = (f, o, label) => {
    const [why, chain = ''] = label.split(' [');
    const ids = chain.replace(']', '').split('→').filter(Boolean);
    const seen = new Set<string>();
    const members = ids.filter((id) => !seen.has(id) && seen.add(id)).map((id) => s().forklifts[id]).filter((x): x is Forklift => !!x);
    const note = `[${chain}\n        ${members.map((m) => describe(s(), m)).join('\n        ')}`;
    res.ghosts.push({ t: s().time, why: `${why}: ${rootKind(s(), f, o)}`, where: `${zoneOf(s(), f)}→${zoneOf(s(), o)}`, f: f.id, o: o.id, note });
  };
  const progress = new Map<string, { key: string; since: number; what: string }>();
  const waitStart = new Map<string, number>();
  const lastMoves = new Map<string, number>();
  const longest = new Map<string, { secs: number; what: string; since: number }>();
  const t0 = performance.now();
  const ticks = minutes * 60 * 30;
  for (let i = 0; i < ticks; i++) {
    sim.tick();
    if (i % 60 === 0) sim.drainEffects();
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
      if (!p || p.key !== key) progress.set(f.id, { key, since: s().time, what: '' });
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
          if (!footprintsOverlap(fa, fb)) continue;
          const ghosting = s().time < fa.ghostUntil || s().time < fb.ghostUntil;
          if (ghosting) continue;
          res.overlaps++;
          const kind = [fa, fb].map((x) => `${x.steps[x.stepIndex]?.op ?? (x.parkedAt ? 'parked' : x.chargerId ? 'charger' : 'idle')}@${place(s(), x)}`).sort().join(' × ');
          res.overlapKinds[kind] = (res.overlapKinds[kind] ?? 0) + 1;
          if (res.overlapNotes.length < 4) res.overlapNotes.push(`${clockString(s().time)} ${describe(s(), fa)}  ×  ${describe(s(), fb)}`);
        }
      }
    }
    if (i % 30 === 0) {
      for (const v of checkInvariants(s())) if (res.violations.length < 20) res.violations.push(`${clockString(s().time)} ${v}`);
    }
  }
  res.tickMs = (performance.now() - t0) / ticks;
  res.hours = (minutes * 60) / 360;
  res.stalls = [...longest.values()].sort((a, b) => b.secs - a.secs);
  trafficTrace.ghost = null;
  return res;
}

function pct(xs: number[], q: number): number {
  if (!xs.length) return 0;
  const a = [...xs].sort((x, y) => x - y);
  return a[Math.min(a.length - 1, Math.floor(q * a.length))]!;
}

const list = which === 'all' ? SCENARIOS : SCENARIOS.filter((x) => x.name === which || x.name.startsWith(which));
if (!list.length) {
  console.error(`No scenario ${which}. Scenarios: ${SCENARIOS.map((x) => x.name).join(', ')}`);
  (globalThis as { process?: { exit(n: number): void } }).process?.exit(1);
}
console.log(`forklift traffic: ${seeds} seeds × ${minutes} sim minutes (${((minutes * 60) / 360).toFixed(1)} game hours) per scenario`);
console.log('scenario          moves/h  ghosts  why                                   stall max   wait p50/p95   overlaps  invariants  ms/tick');
let bad = 0;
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
  if (verbose) {
    console.log(`    ghost places: ${Object.entries(wheres).sort((a, b) => b[1] - a[1]).map(([k, n]) => `${k} ${n}`).join(', ')}`);
    for (const g of ghosts.slice(0, 8)) console.log(`    ghost ${clockString(g.t)} [${g.why}] ${g.note}`);
    if (stall) console.log(`    longest stall ${stall.secs.toFixed(0)}s: ${stall.what}`);
    const kinds: Record<string, number> = {};
    for (const r of all) for (const [k, n] of Object.entries(r.overlapKinds)) kinds[k] = (kinds[k] ?? 0) + n;
    console.log(`    overlap kinds (0.1 s samples): ${Object.entries(kinds).sort((a, b) => b[1] - a[1]).slice(0, 12).map(([k, n]) => `${k} ${n}`).join(', ')}`);
    for (const r of all) for (const n of r.overlapNotes.slice(0, 2)) console.log(`    overlap ${n}`);
    for (const v of violations.slice(0, 8)) console.log(`    INVARIANT ${v}`);
  }
}
if (bad) console.log(`${bad} invariant violations`);
