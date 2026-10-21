/**
 * Workload audit: does the Contracts tab's capacity forecast name the limit a site actually runs into?
 *
 * Plays the multi-day suite's sites (scripts/lib/peakScenarios.ts) and a few more (an over-signed site, Eastport, a
 * short evening crew, a two-site career) and records, game hour by game hour, what the site's real limits did
 * (scripts/lib/workloadProbe.ts: the one-forklift lanes, the fleet, the chargers, the doors, the sort lanes and
 * sorters, why jobs waited, the game's own delay record) beside the forecasts made at the start of that hour (the
 * 1.12 estimate, `workload`, and the capacity forecast, `capacityForecast`). Read only: the forecasts change nothing,
 * and the player signs contracts by the 1.12 estimate unless `--player=forecast` says otherwise.
 *
 * Then, per scenario: occupancy of each limit in the rush hours against the forecast's figure for it, the mean time
 * a forklift spends in each kind of lane (the forecast's calibration), lane entries per pallet, and how often the
 * forecast's named bottleneck matches what held the trucks up (the game's delay causes) — with the cases where the
 * forecast said "room to grow" at a site that was overloaded, counted on their own.
 *
 * Usage: npm run sim:workload -- [scenario,...|all] [--seeds=N] [--hours=H] [--par=8] [--json=<file>] [--player=forecast]
 */
import { spawn } from 'node:child_process';
import { writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import { Network } from '../src/game/simulation/Network';
import type { Simulation } from '../src/game/simulation/Simulation';
import { workload } from '../src/game/systems/contractSystem';
import { capacityForecast } from '../src/game/systems/capacityForecast';
import { TICK, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import type { SiteId } from '../src/game/config/sites';
import type { DelayCause, GameState, UpgradeId } from '../src/types/game';
import { CareerPlayer, type PlayerOptions } from './lib/careerPlayer';
import { SCENARIOS as PEAKS, SEEDS12, careerRun, equip, regionalStage, type Run } from './lib/peakScenarios';
import { WorkloadProbe, type HourRow, type LaneKind } from './lib/workloadProbe';

const argv = process.argv.slice(2);
const flag = (name: string) => argv.find((a) => a.startsWith(`--${name}=`))?.slice(name.length + 3);
const positional = argv.filter((a) => !a.startsWith('--'));
const TICKS_PER_SEC = Math.round(1 / TICK);
const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;
const forecastPlayer = flag('player') === 'forecast';

interface AuditScenario {
  name: string;
  hours: number;
  seeds: number[];
  /** What it stands for, for the report. */
  what: string;
  build(seed: number): Run;
  stager?(): (run: Run, staged: string[]) => void;
}

/** An opened site at a network level with `forklifts` forklifts (bought with cash that is taken back). */
function siteRun(site: SiteId, level: number, forklifts: number, seed: number, opts: PlayerOptions, cash = 60000): Run {
  const base = createInitialState({ tutorial: false, seed });
  const st = createSiteState(site, { seed, time: 0, tick: 0, day: 1, cash, reputation: 80, progress: { ...base.progress, level } });
  const net = new Network([st]);
  const home = net.active;
  const run = { net, home, player: new CareerPlayer(opts, home, net) };
  const have = Object.keys(home.state.forklifts).length;
  equip(run, Array<UpgradeId>(Math.max(0, forklifts - have)).fill('buyForklift'));
  return run;
}

const peak = (name: string) => PEAKS.find((x) => x.name === name)!;
const SEEDS6 = SEEDS12.slice(0, 6);

const SCENARIOS: AuditScenario[] = [
  { name: 'grow', hours: 120, seeds: SEEDS6, what: 'Southfield grown from the van unit by the player at 85% (the suite\'s grow)', build: (seed) => peak('grow').build(seed) },
  { name: 'grown', hours: 96, seeds: SEEDS6, what: 'classic Southfield, 4 forklifts, player at 95% (the suite\'s grown)', build: (seed) => peak('grown').build(seed) },
  { name: 'regional4', hours: 72, seeds: SEEDS6, what: 'Regional, its 4 forklifts, player at 85%, buying nothing (the suite\'s regional4)', build: (seed) => peak('regional4').build(seed) },
  { name: 'regional10', hours: 72, seeds: SEEDS6, what: 'STAGED STRESS: Regional, 10 forklifts at 90%, charging from 60%, 7 night operators, daily breakdowns in lanes (the suite\'s regional10)', build: (seed) => peak('regional10').build(seed), stager: regionalStage },
  { name: 'regional10-plain', hours: 72, seeds: SEEDS6, what: 'Regional, 10 forklifts, player at 90%, crews and charging as the game sets them, no staged events', build: (seed) => siteRun('regional', 4, 10, seed, { maxLoad: 0.9, decide: false, policy: 'grow', fixedFleet: true }) },
  { name: 'regional4-over', hours: 72, seeds: SEEDS6, what: 'Regional, 4 forklifts, player signing up to 120% (over-signed on purpose)', build: (seed) => siteRun('regional', 4, 4, seed, { maxLoad: 1.2, decide: false, policy: 'grow', fixedFleet: true }) },
  {
    name: 'grown-over',
    hours: 72,
    seeds: SEEDS6,
    what: 'classic Southfield, 4 forklifts, player signing up to 120% (over-signed on purpose)',
    build: (seed) => {
      const run = careerRun(seed, 'classic', { maxLoad: 1.2, decide: false, policy: 'grow', fixedFleet: true });
      run.home.state.progress.level = 3;
      equip(run, ['buyForklift', 'buyForklift']);
      return run;
    },
  },
  { name: 'eastport', hours: 72, seeds: SEEDS6, what: 'Eastport (cold store), its own fleet, player at 90%, buying nothing', build: (seed) => siteRun('eastport', 3, 0, seed, { maxLoad: 0.9, decide: false, policy: 'grow', fixedFleet: true }) },
  {
    name: 'regional-evening-short',
    hours: 72,
    seeds: SEEDS6,
    what: 'Regional, 8 forklifts, 8 operators by day but 4 in the evening and 4 at night, player at 85% (with 50,000: on 0,000 two of six went bankrupt within a day)',
    build: (seed) => {
      const run = siteRun('regional', 4, 8, seed, { maxLoad: 0.85, decide: false, policy: 'grow', fixedFleet: true }, 150000);
      const cmd = run.player.commandsFor(run.home);
      cmd.setAutoCrew(false);
      cmd.setStaffCount('day', 'operator', 8);
      cmd.setStaffCount('evening', 'operator', 4);
      cmd.setStaffCount('night', 'operator', 4);
      return run;
    },
  },
  { name: 'hybrid', hours: 120, seeds: SEEDS6, what: 'two-site career (hybrid: grow the unit, then open Riverside), player at 85%', build: (seed) => careerRun(seed, 'unit', { maxLoad: 0.85, decide: false, policy: 'hybrid' }) },
  // the van unit kept as it is (one conveyor door for deliveries, one door for orders): the door queues at their simplest
  { name: 'unit', hours: 72, seeds: SEEDS6, what: 'the van unit kept as it is (one delivery door with its conveyor, one order door), player at 85%, buying nothing', build: (seed) => careerRun(seed, 'unit', { maxLoad: 0.85, decide: false, policy: 'grow', fixedFleet: true }) },
  { name: 'unit-over', hours: 72, seeds: SEEDS6, what: 'the van unit kept as it is, player signing up to 105% (over-signed on purpose)', build: (seed) => careerRun(seed, 'unit', { maxLoad: 1.05, decide: false, policy: 'grow', fixedFleet: true }) },
];

// ---------------------------------------------------------------------------------------------------------------
// One run

interface SiteRows {
  site: string;
  rows: HourRow[];
}

/** The forecasts at the start of an hour (kept beside the hour's measures). */
function forecasts(s: GameState): Record<string, unknown> {
  const w = workload(s);
  const f = capacityForecast(s);
  const docks = Object.values(s.docks);
  const active = Object.values(s.contracts.active).filter((c) => c.status === 'active');
  return {
    contracts: active.length,
    legacy: { forklifts: w.peakForklifts, docks: w.peakDocks, peak: w.peak, moves: w.movesPerHour },
    forecast: { status: f.status, overall: f.overall, bottleneck: f.bottleneck, dims: Object.fromEntries(f.dimensions.map((d) => [d.id, d.utilisation ?? null])) },
    // what a door model needs (scripts/door-queue.ts): the doors by what they take, and the contracts' terms
    doors: {
      conveyor: docks.filter((d) => d.conveyor === 'fitted').length,
      inOnly: docks.filter((d) => !d.conveyor && d.mode === 'inbound').length,
      outOnly: docks.filter((d) => !d.conveyor && d.mode === 'outbound').length,
      both: docks.filter((d) => !d.conveyor && d.mode === 'any').length,
      offline: docks.filter((d) => d.status === 'offline').length,
    },
    terms: active.map((c) => [c.terms.inPerDay, c.terms.outPerDay, c.terms.pallets[0], c.terms.pallets[1], c.terms.expressShare]),
  };
}

function runAudit(sc: AuditScenario, seed: number, hours: number): { scenario: string; seed: number; sites: SiteRows[]; secs: number } {
  const t0 = Date.now();
  const run = sc.build(seed);
  if (forecastPlayer) run.player.useForecast = true;
  const probes = new Map<Simulation, { site: string; probe: WorkloadProbe }>();
  const stage = sc.stager?.();
  const staged: string[] = [];
  const ticks = Math.round(hours * HOUR * TICKS_PER_SEC);
  for (let i = 0; i < ticks; i++) {
    if (i % TICKS_PER_SEC === 0 && stage) stage(run, staged);
    run.net.tick();
    if (i % 60 === 0) run.net.drainEffects();
    run.player.handleEvents();
    run.player.checkAfford();
    run.player.maybeOpen(i);
    run.player.decide(i);
    if (i % TICKS_PER_SEC === 0) {
      for (const sim of run.player.sims()) {
        let p = probes.get(sim);
        if (!p) probes.set(sim, (p = { site: sim.state.siteId, probe: new WorkloadProbe(sim, forecasts) }));
        p.probe.second();
      }
    }
    if (run.net.gameOver) break;
  }
  const sites = [...probes.values()].map((p) => {
    p.probe.close();
    return { site: p.site, rows: p.probe.rows };
  });
  return { scenario: sc.name, seed, sites, secs: Math.round((Date.now() - t0) / 1000) };
}

// ---------------------------------------------------------------------------------------------------------------
// The summary

type Rec = Partial<Record<string, number>>;
/** The sorting area's lane counts as busy in an hour with a forklift in it this share of the time or more. */
const SORT_BUSY = 0.55;
const r1 = (x: number) => Math.round(x * 10) / 10;
const pc = (x: number) => r1(x * 100);
const sum = (xs: number[]) => xs.reduce((a, x) => a + x, 0);

interface Extra {
  contracts: number;
  legacy: { forklifts: number; docks: number; peak: number; moves: number };
  forecast: { status: string; overall: number | null; bottleneck: string | null; dims: Record<string, number | null> };
}

/** The limit that held trucks up in an hour, from the game's own delay record (sim seconds by cause). */
function observedLimit(r: HourRow): string | null {
  const d = r.delays as Rec;
  const lanePend = (r.pending['held: door lane'] ?? 0) + (r.pending['held: aisle'] ?? 0);
  const sortPend = r.pending['held: sorting area'] ?? 0;
  // the conveyor backing up is the sorting area's lane when it was busy (or held jobs back); with its lane mostly
  // free it is the put-away from the sort lanes waiting for a forklift (or the sorters, with pallets left unscanned)
  const sortLaneBusy = (r.busy.sort ?? 0) / Math.max(1, r.secs) >= SORT_BUSY || sortPend > lanePend;
  const sortersShort = r.unsorted / Math.max(1, r.secs) >= 2;
  const by: Record<string, number> = {
    docks: (d.dock ?? 0) + (d.assign ?? 0),
    forklifts: (d.forklift ?? 0) + (sortLaneBusy || sortersShort ? 0 : (d.sorting ?? 0)),
    sorting: (sortLaneBusy ? (d.sorting ?? 0) : 0) + ((d.lanes ?? 0) * sortPend) / Math.max(1, sortPend + lanePend),
    sorters: sortersShort && !sortLaneBusy ? (d.sorting ?? 0) : 0,
    lanes: ((d.lanes ?? 0) * lanePend) / Math.max(1, sortPend + lanePend),
    picking: d.picking ?? 0,
    storage: d.storage ?? 0,
  };
  const top = Object.entries(by).sort((a, b) => b[1] - a[1])[0]!;
  // under five game minutes of truck time in the hour: nothing held them up
  return top[1] >= 30 ? top[0] : null;
}

/** Game minutes a truck holds its door, against its pallets (least squares, per kind of booking): base + per pallet. */
function doorFit(rows: HourRow[]): Record<string, { n: number; base: number; perPallet: number; meanMin: number; meanPallets: number }> {
  const out: Record<string, { n: number; base: number; perPallet: number; meanMin: number; meanPallets: number }> = {};
  const groups: Record<string, { x: number; y: number }[]> = {};
  for (const r of rows) for (const h of r.doorHolds ?? []) (groups[h.dir === 'inbound' ? (h.conveyor ? 'in-conveyor' : 'in-forklift') : 'out'] ??= []).push({ x: h.pallets, y: h.secs / SIM_SECONDS_PER_GAME_MINUTE });
  for (const [k, xs] of Object.entries(groups)) {
    const n = xs.length;
    const mx = sum(xs.map((p) => p.x)) / n;
    const my = sum(xs.map((p) => p.y)) / n;
    const sxx = sum(xs.map((p) => (p.x - mx) ** 2));
    const slope = sxx > 0 ? sum(xs.map((p) => (p.x - mx) * (p.y - my))) / sxx : 0;
    out[k] = { n, base: r1(my - slope * mx), perPallet: Math.round(slope * 100) / 100, meanMin: r1(my), meanPallets: r1(mx) };
  }
  return out;
}

function summarise(results: ReturnType<typeof runAudit>[]) {
  const out: Record<string, unknown>[] = [];
  const names = [...new Set(results.map((r) => r.scenario))];
  for (const name of names) {
    const runs = results.filter((r) => r.scenario === name);
    // every site's hours from day 2 on with contracts signed
    const rows = runs.flatMap((r) => r.sites.flatMap((s) => s.rows)).filter((r) => r.day >= 2 && ((r.extra as unknown as Extra | undefined)?.contracts ?? 0) > 0);
    const rush = rows.filter((r) => r.rate > 1.01);
    const secs = sum(rush.map((r) => r.secs));
    const occ = (k: LaneKind) => sum(rush.map((r) => r.busy[k] ?? 0)) / Math.max(1, secs);
    const busiest = (k: LaneKind) => sum(rush.map((r) => r.busiest[k]?.secs ?? 0)) / Math.max(1, secs);
    const fleet = (k: string) => sum(rush.map((r) => (r.fleet as Rec)[k] ?? 0));
    const crewedSecs = fleet('working') + fleet('idle') + fleet('parking') + fleet('charging');
    const holds: Record<string, string> = {};
    for (const k of ['sort', 'door', 'aisle', 'cold'] as LaneKind[]) {
      const per: Record<string, { secs: number; n: number }> = {};
      for (const r of rows)
        for (const [job, h] of Object.entries(r.holds[k] ?? {})) {
          const p = (per[job] ??= { secs: 0, n: 0 });
          p.secs += h.secs;
          p.n += h.n;
        }
      const all = Object.values(per).reduce((a, h) => ({ secs: a.secs + h.secs, n: a.n + h.n }), { secs: 0, n: 0 });
      holds[k] = all.n ? `${r1(all.secs / all.n)} s (${Object.entries(per).filter(([, h]) => h.n >= 20).map(([j, h]) => `${j} ${r1(h.secs / h.n)}`).join(', ')})` : '-';
    }
    const inP = sum(rows.map((r) => r.palletsIn));
    const convP = sum(rows.map((r) => r.palletsConveyed));
    const outP = sum(rows.map((r) => r.palletsOut));
    const ent = (k: LaneKind) => sum(rows.map((r) => sum(Object.values(r.entries[k] ?? {}).map((x) => x ?? 0))));
    const ex = (r: HourRow) => r.extra as unknown as Extra;
    const mean = (xs: number[]) => (xs.length ? sum(xs) / xs.length : 0);
    // the bottleneck named at the start of each rush hour against what held trucks up in it
    let named = 0;
    let matched = 0;
    let roomButHeld = 0;
    const confusion: Record<string, number> = {};
    for (const r of rush) {
      const seen = observedLimit(r);
      const f = ex(r).forecast;
      if (!seen) continue;
      named++;
      const fb = f.bottleneck === 'doorLanes' ? 'lanes' : f.bottleneck === 'charging' ? 'forklifts' : f.bottleneck;
      if (fb === seen) matched++;
      confusion[`${f.bottleneck ?? 'none'}→${seen}`] = (confusion[`${f.bottleneck ?? 'none'}→${seen}`] ?? 0) + 1;
      if (f.status === 'room' && sum(Object.values(r.delays).map((x) => x ?? 0)) >= 360) roomButHeld++;
    }
    const lateRush = sum(rush.map((r) => r.late));
    const delayMin = (c: DelayCause) => r1(sum(rush.map((r) => r.delays[c] ?? 0)) / SIM_SECONDS_PER_GAME_MINUTE / Math.max(1, rush.length));
    const dims = [...new Set(rush.flatMap((r) => Object.keys(ex(r).forecast.dims)))];
    out.push({
      scenario: name,
      what: SCENARIOS.find((x) => x.name === name)?.what,
      runs: runs.length,
      rushHours: rush.length,
      observedRush: {
        sortOccPct: pc(occ('sort')),
        doorBusiestPct: pc(busiest('door')),
        doorMeanPct: pc(occ('door') / Math.max(1, mean(rush.map((r) => r.lanes.door ?? 0)))),
        aisleBusiestPct: pc(busiest('aisle')),
        coldPct: pc(occ('cold')),
        fleetWorkingPct: pc(fleet('working') / Math.max(1, crewedSecs)),
        fleetChargingPct: pc(fleet('charging') / Math.max(1, crewedSecs)),
        uncrewedPct: pc(fleet('uncrewed') / Math.max(1, sum(rush.map((r) => r.secs * r.forklifts)))),
        chargerBusyPct: pc(sum(rush.map((r) => r.chargerBusy)) / Math.max(1, sum(rush.map((r) => r.secs * r.chargers)))),
        chargeWaitPerHour: r1(sum(rush.map((r) => r.chargeWait)) / Math.max(1, rush.length)),
        dockBusyPct: pc(sum(rush.map((r) => r.dockBusy)) / Math.max(1, sum(rush.map((r) => r.secs * r.docks)))),
        doorHeldPct: pc(sum(rush.map((r) => r.doorHeld)) / Math.max(1, sum(rush.map((r) => r.secs * r.docks)))),
        inDoorsFullPct: pc(sum(rush.map((r) => r.inDoorsFull)) / Math.max(1, secs)),
        outDoorsFullPct: pc(sum(rush.map((r) => r.outDoorsFull)) / Math.max(1, secs)),
        sortFullPct: pc(sum(rush.map((r) => r.sortFull)) / Math.max(1, secs)),
        unsortedAvg: r1(sum(rush.map((r) => r.unsorted)) / Math.max(1, secs)),
        sortersAvg: r1(sum(rush.map((r) => r.sorters)) / Math.max(1, secs)),
        palletsInPerHour: r1(sum(rush.map((r) => r.palletsIn + r.palletsConveyed)) / Math.max(1, rush.length)),
        palletsOutPerHour: r1(sum(rush.map((r) => r.palletsOut)) / Math.max(1, rush.length)),
        lateShipments: lateRush,
        delayMinPerHour: { dock: delayMin('dock'), forklift: delayMin('forklift'), lanes: delayMin('lanes'), sorting: delayMin('sorting'), picking: delayMin('picking'), storage: delayMin('storage') },
        pendingShare: (() => {
          const tot: Record<string, number> = {};
          for (const r of rush) for (const [k, n] of Object.entries(r.pending)) tot[k] = (tot[k] ?? 0) + n;
          const all = sum(Object.values(tot));
          return Object.fromEntries(Object.entries(tot).sort((a, b) => b[1] - a[1]).map(([k, n]) => [k, pc(n / Math.max(1, all))]));
        })(),
      },
      forecastRush: {
        legacyForkliftsPct: pc(mean(rush.map((r) => ex(r).legacy.forklifts))),
        legacyDocksPct: pc(mean(rush.map((r) => ex(r).legacy.docks))),
        legacyPeakPct: pc(mean(rush.map((r) => ex(r).legacy.peak))),
        dimsPct: Object.fromEntries(dims.map((d) => [d, pc(mean(rush.map((r) => ex(r).forecast.dims[d] ?? 0)))])),
        overallPct: pc(mean(rush.map((r) => ex(r).forecast.overall ?? 0))),
        statusShare: (() => {
          const c: Record<string, number> = {};
          for (const r of rush) c[ex(r).forecast.status] = (c[ex(r).forecast.status] ?? 0) + 1;
          return Object.fromEntries(Object.entries(c).map(([k, n]) => [k, pc(n / Math.max(1, rush.length))]));
        })(),
        bottleneckShare: (() => {
          const c: Record<string, number> = {};
          for (const r of rush) c[ex(r).forecast.bottleneck ?? 'none'] = (c[ex(r).forecast.bottleneck ?? 'none'] ?? 0) + 1;
          return Object.fromEntries(Object.entries(c).sort((a, b) => b[1] - a[1]).map(([k, n]) => [k, pc(n / Math.max(1, rush.length))]));
        })(),
      },
      agreement: { rushHoursWithAHoldUp: named, bottleneckMatched: matched, matchedPct: pc(matched / Math.max(1, named)), roomButHeldHours: roomButHeld, confusion },
      calibration: {
        holdMean: holds,
        sortEntriesPerInboundPallet: r1((ent('sort') / Math.max(1, inP + convP)) * 100) / 100,
        doorEntriesPerPallet: r1((ent('door') / Math.max(1, inP + outP)) * 100) / 100,
        aisleEntriesPerPallet: r1((ent('aisle') / Math.max(1, inP + convP + outP)) * 100) / 100,
        conveyedShare: pc(convP / Math.max(1, inP + convP)),
        doors: doorFit(rows),
        // a sorter's pace when there is work waiting for it (hours with unsorted pallets in the lanes most of the time)
        sorterPerHour: (() => {
          const busy = rows.filter((r) => r.sortSlots > 0 && r.unsorted / Math.max(1, r.secs) >= 1 && r.sorters > 0);
          return r1(sum(busy.map((r) => r.palletsSorted)) / Math.max(1, sum(busy.map((r) => r.sorters / r.secs))));
        })(),
        // work seconds per finished job, and battery % used per work second (what the chargers put back, over the work)
        secondsPerMove: r1(sum(rows.map((r) => (r.fleet as Rec).working ?? 0)) / Math.max(1, sum(rows.map((r) => sum(Object.values(r.tasksDone).map((x) => x ?? 0)))))),
        drainPerWorkSecond: Math.round((sum(rows.map((r) => r.chargerBusy * 0.55)) / Math.max(1, sum(rows.map((r) => (r.fleet as Rec).working ?? 0)))) * 1000) / 1000,
      },
    });
  }
  return out;
}

// ---------------------------------------------------------------------------------------------------------------
// The runner: one child process per run, as the multi-day suite does

async function main(): Promise<void> {
  const want = positional[0] && positional[0] !== 'all' ? positional[0].split(',') : SCENARIOS.map((x) => x.name);
  const nSeeds = flag('seeds') ? Number(flag('seeds')) : null;
  const par = Number(flag('par') ?? 8);
  const jobs: { sc: string; seed: number }[] = [];
  for (const name of want) {
    const sc = SCENARIOS.find((x) => x.name === name);
    if (!sc) throw new Error(`no scenario ${name} (${SCENARIOS.map((x) => x.name).join(', ')})`);
    for (const seed of nSeeds ? SEEDS12.slice(0, nSeeds) : sc.seeds) jobs.push({ sc: name, seed });
  }
  const pass = argv.filter((a) => a.startsWith('--hours=') || a.startsWith('--player='));
  const results: ReturnType<typeof runAudit>[] = [];
  const queue = [...jobs];
  const t0 = Date.now();
  await Promise.all(
    Array.from({ length: par }, async () => {
      while (queue.length) {
        const j = queue.shift()!;
        const out = await new Promise<string>((done) => {
          const p = spawn(process.execPath, ['--max-old-space-size=4096', join(process.cwd(), 'node_modules', 'tsx', 'dist', 'cli.mjs'), fileURLToPath(import.meta.url), `--one=${j.sc}:${j.seed}`, ...pass], { stdio: ['ignore', 'pipe', 'inherit'] });
          let buf = '';
          p.stdout.on('data', (d: Buffer) => (buf += d.toString()));
          p.on('exit', () => done(buf));
        });
        const line = out.split('\n').find((l) => l.startsWith('audit-json: '));
        if (!line) throw new Error(`${j.sc} ${j.seed}: no result\n${out.slice(-2000)}`);
        const r = JSON.parse(line.slice(12)) as ReturnType<typeof runAudit>;
        results.push(r);
        console.log(`  ${r.scenario} ${r.seed}: ${r.sites.map((s) => `${s.site} ${s.rows.length} h`).join(', ')} (${r.secs}s)`);
      }
    }),
  );
  results.sort((a, b) => a.scenario.localeCompare(b.scenario) || a.seed - b.seed);
  const sums = summarise(results);
  console.log(JSON.stringify(sums, null, 1));
  const json = flag('json');
  if (json) writeFileSync(json, JSON.stringify({ player: forecastPlayer ? 'forecast' : '1.12 estimate', summaries: sums, results }));
  console.log(`done in ${Math.round((Date.now() - t0) / 1000)}s real`);
}

const one = flag('one');
if (one) {
  const [name, seed] = one.split(':');
  const sc = SCENARIOS.find((x) => x.name === name)!;
  console.log(`audit-json: ${JSON.stringify(runAudit(sc, Number(seed), flag('hours') ? Number(flag('hours')) : sc.hours))}`);
} else await main();
