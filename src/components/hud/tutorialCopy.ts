/**
 * The guided first shift's card text, step by step (shown by LeftStack's TutorialCard; kept apart from the component
 * so the tests can read it).
 */
import { TUTORIAL_REWARD, TUTORIAL_STEP, TUTORIAL_TRUCK, TUTORIAL_OUTBOUND_TRUCK } from '../../game/config/tutorial';

export type CoachTab = 'stock' | 'staff' | 'upgrades' | 'contracts';

export interface StepCopy {
  /** What this part of the game is, for the eyebrow ("Unloading", "Stock"…). */
  topic: string;
  title: string;
  body: string;
  /** A tab to open: until it is open the card asks for it (`body`), then explains what is on it (`points`). */
  tab?: CoachTab;
  /** How it works, a line each (shown with the body, or once the step's tab is open). */
  points?: string[];
}

export const TAB_NAME: Record<CoachTab, string> = { stock: 'Stock', staff: 'Staff', upgrades: 'Upgrades', contracts: 'Contracts' };

/**
 * The mission's steps, in TUTORIAL_STEP order. `roofKey` is the key the roof is on (C unless the player moved it): the
 * roof lifts by itself for the unload step and closes again after it, so that step says how to look inside again (and
 * with `opsKey`, the Operations view's key, how to see the whole floor at work).
 */
export function stepCopy(step: number, v: { outDock: string; inDock?: string; outTo: string; vans: boolean; conveyor: boolean; roofKey: string; opsKey?: string }): StepCopy {
  const roof = `The roof lifts while you watch. Press ${v.roofKey}, or the roof button with the camera controls, to open it again any time; ${v.opsKey ?? 'I'} frames the whole warehouse floor (the Operations view).`;
  switch (step) {
    case TUTORIAL_STEP.welcome:
      return {
        topic: 'Mission: your first shift',
        title: 'Welcome to WareFlow',
        body: v.conveyor
          ? `You run ${v.vans ? 'a small van unit' : 'a distribution centre'} at Southfield. Trucks bring mail, parcels and goods in, a conveyor carries them to the sorting area, forklifts put them away, and orders go back out before their deadline.`
          : `You run ${v.vans ? 'a small van unit' : 'a distribution centre'} at Southfield. Trucks bring goods in, forklifts put them away, and orders go back out before their deadline.`,
        points: [
          'This mission walks you through one shift: unloading, stock, loading, staff, upgrades and contracts.',
          `Finish it for $${TUTORIAL_REWARD.cash.toLocaleString('en-US')} and ${TUTORIAL_REWARD.xp} XP.`,
        ],
      };
    case TUTORIAL_STEP.arrival:
      return {
        topic: 'Deliveries',
        title: 'A delivery is arriving',
        body: v.conveyor
          ? `${TUTORIAL_TRUCK} is pulling up to the gate with the post: cages of parcels and mail. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.`
          : `${TUTORIAL_TRUCK} is pulling up to the gate with pallets for your racks. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.`,
      };
    case TUTORIAL_STEP.dock:
      return {
        topic: 'Unloading',
        title: 'Give it a dock',
        body: 'A truck can only unload at a dock door. Press the highlighted Assign Dock button in the truck panel, or right-click a free dock in the yard.',
        points: ['Once the tutorial is over, the yard autopilot gives trucks a dock for you. Your own orders always win.'],
      };
    case TUTORIAL_STEP.unload:
      return v.conveyor
        ? {
            topic: 'Receiving',
            title: 'Watch it ride the conveyor',
            body: `${v.inDock ?? 'Dock 2'} is your inbound door: the dock checker lifts each cage onto the conveyor, it climbs to the overhead line, runs to the sort hall and drops down a chute into a sort lane. A sorter scans, checks and labels it, then a forklift puts it away.`,
            points: [
              'Stock only counts once a cage or pallet lands in the racks.',
              `Dock ${v.outDock} is an outbound door: forklifts pick orders to its staging lane and load them there.`,
              'More sorters keep the lanes clear; if they fill up, the conveyor backs up to the door.',
              roof,
            ],
          }
        : {
            topic: 'Unloading',
            title: 'Watch the forklifts unload',
            body: 'A forklift lifts each pallet off the truck, a dock checker signs for it at the door, and it is carried to a free rack slot.',
            points: ['Stock only counts once a pallet lands in the racks.', 'More forklifts, and a checker at every door, make this faster.', roof],
          };
    case TUTORIAL_STEP.stock:
      return {
        topic: 'Stock management',
        title: 'Check your stock',
        tab: 'stock',
        body: 'Open the Stock tab at the top of the screen to see what is in your racks.',
        points: [
          'Each product shows units on hand and what is on its way.',
          'Red means below its reorder point: orders for it may leave short. Book a reorder, or wait for the client’s next delivery.',
          'Storage strategy decides which rack each pallet goes to.',
        ],
      };
    case TUTORIAL_STEP.load:
      return {
        topic: 'Loading',
        title: 'Send an order out',
        body: `${TUTORIAL_OUTBOUND_TRUCK}’s express order is picked and waiting at Dock ${v.outDock}. Assign the truck to Dock ${v.outDock}: a forklift loads each pallet and it leaves for ${v.outTo}.`,
        points: ['An order must be out of the gate by its leave-by time. Late ones pay less and cost reputation.'],
      };
    case TUTORIAL_STEP.staff:
      return {
        topic: 'Staff',
        title: 'Meet your crew',
        tab: 'staff',
        body: 'Open the Staff tab to see who works each shift.',
        points: [
          'Operators drive the forklifts, one each. A forklift without one stays parked.',
          'Dock checkers sign pallets in and out at the doors; a gate clerk checks trucks in.',
          'Three shifts cover the day and wages are your biggest cost. Staff get faster with experience, and training speeds that up.',
        ],
      };
    case TUTORIAL_STEP.upgrades:
      return {
        topic: 'Upgrades',
        title: 'Buy your first upgrade',
        tab: 'upgrades',
        body: 'Open the Upgrades tab to spend some of your cash on the site.',
        points: [
          'Upgrades work straight away: forklifts, faster chargers, more racks, better software.',
          'Buy one now. A forklift speed kit is a cheap start; Warehouse size at the top is how the site grows.',
        ],
      };
    case TUTORIAL_STEP.contracts:
      return {
        topic: 'Contracts',
        title: 'Where the work comes from',
        tab: 'contracts',
        body: 'Open the Contracts tab to see your clients.',
        points: [
          'Each client books deliveries and orders every day. New offers arrive every few hours.',
          'Check the workload bar before signing: clients expect most shipments on time and leave if service stays poor.',
          'On-time work earns XP and reputation, and both open the way to bigger things.',
        ],
      };
    default:
      return {
        topic: 'Growing',
        title: 'Grow your business',
        body: v.vans
          ? 'Your unit only takes vans. Grow it, and bigger trucks bring bigger contracts.'
          : 'More work needs more room: grow your sites and open new ones.',
        points: [
          'Level 2 and 65 reputation: grow into a warehouse for lorries and medium contracts.',
          'Level 3 and 75 reputation: a distribution centre for artics and large contracts.',
          'New sites open as you level up and build reputation. The Goals tab shows what to aim for next, with a reward for each.',
        ],
      };
  }
}
