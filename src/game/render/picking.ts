/**
 * Picking: what is under a screen point. Rays only test the pick layer
 * (invisible proxies for static things, plus the vehicle, pallet and people
 * meshes). When several things are hit, the most specific wins (a truck over
 * the dock it stands on), then the nearest. Interior things only count while
 * the roof is cut away, and with the roof on the building hides what stands
 * behind it.
 */
import * as THREE from 'three';
import type { EntityKind, EntityRef } from '../../types/game';
import { BUILDING, type BuildingBox } from '../layout/siteLayout';
import { PICK_LAYER, type VehicleLayer } from './layers/vehicles';
import type { PalletLayer } from './layers/pallets';
import type { PeopleLayer } from './layers/people';
import type { StaticPicks } from './layers/picks';

export interface PickResult {
  entity: EntityRef | null;
  /** Special targets: 'ground' outside, 'floor' inside the warehouse. */
  surface: 'ground' | 'floor' | null;
  point: THREE.Vector3 | null;
}

export type ContextHandler = (pick: PickResult, screen: { x: number; y: number }) => void;

/** Lower wins when one ray hits several things. */
const PRIORITY: Record<string, number> = {
  truck: 0,
  tractor: 0,
  staff: 0.5,
  forklift: 1,
  pallet: 2,
  charger: 3,
  slot: 4,
  dock: 5,
  stall: 6,
  gate: 7,
  warehouse: 8,
  floor: 9,
  ground: 10,
};

/** Things in the yard that the building's walls and roof can stand in front of. */
const OUTDOOR = new Set(['truck', 'tractor', 'staff', 'pallet', 'dock', 'stall', 'gate']);

export interface PickSources {
  vehicles: VehicleLayer;
  pallets: PalletLayer;
  people: PeopleLayer;
  picks: StaticPicks;
}

interface Hit {
  kind: string;
  id: string;
  interior: boolean;
}

/** Inside the building's footprint: dock proxies straddle the wall, and those stay pickable from the front. */
const inBuilding = (b: BuildingBox, p: THREE.Vector3) => p.x >= b.x0 && p.x <= b.x1 && p.z >= b.z0 && p.z <= b.z1;
/** The ray went into the building through a dock wall (a face the docks are cut into: the south wall, or the hub's north wall too), not through the roof or another wall. */
const throughDockWall = (b: BuildingBox, hub: boolean, entry: THREE.Vector3) => entry.z >= b.z1 - 1e-3 || (hub && entry.z <= b.z0 + 1e-3);

export class WorldPicker {
  private raycaster = new THREE.Raycaster();
  private ndc = new THREE.Vector2();

  constructor(private src: PickSources) {
    this.raycaster.layers.set(PICK_LAYER);
  }

  /** Pick at a canvas position (pixels) for a viewport of `width` × `height`. */
  pick(camera: THREE.Camera, sx: number, sy: number, width: number, height: number, interior: boolean): PickResult {
    this.ndc.set((sx / width) * 2 - 1, -(sy / height) * 2 + 1);
    this.raycaster.setFromCamera(this.ndc, camera);
    const { vehicles, pallets, people, picks } = this.src;
    const objects: THREE.Object3D[] = [...vehicles.pickables, pallets.pick, people.pick, picks.group];
    const hits = this.raycaster.intersectObjects(objects, true);
    // with the roof on, the building is solid: a truck or dock behind it must not win on priority through the wall
    // (the kind of a hit is only known once identified, so where the ray enters the building is found first)
    let occluder = Infinity;
    let entry: THREE.Vector3 | null = null;
    if (!interior) {
      for (const h of hits) {
        const ent = h.object.userData.entity as { kind: string } | undefined;
        if (ent?.kind === 'warehouse') {
          occluder = h.distance;
          entry = h.point;
          break;
        }
      }
    }
    const bb = this.src.picks.building;
    let best: { entity: EntityRef | null; surface: PickResult['surface']; pri: number; dist: number; point: THREE.Vector3 } | null = null;
    for (const h of hits) {
      const hit = this.identify(h);
      if (!hit) continue;
      if (hit.interior && !interior) continue;
      if (hit.kind === 'slot' && !interior) continue;
      // the half of a dock proxy inside the footprint only counts when the ray came in through the dock wall (the door seen
      // from the yard); from behind or the side the roof or another wall is in front of it
      if (h.distance > occluder && OUTDOOR.has(hit.kind) && !(inBuilding(bb, h.point) && entry && throughDockWall(bb, bb !== BUILDING, entry))) continue;
      // with the roof cut away the open floor is where a forklift is sent; the building only wins where there is no floor (its walls)
      const pri = hit.kind === 'warehouse' && interior ? PRIORITY.floor! + 0.5 : (PRIORITY[hit.kind] ?? 20);
      if (best && (pri > best.pri || (pri === best.pri && h.distance >= best.dist))) continue;
      const surface = hit.kind === 'ground' ? 'ground' : hit.kind === 'floor' ? 'floor' : null;
      best = { entity: surface ? null : { kind: hit.kind as EntityKind, id: hit.id }, surface, pri, dist: h.distance, point: h.point.clone() };
    }
    if (!best) return { entity: null, surface: null, point: null };
    return { entity: best.entity, surface: best.surface, point: best.point };
  }

  /** Which entity a ray hit belongs to (instanced meshes map instance ids to entity ids). */
  private identify(h: THREE.Intersection): Hit | null {
    const { pallets, people, picks } = this.src;
    const inst = h.instanceId;
    if (h.object === people.pick && inst !== undefined) {
      const id = people.ids[inst];
      return id ? { kind: 'staff', id, interior: !!people.indoor[inst] } : null;
    }
    if (h.object === pallets.pick && inst !== undefined) {
      const id = pallets.ids[inst];
      return id ? { kind: 'pallet', id, interior: false } : null;
    }
    if (h.object === picks.slotMesh && inst !== undefined) {
      const id = picks.slotIds[inst];
      return id ? { kind: 'slot', id, interior: true } : null;
    }
    const ent = h.object.userData.entity as { kind: string; id: string } | undefined;
    if (!ent?.kind || !ent.id) return null;
    return { kind: ent.kind, id: ent.id, interior: !!h.object.userData.interior || ent.kind === 'forklift' };
  }
}
