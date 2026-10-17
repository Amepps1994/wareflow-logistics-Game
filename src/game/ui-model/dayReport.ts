/**
 * The end-of-day report: how the day that just closed went for the company
 * (money, shipments, lateness), how each site did, and the one delay most
 * worth fixing tomorrow. Built from the day records economySystem writes at
 * midnight, so it reads the same at any game speed.
 */
import type { DayRecord, GameState } from '../../types/game';
import { DELAY, DELAY_CAUSES } from '../config/delays';
import { siteDef, type SiteId } from '../config/sites';
import { gameMinutes } from '../../utils/format';
import { ADVICE_MIN, lostText, type DelayAdvice } from './delays';

export interface DayReportSite {
  siteId: SiteId;
  name: string;
  net: number;
  shipments: number;
  late: number;
}

export interface DayReport {
  day: number;
  tone: 'good' | 'warn' | 'bad';
  headline: string;
  revenue: number;
  /** Running costs and wages. */
  costs: number;
  penalties: number;
  net: number;
  shipments: number;
  late: number;
  /** Share of the day's shipments finished on time (0..1); null when nothing shipped. */
  onTime: number | null;
  /** XP the company's shipments earned that day; null for a day saved before it was kept. */
  xp: number | null;
  /** Net result compared with the day before; null when there is no day before on record. */
  vsPrevious: number | null;
  /** One row per site, only when the company runs more than one. */
  sites: DayReportSite[];
  /** The biggest delay the company can fix, naming the site when there are several. */
  advice: DelayAdvice | null;
}

const netOf = (d: DayRecord) => d.revenue - d.costs - d.penalties;

/** Newest day on record at any site (-1 before the first midnight). */
export function lastRecordedDay(states: GameState[]): number {
  let day = -1;
  for (const s of states) day = Math.max(day, s.economy.days.at(-1)?.day ?? -1);
  return day;
}

/** The report for `day` (default: the newest on record), or null if no site has it. */
export function dayReport(states: GameState[], day = lastRecordedDay(states)): DayReport | null {
  const rows = states.map((s) => ({ s, d: s.economy.days.find((r) => r.day === day) })).filter((x): x is { s: GameState; d: DayRecord } => !!x.d);
  if (!rows.length) return null;

  let revenue = 0;
  let costs = 0;
  let penalties = 0;
  let shipments = 0;
  let late = 0;
  let xp: number | null = null;
  for (const { d } of rows) {
    revenue += d.revenue;
    costs += d.costs;
    penalties += d.penalties;
    shipments += d.shipments;
    late += d.late;
    if (typeof d.xp === 'number') xp = (xp ?? 0) + d.xp;
  }
  const net = revenue - costs - penalties;

  const before = states.map((s) => s.economy.days.find((r) => r.day === day - 1)).filter((r): r is DayRecord => !!r);
  const vsPrevious = before.length ? net - before.reduce((a, d) => a + netOf(d), 0) : null;

  // the cause that cost the most truck time across the company, and where most of it happened
  let top: { cause: (typeof DELAY_CAUSES)[number]; minutes: number; site: SiteId } | null = null;
  for (const cause of DELAY_CAUSES) {
    if (DELAY[cause].external) continue;
    let minutes = 0;
    let site: SiteId = rows[0]!.s.siteId as SiteId;
    let most = -1;
    for (const { s, d } of rows) {
      const m = gameMinutes(d.delays?.[cause] ?? 0);
      minutes += m;
      if (m > most) {
        most = m;
        site = s.siteId as SiteId;
      }
    }
    if (minutes >= ADVICE_MIN && (!top || minutes > top.minutes)) top = { cause, minutes, site };
  }
  const advice: DelayAdvice | null = top
    ? {
        cause: top.cause,
        title: `${DELAY[top.cause].label}: ${lostText(top.minutes)} lost${rows.length > 1 ? `, mostly at ${siteDef(top.site).short}` : ''}`,
        detail: DELAY[top.cause].advice,
        upgrade: DELAY[top.cause].upgrade,
        staff: DELAY[top.cause].staff,
      }
    : null;

  const onTime = shipments > 0 ? Math.max(0, shipments - late) / shipments : null;
  let tone: DayReport['tone'] = 'good';
  let headline = 'A day in profit';
  if (net < 0) {
    tone = 'bad';
    headline = 'The day closed at a loss';
  } else if (onTime !== null && onTime < 0.9) {
    tone = 'warn';
    headline = `In profit, but ${late} shipment${late === 1 ? '' : 's'} late`;
  } else if (shipments > 0 && late === 0) {
    headline = 'In profit, every shipment on time';
  }

  return {
    day,
    tone,
    headline,
    revenue,
    costs,
    penalties,
    net,
    shipments,
    late,
    onTime,
    xp,
    vsPrevious,
    sites:
      rows.length > 1
        ? rows.map(({ s, d }) => ({ siteId: s.siteId as SiteId, name: siteDef(s.siteId as SiteId).short, net: netOf(d), shipments: d.shipments, late: d.late }))
        : [],
    advice,
  };
}
