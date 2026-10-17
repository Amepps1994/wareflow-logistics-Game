import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { Network } from '../src/game/simulation/Network';
import { LEVELS, PAST_LEVEL_XP, XP_CURVE, XP_PER_PALLET, carryXp, levelXp } from '../src/game/config/levels';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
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

test('the level curve: each step to a level is `growth` times the last, so later levels take clearly longer than in 1.5.2', () => {
  const old = PAST_LEVEL_XP[1]!;
  assert.equal(LEVELS[0]!.xp, 0);
  assert.equal(LEVELS[1]!.xp, XP_CURVE.first);
  for (const l of LEVELS) assert.equal(l.xp, levelXp(l.level), `level ${l.level} reads the curve`);
  for (let i = 2; i < LEVELS.length; i++) {
    const step = LEVELS[i]!.xp - LEVELS[i - 1]!.xp;
    const before = LEVELS[i - 1]!.xp - LEVELS[i - 2]!.xp;
    assert.ok(Math.abs(step / before - XP_CURVE.growth) < 0.05, `the step to level ${i + 1} is ${XP_CURVE.growth} times the one before`);
    assert.ok(step / (old[i]! - old[i - 1]!) > 2.5, `and much longer than the old step to level ${i + 1}`);
  }
  assert.deepEqual(
    LEVELS.map((l) => l.xp),
    [0, 3000, 10800, 31100],
  );
});

test('a career saved under the old curve keeps its level and its place on the bar', () => {
  const old = PAST_LEVEL_XP[1]!;
  // halfway from level 2 (1,200) to level 3 (3,500) stays halfway: 3,000 + half of 7,800
  assert.equal(carryXp(2, 2350, old), 6900);
  assert.equal(carryXp(1, 600, old), 1500);
  assert.equal(carryXp(3, 3500, old), LEVELS[2]!.xp, 'just levelled up: at the start of the level');
  // XP saved past the next total before the level was raised (progression checks every 30 ticks) still levels up
  assert.equal(carryXp(2, 3600, old), LEVELS[2]!.xp);
  // at the top level the XP past the top total carries over as it is
  assert.equal(carryXp(4, 24500, old), LEVELS[3]!.xp + 16000);

  const h = harness();
  quiet(h.s);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS)));
  file.state.progress = { level: 2, xp: 2350, shipmentsCompleted: 120, goals: ['sign', 'level-2'], devToolsUsed: false };
  const res = restoreSave(file)!;
  assert.equal(res.state.progress.level, 2);
  assert.equal(res.state.progress.xp, 6900);
  assert.equal(res.state.progress.xpCurve, XP_CURVE.version);
  assert.deepEqual(res.state.progress.goals, ['sign', 'level-2'], 'the rest of the record is kept');
  // saved again under the new curve, it loads as it is: carried over once
  const again = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(res.state, DEFAULT_SETTINGS))))!;
  assert.equal(again.state.progress.xp, 6900);
  // and it plays on from there: no level change until the new total
  const n = new Network([res.state]);
  for (let i = 0; i < 60; i++) n.tick();
  assert.equal(res.state.progress.level, 2);
});

test('a new career starts on the current curve', () => {
  const h = harness();
  assert.equal(h.s.progress.xpCurve, XP_CURVE.version);
  const res = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))))!;
  assert.equal(res.state.progress.xp, h.s.progress.xp);
});

test('a finished shipment floats its XP up with its money, and the day keeps a tally of it', () => {
  const h = harness();
  quiet(h.s);
  const sh = Object.values(h.s.shipments).find((x) => x.type === 'outbound' && x.status !== 'delivered')!;
  sh.loaded = sh.totalPallets;
  sh.deadline = h.s.time + 100;
  const ctx = h.ctx();
  const before = h.s.metrics.xpToday ?? 0;
  const xp0 = h.s.progress.xp;
  deliverOutbound(ctx, sh);
  const gained = h.s.progress.xp - xp0;
  assert.ok(gained > 0);
  assert.equal(h.s.metrics.xpToday, before + gained, 'today’s XP at this site');
  const float = ctx.fx.find((e) => e.type === 'float' && e.text.startsWith('+$'));
  assert.ok(float && float.type === 'float' && float.text.endsWith(`+${gained} XP`), `the +$ float names the XP (${float && float.type === 'float' ? float.text : 'none'})`);
});
