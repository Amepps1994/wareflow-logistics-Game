import type { TruckKind } from '../../types/game';

export interface LevelDef {
  level: number;
  /** Network milestone name shown in the UI. */
  name: string;
  /** Total XP needed to reach this level. */
  xp: number;
  /** Game-minute ranges between new contracts. */
  inboundEvery: [number, number];
  outboundEvery: [number, number];
  pallets: [number, number];
  truckKinds: TruckKind[];
  /** Multiplier on outbound deadline allowances (lower = tighter). */
  deadlineSlack: number;
  /** Contract value multiplier. */
  valueMult: number;
  unlockText: string;
}

export const LEVELS: LevelDef[] = [
  {
    level: 1,
    name: 'Southfield Depot',
    xp: 0,
    inboundEvery: [52, 66],
    outboundEvery: [48, 62],
    pallets: [3, 7],
    truckKinds: ['van', 'box', 'box'],
    deadlineSlack: 1.15,
    valueMult: 1,
    unlockText: 'One warehouse, three docks and two forklifts.',
  },
  {
    level: 2,
    name: 'Riverside Hub',
    xp: 900,
    inboundEvery: [40, 52],
    outboundEvery: [36, 48],
    pallets: [4, 9],
    truckKinds: ['van', 'box', 'box', 'semi'],
    deadlineSlack: 1.0,
    valueMult: 1.12,
    unlockText: 'Riverside Hub joins the network: busier contracts, electronics and machine parts, first tractor-trailers.',
  },
  {
    level: 3,
    name: 'Eastport Cold Chain',
    xp: 2800,
    inboundEvery: [30, 40],
    outboundEvery: [27, 36],
    pallets: [5, 11],
    truckKinds: ['box', 'box', 'semi'],
    deadlineSlack: 0.88,
    valueMult: 1.25,
    unlockText: 'Eastport Cold Chain opens frozen-food contracts (build a cold room to store them).',
  },
  {
    level: 4,
    name: 'Regional Distribution Center',
    xp: 6500,
    inboundEvery: [22, 30],
    outboundEvery: [20, 28],
    pallets: [6, 14],
    truckKinds: ['box', 'semi', 'semi'],
    deadlineSlack: 0.78,
    valueMult: 1.4,
    unlockText: 'Regional status: the heaviest traffic, hazardous goods and the tightest deadlines.',
  },
];

export function levelDef(level: number): LevelDef {
  return LEVELS[Math.max(0, Math.min(LEVELS.length - 1, level - 1))]!;
}

/** Network sites shown in the site selector. Southfield is the playable site. */
export const NETWORK_SITES = [
  { id: 'southfield', code: 'WH-01', name: 'Southfield Distribution Center', unlockLevel: 1, playable: true, address: '2200 Southfield Ave' },
  { id: 'riverside', code: 'WH-02', name: 'Riverside Hub', unlockLevel: 2, playable: false, address: '12 Riverside Dr' },
  { id: 'eastport', code: 'WH-03', name: 'Eastport Cold Chain', unlockLevel: 3, playable: false, address: '7 Harbor Way' },
  { id: 'regional', code: 'WH-04', name: 'Regional Distribution Center', unlockLevel: 4, playable: false, address: '480 Interstate Blvd' },
];
