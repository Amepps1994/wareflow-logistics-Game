import type { GameState, SimEffect } from '../../types/game';
import type { SiteLayout } from '../layout/siteLayout';
import { getLayout } from '../layout/siteLayout';
import { FORKLIFT, STORAGE, TRUCK } from '../config/balance';
import { clamp } from '../../utils/math';
import { officeEffects } from '../systems/officeEffects';
import { weatherEffects } from '../systems/weatherSystem';

/** Simulation variables derived from upgrades, the office and live conditions. */
export interface Modifiers {
  /** Duration multiplier for picks, drops and fork moves (< 1 is faster). */
  handling: number;
  yardSpeed: number;
  checkIn: number;
  docking: number;
  chargeRate: number;
  forkliftSpeed: number;
  batteryDrain: number;
  detention: number;
  /** Operations software: smarter yard autopilot and dispatch. */
  smart: boolean;
  /**
   * Orders are planned before picking: stock allocated nearest the order's door and picks dispatched by deadline (the
   * operations software, or logistics coordinators in the office).
   */
  planned: boolean;
  /** Logistics coordinators are in the office: they book deliveries in from their shipping notices (Shipment.advised). */
  advised: boolean;
  /** Check-in time multiplier for a delivery booked in from its notice (logistics coordinators). */
  advisedCheckIn: number;
  /** Storage utilisation 0..1 and the slowdown it causes. */
  utilization: number;
  congestion: number;
  autopilotDelay: number;
  /** Duration multiplier for the scan and paperwork steps (IT keeps the scanners quick). */
  scanPace: number;
  /** Speed multiplier for trucks on the public road (the weather). */
  roadSpeed: number;
  /** Speed multiplier for people walking outdoors (the weather). */
  walk: number;
}

export interface SimContext {
  s: GameState;
  L: SiteLayout;
  fx: SimEffect[];
  dt: number;
  mods: Modifiers;
}

export function computeModifiers(s: GameState, L: SiteLayout): Modifiers {
  const u = s.upgrades;
  let used = 0;
  let cap = 0;
  for (const id of L.rackSlotIds) {
    const def = L.slots[id]!;
    if (def.zone !== 'general') continue;
    cap++;
    const st = s.slots[id];
    if (st && (st.palletId || st.reservedBy)) used++;
  }
  const utilization = cap > 0 ? used / cap : 0;
  // Above ~90% full every put-away takes longer: forklifts hunt for space and shuffle.
  const congestion = utilization > STORAGE.nearFull ? ((utilization - STORAGE.nearFull) / (1 - STORAGE.nearFull)) * STORAGE.slowdownAtFull : 0;
  const sorting = (u.automatedSorting ?? 0) > 0 ? 1 / 1.15 : 1;
  const office = officeEffects(s);
  // rain, fog and snow slow the yard and the docking; a heatwave drains batteries (systems/weatherSystem.ts)
  const wx = weatherEffects(s);
  return {
    handling: sorting * (1 + congestion),
    yardSpeed: ((u.improvedYard ?? 0) > 0 ? 1.2 : 1) * wx.yard,
    checkIn: (u.improvedYard ?? 0) > 0 ? 0.55 : 1,
    docking: wx.docking, // the yard tractor speeds docking only while it stands beside the door (yardSystem)
    chargeRate: 1 + 0.6 * (u.fastCharger ?? 0),
    forkliftSpeed: 1 + 0.12 * (u.forkliftSpeed ?? 0),
    batteryDrain: ((u.forkliftBattery ?? 0) > 0 ? 0.65 : 1) * wx.battery,
    detention: 1,
    smart: (u.opsSoftware ?? 0) > 0,
    planned: (u.opsSoftware ?? 0) > 0 || office.advised,
    advised: office.advised,
    advisedCheckIn: office.checkIn,
    utilization: clamp(utilization, 0, 1),
    congestion,
    // The basic autopilot must act before a checked-in truck gives up on the gate and drives to staging
    // (TRUCK.gateDecisionWindow), or every truck detours; its passes run every half second, hence the margin.
    // An operations manager on the roster has it react sooner still.
    autopilotDelay: ((u.opsSoftware ?? 0) > 0 ? 3.5 : TRUCK.gateDecisionWindow - 2) * office.autopilot,
    scanPace: office.scanPace,
    roadSpeed: wx.road,
    walk: wx.walk,
  };
}

export function makeContext(s: GameState, fx: SimEffect[], dt: number): SimContext {
  const L = getLayout(s);
  return { s, L, fx, dt, mods: computeModifiers(s, L) };
}

export const forkliftBaseSpeed = (loaded: boolean) => (loaded ? FORKLIFT.loadedSpeed : FORKLIFT.speed);
