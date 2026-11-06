/**
 * The yard's wear and its standing water, the same on every visit to a site (seeded by the site, never by the game):
 *
 *  - wheel paths: the darker, rubber-polished tracks where the wheels run down each lane of the yard and the road;
 *  - patches: a few rectangles of newer asphalt let into the lanes, with their bitumen seal;
 *  - standing water: puddles in the low spots, on the apron in front of the dock doors, along the lanes' edges and by
 *    the truck stalls, drawn only while the yard is wet after rain and as strongly as it is (geo.ts wetDecalMaterial);
 *    none in dry weather or under snow.
 *
 * Decals flat on the ground, a few centimetres over the paving and under the paint, that never write depth (so they
 * never hide a vehicle, a person or a marker, nor take a click). Wear is concentrated where trucks run, not spread
 * evenly; the paint and the bay numbers stay clean over it. Drawn with the ground texture only (not on Low or in
 * software), like the floor's wear inside (floorDecalMaterial).
 */
import * as THREE from 'three';
import { APRON, DOCK_XS, HUB, LANES, NORTH_DOCK_XS, SITE, STALL_XS, STALL_Z } from '../layout/siteLayout';
import { decalQuads, floorDecalMaterial, mesh, wetDecalMaterial } from './geo';
import { patchTexture, puddleTexture, wheelPathTexture } from './textures';

type Quad = { x: number; z: number; w: number; d: number; rot: number };

/** A small seeded generator (the site's own wear, the same on every visit). */
function seeded(seed: number): () => number {
  let s = seed >>> 0 || 1;
  return () => {
    s = (Math.imul(s, 1664525) + 1013904223) >>> 0;
    return s / 4294967296;
  };
}

function hash(text: string): number {
  let h = 2166136261;
  for (let i = 0; i < text.length; i++) h = Math.imul(h ^ text.charCodeAt(i), 16777619);
  return h >>> 0;
}

/** The heights the decals lie at: over the paving (0.01–0.03) and the yard lanes, under the paint (0.03–0.04). */
export const WEAR_Y = { path: 0.024, patch: 0.025, water: 0.027 };

/** Strips `w` wide along a straight run from a to b, cut into pieces of about `piece` metres (the texture fades at their ends). */
function strip(out: Quad[], ax: number, az: number, bx: number, bz: number, w: number, piece: number, r: () => number): void {
  const len = Math.hypot(bx - ax, bz - az);
  const n = Math.max(1, Math.round(len / piece));
  const rot = -Math.atan2(bz - az, bx - ax) + Math.PI / 2;
  for (let i = 0; i < n; i++) {
    const t = (i + 0.5) / n;
    // pieces overlap a little, so their faded ends join up into one track
    out.push({ x: ax + (bx - ax) * t, z: az + (bz - az) * t, w: w * (0.9 + r() * 0.2), d: (len / n) * 1.25, rot });
  }
}

/** The wear and water of a site's yard (see above); `hub` adds the parcel hub's north yard. */
export function buildYardWear(siteId: string, hub = false): THREE.Group {
  const root = new THREE.Group();
  root.name = 'yard-wear';
  const r = seeded(hash(`yard:${siteId}`));
  // wheel paths: each lane's two tracks, a lorry's track apart, either side of its middle
  const paths: Quad[] = [];
  const track = 0.95;
  const along = (lane: number, x0: number, x1: number) => {
    for (const s of [-1, 1]) strip(paths, x0, lane + s * track, x1, lane + s * track, 0.5, 9, r);
  };
  const down = (lane: number, z0: number, z1: number) => {
    for (const s of [-1, 1]) strip(paths, lane + s * track, z0, lane + s * track, z1, 0.5, 9, r);
  };
  along(LANES.dock.west, LANES.dock.x0, LANES.dock.x1);
  along(LANES.dock.east, LANES.dock.x0, LANES.dock.x1);
  along(LANES.aisle.west, LANES.aisle.x0, LANES.aisle.x1);
  along(LANES.aisle.east, LANES.aisle.x0, LANES.aisle.x1);
  down(LANES.spine.north, LANES.dock.z, SITE.z1 + 2);
  down(LANES.spine.south, LANES.dock.z, SITE.z1 + 2);
  down(LANES.connector.north, LANES.dock.z, LANES.aisle.z);
  down(LANES.connector.south, LANES.dock.z, LANES.aisle.z);
  if (hub) {
    const nl = HUB.northLane;
    along(nl.east, nl.x0, nl.x1);
    along(nl.west, nl.x0, nl.x1);
    down(LANES.connector.north, nl.z, LANES.dock.z);
    down(LANES.connector.south, nl.z, LANES.dock.z);
  }
  along(LANES.road.west, LANES.road.x0, LANES.road.x1);
  along(LANES.road.east, LANES.road.x0, LANES.road.x1);
  const pathMesh = mesh(decalQuads(paths, WEAR_Y.path), floorDecalMaterial(wheelPathTexture()), 'none');
  pathMesh.name = 'wheel-paths';
  pathMesh.renderOrder = 1;
  root.add(pathMesh);
  // newer asphalt let into the lanes here and there
  const patches: Quad[] = [];
  for (let k = 0; k < 7; k++) {
    const onDock = k % 2 === 0;
    const lane = onDock ? LANES.dock : LANES.aisle;
    const x = lane.x0 + 6 + r() * (lane.x1 - lane.x0 - 12);
    const z = lane.z + (r() - 0.5) * lane.half * 1.2;
    const big = r() < 0.4;
    patches.push({ x, z, w: big ? 3.4 + r() * 1.6 : 1.4 + r() * 1.2, d: big ? 1.8 + r() * 1.2 : 1.2 + r() * 0.8, rot: r() < 0.5 ? 0 : Math.PI / 2 });
  }
  const patchMesh = mesh(decalQuads(patches, WEAR_Y.patch), floorDecalMaterial(patchTexture()), 'none');
  patchMesh.name = 'asphalt-patches';
  patchMesh.renderOrder = 1;
  root.add(patchMesh);
  // standing water in the low spots: in front of the dock doors (between a bay's lines, where the apron falls to its
  // drain), along the lanes' kerbs, and in front of the truck stalls
  const water: Quad[] = [];
  const pool = (x: number, z: number, size: number) => water.push({ x, z, w: size * (0.8 + r() * 0.5), d: size * (0.8 + r() * 0.5), rot: r() * Math.PI * 2 });
  for (const dx of DOCK_XS) {
    pool(dx + (r() < 0.5 ? -1 : 1) * (2.6 + r() * 0.6), APRON.z0 + 2.5 + r() * 3, 2.6 + r() * 1.8);
    if (r() < 0.7) pool(dx + (r() - 0.5) * 2, APRON.z1 - 3 - r() * 4, 2.2 + r() * 1.6);
  }
  if (hub) {
    for (const dx of NORTH_DOCK_XS) {
      pool(dx + (r() < 0.5 ? -1 : 1) * (2.6 + r() * 0.6), HUB.northApron.z0 - 2.5 - r() * 3, 2.6 + r() * 1.8);
      if (r() < 0.7) pool(dx + (r() - 0.5) * 2, HUB.northApron.z1 + 3 + r() * 4, 2.2 + r() * 1.6);
    }
  }
  for (let k = 0; k < 8; k++) {
    const lane = k % 2 ? LANES.aisle : LANES.dock;
    pool(lane.x0 + 4 + r() * (lane.x1 - lane.x0 - 8), lane.z + (r() < 0.5 ? -1 : 1) * (lane.half - 1.1), 3 + r() * 2.5);
  }
  for (const x of STALL_XS) if (r() < 0.6) pool(x + (r() - 0.5) * 2.5, STALL_Z.north - 1.6, 2.4 + r() * 1.6);
  const waterMesh = mesh(decalQuads(water, WEAR_Y.water), wetDecalMaterial(puddleTexture()), 'none');
  waterMesh.name = 'standing-water';
  waterMesh.renderOrder = 1;
  root.add(waterMesh);
  return root;
}
