/**
 * The warehouse: raised floor slab, blue clad walls with dock doors, white
 * roof with HVAC units and skylights, and the interior (racks, staging lanes,
 * chargers, cold room, hazard cage, sorter). A site smaller than a
 * distribution centre has only the west end of the building: the rest is clad
 * and roofed in grey, until the site grows into it
 * (layout/siteLayout ownedEdge).
 *
 * Cutaway: walls facing the camera drop to a low sill and the roof lifts away
 * so forklift work inside stays readable. `update()` animates it per frame.
 */
import * as THREE from 'three';
import type { Dock, GameState, Truck } from '../../../types/game';
import { GeoBuilder, claddingMaterial, decalQuads, detailCaster, floorDecalMaterial, groundMaterial, mesh, meshesIn, planarUV, steelMaterial, uploadIfChanged, vertexColorMaterial } from '../geo';
import { mouths } from '../../pathfinding/navGraph';
import { P, shade } from '../palette';
import { ContactShadows } from '../contactShadows';
import { glowingMaterial, lightPools, litMaterial, type LitMaterial } from '../nightLights';
import {
  AISLE_XS,
  BUILDING,
  DOCK_XS,
  DOOR_HEIGHT,
  DOOR_WIDTH,
  FLOOR_Y,
  HUB,
  INTERIOR,
  NORTH_DOCK_XS,
  rackFacesOf,
  type DockDef,
  type SiteLayout,
} from '../../layout/siteLayout';
import { concreteTexture, dockModePlate, dockPlate, doorSlats, doorTracksTexture, floorNumber, floorText, floorToneTexture, floorWearTexture, wallSign } from '../textures';
import { BREAK_TABLE, WALK, breakAreaOf, breakDx, staffDoor, walkGraph } from '../../layout/walkways';
import { floorClear } from '../floorClear';
import { siteDef, type SiteDef } from '../../config/sites';
import { PALLET_TOP, carton, loadInto, pallet } from '../models/cargo';
import { DOCK_GEAR, dockPose, rearGapAt } from '../dockPose';
import { TRUCK_SPECS } from '../../config/vehicles';

type Side = 'N' | 'S' | 'E' | 'W';
const NORMALS: Record<Side, [number, number]> = { N: [0, -1], S: [0, 1], E: [1, 0], W: [-1, 0] };
const H = BUILDING.height;
const CUT_H = FLOOR_Y + 0.9;
const T = BUILDING.wall;
/**
 * The white coping along the top of the walls. The cladding stops halfway up inside it, and the dark plinth
 * just under the floor slab's top: two faces in one plane fight over every pixel, and the winner changes as
 * the view moves, which flickers (the wall tops show once the roof lifts away).
 */
const COPING = 0.32;
const WALL_TOP = H - COPING / 2;
const PLINTH = FLOOR_Y - 0.01;
/**
 * The charcoal base band round the cladding, a little proud of it and up past the floor (in a dock door's
 * opening the plinth stays under the floor's top instead), and WareFlow's blue fascia stripe just under the
 * coping. The profile ribs run between the two.
 */
const BAND = FLOOR_Y + 0.5;
const STRIPE = 0.3;
const STRIPE_Y = H - COPING - STRIPE;
const RIB_TOP = STRIPE_Y - 0.06;

interface WallSide {
  side: Side;
  solid: THREE.Group;
  details: THREE.Group;
  cut: number;
}

/** A charger's screen: lit while a forklift charges there, with its battery filling up the bar; dark while it is free. */
interface ChargerScreen {
  chargerId: string;
  screenMat: THREE.MeshBasicMaterial;
  fill: THREE.Mesh;
  fillMat: THREE.MeshBasicMaterial;
}

/** The charger screen's colours: charging, and free. */
const SCREEN = { charging: '#1fbf72', free: '#2c3a44', fill: '#e9fff3' };
/** The battery bar on a charger's screen: its height and its foot (above the floor). */
const FILL = { h: 0.26, foot: 1.02 };

interface DoorParts {
  dockId: string;
  door: THREE.Mesh;
  light: THREE.Mesh;
  lightMat: THREE.MeshBasicMaterial;
  /** The driver's signal on the bollard by the door: the same colour, on the apron, so it stays when the wall is cut away. */
  signal: THREE.Mesh;
  signalMat: THREE.MeshBasicMaterial;
  open: number;
}

/**
 * The pit each dock door's leveller works in: a little wider and longer than the deck (render/dockPose.ts DOCK_GEAR),
 * as deep as a deck can drop at its front (the slab and the floor are built round it).
 */
const PIT = { w: DOCK_GEAR.deck.w + 0.06, l: DOCK_GEAR.deck.d + 0.035, d: 0.45 };

/** The stretches of [a, b] between holes `w` wide centred at `xs` (sorted). */
function gapsBetween(a: number, b: number, xs: number[], w: number): [number, number][] {
  const out: [number, number][] = [];
  let cur = a;
  for (const x of xs) {
    if (x - w / 2 > cur) out.push([cur, x - w / 2]);
    cur = Math.max(cur, x + w / 2);
  }
  if (b > cur) out.push([cur, b]);
  return out;
}

/** The shelter's curtains round a door's opening: rest positions and sizes (the trailer presses them aside). */
const CURTAIN = { outer: DOOR_WIDTH / 2 + 0.095, inner: 1.2, foot: FLOOR_Y + 0.2, top: FLOOR_Y + DOOR_HEIGHT - 0.2, head: FLOOR_Y + DOOR_HEIGHT + 0.25, headDrop: 1.35, flap: 0.32 };

/**
 * A dock door's moving machinery (render/dockPose.ts gives its pose from the simulation). Each part is a pivot posed
 * every frame; what is drawn is one instanced mesh per part for every door at once (DockGearDraw), so five doors cost
 * the draw calls of one (measured on the Intel: post-v1.16 K3).
 */
interface DockGear {
  dockId: string;
  x: number;
  /** The wall the door is in, and which way its yard lies from it (+1 south, -1 the hub's north yard). */
  wallZ: number;
  dir: 1 | -1;
  /** The deck, pivoting at its back edge, and the lip at its front edge (a child of the deck). */
  deck: THREE.Group;
  lip: THREE.Group;
  /** The bay lamp's arm on its post, and its lens (a child of the arm); the pool of light it throws (after dark). */
  arm: THREE.Group;
  lens: THREE.Object3D;
  lit: boolean;
  pool: THREE.Mesh;
  /** The shelter's side curtains west and east (anchored at their outer edge), the flaps they fold into along a trailer's sides, and the head curtain (anchored at its top). */
  sides: THREE.Object3D[];
  flaps: THREE.Object3D[];
  head: THREE.Object3D | null;
}

/** The dock gear as drawn: an instanced mesh per part, an instance per door in the gear's order (two flaps a door). */
interface DockGearDraw {
  deck: THREE.InstancedMesh;
  lip: THREE.InstancedMesh;
  arm: THREE.InstancedMesh;
  lens: THREE.InstancedMesh;
  /** The curtains, on the dock wall's details (null until the wall is built). */
  sides: [THREE.InstancedMesh, THREE.InstancedMesh] | null;
  flap: THREE.InstancedMesh | null;
  head: THREE.InstancedMesh | null;
}

/** An instanced mesh of `n` dock-gear parts, posed every frame (never culled: the instances move). */
function gearInstances(geo: THREE.BufferGeometry, material: THREE.Material, n: number, shadows: 'both' | 'cast' | 'none', name: string): THREE.InstancedMesh {
  const im = new THREE.InstancedMesh(geo, material, n);
  im.name = name;
  if (shadows !== 'none') detailCaster(im);
  im.receiveShadow = shadows === 'both';
  im.frustumCulled = false;
  // tests/coplanar.test.ts checks these instances against the floor and the wall as it does a plain mesh's faces
  im.userData.coplanarCheck = true;
  return im;
}

/** An instance drawn at no size (a flap folded away). */
const HIDDEN = new THREE.Matrix4().makeScale(0, 0, 0);

/** The lamp's lens: lit warm white over the threshold, dark grey glass while folded. */
const LENS = { lit: '#fff3d1', off: '#59606b' };

/**
 * Where the dispatch office stands: by the sort lanes in the classic east hall; at the hub in the free floor east of
 * the loading doors (by the bank it stood under the last chutes), overlooking the doors as a transport office does.
 */
function dispatchOffice(L: SiteLayout): { x: number; z: number } {
  return L.hub ? { x: 6.5, z: -18.4 } : { x: 0.1, z: -32.2 };
}

/** A dock's status light: green free, amber with a truck on its way to it, red with a truck at it or shut for a fault. */
export function dockLightColor(d: Pick<Dock, 'status'>): string {
  return d.status === 'available' ? '#1f9d62' : d.status === 'reserved' ? '#f0a020' : '#e0483e';
}

/** Where a door's bollard signal stands: on the bollard east of the door, which the default view sees past a truck at it. */
export const SIGNAL = { dx: DOOR_WIDTH / 2 + 0.95, dz: 0.75, housingY: 1.2, lampY: 1.42, lampR: 0.21 };

export class WarehouseLayer {
  readonly group = new THREE.Group();
  private signature = '';
  private site: SiteDef = siteDef('southfield');
  /** Where the company's part of the building ends (x); the building's east end when it has all of it. */
  private edge: number = BUILDING.x1;
  private walls: WallSide[] = [];
  private roof = new THREE.Group();
  private roofMat = litMaterial({ vertexColors: true, transparent: false }, { roughness: 0.62, metalness: 0.18 });
  /**
   * The roof while it lifts away and fades: the same surface, see-through. A material of its own rather than the roof's
   * switched to transparent, so lifting the roof never makes WebGL build a new program mid-frame (it is built ahead:
   * warmObjects); it was the one-off 50 ms stall on the Operations view's first press.
   */
  private roofFadeMat = litMaterial({ vertexColors: true, transparent: true }, { roughness: 0.62, metalness: 0.18 });
  private roofMesh: THREE.Mesh | null = null;
  private doors: DoorParts[] = [];
  private chargerScreens: ChargerScreen[] = [];
  private gear: DockGear[] = [];
  private roofCut = 0;

  /** How far the roof is lifted away right now (0 on, 1 off), easing as the cutaway does: the sound goes inside with it. */
  get roofLifted(): number {
    return this.roofCut;
  }
  private interior = new THREE.Group();
  private doorMat: LitMaterial;

  constructor() {
    this.group.name = 'warehouse';
    const slats = doorSlats();
    this.doorMat = litMaterial({ map: slats, color: P.doorSlat }, { roughness: 0.5, metalness: 0.25 });
  }

  /** Rebuild when the layout, the site (its signs) or how much of the building it has changes. */
  sync(L: SiteLayout, siteId: string, edge: number = BUILDING.x1): void {
    const key = `${siteId}:${L.signature}:${edge.toFixed(1)}`;
    if (key === this.signature) return;
    this.signature = key;
    this.site = siteDef(siteId);
    this.edge = edge;
    this.dispose();
    this.build(L);
  }

  private dispose(): void {
    for (const o of meshesIn(this.group)) {
      o.geometry.dispose();
      // signs, plates, lights and floor numbers get their own materials per build
      const m = o.material;
      if ((m instanceof THREE.MeshBasicMaterial || m instanceof THREE.MeshLambertMaterial || m instanceof THREE.MeshStandardMaterial) && !m.userData.shared && m !== this.roofMat && m !== this.roofFadeMat && m !== this.doorMat) {
        m.map?.dispose();
        m.dispose();
      }
    }
    this.group.clear();
    this.walls = [];
    this.doors = [];
    this.chargerScreens = [];
    this.gear = [];
    this.gearDraw = null;
    this.curtainGeo = null;
    this.roof = new THREE.Group();
    this.roof.name = 'roof';
    this.interior = new THREE.Group();
    this.interior.name = 'interior';
  }

  private build(L: SiteLayout): void {
    const { x0, x1, z0, z1 } = L.building;
    const southDocks = L.docks.filter((d) => d.side === 'south');
    const northDocks = L.docks.filter((d) => d.side === 'north');
    const built = new Set(southDocks.map((d) => d.number - 1));
    const builtNorth = new Set(northDocks.map((d) => d.number - 1));
    const door = staffDoor(L).in;
    const bdx = breakDx(L);

    // --- slab & floor ---------------------------------------------------------------
    // the slab, with a pit inside each dock door for its leveller (the deck moves in it: render/dockPose.ts); at the
    // hub the inbound doors in the north wall have theirs too
    const pitXs = [...built].map((i) => DOCK_XS[i]!).sort((a, b) => a - b);
    const pitXsN = [...builtNorth].map((i) => NORTH_DOCK_XS[i]!).sort((a, b) => a - b);
    const zPit = z1 - PIT.l;
    const zPitN = pitXsN.length ? z0 + PIT.l : z0;
    // Side by side, never one on another: a block's top hidden under another's is still drawn first (one mesh draws in
    // order), and over the whole building that buried layer cost the Intel about 6 % with the roof lifted (post-v1.16 K3)
    const slab = new GeoBuilder();
    slab.block(x1 - x0, FLOOR_Y, zPit - zPitN, (x0 + x1) / 2, 0, (zPitN + zPit) / 2, P.slab, { ao: 0.8 });
    for (const [a, b] of gapsBetween(x0, x1, pitXs, PIT.w)) slab.block(b - a, FLOOR_Y, PIT.l, (a + b) / 2, 0, (zPit + z1) / 2, P.slab, { ao: 0.8 });
    for (const dx of pitXs) slab.block(PIT.w, FLOOR_Y - PIT.d, PIT.l, dx, 0, (zPit + z1) / 2, P.slab, { ao: 0.8 });
    if (pitXsN.length) {
      for (const [a, b] of gapsBetween(x0, x1, pitXsN, PIT.w)) slab.block(b - a, FLOOR_Y, PIT.l, (a + b) / 2, 0, (z0 + zPitN) / 2, P.slab, { ao: 0.8 });
      for (const dx of pitXsN) slab.block(PIT.w, FLOOR_Y - PIT.d, PIT.l, dx, 0, (z0 + zPitN) / 2, P.slab, { ao: 0.8 });
    }
    // the floor: polished concrete in larger slabs than the yard, round the pits
    const floor = new GeoBuilder();
    const fx0 = x0 + 0.4;
    const fx1 = x1 - 0.4;
    const fz0 = pitXsN.length ? zPitN : z0 + 0.4;
    floor.flat(fx1 - fx0, zPit - fz0, (fx0 + fx1) / 2, FLOOR_Y + 0.005, (fz0 + zPit) / 2, P.floor);
    for (const [a, b] of gapsBetween(fx0, fx1, pitXs, PIT.w)) floor.flat(b - a, z1 - 0.4 - zPit, (a + b) / 2, FLOOR_Y + 0.005, (zPit + z1 - 0.4) / 2, P.floor);
    if (pitXsN.length) for (const [a, b] of gapsBetween(fx0, fx1, pitXsN, PIT.w)) floor.flat(b - a, zPitN - (z0 + 0.4), (a + b) / 2, FLOOR_Y + 0.005, (z0 + 0.4 + zPitN) / 2, P.floor);
    this.group.add(mesh(planarUV(floor.build(), 14), groundMaterial(concreteTexture()), 'receive'));
    this.floorDetail(L, x0, x1, z0, z1);
    // dock face: rubber bumpers on steel plates either side of each door; each pit lined dark
    const dockFace = (dx: number, zW: number, dir: number) => {
      for (const s of [-1, 1]) {
        slab.box(0.46, 0.62, 0.02, dx + s * 1.35, 0.8, zW + dir * 0.01, '#7d858e');
        slab.block(0.34, 0.5, 0.28, dx + s * 1.35, 0.55, zW + dir * 0.16, P.bumper);
        for (const y of [0.68, 0.8, 0.92]) slab.box(0.36, 0.018, 0.29, dx + s * 1.35, y, zW + dir * 0.16, '#2c3037');
      }
      const pw = PIT.w;
      const pitMid = zW - dir * (PIT.l / 2);
      slab.flat(pw - 0.02, PIT.l - 0.02, dx, FLOOR_Y - PIT.d + 0.004, pitMid, '#3b4047');
      slab.box(pw - 0.02, PIT.d - 0.02, 0.008, dx, FLOOR_Y - PIT.d / 2, zW - dir * (PIT.l - 0.005), '#4a5058');
      for (const s of [-1, 1]) slab.box(0.008, PIT.d - 0.02, PIT.l - 0.02, dx + s * (pw / 2 - 0.005), FLOOR_Y - PIT.d / 2, pitMid, '#4a5058');
    };
    for (const dx of pitXs) dockFace(dx, z1, 1);
    for (const dx of pitXsN) dockFace(dx, z0, -1);
    this.group.add(mesh(slab.build(), undefined, 'receive'));
    this.buildDockGear(L);

    // --- interior floor paint -----------------------------------------------------------
    // (the wear and tone decals lie between the floor and the paint: the lines stay clean over them)
    const paint = new GeoBuilder();
    const y = FLOOR_Y + 0.02;
    // where lines of different colours cross, one lies over the other rather than in the same plane (which
    // flickers as the view moves): the yellow lines lowest, coloured ones over them, white on top
    const yOf = (color: string) => y + (color === P.floorLine ? 0 : color === '#ffffff' ? 0.003 : 0.0015);
    const cz = INTERIOR.crossZ;
    paint.line(x0 + 0.6, cz + 2.1, x1 - 0.6, cz + 2.1, 0.12, yOf(P.floorLine), P.floorLine);
    paint.line(x0 + 0.6, cz - 2.1, x1 - 0.6, cz - 2.1, 0.12, yOf(P.floorLine), P.floorLine);
    paint.dashed(x0 + 1, cz, x1 - 1, cz, 0.08, yOf('#ffffff'), '#ffffff', 1.2, 1.2);
    for (const d of L.docks) {
      // (the paint stops short of the leveller's pit: the deck moves, the paint does not)
      const dir = d.side === 'north' ? -1 : 1;
      const pitEdge = d.wallZ - dir * (PIT.l + 0.08);
      if (this.conveyors.includes(d.id)) {
        // a conveyor dock: the line runs up the lane, fenced off in yellow (no forklift goes in), the crew's walkway
        // beside it; at an inbound door in the north wall only as far as the line climbs away
        const laneEnd = d.side === 'north' ? d.wallZ + 8.6 : cz + 2.4;
        paint.outline(d.x - 0.75, Math.min(laneEnd, pitEdge), d.x + 0.75, Math.max(laneEnd, pitEdge), 0.1, yOf(P.floorLine), P.floorLine);
        for (let k = 0; k < 9; k++) {
          const zz = pitEdge - dir * (0.25 + k * 0.8);
          if (dir > 0 ? zz - 0.5 < laneEnd + 0.2 : zz + 0.5 > laneEnd - 0.2) break;
          paint.line(d.x - 0.65, zz, d.x + 0.65, zz - dir * 0.5, 0.1, yOf(P.floorLine), P.floorLine);
        }
        continue;
      }
      // staging lanes either side of the dock path
      for (const s of [-1, 1]) {
        const sx = d.x + s * INTERIOR.stageDx;
        paint.outline(sx - 0.75, INTERIOR.stageRows[3]! - 0.75, sx + 0.75, INTERIOR.stageRows[0]! + 0.75, 0.07, yOf(P.floorWhite), P.floorWhite);
      }
      paint.line(d.x, pitEdge, d.x, cz + 2.1, 0.06, yOf('#aeb3b8'), '#aeb3b8');
    }
    // charging bay
    const cbx0 = BUILDING.x0 + 0.4;
    const cbx1 = INTERIOR.chargerLaneX - 0.7;
    paint.flat(cbx1 - cbx0, 8.4, (cbx0 + cbx1) / 2, y - 0.004, -30.2, P.walkway);
    for (const zc of INTERIOR.chargerZs) paint.outline(cbx0 + 0.3, zc - 1.0, cbx1, zc + 1.0, 0.07, yOf('#1f9d62'), '#1f9d62');
    // idle parking
    for (const p of L.parkSpots) paint.outline(p.x - 0.75, p.z - 1.4, p.x + 0.75, p.z + 1.4, 0.06, yOf('#ffffff'), '#ffffff');
    // rack zone outline (the hub's holding rows run deeper)
    const faces = rackFacesOf(L.hub, L.rackFaces);
    const rackEndX = Math.max(...faces.map((f) => f.x)) + 0.8;
    const rackStartX = L.hub ? Math.min(...faces.map((f) => f.x)) - 0.8 : x0 + 0.5;
    const rackBays = L.hub ? HUB.rowBays : INTERIOR.rackBays;
    paint.outline(rackStartX, rackBays[rackBays.length - 1]! - 1.2, rackEndX, rackBays[0]! + 1.1, 0.1, yOf(P.floorLine), P.floorLine);
    // the hub's holding rows: a white box on the floor for each cage position, a dashed centre line down each aisle
    if (L.hub) {
      for (const id of L.rackSlotIds) {
        const sl = L.slots[id]!;
        paint.outline(sl.x - 0.62, sl.z - 0.72, sl.x + 0.62, sl.z + 0.72, 0.06, yOf(P.floorWhite), P.floorWhite);
      }
      for (const a of [...new Set(faces.map((f) => f.aisle))]) {
        paint.dashed(AISLE_XS[a]!, cz + 2.4, AISLE_XS[a]!, rackBays[rackBays.length - 1]!, 0.07, yOf('#ffffff'), '#ffffff', 0.9, 0.9);
      }
    }
    // hazard hatch
    const hzx0 = BUILDING.x0 + 0.4;
    const hzx1 = INTERIOR.chargerLaneX - 0.9;
    paint.flat(hzx1 - hzx0, 7.4, (hzx0 + hzx1) / 2, y - 0.004, -41.8, '#efe2b0');
    // east hall work zones: the sorting area once built (its lanes, spur and sort positions), else the packing zone; the dispatch office
    if (L.sort) {
      const sort = L.sort;
      for (const lane of sort.lanes) {
        const sx0 = lane.spurX - 0.9;
        const last = lane.bayXs[lane.bayXs.length - 1]!;
        const sx1 = last + 0.9;
        // (at the hub a little lower than the repack bench's floor, which it meets: in one plane the two would flicker)
        paint.flat(sx1 - sx0, sort.slotZ.north - sort.slotZ.south + 1.4, (sx0 + sx1) / 2, y - (L.hub ? 0.0038 : 0.003), sort.laneZ, '#d3d9df');
        paint.outline(sx0, sort.slotZ.south - 0.7, sx1, sort.slotZ.north + 0.7, 0.08, yOf(P.wallBlue), P.wallBlue);
        // (the hub's chute bank is the sorters' ground: no forklift lane into it)
        if (!L.hub) {
          paint.dashed(lane.spurX, cz + 2.4, lane.spurX, sort.laneZ, 0.07, yOf('#ffffff'), '#ffffff', 0.9, 0.9);
          paint.dashed(lane.spurX, sort.laneZ, sx1 - 0.6, sort.laneZ, 0.07, yOf('#ffffff'), '#ffffff', 0.9, 0.9);
        }
      }
      for (const id of L.sortSlotIds) {
        const sl = L.slots[id]!;
        paint.outline(sl.x - 0.75, sl.z - 0.65, sl.x + 0.75, sl.z + 0.65, 0.07, yOf(P.floorLine), P.floorLine);
      }
      // where the sorters stand, along the north edge
      for (const st of L.sortStands) paint.flat(0.9, 0.7, st.x, y - 0.002, st.z, P.walkway);
      // the repack bench: its two positions on from the second lane, painted amber, and the sorter's stand
      if (L.repack && L.repackSlotIds.length) {
        const rs = L.repackSlotIds.map((id) => L.slots[id]!);
        const rx0 = Math.min(...rs.map((r) => r.x)) - 0.95;
        const rx1 = Math.max(...rs.map((r) => r.x)) + 0.95;
        paint.flat(rx1 - rx0, 2.9, (rx0 + rx1) / 2, y - 0.003, rs[0]!.z - 0.1, '#e8dcc0');
        // (between the coloured lines and the white ones: it crosses the sort lane's blue outline)
        paint.outline(rx0, rs[0]!.z - 1.5, rx1, rs[0]!.z + 1.3, 0.08, y + 0.0022, '#c9a01c');
        for (const r of rs) paint.outline(r.x - 0.75, r.z - 0.65, r.x + 0.75, r.z + 0.65, 0.07, yOf(P.floorLine), P.floorLine);
        if (!L.hub) paint.dashed(rs[0]!.x - 1.6, sort.laneZ, rs[rs.length - 1]!.x + 0.3, sort.laneZ, 0.07, yOf('#ffffff'), '#ffffff', 0.9, 0.9);
        paint.flat(0.9, 0.7, L.repack.stand.x, y - 0.002, L.repack.stand.z, P.walkway);
      }
    } else paint.outline(-14.9, -34.3, -6.9, -29.6, 0.08, yOf(P.floorLine), P.floorLine);
    // the holding strip (hub): a spur off the cross aisle and a lane east with the positions either side, in blue
    if (L.hold) {
      const hd = L.hold;
      const hx0 = hd.spurX - 0.9;
      const hx1 = hd.bayXs[hd.bayXs.length - 1]! + 0.9;
      paint.flat(hx1 - hx0, hd.slotZ.south - hd.slotZ.north + 1.4, (hx0 + hx1) / 2, y - 0.003, hd.laneZ, '#d6dde6');
      paint.outline(hx0, hd.slotZ.north - 0.7, hx1, hd.slotZ.south + 0.7, 0.08, yOf('#2554e8'), '#2554e8');
      paint.dashed(hd.spurX, cz - 2.4, hd.spurX, hd.laneZ, 0.07, yOf('#ffffff'), '#ffffff', 0.9, 0.9);
      paint.dashed(hd.spurX, hd.laneZ, hx1 - 0.6, hd.laneZ, 0.07, yOf('#ffffff'), '#ffffff', 0.9, 0.9);
      for (const id of L.holdSlotIds) {
        const sl = L.slots[id]!;
        paint.outline(sl.x - 0.75, sl.z - 0.65, sl.x + 0.75, sl.z + 0.65, 0.07, yOf(P.floorWhite), P.floorWhite);
      }
    }
    // the dispatch office's outline (by the sort lanes in the classic east hall; east of the repack bench at the hub)
    {
      const o = dispatchOffice(L);
      paint.outline(o.x - 3.5, o.z - 2.1, o.x + 1.5, o.z + 2.6, 0.08, yOf(P.floorLine), P.floorLine);
    }
    if (L.cold) paint.dashed(L.cold.door.x, cz - 2.4, L.cold.door.x, L.cold.door.z + 0.6, 0.07, yOf('#ffffff'), '#ffffff', 0.9, 0.9);
    for (let k = 0; k < 7; k++) paint.line(hzx0 + 0.2, -45.3 + k * 1.1, hzx1 - 0.2, -44.5 + k * 1.1, 0.12, yOf('#f2c230'), '#f2c230');
    for (let k = 0; k < 7; k++) paint.line(hzx0 + 0.2, -45.3 + k * 1.1, hzx1 - 0.2, -44.5 + k * 1.1, 0.12, yOf('#f2c230'), '#f2c230');
    // pedestrian walkways (green, white edges) and the break area by the staff door
    {
      const wz = WALK.corridorZ;
      const g = walkGraph(L);
      const xs = Object.entries(g.nodes)
        .filter(([id]) => id.startsWith('c:'))
        .map(([, n]) => n.x);
      const wx0 = Math.min(...xs);
      const wx1 = door.x + 0.4;
      const walkway = (ax: number, az: number, bx: number, bz: number, w = 0.8) => {
        const horiz = Math.abs(az - bz) < 1e-3;
        const len = horiz ? Math.abs(bx - ax) : Math.abs(bz - az);
        paint.flat(horiz ? len : w, horiz ? w : len, (ax + bx) / 2, y - 0.002, (az + bz) / 2, P.walkway);
        const o = w / 2;
        if (horiz) {
          paint.line(ax, az - o, bx, bz - o, 0.06, yOf('#ffffff'), '#ffffff');
          paint.line(ax, az + o, bx, bz + o, 0.06, yOf('#ffffff'), '#ffffff');
        } else {
          paint.line(ax - o, az, bx - o, bz, 0.06, yOf('#ffffff'), '#ffffff');
          paint.line(ax + o, az, bx + o, bz, 0.06, yOf('#ffffff'), '#ffffff');
        }
      };
      walkway(wx0, wz, wx1, wz);
      walkway(door.x, door.z, door.x, wz);
      for (const d of southDocks) walkway(d.x + 4, wz, d.x + 4, WALK.checkerZ - 0.2, 0.7);
      // the hub: up the east wall to the corridor behind the inbound doors, and along it to each door's checker spot
      if (northDocks.length) {
        const ex = x1 - WALK.eastWalkDx;
        const nz = z0 + WALK.northCorridorDz;
        const westmost = Math.min(...northDocks.map((d) => d.x + 4));
        walkway(ex, wz, ex, nz);
        walkway(westmost, nz, ex + 0.4, nz);
        for (const d of northDocks) walkway(d.x + 4, nz, d.x + 4, d.wallZ + 1.1, 0.7);
      }
      // zebra crossings over the main aisle to the forklift parking row
      for (const p of L.parkSpots) {
        const x = Math.min(p.x + 1.25, door.x);
        for (let k = 0; k < 4; k++) paint.flat(0.9, 0.32, x, y - 0.001, cz + 0.95 - k * 0.65, '#ffffff');
      }
      // break area floor
      const ba = breakAreaOf(L);
      paint.flat(ba.x1 - ba.x0, ba.z1 - ba.z0, (ba.x0 + ba.x1) / 2, y - 0.003, (ba.z0 + ba.z1) / 2, '#d4d9de');
      paint.outline(ba.x0, ba.z0, ba.x1, ba.z1, 0.07, yOf(P.wallBlue), P.wallBlue);
    }
    const paintMesh = mesh(paint.build(), undefined, 'receive');
    this.interior.add(paintMesh);

    // painted dock numbers inside, and what each door is for (as a hub paints its floor): INBOUND at a conveyor door,
    // OUTBOUND at a door that loads orders only; SORTATION across the sorting area
    const floorWord = (text: string, color: string, x: number, z: number, w = 4.0) => {
      const m = new THREE.Mesh(new THREE.PlaneGeometry(w, w / 4), litMaterial({ map: floorText(text, color), transparent: true, depthWrite: false }));
      m.rotation.x = -Math.PI / 2;
      m.position.set(x, FLOOR_Y + 0.03, z);
      this.interior.add(m);
    };
    for (const d of L.docks) {
      const north = d.side === 'north';
      const m = new THREE.Mesh(new THREE.PlaneGeometry(1.4, 1.4), litMaterial({ map: floorNumber(String(d.number), P.floorWhite), transparent: true, depthWrite: false }));
      m.rotation.x = -Math.PI / 2;
      m.position.set(d.x, FLOOR_Y + 0.03, north ? d.wallZ + 8.2 : -22.2);
      this.interior.add(m);
      if (this.conveyors.includes(d.id)) floorWord('INBOUND', '#1f9d62', d.x, north ? d.wallZ + 6.5 : -20.5, 2.8);
      else if (this.outbound.includes(d.id)) floorWord('OUTBOUND', '#3864f0', d.x, -20.5, 2.8);
    }
    if (L.sort) for (const lane of L.sort.lanes) floorWord('SORTATION', '#3864f0', (lane.spurX + lane.bayXs[lane.bayXs.length - 1]!) / 2 + 0.6, L.sort.laneZ + 0.02, 3.6);
    if (L.hold) floorWord('HOLDING', '#2554e8', (L.hold.spurX + L.hold.bayXs[L.hold.bayXs.length - 1]!) / 2 + 0.6, L.hold.laneZ + 0.02, 3.6);
    // the hub's holding rows: named across their mouths
    if (L.hub && L.rackFaces > 0) {
      const rows = rackFacesOf(true, L.rackFaces);
      floorWord('HOLDING', '#2554e8', (Math.min(...rows.map((f) => f.x)) + Math.max(...rows.map((f) => f.x))) / 2, HUB.rowBays[0]! + 2.45, 3.2);
    }
    if (L.repack) floorWord('REPACK', '#c9a01c', L.repack.stand.x, L.sort!.laneZ - 1.1, 2.2);
    // each rack aisle's name painted in its mouth, as the forklifts and the Performance page call it
    const aisles = [...new Set(rackFacesOf(L.hub, L.rackFaces).map((f) => f.aisle))];
    const mouthZ = INTERIOR.rackBays[0]! + INTERIOR.bayLength / 2 - 0.55;
    for (const a of aisles) floorWord(`AISLE ${a + 1}`, '#c9a01c', AISLE_XS[a]!, mouthZ, 2.2);
    // after dark: pools of light under the high-bay lamps (down the aisles, along the cross aisle, over the staging
    // lanes, the sort benches, the chargers and the break area), drawn only at night (nightLights.ts)
    const lamps: { x: number; z: number; r: number; y: number }[] = [];
    const ly = FLOOR_Y + 0.04;
    for (const a of aisles) for (const z of [-30.2, -36.6, -42.6]) lamps.push({ x: AISLE_XS[a]!, z, r: 3.4, y: ly });
    for (let x = x0 + 5; x < Math.min(this.edge, x1) - 3; x += 8) lamps.push({ x, z: INTERIOR.crossZ, r: 3.8, y: ly });
    for (const d of L.docks) lamps.push({ x: d.x, z: d.side === 'north' ? d.wallZ + 4.2 : INTERIOR.stageRows[1]! - 0.6, r: 3.6, y: ly });
    if (L.sort) for (const lane of L.sort.lanes) for (const bx of [lane.bayXs[0]!, lane.bayXs[lane.bayXs.length - 1]!]) lamps.push({ x: bx, z: L.sort.laneZ + 0.8, r: 2.8, y: ly });
    if (L.hold) for (const bx of [L.hold.bayXs[1]!, L.hold.bayXs[L.hold.bayXs.length - 2]!]) lamps.push({ x: bx, z: L.hold.laneZ, r: 2.8, y: ly });
    for (const zc of INTERIOR.chargerZs) lamps.push({ x: INTERIOR.chargerX + 0.6, z: zc, r: 2.2, y: ly });
    // the hub's longer hall: down the whole chute bank, the far end of the holding rows, the corridor behind the
    // inbound doors, the empty cage park and the dispatch office
    if (L.hub && L.sort) {
      const bays = L.sort.lanes[0]!.bayXs;
      for (let k = 1; k < bays.length - 1; k += 2) lamps.push({ x: (bays[k]! + bays[k + 1]!) / 2, z: L.sort.slotZ.north + 0.4, r: 2.6, y: ly });
      for (const a of aisles) lamps.push({ x: AISLE_XS[a]!, z: -48.6, r: 3.4, y: ly });
      for (let x = -10; x <= x1 - 4; x += 9) lamps.push({ x, z: z0 + WALK.northCorridorDz, r: 3.2, y: ly });
      lamps.push({ x: 24, z: -31, r: 3.6, y: ly });
      const o = dispatchOffice(L);
      lamps.push({ x: o.x - 1, z: o.z, r: 3.2, y: ly });
    }
    lamps.push({ x: BREAK_TABLE.x + bdx, z: BREAK_TABLE.z, r: 2.6, y: ly });
    const highBay = lightPools(lamps);
    highBay.name = 'high-bay-light';
    this.interior.add(highBay);

    // --- contact shadows on the floor -------------------------------------------------------
    const contact = new ContactShadows();
    const cy = FLOOR_Y + 0.03;
    const ix0 = x0 + T / 2;
    const ix1 = x1 - T / 2;
    const iz0 = z0 + T / 2;
    const iz1 = z1 - T / 2;
    contact.edge(ix0, iz0, ix1, iz0, 0, 1, 1.6, 0.22, cy);
    contact.edge(ix0, iz1, ix1, iz1, 0, -1, 1.6, 0.22, cy);
    contact.edge(ix0, iz0, ix0, iz1, 1, 0, 1.6, 0.22, cy);
    contact.edge(ix1, iz0, ix1, iz1, -1, 0, 1.6, 0.22, cy);

    // --- racks ------------------------------------------------------------------------------
    const rack = new GeoBuilder();
    const bays = INTERIOR.rackBays;
    const bayHalf = INTERIOR.bayLength / 2;
    const zFront = bays[0]! + bayHalf;
    const zBack = bays[bays.length - 1]! - bayHalf;
    const topY = FLOOR_Y + INTERIOR.rackLevels[INTERIOR.rackLevels.length - 1]! + 1.45;
    // (the hub's holding rows are cages on the floor: painted positions, no frames)
    for (let f = 0; f < (L.hub ? 0 : L.rackFaces); f++) {
      const face = rackFacesOf(false, L.rackFaces)[f]!;
      const depth = INTERIOR.rackDepth;
      const xs = [face.x - depth / 2 + 0.05, face.x + depth / 2 - 0.05];
      for (let k = 0; k <= bays.length; k++) {
        const z = zFront - k * INTERIOR.bayLength;
        // the uprights stand a little proud of the top beams (level with them, their tops would flicker), each on a
        // footplate, braced to each other across the rack's depth by a zig-zag of struts (the frame's lacing)
        for (const x of xs) {
          rack.block(0.08, topY - FLOOR_Y + 0.04, 0.08, x, FLOOR_Y, z, P.rackUpright);
          rack.block(0.16, 0.027, 0.14, x, FLOOR_Y, z, P.rackUpright); // over the floor paint, not in its plane
        }
        rack.box(0.05, 0.05, depth - 0.1, face.x, FLOOR_Y + 0.6, z, P.rackUpright, { ry: Math.PI / 2 });
        const span = xs[1]! - xs[0]!;
        const y0 = FLOOR_Y + 0.25;
        const rise = (topY - 0.25 - y0) / 3;
        for (let s = 0; s < 3; s++) {
          const ya = y0 + s * rise;
          const left = s % 2 === 0;
          const len = Math.hypot(span, rise);
          rack.box(len - 0.02, 0.03, 0.03, face.x, ya + rise / 2, z, P.rackUpright, { rz: (left ? 1 : -1) * Math.atan2(rise, span) });
        }
      }
      for (const ly of INTERIOR.rackLevels.slice(1)) {
        for (const x of xs) rack.box(0.07, 0.14, zFront - zBack, x, FLOOR_Y + ly - 0.08, (zFront + zBack) / 2, P.rackBeam);
        rack.box(depth - 0.12, 0.03, zFront - zBack - 0.04, face.x, FLOOR_Y + ly - 0.02, (zFront + zBack) / 2, P.rackDeck); // ends inside the beams' ends
      }
      for (const x of xs) rack.box(0.07, 0.12, zFront - zBack, x, topY - 0.06, (zFront + zBack) / 2, P.rackBeam);
      // yellow rack-end protectors where the aisle meets the cross aisle, as every warehouse has
      for (const x of xs) rack.cyl(0.07, 0.07, 0.7, 8, x, FLOOR_Y + 0.35, zFront + 0.5, '#f2c230');
      rack.box(depth - 0.1, 0.06, 0.06, face.x, FLOOR_Y + 0.62, zFront + 0.5, '#f2c230');
      // a location label on the aisle side of each bay's beams (white with its barcode), and the rack's load notice
      // on its end frame, facing the cross aisle
      const ax = face.x - face.side * (depth / 2 - 0.05) - face.side * 0.0375;
      for (const ly of INTERIOR.rackLevels.slice(1)) {
        for (let k = 0; k < bays.length; k++) {
          const z = zFront - (k + 0.5) * INTERIOR.bayLength;
          rack.box(0.004, 0.075, 0.2, ax - face.side * 0.002, FLOOR_Y + ly - 0.08, z, '#f4f6fa');
          rack.box(0.004, 0.022, 0.13, ax - face.side * 0.005, FLOOR_Y + ly - 0.085, z, '#2b2f3a');
        }
      }
      rack.box(0.38, 0.3, 0.004, face.x, FLOOR_Y + 1.15, zFront + 0.044, '#f2c230');
      rack.box(0.3, 0.05, 0.004, face.x, FLOOR_Y + 1.2, zFront + 0.047, '#2b2f3a');
      rack.box(0.22, 0.03, 0.004, face.x, FLOOR_Y + 1.1, zFront + 0.047, '#2b2f3a');
      contact.around(face.x - depth / 2, zBack, face.x + depth / 2, zFront, 0.9, 0.2, cy, 0.14);
    }
    // cold room racks
    if (L.cold) {
      const cz2 = L.cold.slotZ;
      const xsC = L.cold.bayXs;
      const xa = xsC[0]! - 0.8;
      const xb = xsC[xsC.length - 1]! + 0.8;
      for (let k = 0; k <= xsC.length; k++) {
        const x = xa + k * 1.6;
        for (const z of [cz2 - 0.6, cz2 + 0.6]) rack.block(0.08, 3.0, 0.08, x, FLOOR_Y, z, P.rackUpright);
      }
      for (const z of [cz2 - 0.6, cz2 + 0.6]) {
        rack.box(xb - xa, 0.14, 0.07, (xa + xb) / 2, FLOOR_Y + 1.64, z, P.rackBeam);
        rack.box(xb - xa, 0.12, 0.07, (xa + xb) / 2, FLOOR_Y + 2.96, z, P.rackBeam);
      }
    }
    this.interior.add(mesh(rack.build(), steelMaterial()));
    this.interior.add(contact.build());

    // --- interior equipment ---------------------------------------------------------------
    const eq = new GeoBuilder();
    L.chargers.forEach((c) => {
      eq.rbox(0.5, 1.5, 0.95, 0.06, BUILDING.x0 + 0.65, FLOOR_Y + 0.75, c.z, P.charger, { ao: 0.85 });
      eq.box(0.04, 0.32, 0.5, BUILDING.x0 + 0.92, FLOOR_Y + 1.15, c.z, P.chargerScreen);
      eq.box(0.6, 0.06, 0.06, BUILDING.x0 + 1.1, FLOOR_Y + 0.6, c.z + 0.3, '#2b2f3a');
    });
    // hazard cage against the west wall
    {
      const hx0 = BUILDING.x0 + 0.4;
      const hx1 = INTERIOR.chargerLaneX - 0.9;
      const hz0 = BUILDING.z0 + 0.4;
      const hz1 = -38.0;
      for (let x = hx0; x <= hx1 + 0.01; x += (hx1 - hx0) / 3) eq.block(0.1, 2.2, 0.1, x, FLOOR_Y, hz1, P.hazard);
      for (let z = hz0; z <= hz1 + 0.01; z += (hz1 - hz0) / 4) eq.block(0.1, 2.2, 0.1, hx1, FLOOR_Y, z, P.hazard);
      eq.box(hx1 - hx0, 0.08, 0.08, (hx0 + hx1) / 2, FLOOR_Y + 2.2, hz1, P.hazardDark);
      eq.box(0.08, 0.08, hz1 - hz0, hx1, FLOOR_Y + 2.2, (hz0 + hz1) / 2, P.hazardDark);
      eq.box(0.8, 0.8, 0.05, (hx0 + hx1) / 2, FLOOR_Y + 1.5, hz1 + 0.03, P.hazard);
    }
    // cold room shell
    if (L.cold) {
      const cx0 = L.cold.room.x0;
      const cx1 = L.cold.room.x1;
      const cz0 = L.cold.room.z0;
      const cz1 = L.cold.door.z + 0.5;
      const h = 3.6;
      eq.block(cx1 - cx0, h, 0.25, (cx0 + cx1) / 2, FLOOR_Y, cz0, P.coldWall);
      eq.block(0.25, h, cz1 - cz0, cx0, FLOOR_Y, (cz0 + cz1) / 2, P.coldWall, { ao: 0.9 });
      eq.block(0.25, h, cz1 - cz0, cx1, FLOOR_Y, (cz0 + cz1) / 2, P.coldWall, { ao: 0.9 });
      const dw = 3.4;
      const dx = L.cold.door.x;
      eq.block(dx - dw / 2 - cx0, h, 0.25, (cx0 + dx - dw / 2) / 2, FLOOR_Y, cz1, P.coldWall, { ao: 0.9 });
      eq.block(cx1 - (dx + dw / 2), h, 0.25, (cx1 + dx + dw / 2) / 2, FLOOR_Y, cz1, P.coldWall, { ao: 0.9 });
      eq.box(dw + 0.3, 0.4, 0.3, dx, FLOOR_Y + h - 0.18, cz1, P.coldDoor); // its top a touch above the walls', not level with it
      eq.flat(cx1 - cx0 - 0.3, cz1 - cz0 - 0.3, (cx0 + cx1) / 2, FLOOR_Y + 0.015, (cz0 + cz1) / 2, '#dce8ff');
      eq.block(1.6, 0.7, 1.0, cx0 + 2, FLOOR_Y + h, cz0 + 1.2, P.hvac);
    }
    // East hall, between the forklift parking row and the cold-room wall. The
    // corridor at x = coldDoor.x stays clear for forklifts heading to the cold room.
    const hallZ0 = -30.4;
    const hallZ1 = -33.6;
    if (L.sortingArea) {
      // the sort benches: a scanner post with a screen and a label printer at each stand, and a hand scanner on a hook
      for (const st of L.sortStands) {
        const px = st.x + 0.55;
        eq.block(0.12, 1.35, 0.12, px, FLOOR_Y, st.z, '#7d879a');
        eq.box(0.42, 0.3, 0.05, px, FLOOR_Y + 1.3, st.z + 0.1, '#2b2f3a');
        eq.box(0.3, 0.2, 0.02, px, FLOOR_Y + 1.3, st.z + 0.13, '#5fd38d');
        eq.block(0.3, 0.22, 0.26, px, FLOOR_Y + 0.9, st.z - 0.05, '#e4e9f2');
        eq.block(0.08, 0.16, 0.05, px - 0.1, FLOOR_Y + 0.55, st.z + 0.08, '#f2c230');
      }
      // the repack bench (hub): a packing table with a tape dispenser, flat cartons under it and a bin for the damaged
      // packaging, at the sorter's stand north of the two positions
      if (L.repack && L.repackSlotIds.length) {
        const rs = L.repackSlotIds.map((id) => L.slots[id]!);
        const bx = (rs[0]!.x + rs[rs.length - 1]!.x) / 2;
        const bz = L.repack.stand.z - 0.95;
        eq.block(2.6, 0.06, 0.9, bx, FLOOR_Y + 0.86, bz, '#e8d3b0');
        for (const sx of [-1.2, 1.2]) for (const sz of [-0.38, 0.38]) eq.block(0.06, 0.86, 0.06, bx + sx, FLOOR_Y, bz + sz, '#7d879a');
        eq.block(2.4, 0.04, 0.76, bx, FLOOR_Y + 0.3, bz, '#c7ced9');
        carton(eq, 0.5, 0.36, 0.44, bx - 0.75, FLOOR_Y + 0.92, bz + 0.05, P.carton, true);
        carton(eq, 0.36, 0.26, 0.34, bx + 0.2, FLOOR_Y + 0.92, bz - 0.1, P.cartonTape);
        eq.box(0.06, 0.2, 0.06, bx + 0.9, FLOOR_Y + 0.98, bz - 0.25, '#2b2f3a');
        eq.box(0.5, 0.32, 0.04, bx + 0.9, FLOOR_Y + 1.2, bz - 0.25, '#2b2f3a');
        eq.block(0.7, 0.9, 0.7, bx + 1.9, FLOOR_Y, bz, '#3a414f', { ao: 0.9 });
        for (let k = 0; k < 4; k++) eq.block(0.9, 0.05, 0.6, bx - 1.9, FLOOR_Y + k * 0.06, bz, k % 2 ? P.carton : P.cartonTape);
      }
      if (this.sorter) {
        // the automated sorter: a conveyor with a scan tunnel at the east end of the lanes, feeding the label printers
        const sortG = L.sort!;
        const lane0 = sortG.lanes[0]!;
        const cx = lane0.bayXs[lane0.bayXs.length - 1]! + 1.5;
        const span = sortG.slotZ.north - sortG.slotZ.south + 0.6;
        eq.block(0.9, 0.75, span, cx, FLOOR_Y, sortG.laneZ, P.conveyor, { top: 1.08 });
        for (const sgn of [-1, 1]) eq.box(0.06, 0.05, span, cx + sgn * 0.42, FLOOR_Y + 0.8, sortG.laneZ, '#6f7a8f');
        eq.block(1.6, 2.2, 1.4, cx, FLOOR_Y, sortG.laneZ, P.wallBlue, { ao: 0.9 });
        eq.box(0.04, 0.25, 1.0, cx + 0.81, FLOOR_Y + 1.7, sortG.laneZ, '#1f9d62');
        for (let k = 0; k < 3; k++) carton(eq, 0.5, 0.4, 0.5, cx, FLOOR_Y + 0.75, sortG.slotZ.south + 0.2 + k * 1.1, P.carton, k === 1);
      }
    } else if (this.sorter) {
      // automated sorter (upgrade) without a sorting area: conveyor loop and scan tunnel, west of the corridor
      const sx0 = -14.2;
      const sx1 = -7.6;
      for (const z of [hallZ1, hallZ0]) eq.block(sx1 - sx0, 0.75, 0.9, (sx0 + sx1) / 2, FLOOR_Y, z, P.conveyor, { top: 1.08 });
      for (const x of [sx0, sx1]) eq.block(0.9, 0.75, hallZ0 - hallZ1 + 0.9, x, FLOOR_Y, (hallZ0 + hallZ1) / 2, P.conveyor, { top: 1.08 });
      for (const z of [hallZ1, hallZ0]) for (const sgn of [-1, 1]) eq.box(sx1 - sx0, 0.05, 0.06, (sx0 + sx1) / 2, FLOOR_Y + 0.8, z + sgn * 0.42, '#6f7a8f');
      eq.block(1.4, 2.2, 1.6, (sx0 + sx1) / 2, FLOOR_Y, hallZ0, P.wallBlue, { ao: 0.9 });
      eq.box(1.0, 0.25, 0.04, (sx0 + sx1) / 2, FLOOR_Y + 1.7, hallZ0 + 0.81, '#1f9d62');
      for (let k = 0; k < 3; k++) carton(eq, 0.5, 0.4, 0.5, sx0 + 1.4 + k * 2.2, FLOOR_Y + 0.75, hallZ1, P.carton, k === 1);
      carton(eq, 0.45, 0.35, 0.45, sx1, FLOOR_Y + 0.75, (hallZ0 + hallZ1) / 2, P.carton);
    } else {
      // manual packing benches with cartons, a monitor and a tape dispenser
      for (const bx of [-12.4, -9.0]) {
        eq.block(2.6, 0.06, 1.0, bx, FLOOR_Y + 0.86, hallZ0, '#e8d3b0');
        for (const sx of [-1.2, 1.2]) for (const sz of [-0.42, 0.42]) eq.block(0.06, 0.86, 0.06, bx + sx, FLOOR_Y, hallZ0 + sz, '#7d879a');
        eq.block(2.4, 0.04, 0.84, bx, FLOOR_Y + 0.3, hallZ0, '#c7ced9'); // the shelf ends inside the legs
        carton(eq, 0.6, 0.42, 0.5, bx - 0.7, FLOOR_Y + 0.92, hallZ0 + 0.1, P.carton, true);
        carton(eq, 0.42, 0.3, 0.4, bx + 0.25, FLOOR_Y + 0.92, hallZ0 - 0.1, P.cartonTape);
        eq.box(0.5, 0.32, 0.04, bx + 0.95, FLOOR_Y + 1.2, hallZ0 - 0.3, '#2b2f3a');
        eq.box(0.06, 0.2, 0.06, bx + 0.95, FLOOR_Y + 0.98, hallZ0 - 0.3, '#2b2f3a');
        carton(eq, 0.5, 0.42, 0.5, bx - 0.2, FLOOR_Y, hallZ0 + 0.9, P.carton, true);
      }
      // stretch wrapper with a finished pallet of water on its turntable
      eq.cyl(0.95, 0.95, 0.14, 24, -12.6, FLOOR_Y + 0.07, hallZ1, '#8a94a6');
      eq.block(0.3, 2.3, 0.3, -11.35, FLOOR_Y, hallZ1, '#2a3550');
      eq.block(0.5, 0.5, 0.3, -11.35, FLOOR_Y + 1.1, hallZ1 + 0.3, '#3864f0');
      pallet(eq, -12.6, FLOOR_Y + 0.14, hallZ1);
      loadInto(eq, 'wrapped', -12.6, FLOOR_Y + 0.14, hallZ1, P.wrap);
      // finished pallets waiting for collection: one of water, one of cartons
      pallet(eq, -9.9, FLOOR_Y, hallZ1);
      loadInto(eq, 'wrapped', -9.9, FLOOR_Y, hallZ1, P.wrap);
      pallet(eq, -8.5, FLOOR_Y, hallZ1);
      loadInto(eq, 'cartons', -8.5, FLOOR_Y, hallZ1, P.carton);
    }
    // dispatch office east of the corridor (at the hub, in the free floor east of the loading doors, overlooking them)
    {
      const ox = dispatchOffice(L).x;
      const oz = dispatchOffice(L).z;
      const ow = 2.8;
      const od = 3.0;
      eq.block(ow, 1.0, od, ox, FLOOR_Y, oz, P.office, { ao: 0.86 });
      eq.block(ow - 0.04, 1.05, od - 0.04, ox, FLOOR_Y + 1.0, oz, '#c3d5da');
      eq.block(ow + 0.2, 0.16, od + 0.2, ox, FLOOR_Y + 2.05, oz, P.officeTrim);
      for (const dx of [-ow / 2, -ow / 6, ow / 6, ow / 2]) eq.block(0.06, 1.06, od + 0.02, ox + dx, FLOOR_Y + 1.0, oz, '#9aa5b7');
      eq.box(0.05, 1.9, 0.85, ox - ow / 2 - 0.02, FLOOR_Y + 0.95, oz + 0.75, '#2d3a5c');
      eq.block(1.2, 0.5, 0.5, ox + 0.5, FLOOR_Y + 2.21, oz - 0.6, P.hvac);
      // empty pallet stack beside the office
      for (let k = 0; k < 7; k++) pallet(eq, ox - 2.4, FLOOR_Y + k * PALLET_TOP, oz + 2.0);
    }
    // break area: a long table with benches, lockers, a coffee machine; the breakroom levels build on it
    // (by the east wall: `bdx` east of the classic building's at the hub)
    {
      const t = { ...BREAK_TABLE, x: BREAK_TABLE.x + bdx };
      const ba = breakAreaOf(L);
      const room = this.breakroom;
      eq.block(t.w, 0.05, t.d, t.x, FLOOR_Y + 0.72, t.z, '#f4f6fa');
      for (const sx of [-1, 1]) eq.block(0.08, 0.72, t.d - 0.12, t.x + sx * (t.w / 2 - 0.15), FLOOR_Y, t.z, '#7d879a');
      for (const sz of [-1, 1]) eq.block(t.w, 0.06, 0.3, t.x, FLOOR_Y + 0.42, t.z + sz * (t.d / 2 + 0.38), '#3864f0');
      for (const sz of [-1, 1]) for (const sx of [-1, 1]) eq.block(0.06, 0.42, 0.06, t.x + sx * (t.w / 2 - 0.2), FLOOR_Y, t.z + sz * (t.d / 2 + 0.38), '#7d879a');
      // mugs and a lunch box
      eq.cyl(0.05, 0.05, 0.1, 8, t.x - 0.5, FLOOR_Y + 0.8, t.z + 0.1, '#e14b3f');
      eq.cyl(0.05, 0.05, 0.1, 8, t.x + 0.6, FLOOR_Y + 0.8, t.z - 0.12, '#f4f6fa');
      eq.block(0.3, 0.12, 0.2, t.x + 0.1, FLOOR_Y + 0.75, t.z + 0.05, '#11a58c');
      // lockers along the back of the break area (a second bank with the welfare suite)
      for (let k = 0; k < (room >= 2 ? 8 : 4); k++) {
        const lx = -2.15 + bdx + k * 0.42;
        eq.block(0.4, 1.9, 0.42, lx, FLOOR_Y, -22.0, k % 2 ? '#5d84f6' : '#3864f0', { ao: 0.9 });
        eq.box(0.04, 0.16, 0.02, lx + 0.12, FLOOR_Y + 1.1, -21.78, '#e9edf5');
      }
      // coffee machine by the door
      eq.block(0.55, 1.65, 0.5, 1.25 + bdx, FLOOR_Y, -18.0, '#2b2f3a', { ao: 0.9 });
      eq.box(0.04, 0.4, 0.34, 0.97 + bdx, FLOOR_Y + 1.1, -18.0, '#c8473d');
      if (room >= 1) {
        // the staff breakroom: a glazed partition round the corner (a doorway to the walkway at the north-east, the
        // staff door at the south-east), a kitchen counter with a microwave and a kettle, a fridge and a vending machine
        const h = 2.4;
        const glass = (ax: number, az: number, bx: number, bz: number) => {
          const horiz = Math.abs(az - bz) < 1e-3;
          const len = horiz ? Math.abs(bx - ax) : Math.abs(bz - az);
          eq.block(horiz ? len : 0.08, 0.9, horiz ? 0.08 : len, (ax + bx) / 2, FLOOR_Y, (az + bz) / 2, '#d9e0ee', { ao: 0.9 });
          eq.box(horiz ? len : 0.05, h - 0.95, horiz ? 0.05 : len, (ax + bx) / 2, FLOOR_Y + 0.9 + (h - 0.95) / 2, (az + bz) / 2, '#b9d2fb');
          eq.box(horiz ? len + 0.1 : 0.1, 0.08, horiz ? 0.1 : len + 0.1, (ax + bx) / 2, FLOOR_Y + h, (az + bz) / 2, '#f4f7fd');
        };
        glass(ba.x0, ba.z0, ba.x0, ba.z1); // west
        glass(ba.x0, ba.z0, 0.2 + bdx, ba.z0); // north, up to the doorway
        glass(ba.x0, ba.z1, 0.3 + bdx, ba.z1); // south, up to the staff door
        for (const [px, pz] of [
          [ba.x0, ba.z0],
          [ba.x0, ba.z1],
          [0.2 + bdx, ba.z0],
          [0.3 + bdx, ba.z1],
        ] as const) eq.block(0.12, h, 0.12, px, FLOOR_Y, pz, '#7d879a');
        // kitchen counter along the west wall, with a microwave and a kettle, and a sink
        eq.block(0.6, 0.9, 2.4, ba.x0 + 0.4, FLOOR_Y, -19.7, '#e8d3b0', { ao: 0.9 });
        eq.box(0.62, 0.05, 2.42, ba.x0 + 0.4, FLOOR_Y + 0.92, -19.7, '#f4f6fa');
        eq.block(0.5, 0.3, 0.4, ba.x0 + 0.4, FLOOR_Y + 0.95, -20.5, '#2b2f3a');
        eq.cyl(0.09, 0.08, 0.22, 10, ba.x0 + 0.4, FLOOR_Y + 1.06, -19.6, '#e9edf5');
        eq.box(0.4, 0.04, 0.4, ba.x0 + 0.4, FLOOR_Y + 0.93, -18.9, '#9aa5b7');
        // a fridge and a vending machine by the south wall
        eq.block(0.6, 1.8, 0.65, ba.x0 + 0.4, FLOOR_Y, -18.0, '#f4f6fa', { ao: 0.9 });
        eq.block(0.7, 1.85, 0.75, ba.x0 + 1.2, FLOOR_Y, -17.85, '#c8473d', { ao: 0.9 });
        eq.box(0.5, 1.1, 0.04, ba.x0 + 1.2, FLOOR_Y + 1.1, -17.46, '#9ec1ff');
      }
      if (room >= 2) {
        // the welfare suite: a sofa along the south side, a television on the west partition, a water cooler
        eq.rbox(1.9, 0.42, 0.6, 0.12, -0.45 + bdx, FLOOR_Y + 0.21, -17.78, '#2d3a5c', { ao: 0.85 });
        eq.rbox(1.9, 0.35, 0.18, 0.08, -0.45 + bdx, FLOOR_Y + 0.6, -17.5, '#2d3a5c');
        eq.box(0.05, 0.7, 1.2, ba.x0 + 0.08, FLOOR_Y + 1.6, -21.1, '#1d222c');
        eq.box(0.02, 0.6, 1.1, ba.x0 + 0.11, FLOOR_Y + 1.6, -21.1, '#5a7ff0');
        eq.cyl(0.18, 0.2, 1.0, 10, 1.3 + bdx, FLOOR_Y + 0.5, -21.6, '#e9edf5');
        eq.cyl(0.14, 0.14, 0.5, 10, 1.3 + bdx, FLOOR_Y + 1.25, -21.6, '#b9d2fb');
      }
    }
    this.interior.add(mesh(eq.build()));
    // each charger's screen over the static one: whether a forklift charges there, and how full its battery is
    for (const c of L.chargers) {
      const screenMat = new THREE.MeshBasicMaterial({ color: SCREEN.free });
      const screen = new THREE.Mesh(new THREE.BoxGeometry(0.02, 0.3, 0.46), screenMat);
      screen.position.set(BUILDING.x0 + 0.95, FLOOR_Y + 1.15, c.z);
      const fillMat = new THREE.MeshBasicMaterial({ color: SCREEN.fill });
      const fill = new THREE.Mesh(new THREE.BoxGeometry(0.012, FILL.h, 0.1), fillMat);
      fill.position.set(BUILDING.x0 + 0.966, FLOOR_Y + FILL.foot + FILL.h / 2, c.z + 0.13);
      fill.visible = false;
      this.interior.add(screen, fill);
      this.chargerScreens.push({ chargerId: c.id, screenMat, fill, fillMat });
    }
    this.group.add(this.interior);

    // --- walls ----------------------------------------------------------------------------------
    const mkSide = (side: Side): WallSide => {
      const ws: WallSide = { side, solid: new THREE.Group(), details: new THREE.Group(), cut: 0 };
      this.walls.push(ws);
      this.group.add(ws.solid, ws.details);
      return ws;
    };
    // the company's end of the building is clad in pale profiled sheet over a charcoal base, with the blue stripe;
    // the end it has not grown into is a duller grey all over
    const edge = this.edge;
    const partial = edge < x1 - 0.01;
    const clad = (x: number) =>
      x > edge + 0.01 ? { wall: P.wallGrey, dark: P.wallGreyDark, light: P.wallGreyLight, stripe: P.wallGreyDark } : { wall: P.clad, dark: P.cladBase, light: P.cladRib, stripe: P.wallBlue };
    /** Profile ribs along a wall run, none where something is fixed to the wall (`gaps`: stretches along the run, in x or z). */
    const ribs = (g: GeoBuilder, ax: number, az: number, bx: number, bz: number, nx: number, nz: number, h0: number, h1: number, gaps: [number, number][] = []) => {
      const len = Math.hypot(bx - ax, bz - az);
      const n = Math.floor(len / 1.1);
      for (let k = 1; k < n; k++) {
        const t = k / n;
        const along = Math.abs(nz) > 0 ? ax + (bx - ax) * t : az + (bz - az) * t;
        if (gaps.some(([a, b]) => along > a && along < b)) continue;
        const x = ax + (bx - ax) * t + nx * (T / 2 + 0.03);
        const z = az + (bz - az) * t + nz * (T / 2 + 0.03);
        g.block(Math.abs(nx) > 0 ? 0.06 : 0.16, h1 - h0, Math.abs(nz) > 0 ? 0.06 : 0.16, x, h0, z, clad(x).light);
      }
    };
    /** A plain wall run, split at the edge when it crosses it (the north wall of a part-let building). */
    const plainWall = (side: Side, ax: number, az: number, bx: number, bz: number, gaps: [number, number][] = []) => {
      const ws = mkSide(side);
      const g = new GeoBuilder();
      const [nx, nz] = NORMALS[side];
      const horiz = Math.abs(bz - az) < 1e-3;
      const czz = (az + bz) / 2;
      if (horiz) {
        // the wall runs a half thickness past each end, over the corners
        const lo = Math.min(ax, bx) - T / 2;
        const hi = Math.max(ax, bx) + T / 2;
        const runs: [number, number][] = partial && lo < edge && hi > edge ? [[lo, edge], [edge, hi]] : [[lo, hi]];
        for (const [ra, rb] of runs) {
          const len = rb - ra;
          const cx = (ra + rb) / 2;
          const c = clad(cx);
          g.block(len, WALL_TOP, T, cx, 0, czz, c.wall, { ao: 0.72 });
          // the coping, the stripe and the base band reach a little past the building's corners, but stop at the
          // join, where the company's and the grey ones would otherwise overlap
          const pa = ra === lo ? ra - 0.01 : ra;
          const pb = rb === hi ? rb + 0.01 : rb;
          g.block(pb - pa, COPING, T + 0.06, (pa + pb) / 2, H - COPING, czz, P.coping);
          g.block(pb - pa, STRIPE, T + 0.03, (pa + pb) / 2, STRIPE_Y, czz, c.stripe);
          g.block(pb - pa, BAND, T + 0.04, (pa + pb) / 2, 0, czz, c.dark);
          ribs(g, Math.max(ra, ax < bx ? ax : bx), az, Math.min(rb, ax < bx ? bx : ax), bz, nx, nz, BAND, RIB_TOP);
        }
      } else {
        // between the north and south walls, which run over the corners (a second wall in the corner, shaded a
        // little differently, would flicker against them); the coping, stripe and band butt against theirs
        const len = Math.abs(bz - az) - T;
        const c = clad(ax);
        g.block(T, WALL_TOP, len, ax, 0, czz, c.wall, { ao: 0.72 });
        g.block(T + 0.06, COPING, len - 0.06, ax, H - COPING, czz, P.coping);
        g.block(T + 0.03, STRIPE, len - 0.03, ax, STRIPE_Y, czz, c.stripe);
        g.block(T + 0.04, BAND, len - 0.04, ax, 0, czz, c.dark);
        ribs(g, ax, az, bx, bz, nx, nz, BAND, RIB_TOP, gaps);
      }
      ws.solid.add(mesh(g.build(), claddingMaterial()));
      return ws;
    };
    const west = plainWall('W', x0, z0, x0, z1);
    // the staff door, its canopy and the sign over it (a rib through them would also flicker against the door's face)
    const east = plainWall('E', x1, z0, x1, z1, [[door.z - 1.2, door.z + 1.2]]);
    // rainwater downpipes near the corners of the end walls, with a hopper under the coping, and the roof ladder on
    // the east end, which the view faces (details: they go with the wall when it is cut away)
    for (const [ws, wx, nx] of [
      [west, x0, -1],
      [east, x1, 1],
    ] as const) {
      const g = new GeoBuilder();
      const px = wx + nx * (T / 2 + 0.14);
      for (const pz of [z0 + 0.6, z1 - 0.6]) {
        g.cyl(0.07, 0.07, H - 0.5, 8, px, (H - 0.5) / 2, pz, P.coping);
        g.box(0.2, 0.22, 0.2, px, H - 0.39, pz, P.coping);
      }
      if (nx > 0) {
        const lx = wx + nx * (T / 2 + 0.2);
        const lz = z0 + 3;
        for (const s of [-1, 1]) g.box(0.05, H + 0.2, 0.05, lx, (H + 0.2) / 2 + 0.5, lz + s * 0.22, '#a9afb5');
        for (let y = 0.9; y < H + 0.5; y += 0.32) g.box(0.04, 0.03, 0.4, lx, y, lz, '#a9afb5');
      }
      ws.details.add(mesh(g.build()));
    }

    // the dock walls: the south wall with its doors, and at the hub the north wall with the inbound doors
    const dockWall = (side: Side, zW: number, dir: 1 | -1, openings: { x: number; open: boolean }[], docks: DockDef[]) => {
      const ws = mkSide(side);
      const g = new GeoBuilder();
      const d = new GeoBuilder();
      const lamps = new GeoBuilder();
      const pools: { x: number; z: number; r: number }[] = [];
      let cursor = x0 - T / 2;
      const top = FLOOR_Y + DOOR_HEIGHT;
      /** The stretch from a to b split where the company's part ends. */
      const split = (a: number, b: number): [number, number][] => (partial && a < edge && b > edge ? [[a, edge], [edge, b]] : [[a, b]]);
      /**
       * A solid stretch of the dock wall with its base band, which reaches a little past the building's corners like
       * the side walls' do, and stops a little short of a door (its end in the wall's end would flicker).
       */
      const solid = (a: number, b: number) => {
        for (const [p, q] of split(a, b)) {
          const c = clad((p + q) / 2);
          g.block(q - p, WALL_TOP, T, (p + q) / 2, 0, zW, c.wall, { ao: 0.72 });
          const isDoor = (x: number) => openings.some((o) => o.open && Math.abs(Math.abs(x - o.x) - DOOR_WIDTH / 2) < 1e-6);
          const bp = p <= x0 - T / 2 + 1e-6 ? p - 0.01 : isDoor(p) ? p + 0.01 : p;
          const bq = q >= x1 + T / 2 - 1e-6 ? q + 0.01 : isDoor(q) ? q - 0.01 : q;
          g.block(bq - bp, BAND, T + 0.04, (bp + bq) / 2, 0, zW, c.dark);
        }
      };
      // the safety bollards either side of each door, on the apron (they stay when the wall is cut away)
      const posts = new GeoBuilder();
      for (const o of openings) {
        const left = o.x - DOOR_WIDTH / 2;
        const right = o.x + DOOR_WIDTH / 2;
        if (left > cursor) solid(cursor, left);
        if (o.open) {
          // a dark portal: the wall over the door, its frame and the shelter round it in charcoal
          d.block(DOOR_WIDTH, WALL_TOP - top, T, o.x, top, zW, clad(o.x).wall, { ao: 0.95 });
          g.block(DOOR_WIDTH, PLINTH, T, o.x, 0, zW, clad(o.x).dark);
          d.block(DOOR_WIDTH + 0.5, 0.25, 0.3, o.x, top, zW + dir * 0.2, P.trimNavy);
          for (const s of [-1, 1]) d.block(0.25, DOOR_HEIGHT, 0.3, o.x + s * (DOOR_WIDTH / 2 + 0.12), FLOOR_Y, zW + dir * 0.2, P.trimNavy);
          d.block(DOOR_WIDTH + 1.1, 0.5, 0.7, o.x, top + 0.25, zW + dir * 0.5, P.shelter);
          for (const s of [-1, 1]) d.block(0.45, DOOR_HEIGHT - 0.4, 0.7, o.x + s * (DOOR_WIDTH / 2 + 0.32), FLOOR_Y + 0.2, zW + dir * 0.5, P.shelter);
          // yellow bollards with black bands, clear of a trailer backing up to the door
          for (const s of [-1, 1]) {
            const bx = o.x + s * (DOOR_WIDTH / 2 + 0.95);
            posts.cyl(0.12, 0.13, 1.15, 10, bx, 0.575, zW + dir * 0.75, P.hazard, { ao: 0.8 });
            for (const by of [0.62, 0.92]) posts.cyl(0.125, 0.125, 0.1, 10, bx, by, zW + dir * 0.75, P.hazardDark);
          }
          // the driver's signal housing on the east bollard (its lamp is per dock, below): over the bollard's cap
          posts.box(0.36, 0.12, 0.36, o.x + SIGNAL.dx, SIGNAL.housingY, zW + dir * SIGNAL.dz, P.trimNavy);
          // dock floodlight (lights up after dark)
          lamps.box(0.35, 0.22, 0.35, o.x + DOOR_WIDTH / 2 + 0.9, top - 0.3, zW + dir * 0.4, '#e9edf5');
          pools.push({ x: o.x, z: zW + dir * 3.6, r: 5 });
        } else {
          solid(left, right);
        }
        cursor = right;
      }
      if (x1 + T / 2 > cursor) solid(cursor, x1 + T / 2);
      g.block(x1 - x0 + T + 0.02, COPING, T + 0.06, (x0 + x1) / 2, H - COPING, zW, P.coping);
      for (const [p, q] of split(x0 - T / 2 - 0.01, x1 + T / 2 + 0.01)) g.block(q - p, STRIPE, T + 0.03, (p + q) / 2, STRIPE_Y, zW, clad((p + q) / 2).stripe);
      // ribs only on solid stretches
      let c2 = x0;
      for (const o of openings) {
        const l = o.x - DOOR_WIDTH / 2 - (o.open ? 0.7 : 0);
        if (l > c2 + 1.2) ribs(g, c2, zW, l, zW, 0, dir, BAND, RIB_TOP);
        c2 = o.x + DOOR_WIDTH / 2 + (o.open ? 0.7 : 0);
      }
      ribs(g, c2, zW, x1, zW, 0, dir, BAND, RIB_TOP);
      ws.solid.add(mesh(g.build(), claddingMaterial()));
      ws.details.add(mesh(d.build()));
      if (!lamps.empty) ws.details.add(mesh(lamps.build(), glowingMaterial()));
      // on the apron, so they stay when the wall is cut away
      this.group.add(lightPools(pools));
      if (!posts.empty) this.group.add(mesh(posts.build()));
      // roll-up doors, plates and status lights per dock (a north door's face the north yard)
      const face = dir > 0 ? 0 : Math.PI;
      for (const dk of docks) {
        const doorMesh = new THREE.Mesh(new THREE.PlaneGeometry(DOOR_WIDTH - 0.06, DOOR_HEIGHT - 0.05), this.doorMat);
        doorMesh.position.set(dk.x, FLOOR_Y + DOOR_HEIGHT / 2, zW + dir * (T / 2 + 0.01));
        doorMesh.rotation.y = face;
        doorMesh.castShadow = false;
        doorMesh.receiveShadow = true;
        doorMesh.material.map!.repeat.set(1, 3);
        ws.details.add(doorMesh);
        const plate = new THREE.Mesh(new THREE.PlaneGeometry(1.5, 0.75), new THREE.MeshBasicMaterial({ map: dockPlate(dk.number) }));
        plate.position.set(dk.x, FLOOR_Y + DOOR_HEIGHT + 1.15, zW + dir * 0.9);
        plate.rotation.y = face;
        ws.details.add(plate);
        // GOODS IN / GOODS OUT beside the number, for a door kept to one kind of truck
        const mode = this.conveyors.includes(dk.id) ? ['GOODS IN', '#1f9d62'] : this.outbound.includes(dk.id) ? ['GOODS OUT', '#2554e8'] : null;
        if (mode) {
          const mp = new THREE.Mesh(new THREE.PlaneGeometry(1.6, 0.4), new THREE.MeshBasicMaterial({ map: dockModePlate(mode[0]!, mode[1]!) }));
          mp.position.set(dk.x + dir * 1.7, FLOOR_Y + DOOR_HEIGHT + 1.15, zW + dir * 0.9);
          mp.rotation.y = face;
          ws.details.add(mp);
        }
        const lightMat = new THREE.MeshBasicMaterial({ color: '#1f9d62' });
        const light = new THREE.Mesh(new THREE.SphereGeometry(0.17, 10, 8), lightMat);
        light.position.set(dk.x - DOOR_WIDTH / 2 - 0.9, FLOOR_Y + DOOR_HEIGHT - 0.3, zW + dir * 0.45);
        ws.details.add(light);
        // the same light on the bollard, on the apron: the wall's goes with it when the wall is cut away (the
        // Operations view, the roof lifted), and this one is what a driver backing up looks at anyway
        const signalMat = new THREE.MeshBasicMaterial({ color: '#1f9d62' });
        const signal = new THREE.Mesh(new THREE.SphereGeometry(SIGNAL.lampR, 12, 8), signalMat);
        signal.name = `dock-signal:${dk.id}`;
        signal.position.set(dk.x + SIGNAL.dx, SIGNAL.lampY, zW + dir * SIGNAL.dz);
        this.group.add(signal);
        this.doors.push({ dockId: dk.id, door: doorMesh, light, lightMat, signal, signalMat, open: 0 });
        this.addCurtains(dk.id, dk.x, zW, dir, ws.details);
      }
      return ws;
    };
    const south = dockWall('S', z1, 1, DOCK_XS.map((x, i) => ({ x, open: built.has(i) })), southDocks);
    const north = northDocks.length ? dockWall('N', z0, -1, NORTH_DOCK_XS.map((x, i) => ({ x, open: builtNorth.has(i) })), northDocks) : plainWall('N', x0, z0, x1, z0);
    this.drawCurtains(south.details);
    // the parcel hub's steel frame inside: the portal frames' columns on the inside face of every wall, each with a
    // yellow guard at its foot and a fire extinguisher on every other one, and the green fire exit sign over the staff
    // door (details: they go with the wall when it is cut away). The classic building's walls have its east hall, cold
    // room and office against them, and keep their plain inside.
    if (L.hub) {
      const chargerZs = L.chargers.map((c) => c.z);
      const runs: { ws: WallSide; along: 'x' | 'z'; at: number; inward: 1 | -1; from: number; to: number; skip: (v: number) => boolean }[] = [
        { ws: south, along: 'x', at: z1, inward: -1, from: x0, to: x1, skip: (v) => pitXs.some((d) => Math.abs(v - d) < 2.6) },
        { ws: north, along: 'x', at: z0, inward: 1, from: x0, to: x1, skip: (v) => pitXsN.some((d) => Math.abs(v - d) < 2.6) },
        { ws: west, along: 'z', at: x0, inward: 1, from: z0, to: z1, skip: (v) => chargerZs.some((c) => Math.abs(v - c) < 1.0) },
        { ws: east, along: 'z', at: x1, inward: -1, from: z0, to: z1, skip: (v) => Math.abs(v - door.z) < 1.6 },
      ];
      let count = 0;
      for (const run of runs) {
        const g = new GeoBuilder();
        for (let v = run.from + 5; v < run.to - 2.5; v += 7.5) {
          // a frame that would stand in a walkway's or a forklift's way moves a metre along, or is left out
          const at = [v, v + 1, v - 1].find((c) => {
            if (run.skip(c)) return false;
            const fx = run.along === 'x' ? c : run.at + run.inward * (T / 2 + 0.5);
            const fz = run.along === 'x' ? run.at + run.inward * (T / 2 + 0.5) : c;
            return floorClear(L, fx, fz, 0.1);
          });
          if (at === undefined) continue;
          const face = run.at + run.inward * (T / 2);
          const c = face + run.inward * 0.15;
          // in the wall's own frame: `u` along it, `n` into the hall
          const ax = run.along === 'x';
          const put = (u: number, n: number) => (ax ? { x: at + u, z: c + run.inward * n } : { x: c + run.inward * n, z: at + u });
          const size = (lu: number, ln: number): [number, number] => (ax ? [lu, ln] : [ln, lu]);
          const top = H - COPING - 0.05;
          const blockAt = (lu: number, h: number, ln: number, u: number, n: number, y: number, color: string, opts?: { ao?: number }) => {
            const p = put(u, n);
            const [w, d] = size(lu, ln);
            g.block(w, h, d, p.x, y, p.z, color, opts);
          };
          // an I-section: the flanges along the wall's face and the web between them, the haunch under the eaves
          for (const fn of [-0.13, 0.13]) blockAt(0.3, top - FLOOR_Y, 0.035, 0, fn, FLOOR_Y, '#7f8b9c', { ao: 0.85 });
          blockAt(0.03, top - FLOOR_Y, 0.22, 0, 0, FLOOR_Y, '#6f7a8b');
          blockAt(0.3, 0.35, 0.6, 0, 0.15, top - 0.45, '#7f8b9c');
          // the guard at its foot, yellow with two black bands
          blockAt(0.46, 0.9, 0.42, 0, 0, FLOOR_Y, P.hazard, { ao: 0.85 });
          for (const by of [0.28, 0.62]) blockAt(0.47, 0.1, 0.43, 0, 0, FLOOR_Y + by, P.hazardDark);
          if (count++ % 2 === 0) {
            // a fire extinguisher on its bracket on the column's face into the hall, its sign above it
            const e = put(0, 0.36);
            g.cyl(0.085, 0.085, 0.46, 10, e.x, FLOOR_Y + 1.25, e.z, '#d0342c');
            g.cyl(0.03, 0.03, 0.08, 6, e.x, FLOOR_Y + 1.52, e.z, '#2b2f3a');
            blockAt(0.26, 0.26, 0.02, 0, 0.17, FLOOR_Y + 1.97, '#d0342c');
          }
        }
        if (run.ws === east) {
          // the fire exit sign over the staff door, inside
          g.box(0.04, 0.22, 0.6, x1 - T / 2 - 0.03, FLOOR_Y + 2.55, door.z, '#1f9d62');
          g.box(0.02, 0.12, 0.42, x1 - T / 2 - 0.055, FLOOR_Y + 2.55, door.z, '#e9fff3');
        }
        if (!g.empty) run.ws.details.add(mesh(g.build()));
      }
    }
    {
      const zW = z1;
      // wall signs: on the company's end of the dock wall (west of Dock 1 when it has only part of the building)
      const sign = new THREE.Mesh(new THREE.PlaneGeometry(4.6, 1.15), new THREE.MeshBasicMaterial({ map: wallSign('WareFlow', `${this.site.code} · ${this.site.short}`), transparent: true }));
      // the signs stand off the wall in front of the cladding ribs, which would otherwise poke through them
      sign.position.set(partial ? x0 + 3.0 : -0.75, FLOOR_Y + DOOR_HEIGHT - 0.4, zW + T / 2 + 0.08);
      south.details.add(sign);
      // the big sign on the east wall only once the whole building is the company's (the end it has not grown into stays plain)
      if (!partial) {
        const sign2 = new THREE.Mesh(new THREE.PlaneGeometry(9, 2.25), new THREE.MeshBasicMaterial({ map: wallSign('WareFlow', this.site.name), transparent: true }));
        sign2.position.set(x1 + T / 2 + 0.08, H - 2.2, -27);
        sign2.rotation.y = Math.PI / 2;
        east.details.add(sign2);
      }
      // personnel door in the east wall, with a canopy and a step
      const pd = new GeoBuilder();
      const dz = door.z;
      for (const sx of [1, -1]) {
        const fx = x1 + sx * (T / 2 + 0.03);
        pd.block(0.06, 2.25, 1.15, fx, FLOOR_Y, dz, P.trimNavy);
        pd.block(0.07, 0.1, 1.35, fx, FLOOR_Y + 2.25, dz, P.coping);
        for (const s of [-1, 1]) pd.block(0.07, 2.25, 0.1, fx, FLOOR_Y, dz + s * 0.62, P.coping);
        pd.box(0.03, 0.5, 0.36, fx + sx * 0.02, FLOOR_Y + 1.55, dz, P.window); // window
        pd.box(0.05, 0.05, 0.16, fx + sx * 0.04, FLOOR_Y + 1.05, dz - 0.38, '#e9edf5'); // handle
      }
      pd.block(1.1, 0.08, 1.7, x1 + T / 2 + 0.55, FLOOR_Y + 2.55, dz, P.wallBlueDark);
      pd.block(1.0, FLOOR_Y, 1.5, x1 + T / 2 + 0.5, 0, dz, P.curb);
      east.details.add(mesh(pd.build()));
      const staffSign = new THREE.Mesh(new THREE.PlaneGeometry(2.2, 0.55), new THREE.MeshBasicMaterial({ map: wallSign('Staff', 'Hi-vis past this door'), transparent: true }));
      staffSign.position.set(x1 + T / 2 + 0.03, FLOOR_Y + 3.1, dz);
      staffSign.rotation.y = Math.PI / 2;
      east.details.add(staffSign);
    }

    // --- roof --------------------------------------------------------------------------------
    const r = new GeoBuilder();
    // HVAC units on the company's roof and the access hatch at its west end (drawn below)
    // (the hub's longer roof has more of them over its east half, between the skylights)
    const hvacs = (
      [
        [-38, -40],
        [-26, -40],
        [-14, -40],
        [-4, -40],
        [-32, -19],
        [-8, -19],
        ...(L.hub
          ? ([
              [7.75, -40],
              [22.75, -40],
              [15.25, -19],
            ] as const)
          : []),
      ] as const
    ).filter(([hx]) => hx + 1.3 <= edge);
    const hatchX = Math.min(x1, edge) - 2.2;
    /** The x of every flat end standing on the roof: a rib's side in one of their planes would flicker. */
    const ends = [...hvacs.flatMap(([hx]) => [hx - 1.3, hx + 1.3]), hatchX - 0.65, hatchX - 0.6, hatchX + 0.6, hatchX + 0.65];
    // the company's roof: slate profiled sheet, its ribs running down to the long sides, with a white edge and a row of
    // skylights; the end it has not grown into is a paler grey with grey trim and no skylights lit through.
    // `trimA` false: the west end meets the company's roof, whose trim already runs along the join (two trims in
    // one place, white and grey, would flicker between the two)
    const roofPart = (a: number, b: number, mine: boolean, trimA = true) => {
      const w = b - a;
      const mid = (a + b) / 2;
      const trim = mine ? P.roofTrim : P.roofTrimGrey;
      const sheet = mine ? P.roof : P.roofGrey;
      r.block(w, 0.3, z1 - z0 + T, mid, H - 0.05, (z0 + z1) / 2, sheet, { top: 1.03 });
      const ta = trimA ? a - 0.1 : a + 0.15;
      for (const z of [z1 + T / 2, z0 - T / 2]) r.block(b + 0.1 - ta, 0.55, 0.3, (ta + b + 0.1) / 2, H, z, trim);
      if (trimA) r.block(0.3, 0.55, z1 - z0 + T - 0.3, a, H, (z0 + z1) / 2, trim);
      r.block(0.3, 0.55, z1 - z0 + T - 0.3, b, H, (z0 + z1) / 2, trim);
      // skylights
      const lights: number[] = [];
      for (let x = x0 + 5; x < x1 - 4; x += 7.5) if (x - 1.1 > a + 0.4 && x + 1.1 < b - 0.4) lights.push(x);
      for (const x of lights) r.block(2.2, 0.18, 22, x, H + 0.25, (z0 + z1) / 2 - 1, mine ? P.skylight : P.hvac, { top: 1.05 });
      // the sheet's ribs, a metre apart, none through a skylight (the trim's inner faces are clear of their ends)
      const rib = mine ? P.roofRib : shade(P.roofGrey, 1.06);
      for (let x = a + 0.75; x < b - 0.6; x += 0.9) {
        if (lights.some((s) => Math.abs(x - s) < 1.3) || ends.some((e) => Math.abs(x - e) < 0.12)) continue;
        r.block(0.1, 0.04, z1 - z0 + T - 0.8, x, H + 0.25, (z0 + z1) / 2, rib);
      }
    };
    if (partial) {
      roofPart(x0 - T / 2, edge, true);
      roofPart(edge, x1 + T / 2, false, false);
    } else roofPart(x0 - T / 2, x1 + T / 2, true);
    for (const [hx, hz] of hvacs) {
      r.block(2.6, 1.2, 1.8, hx, H + 0.25, hz, P.hvac, { ao: 0.85 });
      r.cyl(0.55, 0.55, 0.06, 14, hx - 0.6, H + 1.48, hz, P.hvacDark);
      r.cyl(0.55, 0.55, 0.06, 14, hx + 0.6, H + 1.48, hz, P.hvacDark);
    }
    // turbine vents along the dock side of the roof, and a roof access hatch at the west end
    for (const vx of [-44, -36, -22, -12, 0, ...(L.hub ? [12, 26] : [])]) {
      if (vx + 0.4 > edge) continue;
      r.cyl(0.28, 0.28, 0.6, 10, vx, H + 0.35, -16.5, P.hvac);
      r.cone(0.36, 0.2, 10, vx, H + 0.75, -16.5, P.hvacDark);
    }
    // the hub's solar array: rows of panels on low frames over the east half of the roof, tilted to the south, in the
    // bands either side of the skylights (clear of the HVAC units, the vents and the roof hatch)
    if (L.hub) {
      const panel = '#1f2d4d';
      const frame = '#a9b4c6';
      const rows: { z: number; xa: number; xb: number }[] = [];
      for (let z = z0 + 1.6; z < -46.6; z += 1.75) rows.push({ z, xa: 1.5, xb: hatchX - 1.4 });
      for (let z = -23.2; z < z1 - 3.4; z += 1.75) rows.push({ z, xa: 17.5, xb: x1 - 1.0 });
      for (const row of rows) {
        const len = row.xb - row.xa;
        const mx = (row.xa + row.xb) / 2;
        const tilt = 0.2;
        r.box(len, 0.05, 1.15, mx, H + 0.62, row.z, panel, { rx: tilt, top: 1.1 });
        for (let x = row.xa + 1.0; x < row.xb - 0.2; x += 1.0) r.box(0.03, 0.06, 1.16, x, H + 0.625, row.z, frame, { rx: tilt });
        r.box(len + 0.03, 0.06, 0.04, mx, H + 0.62 + 0.11, row.z - 0.56, frame, { rx: tilt });
        for (const fx of [row.xa + 0.3, mx, row.xb - 0.3]) for (const dz of [-0.4, 0.4]) r.block(0.06, 0.38 - dz * 0.25, 0.06, fx, H + 0.25, row.z + dz, frame);
      }
    }
    r.block(1.2, 0.5, 1.2, hatchX, H + 0.1, z0 + 3, P.hvac, { ao: 0.9 });
    r.box(1.3, 0.06, 1.3, hatchX, H + 0.63, z0 + 3, P.hvacDark);
    // the company's roundel painted in the middle of its roof: a white ring with the blue disc inside it
    const logoX = partial ? (x0 + edge) / 2 : L.hub ? (x0 + x1) / 2 : -20;
    const logoZ = L.hub ? (z0 + z1) / 2 : -30;
    r.cyl(3.2, 3.2, 0.06, 32, logoX, H + 0.27, logoZ, P.roofTrim);
    r.cyl(2.5, 2.5, 0.06, 32, logoX, H + 0.3, logoZ, P.wallBlue);
    const roofMesh = new THREE.Mesh(r.build(), this.roofMat);
    roofMesh.castShadow = true;
    roofMesh.receiveShadow = true;
    this.roof.add(roofMesh);
    this.roofMesh = roofMesh;
    this.group.add(this.roof);
  }

  private sorter = false;
  private breakroom = 0;
  /**
   * The floor's wear and tone, from the layout alone (seeded by place, so it is the same every time): faint slow
   * changes of tone over the whole slab, and grime with tyre scrub where forklifts turn and pull up (each lane mouth
   * on the cross aisle, inside each dock door, at each charger). Two decal meshes, under the floor paint; drawn only
   * with the ground texture (not on Low or the software renderer).
   */
  private floorDetail(L: SiteLayout, x0: number, x1: number, z0: number, z1: number): void {
    const cz = INTERIOR.crossZ;
    const tone = decalQuads([{ x: (x0 + x1) / 2, z: (z0 + z1) / 2, w: x1 - x0 - 0.8, d: z1 - z0 - 0.8, rot: 0 }], FLOOR_Y + 0.009);
    const toneMesh = mesh(tone, floorDecalMaterial(floorToneTexture()), 'none');
    toneMesh.name = 'floor-tone';
    toneMesh.renderOrder = 1;
    this.group.add(toneMesh);
    // a turn of the decal and a touch of size from where it lies, so neighbouring spots do not match
    const jitter = (x: number, z: number) => {
      const h = Math.abs(Math.sin(x * 12.9898 + z * 78.233) * 43758.5453) % 1;
      return { rot: h * Math.PI * 2, k: 0.85 + h * 0.3 };
    };
    const spots: { x: number; z: number; w: number; d: number; rot: number }[] = [];
    const add = (x: number, z: number, size: number) => {
      const j = jitter(x, z);
      spots.push({ x, z, w: size * j.k, d: size * j.k, rot: j.rot });
    };
    for (const m of mouths(L)) add(m.x, cz, 3.4);
    for (const c of L.chargers) add(c.x, c.z, 1.8);
    if (spots.length) {
      const wear = mesh(decalQuads(spots, FLOOR_Y + 0.012), floorDecalMaterial(floorWearTexture()), 'none');
      wear.name = 'floor-wear';
      wear.renderOrder = 1;
      this.interior.add(wear);
    }
    // inside each door, where forklifts drive straight into the trailers and back: the tracks of the bay outside,
    // smaller and fainter (the door at the top of the texture, so it faces the dock wall)
    if (!L.docks.length) return;
    // (behind the leveller's pit: the deck moves under them)
    const tracks = mesh(
      decalQuads(L.docks.map((d) => ({ x: d.x, z: d.wallZ - (d.side === 'north' ? -1 : 1) * (PIT.l + 1.65), w: 1.9, d: 3.2, rot: d.side === 'north' ? Math.PI : 0 })), FLOOR_Y + 0.012),
      floorDecalMaterial(doorTracksTexture()),
      'none',
    );
    tracks.name = 'floor-door-tracks';
    tracks.renderOrder = 1;
    this.interior.add(tracks);
  }

  /**
   * Each dock door's leveller and bay lamp: the deck in its pit (a pivot at its back edge) with its lip (a pivot along
   * its front edge), the lamp's post with its swing arm and lens, and the pool of light it throws after dark. On the
   * floor, not on the wall, so they stay drawn when the wall is cut away (the Operations view); posed every frame from
   * the dock and its truck (update, render/dockPose.ts).
   */
  private buildDockGear(L: SiteLayout): void {
    const { deck: D, lip: LP, lamp: LM } = DOCK_GEAR;
    const steel = '#8b9199';
    const stripe = (k: number) => (k % 2 ? '#2b2f3a' : '#f2c230');
    // the deck, from its hinge (z 0) to its front edge (z D.d), its top a few millimetres over the floor's; tread bars
    // across it, a hazard band along its front edge, and the toe guards under its sides that show while it lifts
    const dg = new GeoBuilder();
    dg.box(D.w, D.t, D.d, 0, 0.008 - D.t / 2, D.d / 2, steel, { top: 1.02 });
    for (let z = 0.2; z < D.d - 0.28; z += 0.25) dg.box(D.w - 0.1, 0.006, 0.04, 0, 0.011, z, '#7b8189');
    for (let k = 0; k < 8; k++) dg.box(D.w / 8, 0.004, 0.12, -D.w / 2 + (k + 0.5) * (D.w / 8), 0.01, D.d - 0.08, stripe(k));
    for (const s of [-1, 1]) for (let k = 0; k < 8; k++) dg.box(0.02, 0.36, D.d / 8, s * (D.w / 2 - 0.03), -0.2, (k + 0.5) * (D.d / 8), stripe(k));
    dg.cyl(0.035, 0.035, D.w - 0.06, 8, 0, -0.035, 0.04, '#3a414c', { rz: Math.PI / 2 });
    const deckGeo = dg.build();
    // the lip, from its hinge along the deck's front edge (z 0) to its tip (z LP.l), a yellow band by the hinge
    const lg = new GeoBuilder();
    lg.box(LP.w, LP.t, LP.l, 0, LP.t / 2, LP.l / 2, steel, { top: 1.02 });
    lg.box(LP.w, 0.004, 0.05, 0, LP.t + 0.002, 0.045, '#f2c230');
    lg.cyl(0.03, 0.03, LP.w - 0.1, 8, 0, 0.012, 0, '#3a414c', { rz: Math.PI / 2 });
    const lipGeo = lg.build();
    // the lamp: its post on a base plate, beside the door just inside the wall (the arm swings from its top)
    const st = new GeoBuilder();
    // the arm, from the post (x 0) out to the lamp's housing at its end
    const ag = new GeoBuilder();
    ag.box(LM.arm, 0.045, 0.045, LM.arm / 2, 0, 0, '#3a414c');
    ag.box(0.24, 0.16, 0.2, LM.arm + 0.06, -0.07, 0, '#2b2f3a');
    const armGeo = ag.build();
    const lensGeo = new THREE.BoxGeometry(0.024, 0.12, 0.16);
    for (const d of L.docks) {
      // a door in the north wall: the same machinery, turned to face the north yard
      const dir: 1 | -1 = d.side === 'north' ? -1 : 1;
      const z1 = d.wallZ;
      const px = d.x + LM.dx;
      const pz = z1 + dir * LM.dz;
      st.block(0.24, 0.02, 0.24, px, FLOOR_Y, pz, '#3a414f');
      st.block(0.08, LM.postH, 0.08, px, FLOOR_Y + 0.02, pz, '#2f353e');
      st.box(0.12, 0.08, 0.12, px, FLOOR_Y + 0.02 + LM.postH, pz, '#3a414f');
      // pivots only (nothing is drawn from them): the instanced meshes below take their poses
      const deck = new THREE.Group();
      deck.name = `leveller:${d.id}`;
      deck.position.set(d.x, FLOOR_Y, z1 + dir * (0.005 - D.d));
      if (dir < 0) deck.rotation.y = Math.PI;
      const lip = new THREE.Group();
      lip.position.set(0, 0.008, D.d);
      lip.rotation.x = Math.PI / 2;
      deck.add(lip);
      const arm = new THREE.Group();
      arm.position.set(px, FLOOR_Y + 0.02 + LM.postH, pz);
      arm.rotation.y = dir * LM.parked;
      const lens = new THREE.Object3D();
      lens.position.set(LM.arm + 0.192, -0.07, 0);
      arm.add(lens);
      // the pool it throws over the threshold, inside the door (after dark only, like every pool: nightLights.ts)
      const pool = lightPools([{ x: d.x - 0.3, z: z1 - dir * 1.05, r: 1.2, y: FLOOR_Y + 0.035 }]);
      pool.visible = false;
      this.interior.add(deck, arm);
      this.group.add(pool);
      this.gear.push({ dockId: d.id, x: d.x, wallZ: z1, dir, deck, lip, arm, lens, lit: false, pool, sides: [], flaps: [], head: null });
    }
    if (!st.empty) this.interior.add(mesh(st.build()));
    const n = this.gear.length;
    if (!n) return;
    const lensMesh = gearInstances(lensGeo, new THREE.MeshBasicMaterial({ color: '#ffffff' }), n, 'none', 'dock-gear:lens');
    for (let i = 0; i < n; i++) lensMesh.setColorAt(i, this.lensCol.off);
    this.gearDraw = {
      deck: gearInstances(deckGeo, vertexColorMaterial(), n, 'both', 'dock-gear:deck'),
      lip: gearInstances(lipGeo, vertexColorMaterial(), n, 'both', 'dock-gear:lip'),
      arm: gearInstances(armGeo, vertexColorMaterial(), n, 'cast', 'dock-gear:arm'),
      lens: lensMesh,
      sides: null,
      flap: null,
      head: null,
    };
    const { deck, lip, arm, lens } = this.gearDraw;
    this.interior.add(deck, lip, arm, lens);
    this.drawGear();
  }

  /** The curtains' instanced meshes, on the dock wall's details, once every door's pivots are made (addCurtains). */
  private drawCurtains(into: THREE.Group): void {
    const geo = this.curtainGeo;
    if (!this.gearDraw || !geo) return;
    const n = this.gear.length;
    this.gearDraw.sides = [gearInstances(geo.side[0], vertexColorMaterial(), n, 'cast', 'dock-curtains:side'), gearInstances(geo.side[1], vertexColorMaterial(), n, 'cast', 'dock-curtains:side')];
    this.gearDraw.flap = gearInstances(geo.flap, vertexColorMaterial(), n * 2, 'cast', 'dock-curtains:flap');
    this.gearDraw.head = gearInstances(geo.head, vertexColorMaterial(), n, 'cast', 'dock-curtains:head');
    into.add(...this.gearDraw.sides, this.gearDraw.flap, this.gearDraw.head);
    this.curtainGeo = null;
    this.drawGear();
  }

  /** The curtains' geometry, made once a build (addCurtains) and handed to their instanced meshes (drawCurtains). */
  private curtainGeo: { side: [THREE.BufferGeometry, THREE.BufferGeometry]; flap: THREE.BufferGeometry; head: THREE.BufferGeometry } | null = null;

  /**
   * The shelter's curtains round dock `dockId`'s opening, on the wall (they go with it when it is cut away): a side
   * curtain each side, anchored at the shelter's frame and hanging in towards the opening, the flaps they fold into
   * along a trailer's sides, and the head curtain hanging from the header. A trailer backing in presses them aside
   * (update).
   */
  private addCurtains(dockId: string, x: number, zW: number, dir: 1 | -1, into: THREE.Group): void {
    const g = this.gear.find((k) => k.dockId === dockId);
    if (!g) return;
    const front = zW + dir * DOCK_GEAR.shelter.front;
    const w0 = CURTAIN.outer - CURTAIN.inner;
    const h = CURTAIN.top - CURTAIN.foot;
    const pvc = '#30353c';
    if (!this.curtainGeo) {
      // a side curtain from its outer edge (x 0) in towards the opening (x -s w0), its face in the shelter's front plane
      const side = (s: number) => {
        const b = new GeoBuilder();
        b.box(w0, h, 0.02, (-s * w0) / 2, h / 2, -0.01, pvc);
        for (const f of [0.34, 0.67]) b.box(0.012, h - 0.06, 0.004, -s * w0 * f, h / 2, 0.002, '#202429');
        return b.build();
      };
      // the flap folding back along the trailer's side, from the front plane towards the wall
      const fb = new GeoBuilder();
      fb.box(0.02, h - 0.1, CURTAIN.flap, 0, h / 2, -CURTAIN.flap / 2, pvc);
      const hb = new GeoBuilder();
      hb.box(DOOR_WIDTH + 0.4, CURTAIN.headDrop, 0.02, 0, -CURTAIN.headDrop / 2, -0.01, pvc);
      for (const f of [-0.5, -0.17, 0.17, 0.5]) hb.box(0.012, CURTAIN.headDrop - 0.05, 0.004, f * (DOOR_WIDTH + 0.4) * 0.5, -CURTAIN.headDrop / 2, 0.002, '#202429');
      this.curtainGeo = { side: [side(-1), side(1)], flap: fb.build(), head: hb.build() };
    }
    // (a north door's curtains are the same pieces turned about to face its yard: `dir` mirrors them in x and z)
    for (const s of [-1, 1]) {
      const side = new THREE.Object3D();
      side.position.set(x + dir * s * CURTAIN.outer, CURTAIN.foot, front);
      if (dir < 0) side.rotation.y = Math.PI;
      into.add(side);
      g.sides.push(side);
      const flap = new THREE.Object3D();
      flap.position.set(x + dir * s * CURTAIN.inner, CURTAIN.foot, front - dir * 0.025);
      if (dir < 0) flap.rotation.y = Math.PI;
      flap.visible = false;
      into.add(flap);
      g.flaps.push(flap);
    }
    const head = new THREE.Object3D();
    head.position.set(x, CURTAIN.head, front - dir * 0.012);
    if (dir < 0) head.rotation.y = Math.PI;
    into.add(head);
    g.head = head;
  }

  /** Pose every dock door's machinery from its dock and the truck at it (render/dockPose.ts). */
  private poseDockGear(s: GameState, alpha: number): void {
    if (!this.gear.length) return;
    const clearing = new Map<string, Truck>();
    for (const t of Object.values(s.trucks)) if (t.clearingDock && t.spawned) clearing.set(t.clearingDock, t);
    const { deck: D, lip: LP, lamp: LM } = DOCK_GEAR;
    for (const g of this.gear) {
      const dock = s.docks[g.dockId];
      if (!dock) continue;
      // the dock's own truck, or the one pulling out of it while that one is still on its way
      let truck: Truck | undefined;
      let gap: number | null = null;
      for (const t of [dock.truckId ? s.trucks[dock.truckId] : undefined, clearing.get(dock.id)]) {
        if (!t || !t.spawned || t.pts.length < 2) continue;
        const pts = t.pts.map((b, i) => {
          const a = t.prevPts[i] ?? b;
          return { x: a.x + (b.x - a.x) * alpha, z: a.z + (b.z - a.z) * alpha };
        });
        const tg = rearGapAt(pts, TRUCK_SPECS[t.kind].rearOverhang, g.x, g.wallZ, g.dir);
        if (!truck || (tg !== null && (gap === null || tg < gap))) {
          truck = t;
          gap = tg;
        }
      }
      const pose = dockPose(dock, truck, gap, truck ? TRUCK_SPECS[truck.kind].width : undefined);
      // the deck lifts by its front edge (it pivots at its back); the lip swings from hanging down to the trailer's floor
      const deckAngle = -Math.asin(Math.max(-0.9, Math.min(0.9, pose.deck / D.d)));
      g.deck.rotation.x = deckAngle;
      const rest = Math.asin(Math.max(-0.95, Math.min(0.95, -pose.lipDrop / LP.l)));
      g.lip.rotation.x = Math.PI / 2 + (rest - Math.PI / 2) * pose.lip - deckAngle;
      g.arm.rotation.y = g.dir * (LM.parked + (LM.out - LM.parked) * pose.lamp);
      g.lit = pose.lampLit;
      g.pool.visible = pose.lampLit;
      // the curtains: pressed aside to the trailer's sides and up to its roof, as far as its rear is in the shelter
      const w0 = CURTAIN.outer - CURTAIN.inner;
      const press = pose.trailer && pose.trailer.halfWidth + 0.02 > CURTAIN.inner ? pose.seal : 0;
      const pressed = pose.trailer ? Math.min(w0, CURTAIN.outer - (pose.trailer.halfWidth + 0.02)) / w0 : 1;
      g.sides.forEach((m, i) => {
        m.scale.x = 1 + (pressed - 1) * press;
        const f = g.flaps[i]!;
        f.visible = press > 0.02;
        f.scale.z = Math.max(0.001, press);
        if (pose.trailer) f.position.x = g.x + g.dir * (i === 0 ? -1 : 1) * (pose.trailer.halfWidth + 0.025);
      });
      if (g.head) {
        const lowest = CURTAIN.head - CURTAIN.headDrop;
        const roof = pose.trailer ? pose.trailer.roof + 0.02 : 0;
        const lift = roof > lowest ? (CURTAIN.head - roof) / CURTAIN.headDrop : 1;
        g.head.scale.y = 1 + (lift - 1) * pose.seal;
      }
    }
    this.drawGear();
  }

  private gearDraw: DockGearDraw | null = null;
  private gm = new THREE.Matrix4();
  private lensCol = { lit: new THREE.Color(LENS.lit), off: new THREE.Color(LENS.off) };

  /** Each door's posed pivots into its instances (matrices relative to the group each instanced mesh is in). */
  private drawGear(): void {
    const D = this.gearDraw;
    if (!D) return;
    const m = this.gm;
    this.gear.forEach((g, i) => {
      g.deck.updateMatrix();
      g.lip.updateMatrix();
      D.deck.setMatrixAt(i, g.deck.matrix);
      D.lip.setMatrixAt(i, m.multiplyMatrices(g.deck.matrix, g.lip.matrix));
      g.arm.updateMatrix();
      g.lens.updateMatrix();
      D.arm.setMatrixAt(i, g.arm.matrix);
      D.lens.setMatrixAt(i, m.multiplyMatrices(g.arm.matrix, g.lens.matrix));
      D.lens.setColorAt(i, g.lit ? this.lensCol.lit : this.lensCol.off);
      if (D.sides) {
        g.sides.forEach((o, k) => {
          o.updateMatrix();
          D.sides![k]!.setMatrixAt(i, o.matrix);
        });
      }
      if (D.flap) {
        // instance 2i the west flap, 2i + 1 the east
        g.flaps.forEach((o, k) => {
          o.updateMatrix();
          D.flap!.setMatrixAt(i * 2 + k, o.visible ? o.matrix : HIDDEN);
        });
      }
      if (D.head && g.head) {
        g.head.updateMatrix();
        D.head.setMatrixAt(i, g.head.matrix);
      }
    });
    for (const im of [D.deck, D.lip, D.arm, D.lens, ...(D.sides ?? []), D.flap, D.head]) if (im) uploadIfChanged(im.instanceMatrix, im.count);
    if (D.lens.instanceColor) uploadIfChanged(D.lens.instanceColor, D.lens.count);
  }

  /** Docks with a conveyor up their lane (layout/conveyors.ts), whose floor is painted for it instead of staging lanes. */
  private conveyors: string[] = [];
  /** Docks kept to outbound trucks, signed GOODS OUT. */
  private outbound: string[] = [];

  /** What only changes the decoration: the automated sorter, the breakroom's level, the docks with a conveyor and those kept to outbound. */
  setDecor(decor: { sorter: boolean; breakroom: number; conveyors: string[]; outbound: string[] }, L: SiteLayout, siteId: string): void {
    if (decor.sorter === this.sorter && decor.breakroom === this.breakroom && decor.conveyors.join() === this.conveyors.join() && decor.outbound.join() === this.outbound.join()) return;
    this.sorter = decor.sorter;
    this.breakroom = decor.breakroom;
    this.conveyors = [...decor.conveyors];
    this.outbound = [...decor.outbound];
    this.signature = '';
    this.sync(L, siteId, this.edge);
  }

  /**
   * Per-frame animation. `camDir` is the horizontal direction from the view
   * target towards the camera; `cutTarget` 0..1 is how far to cut away.
   */
  update(dt: number, s: GameState, camDir: { x: number; z: number }, cutTarget: number, alpha = 1): void {
    this.poseDockGear(s, alpha);
    const k = 1 - Math.exp(-dt * 7);
    for (const w of this.walls) {
      const [nx, nz] = NORMALS[w.side];
      const facing = nx * camDir.x + nz * camDir.z > 0.18;
      const target = facing ? cutTarget : 0;
      w.cut += (target - w.cut) * k;
      if (Math.abs(target - w.cut) < 0.002) w.cut = target;
      const sy = 1 - (1 - CUT_H / H) * w.cut;
      w.solid.scale.y = sy;
      w.details.visible = w.cut < 0.35;
    }
    this.roofCut += (cutTarget - this.roofCut) * k;
    if (Math.abs(cutTarget - this.roofCut) < 0.002) this.roofCut = cutTarget;
    const rc = this.roofCut;
    this.roof.visible = rc < 0.985;
    this.roof.position.y = rc * 6;
    // solid while it is on (drawn early, hiding the interior from the GPU), see-through while it lifts and fades
    if (this.roofMesh) this.roofMesh.material = rc > 0.01 ? this.roofFadeMat : this.roofMat;
    this.roofFadeMat.opacity = 1 - rc;
    this.roofFadeMat.depthWrite = rc < 0.5;
    // doors and status lights
    for (const d of this.doors) {
      const dock = s.docks[d.dockId];
      if (!dock) continue;
      d.open += (dock.door - d.open) * k;
      const h = 1 - 0.86 * d.open;
      d.door.scale.y = h;
      d.door.position.y = FLOOR_Y + DOOR_HEIGHT - (DOOR_HEIGHT * h) / 2;
      const color = dockLightColor(dock);
      d.lightMat.color.set(color);
      d.signalMat.color.set(color);
    }
    // charger screens: lit while their forklift charges, the bar at its battery (the simulation's own figures)
    for (const c of this.chargerScreens) {
      const id = s.chargers[c.chargerId]?.forkliftId;
      const f = id ? s.forklifts[id] : undefined;
      const charging = !!f && f.chargerId === c.chargerId;
      c.screenMat.color.set(charging ? SCREEN.charging : SCREEN.free);
      c.fill.visible = charging;
      if (charging) {
        const frac = Math.max(0.04, Math.min(1, f.battery / 100));
        c.fill.scale.y = frac;
        c.fill.position.y = FLOOR_Y + FILL.foot + (FILL.h * frac) / 2;
      }
    }
  }

  /**
   * What WebGL should build ahead (WorldRenderer.warmUp): the roof as it fades, which only the first lift would
   * otherwise ask for. A stand-in sharing the roof's geometry, shaded as the roof is (it receives shadows).
   */
  warmObjects(): THREE.Object3D[] {
    if (!this.roofMesh) return [];
    const m = new THREE.Mesh(this.roofMesh.geometry, this.roofFadeMat);
    m.receiveShadow = true;
    m.castShadow = true;
    return [m];
  }

  /** How cut away the building currently is (0..1) — used to gate interior picking. */
  get cutAmount(): number {
    return this.roofCut;
  }
}

export { vertexColorMaterial };
