/**
 * The simulation loop.
 *
 * `advance(realDt)` clamps the frame delta, scales it by the game speed and
 * runs fixed 1/30 s ticks (bounded per frame), so 1× to 8× produce the
 * same results — only faster — and a slow frame can never explode the sim.
 * Each tick runs the systems in a fixed order:
 *
 *   1. contracts + schedule + weather + events (+ booked forklift services)   2. trucks + yard tractor   3. docks (+ delay bookkeeping, the conveyors)   4. slotting, forklift tasks + forklifts
 *   5. staff + safety + office      6. inventory 7. shipments 8. economy 9. metrics (+ progression)
 *  10. the traffic meter (read only: the heat map's record)
 *
 * Vehicle positions from the previous tick are kept so the renderer can
 * interpolate smoothly between ticks (`alpha`).
 */
import type { GameState, SimEffect } from '../../types/game';
import { MAX_FRAME_DT, MAX_TICKS_PER_FRAME, TICK } from '../config/balance';
import { makeContext } from './context';
import { scheduleSystem } from '../systems/scheduleSystem';
import { contractSystem } from '../systems/contractSystem';
import { weatherSystem } from '../systems/weatherSystem';
import { eventSystem } from '../systems/eventSystem';
import { maintenanceSystem } from '../systems/maintenance';
import { truckSystem } from '../systems/truckSystem';
import { yardSystem } from '../systems/yardSystem';
import { dockSystem } from '../systems/dockSystem';
import { delaySystem } from '../systems/delaySystem';
import { conveyorSystem } from '../systems/conveyorSystem';
import { slottingSystem } from '../systems/slottingSystem';
import { taskSystem } from '../systems/taskSystem';
import { forkliftSystem } from '../systems/forkliftSystem';
import { staffSystem } from '../systems/staffSystem';
import { safetySystem } from '../systems/safetySystem';
import { officeSystem } from '../systems/officeSystem';
import { inventorySystem } from '../systems/inventorySystem';
import { shipmentSystem } from '../systems/shipmentSystem';
import { economySystem } from '../systems/economySystem';
import { metricsSystem } from '../systems/metricsSystem';
import { progressionSystem } from '../systems/progressionSystem';
import { trafficSystem } from '../systems/trafficMeter';

export type GameSpeed = 0 | 1 | 2 | 4 | 8;

export class Simulation {
  state: GameState;
  speed: GameSpeed = 1;
  /** Interpolation factor between the previous and current tick (0..1). */
  alpha = 1;
  /** Transient effects produced since the UI last drained them. */
  effects: SimEffect[] = [];
  private acc = 0;

  constructor(state: GameState) {
    this.state = state;
  }

  /** Advance by a real-time delta (seconds). Returns the number of ticks run. */
  advance(realDt: number): number {
    const dt = Math.min(Math.max(realDt, 0), MAX_FRAME_DT);
    if (this.speed === 0 || this.state.gameOver) {
      this.alpha = 1;
      return 0;
    }
    this.acc += dt * this.speed;
    let n = 0;
    while (this.acc >= TICK && n < MAX_TICKS_PER_FRAME) {
      this.tick(TICK);
      this.acc -= TICK;
      n++;
    }
    if (n >= MAX_TICKS_PER_FRAME && this.acc > TICK) this.acc = 0; // drop backlog rather than spiral
    this.alpha = Math.min(1, this.acc / TICK);
    return n;
  }

  tick(dt: number = TICK): void {
    const s = this.state;
    for (const t of Object.values(s.trucks)) {
      for (let i = 0; i < t.pts.length; i++) {
        const p = t.prevPts[i];
        if (p) {
          p.x = t.pts[i]!.x;
          p.z = t.pts[i]!.z;
        } else t.prevPts[i] = { ...t.pts[i]! };
      }
      t.prevPts.length = t.pts.length;
    }
    for (const f of Object.values(s.forklifts)) {
      f.prevX = f.x;
      f.prevZ = f.z;
      f.prevHeading = f.heading;
      f.prevFork = f.fork;
    }
    const ctx = makeContext(s, this.effects, dt);
    contractSystem(ctx);
    scheduleSystem(ctx);
    weatherSystem(ctx);
    eventSystem(ctx);
    maintenanceSystem(ctx);
    truckSystem(ctx);
    yardSystem(ctx);
    dockSystem(ctx);
    delaySystem(ctx);
    conveyorSystem(ctx);
    slottingSystem(ctx);
    taskSystem(ctx);
    forkliftSystem(ctx);
    staffSystem(ctx);
    safetySystem(ctx);
    officeSystem(ctx);
    inventorySystem(ctx);
    shipmentSystem(ctx);
    economySystem(ctx);
    metricsSystem(ctx);
    progressionSystem(ctx);
    trafficSystem(ctx);
    s.time += dt;
    s.tick++;
    if (this.effects.length > 400) this.effects.splice(0, this.effects.length - 400);
  }

  drainEffects(): SimEffect[] {
    const out = this.effects;
    this.effects = [];
    return out;
  }
}
