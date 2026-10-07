import { GAME_SECONDS_PER_SIM_SECOND, SHIFT_START_HOUR } from '../game/config/balance';

const intFmt = new Intl.NumberFormat('en-US', { maximumFractionDigits: 0 });
const oneFmt = new Intl.NumberFormat('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 1 });

export const fmtInt = (n: number) => intFmt.format(Math.round(n));
export const fmt1 = (n: number) => oneFmt.format(n);

export function fmtMoney(n: number, opts: { sign?: boolean; compact?: boolean } = {}): string {
  const sign = n < 0 ? '−' : opts.sign && n > 0 ? '+' : '';
  const abs = Math.abs(n);
  if (opts.compact && abs >= 10000) {
    const k = abs / 1000;
    return `${sign}$${k >= 100 ? intFmt.format(k) : oneFmt.format(k)}k`;
  }
  return `${sign}$${intFmt.format(Math.round(abs))}`;
}

export function fmtPct(n: number, digits = 1): string {
  return `${n.toFixed(digits)}%`;
}

export function fmtSigned(n: number, digits = 0): string {
  const v = digits ? n.toFixed(digits) : String(Math.round(n));
  return n > 0 ? `+${v}` : n < 0 ? `−${v.replace('-', '')}` : v;
}

/** Game clock for a sim time: "09:40". */
export function clockString(simTime: number): string {
  const total = SHIFT_START_HOUR * 3600 + simTime * GAME_SECONDS_PER_SIM_SECOND;
  const day = Math.floor(total / 86400);
  const secs = total - day * 86400;
  const h = Math.floor(secs / 3600);
  const m = Math.floor((secs % 3600) / 60);
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}`;
}

/**
 * Sentinel for "this moment has not happened yet" in sim-time fields. Times
 * before the shift started are negative (the opening scenario has trucks that
 * checked in at 07:44), so -1 cannot be used to mean "unset".
 */
export const NOT_SET = -1e9;
export const isSet = (t: number): boolean => t > NOT_SET / 2;

/** Game day number (1-based) for a sim time. */
export function dayOf(simTime: number): number {
  const total = SHIFT_START_HOUR * 3600 + simTime * GAME_SECONDS_PER_SIM_SECOND;
  return Math.floor(total / 86400) + 1;
}

/** Hour of day (0..24, fractional) on the game clock. */
export function hourOf(simTime: number): number {
  const total = SHIFT_START_HOUR * 3600 + simTime * GAME_SECONDS_PER_SIM_SECOND;
  return (total % 86400) / 3600;
}

/** Sim seconds → game minutes. */
export const gameMinutes = (simSeconds: number) => (simSeconds * GAME_SECONDS_PER_SIM_SECOND) / 60;
/** Game minutes → sim seconds. */
export const simSecondsFromGameMinutes = (min: number) => (min * 60) / GAME_SECONDS_PER_SIM_SECOND;

/** "12 min", "1 h 05 min" for a game-minute duration. */
export function fmtDuration(gameMin: number): string {
  const m = Math.max(0, Math.round(gameMin));
  if (m < 60) return `${m} min`;
  const h = Math.floor(m / 60);
  return `${h} h ${String(m % 60).padStart(2, '0')} min`;
}

/** Relative game time from now: "in 12 min" / "12 min ago" / "now". */
export function fmtRelative(simDelta: number): string {
  const m = Math.round(gameMinutes(Math.abs(simDelta)));
  if (m < 1) return 'now';
  return simDelta > 0 ? `in ${fmtDuration(m)}` : `${fmtDuration(m)} ago`;
}

export function fmtSpeedKmh(mps: number): string {
  const v = Math.abs(mps) * 3.6;
  return `${v < 10 ? v.toFixed(1) : Math.round(v)} km/h`;
}

export function fmtWeight(kg: number): string {
  return kg >= 1000 ? `${(kg / 1000).toFixed(1)} t` : `${Math.round(kg)} kg`;
}

export function plural(n: number, one: string, many = `${one}s`): string {
  return `${fmtInt(n)} ${n === 1 ? one : many}`;
}
