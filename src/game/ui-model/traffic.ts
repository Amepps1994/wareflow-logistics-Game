/**
 * The traffic heat map's figures (systems/trafficMeter.ts): for each lane and stretch of the cross aisle, over the last
 * two game hours and the two before, how much of the time a forklift was in it, how long forklifts queued for it, how
 * long jobs waited because of it, and how many forklifts went in; and a band from quiet to jammed.
 *
 * The band goes by the waiting (forklifts queueing plus jobs held back, on average over the window), not by the share of
 * time a lane is in use: a lane busy all the time with nobody waiting is busy, not jammed. A zone needs a few minutes of
 * waiting in the window before it can show more than light, so one forklift waiting once does not glow red. Pure.
 */
import type { GameState } from '../../types/game';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { getLayout } from '../layout/siteLayout';
import { TRAFFIC, trafficSum, trafficZones, type TrafficZoneKind } from '../systems/trafficMeter';
import type { Tone } from './describe';

export type HeatBand = 0 | 1 | 2 | 3 | 4;
export const HEAT_LABEL: Record<HeatBand, string> = { 0: 'Quiet', 1: 'Light', 2: 'Busy', 3: 'Congested', 4: 'Jammed' };
export const HEAT_TONE: Record<HeatBand, Tone> = { 0: 'neutral', 1: 'good', 2: 'info', 3: 'warn', 4: 'bad' };
/** Band colours on the floor and in the legend: a sequential warm ramp that stays apart for the common colour-vision deficiencies (and congested and jammed are striped). */
export const HEAT_COLOR: Record<HeatBand, string> = { 0: '#ffffff', 1: '#f6d365', 2: '#f4a03c', 3: '#e2603a', 4: '#b3245d' };

/** Average waiting (forklifts queueing + jobs held back) from which each band starts. */
const BAND_FROM = [0, 0.05, 0.15, 0.4, 0.8];
/** Game minutes of waiting in the window a zone needs before it can show busy or worse. */
const MIN_WAIT = 3;
/** Share of the time held from which a lane with little waiting still reads busy. */
const BUSY_HELD = 0.85;

/** Buckets in the window the heat map shows (two game hours) and the one before it, compared. */
export const HEAT_SPAN = 12;

export interface HeatFigures {
  /** Game minutes the window covers (less after a fresh start or load of an older save). */
  minutes: number;
  band: HeatBand;
  /** Share of the time a forklift was in it (locked lanes) or on it (cross aisle stretches). */
  heldPct: number;
  /** Forklift-minutes spent queueing for it, and job-minutes held back by it. */
  queuedMin: number;
  jobsMin: number;
  /** Forklifts that went in. */
  went: number;
}

export interface ZoneHeat extends HeatFigures {
  id: string;
  label: string;
  kind: TrafficZoneKind;
  tone: Tone;
  /** The two hours before, to compare. */
  before: HeatFigures | null;
  /** What it went through, in a sentence. */
  why: string;
  x0: number;
  x1: number;
  z0: number;
  z1: number;
}

export interface TrafficView {
  zones: ZoneHeat[];
  /** The hottest zone with any waiting, if any. */
  hottest: ZoneHeat | null;
  /** Game minutes measured in the window. */
  minutes: number;
}

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

function figures(sum: { secs: number; held: number; queued: number; jobs: number; went: number }): HeatFigures {
  const secs = Math.max(1, sum.secs);
  const waiting = (sum.queued + sum.jobs) / secs;
  let band = 0 as HeatBand;
  for (let k = BAND_FROM.length - 1; k >= 0; k--) {
    if (waiting >= BAND_FROM[k]! && waiting > 0) {
      band = k as HeatBand;
      break;
    }
  }
  const waitMin = (sum.queued + sum.jobs) / MIN;
  if (band >= 2 && waitMin < MIN_WAIT) band = 1;
  const heldPct = sum.secs ? sum.held / sum.secs : 0;
  if (band < 2 && heldPct >= BUSY_HELD && sum.secs > 0) band = 2;
  return { minutes: sum.secs / MIN, band, heldPct, queuedMin: sum.queued / MIN, jobsMin: sum.jobs / MIN, went: sum.went };
}

const round = (m: number) => (m < 1 ? '<1' : String(Math.round(m)));

function whyOf(label: string, kind: TrafficZoneKind, f: HeatFigures): string {
  const parts: string[] = [];
  parts.push(`${kind === 'cross' ? 'forklifts on it' : 'a forklift in it'} ${Math.round(f.heldPct * 100)}% of the time`);
  if (f.queuedMin >= 0.5) parts.push(`forklifts held up ${round(f.queuedMin)} min${kind === 'cross' ? ' by traffic and junctions' : ' queueing for it'}`);
  if (f.jobsMin >= 0.5) parts.push(`jobs held back ${round(f.jobsMin)} min waiting for room in it`);
  if (kind !== 'cross') parts.push(`${f.went} went in`);
  return `${label}, last ${Math.round(f.minutes / 10) * 10 || Math.round(f.minutes)} min: ${parts.join('; ')}.`;
}

export function trafficView(s: GameState, span = HEAT_SPAN): TrafficView {
  const zones = trafficZones(getLayout(s));
  const have = s.traffic?.buckets.length ?? 0;
  const out: ZoneHeat[] = zones.map((z) => {
    const f = figures(trafficSum(s, z.id, 0, span));
    const before = have > span ? figures(trafficSum(s, z.id, span, span)) : null;
    return { ...z, ...f, tone: HEAT_TONE[f.band], before, why: whyOf(z.label, z.kind, f) };
  });
  out.sort((a, b) => b.band - a.band || b.queuedMin + b.jobsMin - (a.queuedMin + a.jobsMin) || (a.id < b.id ? -1 : 1));
  const hottest = out.find((z) => z.band >= 2 && z.queuedMin + z.jobsMin > 0) ?? null;
  const minutes = (s.traffic?.buckets.slice(-span).reduce((a, b) => a + b.secs, 0) ?? 0) / MIN;
  return { zones: out, hottest, minutes };
}

/** One line for turning the heat map on: the busiest zone, or why the floor shows nothing yet. */
export function heatSummary(s: GameState): string {
  const v = trafficView(s);
  if (v.minutes < 1) return 'Traffic heat map on: the lanes are measured from now, the first figures come in ten game minutes.';
  const z = v.hottest;
  if (!z) return 'Traffic heat map on: no lane held a forklift or a job up in the last two hours.';
  return `Traffic heat map on: busiest is ${z.label} (${HEAT_LABEL[z.band].toLowerCase()}, ${Math.round(z.queuedMin + z.jobsMin)} min held up).`;
}

/** Buckets the record keeps (the most a window can look back). */
export const HEAT_KEEP = TRAFFIC.keep;
