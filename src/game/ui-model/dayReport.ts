/**
 * The end-of-day report: how the day that just closed went for the company
 * (money, shipments, lateness), how each site did, and the one delay most
 * worth fixing tomorrow. Built from the day records economySystem writes at
 * midnight, so it reads the same at any game speed.
 */
import type { DayRecord, DelayCause, GameState, UpgradeId } from '../../types/game';
import type { CapacityId } from '../systems/capacityForecast';
import { LIMIT_LABEL } from './capacity';
import { DELAY, DELAY_CAUSES } from '../config/delays';
import { siteDef, type SiteId } from '../config/sites';
import { clockString, dayOf, gameMinutes } from '../../utils/format';
import { OFF_PEAK } from '../config/appointments';
import { ADVICE_MIN, causeAdvice, lostText, sortingAdvice, type DelayAdvice } from './delays';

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
  // the conveyor backing up: the forecast says whether the sorters, the sorting area's lane or the forklifts were the limit
  const site = top ? states.find((x) => x.siteId === top.site) : undefined;
  const sortWhy = top?.cause === 'sorting' && site ? sortingAdvice(site) : null;
  // the advice as it stands at that site: no dock to add where the building has no room for one
  const base = top ? (site ? causeAdvice(site, top.cause) : { detail: DELAY[top.cause].advice, upgrade: DELAY[top.cause].upgrade }) : null;
  const advice: DelayAdvice | null = top
    ? {
        cause: top.cause,
        title: `${DELAY[top.cause].label}: ${lostText(top.minutes)} lost${rows.length > 1 ? `, mostly at ${siteDef(top.site).short}` : ''}`,
        detail: sortWhy?.detail ?? base!.detail,
        upgrade: sortWhy ? sortWhy.upgrade : base!.upgrade,
        staff: sortWhy ? sortWhy.staff : DELAY[top.cause].staff,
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

// ---------------------------------------------------------------------------
// After you act: what an upgrade was expected to ease, and what the next full day showed

/** An upgrade the player bought, with what the capacity forecast expected it to change (kept for the session, not saved). */
export interface DecisionNote {
  /** The game this was in (gameStore's session): a note never carries into another career. */
  session: number;
  siteId: SiteId;
  upgrade: UpgradeId;
  name: string;
  day: number;
  /** The limits the forecast moved, before and after (whole percent; null: the site had no such limit). */
  expects: { id: CapacityId; a: number | null; b: number | null }[];
  /** The door waits it was to shorten, in the upgrade card's words ("Wait for the order door at the rush: about 9 min → a few minutes (estimate)."). */
  waits?: string;
}

/** The truck-delay causes each limit shows up as. */
const CAUSES: Record<CapacityId, DelayCause[]> = {
  forklifts: ['forklift'],
  docks: ['dock'],
  sorting: ['sorting', 'lanes'],
  sorters: ['sorting'],
  doorLanes: ['lanes'],
  charging: ['forklift'],
  storage: ['storage'],
};

/**
 * For the day report of `day`: each upgrade bought the day before, what it was expected to ease, and that delay on
 * `day` against the last full day before the purchase, with the day's shipments for context. An observation over
 * two days with other things changing, and it says so; nothing when either day is missing or nothing was expected.
 */
export function afterAction(states: GameState[], notes: DecisionNote[], session: number, day: number): string[] {
  const out: string[] = [];
  for (const n of notes) {
    if (n.session !== session || n.day !== day - 1) continue;
    const s = states.find((x) => x.siteId === n.siteId);
    const before = s?.economy.days.find((d) => d.day === n.day - 1);
    const after = s?.economy.days.find((d) => d.day === day);
    const main = n.expects.filter((e) => e.b !== null).sort((x, y) => (y.a ?? 0) - (y.b ?? 0) - ((x.a ?? 0) - (x.b ?? 0)))[0];
    if (!s || !before || !after || !main) continue;
    const lost = (d: DayRecord) => CAUSES[main.id].reduce((a, c) => a + gameMinutes(d.delays?.[c] ?? 0), 0);
    const where = states.length > 1 ? ` at ${siteDef(n.siteId).short}` : '';
    const share = main.a === null ? `${LIMIT_LABEL[main.id]} (new, about ${main.b}% at the rush)` : `${LIMIT_LABEL[main.id].toLowerCase()} (${main.a}% → about ${main.b}% at the rush)`;
    // the door wait as the card put it: "the wait for the order door at the rush (about 9 min → a few minutes)"
    const wait = n.waits ? /^Wait for (.+?) at the rush: (.+)$/.exec(n.waits.replace(/ \(estimate\)\.$/, '').split('; ')[0]!) : null;
    const expected = wait ? `${share} and the wait for ${wait[1]} (${wait[2]} at the rush)` : share;
    out.push(
      `${n.name} (day ${n.day}${where}) was expected to ease ${expected}. Trucks lost ${lostText(lost(after))} to ${DELAY[CAUSES[main.id][0]!].label.toLowerCase()} on day ${day}, against ${lostText(lost(before))} on day ${n.day - 1}; ${after.shipments} shipped (${after.late} late) against ${before.shipments} (${before.late}). Traffic, crews and clients changed too, so this is what happened, not a controlled test.`,
    );
  }
  return out;
}

// ---------------------------------------------------------------------------
// Your choices that day: services, off-peak deliveries, rebookings, and what the day showed

/**
 * For the day report of `day`: the forklift services that day and the faults they caught (what a caught fault would
 * have cost is not known: it never happened), the clients delivering off-peak and what it took off their pay, and the
 * arrivals moved in the Dock schedule with their fees, each against what the trucks lost waiting for a door that day and
 * the day before. Observations with other things changing, and they say so; nothing for a choice not made.
 */
export function yourChoices(states: GameState[], day: number): string[] {
  const out: string[] = [];
  const many = states.length > 1;
  for (const s of states) {
    const where = many ? ` at ${siteDef(s.siteId).short}` : '';
    const today = s.economy.days.find((d) => d.day === day);
    const before = s.economy.days.find((d) => d.day === day - 1);
    if (!today) continue;
    const doorWait = (d: DayRecord | undefined) => (d ? gameMinutes((d.delays?.dock ?? 0) + (d.delays?.assign ?? 0)) : null);
    const vs = (now: number | null, was: number | null) => (now === null ? '' : `${lostText(now)} lost waiting for a door${was === null ? '' : ` (${lostText(was)} the day before)`}`);
    // services that day, and faults their cover caught
    const log = (s.maintenance?.log ?? []).filter((e) => dayOf(e.at) === day);
    const served = log.filter((e) => e.kind === 'serviced');
    const caught = log.filter((e) => e.kind === 'caught');
    const calledOff = log.filter((e) => e.kind === 'cancelled');
    if (served.length || caught.length) {
      const fees = served.reduce((a, e) => a + e.cost, 0);
      // when each began and what the day's services cost, as the ledger has them
      const when = served.map((e) => `${e.forkliftId} at ${clockString(e.at)}`).join(', ');
      out.push(
        `${served.length ? `Services${where}: ${when} ($${fees}).` : `No service${where} that day.`} ${caught.length ? `Faults a service caught: ${caught.length} (${caught.map((e) => `${e.forkliftId} at ${clockString(e.at)}`).join(', ')}); what each would have cost, had it stopped the forklift, is not known.` : 'No fault was caught that day.'}${calledOff.length ? ` Called off: ${calledOff.map((e) => e.forkliftId).join(', ')}.` : ''}`,
      );
    }
    // off-peak deliveries in force that day
    const off = Object.values(s.contracts.active).filter((c) => c.status === 'active' && c.terms.offPeak && c.terms.inPerDay > 0);
    if (off.length) {
      const cost = off.reduce((a, c) => a + c.terms.inPerDay * ((c.terms.pallets[0] + c.terms.pallets[1]) / 2) * c.terms.rateIn * OFF_PEAK.discount, 0);
      out.push(
        `Off-peak deliveries${where}: ${off.map((c) => c.client).join(', ')}, about $${Math.round(cost)} a day off their pay. ${vs(doorWait(today), doorWait(before))}. An observation, not a controlled test: the rest of the day changed too.`,
      );
    }
    // the Dock schedule's moves that day (the book holds the latest day it was used)
    const b = s.appointments;
    if (b && b.day === day && b.free + b.charged > 0) {
      out.push(
        `Arrivals moved${where}: ${b.free + b.charged} (${b.later} later, ${b.earlier} sooner${b.fees ? `, $${b.fees} in carrier fees` : ', all free'}); every deadline stayed. ${vs(doorWait(today), doorWait(before))}. An observation, not a controlled test.`,
      );
    }
  }
  return out;
}
