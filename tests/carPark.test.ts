import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { CAR_PARK_LEVELS, carParkBays, carParkCapacity, roadSpot } from '../src/game/layout/carPark';
import { UPGRADE_BY_ID } from '../src/game/config/upgrades';
import { upgradeLimit } from '../src/game/config/sites';
import { walkGraph } from '../src/game/layout/walkways';
import { baysInUse, carSpot, members, parkedOnRoad } from '../src/game/systems/staffSystem';
import { bottlenecks } from '../src/game/ui-model/views';
import { staffView } from '../src/game/ui-model/staff';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import type { GameState } from '../src/types/game';

const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;
/** Sim time of a clock time on day 1 (a new game starts at 08:00). */
const at = (h: number, m = 0) => (h - 8) * HOUR + m * SIM_SECONDS_PER_GAME_MINUTE;

const onSite = (s: GameState) => members(s).filter((m) => m.status !== 'offsite');

test('the car park has ten bays to start with and grows with its upgrade as the building does', () => {
  assert.equal(carParkCapacity(0), 10);
  assert.equal(carParkCapacity(1), 10 + CAR_PARK_LEVELS[0]!.bays);
  assert.equal(carParkCapacity(2), 10 + CAR_PARK_LEVELS[0]!.bays + CAR_PARK_LEVELS[1]!.bays);
  const ids = carParkBays(2).map((b) => b.id);
  assert.deepEqual(ids, ids.map((_, i) => i), 'bays are numbered in order');
  // every bay's front is on an aisle a walker can reach from the footpath
  const g = walkGraph(harness().L());
  for (const node of ['car', 'aisleB', 'aisleC', 'aisleN', 'roadPark', 'gateIn']) assert.ok(g.nodes[node], `${node} is on the walkways`);
  const h = harness({ start: 'unit' });
  const def = UPGRADE_BY_ID.carPark;
  assert.equal(upgradeLimit(def, h.s), 1, 'a small unit can add the second row');
  h.s.economy.cash = 100000;
  assert.ok(h.cmd.purchaseUpgrade('carPark').ok);
  assert.equal(h.cmd.purchaseUpgrade('carPark').ok, false, 'the north car park needs a warehouse');
  h.s.building = { size: 2, expansions: 1 };
  assert.ok(h.cmd.purchaseUpgrade('carPark').ok);
  assert.equal(h.s.upgrades.carPark, 2);
});

test('everyone on site has a car in a bay, cars go home with their drivers, and a full car park puts the overflow on the road', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  for (const m of onSite(s)) assert.ok(typeof m.bay === 'number' && m.bay >= 0, `${m.id} parked in a bay`);
  assert.equal(baysInUse(s), onSite(s).length);
  assert.equal(parkedOnRoad(s), 0);
  const bays = new Set(onSite(s).map((m) => m.bay));
  assert.equal(bays.size, onSite(s).length, 'one bay each');
  // the shift change: the evening crew is called at 13:48, so two crews' cars are here at once, more than ten bays
  h.run(at(13, 40) - s.time);
  assert.ok(h.run(20 * SIM_SECONDS_PER_GAME_MINUTE, () => parkedOnRoad(s) > 0), 'with both crews here someone parks on the road');
  const road = onSite(s).find((m) => (m.bay ?? 0) < 0)!;
  assert.ok(road);
  assert.ok(s.carPark.overflowToday > 0);
  assert.deepEqual(carSpot(s, road), roadSpot(-1 - road.bay!).front);
  assert.ok(road.x > 30 && road.z > 45, `they started from the pavement outside the gate (${road.x.toFixed(1)}, ${road.z.toFixed(1)})`);
  assert.ok(bottlenecks(s).some((b) => b.id === 'carpark'), 'Needs attention says the car park is full');
  const v = staffView(s);
  assert.ok(v.carPark.onRoad > 0 && v.issues.some((i) => i.key === 'carpark'));
  assert.equal(v.carPark.bays, 10);
  // the day crew goes home and takes its cars: bays free up and the counts fall back
  h.run(at(15) - s.time);
  assert.ok(onSite(s).every((m) => m.shift === 'evening'), 'the day crew has gone');
  for (const m of members(s)) if (m.status === 'offsite') assert.equal(m.bay, undefined, `${m.id} took the car home`);
  assert.equal(baysInUse(s) + parkedOnRoad(s), onSite(s).length);
  assert.ok(baysInUse(s) <= 10);
});

test('more bays mean nobody on the road at the shift change', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  s.upgrades.carPark = 2;
  // 13:52: the evening crew (called at 13:48) has parked and the day crew is still at work
  h.run(at(13, 52) - s.time);
  assert.ok(baysInUse(s) > 10, `${baysInUse(s)} bays in use with two crews here`);
  h.run(at(14, 10) - s.time);
  assert.equal(parkedOnRoad(s), 0);
  assert.equal(s.carPark.overflowToday, 0);
});

test('a save from before the car park loads with the people on site parked and the day clean', () => {
  const h = harness();
  h.run(20);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  file.version = 7;
  delete file.state.carPark;
  for (const m of Object.values<Record<string, unknown>>(file.state.staff)) delete m.bay;
  const res = restoreSave(file)!;
  assert.ok(res);
  assert.deepEqual(res.state.carPark, { overflowToday: 0 });
  for (const m of onSite(res.state)) assert.ok(typeof m.bay === 'number', `${m.id} has a car`);
  for (const m of members(res.state)) if (m.status === 'offsite') assert.equal(m.bay, undefined);
});
