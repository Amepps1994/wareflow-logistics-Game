/**
 * View-models for the site network: one row per site for the site menu, with
 * the live state of open sites and what it takes to open the others.
 */
import type { GameState } from '../../types/game';
import type { Network } from '../simulation/Network';
import { SITES, type SiteId } from '../config/sites';
import { siteSize, type WarehouseSize } from '../config/warehouse';
import { getLayout } from '../layout/siteLayout';
import { isOnSite, storageCounts } from '../simulation/helpers';

export type SiteRowStatus = 'active' | 'open' | 'available' | 'locked';

export interface SiteRow {
  id: SiteId;
  code: string;
  name: string;
  short: string;
  status: SiteRowStatus;
  /** Storage use 0..100 (open sites). */
  full: number;
  docked: number;
  docks: number;
  forklifts: number;
  waiting: number;
  /** Things that need the player: open decisions, contract offers and renewals waiting, offline docks, near-full storage. */
  alerts: number;
  revenueToday: number;
  openCost: number;
  unlockLevel: number;
  /** Company reputation it needs to open. */
  minReputation: number;
  /** Its building's size: open sites as they stand, the others as they would open. */
  size: WarehouseSize;
  /** Why it cannot be opened right now (null when it can, or is open). */
  blocker: string | null;
  pitch: string;
}

export interface SiteLive {
  full: number;
  docked: number;
  docks: number;
  forklifts: number;
  waiting: number;
  alerts: number;
  revenueToday: number;
}

export function siteLive(s: GameState): SiteLive {
  const L = getLayout(s);
  const c = storageCounts(s, L);
  const full = c.capacity ? Math.round((c.used / c.capacity) * 100) : 0;
  const waiting = Object.values(s.trucks).filter((t) => isOnSite(t) && (t.status === 'waitingAtGate' || t.status === 'queued' || t.status === 'waiting')).length;
  const offline = Object.values(s.docks).filter((d) => d.status === 'offline').length;
  const decisions = s.events.filter((e) => !e.resolved).length;
  // offers and renewals expire unanswered, so they count while they wait
  const offers = s.contracts.offers.length;
  return {
    full,
    docked: Object.values(s.docks).filter((d) => d.status === 'occupied').length,
    docks: Object.keys(s.docks).length,
    forklifts: Object.keys(s.forklifts).length,
    waiting,
    alerts: decisions + offers + offline + (full >= 90 ? 1 : 0),
    revenueToday: Math.round(s.economy.revenueToday),
  };
}

export function siteRows(n: Network): SiteRow[] {
  return SITES.map((def) => {
    const sim = n.sites.get(def.id);
    const live = sim ? siteLive(sim.state) : null;
    const reputation = n.active.state.reputation;
    const status: SiteRowStatus = sim ? (def.id === n.activeId ? 'active' : 'open') : n.progress.level >= def.unlockLevel && reputation >= def.minReputation ? 'available' : 'locked';
    return {
      id: def.id,
      code: def.code,
      name: def.name,
      short: def.short,
      status,
      full: live?.full ?? 0,
      docked: live?.docked ?? 0,
      docks: live?.docks ?? def.start.docks,
      forklifts: live?.forklifts ?? def.forklifts,
      waiting: live?.waiting ?? 0,
      alerts: live?.alerts ?? 0,
      revenueToday: live?.revenueToday ?? 0,
      openCost: def.openCost,
      unlockLevel: def.unlockLevel,
      minReputation: def.minReputation,
      size: sim ? siteSize(sim.state) : def.size,
      blocker: sim ? null : n.openBlocker(def.id),
      pitch: def.pitch,
    };
  });
}
