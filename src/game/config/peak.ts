/**
 * Peak season: the parcel hub's busiest weeks, from the last days of November
 * (Black Friday) to the week before Christmas, on the calendar in
 * config/weather.ts (a game week to a month, so a year is 84 game days and
 * the peak comes round every year of a career).
 *
 * During it the post and parcel carriers book far more trucks and every
 * other client a few more, and every pallet pays more. The company is told
 * a few days ahead, and can take on agency crews for it: each adds a sorter
 * to every shift where the site has a sorting area, and the first puts a
 * second clerk on the gate (the fast lane), rookies at a premium on the wage.
 * The network announces it, keeps the figures and releases the crews when it
 * is over (simulation/Network.ts checkPeak); the Overview page shows it.
 */
import { CALENDAR, MONTHS, monthOf } from './weather';
import { product } from '../../data/products';

/** Game days in a year of the site's calendar. */
export const YEAR_DAYS = 12 * CALENDAR.daysPerMonth;

export const PEAK = {
  /** Day of the year it begins (the last days of November) and how many days it runs (into the week before Christmas). */
  startDoy: 12,
  days: 9,
  /** Days' notice the company gets before it begins. */
  notice: 3,
  /** Deliveries and orders a day during the peak, relative to the contract: the post and parcel carriers, and everyone else. */
  volumeParcels: 1.6,
  volumeGoods: 1.2,
  /** Pay per pallet during the peak. */
  pay: 1.15,
  /** Agency crews: the premium on a rookie's wage, and how many crews a site takes on at most. */
  crewPremium: 1.25,
  maxCrews: 2,
};

export type PeakPhase = 'none' | 'coming' | 'peak';

export interface PeakInfo {
  phase: PeakPhase;
  /** Year of the career's calendar, from 0. */
  year: number;
  /** Days until it begins (while coming), else 0. */
  daysToStart: number;
  /** 1-based day of the peak (during it), else 0. */
  dayIndex: number;
  /** Days left including today (during it), else 0. */
  daysLeft: number;
  /** The game days it runs this year, first and last. */
  firstDay: number;
  lastDay: number;
}

/** 1-based day of the year for a game day (1-based). */
export function dayOfYear(day: number): number {
  return ((Math.max(1, day) - 1) % YEAR_DAYS) + 1;
}

/** Year of the career's calendar for a game day, from 0. */
export function yearOf(day: number): number {
  return Math.floor((Math.max(1, day) - 1) / YEAR_DAYS);
}

/** Where a game day stands against the peak: before it, in the days' notice before it, or in it. */
export function peakInfo(day: number): PeakInfo {
  const year = yearOf(day);
  const firstDay = year * YEAR_DAYS + PEAK.startDoy;
  const lastDay = firstDay + PEAK.days - 1;
  const base = { year, firstDay, lastDay };
  if (day >= firstDay && day <= lastDay) return { ...base, phase: 'peak', daysToStart: 0, dayIndex: day - firstDay + 1, daysLeft: lastDay - day + 1 };
  if (day >= firstDay - PEAK.notice && day < firstDay) return { ...base, phase: 'coming', daysToStart: firstDay - day, dayIndex: 0, daysLeft: 0 };
  return { ...base, phase: 'none', daysToStart: 0, dayIndex: 0, daysLeft: 0 };
}

/** A client of the post or a parcel carrier: its products ride in roll cages. */
export function parcelClient(skus: readonly string[]): boolean {
  return skus.some((k) => {
    const f = product(k).freight;
    return f === 'parcels' || f === 'mail';
  });
}

/** How many times a contract's usual trucks a client books on a game day (1 outside the peak). */
export function peakVolume(day: number, skus: readonly string[]): number {
  if (peakInfo(day).phase !== 'peak') return 1;
  return parcelClient(skus) ? PEAK.volumeParcels : PEAK.volumeGoods;
}

/** What a pallet pays on a game day, relative to the contract (1 outside the peak). */
export function peakPay(day: number): number {
  return peakInfo(day).phase === 'peak' ? PEAK.pay : 1;
}

/** "late November to mid-December". */
export function peakSpan(): string {
  return `late ${MONTHS[monthOf(PEAK.startDoy)]} to mid-${MONTHS[monthOf(PEAK.startDoy + PEAK.days - 1)]}`;
}

/** "60%" for 1.6. */
export const pctMore = (factor: number): string => `${Math.round((factor - 1) * 100)}%`;
