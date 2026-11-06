/**
 * The capacity forecast in words, for the Contracts tab, the upgrade cards and Needs attention: each limit's share at
 * the busiest hour, the one likely to give first and why, what would help (an upgrade the site can buy, a crew
 * change, a door setting, or nothing short of turning work down), and what the figures leave out. One reading of
 * systems/capacityForecast for every place that shows it, so they never disagree.
 */
import type { Dock, EntityRef, GameState, ShiftId, UpgradeId } from '../../types/game';
import { capacityForecast, doorRemedy, type CapacityDimension, type CapacityForecast, type CapacityId, type ForecastChange, type Risk } from '../systems/capacityForecast';
import { canBuyUpgrade } from '../config/sites';
import { UPGRADE_BY_ID } from '../config/upgrades';
import { SHIFT_BY_ID } from '../config/staff';
import { dockName, getLayout } from '../layout/siteLayout';
import { wanted } from '../systems/staffSystem';
import { nextSize } from '../config/warehouse';
import type { Tone } from './describe';

/** Rush-hour load: comfortable below the mark, stretched up to full capacity, overloaded beyond (as the Contracts tab always read it). */
export const LOAD_MARK = 0.85;

export function loadTone(share: number): Tone {
  return share < LOAD_MARK ? 'good' : share < 1 ? 'warn' : 'bad';
}

export const LIMIT_LABEL: Record<CapacityId, string> = {
  forklifts: 'Forklifts',
  docks: 'Doors',
  sorting: 'Sorting area',
  sorters: 'Sorters',
  doorLanes: 'Door lanes',
  charging: 'Chargers',
  storage: 'Racks',
};

/** The order the rows are listed in. */
const ORDER: CapacityId[] = ['forklifts', 'docks', 'sorting', 'sorters', 'doorLanes', 'charging', 'storage'];

export interface CapacityRow {
  id: CapacityId;
  label: string;
  /** Whole percent now (null: the site has no such limit). */
  pct: number | null;
  /** With the change weighed (an offer, an upgrade), when there is one. */
  after?: number | null;
  tone: Tone;
  /** A few words beside the bar: "evening crew", "one forklift at a time", "not built", "estimate". */
  note: string;
  estimate: boolean;
  bottleneck: boolean;
}

export type CapacityAction = { kind: 'upgrade'; id: UpgradeId; label: string } | { kind: 'staff'; label: string } | { kind: 'look'; entity: EntityRef; label: string };

/** A door queue worth a line: which doors, about how long a truck waits for one at the rush, and why. */
export interface DoorQueueLine {
  direction: 'inbound' | 'outbound';
  risk: 'medium' | 'high';
  /** Whole game minutes (an estimate). */
  minutes: number;
  /** "Order door: trucks likely to wait about 9 min at the rush (1 door; they come in bunches)". */
  text: string;
  tone: Tone;
}

export interface CapacityView {
  /** Whole percent of the tightest limit (null with no clients). */
  overall: number | null;
  tone: Tone;
  /** "Room to grow", "Stretched", "Overloaded", or "No clients yet". */
  label: string;
  rows: CapacityRow[];
  bottleneck: CapacityId | null;
  /** "Sorting area 109%: the likely bottleneck." ('' with no clients). */
  headline: string;
  /** Why that limit, in a sentence or two of numbers from the forecast. */
  why: string;
  /** What would help, without promising it fixes everything. */
  advice: string;
  actions: CapacityAction[];
  /** The door queues with a medium or high risk (apart from the bars: a wait, not a share of capacity). */
  doorQueues: DoorQueueLine[];
  /** Risks the figures leave out, one sentence each. */
  risks: string[];
  /** What the figures are: the same line everywhere. */
  basis: string;
}

/** "order door", "delivery doors", "doors" (a pool open to both). */
function doorWord(q: { direction: 'inbound' | 'outbound'; doors: number; shared: boolean }): string {
  const what = q.shared ? '' : q.direction === 'inbound' ? 'delivery ' : 'order ';
  return `${what}door${q.doors === 1 ? '' : 's'}`;
}

/**
 * A conveyor door the site could give to orders: the highest-numbered of two or more fitted (one always stays), so
 * deliveries keep a conveyor. Taken out, it takes both directions and forklifts unload its deliveries. In two-site test
 * careers whose second site jammed at its two order doors (seeds 3, 5 and 8), taking one of its two out on opening
 * halved its late shipments or better (docs/bug-sweep-2026-10-23.md).
 */
export function spareConveyorDock(s: GameState): Dock | undefined {
  // (a hub's inbound doors are in its north wall and keep their conveyors: none there is spare)
  const fitted = Object.values(s.docks)
    .filter((d) => d.conveyor === 'fitted' && d.side !== 'north')
    .sort((a, b) => b.number - a.number);
  return fitted.length >= 2 ? fitted[0] : undefined;
}

export function conveyorDoorTip(d: Dock): string {
  return `Dock ${d.number} has a conveyor, so it takes deliveries only: with the conveyor taken out (its panel) it loads orders too, and forklifts unload its deliveries.`;
}

/** "about 9 min", "a few minutes" under 3 (the figure is an estimate: no decimals). */
export function waitText(minutes: number): string {
  return minutes < 3 ? 'a few minutes' : `about ${Math.round(minutes)} min`;
}

/** Each direction's door queue with a medium or high risk, in words (none with every queue low). */
export function doorQueueLines(f: CapacityForecast): DoorQueueLine[] {
  const docks = f.dimensions.find((d) => d.id === 'docks');
  const out: DoorQueueLine[] = [];
  const seen = new Set<string>();
  for (const q of docks?.queue ?? []) {
    if (q.risk === 'low') continue;
    // a pool of doors open to both: one line for the pool
    if (q.shared && seen.has('pool')) continue;
    if (q.shared) seen.add('pool');
    const word = doorWord(q);
    const why = q.cause === 'doors' ? `${q.doors} ${word} in use about ${Math.round(q.utilisation * 100)}% of the rush` : `${q.doors} ${word}; trucks come in bunches`;
    const head = `${word.charAt(0).toUpperCase()}${word.slice(1)}`;
    out.push({ direction: q.direction, risk: q.risk, minutes: Math.round(q.waitMinutes), text: `${head}: trucks likely to wait ${waitText(q.waitMinutes)} at the rush (${why}) · estimate`, tone: q.risk === 'high' ? 'warn' : 'info' });
  }
  return out;
}

export const BASIS =
  'Estimates for normal conditions at the busiest hours (9–11:30, 14–16:30), from your clients’ terms and the crews on the roster; door waits allow for trucks arriving in bunches. Breakdowns, weather and staff off sick are not predicted.';

const pctOf = (x: number | null | undefined) => (x === null || x === undefined ? null : Math.round(x * 100));
const num = (x: number) => (x >= 10 ? String(Math.round(x)) : (Math.round(x * 10) / 10).toString());
const shiftName = (sh: ShiftId | undefined) => (sh ? SHIFT_BY_ID[sh].label.toLowerCase() : 'day');

/** Can the site buy (another level of) this upgrade now, cash aside? */
export function upgradeOpen(s: GameState, id: UpgradeId): boolean {
  return canBuyUpgrade(s, id) && s.progress.level >= UPGRADE_BY_ID[id].requiresLevel;
}

function rowNote(d: CapacityDimension, s: GameState): string {
  if (!d.applicable) return d.id === 'sorting' && s.building?.hub ? 'no forklift lane: the sorters push the cages' : d.id === 'sorting' || d.id === 'sorters' ? 'no sorting area' : 'not applicable';
  if (d.noSupply) return d.id === 'storage' ? 'no room for its goods' : d.id === 'forklifts' ? `no operators (${shiftName(d.shift)})` : d.id === 'sorters' ? `no sorters (${shiftName(d.shift)})` : 'none';
  switch (d.id) {
    case 'forklifts':
      return s.staffing.roster.autoCrew ? 'every forklift crewed' : `${shiftName(d.shift)} crew`;
    case 'docks': {
      // the share is truck time at the doors; a queue risk is a different thing and says so
      const q = (d.queue ?? []).filter((x) => x.risk !== 'low').sort((a, b) => b.waitMinutes - a.waitMinutes)[0];
      return q ? `${doorWord(q)} queue ${waitText(q.waitMinutes)}` : 'share of door time';
    }
    case 'sorting':
      return 'one forklift at a time';
    case 'sorters':
      return `${shiftName(d.shift)} shift`;
    case 'doorLanes':
      return 'busiest door · estimate';
    case 'charging':
      return 'estimate';
    case 'storage':
      return 'fill';
    default:
      return '';
  }
}

function riskText(r: Risk): string {
  switch (r.kind) {
    case 'shiftShort':
      return `The ${shiftName(r.shift)} crew has ${r.operators} operator${r.operators === 1 ? '' : 's'} for ${r.forklifts} forklifts.`;
    case 'noSorters':
      return `Nobody sorts on the ${shiftName(r.shift)} shift: deliveries then go into the racks unscanned.`;
    case 'chargeThreshold':
      return `Charging from ${Math.round(r.threshold)}% sends forklifts to the chargers often, and they can queue there.`;
    case 'racksNearFull':
      return `The racks are ${Math.round(r.fill * 100)}% full: every put-away takes longer from 90%.`;
    case 'zoneFull':
      return `The ${r.zone === 'cold' ? 'cold room' : 'hazard cage'} is full: ${r.zone === 'cold' ? 'chilled and frozen' : 'hazardous'} deliveries wait for room.`;
    case 'oneDoor':
      return `One door takes every ${r.direction === 'inbound' ? 'delivery' : 'order'}: in the rush trucks queue for it even below the mark.`;
    case 'doorQueue':
      return `Trucks are likely to wait ${waitText(r.minutes)} for ${r.doors === 1 ? 'the' : 'an'} ${doorWord(r)} at the rush${r.cause === 'bunching' ? ': they come in bunches, so a door or two queues below the mark' : ''} (an estimate; slow loading or a full sorting area keeps doors busy longer).`;
    case 'breakdowns':
      return 'A breakdown in a lane shuts it until the repair.';
  }
}

/**
 * The risk notes as the tab lists them: one door each way says so once, breakdowns go in the basis line, and the door
 * queues have lines of their own (CapacityView.doorQueues).
 */
function riskLines(risks: Risk[]): string[] {
  const doors = risks.filter((r) => r.kind === 'oneDoor');
  const out = risks.filter((r) => r.kind !== 'breakdowns' && r.kind !== 'oneDoor' && r.kind !== 'doorQueue').map(riskText);
  if (doors.length === 2) out.push('One door takes every delivery and one every order: in the rush trucks queue for them even below the mark.');
  else if (doors.length === 1) out.push(riskText(doors[0]!));
  return out;
}

/** Why the bottleneck is the bottleneck, and what would help, from the forecast's own numbers. */
function explain(s: GameState, f: CapacityForecast, d: CapacityDimension): { why: string; advice: string; actions: CapacityAction[] } {
  const actions: CapacityAction[] = [];
  const up = (id: UpgradeId, label: string) => {
    if (upgradeOpen(s, id)) actions.push({ kind: 'upgrade', id, label });
    return upgradeOpen(s, id);
  };
  const L = getLayout(s);
  const docks = Object.values(s.docks);
  switch (d.id) {
    case 'forklifts': {
      const n = Object.keys(s.forklifts).length;
      const crew = s.staffing.roster.autoCrew ? n : Math.min(n, wanted(s, d.shift ?? 'day', 'operator'));
      if (d.noSupply) {
        actions.push({ kind: 'staff', label: 'Staff tab' });
        return { why: `No operator is rostered on the ${shiftName(d.shift)} shift, so no forklift works then.`, advice: `Roster operators for the ${shiftName(d.shift)} shift (Staff tab).`, actions };
      }
      const why = `${crew} crewed forklift${crew === 1 ? '' : 's'} for about ${num(d.demandPerHour ?? 0)} pallet moves an hour at the ${shiftName(d.shift)} rush.`;
      if (crew < n) {
        actions.push({ kind: 'staff', label: 'Staff tab' });
        return { why, advice: `Crew the forklifts you have: ${crew} of ${n} have an operator on the ${shiftName(d.shift)} shift (Staff tab). A forklift bought now would need one too.`, actions };
      }
      const more = up('buyForklift', 'Buy a forklift');
      const kit = up('forkliftSpeed', 'Speed kit');
      return { why, advice: more || kit ? `${more ? 'Another forklift' : 'The speed kit'} adds capacity${more && kit ? ', and so does the speed kit' : ''}.` : 'The fleet is at its largest: the speed kit and fewer moves per pallet (a conveyor) are what is left.', actions };
    }
    case 'docks': {
      const inbound = docks.filter((x) => x.conveyor === 'fitted' || (!x.conveyor && x.mode !== 'outbound')).length;
      const outbound = docks.filter((x) => !x.conveyor && x.mode !== 'inbound').length;
      // at a hub the two kinds of door are separate: the remedy is the kind that gives
      const hub = !!s.building?.hub;
      const remedy = doorRemedy(s, d);
      const more = up(remedy, remedy === 'inboundDock' ? 'Add an inbound door' : hub ? 'Add a loading dock' : 'Add a dock');
      const doorWords = remedy === 'inboundDock' ? 'Another inbound door takes another delivery at a time.' : hub ? 'Another loading dock takes another order at a time.' : 'Another dock adds a door open to both directions.';
      // the queue that gives first, when the doors are named for it rather than for their share of the rush
      const q = (d.queue ?? []).filter((x) => x.risk === 'high').sort((a, b) => b.waitMinutes - a.waitMinutes)[0];
      if (q) {
        const word = doorWord(q);
        const why =
          q.cause === 'bunching'
            ? `Trucks for the ${q.doors === 1 ? '' : `${q.doors} `}${word} are likely to wait ${waitText(q.waitMinutes)} each at the rush, though the doors are in use only about ${pctOf(d.utilisation)}% of it: clients' trucks come in bunches, and with ${q.doors === 1 ? 'one door' : 'few doors'} a bunch queues.`
            : `The ${word} ${q.doors === 1 ? 'is' : 'are'} in use about ${pctOf(q.utilisation)}% of the rush, so trucks queue: ${waitText(q.waitMinutes)} each.`;
        // a door kept to the other direction (not a conveyor door: that takes deliveries only) can be opened to both
        const other = q.direction === 'inbound' ? 'outbound' : 'inbound';
        // (a hub's doors are each kind for good: no door there is opened to both)
        const swap = !hub && !q.shared && docks.find((x) => !x.conveyor && x.mode === other);
        // orders queue while a second conveyor door takes deliveries only: one taken out loads orders too (not at a hub)
        const belt = q.direction === 'outbound' && !swap ? spareConveyorDock(s) : undefined;
        const grow = !more && nextSize(s);
        const parts = [
          more ? doorWords : grow ? `This building has no room for another ${remedy === 'inboundDock' ? 'inbound door' : 'dock'}: the next size (${grow.name}) has more doors.` : '',
          swap ? `${dockName(swap)} is kept to ${other === 'inbound' ? 'deliveries' : 'orders'}: opened to both (its panel), it takes ${q.direction === 'inbound' ? 'deliveries' : 'orders'} too.` : '',
          belt ? conveyorDoorTip(belt) : '',
          'A dock checker at every door turns trucks round quicker.',
          more || swap || belt ? '' : `Otherwise weigh offers that add ${q.direction === 'inbound' ? 'deliveries' : 'orders'} at the rush.`,
        ];
        const at = docks.find((x) => (q.direction === 'inbound' ? x.conveyor === 'fitted' || (!x.conveyor && x.mode !== 'outbound') : !x.conveyor && x.mode !== 'inbound'));
        if (at) actions.push({ kind: 'look', entity: { kind: 'dock', id: at.id }, label: `Show ${dockName(at)}` });
        return { why, advice: parts.filter(Boolean).join(' '), actions };
      }
      const why = `Trucks need the doors about ${pctOf(d.utilisation)}% of the rush: ${docks.length} door${docks.length === 1 ? '' : 's'}, ${inbound} taking deliveries and ${outbound} taking orders.`;
      const typed = !hub && docks.some((x) => !x.conveyor && x.mode !== 'any');
      return { why, advice: [more ? doorWords : '', typed ? 'A door set to one direction can be opened to both (its panel).' : '', 'Quicker turnarounds come from a dock checker at every door.'].filter(Boolean).join(' '), actions };
    }
    case 'sorting': {
      const conveyed = f.pallets.conveyedShare;
      const visits = num(d.demandPerHour ?? 0);
      const why =
        conveyed >= 0.999
          ? `The sorting area takes one forklift at a time, and every delivery leaves it by forklift for the racks: about ${visits} visits an hour at the rush. Another forklift would queue for it.`
          : `The sorting area takes one forklift at a time, and a delivery a forklift unloads goes in twice (dropped, then taken to the racks): about ${visits} visits an hour at the rush. Another forklift would queue for it.`;
      const belt = docks.find((x) => !x.conveyor && x.mode !== 'outbound');
      const kit = up('forkliftSpeed', 'Speed kit');
      actions.push({ kind: 'look', entity: { kind: 'slot', id: L.sortSlotIds[0] ?? 'SRT-1' }, label: 'Show the sorting area' });
      const parts = [
        conveyed < 0.999 && belt ? `A conveyor at Dock ${belt.number} (its panel) saves the drop: conveyed deliveries skip one visit.` : '',
        kit ? 'The speed kit shortens each visit a little.' : '',
        'Beyond that it is close to what one sorting area can take: weigh offers that add deliveries.',
      ];
      return { why, advice: parts.filter(Boolean).join(' '), actions };
    }
    case 'sorters': {
      // (a hub's sorters push each cage to a holding row as well, and their rate is measured with that)
      const why = `The sorters on the ${shiftName(d.shift)} shift scan ${s.building?.hub ? 'and push ' : ''}about ${num(d.capacityPerHour ?? 0)} ${s.building?.hub ? 'cages' : 'pallets'} an hour; its rush brings about ${num(d.demandPerHour ?? 0)}.`;
      actions.push({ kind: 'staff', label: 'Staff tab' });
      const auto = up('automatedSorting', 'Automated sorting');
      return { why, advice: `Put another sorter on the ${shiftName(d.shift)} shift (Staff tab)${auto ? ', or automated sorting doubles their pace' : ''}.`, actions };
    }
    case 'doorLanes': {
      const why = `One forklift at a time works each door’s lane; the busiest door handles about ${num(d.demandPerHour ?? 0)} pallets an hour at the rush.`;
      const more = up('extraDock', 'Add a dock');
      return { why, advice: `${more ? 'Another dock spreads the work over more lanes. ' : ''}With Forklifts per door set to One (Settings, Operations), spare forklifts take other work instead of waiting at a busy door.`, actions };
    }
    case 'charging': {
      const why = `The work takes about ${num(d.demandPerHour ?? 0)}% of a battery an hour, against about ${num(d.capacityPerHour ?? 0)}% the ${Object.keys(s.chargers).length} chargers put back.`;
      const ch = up('fastCharger', 'Forklift charger');
      const bat = up('forkliftBattery', 'Battery upgrade');
      return { why, advice: ch || bat ? `${ch ? 'Another, faster charger' : ''}${ch && bat ? ' or ' : ''}${bat ? 'the battery upgrade' : ''} keeps more forklifts working.` : 'The chargers are at their best: a lower charge threshold (Settings) keeps forklifts off them longer.', actions };
    }
    case 'storage': {
      if (d.noSupply) {
        up('coldRoom', 'Cold room');
        return { why: 'Its goods need a part of the racks this site does not have.', advice: 'A cold room (Upgrades) takes chilled and frozen goods; otherwise this client cannot be served here.', actions };
      }
      const more = up('expandedStorage', 'Expanded storage');
      return { why: `The racks would be about ${pctOf(d.utilisation)}% full; from 90% every put-away takes longer.`, advice: more ? 'Expanded storage adds rack lines; or let stock run down before signing.' : 'Let stock run down before signing more.', actions };
    }
  }
}

/** Limits the Contracts tab shows before "All limits" is opened. */
export const SHORT_ROWS = 3;

/**
 * The rows to show with the list folded: the likely bottleneck, every limit at or past the mark (now or with the offer),
 * and the tightest others up to SHORT_ROWS, in the tab's usual order. Folded, a small screen keeps the bottleneck's
 * line and the offers in sight; the rest is one press away.
 */
export function shortRows(rows: CapacityRow[]): CapacityRow[] {
  const at = (r: CapacityRow) => Math.max(r.pct ?? -1, r.after ?? -1);
  const keep = new Set(rows.filter((r) => r.bottleneck || at(r) >= LOAD_MARK * 100).map((r) => r.id));
  for (const r of [...rows].filter((x) => x.pct !== null).sort((a, b) => at(b) - at(a))) {
    if (keep.size >= SHORT_ROWS) break;
    keep.add(r.id);
  }
  return rows.filter((r) => keep.has(r.id));
}

/** The highest estimated limit above the named one, in whole percent (null when there is none). */
function higherEstimate(f: CapacityForecast, top: CapacityDimension): CapacityDimension | null {
  const at = pctOf(top.utilisation) ?? 0;
  const above = f.dimensions.filter((d) => d.id !== top.id && d.applicable && d.confidence === 'estimated' && (pctOf(d.utilisation) ?? -1) > at);
  return above.sort((a, b) => b.utilisation! - a.utilisation!)[0] ?? null;
}

/** The forecast as the Contracts tab shows it. */
export function capacityView(s: GameState, f: CapacityForecast = capacityForecast(s), after?: CapacityForecast): CapacityView {
  const shown = after ?? f;
  const byId = new Map(f.dimensions.map((d) => [d.id, d]));
  const afterBy = after ? new Map(after.dimensions.map((d) => [d.id, d])) : null;
  const rows: CapacityRow[] = ORDER.map((id) => {
    const d = byId.get(id)!;
    const a = afterBy?.get(id);
    const pct = d.applicable ? pctOf(d.utilisation) : null;
    const pa = a ? (a.applicable ? pctOf(a.utilisation) : null) : undefined;
    const tone = (pa ?? pct) === null ? 'neutral' : loadTone(((pa ?? pct) as number) / 100);
    const row: CapacityRow = { id, label: LIMIT_LABEL[id], pct, tone, note: rowNote(a ?? d, s), estimate: (a ?? d).confidence === 'estimated', bottleneck: shown.bottleneck === id };
    if (after) row.after = pa ?? null;
    return row;
  });
  const overall = pctOf(shown.overall);
  const tone: Tone = overall === null ? 'neutral' : loadTone(overall / 100);
  const label = overall === null ? 'No clients yet' : tone === 'good' ? 'Room to grow' : tone === 'warn' ? 'Stretched' : 'Overloaded';
  const top = shown.bottleneck ? shown.dimensions.find((d) => d.id === shown.bottleneck)! : null;
  const e = top ? explain(s, shown, top) : { why: '', advice: '', actions: [] };
  // the status can be stretched by a door queue alone, every limit under the mark: the tone and the label follow it
  const queued = shown.status === 'stretched' && tone === 'good';
  const qTop = top?.id === 'docks' ? (top.queue ?? []).filter((q) => q.risk === 'high').sort((a, b) => b.waitMinutes - a.waitMinutes)[0] : undefined;
  // an estimate names the limit only when clearly the tightest (systems/capacityForecast): one a little higher is said
  // to be an estimate, so "the tightest limit" never sits above a higher figure in the same box
  const higher = top ? higherEstimate(shown, top) : null;
  const headline = top
    ? qTop && (queued || tone !== 'good')
      ? `Doors: trucks likely to queue for the ${doorWord(qTop)} at the rush (${waitText(qTop.waitMinutes)} each).`
      : `${LIMIT_LABEL[top.id]} ${pctOf(top.utilisation)}%: ${tone === 'good' ? 'the tightest limit' : 'the likely bottleneck'}${higher ? ` (${LIMIT_LABEL[higher.id]} ${pctOf(higher.utilisation)}% is only an estimate)` : ''}.`
    : '';
  const shownTone: Tone = queued ? 'warn' : tone;
  return {
    overall,
    tone: shownTone,
    label: queued ? 'Stretched' : label,
    rows,
    bottleneck: shown.bottleneck,
    headline,
    why: e.why,
    advice: shownTone === 'good' ? '' : e.advice,
    actions: shownTone === 'good' ? [] : e.actions,
    doorQueues: doorQueueLines(shown),
    risks: riskLines(shown.risks),
    basis: BASIS,
  };
}

/** An offer or renewal weighed: the view with it, and a line on what it does to the limits. */
export function offerCapacity(s: GameState, change: ForecastChange, now: CapacityForecast = capacityForecast(s)): { view: CapacityView; summary: string; tone: Tone } {
  const after = capacityForecast(s, change);
  const view = capacityView(s, now, after);
  const b = view.rows.find((r) => r.bottleneck);
  const moved = view.rows.filter((r) => r.pct !== null && r.after !== null && r.after !== undefined && r.after - r.pct >= 5).sort((x, y) => (y.after ?? 0) - (x.after ?? 0));
  const others = moved.filter((r) => !r.bottleneck).slice(0, 2);
  const topDim = b ? after.dimensions.find((d) => d.id === b.id) : undefined;
  const higher = view.tone === 'good' && topDim ? higherEstimate(after, topDim) : null;
  // a higher estimate beside it (see capacityView): the bottleneck is the tightest of the firmer figures
  const tightest = higher ? ', the tightest firm limit' : ', the tightest';
  const summary = b
    ? `${b.label} ${b.after}%${view.tone === 'good' ? tightest : ', likely the bottleneck'}${others.length ? ` · ${others.map((r) => `${r.label} ${r.after}%`).join(' · ')}` : ''}.`
    : '';
  // another forklift does not ease a lane, a door or the sort benches: say so where it matters
  const notForklifts = view.tone !== 'good' && b && b.id !== 'forklifts' && b.id !== 'charging' && b.id !== 'storage' ? ' Another forklift alone would not ease it.' : '';
  return { view, summary: summary + notForklifts + queueChange(now, after), tone: view.tone };
}

/** " Order door: wait a few minutes → about 9 min at the rush." where an offer takes a door queue to a medium or high risk, or adds 3+ minutes to one. */
export function queueChange(now: CapacityForecast, after: CapacityForecast): string {
  const qs = (f: CapacityForecast) => f.dimensions.find((d) => d.id === 'docks')?.queue ?? [];
  const before = qs(now);
  const parts: string[] = [];
  for (const q of qs(after)) {
    if (q.risk === 'low') continue;
    const was = before.find((x) => x.direction === q.direction);
    const a = was?.waitMinutes ?? 0;
    if (was && was.risk === q.risk && q.waitMinutes - a < 3) continue;
    const word = doorWord(q);
    const line = `${word.charAt(0).toUpperCase()}${word.slice(1)}: wait ${waitText(a)} → ${waitText(q.waitMinutes)} at the rush`;
    if (!parts.includes(line)) parts.push(line);
  }
  return parts.length ? ` ${parts.join('; ')} (estimate).` : '';
}
