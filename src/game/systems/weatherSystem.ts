/**
 * WeatherSystem — each site's weather, a day ahead.
 *
 * Every game day gets a plan of spells (clear, overcast, rain, fog, snow or a
 * heatwave, each with a start, an end and an intensity) drawn from its season
 * (config/weather.ts). The plan is drawn from the site's seed, its id and the
 * day with a generator of its own, so it never disturbs the game's main random
 * stream (events, clients and names stay exactly as they were) and the same
 * career always has the same weather. Today's and tomorrow's spells are kept,
 * which is the forecast the top bar shows.
 *
 * What the weather does (weatherEffects) is read by the simulation context:
 * trucks on the public road and the apron slow down, people walk slower
 * outdoors, and a heatwave drains forklift batteries faster. A truck due in
 * rain, fog or snow is given a road delay shortly before it arrives, booked to
 * the "weather" cause when it checks in, so Where time went names it.
 */
import type { GameState, Truck, WeatherKind, WeatherSpell, WeatherState } from '../../types/game';
import { DAY_SIM_SECONDS, GAME_SECONDS_PER_SIM_SECOND, SHIFT_START_HOUR, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { SEASONS, WEATHER, WEATHER_KINDS, seasonOf } from '../config/weather';
import type { SimContext } from '../simulation/context';
import { notify } from '../simulation/helpers';
import { clockString, dayOf } from '../../utils/format';

const SIM_SECONDS_PER_HOUR = 3600 / GAME_SECONDS_PER_SIM_SECOND;

export function emptyWeather(): WeatherState {
  return { spells: [], plannedToDay: 0, tempC: 12, current: 'clear' };
}

/** Sim time at which a game day (1-based) begins: midnight on the site clock. */
export function dayStartTime(day: number): number {
  return (day - 1) * DAY_SIM_SECONDS - SHIFT_START_HOUR * SIM_SECONDS_PER_HOUR;
}

/**
 * A small generator of its own for one site-day (mulberry32 over a hash of the seed, the site and the day), so the
 * weather is fixed per career and leaves the game's own random sequence untouched.
 */
function dayRandom(seed: number, siteId: string, day: number): () => number {
  let h = (2166136261 ^ seed) | 0;
  for (let i = 0; i < siteId.length; i++) h = Math.imul(h ^ siteId.charCodeAt(i), 16777619);
  h = Math.imul(h ^ (day * 0x9e3779b1), 2246822519) | 0;
  let a = h;
  return () => {
    let t = (a = (a + 0x6d2b79f5) | 0);
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/** The spells of one game day, in order, covering it from midnight to midnight, and its midday temperature. */
export function planDay(seed: number, siteId: string, day: number): { spells: WeatherSpell[]; tempC: number } {
  const r = dayRandom(seed, siteId, day);
  const range = (lo: number, hi: number) => lo + (hi - lo) * r();
  const start = dayStartTime(day);
  const end = start + DAY_SIM_SECONDS;
  const at = (hour: number) => start + hour * SIM_SECONDS_PER_HOUR;
  const season = SEASONS[seasonOf(day)];
  const tempC = Math.round(range(season.tempC[0], season.tempC[1]));
  const base: WeatherKind = r() < season.overcast ? 'overcast' : 'clear';
  const episodes: WeatherSpell[] = [];
  const episode = (kind: WeatherKind, from: number, hours: number, intensity: number) =>
    episodes.push({ kind, from: Math.max(start, from), to: Math.min(end, from + hours * SIM_SECONDS_PER_HOUR), intensity: Math.round(intensity * 100) / 100 });
  // fog comes down before dawn and burns off in the morning
  if (r() < season.fog) episode('fog', at(range(WEATHER.fogStart[0], WEATHER.fogStart[1])), range(WEATHER.fogHours[0], WEATHER.fogHours[1]), range(0.5, 1));
  // snow takes the place of rain on a cold day; rain comes at any hour, sometimes twice
  if (r() < season.snow && tempC <= 3) episode('snow', at(range(0, 20)), range(WEATHER.snowHours[0], WEATHER.snowHours[1]), range(0.4, 1));
  else if (r() < season.rain) {
    episode('rain', at(range(0, 22)), range(WEATHER.rainHours[0], WEATHER.rainHours[1]), range(0.3, 1));
    if (r() < season.showers) episode('rain', at(range(0, 22)), range(1, 2.5), range(0.3, 0.8));
  }
  // a heatwave is an afternoon on a hot day
  if (r() < season.heat && tempC >= season.tempC[1] - 4) episode('heat', at(range(WEATHER.heatStart[0], WEATHER.heatStart[1])), range(WEATHER.heatHours[0], WEATHER.heatHours[1]), range(0.5, 1));
  // the earlier spell keeps its time where two overlap; a sliver left over is dropped
  episodes.sort((a, b) => a.from - b.from);
  const kept: WeatherSpell[] = [];
  const minLen = WEATHER.minSpellMinutes * SIM_SECONDS_PER_GAME_MINUTE;
  for (const e of episodes) {
    const prev = kept[kept.length - 1];
    if (prev && e.from < prev.to) e.from = prev.to;
    if (e.to - e.from >= minLen) kept.push(e);
  }
  // the base weather fills the day around them
  const spells: WeatherSpell[] = [];
  let cursor = start;
  for (const e of kept) {
    if (e.from - cursor >= minLen) spells.push({ kind: base, from: cursor, to: e.from, intensity: 1 });
    else if (spells.length) spells[spells.length - 1]!.to = e.from;
    else e.from = cursor;
    spells.push(e);
    cursor = e.to;
  }
  if (end - cursor >= minLen || !spells.length) spells.push({ kind: base, from: cursor, to: end, intensity: 1 });
  else spells[spells.length - 1]!.to = end;
  return { spells, tempC };
}

/** Plan today and tomorrow if they are not planned yet, and let go of the days before yesterday. */
export function ensurePlanned(s: GameState): void {
  const w = (s.weather ??= emptyWeather());
  const today = dayOf(s.time);
  if (w.plannedToDay < today - 1) {
    // a save from before weather, or far ahead of its plan: start afresh from today
    w.spells = [];
    w.plannedToDay = today - 1;
  }
  while (w.plannedToDay < today + 1) {
    const day = w.plannedToDay + 1;
    const plan = planDay(s.seed, s.siteId, day);
    w.spells.push(...plan.spells);
    if (day === today) w.tempC = plan.tempC;
    w.plannedToDay = day;
  }
  if (w.plannedToDay === today && !w.spells.some((sp) => sp.from <= s.time && s.time < sp.to)) w.tempC = planDay(s.seed, s.siteId, today).tempC;
  const keepFrom = dayStartTime(today - 1);
  if (w.spells.length && w.spells[0]!.to <= keepFrom) w.spells = w.spells.filter((sp) => sp.to > keepFrom);
}

/** The spell under way at a sim time, or null for clear weather before the plan begins. */
export function spellAt(s: GameState, time: number): WeatherSpell | null {
  const w = s.weather;
  if (!w) return null;
  for (const sp of w.spells) if (sp.from <= time && time < sp.to) return sp;
  return null;
}

/** The weather now: its kind and intensity (1 for clear skies). */
export function currentWeather(s: GameState): { kind: WeatherKind; intensity: number; until: number | null } {
  const sp = spellAt(s, s.time);
  return sp ? { kind: sp.kind, intensity: sp.intensity, until: sp.to } : { kind: 'clear', intensity: 1, until: null };
}

export interface WeatherEffects {
  kind: WeatherKind;
  intensity: number;
  /** Speed multipliers now (1 = as in fine weather). */
  road: number;
  yard: number;
  docking: number;
  walk: number;
  battery: number;
}

const FINE: WeatherEffects = { kind: 'clear', intensity: 1, road: 1, yard: 1, docking: 1, walk: 1, battery: 1 };

/** What the weather does to the site right now; a spell's effect scales with its intensity. */
export function weatherEffects(s: GameState): WeatherEffects {
  const sp = spellAt(s, s.time);
  if (!sp) return FINE;
  const k = WEATHER_KINDS[sp.kind];
  const f = (v: number) => 1 - (1 - v) * sp.intensity;
  return { kind: sp.kind, intensity: sp.intensity, road: f(k.road), yard: f(k.yard), docking: f(k.docking), walk: f(k.walk), battery: f(k.battery) };
}

/** Game minutes a truck due during the spell loses on the road. */
export function roadDelayMinutes(sp: WeatherSpell): number {
  const def = WEATHER_KINDS[sp.kind];
  return def.roadDelay > 0 ? Math.max(2, Math.round(def.roadDelay * sp.intensity)) : 0;
}

const SET_IN: Record<WeatherKind, string> = {
  clear: 'The sky has cleared',
  overcast: 'It has clouded over',
  rain: 'Rain has set in',
  fog: 'Fog has come down',
  snow: 'Snow is falling',
  heat: 'A heatwave this afternoon',
};

const PASSED: Record<WeatherKind, string> = {
  clear: '',
  overcast: '',
  rain: 'The rain has stopped',
  fog: 'The fog has lifted',
  snow: 'The snow has stopped',
  heat: 'The heat has broken',
};

function announce(ctx: SimContext, sp: WeatherSpell | null, before: WeatherKind): void {
  const kind = sp?.kind ?? 'clear';
  const def = WEATHER_KINDS[kind];
  if (def.effect) {
    // weather that changes the game is worth a toast, with when it should pass
    notify(ctx, 'info', SET_IN[kind], `${def.effect}${sp ? ` It should pass by about ${clockString(sp.to)}.` : ''}`, null, true);
  } else if (WEATHER_KINDS[before].effect) {
    // its passing is routine news (the bell's Earlier list)
    notify(ctx, 'info', PASSED[before], 'Trucks and the crews are back to their usual pace.', null, false);
  }
}

/** A truck due during the spell shortly arrives late by its road delay, as a traffic report would say. */
function delayTrucks(ctx: SimContext, sp: WeatherSpell): void {
  const { s } = ctx;
  const minutes = roadDelayMinutes(sp);
  if (!minutes) return;
  for (const t of Object.values(s.trucks)) {
    if (t.spawned || (t.status !== 'scheduled' && t.status !== 'delayed') || t.weatherMinutes) continue;
    if (t.spawnAt - s.time > WEATHER.delayHorizon || t.spawnAt < sp.from || t.spawnAt >= sp.to) continue;
    applyRoadDelay(s, t, minutes);
  }
}

export function applyRoadDelay(s: GameState, t: Truck, minutes: number): void {
  const delay = minutes * SIM_SECONDS_PER_GAME_MINUTE;
  t.weatherMinutes = minutes;
  t.spawnAt += delay;
  t.eta += delay;
  t.status = 'delayed';
  const sh = s.shipments[t.shipmentId];
  if (sh) sh.eta = t.eta;
}

export function weatherSystem(ctx: SimContext): void {
  const { s } = ctx;
  ensurePlanned(s);
  const sp = spellAt(s, s.time);
  const kind = sp?.kind ?? 'clear';
  if (kind !== s.weather.current) {
    announce(ctx, sp, s.weather.current);
    s.weather.current = kind;
  }
  if (sp) delayTrucks(ctx, sp);
}
