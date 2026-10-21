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
import type { Dock, GameState } from '../../../types/game';
import { GeoBuilder, claddingMaterial, decalQuads, floorDecalMaterial, groundMaterial, mesh, meshesIn, planarUV, steelMaterial, vertexColorMaterial } from '../geo';
import { mouths } from '../../pathfinding/navGraph';
import { P, shade } from '../palette';
import { ContactShadows } from '../contactShadows';
import { glowingMaterial, lightPools, litMaterial, type LitMaterial } from '../nightLights';
import {
  BUILDING,
  DOCK_WALL_Z,
  DOCK_XS,
  DOOR_HEIGHT,
  DOOR_WIDTH,
  FLOOR_Y,
  INTERIOR,
  RACK_FACES,
  type SiteLayout,
} from '../../layout/siteLayout';
import { concreteTexture, dockModePlate, dockPlate, doorSlats, doorTracksTexture, floorNumber, floorText, floorToneTexture, floorWearTexture, wallSign } from '../textures';
import { BREAK_TABLE, WALK, walkGraph } from '../../layout/walkways';
import { siteDef, type SiteDef } from '../../config/sites';
import { PALLET_TOP, carton, loadInto, pallet } from '../models/cargo';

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

/** A dock's status light: green free, amber with a truck on its way to it, red with a truck at it or shut for a fault. */
export function dockLightColor(d: Pick<Dock, 'status'>): string {
  return d.status === 'available' ? '#1f9d62' : d.status === 'reserved' ? '#f0a020' : '#e0483e';
}

/** Where a door's bollard signal stands: on the bollard east of the door, which the default view sees past a truck at it. */
export const SIGNAL = { dx: DOOR_WIDTH / 2 + 0.95, dz: 0.75, housingY: 1.2, lampY: 1.38, lampR: 0.17 };

export class WarehouseLayer {
  readonly group = new THREE.Group();
  private signature = '';
  private site: SiteDef = siteDef('southfield');
  /** Where the company's part of the building ends (x); the building's east end when it has all of it. */
  private edge: number = BUILDING.x1;
  private walls: WallSide[] = [];
  private roof = new THREE.Group();
  private roofMat = litMaterial({ vertexColors: true, transparent: false }, { roughness: 0.62, metalness: 0.18 });
  private doors: DoorParts[] = [];
  private chargerScreens: ChargerScreen[] = [];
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
      if ((m instanceof THREE.MeshBasicMaterial || m instanceof THREE.MeshLambertMaterial || m instanceof THREE.MeshStandardMaterial) && !m.userData.shared && m !== this.roofMat && m !== this.doorMat) {
        m.map?.dispose();
        m.dispose();
      }
    }
    this.group.clear();
    this.walls = [];
    this.doors = [];
    this.chargerScreens = [];
    this.roof = new THREE.Group();
    this.interior = new THREE.Group();
  }

  private build(L: SiteLayout): void {
    const { x0, x1, z0, z1 } = BUILDING;
    const built = new Set(L.docks.map((d) => d.number - 1));

    // --- slab & floor ---------------------------------------------------------------
    const slab = new GeoBuilder();
    slab.block(x1 - x0, FLOOR_Y, z1 - z0, (x0 + x1) / 2, 0, (z0 + z1) / 2, P.slab, { ao: 0.8 });
    // the floor: polished concrete in larger slabs than the yard
    const floor = new GeoBuilder();
    floor.flat(x1 - x0 - 0.8, z1 - z0 - 0.8, (x0 + x1) / 2, FLOOR_Y + 0.005, (z0 + z1) / 2, P.floor);
    this.group.add(mesh(planarUV(floor.build(), 14), groundMaterial(concreteTexture()), 'receive'));
    this.floorDetail(L, x0, x1, z0, z1);
    // dock face: bumpers and levelers
    for (const i of built) {
      const dx = DOCK_XS[i]!;
      for (const s of [-1, 1]) slab.block(0.35, 0.5, 0.3, dx + s * 1.35, 0.55, z1 + 0.15, P.bumper);
      slab.flat(2.6, 1.6, dx, FLOOR_Y + 0.012, z1 - 0.8, P.leveler);
      slab.box(2.6, 0.08, 0.3, dx, FLOOR_Y - 0.028, z1 + 0.15, P.leveler); // its lip over the edge, level with the plate
    }
    this.group.add(mesh(slab.build(), undefined, 'receive'));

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
      if (this.conveyors.includes(d.id)) {
        // a conveyor dock: the line runs up the lane, fenced off in yellow (no forklift goes in), the crew's walkway beside it
        paint.outline(d.x - 0.75, cz + 2.4, d.x + 0.75, z1 - 0.3, 0.1, yOf(P.floorLine), P.floorLine);
        for (let k = 0; k < 9; k++) {
          const zz = z1 - 1.4 - k * 0.8;
          if (zz < cz + 2.6) break;
          paint.line(d.x - 0.65, zz, d.x + 0.65, zz - 0.5, 0.1, yOf(P.floorLine), P.floorLine);
        }
        continue;
      }
      // staging lanes either side of the dock path
      for (const s of [-1, 1]) {
        const sx = d.x + s * INTERIOR.stageDx;
        paint.outline(sx - 0.75, INTERIOR.stageRows[3]! - 0.75, sx + 0.75, INTERIOR.stageRows[0]! + 0.75, 0.07, yOf(P.floorWhite), P.floorWhite);
      }
      paint.line(d.x, z1 - 0.4, d.x, cz + 2.1, 0.06, yOf('#aeb3b8'), '#aeb3b8');
    }
    // charging bay
    const cbx0 = BUILDING.x0 + 0.4;
    const cbx1 = INTERIOR.chargerLaneX - 0.7;
    paint.flat(cbx1 - cbx0, 8.4, (cbx0 + cbx1) / 2, y - 0.004, -30.2, P.walkway);
    for (const zc of INTERIOR.chargerZs) paint.outline(cbx0 + 0.3, zc - 1.0, cbx1, zc + 1.0, 0.07, yOf('#1f9d62'), '#1f9d62');
    // idle parking
    for (const p of L.parkSpots) paint.outline(p.x - 0.75, p.z - 1.4, p.x + 0.75, p.z + 1.4, 0.06, yOf('#ffffff'), '#ffffff');
    // rack zone outline
    const rackEndX = RACK_FACES[L.rackFaces - 1]!.x + 0.8;
    paint.outline(x0 + 0.5, INTERIOR.rackBays[INTERIOR.rackBays.length - 1]! - 1.2, rackEndX, INTERIOR.rackBays[0]! + 1.1, 0.1, yOf(P.floorLine), P.floorLine);
    // hazard hatch
    const hzx0 = BUILDING.x0 + 0.4;
    const hzx1 = INTERIOR.chargerLaneX - 0.9;
    paint.flat(hzx1 - hzx0, 7.4, (hzx0 + hzx1) / 2, y - 0.004, -41.8, '#efe2b0');
    // east hall work zones: the sorting area once built (its lanes, spur and sort positions), else the packing zone; the dispatch office
    if (L.sortingArea) {
      const sx0 = INTERIOR.sortSpurX - 0.9;
      const sx1 = INTERIOR.sortBayXs[INTERIOR.sortBayXs.length - 1]! + 0.9;
      paint.flat(sx1 - sx0, INTERIOR.sortSlotZ.north - INTERIOR.sortSlotZ.south + 1.4, (sx0 + sx1) / 2, y - 0.003, INTERIOR.sortLaneZ, '#d3d9df');
      paint.outline(sx0, INTERIOR.sortSlotZ.south - 0.7, sx1, INTERIOR.sortSlotZ.north + 0.7, 0.08, yOf(P.wallBlue), P.wallBlue);
      paint.dashed(INTERIOR.sortSpurX, cz + 2.4, INTERIOR.sortSpurX, INTERIOR.sortLaneZ, 0.07, yOf('#ffffff'), '#ffffff', 0.9, 0.9);
      paint.dashed(INTERIOR.sortSpurX, INTERIOR.sortLaneZ, sx1 - 0.6, INTERIOR.sortLaneZ, 0.07, yOf('#ffffff'), '#ffffff', 0.9, 0.9);
      for (const id of L.sortSlotIds) {
        const sl = L.slots[id]!;
        paint.outline(sl.x - 0.75, sl.z - 0.65, sl.x + 0.75, sl.z + 0.65, 0.07, yOf(P.floorLine), P.floorLine);
      }
      // where the sorters stand, along the north edge
      for (const bx of INTERIOR.sortBayXs) paint.flat(0.9, 0.7, bx, y - 0.002, WALK.sortStandZ, P.walkway);
    } else paint.outline(-14.9, -34.3, -6.9, -29.6, 0.08, yOf(P.floorLine), P.floorLine);
    paint.outline(-3.4, -34.3, 1.6, -29.6, 0.08, yOf(P.floorLine), P.floorLine);
    paint.dashed(INTERIOR.coldDoor.x, cz - 2.4, INTERIOR.coldDoor.x, -34.6, 0.07, yOf('#ffffff'), '#ffffff', 0.9, 0.9);
    for (let k = 0; k < 7; k++) paint.line(hzx0 + 0.2, -45.3 + k * 1.1, hzx1 - 0.2, -44.5 + k * 1.1, 0.12, yOf('#f2c230'), '#f2c230');
    // pedestrian walkways (green, white edges) and the break area by the staff door
    {
      const wz = WALK.corridorZ;
      const g = walkGraph(L);
      const xs = Object.entries(g.nodes)
        .filter(([id]) => id.startsWith('c:'))
        .map(([, n]) => n.x);
      const wx0 = Math.min(...xs);
      const wx1 = WALK.doorIn.x + 0.4;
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
      walkway(WALK.doorIn.x, WALK.doorIn.z, WALK.doorIn.x, wz);
      for (const d of L.docks) walkway(d.x + 4, wz, d.x + 4, WALK.checkerZ - 0.2, 0.7);
      // zebra crossings over the main aisle to the forklift parking row
      for (const px of INTERIOR.parkXs) {
        const x = Math.min(px + 1.25, WALK.doorIn.x);
        for (let k = 0; k < 4; k++) paint.flat(0.9, 0.32, x, y - 0.001, cz + 0.95 - k * 0.65, '#ffffff');
      }
      // break area floor
      const ba = WALK.breakArea;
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
      const m = new THREE.Mesh(new THREE.PlaneGeometry(1.4, 1.4), litMaterial({ map: floorNumber(String(d.number), P.floorWhite), transparent: true, depthWrite: false }));
      m.rotation.x = -Math.PI / 2;
      m.position.set(d.x, FLOOR_Y + 0.03, -22.2);
      this.interior.add(m);
      if (this.conveyors.includes(d.id)) floorWord('INBOUND', '#1f9d62', d.x, -20.5, 2.8);
      else if (this.outbound.includes(d.id)) floorWord('OUTBOUND', '#3864f0', d.x, -20.5, 2.8);
    }
    if (L.sortingArea) floorWord('SORTATION', '#3864f0', (INTERIOR.sortSpurX + INTERIOR.sortBayXs[INTERIOR.sortBayXs.length - 1]!) / 2 + 0.6, INTERIOR.sortLaneZ + 0.02, 3.6);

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
    for (let f = 0; f < L.rackFaces; f++) {
      const face = RACK_FACES[f]!;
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
      contact.around(face.x - depth / 2, zBack, face.x + depth / 2, zFront, 0.9, 0.2, cy, 0.14);
    }
    // cold room racks
    if (L.coldRoom) {
      const cz2 = INTERIOR.coldSlotZ;
      const xsC = INTERIOR.coldBayXs;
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
    if (L.coldRoom) {
      const cx0 = INTERIOR.coldRoom.x0;
      const cx1 = INTERIOR.coldRoom.x1;
      const cz0 = BUILDING.z0 + 0.4;
      const cz1 = INTERIOR.coldDoor.z + 0.5;
      const h = 3.6;
      eq.block(cx1 - cx0, h, 0.25, (cx0 + cx1) / 2, FLOOR_Y, cz0, P.coldWall);
      eq.block(0.25, h, cz1 - cz0, cx0, FLOOR_Y, (cz0 + cz1) / 2, P.coldWall, { ao: 0.9 });
      eq.block(0.25, h, cz1 - cz0, cx1, FLOOR_Y, (cz0 + cz1) / 2, P.coldWall, { ao: 0.9 });
      const dw = 3.4;
      const dx = INTERIOR.coldDoor.x;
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
      for (const bx of INTERIOR.sortBayXs) {
        const px = bx + 0.55;
        eq.block(0.12, 1.35, 0.12, px, FLOOR_Y, WALK.sortStandZ, '#7d879a');
        eq.box(0.42, 0.3, 0.05, px, FLOOR_Y + 1.3, WALK.sortStandZ + 0.1, '#2b2f3a');
        eq.box(0.3, 0.2, 0.02, px, FLOOR_Y + 1.3, WALK.sortStandZ + 0.13, '#5fd38d');
        eq.block(0.3, 0.22, 0.26, px, FLOOR_Y + 0.9, WALK.sortStandZ - 0.05, '#e4e9f2');
        eq.block(0.08, 0.16, 0.05, px - 0.1, FLOOR_Y + 0.55, WALK.sortStandZ + 0.08, '#f2c230');
      }
      if (this.sorter) {
        // the automated sorter: a conveyor with a scan tunnel at the east end of the lanes, feeding the label printers
        const cx = INTERIOR.sortBayXs[INTERIOR.sortBayXs.length - 1]! + 1.5;
        eq.block(0.9, 0.75, INTERIOR.sortSlotZ.north - INTERIOR.sortSlotZ.south + 0.6, cx, FLOOR_Y, INTERIOR.sortLaneZ, P.conveyor, { top: 1.08 });
        for (const sgn of [-1, 1]) eq.box(0.06, 0.05, INTERIOR.sortSlotZ.north - INTERIOR.sortSlotZ.south + 0.6, cx + sgn * 0.42, FLOOR_Y + 0.8, INTERIOR.sortLaneZ, '#6f7a8f');
        eq.block(1.6, 2.2, 1.4, cx, FLOOR_Y, INTERIOR.sortLaneZ, P.wallBlue, { ao: 0.9 });
        eq.box(0.04, 0.25, 1.0, cx + 0.81, FLOOR_Y + 1.7, INTERIOR.sortLaneZ, '#1f9d62');
        for (let k = 0; k < 3; k++) carton(eq, 0.5, 0.4, 0.5, cx, FLOOR_Y + 0.75, INTERIOR.sortSlotZ.south + 0.2 + k * 1.1, P.carton, k === 1);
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
    // dispatch office east of the corridor
    {
      const ox = 0.1;
      const oz = (hallZ0 + hallZ1) / 2 - 0.2;
      const ow = 2.8;
      const od = 3.0;
      eq.block(ow, 1.0, od, ox, FLOOR_Y, oz, P.office, { ao: 0.86 });
      eq.block(ow - 0.04, 1.05, od - 0.04, ox, FLOOR_Y + 1.0, oz, '#c3d5da');
      eq.block(ow + 0.2, 0.16, od + 0.2, ox, FLOOR_Y + 2.05, oz, P.officeTrim);
      for (const dx of [-ow / 2, -ow / 6, ow / 6, ow / 2]) eq.block(0.06, 1.06, od + 0.02, ox + dx, FLOOR_Y + 1.0, oz, '#9aa5b7');
      eq.box(0.05, 1.9, 0.85, ox - ow / 2 - 0.02, FLOOR_Y + 0.95, oz + 0.75, '#2d3a5c');
      eq.block(1.2, 0.5, 0.5, ox + 0.5, FLOOR_Y + 2.21, oz - 0.6, P.hvac);
      // empty pallet stack beside the office
      for (let k = 0; k < 7; k++) pallet(eq, -2.3, FLOOR_Y + k * PALLET_TOP, hallZ0 + 0.2);
    }
    // break area: a long table with benches, lockers, a coffee machine; the breakroom levels build on it
    {
      const t = BREAK_TABLE;
      const ba = WALK.breakArea;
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
        const lx = -2.15 + k * 0.42;
        eq.block(0.4, 1.9, 0.42, lx, FLOOR_Y, -22.0, k % 2 ? '#5d84f6' : '#3864f0', { ao: 0.9 });
        eq.box(0.04, 0.16, 0.02, lx + 0.12, FLOOR_Y + 1.1, -21.78, '#e9edf5');
      }
      // coffee machine by the door
      eq.block(0.55, 1.65, 0.5, 1.25, FLOOR_Y, -18.0, '#2b2f3a', { ao: 0.9 });
      eq.box(0.04, 0.4, 0.34, 0.97, FLOOR_Y + 1.1, -18.0, '#c8473d');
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
        glass(ba.x0, ba.z0, 0.2, ba.z0); // north, up to the doorway
        glass(ba.x0, ba.z1, 0.3, ba.z1); // south, up to the staff door
        for (const [px, pz] of [
          [ba.x0, ba.z0],
          [ba.x0, ba.z1],
          [0.2, ba.z0],
          [0.3, ba.z1],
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
        eq.rbox(1.9, 0.42, 0.6, 0.12, -0.45, FLOOR_Y + 0.21, -17.78, '#2d3a5c', { ao: 0.85 });
        eq.rbox(1.9, 0.35, 0.18, 0.08, -0.45, FLOOR_Y + 0.6, -17.5, '#2d3a5c');
        eq.box(0.05, 0.7, 1.2, ba.x0 + 0.08, FLOOR_Y + 1.6, -21.1, '#1d222c');
        eq.box(0.02, 0.6, 1.1, ba.x0 + 0.11, FLOOR_Y + 1.6, -21.1, '#5a7ff0');
        eq.cyl(0.18, 0.2, 1.0, 10, 1.3, FLOOR_Y + 0.5, -21.6, '#e9edf5');
        eq.cyl(0.14, 0.14, 0.5, 10, 1.3, FLOOR_Y + 1.25, -21.6, '#b9d2fb');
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
    plainWall('N', x0, z0, x1, z0);
    const west = plainWall('W', x0, z0, x0, z1);
    // the staff door, its canopy and the sign over it (a rib through them would also flicker against the door's face)
    const east = plainWall('E', x1, z0, x1, z1, [[WALK.doorIn.z - 1.2, WALK.doorIn.z + 1.2]]);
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

    // dock wall with openings
    const south = mkSide('S');
    {
      const g = new GeoBuilder();
      const d = new GeoBuilder();
      const lamps = new GeoBuilder();
      const pools: { x: number; z: number; r: number }[] = [];
      const zW = z1;
      const openings = DOCK_XS.map((x, i) => ({ x, open: built.has(i) }));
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
          const door = (x: number) => openings.some((o) => o.open && Math.abs(Math.abs(x - o.x) - DOOR_WIDTH / 2) < 1e-6);
          const bp = p <= x0 - T / 2 + 1e-6 ? p - 0.01 : door(p) ? p + 0.01 : p;
          const bq = q >= x1 + T / 2 - 1e-6 ? q + 0.01 : door(q) ? q - 0.01 : q;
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
          d.block(DOOR_WIDTH + 0.5, 0.25, 0.3, o.x, top, zW + 0.2, P.trimNavy);
          for (const s of [-1, 1]) d.block(0.25, DOOR_HEIGHT, 0.3, o.x + s * (DOOR_WIDTH / 2 + 0.12), FLOOR_Y, zW + 0.2, P.trimNavy);
          d.block(DOOR_WIDTH + 1.1, 0.5, 0.7, o.x, top + 0.25, zW + 0.5, P.shelter);
          for (const s of [-1, 1]) d.block(0.45, DOOR_HEIGHT - 0.4, 0.7, o.x + s * (DOOR_WIDTH / 2 + 0.32), FLOOR_Y + 0.2, zW + 0.5, P.shelter);
          // yellow bollards with black bands, clear of a trailer backing up to the door
          for (const s of [-1, 1]) {
            const bx = o.x + s * (DOOR_WIDTH / 2 + 0.95);
            posts.cyl(0.12, 0.13, 1.15, 10, bx, 0.575, zW + 0.75, P.hazard, { ao: 0.8 });
            for (const by of [0.62, 0.92]) posts.cyl(0.125, 0.125, 0.1, 10, bx, by, zW + 0.75, P.hazardDark);
          }
          // the driver's signal housing on the east bollard (its lamp is per dock, below): over the bollard's cap
          posts.box(0.32, 0.12, 0.32, o.x + SIGNAL.dx, SIGNAL.housingY, zW + SIGNAL.dz, P.trimNavy);
          // dock floodlight (lights up after dark)
          lamps.box(0.35, 0.22, 0.35, o.x + DOOR_WIDTH / 2 + 0.9, top - 0.3, zW + 0.4, '#e9edf5');
          pools.push({ x: o.x, z: zW + 3.6, r: 5 });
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
        if (l > c2 + 1.2) ribs(g, c2, zW, l, zW, 0, 1, BAND, RIB_TOP);
        c2 = o.x + DOOR_WIDTH / 2 + (o.open ? 0.7 : 0);
      }
      ribs(g, c2, zW, x1, zW, 0, 1, BAND, RIB_TOP);
      south.solid.add(mesh(g.build(), claddingMaterial()));
      south.details.add(mesh(d.build()));
      if (!lamps.empty) south.details.add(mesh(lamps.build(), glowingMaterial()));
      // on the apron, so they stay when the wall is cut away
      this.group.add(lightPools(pools));
      if (!posts.empty) this.group.add(mesh(posts.build()));
      // roll-up doors, plates and status lights per dock
      for (const dk of L.docks) {
        const door = new THREE.Mesh(new THREE.PlaneGeometry(DOOR_WIDTH - 0.06, DOOR_HEIGHT - 0.05), this.doorMat);
        door.position.set(dk.x, FLOOR_Y + DOOR_HEIGHT / 2, zW + T / 2 + 0.01);
        door.castShadow = false;
        door.receiveShadow = true;
        door.material.map!.repeat.set(1, 3);
        south.details.add(door);
        const plate = new THREE.Mesh(new THREE.PlaneGeometry(1.5, 0.75), new THREE.MeshBasicMaterial({ map: dockPlate(dk.number) }));
        plate.position.set(dk.x, FLOOR_Y + DOOR_HEIGHT + 1.15, zW + 0.9);
        south.details.add(plate);
        // GOODS IN / GOODS OUT beside the number, for a door kept to one kind of truck
        const mode = this.conveyors.includes(dk.id) ? ['GOODS IN', '#1f9d62'] : this.outbound.includes(dk.id) ? ['GOODS OUT', '#2554e8'] : null;
        if (mode) {
          const mp = new THREE.Mesh(new THREE.PlaneGeometry(1.6, 0.4), new THREE.MeshBasicMaterial({ map: dockModePlate(mode[0]!, mode[1]!) }));
          mp.position.set(dk.x + 1.7, FLOOR_Y + DOOR_HEIGHT + 1.15, zW + 0.9);
          south.details.add(mp);
        }
        const lightMat = new THREE.MeshBasicMaterial({ color: '#1f9d62' });
        const light = new THREE.Mesh(new THREE.SphereGeometry(0.17, 10, 8), lightMat);
        light.position.set(dk.x - DOOR_WIDTH / 2 - 0.9, FLOOR_Y + DOOR_HEIGHT - 0.3, zW + 0.45);
        south.details.add(light);
        // the same light on the bollard, on the apron: the wall's goes with it when the wall is cut away (the
        // Operations view, the roof lifted), and this one is what a driver backing up looks at anyway
        const signalMat = new THREE.MeshBasicMaterial({ color: '#1f9d62' });
        const signal = new THREE.Mesh(new THREE.SphereGeometry(SIGNAL.lampR, 12, 8), signalMat);
        signal.name = `dock-signal:${dk.id}`;
        signal.position.set(dk.x + SIGNAL.dx, SIGNAL.lampY, zW + SIGNAL.dz);
        this.group.add(signal);
        this.doors.push({ dockId: dk.id, door, light, lightMat, signal, signalMat, open: 0 });
      }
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
      const dz = WALK.doorIn.z;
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
    const hvacs = (
      [
        [-38, -40],
        [-26, -40],
        [-14, -40],
        [-4, -40],
        [-32, -19],
        [-8, -19],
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
    for (const vx of [-44, -36, -22, -12, 0]) {
      if (vx + 0.4 > edge) continue;
      r.cyl(0.28, 0.28, 0.6, 10, vx, H + 0.35, -16.5, P.hvac);
      r.cone(0.36, 0.2, 10, vx, H + 0.75, -16.5, P.hvacDark);
    }
    r.block(1.2, 0.5, 1.2, hatchX, H + 0.1, z0 + 3, P.hvac, { ao: 0.9 });
    r.box(1.3, 0.06, 1.3, hatchX, H + 0.63, z0 + 3, P.hvacDark);
    // the company's roundel painted in the middle of its roof: a white ring with the blue disc inside it
    const logoX = partial ? (x0 + edge) / 2 : -20;
    r.cyl(3.2, 3.2, 0.06, 32, logoX, H + 0.27, -30, P.roofTrim);
    r.cyl(2.5, 2.5, 0.06, 32, logoX, H + 0.3, -30, P.wallBlue);
    const roofMesh = new THREE.Mesh(r.build(), this.roofMat);
    roofMesh.castShadow = true;
    roofMesh.receiveShadow = true;
    this.roof.add(roofMesh);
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
    const tracks = mesh(
      decalQuads(L.docks.map((d) => ({ x: d.x, z: DOCK_WALL_Z - 1.7, w: 1.9, d: 3.2, rot: 0 })), FLOOR_Y + 0.012),
      floorDecalMaterial(doorTracksTexture()),
      'none',
    );
    tracks.name = 'floor-door-tracks';
    tracks.renderOrder = 1;
    this.interior.add(tracks);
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
  update(dt: number, s: GameState, camDir: { x: number; z: number }, cutTarget: number): void {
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
    const transparent = rc > 0.01;
    if (this.roofMat.transparent !== transparent) {
      this.roofMat.transparent = transparent;
      this.roofMat.needsUpdate = true;
    }
    this.roofMat.opacity = 1 - rc;
    this.roofMat.depthWrite = rc < 0.5;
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

  /** How cut away the building currently is (0..1) — used to gate interior picking. */
  get cutAmount(): number {
    return this.roofCut;
  }
}

export { vertexColorMaterial };
