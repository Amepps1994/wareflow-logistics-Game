/**
 * Static scenery: ground, public road, yard paving and paint, fence, gate
 * house, office, trees, light poles and props, plus surroundings that depend
 * on the site: city blocks (Southfield), a river quay (Riverside), a container
 * harbour (Eastport) or an interstate with a trailer park (Regional).
 * Everything is merged into a handful of vertex-coloured meshes.
 */
import * as THREE from 'three';
import { GeoBuilder, groundMaterial, mesh, planarUV } from '../geo';
import { P, shade } from '../palette';
import { APRON, BUILDING as CLASSIC_BUILDING, GATE_OPENING, HUB, LANES, SITE as CLASSIC_SITE, STALL_XS, STALL_Z } from '../../layout/siteLayout';
import { footpathX } from '../../layout/walkways';
import { arrowTexture, concreteTexture, floorNumber, grainTexture, wallSign } from '../textures';
import { siteDef, type Scenery } from '../../config/sites';
import { ContactShadows } from '../contactShadows';
import { glowingMaterial, lightPools, litMaterial, type PoolSpot } from '../nightLights';
import { PALLET_TOP, loadInto, pallet } from '../models/cargo';
import { buildYardWear } from '../yardWear';

/** Metres of ground per repeat of the concrete (two slabs) and the open-ground grain. */
const CONCRETE_TILE = 10;
const GRAIN_TILE = 16;

/**
 * The lawns along the office block's south face (x ranges), from its wall (z) out 1.2 m: either side of the door,
 * clear of the walk in from the car park (layout/walkways.ts, car → officeDoor) and of the canopy's posts.
 */
const OFFICE_LAWN_Z = 22.5;
const OFFICE_LAWNS: readonly (readonly [number, number])[] = [
  [33.1, 35.3],
  [38.0, 45.0],
];

function rng(seed: number) {
  let s = seed;
  return () => {
    s = (s * 1664525 + 1013904223) % 4294967296;
    return s / 4294967296;
  };
}

export function buildStaticWorld(siteId: string, hub = false): THREE.Group {
  const scenery: Scenery = siteDef(siteId).scenery;
  // the parcel hub stands in a longer, deeper building with a second yard behind its north wall
  const SITE = hub ? HUB.site : CLASSIC_SITE;
  const BUILDING = hub ? HUB.building : CLASSIC_BUILDING;
  const root = new THREE.Group();
  root.name = `static-world:${siteId}`;

  // --- ground & paving (receive shadows only) ------------------------------------
  // open ground, lawns, the road and the asphalt of the yard carry a fine grain; the dock apron and the pavements
  // are concrete slabs; paint goes on top untextured
  const land = new GeoBuilder();
  const pave = new GeoBuilder();
  const g = new GeoBuilder();
  land.flat(900, 900, 0, 0, 0, P.ground);
  land.flat(SITE.x1 - SITE.x0, SITE.z1 - SITE.z0, (SITE.x0 + SITE.x1) / 2, 0.01, (SITE.z0 + SITE.z1) / 2, P.sitePaving);
  // grass verges inside the fence
  land.flat(SITE.x1 - SITE.x0, 3, (SITE.x0 + SITE.x1) / 2, 0.015, SITE.z0 + 1.5, P.grass);
  land.flat(3, SITE.z1 - SITE.z0, SITE.x0 + 1.5, 0.015, (SITE.z0 + SITE.z1) / 2, P.grass);
  land.flat(GATE_OPENING.x0 - SITE.x0, 3.2, (SITE.x0 + GATE_OPENING.x0) / 2, 0.015, SITE.z1 - 1.6, P.grass);
  // lawns along the office block's south face, either side of its door
  for (const [x0, x1] of OFFICE_LAWNS) land.flat(x1 - x0, 1.2, (x0 + x1) / 2, 0.018, OFFICE_LAWN_Z + 0.6, P.grass);
  // public road with sidewalks and verges
  const road = LANES.road;
  land.flat(road.x1 - road.x0 + 200, road.half * 2, 0, 0.02, road.z, P.road);
  pave.flat(road.x1 - road.x0 + 200, 2.4, 0, 0.03, road.z - road.half - 1.2, P.sidewalk);
  pave.flat(road.x1 - road.x0 + 200, 2.4, 0, 0.03, road.z + road.half + 1.2, P.sidewalk);
  land.flat(road.x1 - road.x0 + 200, 2.6, 0, 0.02, road.z + road.half + 3.7, P.grass);
  // the verge along the fence stops either side of the yard's entrance lane, which crosses it at the same height
  const reach = road.x1 + 100; // as far as the road runs either way
  const lane0 = LANES.spine.x - 4.5;
  const lane1 = LANES.spine.x + 4.5;
  land.flat(lane0 + reach, 1.0, (lane0 - reach) / 2, 0.02, SITE.z1 + 0.7, P.grass);
  land.flat(reach - lane1, 1.0, (lane1 + reach) / 2, 0.02, SITE.z1 + 0.7, P.grass);
  // road paint
  g.dashed(road.x0 - 100, road.z, road.x1 + 100, road.z, 0.22, 0.035, P.laneWhite, 4, 4);
  g.line(road.x0 - 100, road.z - road.half + 0.35, road.x1 + 100, road.z - road.half + 0.35, 0.16, 0.035, P.laneWhite);
  g.line(road.x0 - 100, road.z + road.half - 0.35, road.x1 + 100, road.z + road.half - 0.35, 0.16, 0.035, P.laneWhite);
  // crosswalk stripes across the site entrance
  for (let i = 0; i < 8; i++) g.flat(0.7, 2.2, LANES.spine.x - 4.2 + i * 1.2, 0.04, road.z - road.half - 1.2, P.laneWhite);

  // yard lanes (a darker asphalt) and markings; the apron in front of the doors is concrete
  const lane = (x0: number, z0: number, x1: number, z1: number) => land.flat(x1 - x0, z1 - z0, (x0 + x1) / 2, 0.02, (z0 + z1) / 2, P.apron);
  lane(LANES.dock.x0 - 4.5, LANES.dock.z - LANES.dock.half, LANES.dock.x1 + 4.5, LANES.dock.z + LANES.dock.half);
  lane(LANES.aisle.x0 - 4.5, LANES.aisle.z - LANES.aisle.half, LANES.aisle.x1 + 4.5, LANES.aisle.z + LANES.aisle.half);
  lane(LANES.spine.x - 4.5, LANES.dock.z - LANES.dock.half, LANES.spine.x + 4.5, SITE.z1 + 3.5);
  lane(LANES.connector.x - 4.5, LANES.dock.z - LANES.dock.half, LANES.connector.x + 4.5, LANES.aisle.z + LANES.aisle.half);
  pave.flat(BUILDING.x1 - BUILDING.x0, APRON.z1 + 0.3 - APRON.z0, (BUILDING.x0 + BUILDING.x1) / 2, 0.02, (APRON.z0 + APRON.z1 + 0.3) / 2, P.dockApron);
  if (hub) {
    // the north yard: the connector runs on round the west end of the building to a dock lane behind its north
    // wall, with a concrete apron in front of the inbound doors
    const nl = HUB.northLane;
    lane(nl.x0 - 4.5, nl.z - nl.half, nl.x1 + 4.5, nl.z + nl.half);
    lane(LANES.connector.x - 4.5, nl.z - nl.half, LANES.connector.x + 4.5, LANES.dock.z - LANES.dock.half);
    pave.flat(BUILDING.x1 - BUILDING.x0, HUB.northApron.z0 - HUB.northApron.z1 + 0.3, (BUILDING.x0 + BUILDING.x1) / 2, 0.02, (HUB.northApron.z0 + HUB.northApron.z1 - 0.3) / 2, P.dockApron);
    g.dashed(nl.x0, nl.z, nl.x1 - 5, nl.z, 0.18, 0.03, P.laneWhite, 2.4, 2.2);
    g.dashed(LANES.connector.x, nl.z + 5, LANES.connector.x, LANES.dock.z - 5, 0.18, 0.03, P.laneWhite, 2.4, 2.2);
  }
  g.dashed(LANES.dock.x0, LANES.dock.z, LANES.dock.x1 - 5, LANES.dock.z, 0.18, 0.03, P.laneWhite, 2.4, 2.2);
  g.dashed(LANES.aisle.x0, LANES.aisle.z, LANES.aisle.x1 - 5, LANES.aisle.z, 0.18, 0.03, P.laneWhite, 2.4, 2.2);
  g.dashed(LANES.spine.x, LANES.dock.z + 5, LANES.spine.x, LANES.aisle.z - 5, 0.18, 0.03, P.laneWhite, 2.4, 2.2);
  // up to the pavement, not onto it (it lies at the same height as the paint)
  g.dashed(LANES.spine.x, LANES.aisle.z + 5, LANES.spine.x, SITE.z1 + 1, 0.18, 0.03, P.laneWhite, 2.4, 2.2);
  g.dashed(LANES.connector.x, LANES.dock.z + 5, LANES.connector.x, LANES.aisle.z - 5, 0.18, 0.03, P.laneWhite, 2.4, 2.2);
  // stop lines at the gate
  g.line(LANES.spine.x + 0.3, LANES.gateZ + 0.5, LANES.spine.x + 4.3, LANES.gateZ + 0.5, 0.4, 0.035, P.laneWhite);
  g.line(LANES.spine.x - 4.3, LANES.gateZ - 0.5, LANES.spine.x - 0.3, LANES.gateZ - 0.5, 0.4, 0.035, P.laneWhite);
  // staff footpaths: car park → personnel door, and to the gate booth
  {
    const path = (ax: number, az: number, bx: number, bz: number) => {
      const horiz = Math.abs(az - bz) < 1e-3;
      const len = (horiz ? Math.abs(bx - ax) : Math.abs(bz - az)) + 1.4;
      pave.flat(horiz ? len : 1.4, horiz ? 1.4 : len, (ax + bx) / 2, 0.025, (az + bz) / 2, P.footpath);
      if (horiz) for (const o of [-0.7, 0.7]) g.line(ax, az + o, bx, bz + o, 0.08, 0.03, P.laneWhite);
      else for (const o of [-0.7, 0.7]) g.line(ax + o, az, bx + o, bz, 0.08, 0.03, P.laneWhite);
    };
    const px = footpathX({ building: BUILDING });
    path(33.0, 27.4, px, 27.4);
    path(px, 27.4, px, -16.6);
    path(px, -16.6, BUILDING.x1 + 0.6, -16.6);
    path(33.0, 27.4, 33.0, LANES.gateZ - 4.4);
    path(34.0, LANES.gateZ - 4.4, px, LANES.gateZ - 4.4);
    // the north car park's aisle, and the pavement route in through the gate
    path(px, -3.75, 33.6, -3.75);
    path(31.0, LANES.gateZ - 3.0, 31.0, LANES.gateZ + 2.6);
  }
  // (the dock bays on the apron are painted by the apron layer, for the doors the building has: layers/apron.ts)
  // staging stalls
  for (const x of STALL_XS) {
    g.outline(x - 1.85, STALL_Z.north, x + 1.85, STALL_Z.south, 0.14, 0.035, P.stallLine);
  }
  const ground = mesh(planarUV(land.build(), GRAIN_TILE), groundMaterial(grainTexture()), 'receive');
  ground.name = 'ground';
  const paving = mesh(planarUV(pave.build(), CONCRETE_TILE), groundMaterial(concreteTexture()), 'receive');
  paving.name = 'paving';
  const paint = mesh(g.build(), undefined, 'receive');
  paint.name = 'paint';
  root.add(ground, paving, paint);
  // wheel paths, patched asphalt and (after rain) standing water: render/yardWear.ts
  root.add(buildYardWear(siteId, hub));

  // painted numbers & arrows (decals)
  const decals = new THREE.Group();
  const decal = (tex: THREE.Texture, w: number, h: number, x: number, z: number, rot = 0, opacity = 0.9) => {
    const m = new THREE.Mesh(
      new THREE.PlaneGeometry(w, h),
      litMaterial({ map: tex, transparent: true, opacity, depthWrite: false }),
    );
    m.rotation.x = -Math.PI / 2;
    m.rotation.z = rot;
    m.position.set(x, 0.05, z);
    m.renderOrder = 1;
    decals.add(m);
  };
  STALL_XS.forEach((x, i) => decal(floorNumber(`S${i + 1}`, '#e7b73a'), 2.4, 2.4, x, STALL_Z.north + 2.2, 0, 0.85));
  const arrow = arrowTexture();
  // lane direction arrows (right-hand traffic)
  for (const x of [-40, -10, 14]) {
    decal(arrow, 1.2, 2.4, x, LANES.dock.west, Math.PI / 2, 0.75);
    decal(arrow, 1.2, 2.4, x - 6, LANES.dock.east, -Math.PI / 2, 0.75);
  }
  for (const x of [-44, -12, 12]) {
    decal(arrow, 1.2, 2.4, x, LANES.aisle.west, Math.PI / 2, 0.75);
    decal(arrow, 1.2, 2.4, x - 6, LANES.aisle.east, -Math.PI / 2, 0.75);
  }
  decal(arrow, 1.2, 2.4, LANES.spine.north, 22, 0, 0.75);
  decal(arrow, 1.2, 2.4, LANES.spine.south, 16, Math.PI, 0.75);
  root.add(decals);

  // --- fence ---------------------------------------------------------------------------
  const f = new GeoBuilder();
  const fenceH = 2.1;
  const postsAlong = (ax: number, az: number, bx: number, bz: number) => {
    const len = Math.hypot(bx - ax, bz - az);
    const n = Math.max(1, Math.round(len / 3));
    for (let i = 0; i <= n; i++) {
      const t = i / n;
      f.block(0.1, fenceH, 0.1, ax + (bx - ax) * t, 0, az + (bz - az) * t, P.fencePost);
    }
    const midx = (ax + bx) / 2;
    const midz = (az + bz) / 2;
    const horiz = Math.abs(bz - az) < 1e-3;
    for (const y of [0.25, fenceH - 0.05]) f.box(horiz ? len : 0.06, 0.06, horiz ? 0.06 : len, midx, y, midz, P.fencePost);
  };
  postsAlong(SITE.x0, SITE.z0, SITE.x1, SITE.z0);
  postsAlong(SITE.x0, SITE.z0, SITE.x0, SITE.z1);
  postsAlong(SITE.x1, SITE.z0, SITE.x1, SITE.z1);
  postsAlong(SITE.x0, SITE.z1, GATE_OPENING.x0, SITE.z1);
  postsAlong(GATE_OPENING.x1, SITE.z1, SITE.x1, SITE.z1);
  root.add(mesh(f.build()));
  const meshMat = new THREE.MeshLambertMaterial({ color: P.fenceMesh, transparent: true, opacity: 0.32, depthWrite: false, side: THREE.DoubleSide });
  const panels = new THREE.Group();
  const panel = (ax: number, az: number, bx: number, bz: number) => {
    const len = Math.hypot(bx - ax, bz - az);
    const m = new THREE.Mesh(new THREE.PlaneGeometry(len, fenceH - 0.3), meshMat);
    m.position.set((ax + bx) / 2, fenceH / 2 + 0.05, (az + bz) / 2);
    m.rotation.y = -Math.atan2(bz - az, bx - ax);
    panels.add(m);
  };
  panel(SITE.x0, SITE.z0, SITE.x1, SITE.z0);
  panel(SITE.x0, SITE.z0, SITE.x0, SITE.z1);
  panel(SITE.x1, SITE.z0, SITE.x1, SITE.z1);
  panel(SITE.x0, SITE.z1, GATE_OPENING.x0, SITE.z1);
  panel(GATE_OPENING.x1, SITE.z1, SITE.x1, SITE.z1);
  root.add(panels);

  // --- buildings & props (cast + receive) ---------------------------------------------
  const b = new GeoBuilder();
  // windows and lamp heads that light up after dark
  const lit = new GeoBuilder();
  const pools: PoolSpot[] = [];
  const contact = new ContactShadows();
  const CY = 0.045;
  const T = BUILDING.wall;
  contact.around(BUILDING.x0 - T / 2, BUILDING.z0 - T / 2, BUILDING.x1 + T / 2, BUILDING.z1 + T / 2, 2.6, 0.3, CY);
  // gatehouse
  const gx = LANES.spine.x + 8;
  const gz = LANES.gateZ;
  b.block(4, 0.25, 5, gx, 0, gz, P.curb);
  b.rbox(3.2, 2.7, 4, 0.12, gx, 1.6, gz, P.office, { ao: 0.82 });
  b.box(3.5, 0.25, 4.4, gx, 3.05, gz, P.wallBlue);
  lit.box(0.06, 1.0, 2.6, gx - 1.62, 2.0, gz, P.window);
  lit.box(2.2, 1.0, 0.06, gx, 2.0, gz + 2.02, P.window);
  // its sign facing the road, over the window drivers pull up to, and the counter's sill under the lane-side window
  const gateSign = new THREE.Mesh(new THREE.PlaneGeometry(2.0, 0.44), new THREE.MeshBasicMaterial({ map: wallSign('Gatehouse', 'All drivers report here'), transparent: true }));
  gateSign.position.set(gx, 2.69, gz + 2.07);
  root.add(gateSign);
  b.box(0.06, 0.08, 1.2, gx - 1.63, 1.42, gz, '#9aa5b7');
  contact.aroundBox(gx, gz, 4, 5, 1.3, 0.24, CY);
  pools.push({ x: gx - 2.5, z: gz + 1.5, r: 5.5 });
  // traffic island & bollards between the gate lanes
  b.block(0.9, 0.18, 9, LANES.spine.x, 0, gz, P.curb);
  for (const z of [gz - 4, gz + 4]) b.block(0.22, 0.9, 0.22, LANES.spine.x, 0.18, z, P.laneYellow);
  // barrier posts (arms are animated elsewhere)
  b.block(0.5, 1.1, 0.5, LANES.spine.x + 5.0, 0, gz + 0.3, '#e9edf5');
  b.block(0.5, 1.1, 0.5, LANES.spine.x - 5.0, 0, gz - 0.3, '#e9edf5');
  // site sign by the entrance: the company's name and the site's, on the road side and the yard side
  b.block(0.2, 2.4, 0.2, GATE_OPENING.x0 - 3.6, 0, SITE.z1 + 1.2, P.fencePost);
  b.block(0.2, 2.4, 0.2, GATE_OPENING.x0 - 0.6, 0, SITE.z1 + 1.2, P.fencePost);
  b.box(3.6, 1.2, 0.18, GATE_OPENING.x0 - 2.1, 2.3, SITE.z1 + 1.2, P.wallBlue);
  const signFace = new THREE.MeshBasicMaterial({ map: wallSign('WareFlow', siteDef(siteId).name), transparent: true });
  for (const side of [1, -1]) {
    const face = new THREE.Mesh(new THREE.PlaneGeometry(3.36, 0.84), signFace);
    face.position.set(GATE_OPENING.x0 - 2.1, 2.3, SITE.z1 + 1.2 + side * 0.12);
    if (side < 0) face.rotation.y = Math.PI;
    face.name = 'site-sign';
    root.add(face);
  }

  // (the office block and the staff car park are drawn by the site layer, since what the company rents and how
  // many bays it has change, and the cars come and go with the shifts: render/layers/site.ts)

  // containers yard (north-east)
  const container = (x: number, z: number, y: number, color: string, rotY = 0) => {
    b.block(6.1, 2.6, 2.44, x, y, z, color, { ao: 0.82, ry: rotY });
    if (y === 0) contact.aroundBox(x, z, 6.1, 2.44, 1.2, 0.26, CY, rotY !== 0);
    for (let k = -2; k <= 2; k++) {
      const off = k * 1.15;
      b.box(0.08, 2.4, 2.48, x + Math.cos(rotY) * off, y + 1.3, z - Math.sin(rotY) * off, shade(color, 0.82), { ry: rotY, ao: 0.9 });
    }
  };
  if (hub) {
    // the hub's building stands where the classic yard's corner was: its containers and trailers wait along the north
    // fence instead, past the north dock lane, and the pallets outside stand east of the building
    const fz = SITE.z0 + 3.6;
    if (scenery === 'harbour') {
      for (let k = 0; k < 3; k++) {
        container(22 + k * 8, fz, 0, P.trailerWhite);
        b.box(0.9, 1.4, 0.5, 22 + k * 8 + 3.3, 1.3, fz, '#5b7fd6');
      }
      container(22, fz, 2.62, P.trailerWhite);
    } else if (scenery === 'interstate') {
      for (let k = 0; k < 2; k++) {
        const tx = 16 + k * 14;
        b.block(12.5, 3.0, 2.5, tx, 1.1, fz, P.trailerWhite, { ao: 0.86 });
        contact.aroundBox(tx, fz, 12.5, 2.5, 1.0, 0.2, CY);
        b.box(12.6, 0.35, 2.55, tx, 3.0, fz, k === 1 ? P.hullRed : P.craneBlue);
        for (const x of [tx - 4.6, tx - 3.4]) b.cyl(0.5, 0.5, 2.6, 10, x, 0.5, fz, P.tyre, { rx: Math.PI / 2 });
        b.block(0.15, 1.1, 0.15, tx + 5.4, 0, fz - 0.9, '#8e98ab');
        b.block(0.15, 1.1, 0.15, tx + 5.4, 0, fz + 0.9, '#8e98ab');
      }
    } else {
      container(22, fz, 0, P.container1);
      container(22, fz, 2.62, P.container3);
      container(30, fz, 0, P.container2);
      container(38, fz, 0, P.container1);
    }
    for (const [x, z] of [
      [40.5, -18],
      [42, -18],
      [40.5, -20],
    ] as const) {
      pallet(b, x, 0, z);
      loadInto(b, 'cartons', x, 0, z, P.carton);
      contact.aroundBox(x, z, 1.2, 1.0, 0.6, 0.26, CY);
    }
    for (let k = 0; k < 5; k++) pallet(b, 42, k * PALLET_TOP, -28);
    contact.aroundBox(42, -28, 1.2, 1.0, 0.6, 0.26, CY);
  } else if (scenery === 'harbour') {
    // reefer containers on power points
    for (let k = 0; k < 4; k++) {
      container(22 + (k % 2) * 8, -45 + Math.floor(k / 2) * 2.7, 0, P.trailerWhite);
      b.box(0.9, 1.4, 0.5, 22 + (k % 2) * 8 + 3.3, 1.3, -45 + Math.floor(k / 2) * 2.7, '#5b7fd6');
    }
    container(22, -45, 2.62, P.trailerWhite);
    for (const z of [-46, -42]) b.block(0.35, 1.2, 0.35, 36, 0, z, '#9aa5b7');
  } else if (scenery === 'interstate') {
    // drop trailers waiting for pickup
    for (let k = 0; k < 3; k++) {
      const tz = -46 + k * 3.4;
      b.block(12.5, 3.0, 2.5, 30, 1.1, tz, P.trailerWhite, { ao: 0.86 });
      contact.aroundBox(30, tz, 12.5, 2.5, 1.0, 0.2, CY);
      b.box(12.6, 0.35, 2.55, 30, 3.0, tz, k === 1 ? P.hullRed : P.craneBlue);
      for (const x of [25.4, 26.6]) b.cyl(0.5, 0.5, 2.6, 10, x, 0.5, tz, P.tyre, { rx: Math.PI / 2 });
      b.block(0.15, 1.1, 0.15, 35.4, 0, tz - 0.9, '#8e98ab');
      b.block(0.15, 1.1, 0.15, 35.4, 0, tz + 0.9, '#8e98ab');
    }
  } else {
    container(22, -44, 0, P.container1);
    container(22, -41.3, 0, P.container2);
    container(22, -44, 2.62, P.container3);
    container(30, -46, 0, P.container2);
    container(30, -43.3, 0, P.container1);
    container(38, -38, 0, P.container3, Math.PI / 2);
  }
  // pallets of cartons waiting outside near the building, and a stack of empty pallets (the hub's stand above)
  if (!hub) {
    for (const [x, z] of [
      [18.5, -18],
      [20, -18],
      [18.5, -20],
    ] as const) {
      pallet(b, x, 0, z);
      loadInto(b, 'cartons', x, 0, z, P.carton);
      contact.aroundBox(x, z, 1.2, 1.0, 0.6, 0.26, CY);
    }
    for (let k = 0; k < 5; k++) pallet(b, 24, k * PALLET_TOP, -28);
    contact.aroundBox(24, -28, 1.2, 1.0, 0.6, 0.26, CY);
  }
  // landscaping round the edges of the site, clear of every lane, path and bay: a kerb along the inside edge of
  // each verge, a clipped hedge along it, and a lawn with a hedge either side of the office block's door
  {
    const kerb = (ax: number, az: number, bx: number, bz: number) => {
      const horiz = Math.abs(az - bz) < 1e-3;
      const len = horiz ? Math.abs(bx - ax) : Math.abs(bz - az);
      b.block(horiz ? len : 0.2, 0.13, horiz ? 0.2 : len, (ax + bx) / 2, 0, (az + bz) / 2, P.curb, { top: 1.04 });
    };
    const rh = rng(13);
    const hedge = (ax: number, az: number, bx: number, bz: number) => {
      const len = Math.hypot(bx - ax, bz - az);
      const n = Math.max(1, Math.round(len / 1.05));
      for (let i = 0; i <= n; i++) {
        const t = i / n;
        const k = rh();
        const r = 0.5 + k * 0.14;
        b.add(new THREE.IcosahedronGeometry(r, 1), k < 0.4 ? P.hedge : k < 0.75 ? shade(P.hedge, 1.08) : P.hedgeLight, ax + (bx - ax) * t, r * 0.82, az + (bz - az) * t, { ao: 0.62 });
      }
    };
    const vx = SITE.x0 + 3;
    const vzN = SITE.z0 + 3;
    const vzS = SITE.z1 - 3.2;
    const laneEdge = LANES.dock.z - LANES.dock.half;
    const laneEnd = LANES.aisle.z + LANES.aisle.half;
    kerb(vx, vzN, SITE.x1, vzN);
    kerb(vx, vzN, vx, laneEdge - 0.2);
    kerb(vx, laneEnd + 0.2, vx, vzS);
    kerb(SITE.x0, vzS, GATE_OPENING.x0, vzS);
    hedge(SITE.x0 + 2.2, SITE.z0 + 1.5, SITE.x1 - 2.2, SITE.z0 + 1.5);
    hedge(SITE.x0 + 1.5, SITE.z0 + 3.4, SITE.x0 + 1.5, laneEdge - 1.6);
    hedge(SITE.x0 + 1.5, laneEnd + 1.2, SITE.x0 + 1.5, SITE.z1 - 2.4);
    hedge(SITE.x0 + 3.0, SITE.z1 - 1.5, GATE_OPENING.x0 - 6.5, SITE.z1 - 1.5);
    // the office's south face: hedges on the lawn either side of the door (OFFICE_LAWNS)
    for (const [x0, x1] of OFFICE_LAWNS) hedge(x0 + 0.5, OFFICE_LAWN_Z + 0.55, x1 - 0.5, OFFICE_LAWN_Z + 0.55);
  }
  // light poles, each on a plinth
  const pole = (x: number, z: number, dir: number) => {
    b.cyl(0.2, 0.24, 0.3, 8, x, 0.15, z, '#9ba1a7');
    b.cyl(0.09, 0.12, 7.5, 8, x, 3.75, z, '#a9afb5');
    b.box(1.6, 0.1, 0.12, x + dir * 0.7, 7.45, z, '#a9afb5');
    lit.box(0.7, 0.16, 0.36, x + dir * 1.4, 7.38, z, '#eef2f8');
    pools.push({ x: x + dir * 1.4, z, r: 7.5 });
  };
  for (const x of [-48, -28, -8, 12]) pole(x, LANES.dock.z + LANES.dock.half + 0.8, 1);
  for (const x of [-48, -24, 0]) pole(x, LANES.aisle.z + LANES.aisle.half + 0.8, -1);
  pole(LANES.spine.x + 5.2, 28, 1);
  // the north yard's lamps, along the far side of its dock lane
  if (hub) for (const x of [-44, -24, -4, 16]) pole(x, HUB.northLane.z - HUB.northLane.half - 0.8, 1);

  // trees: broadleaves with a crown of several lobes (a lighter one on the sunny side), and the odd conifer
  const rand = rng(7);
  const tree = (x: number, z: number, scale = 1) => {
    const kind = rand();
    const s = scale * (0.85 + rand() * 0.35);
    const col = rand() < 0.33 ? P.treeLight : rand() < 0.5 ? P.treeDark : P.tree;
    if (kind < 0.2) {
      b.cyl(0.1 * s, 0.14 * s, 1.0 * s, 6, x, 0.5 * s, z, P.trunk);
      for (const [y, r] of [
        [1.4, 1.1],
        [2.4, 0.85],
        [3.3, 0.55],
      ] as const)
        b.cone(r * s, 1.3 * s, 8, x, y * s, z, P.treeDark);
      return;
    }
    b.cyl(0.12 * s, 0.16 * s, 1.7 * s, 6, x, 0.85 * s, z, P.trunk);
    b.sphere(1.15 * s, x, 2.55 * s, z, col, 10, 8);
    b.sphere(0.8 * s, x + 0.55 * s, 2.95 * s, z - 0.35 * s, shade(col, 1.08), 9, 7);
    b.sphere(0.75 * s, x - 0.5 * s, 2.75 * s, z + 0.45 * s, shade(col, 0.94), 9, 7);
    if (kind > 0.7) b.sphere(0.6 * s, x + 0.1 * s, 3.55 * s, z + 0.1 * s, col, 8, 6);
  };
  for (let x = LANES.road.x0; x <= LANES.road.x1; x += 9) {
    if (Math.abs(x - LANES.spine.x) < 9) continue;
    tree(x, LANES.road.z + LANES.road.half + 3.6, 1);
    if (x < GATE_OPENING.x0 - 5 || x > GATE_OPENING.x1 + 5) tree(x + 4, SITE.z1 + 1.9, 0.85);
  }
  for (let z = SITE.z0 + 4; z < SITE.z1 - 4; z += 8) tree(SITE.x0 - 3.5, z, 1.1);
  for (let x = SITE.x0 + 4; x < SITE.x1; x += 8) tree(x, SITE.z0 - 3.5, 1.1);
  for (let z = SITE.z0 + 4; z < SITE.z1; z += 9) tree(SITE.x1 + 3.5, z, 1.05);
  // (at the hub the connector runs north past the building and the building reaches to x 36, so the trees that
  // would stand in the lane or inside it are left out)
  for (const [x, z] of [
    [-58, 20],
    [-58, 28],
    [-58, -6],
    [-58, -30],
    [-58, -44],
    [42, 44],
    [36, 44],
    [44, -24],
    [44, -8],
    [16, -50],
  ] as const) {
    if (hub && ((x === -58 && z < 4) || (x === 16 && z === -50))) continue;
    tree(x, z, 1);
  }

  // surrounding city blocks
  const rc = rng(17);
  const block = (x: number, z: number, w: number, d: number, h: number) => {
    b.block(w, h, d, x, 0, z, P.cityBlock, { ao: 0.86 });
    // after dark some floors stay lit
    for (let y = 2.2; y < h - 1; y += 3) {
      const floor = rc() < 0.45 ? lit : b;
      floor.box(w + 0.05, 1.1, d * 0.86, x, y, z, P.cityWindow);
      floor.box(w * 0.86, 1.1, d + 0.05, x, y, z, P.cityWindow);
    }
    b.block(w + 0.2, 0.4, d + 0.2, x, h, z, '#dcdedd');
  };
  const r2 = rng(42);
  for (let x = -150; x <= 150; x += 26) {
    const h = 6 + r2() * 14;
    block(x + r2() * 6, 84 + r2() * 6, 14 + r2() * 6, 12 + r2() * 6, h);
    if (r2() > 0.4) block(x + 8, 112 + r2() * 10, 12, 12, 5 + r2() * 10);
  }
  for (let z = -140; z <= 30; z += 30) {
    const clear = scenery === 'city' || z > SITE.z0 - 12; // water and highway lie to the north elsewhere
    if (clear) block(-100 - r2() * 10, z, 16, 18, 5 + r2() * 12);
    if (scenery !== 'harbour' && scenery !== 'interstate') block(90 + r2() * 10, z + 8, 16, 16, 5 + r2() * 12);
  }
  if (scenery === 'city') for (let x = -60; x <= 60; x += 34) block(x, -100 - r2() * 8, 18, 14, 6 + r2() * 10);
  root.add(mesh(b.build()));
  root.add(mesh(lit.build(), glowingMaterial()), contact.build(), lightPools(pools));
  if (scenery === 'river') root.add(buildRiver(SITE.z0));
  else if (scenery === 'harbour') root.add(buildHarbour(SITE.z0));
  else if (scenery === 'interstate') root.add(buildInterstate(SITE.z0));
  return root;
}

// ---------------------------------------------------------------------------
// Site surroundings
// ---------------------------------------------------------------------------

/** The water's edge: this far north of the site's north fence. */
const BANK_OFFSET = 9;

/** Water to the north of the site with a paved quay along its edge (`BANK_Z`: the quay's edge). */
function waterfront(g: GeoBuilder, b: GeoBuilder, BANK_Z: number, farZ: number): void {
  g.flat(900, BANK_Z - farZ, 0, 0.015, (BANK_Z + farZ) / 2, P.water);
  g.flat(900, (BANK_Z - farZ) * 0.45, 0, 0.018, farZ + (BANK_Z - farZ) * 0.22, P.waterDeep);
  g.flat(900, 4.2, 0, 0.03, BANK_Z + 2.1, P.quay);
  b.block(900, 0.5, 0.6, 0, -0.2, BANK_Z, P.quayEdge);
  for (let x = -150; x <= 150; x += 12) b.cyl(0.22, 0.28, 0.6, 8, x, 0.3, BANK_Z + 0.7, '#3a414f');
}

function containerStack(b: GeoBuilder, x: number, z: number, rows: number, cols: number, tiers: number, seed: number, rotY = 0): void {
  const r = rng(seed);
  const colors = [P.container1, P.container2, P.container3, P.hullRed, '#f0a020', P.trailerWhite];
  for (let i = 0; i < rows; i++)
    for (let j = 0; j < cols; j++) {
      const h = 1 + Math.floor(r() * tiers);
      for (let t = 0; t < h; t++) {
        const cx = x + (rotY ? i * 2.6 : j * 6.4);
        const cz = z + (rotY ? j * 6.4 : i * 2.6);
        b.block(rotY ? 2.44 : 6.1, 2.55, rotY ? 6.1 : 2.44, cx, t * 2.6, cz, colors[Math.floor(r() * colors.length)]!, { ao: 0.85 });
      }
    }
}

function ship(b: GeoBuilder, x: number, z: number, len: number): void {
  // the hull ends inside the red band round the gunwale, which runs a little past it (the band's and the hull's
  // tops and ends in one plane would flicker)
  b.block(len, 4.0, 13, x, -1.8, z, P.hull, { ao: 0.8 });
  b.block(len + 0.04, 0.6, 13.2, x, 1.8, z, P.hullRed);
  b.block(len * 0.92, 0.2, 12, x, 2.4, z, '#9aa5b7');
  // bridge at the stern
  b.block(7, 9, 11, x + len / 2 - 6, 2.4, z, P.craneWhite, { ao: 0.84 });
  b.box(7.1, 1.1, 11.1, x + len / 2 - 6, 9.6, z, P.windowDark);
  b.block(1.4, 4, 1.4, x + len / 2 - 8, 11.4, z, P.hullRed);
  containerStack(b, x - len / 2 + 6, z - 4.8, 4, Math.floor((len - 22) / 6.4), 3, 11);
}

function gantryCrane(b: GeoBuilder, x: number, z: number): void {
  const legH = 24;
  for (const dx of [-5, 5]) for (const dz of [-8, 8]) b.block(0.9, legH, 0.9, x + dx, 0, z + dz, P.craneBlue);
  for (const dz of [-8, 8]) b.box(11, 1.2, 1.2, x, legH - 4, z + dz, P.craneBlue);
  b.box(1.4, 1.6, 54, x, legH + 0.8, z - 12, P.craneBlue);
  b.box(1.1, 0.8, 52, x, legH + 2.2, z - 12, P.craneWhite);
  b.block(2.6, 2.4, 3, x, legH - 3, z - 18, P.craneWhite, { ao: 0.9 });
  b.box(0.1, 9, 0.1, x - 0.6, legH - 7, z - 24, '#3a414f');
  b.box(0.1, 9, 0.1, x + 0.6, legH - 7, z - 24, '#3a414f');
  b.block(6.1, 2.55, 2.44, x, legH - 14, z - 24, P.container2);
}

function buildRiver(siteZ0: number): THREE.Group {
  const BANK_Z = siteZ0 - BANK_OFFSET;
  const root = new THREE.Group();
  const g = new GeoBuilder();
  const b = new GeoBuilder();
  waterfront(g, b, BANK_Z, -150);
  g.flat(900, 3, 0, 0.02, -150, P.grass);
  // far bank: park and low buildings
  const r = rng(91);
  for (let x = -160; x <= 160; x += 11) {
    b.cyl(0.12, 0.16, 1.7, 6, x + r() * 4, 0.85, -156 - r() * 6, P.trunk);
    b.sphere(1.3, x + r() * 4, 2.6, -156 - r() * 6, r() < 0.5 ? P.tree : P.treeDark, 10, 8);
  }
  for (let x = -150; x <= 150; x += 30) b.block(16, 4 + r() * 8, 12, x + r() * 6, 0, -172 - r() * 8, P.cityBlock, { ao: 0.86 });
  // a river barge with containers tied up at the quay
  b.block(46, 2.2, 10, -6, -1.2, BANK_Z - 9, P.hull, { ao: 0.8 });
  b.block(46.2, 0.4, 10.2, -6, 0.9, BANK_Z - 9, P.hullRed);
  b.block(6, 4, 8, 13, 1.0, BANK_Z - 9, P.craneWhite, { ao: 0.86 });
  b.box(6.1, 1, 8.1, 13, 4.2, BANK_Z - 9, P.windowDark);
  containerStack(b, -26, BANK_Z - 12.8, 3, 5, 2, 23);
  // a road bridge to the west
  b.block(14, 1.2, 120, -120, 6, -100, '#dfe5f0', { ao: 0.9 });
  for (const z of [-70, -100, -130]) b.block(3, 6, 3, -120, 0, z, P.quayEdge);
  b.box(0.3, 1, 120, -126.8, 7.7, -100, P.barrier);
  b.box(0.3, 1, 120, -113.2, 7.7, -100, P.barrier);
  root.add(mesh(g.build(), undefined, 'receive'));
  root.add(mesh(b.build()));
  return root;
}

function buildHarbour(siteZ0: number): THREE.Group {
  const BANK_Z = siteZ0 - BANK_OFFSET;
  const root = new THREE.Group();
  const g = new GeoBuilder();
  const b = new GeoBuilder();
  waterfront(g, b, BANK_Z, -260);
  // container terminal east of the site
  g.flat(110, 120, 112, 0.012, -6, P.quay);
  containerStack(b, 62, -40, 6, 4, 4, 51);
  containerStack(b, 96, -40, 6, 4, 3, 52);
  containerStack(b, 62, 0, 5, 4, 4, 53);
  containerStack(b, 96, 0, 5, 4, 2, 54);
  // ship alongside with two cranes working it
  ship(b, 20, BANK_Z - 14, 120);
  gantryCrane(b, -8, BANK_Z + 2);
  gantryCrane(b, 40, BANK_Z + 2);
  // breakwater and lighthouse far out
  b.block(240, 1.6, 6, -40, -0.5, -235, P.quayEdge);
  b.cyl(1.4, 1.8, 12, 12, 78, 6, -235, P.craneWhite);
  b.cyl(1.0, 1.2, 2.2, 12, 78, 13.1, -235, P.hullRed);
  root.add(mesh(g.build(), undefined, 'receive'));
  root.add(mesh(b.build()));
  return root;
}

function buildInterstate(siteZ0: number): THREE.Group {
  const root = new THREE.Group();
  const g = new GeoBuilder();
  const b = new GeoBuilder();
  const z0 = siteZ0 - 30;
  // six-lane highway with a central barrier
  g.flat(900, 36, 0, 0.02, z0 - 18, P.highway);
  for (const k of [1, 2, 4, 5]) g.dashed(-450, z0 - k * 6, 450, z0 - k * 6, 0.18, 0.035, P.laneWhite, 4, 6);
  g.line(-450, z0 - 0.6, 450, z0 - 0.6, 0.2, 0.035, P.laneWhite);
  g.line(-450, z0 - 35.4, 450, z0 - 35.4, 0.2, 0.035, P.laneWhite);
  b.block(900, 0.9, 0.6, 0, 0, z0 - 18, P.barrier);
  // traffic
  const r = rng(77);
  for (let k = 0; k < 18; k++) {
    const lane = [3, 9, 15, 21, 27, 33][k % 6]!;
    const x = -220 + r() * 440;
    if (k % 3 === 0) {
      b.block(16, 3.2, 2.5, x, 0.9, z0 - lane, P.trailerWhite, { ao: 0.86 });
      b.block(3.2, 2.8, 2.5, x + (lane < 18 ? 9.6 : -9.6), 0.4, z0 - lane, [P.craneBlue, P.hullRed, '#11a58c'][k % 3]!);
    } else b.rbox(4.2, 1.3, 1.9, 0.3, x, 0.9, z0 - lane, ['#e14b3f', '#f4f6fb', '#2554e8', '#3a414f'][k % 4]!);
  }
  // overhead sign gantry
  for (const z of [z0 + 1, z0 - 37]) b.block(0.6, 7.5, 0.6, -70, 0, z, '#aeb8ca');
  b.box(0.8, 0.8, 39, -70, 7.4, z0 - 18, '#aeb8ca');
  b.box(0.3, 2.6, 10, -70, 5.8, z0 - 9, '#1f7a4d');
  b.box(0.3, 2.6, 10, -70, 5.8, z0 - 27, '#1f7a4d');
  // trailer park east of the site
  g.flat(70, 90, 90, 0.015, -4, P.apron);
  for (let row = 0; row < 3; row++)
    for (let k = 0; k < 9; k++) {
      if (r() < 0.2) continue;
      const x = 62 + row * 18;
      const z = -42 + k * 3.6;
      b.block(13, 3.0, 2.5, x, 1.1, z, P.trailerWhite, { ao: 0.86 });
      b.box(13.1, 0.3, 2.55, x, 3.0, z, [P.craneBlue, P.hullRed, '#11a58c', '#f0a020'][Math.floor(r() * 4)]!);
      b.block(0.15, 1.1, 0.15, x - 5.5, 0, z, '#8e98ab');
    }
  for (let k = 0; k <= 9; k++) g.line(55, -44 + k * 3.6, 105, -44 + k * 3.6, 0.1, 0.03, P.laneWhite);
  root.add(mesh(g.build(), undefined, 'receive'));
  root.add(mesh(b.build()));
  return root;
}
