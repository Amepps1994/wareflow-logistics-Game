import type { TruckKind } from '../../types/game';

/**
 * Trucks are simulated as a chain of axle points (front axle first). The lead
 * point follows a path; the others are dragged behind it like a trailer, which
 * gives natural cornering for rigid trucks and articulated semis alike.
 */
export interface TruckSpec {
  kind: TruckKind;
  label: string;
  /** Distances between consecutive chain points (front axle → … → rear axle). */
  links: number[];
  frontOverhang: number;
  rearOverhang: number;
  width: number;
  capacity: [number, number];
  /** Overall length bumper to bumper. */
  length: number;
}

function spec(kind: TruckKind, label: string, links: number[], front: number, rear: number, width: number, capacity: [number, number]): TruckSpec {
  return {
    kind,
    label,
    links,
    frontOverhang: front,
    rearOverhang: rear,
    width,
    capacity,
    length: front + rear + links.reduce((a, b) => a + b, 0),
  };
}

export const TRUCK_SPECS: Record<TruckKind, TruckSpec> = {
  van: spec('van', 'Delivery truck', [3.1], 1.0, 1.5, 2.25, [3, 5]),
  box: spec('box', 'Box truck', [4.7], 1.3, 2.2, 2.5, [6, 10]),
  semi: spec('semi', 'Tractor-trailer', [3.4, 8.6], 1.25, 1.45, 2.55, [12, 18]),
};

export function chainLength(kind: TruckKind): number {
  return TRUCK_SPECS[kind].links.reduce((a, b) => a + b, 0);
}
