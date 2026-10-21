/**
 * Door-queue calibration: how well does a door model predict the wait for a door in the rush? Reads a workload audit
 * (`npm run sim:workload -- all --seeds=12 --json=<file>`, scripts/workload-audit.ts) and, for every site's morning and
 * afternoon rush from day 2 on, compares each direction's measured wait for a door (truck-seconds waiting from the gate
 * or a staging bay, over the trucks that came; scripts/lib/workloadProbe.ts) with what the models predicted at the
 * start of that rush from the contracts' terms and the doors:
 *
 *  - `v1.13`: the forecast's doors figure (truck minutes against door minutes; no queue);
 *  - `fluid`: a burst-aware fluid queue: the rush's arrivals in quarter hours at the 90th percentile of a Poisson
 *    count, served by the doors, the backlog carried from one quarter to the next (option A);
 *  - `mgc`: the forecast's door queue (systems/dockQueue.ts: M/G/c by Allen–Cunneen, capped by the rush's build-up;
 *    option B), with its variability factor fitted on the training seeds.
 *
 * Training seeds are the suite's first six, the held-out ones the other six; every figure is reported for each. The
 * players are the career check's: what they sign is not what people sign.
 *
 * Usage: npx tsx scripts/door-queue.ts <audit.json> [--fit] [--csv=<file>]
 */
import { readFileSync, writeFileSync } from 'node:fs';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { DOOR_QUEUE, doorQueues, doorStreams, type DoorQueueParams, type QueueDirection } from '../src/game/systems/dockQueue';
import { SEEDS12 } from './lib/peakScenarios';

const argv = process.argv.slice(2);
const file = argv.find((a) => !a.startsWith('--'));
if (!file) throw new Error('usage: door-queue.ts <audit.json>');
const csvOut = argv.find((a) => a.startsWith('--csv='))?.slice(6);
const TRAIN = new Set(SEEDS12.slice(0, 6));

type Terms = [number, number, number, number, number];
interface Extra {
  contracts: number;
  forecast: { status: string; overall: number | null; bottleneck: string | null; dims: Record<string, number | null> };
  doors?: { conveyor: number; inOnly: number; outOnly: number; both: number; offline: number };
  terms?: Terms[];
}
interface Queue {
  arrivals: number[];
  waitSecs: number;
  maxQueue: number;
  roadSecs: number;
  doorSecs: number;
  waits: number[];
}
interface Row {
  day: number;
  hour: number;
  rate: number;
  secs: number;
  late: number;
  delays: Record<string, number>;
  doorHolds: { dir: string; pallets: number; conveyor: boolean; secs: number; waiting?: number }[];
  doorQueue?: Record<QueueDirection, Queue>;
  extra?: Extra;
}
interface Audit {
  results: { scenario: string; seed: number; sites: { site: string; rows: Row[] }[] }[];
}

/** One rush (morning or afternoon) at one site on one day, with what was predicted at its start. */
interface Window {
  scenario: string;
  seed: number;
  site: string;
  day: number;
  rush: 'am' | 'pm';
  train: boolean;
  extra: Extra;
  /** Measured per direction: trucks that came, mean wait (game minutes a truck), the longest queue, road time. */
  obs: Record<QueueDirection, { trucks: number; wait: number; maxQueue: number; road: number; waits: number[] }>;
  lateWindow: number;
  lateDay: number;
}

const audit = JSON.parse(readFileSync(file, 'utf8')) as Audit;
const MIN = SIM_SECONDS_PER_GAME_MINUTE;

function windows(): Window[] {
  const out: Window[] = [];
  for (const r of audit.results) {
    for (const site of r.sites) {
      const byDay = new Map<number, Row[]>();
      for (const row of site.rows) if (row.day >= 2) (byDay.get(row.day) ?? byDay.set(row.day, []).get(row.day)!).push(row);
      for (const [day, rows] of byDay) {
        const lateDay = rows.reduce((a, x) => a + x.late, 0);
        for (const rush of ['am', 'pm'] as const) {
          const span = rush === 'am' ? [9, 10, 11] : [14, 15, 16];
          const rr = rows.filter((x) => span.includes(x.hour) && x.doorQueue);
          if (rr.length < 3) continue;
          const extra = rr[0]!.extra;
          if (!extra?.terms || !extra.doors || extra.contracts === 0) continue;
          const obs = {} as Window['obs'];
          for (const dir of ['inbound', 'outbound'] as const) {
            const trucks = rr.reduce((a, x) => a + x.doorQueue![dir].arrivals.reduce((p, n) => p + n, 0), 0);
            const waitSecs = rr.reduce((a, x) => a + x.doorQueue![dir].waitSecs, 0);
            obs[dir] = {
              trucks,
              wait: trucks ? waitSecs / trucks / MIN : 0,
              maxQueue: Math.max(...rr.map((x) => x.doorQueue![dir].maxQueue)),
              road: rr.reduce((a, x) => a + x.doorQueue![dir].roadSecs, 0) / MIN,
              waits: rr.flatMap((x) => x.doorQueue![dir].waits.map((w) => w / MIN)),
            };
          }
          out.push({ scenario: r.scenario, seed: r.seed, site: site.site, day, rush, train: TRAIN.has(r.seed), extra, obs, lateWindow: rr.reduce((a, x) => a + x.late, 0), lateDay });
        }
      }
    }
  }
  return out;
}

// ---------------------------------------------------------------------------------------------------------------
// The models

/** The doors and the streams as the forecast sees them, from the logged terms (the forecast's own code). */
function inputs(w: Window, p: DoorQueueParams = DOOR_QUEUE) {
  const d = w.extra.doors!;
  const terms = w.extra.terms!.map(([inPerDay, outPerDay, a, b, expressShare]) => ({ inPerDay, outPerDay, pallets: [a, b] as [number, number], expressShare }));
  return doorStreams(terms, d, p);
}

function predictMgc(w: Window, p: DoorQueueParams): Record<QueueDirection, number> {
  const x = inputs(w, p);
  const q = doorQueues(x.doors, x.inbound, x.outbound, p);
  return { inbound: q.find((k) => k.direction === 'inbound')?.waitMinutes ?? 0, outbound: q.find((k) => k.direction === 'outbound')?.waitMinutes ?? 0 };
}

/** Poisson 90th percentile (normal approximation with a continuity margin; exact enough for counts of a few). */
const p90 = (m: number) => (m <= 0 ? 0 : m + 1.2816 * Math.sqrt(m) + 0.5);

/**
 * Option A: the rush in quarter hours. The mean arrivals each quarter are served by the doors and what they cannot
 * clear is carried to the next quarter (the fluid backlog); on top, a quarter's bunch (its Poisson 90th-percentile
 * count) past what the doors clear in it waits, half of it ahead of a truck on average. Doors open to both directions
 * count half for each where the site has doors kept to one direction too, and in full for a site of shared doors.
 */
function predictFluid(w: Window): Record<QueueDirection, number> {
  const x = inputs(w);
  const out = { inbound: 0, outbound: 0 };
  const pooled = x.doors.inOnly + x.doors.outOnly === 0;
  for (const dir of ['inbound', 'outbound'] as const) {
    const st = x[dir];
    if (st.trucksPerHour <= 0) continue;
    const own = dir === 'inbound' ? x.doors.inOnly : x.doors.outOnly;
    const lambda = pooled ? x.inbound.trucksPerHour + x.outbound.trucksPerHour : st.trucksPerHour;
    const s = pooled ? (x.inbound.trucksPerHour * x.inbound.minutesPerTruck + x.outbound.trucksPerHour * x.outbound.minutesPerTruck) / Math.max(1e-9, lambda) : st.minutesPerTruck;
    const c = pooled ? x.doors.both : own + x.doors.both * 0.5;
    if (c <= 0) {
      out[dir] = 150;
      continue;
    }
    const m = lambda / 4;
    const k = (c * 15) / s;
    let backlog = 0;
    let wait = 0;
    for (let q = 0; q < 10; q++) {
      const ahead = backlog + Math.max(0, p90(m) - k) / 2;
      wait += (ahead * s) / c;
      backlog = Math.max(0, backlog + m - k);
    }
    out[dir] = Math.min(150, wait / 10);
  }
  return out;
}

/** The v1.13 doors figure: one utilisation for the site (no direction, no queue). */
const v113 = (w: Window) => w.extra.forecast.dims.docks ?? 0;

// ---------------------------------------------------------------------------------------------------------------
// Measures

function spearman(xs: number[], ys: number[]): number {
  const rank = (v: number[]) => {
    const idx = v.map((x, i) => [x, i] as const).sort((a, b) => a[0] - b[0]);
    const r = new Array<number>(v.length);
    for (let i = 0; i < idx.length; ) {
      let j = i;
      while (j + 1 < idx.length && idx[j + 1]![0] === idx[i]![0]) j++;
      for (let k = i; k <= j; k++) r[idx[k]![1]] = (i + j) / 2;
      i = j + 1;
    }
    return r;
  };
  const rx = rank(xs);
  const ry = rank(ys);
  const n = xs.length;
  const mx = rx.reduce((a, x) => a + x, 0) / n;
  const my = ry.reduce((a, x) => a + x, 0) / n;
  let sxy = 0;
  let sxx = 0;
  let syy = 0;
  for (let i = 0; i < n; i++) {
    sxy += (rx[i]! - mx) * (ry[i]! - my);
    sxx += (rx[i]! - mx) ** 2;
    syy += (ry[i]! - my) ** 2;
  }
  return sxx && syy ? sxy / Math.sqrt(sxx * syy) : 0;
}

const r1 = (x: number) => Math.round(x * 10) / 10;
const r2 = (x: number) => Math.round(x * 100) / 100;
const mean = (xs: number[]) => (xs.length ? xs.reduce((a, x) => a + x, 0) / xs.length : 0);

/** A rush whose trucks of one direction waited this long on average is one where the doors hold the site up. */
const MATERIAL = 5;

interface Pair {
  w: Window;
  dir: QueueDirection;
  obs: number;
  pred: number;
}

function pairs(ws: Window[], pred: (w: Window) => Record<QueueDirection, number>): Pair[] {
  const out: Pair[] = [];
  for (const w of ws) {
    const p = pred(w);
    for (const dir of ['inbound', 'outbound'] as const) if (w.obs[dir].trucks >= 2) out.push({ w, dir, obs: w.obs[dir].wait, pred: p[dir] });
  }
  return out;
}

function report(label: string, ps: Pair[], medium: number, high: number) {
  const xs = ps.map((p) => p.pred);
  const ys = ps.map((p) => p.obs);
  const band = (x: number) => (x >= high ? 'high' : x >= medium ? 'medium' : 'low');
  const bands: Record<string, { n: number; obs: number[] }> = {};
  for (const p of ps) (bands[band(p.pred)] ??= { n: 0, obs: [] }).obs.push(p.obs);
  for (const b of Object.values(bands)) b.n = b.obs.length;
  const material = ps.filter((p) => p.obs >= MATERIAL);
  const falseLow = material.filter((p) => band(p.pred) === 'low').length;
  const quiet = ps.filter((p) => p.obs < 2);
  const falseHigh = quiet.filter((p) => band(p.pred) === 'high').length;
  return {
    model: label,
    n: ps.length,
    spearman: r2(spearman(xs, ys)),
    maeMin: r1(mean(ps.map((p) => Math.abs(p.pred - p.obs)))),
    biasMin: r1(mean(ps.map((p) => p.pred - p.obs))),
    bands: Object.fromEntries(['low', 'medium', 'high'].map((b) => [b, bands[b] ? { n: bands[b].n, obsMean: r1(mean(bands[b].obs)), obsP90: r1([...bands[b].obs].sort((a, c) => a - c)[Math.max(0, Math.ceil(0.9 * bands[b].n) - 1)] ?? 0) } : { n: 0 }])),
    materialRushes: material.length,
    falseLowOfMaterial: falseLow,
    falseLowPct: material.length ? r1((falseLow / material.length) * 100) : 0,
    quietRushes: quiet.length,
    falseHighOfQuiet: falseHigh,
  };
}

/** The v1.13 doors figure as a band: under the mark (85%) low, to 100% medium, past it high. */
function reportV113(ws: Window[]) {
  const ps: Pair[] = [];
  for (const w of ws) for (const dir of ['inbound', 'outbound'] as const) if (w.obs[dir].trucks >= 2) ps.push({ w, dir, obs: w.obs[dir].wait, pred: v113(w) });
  return report('v1.13 doors figure', ps, 0.85, 1);
}

// ---------------------------------------------------------------------------------------------------------------

const all = windows();
const train = all.filter((w) => w.train);
const held = all.filter((w) => !w.train);
console.log(`rush windows: ${all.length} (training ${train.length}, held out ${held.length}); directions with 2+ trucks: ${pairs(all, () => ({ inbound: 0, outbound: 0 })).length}`);

// fit the variability factor, the door times and the assignment wait on the training seeds over a grid: least
// squares (`--loss=mae` for least absolute error); the risk marks as configured
let best = DOOR_QUEUE;
if (argv.includes('--fit')) {
  const loss = argv.includes('--loss=mae') ? (e: number) => Math.abs(e) : (e: number) => e * e;
  const unit = { ...DOOR_QUEUE, inScale: 1, outScale: 1 };
  const raw = train.map((w) => ({ w, x: inputs(w, unit) }));
  let bestErr = Infinity;
  for (let v = 0.2; v <= 1.6001; v += 0.1)
    for (let o = 0.6; o <= 2.0001; o += 0.1)
      for (let i = 0.6; i <= 1.8001; i += 0.1)
        for (let a = 0; a <= 2.0001; a += 0.25) {
          const p = { ...DOOR_QUEUE, variability: r2(v), outScale: r2(o), inScale: r2(i), assignMinutes: r2(a) };
          let err = 0;
          let n = 0;
          for (const { w, x } of raw) {
            const q = doorQueues(x.doors, { ...x.inbound, minutesPerTruck: x.inbound.minutesPerTruck * p.inScale }, { ...x.outbound, minutesPerTruck: x.outbound.minutesPerTruck * p.outScale }, p);
            for (const dir of ['inbound', 'outbound'] as const) {
              if (w.obs[dir].trucks < 2) continue;
              err += loss((q.find((k) => k.direction === dir)?.waitMinutes ?? 0) - w.obs[dir].wait);
              n++;
            }
          }
          if (err / n < bestErr) {
            bestErr = err / n;
            best = p;
          }
        }
  console.log(`fitted variability ${best.variability}, door times ×${best.inScale} in, ×${best.outScale} out, assignment ${best.assignMinutes} min (training loss ${r2(bestErr)}; configured ${DOOR_QUEUE.variability}, ×${DOOR_QUEUE.inScale}, ×${DOOR_QUEUE.outScale}, ${DOOR_QUEUE.assignMinutes} min)`);
}
// `--marks=4,8`: the risk marks to judge with (minutes a truck)
const marks = argv.find((a) => a.startsWith('--marks='))?.slice(8).split(',').map(Number);
if (marks) best = { ...best, medium: marks[0]!, high: marks[1]! };

const out: Record<string, unknown> = {};
for (const [name, ws] of [['training', train], ['held out', held]] as const) {
  out[name] = [
    reportV113(ws),
    report('fluid, p90 bursts (option A)', pairs(ws, predictFluid), best.medium, best.high),
    report(`M/G/c door queue (option B, variability ${best.variability})`, pairs(ws, (w) => predictMgc(w, best)), best.medium, best.high),
  ];
}
// by scenario and direction, held out: measured against predicted (option B)
const byScenario: Record<string, unknown> = {};
for (const sc of [...new Set(all.map((w) => w.scenario))]) {
  for (const dir of ['inbound', 'outbound'] as const) {
    const ps = pairs(held.filter((w) => w.scenario === sc), (w) => predictMgc(w, best)).filter((p) => p.dir === dir);
    if (!ps.length) continue;
    const x = ps[0]!.w;
    const inp = inputs(x);
    byScenario[`${sc} ${dir}`] = {
      rushes: ps.length,
      doors: dir === 'inbound' ? inp.doors.inOnly + inp.doors.both : inp.doors.outOnly + inp.doors.both,
      measuredMin: r1(mean(ps.map((p) => p.obs))),
      predictedMin: r1(mean(ps.map((p) => p.pred))),
      v113DoorsPct: Math.round(mean(ps.map((p) => v113(p.w))) * 100),
      lateAWindow: r1(mean(ps.map((p) => p.w.lateWindow))),
    };
  }
}
out.byScenarioHeldOut = byScenario;

// site-days: the status the Contracts tab read at the day's first rush, v1.13's and with the door queue (a high risk
// takes "Room to grow" to "Stretched"), against the day's late shipments and its door waits
function siteDays(ws: Window[]) {
  const days = new Map<string, Window[]>();
  for (const w of ws) (days.get(`${w.scenario}|${w.seed}|${w.site}|${w.day}`) ?? days.set(`${w.scenario}|${w.seed}|${w.site}|${w.day}`, []).get(`${w.scenario}|${w.seed}|${w.site}|${w.day}`)!).push(w);
  const rows: { v113: string; next: string; late: number; wait: number; road: number; risk: string; predicted: number; scenario: string }[] = [];
  for (const list of days.values()) {
    const first = list.find((w) => w.rush === 'am') ?? list[0]!;
    const x = inputs(first, best);
    const q = doorQueues(x.doors, x.inbound, x.outbound, best);
    const v = first.extra.forecast.status;
    const next = v === 'room' && q.some((k) => k.risk === 'high') ? 'stretched' : v;
    // the day's worst direction: trucks' mean wait over both rushes
    let wait = 0;
    for (const dir of ['inbound', 'outbound'] as const) {
      const trucks = list.reduce((a, w) => a + w.obs[dir].trucks, 0);
      const mins = list.reduce((a, w) => a + w.obs[dir].wait * w.obs[dir].trucks, 0);
      if (trucks >= 3) wait = Math.max(wait, mins / trucks);
    }
    const road = list.reduce((a, w) => a + w.obs.inbound.road + w.obs.outbound.road, 0);
    const top = [...q].sort((a, b) => b.waitMinutes - a.waitMinutes)[0];
    rows.push({ v113: v, next, late: first.lateDay, wait, road, risk: top?.risk ?? 'low', predicted: top?.waitMinutes ?? 0, scenario: first.scenario });
  }
  const table = (key: 'v113' | 'next') => {
    const o: Record<string, unknown> = {};
    for (const st of ['room', 'stretched', 'overloaded']) {
      const r = rows.filter((x) => x[key] === st);
      const lates = r.map((x) => x.late).sort((a, b) => a - b);
      o[st] = { siteDays: r.length, latePerDay: r1(mean(lates)), lateP90: lates[Math.max(0, Math.ceil(0.9 * lates.length) - 1)] ?? 0, doorWaitMin: r1(mean(r.map((x) => x.wait))), daysWaitOver5: r.filter((x) => x.wait >= MATERIAL).length };
    }
    return o;
  };
  const moved = rows.filter((x) => x.v113 !== x.next);
  return {
    siteDays: rows.length,
    v113: table('v113'),
    withQueue: table('next'),
    movedToStretched: { n: moved.length, latePerDay: r1(mean(moved.map((x) => x.late))), doorWaitMin: r1(mean(moved.map((x) => x.wait))), scenarios: Object.fromEntries([...new Set(moved.map((x) => x.scenario))].map((sc) => [sc, moved.filter((x) => x.scenario === sc).length])) },
    roomDays: (() => {
      const room = rows.filter((x) => x.v113 === 'room');
      const split = (r: typeof rows) => ({ n: r.length, latePerDay: r1(mean(r.map((x) => x.late))), roadMinPerDay: r1(mean(r.map((x) => x.road))), predictedMin: r1(mean(r.map((x) => x.predicted))) });
      return {
        waitUnder5: split(room.filter((x) => x.wait < MATERIAL)),
        wait5plus: split(room.filter((x) => x.wait >= MATERIAL)),
        byRisk: Object.fromEntries(['low', 'medium', 'high'].map((k) => [k, { ...split(room.filter((x) => x.risk === k)), measuredWait: r1(mean(room.filter((x) => x.risk === k).map((x) => x.wait))) }])),
        wait5plusByScenario: Object.fromEntries([...new Set(room.filter((x) => x.wait >= MATERIAL).map((x) => x.scenario))].map((sc) => [sc, room.filter((x) => x.wait >= MATERIAL && x.scenario === sc).length])),
      };
    })(),
    falseRoomV113: rows.filter((x) => x.v113 === 'room' && x.wait >= MATERIAL).length,
    falseRoomWithQueue: rows.filter((x) => x.next === 'room' && x.wait >= MATERIAL).length,
  };
}
// warnings, direction by direction and rush by rush: v1.13 warned of a door queue with its one-door note (one door
// takes every delivery or every order) or a doors figure at the mark; the door queue warns from its medium risk. Did
// a warning come where trucks waited 5+ minutes a truck (caught), and where they waited under 2 (a false alarm)?
function warnings(ws: Window[], p: DoorQueueParams) {
  let material = 0;
  let quiet = 0;
  const caught = { v113: 0, queue: 0 };
  const alarms = { v113: 0, queue: 0 };
  const flagged = { v113: 0, queue: 0 };
  const flaggedWait = { v113: [] as number[], queue: [] as number[] };
  for (const w of ws) {
    const x = inputs(w, p);
    const q = doorQueues(x.doors, x.inbound, x.outbound, p);
    for (const dir of ['inbound', 'outbound'] as const) {
      const o = w.obs[dir];
      if (o.trucks < 2) continue;
      const doors = dir === 'inbound' ? x.doors.inOnly + x.doors.both : x.doors.outOnly + x.doors.both;
      const v = doors === 1 || v113(w) >= 0.85;
      const n = (q.find((k) => k.direction === dir)?.risk ?? 'low') !== 'low';
      if (o.wait >= MATERIAL) {
        material++;
        if (v) caught.v113++;
        if (n) caught.queue++;
      }
      if (o.wait < 2) {
        quiet++;
        if (v) alarms.v113++;
        if (n) alarms.queue++;
      }
      if (v) {
        flagged.v113++;
        flaggedWait.v113.push(o.wait);
      }
      if (n) {
        flagged.queue++;
        flaggedWait.queue.push(o.wait);
      }
    }
  }
  const pcOf = (a: number, b: number) => (b ? r1((a / b) * 100) : 0);
  return {
    material,
    quiet,
    v113: { flagged: flagged.v113, caughtPct: pcOf(caught.v113, material), falseAlarmPct: pcOf(alarms.v113, quiet), meanWaitFlagged: r1(mean(flaggedWait.v113)) },
    queue: { flagged: flagged.queue, caughtPct: pcOf(caught.queue, material), falseAlarmPct: pcOf(alarms.queue, quiet), meanWaitFlagged: r1(mean(flaggedWait.queue)) },
  };
}
if (argv.includes('--sweep')) {
  for (const m of [3, 3.5, 4, 4.5, 5, 6]) {
    const p = { ...best, medium: m };
    const t = warnings(train, p);
    console.log(`medium mark ${m} min: training caught ${t.queue.caughtPct}% false alarms ${t.queue.falseAlarmPct}% (v1.13 ${t.v113.caughtPct}% / ${t.v113.falseAlarmPct}%)`);
  }
}
out.warningsTraining = warnings(train, best);
out.warningsHeldOut = warnings(held, best);
out.siteDaysTraining = siteDays(train);
out.siteDaysHeldOut = siteDays(held);
out.params = best;
console.log(JSON.stringify(out, null, 1));

if (csvOut) {
  const lines = ['scenario,seed,site,day,rush,train,dir,trucks,measured_min,max_queue,road_min,mgc_min,fluid_min,v113_docks,late_window,late_day'];
  for (const w of all) {
    const m = predictMgc(w, best);
    const f = predictFluid(w);
    for (const dir of ['inbound', 'outbound'] as const) lines.push([w.scenario, w.seed, w.site, w.day, w.rush, w.train ? 1 : 0, dir, w.obs[dir].trucks, r2(w.obs[dir].wait), w.obs[dir].maxQueue, r1(w.obs[dir].road), r2(m[dir]), r2(f[dir]), r2(v113(w)), w.lateWindow, w.lateDay].join(','));
  }
  writeFileSync(csvOut, lines.join('\n'));
}
