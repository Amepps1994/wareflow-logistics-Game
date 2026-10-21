/** Fictional carriers, people and places used to dress up generated work. */

export interface Carrier {
  id: string;
  name: string;
  /** Accent colour used on the trailer band and UI chips. */
  accent: string;
  /** Cab colour: either white or the accent. */
  cab: 'white' | 'accent';
}

export const CARRIERS: Carrier[] = [
  { id: 'atlas', name: 'Atlas Freight', accent: '#2554e8', cab: 'accent' },
  { id: 'northline', name: 'Northline Haulage', accent: '#11a58c', cab: 'white' },
  { id: 'meridian', name: 'Meridian Transport', accent: '#f08a24', cab: 'white' },
  { id: 'kestrel', name: 'Kestrel Express', accent: '#6d5ce0', cab: 'white' },
  { id: 'pinecrest', name: 'Pinecrest Carriers', accent: '#37a24b', cab: 'accent' },
  { id: 'redwing', name: 'Redwing Logistics', accent: '#e14b3f', cab: 'white' },
  // the company's own trucks: white cabs, its blue on the box (Graphics 2.0, after the reference: blue cabs read as toys)
  { id: 'wareflow', name: 'WareFlow Fleet', accent: '#2554e8', cab: 'white' },
];

export const CARRIER_BY_ID: Record<string, Carrier> = Object.fromEntries(CARRIERS.map((c) => [c.id, c]));

export function carrier(id: string): Carrier {
  return CARRIER_BY_ID[id] ?? CARRIERS[0]!;
}

export const DRIVERS = [
  'Maya Okafor',
  'Luis Ortega',
  'Priya Nair',
  'Tom Becker',
  'Aiden Walsh',
  'Nadia Petrova',
  'Kenji Mori',
  'Grace Lin',
  'Omar Haddad',
  'Ruth Adeyemi',
  'Ivan Kowalski',
  'Chloe Martin',
  'Diego Santos',
  'Hana Kim',
  'Marcus Hill',
  'Elena Rossi',
  'Femi Bello',
  'Jonas Berg',
  'Ava Thompson',
  'Rafael Cruz',
];

export const OPERATORS = ['Dana Brooks', 'Leo Park', 'Mia Novak', 'Arjun Rao', 'Kai Turner', 'Sofia Lund', 'Ben Carter', 'Lina Haddad'];

export const FORKLIFT_MODELS = ['Vector E18 electric', 'Vector E20 electric', 'Torque LX25 electric'];

/** Outbound customers and where they are, with off-site transit time in game minutes. */
export const DESTINATIONS: { customer: string; place: string; transit: number }[] = [
  { customer: 'Riverside Hub', place: 'Riverside Hub', transit: 40 },
  { customer: 'Oakridge Market', place: 'Oakridge', transit: 55 },
  { customer: 'Harbor & Co.', place: 'Eastport', transit: 70 },
  { customer: 'Sunvale Grocers', place: 'Sunvale', transit: 45 },
  { customer: 'Northgate Retail', place: 'Northgate', transit: 60 },
  { customer: 'Metro Builders', place: 'Metro City', transit: 50 },
  { customer: 'Clearwater Clinic', place: 'Clearwater', transit: 35 },
  { customer: 'Lakeview Hardware', place: 'Lakeview', transit: 65 },
  { customer: 'Summit Electronics', place: 'Summit Park', transit: 75 },
];

/** Inbound suppliers by product category. */
export const SUPPLIERS: Record<string, string[]> = {
  Packaging: ['Kingsport Packaging', 'Polyform Plastics'],
  Beverages: ['Clearspring Waters'],
  PPE: ['SafeHands Supply'],
  Electronics: ['Brightline Components'],
  Industrial: ['Ironworks Supply'],
  'Frozen food': ['Polar Farms'],
  Chemicals: ['Chemco Solutions'],
  // mail and parcels come in from the post's own sorting offices and the couriers' depots
  Mail: ['Larkspur Post'],
  Parcels: ['Parcelway Couriers', 'Larkspur Post'],
};
