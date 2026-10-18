/**
 * How a vehicle's wheels move for what the simulation says about the vehicle,
 * kept pure so it can be checked without a renderer (tests/wheels.test.ts).
 *
 * The wheels roll by the distance the vehicle's reference point travelled along
 * its heading, so they turn the other way when it reverses and hold still when
 * it stands. A steered axle points where the vehicle is going: on a truck and
 * the yard tractor the reference point is the front axle itself, so its
 * direction of travel against the body's heading is the steering angle
 * (folded for reversing, when the axle moves backwards along the wheels); a
 * forklift steers with its rear axle, whose angle follows from how fast the
 * body is turning for the ground it covers (a bicycle model, with the sign of
 * rear steering). The angle is eased so the sim's tick-to-tick noise never
 * flicks the wheels.
 */

export interface WheelState {
  /** Signed metres travelled along the heading (a wheel's spin is travel / radius). */
  travel: number;
  /** The steered axle's angle against the body (radians, in the heading's sense). */
  steer: number;
  x: number;
  z: number;
  heading: number;
  /** The first sample has been taken (nothing can roll until there are two). */
  primed: boolean;
}

export const newWheelState = (): WheelState => ({ travel: 0, steer: 0, x: 0, z: 0, heading: 0, primed: false });

/** Which axle steers: the leading one (trucks, the tractor), or the rear one (a counterbalance forklift). */
export type Steering = 'lead' | 'rear';

/** The most a steered axle turns (radians). */
export const MAX_STEER = 0.62;
/** How quickly the steering follows the travel (per second). */
const STEER_EASE = 7;

const wrap = (a: number): number => Math.atan2(Math.sin(a), Math.cos(a));

/** An angle folded into (-π/2, π/2]: a wheel pointing backwards along a line points along it just the same. */
export function fold(a: number): number {
  let r = wrap(a);
  if (r > Math.PI / 2) r -= Math.PI;
  else if (r <= -Math.PI / 2) r += Math.PI;
  return r;
}

const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, v));

/**
 * Advance the wheels for the reference point now at (x, z) with the body on `heading`, `dt` seconds after the
 * last sample. `wheelbase` only matters for rear steering.
 */
export function advanceWheels(s: WheelState, x: number, z: number, heading: number, dt: number, steering: Steering, wheelbase = 1.2): WheelState {
  if (!s.primed) {
    s.x = x;
    s.z = z;
    s.heading = heading;
    s.primed = true;
    return s;
  }
  const dx = x - s.x;
  const dz = z - s.z;
  const along = dx * Math.cos(heading) + dz * Math.sin(heading);
  const dh = wrap(heading - s.heading);
  s.travel += along;
  // a vehicle at a standstill keeps its wheels where they are
  if (Math.abs(along) > 1e-4) {
    const target =
      steering === 'lead'
        ? clamp(fold(Math.atan2(dz, dx) - heading), -MAX_STEER, MAX_STEER)
        : clamp(-Math.atan2(wheelbase * dh, along), -MAX_STEER, MAX_STEER);
    s.steer += (target - s.steer) * Math.min(1, dt * STEER_EASE);
  }
  s.x = x;
  s.z = z;
  s.heading = heading;
  return s;
}

/** A wheel's spin about its axle (radians) for the travel, rolling forward with the vehicle. */
export const wheelSpin = (travel: number, radius: number): number => -travel / radius;
