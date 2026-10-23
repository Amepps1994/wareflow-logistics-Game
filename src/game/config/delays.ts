import type { DelayCause, UpgradeId } from '../../types/game';

/** Every cause, in the order the breakdown lists them when equal. */
export const DELAY_CAUSES: DelayCause[] = ['dock', 'assign', 'forklift', 'lanes', 'picking', 'stock', 'storage', 'sorting', 'gate', 'traffic', 'fault', 'road', 'weather'];

export interface DelayCauseDef {
  /** Short label for charts and lists. */
  label: string;
  /** Completes "lost N min …" in notices. */
  doing: string;
  /** What helps, in plain words. */
  advice: string;
  /** Upgrade that addresses it, if any. */
  upgrade?: UpgradeId;
  /** The advice where the building has no room for that upgrade until it grows (ui-model/delays causeAdvice). */
  adviceGrow?: string;
  /** The advice where the site already has all of that upgrade it can take. */
  adviceHave?: string;
  /** Fixed by crewing (Staff tab). */
  staff?: boolean;
  /** Outside the site's control. */
  external?: boolean;
}

export const DELAY: Record<DelayCause, DelayCauseDef> = {
  dock: {
    label: 'Waiting for a dock',
    doing: 'waiting for a free dock',
    advice: 'Add a dock, or shorten each truck’s stay with more forklifts and a dock checker at every door.',
    upgrade: 'extraDock',
    adviceGrow: 'This building has no room for another dock: growing it (Upgrades, Warehouse size) adds doors. Meanwhile, shorten each truck’s stay with more forklifts and a dock checker at every door.',
    adviceHave: 'Every dock this building takes is built: shorten each truck’s stay with more forklifts and a dock checker at every door.',
  },
  assign: {
    label: 'Waiting for a dock assignment',
    doing: 'waiting to be sent to a free dock',
    advice: 'Docks stood free meanwhile: assign them yourself as trucks check in, or let Operations software run a quicker yard autopilot.',
    upgrade: 'opsSoftware',
    adviceHave: 'Docks stood free meanwhile: assign them yourself as trucks check in.',
  },
  forklift: {
    label: 'Waiting for forklifts',
    doing: 'waiting at the door for a forklift',
    advice: 'Buy another forklift and keep every forklift crewed; automated sorting and the speed kit make each one faster.',
    upgrade: 'buyForklift',
    adviceHave: 'The fleet is as large as it goes: keep every forklift crewed; automated sorting and the speed kit make each one faster.',
  },
  lanes: {
    label: 'Waiting for a lane',
    doing: 'waiting while the lanes its pallets go through were full',
    advice:
      'Only one forklift fits in a dock lane, a rack aisle or the sorting area at a time, so jobs waited their turn in the list instead of queueing on the cross aisle, and more forklifts would only wait too. More docks and rack aisles spread the work over more lanes, a conveyor from a dock (its panel) takes deliveries to the sorting area without a forklift, and a breakdown in a lane shuts it until it is repaired.',
  },
  picking: {
    label: 'Waiting for picks',
    doing: 'waiting at the door for its picks',
    advice: 'Operations software stages orders at the right dock and dispatches by deadline; or set forklifts to favour outbound work.',
    upgrade: 'opsSoftware',
    adviceHave: 'Set forklifts to favour outbound work (Settings, Operations).',
  },
  stock: {
    label: 'Waiting for stock',
    doing: 'waiting for stock to arrive',
    advice: 'Reorder products that run low before orders need them.',
  },
  storage: {
    label: 'Racks full',
    doing: 'waiting for rack space',
    advice: 'Expand storage, or ship stock out faster than it arrives.',
    upgrade: 'expandedStorage',
    adviceGrow: 'This building has no room for more racks: growing it (Upgrades, Warehouse size) adds rack lines. Meanwhile, ship stock out faster than it arrives.',
    adviceHave: 'Every rack line this building takes is built: ship stock out faster than it arrives.',
  },
  sorting: {
    label: 'Sorting area full',
    doing: 'waiting for room on the conveyor',
    advice: 'Every sort lane was full, so the conveyor backed up to the door: more sorters on each shift scan the lanes clear sooner, and free forklifts put the sorted pallets away.',
    staff: true,
  },
  gate: {
    label: 'Gate queue',
    doing: 'queuing at the gate',
    advice: 'Put a gate clerk on every shift (two run a fast lane); the improved yard speeds check-in.',
    staff: true,
  },
  traffic: {
    label: 'Yard traffic',
    doing: 'held up by traffic in the yard',
    advice: 'The improved yard speeds every manoeuvre and the yard tractor guides trucks onto the docks.',
    upgrade: 'improvedYard',
    adviceHave: 'The yard tractor guides trucks onto the docks, and the Dock schedule can spread arrivals so fewer meet in the yard.',
  },
  fault: {
    label: 'Dock faults',
    doing: 'waiting for a dock repair',
    advice: 'Repair dock faults straight away instead of waiting for them to clear.',
  },
  road: {
    label: 'Late on the road',
    doing: 'stuck in traffic on the road',
    advice: 'Traffic on the public road made trucks late; nothing at the site can fix that.',
    external: true,
  },
  weather: {
    label: 'Weather on the road',
    doing: 'held up by the weather on the road',
    advice: 'Rain, fog or snow slowed trucks on their way here; the forecast in the top bar says when it passes, so loads due then can be given a little more time.',
    external: true,
  },
};

/** Shorter delays than this (game minutes) are not worth naming in a notice. */
export const DELAY_NOTICE_MIN = 3;
