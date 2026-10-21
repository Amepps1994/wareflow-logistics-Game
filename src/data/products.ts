import type { Freight, Product } from '../types/game';

/**
 * Product catalogue. Quantities are tracked in units; pallets carry
 * `unitsPerPallet` units when full. `unlockLevel` gates which contracts appear.
 * Most products are goods on pallets; mail (sacks) and parcels come in roll
 * cages, a cage to a pallet position, and ride the conveyors in their sacks
 * and boxes (layout/conveyors.ts).
 */
export const PRODUCTS: Product[] = [
  {
    sku: 'BX-M',
    name: 'Cardboard Box M',
    category: 'Packaging',
    freight: 'goods',
    unitsPerPallet: 60,
    unitWeight: 0.4,
    unitValue: 1.4,
    storage: 'general',
    reorderThreshold: 150,
    style: 'cartons',
    unlockLevel: 1,
  },
  {
    sku: 'WTR-24',
    name: 'Spring Water 24-pack',
    category: 'Beverages',
    freight: 'goods',
    unitsPerPallet: 52,
    unitWeight: 9.4,
    unitValue: 6.5,
    storage: 'general',
    reorderThreshold: 140,
    style: 'wrapped',
    unlockLevel: 1,
  },
  {
    sku: 'GLV-N',
    name: 'Nitrile Gloves',
    category: 'PPE',
    freight: 'goods',
    unitsPerPallet: 80,
    unitWeight: 0.6,
    unitValue: 9,
    storage: 'general',
    reorderThreshold: 160,
    style: 'crates',
    unlockLevel: 1,
  },
  {
    sku: 'PLC-40',
    name: 'Plastic Container',
    category: 'Packaging',
    freight: 'goods',
    unitsPerPallet: 40,
    unitWeight: 1.1,
    unitValue: 4.5,
    storage: 'general',
    reorderThreshold: 90,
    style: 'crates',
    unlockLevel: 1,
  },
  {
    sku: 'TPE-48',
    name: 'Packing Tape',
    category: 'Packaging',
    freight: 'goods',
    unitsPerPallet: 144,
    unitWeight: 0.3,
    unitValue: 1.8,
    storage: 'general',
    reorderThreshold: 200,
    style: 'cartons',
    unlockLevel: 1,
  },
  {
    sku: 'HLM-Y',
    name: 'Safety Helmet',
    category: 'PPE',
    freight: 'goods',
    unitsPerPallet: 48,
    unitWeight: 0.45,
    unitValue: 14,
    storage: 'fragile',
    reorderThreshold: 96,
    style: 'helmets',
    unlockLevel: 1,
  },
  {
    sku: 'ELC-T',
    name: 'Electronics',
    category: 'Electronics',
    freight: 'goods',
    unitsPerPallet: 24,
    unitWeight: 3.2,
    unitValue: 180,
    storage: 'fragile',
    reorderThreshold: 40,
    style: 'fragile',
    unlockLevel: 2,
  },
  {
    sku: 'MCH-P',
    name: 'Machine Parts',
    category: 'Industrial',
    freight: 'goods',
    unitsPerPallet: 12,
    unitWeight: 22,
    unitValue: 240,
    storage: 'oversize',
    reorderThreshold: 20,
    style: 'machinery',
    unlockLevel: 2,
  },
  {
    sku: 'PEA-F',
    name: 'Frozen Peas',
    category: 'Frozen food',
    freight: 'goods',
    unitsPerPallet: 60,
    unitWeight: 1,
    unitValue: 2.6,
    storage: 'cold',
    reorderThreshold: 120,
    style: 'frozen',
    unlockLevel: 3,
  },
  {
    sku: 'SLV-H',
    name: 'Cleaning Solvent',
    category: 'Chemicals',
    freight: 'goods',
    unitsPerPallet: 36,
    unitWeight: 5.5,
    unitValue: 15,
    storage: 'hazard',
    reorderThreshold: 54,
    style: 'drums',
    unlockLevel: 4,
  },
  {
    sku: 'MAIL-B',
    name: 'Mail sacks',
    category: 'Mail',
    freight: 'mail',
    unitsPerPallet: 24,
    unitWeight: 7,
    unitValue: 35,
    storage: 'general',
    reorderThreshold: 48,
    style: 'mailbags',
    unlockLevel: 1,
  },
  {
    sku: 'PCL-M',
    name: 'Parcels',
    category: 'Parcels',
    freight: 'parcels',
    unitsPerPallet: 40,
    unitWeight: 3,
    unitValue: 45,
    storage: 'general',
    reorderThreshold: 80,
    style: 'parcels',
    unlockLevel: 1,
  },
];

export const PRODUCT_BY_SKU: Record<string, Product> = Object.fromEntries(PRODUCTS.map((p) => [p.sku, p]));

export function product(sku: string): Product {
  const p = PRODUCT_BY_SKU[sku];
  if (!p) throw new Error(`Unknown SKU ${sku}`);
  return p;
}

/** Colour of the boxes/crates on a pallet for each SKU (world rendering + UI icons). */
export const SKU_COLORS: Record<string, string> = {
  'MAIL-B': '#e9ecf3',
  'PCL-M': '#d8ad73',
  'BX-M': '#d3a467',
  'WTR-24': '#9fc6ef',
  'GLV-N': '#2f5fe4',
  'PLC-40': '#3b6cf0',
  'TPE-48': '#c99a5c',
  'HLM-Y': '#f2b51d',
  'ELC-T': '#bfa07a',
  'MCH-P': '#8e98ab',
  'PEA-F': '#e9f1fb',
  'SLV-H': '#f0c419',
};

export const STORAGE_LABEL: Record<Product['storage'], string> = {
  general: 'General',
  fragile: 'Fragile',
  cold: 'Cold',
  hazard: 'Hazard',
  oversize: 'Oversize',
};

/** What each kind of freight is called, one and many, and what it travels in (a pallet position holds one). */
export const FREIGHT: Record<Freight, { label: string; one: string; many: string; unit: string; units: string }> = {
  mail: { label: 'Mail', one: 'cage of mail', many: 'cages of mail', unit: 'sack', units: 'sacks' },
  parcels: { label: 'Parcels', one: 'cage of parcels', many: 'cages of parcels', unit: 'parcel', units: 'parcels' },
  goods: { label: 'Goods', one: 'pallet of goods', many: 'pallets of goods', unit: 'unit', units: 'units' },
};

/** The freight a product travels as. */
export function freightOf(sku: string): Freight {
  return PRODUCT_BY_SKU[sku]?.freight ?? 'goods';
}

/**
 * What a load is made of, in words: "3 cages of parcels and 2 of mail", "4 pallets of goods", "2 cages of parcels and
 * 3 pallets of goods". `lines` are a shipment's lines (or any SKU and pallet count).
 */
export function freightWords(lines: { sku: string; pallets: number }[]): string {
  const by: Record<Freight, number> = { parcels: 0, mail: 0, goods: 0 };
  for (const l of lines) by[freightOf(l.sku)] += l.pallets;
  const parts: string[] = [];
  const cages = (['parcels', 'mail'] as const).filter((f) => by[f] > 0);
  cages.forEach((f, i) => {
    const n = by[f];
    // "3 cages of parcels and 2 of mail": the second kind of cage drops the word
    parts.push(i === 0 ? `${n} ${n === 1 ? FREIGHT[f].one : FREIGHT[f].many}` : `${n} of ${f}`);
  });
  if (by.goods > 0) parts.push(`${by.goods} ${by.goods === 1 ? 'pallet' : 'pallets'} of goods`);
  return parts.length > 1 ? `${parts.slice(0, -1).join(', ')} and ${parts[parts.length - 1]}` : (parts[0] ?? 'nothing');
}
