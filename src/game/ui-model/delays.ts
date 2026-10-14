/**
 * View models for the delay breakdown: where today's truck time went, why
 * late shipments were late, and the biggest thing to fix.
 */
import type { DelayCause, GameState, Shipment, UpgradeId } from '../../types/game';
import { DELAY, DELAY_CAUSES } from '../config/delays';
import { canBuyUpgrade } from '../config/sites';
import { gameMinutes } from '../../utils/format';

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
  // only point at an upgrade the site can still buy
  const upgrade = top ? DELAY[top.cause].upgrade : undefined;
  const advice: DelayAdvice | null = top
    ? {
        cause: top.cause,
        title: `${DELAY[top.cause].label}: ${lostText(top.minutes)} lost today`,
        detail: DELAY[top.cause].advice,
        upgrade: upgrade && canBuyUpgrade(s.siteId, s.upgrades, upgrade) ? upgrade : undefined,
        staff: DELAY[top.cause].staff,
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
