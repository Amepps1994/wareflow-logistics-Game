/**
 * What an upgrade would change, before it is bought: the rush-hour workload from the Contracts tab's estimate
 * (contractSystem.workload) now and with the upgrade, for the upgrades that model covers (another forklift, the
 * speed kit, automated sorting, another dock), and whether it goes at what is holding the site up today (the
 * delay breakdown and the forklifts' congestion). Every figure is an estimate from that one model, and says so.
 */
import type { Dock, GameState, UpgradeId } from '../../types/game';
import { workload } from '../systems/contractSystem';
import { delayView, fleetCongestion, lostText } from './delays';
import { loadTone } from './contracts';
import type { Tone } from './describe';

export interface UpgradeImpact {
  /** "Forklift workload at the busiest hour 92% → about 81% (estimate)", or '' where the model does not apply. */
  load: string;
  loadTone: Tone;
  /** Whether it goes at today's biggest hold-up, or would add to one ('' when there is nothing to say). */
  fit: string;
  fitTone: Tone;
}

/** The site as it would be with one more level of `id`, for the workload estimate (null: the estimate does not change). */
function withUpgrade(s: GameState, id: UpgradeId): GameState | null {
  const upgrades = { ...s.upgrades, [id]: (s.upgrades[id] ?? 0) + 1 };
  switch (id) {
    case 'buyForklift': {
      const any = Object.values(s.forklifts)[0];
      if (!any) return null;
      return { ...s, upgrades, forklifts: { ...s.forklifts, '~new': { ...any, id: '~new' } } };
    }
    case 'extraDock': {
      const any = Object.values(s.docks)[0];
      if (!any) return null;
      const dock: Dock = { ...any, id: '~new', mode: 'any', conveyor: undefined, truckId: null, queue: [] };
      return { ...s, upgrades, docks: { ...s.docks, '~new': dock } };
    }
    case 'forkliftSpeed':
    case 'automatedSorting':
      return { ...s, upgrades };
    default:
      return null;
  }
}

const pct = (x: number) => `${Math.round(x * 100)}%`;

export function upgradeImpact(s: GameState, id: UpgradeId): UpgradeImpact {
  const out: UpgradeImpact = { load: '', loadTone: 'neutral', fit: '', fitTone: 'neutral' };
  const after = withUpgrade(s, id);
  if (after && Object.values(s.contracts.active).some((c) => c.status === 'active')) {
    const now = workload(s);
    const then = workload(after);
    const dock = id === 'extraDock';
    const a = dock ? now.peakDocks : now.peakForklifts;
    const b = dock ? then.peakDocks : then.peakForklifts;
    const what = dock ? 'Dock workload' : 'Forklift workload';
    out.load =
      Math.round(b * 100) === Math.round(a * 100)
        ? `${what} at the busiest hour stays about ${pct(a)}${id === 'buyForklift' ? ': no operator is rostered for another forklift' : ''} (estimate).`
        : `${what} at the busiest hour ${pct(a)} → about ${pct(b)} (estimate).`;
    out.loadTone = loadTone(b);
  }
  // does it go at what held the site up today?
  const jam = fleetCongestion(s);
  const delays = delayView(s);
  const top = delays.advice;
  const row = top ? delays.rows.find((r) => r.cause === top.cause) : undefined;
  if (id === 'buyForklift' && jam.congested) {
    out.fit = `Your forklifts spent ${pct(jam.share)} of their working time today waiting on each other: another one adds to the queues.`;
    out.fitTone = 'warn';
  } else if (id === 'buyForklift' && top?.cause === 'lanes' && row) {
    // jobs held back for full lanes: the lanes are the limit, not the forklifts
    out.fit = `Trucks lost ${lostText(row.minutes)} today while their jobs waited for lanes that had all the forklifts they take: another one would mostly wait too.`;
    out.fitTone = 'warn';
  } else if (top && row && !top.congested && top.upgrade === id) {
    out.fit = `Goes at today's biggest hold-up: ${row.label.toLowerCase()}, ${lostText(row.minutes)} lost so far.`;
    out.fitTone = 'good';
  } else if (top?.congested && top.upgrade === id) {
    out.fit = 'Spreads the forklift traffic that held trucks up today over more lanes.';
    out.fitTone = 'good';
  }
  return out;
}
