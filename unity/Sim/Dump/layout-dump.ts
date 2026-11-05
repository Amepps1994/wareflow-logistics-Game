/**
 * Dumps what the TypeScript layout code produces (site layouts, lane graph, walkways, conveyor nets, slot costs, truck
 * routes, car park, office desks) as JSON, for the C# port's tests to compare against:
 *   npx.cmd tsx unity/Sim/Dump/layout-dump.ts <out.json>   (from the repository root; writes .json, gzip it for the fixtures)
 */
import { writeFileSync } from 'node:fs';
import { getLayout, DOCK_XS, NORTH_DOCK_XS, STALL_XS, HEADINGS, dockX, dockName, forkliftHomeZone, ownedEdge, truckPalletPos, dockWallZ } from '../../../src/game/layout/siteLayout';
import { findPath, mouths, nearestNode, nodesToPolyline, mainEntry, pathLength } from '../../../src/game/pathfinding/navGraph';
import { slotCosts } from '../../../src/game/layout/slotCost';
import { walkGraph, walkRoute, nearestWalkNode, staffDoor, breakSlotAt, footpathX, checkerSpot } from '../../../src/game/layout/walkways';
import { conveyorNet, pointAt, chuteFoot } from '../../../src/game/layout/conveyors';
import { TRUCK_SPECS } from '../../../src/game/config/vehicles';
import * as R from '../../../src/game/layout/truckRoutes';
import { carParkBays, bayFromBefore, roadSpot, carParkCapacity } from '../../../src/game/layout/carPark';
import { OFFICE_DESKS, deskRoute, pickDesk } from '../../../src/game/layout/officeDesks';
import type { SizedSite } from '../../../src/game/config/warehouse';

const sites: { name: string; key: SizedSite; conveyorDocks: string[] }[] = [
  { name: 'unit-hub', key: { siteId: 'southfield', upgrades: {}, building: { size: 1, expansions: 0, sorting: true, hub: true } }, conveyorDocks: ['N1'] },
  { name: 'wh-hub', key: { siteId: 'southfield', upgrades: { extraDock: 1, inboundDock: 1, expandedStorage: 1, coldRoom: 1 }, building: { size: 2, expansions: 1, sorting: true, hub: true } }, conveyorDocks: ['N1', 'N2', 'N3'] },
  { name: 'dc-hub', key: { siteId: 'regional', upgrades: { fastCharger: 1 }, building: { size: 3, expansions: 0, sorting: true, hub: true } }, conveyorDocks: ['N1', 'N2', 'N3', 'N4'] },
  { name: 'classic-dc', key: { siteId: 'regional', upgrades: {}, building: { size: 3, expansions: 0, sorting: true } }, conveyorDocks: ['D2', 'D4'] },
  { name: 'legacy', key: { siteId: 'eastport', upgrades: { sortingArea: 1, extraDock: 1 } }, conveyorDocks: ['D2'] },
  { name: 'classic-unit', key: { siteId: 'southfield', upgrades: {}, building: { size: 1, expansions: 0 } }, conveyorDocks: [] },
];

const out: Record<string, unknown> = {};
for (const site of sites) {
  const L = getLayout(site.key);
  const g = walkGraph(L);
  const net = conveyorNet(L, site.conveyorDocks);
  const nodeIds = Object.keys(L.nodes);
  const paths: unknown[] = [];
  const pairs: [string, string][] = [];
  if (nodeIds.length) {
    pairs.push([nodeIds[0]!, nodeIds[nodeIds.length - 1]!]);
    for (const d of L.docks) for (const id of ['C1:lane', 'haz:3', 'A1:b9', 'cold:b-12.4', 'sort:b3']) if (L.nodes[id]) pairs.push([d.doorNode, id]);
    if (L.nodes['A1:b0'] && L.nodes['haz:0']) pairs.push(['A1:b0', 'haz:0']);
  }
  for (const [a, b] of pairs) {
    const p = findPath(L, a, b);
    paths.push({ from: a, to: b, path: p, length: p ? pathLength(L, p) : null, polyline: p ? nodesToPolyline(L, p, 0.85) : null });
  }
  const nearest = [
    { x: -30, z: -24, zone: undefined },
    { x: -30, z: -40, zone: undefined },
    { x: 0, z: -30, zone: 'main' },
    { x: -44, z: -40, zone: 'hazard' },
    { x: 10, z: -10, zone: undefined },
  ].map((q) => ({ q, id: nearestNode(L, q.x, q.z, q.zone).id }));
  const walkRoutes = [
    { from: { x: 33, z: 27.4 }, inside: false, to: 'doorOut' },
    { from: staffDoor(L).in, inside: true, to: `dk:${L.docks[0]!.id}`, spot: checkerSpot(L.docks[0]!) },
    { from: { x: -20, z: -22.6 }, inside: true, to: 'seat3' },
    { from: breakSlotAt(L, 5), inside: true, to: L.chargers.length ? `ch:${L.chargers[0]!.id}` : 'brk' },
    { from: { x: 40, z: 40 }, inside: false, to: 'roadPark' },
  ].map((r) => ({ ...r, nearest: nearestWalkNode(g, r.from, r.inside), route: walkRoute(g, r.from, r.inside, r.to, r.spot) }));
  const conveyorSamples = net
    ? Object.values(net.segments).map((seg) => ({ id: seg.id, at: [0, seg.length / 3, seg.length / 2, seg.length].map((s) => pointAt(seg, s)) }))
    : null;
  out[site.name] = {
    signature: L.signature,
    hub: L.hub,
    building: L.building,
    site: L.site,
    docks: L.docks,
    slots: L.slots,
    rackSlotIds: L.rackSlotIds,
    sortSlotIds: L.sortSlotIds,
    sortStands: L.sortStands,
    repackSlotIds: L.repackSlotIds,
    holdSlotIds: L.holdSlotIds,
    nodes: L.nodes,
    adj: L.adj,
    chargers: L.chargers,
    parkSpots: L.parkSpots,
    rackFaces: L.rackFaces,
    coldRoom: L.coldRoom,
    sortingArea: L.sortingArea,
    cold: L.cold,
    sort: L.sort,
    repack: L.repack,
    capacity: L.capacity,
    mouths: mouths(L),
    mainEntry: nodeIds.map((id) => [id, mainEntry(L, id)]),
    slotCosts: slotCosts(L),
    walk: { nodes: g.nodes, adj: g.adj, indoor: [...g.indoor] },
    conveyor: net,
    conveyorSamples,
    chuteFeet: L.sortSlotIds.map((id) => chuteFoot(L, id)),
    paths,
    nearest,
    walkRoutes,
    staffDoor: staffDoor(L),
    footpathX: footpathX(L),
    ownedEdge: ownedEdge(site.key),
    dockNames: L.docks.map((d) => dockName(d)),
  };
}

const kinds = ['van', 'box', 'semi'] as const;
const routes: unknown[] = [];
for (const kind of kinds) {
  const spec = TRUCK_SPECS[kind];
  const gateFrom = { x: 28.25, z: R.gateStopZ(spec) };
  const r: Record<string, unknown> = { kind, gateStopZ: R.gateStopZ(spec), exitStopZ: R.exitStopZ(spec), stallFrontZ: R.stallFrontZ(spec), dockLeadZ: [R.dockLeadZ(spec, 1), R.dockLeadZ(spec, -1)] };
  r.roadSpawn = [R.roadSpawnChain(spec, -1), R.roadSpawnChain(spec, 1)];
  r.roadToGate = [R.roadToGate(spec, -1, R.roadSpawnChain(spec, -1)[0]!), R.roadToGate(spec, 1, R.roadSpawnChain(spec, 1)[0]!)];
  r.gateToExit = R.gateToExitGate(spec, gateFrom);
  r.exitToRoad = [R.exitToRoad({ x: 23.75, z: R.exitStopZ(spec) }, -1), R.exitToRoad({ x: 23.75, z: R.exitStopZ(spec) }, 1)];
  r.gateToStall = STALL_XS.map((_, s) => R.gateToStall(spec, gateFrom, s));
  r.stallChain = STALL_XS.map((_, s) => R.stallChain(spec, s));
  r.stallToExit = STALL_XS.map((_, s) => R.stallToExitGate(spec, s, R.stallChain(spec, s)[0]!));
  const docks: unknown[] = [];
  for (const [xs, dir] of [[DOCK_XS, 1], [NORTH_DOCK_XS, -1]] as [number[], 1 | -1][]) {
    for (const dx of xs) {
      const docked = R.dockedChain(spec, dx, dir);
      docks.push({
        dockX: dx,
        dir,
        docked,
        gateToDock: R.gateToDock(spec, gateFrom, dx, dir),
        stallToDock: STALL_XS.map((_, s) => R.stallToDock(spec, s, R.stallChain(spec, s)[0]!, dx, dir)),
        reverse: [
          R.reverseIntoDock(spec, { x: dx + 9, z: dir > 0 ? 5.75 : -73.75 }, { x: -1, z: 0 }, dx, dir),
          R.reverseIntoDock(spec, { x: dx - 9, z: dir > 0 ? 10.25 : -73.75 }, { x: 1, z: 0.05 }, dx, dir),
        ],
        toExit: R.dockToExitGate(spec, docked[0]!, dir),
        toStall: STALL_XS.map((_, s) => R.dockToStall(spec, docked[0]!, s, dir)),
      });
    }
  }
  r.docks = docks;
  routes.push(r);
}
out.routes = routes;
out.carPark = {
  bays: [0, 1, 2].map((l) => carParkBays(l)),
  capacity: [0, 1, 2].map((l) => carParkCapacity(l)),
  fromBefore: [0, 1, 2].flatMap((l) => [0, 5, 6, 9, 10, 15].map((id) => [l, id, bayFromBefore(l, id)])),
  road: [0, 1, 5, 6, 7, 13].map((k) => roadSpot(k)),
};
out.office = {
  desks: OFFICE_DESKS,
  routes: OFFICE_DESKS.map((d) => deskRoute(d)),
  pick: [
    ['manager', 7, []],
    ['manager', 2, []],
    ['it', 7, [5]],
    ['sales', 4, [0, 1]],
    ['logistics', 2, [0, 1]],
    ['accountant', 7, [0, 1, 2, 3, 6]],
  ].map(([role, desks, taken]) => [role, desks, taken, pickDesk(role as never, desks as number, new Set(taken as number[]))]),
};
out.misc = {
  dockX: ['D1', 'D5', 'N1', 'N4', 'D9'].map((id) => [id, dockX(id), dockWallZ(id), truckPalletPos(id)]),
  homeZones: [1, 2, 3, 4, 5].flatMap((d) => [1, 2, 3].map((n) => [d, n, forkliftHomeZone(d, n)])),
  headings: HEADINGS,
};

const file = process.argv[2] ?? 'layout-ts.json';
writeFileSync(file, JSON.stringify(out));
console.log(`wrote ${file}: ${Object.keys(out).length} top-level keys, ${JSON.stringify(out).length} bytes`);
