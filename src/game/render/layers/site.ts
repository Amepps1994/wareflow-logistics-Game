/**
 * The site's own buildings beside the yard that change as the company grows:
 * the office block by the staff car park. Before the company rents it the
 * block stands grey with a To let board; rented a floor at a time (Upgrades →
 * Site office), its cladding and trim take the company's colours, its door
 * gets a sign and more of its windows are lit after dark. Rebuilt only when
 * the site or the office level changes.
 */
import * as THREE from 'three';
import { GeoBuilder, materialsOf, mesh, meshesIn } from '../geo';
import { P } from '../palette';
import { ContactShadows } from '../contactShadows';
import { glowingMaterial } from '../nightLights';
import { toLetSign, wallSign } from '../textures';
import { WALK } from '../../layout/walkways';
import { OFFICE_LEVELS } from '../../config/office';

/** The office block's footprint (x east, z south). */
export const OFFICE_BLOCK = { x0: 33, x1: 45, z0: 4, z1: 22, height: 7.2 };

function rng(seed: number) {
  let s = seed;
  return () => {
    s = (s * 1664525 + 1013904223) % 4294967296;
    return s / 4294967296;
  };
}

export class SiteLayer {
  readonly group = new THREE.Group();
  private key = '';

  constructor() {
    this.group.name = 'site-buildings';
  }

  /** Rebuild when the site or how much of the office block the company rents changes. */
  sync(siteId: string, officeLevel: number): void {
    const key = `${siteId}:${officeLevel}`;
    if (key === this.key) return;
    this.key = key;
    this.dispose();
    this.build(Math.max(0, Math.min(OFFICE_LEVELS.length, Math.round(officeLevel))));
  }

  private dispose(): void {
    for (const o of meshesIn(this.group)) {
      o.geometry.dispose();
      for (const m of materialsOf(o)) {
        if (m.userData.shared) continue;
        (m as THREE.MeshBasicMaterial).map?.dispose();
        m.dispose();
      }
    }
    this.group.clear();
  }

  private build(level: number): void {
    const { x0, x1, z0, z1, height: H } = OFFICE_BLOCK;
    const rented = level > 0;
    const b = new GeoBuilder();
    const lit = new GeoBuilder();
    const contact = new ContactShadows();
    const cx = (x0 + x1) / 2;
    const cz = (z0 + z1) / 2;
    // an empty block is clad in grey with grey trim, like the end of a warehouse the company has not grown into
    const wall = rented ? P.office : P.wallGreyLight;
    const trim = rented ? P.officeTrim : P.roofTrimGrey;
    b.block(x1 - x0 + 1, 0.2, z1 - z0 + 1, cx, 0, cz, P.curb);
    b.block(x1 - x0, H, z1 - z0, cx, 0.2, cz, wall, { ao: 0.84 });
    b.block(x1 - x0 + 0.3, 0.4, z1 - z0 + 0.3, cx, H + 0.2, cz, trim);
    contact.around(x0 - 0.5, z0 - 0.5, x1 + 0.5, z1 + 0.5, 2.0, 0.28, 0.045);
    // windows: the floors the company rents are lit after dark (a corner of the ground floor, the whole floor, both floors)
    const rw = rng(5);
    const litShare = (floor: number, x: number, z: number) => {
      if (level === 0) return 0;
      if (floor === 1) return level >= 3 ? 0.68 : 0;
      if (level >= 2) return 0.68;
      // the first level is a corner by the door: the windows nearest it
      return Math.hypot(x - WALK.officeDoor.x, z - WALK.officeDoor.z) < 6 ? 0.8 : 0;
    };
    [1.3, 4.6].forEach((y, floor) => {
      for (let z = z0 + 1.5; z < z1 - 0.5; z += 2.4) (rw() < litShare(floor, x0, z + 0.6) ? lit : b).box(0.08, 1.7, 1.8, x0 - 0.02, y + 0.85, z + 0.6, P.window);
      for (let x = x0 + 1.4; x < x1 - 0.6; x += 2.4) {
        // no window where the door is
        if (floor === 0 && Math.abs(x + 0.5 - WALK.officeDoor.x) < 1.6) continue;
        (rw() < litShare(floor, x + 0.5, z1) ? lit : b).box(1.8, 1.7, 0.08, x + 0.5, y + 0.85, z1 + 0.02, P.window);
      }
    });
    // a band between the floors, in the company's blue once rented
    b.box(0.6, 0.12, 4, x0 - 0.3, 3.2, cz, rented ? P.wallBlue : P.wallGrey);
    b.block(1.6, 1.1, 1.2, x0 + 3, H + 0.6, z0 + 4, P.hvac);
    b.block(1.6, 1.1, 1.2, x0 + 6, H + 0.6, z0 + 4, P.hvac);
    // the door on the south face, by the car park: frame, glazing, canopy and a step
    const d = WALK.officeDoor;
    const dz = z1 + 0.02;
    b.block(1.3, 2.3, 0.08, d.x, 0.2, dz, '#2d3a5c');
    b.box(0.5, 1.6, 0.05, d.x - 0.3, 1.4, dz + 0.04, '#9ec1ff');
    b.box(0.5, 1.6, 0.05, d.x + 0.3, 1.4, dz + 0.04, '#9ec1ff');
    b.block(1.9, 0.1, 1.2, d.x, 2.55, z1 + 0.6, rented ? P.wallBlueDark : P.wallGreyDark);
    b.block(1.8, 0.2, 1.4, d.x, 0, z1 + 0.7, '#d9e0ee');
    this.group.add(mesh(b.build()));
    if (!lit.empty) this.group.add(mesh(lit.build(), glowingMaterial()));
    this.group.add(contact.build());
    // the sign over the door, or the To let boards on the faces that look at the yard
    if (rented) {
      const sign = new THREE.Mesh(new THREE.PlaneGeometry(2.6, 0.65), new THREE.MeshBasicMaterial({ map: wallSign('WareFlow', 'Site office'), transparent: true }));
      sign.position.set(d.x, 3.3, z1 + 0.06);
      this.group.add(sign);
    } else {
      const board = (w: number, h: number) => new THREE.Mesh(new THREE.PlaneGeometry(w, h), new THREE.MeshBasicMaterial({ map: toLetSign('Offices: rent them from Upgrades'), transparent: true }));
      const west = board(7, 1.75);
      west.position.set(x0 - 0.06, H - 1.6, cz);
      west.rotation.y = -Math.PI / 2;
      const south = board(5.6, 1.4);
      south.position.set(x0 + 4.2, H - 1.5, z1 + 0.06);
      this.group.add(west, south);
    }
  }
}
