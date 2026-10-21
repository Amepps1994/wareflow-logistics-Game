/**
 * The traffic heat map (systems/trafficMeter.ts, ui-model/traffic.ts, render/layers/heatmap.ts): the meter only
 * reads, so the game plays the same whatever happens to its record; its figures agree with what the lanes did second
 * by second; nothing quiet glows; the record stays bounded, survives a save and drops what does not read right; the
 * zones are the same on every site; and the floor patches can never be clicked.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { fingerprint, harness, quiet } from './harness';
import { TICK } from '../src/game/config/balance';
import { getLayout } from '../src/game/layout/siteLayout';
import { TRAFFIC, emptyTraffic, readTraffic, trafficZones } from '../src/game/systems/trafficMeter';
import { trafficView, HEAT_LABEL } from '../src/game/ui-model/traffic';
import { HeatmapLayer } from '../src/game/render/layers/heatmap';
import { PICK_LAYER } from '../src/game/render/layers/vehicles';
import { worldLabelSpecs, type LabelAnchors } from '../src/game/render/worldLabels';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import { Simulation } from '../src/game/simulation/Simulation';
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import type { GameState } from '../src/types/game';

const SEC = Math.round(1 / TICK);

test('the meter only reads: wiping its record every second leaves the game exactly as it plays with it', () => {
  const a = new Simulation(createInitialState({ tutorial: false, seed: 99, start: 'classic' }));
  const b = new Simulation(createInitialState({ tutorial: false, seed: 99, start: 'classic' }));
  for (let i = 0; i < 2 * 360 * SEC; i++) {
    a.tick();
    b.tick();
    if (i % SEC === 0) b.state.traffic = emptyTraffic();
    if (i % 60 === 0) {
      a.drainEffects();
      b.drainEffects();
    }
  }
  const strip = (s: GameState) => fingerprint({ ...s, traffic: emptyTraffic() });
  assert.equal(strip(b.state), strip(a.state));
});

test('its figures agree with the lanes second by second, and the record stays at six game hours', () => {
  const h = harness({ start: 'classic', seed: 7 });
  const zones = trafficZones(h.L());
  const held: Record<string, number> = {};
  const queued: Record<string, number> = {};
  const want = 12 * TRAFFIC.bucketSeconds;
  // count from a bucket boundary, the way the window sums whole buckets
  h.run(TRAFFIC.bucketSeconds - (h.s.time % TRAFFIC.bucketSeconds) + TICK);
  const start = h.s.traffic.buckets.length;
  for (let k = 0; k < want * SEC; k++) {
    h.sim.tick();
    if (k % 60 === 0) h.sim.drainEffects();
    if ((h.s.tick - 1) % 30 !== 0) continue;
    for (const z of zones) {
      if (z.kind === 'cross') continue;
      held[z.id] = (held[z.id] ?? 0) + (h.s.locks[z.id] ? 1 : 0);
      queued[z.id] = (queued[z.id] ?? 0) + Object.values(h.s.forklifts).filter((f) => f.waitingFor === z.id).length;
    }
  }
  const bs = h.s.traffic.buckets.slice(start);
  for (const z of zones) {
    if (z.kind === 'cross') continue;
    const sumHeld = bs.reduce((a, b) => a + (b.zones[z.id]?.[0] ?? 0), 0);
    const sumQ = bs.reduce((a, b) => a + (b.zones[z.id]?.[1] ?? 0), 0);
    // the last reading may fall in the next bucket by a tick: within a second or two
    assert.ok(Math.abs(sumHeld - (held[z.id] ?? 0)) <= 2, `${z.id} held ${sumHeld} vs ${held[z.id]}`);
    assert.ok(Math.abs(sumQ - (queued[z.id] ?? 0)) <= 2 * Object.keys(h.s.forklifts).length, `${z.id} queued ${sumQ} vs ${queued[z.id]}`);
  }
  h.run(8 * 360);
  assert.ok(h.s.traffic.buckets.length <= TRAFFIC.keep, `at most ${TRAFFIC.keep} buckets (${h.s.traffic.buckets.length})`);
  for (const b of h.s.traffic.buckets) assert.ok(b.secs <= TRAFFIC.bucketSeconds + 1);
  const v = trafficView(h.s);
  for (const z of v.zones) for (const x of [z.heldPct, z.queuedMin, z.jobsMin, z.went]) assert.ok(Number.isFinite(x), `${z.id} finite`);
});

test('nothing quiet glows: no traffic is quiet everywhere (no NaN), one short wait is light at most, a paused game reads nothing', () => {
  const h = harness({ start: 'classic', seed: 5 });
  quiet(h.s);
  const empty = trafficView(h.s);
  assert.equal(empty.minutes, 0);
  for (const z of empty.zones) {
    assert.equal(z.band, 0);
    assert.equal(z.heldPct, 0);
  }
  // one forklift queued for a lane for a minute (six sim seconds) in a two-hour window
  const zone = trafficZones(h.L()).find((z) => z.kind === 'aisle')!;
  h.s.traffic.buckets = [{ at: 0, secs: 720, zones: { [zone.id]: [30, 6, 0, 2] } }];
  const one = trafficView(h.s).zones.find((z) => z.id === zone.id)!;
  assert.ok(one.band <= 1, `one short wait reads ${HEAT_LABEL[one.band]}`);
  // a jam: two forklifts queueing all the time
  h.s.traffic.buckets = [{ at: 0, secs: 720, zones: { [zone.id]: [700, 1440, 300, 40] } }];
  assert.equal(trafficView(h.s).zones.find((z) => z.id === zone.id)!.band, 4);
  // paused: the simulation does not tick, so nothing is read
  const before = JSON.stringify(h.s.traffic);
  h.sim.speed = 0;
  h.sim.advance(1);
  assert.equal(JSON.stringify(h.s.traffic), before);
});

test('saved and loaded: the record carries on; a damaged one is cleaned; a save from before it starts empty', () => {
  const h = harness({ start: 'classic', seed: 3 });
  h.run(3 * TRAFFIC.bucketSeconds);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS, [])));
  const back = restoreSave(file);
  assert.ok(back);
  assert.deepEqual(back.state.traffic, h.s.traffic);
  const bad = JSON.parse(JSON.stringify(file)) as { state: { traffic: { buckets: unknown[] } } };
  bad.state.traffic.buckets.push({ at: 'x' }, null, { at: 9, secs: 3, zones: { 'aisle:A1': [1, 2, 'q', 4] } });
  bad.state.traffic.buckets.push(...Array.from({ length: 50 }, (_, k) => ({ at: 100 + k, secs: 60, zones: {} })));
  const cleaned = restoreSave(bad);
  assert.ok(cleaned);
  assert.ok(cleaned.state.traffic.buckets.length <= TRAFFIC.keep);
  assert.ok(cleaned.state.traffic.buckets.every((b) => Number.isFinite(b.at) && Object.values(b.zones).every((z) => z.every(Number.isFinite))));
  const old = JSON.parse(JSON.stringify(file));
  delete old.state.traffic;
  assert.deepEqual(restoreSave(old)?.state.traffic, emptyTraffic());
  assert.deepEqual(readTraffic(null), emptyTraffic());
});

test('the zones are the lanes and three stretches of cross aisle, with the same ids on every site', () => {
  for (const id of ['southfield', 'riverside', 'eastport', 'regional'] as const) {
    const s = createSiteState(id, { seed: 1, time: 0, tick: 0, day: 1, cash: 1000, reputation: 70, progress: createInitialState({ tutorial: false }).progress });
    const zones = trafficZones(getLayout(s));
    const ids = zones.map((z) => z.id);
    assert.deepEqual(ids.filter((x) => x.startsWith('cross:')), ['cross:W', 'cross:M', 'cross:E'], id);
    assert.ok(ids.some((x) => x.startsWith('aisle:A')), `${id} has rack aisles`);
    assert.ok(ids.some((x) => x.startsWith('dock:D')), `${id} has dock lanes`);
    for (const z of zones) assert.ok(z.x1 > z.x0 && z.z1 > z.z0, `${id} ${z.id} has an area`);
    assert.equal(new Set(ids).size, ids.length, 'no zone twice');
  }
});

test('the floor patches are never picked, and only the busiest zones are named on the floor', () => {
  const h = harness({ start: 'classic', seed: 7 });
  const zones = trafficZones(h.L());
  h.s.traffic.buckets = [{ at: 0, secs: 720, zones: Object.fromEntries(zones.map((z, k) => [z.id, [600, 300 + 100 * k, 200, 30] as [number, number, number, number]])) }];
  const layer = new HeatmapLayer();
  layer.update(h.s, true, true);
  assert.ok(layer.group.visible);
  layer.group.traverse((o) => assert.equal(o.layers.isEnabled(PICK_LAYER), false, `${o.name} is not pickable`));
  layer.update(h.s, true, false);
  assert.equal(layer.group.visible, false, 'hidden with the roof on');
  const anchors: LabelAnchors = { vehicle: () => new THREE.Vector3(), person: () => new THREE.Vector3() };
  const specs = worldLabelSpecs(h.s, h.L(), { mode: 'smart', selection: null, hover: null, interior: true, anchors, heat: layer.zones });
  const heat = specs.filter((x) => x.key.startsWith('heat:'));
  assert.ok(heat.length > 0 && heat.length <= 4, `${heat.length} floor labels`);
  for (const x of heat) assert.match(x.sub ?? '', /Busy|Congested|Jammed/, 'the band in words, not only a colour');
  layer.dispose();
});
