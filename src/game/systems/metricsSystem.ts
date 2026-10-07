/**
 * MetricsSystem — utilisation accounting and periodic samples for charts.
 * Pure read helpers for derived KPIs live at the bottom so the UI can use them.
 */
import type { GameState } from '../../types/game';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import type { SiteLayout } from '../layout/siteLayout';
import type { SimContext } from '../simulation/context';
import { isDockedStatus, isOnSite, stockOnHand, storageCounts } from '../simulation/helpers';

const GAME_HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

export function metricsSystem(ctx: SimContext): void {
  const { s, dt } = ctx;
  const m = s.metrics;
  let online = 0;
  let busy = 0;
  for (const d of Object.values(s.docks)) {
    if (d.status === 'offline') continue;
    online++;
    const t = d.truckId ? s.trucks[d.truckId] : undefined;
    if (t && (isDockedStatus(t) || t.status === 'docking')) busy++;
  }
  m.dockBusy += busy * dt;
  m.dockTotal += Math.max(1, online) * dt;
  for (const f of Object.values(s.forklifts)) {
    m.forkliftTotal += dt;
    if (f.status !== 'idle' && f.status !== 'charging' && f.status !== 'broken') m.forkliftBusy += dt;
  }
  // throughput window: keep one game hour of move stamps
  if (s.tick % 30 === 0) {
    const cutoff = s.time - GAME_HOUR;
    while (m.moveStamps.length && m.moveStamps[0]! < cutoff) m.moveStamps.shift();
  }
  // chart samples every 10 game minutes
  if (s.time - m.lastSampleAt >= SIM_SECONDS_PER_GAME_MINUTE * 10) {
    m.lastSampleAt = s.time;
    m.series.push({
      t: s.time,
      stock: stockOnHand(s, ctx.L),
      onTime: onTimeRate(s) * 100,
      dockUtil: dockUtilization(s) * 100,
      cash: s.economy.cash,
      throughput: throughputPerHour(s),
      queue: Object.values(s.trucks).filter((t) => isOnSite(t) && (t.status === 'waitingAtGate' || t.status === 'queued')).length,
    });
    if (m.series.length > 72) m.series.shift();
  }
}

export function onTimeRate(s: GameState): number {
  const w = s.metrics.onTimeWindow;
  return w.length ? w.filter(Boolean).length / w.length : 1;
}

export function dockUtilization(s: GameState): number {
  return s.metrics.dockTotal > 0 ? s.metrics.dockBusy / s.metrics.dockTotal : 0;
}

export function forkliftUtilization(s: GameState): number {
  return s.metrics.forkliftTotal > 0 ? s.metrics.forkliftBusy / s.metrics.forkliftTotal : 0;
}

/** Pallet moves completed in the last game hour. */
export function throughputPerHour(s: GameState): number {
  const cutoff = s.time - GAME_HOUR;
  let n = 0;
  for (let i = s.metrics.moveStamps.length - 1; i >= 0; i--) {
    if (s.metrics.moveStamps[i]! < cutoff) break;
    n++;
  }
  return n;
}

export function average(xs: number[]): number {
  return xs.length ? xs.reduce((a, b) => a + b, 0) / xs.length : 0;
}

export function warehouseUtilization(s: GameState, L: SiteLayout): number {
  const c = storageCounts(s, L);
  return c.capacity ? c.used / c.capacity : 0;
}
