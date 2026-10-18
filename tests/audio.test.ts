import { test } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { falloff, loopLevels, zoomGain } from '../src/game/audio/soundscape';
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

test('sample URLs follow the app base path', () => {
  assert.equal(sampleUrl('click', './'), './audio/click.mp3');
  assert.equal(sampleUrl('click', '/'), '/audio/click.mp3');
  assert.equal(sampleUrl('reverse-beep', '/games/wareflow/'), '/games/wareflow/audio/reverse-beep.mp3');
  assert.equal(sampleUrl('click', '/games'), '/games/audio/click.mp3');
  assert.equal(sampleUrl('click', ''), './audio/click.mp3');
});

test('every sound and loop has a sample file in public/audio', () => {
  const ids: SoundId[] = ['engineIdle', 'reverseBeep', 'forklift', 'loadClunk', 'chime', 'click', 'success', 'warning', 'cash'];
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
