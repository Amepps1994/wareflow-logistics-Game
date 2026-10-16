/**
 * The daily target, a different challenge each day in turn (DAILY_KINDS):
 * - shipments: complete enough shipments across the company by midnight, with at least DAILY.onTime of them on time;
 * - punctual: fewer shipments, but DAILY.punctualOnTime of them on time;
 * - profit: close the day with at least a net result (revenue less costs and penalties) set from the clients' pay.
 * It follows the clients under contract (more clients, a bigger target and a bigger reward), is scaled to the hours
 * left in the day when it is set, and pays at midnight. Days met in a row build a streak that raises the reward; a
 * missed day starts it again. The network sets and judges it (Network.checkDaily).
 */
import type { DailyKind, DailyTarget, GameState } from '../../types/game';
import { dailyValue } from '../systems/contractSystem';

export const DAILY = {
  /** On-time share a shipments day needs. */
  onTime: 0.9,
  /**
   * Share of the clients' booked shipments a day the shipments target asks for. A site keeping up completes a little
   * more than it books (renewals and new clients come in during the day), so a day that falls behind misses.
   */
  share: 0.9,
  /** On-time share a punctual day needs, and the part of a shipments day's count it asks for. */
  punctualOnTime: 0.97,
  punctualShare: 0.7,
  /**
   * A profit day's net result, as a share of what the clients pay in a day: a site that runs well nets 50-60% of it
   * once wages, running costs and penalties are paid, so a day with too many repairs, penalties or idle crews misses.
   */
  profitShare: 0.45,
  /** Never fewer shipments than this (for a whole day). */
  min: 6,
  /** Reward per shipment of a shipments day's count, before the kind's and the streak's bonus. */
  perShipment: 25,
  /** Each day of the streak adds this share to the reward, up to streakCap days. */
  streakStep: 0.25,
  streakCap: 4,
  /** XP for a target met. */
  xp: 50,
};

/** The kinds in the order the days take them: day 1 (the first after the guided shift) asks for shipments. */
export const DAILY_KINDS: readonly DailyKind[] = ['shipments', 'punctual', 'profit'];

/** What each kind is called on the card and in its notices. */
export const DAILY_KIND_NAME: Record<DailyKind, string> = { shipments: 'Shipments day', punctual: 'Punctual day', profit: 'Profit day' };

/** A punctual or profit day is the harder ask, so it pays more. */
const KIND_REWARD: Record<DailyKind, number> = { shipments: 1, punctual: 1.25, profit: 1.25 };

/** The day's kind, in turn. */
export function dailyKind(day: number): DailyKind {
  return DAILY_KINDS[(((Math.max(1, Math.floor(day)) - 1) % DAILY_KINDS.length) + DAILY_KINDS.length) % DAILY_KINDS.length]!;
}

/** A target's kind (one from before kinds asks for shipments). */
export const kindOf = (t: DailyTarget): DailyKind => t.kind ?? 'shipments';

/** Shipments a day the clients book across the company (orders, and most of their deliveries). */
export function bookedShipments(states: GameState[]): number {
  let n = 0;
  for (const s of states) for (const c of Object.values(s.contracts.active)) if (c.status === 'active') n += c.terms.outPerDay + c.terms.inPerDay * 0.8;
  return n;
}

/** What the clients under contract across the company pay in a day, as their offers stated it. */
export function bookedValue(states: GameState[]): number {
  let v = 0;
  for (const s of states) for (const c of Object.values(s.contracts.active)) if (c.status === 'active') v += dailyValue(c.terms);
  return v;
}

/** The streak bonus on a reward: +25% a day, up to +100%. */
export function streakMultiplier(streak: number): number {
  return 1 + DAILY.streakStep * Math.min(Math.max(0, streak), DAILY.streakCap);
}

/** A day's target, set with `hoursLeft` of the day to go and `streak` days met before it; its kind follows the day. */
export function makeDailyTarget(states: GameState[], day: number, hoursLeft: number, streak: number, best: number, kind: DailyKind = dailyKind(day)): DailyTarget {
  const left = Math.max(0, Math.min(24, hoursLeft)) / 24;
  const least = Math.ceil(DAILY.min * left);
  const base = Math.max(least, Math.round(bookedShipments(states) * DAILY.share * left));
  const reward = Math.round((base * DAILY.perShipment * KIND_REWARD[kind] * streakMultiplier(streak)) / 50) * 50;
  if (kind === 'profit') {
    const net = Math.max(250, Math.round((bookedValue(states) * DAILY.profitShare * left) / 250) * 250);
    return { day, kind, shipments: 0, onTime: 0, net, reward, streak, best };
  }
  if (kind === 'punctual') return { day, kind, shipments: Math.max(least, Math.round(base * DAILY.punctualShare)), onTime: DAILY.punctualOnTime, reward, streak, best };
  return { day, kind, shipments: base, onTime: DAILY.onTime, reward, streak, best };
}

/** What the company has done towards a day's target: shipments completed, how many were late, and the net result (live today, from the record after). */
export function dailyProgress(states: GameState[], day: number): { shipments: number; late: number; net: number } {
  let shipments = 0;
  let late = 0;
  let net = 0;
  for (const s of states) {
    if (s.day === day) {
      shipments += s.metrics.completedToday;
      late += s.metrics.lateToday;
      net += s.economy.revenueToday - s.economy.costsToday - s.economy.penaltiesToday;
      continue;
    }
    const rec = s.economy.days.find((d) => d.day === day);
    if (rec) {
      shipments += rec.shipments;
      late += rec.late;
      net += rec.revenue - rec.costs - rec.penalties;
    }
  }
  return { shipments, late, net: Math.round(net) };
}

/** Was the target met: enough shipments with enough of them on time, or (a profit day) the net result. */
export function dailyMet(t: DailyTarget, p: { shipments: number; late: number; net?: number }): boolean {
  if (kindOf(t) === 'profit') return (p.net ?? 0) >= (t.net ?? 0);
  return p.shipments >= t.shipments && (p.shipments - p.late) / Math.max(1, p.shipments) >= t.onTime - 1e-9;
}

/** A daily target from a save, or null when it does not read right. */
export function readDaily(v: unknown): DailyTarget | null {
  if (!v || typeof v !== 'object') return null;
  const d = v as Record<string, unknown>;
  const num = (k: string) => typeof d[k] === 'number' && Number.isFinite(d[k]);
  if (!['day', 'shipments', 'onTime', 'reward', 'streak', 'best'].every(num)) return null;
  const out: DailyTarget = { day: d.day as number, shipments: d.shipments as number, onTime: d.onTime as number, reward: d.reward as number, streak: d.streak as number, best: d.best as number };
  // a target from before kinds asks for shipments, as it did
  if (d.kind === undefined) return out;
  if (!DAILY_KINDS.includes(d.kind as DailyKind)) return null;
  out.kind = d.kind as DailyKind;
  if (out.kind === 'profit') {
    if (!num('net')) return null;
    out.net = d.net as number;
  }
  return out;
}
