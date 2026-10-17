/**
 * The weather as the top bar shows it: what it is doing now, when that passes,
 * what comes next and the forecast for the day ahead. Pure.
 */
import type { GameState, WeatherKind, WeatherSpell } from '../../types/game';
import { DAY_SIM_SECONDS, GAME_SECONDS_PER_SIM_SECOND } from '../config/balance';
import { MONTHS, WEATHER, WEATHER_KINDS, monthOf } from '../config/weather';
import { dayStartTime, ensurePlanned, spellAt } from '../systems/weatherSystem';
import { clockString, dayOf } from '../../utils/format';

export interface ForecastLine {
  kind: WeatherKind;
  label: string;
  /** "09:30–11:50", with "tomorrow" on the first spell of the next day. */
  when: string;
  tomorrow: boolean;
}

export interface WeatherView {
  kind: WeatherKind;
  label: string;
  intensity: number;
  tempC: number;
  /** The month on the site's calendar (config/weather.ts). */
  month: string;
  /** Clock time the current spell ends, or null for weather that lasts the day. */
  until: string | null;
  /** The next spell that changes something, if there is one within the forecast. */
  next: { kind: WeatherKind; label: string; at: string; tomorrow: boolean } | null;
  /** What the current weather does, or '' for fine weather. */
  effect: string;
  /** Every spell from now to the end of the forecast. */
  lines: ForecastLine[];
}

/** A spell as a forecast line. */
function line(sp: WeatherSpell, tomorrowFrom: number): ForecastLine {
  return { kind: sp.kind, label: WEATHER_KINDS[sp.kind].label, when: `${clockString(sp.from)}–${clockString(sp.to)}`, tomorrow: sp.from >= tomorrowFrom };
}

export function weatherView(s: GameState): WeatherView {
  ensurePlanned(s);
  const now = spellAt(s, s.time);
  const kind = now?.kind ?? 'clear';
  const tomorrowFrom = dayStartTime(dayOf(s.time) + 1);
  const horizon = s.time + (WEATHER.forecastHours * 3600) / GAME_SECONDS_PER_SIM_SECOND;
  const ahead = s.weather.spells.filter((sp) => sp.to > s.time && sp.from < horizon);
  const next = ahead.find((sp) => sp !== now && WEATHER_KINDS[sp.kind].effect && sp.kind !== kind);
  // a spell that runs to midnight and on is "all day" rather than "until 00:00"
  const lasts = !now || now.to - dayStartTime(dayOf(s.time)) >= DAY_SIM_SECONDS - 1;
  return {
    kind,
    label: WEATHER_KINDS[kind].label,
    intensity: now?.intensity ?? 1,
    tempC: s.weather.tempC,
    month: MONTHS[monthOf(dayOf(s.time))]!,
    until: lasts || !now ? null : clockString(now.to),
    next: next ? { kind: next.kind, label: WEATHER_KINDS[next.kind].label, at: clockString(next.from), tomorrow: next.from >= tomorrowFrom } : null,
    effect: WEATHER_KINDS[kind].effect,
    lines: ahead.map((sp) => line(sp, tomorrowFrom)),
  };
}
