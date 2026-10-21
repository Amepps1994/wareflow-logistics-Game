/**
 * Off-peak deliveries: the player agrees with a client that its deliveries avoid the rush hours (TRAFFIC.rushHours),
 * for OFF_PEAK.discount less a pallet on every delivery booked while it holds. The client then books no delivery that
 * would arrive in the rush: a booking that falls due in the window before it (arrivals come 20–34 game minutes after a
 * booking: scheduleSystem) waits until the window ends, by as much as it was into the window, so the clients stay spread
 * out; and the client books a little faster at the other hours (OFF_PEAK_RATE_MEAN), so it still sends its agreed
 * deliveries a day. The deadline comes from the arrival as for any booking: the client books into a slot it agreed.
 *
 * A change of agreement takes effect at the next midnight and holds for the day, so the discount cannot be dodged by
 * turning it on only for the rush. Orders are not covered: they are the customers' own demand. With no agreement the
 * booking code runs exactly as before (the multi-day suite is line-for-line 1.14.0's).
 */
import type { Contract, GameState } from '../../types/game';
import { OFF_PEAK } from '../config/appointments';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { TRAFFIC, rateAt } from '../config/contracts';
import { clockString, hourOf } from '../../utils/format';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

/** The booking windows (hours of the day) that would bring a delivery in the rush: [rush start − latest arrival, rush end − earliest). */
export const CLOSED_BOOKING: [number, number][] = TRAFFIC.rushHours.map(([a, b]) => [a - OFF_PEAK.arriveWithin / 60, b - OFF_PEAK.arriveAfter / 60]);

/** The closed booking window an hour falls in, if any. */
function closedAt(h: number): [number, number] | null {
  for (const w of CLOSED_BOOKING) if (h >= w[0] && h < w[1]) return w;
  return null;
}

/** The day's average booking rate for an off-peak client: as RATE_MEAN, with the closed windows at nothing. */
export const OFF_PEAK_RATE_MEAN = Array.from({ length: 24 * 4 }, (_, i) => (closedAt(i / 4) ? 0 : rateAt(i / 4))).reduce((a, r) => a + r, 0) / (24 * 4);

/** Rate at this hour against the day's average, for a client's deliveries (what the Dock schedule's bands read). */
export function deliveryRateFactor(offPeak: boolean, hour: number, rateMean: number): number {
  if (!offPeak) return rateAt(hour) / rateMean;
  // arrivals in the rush come from bookings in the closed windows: none; the rest a little busier
  const booked = ((hour - OFF_PEAK.arriveAfter / 60 - (OFF_PEAK.arriveWithin - OFF_PEAK.arriveAfter) / 120) % 24 + 24) % 24;
  return closedAt(booked) ? 0 : rateAt(hour) / OFF_PEAK_RATE_MEAN;
}

/** Is the agreement in force for this contract now? */
export const offPeakOn = (c: Contract): boolean => !!c.terms.offPeak;

/**
 * A contract's delivery booking falls due at `now`: if its agreement is in force and the booking would bring the
 * truck in the rush, the sim time the booking waits for instead; otherwise null (book now).
 */
export function deferDelivery(c: Contract, now: number): number | null {
  if (!c.terms.offPeak) return null;
  const due = Math.min(now, c.nextInAt);
  const w = closedAt(hourOf(due));
  if (!w) return null;
  // after the window, as far into it as this booking was due (the window's length later), so the clients stay spread
  return due + (w[1] - w[0]) * 60 * MIN;
}

/** Midnight after this sim time. */
export function nextMidnight(time: number): number {
  return time + (24 - hourOf(time)) * 60 * MIN;
}

/** An agreement asked for takes effect when its midnight has come (scheduleSystem calls this before booking). */
export function applyOffPeakChange(c: Contract, now: number): void {
  const ch = c.offPeakChange;
  if (!ch || now < ch.at) return;
  if (ch.on) c.terms.offPeak = true;
  else delete c.terms.offPeak;
  delete c.offPeakChange;
}

export interface OffPeakResult {
  ok: boolean;
  message: string;
}

/** Agree off-peak deliveries with a client, or go back to any time: from the next midnight. */
export function setOffPeak(s: GameState, contractId: string, on: boolean): OffPeakResult {
  const c = s.contracts.active[contractId];
  if (!c || c.status !== 'active') return { ok: false, message: 'That client is not under contract here.' };
  if (c.terms.inPerDay <= 0) return { ok: false, message: `${c.client} sends no deliveries.` };
  const now = !!c.terms.offPeak;
  if (now === on && !c.offPeakChange) return { ok: true, message: on ? `${c.client} already delivers off-peak.` : `${c.client} already delivers at any time.` };
  if (now === on) {
    // a change asked for and taken back before it began
    delete c.offPeakChange;
    return { ok: true, message: `${c.client} stays ${on ? 'off-peak' : 'at any time'}.` };
  }
  const at = nextMidnight(s.time);
  c.offPeakChange = { on, at };
  const pct = Math.round(OFF_PEAK.discount * 100);
  return {
    ok: true,
    message: on
      ? `From ${clockString(at)} (midnight), ${c.client}'s deliveries avoid ${rushWords()}, for ${pct}% less a pallet.`
      : `From ${clockString(at)} (midnight), ${c.client} delivers at any time again, at the full rate.`,
  };
}

/** "09:00–11:30 and 14:00–16:30". */
export function rushWords(): string {
  const t = (h: number) => `${String(Math.floor(h)).padStart(2, '0')}:${String(Math.round((h % 1) * 60)).padStart(2, '0')}`;
  return TRAFFIC.rushHours.map(([a, b]) => `${t(a)}–${t(b)}`).join(' and ');
}
