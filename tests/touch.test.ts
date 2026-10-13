import { test } from 'node:test';
import assert from 'node:assert/strict';
import { TouchGestures, type GestureEvent } from '../src/game/render/touchGestures';

const types = (evs: GestureEvent[]) => evs.map((e) => e.type);
const find = <T extends GestureEvent['type']>(evs: GestureEvent[], type: T) => evs.find((e) => e.type === type) as Extract<GestureEvent, { type: T }> | undefined;

test('a short press that stays put is a tap; moving past the slop pans instead', () => {
  const g = new TouchGestures();
  g.down(1, 100, 100, 0);
  g.move(1, 106, 103, 60); // within 10 px
  const up = g.up(1, 106, 103, 150);
  assert.deepEqual(types(up), ['tap']);
  assert.deepEqual(find(up, 'tap'), { type: 'tap', x: 100, y: 100 });

  const h = new TouchGestures();
  h.down(1, 100, 100, 0);
  const mv = h.move(1, 130, 100, 50);
  assert.deepEqual(types(mv), ['panStart', 'pan']);
  const pan = find(mv, 'pan')!;
  assert.equal(pan.px, 100); // the pan starts from where the finger went down
  assert.equal(pan.x, 130);
  assert.deepEqual(types(h.move(1, 140, 110, 70)), ['pan']);
  assert.deepEqual(types(h.up(1, 140, 110, 90)), ['panEnd']);
});

test('a slow press released before the long press fires is still a tap', () => {
  const g = new TouchGestures();
  g.down(1, 50, 50, 0);
  g.tick(200); // the ring has started to fill
  assert.deepEqual(types(g.up(1, 50, 50, 400)), ['longPressCancel', 'tap']);
});

test('a press lifted just past the long-press time, before a frame could fire it, is still a tap', () => {
  const g = new TouchGestures();
  g.down(1, 50, 50, 0);
  g.tick(480); // the ring is nearly full; the next frame would have opened the menu
  assert.deepEqual(types(g.up(1, 50, 50, 510)), ['longPressCancel', 'tap']);
});

test('after a long press has fired, the finger sliding towards the menu does not pan', () => {
  const g = new TouchGestures();
  g.down(1, 80, 90, 1000);
  assert.deepEqual(types(g.tick(1500)), ['longPress']);
  assert.deepEqual(g.move(1, 120, 90, 1600), []);
  assert.deepEqual(g.move(1, 160, 120, 1700), []);
  assert.deepEqual(g.up(1, 160, 120, 1800), []);
  // the next touch starts fresh
  g.down(2, 10, 10, 2000);
  assert.deepEqual(types(g.up(2, 10, 10, 2100)), ['tap']);
});

test('two taps close in time and place make a double tap', () => {
  const g = new TouchGestures();
  g.down(1, 200, 200, 0);
  assert.deepEqual(types(g.up(1, 200, 200, 80)), ['tap']);
  g.down(2, 210, 205, 200);
  assert.deepEqual(types(g.up(2, 210, 205, 260)), ['doubleTap']);
  // a third tap starts over
  g.down(3, 210, 205, 400);
  assert.deepEqual(types(g.up(3, 210, 205, 450)), ['tap']);

  const far = new TouchGestures();
  far.down(1, 0, 0, 0);
  far.up(1, 0, 0, 50);
  far.down(2, 100, 0, 150); // too far away
  assert.deepEqual(types(far.up(2, 100, 0, 200)), ['tap']);

  const late = new TouchGestures();
  late.down(1, 0, 0, 0);
  late.up(1, 0, 0, 50);
  late.down(2, 0, 0, 500); // too late
  assert.deepEqual(types(late.up(2, 0, 0, 560)), ['tap']);
});

test('a long press fires at 500 ms, reports progress before, and swallows the release', () => {
  const g = new TouchGestures();
  g.down(1, 80, 90, 1000);
  assert.deepEqual(g.tick(1050), []); // too early to show the ring
  const prog = g.tick(1250);
  assert.equal(prog[0]?.type, 'longPressProgress');
  assert.ok(Math.abs((prog[0] as { progress: number }).progress - 0.5) < 1e-9);
  const fire = g.tick(1500);
  assert.deepEqual(fire, [{ type: 'longPress', x: 80, y: 90 }]);
  assert.deepEqual(g.tick(1600), []); // only once
  assert.deepEqual(g.up(1, 80, 90, 1700), []); // no tap afterwards
});

test('a long press counts from when the press was handled, not from a stalled event', () => {
  const g = new TouchGestures();
  g.down(1, 10, 10, 1000, 1800); // the event waited 800 ms behind a slow frame
  assert.deepEqual(g.tick(1850), []);
  assert.deepEqual(types(g.tick(2300)), ['longPress']);
  // a tap is still timed by the events themselves
  const h = new TouchGestures();
  h.down(1, 10, 10, 1000, 1800);
  assert.deepEqual(types(h.up(1, 10, 10, 1150)), ['tap']);
});

test('moving or a second finger cancels a long press', () => {
  const g = new TouchGestures();
  g.down(1, 0, 0, 0);
  g.tick(300);
  const mv = g.move(1, 25, 0, 320);
  assert.deepEqual(types(mv), ['longPressCancel', 'panStart', 'pan']);
  assert.deepEqual(g.tick(700), []);

  const h = new TouchGestures();
  h.down(1, 0, 0, 0);
  h.tick(300);
  const two = h.down(2, 100, 0, 320);
  assert.deepEqual(types(two), ['longPressCancel', 'panStart']);
  assert.deepEqual(h.tick(800), []);
  assert.deepEqual(types(h.up(2, 100, 0, 900)), ['gestureEnd']);
  assert.deepEqual(types(h.up(1, 0, 0, 950)), ['panEnd']); // and never a tap
});

test('pinching reports the distance ratio around the midpoint', () => {
  const g = new TouchGestures();
  g.down(1, 100, 200, 0);
  g.down(2, 300, 200, 10);
  const evs = g.move(2, 500, 200, 40); // distance 200 → 400, midpoint 200 → 300
  const pinch = find(evs, 'pinch')!;
  assert.ok(Math.abs(pinch.scale - 2) < 1e-9);
  assert.deepEqual([pinch.x, pinch.y], [300, 200]);
  const pan = find(evs, 'pan')!;
  assert.deepEqual([pan.px, pan.py, pan.x, pan.y], [200, 200, 300, 200]);
  assert.equal(find(evs, 'rotate'), undefined); // no twist in a straight pinch
  const end = g.up(1, 100, 200, 60);
  assert.deepEqual(end, [{ type: 'gestureEnd', rotated: false }]);
});

test('twisting rotates only past the threshold and flags the gesture as rotated', () => {
  const g = new TouchGestures();
  g.down(1, -100, 0, 0);
  g.down(2, 100, 0, 0);
  const r = 100;
  let t = 0;
  // fingers move one at a time, as they do on a real screen; sum what both moves report
  const turnTo = (deg: number) => {
    const a = (deg * Math.PI) / 180;
    const [x, y] = [Math.cos(a) * r, Math.sin(a) * r];
    return [...g.move(1, -x, -y, (t += 10)), ...g.move(2, x, y, (t += 10))];
  };
  const rotation = (evs: GestureEvent[]) => evs.reduce((sum, e) => sum + (e.type === 'rotate' ? e.dAngle : 0), 0);
  // a small wobble (3°) does not rotate
  assert.equal(rotation(turnTo(3)), 0);
  // turning to 30°: rotation unlocks and reports only the turn beyond the threshold
  const unlocked = rotation(turnTo(30));
  assert.ok(Math.abs(unlocked - ((30 * Math.PI) / 180 - 0.14)) < 1e-9, `rotated ${unlocked}`);
  // from then on every change is passed straight through
  assert.ok(Math.abs(rotation(turnTo(40)) - (10 * Math.PI) / 180) < 1e-9);
  assert.deepEqual(g.up(2, 0, 0, (t += 10)), [{ type: 'gestureEnd', rotated: true }]);
});

test('a two-finger drag pans by the midpoint, and the last finger keeps panning', () => {
  const g = new TouchGestures();
  g.down(1, 100, 100, 0);
  assert.deepEqual(types(g.down(2, 200, 100, 0)), ['panStart']);
  const evs = [...g.move(1, 120, 140, 20), ...g.move(2, 220, 140, 30)];
  const pans = evs.filter((e): e is Extract<GestureEvent, { type: 'pan' }> => e.type === 'pan');
  // the midpoint travels (150,100) → (160,120) → (170,140)
  assert.deepEqual(
    pans.map((p) => [p.px, p.py, p.x, p.y]),
    [
      [150, 100, 160, 120],
      [160, 120, 170, 140],
    ],
  );
  // the fingers end as far apart as they started: no net zoom
  const zoom = evs.reduce((z, e) => z * (e.type === 'pinch' ? e.scale : 1), 1);
  assert.ok(Math.abs(zoom - 1) < 1e-9);
  g.up(2, 220, 140, 40);
  const one = g.move(1, 150, 150, 60);
  assert.deepEqual(types(one), ['pan']);
  assert.deepEqual(types(g.up(1, 150, 150, 80)), ['panEnd']);
});

test('a third finger is ignored', () => {
  const g = new TouchGestures();
  g.down(1, 0, 0, 0);
  g.down(2, 100, 0, 0);
  assert.deepEqual(g.down(3, 50, 50, 5), []);
  assert.deepEqual(g.move(3, 80, 80, 10), []);
  assert.equal(g.active, 2);
});

test('a cancelled pointer closes whatever gesture was open', () => {
  const g = new TouchGestures();
  g.down(1, 0, 0, 0);
  g.move(1, 40, 0, 20);
  assert.deepEqual(types(g.cancel(1)), ['panEnd']);
  assert.equal(g.active, 0);

  const h = new TouchGestures();
  h.down(1, 0, 0, 0);
  h.down(2, 100, 0, 0);
  assert.deepEqual(types(h.cancel(2)), ['gestureEnd', 'panEnd']);
  assert.equal(h.active, 0);
  // and the next touch starts fresh
  h.down(5, 10, 10, 1000);
  assert.deepEqual(types(h.up(5, 10, 10, 1100)), ['tap']);

  const k = new TouchGestures();
  k.down(1, 0, 0, 0);
  k.tick(300);
  assert.deepEqual(types(k.cancel(1)), ['longPressCancel']);
  assert.deepEqual(k.cancel(99), []); // unknown pointer: nothing to do
});
