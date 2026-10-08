/**
 * View model for the Storage (slotting) section of the Overview tab: the
 * strategy, each product's demand class, a map of every rack slot coloured by
 * the class of what is in it, and the travel figures. Pure: state in, data out.
 */
import type { DemandClass, GameState, SlottingStrategy } from '../../types/game';
import { getLayout } from '../layout/siteLayout';
import { slotCosts } from '../layout/slotCost';
import { product } from '../../data/products';
import { classZones, demandClasses, demandPerHour, travelPerMove } from '../systems/slottingSystem';

export interface StorageCell {
  id: string;
  /** Class of the pallet in the slot, or null when empty. */
  cls: DemandClass | null;
  /** The class zone the slot belongs to (demand strategy). */
  zone: DemandClass;
  palletId: string | null;
  sku: string | null;
  label: string;
  /** A forklift is bringing a pallet here. */
  incoming: boolean;
  /** The re-slot move in progress starts or ends here. */
  reslot: 'from' | 'to' | null;
}

export interface StorageRow {
  key: string;
  label: string;
  title: string;
  /** Columns from the front (nearest the cross aisle) to the back; each column is [level 1, level 2…]. */
  cols: StorageCell[][];
}

export interface StorageView {
  strategy: SlottingStrategy;
  products: { sku: string; name: string; cls: DemandClass; perHour: number }[];
  rows: StorageRow[];
  counts: Record<DemandClass | 'empty', number>;
  travelToday: number | null;
  travelYesterday: number | null;
  movesToday: number;
  reslotsToday: number;
  reslotMetres: number;
  move: { palletId: string; sku: string; from: string; to: string; kind: 'forward' | 'back' } | null;
}

export function storageView(s: GameState): StorageView {
  const L = getLayout(s);
  const classes = demandClasses(s);
  const zones = classZones(s, L, classes);
  const table = slotCosts(L);
  const move = s.slotting.move;
  const counts: StorageView['counts'] = { A: 0, B: 0, C: 0, empty: 0 };

  const cell = (id: string): StorageCell => {
    const st = s.slots[id];
    const def = L.slots[id]!;
    const p = st?.palletId ? s.pallets[st.palletId] : undefined;
    const cls = p ? (classes[p.sku] ?? 'C') : null;
    counts[cls ?? 'empty']++;
    return {
      id,
      cls,
      zone: zones[id] ?? 'C',
      palletId: p?.id ?? null,
      sku: p?.sku ?? null,
      label: `${def.label}: ${p ? `${product(p.sku).name}, class ${cls}` : st?.reservedBy ? 'a pallet is on its way' : 'empty'}`,
      incoming: !p && !!st?.reservedBy,
      reslot: move?.from === id ? 'from' : move?.to === id ? 'to' : null,
    };
  };

  // group rack slots: one row per rack face, then the cold room and hazard cage
  const groups = new Map<number, string[]>();
  for (const id of L.rackSlotIds) {
    const g = L.slots[id]!.group;
    if (!groups.has(g)) groups.set(g, []);
    groups.get(g)!.push(id);
  }
  const rows: StorageRow[] = [];
  for (const [g, ids] of [...groups.entries()].sort((a, b) => a[0] - b[0])) {
    const first = L.slots[ids[0]!]!;
    const byBay = new Map<number, string[]>();
    for (const id of ids) {
      const b = L.slots[id]!.bay;
      if (!byBay.has(b)) byBay.set(b, []);
      byBay.get(b)!.push(id);
    }
    // front first: the bay whose slots are cheapest to reach
    const bays = [...byBay.entries()].sort((a, b) => Math.min(...a[1].map((i) => table.cost[i]!)) - Math.min(...b[1].map((i) => table.cost[i]!)));
    const cols = bays.map(([, slotIds]) => slotIds.sort((a, b) => L.slots[a]!.level - L.slots[b]!.level).map(cell));
    const zone = first.zone;
    rows.push({
      key: `g${g}`,
      label: zone === 'cold' ? 'Cold' : zone === 'hazard' ? 'Haz' : `R${g + 1}`,
      title: zone === 'cold' ? 'Cold room' : zone === 'hazard' ? 'Hazard cage' : `Rack ${g + 1}`,
      cols,
    });
  }

  const products = Object.entries(classes)
    .filter(([sku]) => s.activeSkus.includes(sku) || (s.slotting.demand[sku] ?? 0) > 0.05)
    .map(([sku, cls]) => ({ sku, name: product(sku).name, cls, perHour: demandPerHour(s.slotting.demand[sku] ?? 0) }))
    .sort((a, b) => b.perHour - a.perHour || a.name.localeCompare(b.name));

  const tpm = travelPerMove(s);
  const mp = move ? s.pallets[move.palletId] : undefined;
  return {
    strategy: s.slotting.strategy,
    products,
    rows,
    counts,
    travelToday: tpm.today,
    travelYesterday: tpm.yesterday,
    movesToday: s.metrics.travelMovesToday,
    reslotsToday: s.slotting.movesToday,
    reslotMetres: Math.round(s.slotting.reslotTravelToday),
    move: move && mp ? { palletId: move.palletId, sku: mp.sku, from: L.slots[move.from]?.label ?? move.from, to: L.slots[move.to]?.label ?? move.to, kind: move.kind } : null,
  };
}
