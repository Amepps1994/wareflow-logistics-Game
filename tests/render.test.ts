/**
 * The renderer's pure parts: footprints, route previews, alert pins and which
 * labels show. (Drawing itself needs WebGL and is checked in the browser.)
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { harness, quiet } from './harness';
import { footprintOf } from '../src/game/render/footprints';
import { alertPins, routePreview } from '../src/game/render/worldMarkers';
import { worldLabelSpecs, type LabelAnchors } from '../src/game/render/worldLabels';
import { specOf } from '../src/game/simulation/helpers';
import { members, syncRoster } from '../src/game/systems/staffSystem';
import { STAFF } from '../src/game/config/staff';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { BUILDING } from '../src/game/layout/siteLayout';

const anchors: LabelAnchors = {
  vehicle: () => new THREE.Vector3(),
  person: () => new THREE.Vector3(),
};

test('a docked truck’s footprint spans it bumper to bumper', () => {
  const h = harness();
  const t = h.s.trucks['TRK-2206']!;
  const fp = footprintOf(h.s, h.L(), { kind: 'truck', id: t.id }, 1)!;
  assert.ok(fp);
  assert.ok(Math.abs(fp.length - specOf(t).length) < 0.6, `length ${fp.length} vs ${specOf(t).length}`);
  assert.equal(fp.width, specOf(t).width);
  // a shipment rings its truck; a pallet inside a truck rings the truck too
  const viaShipment = footprintOf(h.s, h.L(), { kind: 'shipment', id: t.shipmentId }, 1)!;
  assert.deepEqual(viaShipment, fp);
  assert.equal(footprintOf(h.s, h.L(), { kind: 'truck', id: 'TRK-0000' }, 1), null);
});

test('a forklift’s footprint sits on the warehouse floor', () => {
  const h = harness();
  const fp = footprintOf(h.s, h.L(), { kind: 'forklift', id: 'FL-01' }, 1)!;
  assert.ok(fp.y > 1, 'floor height');
  assert.ok(fp.length > 3 && fp.width > 1);
});

test('a working forklift previews its path and destination', () => {
  const h = harness();
  quiet(h.s);
  h.run(30, () => !!h.s.forklifts['FL-02']?.taskId && (h.s.forklifts['FL-02']?.steps.length ?? 0) > 0);
  const f = h.s.forklifts['FL-02']!;
  const r = routePreview(h.s, h.L(), { kind: 'forklift', id: f.id });
  assert.ok(r.dots && r.dots.length > 1, 'dotted path');
  assert.ok(r.dotY > 1, 'drawn on the floor');
  assert.equal(r.route, null);
  assert.deepEqual(routePreview(h.s, h.L(), null), { route: null, routeKey: '', dots: null, dotKey: '', dotY: 0.08, target: null });
});

test('offline docks and broken forklifts get pins', () => {
  const h = harness();
  quiet(h.s);
  const before = alertPins(h.s, h.L(), true, 1).length;
  h.s.docks.D3!.status = 'offline';
  h.s.forklifts['FL-01']!.status = 'broken';
  const pins = alertPins(h.s, h.L(), true, 1);
  assert.equal(pins.length, before + 2);
  assert.ok(pins.filter((p) => p.color === 'red').length >= 2);
});

test('a broken forklift’s pin floats above the roof while the interior is hidden', () => {
  const h = harness();
  quiet(h.s);
  const f = h.s.forklifts['FL-01']!;
  f.status = 'broken';
  const pin = (interior: boolean) => alertPins(h.s, h.L(), interior, 1).find((p) => p.color === 'red' && p.x === f.x && p.z === f.z)!;
  assert.ok(pin(false).y > BUILDING.height, 'roof on: the pin is over the roof, not under it');
  assert.ok(pin(true).y < BUILDING.height, 'cutaway: the pin sits over the forklift on the floor');
});

test('a miscounted pallet gets an amber pin in the cutaway, as a damaged one gets a red one', () => {
  const h = harness();
  quiet(h.s);
  const p = Object.values(h.s.pallets).find((x) => x.loc.kind === 'slot' && h.L().slots[x.loc.slotId]?.kind === 'rack')!;
  const pinned = (interior: boolean, color: string) => alertPins(h.s, h.L(), interior, 1).filter((x) => x.color === color).length;
  const amber = pinned(true, 'amber');
  const roofOn = pinned(false, 'amber');
  p.recordedUnits = p.units + 6;
  assert.equal(pinned(true, 'amber'), amber + 1, 'found in the racks once its card has gone');
  assert.equal(pinned(false, 'amber'), roofOn, 'not through the roof');
  p.damaged = true;
  assert.equal(pinned(true, 'amber'), amber, 'damaged and miscounted: one red pin');
  p.damaged = false;
  p.recordedUnits = p.units;
  assert.equal(pinned(true, 'amber'), amber, 'counted: the pin goes');
});

test('labels follow the Labels setting, with the selection always first', () => {
  const h = harness();
  quiet(h.s);
  const L = h.L();
  const view = { selection: { kind: 'dock' as const, id: 'D2' }, hover: null, interior: true, anchors };
  const off = worldLabelSpecs(h.s, L, { ...view, mode: 'off' });
  assert.deepEqual(
    off.map((x) => x.key),
    ['dock:D2'],
  );
  const smart = worldLabelSpecs(h.s, L, { ...view, mode: 'smart' });
  const all = worldLabelSpecs(h.s, L, { ...view, mode: 'all' });
  assert.equal(smart[0]!.key, 'dock:D2');
  assert.ok(smart.some((x) => x.key === 'truck:TRK-2206'), 'the docked truck has a chip');
  assert.ok(all.length > smart.length, 'all shows more than smart');
  assert.equal(new Set(all.map((x) => x.key)).size, all.length, 'no duplicates');
});

test('the cached staff list follows hiring and letting go', () => {
  const h = harness();
  const n = members(h.s).length;
  h.cmd.setAutoCrew(false);
  h.cmd.setStaffCount('night', 'clerk', 2);
  assert.equal(members(h.s).length, n + 1, 'one more clerk hired');
  h.cmd.setStaffCount('night', 'clerk', 0);
  syncRoster(h.s);
  assert.equal(members(h.s).length, n + 1, 'clerks let go at home stay on the books for a day');
  for (const m of members(h.s)) if (m.dismissed) m.dismissedAt -= STAFF.rehireHours * 60 * SIM_SECONDS_PER_GAME_MINUTE;
  syncRoster(h.s);
  assert.ok(members(h.s).length <= n, 'and are struck off after it');
  assert.deepEqual(
    members(h.s).map((m) => m.id).sort(),
    Object.keys(h.s.staff).sort(),
  );
});
