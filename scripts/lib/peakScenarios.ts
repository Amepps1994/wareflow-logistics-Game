/**
 * The multi-day regression suite's scenarios (scripts/peaks.ts), shared with the workload audit
 * (scripts/workload-audit.ts) so both play the same sites, seeds and staged events. See peaks.ts for what each is.
 */
import { createInitialState, createSiteState } from '../../src/game/simulation/createInitialState';
import type { Simulation } from '../../src/game/simulation/Simulation';
import { Network } from '../../src/game/simulation/Network';
import { makeContext } from '../../src/game/simulation/context';
import { breakDown } from '../../src/game/systems/eventSystem';
import { TICK } from '../../src/game/config/balance';
import { clockString, hourOf } from '../../src/utils/format';
import type { Forklift, UpgradeId } from '../../src/types/game';
import { CareerPlayer, type PlayerOptions } from './careerPlayer';

export const SEEDS12 = [20481, 7, 99, 1, 2, 3, 11, 42, 123, 555, 777, 2026];
export const SEEDS6 = SEEDS12.slice(0, 6);

export interface Run {
  net: Network;
  home: Simulation;
  player: CareerPlayer;
}

export interface Scenario {
  name: string;
  hours: number;
  seeds: number[];
  build(seed: number): Run;
  /** Staged events for one run, judged once a sim second before the tick (D, F). */
  stager?(): (run: Run, staged: string[]) => void;
  /** Save and load at day 3's evening peak and run on beside the unbroken run (E). */
  reload?: boolean;
}

export function careerRun(seed: number, start: 'unit' | 'classic', opts: PlayerOptions): Run {
  const first = createInitialState({ tutorial: false, seed, start });
  const net = new Network([first]);
  const home = net.active;
  return { net, home, player: new CareerPlayer(opts, home, net) };
}

/** Buy upgrades for a staged site with cash that is taken back afterwards (the site starts with what it had). */
export function equip(run: Run, ups: UpgradeId[]): void {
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

export function regionalRun(seed: number, opts: PlayerOptions, forklifts: number): Run {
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
export function regionalStage(): (run: Run, staged: string[]) => void {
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

export const SCENARIOS: Scenario[] = [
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
