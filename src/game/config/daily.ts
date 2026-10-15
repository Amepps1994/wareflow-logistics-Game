/**
 * The daily target: shipments to complete across the company by midnight,
 * with at least DAILY.onTime of them on time. It follows the clients under
 * contract (more clients, a bigger target and a bigger reward), is scaled to
 * the hours left in the day when it is set, and pays at midnight. Days met in
 * a row build a streak that raises the reward; a missed day starts it again.
 * The network sets and judges it (Network.checkDaily).
 */
import type { DailyTarget, GameState } from '../../types/game';

export const DAILY = {
  /** On-time share the day needs. */
  onTime: 0.9,
  /** Share of the clients' booked shipments a day the target asks for (routine deliveries are skipped when stock is high). */
  share: 0.7,
  /** Never fewer shipments than this (for a whole day). */
  min: 6,
  /** Reward per shipment of the target, before the streak bonus. */
  perShipment: 30,
  /** Each day of the streak adds this share to the reward, up to streakCap days. */
  streakStep: 0.25,
  streakCap: 4,
  /** XP for a target met. */
  xp: 50,
};

/** Shipments a day the clients book across the company (orders, and most of their deliveries). */
export function bookedShipments(states: GameState[]): number {
  let n = 0;
  for (const s of states) for (const c of Object.values(s.contracts.active)) if (c.status === 'active') n += c.terms.outPerDay + c.terms.inPerDay * 0.8;
  return n;
}

/** The streak bonus on a reward: +25% a day, up to +100%. */
export function streakMultiplier(streak: number): number {
  return 1 + DAILY.streakStep * Math.min(Math.max(0, streak), DAILY.streakCap);
}

/** A day's target, set with `hoursLeft` of the day to go and `streak` days met before it. */
export function makeDailyTarget(states: GameState[], day: number, hoursLeft: number, streak: number, best: number): DailyTarget {
  const left = Math.max(0, Math.min(24, hoursLeft)) / 24;
  const shipments = Math.max(Math.ceil(DAILY.min * left), Math.round(bookedShipments(states) * DAILY.share * left));
  const reward = Math.round((shipments * DAILY.perShipment * streakMultiplier(streak)) / 50) * 50;
  return { day, shipments, onTime: DAILY.onTime, reward, streak, best };
}

/** What the company has done towards a day's target: shipments completed and how many were late (live today, from the record after). */
export function dailyProgress(states: GameState[], day: number): { shipments: number; late: number } {
  let shipments = 0;
  let late = 0;
  for (const s of states) {
    if (s.day === day) {
      shipments += s.metrics.completedToday;
      late += s.metrics.lateToday;
      continue;
    }
    const rec = s.economy.days.find((d) => d.day === day);
    if (rec) {
      shipments += rec.shipments;
      late += rec.late;
    }
  }
  return { shipments, late };
}

/** Was the target met: enough shipments, and enough of them on time. */
export function dailyMet(t: DailyTarget, p: { shipments: number; late: number }): boolean {
  return p.shipments >= t.shipments && (p.shipments - p.late) / Math.max(1, p.shipments) >= t.onTime - 1e-9;
}

/** A daily target from a save, or null when it does not read right. */
export function readDaily(v: unknown): DailyTarget | null {
  if (!v || typeof v !== 'object') return null;
  const d = v as Record<string, unknown>;
  const num = (k: string) => typeof d[k] === 'number' && Number.isFinite(d[k]);
  if (!['day', 'shipments', 'onTime', 'reward', 'streak', 'best'].every(num)) return null;
  return { day: d.day as number, shipments: d.shipments as number, onTime: d.onTime as number, reward: d.reward as number, streak: d.streak as number, best: d.best as number };
}
