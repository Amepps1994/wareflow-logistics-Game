/**
 * Handling cost of every rack slot, in metres: how far a forklift drives from
 * the nearest dock door to the slot's aisle position along the lane graph,
 * plus a penalty for each rack level it has to lift to. Cheap slots are near
 * the docks and low in the racks (with docks spread along the wall, that is
 * the front bays of every aisle).
 *
 * The table is derived from the layout alone, so it is computed once per
 * layout (layouts are cached per fixture signature) and kept in a WeakMap
 * beside it rather than in the game state.
 */
import type { SlotZone } from '../../types/game';
import type { SiteLayout } from './siteLayout';

/** Metres of travel one rack level is worth (lifting up and back down at fork speed). */
export const LIFT_PENALTY = 5;

export interface SlotCostTable {
  /** Handling cost (m) per rack slot id. */
  cost: Record<string, number>;
  /** Rack slot ids of each storage zone, cheapest first. */
  order: Record<SlotZone, string[]>;
  /** Position of each rack slot in its zone's order (0 = the cheapest). */
  pos: Record<string, number>;
}

const cache = new WeakMap<SiteLayout, SlotCostTable>();

export function slotCosts(L: SiteLayout): SlotCostTable {
  let table = cache.get(L);
  if (!table) {
    table = build(L);
    cache.set(L, table);
  }
  return table;
}

/** Handling cost of one slot (Infinity for anything that is not a rack slot). */
export function slotCost(L: SiteLayout, slotId: string): number {
  return slotCosts(L).cost[slotId] ?? Infinity;
}

/** Shortest lane-graph distance from `start` to every node (Dijkstra; the graph has ~150 nodes). */
function distancesFrom(L: SiteLayout, start: string): Record<string, number> {
  const dist: Record<string, number> = { [start]: 0 };
  const done = new Set<string>();
  const open = [start];
  while (open.length) {
    let bi = 0;
    for (let i = 1; i < open.length; i++) if (dist[open[i]!]! < dist[open[bi]!]!) bi = i;
    const cur = open.splice(bi, 1)[0]!;
    if (done.has(cur)) continue;
    done.add(cur);
    for (const e of L.adj[cur] ?? []) {
      const nd = dist[cur]! + e.cost;
      if (nd < (dist[e.to] ?? Infinity)) {
        dist[e.to] = nd;
        open.push(e.to);
      }
    }
  }
  return dist;
}

function build(L: SiteLayout): SlotCostTable {
  const fromDocks = L.docks.map((d) => distancesFrom(L, d.doorNode));
  const cost: Record<string, number> = {};
  const order: Record<SlotZone, string[]> = { general: [], cold: [], hazard: [] };
  for (const id of L.rackSlotIds) {
    const def = L.slots[id]!;
    let travel = Infinity;
    for (const dist of fromDocks) {
      const d = dist[def.node];
      if (d !== undefined && d < travel) travel = d;
    }
    if (!Number.isFinite(travel)) travel = 1000;
    cost[id] = Math.round((travel + Math.max(0, def.advance) + def.level * LIFT_PENALTY) * 10) / 10;
    order[def.zone].push(id);
  }
  const pos: Record<string, number> = {};
  for (const zone of Object.keys(order) as SlotZone[]) {
    // stable sort: equal costs keep the layout order (rack by rack, bay by bay)
    order[zone].sort((a, b) => cost[a]! - cost[b]!);
    order[zone].forEach((id, i) => (pos[id] = i));
  }
  return { cost, order, pos };
}
