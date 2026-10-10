import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { LEVELS } from '../src/game/config/levels';
import { PRODUCTS } from '../src/data/products';

test('earning enough XP raises the network level; new products come with contracts, not the level', () => {
  const h = harness();
  quiet(h.s);
  const before = [...h.s.activeSkus];
  h.s.progress.xp = LEVELS[1]!.xp;
  h.run(2);
  assert.equal(h.s.progress.level, 2);
  assert.deepEqual(h.s.activeSkus, before, 'a level-up adds no traffic or products by itself');
  assert.ok(h.s.notifications.some((n) => n.title.startsWith('Network level 2')));
  // level-2 products arrive once a client that stocks them is signed
  const newOnes = PRODUCTS.filter((p) => p.unlockLevel === 2).map((p) => p.sku);
  assert.ok(newOnes.every((k) => !h.s.activeSkus.includes(k)));
});

test('the tutorial advances from what the player does', () => {
  const h = harness({ tutorial: true });
  assert.equal(h.s.tutorial.active, true);
  assert.equal(h.s.settings.autopilot, false);
  h.cmd.tutorialAdvance(2);
  h.run(60, () => !!h.s.trucks['TRK-2481']?.checkedIn);
  h.cmd.assignDock('TRK-2481', 'D2');
  h.run(2);
  assert.equal(h.s.tutorial.step, 3);
});

test('skipping the tutorial turns the yard autopilot on', () => {
  const h = harness({ tutorial: true });
  h.cmd.skipTutorial();
  assert.equal(h.s.tutorial.active, false);
  assert.equal(h.s.settings.autopilot, true);
  assert.ok(Object.values(h.s.trucks).every((t) => !t.tutorial));
});
