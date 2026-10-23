/**
 * The paint on the apron in front of the dock doors: a yellow guide line each
 * side of a door's bay, white marks to line a trailer up with the door, and
 * the bay's number, over the tyre tracks of the trailers backed up to it. Only the doors the building has get a bay, so a small
 * unit's two doors are not painted up to the grey end of the building it does
 * not have; the paint is redrawn when a dock is added. At the parcel hub the
 * inbound doors in the north wall get their bays on the north apron the same way.
 */
import * as THREE from 'three';
import { GeoBuilder, materialsOf, mesh, meshesIn } from '../geo';
import { P } from '../palette';
import { litMaterial } from '../nightLights';
import { floorNumber, tyreMarksTexture } from '../textures';
import { APRON, HUB, type DockDef, type SiteLayout } from '../../layout/siteLayout';

/** A door's bay on an apron: `z0` at the wall, `z1` at the apron's far edge (the yard lies at `dir` z from the wall). */
interface Bay {
  id: string;
  label: string;
  x: number;
  z0: number;
  z1: number;
  dir: 1 | -1;
}

export class ApronLayer {
  readonly group = new THREE.Group();
  private key = '';

  constructor() {
    this.group.name = 'apron-paint';
  }

  /** Repaint when the docks change. */
  sync(L: SiteLayout): void {
    const key = L.docks.map((d) => d.id).sort().join(',');
    if (key === this.key) return;
    this.key = key;
    this.dispose();
    this.build(L.docks.map(bayOf));
  }

  private dispose(): void {
    for (const o of meshesIn(this.group)) {
      o.geometry.dispose();
      // the number textures are cached and shared, and the paint's material is everyone's: only the decals' own go
      for (const m of materialsOf(o)) if (!m.userData.shared) m.dispose();
    }
    this.group.clear();
  }

  private build(bays: Bay[]): void {
    if (!bays.length) return;
    const g = new GeoBuilder();
    // a guide line each side of every bay; bays side by side on one apron share the one between them
    const guides = new Set<string>();
    for (const b of bays) {
      for (const gx of [b.x - 4, b.x + 4]) {
        const k = `${b.dir}:${gx}`;
        if (guides.has(k)) continue;
        guides.add(k);
        g.line(gx, b.z0 + b.dir * 0.3, gx, b.z1 - b.dir * 0.6, 0.16, 0.035, P.laneYellow);
      }
    }
    for (const b of bays) {
      g.line(b.x - 1.6, b.z0 + b.dir * 0.3, b.x - 1.6, b.z0 + b.dir * 6, 0.1, 0.036, '#ffffff');
      g.line(b.x + 1.6, b.z0 + b.dir * 0.3, b.x + 1.6, b.z0 + b.dir * 6, 0.1, 0.036, '#ffffff');
    }
    const paint = mesh(g.build(), undefined, 'receive');
    paint.name = 'apron-lines';
    this.group.add(paint);
    // the wear in each bay: tyre tracks and grime on the concrete, under the paint
    const wear = litMaterial({ map: tyreMarksTexture(), transparent: true, depthWrite: false });
    for (const b of bays) {
      const m = new THREE.Mesh(new THREE.PlaneGeometry(3.4, 11), wear);
      m.rotation.x = -Math.PI / 2;
      if (b.dir < 0) m.rotation.z = Math.PI;
      m.position.set(b.x, 0.03, b.z0 + b.dir * (0.3 + 5.5)); // the tracks run from the door
      m.renderOrder = 1;
      m.name = 'bay-wear';
      this.group.add(m);
    }
    for (const b of bays) {
      const m = new THREE.Mesh(new THREE.PlaneGeometry(2.6, 2.6), litMaterial({ map: floorNumber(b.label), transparent: true, opacity: 0.9, depthWrite: false }));
      m.rotation.x = -Math.PI / 2;
      m.position.set(b.x, 0.05, b.z1 - b.dir * 2.2); // read from the yard's side, like every other label
      m.renderOrder = 1;
      m.name = `bay-number:${b.id}`;
      this.group.add(m);
    }
  }
}

/** A door's bay: on the apron in front of the south wall, or on the hub's north apron behind the north wall. */
function bayOf(d: DockDef): Bay {
  if (d.side === 'north') return { id: d.id, label: `IN ${d.number}`, x: d.x, z0: HUB.northApron.z0, z1: HUB.northApron.z1, dir: -1 };
  return { id: d.id, label: String(d.number), x: d.x, z0: APRON.z0, z1: APRON.z1, dir: 1 };
}
