/**
 * The career check's stuck detector (scripts/career.ts), told apart from a quiet spell.
 *
 * Until 1.13 the check called a yard stuck when nothing had finished for two game hours and three trucks were on the
 * map at that moment. At night the clients book few trucks, so two hours can pass with nothing to finish at all; the
 * check then fired on the trucks that had only just come in (career seed 3, day 2 00:25–02:25: the yard empty for an
 * hour, an order's truck 35 minutes late on the road, the first completion three minutes after the warning). A yard is
 * stuck when nothing finishes although a truck has been waiting through the whole spell: one that came on site before
 * the last completion is still there. Two hours with no such truck are a quiet spell, reported as one.
 *
 * Completions: an order delivered (Progress.shipmentsCompleted) or a truck finished at a door (the day's truck counts,
 * which go back to 0 at midnight: that drop is not a completion). Read only.
 */
import type { GameState, Truck } from '../../src/types/game';

const GONE = new Set<Truck['status']>(['leaving', 'inTransit', 'completed']);

export type WatchResult =
  | { kind: 'stuck'; since: number; waiting: Truck[] }
  | { kind: 'quiet'; since: number; arrived: Truck[] }
  | null;

export class ProgressWatch {
  /** Completions since the watch began (never goes back). */
  total = 0;
  /** Sim time of the last completion. */
  lastAt: number;
  private shipped: number;
  private inToday: number;
  private outToday: number;
  /** The spell already reported (one report a spell). */
  private reported = -1;

  constructor(
    s: GameState,
    /** Sim seconds without a completion before the spell is judged (the check uses two game hours). */
    readonly after: number,
  ) {
    this.lastAt = s.time;
    this.shipped = s.progress.shipmentsCompleted;
    this.inToday = s.metrics.inboundTrucksToday;
    this.outToday = s.metrics.outboundTrucksToday;
  }

  /** Look at the site now: a stuck yard or a quiet spell, once each spell, or null. */
  observe(s: GameState): WatchResult {
    const step = (now: number, was: number) => (now >= was ? now - was : now);
    const n = step(s.progress.shipmentsCompleted, this.shipped) + step(s.metrics.inboundTrucksToday, this.inToday) + step(s.metrics.outboundTrucksToday, this.outToday);
    this.shipped = s.progress.shipmentsCompleted;
    this.inToday = s.metrics.inboundTrucksToday;
    this.outToday = s.metrics.outboundTrucksToday;
    if (n > 0) {
      this.total += n;
      this.lastAt = s.time;
      return null;
    }
    if (s.time - this.lastAt <= this.after || this.reported === this.lastAt) return null;
    this.reported = this.lastAt;
    const onSite = Object.values(s.trucks).filter((t) => t.spawned && !GONE.has(t.status));
    // on site since before the last completion, and still not on its way out: it has waited through the whole spell
    const waiting = onSite.filter((t) => t.spawnAt <= this.lastAt);
    return waiting.length ? { kind: 'stuck', since: this.lastAt, waiting } : { kind: 'quiet', since: this.lastAt, arrived: onSite };
  }
}
