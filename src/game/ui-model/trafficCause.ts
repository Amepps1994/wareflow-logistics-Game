/**
 * Why a lane on the traffic heat map is hot, and what the player can do about it with the controls the game has
 * (ui-model/traffic.ts gives the figures, systems/trafficMeter.ts records them). Pure and read-only: it changes no rule
 * (the heat map stays a meter: Andrew's "heat map only", 1.14) and suggests only the existing choices that act on that
 * kind of lane, with what they cannot do.
 *
 * - A lane busy all the time with nobody waiting is flowing, not jammed; one that queues forklifts or holds jobs back
 *   is blocked. A record only minutes old says it is still collecting, rather than showing an empty lane as all clear.
 * - The jobs waiting on it now (put-aways, picks, unloads, loads, by product) say what is competing for it.
 * - A rack aisle, a door's lane, the sorting area and the cold room each take one forklift at a time: another
 *   forklift joins the queue rather than clearing it, and the advice says so instead of offering one.
 * - A door lane held by an order waiting for its stock or its picks is a stock problem, not a door one.
 * - The cross aisle's junctions are crossed by every trip between the docks and the far aisles and to the chargers.
 */
import type { GameState, Task } from '../../types/game';
import { getLayout } from '../layout/siteLayout';
import { product } from '../../data/products';
import { trafficView, HEAT_LABEL, type ZoneHeat } from './traffic';
import type { RightTab } from '../../stores/uiStore';

export type LaneState = 'collecting' | 'quiet' | 'flowing' | 'blocked';

export interface CauseAction {
  text: string;
  /** The page with that control, if it has one. */
  tab?: RightTab;
}

export interface ZoneCause {
  id: string;
  label: string;
  state: LaneState;
  /** One line: what is going on there. */
  headline: string;
  /** The figures behind it, and the trend against the two hours before. */
  figures: string;
  trend: string;
  /** The jobs waiting on it now, by kind and product (null with none). */
  now: string | null;
  /** The choices that act on this kind of lane. */
  actions: CauseAction[];
  /** What would not help, when a player is likely to reach for it. */
  caution: string | null;
}

/** Game minutes a record needs before a lane's figures are worth reading. */
const COLLECTING = 20;

const KIND_WORD: Record<Task['type'], [string, string]> = {
  unload: ['unload', 'unloads'],
  putaway: ['put-away', 'put-aways'],
  pick: ['pick', 'picks'],
  load: ['load', 'loads'],
  move: ['move', 'moves'],
  recount: ['count', 'counts'],
};

/** The lane each slot is worked from (its nav node's zone). */
function laneOfSlot(L: ReturnType<typeof getLayout>, slotId: string | null | undefined): string | null {
  if (!slotId) return null;
  const def = L.slots[slotId];
  if (!def) return null;
  return L.nodes[def.node]?.zone ?? null;
}

/** The jobs waiting on (or working in) lane `id` now: held back by it, or going to or from a slot in it. */
function jobsOn(s: GameState, id: string): Task[] {
  const L = getLayout(s);
  return Object.values(s.tasks).filter((t) => {
    if (t.status !== 'pending' && t.status !== 'active') return false;
    if (t.heldBy === id) return true;
    const from = t.from.kind === 'slot' ? t.from.slotId : null;
    const to = t.destSlot ?? (t.to.kind === 'slot' ? t.to.slotId : null);
    if (laneOfSlot(L, from) === id || laneOfSlot(L, to) === id) return true;
    if (id.startsWith('dock:') && t.dockId && id === `dock:${t.dockId}`) return true;
    return false;
  });
}

function nowLine(s: GameState, tasks: Task[]): string | null {
  if (!tasks.length) return null;
  const kinds = new Map<Task['type'], number>();
  const skus = new Map<string, number>();
  for (const t of tasks) {
    kinds.set(t.type, (kinds.get(t.type) ?? 0) + 1);
    const p = t.palletId ? s.pallets[t.palletId] : undefined;
    if (p) skus.set(p.sku, (skus.get(p.sku) ?? 0) + 1);
  }
  const k = [...kinds].sort((a, b) => b[1] - a[1]).map(([type, n]) => `${n} ${KIND_WORD[type][n === 1 ? 0 : 1]}`);
  const top = [...skus].sort((a, b) => b[1] - a[1]).slice(0, 2).map(([sku]) => product(sku).name);
  return `Now: ${k.join(', ')}${top.length ? ` (${top.join(', ')})` : ''}.`;
}

const mins = (m: number) => (m < 1 ? 'under a minute' : `${Math.round(m)} min`);

/** The cause panel for zone `id` of site `s`, or null if the site has no such zone. */
export function zoneCause(s: GameState, id: string): ZoneCause | null {
  const v = trafficView(s);
  const z: ZoneHeat | undefined = v.zones.find((x) => x.id === id);
  if (!z) return null;
  const held = z.queuedMin + z.jobsMin;
  const figures = `Last ${z.minutes >= 115 ? '2 h' : mins(z.minutes)}: held up ${mins(held)} (forklifts queueing ${mins(z.queuedMin)}, jobs waiting ${mins(z.jobsMin)}), in use ${Math.round(z.heldPct * 100)}% of the time${z.kind === 'cross' ? '' : `, ${z.went} went in`}.`;
  const trend = z.before
    ? `The two hours before: ${HEAT_LABEL[z.before.band].toLowerCase()}, held up ${mins(z.before.queuedMin + z.before.jobsMin)}${held > z.before.queuedMin + z.before.jobsMin + 2 ? ' (worse now)' : held + 2 < z.before.queuedMin + z.before.jobsMin ? ' (better now)' : ' (about the same)'}.`
    : 'No two hours before to compare yet.';
  const tasks = jobsOn(s, id);
  const state: LaneState = z.minutes < COLLECTING ? 'collecting' : z.band >= 3 || (z.band >= 2 && held >= 3 && z.queuedMin + z.jobsMin > z.minutes * 0.05) ? 'blocked' : z.heldPct >= 0.5 ? 'flowing' : 'quiet';
  const headline =
    state === 'collecting'
      ? `${z.label}: still collecting (${mins(z.minutes)} measured), too soon to call it quiet.`
      : state === 'blocked'
        ? `${z.label} is ${HEAT_LABEL[z.band].toLowerCase()}: ${z.queuedMin >= z.jobsMin ? 'forklifts queue for it' : 'jobs wait for room in it'}.`
        : state === 'flowing'
          ? `${z.label} is busy but flowing: in use ${Math.round(z.heldPct * 100)}% of the time with little waiting.`
          : `${z.label} is quiet.`;
  const actions: CauseAction[] = [];
  let caution: string | null = null;
  const oneAtATime = z.kind !== 'cross';
  if (z.kind === 'aisle') {
    const strategy = s.slotting?.strategy ?? 'nearest';
    if (strategy !== 'demand') actions.push({ text: 'Store by demand (Stock → Storage): the fast movers go near the docks and low in the racks, so fewer trips run deep into one aisle.', tab: 'stock' });
    if (strategy !== 'grouped') actions.push({ text: 'Or group stock by product: each product’s pallets together, so picks for one order stay in fewer aisles.', tab: 'stock' });
    actions.push({ text: 'More rack aisles (Upgrades: expanded storage) spread the put-aways over more lanes.', tab: 'upgrades' });
  } else if (z.kind === 'dock') {
    const dockId = id.slice(5);
    const t = s.docks[dockId]?.truckId ? s.trucks[s.docks[dockId].truckId] : undefined;
    const sh = t ? s.shipments[t.shipmentId] : undefined;
    if (t && t.direction === 'outbound' && (t.waitCause === 'stock' || t.waitCause === 'picking' || (sh && sh.short > 0))) {
      actions.push({ text: `The door is held by ${t.id}, an order waiting for its ${t.waitCause === 'picking' ? 'picks' : 'stock'}: reorders and picking clear it, not another door.`, tab: 'stock' });
    } else {
      actions.push({ text: 'Spread the arrivals at this door (Dock schedule, B), or ask a client for off-peak deliveries (Contracts) if trucks bunch at the rush.', tab: 'schedule' });
      actions.push({ text: 'Keep the door to one direction, or add a dock (Upgrades), so its lane is shared by fewer trucks.', tab: 'upgrades' });
    }
  } else if (z.kind === 'sort' && s.building?.hub) {
    actions.push({ text: 'The sort hall clears as fast as its sorters scan the cages and push them to the holding rows: more sorters on the shift (Staff) or automated sorting (Upgrades) let it take the next cage sooner.', tab: 'staff' });
    caution = 'More forklifts would not clear it: the sorters push the cages out, and the forklifts fetch them from the holding rows.';
  } else if (z.kind === 'sort') {
    actions.push({ text: 'The sorting area clears as fast as its sorters scan: more sorters on the shift (Staff) or automated sorting (Upgrades) let it take the next pallet sooner.', tab: 'staff' });
    caution = 'More forklifts would not clear it: one forklift goes in at a time, and only once a lane is sorted.';
  } else if (z.kind === 'hold') {
    actions.push({ text: 'The holding strip empties as the vans dock: sorted cages wait here for their order\u2019s door. More outbound doors (Upgrades) or spreading the orders (Dock schedule) move them on sooner.', tab: 'upgrades' });
  } else if (z.kind === 'cross') {
    actions.push({ text: 'Every trip between the docks and the far aisles crosses here: storing by demand keeps the fast movers near the docks, so fewer trips cross the middle.', tab: 'stock' });
    actions.push({ text: 'Trips to the chargers cross it too: a lower charge threshold (Settings) sends forklifts to charge less often in the shift.' });
  } else if (z.kind === 'cold' || z.kind === 'hazard') {
    actions.push({ text: `The ${z.kind === 'cold' ? 'cold room' : 'hazard cage'} takes one forklift at a time: its put-aways and picks wait their turn. A client with fewer ${z.kind === 'cold' ? 'cold' : 'hazardous'} pallets, or spreading them over the day, eases it.`, tab: 'contracts' });
  } else {
    actions.push({ text: 'Forklifts queue to charge: a fast charger (Upgrades) or a lower charge threshold (Settings) frees the chargers sooner.', tab: 'upgrades' });
  }
  if (!caution && oneAtATime && state === 'blocked') caution = 'Another forklift would join the queue rather than clear it: the lane takes one at a time.';
  return { id, label: z.label, state, headline, figures, trend, now: nowLine(s, tasks), actions, caution };
}
