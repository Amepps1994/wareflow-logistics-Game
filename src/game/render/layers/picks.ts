/**
 * Invisible pick proxies for static things (docks, rack slots, staging slots,
 * stalls, chargers, the building, the gate and the ground). They live on a
 * separate layer so the main camera never draws them; the raycaster only
 * sees that layer.
 */
import * as THREE from 'three';
import { BUILDING, FLOOR_Y, INTERIOR, LANES, STALL_XS, STALL_Z, type BuildingBox, type SiteLayout } from '../../layout/siteLayout';
import { PICK_LAYER } from './vehicles';
import { meshesIn } from '../geo';

const pickMat = new THREE.MeshBasicMaterial({ visible: false, side: THREE.DoubleSide });

function proxy(w: number, h: number, d: number, x: number, y: number, z: number, kind: string, id: string, interior = false): THREE.Mesh {
  const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), pickMat);
  m.position.set(x, y, z);
  m.layers.set(PICK_LAYER);
  m.userData.entity = { kind, id };
  m.userData.interior = interior;
  return m;
}

export class StaticPicks {
  readonly group = new THREE.Group();
  slotMesh: THREE.InstancedMesh | null = null;
  slotIds: string[] = [];
  /** The building the proxies were built for (the picker's wall test reads it). */
  building: BuildingBox = BUILDING;
  private signature = '';

  sync(L: SiteLayout): void {
    if (L.signature === this.signature) return;
    this.signature = L.signature;
    this.building = L.building;
    const BUILDING = L.building;
    for (const m of meshesIn(this.group)) m.geometry.dispose();
    this.group.clear();
    for (const d of L.docks) {
      const dir = d.side === 'north' ? -1 : 1;
      this.group.add(proxy(4.6, 5.6, 4.2, d.x, 2.8, d.wallZ + dir * 0.2, 'dock', d.id));
      this.group.add(proxy(4.6, 0.3, 16.5, d.x, 0.15, d.wallZ + dir * 8.6, 'dock', d.id));
    }
    STALL_XS.forEach((x, i) => {
      this.group.add(proxy(3.6, 0.3, STALL_Z.south - STALL_Z.north, x, 0.15, (STALL_Z.north + STALL_Z.south) / 2, 'stall', String(i)));
    });
    for (const c of L.chargers) this.group.add(proxy(3.2, 1.9, 2.2, INTERIOR.chargerX + 0.4, FLOOR_Y + 0.9, c.z, 'charger', c.id, true));
    this.group.add(proxy(BUILDING.x1 - BUILDING.x0, BUILDING.height + 1, BUILDING.z1 - BUILDING.z0, (BUILDING.x0 + BUILDING.x1) / 2, (BUILDING.height + 1) / 2, (BUILDING.z0 + BUILDING.z1) / 2, 'warehouse', 'site'));
    this.group.add(proxy(10, 3, 10, LANES.spine.x + 2, 1.5, LANES.gateZ, 'gate', 'gate'));
    const ground = new THREE.Mesh(new THREE.PlaneGeometry(800, 800), pickMat);
    ground.rotation.x = -Math.PI / 2;
    ground.layers.set(PICK_LAYER);
    ground.userData.entity = { kind: 'ground', id: 'ground' };
    this.group.add(ground);
    // floor of the warehouse interior (for "move here")
    const floor = proxy(BUILDING.x1 - BUILDING.x0 - 1, 0.1, BUILDING.z1 - BUILDING.z0 - 1, (BUILDING.x0 + BUILDING.x1) / 2, FLOOR_Y, (BUILDING.z0 + BUILDING.z1) / 2, 'floor', 'floor', true);
    this.group.add(floor);
    // rack and staging slots
    const ids = Object.keys(L.slots);
    this.slotIds = ids;
    const im = new THREE.InstancedMesh(new THREE.BoxGeometry(1.3, 1.45, 1.3), pickMat, ids.length);
    const m = new THREE.Matrix4();
    ids.forEach((id, i) => {
      const def = L.slots[id]!;
      m.makeTranslation(def.x, def.y + 0.72, def.z);
      im.setMatrixAt(i, m);
    });
    im.layers.set(PICK_LAYER);
    im.userData.interior = true;
    im.computeBoundingSphere();
    this.slotMesh = im;
    this.group.add(im);
  }
}
