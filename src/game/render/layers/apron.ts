/**
 * The paint on the apron in front of the dock doors: a yellow guide line each
 * side of a door's bay, white marks to line a trailer up with the door, and
 * the bay's number, over the tyre tracks of the trailers backed up to it. Only the doors the building has get a bay, so a small
 * unit's two doors are not painted up to the grey end of the building it does
 * not have; the paint is redrawn when a dock is added.
 */
import * as THREE from 'three';
import { GeoBuilder, materialsOf, mesh, meshesIn } from '../geo';
import { P } from '../palette';
import { litMaterial } from '../nightLights';
import { floorNumber, tyreMarksTexture } from '../textures';
import { APRON, DOCK_XS, type SiteLayout } from '../../layout/siteLayout';

export class ApronLayer {
  readonly group = new THREE.Group();
  private key = '';

  constructor() {
    this.group.name = 'apron-paint';
  }

  /** Repaint when the docks change. */
  sync(L: SiteLayout): void {
    const numbers = L.docks.map((d) => d.number).sort((a, b) => a - b);
    const key = numbers.join(',');
    if (key === this.key) return;
    this.key = key;
    this.dispose();
    this.build(numbers);
  }

  private dispose(): void {
    for (const o of meshesIn(this.group)) {
      o.geometry.dispose();
      // the number textures are cached and shared, and the paint's material is everyone's: only the decals' own go
      for (const m of materialsOf(o)) if (!m.userData.shared) m.dispose();
    }
    this.group.clear();
  }

  private build(numbers: number[]): void {
    const bays = numbers.flatMap((n) => (DOCK_XS[n - 1] === undefined ? [] : [{ n, x: DOCK_XS[n - 1]! }]));
    if (!bays.length) return;
    const g = new GeoBuilder();
    // a guide line each side of every bay; bays side by side share the one between them
    const guides = new Set<number>();
    for (const { x } of bays) guides.add(x - 4).add(x + 4);
    for (const x of guides) g.line(x, APRON.z0 + 0.3, x, APRON.z1 - 0.6, 0.16, 0.035, P.laneYellow);
    for (const { x } of bays) {
      g.line(x - 1.6, APRON.z0 + 0.3, x - 1.6, APRON.z0 + 6, 0.1, 0.036, '#ffffff');
      g.line(x + 1.6, APRON.z0 + 0.3, x + 1.6, APRON.z0 + 6, 0.1, 0.036, '#ffffff');
    }
    const paint = mesh(g.build(), undefined, 'receive');
    paint.name = 'apron-lines';
    this.group.add(paint);
    // the wear in each bay: tyre tracks and grime on the concrete, under the paint
    const wear = litMaterial({ map: tyreMarksTexture(), transparent: true, depthWrite: false });
    for (const { x } of bays) {
      const m = new THREE.Mesh(new THREE.PlaneGeometry(3.4, 11), wear);
      m.rotation.x = -Math.PI / 2;
      m.position.set(x, 0.03, APRON.z0 + 0.3 + 5.5);
      m.renderOrder = 1;
      m.name = 'bay-wear';
      this.group.add(m);
    }
    for (const { n, x } of bays) {
      const m = new THREE.Mesh(new THREE.PlaneGeometry(2.6, 2.6), litMaterial({ map: floorNumber(String(n)), transparent: true, opacity: 0.9, depthWrite: false }));
      m.rotation.x = -Math.PI / 2;
      m.position.set(x, 0.05, APRON.z1 - 2.2);
      m.renderOrder = 1;
      m.name = `bay-number:${n}`;
      this.group.add(m);
    }
  }
}
