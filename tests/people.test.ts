/**
 * How the people on the floor are posed from their state (render/layers/people.ts): someone idle on a bench in
 * the break area sits facing the table, someone at a standing spot or still walking in stands.
 */
// the people layer pulls in the vehicle textures, drawn on a canvas Node has none of
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { restSeat } from '../src/game/render/layers/people';
import { BREAK_SLOTS, BREAK_TABLE } from '../src/game/layout/walkways';

const at = (slot: number, over: Partial<{ status: string; speed: number; dx: number }> = {}) => ({
  post: { kind: 'break' as const, slot },
  status: (over.status ?? 'idle') as 'idle',
  speed: over.speed ?? 0,
  x: BREAK_SLOTS[slot]!.x + (over.dx ?? 0),
  z: BREAK_SLOTS[slot]!.z,
});

test('someone idle on a bench sits facing the table; standing spots, walkers and workers stand', () => {
  const north = restSeat(at(0));
  const south = restSeat(at(2));
  assert.ok(north && south, 'the benches either side of the table are seats');
  // the north bench is on the far side of the table from the south one: each faces the table
  assert.ok(Math.sign(Math.sin(north.heading)) === Math.sign(BREAK_TABLE.z - BREAK_SLOTS[0]!.z), 'the north bench faces the table');
  assert.ok(Math.sign(Math.sin(south.heading)) === Math.sign(BREAK_TABLE.z - BREAK_SLOTS[2]!.z), 'the south bench faces the table');
  assert.ok(north.y > 0.3 && north.y < 0.6, 'hips at bench height');
  assert.equal(restSeat(at(4)), null, 'a standing spot by the lockers');
  assert.equal(restSeat(at(0, { speed: 1.2 })), null, 'still walking to the bench');
  assert.equal(restSeat(at(0, { dx: 1.0 })), null, 'not at the bench yet');
  assert.equal(restSeat(at(0, { status: 'walking' })), null);
  assert.equal(restSeat({ post: { kind: 'dock', id: 'D1' }, status: 'working', speed: 0, x: 0, z: 0 }), null, 'at work');
  assert.equal(restSeat({ post: null, status: 'idle', speed: 0, x: 0, z: 0 }), null);
});
