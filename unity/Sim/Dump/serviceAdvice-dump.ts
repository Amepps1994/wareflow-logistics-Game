/**
 * Runs the TypeScript simulation headless from the same openings and checkpoints as views-dump.ts and dumps what the
 * forklift service advice (src/game/ui-model/serviceAdvice.ts) makes of the state, for the C# port's tests
 * (ServiceAdviceTests) to compare word for word:
 *   npx.cmd tsx unity/Sim/Dump/serviceAdvice-dump.ts <out.json>   (from the repository root; gzip the output for the fixtures)
 *
 * At each checkpoint the advice is read as the HUD reads it: serviceAdvice(s) over the fleet list (FleetSection), and
 * servicePriority(s, f) for each forklift's panel (ForkliftPanel, with its default advice), with coverLeft(s, f) beside.
 * A headless game never pays a call-out nor books a service, so the same reading is also taken with the state nudged the
 * way a player would leave it, then put back exactly before the run goes on (the C# test applies the same nudges):
 *   paid      two "Repair <forklift>" call-outs in the ledger (the player pays call-outs);
 *   serviced  one call-out, and the fleet's services in turn: in service, booked for tonight, cover running out in
 *             18 h, covered for 43 h, cover run out, never serviced (by each forklift's place in the fleet, mod 6);
 *   waited    the same services with no call-out (the player waits breakdowns out);
 *   tight     three call-outs and $4,100 in hand (cash is tight).
 * Keep the nudges in step with ServiceAdviceTests.
 */
import { writeFileSync } from 'node:fs';
import { createInitialState, createSiteState, emptyState } from '../../../src/game/simulation/createInitialState';
import { Simulation } from '../../../src/game/simulation/Simulation';
import type { GameState } from '../../../src/types/game';
import type { SiteId } from '../../../src/game/config/sites';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../../../src/game/config/balance';
import { coverLeft, serviceAdvice, servicePriority } from '../../../src/game/ui-model/serviceAdvice';

const outPath = process.argv[2] ?? 'serviceAdvice-ts.json';
const DAY = 259200;
const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

/** Ticks at which the advice is written: a few early, then every eighth of a day (as views-dump.ts). */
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

const scenarios: { name: string; days: number; make: () => GameState }[] = [
  { name: 'classic', days: 3, make: () => createInitialState({ tutorial: false, seed: 20481 }) },
  { name: 'classic-77', days: 2, make: () => createInitialState({ tutorial: false, seed: 77 }) },
  { name: 'classic-tutorial', days: 1, make: () => createInitialState({ tutorial: true, seed: 20481 }) },
  { name: 'unit', days: 3, make: () => createInitialState({ tutorial: false, seed: 20481, start: 'unit' }) },
  { name: 'unit-5', days: 2, make: () => createInitialState({ tutorial: false, seed: 5, start: 'unit' }) },
  { name: 'riverside', days: 2, make: () => site('riverside', 31) },
  { name: 'regional', days: 2, make: () => site('regional', 47) },
];

/** What the HUD reads (ServiceAdviceTests.Read builds the same). */
function read(s: GameState): unknown {
  return {
    advice: serviceAdvice(s),
    forklifts: Object.values(s.forklifts).map((f) => ({ id: f.id, coverLeft: coverLeft(s, f), priority: servicePriority(s, f) })),
  };
}

/** `n` breakdown call-outs paid, on the fleet's forklifts in turn, for the length of `fn`. */
function withCallOuts<T>(s: GameState, n: number, fn: () => T): T {
  const ids = Object.keys(s.forklifts);
  const ledger = s.economy.ledger;
  const length = ledger.length;
  for (let k = 0; k < n && ids.length > 0; k++) ledger.push({ t: s.time, kind: 'fee', amount: -600, label: `Repair ${ids[k % ids.length]}` });
  try {
    return fn();
  } finally {
    ledger.length = length;
  }
}

/** The fleet's services in turn (see above), for the length of `fn`. */
function withServices<T>(s: GameState, fn: () => T): T {
  const fl = Object.values(s.forklifts);
  const saved = fl.map((f) => ({ f, serviceUntil: f.serviceUntil, servicedAt: f.servicedAt, serviceAt: f.serviceAt }));
  fl.forEach((f, i) => {
    switch (i % 6) {
      case 0:
        f.serviceUntil = s.time + 40 * SIM_SECONDS_PER_GAME_MINUTE;
        f.servicedAt = f.serviceUntil;
        break;
      case 1:
        f.serviceAt = s.time + 2 * HOUR;
        break;
      case 2:
        f.servicedAt = s.time - 30 * HOUR;
        break;
      case 3:
        f.servicedAt = s.time - 5 * HOUR;
        break;
      case 4:
        f.servicedAt = s.time - 60 * HOUR;
        break;
    }
  });
  try {
    return fn();
  } finally {
    for (const v of saved) {
      if (v.serviceUntil === undefined) delete v.f.serviceUntil;
      else v.f.serviceUntil = v.serviceUntil;
      if (v.servicedAt === undefined) delete v.f.servicedAt;
      else v.f.servicedAt = v.servicedAt;
      if (v.serviceAt === undefined) delete v.f.serviceAt;
      else v.f.serviceAt = v.serviceAt;
    }
  }
}

/** `cash` in hand, for the length of `fn`. */
function withCash<T>(s: GameState, cash: number, fn: () => T): T {
  const was = s.economy.cash;
  s.economy.cash = cash;
  try {
    return fn();
  } finally {
    s.economy.cash = was;
  }
}

/** Every reading at one checkpoint (ServiceAdviceTests.Readings builds the same). */
function readings(s: GameState): unknown {
  return {
    base: read(s),
    paid: withCallOuts(s, 2, () => read(s)),
    serviced: withCallOuts(s, 1, () => withServices(s, () => read(s))),
    waited: withServices(s, () => read(s)),
    tight: withCallOuts(s, 3, () => withCash(s, 4100, () => read(s))),
  };
}

const out: Record<string, { tick: number; views: unknown }[]> = {};
for (const sc of scenarios) {
  const sim = new Simulation(sc.make());
  const shots: { tick: number; views: unknown }[] = [];
  let i = 0;
  const started = Date.now();
  for (const at of checkpoints(sc.days)) {
    while (i < at) {
      sim.tick();
      if (i % 60 === 0) sim.drainEffects();
      i++;
    }
    shots.push({ tick: at, views: JSON.parse(JSON.stringify(readings(sim.state))) });
  }
  out[sc.name] = shots;
  console.log(`${sc.name}: ${shots.length} snapshots to tick ${i} in ${((Date.now() - started) / 1000).toFixed(1)} s`);
}
writeFileSync(outPath, JSON.stringify(out));
console.log(`wrote ${outPath}`);
