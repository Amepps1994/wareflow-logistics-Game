/**
 * Light from the loading-bay lamps that falls on what works under them (post-v1.16 M3): at night each lit bay lamp
 * lights the threshold inside its open door, so the forklift on the leveller, the pallets on its forks and the checker
 * there take its warm light by how near they stand and how they face it, not only the floor under it (the additive
 * pools in nightLights.ts are pictures of light on the ground).
 *
 * Not a WebGL light: a few lines in the shared interior patch (nightLights.ts setBayLamps), diffuse only, no shadow,
 * no highlight, no extra pass, at most BAY_LAMPS lamps, given to the lit lamps nearest the view's centre; nothing per
 * fragment while none is lit, by day, or at the settings without it (GraphicsPreset.bayLights). The pilot with three
 * shadowless spot lights cost the Intel far more (post-v1.16 report, M3) and was taken out.
 *
 * A lamp lights only while dockPose lights it: a working door with its truck docked and the door up, never an empty or
 * faulty door. Pure of the game: it reads the lamps as the warehouse posed them this frame.
 */
import { DOCK_WALL_Z, FLOOR_Y } from '../layout/siteLayout';
import { BAY_LAMPS, setBayLamps } from './nightLights';

export const BAY_LIGHT = {
  /** Strength at full night (set from matched night shots: the forklift and its load at the door lit, not washed out). */
  strength: 3,
  /** Where the light falls from: over the work at the door, this far in from it, this high over the floor. */
  inside: 2.4,
  height: 2.8,
};

export interface LitLamp {
  x: number;
  y: number;
  z: number;
  /** The door's middle (x) the lamp lights. */
  doorX: number;
}

export class BayLights {
  private on = false;

  /** On at the settings that ask for it; off, no lamp light reaches any surface. */
  setEnabled(on: boolean): void {
    this.on = on;
    if (!on) setBayLamps([]);
  }

  get enabled(): boolean {
    return this.on;
  }

  /** Light the lit lamps nearest (cx, cz), by the dark (`night`, 0 by day to 1); none lit by day. */
  update(lamps: readonly LitLamp[], night: number, cx: number, cz: number): void {
    if (!this.on) return;
    const strength = BAY_LIGHT.strength * Math.max(0, Math.min(1, night));
    if (strength <= 0 || !lamps.length) {
      setBayLamps([]);
      return;
    }
    const near = [...lamps].sort((a, b) => Math.hypot(a.doorX - cx, DOCK_WALL_Z - cz) - Math.hypot(b.doorX - cx, DOCK_WALL_Z - cz) || a.doorX - b.doorX).slice(0, BAY_LAMPS);
    setBayLamps(near.map((l) => ({ x: l.doorX, y: FLOOR_Y + BAY_LIGHT.height, z: DOCK_WALL_Z - BAY_LIGHT.inside, strength })));
  }
}
