import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { Network } from '../src/game/simulation/Network';
import { LEVELS, XP_PER_PALLET } from '../src/game/config/levels';
import { deliverOutbound } from '../src/game/systems/shipmentSystem';
import { PRODUCTS } from '../src/data/products';

test('earning enough XP raises the network level, which the network announces; new products come with contracts, not the level', () => {
  const h = harness();
  quiet(h.s);
  // the level is the company's: its notice comes from the network, through the site on screen
  const n = new Network([h.s]);
  const before = [...h.s.activeSkus];
  h.s.progress.xp = LEVELS[1]!.xp;
  for (let i = 0; i < 60; i++) n.tick();
  assert.equal(h.s.progress.level, 2);
  assert.deepEqual(h.s.activeSkus, before, 'a level-up adds no traffic or products by itself');
  assert.equal(h.s.notifications.filter((x) => x.title.startsWith('Network level 2')).length, 1);
  assert.ok(n.drainEffects().some((e) => e.type === 'toast' && e.title.startsWith('Network level 2')), 'and it is toasted');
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

test('on-time shipments earn the XP: a late one earns a quarter as much', () => {
  const h = harness();
  quiet(h.s);
  const [a, b] = Object.values(h.s.shipments).filter((sh) => sh.type === 'outbound' && sh.status !== 'delivered');
  assert.ok(a && b, 'two open orders');
  for (const sh of [a, b]) sh.loaded = sh.totalPallets;
  a.deadline = h.s.time + 100;
  b.deadline = h.s.time - 100;
  let xp = h.s.progress.xp;
  deliverOutbound(h.ctx(), a);
  const onTime = h.s.progress.xp - xp;
  xp = h.s.progress.xp;
  deliverOutbound(h.ctx(), b);
  const late = h.s.progress.xp - xp;
  const rush = (sh: typeof a) => (sh.priority === 'rush' ? XP_PER_PALLET.rushMult : 1);
  assert.equal(onTime, Math.round(a.totalPallets * XP_PER_PALLET.onTime * rush(a)));
  assert.equal(late, Math.round(b.totalPallets * XP_PER_PALLET.late * rush(b)));
  assert.ok(XP_PER_PALLET.late * 4 <= XP_PER_PALLET.onTime);
});
