import { test } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { SOUNDSCAPE, conveyorLevel, enginePitch, falloff, forkliftPitch, loopLevels, panOf, soundscape, zoomGain } from '../src/game/audio/soundscape';
import { conveyorDocks, conveyorNet, pointAt } from '../src/game/layout/conveyors';
import { getLayout } from '../src/game/layout/siteLayout';
import { createPallet } from '../src/game/entities/factories';
import { LOOP_FILES, LOOP_SECONDS, MP3_PRIMING, SOUND_FILES, loopWindow, sampleFiles, sampleUrl } from '../src/game/audio/samples';
import { SOUND_CREDITS } from '../src/game/audio/credits';
import type { GameState, SoundId, Truck, TruckStatus } from '../src/types/game';

/** A state with no vehicles, plus one truck (status, centre) if asked. */
function scene(truck?: { status: TruckStatus; x: number; z: number }): GameState {
  const s = createInitialState({ tutorial: false, seed: 7 });
  const template = Object.values(s.trucks)[0]!;
  s.trucks = {};
  s.forklifts = {};
  if (truck) {
    const t: Truck = structuredClone(template);
    t.id = 'TRK-T';
    t.spawned = true;
    t.status = truck.status;
    t.pts = [
      { x: truck.x + 2, z: truck.z },
      { x: truck.x - 2, z: truck.z },
    ];
    s.trucks[t.id] = t;
  }
  return s;
}

const view = (x = 0, z = 0, zoom = 1.12) => ({ x, z, zoom });

test('an empty yard has only the background ambience', () => {
  const lv = loopLevels(scene(), view(), false);
  assert.equal(lv.engine, 0);
  assert.equal(lv.forklift, 0);
  assert.ok(lv.ambience > 0.3 && lv.ambience <= 1);
});

test('a truck idling at the look-at point is clearly heard; one far away is not', () => {
  const near = loopLevels(scene({ status: 'waitingAtGate', x: 0, z: 0 }), view(), false);
  assert.ok(near.engine > 0.45, `near ${near.engine}`);
  const far = loopLevels(scene({ status: 'waitingAtGate', x: 120, z: 0 }), view(), false);
  assert.equal(far.engine, 0);
  const moving = loopLevels(scene({ status: 'movingToDock', x: 0, z: 0 }), view(), false);
  assert.ok(moving.engine > near.engine, 'a moving truck is louder than an idling one');
  const gone = loopLevels(scene({ status: 'scheduled', x: 0, z: 0 }), view(), false);
  assert.equal(gone.engine, 0, 'a truck that is not on the map is silent');
});

test('engine level falls off steadily with distance', () => {
  let prev = Infinity;
  for (let d = 0; d <= 90; d += 5) {
    const lv = loopLevels(scene({ status: 'approaching', x: d, z: 0 }), view(), false).engine;
    assert.ok(lv <= prev + 1e-12, `not monotonic at ${d} m`);
    prev = lv;
  }
  assert.equal(falloff(0), 1);
  assert.equal(falloff(15), 1);
  assert.equal(falloff(70), 0);
  assert.ok(falloff(40) > 0 && falloff(40) < 1);
});

test('zooming in makes nearby vehicles louder and the background quieter', () => {
  const s = scene({ status: 'queued', x: 10, z: 5 });
  const wide = loopLevels(s, view(0, 0, 0.5), false);
  const close = loopLevels(s, view(0, 0, 2.4), false);
  assert.ok(close.engine > wide.engine);
  assert.ok(wide.ambience > close.ambience);
  assert.ok(zoomGain(3.4) > zoomGain(1.1) && zoomGain(1.1) > zoomGain(0.42));
});

test('moving forklifts are heard, parked ones are not', () => {
  const s = createInitialState({ tutorial: false, seed: 7 });
  s.trucks = {};
  const fl = Object.values(s.forklifts);
  for (const f of fl) {
    f.speed = 0;
    f.prevFork = f.fork;
  }
  const at = view(fl[0]!.x, fl[0]!.z, 1.8);
  assert.equal(loopLevels(s, at, false).forklift, 0);
  fl[0]!.speed = 3;
  assert.ok(loopLevels(s, at, false).forklift > 0.4);
});

test('pausing silences engines and forklifts but keeps the ambience', () => {
  const s = scene({ status: 'movingToDock', x: 0, z: 0 });
  const lv = loopLevels(s, view(), true);
  assert.equal(lv.engine, 0);
  assert.equal(lv.forklift, 0);
  assert.ok(lv.ambience > 0);
});

test('levels never leave 0..1, however busy the yard', () => {
  const s = scene();
  const template = structuredClone(Object.values(createInitialState({ tutorial: false }).trucks)[0]!);
  for (let i = 0; i < 40; i++) {
    const t = structuredClone(template);
    t.id = `TRK-${i}`;
    t.spawned = true;
    t.status = 'movingToDock';
    t.pts = [{ x: i * 0.1, z: 0 }];
    s.trucks[t.id] = t;
  }
  const lv = loopLevels(s, view(0, 0, 3.4), false);
  for (const v of Object.values(lv)) assert.ok(v >= 0 && v <= 1);
});

/** A scene with several trucks at given places and statuses. */
function fleet(trucks: { status: TruckStatus; x: number; z: number; speed?: number }[]): GameState {
  const s = scene();
  const template = structuredClone(Object.values(createInitialState({ tutorial: false, seed: 7 }).trucks)[0]!);
  trucks.forEach((t, i) => {
    const truck: Truck = structuredClone(template);
    truck.id = `TRK-${i}`;
    truck.spawned = true;
    truck.status = t.status;
    truck.speed = t.speed ?? 0;
    truck.pts = [
      { x: t.x + 2, z: t.z },
      { x: t.x - 2, z: t.z },
    ];
    s.trucks[truck.id] = truck;
  });
  return s;
}

test('a sound is panned to where it is across the screen, for the camera’s yaw, and never past the edges', () => {
  const v = { x: 0, z: 0, zoom: 1, yaw: Math.PI / 4 };
  // screen-right on the ground is (sin yaw, -cos yaw): east of the look-at point is right, south of it is left
  assert.ok(panOf(10, 0, v) > 0.1, 'east: right');
  assert.ok(panOf(0, 10, v) < -0.1, 'south: left');
  assert.equal(panOf(0, 0, v), 0, 'under the look-at point: centre');
  assert.ok(Math.abs(panOf(10, 10, v)) < 1e-9, 'straight ahead: centre');
  assert.equal(panOf(500, 0, v), 1, 'clamped at the right edge');
  assert.equal(panOf(0, 500, v), -1, 'clamped at the left edge');
  // turned a quarter, the same point lands the other way across the screen
  assert.ok(panOf(10, 0, { ...v, yaw: Math.PI / 4 + Math.PI }) < 0);
  // zoomed in, the stereo field is narrower, so the same offset sits further out
  assert.ok(Math.abs(panOf(8, 0, { ...v, zoom: 3 })) > Math.abs(panOf(8, 0, v)));
});

test('the nearest few vehicles get voices of their own, panned and pitched, and count for less in the bed', () => {
  const s = fleet([
    { status: 'movingToDock', x: 4, z: 0, speed: 6 },
    { status: 'queued', x: -8, z: 2 },
    { status: 'approaching', x: 30, z: 0, speed: 9 },
    { status: 'leaving', x: 50, z: 10, speed: 8 },
    { status: 'movingToDock', x: 55, z: 0, speed: 4 },
  ]);
  const sc = soundscape(s, view(0, 0, 1.12), false);
  const engines = sc.voices.filter((v) => v.kind === 'engine');
  assert.equal(engines.length, SOUNDSCAPE.voices, 'only the loudest few');
  assert.equal(engines[0]!.id, 'TRK-0', 'the nearest moving truck first');
  assert.ok(engines.every((v, i) => i === 0 || v.gain <= engines[i - 1]!.gain), 'in falling order of gain');
  assert.ok(engines.every((v) => v.gain > 0 && v.gain <= 1 && v.pan >= -1 && v.pan <= 1));
  const moving = engines.find((v) => v.id === 'TRK-0')!;
  const idling = engines.find((v) => v.id === 'TRK-1')!;
  assert.ok(moving.pitch > idling.pitch, 'a moving engine runs higher than an idling one');
  assert.ok(enginePitch('approaching', 9) > enginePitch('approaching', 2), 'faster is higher');
  assert.ok(forkliftPitch(3, false) > forkliftPitch(0, true) && forkliftPitch(0, false) === 1);
  // the bed keeps the distant mass but turns down what has a voice
  const bed = loopLevels(s, view(0, 0, 1.12), false);
  assert.ok(sc.levels.engine > 0 && sc.levels.engine < bed.engine, `bed ${sc.levels.engine} under ${bed.engine}`);
  assert.equal(sc.levels.ambience, bed.ambience);
  // far trucks and paused games have no voices
  assert.equal(soundscape(fleet([{ status: 'approaching', x: 120, z: 0, speed: 9 }]), view(), false).voices.length, 0);
  assert.equal(soundscape(s, view(), true).voices.length, 0);
  assert.equal(soundscape(s, view(), true).levels.engine, 0);
});

test('a forklift at work gets a voice at its own place, and a parked one none', () => {
  const s = createInitialState({ tutorial: false, seed: 7 });
  s.trucks = {};
  const fl = Object.values(s.forklifts);
  for (const f of fl) {
    f.speed = 0;
    f.prevFork = f.fork;
  }
  const at = view(fl[0]!.x, fl[0]!.z, 1.8);
  assert.equal(soundscape(s, at, false).voices.length, 0);
  fl[0]!.speed = 2.5;
  const [v] = soundscape(s, at, false).voices;
  assert.ok(v && v.kind === 'forklift' && v.id === fl[0]!.id && v.gain > 0.4 && v.pitch > 1, `voice ${JSON.stringify(v)}`);
  assert.equal(v.pan, 0, 'under the look-at point');
});

test('sample URLs follow the app base path', () => {
  assert.equal(sampleUrl('click', './'), './audio/click.mp3');
  assert.equal(sampleUrl('click', '/'), '/audio/click.mp3');
  assert.equal(sampleUrl('reverse-beep', '/games/wareflow/'), '/games/wareflow/audio/reverse-beep.mp3');
  assert.equal(sampleUrl('click', '/games'), '/games/audio/click.mp3');
  assert.equal(sampleUrl('click', ''), './audio/click.mp3');
});

test('every sound and loop has a sample file in public/audio', () => {
  const ids: SoundId[] = ['engineIdle', 'reverseBeep', 'forklift', 'loadClunk', 'chime', 'click', 'success', 'warning', 'cash', 'dockDoor', 'forkLift', 'scan', 'rackClunk', 'breakdown'];
  for (const id of ids) assert.ok(SOUND_FILES[id], `no file for ${id}`);
  for (const ch of Object.keys(LOOP_FILES) as (keyof typeof LOOP_FILES)[]) assert.ok(LOOP_SECONDS[ch] > 0);
  const dir = path.join(import.meta.dirname, '..', 'public', 'audio');
  for (const f of sampleFiles()) {
    const p = path.join(dir, `${f}.mp3`);
    assert.ok(fs.existsSync(p), `missing ${p}`);
    assert.ok(fs.statSync(p).size > 500, `${p} looks empty`);
  }
});

test('every sample credits its recordings, with licences and links', () => {
  assert.deepEqual(SOUND_CREDITS.map((c) => c.file).sort(), sampleFiles().sort());
  for (const c of SOUND_CREDITS) {
    assert.match(c.license, /^(CC0 1\.0|CC BY(-SA)? \d\.\d)$/, `${c.file} licence`);
    assert.ok(c.sources.length > 0, `${c.file} has no source`);
    for (const s of c.sources) {
      assert.ok(s.title && s.author, `${c.file}: source without title or author`);
      assert.match(s.license, /^(CC0 1\.0|CC BY(-SA)? \d\.\d)$/, `${c.file}: ${s.title} licence`);
      assert.match(s.link, /^https:\/\//, `${c.file}: ${s.title} link`);
    }
  }
  const md = fs.readFileSync(path.join(import.meta.dirname, '..', 'public', 'audio', 'CREDITS.md'), 'utf8');
  for (const c of SOUND_CREDITS) assert.ok(md.includes(`## ${c.file}.mp3 (${c.license})`), `CREDITS.md lacks ${c.file}`);
});

test('loop lengths match what the audio build cuts', () => {
  const py = fs.readFileSync(path.join(import.meta.dirname, '..', 'scripts', 'build-audio.py'), 'utf8');
  const m = /^LOOP = \{([^}]*)\}/m.exec(py);
  assert.ok(m, 'LOOP not found in scripts/build-audio.py');
  const built = Object.fromEntries([...m[1]!.matchAll(/'(\w+)': ([\d.]+)/g)].map((g) => [g[1], Number(g[2])]));
  // the rain is made in the game (audioService rainBuffer), not cut from a recording
  const recorded = Object.fromEntries(Object.entries(LOOP_SECONDS).filter(([ch]) => LOOP_FILES[ch as keyof typeof LOOP_FILES]));
  assert.deepEqual(built, recorded);
  assert.equal(LOOP_FILES.rain, null);
  assert.ok(!sampleFiles().some((f) => f.includes('rain')), 'no rain file is fetched');
});

test('loop windows skip MP3 priming and padding only when they are there', () => {
  assert.equal(loopWindow(3, 3, false), null); // gapless decode: loop the whole buffer
  assert.deepEqual(loopWindow(3.03, 3, false), { start: 0, end: 3 }); // padding at the end only
  const w = loopWindow(3.055, 3, true)!; // priming at the start too
  assert.ok(Math.abs(w.start - MP3_PRIMING) < 1e-9 && Math.abs(w.end - (MP3_PRIMING + 3)) < 1e-9);
  assert.equal(loopWindow(7.5, 3, true), null); // a replaced recording of another length loops whole
});

test('rain on the yard gives way to the drumming on the roof as the view goes inside; a pause does not stop the sky', () => {
  const s = createInitialState({ tutorial: false, seed: 20481 });
  const out = loopLevels(s, { x: 0, z: 0, zoom: 1, indoor: 0 }, false, 1);
  const inside = loopLevels(s, { x: 0, z: 0, zoom: 1, indoor: 1 }, false, 1);
  assert.ok(out.rain > inside.rain, 'less of the yard rain inside');
  assert.ok(inside.roof > out.roof, 'more of the roof inside');
  assert.ok(Math.abs(out.roof - SOUNDSCAPE.roofOutdoor) < 1e-9, 'a little of the roof from outside');
  assert.ok(Math.abs(inside.rain - 0.9 * SOUNDSCAPE.rainIndoor) < 1e-9, 'and a little of the yard from inside');
  // halfway in, halfway between
  const half = loopLevels(s, { x: 0, z: 0, zoom: 1, indoor: 0.5 }, false, 1);
  assert.ok(half.roof > out.roof && half.roof < inside.roof && half.rain < out.rain && half.rain > inside.rain);
  // no rain, no roof; paused, the rain carries on
  const dry = loopLevels(s, { x: 0, z: 0, zoom: 1, indoor: 1 }, false, 0);
  assert.equal(dry.rain, 0);
  assert.equal(dry.roof, 0);
  const paused = loopLevels(s, { x: 0, z: 0, zoom: 1, indoor: 1 }, true, 1);
  assert.equal(paused.roof, inside.roof);
  assert.equal(paused.conveyor, 0, 'nothing on the lines moves in a pause');
});

test('the conveyor loop follows loads moving on the lines near the view, never louder than its cap, silent when they stand', () => {
  const s = createInitialState({ tutorial: false, seed: 20481, start: 'unit' });
  const docks = conveyorDocks(s.docks);
  assert.ok(docks.length, 'the van unit opens with a conveyor');
  const net = conveyorNet(getLayout(s), docks)!;
  const seg = net.segments[net.feeder[docks[0]!]!]!;
  const sku = Object.values(s.pallets)[0]!.sku;
  const where = pointAt(seg, 2);
  const view = { x: where.x, z: where.z, zoom: 1.4 };
  assert.equal(conveyorLevel(s, view), 0, 'an empty line is quiet');
  const p = createPallet(s, sku, { kind: 'conveyor', dockId: docks[0]!, seg: seg.id, s: 2.05, ps: 2, lane: null, held: 0 });
  const one = conveyorLevel(s, view);
  assert.ok(one > 0, 'a moving load is heard');
  p.loc = { ...p.loc, ps: 2.05 } as typeof p.loc;
  assert.equal(conveyorLevel(s, view), 0, 'a load waiting on the line makes no sound');
  // a hub's worth of moving loads: louder, but held to the cap
  for (let k = 0; k < 60; k++) createPallet(s, sku, { kind: 'conveyor', dockId: docks[0]!, seg: seg.id, s: 1 + k * 0.01 + 0.05, ps: 1 + k * 0.01, lane: null, held: 0 });
  const many = conveyorLevel(s, view);
  assert.ok(many > one && many <= SOUNDSCAPE.conveyorMax + 1e-9, `capped (${many.toFixed(2)})`);
  assert.equal(conveyorLevel(s, { x: where.x + 200, z: where.z, zoom: 1 }), 0, 'gone far from the view');
  assert.equal(LOOP_FILES.roof, null);
  assert.equal(LOOP_FILES.conveyor, null);
  assert.ok(!sampleFiles().some((f) => /roof|conveyor/.test(f)), 'both are made in the game: no file to fetch or license');
});
