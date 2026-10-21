/**
 * Player (and debug) commands. Every action the UI can take goes through here,
 * validates against the current state and returns a human-readable result.
 * Commands mutate the simulation state directly; the store then bumps its
 * version so the HUD refreshes. Each group lives in its own module.
 */
import type { Simulation } from '../Simulation';
import { makeContext, type SimContext } from '../context';
import { TICK } from '../../config/balance';
import { specOf } from '../helpers';
import { forkliftAvailable, startTask } from '../../systems/taskSystem';
import { setTruckStatus } from '../../systems/truckSystem';
import type { CommandEnv } from './result';
import { truckCommands } from './trucks';
import { forkliftCommands } from './forklifts';
import { operationsCommands } from './operations';
import { debugCommands } from './debug';
import { contractCommands } from './contracts';
import { appointmentCommands } from './appointments';

export type { CommandResult } from './result';

export type Commands = ReturnType<typeof createCommands>;

export function createCommands(sim: Simulation) {
  const env: CommandEnv = {
    S: () => sim.state,
    ctx: (): SimContext => makeContext(sim.state, sim.effects, TICK),
  };
  const { S, ctx } = env;
  return {
    ...truckCommands(env),
    ...forkliftCommands(env),
    ...operationsCommands(env),
    ...contractCommands(env),
    ...appointmentCommands(env),
    debug: debugCommands(env),
    /** Exposed for the debug panel: is the forklift free for automatic work? */
    forkliftAvailable: (id: string) => {
      const f = S().forklifts[id];
      return f ? forkliftAvailable(S(), f) : false;
    },
    startTaskFor: (forkliftId: string, taskId: string) => {
      const s = S();
      const f = s.forklifts[forkliftId];
      const task = s.tasks[taskId];
      if (f && task) startTask(ctx(), f, task);
    },
    specOf,
    setTruckStatus,
  };
}
