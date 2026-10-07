import type { Product } from '../types/game';

/**
 * Product catalogue. Quantities are tracked in units; pallets carry
 * `unitsPerPallet` units when full. `unlockLevel` gates which contracts appear.
 */
export const PRODUCTS: Product[] = [
  {
    sku: 'BX-M',
    name: 'Cardboard Box M',
    category: 'Packaging',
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
    unitsPerPallet: 24,
    unitWeight: 3.2,
    unitValue: 180,
    storage: 'fragile',
    reorderThreshold: 40,
    style: 'cartons',
    unlockLevel: 2,
  },
  {
    sku: 'MCH-P',
    name: 'Machine Parts',
    category: 'Industrial',
    unitsPerPallet: 12,
    unitWeight: 22,
    unitValue: 240,
    storage: 'oversize',
    reorderThreshold: 20,
    style: 'drums',
    unlockLevel: 2,
  },
  {
    sku: 'PEA-F',
    name: 'Frozen Peas',
    category: 'Frozen food',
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
    unitsPerPallet: 36,
    unitWeight: 5.5,
    unitValue: 15,
    storage: 'hazard',
    reorderThreshold: 54,
    style: 'drums',
    unlockLevel: 4,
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
