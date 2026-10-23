/**
 * Shared helpers for the unit tests: build a fresh simulation, run it for a
 * while (optionally until a condition holds) and reach into its state.
 * Tests use Node's built-in runner (`node:test`) through tsx.
 */
import { createInitialState, type NewGameOptions } from '../src/game/simulation/createInitialState';
import { Simulation } from '../src/game/simulation/Simulation';
import { createCommands, type Commands } from '../src/game/simulation/commands';
import { makeContext, type SimContext } from '../src/game/simulation/context';
import { TICK } from '../src/game/config/balance';
import { getLayout, type SiteLayout } from '../src/game/layout/siteLayout';
import type { GameState, Pallet } from '../src/types/game';
import { createPallet } from '../src/game/entities/factories';

export interface Harness {
  sim: Simulation;
  cmd: Commands;
  readonly s: GameState;
  L(): SiteLayout;
  ctx(): SimContext;
  /** Run up to `seconds` of sim time; stops early (returning true) once `until` holds. */
  run(seconds: number, until?: () => boolean): boolean;
}

export function harness(opts: Partial<NewGameOptions> = {}): Harness {
  const sim = new Simulation(createInitialState({ tutorial: false, seed: 20481, ...opts }));
  const cmd = createCommands(sim);
  return {
    sim,
    cmd,
    get s() {
      return sim.state;
    },
    L: () => getLayout(sim.state),
    ctx: () => makeContext(sim.state, sim.effects, TICK),
    run(seconds, until) {
      const n = Math.round(seconds / TICK);
      for (let i = 0; i < n; i++) {
        sim.tick();
        if (i % 60 === 0) sim.drainEffects();
        if (until?.()) return true;
      }
      return until ? until() : true;
    },
  };
}

/**
 * The small unit as a career started between 1.7 and the parcel hub has it: the classic building with its sorting
 * area, a conveyor at Dock 2 and Dock 1 loading orders. A new career opens as a hub (its inbound door in the north
 * wall); this turns a fresh unit back into the older one, for the tests of that building.
 */
export function classicUnit(s: GameState): GameState {
  s.building = { size: 1, expansions: 0, sorting: true };
  for (const id of Object.keys(s.docks)) if (id.startsWith('N')) delete s.docks[id];
  for (const d of Object.values(s.docks)) {
    delete d.side;
    delete d.conveyor;
    delete d.beltAt;
    d.mode = 'outbound';
  }
  const d2 = s.docks.D2!;
  d2.conveyor = 'fitted';
  d2.mode = 'inbound';
  d2.beltAt = s.time;
  for (const m of Object.values(s.staff ?? {})) if (m.post?.kind === 'dock' && !s.docks[m.post.id]) m.post = null;
  return s;
}

/** No random events, no new bookings from the clients and no new offers, so a test only sees what it sets up. */
export function quiet(s: GameState): void {
  s.scheduler.nextEventAt = 1e12;
  s.contracts.nextOfferAt = 1e12;
  for (const c of Object.values(s.contracts.active)) {
    c.nextInAt = 1e12;
    c.nextOutAt = 1e12;
  }
}

/** Resolve open decision events with their default option right away. */
export function autoResolve(h: Harness): void {
  for (const ev of h.s.events) if (!ev.resolved) h.cmd.resolveEvent(ev.id, ev.defaultOption);
}

/** Put a pallet of `sku` into every free general rack slot (and return them). */
export function fillRacks(h: Harness, sku = 'BX-M'): Pallet[] {
  const out: Pallet[] = [];
  const L = h.L();
  for (const id of L.rackSlotIds) {
    const def = L.slots[id]!;
    const st = h.s.slots[id]!;
    if (def.zone !== 'general' || st.palletId || st.reservedBy) continue;
    const p = createPallet(h.s, sku, { kind: 'slot', slotId: id });
    st.palletId = p.id;
    out.push(p);
  }
  return out;
}

/** A compact fingerprint of the state for determinism checks. */
export function fingerprint(s: GameState): string {
  return JSON.stringify(s);
}
