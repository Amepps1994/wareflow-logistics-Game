/**
 * Fictional clients that store their goods in WareFlow warehouses: what they
 * stock, where their orders go and how they like to work. Contract offers and
 * the sites' opening contracts are drawn from this list.
 */
export interface ClientDef {
  name: string;
  /** Line of business shown on contract cards. */
  category: string;
  /** Products it stores with us (the first is its main line). */
  skus: string[];
  /** Places its orders go (DESTINATIONS). */
  destinations: string[];
  /** Network level from which it offers contracts. */
  minLevel: number;
  /** Leaning of its contracts: more express orders, bigger trucks, tighter windows. */
  style: 'steady' | 'express' | 'bulk';
}

export const CLIENTS: ClientDef[] = [
  { name: 'Northgate Retail', category: 'Retail', skus: ['WTR-24', 'BX-M', 'PLC-40'], destinations: ['Northgate', 'Sunvale', 'Oakridge'], minLevel: 1, style: 'steady' },
  { name: 'Metro Builders', category: 'Construction', skus: ['GLV-N', 'HLM-Y', 'TPE-48'], destinations: ['Metro City', 'Lakeview'], minLevel: 1, style: 'steady' },
  { name: 'Kingsport Packaging', category: 'Packaging', skus: ['BX-M', 'TPE-48', 'PLC-40'], destinations: ['Metro City', 'Northgate', 'Oakridge'], minLevel: 1, style: 'bulk' },
  { name: 'Sunvale Grocers', category: 'Grocery', skus: ['WTR-24', 'PLC-40'], destinations: ['Sunvale', 'Oakridge'], minLevel: 1, style: 'express' },
  { name: 'Clearwater Clinic', category: 'Healthcare', skus: ['GLV-N', 'BX-M'], destinations: ['Clearwater', 'Lakeview'], minLevel: 1, style: 'express' },
  { name: 'Oakridge Market', category: 'Retail', skus: ['WTR-24', 'TPE-48', 'BX-M'], destinations: ['Oakridge', 'Sunvale'], minLevel: 1, style: 'steady' },
  { name: 'Summit Electronics', category: 'Electronics', skus: ['ELC-T', 'BX-M'], destinations: ['Summit Park', 'Metro City'], minLevel: 2, style: 'express' },
  { name: 'Lakeview Hardware', category: 'Hardware', skus: ['MCH-P', 'TPE-48', 'GLV-N'], destinations: ['Lakeview', 'Metro City'], minLevel: 2, style: 'bulk' },
  { name: 'Brightline Components', category: 'Electronics', skus: ['ELC-T', 'PLC-40', 'MCH-P'], destinations: ['Summit Park', 'Northgate'], minLevel: 2, style: 'steady' },
  { name: 'Ironworks Supply', category: 'Industrial', skus: ['MCH-P', 'HLM-Y'], destinations: ['Metro City', 'Lakeview'], minLevel: 2, style: 'bulk' },
  { name: 'Polar Farms', category: 'Frozen food', skus: ['PEA-F', 'WTR-24'], destinations: ['Eastport', 'Sunvale', 'Oakridge'], minLevel: 3, style: 'express' },
  { name: 'Harbor & Co.', category: 'Food service', skus: ['PEA-F', 'BX-M', 'PLC-40'], destinations: ['Eastport', 'Clearwater'], minLevel: 3, style: 'steady' },
  { name: 'Chemco Solutions', category: 'Chemicals', skus: ['SLV-H', 'PLC-40'], destinations: ['Metro City', 'Northgate'], minLevel: 4, style: 'bulk' },
  { name: 'Riverside Pharma', category: 'Healthcare', skus: ['GLV-N', 'SLV-H', 'BX-M'], destinations: ['Riverside Hub', 'Clearwater'], minLevel: 4, style: 'express' },
  // the post and the parcel carriers: their deliveries are sacks of mail and parcels in roll cages, not pallets of goods
  { name: 'Larkspur Post', category: 'Mail & parcels', skus: ['MAIL-B', 'PCL-M'], destinations: ['Northgate', 'Sunvale', 'Metro City', 'Clearwater'], minLevel: 1, style: 'express' },
  { name: 'Parcelway Couriers', category: 'Parcels', skus: ['PCL-M', 'BX-M', 'TPE-48'], destinations: ['Oakridge', 'Lakeview', 'Metro City'], minLevel: 1, style: 'steady' },
];

export function clientDef(name: string): ClientDef | undefined {
  return CLIENTS.find((c) => c.name === name);
}
