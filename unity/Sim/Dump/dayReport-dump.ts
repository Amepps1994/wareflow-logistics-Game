/**
 * Runs the TypeScript simulation headless from the same openings and to the same ticks as views-dump.ts, and dumps what
 * the end-of-day report card (src/game/ui-model/dayReport.ts) makes of the states there, for the C# port's DayReportTests
 * to compare word for word:
 *   npx.cmd tsx unity/Sim/Dump/dayReport-dump.ts <out.json>   (from the repository root; gzip the output for the fixtures)
 * At each checkpoint: the newest day on record, the report as the HUD's card asks for it (no day given) and for every
 * day on record (and the day after, which none has), again with the trucks held up at the sorting area or the gate (for
 * the advice those causes get), what the upgrades "bought" so far were expected to ease against what that day showed,
 * and the day's choices (services, off-peak deliveries, rebookings), on the states as they are and with those choices
 * made. One more scenario, 'network', runs three sites side by side (Southfield, Riverside and
 * Regional) as one company, for the report's rows per site and the lines that name the site.
 * The C# test (DayReportTests) builds the same object; keep the two in step.
 */
import { writeFileSync } from 'node:fs';
import { createInitialState, createSiteState, emptyState } from '../../../src/game/simulation/createInitialState';
import { Simulation } from '../../../src/game/simulation/Simulation';
import type { DayRecord, GameState, MaintenanceEntry } from '../../../src/types/game';
import { canBuyUpgrade, type SiteId } from '../../../src/game/config/sites';
import { afterAction, dayReport, lastRecordedDay, yourChoices, type DecisionNote } from '../../../src/game/ui-model/dayReport';
import { queueEase, upgradeChanges } from '../../../src/game/ui-model/upgradeImpact';
import { capacityForecast, upgradeModelled } from '../../../src/game/systems/capacityForecast';
import { UPGRADES } from '../../../src/game/config/upgrades';

const outPath = process.argv[2] ?? 'dayReport-ts.json';
const DAY = 259200;
/** The game store's session the notes are kept for (another session's notes are never read). */
const SESSION = 1;

/** Ticks at which the report is written: a few early, then every eighth of a day (as views-dump.ts). */
function checkpoints(days: number): number[] {
  const early = [0, 300, 3000, 10000, 30000];
  const later: number[] = [];
  for (let t = DAY / 8; t <= days * DAY; t += DAY / 8) later.push(t);
  return [...early, ...later];
}

function site(id: SiteId, seed: number): GameState {
  const base = emptyState(seed);
  return createSiteState(id, { seed, time: 0, tick: 0, day: 1, cash: 60000, reputation: 72, progress: { ...base.progress, level: 3 } });
}

const scenarios: { name: string; days: number; make: () => GameState[] }[] = [
  { name: 'classic', days: 3, make: () => [createInitialState({ tutorial: false, seed: 20481 })] },
  { name: 'classic-77', days: 2, make: () => [createInitialState({ tutorial: false, seed: 77 })] },
  { name: 'classic-tutorial', days: 1, make: () => [createInitialState({ tutorial: true, seed: 20481 })] },
  { name: 'unit', days: 3, make: () => [createInitialState({ tutorial: false, seed: 20481, start: 'unit' })] },
  { name: 'unit-5', days: 2, make: () => [createInitialState({ tutorial: false, seed: 5, start: 'unit' })] },
  { name: 'riverside', days: 2, make: () => [site('riverside', 31)] },
  { name: 'regional', days: 2, make: () => [site('regional', 47)] },
  { name: 'network', days: 3, make: () => [createInitialState({ tutorial: false, seed: 20481 }), site('riverside', 31), site('regional', 47)] },
];

/**
 * What the Upgrades tab notes when the player buys an upgrade (UpgradesPanel's buy): for every upgrade the forecast models
 * and the site could buy now, the limits it moves and the door waits it shortens. Then a few notes the card never makes
 * but afterAction must read rightly: another session's, a new limit with two door waits, a tie between two limits with a
 * wait the pattern does not match, nothing left once the limits with no figure after are dropped, and a site not in play.
 */
function noteDecisions(states: GameState[], notes: DecisionNote[]): void {
  for (const s of states) {
    const siteId = s.siteId as SiteId;
    const now = capacityForecast(s);
    let first: DecisionNote | null = null;
    for (const u of UPGRADES) {
      if (!upgradeModelled(u.id) || !canBuyUpgrade(s, u.id)) continue;
      const then = capacityForecast(s, { upgrade: u.id });
      const expects = upgradeChanges(now, then);
      const waits = queueEase(now, then);
      if (!expects.length) continue;
      const n: DecisionNote = { session: SESSION, siteId, upgrade: u.id, name: u.name, day: s.day, expects, ...(waits ? { waits } : {}) };
      notes.push(n);
      first ??= n;
    }
    if (first) notes.push({ ...first, session: SESSION + 1 });
    notes.push({
      session: SESSION,
      siteId,
      upgrade: 'sortingArea',
      name: 'Sorting area',
      day: s.day,
      expects: [
        { id: 'sorting', a: null, b: null },
        { id: 'sorters', a: null, b: 40 + (s.day % 7) },
      ],
      waits: 'Wait for a door at the rush: about 12 min → about 5 min; Wait for the order door at the rush: about 9 min → a few minutes (estimate).',
    });
    notes.push({
      session: SESSION,
      siteId,
      upgrade: 'extraDock',
      name: 'Additional loading dock',
      day: s.day,
      expects: [
        { id: 'doorLanes', a: 60, b: 61 },
        { id: 'docks', a: 92, b: 74 },
        { id: 'forklifts', a: 70, b: 52 },
      ],
      waits: 'Doors free sooner (estimate).',
    });
    notes.push({ session: SESSION, siteId, upgrade: 'fastCharger', name: 'Fast charger', day: s.day, expects: [{ id: 'charging', a: 50, b: null }] });
    notes.push({ session: SESSION, siteId: 'eastport', upgrade: 'buyForklift', name: 'Forklift', day: s.day, expects: [{ id: 'forklifts', a: 90, b: 70 }] });
  }
}

/**
 * The site with the choices the day report reads made (on a copy: the simulation never sees them): forklift services,
 * caught faults and called-off services every seven game hours back from now, off-peak deliveries for every other
 * contract, and rebookings on the newest day on record, counted from the trucks on the books.
 */
function choicesMade(s: GameState, day: number): GameState {
  const ids = Object.keys(s.forklifts);
  const kinds: MaintenanceEntry['kind'][] = ['serviced', 'caught', 'serviced', 'cancelled', 'booked', 'caught', 'caught'];
  const extra: MaintenanceEntry[] = [];
  for (let k = 11; k >= 0; k--) {
    const kind = kinds[k % kinds.length]!;
    extra.push({ at: s.time - k * 7 * 360 - 37, forkliftId: ids.length ? ids[k % ids.length]! : 'FL-01', kind, cost: kind === 'serviced' ? (k % 2 ? 400 : 250) : 0 });
  }
  const active = Object.fromEntries(Object.entries(s.contracts.active).map(([id, c], i) => [id, i % 2 === 0 ? { ...c, terms: { ...c.terms, offPeak: true } } : c]));
  const n = Object.keys(s.trucks).length;
  const moved = (n % 4) + (n % 3);
  return {
    ...s,
    maintenance: { rng: s.maintenance?.rng ?? 0, log: [...(s.maintenance?.log ?? []), ...extra] },
    contracts: { ...s.contracts, active },
    appointments: { day, free: n % 4, charged: n % 3, fees: (n % 3) * 60, later: moved - Math.floor(moved / 3), earlier: Math.floor(moved / 3) },
  };
}

/** A site's day records with the trucks held up longer at the sorting area (even days) or the gate (odd), turn about between sites. */
function heldDays(s: GameState, j: number): DayRecord[] {
  return s.economy.days.map((r) => ({
    ...r,
    delays: { ...r.delays, ...((r.day + j) % 2 === 0 ? { sorting: (r.delays?.sorting ?? 0) + 3000 } : { gate: (r.delays?.gate ?? 0) + 2400 }) },
  }));
}

/** `f` read with every site's day records held up (heldDays), the records put back after: the advice crewing and the sorters get. */
function withHeldUp<T>(states: GameState[], f: () => T): T {
  const was = states.map((s) => s.economy.days);
  states.forEach((s, j) => (s.economy.days = heldDays(s, j)));
  try {
    return f();
  } finally {
    states.forEach((s, j) => (s.economy.days = was[j]!));
  }
}

/** Everything the day report card reads, in one object (DayReportTests.ReportOf builds the same). */
function report(states: GameState[], notes: DecisionNote[]): unknown {
  const last = lastRecordedDay(states);
  const recorded = [...new Set(states.flatMap((s) => s.economy.days.map((d) => d.day)))].sort((a, b) => a - b);
  const days = [...recorded, last + 1];
  const made = states.map((s) => choicesMade(s, last));
  const held = withHeldUp(states, () => days.map((day) => dayReport(states, day)));
  return {
    last,
    report: dayReport(states),
    days: days.map((day, k) => ({
      day,
      report: dayReport(states, day),
      held: held[k],
      after: afterAction(states, notes, SESSION, day),
      choices: yourChoices(states, day),
      made: yourChoices(made, day),
    })),
  };
}

const out: Record<string, { tick: number; report: unknown }[]> = {};
for (const sc of scenarios) {
  const sims = sc.make().map((s) => new Simulation(s));
  const notes: DecisionNote[] = [];
  const shots: { tick: number; report: unknown }[] = [];
  let i = 0;
  const started = Date.now();
  for (const at of checkpoints(sc.days)) {
    while (i < at) {
      for (const sim of sims) {
        sim.tick();
        if (i % 60 === 0) sim.drainEffects();
      }
      i++;
    }
    const states = sims.map((sim) => sim.state);
    noteDecisions(states, notes);
    shots.push({ tick: at, report: JSON.parse(JSON.stringify(report(states, notes))) });
  }
  out[sc.name] = shots;
  console.log(`${sc.name}: ${shots.length} snapshots to tick ${i} in ${((Date.now() - started) / 1000).toFixed(1)} s (${notes.length} notes)`);
}
writeFileSync(outPath, JSON.stringify(out));
console.log(`wrote ${outPath}`);
