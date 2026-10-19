/**
 * Multi-day regression suite: the evening dock peaks of a grown site, over several game days.
 *
 * WareFlow 1.10.0 passed the 10-game-hour traffic check (scripts/traffic.ts) and still let a grown Southfield's
 * reputation collapse at the evening peaks of days 4 and 5: its lane admission held a docked truck's own loads behind
 * errands for later orders. This suite plays whole careers and grown sites for several days with the career check's
 * player (scripts/lib/careerPlayer.ts) and measures what that failure moved, so a change to dispatch, queues, claims
 * or contracts shows it before release:
 *
 *  - reputation: each day's lowest, the largest fall within 2 and 6 game hours, the end, and what took it (by cause,
 *    from the game's own record); a collapse is a run ending below COLLAPSE.below or with a day below COLLAPSE.dayBelow;
 *  - late shipments by cause, per day; penalties; on-time share; revenue and costs;
 *  - docks: share of door time with a truck at it, dwell p50/p95/max, trucks at a door for over 3 game hours, the
 *    longest queue at the gate and in the truck park;
 *  - jobs: age of waiting jobs (p95/max), time from first held by a lane to starting, the wait of a docked truck's own
 *    work, and jobs that could start (no lane holds them, nothing blocks them, a forklift is free and their door has
 *    room) yet waited 30+ game minutes ("feasible starvation"), own-door ones separately;
 *  - safety nets: simulation invariants (tests/invariants.ts), jobs left for a pallet, truck or order that has gone
 *    (orphans), and economy figures that are not finite or run backwards.
 *
 * Scenarios (seeds from the career check; 12 for `grow`, 6 for the rest):
 *  - grow:          Southfield from the van unit, grown by the player through the site network, 120 game hours (A).
 *  - grow-reload:   as grow, saved and loaded in an evening peak (17:00 to 23:00, from day 3) at the first moment with a
 *                   job held by a lane, a pallet aboard a forklift and a truck being unloaded (from day 5 without the held
 *                   job), and run on beside the unbroken run (E): the two must stay the same, compared hourly as a load
 *                   reads them back.
 *  - grown:         the classic three-dock Southfield at level 3 with 4 forklifts, the player signing up to 95% of the
 *                   rush-hour workload, 96 game hours (B; inbound and outbound share the doors, three shifts).
 *  - regional4:     Regional with its 4 forklifts, the player at 85%, buying nothing, 72 game hours (C).
 *  - regional10:    Regional with 10 forklifts at 90%, charging from 60% (charger queues), 7 operators on the night
 *                   shift, a forklift breaking down at 18:00 every day in or by a lane, and at 19:30 one that has just
 *                   set its pallet down (F), 72 game hours (D). A stress test: its reputation reaches 0 on 1.11.0 (at a
 *                   75% limit too), so it gates the safety nets, dwell, revenue and shipments, not reputation.
 *
 * Usage:
 *   npm run sim:peaks -- [scenarios=all] [--seeds=N] [--hours=H] [--par=8] [--json=<file>] [--baseline=<file>]
 *                        [--baseline-out=<file> --label=<text>] [--reintroduce=v1.10-admission]
 *   npm run sim:peaks -- replay <scenario> <seed> [--hours=H] [--save=<file>] [--reintroduce=v1.10-admission]
 *   npm run sim:peaks -- save <scenario> <seed> <day> <hour> <file>
 *
 * With `--baseline`, the gates (GATES) are judged against that file's medians and counts and the run fails (exit 1)
 * if one is not met; tests/fixtures/peaks/baseline-1.11.0.json is 1.11.0's and baseline-post-1.11.json the post-1.11
 * branch's (the road penalty at 0.3): compare a change with the latest (`--baseline-out` writes such a file). `--reintroduce=v1.10-admission` puts 1.10.0's admission back (taskSystem's ADMISSION switch), to
 * show that the gates still catch it. `replay` plays one run and prints its worst six game hours every ten game
 * minutes (reputation, lates, docks, held jobs, forklifts); `--save` writes a saved game at the start of that window,
 * to load in the game or photograph with scripts/world-shots.mjs. `save` writes a run's state at a given game day and
 * hour (tests/fixtures/saves/v1.11.0-grow-day4.json.gz is `save grow 1 4 14`).
 */
import { spawn } from 'node:child_process';
import { writeFileSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import type { Simulation } from '../src/game/simulation/Simulation';
import { Network } from '../src/game/simulation/Network';
import { makeContext } from '../src/game/simulation/context';
import { isDockedStatus } from '../src/game/simulation/helpers';
import { ADMISSION } from '../src/game/systems/taskSystem';
import { breakDown } from '../src/game/systems/eventSystem';
import { onTimeRate } from '../src/game/systems/metricsSystem';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import { SIM_SECONDS_PER_GAME_MINUTE, TICK } from '../src/game/config/balance';
import { clockString, hourOf } from '../src/utils/format';
import type { DelayCause, Forklift, GameState, ReputationCause, UpgradeId } from '../src/types/game';
import { CareerPlayer, type PlayerOptions } from './lib/careerPlayer';
import { Meter, digest, firstDiff, gm, ownTruck, pct, r1, worstDrop } from './lib/peakMeter';

const argv = process.argv.slice(2);
const flag = (name: string) => argv.find((a) => a.startsWith(`--${name}=`))?.slice(name.length + 3);
const positional = argv.filter((a) => !a.startsWith('--'));

const MIN = SIM_SECONDS_PER_GAME_MINUTE;
const HOUR = 60 * MIN;
const TICKS_PER_SEC = Math.round(1 / TICK);

/**
 * A reputation collapse: the run ends below `below`, or some day's lowest is under `dayBelow`. (A first draft also
 * counted any fall of 25 points within six game hours; 8 of the 12 grow runs on 1.11.0 had one and recovered, most
 * of them from trucks queuing on the public road for a few minutes, so it is reported, not gated.)
 */
export const COLLAPSE = { below: 50, dayBelow: 40 };

/**
 * Release gates against a baseline run of the same scenarios and seeds (set from the 1.11.0 baseline and the spread
 * between its seeds before any change was measured; see docs/post-v1.11-report.md):
 *  - zero invariant violations, orphaned jobs, economy faults and save/reload differences, in every run;
 *  - no more collapsed runs than the baseline, scenario by scenario;
 *  - no more own-door jobs starved 30+ game minutes than the baseline;
 *  - medians of reputation and on-time share at most `points` lower; revenue and shipments at most `share` lower;
 *    dock dwell p95 at most `share` higher.
 */
export const GATES = { points: 3, share: 0.05 };

const SEEDS12 = [20481, 7, 99, 1, 2, 3, 11, 42, 123, 555, 777, 2026];
const SEEDS6 = SEEDS12.slice(0, 6);

interface Run {
  net: Network;
  home: Simulation;
  player: CareerPlayer;
}

interface Scenario {
  name: string;
  hours: number;
  seeds: number[];
  build(seed: number): Run;
  /** Staged events for one run, judged once a sim second before the tick (D, F). */
  stager?(): (run: Run, staged: string[]) => void;
  /** Save and load at day 3's evening peak and run on beside the unbroken run (E). */
  reload?: boolean;
}

function careerRun(seed: number, start: 'unit' | 'classic', opts: PlayerOptions): Run {
  const first = createInitialState({ tutorial: false, seed, start });
  const net = new Network([first]);
  const home = net.active;
  return { net, home, player: new CareerPlayer(opts, home, net) };
}

/** Buy upgrades for a staged site with cash that is taken back afterwards (the site starts with what it had). */
function equip(run: Run, ups: UpgradeId[]): void {
  const s = run.home.state;
  const cash = s.economy.cash;
  const cmd = run.player.commandsFor(run.home);
  for (const u of ups) {
    s.economy.cash += 100000;
    const r = cmd.purchaseUpgrade(u);
    if (!r.ok) throw new Error(`${u} not bought: ${r.message}`);
  }
  s.economy.cash = cash;
  run.net.spread(s);
}

function regionalRun(seed: number, opts: PlayerOptions, forklifts: number): Run {
  const base = createInitialState({ tutorial: false, seed });
  const st = createSiteState('regional', { seed, time: 0, tick: 0, day: 1, cash: 60000, reputation: 80, progress: { ...base.progress, level: 4 } });
  const net = new Network([st]);
  const home = net.active;
  const run = { net, home, player: new CareerPlayer(opts, home, net) };
  const have = Object.keys(home.state.forklifts).length;
  equip(run, Array<UpgradeId>(Math.max(0, forklifts - have)).fill('buyForklift'));
  return run;
}

/** Once a sim second: the forklift breaking down at 18:00 (in or by a lane), and at 19:30 one that has just set its pallet down. */
function regionalStage(): (run: Run, staged: string[]) => void {
  const carried = new Map<string, string | null>();
  let doneAt18 = -1;
  let doneAt1930 = -1;
  return (run, staged) => {
    const s = run.home.state;
    const h = hourOf(s.time);
    const ctx = () => makeContext(s, run.home.effects, TICK);
    // as the game's own breakdown event picks: not one carrying a pallet or charging (breakDown is not made for those)
    const ok = (f: Forklift) => f.brokenUntil <= s.time && !!f.driverId && !f.carried && f.status !== 'charging';
    if (h >= 18 && h < 18.5 && doneAt18 !== s.day) {
      const f = Object.values(s.forklifts)
        .filter((x) => ok(x) && (x.locks.length > 0 || !!x.waitingFor))
        .sort((a, b) => (a.id < b.id ? -1 : 1))[0];
      if (f) {
        doneAt18 = s.day;
        const where = f.locks[0] ?? f.waitingFor;
        breakDown(ctx(), f, 90);
        staged.push(`d${s.day} ${clockString(s.time)} ${f.id} broke down in or by ${where}`);
      }
    }
    if (h >= 19.5 && h < 21 && doneAt1930 !== s.day) {
      for (const f of Object.values(s.forklifts)) {
        const was = carried.get(f.id);
        if (was && ok(f) && f.locks.length > 0) {
          doneAt1930 = s.day;
          breakDown(ctx(), f, 90);
          staged.push(`d${s.day} ${clockString(s.time)} ${f.id} broke down just after setting ${was} down`);
          break;
        }
      }
    }
    for (const f of Object.values(s.forklifts)) carried.set(f.id, f.carried);
  };
}

const SCENARIOS: Scenario[] = [
  { name: 'grow', hours: 120, seeds: SEEDS12, build: (seed) => careerRun(seed, 'unit', { maxLoad: 0.85, decide: false, policy: 'grow' }) },
  { name: 'grow-reload', hours: 120, seeds: SEEDS6, reload: true, build: (seed) => careerRun(seed, 'unit', { maxLoad: 0.85, decide: false, policy: 'grow' }) },
  {
    name: 'grown',
    hours: 96,
    seeds: SEEDS6,
    build: (seed) => {
      const run = careerRun(seed, 'classic', { maxLoad: 0.95, decide: false, policy: 'grow' });
      run.home.state.progress.level = 3;
      equip(run, ['buyForklift', 'buyForklift']);
      return run;
    },
  },
  { name: 'regional4', hours: 72, seeds: SEEDS6, build: (seed) => regionalRun(seed, { maxLoad: 0.85, decide: false, policy: 'grow', fixedFleet: true }, 4) },
  {
    name: 'regional10',
    hours: 72,
    seeds: SEEDS6,
    build: (seed) => {
      const run = regionalRun(seed, { maxLoad: 0.9, decide: false, policy: 'grow', fixedFleet: true }, 10);
      const cmd = run.player.commandsFor(run.home);
      cmd.setChargeThreshold(60);
      cmd.setAutoCrew(false);
      cmd.setStaffCount('day', 'operator', 10);
      cmd.setStaffCount('evening', 'operator', 10);
      cmd.setStaffCount('night', 'operator', 7);
      return run;
    },
    stager: regionalStage,
  },
];

// ---------------------------------------------------------------------------------------------------------------
// Measuring one run

export interface RunResult {
  scenario: string;
  seed: number;
  hours: number;
  reintroduced: string | null;
  staged: string[];
  final: { reputation: number; onTimePct: number; revenue: number; costs: number; penalties: number; net: number; shipments: number; late: number; cash: number; minCash: number };
  rep: { min: number; dayMins: Record<string, number>; worst2h: { drop: number; at: string }; worst6h: { drop: number; at: string; from: number }; collapsed: boolean; lostByCause: Partial<Record<ReputationCause, number>> };
  lateByDay: Record<string, Partial<Record<DelayCause, number>>>;
  lateTotal: Partial<Record<DelayCause, number>>;
  docks: { occupiedPct: number; dwellP50: number; dwellP95: number; dwellMax: number; over3h: number; gateQueueMax: number };
  jobs: { waitingP95: number; waitingMax: number; heldToStartP95: number; heldToStartMax: number; ownDoorP95: number; ownDoorMax: number; starved30: number; ownDoorStarved30: number; starvedExamples: string[] };
  invariants: { count: number; examples: string[] };
  orphans: { count: number; examples: string[] };
  economy: { count: number; examples: string[] };
  reload: { at: string; identical: boolean; firstDifference: string | null } | null;
  secs: number;
}

function cloneRun(run: Run): Run {
  const save = makeSaveFile(run.home.state, DEFAULT_SETTINGS, run.net.states.filter((x) => x !== run.home.state));
  const loaded = restoreSave(JSON.parse(JSON.stringify(save)));
  if (!loaded) throw new Error('the save did not load');
  const net = new Network([loaded.state, ...loaded.others], loaded.selectedSite);
  const home = net.active;
  const player = new CareerPlayer(run.player.opts, home, net);
  player.affordAt = run.player.affordAt;
  player.openedAt = run.player.openedAt;
  return { net, home, player };
}

/** Is this the moment to save in an evening peak (from day 3): a pallet aboard a forklift, a truck being unloaded and (strict) a job held by a lane? */
function reloadMoment(s: GameState, strict: boolean): boolean {
  const h = hourOf(s.time);
  if (s.day < 3 || h < 17 || h >= 23) return false;
  // (deliveries ride the conveyors at most doors, so an unload is a truck being emptied, not a forklift job)
  const aboard = Object.values(s.forklifts).some((f) => f.carried) && Object.values(s.trucks).some((t) => t.status === 'unloading');
  return aboard && (!strict || Object.values(s.tasks).some((t) => t.status === 'pending' && t.heldBy));
}

type Tracer = (run: Run, m: Meter) => void;

export function runOne(sc: Scenario, seed: number, hours = sc.hours, trace?: Tracer): RunResult {
  const t0 = Date.now();
  const run = sc.build(seed);
  const m = new Meter();
  const staged: string[] = [];
  const stage = sc.stager?.();
  let twin: Run | null = null;
  let reloadAt: string | null = null;
  let twinDiff: string | null = null;
  const ticks = Math.round(hours * HOUR * TICKS_PER_SEC);
  const step = (r: Run, i: number) => {
    r.net.tick();
    if (i % 60 === 0) r.net.drainEffects();
    r.player.handleEvents();
    r.player.checkAfford();
    r.player.maybeOpen(i);
    r.player.decide(i);
  };
  for (let i = 0; i < ticks; i++) {
    if (i % TICKS_PER_SEC === 0 && stage) stage(run, staged);
    step(run, i);
    if (twin) {
      step(twin, i);
      // compare every game hour; the first difference is kept
      if (!twinDiff && i % (HOUR * TICKS_PER_SEC) === 0 && digest(twin.net) !== digest(run.net)) twinDiff = `d${run.home.state.day} ${clockString(run.home.state.time)} ${firstDiff(JSON.parse(digest(run.net)), JSON.parse(digest(twin.net)))}`;
    }
    if (i % TICKS_PER_SEC === 0) {
      m.second(run.home, run.player.sims());
      trace?.(run, m);
      // the first evening from day 3 with a job held by a lane as well; from day 5, any evening moment with a pallet
      // aboard during an unload (a small site seldom holds a job back)
      if (sc.reload && !twin && reloadMoment(run.home.state, run.home.state.day < 5)) {
        twin = cloneRun(run);
        reloadAt = `d${run.home.state.day} ${clockString(run.home.state.time)}${Object.values(run.home.state.tasks).some((t) => t.status === 'pending' && t.heldBy) ? ' (a job held by a lane)' : ''}`;
      }
    }
    if (run.net.gameOver) break;
  }
  if (twin && !twinDiff && digest(twin.net) !== digest(run.net)) twinDiff = `end ${firstDiff(JSON.parse(digest(run.net)), JSON.parse(digest(twin.net)))}`;
  const sims = run.player.sims();
  const totals = sims.reduce((a, x) => ({ rev: a.rev + x.state.economy.revenueTotal, cost: a.cost + x.state.economy.costsTotal, pen: a.pen + x.state.economy.penaltiesTotal }), { rev: 0, cost: 0, pen: 0 });
  const home = run.home.state;
  const lateTotal: Partial<Record<DelayCause, number>> = {};
  for (const day of Object.values(m.lateByDay)) for (const [k, n] of Object.entries(day)) lateTotal[k as DelayCause] = (lateTotal[k as DelayCause] ?? 0) + (n ?? 0);
  const lostByCause: Partial<Record<ReputationCause, number>> = {};
  for (const day of Object.values(m.repByDay)) for (const [k, n] of Object.entries(day)) if ((n ?? 0) < 0) lostByCause[k as ReputationCause] = r1((lostByCause[k as ReputationCause] ?? 0) + (n ?? 0));
  const worst6h = worstDrop(m.rep, 6 * HOUR);
  const worst2h = worstDrop(m.rep, 2 * HOUR);
  const days = sims.flatMap((x) => x.state.economy.days);
  return {
    scenario: sc.name,
    seed,
    hours,
    reintroduced: ADMISSION.ownDoorRule ? null : 'v1.10-admission',
    staged: staged.slice(0, 12),
    final: {
      reputation: r1(home.reputation),
      onTimePct: r1(onTimeRate(home) * 100),
      revenue: Math.round(totals.rev),
      costs: Math.round(totals.cost),
      penalties: Math.round(totals.pen),
      net: Math.round(totals.rev - totals.cost - totals.pen),
      shipments: home.progress.shipmentsCompleted,
      late: days.reduce((a, d) => a + d.late, 0) + sims.reduce((a, x) => a + x.state.metrics.lateToday, 0),
      cash: Math.round(home.economy.cash),
      minCash: Number.isFinite(m.minCash) ? Math.round(m.minCash) : 0,
    },
    rep: {
      min: r1(Math.min(...m.rep.map((x) => x.v), home.reputation)),
      dayMins: Object.fromEntries(Object.entries(m.dayMins).map(([k, v]) => [k, r1(v)])),
      worst2h: { drop: worst2h.drop, at: worst2h.at },
      worst6h,
      collapsed: home.reputation < COLLAPSE.below || Object.values(m.dayMins).some((v) => v < COLLAPSE.dayBelow),
      lostByCause,
    },
    lateByDay: m.lateByDay,
    lateTotal,
    docks: m.docks(),
    jobs: {
      waitingP95: r1(pct(m.waiting, 95)),
      waitingMax: r1(Math.max(0, ...m.waiting)),
      heldToStartP95: r1(pct(m.heldToStart, 95)),
      heldToStartMax: r1(Math.max(0, ...m.heldToStart)),
      ownDoorP95: r1(pct(m.ownDoorWait, 95)),
      ownDoorMax: r1(Math.max(0, ...m.ownDoorWait)),
      starved30: m.starved30,
      ownDoorStarved30: m.ownDoorStarved30,
      starvedExamples: m.starvedExamples,
    },
    invariants: { count: m.invariantCount, examples: m.invariants },
    orphans: { count: m.orphanCount, examples: m.orphanExamples },
    economy: { count: m.economyCount, examples: m.economyExamples },
    reload: sc.reload ? { at: reloadAt ?? 'never (no such moment found)', identical: !!reloadAt && !twinDiff, firstDifference: reloadAt ? twinDiff : 'not reloaded' } : null,
    secs: Math.round((Date.now() - t0) / 1000),
  };
}

// ---------------------------------------------------------------------------------------------------------------
// The suite: runs in parallel child processes, a table, and the gates

interface Summary {
  scenario: string;
  runs: number;
  collapsed: number;
  repMedian: number;
  repMin: number;
  onTimeMedian: number;
  revenueMedian: number;
  shipmentsMedian: number;
  netMedian: number;
  penaltiesMedian: number;
  worst6hMedian: number;
  dwellP95Median: number;
  occupiedMedian: number;
  ownDoorP95Median: number;
  starved30: number;
  ownDoorStarved30: number;
  invariants: number;
  orphans: number;
  economy: number;
  reloadDifferent: number;
  /** Reputation lost per run on average, by cause (biggest first). */
  repLost: Partial<Record<ReputationCause, number>>;
}

const median = (xs: number[]) => {
  if (!xs.length) return 0;
  const a = [...xs].sort((x, y) => x - y);
  const k = Math.floor(a.length / 2);
  return a.length % 2 ? a[k]! : r1((a[k - 1]! + a[k]!) / 2);
};

export function summarise(results: RunResult[]): Summary[] {
  const names = [...new Set(results.map((r) => r.scenario))];
  return names.map((scenario) => {
    const rs = results.filter((r) => r.scenario === scenario);
    return {
      scenario,
      runs: rs.length,
      collapsed: rs.filter((r) => r.rep.collapsed).length,
      repMedian: median(rs.map((r) => r.final.reputation)),
      repMin: Math.min(...rs.map((r) => r.final.reputation)),
      onTimeMedian: median(rs.map((r) => r.final.onTimePct)),
      revenueMedian: median(rs.map((r) => r.final.revenue)),
      shipmentsMedian: median(rs.map((r) => r.final.shipments)),
      netMedian: median(rs.map((r) => r.final.net)),
      penaltiesMedian: median(rs.map((r) => r.final.penalties)),
      worst6hMedian: median(rs.map((r) => r.rep.worst6h.drop)),
      dwellP95Median: median(rs.map((r) => r.docks.dwellP95)),
      occupiedMedian: median(rs.map((r) => r.docks.occupiedPct)),
      ownDoorP95Median: median(rs.map((r) => r.jobs.ownDoorP95)),
      starved30: rs.reduce((a, r) => a + r.jobs.starved30, 0),
      ownDoorStarved30: rs.reduce((a, r) => a + r.jobs.ownDoorStarved30, 0),
      invariants: rs.reduce((a, r) => a + r.invariants.count, 0),
      orphans: rs.reduce((a, r) => a + r.orphans.count, 0),
      economy: rs.reduce((a, r) => a + r.economy.count, 0),
      reloadDifferent: rs.filter((r) => r.reload && !r.reload.identical).length,
      repLost: Object.fromEntries(
        Object.entries(
          rs.reduce<Record<string, number>>((a, r) => {
            for (const [k, n] of Object.entries(r.rep.lostByCause)) a[k] = (a[k] ?? 0) + (n ?? 0) / rs.length;
            return a;
          }, {}),
        )
          .sort((a, b) => a[1] - b[1])
          .map(([k, n]) => [k, r1(n)]),
      ),
    };
  });
}

/** The gates (GATES) for one scenario against its baseline: the failures, as readable lines. */
export function gateFailures(now: Summary, base: Summary | undefined): string[] {
  const out: string[] = [];
  const s = now.scenario;
  if (now.invariants) out.push(`${s}: ${now.invariants} invariant violations`);
  if (now.orphans) out.push(`${s}: ${now.orphans} orphaned jobs`);
  if (now.economy) out.push(`${s}: ${now.economy} economy faults`);
  if (now.reloadDifferent) out.push(`${s}: ${now.reloadDifferent} reloaded runs ended differently`);
  if (!base) return out;
  if (now.collapsed > base.collapsed) out.push(`${s}: ${now.collapsed} of ${now.runs} runs collapsed (baseline ${base.collapsed})`);
  if (now.ownDoorStarved30 > base.ownDoorStarved30) out.push(`${s}: ${now.ownDoorStarved30} own-door jobs startable but waiting 30+ game min (baseline ${base.ownDoorStarved30})`);
  if (now.repMedian < base.repMedian - GATES.points) out.push(`${s}: median reputation ${now.repMedian} (baseline ${base.repMedian})`);
  if (now.onTimeMedian < base.onTimeMedian - GATES.points) out.push(`${s}: median on time ${now.onTimeMedian}% (baseline ${base.onTimeMedian}%)`);
  if (now.revenueMedian < base.revenueMedian * (1 - GATES.share)) out.push(`${s}: median revenue $${now.revenueMedian} (baseline $${base.revenueMedian})`);
  if (now.shipmentsMedian < base.shipmentsMedian * (1 - GATES.share)) out.push(`${s}: median shipments ${now.shipmentsMedian} (baseline ${base.shipmentsMedian})`);
  if (now.dwellP95Median > base.dwellP95Median * (1 + GATES.share)) out.push(`${s}: median dock dwell p95 ${now.dwellP95Median} game min (baseline ${base.dwellP95Median})`);
  return out;
}

function table(sums: Summary[], base: Summary[] | null): string {
  const cols: [string, (x: Summary) => string][] = [
    ['runs', (x) => String(x.runs)],
    ['collapsed', (x) => String(x.collapsed)],
    ['rep median (min)', (x) => `${x.repMedian} (${x.repMin})`],
    ['worst 6 h fall (median)', (x) => String(x.worst6hMedian)],
    ['on time %', (x) => String(x.onTimeMedian)],
    ['revenue $', (x) => String(x.revenueMedian)],
    ['penalties $', (x) => String(x.penaltiesMedian)],
    ['shipments', (x) => String(x.shipmentsMedian)],
    ['door occupied %', (x) => String(x.occupiedMedian)],
    ['dwell p95 (gm)', (x) => String(x.dwellP95Median)],
    ['own-door wait p95 (gm)', (x) => String(x.ownDoorP95Median)],
    ['starved 30 (own door)', (x) => `${x.starved30} (${x.ownDoorStarved30})`],
    ['invariants / orphans / economy', (x) => `${x.invariants} / ${x.orphans} / ${x.economy}`],
    ['reload differs', (x) => String(x.reloadDifferent)],
    ['rep lost a run, by cause', (x) => Object.entries(x.repLost).slice(0, 3).map(([k, n]) => `${k} ${n}`).join(', ')],
  ];
  const lines = [`| scenario | ${cols.map((c) => c[0]).join(' | ')} |`, `| --- | ${cols.map(() => '---:').join(' | ')} |`];
  for (const x of sums) {
    const b = base?.find((y) => y.scenario === x.scenario);
    lines.push(`| ${x.scenario} | ${cols.map(([, f]) => (b && f(b) !== f(x) ? `${f(b)} → ${f(x)}` : f(x))).join(' | ')} |`);
  }
  return lines.join('\n');
}

async function suite(): Promise<void> {
  const want = positional[0] && positional[0] !== 'all' ? positional[0].split(',') : SCENARIOS.map((x) => x.name);
  const nSeeds = flag('seeds') ? Number(flag('seeds')) : null;
  const par = Number(flag('par') ?? 8);
  const jobs: { sc: string; seed: number }[] = [];
  for (const name of want) {
    const sc = SCENARIOS.find((x) => x.name === name);
    if (!sc) throw new Error(`no scenario ${name} (${SCENARIOS.map((x) => x.name).join(', ')})`);
    for (const seed of nSeeds ? (nSeeds > sc.seeds.length ? SEEDS12.slice(0, nSeeds) : sc.seeds.slice(0, nSeeds)) : sc.seeds) jobs.push({ sc: name, seed });
  }
  const results: RunResult[] = [];
  const pass = argv.filter((a) => a.startsWith('--hours=') || a.startsWith('--reintroduce='));
  const queue = [...jobs];
  const t0 = Date.now();
  await Promise.all(
    Array.from({ length: par }, async () => {
      while (queue.length) {
        const j = queue.shift()!;
        const out = await new Promise<string>((done) => {
          const p = spawn(process.execPath, [join(process.cwd(), 'node_modules', 'tsx', 'dist', 'cli.mjs'), fileURLToPath(import.meta.url), `--one=${j.sc}:${j.seed}`, ...pass], { stdio: ['ignore', 'pipe', 'inherit'] });
          let buf = '';
          p.stdout.on('data', (d: Buffer) => (buf += d.toString()));
          p.on('exit', () => done(buf));
        });
        const line = out.split('\n').find((l) => l.startsWith('peaks-json: '));
        if (!line) throw new Error(`${j.sc} ${j.seed}: no result\n${out}`);
        const r = JSON.parse(line.slice(12)) as RunResult;
        results.push(r);
        console.log(`  ${r.scenario} ${r.seed}: rep ${r.final.reputation} (worst 6 h fall ${r.rep.worst6h.drop} to ${r.rep.worst6h.at})${r.rep.collapsed ? ' COLLAPSED' : ''}, on time ${r.final.onTimePct}%, net $${r.final.net}${r.reload ? `, reload at ${r.reload.at} ${r.reload.identical ? 'identical' : `DIFFERS: ${r.reload.firstDifference}`}` : ''} (${r.secs}s)`);
      }
    }),
  );
  results.sort((a, b) => a.scenario.localeCompare(b.scenario) || a.seed - b.seed);
  const sums = summarise(results);
  const basePath = flag('baseline');
  const base = basePath ? (JSON.parse(readFileSync(basePath, 'utf8')) as { summaries: Summary[] }).summaries : null;
  console.log(`\n${table(sums, base)}\n`);
  const failures = sums.flatMap((x) => gateFailures(x, base?.find((y) => y.scenario === x.scenario)));
  const json = flag('json');
  if (json) writeFileSync(json, JSON.stringify({ reintroduced: ADMISSION.ownDoorRule ? null : 'v1.10-admission', gates: { COLLAPSE, GATES }, summaries: sums, results }, null, 1));
  // a small file to keep as the baseline: the summaries and each run's headline numbers
  const out = flag('baseline-out');
  if (out) {
    const runs = results.map((r) => ({ scenario: r.scenario, seed: r.seed, reputation: r.final.reputation, onTimePct: r.final.onTimePct, net: r.final.net, shipments: r.final.shipments, worst6h: r.rep.worst6h.drop, collapsed: r.rep.collapsed }));
    writeFileSync(out, `${JSON.stringify({ made: flag('label') ?? '', gates: { COLLAPSE, GATES }, summaries: sums, runs }, null, 1)}
`);
  }
  console.log(failures.length ? `GATES FAILED:\n${failures.map((f) => `  - ${f}`).join('\n')}` : `gates passed${base ? ` against ${basePath}` : ' (no baseline given: invariants, orphans, economy and reloads only)'}`);
  console.log(`done in ${Math.round((Date.now() - t0) / 1000)}s real`);
  if (failures.length) process.exitCode = 1;
}

/** Play one run and print its worst six game hours every ten game minutes; with `--save`, a save at their start. */
function replay(): void {
  const sc = SCENARIOS.find((x) => x.name === positional[1]);
  const seed = Number(positional[2]);
  if (!sc || !Number.isFinite(seed)) throw new Error(`usage: replay <${SCENARIOS.map((x) => x.name).join('|')}> <seed>`);
  const hours = Number(flag('hours') ?? sc.hours);
  const rows: { t: number; line: string }[] = [];
  let lastRep = 0;
  let lastWhy: Record<string, number> = {};
  const res = runOne(sc, seed, hours, (run, m) => {
    const s = run.home.state;
    if (Math.round(s.time) % 60 !== 0) return;
    const pend = Object.values(s.tasks).filter((t) => t.status === 'pending');
    const held: Record<string, number> = {};
    for (const t of pend) if (t.heldBy) held[t.heldBy] = (held[t.heldBy] ?? 0) + 1;
    const own = pend.filter((t) => ownTruck(s, t));
    const ownOld = own.length ? Math.max(...own.map((t) => gm(s.time - t.createdAt))) : 0;
    const docks = Object.values(s.docks)
      .map((d) => {
        const t = Object.values(s.trucks).find((x) => x.assignedDock === d.id && isDockedStatus(x));
        return d.status === 'offline' ? `${d.id}:off` : t ? `${d.id}:${t.direction === 'inbound' ? 'in' : 'out'} ${t.status} ${Math.round(gm(s.time - t.dockedAt))}m` : `${d.id}:free`;
      })
      .join(' ');
    const fl = Object.values(s.forklifts);
    const late = Object.entries(s.metrics.lateByCause ?? {}).map(([k, n]) => `${k} ${n}`).join(', ');
    const gate = Object.values(s.trucks).filter((t) => t.status === 'waitingAtGate' || t.status === 'queued').length;
    // what moved reputation in these ten minutes, by cause (repToday resets at midnight)
    const why = s.metrics.repToday ?? {};
    const moved = Object.entries(why)
      .map(([k, n]) => [k, (n ?? 0) - (lastWhy[k] ?? 0)] as const)
      .filter(([, n]) => Math.abs(n) >= 0.05)
      .map(([k, n]) => `${k} ${n > 0 ? '+' : ''}${n.toFixed(1)}`)
      .join(', ');
    lastWhy = Object.fromEntries(Object.entries(why).map(([k, n]) => [k, n ?? 0]));
    rows.push({
      t: s.time,
      line: `d${s.day} ${clockString(s.time)} rep ${s.reputation.toFixed(1)} (${s.reputation - lastRep >= 0 ? '+' : ''}${(s.reputation - lastRep).toFixed(1)}${moved ? `: ${moved}` : ''}) | late today: ${late || 'none'} | gate ${gate} | ${docks} | jobs ${pend.length} held ${JSON.stringify(held)} own-door ${own.length} (oldest ${ownOld.toFixed(0)}m) | fl busy ${fl.filter((f) => f.taskId).length} idle ${fl.filter((f) => !f.taskId && f.brokenUntil <= s.time).length} broken ${fl.filter((f) => f.brokenUntil > s.time).length} charging ${fl.filter((f) => f.chargerId).length}`,
    });
    lastRep = s.reputation;
    void m;
  });
  const from = res.rep.worst6h.from;
  console.log(`${sc.name} seed ${seed}: worst six game hours end ${res.rep.worst6h.at}, a fall of ${res.rep.worst6h.drop} points; final reputation ${res.final.reputation}, on time ${res.final.onTimePct}%${res.reintroduced ? ` (with ${res.reintroduced})` : ''}`);
  for (const r of rows) if (r.t >= from - 30 * MIN && r.t <= from + 6.5 * HOUR) console.log(r.line);
  const save = flag('save');
  // play it again up to the start of that window and save there
  if (save) saveAt(sc, seed, (s) => s.time >= from, save);
}

/** Play a run from the start until `until` holds and write it as a saved game (the player's own career, not a person's). */
function saveAt(sc: Scenario, seed: number, until: (s: GameState) => boolean, file: string): void {
  const run = sc.build(seed);
  const stage = sc.stager?.();
  const staged: string[] = [];
  for (let i = 0; !until(run.home.state); i++) {
    if (i % TICKS_PER_SEC === 0 && stage) stage(run, staged);
    run.net.tick();
    if (i % 60 === 0) run.net.drainEffects();
    run.player.handleEvents();
    run.player.checkAfford();
    run.player.maybeOpen(i);
    run.player.decide(i);
  }
  writeFileSync(file, JSON.stringify(makeSaveFile(run.home.state, DEFAULT_SETTINGS, run.net.states.filter((x) => x !== run.home.state))));
  console.log(`saved ${sc.name} seed ${seed} at d${run.home.state.day} ${clockString(run.home.state.time)} to ${file} (played by the career check's player, not by a person)`);
}

if (flag('reintroduce') === 'v1.10-admission') ADMISSION.ownDoorRule = false;
else if (flag('reintroduce')) throw new Error(`unknown --reintroduce=${flag('reintroduce')} (v1.10-admission)`);

const one = flag('one');
if (one) {
  const [name, seed] = one.split(':');
  const sc = SCENARIOS.find((x) => x.name === name)!;
  console.log(`peaks-json: ${JSON.stringify(runOne(sc, Number(seed), flag('hours') ? Number(flag('hours')) : sc.hours))}`);
} else if (positional[0] === 'replay') replay();
else if (positional[0] === 'save') {
  const sc = SCENARIOS.find((x) => x.name === positional[1]);
  const [seed, day, hour] = positional.slice(2, 5).map(Number);
  const file = positional[5];
  if (!sc || !file || [seed, day, hour].some((x) => !Number.isFinite(x))) throw new Error('usage: save <scenario> <seed> <day> <hour> <file>');
  saveAt(sc, seed!, (s) => s.day > day! || (s.day === day && hourOf(s.time) >= hour!), file);
}
else await suite();
