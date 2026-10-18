import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { applyRoadDelay, currentWeather, dayStartTime, ensurePlanned, planDay, spellAt, weatherEffects, weatherSystem } from '../src/game/systems/weatherSystem';
import { weatherView } from '../src/game/ui-model/weather';
import { DAY_SIM_SECONDS, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { CALENDAR, SEASONS, WEATHER_KINDS, monthOf, seasonOf } from '../src/game/config/weather';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import { computeModifiers } from '../src/game/simulation/context';
import { scheduleInbound } from '../src/game/systems/scheduleSystem';
import type { WeatherKind, WeatherSpell } from '../src/types/game';

const spell = (kind: WeatherKind, from: number, to: number, intensity = 1): WeatherSpell => ({ kind, from, to, intensity });

test('the calendar opens in October and a game week is a month, so the seasons turn through a career', () => {
  assert.equal(monthOf(1), 9);
  assert.equal(seasonOf(1), 'autumn');
  assert.equal(monthOf(CALENDAR.daysPerMonth + 1), 10);
  assert.equal(seasonOf(2 * CALENDAR.daysPerMonth + 1), 'winter', 'December');
  assert.equal(seasonOf(12 * CALENDAR.daysPerMonth + 1), 'autumn', 'a year on');
  assert.equal(seasonOf(9 * CALENDAR.daysPerMonth + 1), 'summer', 'July');
});

test('a day is planned from midnight to midnight with no gaps, the same for the same career and different for another', () => {
  for (let day = 1; day <= 120; day++) {
    const { spells, tempC } = planDay(20481, 'southfield', day);
    assert.equal(spells[0]!.from, dayStartTime(day), `day ${day} starts at midnight`);
    assert.equal(spells[spells.length - 1]!.to, dayStartTime(day) + DAY_SIM_SECONDS, `day ${day} ends at midnight`);
    for (let i = 1; i < spells.length; i++) assert.equal(spells[i]!.from, spells[i - 1]!.to, `day ${day}: no gap or overlap`);
    for (const sp of spells) {
      assert.ok(sp.to > sp.from);
      assert.ok(sp.intensity > 0 && sp.intensity <= 1);
    }
    const season = SEASONS[seasonOf(day)];
    assert.ok(tempC >= season.tempC[0] && tempC <= season.tempC[1]);
    if (spells.some((sp) => sp.kind === 'snow')) assert.ok(tempC <= 3, 'snow only on a cold day');
  }
  assert.deepEqual(planDay(20481, 'southfield', 3), planDay(20481, 'southfield', 3));
  const a = JSON.stringify(Array.from({ length: 30 }, (_, i) => planDay(20481, 'southfield', i + 1)));
  const b = JSON.stringify(Array.from({ length: 30 }, (_, i) => planDay(777, 'southfield', i + 1)));
  const c = JSON.stringify(Array.from({ length: 30 }, (_, i) => planDay(20481, 'riverside', i + 1)));
  assert.notEqual(a, b, 'another seed, other weather');
  assert.notEqual(a, c, 'another site, other weather');
});

test('over a season every kind of weather turns up, and winter brings snow', () => {
  const seen = new Set<WeatherKind>();
  for (let day = 1; day <= 84; day++) for (const sp of planDay(20481, 'southfield', day).spells) seen.add(sp.kind);
  for (const kind of Object.keys(WEATHER_KINDS) as WeatherKind[]) assert.ok(seen.has(kind), `${kind} appears in a year`);
  const winter = new Set<WeatherKind>();
  for (let day = 15; day <= 35; day++) for (const sp of planDay(20481, 'southfield', day).spells) winter.add(sp.kind);
  assert.ok(winter.has('snow'));
  assert.ok(!winter.has('heat'));
});

test('the plan keeps today and tomorrow, and the game draws the same random numbers whatever the weather', () => {
  const h = harness();
  quiet(h.s);
  const rng = h.s.rng;
  h.run(1);
  assert.equal(h.s.weather.plannedToDay, 2, 'today and tomorrow');
  assert.equal(h.s.weather.spells[0]!.from, dayStartTime(1));
  assert.ok(spellAt(h.s, h.s.time), 'a spell covers now');
  assert.equal(h.s.rng, rng, 'planning the weather never touches the main random stream');
  // a day on: yesterday is kept, the day before is let go
  h.s.time = dayStartTime(3) + 10;
  ensurePlanned(h.s);
  assert.equal(h.s.weather.plannedToDay, 4);
  assert.equal(h.s.weather.spells[0]!.from, dayStartTime(2), 'yesterday stays, the day before goes');
});

test('rain, fog and snow slow the road, the yard and the docking by their intensity; a heatwave drains batteries', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.time;
  h.s.weather.spells = [spell('fog', t - 10, t + 1000, 1)];
  let fx = weatherEffects(h.s);
  assert.equal(fx.kind, 'fog');
  assert.equal(fx.road, WEATHER_KINDS.fog.road);
  let m = computeModifiers(h.s, h.L());
  assert.equal(m.roadSpeed, WEATHER_KINDS.fog.road);
  assert.equal(m.docking, WEATHER_KINDS.fog.docking);
  h.s.weather.spells = [spell('snow', t - 10, t + 1000, 0.5)];
  fx = weatherEffects(h.s);
  assert.ok(Math.abs(fx.road - (1 - (1 - WEATHER_KINDS.snow.road) * 0.5)) < 1e-9, 'half intensity, half the slowdown');
  assert.ok(fx.walk < 1 && fx.walk > WEATHER_KINDS.snow.walk);
  h.s.weather.spells = [spell('heat', t - 10, t + 1000, 1)];
  m = computeModifiers(h.s, h.L());
  assert.equal(m.batteryDrain, WEATHER_KINDS.heat.battery);
  assert.equal(m.roadSpeed, 1);
  h.s.weather.spells = [spell('clear', t - 10, t + 1000, 1)];
  m = computeModifiers(h.s, h.L());
  assert.equal(m.roadSpeed, 1);
  assert.equal(m.docking, 1);
  assert.equal(m.batteryDrain, 1);
});

test('a truck due in fog arrives late and the time is booked to the weather when it checks in', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.time;
  h.s.weather.spells = [spell('fog', t - 10, t + 3000, 1)];
  h.s.weather.plannedToDay = 1e6;
  const shipment = h.s.shipments[scheduleInbound(h.ctx(), { etaMinutes: 12, pallets: 4 })!]!;
  const truck = h.s.trucks[shipment.truckId!]!;
  assert.equal(truck.spawned, false, 'a truck is booked and still on its way');
  const eta = truck.eta;
  weatherSystem(h.ctx());
  assert.equal(truck.weatherMinutes, WEATHER_KINDS.fog.roadDelay);
  assert.equal(truck.status, 'delayed');
  assert.equal(truck.eta, eta + WEATHER_KINDS.fog.roadDelay * SIM_SECONDS_PER_GAME_MINUTE);
  assert.equal(h.s.shipments[truck.shipmentId]!.eta, truck.eta, 'tracking shows the new arrival');
  weatherSystem(h.ctx());
  assert.equal(truck.eta, eta + WEATHER_KINDS.fog.roadDelay * SIM_SECONDS_PER_GAME_MINUTE, 'delayed once only');
  assert.ok(h.run(600, () => truck.checkedIn), 'it arrives and checks in');
  assert.equal(Math.round((h.s.shipments[truck.shipmentId]!.delays.weather ?? 0) / SIM_SECONDS_PER_GAME_MINUTE), WEATHER_KINDS.fog.roadDelay, 'booked to the weather');
});

test('a spell under way is announced once, with when it should pass, and its passing goes to the bell quietly', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.time;
  h.s.weather.spells = [spell('rain', t - 1, t + 60, 0.8), spell('clear', t + 60, t + 1e6, 1)];
  h.s.weather.plannedToDay = 1e6;
  h.s.weather.current = 'clear';
  h.sim.drainEffects();
  h.sim.tick();
  const set = h.s.notifications.find((n) => n.title === 'Rain has set in');
  assert.ok(set, 'announced');
  assert.ok(set.body.includes('should pass by about'));
  assert.ok(h.sim.drainEffects().some((e) => e.type === 'toast' && e.title === 'Rain has set in'), 'as a toast');
  h.run(2);
  assert.equal(h.s.notifications.filter((n) => n.title === 'Rain has set in').length, 1, 'once');
  h.s.time = t + 61;
  h.sim.drainEffects();
  h.sim.tick();
  assert.equal(h.s.weather.current, 'clear');
  assert.ok(h.s.notifications.some((n) => n.title === 'The rain has stopped'));
  assert.ok(!h.sim.drainEffects().some((e) => e.type === 'toast' && e.title === 'The rain has stopped'), 'quietly');
});

test('the top bar view says what the weather is doing, until when, and what comes next', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.time;
  h.s.weather.spells = [spell('clear', dayStartTime(1), t + 120, 1), spell('fog', t + 120, t + 1200, 0.7), spell('overcast', t + 1200, dayStartTime(2), 1), spell('rain', dayStartTime(2), dayStartTime(2) + 600, 1), spell('clear', dayStartTime(2) + 600, dayStartTime(3), 1)];
  h.s.weather.plannedToDay = 2;
  h.s.weather.tempC = 11;
  const v = weatherView(h.s);
  assert.equal(v.kind, 'clear');
  assert.equal(v.label, 'Clear');
  assert.equal(v.month, 'October');
  assert.equal(v.tempC, 11);
  assert.equal(v.next?.kind, 'fog');
  assert.equal(v.next?.at, '08:20');
  assert.equal(v.next?.tomorrow, false);
  assert.ok(v.lines.length >= 4);
  assert.equal(v.lines.find((l) => l.kind === 'rain')?.tomorrow, true);
  h.s.time = t + 130;
  const now = weatherView(h.s);
  assert.equal(now.kind, 'fog');
  assert.equal(now.until, '11:20');
  assert.equal(now.next?.kind, 'rain');
  assert.equal(now.next?.tomorrow, true);
  assert.ok(now.effect.length > 0);
  assert.deepEqual(currentWeather(h.s), { kind: 'fog', intensity: 0.7, until: t + 1200 });
});

test('the weather survives a save, and a save from before weather starts a plan when it loads', () => {
  const h = harness();
  quiet(h.s);
  h.run(2);
  const before = JSON.stringify(h.s.weather);
  const file = makeSaveFile(h.s, DEFAULT_SETTINGS);
  const res = restoreSave(JSON.parse(JSON.stringify(file)));
  assert.ok(res);
  assert.equal(JSON.stringify(res.state.weather), before);
  // a save without it
  const raw = JSON.parse(JSON.stringify(file)) as { version: number; state: Record<string, unknown> };
  delete raw.state.weather;
  raw.version = 9;
  const old = restoreSave(raw);
  assert.ok(old);
  assert.deepEqual(old.state.weather.spells, []);
  ensurePlanned(old.state);
  assert.ok(spellAt(old.state, old.state.time), 'planned from the day it is loaded');
  // a truck delayed by the weather keeps its minutes
  const t2 = harness();
  quiet(t2.s);
  const truck = t2.s.trucks[t2.s.shipments[scheduleInbound(t2.ctx(), { etaMinutes: 30, pallets: 4 })!]!.truckId!]!;
  applyRoadDelay(t2.s, truck, 7);
  const again = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(t2.s, DEFAULT_SETTINGS))));
  assert.equal(again?.state.trucks[truck.id]?.weatherMinutes, 7);
});
