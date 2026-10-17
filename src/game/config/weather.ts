/**
 * Weather: what each kind does to the site, how often each season brings it,
 * and the calendar the seasons follow. The site clock starts in October; a
 * month is a week of game days, so a career sees the seasons turn (a year
 * is 84 game days) and a long one sees them come round again.
 *
 * Weather is planned a day ahead per site (systems/weatherSystem.ts), so the
 * top bar can show a forecast, and it only ever slows things: trucks on the
 * public road and the apron, people walking outdoors, forklift batteries in a
 * heatwave. Nothing indoors changes pace, and the picks and put-aways never
 * do, so a busy site's throughput is the player's to lose at the docks rather
 * than something the weather takes away.
 */
import type { WeatherKind } from '../../types/game';
import { SIM_SECONDS_PER_GAME_MINUTE } from './balance';

export type Season = 'autumn' | 'winter' | 'spring' | 'summer';

export const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

/** The calendar: the career opens in October (0-based month 9) and every game week is a month. */
export const CALENDAR = { startMonth: 9, daysPerMonth: 7 };

/** 0-based month of a game day (1-based). */
export function monthOf(day: number): number {
  return (CALENDAR.startMonth + Math.floor((Math.max(1, day) - 1) / CALENDAR.daysPerMonth)) % 12;
}

export function seasonOf(day: number): Season {
  const m = monthOf(day);
  if (m >= 11 || m <= 1) return 'winter';
  if (m <= 4) return 'spring';
  if (m <= 7) return 'summer';
  return 'autumn';
}

export interface WeatherKindDef {
  label: string;
  /** The notice when it sets in, and the chip's tooltip. Empty for weather that changes nothing. */
  effect: string;
  /** Speed multipliers at full intensity (1 = no change): trucks on the public road, in the yard, reversing onto a dock; people walking outdoors; forklift battery drain. */
  road: number;
  yard: number;
  docking: number;
  walk: number;
  battery: number;
  /** Game minutes a truck due during it loses on the way (booked to the "weather" delay cause), at full intensity. */
  roadDelay: number;
}

export const WEATHER_KINDS: Record<WeatherKind, WeatherKindDef> = {
  clear: { label: 'Clear', effect: '', road: 1, yard: 1, docking: 1, walk: 1, battery: 1, roadDelay: 0 },
  overcast: { label: 'Overcast', effect: '', road: 1, yard: 1, docking: 1, walk: 1, battery: 1, roadDelay: 0 },
  rain: {
    label: 'Rain',
    effect: 'Trucks run slower on the wet road and reverse onto the docks more carefully; deliveries arrive a few minutes late.',
    road: 0.88,
    yard: 0.95,
    docking: 0.88,
    walk: 0.94,
    battery: 1,
    roadDelay: 5,
  },
  fog: {
    label: 'Fog',
    effect: 'Trucks crawl on the road and take their time onto the docks; deliveries arrive late until it lifts.',
    road: 0.72,
    yard: 0.9,
    docking: 0.82,
    walk: 1,
    battery: 1,
    roadDelay: 11,
  },
  snow: {
    label: 'Snow',
    effect: 'Trucks are slow on the road and the icy apron, deliveries arrive well behind time, and everyone walks with care.',
    road: 0.62,
    yard: 0.82,
    docking: 0.7,
    walk: 0.84,
    battery: 1.1,
    roadDelay: 16,
  },
  heat: {
    label: 'Heatwave',
    effect: 'Forklift batteries run down faster with the fans on, and the crews walk slower in the heat.',
    road: 1,
    yard: 1,
    docking: 1,
    walk: 0.92,
    battery: 1.15,
    roadDelay: 0,
  },
};

/** How often a season brings each kind (chance per day of at least one spell), and its midday temperature range (°C). */
export interface SeasonDef {
  overcast: number;
  rain: number;
  /** Chance of a second shower on a rainy day. */
  showers: number;
  fog: number;
  snow: number;
  heat: number;
  tempC: [number, number];
}

export const SEASONS: Record<Season, SeasonDef> = {
  autumn: { overcast: 0.45, rain: 0.45, showers: 0.5, fog: 0.3, snow: 0, heat: 0, tempC: [7, 15] },
  winter: { overcast: 0.55, rain: 0.3, showers: 0.35, fog: 0.25, snow: 0.3, heat: 0, tempC: [-2, 7] },
  spring: { overcast: 0.35, rain: 0.4, showers: 0.6, fog: 0.15, snow: 0.04, heat: 0.05, tempC: [6, 16] },
  summer: { overcast: 0.25, rain: 0.25, showers: 0.5, fog: 0.05, snow: 0, heat: 0.25, tempC: [15, 27] },
};

export const WEATHER = {
  /** Game hours: when fog comes down and how long it lasts; how long rain, snow and a heatwave last; when a heatwave peaks. */
  fogStart: [4.5, 7.5] as const,
  fogHours: [1.5, 4] as const,
  rainHours: [1, 5] as const,
  snowHours: [2, 8] as const,
  heatStart: [11.5, 13.5] as const,
  heatHours: [3.5, 6] as const,
  /** A truck due within this long (sim seconds) during rain, fog or snow is given its road delay, like a live traffic report. */
  delayHorizon: 25 * SIM_SECONDS_PER_GAME_MINUTE,
  /** The forecast the top bar shows runs this far ahead (game hours). */
  forecastHours: 24,
  /** Spells shorter than this (game minutes) are dropped when they are clipped by a neighbour. */
  minSpellMinutes: 30,
};
