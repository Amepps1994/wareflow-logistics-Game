import type { UpgradeId } from '../../types/game';
import { OFFICE_LEVELS } from './office';
import { CAR_PARK_LEVELS, carParkCapacity } from '../layout/carPark';
import { BREAKROOM_LEVELS, BREAK_SEATS } from './welfare';
import { SAFETY } from './safety';
import type { WarehouseSize } from './warehouse';

export interface UpgradeDef {
  id: UpgradeId;
  name: string;
  category: 'warehouse' | 'fleet' | 'staff' | 'site';
  /** What it does, in plain words. */
  description: string;
  /** Short effect summary, the same at every site; `upgradeEffectText` (config/sites) names the dock, rack face or charger a site actually gets. */
  effect: (nextLevel: number) => string;
  maxLevel: number;
  baseCost: number;
  costStep: number;
  requiresLevel: number;
  /**
   * The building size each level needs (the first entry is level 1's): a site smaller than that has no room for
   * it yet, and grows into it (config/sites upgradeLimit). A site from before warehouse sizes has every level.
   */
  requiresSize?: WarehouseSize[];
  /** What each level costs, when it is not baseCost + costStep × level. */
  levelCosts?: number[];
  /** What each level is called on the card, when the levels are stages rather than repeats. */
  levelNames?: string[];
}

export const UPGRADES: UpgradeDef[] = [
  {
    id: 'extraDock',
    name: 'Additional loading dock',
    category: 'warehouse',
    description: 'Cuts a new dock door into the warehouse wall with its own apron and staging lane.',
    effect: () => 'Builds another loading dock',
    maxLevel: 2,
    baseCost: 12000,
    costStep: 3000,
    requiresLevel: 1,
  },
  {
    id: 'inboundDock',
    name: 'Additional inbound door',
    category: 'warehouse',
    description: 'Cuts another conveyor door into the hub\u2019s north wall, with its boom and a feeder onto the overhead line to the sort hall: one more delivery unloads at a time. Parcel hubs only.',
    effect: () => 'Builds another inbound door with its conveyor',
    maxLevel: 3,
    baseCost: 14000,
    costStep: 3000,
    requiresLevel: 1,
  },
  {
    id: 'expandedStorage',
    name: 'Expanded storage',
    category: 'warehouse',
    description: 'Installs another rack face inside the warehouse.',
    effect: () => '+1 rack face',
    maxLevel: 3,
    baseCost: 9000,
    costStep: 2500,
    requiresLevel: 1,
  },
  {
    id: 'sortingArea',
    name: 'Sorting area',
    category: 'warehouse',
    description:
      'Sort lanes and scan benches in the east hall, as a parcel hub has, and a conveyor from the dock nearest them: deliveries ride the conveyor from the door to the sort lanes (no forklift at that door), sorters scan, check and label every cage and pallet, and forklifts put them away by demand between jobs. The other docks go over to outbound. More conveyors can be fitted from a dock’s panel.',
    effect: () => '8 sort lanes and a conveyor; add sorters in the Staff tab',
    maxLevel: 1,
    baseCost: 14000,
    costStep: 0,
    requiresLevel: 1,
  },
  {
    id: 'automatedSorting',
    name: 'Automated sorting',
    category: 'warehouse',
    description: 'Conveyor sortation and scan tunnels speed up every pick, drop and load; in a sorting area the sorters work twice as fast.',
    effect: () => '+15% pallet processing speed',
    maxLevel: 1,
    baseCost: 15000,
    costStep: 0,
    requiresLevel: 1,
  },
  {
    id: 'improvedYard',
    name: 'Improved yard',
    category: 'warehouse',
    description: 'Resurfaced lanes, wider turns and an automatic gate barrier.',
    effect: () => '+20% vehicle movement speed, faster check-in',
    maxLevel: 1,
    baseCost: 8000,
    costStep: 0,
    requiresLevel: 1,
  },
  {
    id: 'fastCharger',
    name: 'Forklift charger',
    category: 'warehouse',
    description: 'High-output chargers. At a site with two charging bays, the first level also adds a third.',
    effect: (n) => (n === 1 ? 'Charging +60%' : 'Charging +60% more'),
    maxLevel: 2,
    baseCost: 6000,
    costStep: 4000,
    requiresLevel: 1,
  },
  {
    id: 'opsSoftware',
    name: 'Operations software',
    category: 'warehouse',
    description: 'The yard autopilot sends trucks to the dock where their pallets are staged, serves rush loads first, and dispatches forklifts by battery and deadline.',
    effect: () => 'Better automatic assignment',
    maxLevel: 1,
    baseCost: 10000,
    costStep: 0,
    requiresLevel: 1,
  },
  {
    id: 'coldRoom',
    name: 'Cold room',
    category: 'warehouse',
    description: 'An insulated chamber with 16 refrigerated pallet positions for frozen goods.',
    effect: () => 'Stores cold-chain products',
    maxLevel: 1,
    baseCost: 14000,
    costStep: 0,
    requiresLevel: 3,
  },
  {
    id: 'buyForklift',
    name: 'Buy another forklift',
    category: 'fleet',
    description: 'An electric counterbalance forklift with a trained operator.',
    effect: () => '+1 forklift (+$42/h running cost)',
    maxLevel: 6,
    baseCost: 7500,
    costStep: 750,
    requiresLevel: 1,
  },
  {
    id: 'forkliftSpeed',
    name: 'Forklift speed kit',
    category: 'fleet',
    description: 'Drive controller tune and better tyres for every forklift.',
    effect: () => '+12% forklift speed',
    maxLevel: 2,
    baseCost: 4000,
    costStep: 2000,
    requiresLevel: 1,
  },
  {
    id: 'forkliftBattery',
    name: 'Forklift battery upgrade',
    category: 'fleet',
    description: 'Lithium-ion packs for the whole fleet.',
    effect: () => 'Batteries drain 35% slower',
    maxLevel: 1,
    baseCost: 5000,
    costStep: 0,
    requiresLevel: 1,
  },
  {
    id: 'yardTractor',
    name: 'Yard tractor',
    category: 'fleet',
    description: 'YT-1, a terminal tractor. It waits beside the door a truck is heading for and guides it in.',
    effect: () => 'Trucks reverse onto the dock 60% faster while YT-1 is beside the door',
    maxLevel: 1,
    baseCost: 11000,
    costStep: 0,
    requiresLevel: 2,
  },
  {
    id: 'trainingCentre',
    name: 'Training centre',
    category: 'staff',
    description: 'A classroom and a practice lane on site. Staff learn faster on the job and training costs less; at the second level new hires arrive already skilled.',
    effect: (n) => (n === 1 ? 'Experience 50% faster, training 25% cheaper' : 'New hires start Skilled'),
    maxLevel: 2,
    baseCost: 6000,
    costStep: 4000,
    requiresLevel: 2,
  },
  {
    id: 'siteOffice',
    name: 'Site office',
    category: 'site',
    description:
      'Rent and fit out the office block by the car park, a floor at a time, with desks for an operations manager, logistics coordinators, accountants, IT technicians and account managers, who work there in view. Each does something for the whole business, and more once trained (Staff tab → Office).',
    effect: (n) => `${OFFICE_LEVELS[n - 1]!.name}: ${OFFICE_LEVELS[n - 1]!.desks} desks, ${OFFICE_LEVELS[n - 1]!.blurb}`,
    maxLevel: OFFICE_LEVELS.length,
    baseCost: OFFICE_LEVELS[0]!.cost,
    costStep: 0,
    requiresLevel: 1,
    requiresSize: OFFICE_LEVELS.map((l) => l.requiresSize),
    levelCosts: OFFICE_LEVELS.map((l) => l.cost),
    levelNames: OFFICE_LEVELS.map((l) => l.name),
  },
  {
    id: 'carPark',
    name: 'Staff car park',
    category: 'site',
    description:
      `Everyone drives in, and at a shift change two crews' cars are here at once. The ${carParkCapacity(0)} bays by the office and the gatehouse fill up; whoever finds them full parks on the public road and walks in through the gate, later to their post and in nobody's good books.`,
    effect: (n) => `${CAR_PARK_LEVELS[n - 1]!.name}: ${carParkCapacity(n)} bays, ${CAR_PARK_LEVELS[n - 1]!.blurb}`,
    maxLevel: CAR_PARK_LEVELS.length,
    baseCost: CAR_PARK_LEVELS[0]!.cost,
    costStep: 0,
    requiresLevel: 1,
    requiresSize: CAR_PARK_LEVELS.map((l) => l.requiresSize),
    levelCosts: CAR_PARK_LEVELS.map((l) => l.cost),
    levelNames: CAR_PARK_LEVELS.map((l) => l.name),
  },
  {
    id: 'breakroom',
    name: 'Staff breakroom',
    category: 'site',
    description: `The crews wait and take their breaks in a corner by the staff door, ${BREAK_SEATS[0]} seats round one table. A proper breakroom, then a welfare suite, gives them somewhere to sit and eat: staff welfare goes up, and with it the pace of everyone's work.`,
    effect: (n) => `${BREAKROOM_LEVELS[n - 1]!.name}: ${BREAKROOM_LEVELS[n - 1]!.seats} seats, ${BREAKROOM_LEVELS[n - 1]!.blurb}`,
    maxLevel: BREAKROOM_LEVELS.length,
    baseCost: BREAKROOM_LEVELS[0]!.cost,
    costStep: 0,
    requiresLevel: 1,
    requiresSize: BREAKROOM_LEVELS.map((l) => l.requiresSize),
    levelCosts: BREAKROOM_LEVELS.map((l) => l.cost),
    levelNames: BREAKROOM_LEVELS.map((l) => l.name),
  },
  {
    id: 'pedestrianBarriers',
    name: 'Pedestrian barriers',
    category: 'site',
    description:
      'Guard rails and marked walkways keep people on foot apart from the forklifts, in the warehouse and across the yard. Most of the close passes that count as near misses today happen behind a rail instead, so the site is safer and fewer of them can end in someone being hurt.',
    effect: () => `Near misses ${Math.round((1 - SAFETY.barriersNearMiss) * 100)}% rarer; safety score +${SAFETY.barriers}`,
    maxLevel: 1,
    baseCost: 4500,
    costStep: 0,
    requiresLevel: 1,
  },
  {
    id: 'safetyTraining',
    name: 'Safety training',
    category: 'site',
    description:
      'Forklift and pedestrian safety training for every crew, with every new hire briefed: drivers slow and look at the crossings, walkers wait for them. A near miss is less than half as likely to end in an accident, with its claim, its lost reputation and someone off work for a day.',
    effect: () => `Accidents ${Math.round((1 - SAFETY.trainingAccident) * 100)}% rarer after a near miss; safety score +${SAFETY.training}`,
    maxLevel: 1,
    baseCost: 3000,
    costStep: 0,
    requiresLevel: 1,
  },
];

export const UPGRADE_BY_ID: Record<UpgradeId, UpgradeDef> = Object.fromEntries(UPGRADES.map((u) => [u.id, u])) as Record<UpgradeId, UpgradeDef>;

export function upgradeCost(def: UpgradeDef, currentLevel: number): number {
  return def.levelCosts?.[currentLevel] ?? def.baseCost + def.costStep * currentLevel;
}
