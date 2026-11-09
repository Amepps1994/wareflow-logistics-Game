/**
 * The TypeScript tests' shared helpers (tests/harness.ts, tests/invariants.ts) run on the TypeScript game, for the
 * C# port of them (WareFlow.Sim.Tests/Ported/Harness.cs and Sim/Simulation/Invariants.cs; checked by
 * Ported/HarnessTests.cs and Ported/InvariantsTests.cs) to be compared with:
 *   npx.cmd tsx unity/Sim/Dump/harness-dump.ts <out.json>   (from the repository root; gzip the output for the fixtures)
 *
 * - runs: each opening as harness() makes it, run in steps (an exact half tick rounded as Math.round rounds it, a
 *   condition that stops a run early, one that never holds), quieted, its racks filled, an open decision resolved, the
 *   classic unit made from it; the state's fingerprint after each step (in a canonical form, see canon(): its SHA-256
 *   and length), what run() returned and the tick it stopped on, the effects left undrained and the context's modifiers;
 * - spread: fingerprints of { ...s, key: value }; numbers: String(x) and JSON.stringify(x) for some 2,600 numbers;
 * - natural: whole openings run for six game hours, with every invariant list and the footprint depth and overlap of
 *   every pair of forklifts near each other, every ten game minutes;
 * - footprints: depth and overlap of two forklifts set at a grid of offsets and headings, loaded and empty;
 * - corruptions: four states (two quiet moments, two busy ones), each broken in one way at a time, and what every
 *   invariant check says about it, word for word.
 * The C# side builds the same steps and corruptions from its own state; keep the two in step.
 */
import { writeFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { autoResolve, classicUnit, fillRacks, fingerprint, harness, quiet, type Harness } from '../../../tests/harness';
import { checkInvariants, footprintDepth, footprintsOverlap, lockViolations, numberViolations, palletViolations, taskViolations } from '../../../tests/invariants';
import type { NewGameOptions } from '../../../src/game/simulation/createInitialState';
import type { Forklift, GameState } from '../../../src/types/game';

const outPath = process.argv[2] ?? 'harness-ts.json';

const sha = (text: string) => createHash('sha256').update(text, 'utf8').digest('hex');

/**
 * A JSON value written with every object's keys sorted (by UTF-16 code units) and its null members left out. The C#
 * state writes its members in declaration order and leaves an optional member out when it is null, where this game
 * keeps the order its objects were built in and writes `holdX: null`; this form is the same for the same values, so
 * the C# side (HarnessTests.Canonical) can compare a state's fingerprint with this one's.
 */
function canon(x: unknown): string {
  if (x === null || x === undefined) return 'null';
  if (Array.isArray(x)) return `[${x.map(canon).join(',')}]`;
  if (typeof x === 'object') {
    const o = x as Record<string, unknown>;
    const keys = Object.keys(o).filter((k) => o[k] !== null && o[k] !== undefined).sort();
    return `{${keys.map((k) => `${JSON.stringify(k)}:${canon(o[k])}`).join(',')}}`;
  }
  return JSON.stringify(x);
}

/** The fingerprint (tests/harness.ts), read back and written in the canonical form: its SHA-256 and length. */
const print = (s: unknown) => {
  const t = canon(JSON.parse(fingerprint(s as GameState)));
  return { sha: sha(t), length: t.length };
};

/** The openings, as the tests ask the harness for them. */
const OPENINGS: Record<string, Partial<NewGameOptions>> = {
  default: {},
  unit: { start: 'unit' },
  tutorial: { tutorial: true },
  'classic-3': { start: 'classic', seed: 3 },
  'tutorial-unit-11': { tutorial: true, seed: 11, start: 'unit' },
};

// ---------------------------------------------------------------------------------------------------------------------
// runs
// ---------------------------------------------------------------------------------------------------------------------

type Step = Record<string, unknown>;

function runs(opts: Partial<NewGameOptions>): Step[] {
  const h = harness(opts);
  const out: Step[] = [];
  const at = (name: string, extra: Step = {}) => out.push({ name, tick: h.s.tick, effects: h.sim.effects.length, print: print(h.s), ...extra });
  at('open', { racks: h.L().rackSlotIds.length, mods: JSON.parse(JSON.stringify(h.ctx().mods)), dt: h.ctx().dt });
  // 0.15 s is 4.5 ticks: Math.round makes it 5 (a banker's rounding 4); 1.75 s is 52.5, made 53
  at('half-tick', { ret: h.run(0.15) });
  at('half-tick-2', { ret: h.run(1.75) });
  at('until-tick', { ret: h.run(60, () => h.s.tick >= 437) });
  at('until-never', { ret: h.run(20, () => false) });
  at('until-at-once', { ret: h.run(20, () => true) });
  at('zero', { ret: h.run(0) });
  at('zero-until', { ret: h.run(0, () => h.s.tick % 2 === 0) });
  at('minute', { ret: h.run(60) });
  quiet(h.s);
  at('quiet', {
    nextEventAt: h.s.scheduler.nextEventAt,
    nextOfferAt: h.s.contracts.nextOfferAt,
    contracts: Object.values(h.s.contracts.active).map((c) => [c.id, c.nextInAt, c.nextOutAt]),
  });
  at('quiet-run', { ret: h.run(900) });
  const filled = fillRacks(h);
  at('fill', { pallets: filled.map((p) => [p.id, p.sku, p.units, p.lot, p.variant, (p.loc as { slotId: string }).slotId]), invariants: checkInvariants(h.s) });
  at('fill-again', { pallets: fillRacks(h, 'WTR-24').map((p) => p.id) });
  at('fill-run', { ret: h.run(300), invariants: checkInvariants(h.s), mods: JSON.parse(JSON.stringify(h.ctx().mods)) });
  return out;
}

/** A fresh opening run until a decision is open, then resolved with its default option. */
function decisions(opts: Partial<NewGameOptions>): Step[] {
  const h = harness(opts);
  const out: Step[] = [];
  const open = () => h.s.events.filter((e) => !e.resolved).map((e) => [e.id, e.defaultOption]);
  const found = h.run(6 * 3600, () => h.s.events.some((e) => !e.resolved));
  out.push({ name: 'found', ret: found, tick: h.s.tick, open: open(), print: print(h.s) });
  autoResolve(h);
  out.push({ name: 'resolved', tick: h.s.tick, open: open(), events: h.s.events.map((e) => [e.id, e.resolved]), print: print(h.s) });
  out.push({ name: 'after', ret: h.run(120), tick: h.s.tick, print: print(h.s), invariants: checkInvariants(h.s) });
  // a second pass with nothing open does nothing
  autoResolve(h);
  out.push({ name: 'again', tick: h.s.tick, print: print(h.s) });
  return out;
}

/** classicUnit() on a fresh unit and the game it plays. */
function classicUnitRuns(): Step[] {
  const h = harness({ start: 'unit' });
  const back = classicUnit(h.s);
  const out: Step[] = [{ name: 'converted', same: back === h.s, print: print(h.s) }];
  out.push({ name: 'run', ret: h.run(900), tick: h.s.tick, print: print(h.s), invariants: checkInvariants(h.s) });
  return out;
}

const out: Record<string, unknown> = {};

const runsOut: Record<string, Step[]> = {};
for (const [name, opts] of Object.entries(OPENINGS)) runsOut[name] = runs(opts);
out.runs = runsOut;
out.decisions = { default: decisions({}), 'classic-3': decisions({ start: 'classic', seed: 3 }), unit: decisions({ start: 'unit' }) };
out.classicUnit = classicUnitRuns();
// fingerprint of a state with a field replaced, as { ...s, traffic: ... } makes it in the tests
{
  const h = harness();
  h.run(30);
  out.spread = {
    whole: print(h.s),
    traffic: print({ ...h.s, traffic: { buckets: [] } }),
    maintenance: print({ ...h.s, maintenance: harness({ seed: 9 }).s.maintenance }),
    added: print({ ...h.s, extra: 1.5 }),
  };
}
// numbers as String(x) and JSON.stringify print them (the fingerprint's numbers, and Js.S on the C# side)
{
  const nums: number[] = [1, -1, 0.1, 0.5, 1 / 3, -2 / 3, 1e-6, 1e-7, 9.999999e-7, 1.0000001e-6, 1e21, 9.99999999999999e20, 1e20, 123456789012345680,
    2 ** 53, 2 ** 53 + 2, -(2 ** 60), 1e15, 1e15 + 0.5, 4503599627370495.5, 1e16, 5e-324, 1.7976931348623157e308, -9.690219952617733e-6,
    0.000001234, 123.456, 1e-5, 0.00001, 1.5e-7, 25, 1e100, 1.2e-100, 0.1 + 0.2, 100, 1234567, -0.000123, 3.3000000000000007];
  let seed = 12345;
  const rnd = () => (seed = (seed * 1103515245 + 12345) % 2147483648) / 2147483648;
  for (let i = 0; i < 2000; i++) nums.push((rnd() * 2 - 1) * 10 ** (Math.floor(rnd() * 60) - 30));
  for (let i = 0; i < 300; i++) nums.push(Math.round((rnd() - 0.5) * 10 ** Math.floor(rnd() * 23)));
  for (let i = 0; i < 300; i++) nums.push(Math.round(rnd() * 2000 - 1000) / 10 ** Math.floor(rnd() * 9));
  // x itself as 17 significant digits: a JSON integer past 2^63 would be read back through BigInteger, not as this double
  out.numbers = nums.map((x) => [x.toExponential(16), String(x), JSON.stringify(x)]);
}
console.log('runs done');

// ---------------------------------------------------------------------------------------------------------------------
// natural: the invariants and footprints on whole games
// ---------------------------------------------------------------------------------------------------------------------

const NATURAL: { name: string; make: () => Harness }[] = [
  { name: 'default', make: () => harness() },
  { name: 'unit', make: () => harness({ start: 'unit' }) },
  { name: 'classic-unit', make: () => {
    const h = harness({ start: 'unit', seed: 5 });
    classicUnit(h.s);
    return h;
  } },
  { name: 'tutorial', make: () => harness({ tutorial: true, seed: 11 }) },
];

/** Every pair of forklifts within 5 m of each other on both axes: their ids, depth and overlap. */
function pairs(s: GameState): unknown[] {
  const fl = Object.values(s.forklifts);
  const o: unknown[] = [];
  for (let i = 0; i < fl.length; i++) {
    for (let j = 0; j < fl.length; j++) {
      if (i === j) continue;
      const a = fl[i]!;
      const b = fl[j]!;
      if (Math.abs(a.x - b.x) > 5 || Math.abs(a.z - b.z) > 5) continue;
      o.push([a.id, b.id, footprintDepth(a, b), footprintsOverlap(a, b)]);
    }
  }
  return o;
}

const natural: Record<string, unknown[]> = {};
for (const n of NATURAL) {
  const h = n.make();
  const shots: unknown[] = [];
  const started = Date.now();
  for (let k = 0; k <= 36; k++) {
    if (k) h.run(60); // ten game minutes
    shots.push({ tick: h.s.tick, invariants: checkInvariants(h.s), pairs: pairs(h.s) });
  }
  natural[n.name] = shots;
  console.log(`natural ${n.name}: ${shots.length} snapshots to tick ${h.s.tick} in ${((Date.now() - started) / 1000).toFixed(1)} s`);
}
out.natural = natural;

// ---------------------------------------------------------------------------------------------------------------------
// footprints on a grid
// ---------------------------------------------------------------------------------------------------------------------

{
  const base = harness().s.forklifts['FL-01']!;
  const grid: unknown[] = [];
  const HB = [0, 0.3, Math.PI / 2, -1.2];
  for (const ah of [0, 0.7]) {
    for (const hb of HB) {
      for (let i = -8; i <= 8; i++) {
        for (let j = -5; j <= 5; j++) {
          for (const load of [0, 1, 2, 3]) {
            const a: Forklift = { ...base, x: base.x, z: base.z, heading: ah, carried: load & 1 ? 'P-A' : null };
            const b: Forklift = { ...base, id: 'FL-B', x: base.x + i * 0.55, z: base.z + j * 0.45, heading: hb, carried: load & 2 ? 'P-B' : null };
            grid.push([a.x, a.z, a.heading, a.carried, b.x, b.z, b.heading, b.carried, footprintDepth(a, b), footprintsOverlap(a, b)]);
          }
        }
      }
    }
  }
  // far apart on one axis only, and exactly 5 m apart
  for (const [dx, dz] of [[5, 0], [0, 5], [5.01, 0], [0, -5.01], [-5, 4.99], [12, 0.2]] as const) {
    const a: Forklift = { ...base, heading: 0.1, carried: null };
    const b: Forklift = { ...base, x: base.x + dx, z: base.z + dz, heading: 0.1, carried: null };
    grid.push([a.x, a.z, a.heading, a.carried, b.x, b.z, b.heading, b.carried, footprintDepth(a, b), footprintsOverlap(a, b)]);
  }
  out.footprints = grid;
  console.log(`footprints: ${grid.length}`);
}

// ---------------------------------------------------------------------------------------------------------------------
// corruptions: each breaks one thing, and every check is asked what it sees
// ---------------------------------------------------------------------------------------------------------------------

/** A free general rack position (no pallet, not reserved), first in the layout's order. */
function freeRack(h: Harness, s: GameState): string {
  const L = h.L();
  return L.rackSlotIds.find((id) => L.slots[id]!.zone === 'general' && !s.slots[id]!.palletId && !s.slots[id]!.reservedBy)!;
}
const slotPallet = (s: GameState) => Object.values(s.pallets).find((p) => p.loc.kind === 'slot')!;
const forklifts = (s: GameState) => Object.values(s.forklifts);
const idleMember = (s: GameState) => Object.values(s.staff).find((m) => !m.pushing && !m.train?.length)!; // every opening has someone free

/** Each corruption returns false when the state has nothing to break that way (the C# side must agree). */
const CORRUPTIONS: Record<string, (s: GameState, h: Harness) => boolean> = {
  'lock-ghost-holder': (s) => {
    s.locks['test:zone'] = 'FL-99';
    return true;
  },
  'lock-unknown-to-holder': (s) => {
    s.locks['test:zone'] = forklifts(s)[0]!.id;
    return true;
  },
  'lock-unheld': (s) => {
    forklifts(s)[0]!.locks.push('test:zone');
    return true;
  },
  'lock-shared': (s) => {
    const [f1, f2] = forklifts(s);
    f1!.locks.push('test:zone');
    f2!.locks.push('test:zone');
    s.locks['test:zone'] = f1!.id;
    return true;
  },
  'lock-stolen': (s) => {
    const e = Object.entries(s.locks)[0];
    if (!e) return false;
    const g = forklifts(s).find((f) => f.id !== e[1])!;
    s.locks[e[0]] = g.id;
    return true;
  },
  'lock-null-holder': (s) => {
    (s.locks as Record<string, string | null>)['test:zone'] = null;
    return true;
  },
  'slot-emptied': (s) => {
    const p = slotPallet(s);
    s.slots[(p.loc as { slotId: string }).slotId]!.palletId = null;
    return true;
  },
  'slot-double': (s, h) => {
    s.slots[freeRack(h, s)]!.palletId = slotPallet(s).id;
    return true;
  },
  'slot-ghost-pallet': (s, h) => {
    s.slots[freeRack(h, s)]!.palletId = 'P-00000';
    return true;
  },
  'truck-missing': (s) => {
    slotPallet(s).loc = { kind: 'truck', truckId: 'TRK-0000' };
    return true;
  },
  'truck-twice': (s) => {
    const t = Object.values(s.trucks).find((x) => x.cargo.length > 0);
    if (!t) return false;
    t.cargo.push(t.cargo[0]!);
    return true;
  },
  'truck-foreign': (s) => {
    const t = Object.values(s.trucks).find((x) => x.cargo.length > 0);
    if (!t) return false;
    t.cargo.push(slotPallet(s).id);
    return true;
  },
  'truck-empty-cargo-ghost': (s) => {
    const t = Object.values(s.trucks)[0];
    if (!t) return false;
    t.cargo.push('P-00000');
    return true;
  },
  'forklift-empty-handed': (s) => {
    const f = forklifts(s).find((x) => !x.carried);
    if (!f) return false;
    slotPallet(s).loc = { kind: 'forklift', forkliftId: f.id };
    return true;
  },
  'forklift-missing': (s) => {
    slotPallet(s).loc = { kind: 'forklift', forkliftId: 'FL-99' };
    return true;
  },
  'forklift-phantom-load': (s) => {
    const f = forklifts(s).find((x) => !x.carried);
    if (!f) return false;
    f.carried = slotPallet(s).id;
    return true;
  },
  'forklift-ghost-load': (s) => {
    const f = forklifts(s).find((x) => !x.carried);
    if (!f) return false;
    f.carried = 'P-00000';
    return true;
  },
  'staff-not-pushing': (s) => {
    slotPallet(s).loc = { kind: 'staff', memberId: idleMember(s).id };
    return true;
  },
  'staff-missing': (s) => {
    slotPallet(s).loc = { kind: 'staff', memberId: 'ST-999' };
    return true;
  },
  'staff-push-unheld': (s, h) => {
    const m = idleMember(s);
    const p = slotPallet(s);
    const e = freeRack(h, s);
    p.loc = { kind: 'staff', memberId: m.id };
    m.pushing = p.id;
    m.pushTo = e;
    return true;
  },
  'staff-push-held': (s, h) => {
    const m = idleMember(s);
    const p = slotPallet(s);
    const e = freeRack(h, s);
    p.loc = { kind: 'staff', memberId: m.id };
    m.pushing = p.id;
    m.pushTo = e;
    s.slots[e]!.reservedBy = `push:${m.id}`;
    return true;
  },
  'staff-train-held': (s, h) => {
    const m = idleMember(s);
    const p = slotPallet(s);
    const e = freeRack(h, s);
    p.loc = { kind: 'staff', memberId: m.id };
    m.train = [{ id: p.id, to: e }];
    s.slots[e]!.reservedBy = `push:${m.id}`;
    return true;
  },
  'staff-train-unheld': (s, h) => {
    const m = idleMember(s);
    const p = slotPallet(s);
    const e = freeRack(h, s);
    p.loc = { kind: 'staff', memberId: m.id };
    m.train = [{ id: 'P-00000', to: 'nowhere' }, { id: p.id, to: e }];
    s.slots[e]!.reservedBy = 'T-0000';
    return true;
  },
  'push-reservation-orphan': (s, h) => {
    s.slots[freeRack(h, s)]!.reservedBy = `push:${idleMember(s).id}`;
    return true;
  },
  'push-reservation-nobody': (s, h) => {
    s.slots[freeRack(h, s)]!.reservedBy = 'push:ST-999';
    return true;
  },
  'belt-reservation-orphan': (s, h) => {
    s.slots[freeRack(h, s)]!.reservedBy = `belt:${slotPallet(s).id}`;
    return true;
  },
  'conveyor-bad': (s, h) => {
    const e = freeRack(h, s);
    slotPallet(s).loc = { kind: 'conveyor', dockId: 'D1', seg: 'test-seg', s: -1, ps: 0, lane: e, held: 0 };
    return true;
  },
  'conveyor-nan': (s) => {
    const d = Object.values(s.docks).find((x) => x.conveyor) ?? Object.values(s.docks)[0]!;
    slotPallet(s).loc = { kind: 'conveyor', dockId: d.id, seg: 'test-seg', s: NaN, ps: 0, lane: null, held: 0 };
    return true;
  },
  'conveyor-infinite': (s) => {
    const d = Object.values(s.docks).find((x) => x.conveyor) ?? Object.values(s.docks)[0]!;
    slotPallet(s).loc = { kind: 'conveyor', dockId: d.id, seg: 'test-seg', s: Infinity, ps: 0, lane: null, held: 0 };
    return true;
  },
  'conveyor-held': (s, h) => {
    const d = Object.values(s.docks).find((x) => x.conveyor);
    if (!d) return false;
    const p = slotPallet(s);
    const e = freeRack(h, s);
    p.loc = { kind: 'conveyor', dockId: d.id, seg: 'test-seg', s: 0, ps: 0, lane: e, held: 0 };
    s.slots[e]!.reservedBy = `belt:${p.id}`;
    return true;
  },
  'pallet-task-gone': (s) => {
    slotPallet(s).taskId = 'T-0000';
    return true;
  },
  'slot-task-gone': (s, h) => {
    s.slots[freeRack(h, s)]!.reservedBy = 'T-0000';
    return true;
  },
  'task-active-unowned': (s) => {
    const t = Object.values(s.tasks).find((x) => x.status === 'pending');
    if (!t) return false;
    t.status = 'active';
    t.forkliftId = null;
    return true;
  },
  'task-active-other': (s) => {
    const t = Object.values(s.tasks).find((x) => x.status === 'pending');
    const f = forklifts(s).find((x) => x.taskId);
    if (!t || !f) return false;
    t.status = 'active';
    t.forkliftId = f.id;
    return true;
  },
  'task-active-ghost': (s) => {
    const t = Object.values(s.tasks).find((x) => x.status === 'pending');
    if (!t) return false;
    t.status = 'active';
    t.forkliftId = 'FL-99';
    return true;
  },
  'forklift-task-gone': (s) => {
    const f = forklifts(s).find((x) => !x.taskId);
    if (!f) return false;
    f.taskId = 'T-0000';
    return true;
  },
  'forklift-task-pending': (s) => {
    const f = forklifts(s).find((x) => x.taskId);
    if (!f) return false;
    s.tasks[f.taskId!]!.status = 'pending';
    return true;
  },
  'forklift-task-null-owner': (s) => {
    const f = forklifts(s).find((x) => x.taskId);
    if (!f) return false;
    s.tasks[f.taskId!]!.forkliftId = null;
    return true;
  },
  'forklift-task-done': (s) => {
    const f = forklifts(s).find((x) => x.taskId);
    if (!f) return false;
    s.tasks[f.taskId!]!.status = 'done';
    return true;
  },
  'charger-orphan': (s) => {
    const c = Object.values(s.chargers)[0];
    if (!c) return false;
    c.forkliftId = forklifts(s).find((f) => f.chargerId !== c.id)!.id;
    return true;
  },
  'charger-ghost': (s) => {
    const c = Object.values(s.chargers)[0];
    if (!c) return false;
    c.forkliftId = 'FL-99';
    return true;
  },
  'forklift-charger-ghost': (s) => {
    const f = forklifts(s).find((x) => !x.chargerId);
    if (!f) return false;
    f.chargerId = 'CH-99';
    return true;
  },
  'numbers': (s) => {
    const [f1, f2] = forklifts(s);
    f1!.x = NaN;
    f1!.battery = Infinity;
    f1!.stepProgress = -Infinity;
    f2!.heading = NaN;
    f2!.fork = 1e21;
    f2!.speed = -0;
    return true;
  },
  'step-negative': (s) => {
    forklifts(s)[0]!.stepIndex = -1;
    return true;
  },
  'step-past': (s) => {
    const f = forklifts(s).find((x) => x.steps.length > 0);
    if (!f) return false;
    f.stepIndex = f.steps.length + 1;
    return true;
  },
  'step-at-end': (s) => {
    const f = forklifts(s).find((x) => x.steps.length > 0);
    if (!f) return false;
    f.stepIndex = f.steps.length;
    return true;
  },
  'step-none': (s) => {
    const f = forklifts(s).find((x) => x.steps.length === 0);
    if (!f) return false;
    f.stepIndex = 4;
    return true;
  },
  'many': (s, h) => {
    const [f1, f2] = forklifts(s);
    s.locks['test:zone'] = 'FL-99';
    f2!.locks.push('test:other');
    slotPallet(s).taskId = 'T-0000';
    s.slots[freeRack(h, s)]!.reservedBy = 'T-0001';
    f1!.z = NaN;
    return true;
  },
  // what a busy floor has in hand, undone one piece at a time
  'lock-forgotten': (s) => {
    const f = forklifts(s).find((x) => x.locks.length > 0);
    if (!f) return false;
    f.locks = [];
    return true;
  },
  'lock-released': (s) => {
    const z = Object.keys(s.locks)[0];
    if (!z) return false;
    delete s.locks[z];
    return true;
  },
  'forklift-drops-load': (s) => {
    const f = forklifts(s).find((x) => x.carried);
    if (!f) return false;
    f.carried = null;
    return true;
  },
  'push-unreserve': (s) => {
    const m = Object.values(s.staff).find((x) => x.pushing && x.pushTo);
    if (!m) return false;
    s.slots[m.pushTo!]!.reservedBy = null;
    return true;
  },
  'push-dropped': (s) => {
    const m = Object.values(s.staff).find((x) => x.pushing);
    if (!m) return false;
    delete m.pushing;
    return true;
  },
  'belt-unreserve': (s) => {
    const p = Object.values(s.pallets).find((x) => x.loc.kind === 'conveyor' && x.loc.lane);
    if (!p || p.loc.kind !== 'conveyor') return false;
    s.slots[p.loc.lane!]!.reservedBy = null;
    return true;
  },
  'belt-lane-moved': (s, h) => {
    const p = Object.values(s.pallets).find((x) => x.loc.kind === 'conveyor' && x.loc.lane);
    if (!p || p.loc.kind !== 'conveyor') return false;
    p.loc.lane = freeRack(h, s);
    return true;
  },
  'dock-conveyor-removed': (s) => {
    const p = Object.values(s.pallets).find((x) => x.loc.kind === 'conveyor');
    if (!p || p.loc.kind !== 'conveyor') return false;
    delete s.docks[p.loc.dockId]!.conveyor;
    return true;
  },
  'truck-gone': (s) => {
    const t = Object.values(s.trucks).find((x) => x.cargo.length > 0);
    if (!t) return false;
    delete s.trucks[t.id];
    return true;
  },
  'task-deleted': (s) => {
    const f = forklifts(s).find((x) => x.taskId);
    if (!f) return false;
    delete s.tasks[f.taskId!];
    return true;
  },
};

/** A moment with locks held, jobs under way and waiting, a forklift carrying and a truck with cargo aboard. */
const busyFloor = (h: Harness) => () => {
  const s = h.s;
  const fl = Object.values(s.forklifts);
  return Object.keys(s.locks).length > 0 && Object.values(s.tasks).some((t) => t.status === 'pending') && fl.some((f) => f.carried) && fl.some((f) => f.taskId) && Object.values(s.trucks).some((t) => t.cargo.length > 0);
};

/** At the hub: besides locks and jobs, a cage pushed by a sorter and one on the belt bound for its lane. */
const busyHub = (h: Harness) => () => {
  const s = h.s;
  return Object.keys(s.locks).length > 0 && Object.values(s.forklifts).some((f) => f.taskId) && Object.values(s.staff).some((m) => m.pushing) && Object.values(s.pallets).some((p) => p.loc.kind === 'conveyor' && !!p.loc.lane) && Object.values(s.trucks).some((t) => t.cargo.length > 0);
};

const BASES: { name: string; make: () => Harness }[] = [
  { name: 'classic', make: () => {
    const h = harness();
    h.run(600);
    return h;
  } },
  { name: 'unit', make: () => {
    const h = harness({ start: 'unit' });
    h.run(1500);
    return h;
  } },
  { name: 'classic-busy', make: () => {
    const h = harness();
    h.run(3600, busyFloor(h));
    return h;
  } },
  { name: 'unit-busy', make: () => {
    const h = harness({ start: 'unit' });
    h.run(4 * 3600, busyHub(h));
    return h;
  } },
];

const corruptions: Record<string, unknown> = {};
for (const b of BASES) {
  const h = b.make();
  const base = structuredClone(h.s);
  const res: Record<string, unknown> = { tick: h.s.tick, clean: checkInvariants(h.s) };
  for (const [name, fn] of Object.entries(CORRUPTIONS)) {
    const s = structuredClone(base);
    const applied = fn(s, h);
    res[name] = {
      applied,
      locks: lockViolations(s),
      pallets: palletViolations(s),
      tasks: taskViolations(s),
      numbers: numberViolations(s),
      all: checkInvariants(s),
    };
  }
  corruptions[b.name] = res;
  console.log(`corruptions on ${b.name} at tick ${h.s.tick}`);
}
out.corruptions = corruptions;

writeFileSync(outPath, JSON.stringify(out));
console.log(`wrote ${outPath}`);
