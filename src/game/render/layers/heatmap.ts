/**
 * The traffic heat map on the warehouse floor (ui-model/traffic.ts): a translucent patch over each lane and stretch of
 * the cross aisle, coloured by its band from light to jammed, with diagonal stripes from congested up so the band does
 * not rest on colour alone (the floor labels name it too: worldLabels). Off unless the player turns it on; drawn only
 * with the roof lifted. Not pickable: the patches sit on no pick layer, so clicks go through to what stands on them.
 */
import * as THREE from 'three';
import type { GameState } from '../../../types/game';
import { FLOOR_Y } from '../../layout/siteLayout';
import { HEAT_COLOR, trafficView, type HeatBand, type ZoneHeat } from '../../ui-model/traffic';
const HEAT_OPACITY: Record<HeatBand, number> = { 0: 0, 1: 0.22, 2: 0.32, 3: 0.42, 4: 0.5 };

/** Above the floor paint and the wear decals (FLOOR_Y + 0.01–0.02), under anything standing on the floor. */
const LIFT = 0.045;

/** Re-read the traffic record this often (sim seconds): the buckets move on every ten game minutes. */
const EVERY = 5;

function stripes(): THREE.CanvasTexture | null {
  if (typeof document === 'undefined') return null;
  const c = document.createElement('canvas');
  c.width = c.height = 64;
  const g = c.getContext('2d');
  if (!g) return null;
  // diagonal stripes: where the texture is dim, the patch reads darker (a map multiplies the colour)
  const img = typeof g.createImageData === 'function' ? g.createImageData(64, 64) : null;
  if (!img?.data) return null;
  for (let i = 0; i < img.data.length; i += 4) {
    const x = (i / 4) % 64;
    const y = Math.floor(i / 4 / 64);
    const on = (x + y) % 16 < 6;
    img.data[i] = img.data[i + 1] = img.data[i + 2] = on ? 120 : 255;
    img.data[i + 3] = 255;
  }
  g.putImageData(img, 0, 0);
  const t = new THREE.CanvasTexture(c);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.colorSpace = THREE.SRGBColorSpace;
  return t;
}

export class HeatmapLayer {
  readonly group = new THREE.Group();
  private patches = new Map<string, THREE.Mesh>();
  private mats: Record<HeatBand, THREE.MeshBasicMaterial>;
  private lastRead = -Infinity;
  private site = '';
  /** The zones as last read (the floor labels and the Performance page read the same view). */
  zones: ZoneHeat[] = [];

  constructor() {
    this.group.name = 'heatmap';
    this.group.visible = false;
    const tex = stripes();
    const mat = (band: HeatBand) =>
      new THREE.MeshBasicMaterial({
        color: HEAT_COLOR[band],
        transparent: true,
        opacity: HEAT_OPACITY[band],
        depthWrite: false,
        polygonOffset: true,
        polygonOffsetFactor: -2,
        polygonOffsetUnits: -2,
        map: band >= 3 && tex ? tex : null,
      });
    this.mats = { 0: mat(0), 1: mat(1), 2: mat(2), 3: mat(3), 4: mat(4) };
  }

  /** Show the heat map (on, and the warehouse open to view), re-reading the record every few sim seconds. */
  update(s: GameState, on: boolean, interior: boolean): void {
    this.group.visible = on && interior;
    if (!on) return;
    if (this.site !== s.siteId || s.time - this.lastRead >= EVERY || s.time < this.lastRead) {
      this.site = s.siteId;
      this.lastRead = s.time;
      this.zones = trafficView(s).zones;
      const seen = new Set<string>();
      for (const z of this.zones) {
        seen.add(z.id);
        let m = this.patches.get(z.id);
        const w = z.x1 - z.x0;
        const d = z.z1 - z.z0;
        if (!m) {
          m = new THREE.Mesh(new THREE.PlaneGeometry(1, 1).rotateX(-Math.PI / 2), this.mats[0]);
          m.renderOrder = 2;
          m.name = `heat:${z.id}`;
          this.group.add(m);
          this.patches.set(z.id, m);
        }
        m.scale.set(w, 1, d);
        m.position.set((z.x0 + z.x1) / 2, FLOOR_Y + LIFT, (z.z0 + z.z1) / 2);
        m.material = this.mats[z.band];
        m.visible = z.band >= 1;
        // the stripes' size in metres stays the same on a long aisle and a short lane
        if (z.band >= 3) this.mats[z.band].map?.repeat.set(1, 1);
      }
      for (const [id, m] of this.patches) {
        if (seen.has(id)) continue;
        this.group.remove(m);
        m.geometry.dispose();
        this.patches.delete(id);
      }
    }
  }

  dispose(): void {
    for (const m of this.patches.values()) m.geometry.dispose();
    for (const mat of Object.values(this.mats)) {
      mat.map?.dispose();
      mat.dispose();
    }
  }
}
