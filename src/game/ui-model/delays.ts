/**
 * View models for the delay breakdown: where today's truck time went, why
 * late shipments were late, and the biggest thing to fix.
 */
import type { DelayCause, GameState, Shipment, UpgradeId } from '../../types/game';
import { DELAY, DELAY_CAUSES } from '../config/delays';
import { canBuyUpgrade, needsBiggerSize } from '../config/sites';
import { isHub } from '../config/warehouse';
import { UPGRADE_BY_ID } from '../config/upgrades';
import { gameMinutes } from '../../utils/format';
import { capacityForecast } from '../systems/capacityForecast';

export interface DelayRow {
  cause: DelayCause;
  label: string;
  /** Game minutes lost (summed over trucks). */
  minutes: number;
  /** Share of all time lost (0..1). */
  share: number;
  /** Late shipments today with this as the main cause. */
  late: number;
  external: boolean;
}

export interface DelayAdvice {
  cause: DelayCause;
  title: string;
  detail: string;
  upgrade?: UpgradeId;
  staff?: boolean;
  /** The fleet is congested: more forklifts would mostly add to the queues (the advice says what helps instead). */
  congested?: boolean;
}

export interface DelayView {
  rows: DelayRow[];
  totalMinutes: number;
  lateToday: number;
  /** The biggest cause the site can do something about, if it matters. */
  advice: DelayAdvice | null;
}

/** "45 min", "3.2 h". */
export function lostText(minutes: number): string {
  return minutes < 90 ? `${Math.round(minutes)} min` : `${(minutes / 60).toFixed(1)} h`;
}

/** Below this many game minutes lost in a day, nothing needs fixing. */
export const ADVICE_MIN = 20;

/** A fleet waiting this share of its working time (or more) for lanes and each other is congested. */
export const CONGESTED_SHARE = 0.25;
/** Forklift game minutes of work today before congestion is judged (a quiet morning says nothing). */
const CONGESTION_MIN_WORK = 60;

/**
 * How congested the site's forklifts are today: the share of their working time spent waiting for a lane or held
 * up in traffic, and the fleet size. `congested` when that share is high enough, with three forklifts or more, that
 * another forklift would mostly join the queues.
 */
export function fleetCongestion(s: GameState): { share: number; forklifts: number; congested: boolean } {
  const work = s.metrics.forkliftWorkToday ?? 0;
  const wait = s.metrics.forkliftWaitToday ?? 0;
  const forklifts = Object.keys(s.forklifts).length;
  const share = work > 0 ? wait / work : 0;
  return { share, forklifts, congested: forklifts >= 3 && gameMinutes(work) >= CONGESTION_MIN_WORK && share >= CONGESTED_SHARE };
}

/** The advice for trucks waiting on forklifts when the forklifts are already waiting on each other. */
function congestionAdvice(s: GameState, share: number, forklifts: number): { detail: string; upgrade?: UpgradeId } {
  const pct = Math.round(share * 100);
  const oneDoor = s.settings.forkliftsPerDoor !== 1;
  const parts = [
    `Your ${forklifts} forklifts spent ${pct}% of their working time today waiting for lanes and each other, so another forklift would mostly join the queue.`,
    oneDoor ? 'Set Forklifts per door to One (Settings, Operations) so spare forklifts take other work instead of queueing at a door;' : '',
    canBuyUpgrade(s, 'extraDock') ? 'another dock spreads the trucks over more lanes;' : '',
    canBuyUpgrade(s, 'forkliftSpeed') ? 'the speed kit gets each forklift through the junctions sooner.' : 'faster turnarounds come from dock checkers at the doors.',
  ].filter(Boolean);
  return { detail: parts.join(' '), upgrade: canBuyUpgrade(s, 'extraDock') ? 'extraDock' : canBuyUpgrade(s, 'forkliftSpeed') ? 'forkliftSpeed' : undefined };
}

/**
 * Why the conveyor backed up to the door (every sort lane full), as the capacity forecast reads the site: the sorters
 * falling behind (null: the usual advice about sorters stands), the sorting area's one-forklift lane, or the forklifts
 * busy elsewhere while sorted pallets wait to go to the racks.
 */
export function sortingAdvice(s: GameState): { detail: string; upgrade?: UpgradeId; staff: boolean } | null {
  // a hub's chutes are cleared by its sorters alone (no forklift lane, no put-away): the advice about them stands
  if (isHub(s)) return null;
  const f = capacityForecast(s);
  const u = (id: 'sorting' | 'sorters' | 'forklifts') => f.dimensions.find((d) => d.id === id)?.utilisation ?? 0;
  if (u('sorters') >= Math.max(u('sorting'), u('forklifts'))) return null;
  const open = (id: UpgradeId) => canBuyUpgrade(s, id);
  if (u('sorting') >= u('forklifts')) {
    return {
      detail: `Every sort lane was full, so the conveyor backed up to the door. The sorters kept up: the limit is the sorting area's lane, which takes one forklift at a time (about ${Math.round(u('sorting') * 100)}% of what it can take at the rush). ${open('forkliftSpeed') ? 'The speed kit shortens each visit; beyond that, weigh' : 'Weigh'} offers that add deliveries.`,
      upgrade: open('forkliftSpeed') ? 'forkliftSpeed' : undefined,
      staff: false,
    };
  }
  return {
    detail: `Every sort lane was full, so the conveyor backed up to the door. The sorters kept up: the forklifts that take sorted pallets to the racks were busy elsewhere (about ${Math.round(u('forklifts') * 100)}% of the fleet at the rush). ${open('buyForklift') ? 'Another forklift' : 'The speed kit'} clears the lanes sooner.`,
    upgrade: open('buyForklift') ? 'buyForklift' : open('forkliftSpeed') ? 'forkliftSpeed' : undefined,
    staff: false,
  };
}

/**
 * What helps with a cause at this site: DELAY's advice, unless it names an upgrade the site cannot buy. A building with
 * no room for another dock or rack line is told that growing it makes room (the upgrade stays, so the Upgrades button
 * leads to its size); one that already has all it can take gets the rest of the advice without it. A parcel hub's
 * conveyor backs up when its sorters fall behind: no sort lanes, racks or put-away forklifts there.
 */
export function causeAdvice(s: GameState, cause: DelayCause): { detail: string; upgrade?: UpgradeId } {
  if (cause === 'sorting' && isHub(s)) {
    return { detail: 'Every chute in the sort hall was full, so the line backed up to the inbound doors: more sorters on each shift scan the cages and push them to the holding rows sooner.' };
  }
  const def = DELAY[cause];
  const up = def.upgrade;
  if (!up || canBuyUpgrade(s, up)) return { detail: def.advice, upgrade: up };
  if (def.adviceGrow && needsBiggerSize(UPGRADE_BY_ID[up], s)) return { detail: def.adviceGrow, upgrade: up };
  return { detail: def.adviceHave ?? def.advice };
}

export function delayView(s: GameState): DelayView {
  const today = s.metrics.delayToday ?? {};
  const late = s.metrics.lateByCause ?? {};
  let total = 0;
  for (const c of DELAY_CAUSES) total += Math.round(gameMinutes(today[c] ?? 0));
  const rows: DelayRow[] = DELAY_CAUSES.map((c) => {
    // whole minutes keep the view stable between refreshes
    const minutes = Math.round(gameMinutes(today[c] ?? 0));
    return { cause: c, label: DELAY[c].label, minutes, share: total > 0 ? Math.round((minutes / total) * 100) / 100 : 0, late: late[c] ?? 0, external: !!DELAY[c].external };
  })
    .filter((r) => r.minutes >= 1 || r.late > 0)
    .sort((a, b) => b.minutes - a.minutes || DELAY_CAUSES.indexOf(a.cause) - DELAY_CAUSES.indexOf(b.cause));
  const top = rows.find((r) => !r.external && r.minutes >= ADVICE_MIN);
  // only point at an upgrade the site can still buy (or grow into)
  const base = top ? causeAdvice(s, top.cause) : null;
  // trucks waiting on forklifts that are themselves waiting on each other: more forklifts is not the answer
  const jam = top?.cause === 'forklift' ? fleetCongestion(s) : null;
  const jamAdvice = jam?.congested ? congestionAdvice(s, jam.share, jam.forklifts) : null;
  // the conveyor backing up: the sorters, the sorting area's lane or the forklifts clearing it, as the forecast reads it
  const sortWhy = top?.cause === 'sorting' ? sortingAdvice(s) : null;
  const instead = jamAdvice ?? sortWhy;
  const advice: DelayAdvice | null = top
    ? {
        cause: top.cause,
        title: `${DELAY[top.cause].label}: ${lostText(top.minutes)} lost today`,
        detail: instead?.detail ?? base!.detail,
        upgrade: instead ? instead.upgrade : base!.upgrade,
        staff: !jamAdvice && sortWhy ? sortWhy.staff : DELAY[top.cause].staff,
        congested: !!jamAdvice,
      }
    : null;
  return { rows, totalMinutes: total, lateToday: s.metrics.lateToday, advice };
}

/** One shipment's losses, biggest first (game minutes, at least one). */
export function shipmentDelays(sh: Shipment): { cause: DelayCause; label: string; minutes: number }[] {
  return DELAY_CAUSES.map((c) => ({ cause: c, label: DELAY[c].label, minutes: gameMinutes(sh.delays?.[c] ?? 0) }))
    .filter((r) => r.minutes >= 1)
    .sort((a, b) => b.minutes - a.minutes);
}

/** "31 min" in all, or '' if it lost nothing: whole minutes per cause added up, so it agrees with shipmentDelayText's causes. */
export function shipmentLostText(sh: Shipment): string {
  const rows = shipmentDelays(sh);
  return rows.length ? lostText(rows.reduce((a, r) => a + Math.round(r.minutes), 0)) : '';
}

/**
 * "31 min · 25 min waiting for a dock, 6 min waiting for forklifts" (the biggest two causes), "6 min waiting for
 * forklifts" when there is only one, or '' if it lost nothing.
 */
export function shipmentDelayText(sh: Shipment): string {
  const rows = shipmentDelays(sh);
  if (!rows.length) return '';
  const causes = rows
    .slice(0, 2)
    .map((r) => `${lostText(r.minutes)} ${r.label.toLowerCase()}`)
    .join(', ');
  return rows.length === 1 ? causes : `${shipmentLostText(sh)} · ${causes}`;
}
